using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Timing.Reader;

namespace Timing.Clock;

/// <summary>Saat işlemi yapılacak reader (kimlik sahibine ait: YBT.exe'de reader kaydı, Agent'ta yerel sıra no).</summary>
/// <param name="ControlPort">Revizyon 98: reader'ın kendi IPICO kontrol (saat) portu (merkezi envanterden). Boş = <see cref="ReaderClockService.ControlPort"/>.</param>
public sealed record ClockTarget(int Id, string Name, string Host, int? ControlPort = null);

/// <summary>Tamamlanan (başarılı / başarısız) bir eşitleme denemesi — sahibi kayda geçirir.</summary>
public sealed record ReaderClockOperation(ClockTarget Reader, string ApprovedBy, bool Done, string Detail, TimeSpan? DriftBefore, TimeSpan? DriftAfter,
    IReadOnlyList<string> Commands, IReadOnlyList<string> Replies, ReaderClockSyncOutcome? Outcome);

/// <summary>
/// Revizyon 71: YBT.exe ve YBT Agent'ın ORTAK reader saat bileşeni (Revizyon 63 / 65 algoritması; ikinci bir algoritma YOKTUR). Kontrol bağlantısı (9999)
/// reader başına açık tutulur ve <see cref="ControlIdleClose"/> boşta kalınca kapanır; "help" ile doğrulanan özellik aynı bağlantı ayarında yeniden
/// sorulmaz; setdate işleme gecikmesi her eşitlemede ÖLÇÜLÜR ve sonraki eşitlemede kullanılır. Farklı reader'lar bağımsız kilitlerle, en çok
/// <see cref="MaxParallelClockOperations"/> tanesi aynı anda çalışır. Ham chip veri bağlantısına dokunulmaz. Saat değiştirme yalnızca
/// <see cref="ChangeBlocker"/> izin verirse; bağlanmamış engelleyici = ENGELLİ.
/// </summary>
public sealed class ReaderClockService(Action<string> info, Action<string> warn, CancellationToken lifetime)
{
    /// <summary>IPICO kontrol portu (belgelenmiş 9999; testte sahte sunucunun portu).</summary>
    public int ControlPort { get; set; } = IpicoControlProtocol.DefaultPort;

    /// <summary>Yerel ağ adresleri (testte sabit liste).</summary>
    public Func<IReadOnlyList<LocalAddress>> LocalAddresses { get; set; } = LocalRoute.Current;

    public Func<ReferenceClock?> Reference { get; init; } = () => null;
    public Func<TimeZoneInfo> Zone { get; init; } = ReaderClockMath.TurkeyZone;
    public Func<TimeSpan> Tolerance { get; init; } = () => TimeSpan.FromMilliseconds(500);

    /// <summary>Saat DEĞİŞTİRMEYİ engelleyen neden (aktif yarış vb.); engel yoksa null. Verilmezse güvenli taraf: engelli.</summary>
    public Func<ClockTarget, string?> ChangeBlocker { get; init; } = _ => "Yarış durumu belirlenemedi; reader saati değiştirilmez.";

    /// <summary>Önceki oturumlardan saklanmış setdate işleme gecikmesi (yoksa null).</summary>
    public Func<ClockTarget, TimeSpan?> StoredApplyDelay { get; init; } = _ => null;

    public Action<ReaderClockOperation>? Recorded { get; init; }

    private readonly ConcurrentDictionary<int, DirectClockMeasurement> _directClock = new();

    /// <summary>Doğrudan ölçüm bu süre boyunca durum ışığında esas alınır; daha eskisiyle YEŞİL gösterilmez (denetim aralığı 30 sn).</summary>
    public TimeSpan DirectClockValidFor { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>Son doğrudan (getdate) ölçüm, süresi dolmadıysa.</summary>
    public DirectClockMeasurement? DirectClockOf(int readerId) =>
        _directClock.TryGetValue(readerId, out var m) && DateTime.UtcNow - m.MeasuredUtc <= DirectClockValidFor && m.MeasuredUtc <= DateTime.UtcNow.AddSeconds(5) ? m : null;

    /// <summary>Reader bağlantısı koptu / yeniden kuruldu: önceki ölçüm geçersiz, saat yeniden doğrulanmalı.</summary>
    public void Forget(int readerId)
    {
        _directClock.TryRemove(readerId, out _);
        _decided.TryRemove(readerId, out _);
        _recentProbes.TryRemove(readerId, out _);
    }

    /// <summary>Bu reader için önceki eşitlemelerde ölçülen setdate işleme gecikmesi.</summary>
    public TimeSpan? LearnedApplyDelay(ClockTarget c)
    {
        string host = c.Host.Trim();
        if (_applyDelays.TryGetValue(host, out var d)) return d;
        if (StoredApplyDelay(c) is not { } stored) return null;
        _applyDelays[host] = stored;
        return stored;
    }

    /// <summary>Boşta kalan kontrol bağlantısı bu süreden sonra kapatılır.</summary>
    public static readonly TimeSpan ControlIdleClose = TimeSpan.FromSeconds(60);

    /// <summary>Aynı anda saat işlemi yapılabilecek reader sayısı (farklı cihazlar).</summary>
    public const int MaxParallelClockOperations = 4;

    private sealed class ControlSession(IpicoControlClient client, string iface, string key)
    {
        public IpicoControlClient Client { get; } = client;
        public string Interface { get; } = iface;
        public string Key { get; } = key;
        public long LastUsed = Stopwatch.GetTimestamp();
    }

    private readonly Lock _sessionLock = new();
    private readonly Dictionary<string, ControlSession> _controlSessions = [];
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _hostGates = new();
    private readonly SemaphoreSlim _parallelClock = new(MaxParallelClockOperations, MaxParallelClockOperations);
    private readonly ConcurrentDictionary<string, string> _helpCache = new();
    private readonly ConcurrentDictionary<string, TimeSpan> _applyDelays = new();

    /// <summary>Son doğrudan ölçüm (aynı kontrol bağlantısında; Eşitle'de "önce" ölçümü olarak yeniden kullanılabilir). Saat değişebilecek her işlemde silinir.</summary>
    private readonly ConcurrentDictionary<int, (ReaderClockProbeSession Probe, ControlSession Session, long Stamp)> _recentProbes = new();

    /// <summary>Tanılama / test: açık kontrol bağlantısı sayısı.</summary>
    public int OpenControlSessionCount
    {
        get { lock (_sessionLock) return _controlSessions.Count; }
    }

    /// <summary>Revizyon 98: hedefin kontrol portu — reader'a özel değer (1–65535) varsa o, yoksa genel <see cref="ControlPort"/>.</summary>
    public int PortOf(ClockTarget c) => c.ControlPort is int p and >= 1 and <= 65535 ? p : ControlPort;

    private string HostKey(ClockTarget c) => $"{c.Host.Trim()}:{PortOf(c)}";

    private SemaphoreSlim HostGate(string host) => _hostGates.GetOrAdd(host, _ => new SemaphoreSlim(1, 1));

    /// <summary>Açık ve canlı bağlantıyı yeniden kullanır; ayar değiştiyse / kapandıysa / uzun süre boştaysa yenisini açar.</summary>
    private async Task<(ControlSession Session, bool Reused)> AcquireControlAsync(ClockTarget c, CancellationToken ct)
    {
        var target = IPAddress.Parse(c.Host.Trim());
        var local = LocalRoute.SameSubnet(LocalAddresses(), target).FirstOrDefault()?.Address;
        string key = $"{target}:{PortOf(c)}|{local}";
        string host = HostKey(c);
        ControlSession? old;
        lock (_sessionLock) _controlSessions.TryGetValue(host, out old);
        if (old is not null)
        {
            if (old.Key == key && old.Client.IsAlive && Stopwatch.GetElapsedTime(old.LastUsed) < ControlIdleClose)
            {
                old.Client.DrainAvailable();
                return (old, true);
            }
            await DropControlAsync(host, old).ConfigureAwait(false);
        }
        var (client, iface) = await OpenControlAsync(c, ct).ConfigureAwait(false);
        client.DrainAvailable();
        var s = new ControlSession(client, iface, key);
        lock (_sessionLock) _controlSessions[host] = s;
        return (s, false);
    }

    private async Task DropControlAsync(string host, ControlSession s)
    {
        foreach (var kv in _recentProbes.Where(kv => ReferenceEquals(kv.Value.Session, s)).ToList()) _recentProbes.TryRemove(kv.Key, out _);
        lock (_sessionLock)
        {
            if (_controlSessions.TryGetValue(host, out var cur) && ReferenceEquals(cur, s)) _controlSessions.Remove(host);
        }
        await s.Client.DisposeAsync().ConfigureAwait(false);
    }

    private void ReleaseControl(string host, ControlSession s)
    {
        long stamp = Stopwatch.GetTimestamp();
        Interlocked.Exchange(ref s.LastUsed, stamp);
        _ = CloseIdleLaterAsync(host, s, stamp);
    }

    private async Task CloseIdleLaterAsync(string host, ControlSession s, long stamp)
    {
        try
        {
            await Task.Delay(ControlIdleClose, lifetime).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;   // sahibi kapanıyor: bağlantıları DisposeAsync kapatır
        }
        var gate = HostGate(host);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Interlocked.Read(ref s.LastUsed) == stamp) await DropControlAsync(host, s).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task CloseControlSessionsAsync()
    {
        List<ControlSession> all;
        lock (_sessionLock)
        {
            all = [.. _controlSessions.Values];
            _controlSessions.Clear();
        }
        foreach (var s in all) await s.Client.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>"help" yanıtı — aynı bağlantı ayarında önbellekten (komut gönderilmez). Bool: bu çağrıda help gönderildi.</summary>
    private async Task<(string Help, bool Sent)> HelpForAsync(ControlSession s, CancellationToken ct)
    {
        if (_helpCache.TryGetValue(s.Key, out var cached)) return (cached, false);
        string help = await s.Client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        if (help.Trim().Length > 0) _helpCache[s.Key] = help;
        return (help, true);
    }

    /// <summary>Önceki doğrudan ölçümden beklenen fark aralığı — yalnızca sorgu zamanlaması için (sınır hesabına girmez).</summary>
    private (long Lo, long Hi)? PriorFor(int readerId)
    {
        if (DirectClockOf(readerId) is not { } m) return null;
        var age = DateTime.UtcNow - m.MeasuredUtc;
        long spread = m.HalfWidth.Ticks + TimeSpan.FromMilliseconds(60).Ticks + (long)(Math.Abs(age.Ticks) * 200e-6);
        return (m.ReaderMinusPcUtc.Ticks - spread, m.ReaderMinusPcUtc.Ticks + spread);
    }

    private TimeSpan RoundTripHint(int readerId) => DirectClockOf(readerId)?.RoundTrip ?? TimeSpan.FromMilliseconds(60);

    private DirectClockMeasurement Remember(ClockTarget c, ReaderClockProbeSession p, ControlSession s, string endpoint)
    {
        var last = p.Samples[^1];
        var m = new DirectClockMeasurement(c.Id, last.ReceivedUtc, p.Mid, p.HalfWidth, p.MinRoundTrip, p.Samples.Count, last.Reader.Zone, last.Reader.Raw,
            endpoint, s.Interface, s.Client.ConnectDuration, p.Ipx, s.Client.BaseUtc, s.Client.BaseTimestamp);
        _directClock[c.Id] = m;
        return m;
    }

    /// <summary>
    /// Revizyon 100: IP-X saat çerçevelerini (IPICO Dashboard yöntemi) kullan. Her bağlantı ayarında İLK kullanımdan önce aynı bağlantıda metin
    /// getdate ile çapraz doğrulanır; yanıt gelmez / tutarsızsa o reader için metin getdate / setdate kullanılır (eski yöntem korunur).
    /// </summary>
    public bool PreferIpx { get; set; } = true;

    /// <summary>Revizyon 100: IP-X desteklenmiyor kararı bu süre sonra yeniden denenir (geçici ağ sorunu kalıcı karar olmasın).</summary>
    public static readonly TimeSpan IpxRetryAfter = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, (bool Usable, long Stamp)> _ipxSupport = new();

    /// <summary>Revizyon 100: bu reader için IP-X yöntemi doğrulandı mı (null = henüz denenmedi).</summary>
    public bool? IpxVerifiedFor(ClockTarget c)
    {
        string prefix = HostKey(c) + "|";
        foreach (var kv in _ipxSupport)
        {
            if (kv.Key.StartsWith(prefix, StringComparison.Ordinal)) return kv.Value.Usable;
        }
        return null;
    }

    /// <summary>
    /// Revizyon 100: bu bağlantıda IP-X kullanılabilir mi. İlk kez: IP-X ölçümü ve metin getdate ölçümü AYNI bağlantıda yapılır; iki aralık
    /// kesişmiyorsa (yanıt biçimi / anlamı beklenenden farklıysa) IP-X KULLANILMAZ. Karar günlüğe yazılır.
    /// </summary>
    private async Task<bool> IpxUsableAsync(ClockTarget c, ControlSession s, CancellationToken ct)
    {
        if (!PreferIpx) return false;
        if (_ipxSupport.TryGetValue(s.Key, out var known) && (known.Usable || Stopwatch.GetElapsedTime(known.Stamp) < IpxRetryAfter)) return known.Usable;
        var ipx = new ReaderClockProbeSession(s.Client, ipx: true);
        try
        {
            await ipx.TransitionAsync(null, TimeSpan.Zero, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is NotSupportedException or TimeoutException)
        {
            _ipxSupport[s.Key] = (false, Stopwatch.GetTimestamp());
            await s.Client.SettleAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
            warn($"Revizyon 100: {c.Name} IP-X Get-Date (ab00000222) yanıtı alınamadı — metin getdate / setdate kullanılacak: {ex.Message}");
            return false;
        }
        var text = new ReaderClockProbeSession(s.Client);
        await text.TransitionAsync(null, ipx.MinRoundTrip, ct).ConfigureAwait(false);
        var (a, b) = (ipx.Bounds!.Value, text.Bounds!.Value);
        long slack = TimeSpan.FromMilliseconds(5).Ticks;   // iki ölçüm arasındaki ~1 sn'lik reader / sayaç sapması payı
        bool agree = a.Lo <= b.Hi + slack && b.Lo <= a.Hi + slack;
        _ipxSupport[s.Key] = (agree, Stopwatch.GetTimestamp());
        string detail = $"IP-X {ReferenceClock.Ms(ipx.Mid)} ±{ipx.HalfWidth.TotalMilliseconds:0} ms ({ipx.Samples.Count} sorgu, gidiş-dönüş {ipx.MinRoundTrip.TotalMilliseconds:0} ms, " +
                        $"son yanıt {ipx.Samples[^1].Reader.Raw}) / getdate {ReferenceClock.Ms(text.Mid)} ±{text.HalfWidth.TotalMilliseconds:0} ms ({text.Samples.Count} sorgu)";
        if (agree) info($"Revizyon 100: {c.Name} IP-X saat yöntemi doğrulandı (aynı bağlantıda metin getdate ile tutarlı): {detail}.");
        else warn($"Revizyon 100: {c.Name} IP-X ve getdate ölçümleri TUTARSIZ — IP-X KULLANILMAYACAK: {detail}.");
        return agree;
    }

    /// <summary>Revizyon 99: sınırda ya da önceki kesin karardan farklı ölçümde en çok bu kadar EK doğrulama ölçümü yapılır.</summary>
    public const int ConfirmProbes = 2;

    private readonly ConcurrentDictionary<int, ClockVerdict> _decided = new();

    /// <summary>Revizyon 99: reader'ın son KESİN (onaylanmış) kararı — yalnızca Equal / NotEqual tutulur.</summary>
    public ClockVerdict? DecidedVerdictOf(int readerId) => _decided.TryGetValue(readerId, out var v) ? v : null;

    /// <summary>
    /// Revizyon 63 / 65 / 99: reader saatini DOĞRUDAN ölçer (bkz. <see cref="MeasureOnceAsync"/>) ve kararı doğrular — gereksiz kırmızı / yeşil
    /// değişimi önlenir, tolerans ARTIRILMAZ:
    /// <list type="bullet">
    /// <item>Başarısız ölçüm hemen bir kez yeniden denenir; ikincisi de başarısızsa önceki ölçüm GEÇERSİZ olur (eski ölçümle yeşil gösterilmez).</item>
    /// <item>Sonuç sınırdaysa (belirsizlik aralığı toleransı kesiyor) ya da önceki kesin karardan farklıysa en çok <see cref="ConfirmProbes"/> ek
    /// ölçüm yapılır (sınırda ise NTP referansı da hassas yenilenir); en dar belirsizlikli ölçüm esas alınır. Hâlâ sınırdaysa "doğrulanamadı" kalır.</item>
    /// </list>
    /// </summary>
    public async Task<ReaderControlReport> MeasureAsync(ClockTarget c, CancellationToken ct = default)
    {
        var first = await MeasureOnceAsync(c, ct).ConfigureAwait(false);
        if (!first.Ok)
        {
            var retry = await MeasureOnceAsync(c, ct).ConfigureAwait(false);
            if (!retry.Ok)
            {
                Forget(c.Id);
                _decided.TryRemove(c.Id, out _);
                return retry;
            }
            first = retry;
        }
        var best = first;
        var verdict = ReportFor(best.Measurement!).Verdict;
        var prev = DecidedVerdictOf(c.Id);
        int extra = 0;
        bool preciseReference = false;
        while (extra < ConfirmProbes && (verdict == ClockVerdict.Borderline || (prev is { } p0 && verdict is ClockVerdict.Equal or ClockVerdict.NotEqual && p0 != verdict)))
        {
            if (verdict == ClockVerdict.Borderline && !preciseReference && Reference() is { } rc)
            {
                preciseReference = true;
                await rc.RefreshPreciseAsync(4, ct).ConfigureAwait(false);
            }
            var next = await MeasureOnceAsync(c, ct).ConfigureAwait(false);
            extra++;
            if (!next.Ok) break;
            // Karar değişimi iki ölçümle onaylanır: en dar belirsizlikli ölçüm esas alınır (yeni ölçüm eşitse ya da daha hassassa o).
            if (next.Measurement!.HalfWidth <= best.Measurement!.HalfWidth) best = next;
            verdict = ReportFor(best.Measurement!).Verdict;
            if (prev is { } p1 && verdict == p1 && verdict != ClockVerdict.Borderline) break;
        }
        _directClock[c.Id] = best.Measurement!;
        if (verdict is ClockVerdict.Equal or ClockVerdict.NotEqual) _decided[c.Id] = verdict;
        else _decided.TryRemove(c.Id, out _);
        if (extra > 0)
            info($"Revizyon 99: {c.Name} saat kararı {extra} ek ölçümle doğrulandı: {verdict} (belirsizlik ±{best.Measurement!.HalfWidth.TotalMilliseconds:0} ms" +
                 (preciseReference ? ", NTP hassas yenilendi" : "") + ").");
        return best;
    }

    /// <summary>
    /// Revizyon 63 / 65: reader saatini DOĞRUDAN ölçer — 9999 kontrol portu (açık bağlantı yeniden kullanılır), "help" (yalnızca ilk kez) ve
    /// saniye geçişine zamanlanmış getdate. Ham chip veri bağlantısına dokunulmaz, reader'a saat AYARLAMA komutu gönderilmez.
    /// </summary>
    public async Task<ReaderControlReport> MeasureOnceAsync(ClockTarget c, CancellationToken ct = default)
    {
        string endpoint = $"{c.Host.Trim()}:{PortOf(c)}";
        string host = HostKey(c);
        var gate = HostGate(host);
        await _parallelClock.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        ControlSession? s = null;
        try
        {
            (s, _) = await AcquireControlAsync(c, ct).ConfigureAwait(false);
            var (help, _) = await HelpForAsync(s, ct).ConfigureAwait(false);
            bool ipx = await IpxUsableAsync(c, s, ct).ConfigureAwait(false);
            var probe = new ReaderClockProbeSession(s.Client, ipx);
            await probe.TransitionAsync(PriorFor(c.Id), RoundTripHint(c.Id), ct).ConfigureAwait(false);
            var m = Remember(c, probe, s, endpoint);
            _recentProbes[c.Id] = (probe, s, Stopwatch.GetTimestamp());
            string msg = $"Reader saati doğrudan ölçüldü ({(ipx ? "IP-X Get-Date" : "getdate")}): {c.Name} {endpoint}, yerel arayüz {s.Interface}; son yanıt \"{m.LastReply}\"; " +
                         $"reader − bilgisayar UTC {ReferenceClock.Ms(m.ReaderMinusPcUtc)} ±{m.HalfWidth.TotalMilliseconds:0} ms, " +
                         $"{(ipx ? "IP-X" : "getdate")} gidiş-dönüşü {m.RoundTrip.TotalMilliseconds:0} ms (ağ {s.Client.ConnectDuration.TotalMilliseconds:0.0} ms), {m.Queries} sorgu.";
            info("Revizyon 65: " + msg);
            ReleaseControl(host, s);
            return new ReaderControlReport(true, msg, m, help, IpicoControlProtocol.HelpListsDateCommands(help), endpoint, s.Interface);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or InvalidDataException)
        {
            string msg = $"Reader saati okunamadı ({c.Name}, {endpoint}): {ex.Message}";
            warn("Revizyon 65: " + msg);
            string transcript = s?.Client.Transcript.ToString() ?? "";
            if (s is not null) await DropControlAsync(host, s).ConfigureAwait(false);
            return new ReaderControlReport(false, msg, null, transcript, false, endpoint, s?.Interface ?? "");
        }
        finally
        {
            gate.Release();
            _parallelClock.Release();
        }
    }

    /// <summary>
    /// Revizyon 63 / 65: "Zamanı Eşitle" — belgelenmiş <c>setdate.yymmddHH:MM:SS</c> ile, <see cref="ReaderClockSynchronizer"/> algoritması.
    /// Engeller (aktif yarış, simülasyon, salt okunur, onay, referans) Revizyon 63 ile aynı. Referans (NTP) eşitleme sırasında paralel ve en kısa
    /// gidiş-dönüşlü sorguyla yenilenir. Güvenilir ölçümle hedef aralıktaysa saat değiştirilmez. Ham okumalar, sonuçlar, reader hafızası DEĞİŞMEZ;
    /// reader yeniden başlatılmaz; Windows saati değiştirilmez.
    /// </summary>
    public async Task<ReaderClockSyncResult> SyncAsync(ClockTarget c, string approvedBy, bool usePcReference = false, CancellationToken ct = default)
    {
        long started = Stopwatch.GetTimestamp();
        string who = approvedBy.Trim().Length > 0 ? approvedBy.Trim() : "—";
        var commands = new List<string>();
        var replies = new List<string>();
        ReaderClockSyncResult Fail(string why, ReaderClockSyncOutcome? o = null, ReaderControlReport? before = null, ReaderControlReport? after = null)
        {
            string text = $"Zamanı Eşitle: {c.Name} (onaylayan: {who}) — UYGULANMADI / DOĞRULANMADI: {why} Ham kayıt zamanları değişmedi.";
            warn("Revizyon 65: " + text);
            Recorded?.Invoke(new ReaderClockOperation(c, who, false, why, o?.DriftBefore, o?.DriftAfter, commands, replies, o));
            return new ReaderClockSyncResult(false, why, Reference()?.Current is not null, o?.DriftBefore, o?.DriftAfter, o?.UncertaintyAfter, commands, replies,
                before, after, o?.Changed ?? false, Stopwatch.GetElapsedTime(started), o?.Queries ?? 0, o?.UncertaintyBefore, false, o?.PhaseText ?? "", o?.SetDates ?? 0,
                Protocol: ReaderClockSynchronizer.ProtocolTextFor(o?.Ipx ?? false));
        }
        if (ChangeBlocker(c) is { } blocked) return Fail(blocked);
        if (string.IsNullOrWhiteSpace(approvedBy)) return Fail("Onaylayan kişi adı gerekli.");
        if (Reference() is null && !usePcReference)
            return Fail("Referans saat (NTP) doğrulanmadı. İnternet yoksa bilgisayar saatini referans almayı ayrıca onaylayın (bilgisayar saati NTP ile doğrulanmamış olur).");

        string endpoint = $"{c.Host.Trim()}:{PortOf(c)}";
        string host = HostKey(c);
        var gate = HostGate(host);
        await _parallelClock.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        ControlSession? s = null;
        try
        {
            // Referans (NTP) eşitlemeyle AYNI ANDA yenilenir: süre eklemez. Yenilenemezse geçerli önceki ölçüm yaş belirsizliğiyle kullanılır.
            var referenceTask = RefreshReferenceForSyncAsync(ct);
            bool reused;
            try
            {
                (s, reused) = await AcquireControlAsync(c, ct).ConfigureAwait(false);
            }
            catch (IOException ex)
            {
                await referenceTask.ConfigureAwait(false);
                return Fail(ex.Message);
            }
            var session = s;
            var (help, helpSent) = await HelpForAsync(session, ct).ConfigureAwait(false);
            if (helpSent) commands.Add(IpicoControlProtocol.HelpCommand);
            bool ipx = IpicoControlProtocol.HelpListsDateCommands(help) && await IpxUsableAsync(c, session, ct).ConfigureAwait(false);
            if (!IpicoControlProtocol.HelpListsDateCommands(help))
            {
                await referenceTask.ConfigureAwait(false);
                ReleaseControl(host, s);
                return Fail("Reader'ın \"help\" yanıtı getdate / setdate komutlarını listelemiyor; bu cihaz / firmware ile belgelenmiş saat komutu doğrulanamadı, " +
                            "setdate GÖNDERİLMEDİ. Yanıt: " + Short(help));
            }
            ReaderClockProbeSession? recent = null;
            TimeSpan recentAge = TimeSpan.MaxValue;
            if (_recentProbes.TryRemove(c.Id, out var rp) && ReferenceEquals(rp.Session, session))
            {
                recent = rp.Probe;
                recentAge = Stopwatch.GetElapsedTime(rp.Stamp);
            }
            var o = await ReaderClockSynchronizer.SyncAsync(s.Client, referenceTask, usePcReference, Zone().GetUtcOffset(DateTime.UtcNow),
                LearnedApplyDelay(c), PriorFor(c.Id), RoundTripHint(c.Id), ReaderClockSyncPolicy.For(Tolerance()), ct, recent, recentAge, ipx).ConfigureAwait(false);
            if (o.Failure is null && (o.After ?? o.Before) is { Bounds: not null } last && !ReferenceEquals(last, recent))
                _recentProbes[c.Id] = (last, session, Stopwatch.GetTimestamp());
            commands.AddRange(o.Commands);
            replies.AddRange(o.Replies);
            ReaderControlReport? Report(ReaderClockProbeSession? p) =>
                p is { Bounds: not null } && p.Samples.Count > 0
                    ? new ReaderControlReport(true, "", Remember(c, p, session, endpoint), help, true, endpoint, session.Interface)
                    : null;
            var before = Report(o.Before);
            var after = o.After is not null ? Report(o.After) : null;
            if (o.ApplyDelayMeasured is { } measured) _applyDelays[c.Host.Trim()] = measured;
            string iface = session.Interface;
            if (o.Failure is { } failure)
            {
                await DropControlAsync(host, s).ConfigureAwait(false);
                s = null;
                return Fail(failure, o, before, after);
            }
            ReleaseControl(host, s);
            s = null;

            var reference = o.Reference;
            TimeSpan d0 = o.DriftBefore!.Value, d1 = o.DriftAfter!.Value, u0 = o.UncertaintyBefore!.Value, u1 = o.UncertaintyAfter!.Value;
            var total = Stopwatch.GetElapsedTime(started);
            string refText = reference is not null
                ? $"referans NTP {reference.Server} (±{reference.Uncertainty.TotalMilliseconds:0} ms, yaş {ReferenceTimeline.Age(reference, Stopwatch.GetTimestamp(), DateTime.UtcNow).TotalSeconds:0.#} sn)"
                : "referans BİLGİSAYAR SAATİ (NTP ile doğrulanmadı)";
            string zoneText = o.Zone != TimeSpan.Zero
                ? $" Reader saat dilimi Türkiye saatinden {ReaderClockMath.ZoneText(o.Zone)} farklı; saat dilimi DEĞİŞTİRİLMEDİ, yalnızca sapma düzeltildi."
                : "";
            string delayText = o.Changed
                ? $"; setdate işleme gecikmesi kullanılan {o.ApplyDelayUsed.TotalMilliseconds:0} ms" +
                  (o.ApplyDelayMeasured is { } am ? $", ölçülen {am.TotalMilliseconds:0} ms" : "")
                : "";
            string summary = (o.Changed ? $"önce {ReferenceClock.Ms(d0)} (±{u0.TotalMilliseconds:0} ms) → sonra {ReferenceClock.Ms(d1)} (±{u1.TotalMilliseconds:0} ms)"
                                        : $"fark {ReferenceClock.Ms(d0)} (±{u0.TotalMilliseconds:0} ms), saat DEĞİŞTİRİLMEDİ") +
                             $", hedef ±50 ms, tolerans ±{Tolerance().TotalMilliseconds:0} ms; {refText}; " +
                             $"süre {total.TotalMilliseconds:0} ms ({o.PhaseText}); {o.Queries} saat sorgusu" +
                             (o.Changed ? $"; gönderilen: {string.Join(", ", commands.Where(x => x.StartsWith("setdate", StringComparison.Ordinal) || x.StartsWith("ab000701", StringComparison.Ordinal)))}; yanıt: {string.Join(" | ", replies)}" : "") +
                             $"; yöntem {ReaderClockSynchronizer.ProtocolTextFor(o.Ipx)}" +
                             delayText + $"; bağlantı {(reused ? "yeniden kullanıldı" : "açıldı")}, arayüz {iface}.{zoneText}";
            if (!o.Verified)
            {
                return Fail((o.Changed ? "setdate uygulandı ama yeniden ölçümde fark tolerans içinde DOĞRULANAMADI: " : "Saat farkı tolerans içinde doğrulanamadı: ") + summary,
                    o, before, after);
            }
            string text = $"Zamanı Eşitle: {c.Name} (onaylayan: {who}) — " + (o.Changed ? "reader saati değişti ve doğrulandı: " : "reader saati zaten hedef aralıkta: ") +
                          summary + " Ham kayıt zamanları değişmedi.";
            info("Revizyon 65: " + text);
            Recorded?.Invoke(new ReaderClockOperation(c, who, true, summary, d0, d1, commands, replies, o));
            string fromPc = reference is null ? " — bilgisayar saatine göre (NTP ile doğrulanmadı)." : ".";
            string head = o.Changed
                ? $"Reader saati başarıyla eşitlendi — eşitleme sonrası fark {ReferenceClock.Ms(d1)} (±{u1.TotalMilliseconds:0} ms){fromPc}" +
                  (o.TargetMet ? "" : " Hedef (±50 ms) bu ölçüm belirsizliğiyle doğrulanamadı; tolerans içinde.")
                : $"Reader saati zaten hedef aralıkta — fark {ReferenceClock.Ms(d0)} (±{u0.TotalMilliseconds:0} ms){fromPc} Saat DEĞİŞTİRİLMEDİ.";
            return new ReaderClockSyncResult(true, head + "\nAyrıntı: " + summary, reference is not null, d0, d1, u1, commands, replies, before, after,
                o.Changed, total, o.Queries, u0, o.TargetMet, o.PhaseText, o.SetDates, o.ApplyDelayMeasured ?? (o.Changed ? o.ApplyDelayUsed : null),
                ReaderClockSynchronizer.ProtocolTextFor(o.Ipx));
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or InvalidDataException)
        {
            return Fail($"Reader kontrol bağlantısı hatası ({endpoint}): {ex.Message}");
        }
        finally
        {
            if (s is not null) await DropControlAsync(host, s).ConfigureAwait(false);
            gate.Release();
            _parallelClock.Release();
        }
    }

    /// <summary>
    /// Revizyon 65: YALNIZCA gerçek cihaz karşılaştırma testi için — reader'ın kontrol bağlantısında verilen işlemi çalıştırır (komutlar yine yalnızca
    /// izin listesindekiler). Saat değiştirebileceği için <see cref="ChangeBlocker"/> engeli (aktif yarış vb.) burada da uygulanır.
    /// </summary>
    public async Task<T> RunOnControlConnectionAsync<T>(ClockTarget c, Func<IpicoControlClient, Task<T>> action, CancellationToken ct = default)
    {
        if (ChangeBlocker(c) is { } blocked) throw new IOException(blocked);
        string host = HostKey(c);
        var gate = HostGate(host);
        await _parallelClock.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        ControlSession? s = null;
        _recentProbes.TryRemove(c.Id, out _);   // işlem saati değiştirebilir: önceki ölçüm artık "önce" ölçümü sayılmaz
        _decided.TryRemove(c.Id, out _);        // Revizyon 99: eşitleme sonrası karar yeniden ölçümle kurulur
        try
        {
            (s, _) = await AcquireControlAsync(c, ct).ConfigureAwait(false);
            var result = await action(s.Client).ConfigureAwait(false);
            ReleaseControl(host, s);
            s = null;
            return result;
        }
        finally
        {
            if (s is not null) await DropControlAsync(host, s).ConfigureAwait(false);
            gate.Release();
            _parallelClock.Release();
        }
    }

    /// <summary>Eşitleme için referans: hassas yenileme (en kısa gidiş-dönüşlü 4 SNTP sorgusu); olmazsa geçerli önceki ölçüm; o da yoksa null.</summary>
    private async Task<ReferenceSample?> RefreshReferenceForSyncAsync(CancellationToken ct)
    {
        if (Reference() is not { } clock) return null;
        try
        {
            await clock.RefreshPreciseAsync(4, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            warn("Revizyon 65: referans saat yenilemesi zaman aşımına uğradı; geçerli önceki ölçüm (varsa) kullanılacak.");
        }
        return clock.Current;
    }

    /// <summary>Kontrol bağlantısını reader ile aynı alt ağdaki yerel adresten açar (Wi-Fi'ye sapmasın). Windows ağ ayarı değiştirilmez.</summary>
    private async Task<(IpicoControlClient Client, string Interface)> OpenControlAsync(ClockTarget c, CancellationToken ct)
    {
        var target = IPAddress.Parse(c.Host.Trim());
        var same = LocalRoute.SameSubnet(LocalAddresses(), target);
        var local = same.FirstOrDefault()?.Address;
        string iface = ReaderClockProbe.Describe(local, same);
        try
        {
            var client = await IpicoControlClient.ConnectAsync(target.ToString(), PortOf(c), local, TimeSpan.FromSeconds(4), ct).ConfigureAwait(false);
            return (client, iface);
        }
        catch (Exception ex) when (ex is SocketException or TimeoutException or IOException)
        {
            throw new IOException($"Reader kontrol portuna ({target}:{PortOf(c)}) ulaşılamadı — yerel arayüz: {iface}. {ex.Message} " +
                                  "Reader açık mı, Ethernet kablosu takılı mı, IP adresi doğru mu? (Windows ağ ayarları değiştirilmedi.)", ex);
        }
    }

    /// <summary>Doğrudan ölçümün referansa göre raporu (Revizyon 54 hesabı; belirsizlik = ölçüm aralığı + referans).</summary>
    /// <remarks>
    /// Revizyon 100 (kök neden, gerçek kayıtlarla): ölçüm kontrol bağlantısının TEKDÜZE zaman çizgisine (bağlantı açılışındaki Windows saati +
    /// Stopwatch) göredir; NTP farkı ise NTP ölçümü anındaki Windows saatine göre. Bağlantı saatlerce açık kaldığında Windows saati (w32time
    /// düzeltmeleri) bu çizgiden kayar ve fark, NTP yenilenene / bağlantı yeniden açılana kadar testere dişi gibi büyüyüp birden düşer. Artık iki
    /// ölçüm de aynı tekdüze çizgide karşılaştırılır (<see cref="ReferenceTimeline.TimelineMinusReference"/>) ve NTP ölçümünün yaşından gelen
    /// belirsizlik (<see cref="ReferenceTimeline.AgeUncertainty"/>) ± değerine EKLENİR — gizlenmez, tolerans artırılmaz.
    /// </remarks>
    public ReaderClockReport ReportFor(DirectClockMeasurement m)
    {
        var utc = DateTime.UtcNow;
        var local = TimeZoneInfo.Local.GetUtcOffset(utc);
        var reference = Reference()?.Current;
        var readerMinusPcUtc = m.ReaderMinusPcUtc;
        var extra = TimeSpan.Zero;
        if (reference is not null)
        {
            if (reference.MonoTimestamp != 0 && m.TimelineBaseTimestamp != 0)
                readerMinusPcUtc = m.ReaderMinusPcUtc + ReferenceTimeline.TimelineMinusReference(reference, m.TimelineBaseUtc, m.TimelineBaseTimestamp) - reference.PcOffset;
            extra = ReferenceTimeline.AgeUncertainty(reference, Stopwatch.GetTimestamp(), utc);
        }
        return ReaderClockMath.Compute(readerMinusPcUtc - local, m.Queries, reference,
            Reference()?.StatusText ?? "Referans saat kaynağı yok (NTP ölçümü yapılmadı).", local, Zone().GetUtcOffset(utc), Tolerance(), utc,
            readerUncertainty: m.HalfWidth + extra, direct: true);
    }

    private static string Short(string s)
    {
        s = s.Replace("\r", " ").Replace("\n", " ").Trim();
        return s.Length == 0 ? "(boş)" : s.Length > 300 ? s[..300] + "…" : s;
    }
}
