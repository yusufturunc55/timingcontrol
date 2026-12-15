using System.Text.Json;
using Ybt.Agent.Core.Pairing;

namespace Ybt.Agent.Core;

/// <summary>
/// Revizyon 99: "GEÇEN SPORCU" sayacı. Agent sayıyı HESAPLAMAZ (Client / Agent'ta sonuç motoru yok): merkezin, ana YBT.exe'nin doğrulanmış
/// geçişlerinden saydığı değer heartbeat yanıtıyla gelir. Son doğrulanmış değer yerel diske yazılır (Agent / Client yeniden açılınca korunur);
/// merkez bağlantısı kesilirse son değer "güncel değil" işaretiyle gösterilir, bağlantı gelince kendiliğinden güncellenir. Değer yalnızca aynı
/// yarış ve aynı yarış denemesi için gösterilir (sıfırlama sonrası eski denemenin sayısı yeni denemeye karışmaz).
/// </summary>
public sealed partial class AgentRuntime
{
    /// <summary>Merkezin sayımının dayandığı YBT.exe anlık görüntüsü bundan eskiyse sayı "güncel değil" sayılır.</summary>
    public static readonly TimeSpan PassedSnapshotFresh = TimeSpan.FromSeconds(60);

    private sealed record PassedCache(string ComputerUid, string RaceUid, string Attempt, int? Total, IReadOnlyList<PassedAthleteItemReply> Items,
        DateTime SnapshotUtc, long Revision, DateTime ReceivedUtc, bool SnapshotFresh);

    private PassedCache? _passed;

    private string PassedCacheFile => Path.Combine(Paths.Data, "gecen-sporcu.json");

    /// <summary>Açılışta (eşleştirme okunduktan sonra) son doğrulanmış sayıyı okur. Bozuk dosya yok sayılır (merkezden yeniden gelir).</summary>
    private void LoadPassed()
    {
        try
        {
            if (File.Exists(PassedCacheFile) && JsonSerializer.Deserialize<PassedCache>(File.ReadAllText(PassedCacheFile)) is { } p && p.ComputerUid == _pairing?.ComputerUid)
                _passed = p;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Geçen sporcu önbelleği okunamadı (merkezden yeniden alınacak): " + ex.Message);
        }
    }

    /// <summary>_gate içinde: heartbeat yanıtındaki sayı (görev alındıktan sonra). Yanıtta sayı yoksa önceki değer korunur (güncel değil olur).</summary>
    private void TakePassed(HeartbeatReply reply, DateTime now)
    {
        if (reply.PassedAthletes is not { } p || _task is not { } task) return;
        bool fresh = reply.ServerUtc - p.SnapshotUtc <= PassedSnapshotFresh;
        var next = new PassedCache(_pairing?.ComputerUid ?? "", task.RaceUid, AttemptOf(task), p.Total, p.Items ?? [], p.SnapshotUtc, p.Revision, now, fresh);
        bool changed = _passed is null || _passed.Total != next.Total || _passed.RaceUid != next.RaceUid || _passed.Attempt != next.Attempt
                       || _passed.Revision != next.Revision || _passed.SnapshotFresh != next.SnapshotFresh;
        _passed = next;
        if (!changed) return;
        try
        {
            AtomicFile.WriteJson(PassedCacheFile, next);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Geçen sporcu önbelleği yazılamadı: " + ex.Message);
        }
    }

    private void ClearPassed()
    {
        _passed = null;
        try
        {
            if (File.Exists(PassedCacheFile)) File.Delete(PassedCacheFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Geçen sporcu önbelleği silinemedi: " + ex.Message);
        }
    }

    /// <summary>Durum için: (sayı, kalemler, dayanak anı, güncel mi). Başka yarış / deneme ya da kayıt yoksa sayı null.</summary>
    private (int? Total, IReadOnlyList<PassedAthleteItemReply> Items, DateTime? AsOfUtc, bool Current) PassedFor(RaceTask? task, string attempt, bool online)
    {
        PassedCache? p;
        lock (_gate) p = _passed;
        if (p is null || task is null || p.RaceUid != task.RaceUid || p.Attempt != attempt) return (null, [], null, false);
        bool current = online && p.SnapshotFresh && DateTime.UtcNow - p.ReceivedUtc <= _options.OnlineWindow;
        return (p.Total, p.Items, p.SnapshotUtc, current);
    }
}
