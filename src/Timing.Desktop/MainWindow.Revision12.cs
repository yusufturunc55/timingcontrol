using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using Timing.Racing;

namespace Timing.Desktop;

/// <summary>Düzenle penceresindeki satır: parkur mesafesi ya da yarış grubu.</summary>
public sealed record DistanceItem(string Kind, string Name, string Length, string Athletes, int RaceId, int GroupId);

/// <summary>
/// Revizyon 12 — sol panelin tek düğmesi "Düzenle". Panelden kaldırılan Ekle, Sil ve Mesafe / Grup işlemleri bu pencerede:
/// yeni mesafe ya da yarış grubu, mesafe ve parkur düzenleme (mevcut parkur ekranı), grup adı, silme (sporcu ve chip silinmez),
/// işaretli sporculara mesafe / grup atama. Yarış grubu ve kategori süzgeçlerinin veri altyapısı değişmedi.
/// </summary>
public partial class MainWindow
{
    private void EditRace_Click(object sender, RoutedEventArgs e)
    {
        if (NeedEvent()) ShowDistanceManager();
    }

    /// <summary>Düzenle penceresi. Panelde seçili mesafe varsa listede o seçili gelir.</summary>
    internal FormDialog ShowDistanceManager(bool modal = true)
    {
        var rt = Rt!;
        var items = new ObservableCollection<DistanceItem>();
        var d = new FormDialog(En ? "Distances" : "Mesafeler", this, 600, En ? "Close" : "Kapat", showCancel: false);
        var grid = FormDialog.MakeGrid(items,
            (En ? "TYPE" : "TÜR", nameof(DistanceItem.Kind), 120, false),
            (En ? "NAME" : "AD", nameof(DistanceItem.Name), double.NaN, false),
            (En ? "LENGTH" : "UZUNLUK", nameof(DistanceItem.Length), 90, true),
            (En ? "ATHLETES" : "SPORCU", nameof(DistanceItem.Athletes), 80, true));
        grid.SelectionMode = DataGridSelectionMode.Single;
        grid.MinHeight = 160;
        GridLook.Apply(grid);
        d.AddElement(grid);

        void Reload(int raceId, int groupId)
        {
            items.Clear();
            foreach (var r in rt.Engine.Races)
            {
                items.Add(new DistanceItem(En ? "Course distance" : "Parkur mesafesi", r.Name, r.DistanceM > 0 ? r.KmText + " km" : "—",
                    rt.Engine.GetSummary(r.Id).Registered.ToString("N0"), r.Id, 0));
            }
            var groupCounts = rt.Engine.GetPanelCounts().Groups;
            foreach (var g in rt.Groups)
            {
                items.Add(new DistanceItem(En ? "Race group" : "Yarış grubu", g.Name, "—",
                    (groupCounts.GetValueOrDefault(g.Id)?.Registered ?? 0).ToString("N0"), 0, g.Id));
            }
            grid.SelectedItem = items.FirstOrDefault(i => (raceId > 0 && i.RaceId == raceId) || (groupId > 0 && i.GroupId == groupId)) ?? items.FirstOrDefault();
        }
        DistanceItem? Selected()
        {
            if (grid.SelectedItem is DistanceItem item) return item;
            FormDialog.Error(d, Loc.T("Race.SelectFirst"));
            return null;
        }

        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        void Btn(string text, Action click, string tip = "")
        {
            var b = new Button { Content = text, Style = (Style)FindResource("MiniButton"), Margin = new Thickness(0, 0, 6, 4) };
            if (tip.Length > 0) b.ToolTip = tip;
            b.Click += (_, _) => click();
            bar.Children.Add(b);
        }
        Btn(En ? "+ New distance / group" : "+ Yeni Mesafe / Grup", () =>
        {
            var before = rt.Engine.Races.Select(r => r.Id).Concat(rt.Groups.Select(g => -g.Id)).ToHashSet();
            EditRace(null, d);
            var race = rt.Engine.Races.FirstOrDefault(r => !before.Contains(r.Id));
            var group = rt.Groups.FirstOrDefault(g => !before.Contains(-g.Id));
            Reload(race?.Id ?? 0, group?.Id ?? 0);
        });
        Btn(En ? "Edit (course)…" : "Düzenle (parkur)…", () =>
        {
            if (Selected() is not { } item) return;
            if (item.RaceId > 0 && rt.Engine.Races.FirstOrDefault(r => r.Id == item.RaceId) is { } race) EditCourse(race, d);
            else if (rt.Groups.FirstOrDefault(g => g.Id == item.GroupId) is { } group) EditGroup(group, d);
            Reload(item.RaceId, item.GroupId);
        }, En ? "Distance name, length and course (Start / TP / Finish); for a group its name" : "Mesafe adı, uzunluğu ve parkuru (Start / TP / Finish); grup için adı");
        Btn(Loc.T("Left.Delete"), async () =>
        {
            if (Selected() is not { } item) return;
            if (item.GroupId > 0)
            {
                string gm = En
                    ? $"Delete race group \"{item.Name}\"?\n\nThe {item.Athletes} athletes in it are NOT deleted; their course distance, bib numbers, chips and raw reads stay. Only the group becomes empty."
                    : $"\"{item.Name}\" yarış grubu silinsin mi?\n\nBu gruptaki {item.Athletes} sporcu SİLİNMEZ; parkur mesafesi, göğüs no, chip ve ham okumaları korunur. Yalnızca grupları boş kalır.";
                if (FormDialog.Confirm(d, gm)) DeleteGroupCore(item.GroupId, item.Name);
            }
            else
            {
                int count = rt.Engine.GetSummary(item.RaceId).Registered;
                string message = En
                    ? $"Delete \"{item.Name}\"?\n\nThe {count:N0} athletes in it are NOT deleted; their bib numbers, chips and raw reads stay. They become \"No Distance Assigned\"."
                    : $"\"{item.Name}\" silinsin mi?\n\nBu mesafedeki {count:N0} sporcu SİLİNMEZ; göğüs no, chip ve ham okumaları korunur. Sporcular \"Mesafesi Atanmamış\" olur.";
                if (FormDialog.Confirm(d, message)) await DeleteRaceCoreAsync(item.RaceId, item.Name, d);
            }
            Reload(0, 0);
        });
        Btn(En ? "Assign to athletes…" : "Sporculara Mesafe / Grup Ata…", async () =>
        {
            await AssignRaceAsync(TargetRows(), grid.SelectedItem is DistanceItem { RaceId: > 0 } sel ? sel.RaceId : null, d);
            var keep = grid.SelectedItem as DistanceItem;
            Reload(keep?.RaceId ?? 0, keep?.GroupId ?? 0);
        }, En ? "Checked (or selected) athletes in the table" : "Tablodaki işaretli (yoksa seçili) sporculara");
        d.AddElement(bar);

        grid.MouseDoubleClick += (_, _) =>
        {
            if (grid.SelectedItem is not DistanceItem item) return;
            if (item.RaceId > 0 && rt.Engine.Races.FirstOrDefault(r => r.Id == item.RaceId) is { } race) EditCourse(race, d);
            else if (rt.Groups.FirstOrDefault(g => g.Id == item.GroupId) is { } group) EditGroup(group, d);
            Reload(item.RaceId, item.GroupId);
        };

        Reload(Vm.SelectedRace is { IsRace: true } card ? card.Id : 0, 0);
        if (modal) d.ShowDialog();
        else d.Show();
        return d;
    }
}
