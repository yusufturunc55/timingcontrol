using Ybt.Agent.Core.Pairing;

namespace Ybt.Agent.Core;

/// <summary>
/// Revizyon 92: ham chip okumalarının merkeze OTOMATİK aktarımı. Yerel depo tek doğruluk kaynağıdır: okuma önce diske yazılır, sonra gönderilir;
/// sunucu kalıcı kaydı onaylamadan (<c>accepted</c>) "aktarıldı" işaretlenmez. Bağlantı yokken okumalar beklemede kalır ve bağlantı gelince
/// sırayla gönderilir. Aynı okuma yeniden gönderilirse sunucu tek kayıt tutar (aynı reader + aynı ham satır). Reader bağlantısı aktarımdan bağımsızdır.
/// </summary>
public sealed partial class AgentRuntime
{
    /// <summary>Bir istekteki en çok okuma (sunucu sınırı 1000).</summary>
    public const int TransferBatch = 500;

    private readonly SemaphoreSlim _transferSignal = new(0);
    private Task? _transferLoop;
    private DateTime? _lastTransferOkUtc;
    private string? _transferMessage;

    /// <summary>Etkin yarış denemesi imzası: mesafe başına deneme numarası (ör. "10K:2"); görev yoksa boş.</summary>
    internal static string AttemptOf(RaceTask? task) =>
        task?.Attempts is { Count: > 0 } list
            ? string.Join(";", list.OrderBy(a => a.Distance, StringComparer.Ordinal).Select(a => $"{a.Distance}:{a.Attempt}"))
            : "";

    private string CurrentAttempt()
    {
        lock (_gate) return AttemptOf(_task);
    }

    private void WakeTransfer()
    {
        if (_transferSignal.CurrentCount == 0) _transferSignal.Release();
    }

    private ((long Sent, long Pending, long Rejected, DateTime? LastReceivedUtc) Counts, DateTime? LastOkUtc, string? Message) TransferSummary(string raceUid, string attempt)
    {
        DateTime? ok;
        string? message;
        lock (_gate)
        {
            ok = _lastTransferOkUtc;
            message = _transferMessage;
        }
        try
        {
            var c = Store.Transfer(raceUid, attempt);
            return ((c.Sent, c.Pending, c.Rejected, c.LastReceivedUtc), ok, message);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Log.Warn("Aktarım sayaçları okunamadı: " + ex.Message);
            return ((0, 0, 0, null), ok, message);
        }
    }

    private async Task TransferLoopAsync(CancellationToken ct)
    {
        int failures = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                bool more = false;
                AgentConfig config;
                string? key;
                PairingStateKind state;
                lock (_gate)
                {
                    config = _config.Clone();
                    key = _deviceKey;
                    state = PairingStateOf(config);
                }
                if (state == PairingStateKind.Paired && key is not null)
                {
                    var result = await TransferOnceAsync(config, key, ct).ConfigureAwait(false);
                    if (result is null) failures = 0;
                    else if (result.Value) { failures = 0; more = true; }
                    else failures++;
                }
                // Bekleyen kalmadıysa yeni okumayı (ya da 5 sn) bekler; hata varsa artan bekleme (en çok 30 sn). Sunucu gelince bekleyenler kendiliğinden gider.
                var wait = more ? TimeSpan.Zero : failures > 0 ? TimeSpan.FromSeconds(Math.Min(30, 2 * failures)) : TimeSpan.FromSeconds(5);
                if (wait > TimeSpan.Zero) await _transferSignal.WaitAsync(wait, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Düzgün kapanış; bekleyen okumalar diskte kalır, sonraki açılışta gönderilir.
        }
        catch (Exception ex)
        {
            Log.Error("Merkeze aktarım döngüsü beklenmedik hatayla durdu; servis yeniden başlatılacak", ex);
            FatalExitCode = 6;
            Faulted?.Invoke();
        }
    }

    /// <summary>Bir paket gönderir. null = gönderilecek okuma yok; true = gönderildi (başka var olabilir); false = başarısız (yeniden denenecek).</summary>
    private async Task<bool?> TransferOnceAsync(AgentConfig config, string key, CancellationToken ct)
    {
        IReadOnlyList<PendingRead> batch;
        try
        {
            batch = Store.PendingTransfer(TransferBatch);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            SetTransfer(null, "Yerel veritabanı okunamadı: " + ex.Message, warn: true);
            return false;
        }
        if (batch.Count == 0) return null;
        var r = await CentralDeviceClient.SendReadsAsync(config.ServerUrl, config.AllowDevelopmentHttp, key, batch, _options.CentralTimeout, _options.CentralHandler, ct)
            .ConfigureAwait(false);
        switch (r.State)
        {
            case CentralCallState.Ok:
            {
                var sent = batch.Select(b => b.Id).ToHashSet();
                var accepted = (r.Value!.Accepted ?? []).Where(sent.Contains).ToList();
                var rejected = (r.Value.Rejected ?? []).Where(x => sent.Contains(x.Id)).ToList();
                try
                {
                    // YALNIZCA sunucunun kalıcı kaydettiğini bildirdiği numaralar "aktarıldı" olur; yanıtta olmayanlar beklemede kalır.
                    Store.MarkTransfer(accepted, TransferStates.Sent);
                    Store.MarkTransfer([.. rejected.Select(x => x.Id)], TransferStates.Rejected);
                }
                catch (Microsoft.Data.Sqlite.SqliteException ex)
                {
                    SetTransfer(null, "Aktarım durumu yerel veritabanına yazılamadı (yeniden gönderilecek; sunucuda mükerrer oluşmaz): " + ex.Message, warn: true);
                    return false;
                }
                foreach (var x in rejected.Take(20)) Log.Warn($"Merkez okumayı REDDETTİ (yeniden gönderilmeyecek): yerel no {x.Id} — {x.Reason}");
                if (rejected.Count > 20) Log.Warn($"Merkez {rejected.Count - 20} okumayı daha reddetti.");
                Log.Info($"Merkeze aktarım: {accepted.Count} okuma onaylandı ({r.Value.Stored} yeni kayıt), {rejected.Count} reddedildi, {r.ElapsedMs} ms.");
                SetTransfer(DateTime.UtcNow, $"Merkeze aktarıldı ({accepted.Count} okuma).", warn: false);
                if (accepted.Count == 0 && rejected.Count == 0)
                {
                    SetTransfer(null, "Sunucu yanıtı okumaları onaylamadı; yeniden denenecek.", warn: true);
                    return false;
                }
                return true;
            }
            case CentralCallState.Revoked:
                // Heartbeat iptali kendisi işler (anahtar orada silinir); burada yalnızca durum yazılır.
                SetTransfer(null, "Cihaz yetkisi reddedildi: " + r.Message, warn: true);
                WakeHeartbeat();
                return false;
            default:
                SetTransfer(null, "Merkeze aktarılamadı: " + r.Message, warn: true);
                return false;
        }
    }

    private void SetTransfer(DateTime? okUtc, string message, bool warn)
    {
        string? before;
        lock (_gate)
        {
            before = _transferMessage;
            if (okUtc is not null) _lastTransferOkUtc = okUtc;
            _transferMessage = message;
        }
        // Aynı hata her denemede yazılmaz (günlük şişmesin); değişince yazılır.
        if (warn && before != message) Log.Warn("AKTARIM: " + message);
    }
}
