using System.Text.Json;
using Ybt.Agent.Core.Pairing;

namespace Ybt.Agent.Core;

/// <summary>Revizyon 103: GEÇEN SPORCU sayacının Client'a giden hâli (yerel sayım; yoksa merkezin YBT.exe'den saydığı değer).</summary>
internal sealed record PassedView(int? Total, IReadOnlyList<PassedAthleteItemReply> Items, DateTime? AsOfUtc, bool Current, string Source, string Note, bool Warn,
    int? Central, bool CentralCurrent);

/// <summary>
/// Revizyon 103: yerel GEÇEN SPORCU sayımı (<see cref="PassedCounter"/>). Chip listesi merkezden YALNIZCA görevdeki özet değişince alınır ve
/// <c>Config\chip-listesi.json</c>'a yazılır; sayım Agent'ın yerel veritabanındaki okumalardan yapılır — internet kesilse de, Agent / bilgisayar
/// yeniden başlasa da sürer (yerel okumalar baştan taranır). Merkezin YBT.exe'den saydığı değer (Revizyon 99) varsa yanında ayrıca verilir.
/// </summary>
public sealed partial class AgentRuntime
{
    private sealed record ChipMapCache(DateTime Utc, string ComputerUid, string RaceUid, string Hash, IReadOnlyList<ChipMapAthlete> Athletes);

    private ChipMapCache? _chipMap;
    private readonly Lock _countGate = new();
    private PassedCounter? _counter;
    private string? _counterKey;

    private string ChipMapFile => Path.Combine(Paths.Config, "chip-listesi.json");

    /// <summary>Açılışta (eşleştirme okunduktan sonra) son alınan chip listesini okur. Bozuk dosya yok sayılır (merkezden yeniden alınır).</summary>
    private void LoadChipMap()
    {
        try
        {
            if (File.Exists(ChipMapFile) && JsonSerializer.Deserialize<ChipMapCache>(File.ReadAllText(ChipMapFile)) is { } m && m.ComputerUid == _pairing?.ComputerUid)
                _chipMap = m;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Chip listesi önbelleği okunamadı (merkezden yeniden alınacak): " + ex.Message);
        }
    }

    private void ClearChipMap()
    {
        _chipMap = null;
        try
        {
            if (File.Exists(ChipMapFile)) File.Delete(ChipMapFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Chip listesi önbelleği silinemedi: " + ex.Message);
        }
    }

    /// <summary>_gate içinde: görevdeki özet kayıtlı listeden farklıysa true (liste merkezden istenir).</summary>
    private bool ChipMapStale() =>
        _task is { ChipMapHash: { Length: > 0 } h } t && (_chipMap is null || _chipMap.RaceUid != t.RaceUid || _chipMap.Hash != h);

    private async Task RefreshChipMapAsync(AgentConfig config, string key, CancellationToken ct)
    {
        var r = await CentralDeviceClient.ChipMapAsync(config.ServerUrl, config.AllowDevelopmentHttp, key, _options.CentralTimeout, _options.CentralHandler, ct)
            .ConfigureAwait(false);
        lock (_gate)
        {
            if (!ReferenceEquals(key, _deviceKey)) return;
            if (r.State == CentralCallState.Revoked)
            {
                RevokeLocally(DateTime.UtcNow, r.Message);
                return;
            }
            if (r.State != CentralCallState.Ok || r.Value is not { RaceUid: { Length: > 0 } race, Hash: { Length: > 0 } hash } v)
            {
                if (r.State != CentralCallState.Ok) Log.Warn("Chip listesi alınamadı (son kayıtlı liste kullanılıyor): " + r.Message);
                return;
            }
            var next = new ChipMapCache(DateTime.UtcNow, _pairing?.ComputerUid ?? "", race, hash,
                [.. (v.Athletes ?? []).Where(a => a is { Key.Length: > 0, DistanceUid.Length: > 0 }).Select(a => a with { Chips = a.Chips ?? [] })]);
            try
            {
                AtomicFile.WriteJson(ChipMapFile, next);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Chip listesi önbelleği yazılamadı (yalnızca bellekte): " + ex.Message);
            }
            _chipMap = next;
            Log.Info($"Chip listesi alındı: {next.Athletes.Count} sporcu, {next.Athletes.Sum(a => a.Chips.Count)} chip.");
        }
    }

    /// <summary>
    /// Yerel sayım. Görev / liste / resmi start değişince sayaç yeniden kurulur; sonra yalnızca yeni yerel okumalar işlenir. Yerel sayım yapılamıyorsa
    /// <c>Problem</c> (Client'ta gösterilir).
    /// </summary>
    private (LocalPassedResult? Result, string? Problem) LocalPassed(RaceTask? task)
    {
        ChipMapCache? map;
        lock (_gate) map = _chipMap;
        if (task is null) return (null, null);
        if (task.DistanceDefs is null) return (null, "Merkezi sunucu yerel sayımı desteklemiyor (sunucu güncellenmeli)");
        if (task.ChipMapHash is null) return (null, "Chip listesi yok — yarışı YBT'den yeniden gönderin");
        if (map is null || map.RaceUid != task.RaceUid) return (null, "Chip listesi merkezden alınıyor");
        string key = task.RaceUid + "|" + map.Hash + "|" + JsonSerializer.Serialize(task.DistanceDefs);
        try
        {
            lock (_countGate)
            {
                if (_counter is null || _counterKey != key)
                {
                    _counter = new PassedCounter(task.DistanceDefs, map.Athletes);
                    _counterKey = key;
                }
                while (true)
                {
                    var reads = Store.ReadsForCount(task.RaceUid, _counter.LastReadId, 20_000);
                    if (reads.Count == 0) break;
                    _counter.Add(reads);
                }
                return (_counter.Result(), null);
            }
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Log.Warn("Geçen sporcu: yerel okumalar okunamadı: " + ex.Message);
            return (null, "Yerel okumalar okunamadı");
        }
    }

    /// <summary>Heartbeat'e eklenen yerel sayım (yalnızca sayılar; chip / ad yok). Sayım yapılamıyorsa null.</summary>
    private PassedReport? CurrentPassedReport()
    {
        RaceTask? task;
        lock (_gate) task = _task;
        if (task is null || LocalPassed(task).Result is not { } r) return null;
        return new PassedReport(task.RaceUid, AttemptOf(task), r.Total,
            [.. r.Items.Select(i => new PassedReportItem(i.DistanceUid, i.PointUid, i.Role, i.Count, i.Started))], DateTime.UtcNow);
    }

    /// <summary>Client gösterimi: yerel sayım varsa o (kaynak "yerel"), yoksa merkezin değeri (kaynak "merkez"). Not metni dürüst durum bildirir.</summary>
    private PassedView PassedViewFor(RaceTask? task, string attempt, bool online)
    {
        var central = PassedFor(task, attempt, online);
        var (local, problem) = LocalPassed(task);
        if (local is null)
            return new PassedView(central.Total, central.Items, central.AsOfUtc, central.Current, central.Total is null ? "" : "merkez", problem ?? "", problem is not null,
                central.Total, central.Current);
        var notes = new List<string> { "Yerel sayım (bu bilgisayarın reader'ları)" };
        bool warn = false;
        if (local.NotStarted.Count > 0)
        {
            notes.Add("Başlamamış mesafe sayılmıyor: " + string.Join(", ", local.NotStarted));
            warn = true;
        }
        if (local.Uncountable > 0)
        {
            notes.Add("Ortak Start / Finish'te Min Lap tanımsız — FINISH sayılamadı");
            warn = true;
        }
        if (local.Athletes == 0)
        {
            notes.Add("Chip listesinde bu bilgisayarın mesafelerine ait sporcu yok");
            warn = true;
        }
        if (central.Total is int c && central.Current && c != local.Total)
        {
            notes.Add($"Merkez (YBT doğrulamalı): {c:N0}");
            warn = true;
        }
        var items = local.Items.Select(i => new PassedAthleteItemReply(i.Started ? i.Distance : i.Distance + " (başlamadı)", i.Point, i.Role, i.Attempt, i.Count)).ToList();
        return new PassedView(local.Total, items, DateTime.UtcNow, true, "yerel", string.Join(" · ", notes), warn, central.Total, central.Current);
    }
}
