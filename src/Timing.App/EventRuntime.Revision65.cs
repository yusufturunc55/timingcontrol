using System.Text.Json;
using Timing.Protocol;
using Timing.Reader;
using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Revizyon 65 / 71: hızlı ve yüksek hassasiyetli reader saat ölçümü / eşitlemesi. Algoritma YBT Agent ile ORTAK bileşendedir
/// (<see cref="ReaderClockService"/>, Timing.Clock); burada yalnızca yarışa özel bağ vardır: reader kaydı, aktif yarış engeli, yarış dosyasındaki işlem kaydı.
/// </summary>
public sealed partial class EventRuntime
{
    public static readonly TimeSpan ControlIdleClose = ReaderClockService.ControlIdleClose;
    public const int MaxParallelClockOperations = ReaderClockService.MaxParallelClockOperations;

    /// <summary>Revizyon 71: bağlı reader'ların saati bu aralıkla kendiliğinden denetlenir (yalnızca getdate).</summary>
    public TimeSpan ClockAuditInterval { get; set; } = TimeSpan.FromSeconds(30);

    private ReaderClockService? _clockService;

    /// <summary>Revizyon 103: IP-X yeniden deneme aralığı (test; varsayılan <see cref="ReaderClockService.IpxRetryAfter"/>).</summary>
    public TimeSpan ClockIpxRetryInterval { get => Clock.IpxRetryInterval; set => Clock.IpxRetryInterval = value; }

    private ReaderClockService Clock => LazyInitializer.EnsureInitialized(ref _clockService, () => new ReaderClockService(m => _log.Info(m), m => _log.Warn(m), _cts.Token)
    {
        Reference = () => ReferenceClock,
        Zone = () => ReferenceZone,
        Tolerance = () => ClockTolerance,
        ChangeBlocker = _ => ClockChangeBlocker(),
        StoredApplyDelay = StoredApplyDelay,
        Recorded = RecordClockOperation,
        Capabilities = new ReaderCapabilityStore(_options.ReaderCapabilityFile, m => _log.Warn(m)),   // Revizyon 107
    });

    // Revizyon 98: saat komutları reader'ın kendi kontrol portuna (merkezi envanter; yoksa genel varsayılan).
    private ClockTarget TargetOf(ReaderConfig c) => new(c.Id, c.Name, c.Host, InventoryControlPortOf(c));

    /// <summary>Tanılama / test: açık kontrol bağlantısı sayısı.</summary>
    public int OpenControlSessionCount => Clock.OpenControlSessionCount;

    /// <summary>Revizyon 100: IP-X saat çerçevelerini (IPICO Dashboard yöntemi) kullan — ilk kullanımdan önce metin getdate ile çapraz doğrulanır.</summary>
    public bool PreferIpxClock
    {
        get => Clock.PreferIpx;
        set => Clock.PreferIpx = value;
    }

    /// <summary>Revizyon 100: bu reader için IP-X yöntemi doğrulandı mı (null = henüz denenmedi, false = metin getdate kullanılıyor).</summary>
    public bool? ClockIpxVerified(ReaderConfig c) => Clock.IpxVerifiedFor(TargetOf(c));

    private Task CloseControlSessionsAsync() => _clockService?.CloseControlSessionsAsync() ?? Task.CompletedTask;

    /// <summary>Revizyon 65: açık kontrol bağlantılarını kapatır (karşılaştırma testi: aynı anda tek bağlantı).</summary>
    public Task CloseControlConnectionsAsync() => CloseControlSessionsAsync();

    public TimeSpan? LearnedApplyDelay(ReaderConfig c) => Clock.LearnedApplyDelay(TargetOf(c));

    /// <summary>Bu reader için yarış kayıtlarındaki son ölçülmüş setdate işleme gecikmesi.</summary>
    private TimeSpan? StoredApplyDelay(ClockTarget c)
    {
        string host = c.Host.Trim();
        if (Db.GetSetting(ClockOperationsKey) is not { Length: > 0 } json) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var e in doc.RootElement.EnumerateArray().Reverse())
            {
                if (e.TryGetProperty("Host", out var h) && h.GetString()?.Trim() == host &&
                    e.TryGetProperty("ApplyDelayMs", out var a) && a.ValueKind == JsonValueKind.Number)
                {
                    return TimeSpan.FromMilliseconds(a.GetDouble());
                }
            }
        }
        catch (JsonException ex)
        {
            _log.Error("Saat işlemi kaydı okunamadı (reader_clock_operations_r63); ölçülmüş işleme gecikmesi kullanılmadı.", ex);
        }
        return null;
    }

    /// <summary>Reader saatini DOĞRUDAN ölçer (help yalnızca ilk kez, getdate); saat AYARLAMA komutu gönderilmez. Her zaman serbest.</summary>
    public async Task<ReaderControlReport> MeasureReaderClockAsync(int readerId, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        var c = reader.Config;
        return problem is not null
            ? new ReaderControlReport(false, problem, null, "", false, $"{c.Host.Trim()}:{ControlPortFor(c)}", "")
            : await Clock.MeasureAsync(TargetOf(c), ct).ConfigureAwait(false);
    }

    /// <summary>"Zamanı Eşitle" — engeller (aktif yarış, simülasyon, salt okunur, onay, referans) uygulanır; başarı yalnızca yeniden ölçümle.</summary>
    public async Task<ReaderClockSyncResult> SyncReaderClockAsync(int readerId, string approvedBy, bool usePcReference = false, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        if (problem is null)
        {
            MarkClockChange(readerId, TimeSpan.FromMinutes(5));
            try
            {
                return await Clock.SyncAsync(TargetOf(reader.Config), approvedBy, usePcReference, ct).ConfigureAwait(false);
            }
            finally
            {
                MarkClockChange(readerId, TimeSpan.FromSeconds(10));
            }
        }
        _log.Warn($"Zamanı Eşitle: {reader.Config.Name} — UYGULANMADI: {problem}");
        return new ReaderClockSyncResult(false, problem, ReferenceClock?.Current is not null, null, null, null, [], [], null, null);
    }

    /// <summary>Revizyon 65: YALNIZCA gerçek cihaz karşılaştırma testi için (aktif yarış engeli burada da uygulanır).</summary>
    public async Task<T> RunOnControlConnectionAsync<T>(int readerId, Func<IpicoControlClient, Task<T>> action, CancellationToken ct = default)
    {
        var (reader, problem) = ControlTarget(readerId);
        if (problem is not null) throw new IOException(problem);
        return await Clock.RunOnControlConnectionAsync(TargetOf(reader.Config), action, ct).ConfigureAwait(false);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _clockAudits = new();

    /// <summary>
    /// Revizyon 71: saati denetlenmesi gereken reader'ların ölçümünü başlatır (bağlı, gerçek, adresli reader; <see cref="ClockAuditInterval"/>). Uygulama
    /// zamanlayıcısı çağırır; reader'lar bağımsızdır, biri yanıt vermezse diğerleri beklemez. Saat DEĞİŞTİRİLMEZ.
    /// </summary>
    public int AuditReaderClocks()
    {
        if (DataClass != DataClass.Real) return 0;
        var now = DateTime.UtcNow;
        int started = 0;
        foreach (var r in Readers)
        {
            int id = r.Config.Id;
            if (r.State != ConnectionState.Connected || ControlTarget(id).Problem is not null) continue;
            if (_clockAudits.TryGetValue(id, out var last) && now - last < ClockAuditInterval) continue;
            _clockAudits[id] = now;
            started++;
            _ = AuditOneAsync(id);
        }
        return started;
    }

    private async Task AuditOneAsync(int readerId)
    {
        try
        {
            await MeasureReaderClockAsync(readerId, _cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            // Yarış kapanıyor.
        }
        catch (Exception ex)
        {
            _log.Error("Reader saat denetimi", ex);
        }
    }

    /// <summary>Revizyon 71: reader bağlantısı koptu / yeniden kuruldu — önceki saat ölçümü geçersiz (yeniden doğrulanana kadar yeşil olmaz).</summary>
    private void ForgetReaderClock(int readerId)
    {
        _clock.Forget(readerId);
        Clock.Forget(readerId);
        _clockAudits.TryRemove(readerId, out _);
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
