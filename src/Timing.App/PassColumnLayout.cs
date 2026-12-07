using Timing.Racing;

namespace Timing.App;

/// <summary>
/// Revizyon 57: sonuç tablosundaki "NOKTALAR VE GEÇİŞ SÜRELERİ" sütununun düzen kararı (yalnızca okur; arayüzden bağımsız, birim
/// testli). Nokta adları her mesafenin motor parkur yuvalarından (<see cref="RaceEngine.GetCourseSlots"/>) gelir; sabit nokta / mesafe yok.
/// Hesap, resmi süre, ham okuma ve dışa aktarma bu sınıftan etkilenmez.
/// </summary>
public static class PassColumnLayout
{
    /// <summary>Başlıkta gösterilecek nokta adı. Ortak Start / Finish'te Start yuvası Finish noktasıdır; başlıkta "Start" yazılır
    /// (iki ayrı kutucuk: Start ve Finish). Diğer yuvalar noktanın kendi adıyla.</summary>
    public static string SlotName(CourseLayoutSlot slot) =>
        slot.Role == PointKind.Start && slot.Point.Kind != PointKind.Start ? "Start" : slot.Point.Name;

    /// <summary>Her mesafenin başlık adları, parkur sırasıyla (Start varsa, TP'ler, Finish).</summary>
    public static Dictionary<int, IReadOnlyList<string>> PointNames(RaceEngine engine) =>
        engine.Races.ToDictionary(r => r.Id, r => (IReadOnlyList<string>)[.. engine.GetCourseSlots(r.Id).Select(SlotName)]);

    /// <summary>
    /// Görünüm planı. <paramref name="visibleRaces"/> = tabloda görünen satırların mesafeleri; <paramref name="selectedRace"/> = sol
    /// panelde seçili mesafe (0 = Tüm Sporcular / grup / diğer). Seçili mesafe varsa başlık her zaman onun parkurudur. Yoksa görünen
    /// mesafelerin nokta dizileri aynıysa tek başlık; farklıysa satırlar mesafeye göre gruplanır (farklı parkurun derecesi başka
    /// noktanın başlığı altında gösterilmez). Parkuru olmayan (nokta dizisi boş) mesafe ve kayıtsız satırlar karara katılmaz.
    /// </summary>
    public static PassColumnPlan Decide(IEnumerable<int> visibleRaces, int selectedRace,
        IReadOnlyDictionary<int, IReadOnlyList<string>> names, IReadOnlyList<int> raceOrder)
    {
        bool Has(int id) => names.TryGetValue(id, out var n) && n.Count > 0;
        var orderOf = raceOrder.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
        int Order(int id) => orderOf.TryGetValue(id, out int i) ? i : int.MaxValue;
        List<int> races = selectedRace > 0 && Has(selectedRace)
            ? [selectedRace]
            : [.. visibleRaces.Where(Has).Distinct().OrderBy(Order).ThenBy(id => id)];
        bool grouped = races.Select(id => Signature(names[id])).Distinct().Count() > 1;
        int maxPoints = races.Count == 0 ? 0 : races.Max(id => names[id].Count);
        return new PassColumnPlan(grouped, races.Count > 0 ? races[0] : 0, maxPoints, races);
    }

    /// <summary>Nokta dizisinin kimliği (adlar, sırayla). Aynı dizili mesafeler tek başlığı paylaşabilir.</summary>
    public static string Signature(IReadOnlyList<string> names) => string.Join("\u001F", names);
}

/// <summary>Revizyon 57: sütun düzeni. <paramref name="HeaderRace"/> gruplanmamış görünümde başlık noktalarının mesafesi (0 = yok);
/// <paramref name="MaxPoints"/> sütun genişliği için en çok nokta sayısı; <paramref name="Races"/> mesafe sırasıyla görünen mesafeler.</summary>
public sealed record PassColumnPlan(bool Grouped, int HeaderRace, int MaxPoints, IReadOnlyList<int> Races);
