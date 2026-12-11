using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r12): sade Mesafeler paneli — yalnızca Tüm Sporcular ve mesafe kartları, üstte yalnızca Düzenle;
    /// kart başlığı (gösterge, ad, ok), süre (başlamamışsa --:--:--), açılır TP satırlarındaki geçerli geçiş sayıları,
    /// alt satırdaki üç sayı ve Düzenle penceresi. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision12DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        // Henüz başlamamış bir mesafe (yalnızca simülasyon dosyasında): süre --:--:-- olmalı.
        var waiting = rt.SaveRace(new Race(0, "R12 Bekleyen", 0, 5000, 1, null, 0));
        await WaitFor(() => Vm.Races.Any(c => c.Id == waiting.Id), 10000);
        await Task.Delay(2500); // bağlantı göstergeleri 2 sn'de bir tazelenir
        Pump();

        var visible = Vm.Races.Where(c => c.PanelVisibility == Visibility.Visible).ToList();
        Ok(visible.Count == rt.Engine.Races.Count + 1 && visible[0].IsAll && visible.Skip(1).All(c => c.IsRace)
           && Vm.Races.Any(c => c.Id == RaceCard.UnregisteredId) && Vm.Races.Any(c => c.Id == RaceCard.UnassignedId),
            $"Panelde yalnızca Tüm Sporcular ve {visible.Count - 1} mesafe kartı; grup / Kayıtsız / Mesafesi Atanmamış kartları gizli ama süzgeç altyapısı duruyor ({Vm.Races.Count} kart listede).");
        Ok(FindName("ManageRacesButton") is Button && FindName("EditRaceButton") is null && FindName("AddRaceButton") is null && FindName("AssignRaceButton") is null,
            "Panelin üstünde yalnızca Mesafe Yönetimi ikonu (Revizyon 14: genel Düzenle düğmesi yok); Ekle, Sil ve Mesafe / Grup düğmeleri yok.");

        var cards = Vm.Races.Where(c => c.IsRace).ToList();
        var green = OpsStatus.LightBrush(ReaderLightColor.Green);
        Ok(cards.All(c => !ReferenceEquals(c.LinkBrush, green) && c.LinkTip.StartsWith("Simülasyon", StringComparison.Ordinal)),
            $"Bağlantı göstergesi simülasyonda yeşil DEĞİL (kırmızı / siyah), gerçek bağlantı gibi gösterilmiyor: \"{cards[0].LinkTip}\".");
        var started = cards.First(c => rt.Engine.Races.Single(r => r.Id == c.Id).GunTime is not null);
        var waitCard = cards.Single(c => c.Id == waiting.Id);
        Ok(waitCard.ClockText == "--:--:--" && System.Text.RegularExpressions.Regex.IsMatch(started.ClockText, @"^\d{2,}:\d{2}:\d{2}$"),
            $"Süre: başlamamış mesafe \"{waitCard.ClockText}\", \"{started.Name}\" \"{started.ClockText}\".");

        Vm.ToggleCourse(started);
        Pump();
        await Task.Delay(300);
        Pump();
        // Simülasyon başka bir iş parçacığında akmaya devam eder; sayılar yalnızca artar. Bu yüzden motor sayıları kart
        // tazelenmeden hemen önce ve hemen sonra okunur; kartta görünen değer bu iki değer arasında olmalıdır.
        var before = rt.Engine.CountAthletesAtPoints(started.Id);
        int finishedBefore = rt.Engine.GetSummary(started.Id).Finished;
        Vm.RefreshCourse(started);
        var counts = rt.Engine.CountAthletesAtPoints(started.Id);
        var summary = rt.Engine.GetSummary(started.Id);
        var finishPoint = rt.Engine.Points.Single(x => x.Kind == PointKind.Finish);
        var finishRow = started.CoursePoints.LastOrDefault(p => p.Kind == "Finish");
        bool Between(int v, int lo, int hi) => v >= lo && v <= hi;
        Ok(started.CoursePoints.Count == rt.GetCourse(started.Id).Points.Count
           && started.CoursePoints.All(p =>
           {
               int id = rt.Engine.Points.Single(x => x.Name == p.Name).Id;
               return Between(p.Passes, before.GetValueOrDefault(id), counts.GetValueOrDefault(id));
           })
           && finishRow is not null && Between(finishRow.Passes, finishedBefore, summary.Finished),
            $"\"{started.Name}\" açıldı: {string.Join(" | ", started.CoursePoints.Select(p => $"{p.Name} {p.PassesText}"))}; " +
            $"Finish satırı = finish yapan ({summary.Finished:N0}); kart altı: kayıtlı {started.Registered:N0}, start {started.Started:N0}, finish {started.Finished:N0}.");
        Pump();
        await Task.Delay(200);
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r12-01-mesafeler-paneli.png"));

        var manager = ShowDistanceManager(modal: false);
        await WaitFor(() => manager.IsVisible, 5000);
        Pump();
        var grid = FindChild<ListBox>(manager);
        int rows = grid?.Items.Count ?? -1;
        SaveWindowImage(manager, Path.Combine(outDir, "r12-02-duzenle-penceresi.png"));
        Ok(rows == rt.Engine.Races.Count + rt.Groups.Count,
            $"Düzenle penceresi: {rows} satır ({rt.Engine.Races.Count} mesafe + {rt.Groups.Count} yarış grubu); yeni, sil, sporculara ata ve parkur (kontrol noktaları) burada.");
        manager.Close();

        Vm.ToggleCourse(started);
        rt.DeleteRace(waiting.Id);
        Pump();
        return report.ToString();
    }

    private static IEnumerable<T> FindChildren<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var deeper in FindChildren<T>(child)) yield return deeper;
        }
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }
}
