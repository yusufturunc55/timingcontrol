using System.Text.Json;
using Timing.Storage;

namespace Timing.App.Tracking;

/// <summary>
/// Revizyon 83: geçmiş yarış analizinin uygulama düzeyindeki sahibi (yarıştan bağımsız). Arşiv kökleri <c>parkur-takibi\arsiv-klasorleri.json</c>;
/// analiz + geri test arka planda çalışır, sonuç önbelleğe yazılır. Analiz sırasında kaynak yarış klasörlerine yazılmaz (geçici kopya).
/// </summary>
public sealed class TrackingHistoryService(string appRoot, string defaultRoot, AppLog log)
{
    private const string RootsFile = "arsiv-klasorleri.json";
    private readonly Lock _gate = new();
    private Task? _running;

    public HistoryAnalysis? Analysis { get; private set; } = HistoryAnalysis.Load(appRoot);
    public string Status { get; private set; } = "";
    public bool Busy => _running is { IsCompleted: false };
    public event Action? Changed;

    public string AppRoot => appRoot;

    public IReadOnlyList<string> Roots()
    {
        string p = Path.Combine(appRoot, HistoryAnalysis.CacheFolder, RootsFile);
        if (File.Exists(p))
        {
            try
            {
                return JsonSerializer.Deserialize<List<string>>(File.ReadAllText(p)) ?? [];
            }
            catch (JsonException)
            {
                // Bozuk liste: varsayılana dönülür (dosya bir sonraki kayıtta düzelir).
            }
        }
        return [defaultRoot];
    }

    public void SaveRoots(IEnumerable<string> roots)
    {
        string p = Path.Combine(appRoot, HistoryAnalysis.CacheFolder, RootsFile);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, JsonSerializer.Serialize(roots.Where(r => r.Trim().Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList()));
    }

    /// <summary>
    /// Analizi arka planda başlatır (zaten çalışıyorsa aynı görev). <paramref name="skipFolders"/>: açık yarışın klasörü (kilitli ve canlı;
    /// kendi tahminine sızmamalı).
    /// </summary>
    public Task AnalyzeAsync(IReadOnlySet<string>? skipFolders = null)
    {
        lock (_gate)
        {
            if (Busy) return _running!;
            _running = Task.Run(async () =>
            {
                try
                {
                    var folders = HistoryAnalysis.FindRaces(Roots());
                    SetStatus($"{folders.Count} yarış klasörü bulundu, analiz ediliyor…");
                    var progress = new Progress<string>(SetStatus);
                    var analysis = await HistoryAnalysis.AnalyzeAsync(folders, Analysis, Path.GetTempPath(), log, skipFolders, progress).ConfigureAwait(false);
                    SetStatus("Tahmin yöntemleri geçmiş yarışlarda sınanıyor…");
                    analysis.Backtest = TrackingBacktest.Run(analysis);
                    analysis.Save(appRoot);
                    Analysis = analysis;
                    SetStatus($"Analiz tamam: {analysis.RaceCount} yarış, {analysis.RunnerCount} gerçek geçişli bitiren. {analysis.Backtest.Note}");
                    log.Info("Revizyon 83 geçmiş yarış analizi: " + Status);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
                {
                    SetStatus("Analiz yapılamadı: " + ex.Message);
                    log.Error("Revizyon 83 geçmiş yarış analizi başarısız (kaynak yarışlar etkilenmedi)", ex);
                }
            });
            return _running;
        }
    }

    /// <summary>
    /// Arşivdeki bir yarışın takip girdisi (yeniden oynatma için): yarış GEÇİCİ KOPYADAN açılır, kaynak klasöre yazılmaz, kopya silinir.
    /// </summary>
    public async Task<(TrackingRaceData Data, string Key)> LoadArchiveRaceAsync(string folder)
    {
        string copy = Path.Combine(Path.GetTempPath(), "ybt-parkur-oynat-" + Guid.NewGuid().ToString("N"));
        try
        {
            HistoryAnalysis.CopyForAnalysis(folder, copy);
            await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), log, new RuntimeOptions { FolderServices = false });
            return (TrackingRaceData.FromRuntime(rt), Path.GetFullPath(folder).TrimEnd('\\').ToUpperInvariant());
        }
        finally
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();   // havuzdaki boşta bağlantı geçici kopyayı kilitlemesin
                if (Directory.Exists(copy)) Directory.Delete(copy, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Warn("Yeniden oynatma geçici kopyası silinemedi (kaynak yarışı etkilemez): " + copy, ex.Message);
            }
        }
    }

    private void SetStatus(string s)
    {
        Status = s;
        Changed?.Invoke();
    }
}
