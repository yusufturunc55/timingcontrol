using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Revizyon 43: mesafe silinmeden önce ilişkili kayıtların özeti (yalnızca okur). Silme işlemi (<see cref="EventRuntime.DeleteRace"/>)
/// sporcuları, chip eşleşmelerini, noktaları, reader'ları ve ham okumaları SİLMEZ; sporcular "mesafesi atanmamış" olur, parkur tanımı kalkar.
/// </summary>
/// <param name="Athletes">Bu mesafedeki sporcu sayısı (silinmez, mesafesi boşalır).</param>
/// <param name="Chips">Bu mesafedeki sporculardan chip'i olanlar (chip eşleşmesi korunur).</param>
/// <param name="CoursePoints">Parkurdaki nokta sayısı (fiziksel noktalar silinmez).</param>
/// <param name="Readers">Parkurdaki noktalara bağlı reader sayısı (silinmez).</param>
/// <param name="RawReads">Bu reader'lardaki ham okuma satırı (silinmez).</param>
/// <param name="HasOfficialStart">Mesafeye resmi start verilmiş.</param>
public sealed record DistanceDeleteImpact(string Name, int Athletes, int Chips, int CoursePoints, int Readers, long RawReads, bool HasOfficialStart)
{
    /// <summary>Kullanıcıya uyarı gösterilmesi gereken ilişkili kayıt var mı.</summary>
    public bool HasRelated => Athletes > 0 || Chips > 0 || Readers > 0 || RawReads > 0 || HasOfficialStart;

    /// <summary>Kısa silme onay metni: yalnızca ilişkili kayıt sayıları; hiçbiri silinmez.</summary>
    public string Question()
    {
        if (!HasRelated) return $"\"{Name}\" silinsin mi?";
        var lines = new List<string>();
        if (Athletes > 0) lines.Add($"• {Athletes:N0} sporcu (chip'li {Chips:N0}) — silinmez, mesafesi boş kalır");
        if (Readers > 0) lines.Add($"• Parkur noktalarında {Readers} reader — silinmez");
        if (RawReads > 0) lines.Add($"• {RawReads:N0} ham okuma — silinmez");
        if (HasOfficialStart) lines.Add("• Resmi start verilmiş");
        return $"\"{Name}\" ile ilişkili kayıtlar var:\n\n{string.Join("\n", lines)}\n\nMesafe silinsin mi?";
    }
}

public sealed partial class EventRuntime
{
    /// <summary>
    /// Revizyon 43-C: kurulumda mesafenin parkur denetimi (yalnızca okur). Parkur uzunluğu (m) &gt; 0 ve makul; Start (varsa) 0 m; kontrol noktaları
    /// parkur sırasında, metresi girilmiş ve uzunluğu aşmıyor; Finish = parkur uzunluğu. Sorun yoksa null, varsa kısa açıklama.
    /// </summary>
    public string? DistanceSetupProblem(int raceId)
    {
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId);
        if (race is null) return "mesafe bulunamadı";
        if (MetreInput.CheckRaceLength(race.DistanceM, required: true) is { } lengthError) return lengthError;
        var course = GetCourse(raceId);
        if (course.Points.Count == 0 || course.Points[^1].Point.Kind != PointKind.Finish) return "parkur Finish ile bitmiyor";
        // Revizyon 50: aynı halıda start ve finiş ayrımı En Kısa Geçerli Derece olmadan güvenilir yapılamaz (start tekrar okuması finiş sayılabilir).
        if (race.Layout == StartFinishLayout.Shared && race.MinLapSeconds <= 0) return "Start / Finish aynı yerde: En Kısa Geçerli Derece girin (kalemle)";
        return ValidateDistanceCourse(raceId, [.. course.Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))], race.DistanceM);
    }

    private static string Bibs(IReadOnlyList<string> bibs) => string.Join(", ", bibs.Take(8)) + (bibs.Count > 8 ? ", …" : "");

    /// <summary>Revizyon 43: mesafe silme uyarısı için ilişkili kayıtlar (veriyi değiştirmez).</summary>
    public DistanceDeleteImpact GetDistanceDeleteImpact(int raceId)
    {
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var athletes = Engine.Athletes.Where(a => a.RaceId == raceId).ToList();
        var pointIds = GetCourse(raceId).Points.Select(p => p.Point.Id).ToHashSet();
        var readerIds = Readers.Where(r => pointIds.Contains(r.Config.PointId)).Select(r => r.Config.Id).ToList();
        long raw = readerIds.Count == 0 ? 0 : Db.ReadStatsForReaders(readerIds).RawRows;
        return new DistanceDeleteImpact(race.Name, athletes.Count, athletes.Count(a => a.ChipId.Length > 0), pointIds.Count, readerIds.Count, raw, race.GunTime is not null);
    }

    // ===================================================================== aynı fiziksel reader birden çok mesafede

    /// <summary>
    /// Revizyon 43: <paramref name="readerPointId"/> noktasındaki reader'ın başka mesafelerde de okuyabileceği noktalar. Aday = başka mesafenin
    /// parkurundaki AYNI türde (Start ↔ Start, TP ↔ TP) nokta; o mesafenin parkurunda reader'ın noktası henüz yok; adayın kendi reader'ı, ham okuması,
    /// elle / tahmini geçişi yok (veri taşınmaz, birleştirilmez). Finish noktaları burada paylaşılmaz (ana Finish zaten ortaktır; ek Finish Reader Yönetimi'nden).
    /// </summary>
    public IReadOnlyList<ReaderShareCandidate> ReaderShareCandidates(int readerPointId)
    {
        var point = Engine.Points.FirstOrDefault(p => p.Id == readerPointId);
        if (point is null || point.Kind == PointKind.Finish) return [];
        var blocked = PointsWithData();
        var result = new List<ReaderShareCandidate>();
        foreach (var race in Engine.Races)
        {
            var course = GetCourse(race.Id).Points;
            if (course.Any(e => e.Point.Id == readerPointId)) continue;
            foreach (var e in course.Where(e => e.Point.Kind == point.Kind && !blocked.Contains(e.Point.Id)))
            {
                result.Add(new ReaderShareCandidate(race.Id, race.Name, e.Point.Id, e.Point.Name, e.DistanceM));
            }
        }
        return result;
    }

    /// <summary>
    /// Revizyon 43: aynı fiziksel reader'ı başka mesafede kullanır — <paramref name="raceId"/> parkurundaki <paramref name="otherPointId"/> noktasının
    /// yerine reader'ın noktası (<paramref name="readerPointId"/>) aynı sıra ve km ile konur. Yeni reader kaydı OLUŞTURULMAZ; diğer mesafelerin parkuru,
    /// km değerleri ve ham okumalar değişmez. Yerine konan nokta başka parkurda kullanılmıyorsa ve verisi yoksa kaldırılır (boş nokta kalmaz).
    /// </summary>
    public CourseView ShareReaderPoint(int readerPointId, int raceId, int otherPointId)
    {
        EnsureWritable();
        var candidate = ReaderShareCandidates(readerPointId).FirstOrDefault(c => c.RaceId == raceId && c.PointId == otherPointId)
            ?? throw new ArgumentException("Bu nokta reader ile ortak kullanılamaz (türü farklı, verisi var ya da mesafede reader'ın noktası zaten var).");
        var race = Engine.Races.First(r => r.Id == raceId);
        var point = Engine.Points.First(p => p.Id == readerPointId);
        var items = GetCourse(raceId).Points
            .Select(e => e.Point.Id == otherPointId ? new CourseEditItem(point.Id, point.Name, point.Kind, e.DistanceM) : new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))
            .ToList();
        if (ValidateDistanceCourse(raceId, items, race.DistanceM) is { } error) throw new ArgumentException(error);
        var saved = SaveCourse(raceId, items);
        bool stillUsed = Engine.Races.Any(r => GetCourse(r.Id).Points.Any(e => e.Point.Id == otherPointId));
        if (!stillUsed && !PointsWithData().Contains(otherPointId)) DeletePoint(otherPointId);
        _log.Info($"Aynı reader ortak kullanıldı: {race.Name} parkurundaki \"{candidate.PointName}\" yerine \"{point.Name}\" ({candidate.DistanceM / 1000.0:0.###} km). " +
                  "Yeni reader kaydı oluşturulmadı; diğer parkurlar ve ham okumalar değişmedi.");
        return saved;
    }

    // ===================================================================== Revizyon 43-B: StartList mesafe sorunları

    public const string StartListIssuesKey = "startlist_distance_issues";

    /// <summary>Son StartList yüklemesinin boş / hatalı mesafe değerlerini kaydeder (yalnızca bilgi; sporcu kayıtları değişmez).</summary>
    private void SaveStartListDistanceIssues(StartListDistanceIssues issues)
    {
        Db.SetSetting(StartListIssuesKey, System.Text.Json.JsonSerializer.Serialize(issues));
        if (issues.Any) _log.Warn("StartList mesafe sütununda sorun: " + issues.Text() + ". Bu satırlar için mesafe oluşturulmadı.");
    }

    /// <summary>Son StartList yüklemesinin mesafe sorunları; kayıt yoksa ya da okunamazsa sorun yok.</summary>
    public StartListDistanceIssues GetStartListDistanceIssues()
    {
        var empty = new StartListDistanceIssues(0, [], []);
        if (Db.GetSetting(StartListIssuesKey) is not { Length: > 0 } json) return empty;
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<StartListDistanceIssues>(json) ?? empty;
        }
        catch (System.Text.Json.JsonException ex)
        {
            _log.Error("StartList mesafe sorunları okunamadı (startlist_distance_issues); yarış verileri değişmedi.", ex);
            return empty;
        }
    }

    /// <summary>Reader'ı, elle girişi ya da tahmini geçişi olan noktalar (paylaşımda yerine konmaz, silinmez).</summary>
    private HashSet<int> PointsWithData()
    {
        var ids = Db.GetReaders().Select(r => r.PointId).ToHashSet();
        foreach (var m in Db.GetManualTimes()) ids.Add(m.PointId);
        foreach (var m in Db.GetManualEntries()) ids.Add(m.PointId);
        foreach (var e in Db.GetEstimates()) ids.Add(e.PointId);
        return ids;
    }
}

/// <summary>Revizyon 43: reader'ın ortak kullanılabileceği başka mesafe noktası.</summary>
public sealed record ReaderShareCandidate(int RaceId, string RaceName, int PointId, string PointName, double DistanceM);
