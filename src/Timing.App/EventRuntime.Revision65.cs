using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Timing.Protocol;
using Timing.Racing;
using Timing.Reader;

namespace Timing.App;

/// <summary>
/// Revizyon 65: hızlı ve yüksek hassasiyetli reader saat ölçümü / eşitlemesi. Kontrol bağlantısı (9999) reader başına açık tutulur ve
/// <see cref="ControlIdleClose"/> boşta kalınca kapanır; "help" ile doğrulanan özellik aynı bağlantı ayarında (IP, port, yerel arayüz) yeniden
/// sorulmaz; setdate işleme gecikmesi her eşitlemede ÖLÇÜLÜR ve sonraki eşitlemede kullanılır. Farklı reader'lar bağımsız kilitlerle, en çok
/// <see cref="MaxParallelClockOperations"/> tanesi aynı anda çalışır. Ham chip veri bağlantısına dokunulmaz.
/// </summary>
public sealed partial class EventRuntime
{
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

    private string HostKey(ReaderConfig c) => $"{c.Host.Trim()}:{IpicoControlPort}";

    private SemaphoreSlim HostGate(string host) => _hostGates.GetOrAdd(host, _ => new SemaphoreSlim(1, 1));

    /// <summary>Açık ve canlı bağlantıyı yeniden kullanır; ayar değiştiyse / kapandıysa / uzun süre boştaysa yenisini açar.</summary>
    private async Task<(ControlSession Session, bool Reused)> AcquireControlAsync(ReaderConfig c, CancellationToken ct)
    {
        var target = IPAddress.Parse(c.Host.Trim());
        var local = LocalRoute.SameSubnet(LocalAddresses(), target).FirstOrDefault()?.Address;
        string key = $"{target}:{IpicoControlPort}|{local}";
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
            await Task.Delay(ControlIdleClose, _cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;   // yarış kapanıyor: bağlantıları DisposeAsync kapatır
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

    private async Task CloseControlSessionsAsync()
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

    /// <summary>Bu reader için önceki eşitlemelerde ölçülen setdate işleme gecikmesi (bellekte; yoksa yarış kayıtlarındaki son değer).</summary>
    public TimeSpan? LearnedApplyDelay(ReaderConfig c)
    {
        string host = c.Host.Trim();
        if (_applyDelays.TryGetValue(host, out var d)) return d;
        if (Db.GetSetting(ClockOperationsKey) is not { Length: > 0 } json) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.EnumerateArray().Reverse())
            {
                if (e.TryGetProperty("Host", out var h) && h.GetString()?.Trim() == host &&
                    e.TryGetProperty("ApplyDelayMs", out var a) && a.ValueKind == JsonValueKind.Number)
                {
                    var v = TimeSpan.FromMilliseconds(a.GetDouble());
                    _applyDelays[host] = v;
                    return v;
                }
            }
        }
        catch (JsonException ex)
        {
            _log.Error("Saat işlemi kaydı okunamadı (reader_clock_operations_r63); ölçülmüş işleme gecikmesi kullanılmadı.", ex);
        }
        return null;
    }

    private DirectClockMeasurement Remember(ReaderConfig c, ReaderClockProbeSession p, ControlSession s, string endpoint)
    {
        var last = p.Samples[^1];
        var m = new DirectClockMeasurement(c.Id, last.ReceivedUtc, p.Mid, p.HalfWidth, p.MinRoundTrip, p.Samples.Count, last.Reader.Zone, last.Reader.Raw,
            endpoint, s.Interface, s.Client.ConnectDuration);
        _directClock[c.Id] = m;
        return m;
    }

    /// <summary>
    /// Revizyon 63 / 65: reader saatini DOĞRUDAN ölçer — 9999 kontrol portu (açık bağlantı yeniden kullanılır), "help" (yalnızca ilk kez) ve
    /// saniye geçişine zamanlanmış getdate. Ham chip veri bağlantısına dokunulmaz, reader'a saat AYARLAMA komutu gönderilmez.
    /// </summary>
    public async Task<ReaderControlReport> MeasureReaderClockAsync(int readerId, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        var c = reader.Config;
        string endpoint = $"{c.Host.Trim()}:{IpicoControlPort}";
        if (problem is not null) return new ReaderControlReport(false, problem, null, "", false, endpoint, "");
        string host = HostKey(c);
        var gate = HostGate(host);
        await _parallelClock.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        ControlSession? s = null;
        try
        {
            (s, _) = await AcquireControlAsync(c, ct).ConfigureAwait(false);
            var (help, _) = await HelpForAsync(s, ct).ConfigureAwait(false);
            var probe = new ReaderClockProbeSession(s.Client);
            await probe.TransitionAsync(PriorFor(c.Id), RoundTripHint(c.Id), ct).ConfigureAwait(false);
            var m = Remember(c, probe, s, endpoint);
            _recentProbes[c.Id] = (probe, s, Stopwatch.GetTimestamp());
            string msg = $"Reader saati doğrudan ölçüldü (getdate): {c.Name} {endpoint}, yerel arayüz {s.Interface}; son yanıt \"{m.LastReply}\"; " +
                         $"reader − bilgisayar UTC {ReferenceClock.Ms(m.ReaderMinusPcUtc)} ±{m.HalfWidth.TotalMilliseconds:0} ms, " +
                         $"getdate gidiş-dönüşü {m.RoundTrip.TotalMilliseconds:0} ms (ağ {s.Client.ConnectDuration.TotalMilliseconds:0.0} ms), {m.Queries} sorgu.";
            _log.Info("Revizyon 65: " + msg);
            ReleaseControl(host, s);
            return new ReaderControlReport(true, msg, m, help, IpicoControlProtocol.HelpListsDateCommands(help), endpoint, s.Interface);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or SocketException or InvalidDataException)
        {
            string msg = $"Reader saati okunamadı ({c.Name}, {endpoint}): {ex.Message}";
            _log.Warn("Revizyon 65: " + msg);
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
    public async Task<ReaderClockSyncResult> SyncReaderClockAsync(int readerId, string approvedBy, bool usePcReference = false, CancellationToken ct = default)
    {
        long started = Stopwatch.GetTimestamp();
        var (reader, problem) = ControlTarget(readerId);
        var c = reader.Config;
        string who = approvedBy.Trim().Length > 0 ? approvedBy.Trim() : "—";
        var commands = new List<string>();
        var replies = new List<string>();
        ReaderClockSyncResult Fail(string why, ReaderClockSyncOutcome? o = null, ReaderControlReport? before = null, ReaderControlReport? after = null)
        {
            string text = $"Zamanı Eşitle: {c.Name} (onaylayan: {who}) — UYGULANMADI / DOĞRULANMADI: {why} Ham kayıt zamanları değişmedi.";
            _log.Warn("Revizyon 65: " + text);
            RecordClockOperation(c, who, false, why, o?.DriftBefore, o?.DriftAfter, commands, replies, o);
            return new ReaderClockSyncResult(false, why, ReferenceClock?.Current is not null, o?.DriftBefore, o?.DriftAfter, o?.UncertaintyAfter, commands, replies,
                before, after, o?.Changed ?? false, Stopwatch.GetElapsedTime(started), o?.Queries ?? 0, o?.UncertaintyBefore, false, o?.PhaseText ?? "", o?.SetDates ?? 0);
        }
        if (problem is not null) return Fail(problem);
        if (ClockChangeBlocker() is { } blocked) return Fail(blocked);
        if (string.IsNullOrWhiteSpace(approvedBy)) return Fail("Onaylayan kişi adı gerekli.");
        if (ReferenceClock is null && !usePcReference)
            return Fail("Referans saat (NTP) doğrulanmadı. İnternet yoksa bilgisayar saatini referans almayı ayrıca onaylayın (bilgisayar saati NTP ile doğrulanmamış olur).");

        string endpoint = $"{c.Host.Trim()}:{IpicoControlPort}";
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
            var o = await ReaderClockSynchronizer.SyncAsync(s.Client, referenceTask, usePcReference, ReferenceZone.GetUtcOffset(DateTime.UtcNow),
                LearnedApplyDelay(c), PriorFor(c.Id), RoundTripHint(c.Id), ReaderClockSyncPolicy.For(ClockTolerance), ct, recent, recentAge).ConfigureAwait(false);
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
                             $", hedef ±50 ms, tolerans ±{ClockTolerance.TotalMilliseconds:0} ms; {refText}; " +
                             $"süre {total.TotalMilliseconds:0} ms ({o.PhaseText}); {o.Queries} saat sorgusu" +
                             (o.Changed ? $"; gönderilen: {string.Join(", ", commands.Where(x => x.StartsWith("setdate", StringComparison.Ordinal)))}; yanıt: {string.Join(" | ", replies)}" : "") +
                             delayText + $"; bağlantı {(reused ? "yeniden kullanıldı" : "açıldı")}, arayüz {iface}.{zoneText}";
            if (!o.Verified)
            {
                return Fail((o.Changed ? "setdate uygulandı ama yeniden ölçümde fark tolerans içinde DOĞRULANAMADI: " : "Saat farkı tolerans içinde doğrulanamadı: ") + summary,
                    o, before, after);
            }
            string text = $"Zamanı Eşitle: {c.Name} (onaylayan: {who}) — " + (o.Changed ? "reader saati değişti ve doğrulandı: " : "reader saati zaten hedef aralıkta: ") +
                          summary + " Ham kayıt zamanları değişmedi.";
            _log.Info("Revizyon 65: " + text);
            RecordClockOperation(c, who, true, summary, d0, d1, commands, replies, o);
            string fromPc = reference is null ? " — bilgisayar saatine göre (NTP ile doğrulanmadı)." : ".";
            string head = o.Changed
                ? $"Reader saati başarıyla eşitlendi — eşitleme sonrası fark {ReferenceClock.Ms(d1)} (±{u1.TotalMilliseconds:0} ms){fromPc}" +
                  (o.TargetMet ? "" : " Hedef (±50 ms) bu ölçüm belirsizliğiyle doğrulanamadı; tolerans içinde.")
                : $"Reader saati zaten hedef aralıkta — fark {ReferenceClock.Ms(d0)} (±{u0.TotalMilliseconds:0} ms){fromPc} Saat DEĞİŞTİRİLMEDİ.";
            return new ReaderClockSyncResult(true, head + "\nAyrıntı: " + summary, reference is not null, d0, d1, u1, commands, replies, before, after,
                o.Changed, total, o.Queries, u0, o.TargetMet, o.PhaseText, o.SetDates, o.ApplyDelayMeasured ?? (o.Changed ? o.ApplyDelayUsed : null));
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

    /// <summary>Revizyon 65: açık kontrol bağlantılarını kapatır (karşılaştırma testi: aynı anda tek bağlantı).</summary>
    public Task CloseControlConnectionsAsync() => CloseControlSessionsAsync();

    /// <summary>
    /// Revizyon 65: YALNIZCA gerçek cihaz karşılaştırma testi için — reader'ın kontrol bağlantısında verilen işlemi çalıştırır (komutlar yine yalnızca
    /// izin listesindekiler). Saat değiştirebileceği için <see cref="ClockChangeBlocker"/> engeli (aktif yarış vb.) burada da uygulanır.
    /// </summary>
    public async Task<T> RunOnControlConnectionAsync<T>(int readerId, Func<IpicoControlClient, Task<T>> action, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        if (problem is not null) throw new IOException(problem);
        if (ClockChangeBlocker() is { } blocked) throw new IOException(blocked);
        var c = reader.Config;
        string host = HostKey(c);
        var gate = HostGate(host);
        await _parallelClock.WaitAsync(ct).ConfigureAwait(false);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        ControlSession? s = null;
        _recentProbes.TryRemove(readerId, out _);   // işlem saati değiştirebilir: önceki ölçüm artık "önce" ölçümü sayılmaz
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
        if (ReferenceClock is not { } clock) return null;
        try
        {
            await clock.RefreshPreciseAsync(4, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.Warn("Revizyon 65: referans saat yenilemesi zaman aşımına uğradı; geçerli önceki ölçüm (varsa) kullanılacak.");
        }
        return clock.Current;
    }

    /// <summary>Son saat işlemi (ekranda "Son eşitleme"): zaman (UTC), başarı, değişti mi, sonraki fark. Kayıt yoksa null.</summary>
    public (DateTime Utc, bool Done, bool Changed, double? AfterMs)? LastClockOperation(int readerId)
    {
        if (Db.GetSetting(ClockOperationsKey) is not { Length: > 0 } json) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.EnumerateArray().Reverse())
            {
                if (!e.TryGetProperty("ReaderId", out var id) || id.GetInt32() != readerId) continue;
                bool done = e.TryGetProperty("Done", out var d) && d.GetBoolean();
                bool changed = !e.TryGetProperty("Changed", out var ch) || ch.ValueKind != JsonValueKind.False;
                double? after = e.TryGetProperty("DriftAfterMs", out var a) && a.ValueKind == JsonValueKind.Number ? a.GetDouble() : null;
                return (e.GetProperty("Utc").GetDateTime(), done, changed, after);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            _log.Error("Saat işlemi kaydı okunamadı (reader_clock_operations_r63).", ex);
        }
        return null;
    }
}
