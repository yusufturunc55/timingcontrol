using System.Text.Json;
using Timing.App.Manual;
using Timing.App.Tracking;
using Timing.Racing;
using Timing.Storage;

namespace Timing.App;

/// <summary>
/// Revizyon 83: Parkur Takibi'nin yarışa bağlı kısmı. Yalnızca OKUR ve yalnızca kendi ayarlarını yazar: mesafe GPX dosyası (yarış klasörü
/// <c>Import\GPX</c>, meta <c>gpx_r83_&lt;mesafe&gt;</c>) ve parkur rekorları (meta <c>course_records_r83</c>). Ham okuma, resmi start, geçiş, Gun /
/// Mat Time, sıralama, ödül, sporcu durumu DEĞİŞMEZ; tahmini konum hiçbir yere kaydedilmez.
/// </summary>
public sealed partial class EventRuntime
{
    private TrackingRaceData? _trackData;
    private long _trackVersion;
    private long _trackBuiltVersion = -1;
    // Revizyon 90: yapı değişikliği (sporcu durumu DQ / DNS / DNF / Normal, mesafe, parkur) saniyede bir sınırını BEKLEMEZ — işaretçi / kart /
    // ilk üç Yenile olmadan bir sonraki ekran turunda güncellenir. Sınır yalnızca sık gelen canlı okuma sonuçları içindir.
    private long _trackStructure;
    private long _trackBuiltStructure = -1;
    private DateTime _trackBuiltUtc;
    private readonly Lock _trackGate = new();
    private bool _trackHooked;

    /// <summary>Tanılama / test: Parkur Takibi'nin kullandığı saat (verilmezse yarış saati <see cref="Now"/>).</summary>
    public Func<DateTime>? TrackingClock { get; set; }

    public DateTime TrackingNow() => TrackingClock?.Invoke() ?? Now;

    /// <summary>
    /// Takip girdisi (önbellekli). Sonuç / yapı değişince kirlenir; en çok saniyede bir yeniden kurulur — her ekran yenilemesinde motor
    /// / veritabanı sorgulanmaz. Arka plan iş parçacığından çağrılabilir.
    /// </summary>
    public TrackingRaceData TrackingSnapshot(bool force = false)
    {
        lock (_trackGate)
        {
            if (!_trackHooked)
            {
                _trackHooked = true;
                ResultsChanged += _ => Interlocked.Increment(ref _trackVersion);
                StructureChanged += () =>
                {
                    Interlocked.Increment(ref _trackStructure);
                    Interlocked.Increment(ref _trackVersion);
                };
                ReaderChanged += _ => Interlocked.Increment(ref _trackVersion);
            }
            long v = Interlocked.Read(ref _trackVersion);
            long st = Interlocked.Read(ref _trackStructure);
            bool structural = st != _trackBuiltStructure;
            if (!force && !structural && _trackData is not null && (v == _trackBuiltVersion || DateTime.UtcNow - _trackBuiltUtc < TimeSpan.FromSeconds(1))) return _trackData;
            _trackData = TrackingRaceData.FromRuntime(this, v);
            _trackBuiltVersion = v;
            _trackBuiltStructure = st;
            _trackBuiltUtc = DateTime.UtcNow;
            return _trackData;
        }
    }

    // Takip ayarları (GPX adı, parkur rekorları) bellekte tutulur: ekran her yenilendiğinde veritabanı sorgulanmaz.
    private readonly Dictionary<string, string?> _trackMeta = [];

    private string? TrackMeta(string key)
    {
        lock (_trackMeta)
        {
            if (!_trackMeta.TryGetValue(key, out var v)) _trackMeta[key] = v = Db.GetSetting(key);
            return v;
        }
    }

    private void SetTrackMeta(string key, string value)
    {
        Db.SetSetting(key, value);
        lock (_trackMeta) _trackMeta[key] = value;
    }

    // ---------------- GPX ----------------
    private static string GpxKey(int raceId) => "gpx_r83_" + raceId.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Mesafenin GPX dosyası (yüklenmemişse / bulunamazsa null).</summary>
    public string? CourseGpxPath(int raceId)
    {
        if (TrackMeta(GpxKey(raceId)) is not { Length: > 0 } name || RaceFolderPath is not { } folder) return null;
        string p = Path.Combine(folder, "Import", "GPX", name);
        return File.Exists(p) ? p : null;
    }

    public GpxCourse? LoadCourseGpx(int raceId)
    {
        if (CourseGpxPath(raceId) is not { } p) return null;
        using var s = File.OpenRead(p);
        return GpxCourse.Parse(s);
    }

    /// <summary>
    /// GPX yükler: önce dosya okunup doğrulanır (geçersizse hiçbir şey yazılmaz), resmi uzunlukla karşılaştırılır, yarış klasörüne KOPYA
    /// yazılır (özgün dosya değişmez). Dönen metin uzunluk karşılaştırmasıdır.
    /// </summary>
    public GpxFit SaveCourseGpx(int raceId, string sourcePath)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        GpxCourse gpx;
        using (var s = File.OpenRead(sourcePath)) gpx = GpxCourse.Parse(s);
        var fit = GpxFit.Of(gpx, race.DistanceM, race.Laps);
        if (RaceFolderPath is not { } folder) throw new InvalidOperationException("Yarış klasörü bulunamadı; GPX kaydedilemez.");
        string dir = Path.Combine(folder, "Import", "GPX");
        Directory.CreateDirectory(dir);
        string name = $"mesafe-{raceId}-{DateTime.Now:yyyyMMdd-HHmmss}.gpx";
        File.Copy(sourcePath, Path.Combine(dir, name), overwrite: false);
        SetTrackMeta(GpxKey(raceId), name);
        _log.Info($"Revizyon 83: {race.Name} için GPX parkur yüklendi ({Path.GetFileName(sourcePath)} → Import\\GPX\\{name}): {fit.Text}.");
        return fit;
    }

    /// <summary>GPX bağlantısını kaldırır (dosya silinmez; şematik parkura dönülür).</summary>
    public void ClearCourseGpx(int raceId)
    {
        EnsureWritable();
        SetTrackMeta(GpxKey(raceId), "");
        _log.Info($"Revizyon 83: mesafe {raceId} GPX bağlantısı kaldırıldı (dosya Import\\GPX klasöründe duruyor).");
    }

    // ---------------- parkur rekorları ----------------
    public IReadOnlyList<RecordInfo> CourseRecords()
    {
        if (TrackMeta(RecordStore.CourseMetaKey) is not { Length: > 0 } json) return [];
        try
        {
            return JsonSerializer.Deserialize<List<RecordInfo>>(json) ?? [];
        }
        catch (JsonException ex)
        {
            _log.Warn("Revizyon 83: parkur rekoru kaydı okunamadı (yok sayıldı; yarış verisi etkilenmez).", ex.Message);
            return [];
        }
    }

    /// <summary>Mesafe + klasman için parkur rekoru.</summary>
    public RecordInfo? CourseRecordFor(string distanceName, GenderClass gender) =>
        CourseRecords().Where(r => r.Gender == gender && Race.NameKey(r.Distance) == Race.NameKey(distanceName)).OrderBy(r => r.Seconds).FirstOrDefault();

    /// <summary>Parkur rekorunu kaydeder (aynı mesafe + klasmanın öncekinin yerine). Kaynak zorunlu.</summary>
    public void SaveCourseRecord(RecordInfo record)
    {
        EnsureWritable();
        if (record.Kind != RecordScope.Course) throw new ArgumentException("Parkur rekoru bekleniyor.");
        if (record.Problem() is { } p) throw new InvalidOperationException(p);
        var list = CourseRecords().Where(r => !(r.Gender == record.Gender && Race.NameKey(r.Distance) == Race.NameKey(record.Distance))).ToList();
        list.Add(record);
        SetTrackMeta(RecordStore.CourseMetaKey, JsonSerializer.Serialize(list));
        _log.Info($"Revizyon 83: parkur rekoru kaydedildi — {record.Distance} {(record.Gender == GenderClass.Female ? "Kadın" : "Erkek")}: {record.Holder}, {record.Seconds:0.##} sn (kaynak: {record.Source}).");
    }

    public void DeleteCourseRecord(string distance, GenderClass gender)
    {
        EnsureWritable();
        var list = CourseRecords().Where(r => !(r.Gender == gender && Race.NameKey(r.Distance) == Race.NameKey(distance))).ToList();
        SetTrackMeta(RecordStore.CourseMetaKey, JsonSerializer.Serialize(list));
    }
}
