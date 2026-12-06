using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Revizyon 50: aynı fiziksel Start / Finish ölçüm noktasını ("Start / Finish Aynı Yer") kullanan mesafeler. <see cref="Point"/> mesafelerin
/// ortak Finish noktasıdır; cihazlar nokta başına kayıtlı olduğundan bir kez seçilir ve bu mesafelerin hepsine uygulanır.
/// <see cref="FinishOnly"/>: aynı noktayı yalnızca Finish olarak kullanan (Start'ı ayrı) mesafeler — cihazlar yine aynıdır.
/// </summary>
public sealed record SharedStartFinishGroup(TimingPoint Point, IReadOnlyList<Race> Races, IReadOnlyList<Race> FinishOnly, bool IsMainFinish);

public sealed partial class EventRuntime
{
    /// <summary>
    /// Revizyon 50: ortak Start / Finish noktaları (yalnızca okur). Mesafeler Finish noktalarına göre gruplanır — fiziksel nokta kimliği (PointId)
    /// ile; aynı adlı farklı noktalar birleştirilmez. Ana makinenin ortak noktası (ana Finish) önce.
    /// </summary>
    public IReadOnlyList<SharedStartFinishGroup> GetSharedStartFinishGroups()
    {
        var races = Engine.Races;
        var finishOf = races.ToDictionary(r => r.Id, r => FinishOf(r.Id));
        int main = MainFinish?.Id ?? -1;
        return [.. races.Where(r => r.Layout == StartFinishLayout.Shared && finishOf[r.Id] is not null)
            .GroupBy(r => finishOf[r.Id]!.Id)
            .Select(g => new SharedStartFinishGroup(finishOf[g.First().Id]!, [.. g],
                [.. races.Where(r => r.Layout != StartFinishLayout.Shared && finishOf[r.Id]?.Id == g.Key)], g.Key == main))
            .OrderBy(x => x.IsMainFinish ? 0 : 1).ThenBy(x => x.Point.SortOrder).ThenBy(x => x.Point.Id)];
    }

    /// <summary>
    /// Revizyon 50: mesafenin "Start / Finish Aynı Yer" seçimi. İşaretlenince mesafe ortak halı düzenine (<see cref="StartFinishLayout.Shared"/>)
    /// geçer ve start geçişi kendi Finish noktasında aranır; parkurdaki ayrı Start noktası bu mesafenin parkurundan çıkarılır (nokta, reader'ı ve
    /// ham okumaları SİLİNMEZ; başka mesafeler kullanmaya devam eder). Ayrı Start noktasında bu mesafenin sporcularına ait okuma varsa
    /// değişiklik yapılmaz (sonuçlar sessizce değişmesin). Ortak nokta ana Finish ise ve noktada hiç bilgisayar / reader yoksa ana makine noktaya
    /// bağlanır (varsayılan; reader seçilmez). İşaret kaldırılınca düzen ayrı Start / Finish'e döner; cihazlar ve parkur korunur (Start isteğe
    /// bağlıdır, Mesafe Düzenle'den eklenir). Min Lap Time burada zorunlu tutulmaz; kurulum adımı eksik olarak gösterir.
    /// </summary>
    public Race SetSharedStartFinish(int raceId, bool shared)
    {
        EnsureWritable();
        var race = Engine.Races.FirstOrDefault(r => r.Id == raceId) ?? throw new ArgumentException("Mesafe bulunamadı.");
        var layout = shared ? StartFinishLayout.Shared : StartFinishLayout.Separate;
        if (race.Layout == layout) return race;
        if (ResultsFinal) throw new InvalidOperationException("Sonuçlar kesinleştirilmiş: Start / Finish yerleşimi değiştirilemez (start ve finiş geçişleri yeniden belirlenir).");

        var course = GetCourse(raceId);
        var starts = course.Points.Where(e => e.Point.Kind == PointKind.Start).ToList();
        if (shared && starts.Count > 0)
        {
            var chips = Engine.Athletes.Where(a => a.RaceId == raceId).Select(a => a.Id).ToList();
            foreach (var s in starts)
            {
                if (chips.Any(id => Engine.GetCrossings(id).Any(c => c.PointId == s.Point.Id)))
                {
                    throw new InvalidOperationException($"\"{race.Name}\" mesafesinin ayrı Start noktasında (\"{s.Point.Name}\") geçiş kayıtları var; " +
                        "Start / Finish aynı yer yapılamaz (geçişler silinmez, sonuç sessizce değişmez). Parkuru Mesafe Düzenle'den inceleyin.");
                }
            }
        }

        if (RaceFolderPath is { } folder && Db.RawCount > 0) SafetyBackup(Path.Combine(folder, Timing.Storage.RaceFolder.BackupDir));
        if (shared && starts.Count > 0)
        {
            SaveCourse(raceId, [.. course.Points.Where(e => e.Point.Kind != PointKind.Start).Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM))]);
        }
        var saved = SaveRaceCore(race with { Layout = layout }, requireMinLapForShared: false);

        string assigned = "";
        if (shared && FinishOf(raceId) is { } finish && finish.Id == MainFinish?.Id && !DataSourcesAt(finish.Id))
        {
            AssignInventoryDevices(finish.Id, null, []);
            assigned = " Ana makine ortak noktaya bağlandı (varsayılan; reader seçilmedi).";
        }
        _log.Info($"Revizyon 50: \"{saved.Name}\" Start / Finish {(shared ? "AYNI YER (ortak halı)" : "ayrı noktalar")} olarak kaydedildi" +
                  (shared && starts.Count > 0 ? $"; ayrı Start ({string.Join(", ", starts.Select(s => s.Point.Name))}) bu mesafenin parkurundan çıkarıldı (nokta silinmedi)" : "") +
                  "." + assigned + " Ham okumalar değişmedi; sonuçlar yeniden hesaplanır.");
        return saved;
    }

    /// <summary>Noktada bağlı bilgisayar ya da herhangi bir reader / dosya kaynağı var mı.</summary>
    private bool DataSourcesAt(int pointId)
    {
        if (Readers.Any(r => r.Config.PointId == pointId)) return true;
        var links = ComputerPointLinks();
        return Db.GetComputers().Any(c => c.PointId == pointId || links.Contains((c.Id, pointId)));
    }
}
