using System.Text.Json;
using Timing.App.Manual;
using Timing.Storage;

namespace Timing.App.Tracking;

/// <summary>Revizyon 83: geçmiş yarıştaki bir bitirenin normalleştirilmiş GERÇEK geçişleri (mesafe oranı, starttan saniye).</summary>
public sealed record HistoryRunner(GenderClass Gender, double FinishSeconds, double[] Fractions, double[] Seconds, string Name = "", string Country = "", string Bib = "");

/// <summary>Revizyon 83: geçmiş yarışın bir mesafesi (yalnızca gerçek geçişli bitirenler).</summary>
public sealed record HistoryDistance(string Name, double Meters, List<HistoryRunner> Runners, string Date = "");

/// <summary>Revizyon 83: analiz edilen geçmiş yarış (kaynak klasör + parmak izi; ham veri / sonuç DEĞİŞTİRİLMEDİ, geçici kopyadan okundu).</summary>
public sealed record HistorySource(string Folder, string EventName, long DbBytes, DateTime DbWriteUtc, List<HistoryDistance> Distances)
{
    public string Key => Path.GetFullPath(Folder).TrimEnd('\\').ToUpperInvariant();

    /// <summary>
    /// İçerik parmak izi (mesafe adı, uzunluk, bitiren sayısı, bitiriş sürelerinin toplamı). Arşivde aynı yarışın başka adla kopyası
    /// olabilir (ör. yedek klasör): aynı içerik tek yarış sayılır, test edilen yarışın kopyası geçmiş olarak modele girmez.
    /// </summary>
    public string Content => string.Join("|", Distances.OrderBy(d => d.Meters).ThenBy(d => d.Name, StringComparer.Ordinal)
        .Select(d => FormattableString.Invariant($"{d.Name}:{d.Meters:0}:{d.Runners.Count}:{Math.Round(d.Runners.Sum(r => r.FinishSeconds), 1):0.0}")));
}

/// <summary>Revizyon 83: bir mesafe sınıfı ve cinsiyet için geçmiş özet: seviye profilleri, kazanan süreleri, eğilim.</summary>
public sealed record DistanceModel(double Meters, GenderClass Gender, IReadOnlyList<PaceProfile> Levels, IReadOnlyList<double> WinnerSeconds,
    int Races, int Runners, double MedianSecondHalfRatio)
{
    /// <summary>Kestirilen bitiriş süresine en yakın seviyenin profili.</summary>
    public PaceProfile? ProfileFor(double? finishSeconds)
    {
        if (Levels.Count == 0) return null;
        if (finishSeconds is not { } f) return Levels[0];
        return Levels.MinBy(l => Math.Abs(l.MedianFinish - f));
    }

    /// <summary>Lider önbilgisi: geçmiş yarış kazananlarının medyan süresiyle en hızlı seviyenin profili.</summary>
    public PaceProfile? LeaderPrior()
    {
        if (Levels.Count == 0 || WinnerSeconds.Count == 0) return null;
        var sorted = WinnerSeconds.Order().ToList();
        return Levels[0] with { MedianFinish = sorted[sorted.Count / 2] };
    }
}

/// <summary>
/// Revizyon 83: geçmiş YBT yarış arşivlerinin analizi. Kaynak klasöre YAZILMAZ: yarış önce geçici klasöre kopyalanır (Backup / Export
/// hariç, kilit dosyası hariç), kopya açılır, gerçek geçişler okunur, kopya silinir. Sonuç önbelleği uygulama verisinde
/// (<c>parkur-takibi\gecmis-analiz.json</c>); kaynak değişmediyse (boyut + tarih) yeniden okunmaz.
/// Sporcu kimliği yarışlar arasında EŞLEŞTİRİLMEZ (göğüs no yeniden kullanılır, ad soyad kesin değildir): profil benzer seviyedeki
/// sporculardan kurulur.
/// </summary>
public sealed class HistoryAnalysis
{
    public const string CacheFolder = "parkur-takibi";
    private const string CacheFile = "gecmis-analiz.json";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public List<HistorySource> Sources { get; init; } = [];
    public BacktestSummary? Backtest { get; set; }
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;

    /// <summary>Gerçek geçişli bitireni olan, birbirinin kopyası olmayan yarış sayısı (modele ve geri teste giren).</summary>
    public int RaceCount => UniqueSources.Count;
    public int RunnerCount => UniqueSources.Sum(s => s.Distances.Sum(d => d.Runners.Count));

    public static string CachePath(string appRoot) => Path.Combine(appRoot, CacheFolder, CacheFile);

    public static HistoryAnalysis? Load(string appRoot)
    {
        string p = CachePath(appRoot);
        if (!File.Exists(p)) return null;
        try
        {
            return JsonSerializer.Deserialize<HistoryAnalysis>(File.ReadAllText(p), Json);
        }
        catch (JsonException)
        {
            return null;   // bozuk önbellek: yeniden analiz edilir (kaynak dosyalar etkilenmez)
        }
    }

    public void Save(string appRoot)
    {
        string p = CachePath(appRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        string tmp = p + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, p, overwrite: true);
    }

    /// <summary>Aynı içerikli kopyalardan yalnızca biri (klasör adına göre ilki); veri içermeyen kaynaklar atlanır.</summary>
    public IReadOnlyList<HistorySource> UniqueSources => [.. Sources.Where(s => s.Distances.Count > 0)
        .GroupBy(s => s.Content).Select(g => g.OrderBy(s => s.Key, StringComparer.Ordinal).First())];

    /// <summary>Aynı içerikli kopyalar (yalnızca tek yarışın birden çok klasörü).</summary>
    public int CopyCount => Sources.Count(s => s.Distances.Count > 0) - UniqueSources.Count;

    /// <summary>Dışlanan anahtarlar + bunlarla aynı içerikli bütün kopyaların anahtarları.</summary>
    public HashSet<string> WithCopies(IReadOnlySet<string>? keys)
    {
        var set = new HashSet<string>(keys ?? new HashSet<string>(), StringComparer.Ordinal);
        if (set.Count == 0) return set;
        var contents = Sources.Where(s => set.Contains(s.Key) && s.Distances.Count > 0).Select(s => s.Content).ToHashSet(StringComparer.Ordinal);
        foreach (var s in Sources) if (contents.Contains(s.Content)) set.Add(s.Key);
        return set;
    }

    /// <summary>
    /// Mesafe sınıfı + cinsiyet modeli. <paramref name="excludeKeys"/> içindeki kaynaklar (izlenen / oynatılan yarışın kendisi) modele
    /// GİRMEZ — test edilen yarışın verisi kendi tahminine sızmaz. Mesafe sınıfı: uzunluk farkı %2 içinde.
    /// </summary>
    public DistanceModel? ModelFor(double meters, GenderClass gender, IReadOnlySet<string>? excludeKeys = null)
    {
        if (meters <= 0) return null;
        var excluded = WithCopies(excludeKeys);
        var dists = UniqueSources.Where(s => !excluded.Contains(s.Key))
            .SelectMany(s => s.Distances).Where(d => Math.Abs(d.Meters - meters) / meters <= 0.02).ToList();
        var runners = dists.SelectMany(d => d.Runners.Where(r => gender == GenderClass.Unknown || r.Gender == gender)).ToList();
        if (runners.Count == 0) return null;
        var winners = dists.Select(d => d.Runners.Where(r => gender == GenderClass.Unknown || r.Gender == gender).Select(r => r.FinishSeconds).DefaultIfEmpty(0).Min())
            .Where(x => x > 0).ToList();
        var levels = BuildLevels(runners);
        var ratios = runners.Select(SecondHalfRatio).OfType<double>().Order().ToList();
        return new DistanceModel(meters, gender, levels, winners, dists.Count, runners.Count, ratios.Count > 0 ? ratios[ratios.Count / 2] : 0);
    }

    /// <summary>Seviye profilleri: en hızlı %5 (lider grubu, en az 3), sonra dörtte birlik dilimler. Her seviyede ortalama süre oranı eğrisi.</summary>
    public static List<PaceProfile> BuildLevels(IReadOnlyList<HistoryRunner> runners)
    {
        var sorted = runners.OrderBy(r => r.FinishSeconds).ToList();
        var groups = new List<List<HistoryRunner>>();
        int elite = Math.Max(3, sorted.Count / 20);
        groups.Add(sorted.Take(elite).ToList());
        var rest = sorted.Skip(elite).ToList();
        for (int q = 0; q < 4 && rest.Count > 0; q++)
        {
            int from = rest.Count * q / 4, to = rest.Count * (q + 1) / 4;
            if (to > from) groups.Add(rest.GetRange(from, to - from));
        }
        return [.. groups.Where(g => g.Count > 0).Select(Profile)];
    }

    private static PaceProfile Profile(List<HistoryRunner> group)
    {
        var tau = new double[PaceProfile.GridSize];
        var count = new int[PaceProfile.GridSize];
        foreach (var r in group)
        {
            // Sporcunun eğrisi: (0,0) → gerçek geçişler → (1,1); yalnızca bilinen aralık, doğrusal ara değer.
            var xs = new List<double> { 0 };
            var ys = new List<double> { 0 };
            for (int i = 0; i < r.Fractions.Length; i++)
            {
                if (r.Fractions[i] <= xs[^1] || r.Fractions[i] >= 1) continue;
                double y = r.Seconds[i] / r.FinishSeconds;
                if (y <= ys[^1] || y >= 1) continue;
                xs.Add(r.Fractions[i]);
                ys.Add(y);
            }
            xs.Add(1);
            ys.Add(1);
            for (int g = 0; g < PaceProfile.GridSize; g++)
            {
                double f = PaceProfile.GridFraction(g);
                int j = 1;
                while (j < xs.Count - 1 && xs[j] < f) j++;
                double w = xs[j] - xs[j - 1] <= 0 ? 0 : (f - xs[j - 1]) / (xs[j] - xs[j - 1]);
                tau[g] += ys[j - 1] + (ys[j] - ys[j - 1]) * w;
                count[g]++;
            }
        }
        for (int g = 0; g < tau.Length; g++) tau[g] = count[g] > 0 ? tau[g] / count[g] : PaceProfile.GridFraction(g);
        tau[0] = 0;
        tau[^1] = 1;
        for (int g = 1; g < tau.Length; g++) tau[g] = Math.Max(tau[g], tau[g - 1]);   // eğri azalmaz
        var finishes = group.Select(r => r.FinishSeconds).Order().ToList();
        return new PaceProfile(finishes[finishes.Count / 2], tau, group.Count);
    }

    /// <summary>İkinci yarı / ilk yarı süre oranı (gerçek geçişten yarıya en yakın nokta, %40–60 arası); bulunamazsa null. &gt;1 = yavaşlama.</summary>
    public static double? SecondHalfRatio(HistoryRunner r)
    {
        int best = -1;
        for (int i = 0; i < r.Fractions.Length; i++)
        {
            if (r.Fractions[i] is < 0.4 or > 0.6) continue;
            if (best < 0 || Math.Abs(r.Fractions[i] - 0.5) < Math.Abs(r.Fractions[best] - 0.5)) best = i;
        }
        if (best < 0) return null;
        double f = r.Fractions[best], t = r.Seconds[best];
        double first = t / f, second = (r.FinishSeconds - t) / (1 - f);
        return first > 0 ? second / first : null;
    }

    /// <summary>Anlık görüntüden bitirenlerin normalleştirilmiş GERÇEK geçişleri (FINISH + en az bir ara geçiş + resmi start gerekir).</summary>
    public static List<HistoryDistance> Extract(TrackingRaceData data)
    {
        var list = new List<HistoryDistance>();
        foreach (var race in data.Races.Where(r => r.Meters > 0))
        {
            var runners = new List<HistoryRunner>();
            foreach (var a in data.Athletes.Where(a => a.RaceId == race.Id && a.Finished && a.OfficialStart is not null && !a.Out))
            {
                double finish = (a.FinishTime!.Value - a.OfficialStart!.Value).TotalSeconds;
                if (finish <= 0 || race.Meters / finish > PacePredictor.MaxSpeed) continue;
                var inner = a.Passes.Where(p => p.Meters > 0 && p.Meters < race.Meters).OrderBy(p => p.Meters).ToList();
                if (inner.Count == 0) continue;
                var fr = inner.Select(p => p.Meters / race.Meters).ToArray();
                var sec = inner.Select(p => (p.Time - a.OfficialStart.Value).TotalSeconds).ToArray();
                if (sec.Any(s => s <= 0 || s >= finish)) continue;
                runners.Add(new HistoryRunner(a.Gender, finish, fr, sec, a.Name, a.Country, a.Bib));
            }
            if (runners.Count > 0) list.Add(new HistoryDistance(race.Name, race.Meters, runners, race.GunTime?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? ""));
        }
        return list;
    }

    /// <summary>Arşiv köklerindeki yarış klasörleri (YBT.db içeren).</summary>
    public static List<string> FindRaces(IEnumerable<string> roots) =>
        [.. roots.Where(Directory.Exists).SelectMany(r => RaceFolder.FindRaceFolders(r)).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>
    /// Arşivi analiz eder (arka planda çağrılmalı). Değişmemiş kaynaklar önceki analizden alınır. <paramref name="skipFolders"/> (ör. şu an
    /// açık yarış — kilitli ve canlı) okunmaz. Okunamayan yarış atlanır ve günlüğe yazılır (sessizce yok sayılmaz).
    /// </summary>
    public static async Task<HistoryAnalysis> AnalyzeAsync(IReadOnlyList<string> folders, HistoryAnalysis? previous, string tempRoot, AppLog log,
        IReadOnlySet<string>? skipFolders = null, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var result = new HistoryAnalysis { Backtest = null };
        int i = 0;
        foreach (string folder in folders)
        {
            ct.ThrowIfCancellationRequested();
            i++;
            string key = Path.GetFullPath(folder).TrimEnd('\\').ToUpperInvariant();
            if (skipFolders?.Contains(key) == true) continue;
            string db = Path.Combine(folder, RaceFolder.DbFileName);
            if (!File.Exists(db)) continue;
            var info = new FileInfo(db);
            if (previous?.Sources.FirstOrDefault(s => s.Key == key && s.DbBytes == info.Length && s.DbWriteUtc == info.LastWriteTimeUtc) is { } same)
            {
                result.Sources.Add(same);
                continue;
            }
            progress?.Report($"{i}/{folders.Count}: {Path.GetFileName(folder)} analiz ediliyor…");
            string copy = Path.Combine(tempRoot, "ybt-parkur-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyForAnalysis(folder, copy);
                await using var rt = EventRuntime.Open(Path.Combine(copy, RaceFolder.DbFileName), log, new RuntimeOptions { FolderServices = false });
                var data = TrackingRaceData.FromRuntime(rt);
                var dists = Extract(data);
                result.Sources.Add(new HistorySource(folder, rt.Name, info.Length, info.LastWriteTimeUtc, dists));
                log.Info($"Revizyon 83 parkur analizi: {rt.Name} — {dists.Count} mesafe, {dists.Sum(d => d.Runners.Count)} gerçek geçişli bitiren (kaynak değiştirilmedi, geçici kopyadan).");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException
                                           or Microsoft.Data.Sqlite.SqliteException or RaceLockedException or ArgumentException)
            {
                log.Warn($"Revizyon 83 parkur analizi: {folder} okunamadı, analize alınmadı.", ex.Message);
            }
            finally
            {
                TryDelete(copy, log);
            }
        }
        return result;
    }

    /// <summary>Analiz kopyası: Backup / Export alt klasörleri ve kilit dosyası hariç (kaynak yalnızca okunur).</summary>
    internal static void CopyForAnalysis(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(source, file);
            string top = rel.Split(Path.DirectorySeparatorChar)[0];
            if (top.Equals("Backup", StringComparison.OrdinalIgnoreCase) || top.Equals("Export", StringComparison.OrdinalIgnoreCase)) continue;
            if (file.EndsWith(RaceLock.Extension, StringComparison.OrdinalIgnoreCase)) continue;
            string dest = Path.Combine(target, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(file, dest);
            File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(file));
        }
    }

    private static void TryDelete(string dir, AppLog log)
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();   // havuzdaki boşta bağlantı geçici kopyayı kilitlemesin
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn("Parkur analizi geçici kopyası silinemedi (kaynak yarışı etkilemez): " + dir, ex.Message);
        }
    }
}
