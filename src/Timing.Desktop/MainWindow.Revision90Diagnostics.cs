using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.App.Processing;
using Timing.Racing;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r90, --demo ile): DQ / DNS / DNF SPORCU PARKUR TAKİBİ'NDEN ÇIKAR. Lider DQ → Yenile olmadan işaretçi / kart / ilk üç güncellenir;
    /// Geçmiş Yarış oynatmasında ileri / geri sarmada DQ sporcu görünmez; tam ekran kartlarında yok; Normal'e dönünce geri gelir; DNS / DNF aynı;
    /// ortak derece incelemesi (YBT Kontrol ile aynı kural) bu simülasyonda sporcu işaretlemez; ham okuma / resmi start değişmez. Yalnızca SİMÜLASYON.
    /// </summary>
    public async Task<string> RunRevision90DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Click(Window w, string tag) => FindAll<Button>(w).First(x => Equals(x.Tag, tag)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        await WaitFor(() => rt.Engine.Races.Any(r => r.GunTime is not null), 30000);
        await WaitFor(() => rt.TrackingSnapshot(force: true).Athletes.Count(a => a.Passes.Count > 0) >= 30, 90000);
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        var guns = rt.Engine.Races.ToDictionary(r => r.Id, r => r.GunTime);

        NavList.SelectedItem = FindAll<ListBoxItem>(this).First(i => Equals(i.Tag, "tracking"));
        await WaitFor(() => OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().Any(w => w.IsLoaded), 5000);
        var win = OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().First();
        win.Width = 1600;
        win.Height = 960;
        Pump();
        var snap0 = rt.TrackingSnapshot(force: true);
        var busiest = snap0.Races.Where(r => r.GunTime is not null).OrderByDescending(r => snap0.Athletes.Count(a => a.RaceId == r.Id && a.Passes.Count > 0)).First();
        var raceBox = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:race"));
        raceBox.SelectedItem = raceBox.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == busiest.Id);
        Pump();
        await WaitFor(() => win.LastSnapshot is { Top.Count: >= 3 }, 20000);
        Ok(win.LastSnapshot is { Top.Count: >= 3 }, $"{busiest.Name}: canlı takipte ilk üç görünüyor ({string.Join(", ", win.LastSnapshot?.Top.Select(t => "#" + t.Athlete.Bib) ?? [])}).");
        if (win.LastSnapshot is not { Top.Count: >= 3 } first) return report.ToString();

        var leader = rt.Engine.Athletes.Single(a => a.Id == first.Top[0].Athlete.Id);
        string bib = leader.Bib;
        bool Visible() => win.LastSnapshot?.Top.Any(t => t.Athlete.Id == leader.Id) == true;

        // ---- 1) lider DQ: Yenile / yeniden başlatma olmadan
        var sw = Stopwatch.StartNew();
        rt.SaveAthlete(leader with { StatusOverride = AthleteStatus.Dsq });
        await WaitFor(() => !Visible() && win.LastSnapshot is { Top.Count: >= 3 }, 5000);
        Pump();
        Ok(!Visible(), $"Lider #{bib} DQ yapıldı: {sw.ElapsedMilliseconds} ms içinde işaretçi ve kart kalktı (Yenile yok).");
        Ok(win.LastSnapshot!.Top.Count >= 3 && win.LastSnapshot.Top[0].Athlete.Id == first.Top[1].Athlete.Id,
            $"Lider sıralaması yeniden hesaplandı: yeni lider #{win.LastSnapshot.Top[0].Athlete.Bib} (önceki ikinci #{first.Top[1].Athlete.Bib}); ilk üç: {string.Join(", ", win.LastSnapshot.Top.Select(t => "#" + t.Athlete.Bib))}.");
        Ok(!win.Canvas.LastLeaders.Any(l => l.Key.Contains("#" + bib, StringComparison.Ordinal)) && FindAll<TextBlock>(win).All(t => !(t.Text ?? "").Contains("#" + bib + " ", StringComparison.Ordinal)),
            "DQ sporcunun etiketi / kartı ekranda yok.");
        SaveImage((FrameworkElement)win.Content, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, "r90-01-lider-dq.png"));

        // ---- 2) tam ekran kartlarında yok
        win.ToggleFullScreen();
        await Task.Delay(1200);
        Pump();
        Ok(win.IsBroadcast && FindAll<TextBlock>(win.BroadcastRoot).All(t => !(t.Text ?? "").Contains("#" + bib + " ", StringComparison.Ordinal)), "Tam ekran yayın kartlarında DQ sporcu yok.");
        win.ToggleFullScreen();
        Pump();

        // ---- 3) Geçmiş Yarış oynatması: ileri / geri sarmada DQ sporcu yok
        Click(win, "track:mode:history");
        await WaitFor(() => win.ReplayMode, 3000);
        bool replayOk = true;
        string seen = "";
        foreach (double f in new[] { 0.25, 0.6, 0.95, 0.4, 0.1 })
        {
            int before = win.ComputeCount;
            win.ReplayAt(win.Player.From + (win.Player.To - win.Player.From) * f);
            await WaitFor(() => win.ComputeCount > before + 1, 5000);
            Pump();
            if (Visible()) replayOk = false;
            seen += $" %{f * 100:0}:{win.LastSnapshot?.Top.Count ?? 0}";
        }
        Ok(replayOk, $"Geçmiş Yarış oynatmasında ileri / geri sarmada DQ sporcu hiçbir anda görünmüyor (ilk üç sayısı{seen}).");
        Click(win, "track:mode:live");
        await WaitFor(() => !win.ReplayMode, 3000);

        // ---- 4) Normal'e dönünce geçerli verisiyle geri gelir
        sw.Restart();
        rt.SaveAthlete(rt.Engine.Athletes.Single(a => a.Id == leader.Id) with { StatusOverride = null });
        await WaitFor(Visible, 5000);
        Ok(Visible(), $"#{bib} Normal'e alındı: {sw.ElapsedMilliseconds} ms içinde yeniden takipte.");

        // ---- 5) DNS / DNF aynı
        foreach (var st in new[] { AthleteStatus.Dns, AthleteStatus.Dnf })
        {
            rt.SaveAthlete(rt.Engine.Athletes.Single(a => a.Id == leader.Id) with { StatusOverride = st });
            await WaitFor(() => !Visible(), 5000);
            Ok(!Visible(), $"{st}: #{bib} takipten çıktı.");
            rt.SaveAthlete(rt.Engine.Athletes.Single(a => a.Id == leader.Id) with { StatusOverride = null });
            await WaitFor(Visible, 5000);
        }

        // ---- 6) ortak derece incelemesi: tutarlı simülasyon verisinde kimse işaretlenmez (hızlı sporcu otomatik şüpheli değil)
        var review = DegreeReview.Run(rt);
        Ok(review.Items.All(i => i.RaceId != busiest.Id) && review.ContradictedFinishes.Count == 0,
            $"Ortak derece incelemesi (YBT Kontrol ile aynı kural): tutarlı simülasyonda inceleme listesi boş ({review.Items.Count()} sporcu).");

        long rawNow = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(rawNow >= raw, $"Ham okumalar silinmedi ({raw:N0} → {rawNow:N0}; simülasyon okuma eklemeye devam edebilir).");
        Ok(rt.Engine.Races.All(r => guns.TryGetValue(r.Id, out var g) && g == r.GunTime), "Resmi startlar değişmedi.");
        win.Close();
        return report.ToString();
    }
}
