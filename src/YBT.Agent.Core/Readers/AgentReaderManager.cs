using System.Globalization;
using System.Net;
using System.Threading.Channels;
using Timing.Protocol;
using Timing.Reader;
using Ybt.Agent.Core.Pairing;

namespace Ybt.Agent.Core.Readers;

/// <summary>Reader yöneticisinin dış bağımlılıkları (testler kısaltır / değiştirir; varsayılanlar üretimdir).</summary>
public sealed record AgentReaderOptions
{
    /// <summary>IPICO kontrol portu (belgelenmiş 9999; testte sahte sunucu).</summary>
    public int ControlPort { get; init; } = IpicoControlProtocol.DefaultPort;

    public IReferenceTimeSource? TimeSource { get; init; }
    public Func<IReadOnlyList<LocalAddress>> LocalAddresses { get; init; } = LocalRoute.Current;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(5);
    public IReadOnlyList<TimeSpan>? ReconnectBackoff { get; init; }

    /// <summary>Denetim aralığı (null = merkezin bildirdiği, varsayılan 30 sn). Yalnızca testler kısaltır.</summary>
    public TimeSpan? ClockCheckInterval { get; init; }
}

/// <summary>Client'a gösterilen reader kartı. Renk yalnızca <see cref="ReaderStatusStandard"/> kararıdır.</summary>
public sealed record ReaderCard(string DeviceUid, string Name, string Ip, string Color, bool Connected, bool ClockVerified, string ConnectionText, string StatusText,
    DateTime? ReaderClock, DateTime? NtpClock, double? DriftMs, double? UncertaintyMs, DateTime? MeasuredUtc, bool NeedsSync, bool CanSync, bool Syncing, string Detail);

/// <summary>Merkeze bildirilen reader durumu (sunucudaki ReaderStatusReport ile aynı alanlar).</summary>
public sealed record ReaderReport(string DeviceUid, bool Connected, bool ClockVerified, double? OffsetMs, double? DriftMs, double? UncertaintyMs, DateTime? MeasuredUtc, string? Detail);

/// <summary>
/// Revizyon 71: YBT Agent'ın reader yönetimi — merkezin ATADIĞI reader'lara kendiliğinden bağlanır (yalnızca dinler), ham satırları yerel depoya ekler,
/// reader saatini YBT.exe ile aynı ortak bileşenle (<see cref="ReaderClockService"/>) düzenli ölçer. Reader'lar birbirinden ve merkezi sunucudan
/// bağımsızdır: sunucu kesilse de bağlantı, okuma ve saat denetimi sürer. Reader hafızası silinmez, reader yeniden başlatılmaz, Windows saati değişmez.
/// </summary>
public sealed class AgentReaderManager : IAsyncDisposable
{
    public const int DefaultReaderPort = 10000;

    private sealed class Entry(int id, AssignedReader config)
    {
        public int Id { get; } = id;
        public AssignedReader Config { get; } = config;
        public ReaderSession? Session { get; set; }
        public bool Connected { get; set; }
        public string? LastError { get; set; }
        public DateTime? LastAuditUtc { get; set; }
        public bool Measuring { get; set; }
        public bool Syncing { get; set; }
        public string? LastClockProblem { get; set; }

        /// <summary>Bağlantı nesli: her bağlanma / kopmada artar; önceki neslin ölçümü geçersizdir.</summary>
        public int Generation { get; set; }

        public ClockTarget Target => new(Id, Config.Name, Config.Ip.Trim());
        public bool HasAddress => IPAddress.TryParse(Config.Ip.Trim(), out var ip) && !ip.Equals(IPAddress.Any);
    }

    private sealed record Pending(string ReaderKey, string Raw, DateTime ReceivedUtc, string RaceUid, string PointUid, string Attempt);

    private readonly AgentReaderOptions _options;
    private readonly AgentLog _log;
    private readonly LocalStore _store;
    private readonly Func<string?> _changeBlocker;
    private readonly Func<string> _raceUid;
    private readonly Func<string, string> _pointUid;
    private readonly Func<string> _attempt;
    private readonly CancellationTokenSource _cts = new();
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _applyGate = new(1, 1);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Channel<Pending> _lines = Channel.CreateUnbounded<Pending>(new UnboundedChannelOptions { SingleReader = true });
    private readonly ReferenceClock _reference;
    private readonly ReaderClockService _clock;
    private Task? _writer;
    private Task? _auditor;
    private int _nextId;
    private TimeSpan _checkInterval = TimeSpan.FromSeconds(30);
    private TimeSpan _tolerance = TimeSpan.FromMilliseconds(500);

    /// <param name="changeBlocker">Saat DEĞİŞTİRMEYİ engelleyen neden (yarış sürüyor / durum güncel değil); yoksa null.</param>
    /// <param name="raceUid">Okumanın ait olduğu etkin yarışın kimliği (yoksa boş).</param>
    /// <param name="attempt">Revizyon 92: etkin yarış denemesi imzası (yoksa boş).</param>
    public AgentReaderManager(AgentReaderOptions options, LocalStore store, AgentLog log, Func<string?> changeBlocker, Func<string> raceUid, Func<string, string>? pointUid = null,
        Func<string>? attempt = null)
    {
        _options = options;
        _store = store;
        _log = log;
        _changeBlocker = changeBlocker;
        _raceUid = raceUid;
        _pointUid = pointUid ?? (_ => "");
        _attempt = attempt ?? (() => "");
        _reference = new ReferenceClock(options.TimeSource ?? new SntpTimeSource(), ReferenceClock.DefaultServers);
        _clock = new ReaderClockService(log.Info, log.Warn, _cts.Token)
        {
            Reference = () => _reference,
            Tolerance = () => _tolerance,
            ChangeBlocker = _ => _changeBlocker(),
            ControlPort = options.ControlPort,
            LocalAddresses = options.LocalAddresses,
        };
        SetClockSettings(30, 500);
    }

    /// <summary>Bir reader'ın bağlantı / saat durumu değişti (heartbeat hemen gönderilsin).</summary>
    public event Action? Changed;

    public ReferenceClock Reference => _reference;

    public void Start()
    {
        _writer = Task.Run(WriteLoopAsync);
        _auditor = Task.Run(AuditLoopAsync);
    }

    /// <summary>Merkezin bildirdiği denetim aralığı / tolerans.</summary>
    public void SetClockSettings(int checkSeconds, int toleranceMs)
    {
        var interval = _options.ClockCheckInterval ?? TimeSpan.FromSeconds(Math.Clamp(checkSeconds, 5, 600));
        lock (_gate)
        {
            _checkInterval = interval;
            _tolerance = TimeSpan.FromMilliseconds(Math.Clamp(toleranceMs, 50, 5000));
        }
        // Eski ölçümle yeşil gösterilmez: bir denetim kaçabilir, ikinci kaçışta kırmızı.
        _clock.DirectClockValidFor = interval * 2 + TimeSpan.FromSeconds(30);
    }

    // ===================================================================== atamalar

    /// <summary>Atanmış reader listesini uygular: yeni / adresi değişen bağlanır, listeden çıkan kapatılır, değişmeyene DOKUNULMAZ.</summary>
    public async Task ApplyAsync(IReadOnlyList<AssignedReader> readers)
    {
        await _applyGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_cts.IsCancellationRequested) return;
            var stop = new List<Entry>();
            var start = new List<Entry>();
            lock (_gate)
            {
                foreach (var e in _entries.Values.ToList())
                {
                    var now = readers.FirstOrDefault(r => string.Equals(r.DeviceUid, e.Config.DeviceUid, StringComparison.OrdinalIgnoreCase));
                    if (now is not null && Same(now, e.Config)) continue;
                    _entries.Remove(e.Config.DeviceUid);
                    e.Connected = false;
                    e.Generation++;
                    _clock.Forget(e.Id);
                    stop.Add(e);
                }
                foreach (var r in readers)
                {
                    if (_entries.ContainsKey(r.DeviceUid)) continue;
                    var e = new Entry(++_nextId, r);
                    _entries[r.DeviceUid] = e;
                    if (e.HasAddress) start.Add(e);
                }
            }
            foreach (var e in stop)
            {
                if (e.Session is { } s) await s.StopAsync().ConfigureAwait(false);
                _log.Info($"Reader bağlantısı kapatıldı (atama değişti): {e.Config.Name}.");
            }
            foreach (var e in start) StartSession(e);
            if (stop.Count > 0 || start.Count > 0) Changed?.Invoke();
        }
        finally
        {
            _applyGate.Release();
        }

        static bool Same(AssignedReader a, AssignedReader b) =>
            a.Name == b.Name && a.Ip.Trim() == b.Ip.Trim() && (a.TcpPort ?? DefaultReaderPort) == (b.TcpPort ?? DefaultReaderPort);
    }

    /// <summary>Revizyon 92: yeni okumalar yerel depoya YAZILDIKTAN sonra (merkeze aktarım döngüsünü uyandırır).</summary>
    public event Action? ReadsStored;

    /// <summary>Revizyon 92: veri portu IPICO kontrol portuysa neden (bu porta veri bağlantısı AÇILMAZ — saat yanıt verir ama chip okuması gelmez).</summary>
    public string? DataPortProblem(AssignedReader r) =>
        (r.TcpPort ?? DefaultReaderPort) == _options.ControlPort
            ? $"Veri portu hatalı: {_options.ControlPort} IPICO kontrol (saat) portudur, chip okuması bu porttan gelmez. Web Admin'de reader'ın ham veri portunu düzeltin (varsayılan {DefaultReaderPort})."
            : null;

    private void StartSession(Entry e)
    {
        string host = e.Config.Ip.Trim();
        int port = e.Config.TcpPort ?? DefaultReaderPort;
        if (DataPortProblem(e.Config) is { } wrongPort)
        {
            // Kontrol portuna "veri" bağlantısı kurmak reader'ı bağlı / yeşil gösterir ama hiçbir chip gelmez (Revizyon 92 kök neden). Bağlanılmaz.
            e.LastError = wrongPort;
            _log.Warn($"Reader veri bağlantısı AÇILMADI: {e.Config.Name} ({host}:{port}) — {wrongPort}");
            return;
        }
        var session = new ReaderSession(() =>
        {
            // Reader ile aynı alt ağdaki yerel adres (YBT.exe ile aynı kural; Windows ağ ayarı değiştirilmez).
            var local = IPAddress.TryParse(host, out var ip) ? LocalRoute.SameSubnet(_options.LocalAddresses(), ip).FirstOrDefault()?.Address : null;
            return new TcpLineTransport(host, port, _options.ConnectTimeout, local);
        }, _options.ReconnectBackoff is { } b ? new ReaderSessionOptions { Backoff = b } : null);
        session.StatusChanged += st => OnStatus(e, st);
        session.LineReceived += l => _lines.Writer.TryWrite(new Pending(e.Config.DeviceUid, l.Raw, l.PcReceivedUtc, _raceUid(), _pointUid(e.Config.DeviceUid), _attempt()));
        session.ErrorOccurred += m => e.LastError = m;
        e.Session = session;
        session.Start();
    }

    private void OnStatus(Entry e, ConnectionStatus st)
    {
        bool connected = st.State == ConnectionState.Connected;
        bool changed;
        lock (_gate)
        {
            changed = e.Connected != connected;
            e.Connected = connected;
            if (changed)
            {
                // Bağlantı koptu / yeniden kuruldu: önceki saat doğrulaması geçersiz — yeniden ölçülene kadar yeşil olmaz.
                e.Generation++;
                e.LastAuditUtc = null;
                e.LastClockProblem = null;
                _clock.Forget(e.Id);
                if (connected) e.LastError = null;
            }
        }
        if (!changed) return;
        if (connected) _log.Info($"Reader bağlandı: {e.Config.Name} ({st.Detail}).");
        else _log.Warn($"Reader bağlantısı koptu: {e.Config.Name}." + (e.LastError is { } m ? " " + m : ""));
        Changed?.Invoke();
    }

    // ===================================================================== saat denetimi

    private async Task AuditLoopAsync()
    {
        DateTime nextReference = DateTime.MinValue;
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                List<Entry> due;
                var now = DateTime.UtcNow;
                lock (_gate)
                {
                    due = [.. _entries.Values.Where(e => e.Connected && !e.Measuring && !e.Syncing && (e.LastAuditUtc is not { } t || now - t >= _checkInterval))];
                    foreach (var e in due)
                    {
                        e.Measuring = true;
                        e.LastAuditUtc = now;
                    }
                }
                if (due.Count > 0 && now >= nextReference)
                {
                    // Geçerli NTP referansı bütün reader'larca paylaşılır; 5 dk'da bir yenilenir, alınamadıysa 30 sn sonra yeniden denenir.
                    bool ok = await _reference.RefreshAsync(_cts.Token).ConfigureAwait(false);
                    nextReference = now + (ok ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(30));
                }
                foreach (var e in due) _ = AuditOneAsync(e);
                await Task.Delay(TimeSpan.FromMilliseconds(250), _cts.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested)
        {
            // Düzgün kapanış.
        }
        catch (Exception ex)
        {
            _log.Error("Reader saat denetimi döngüsü durdu", ex);
        }
    }

    private async Task AuditOneAsync(Entry e)
    {
        int generation;
        lock (_gate) generation = e.Generation;
        var before = ColorOf(e);
        try
        {
            var r = await _clock.MeasureAsync(e.Target, _cts.Token).ConfigureAwait(false);
            lock (_gate)
            {
                e.LastClockProblem = r.Ok ? null : r.Message;
                if (e.Generation != generation) _clock.Forget(e.Id); // ölçüm sürerken bağlantı değişti
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Agent kapanıyor.
        }
        catch (Exception ex)
        {
            _log.Error($"Reader saati ölçülemedi: {e.Config.Name}", ex);
        }
        finally
        {
            lock (_gate) e.Measuring = false;
        }
        if (ColorOf(e) != before) Changed?.Invoke();
    }

    /// <summary>Saha personelinin tek işlemi: ATANMIŞ bir reader'ın saatini eşitler. Yarış güvenliği ve güvenilir referans şarttır.</summary>
    public async Task<(bool Ok, string Message)> SyncAsync(string deviceUid, string approvedBy, CancellationToken ct)
    {
        Entry? e;
        lock (_gate)
        {
            if (!_entries.TryGetValue(deviceUid, out e)) return (false, "Bu reader bu bilgisayara atanmamış.");
            if (!e.Connected) return (false, "Reader bağlı değil.");
            if (e.Syncing) return (false, "Zaman eşitleme zaten sürüyor.");
            e.Syncing = true;
        }
        try
        {
            if (_changeBlocker() is { } blocked)
            {
                _log.Warn($"Zamanı Eşitle reddedildi: {e.Config.Name} ({approvedBy}) — {blocked}");
                return (false, blocked);
            }
            if (!_reference.IsVerified && !await _reference.RefreshAsync(ct).ConfigureAwait(false))
            {
                _log.Warn($"Zamanı Eşitle reddedildi: {e.Config.Name} — güvenilir zaman referansı yok. {_reference.StatusText}");
                return (false, "Güvenilir zaman kaynağına (NTP) ulaşılamıyor. Reader saati değiştirilmedi.");
            }
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
            var r = await _clock.SyncAsync(e.Target, approvedBy, usePcReference: false, linked.Token).ConfigureAwait(false);
            lock (_gate)
            {
                e.LastAuditUtc = DateTime.UtcNow;
                e.LastClockProblem = r.Done ? null : r.Message;
            }
            // Ayrıntı (sapma, komut, yanıt) ortak bileşence günlüğe yazıldı; personele kısa sonuç gider.
            return r.Done ? (true, "Reader saati eşitlendi.") : (false, "Reader saati eşitlenemedi. " + Short(r.Message));
        }
        finally
        {
            lock (_gate) e.Syncing = false;
            Changed?.Invoke();
        }

        static string Short(string s)
        {
            s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length > 160 ? s[..160] + "…" : s;
        }
    }

    // ===================================================================== durum

    private (ReaderLightColor Color, ReaderClockReport? Report, DirectClockMeasurement? Measurement) Evaluate(Entry e)
    {
        bool connected;
        lock (_gate) connected = e.Connected;
        var m = connected ? _clock.DirectClockOf(e.Id) : null;
        var report = m is null ? null : _clock.ReportFor(m);
        return (ReaderStatusStandard.Decide(connected, report?.Verified == true), report, m);
    }

    private ReaderLightColor ColorOf(Entry e) => Evaluate(e).Color;

    private List<Entry> Entries()
    {
        lock (_gate) return [.. _entries.Values.OrderBy(e => e.Id)];
    }

    public IReadOnlyList<ReaderCard> Cards()
    {
        string? blocker = _changeBlocker();
        var zone = ReaderClockMath.TurkeyZone();
        var list = new List<ReaderCard>();
        foreach (var e in Entries())
        {
            var (color, report, m) = Evaluate(e);
            bool connected = color != ReaderLightColor.Black;
            bool verified = color == ReaderLightColor.Green;
            string? portProblem = DataPortProblem(e.Config);
            string connection = !e.HasAddress ? "IP adresi tanımlı değil" : portProblem is not null ? "Veri portu hatalı" : connected ? "Chip veri bağlantısı var" : "Bağlı değil";
            bool measuring, syncing;
            string? problem;
            lock (_gate)
            {
                measuring = e.Measuring;
                syncing = e.Syncing;
                problem = e.LastClockProblem;
            }
            bool measured = report is { Drift: not null };
            bool needs = connected && measured && !verified;
            string status = portProblem is not null ? $"VERİ PORTU HATALI ({e.Config.TcpPort})"
                : !connected ? "BAĞLI DEĞİL"
                : verified ? "ZAMAN EŞİT"
                : syncing ? "EŞİTLENİYOR…"
                : needs && blocker is not null ? "READER SAATİ EŞİT DEĞİL — " + blocker
                : needs ? "READER SAATİ EŞİTLENMELİ"
                : report is { ReferenceVerified: false } ? "ZAMAN DOĞRULANAMIYOR (güvenilir zaman kaynağına ulaşılamıyor)"
                : problem is not null ? "READER SAATİ OKUNAMADI"
                : measuring || m is null ? "READER SAATİ DOĞRULANIYOR…"
                : "ZAMAN DOĞRULANAMIYOR";
            // NTP saati yalnızca geçerli referans varsa gösterilir (UTC+03); bilgisayar saati NTP yerine gösterilmez.
            DateTime? ntp = _reference.Current is { } r ? DateTime.SpecifyKind(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow - r.PcOffset, zone), DateTimeKind.Unspecified) : null;
            list.Add(new ReaderCard(e.Config.DeviceUid, e.Config.Name, e.Config.Ip, ReaderStatusStandard.Code(color), connected, verified, connection, status,
                connected ? report?.ReaderClockNow : null, ntp, report?.Drift?.TotalMilliseconds, report?.Uncertainty.TotalMilliseconds, m?.MeasuredUtc,
                needs, needs && blocker is null && !syncing, syncing, report?.Reason ?? problem ?? e.LastError ?? ""));
        }
        return list;
    }

    public IReadOnlyList<ReaderReport> Reports() =>
        [.. Cards().Select(c => new ReaderReport(c.DeviceUid, c.Connected, c.ClockVerified, null, c.DriftMs, c.UncertaintyMs, c.MeasuredUtc, Cut(c.StatusText)))];

    private static string Cut(string s) => s.Length > 200 ? s[..200] : s;

    // ===================================================================== ham okuma kaydı

    private async Task WriteLoopAsync()
    {
        var batch = new List<Pending>();
        var reader = _lines.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (batch.Count < 500 && reader.TryRead(out var p)) batch.Add(p);
            var rows = batch.Select(ToRow).ToList();
            int attempt = 0;
            while (true)
            {
                try
                {
                    _store.AppendReads(rows);
                    ReadsStored?.Invoke();
                    break;
                }
                catch (Exception ex) when (ex is Microsoft.Data.Sqlite.SqliteException or IOException)
                {
                    attempt++;
                    if (attempt == 1) _log.Error("Chip okumaları yerel depoya yazılamadı; yeniden denenecek", ex);
                    if (_cts.IsCancellationRequested && attempt >= 3)
                    {
                        foreach (var r in rows) _log.Warn($"KAYDEDİLEMEYEN HAM SATIR [{r.ReaderKey}]: {r.RawLine}");
                        break;
                    }
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(5000, 200 * attempt))).ConfigureAwait(false);
                }
            }
        }
    }

    private static ChipRow ToRow(Pending p)
    {
        // Ham satır olduğu gibi saklanır; chip / zaman yalnızca sağlaması doğru chip kaydında doldurulur.
        var parsed = IpicoLineParser.Parse(p.Raw);
        bool tag = parsed is { Kind: RecordKind.TagRead, LrcOk: true, Tag: not null };
        return new ChipRow(p.ReaderKey, p.Raw, tag ? parsed.Tag!.TagId : "",
            tag ? parsed.Tag!.ReaderTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) : "", p.ReceivedUtc, p.RaceUid, p.PointUid, p.Attempt);
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync().ConfigureAwait(false);
        await _applyGate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var e in Entries())
            {
                if (e.Session is { } s) await s.StopAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _applyGate.Release();
        }
        _lines.Writer.TryComplete();
        if (_writer is not null) await _writer.ConfigureAwait(false);
        if (_auditor is not null) await _auditor.ConfigureAwait(false);
        await _clock.CloseControlSessionsAsync().ConfigureAwait(false);
        _cts.Dispose();
    }
}
