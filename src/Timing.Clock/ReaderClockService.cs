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
    /// <summary>
    /// Revizyon 101: reader (host:kontrol portu) başına TEK komut sırası — SÜREÇ GENELİNDE (statik). Aynı süreçteki bütün bileşenler (otomatik
    /// saat denetimi, Zamanı Eşitle, uzaktan komut, Dashboard görünümü, karşılaştırma araçları) aynı fiziksel reader'ın 9999 portuna aynı anda komut
    /// yazamaz; reader yanıtları bütün açık bağlantılara yazdığından eşzamanlı komut yanıtları karıştırır.
    /// </summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> HostGates = new();
    private readonly SemaphoreSlim _parallelClock = new(MaxParallelClockOperations, MaxParallelClockOperations);
    private readonly ConcurrentDictionary<string, (string Help, bool ListsDate, long Stamp)> _helpCache = new();
    private readonly ConcurrentDictionary<string, TimeSpan> _applyDelays = new();

    /// <summary>Son doğrudan ölçüm (aynı kontrol bağlantısında; Eşitle'de "önce" ölçümü olarak yeniden kullanılabilir). Saat değişebilecek her işlemde silinir.</summary>
    private readonly ConcurrentDictionary<int, (ReaderClockProbeSession Probe, ControlSession Session, long Stamp)> _recentProbes = new();

    /// <summary>Tanılama / test: açık kontrol bağlantısı sayısı.</summary>
    public int OpenControlSessionCount
    {
        get { lock (_sessionLock) return _controlSessions.Count; }
    }

    /// <summary>Revizyon 106: "başka program bağlı" uyarısı son görülmeden bu süre sonra kalkar.</summary>
    public static readonly TimeSpan ForeignActivityWindow = TimeSpan.FromMinutes(10);

    /// <summary>Revizyon 106: aynı reader için uyarı günlüğe en çok bu aralıkla yeniden yazılır (sayaç her zaman güncellenir).</summary>
    public static readonly TimeSpan ForeignLogInterval = TimeSpan.FromMinutes(5);

    public const string ForeignActivityText = "Bu reader'ın kontrol portuna (saat) başka bir program da bağlı ve sorgu yapıyor (ör. iPicoWiz, IPICO Dashboard ya da " +
        "başka bir YBT / Agent). Bu sırada YBT'nin saat ölçümleri reddedilebilir; diğer program reader saatini değiştirebilir ya da reader hafızasını " +
        "temizleyebilir. Yarış sırasında diğer programı kapatın.";

    private readonly ConcurrentDictionary<string, ForeignControlActivity> _foreign = new();

    /// <summary>
    /// Revizyon 106: reader'ın kontrol portunda BAŞKA bir bağlantının sorgusuna verilmiş saat yanıtı görüldü (<see cref="IpicoControlClient.ForeignReplies"/>;
    /// kendi geç yanıtlarımız sayılmaz). Reader'a hiçbir şey gönderilmez; yalnızca kayıt + günlük. Renk standardına KARIŞMAZ.
    /// </summary>
    private void NoteForeign(string name, string host, int count)
    {
        var now = DateTime.UtcNow;
        bool log = false;
        _foreign.AddOrUpdate(host,
            _ =>
            {
                log = true;
                return new ForeignControlActivity(now, now, count, now);
            },
            (_, old) =>
            {
                bool fresh = now - old.LastSeenUtc > ForeignActivityWindow;
                log = fresh || now - old.LastLoggedUtc >= ForeignLogInterval;
                return new ForeignControlActivity(fresh ? now : old.FirstSeenUtc, now, fresh ? count : old.Replies + count, log ? now : old.LastLoggedUtc);
            });
        if (log) warn($"Revizyon 106: BAŞKA PROGRAM: {name} ({host}) — kontrol portunda YBT'nin istemediği {count} saat yanıtı görüldü. {ForeignActivityText}");
    }

    /// <summary>Revizyon 106: son <see cref="ForeignActivityWindow"/> içinde başka programın kontrol portu etkinliği (yoksa null). Yalnızca okur.</summary>
    public ForeignControlActivity? ForeignActivityOf(ClockTarget c) =>
        _foreign.TryGetValue(HostKey(c), out var a) && DateTime.UtcNow - a.LastSeenUtc <= ForeignActivityWindow ? a : null;

    /// <summary>Revizyon 98: hedefin kontrol portu — reader'a özel değer (1–65535) varsa o, yoksa genel <see cref="ControlPort"/>.</summary>
    public int PortOf(ClockTarget c) => c.ControlPort is int p and >= 1 and <= 65535 ? p : ControlPort;

    private string HostKey(ClockTarget c) => $"{c.Host.Trim()}:{PortOf(c)}";

    private static SemaphoreSlim HostGate(string host) => HostGates.GetOrAdd(host, _ => new SemaphoreSlim(1, 1));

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
        client.DrainAvailable();   // karşılama metni / bağlantı öncesi kalıntı: başka program sayılmaz
        var who = (c.Name, Host: host);
        client.ForeignRepliesSeen += n => NoteForeign(who.Name, who.Host, n);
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

    /// <summary>Revizyon 101: saat komutlarını LİSTELEMEYEN (ama geçici hata da olmayan) help yanıtı bu süre sonra yeniden sorulur.</summary>
    public static readonly TimeSpan NegativeHelpRetry = TimeSpan.FromMinutes(5);

    /// <summary>Revizyon 101: geçici "meşgul" yanıtında (<see cref="ReaderBusyException"/>) en çok bu beklemelerle yeniden denenir (3 deneme).</summary>
    public static IReadOnlyList<TimeSpan> BusyRetryDelays { get; set; } =
        [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    /// <summary>
    /// "help" yanıtı — Revizyon 101: YALNIZCA doğrulanmış yetenek kalıcı önbelleğe alınır (getdate + setdate listelendi; aynı reader + yerel arayüz
    /// = aynı cihaz / firmware yanıtı). Listelemeyen yanıt <see cref="NegativeHelpRetry"/> süre tutulur; geçici "meşgul" yanıtı
    /// (<see cref="IpicoControlProtocol.IsTransientServiceReply"/>) HİÇ tutulmaz — <see cref="ReaderBusyException"/> fırlatılır. Kök neden (2026-12-15):
    /// reader yeniden başlarken gelen "Sorry, perl server down" yanıtı help önbelleğine yazılıyor, sonraki bütün Eşitle'ler help göndermeden
    /// "setdate listelenmiyor" diye reddediliyordu. Bool: bu çağrıda help gönderildi.
    /// </summary>
    private async Task<(string Help, bool Sent)> HelpForAsync(ControlSession s, CancellationToken ct)
    {
        if (_helpCache.TryGetValue(s.Key, out var cached) && (cached.ListsDate || Stopwatch.GetElapsedTime(cached.Stamp) < NegativeHelpRetry))
            return (cached.Help, false);
        string help = await s.Client.HelpAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
        if (IpicoControlProtocol.IsTransientServiceReply(help))
        {
            _helpCache.TryRemove(s.Key, out _);
            throw new ReaderBusyException($"{s.Key}: help yanıtı geçici hata: {Short(help)}");
        }
        if (help.Trim().Length > 0) _helpCache[s.Key] = (help, IpicoControlProtocol.HelpListsDateCommands(help), Stopwatch.GetTimestamp());
        return (help, true);
    }

    /// <summary>Revizyon 101: geçici hata sonrası bağlantı güvenle kapatılır (sonraki deneme yeni bağlantı açar); veri portuna dokunulmaz.</summary>
    private async Task BusyBackoffAsync(ClockTarget c, string host, ControlSession? s, int attempt, string what, string message, CancellationToken ct)
    {
        var delay = BusyRetryDelays[Math.Min(attempt, BusyRetryDelays.Count - 1)];
        warn($"Revizyon 101: {c.Name} {what}: reader kontrol servisi geçici olarak hazır değil ({message}) — kontrol bağlantısı yeniden kurulacak, " +
             $"{delay.TotalMilliseconds:0} ms sonra yeniden denenecek ({attempt + 1}/{BusyRetryDelays.Count}). Chip veri bağlantısına dokunulmadı.");
        if (s is not null) await DropControlAsync(host, s).ConfigureAwait(false);
        await Task.Delay(delay, ct).ConfigureAwait(false);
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

    /// <summary>
    /// Revizyon 103 / 107: IP-X Get-Date çerçevesine bu kadar YANITSIZ kalan reader'a bu program çalıştığı sürece IP-X Get-Date bir daha GÖNDERİLMEZ.
    /// Revizyon 107 (kök neden, gerçek günlük 14–16.12.2026): Finish R01 bu çerçeveye 36 denemenin HİÇBİRİNDE yanıt vermedi (aynı bağlantıda metin
    /// getdate 2.253 ölçümde yanıtlandı); "1 sn içinde yanıt vermedi" uyarısı bu 10 dakikalık yeniden denemeydi. iPicoWiz IP-X'i hiç kullanmaz.
    /// Desteklenmeyen isteğe bağlı çerçeve bir kez denenir; sonuç saat denetiminin HATASI değil, yöntem bilgisidir (ölçüm getdate ile sürer).
    /// </summary>
    public const int IpxMaxUnanswered = 1;

    private readonly ConcurrentDictionary<string, bool> _ipxSetIneffective = new();

    /// <summary>Revizyon 107: IP-X Get-Date'e hiç yanıt vermeyen (zaman aşımı; "unknown command" ile REDDETMEYEN) bağlantılar.</summary>
    private readonly ConcurrentDictionary<string, bool> _ipxSilent = new();

    /// <summary>Revizyon 107: IP-X Get-Date yanıtsız kaldı, bağlantının sağlam olduğu (metin getdate) henüz kanıtlanmadı.</summary>
    private readonly ConcurrentDictionary<string, string> _ipxPending = new();

    private readonly ConcurrentDictionary<string, byte> _capabilityNoted = new();

    /// <summary>
    /// Revizyon 107: reader başına KALICI haberleşme yöntemi kaydı (YBT.exe ve Agent kendi dosyasını verir; varsayılan yalnızca bellek). Kök neden:
    /// Revizyon 103 sayacı bellekteydi, program / yarış her açıldığında desteklenmeyen çerçeve yeniden gönderiliyordu.
    /// </summary>
    public ReaderCapabilityStore Capabilities { get; set; } = ReaderCapabilityStore.InMemory();

    /// <summary>Revizyon 107: aynı bağlantıda metin getdate yanıtlandı → bekleyen IP-X yanıtsızlığı protokol kararı olarak kaydedilir.</summary>
    private void ConfirmIpxSilent(ClockTarget c, ControlSession s, string help)
    {
        if (!_ipxPending.TryRemove(s.Key, out var why)) return;
        _ipxSilent[s.Key] = true;
        int unanswered = _ipxUnanswered.AddOrUpdate(s.Key, 1, (_, n) => n + 1);
        string evidence = $"ab00000222 yanıtsız ({why.Trim()}), aynı bağlantıda getdate yanıtlandı";
        Capabilities.Set(HostKey(c), help, old => new ReaderCapability(ReaderCapabilityStore.Digest(help), IpxCapability.GetDateSilent,
            old?.IpxSetDate ?? IpxSetResult.Unknown, DateTime.UtcNow, evidence), DateTime.UtcNow);
        _capabilityNoted.TryAdd(HostKey(c), 0);
        // Revizyon 107: isteğe bağlı yöntem denemesi — saat okunamadı uyarısı DEĞİL (aynı ölçüm getdate ile sürdü); tek satır bilgi.
        info($"Revizyon 107: {c.Name} IP-X Get-Date (ab00000222) çerçevesini yanıtlamadı; aynı bağlantıda metin getdate yanıtlandı — bu reader'da " +
             $"desteklenmiyor (kalıcı kaydedildi{(Capabilities.Path is { } p ? ": " + p : "")}; help değişince ya da 30 gün sonra yeniden doğrulanır). " +
             "Saat ölçümü metin getdate ile (iPicoWiz yöntemi)." + (unanswered > 1 ? $" ({unanswered}. kanıt)" : ""));
    }

    /// <summary>Revizyon 107: IP-X yanıtsızlığından sonra metin getdate de başarısız — bağlantı sorunu; protokol kararı VERİLMEZ.</summary>
    private void AbandonIpxProbe(ClockTarget c, ControlSession? s)
    {
        if (s is null || !_ipxPending.TryRemove(s.Key, out _)) return;
        _ipxSupport.TryRemove(s.Key, out _);
        info($"Revizyon 107: {c.Name} IP-X Get-Date yanıtsız kaldı ama metin getdate de yanıt vermedi — bağlantı sorunu; protokol uyumsuzluğu sayılmadı, kayıt yazılmadı.");
    }

    /// <summary>
    /// Revizyon 107: IP-X Get-Date'i yanıtlamayan (help'te saat komutları listelenen) reader'da saat ayarı Dashboard'un Elite yöntemiyle — tek IP-X
    /// Set-Date çerçevesi — gönderilir, doğrulama getdate ile. Çerçeve saati değiştirmezse o reader için bu program boyunca metin setdate kullanılır.
    /// </summary>
    public bool PreferIpxSet { get; set; } = true;

    /// <summary>Revizyon 107: bu reader'da IP-X Set-Date'in etkisiz olduğu görüldü mü.</summary>
    public bool IpxSetIneffectiveFor(ClockTarget c) => _ipxSetIneffective.Keys.Any(k => k.StartsWith(HostKey(c) + "|", StringComparison.Ordinal));

    /// <summary>IP-X yeniden deneme aralığı (varsayılan <see cref="IpxRetryAfter"/>; testte kısaltılır).</summary>
    public TimeSpan IpxRetryInterval { get; set; } = IpxRetryAfter;

    private readonly ConcurrentDictionary<string, int> _ipxUnanswered = new();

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
    private async Task<bool> IpxUsableAsync(ClockTarget c, ControlSession s, string help, CancellationToken ct)
    {
        if (!PreferIpx) return false;
        // Revizyon 107: kalıcı kayıt (aynı help, 30 gün) bu reader'ın IP-X Get-Date'e yanıt vermediğini KANITLADIYSA çerçeve yeniden GÖNDERİLMEZ.
        if (Capabilities.Get(HostKey(c), help, DateTime.UtcNow) is { IpxGetDate: IpxCapability.GetDateSilent or IpxCapability.GetDateRejected } known0)
        {
            _ipxSupport[s.Key] = (false, Stopwatch.GetTimestamp());
            if (known0.IpxGetDate == IpxCapability.GetDateSilent) _ipxSilent[s.Key] = true;
            if (_capabilityNoted.TryAdd(HostKey(c), 0))
                info($"Revizyon 107: {c.Name} IP-X Get-Date desteklenmiyor (kalıcı kayıt {known0.DecidedUtc.ToLocalTime():dd.MM.yyyy HH:mm}, {known0.Evidence}) — " +
                     "çerçeve gönderilmiyor, saat ölçümü metin getdate ile.");
            return false;
        }
        if (_ipxSupport.TryGetValue(s.Key, out var known) && (known.Usable || Stopwatch.GetElapsedTime(known.Stamp) < IpxRetryInterval
                                                               || _ipxUnanswered.GetValueOrDefault(s.Key) >= IpxMaxUnanswered)) return known.Usable;
        var ipx = new ReaderClockProbeSession(s.Client, ipx: true);
        try
        {
            await ipx.TransitionAsync(null, TimeSpan.Zero, ct).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            // Revizyon 107: yanıtsızlık TEK BAŞINA protokol kararı değildir (bağlantı da kopmuş olabilir). Karar, aynı bağlantıda metin getdate
            // yanıtlanınca (ConfirmIpxSilent) verilir ve kalıcı yazılır; getdate de başarısızsa karar VERİLMEZ (AbandonIpxProbe).
            _ipxSupport[s.Key] = (false, Stopwatch.GetTimestamp());
            _ipxPending[s.Key] = ex.Message;
            await s.Client.SettleAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
            return false;
        }
        catch (NotSupportedException ex)
        {
            // Reader YANIT verdi ama IP-X değil (ör. "unknown command"): bağlantı sağlam, açık ret.
            _ipxSupport[s.Key] = (false, Stopwatch.GetTimestamp());
            int unanswered = _ipxUnanswered.AddOrUpdate(s.Key, 1, (_, n) => n + 1);
            _ipxSilent.TryRemove(s.Key, out _);
            await s.Client.SettleAsync(TimeSpan.FromMilliseconds(300), ct).ConfigureAwait(false);
            // Revizyon 107: isteğe bağlı yöntem denemesi — saat okunamadı uyarısı DEĞİL (aynı ölçüm getdate ile sürer); tek satır bilgi.
            Capabilities.Set(HostKey(c), help, old => new ReaderCapability(ReaderCapabilityStore.Digest(help), IpxCapability.GetDateRejected,
                old?.IpxSetDate ?? IpxSetResult.Unknown, DateTime.UtcNow, "ab00000222 reddedildi: " + ex.Message), DateTime.UtcNow);
            _capabilityNoted.TryAdd(HostKey(c), 0);
            info($"Revizyon 107: {c.Name} IP-X Get-Date (ab00000222) çerçevesini REDDETTİ ({ex.Message}) — bu reader'da desteklenmiyor (kalıcı kaydedildi); " +
                 "saat ölçümü metin getdate ile (iPicoWiz yöntemi)." + (unanswered > 1 ? $" ({unanswered}. kanıt)" : ""));
            return false;
        }
        var text = new ReaderClockProbeSession(s.Client);
        await text.TransitionAsync(null, ipx.MinRoundTrip, ct).ConfigureAwait(false);
        var (a, b) = (ipx.Bounds!.Value, text.Bounds!.Value);
        long slack = TimeSpan.FromMilliseconds(5).Ticks;   // iki ölçüm arasındaki ~1 sn'lik reader / sayaç sapması payı
        bool agree = a.Lo <= b.Hi + slack && b.Lo <= a.Hi + slack;
        _ipxSupport[s.Key] = (agree, Stopwatch.GetTimestamp());
        _ipxUnanswered.TryRemove(s.Key, out _);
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
        var first = await MeasureOnceAsync(c, ct, finalAttempt: false).ConfigureAwait(false);
        if (!first.Ok)
        {
            // Revizyon 107: kontrollü yeniden deneme — yeni bağlantıyla, kısa bekleme sonrası. Başka programın sorgusu çakıştıysa (yanıtlar bütün
            // bağlantılara yazılır) rastgele 1,5–4 sn beklenir: aynı aralıkla sorgulayan iki program (ör. YBT ve Agent) üst üste çakışmaz.
            var wait = first.ForeignActivity ? TimeSpan.FromMilliseconds(1500 + Random.Shared.Next(2500)) : MeasureRetryDelay;
            await Task.Delay(wait, ct).ConfigureAwait(false);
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
    public Task<ReaderControlReport> MeasureOnceAsync(ClockTarget c, CancellationToken ct = default) => MeasureOnceAsync(c, ct, finalAttempt: true);

    /// <summary>Revizyon 107: ilk ölçüm başarısız olunca yeniden denemeden önceki bekleme.</summary>
    public static readonly TimeSpan MeasureRetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>Revizyon 107: zaman aşımından sonra kendi yanıtımızın geç gelip gelmediği en çok bu süre beklenir (kanıt; reader'a yazılmaz).</summary>
    public static readonly TimeSpan LateReplyProbe = TimeSpan.FromSeconds(3);

    /// <param name="finalAttempt">false ise başarısızlık uyarı DEĞİL bilgi olarak yazılır (kontrollü yeniden deneme izler); ikinci başarısızlık uyarıdır.</param>
    private async Task<ReaderControlReport> MeasureOnceAsync(ClockTarget c, CancellationToken ct, bool finalAttempt)
    {
        string endpoint = $"{c.Host.Trim()}:{PortOf(c)}";
        string host = HostKey(c);
        var gate = HostGate(host);
        await _parallelClock.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        ControlSession? s = null;
        try
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return await MeasureCoreAsync(c, endpoint, host, x => s = x, ct).ConfigureAwait(false);
                }
                catch (ReaderBusyException ex) when (attempt < BusyRetryDelays.Count)
                {
                    await BusyBackoffAsync(c, host, s, attempt, "saat ölçümü", ex.Message, ct).ConfigureAwait(false);
                    s = null;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or InvalidDataException)
        {
            // Revizyon 107: zaman aşımında kendi yanıtımızın geç gelip gelmediği ölçülür (neden 1 sn'de gelmedi: reader geç mi yanıtladı, hiç mi yanıtlamadı?).
            string late = "";
            if (ex is TimeoutException && s is { } open && open.Client.IsAlive)
            {
                try
                {
                    var delay = await open.Client.AwaitLateReplyAsync(LateReplyProbe, ct).ConfigureAwait(false);
                    late = delay is { } d ? $" Yanıt GEÇ geldi: gönderimden {d.TotalMilliseconds:0} ms sonra." : $" Yanıt {LateReplyProbe.TotalSeconds:0} sn içinde de gelmedi.";
                }
                catch (Exception lx) when (lx is IOException or ObjectDisposedException or SocketException)
                {
                    late = " Geç yanıt beklenirken bağlantı kapandı.";
                }
            }
            bool foreign = s is not null && s.Client.ForeignReplies > 0 && ForeignActivityOf(c) is not null;
            string kind = ex switch
            {
                TimeoutException => "SORGU YANITSIZ",
                InvalidDataException when foreign => "BAŞKA PROGRAM ÇAKIŞMASI",
                InvalidDataException => "YANIT GEÇERSİZ",
                ReaderBusyException => "KONTROL SERVİSİ MEŞGUL",
                _ => "BAĞLANTI HATASI",
            };
            string msg = $"Reader saati okunamadı ({c.Name}, {endpoint}): {ex.Message}{late}";
            if (finalAttempt) warn($"Revizyon 65: {msg} [{kind}; saat farkı DEĞİL — karar \"doğrulanamadı\"]");
            else info($"Revizyon 107: {c.Name} saat sorgusu başarısız [{kind}]: {ex.Message}{late} — kontrollü yeniden deneme yapılacak (saat farkı değil).");
            AbandonIpxProbe(c, s);
            string transcript = s?.Client.Transcript.ToString() ?? "";
            if (s is not null) await DropControlAsync(host, s).ConfigureAwait(false);
            return new ReaderControlReport(false, msg, null, transcript, false, endpoint, s?.Interface ?? "") { ForeignActivity = foreign };
        }
        finally
        {
            gate.Release();
            _parallelClock.Release();
        }
    }

    private async Task<ReaderControlReport> MeasureCoreAsync(ClockTarget c, string endpoint, string host, Action<ControlSession> opened, CancellationToken ct)
    {
        {
            var (s, _) = await AcquireControlAsync(c, ct).ConfigureAwait(false);
            opened(s);
            var (help, _) = await HelpForAsync(s, ct).ConfigureAwait(false);
            bool ipx = await IpxUsableAsync(c, s, help, ct).ConfigureAwait(false);
            var probe = new ReaderClockProbeSession(s.Client, ipx);
            await probe.TransitionAsync(PriorFor(c.Id), RoundTripHint(c.Id), ct).ConfigureAwait(false);
            if (!ipx) ConfirmIpxSilent(c, s, help);
            var m = Remember(c, probe, s, endpoint);
            _recentProbes[c.Id] = (probe, s, Stopwatch.GetTimestamp());
            string msg = $"Reader saati doğrudan ölçüldü ({(ipx ? "IP-X Get-Date" : "getdate")}): {c.Name} {endpoint}, yerel arayüz {s.Interface}; son yanıt \"{m.LastReply}\"; " +
                         $"reader − bilgisayar UTC {ReferenceClock.Ms(m.ReaderMinusPcUtc)} ±{m.HalfWidth.TotalMilliseconds:0} ms, " +
                         $"{(ipx ? "IP-X" : "getdate")} gidiş-dönüşü {m.RoundTrip.TotalMilliseconds:0} ms (ağ {s.Client.ConnectDuration.TotalMilliseconds:0.0} ms), {m.Queries} sorgu.";
            info("Revizyon 65: " + msg);
            ReleaseControl(host, s);
            return new ReaderControlReport(true, msg, m, help, IpicoControlProtocol.HelpListsDateCommands(help), endpoint, s.Interface);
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
            ControlSession session = null!;
            bool reused = false;
            string help = "";
            ReaderClockSyncOutcome o = null!;
            bool ipx = false;
            bool ipxSet = false;
            ReaderClockProbeSession? recent = null;
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    (s, reused) = await AcquireControlAsync(c, ct).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    await referenceTask.ConfigureAwait(false);
                    return Fail(ex.Message);
                }
                session = s;
                try
                {
                    // Revizyon 101: help YALNIZCA doğrulanmış yetenek önbellekte yoksa gönderilir (her Eşitle'de değil).
                    var (h, helpSent) = await HelpForAsync(session, ct).ConfigureAwait(false);
                    help = h;
                    if (helpSent) commands.Add(IpicoControlProtocol.HelpCommand);
                    ipx = IpicoControlProtocol.HelpListsDateCommands(help) && await IpxUsableAsync(c, session, help, ct).ConfigureAwait(false);
                    ipxSet = !ipx && PreferIpx && PreferIpxSet && IpicoControlProtocol.HelpListsDateCommands(help) && (_ipxSilent.ContainsKey(session.Key) || _ipxPending.ContainsKey(session.Key)) && !_ipxSetIneffective.ContainsKey(session.Key)
                             && Capabilities.Get(HostKey(c), help, DateTime.UtcNow)?.IpxSetDate != IpxSetResult.Ineffective;   // yalnızca Get-Date'e SESSİZ kalan reader (reddeden / tutarsız değil)
                }
                catch (ReaderBusyException ex) when (attempt < BusyRetryDelays.Count)
                {
                    replies.Add(ex.Message);
                    await BusyBackoffAsync(c, host, s, attempt, "Zamanı Eşitle (help / yöntem denetimi)", ex.Message, ct).ConfigureAwait(false);
                    s = null;
                    continue;
                }
                catch (ReaderBusyException ex)
                {
                    await referenceTask.ConfigureAwait(false);
                    await DropControlAsync(host, s).ConfigureAwait(false);
                    s = null;
                    return Fail($"Reader kontrol servisi {BusyRetryDelays.Count + 1} denemede de geçici olarak hazır değildi ({ex.Message}); " +
                                "setdate GÖNDERİLMEDİ. Bu kalıcı bir firmware uyumsuzluğu DEĞİLDİR — kısa süre sonra yeniden deneyin.");
                }
                // Revizyon 101: yetenek doğrulanmadan (help getdate + setdate listelemeden) saat ayarı GÖNDERİLMEZ.
                if (!IpicoControlProtocol.HelpListsDateCommands(help))
                {
                    await referenceTask.ConfigureAwait(false);
                    ReleaseControl(host, s);
                    return Fail("Reader'ın \"help\" yanıtı getdate / setdate komutlarını listelemiyor; bu cihaz / firmware ile belgelenmiş saat komutu doğrulanamadı, " +
                                "setdate GÖNDERİLMEDİ. Yanıt: " + Short(help));
                }
                recent = null;
                TimeSpan recentAge = TimeSpan.MaxValue;
                if (attempt == 0 && _recentProbes.TryRemove(c.Id, out var rp) && ReferenceEquals(rp.Session, session))
                {
                    recent = rp.Probe;
                    recentAge = Stopwatch.GetElapsedTime(rp.Stamp);
                }
                o = await ReaderClockSynchronizer.SyncAsync(s.Client, referenceTask, usePcReference, Zone().GetUtcOffset(DateTime.UtcNow),
                    LearnedApplyDelay(c), PriorFor(c.Id), RoundTripHint(c.Id), ReaderClockSyncPolicy.For(Tolerance()), ct, recent, recentAge, ipx, ipxSet).ConfigureAwait(false);
                if (o.Before is { Samples.Count: > 0 }) ConfirmIpxSilent(c, session, help);
                else AbandonIpxProbe(c, session);
                commands.AddRange(o.Commands);
                replies.AddRange(o.Replies);
                if (o.Busy && attempt < BusyRetryDelays.Count)
                {
                    // Geçici yanıt: komut uygulanmamış sayılır; eşitleme baştan (önce ölçüm) yeniden yapılır — saat yalnızca gerekiyorsa ayarlanır.
                    await BusyBackoffAsync(c, host, s, attempt, "Zamanı Eşitle", o.Failure ?? "", ct).ConfigureAwait(false);
                    s = null;
                    continue;
                }
                break;
            }
            if (o.Failure is null && (o.After ?? o.Before) is { Bounds: not null } last && !ReferenceEquals(last, recent))
                _recentProbes[c.Id] = (last, session, Stopwatch.GetTimestamp());
            ReaderControlReport? Report(ReaderClockProbeSession? p) =>
                p is { Bounds: not null } && p.Samples.Count > 0
                    ? new ReaderControlReport(true, "", Remember(c, p, session, endpoint), help, true, endpoint, session.Interface)
                    : null;
            var before = Report(o.Before);
            var after = o.After is not null ? Report(o.After) : null;
            if (o.ApplyDelayMeasured is { } measured) _applyDelays[c.Host.Trim()] = measured;
            if (o.IpxSet)
            {
                var setResult = o.IpxSetIneffective ? IpxSetResult.Ineffective : o.Verified ? IpxSetResult.Effective : IpxSetResult.Unknown;
                if (setResult != IpxSetResult.Unknown)
                {
                    string h = help;
                    Capabilities.Set(HostKey(c), h, old => (old ?? new ReaderCapability(ReaderCapabilityStore.Digest(h), IpxCapability.Unknown, IpxSetResult.Unknown,
                        DateTime.UtcNow, "")) with { IpxSetDate = setResult, DecidedUtc = DateTime.UtcNow,
                        Evidence = ((old?.Evidence ?? "") + $"; IP-X Set-Date {(setResult == IpxSetResult.Effective ? "getdate ile doğrulandı" : "etkisiz")}").TrimStart(';', ' ') },
                        DateTime.UtcNow);
                }
            }
            if (o.IpxSetIneffective)
            {
                _ipxSetIneffective[session.Key] = true;
                info($"Revizyon 107: {c.Name} IP-X Set-Date (ab000701…) gönderildi, reader onay vermedi ve getdate ölçümünde saat DEĞİŞMEMİŞTİ — bu reader'da " +
                     "çerçeve etkisiz; aynı eşitlemede belgelenmiş metin setdate kullanıldı ve bu program boyunca setdate kullanılacak.");
            }
            else if (o.IpxSet && o.Changed)
            {
                info($"Revizyon 107: {c.Name} saati IPICO Dashboard Elite yöntemiyle ayarlandı (tek IP-X Set-Date, {(o.AckReceived ? "reader onayı alındı" : "reader onayı GELMEDİ")}; " +
                     "doğrulama getdate yeniden ölçümüyle). Reader'ın iki kısa bip sesi bu çerçeveye firmware'in kendi tepkisi olabilir — YBT ayrı ses komutu göndermez; " +
                     "bip gerçek cihazda DOĞRULANMADI.");
            }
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
                             $"; yöntem {ReaderClockSynchronizer.ProtocolTextFor(o)}" +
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
                ReaderClockSynchronizer.ProtocolTextFor(o));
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

/// <summary>Revizyon 106: reader kontrol portunda başka programın etkinliği (ilk / son görülme UTC, yanıt sayısı).</summary>
public sealed record ForeignControlActivity(DateTime FirstSeenUtc, DateTime LastSeenUtc, int Replies, DateTime LastLoggedUtc)
{
    public string Text => $"BAŞKA PROGRAM BAĞLI OLABİLİR — son görülme {LastSeenUtc.ToLocalTime():HH:mm:ss} ({Replies} yanıt). {ReaderClockService.ForeignActivityText}";
}
