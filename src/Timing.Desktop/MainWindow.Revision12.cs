using System.Windows;

namespace Timing.Desktop;

/// <summary>Mesafe Düzenle penceresindeki liste satırı: parkur mesafesi ya da yarış grubu.</summary>
public sealed record DistanceItem(string Kind, string Name, string Length, string Athletes, int RaceId, int GroupId)
{
    /// <summary>Listede görünen metin: "Marathon · 42,195 km · 111 sporcu" ya da "Elite (yarış grubu) · 10 sporcu".</summary>
    public string Label => GroupId > 0
        ? $"{Name}  ({Kind.ToLowerInvariant()}) · {Athletes}"
        : $"{Name}{(Length == "—" ? "" : "  · " + Length)} · {Athletes}";
}

/// <summary>
/// Revizyon 12 — sol panelin tek düğmesi "Düzenle". Revizyon 14: Düzenle, iki bölmeli Mesafe Düzenle penceresini açar
/// (<see cref="DistanceEditorWindow"/>): solda mesafe listesi ve temel bilgiler, sağda kontrol noktaları. Yeni mesafe / grup,
/// silme (sporcu ve chip silinmez) ve işaretli sporculara atama da bu penceredendir (mevcut pencereler kullanılır).
/// </summary>
public partial class MainWindow
{
    private void EditRace_Click(object sender, RoutedEventArgs e)
    {
        if (NeedEvent()) ShowDistanceManager();
    }

    /// <summary>Mesafe kartının sağ üstündeki düzenleme ikonu: yalnızca o mesafenin küçük düzenleme penceresi.</summary>
    private void RaceEdit_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (((FrameworkElement)sender).DataContext is RaceCard { IsRace: true } card && Rt?.Engine.Races.FirstOrDefault(r => r.Id == card.Id) is { } race)
        {
            EditCourse(race);
        }
    }

    /// <summary>Tek mesafenin küçük düzenleme penceresi (sol: ad, uzunluk, durum; sağ: Start → ara noktalar → Finish).</summary>
    internal DistanceEditorWindow ShowDistanceEditor(int raceId, bool modal = true, Window? owner = null, bool setup = false) => ShowDistanceManager(modal, raceId, single: true, owner, setup);

    /// <summary>
    /// Mesafe Yönetimi (başlıktaki ikon): mesafe / grup listesi, yeni, sil, sporculara ata. <paramref name="single"/> = true ise
    /// yalnızca <paramref name="selectRaceId"/> mesafesinin küçük penceresi. Seçim verilmezse paneldeki seçili mesafe (yoksa ilki).
    /// </summary>
    internal DistanceEditorWindow ShowDistanceManager(bool modal = true, int selectRaceId = 0, bool single = false, Window? owner = null, bool setup = false)
    {
        var rt = Rt!;
        var actions = new DistanceEditorActions(
            NewDistanceOrGroup: owner => EditRace(null, owner),
            DeleteRace: (id, name, owner) => DeleteRaceCoreAsync(id, name, owner),
            DeleteGroup: (id, name) => DeleteGroupCore(id, name),
            Assign: (preselect, owner) => AssignRaceAsync(TargetRows(), preselect, owner),
            AfterSave: Vm.RefreshAllCourses);
        int raceId = selectRaceId > 0 ? selectRaceId : Vm.SelectedRace is { IsRace: true } card ? card.Id : 0;
        var d = new DistanceEditorWindow(rt, actions, owner ?? this, raceId, single, setup);
        if (modal) d.ShowDialog();
        else d.Show();
        return d;
    }
}
