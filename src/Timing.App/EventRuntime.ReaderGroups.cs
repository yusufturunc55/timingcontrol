using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>Revizyon 25: reader kaydının verisinin nereden geldiği (arka planda saklanır; Dashboard'da gösterilir).</summary>
public enum ReaderSourceKind
{
    /// <summary>Kullanıcının tanımladığı fiziksel reader (gerçek IP / port; canlı bağlantı).</summary>
    LiveReader = 0,
    /// <summary>Yarışın ReaderData klasörüne konan ham veri dosyası (USB, çevrimdışı aktarım).</summary>
    ReaderDataFile = 1,
    /// <summary>Eski zamanlama programının yarış klasöründeki ham veri dosyası.</summary>
    LegacyFile = 2,
}

/// <summary>
/// Revizyon 25: Reader Yönetimi'nin bir satırı — bir ölçüm noktası altında toplanan reader / ham veri kaynağı kayıtları.
/// <list type="bullet">
/// <item>Her Finish ölçüm noktası TEK satırdır (Revizyon 31: birden fazla Finish noktası varsa her biri ayrı satır; aynı noktayı kullanan
/// mesafeler ayrı satır oluşturmaz): noktadaki tüm reader, anten ve kaynak kayıtları burada toplanır.</item>
/// <item>Diğer noktalarda her fiziksel reader kendi satırıdır; dosya kaynakları noktanın ilk (en küçük numaralı) fiziksel reader'ının
/// satırına, noktada fiziksel reader yoksa noktanın adını taşıyan tek satıra toplanır.</item>
/// </list>
/// Kayıtlar (cihaz kimliği, bağlantı, ham okumalar) arka planda ayrı kalır; yalnızca gösterim birleşir.
/// </summary>
public sealed record ReaderGroup(string Key, string Name, TimingPoint? Point, bool IsFinish, IReadOnlyList<ReaderRuntime> Members)
{
    /// <summary>Fiziksel (canlı) reader üyeleri.</summary>
    public IReadOnlyList<ReaderRuntime> Physical => [.. Members.Where(m => EventRuntime.SourceKindOf(m.Config) == ReaderSourceKind.LiveReader)];

    /// <summary>Satırın bağlantı / ayar işlemlerinde kullanılan fiziksel reader (yoksa null: yalnızca dosya kaynağı).</summary>
    public ReaderRuntime? Primary => Members.Where(m => EventRuntime.SourceKindOf(m.Config) == ReaderSourceKind.LiveReader).OrderBy(m => m.Config.Id).FirstOrDefault();

    /// <summary>Yalnızca dosya kaynaklarından oluşan satır (bağlanılacak cihaz yok).</summary>
    public bool FileOnly => Primary is null;

    /// <summary>Üyelerin bellekteki chip okuma sayaçlarının toplamı (özet önbelleğinin geçerliliği için).</summary>
    public long MemberReadSum => Members.Sum(m => m.TagReads);
}

public sealed partial class EventRuntime
{
    /// <summary>Revizyon 25: eski "(dosya)" adlı yapay reader kayıtlarının düzeltildiğini gösteren meta anahtarı.</summary>
    public const string ReaderRecordsR25Key = "reader_records_r25";

    private const string FileSuffix = " (dosya)";

    /// <summary>Reader kaydının veri kaynağı türü. Ham veri dosyasından oluşturulan kayıtlar bağlantısızdır (adres 0.0.0.0 saklanır, gösterilmez).</summary>
    public static ReaderSourceKind SourceKindOf(ReaderConfig c)
    {
        if (c.DeviceId?.StartsWith(SourceReaderPrefix, StringComparison.Ordinal) ?? false) return ReaderSourceKind.LegacyFile;
        if (c.Host != "0.0.0.0") return ReaderSourceKind.LiveReader;
        return c.DeviceId?.Contains("Eski yarış", StringComparison.OrdinalIgnoreCase) ?? false ? ReaderSourceKind.LegacyFile : ReaderSourceKind.ReaderDataFile;
    }

    /// <summary>Kullanıcıya gösterilen reader adı: eski sürümlerin eklediği "(dosya)" ibaresi gösterilmez.</summary>
    public static string DisplayName(ReaderConfig c) =>
        c.Name.EndsWith(FileSuffix, StringComparison.Ordinal) ? c.Name[..^FileSuffix.Length] : c.Name;

    /// <summary>Bilinen reader IP'si; dosya kaynağında ya da boşsa null (0.0.0.0 gösterilmez).</summary>
    public static string? KnownHost(ReaderConfig c) => SourceKindOf(c) != ReaderSourceKind.LiveReader || c.Host.Trim().Length == 0 ? null : c.Host;

    /// <summary>Bilinen port; dosya kaynağında null (varsayılan 10000 gösterilmez).</summary>
    public static int? KnownPort(ReaderConfig c) => SourceKindOf(c) != ReaderSourceKind.LiveReader || c.Port <= 0 ? null : c.Port;

    /// <summary>
    /// Revizyon 25: Reader Yönetimi satırları. Her Finish noktası tek satır; diğer noktalarda fiziksel reader başına bir satır, dosya kaynakları
    /// noktanın ilk fiziksel reader'ına (yoksa nokta adlı tek satıra) toplanır. Sıra: nokta sırası, sonra reader numarası.
    /// </summary>
    public IReadOnlyList<ReaderGroup> GetReaderGroups()
    {
        var readers = Readers;
        var points = Engine.Points.ToDictionary(p => p.Id);
        int? finishId = MainFinish?.Id;
        var groups = new List<(string Key, string Name, TimingPoint? Point, bool Finish, List<ReaderRuntime> Members, int Order)>();
        foreach (var byPoint in readers.GroupBy(r => r.Config.PointId))
        {
            points.TryGetValue(byPoint.Key, out var point);
            int order = point?.SortOrder ?? int.MaxValue;
            var members = byPoint.OrderBy(r => r.Config.Id).ToList();
            bool isFinish = point is not null && (point.Id == finishId || point.Kind == PointKind.Finish);
            if (isFinish)
            {
                // Revizyon 55: ortak Start / Finish noktası (motor parkurunda hem Start hem Finish) "Start / Finish" adıyla; kayıt ve üyeler aynı.
                groups.Add(($"P{byPoint.Key}", PointRoleName(point!), point, true, members, order));
                continue;
            }
            var physical = members.Where(m => SourceKindOf(m.Config) == ReaderSourceKind.LiveReader).ToList();
            var files = members.Where(m => SourceKindOf(m.Config) != ReaderSourceKind.LiveReader).ToList();
            if (physical.Count == 0)
            {
                groups.Add(($"P{byPoint.Key}", point?.Name ?? DisplayName(files[0].Config), point, false, files, order));
                continue;
            }
            for (int i = 0; i < physical.Count; i++)
            {
                var list = new List<ReaderRuntime> { physical[i] };
                if (i == 0) list.AddRange(files);
                groups.Add(($"R{physical[i].Config.Id}", DisplayName(physical[i].Config), point, false, list, order));
            }
        }
        return [.. groups.OrderBy(g => g.Order).ThenBy(g => g.Members.Min(m => m.Config.Id))
            .Select(g => new ReaderGroup(g.Key, g.Name, g.Point, g.Finish, g.Members))];
    }

    private readonly Dictionary<string, (long Sum, int Count, DateTime At, ReaderReadStats Stats)> _groupStats = [];

    /// <summary>Okuma özeti önbelleğini boşaltır (tanılama ve testler; sonraki çağrı veritabanından okur).</summary>
    public void InvalidateGroupStats()
    {
        lock (_groupStats) _groupStats.Clear();
    }

    /// <summary>
    /// Satırın okuma özeti (ham kayıtlardan): mükerrersiz chip okuması, benzersiz chip, gerçek son chip geçiş zamanı.
    /// Yeni okuma geldiğinde yeniden hesaplanır; aksi halde önbellekten.
    /// </summary>
    public ReaderReadStats GetGroupStats(ReaderGroup group)
    {
        long sum = group.MemberReadSum;
        lock (_groupStats)
        {
            // Canlı akışta en fazla 2 sn'de bir veritabanından okunur (arayüz her 250 ms'de sorar).
            if (_groupStats.TryGetValue(group.Key, out var cached) && cached.Count == group.Members.Count
                && (cached.Sum == sum || DateTime.UtcNow - cached.At < TimeSpan.FromSeconds(2))) return cached.Stats;
        }
        var stats = Db.ReadStatsForReaders([.. group.Members.Select(m => m.Config.Id)]);
        lock (_groupStats) _groupStats[group.Key] = (sum, group.Members.Count, DateTime.UtcNow, stats);
        return stats;
    }

    /// <summary>Tek kaynak kaydının okuma özeti (Dashboard'daki alt kaynak satırları).</summary>
    public ReaderReadStats GetReaderStats(ReaderRuntime reader) =>
        GetGroupStats(new ReaderGroup($"S{reader.Config.Id}", reader.Config.Name, null, false, [reader]));

    /// <summary>
    /// Revizyon 25: önceki sürümlerin oluşturduğu yapay reader kayıtlarını bir kez düzeltir (yarış açılırken; önce yedek alınır):
    /// "Start (dosya)" → "Start" (kaynak bilgisi DeviceId'de kalır); hiç ham kaydı olmayan yapay dosya kaydı kaldırılır
    /// (ham kaydı olan kayıt asla silinmez — veritabanı da reddeder). Fiziksel reader'lar, ham okumalar ve sonuçlar değişmez.
    /// </summary>
    public string? NormalizeReaderRecordsIfNeeded()
    {
        if (ReadOnly || Db.GetSetting(ReaderRecordsR25Key) == "1") return null;
        var readers = Readers.Select(r => r.Config).ToList();
        var renames = readers.Where(c => SourceKindOf(c) != ReaderSourceKind.LiveReader && c.Name.EndsWith(FileSuffix, StringComparison.Ordinal)).ToList();
        var empty = readers.Where(c => SourceKindOf(c) != ReaderSourceKind.LiveReader && !Db.ReaderHasHistory(c.Id)).ToList();
        if (renames.Count == 0 && empty.Count == 0)
        {
            Db.SetSetting(ReaderRecordsR25Key, "1");
            return null;
        }
        string? backup = null;
        if (RaceFolderPath is { } folder && Directory.Exists(folder))
        {
            backup = SafetyBackup(Path.Combine(folder, RaceFolder.BackupDir));
        }
        else
        {
            string dir = Path.Combine(Path.GetDirectoryName(Db.Path) ?? ".", RaceFolder.BackupDir);
            backup = SafetyBackup(dir);
        }
        _log.Warn($"Reader kayıtları düzeltiliyor (Revizyon 25): \"{Name}\". Önce yedek alındı: {backup}. Ham okumalar, fiziksel reader'lar ve sonuçlar değişmez.");
        int renamed = 0, removed = RemoveEmptyFileReaders();
        foreach (var c in renames)
        {
            if (Readers.FirstOrDefault(r => r.Config.Id == c.Id) is not { } live) continue;
            SaveReader(live.Config with { Name = DisplayName(live.Config) });
            renamed++;
        }
        Db.SetSetting(ReaderRecordsR25Key, "1");
        string summary = $"Reader kayıtları düzeltildi: {renamed} kaydın adındaki \"(dosya)\" kaldırıldı, ham kaydı olmayan {removed} yapay kayıt kaldırıldı. Yedek: {backup}";
        _log.Info(summary);
        return summary;
    }

    /// <summary>Ham satırı, geçiş dosyası aktarımı ya da saat denetimi olmayan, dosyadan oluşturulmuş (bağlantısız) reader kayıtlarını kaldırır.</summary>
    public int RemoveEmptyFileReaders()
    {
        int removed = 0;
        foreach (var c in Readers.Select(r => r.Config).Where(c => SourceKindOf(c) != ReaderSourceKind.LiveReader).ToList())
        {
            if (Db.ReaderHasHistory(c.Id) || !DeleteReader(c.Id)) continue;
            removed++;
            _log.Info($"Reader kayıtları: ham kaydı olmayan yapay dosya kaydı kaldırıldı: \"{c.Name}\" (nokta {c.PointId}).");
        }
        return removed;
    }
}
