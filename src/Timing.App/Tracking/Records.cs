using System.Text.Json;
using Timing.App.Manual;

namespace Timing.App.Tracking;

/// <summary>Revizyon 83: rekor türü — WR (dünya, yol yarışı) ya da CR (bu organizasyonun parkur rekoru).</summary>
public enum RecordScope
{
    World,
    Course,
}

/// <summary>Kadın rekorlarında yarış biçimi (World Athletics ayrımı): karma yarış ya da yalnız kadınların koştuğu yarış.</summary>
public enum WomenRecordCategory
{
    Mixed,
    WomenOnly,
}

/// <summary>Rekor sahibinin gerçek ara geçişi (metre, starttan saniye — kaynaktaki hassasiyetiyle).</summary>
public sealed record RecordSplit(double Meters, double Seconds);

/// <summary>
/// Revizyon 83: rekor bilgisi. Süre saniye olarak kaynaktaki hassasiyetiyle saklanır (elle girişte tam saniye). <see cref="Source"/> ZORUNLU:
/// kaynağı belirtilmemiş rekor kaydedilmez. <see cref="VerifiedOn"/> kaynağın kontrol edildiği tarih — güncelliği bilinmeyen rekor "doğrulanmadı"
/// diye gösterilir, güncel resmi rekor gibi sunulmaz.
/// </summary>
public sealed record RecordInfo(RecordScope Kind, double Meters, GenderClass Gender, double Seconds, string Holder, string Country, string Date,
    string Source, string VerifiedOn, IReadOnlyList<RecordSplit> Splits, WomenRecordCategory WomenCategory = WomenRecordCategory.Mixed, string Distance = "")
{
    public bool HasRealSplits => Splits.Count > 0;
    public double AverageSpeed => Seconds > 0 ? Meters / Seconds : 0;
    /// <summary>Ortalama pace (sn / km).</summary>
    public double PaceSecondsPerKm => Meters > 0 ? Seconds / (Meters / 1000) : 0;
    public bool Verified => VerifiedOn.Trim().Length > 0;

    public string? Problem()
    {
        if (Seconds <= 0) return "Rekor derecesi girilmedi.";
        if (Meters <= 0) return "Rekorun mesafesi bilinmiyor.";
        if (Source.Trim().Length == 0) return "Rekorun kaynağı zorunlu (doğrulanabilir kaynak belirtin).";
        if (Holder.Trim().Length == 0) return "Rekor sahibi girilmedi.";
        if (Gender == GenderClass.Unknown) return "Rekorun klasmanı (Erkek / Kadın) seçilmedi.";
        if (Meters / Seconds > PacePredictor.MaxSpeed) return "Rekor derecesi mesafeye göre imkânsız derecede hızlı.";
        double prevM = 0, prevS = 0;
        foreach (var s in Splits.OrderBy(x => x.Meters))
        {
            if (s.Meters <= prevM || s.Seconds <= prevS || s.Meters >= Meters || s.Seconds >= Seconds) return "Ara geçişler sıralı ve rekor derecesinden küçük olmalı.";
            (prevM, prevS) = (s.Meters, s.Seconds);
        }
        return null;
    }
}

/// <summary>
/// Revizyon 83: sanal rekor koşucusu. Gerçek ara geçişler varsa etap hızlarıyla, yoksa ortalama rekor temposuyla ("modellenmiş tempo")
/// ilerler; rekor süresi dolunca FINISH'te sabitlenir. Gerçek sporcuların sıralamasına GİRMEZ.
/// </summary>
public sealed class RecordRunner(RecordInfo record, double raceMeters)
{
    public RecordInfo Record { get; } = record;
    /// <summary>Gerçek ara geçiş yok: ortalama tempoyla modellenmiş.</summary>
    public bool Modeled => !Record.HasRealSplits;

    // Rekor farklı (yakın) uzunlukta koşulmuş olabilir: konum mesafe oranıyla bu parkura taşınır.
    private double Scale => raceMeters > 0 && Record.Meters > 0 ? raceMeters / Record.Meters : 1;

    private List<KnownPoint> Points()
    {
        var pts = Record.Splits.OrderBy(s => s.Meters).Select(s => new KnownPoint(s.Meters, s.Seconds)).ToList();
        pts.Add(new KnownPoint(Record.Meters, Record.Seconds));
        return pts;
    }

    /// <summary>Starttan <paramref name="seconds"/> sonra bu parkurdaki konumu (metre).</summary>
    public double MetersAt(double seconds)
    {
        if (seconds <= 0) return 0;
        if (seconds >= Record.Seconds) return raceMeters;
        var prev = new KnownPoint(0, 0);
        foreach (var p in Points())
        {
            if (seconds <= p.Seconds) return (prev.Meters + (seconds - prev.Seconds) / (p.Seconds - prev.Seconds) * (p.Meters - prev.Meters)) * Scale;
            prev = p;
        }
        return raceMeters;
    }

    /// <summary>Rekor koşucusunun bu parkurdaki <paramref name="meters"/> noktasına varış süresi (saniye).</summary>
    public double SecondsAt(double meters)
    {
        double m = meters / Scale;
        if (m <= 0) return 0;
        if (m >= Record.Meters) return Record.Seconds;
        var prev = new KnownPoint(0, 0);
        foreach (var p in Points())
        {
            if (m <= p.Meters) return prev.Seconds + (m - prev.Meters) / (p.Meters - prev.Meters) * (p.Seconds - prev.Seconds);
            prev = p;
        }
        return Record.Seconds;
    }
}

/// <summary>
/// Revizyon 83: rekor deposu. Dünya rekorları uygulama verisinde (<c>parkur-takibi\rekorlar.json</c>; yarıştan bağımsız), parkur rekorları
/// yarışın kendi meta'sında (organizasyonun parkuruna özel). Hiçbir rekor kendiliğinden / doğrulanmadan eklenmez.
/// </summary>
public static class RecordStore
{
    private const string WorldFile = "rekorlar.json";
    public const string CourseMetaKey = "course_records_r83";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string WorldPath(string appRoot) => Path.Combine(appRoot, HistoryAnalysis.CacheFolder, WorldFile);

    public static List<RecordInfo> LoadWorld(string appRoot)
    {
        string p = WorldPath(appRoot);
        if (!File.Exists(p)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<RecordInfo>>(File.ReadAllText(p)) ?? [];
        }
        catch (JsonException)
        {
            File.Copy(p, p + ".bozuk-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture), overwrite: false);
            return [];
        }
    }

    public static void SaveWorld(string appRoot, IReadOnlyList<RecordInfo> records)
    {
        foreach (var r in records)
        {
            if (r.Problem() is { } p) throw new InvalidOperationException(p);
        }
        string path = WorldPath(appRoot);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(records, Json));
        File.Move(tmp, path, overwrite: true);
    }

    private static (string Path, DateTime Stamp, List<RecordInfo> List)? s_cache;

    /// <summary>Ekran yenilemesinde dosyayı her saniye okumamak için (dosya tarihi değişince yeniden okunur).</summary>
    public static IReadOnlyList<RecordInfo> LoadWorldCached(string appRoot)
    {
        string p = WorldPath(appRoot);
        var stamp = File.Exists(p) ? File.GetLastWriteTimeUtc(p) : DateTime.MinValue;
        if (s_cache is { } c && c.Path == p && c.Stamp == stamp) return c.List;
        var list = LoadWorld(appRoot);
        s_cache = (p, stamp, list);
        return list;
    }

    public static void InvalidateWorldCache() => s_cache = null;

    /// <summary>Mesafe (uzunluk farkı %2 içinde) + klasman için dünya rekoru (kadında karma / yalnız kadın seçimine göre).</summary>
    public static RecordInfo? WorldFor(IEnumerable<RecordInfo> records, double meters, GenderClass gender, WomenRecordCategory category) =>
        records.Where(r => r.Kind == RecordScope.World && r.Gender == gender && meters > 0 && Math.Abs(r.Meters - meters) / meters <= 0.02
                           && (gender != GenderClass.Female || r.WomenCategory == category))
            .OrderBy(r => r.Seconds).FirstOrDefault();
}
