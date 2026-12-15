using System.Net.Sockets;
using Timing.Reader;

namespace Ybt.Agent.Core.Readers;

/// <summary>Revizyon 96 (2. aşama): uzaktan reader işleminin sonucu. <see cref="Data"/> Web Admin'de gösterilir (gizli değer içermez).</summary>
public sealed record RemoteResult(bool Ok, string Message, object? Data = null);

/// <summary>
/// Revizyon 96 (2. aşama): Web Admin'den gelen reader işlemleri. Reader'a YALNIZCA belgelenmiş okuma komutları (help / getdate) gider;
/// saat eşitleme mevcut güvenli yoldan (<see cref="SyncAsync"/>, yarış sürerken engelli). Veri portu testi reader'a hiçbir şey YAZMAZ.
/// "Bağlantıyı kes" kalıcıdır (Agent yeniden başlasa da sürer) ve yalnızca "Reader'a bağlan" ile kalkar — kontrolsüz yeniden bağlanma olmaz.
/// </summary>
public sealed partial class AgentReaderManager
{
    private readonly HashSet<string> _paused = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Uzaktan kesilen reader'lar değişti (Agent kalıcı dosyaya yazar).</summary>
    public event Action<IReadOnlyList<string>>? PausedChanged;

    public IReadOnlyList<string> PausedReaders
    {
        get
        {
            lock (_gate) return [.. _paused.OrderBy(x => x, StringComparer.Ordinal)];
        }
    }

    private bool IsPaused(string uid)
    {
        lock (_gate) return _paused.Contains(uid);
    }

    /// <summary>Açılışta kalıcı listeden yüklenir (<see cref="ApplyAsync"/> öncesi).</summary>
    public void LoadPaused(IEnumerable<string> uids)
    {
        lock (_gate)
        {
            _paused.Clear();
            foreach (var u in uids.Where(u => !string.IsNullOrWhiteSpace(u))) _paused.Add(u.Trim());
        }
    }

    private Entry? Find(string uid)
    {
        lock (_gate) return _entries.TryGetValue(uid, out var e) ? e : null;
    }

    private RemoteResult NotAssigned() => new(false, "Bu reader bu bilgisayara atanmamış (Agent'ın güncel reader listesinde yok).");

    public RemoteResult Status(string uid)
    {
        var card = Cards().FirstOrDefault(c => string.Equals(c.DeviceUid, uid, StringComparison.OrdinalIgnoreCase));
        if (card is null) return NotAssigned();
        DateTime? lastLine;
        DateTime? since;
        var e = Find(uid);
        lock (_gate)
        {
            lastLine = e?.LastLineUtc;
            since = e?.ConnectedSinceUtc;
        }
        return new(true, $"{card.Name}: {card.StatusText}", new
        {
            card.Name, card.Ip, port = e is null ? (int?)null : DataPortOf(e.Config), card.Color, card.Connected, card.ClockVerified, card.ConnectionText,
            card.StatusText, card.DriftMs, card.UncertaintyMs, card.MeasuredUtc, lastDataUtc = lastLine, connectedSinceUtc = since, paused = IsPaused(uid),
            card.Detail,
        });
    }

    /// <summary>Veri bağlantısını keser ve KALICI olarak kapalı tutar (yalnızca <see cref="ResumeAsync"/> açar).</summary>
    public async Task<RemoteResult> PauseAsync(string uid, string by)
    {
        await _applyGate.WaitAsync().ConfigureAwait(false);
        try
        {
            var e = Find(uid);
            if (e is null) return NotAssigned();
            ReaderSession? session;
            lock (_gate)
            {
                _paused.Add(e.Config.DeviceUid);
                session = e.Session;
                e.Session = null;
                e.Connected = false;
                e.ConnectedSinceUtc = null;
                e.Generation++;
                e.LastAuditUtc = null;
                _clock.Forget(e.Id);
            }
            if (session is not null) await session.StopAsync().ConfigureAwait(false);
            _log.Warn($"UZAKTAN İŞLEM: {e.Config.Name} veri bağlantısı kesildi ({by}). Reader'a bağlan komutu gelene kadar bağlanılmayacak.");
            PausedChanged?.Invoke(PausedReaders);
            Changed?.Invoke();
            return new(true, $"{e.Config.Name} veri bağlantısı kesildi. Bu reader'dan okuma alınmıyor; \"Reader'a bağlan\" ile yeniden açılır.");
        }
        finally
        {
            _applyGate.Release();
        }
    }

    /// <summary>Kesilen bağlantıyı açar (ya da kopuk bağlantıyı başlatır) ve bağlanmayı en çok <paramref name="wait"/> kadar bekler.</summary>
    public async Task<RemoteResult> ResumeAsync(string uid, string by, TimeSpan wait, CancellationToken ct) =>
        await RestartAsync(uid, by, wait, resume: true, ct).ConfigureAwait(false);

    /// <summary>Bağlantıyı kapatıp yeniden kurar (kesilmiş reader'da reddedilir — önce "Reader'a bağlan").</summary>
    public async Task<RemoteResult> ReconnectAsync(string uid, string by, TimeSpan wait, CancellationToken ct) =>
        await RestartAsync(uid, by, wait, resume: false, ct).ConfigureAwait(false);

    private async Task<RemoteResult> RestartAsync(string uid, string by, TimeSpan wait, bool resume, CancellationToken ct)
    {
        Entry? e;
        await _applyGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            e = Find(uid);
            if (e is null) return NotAssigned();
            if (!resume && IsPaused(uid))
                return new(false, $"{e.Config.Name} bağlantısı Web Admin'den kesilmiş; önce \"Reader'a bağlan\" komutunu kullanın.");
            if (!e.HasAddress) return new(false, $"{e.Config.Name} için IP adresi tanımlı değil (Web Admin → Envanter).");
            if (DataPortProblem(e.Config) is { } portProblem) return new(false, portProblem);
            bool wasPaused;
            ReaderSession? old = null;
            lock (_gate)
            {
                wasPaused = _paused.Remove(e.Config.DeviceUid);
                if (!resume || e.Session is null)
                {
                    old = e.Session;
                    e.Session = null;
                    e.Connected = false;
                    e.ConnectedSinceUtc = null;
                    e.Generation++;
                    e.LastAuditUtc = null;
                    _clock.Forget(e.Id);
                }
            }
            if (old is not null) await old.StopAsync().ConfigureAwait(false);
            bool started = false;
            if (e.Session is null)
            {
                StartSession(e);
                started = true;
            }
            _log.Info($"UZAKTAN İŞLEM: {e.Config.Name} veri bağlantısı {(resume ? "açılıyor" : "yeniden kuruluyor")} ({by}).");
            if (wasPaused) PausedChanged?.Invoke(PausedReaders);
            if (!started && !wasPaused && resume)
            {
                bool c;
                lock (_gate) c = e.Connected;
                if (c) return new(true, $"{e.Config.Name} zaten bağlı ({e.Config.Ip.Trim()}:{DataPortOf(e.Config)}).");
            }
        }
        finally
        {
            _applyGate.Release();
        }
        Changed?.Invoke();
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until)
        {
            lock (_gate)
            {
                if (e.Connected) break;
            }
            await Task.Delay(200, ct).ConfigureAwait(false);
        }
        bool connected;
        DataLinkFailure failure;
        lock (_gate)
        {
            connected = e.Connected;
            failure = e.Failure;
        }
        string target = $"{e.Config.Ip.Trim()}:{DataPortOf(e.Config)}";
        if (connected)
            return new(true, $"{e.Config.Name} veri bağlantısı kuruldu ({target}). Not: TCP bağlantısı chip verisinin geldiğini tek başına kanıtlamaz.");
        string why = failure switch
        {
            DataLinkFailure.Refused => "reader veri portu bağlantıyı reddetti",
            DataLinkFailure.Unreachable => "reader'a ulaşılamıyor",
            _ => $"{wait.TotalSeconds:0} sn içinde bağlanamadı",
        };
        return new(false, $"{e.Config.Name} ({target}): {why}. Agent bağlanmayı denemeyi sürdürüyor.");
    }

    /// <summary>
    /// Veri portu testi: bağlıysa mevcut bağlantının durumu (ikinci bağlantı AÇILMAZ); bağlı değilse yalnızca TCP bağlantısı denenip hemen kapatılır.
    /// Reader'a hiçbir şey yazılmaz. TCP başarısı chip verisinin geldiğini kanıtlamaz (yalnızca son ham satır zamanı kanıttır).
    /// </summary>
    public async Task<RemoteResult> TestDataAsync(string uid, CancellationToken ct)
    {
        var e = Find(uid);
        if (e is null) return NotAssigned();
        if (!e.HasAddress) return new(false, $"{e.Config.Name} için IP adresi tanımlı değil.");
        if (DataPortProblem(e.Config) is { } portProblem) return new(false, portProblem);
        string host = e.Config.Ip.Trim();
        int port = DataPortOf(e.Config);
        bool connected;
        DateTime? lastLine, since;
        lock (_gate)
        {
            connected = e.Connected;
            lastLine = e.LastLineUtc;
            since = e.ConnectedSinceUtc;
        }
        if (connected)
        {
            string data = lastLine is { } l
                ? $"son ham satır {(DateTime.UtcNow - l).TotalSeconds:0} sn önce alındı"
                : "bağlantıdan beri ham satır gelmedi (yarış öncesi sessizlik olağandır; veri akışı DOĞRULANMADI)";
            return new(true, $"Veri portu {host}:{port} bağlı; {data}.", new { host, port, connected = true, lastDataUtc = lastLine, connectedSinceUtc = since, probed = false });
        }
        if (IsPaused(uid))
            return new(false, $"Veri bağlantısı Web Admin'den kesilmiş ({host}:{port}); test için önce \"Reader'a bağlan\".", new { host, port, connected = false, paused = true });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(_options.ConnectTimeout);
            await client.ConnectAsync(host, port, cts.Token).ConfigureAwait(false);
            // Hemen kapatılır: reader'a bayt yazılmaz, veri okunmaz.
            return new(true, $"Veri portu {host}:{port} TCP bağlantısını kabul etti ({sw.ElapsedMilliseconds} ms) ama Agent'ın veri bağlantısı şu an açık değil; chip veri akışı DOĞRULANMADI.",
                new { host, port, connected = false, probed = true, probeMs = sw.ElapsedMilliseconds });
        }
        catch (SocketException ex)
        {
            string why = ex.SocketErrorCode == SocketError.ConnectionRefused ? "bağlantıyı reddetti" : $"ulaşılamıyor ({ex.SocketErrorCode})";
            return new(false, $"Veri portu {host}:{port} {why}.", new { host, port, connected = false, probed = true });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, $"Veri portu {host}:{port} {_options.ConnectTimeout.TotalSeconds:0} sn içinde yanıt vermedi.", new { host, port, connected = false, probed = true });
        }
    }

    /// <summary>
    /// Kontrol (saat) portu testi ve saat okuma: belgelenmiş <c>help</c> + <c>getdate</c> (salt okunur, ortak <see cref="ReaderClockService"/> bağlantısı).
    /// Reader saati DEĞİŞTİRİLMEZ.
    /// </summary>
    public async Task<RemoteResult> ReadClockAsync(string uid, bool controlTestOnly, CancellationToken ct)
    {
        var e = Find(uid);
        if (e is null) return NotAssigned();
        if (!e.HasAddress) return new(false, $"{e.Config.Name} için IP adresi tanımlı değil.");
        lock (_gate)
        {
            if (e.Measuring || e.Syncing) return new(false, "Bu reader'da saat ölçümü / eşitlemesi zaten sürüyor; birkaç saniye sonra yeniden deneyin.");
            e.Measuring = true;
        }
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            if (!controlTestOnly && !_reference.IsVerified) await _reference.RefreshAsync(linked.Token).ConfigureAwait(false);
            var r = await _clock.MeasureAsync(e.Target, linked.Token).ConfigureAwait(false);
            lock (_gate)
            {
                e.LastClockProblem = r.Ok ? null : r.Message;
                e.LastAuditUtc = DateTime.UtcNow;
            }
            if (controlTestOnly)
            {
                return new(r.Ok, r.Ok
                    ? $"Kontrol portu yanıt verdi ({r.Endpoint}); help listesinde setdate {(r.HelpListsDate ? "var" : "YOK")}. Bu port saat içindir; chip verisi veri portundan gelir."
                    : "Kontrol portu: " + r.Message,
                    new { endpoint = r.Endpoint, localInterface = r.LocalInterface, helpListsDate = r.HelpListsDate, ok = r.Ok });
            }
            if (!r.Ok || r.Measurement is null) return new(false, "Reader saati okunamadı: " + r.Message, new { endpoint = r.Endpoint });
            var rep = _clock.ReportFor(r.Measurement);
            string drift = rep.Drift is { } d ? $"{d.TotalMilliseconds:0} ms (±{rep.Uncertainty.TotalMilliseconds:0})" : "hesaplanamadı (güvenilir NTP referansı yok)";
            return new(true, $"Reader saati {rep.ReaderClockNow:HH:mm:ss}; NTP'ye göre fark {drift}; {(rep.Verified ? "tolerans içinde" : rep.Reason)}.", new
            {
                readerClock = rep.ReaderClockNow, ntpClock = rep.ReferenceNow, driftMs = rep.Drift?.TotalMilliseconds, uncertaintyMs = rep.Uncertainty.TotalMilliseconds,
                toleranceMs = rep.Tolerance.TotalMilliseconds, verified = rep.Verified, referenceVerified = rep.ReferenceVerified, reference = rep.ReferenceText,
                endpoint = r.Endpoint, measuredUtc = r.Measurement.MeasuredUtc,
            });
        }
        finally
        {
            lock (_gate) e.Measuring = false;
            Changed?.Invoke();
        }
    }

    /// <summary>NTP referansını yeniler (yalnızca zaman sunucusu sorgusu; reader'a dokunmaz).</summary>
    public async Task<RemoteResult> CheckNtpAsync(CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
        bool ok = await _reference.RefreshAsync(linked.Token).ConfigureAwait(false);
        var cur = _reference.Current;
        return new(ok, (ok ? "NTP referansı doğrulandı: " : "NTP referansı alınamadı: ") + _reference.StatusText, new
        {
            verified = _reference.IsVerified,
            server = cur?.Server,
            pcOffsetMs = cur?.PcOffset.TotalMilliseconds,
            roundTripMs = cur?.RoundTrip.TotalMilliseconds,
            measuredUtc = cur?.MeasuredUtc,
            servers = _reference.Servers,
        });
    }
}
