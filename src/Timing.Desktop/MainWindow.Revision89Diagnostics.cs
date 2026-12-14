using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Timing.App.Tracking;
using Timing.Protocol;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r89, --demo ile): PARKUR TAKİBİ TAM EKRAN YAYIN GÖRÜNÜMÜ. F11 ile giriş, ESC ile çıkış; menü / araç çubuğu / sağ panel /
    /// teknik yazılar / durum satırı / pencere kenarlığı gizli; üstte WR · kronometre · CR, ortada parkur, altta yan yana 3 kart; 1366×768,
    /// 1920×1080, 2560×1440, 3840×2160 boyutlarında hiçbir kart ekran dışında değil, kaydırma çubuğu yok, etiketler çakışmıyor; imleç
    /// hareketsizlikte gizleniyor; geçmiş oynatmada denetimler fare hareketinde görünüp hareketsizlikte gizleniyor; geçiş oynatmayı durdurmuyor;
    /// ham okuma ve resmi start değişmiyor. Yalnızca SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision89DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        void Click(Window w, string tag) => FindAll<Button>(w).First(x => Equals(x.Tag, tag)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        void Key(Window w, Key key)
        {
            var src = PresentationSource.FromVisual(w)!;
            w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, src, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
        }
        void MouseMove(CourseTrackingWindow w)
        {
            w.ResetMouseForDiagnostics();
            w.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, Environment.TickCount) { RoutedEvent = Mouse.PreviewMouseMoveEvent });
        }

        await WaitFor(() => rt.Engine.Races.Any(r => r.GunTime is not null), 30000);
        await WaitFor(() => rt.TrackingSnapshot(force: true).Athletes.Count(a => a.Passes.Count > 0) >= 20, 90000);
        long raw = rt.Db.StreamTagReads((_, _, _) => { });
        var guns = rt.Engine.Races.ToDictionary(r => r.Id, r => r.GunTime);

        var item = FindAll<ListBoxItem>(this).First(i => Equals(i.Tag, "tracking"));
        NavList.SelectedItem = item;
        await WaitFor(() => OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().Any(w => w.IsLoaded), 5000);
        var win = OpsWindows.OpenWindows.OfType<CourseTrackingWindow>().First();
        win.Width = 1500;
        win.Height = 900;
        Pump();
        var snap = rt.TrackingSnapshot(force: true);
        var busiest = snap.Races.Where(r => r.GunTime is not null).OrderByDescending(r => snap.Athletes.Count(a => a.RaceId == r.Id && a.Passes.Count > 0)).First();
        var raceBox = FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:race"));
        raceBox.SelectedItem = raceBox.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == busiest.Id);
        await WaitFor(() => win.LastSnapshot is { Top.Count: 3 } s && s.Race.Id == busiest.Id, 15000);
        Pump();
        bool normalFooter = win.Canvas.FooterTextDrawn;

        // ---- 1) F11: yayın görünümü
        Key(win, System.Windows.Input.Key.F11);
        Pump();
        await Task.Delay(400);
        Pump();
        var root = win.BroadcastRoot;
        Ok(win.IsBroadcast && win.WindowStyle == WindowStyle.None && win.WindowState == WindowState.Maximized && ReferenceEquals(win.Content, root),
            "F11: tam ekran yayın görünümü (çerçevesiz, ekranı kaplıyor, pencere başlığı yok).");
        string[] hiddenTags = ["track:race", "track:gender", "track:mode:live", "track:mode:history", "track:fullscreen", "track:roots", "track:source"];
        bool anyToolbar = FindAll<FrameworkElement>(root).Any(e => e.IsVisible && e.Tag is string t && hiddenTags.Contains(t));
        Ok(!anyToolbar && !FindAll<FrameworkElement>(root).Any(e => e.Tag is string t && t.StartsWith("track:card:", StringComparison.Ordinal)),
            "Üst menü, araç çubuğu, ayar düğmeleri ve sağ sporcu paneli yayın görünümünde yok.");
        var texts = FindAll<TextBlock>(root).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Ok(!texts.Any(t => t.Contains("GPX", StringComparison.OrdinalIgnoreCase) || t.Contains("yöntem", StringComparison.OrdinalIgnoreCase) || t.Contains("Şematik", StringComparison.Ordinal))
            && win.Canvas.Broadcast && !win.Canvas.FooterTextDrawn && normalFooter,
            "Teknik yazılar (tahmin yöntemi, GPX / şematik açıklaması) yayın görünümünde yazılmıyor (normal pencerede yazılıyordu).");
        var est = FindAll<TextBlock>(root).FirstOrDefault(t => Equals(t.Tag, "track:b:estimate"));
        Ok(est is { IsVisible: true } && est.Text == "CANLI KONUM TAHMİNİ", "Küçük \"CANLI KONUM TAHMİNİ\" notu görünür.");
        var sim = FindAll<Border>(root).First(b => Equals(b.Tag, "track:b:simulation"));
        Ok(!sim.IsVisible, "Canlı modda \"SİMÜLASYON\" notu yok.");
        var clock = FindAll<TextBlock>(root).First(t => Equals(t.Tag, "track:b:clock"));
        var raceText = FindAll<TextBlock>(root).First(t => Equals(t.Tag, "track:b:race"));
        Ok(clock.IsVisible && clock.Text == win.ClockText && clock.Text.Length >= 8 && raceText.Text.StartsWith(busiest.Name, StringComparison.Ordinal) && raceText.Text.EndsWith("ERKEK", StringComparison.Ordinal),
            $"Üst ortada büyük kronometre ({clock.Text}) ve mesafe + klasman ({raceText.Text}).");
        var wr = FindAll<StackPanel>(root).First(p => Equals(p.Tag, "track:b:wr"));
        var cr = FindAll<StackPanel>(root).First(p => Equals(p.Tag, "track:b:cr"));
        var wrPos = wr.TransformToAncestor(root).Transform(new Point(0, 0));
        var crPos = cr.TransformToAncestor(root).Transform(new Point(0, 0));
        Ok(wr.IsVisible && cr.IsVisible && wrPos.X < root.ActualWidth / 3 && crPos.X > root.ActualWidth * 2 / 3
            && wr.Children.OfType<TextBlock>().First().Foreground == CourseTrackingWindow.WrBlue && cr.Children.OfType<TextBlock>().First().Foreground == CourseTrackingWindow.CrPurple,
            "WR solda (mavi), CR sağda (mor).");
        var cards = FindAll<Border>(root).Where(b => b.Tag is string t && t.StartsWith("track:b:card:", StringComparison.Ordinal)).ToList();
        var top = win.LastSnapshot!.Top;
        bool cardTexts = cards.Count == 3 && Enumerable.Range(0, 3).All(i =>
        {
            var ts = FindAll<TextBlock>(cards[i]).Select(t => t.Text).ToList();
            return ts.Contains(top[i].Athlete.Name) && ts.Any(t => t.Contains("#" + top[i].Athlete.Bib, StringComparison.Ordinal))
                && new[] { "TAHMİNİ KM", "LİDERLE FARK", "PACE", "TAHMİNİ FINISH" }.All(ts.Contains);
        });
        Ok(cardTexts && cards[0].BorderBrush == CourseTrackingWindow.Gold && cards[1].BorderBrush == CourseTrackingWindow.Silver && cards[2].BorderBrush == CourseTrackingWindow.Bronze,
            "Altta 3 kart (altın / gümüş / bronz): sıra, göğüs no, ad, ülke, tahmini km, liderle fark, pace, tahmini FINISH.");
        var markers = win.Canvas.LastLabels.Select(l => l.Key).ToList();
        Ok(markers.Count(k => k.StartsWith("a:", StringComparison.Ordinal)) == 3 && (win.LastSnapshot.World is null || markers.Contains("r:wr")) && (win.LastSnapshot.Course is null || markers.Contains("r:cr")),
            $"Parkurda ilk üç ve tanımlı rekor koşucuları çiziliyor ({string.Join(", ", markers)}).");
        MainWindow.SaveWindowImage(win, Path.Combine(outDir, "r89-01-tam-ekran-gercek.png"));

        // ---- 2) Bulunduğu monitörü kaplar (Windows monitör bilgisiyle)
        var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
        var monitors = R33Monitors();
        var mon = monitors.FirstOrDefault(m => m.Handle == R33MonitorFromWindow(hwnd, 2));
        R33GetWindowRect(hwnd, out var wrect);
        Ok(mon.Handle != IntPtr.Zero && wrect.Left <= mon.Bounds.Left && wrect.Top <= mon.Bounds.Top && wrect.Right >= mon.Bounds.Right && wrect.Bottom >= mon.Bounds.Bottom,
            $"Pencere bulunduğu monitörü tamamen kaplıyor ({mon.Name}: {mon.Bounds.Right - mon.Bounds.Left} × {mon.Bounds.Bottom - mon.Bounds.Top}).");
        var second = monitors.FirstOrDefault(m => m.Handle != mon.Handle);
        if (monitors.Count < 2 || second.Handle == IntPtr.Zero)
        {
            report.AppendLine($"[ATLANDI] Bu bilgisayarda {monitors.Count} monitör algılandı: ikinci monitörde tam ekran DENETLENMEDİ (gerçek ortamda elle sınanmalı).");
        }
        else
        {
            Key(win, System.Windows.Input.Key.Escape);
            Pump();
            var toDip = PresentationSource.FromVisual(win)!.CompositionTarget!.TransformFromDevice;
            var target = toDip.Transform(new Point(second.Work.Left + 60, second.Work.Top + 60));
            win.WindowState = WindowState.Normal;
            win.Left = target.X;
            win.Top = target.Y;
            Pump();
            Key(win, System.Windows.Input.Key.F11);
            Pump();
            await Task.Delay(300);
            Pump();
            R33GetWindowRect(hwnd, out var r2);
            Ok(R33MonitorFromWindow(hwnd, 2) == second.Handle && r2.Left <= second.Bounds.Left && r2.Right >= second.Bounds.Right && r2.Bottom >= second.Bounds.Bottom,
                $"İkinci monitörde ({second.Name}) tam ekran: pencere monitörü kaplıyor.");
        }

        // ---- 3) Çözünürlükler: her şey ekrana sığar, kaydırma yok, kartlar tam, etiketler çakışmıyor
        foreach (var (w, h) in new[] { (1366.0, 768.0), (1920.0, 1080.0), (2560.0, 1440.0), (3840.0, 2160.0) })
        {
            win.ArrangeBroadcastForDiagnostics(w, h);
            var bounds = new Rect(0, 0, w, h);
            var rows = BroadcastLayout.Decide(w, h);
            var cs = FindAll<Border>(root).Where(b => b.Tag is string t && t.StartsWith("track:b:card:", StringComparison.Ordinal)).ToList();
            var rects = cs.Select(c => c.TransformToAncestor(root).TransformBounds(new Rect(c.RenderSize))).ToList();
            bool inside = rects.Count == 3 && rects.All(r => r.Width > 50 && r.Height > 30 && bounds.Contains(r));
            bool apart = rects.Count == 3 && !rects[0].IntersectsWith(rects[1]) && !rects[1].IntersectsWith(rects[2]) && rects[0].Right <= rects[1].Left && rects[1].Right <= rects[2].Left;
            var cardTextRects = cs.SelectMany(c => FindAll<TextBlock>(c).Where(t => t.ActualWidth > 0)
                .Select(t => (Card: c, R: t.TransformToAncestor(c).TransformBounds(new Rect(t.RenderSize))))).ToList();
            bool textInCards = cardTextRects.All(x => x.R.Bottom <= x.Card.ActualHeight + 0.5 && x.R.Right <= x.Card.ActualWidth + 0.5);
            bool noScroll = !FindAll<ScrollViewer>(root).Any(s => s.ComputedVerticalScrollBarVisibility == Visibility.Visible || s.ComputedHorizontalScrollBarVisibility == Visibility.Visible);
            var canvasRect = win.Canvas.TransformToAncestor(root).TransformBounds(new Rect(win.Canvas.RenderSize));
            var labels = win.Canvas.LastLabels.Select(l => l.Label).ToList();
            bool overlap = labels.Where((a, i) => labels.Skip(i + 1).Any(b => a.IntersectsWith(b))).Any();
            var leaders = win.Canvas.LastLeaders;
            bool linesClear = leaders.All(l => win.Canvas.LastLabels.Where(x => x.Key != l.Key).All(x =>
            {
                var inner = x.Label;
                inner.Inflate(-1, -1);
                return Enumerable.Range(0, 41).All(i => !inner.Contains(l.From + (l.To - l.From) * (i / 40.0)));
            }));
            bool labelsIn = labels.All(l => new Rect(0, 0, win.Canvas.ActualWidth, win.Canvas.ActualHeight).Contains(l));
            var ends = win.Canvas.EndsScreen();
            bool endsIn = ends is { } e && e.Start.X >= 0 && e.Finish.X <= win.Canvas.ActualWidth && e.Start.Y >= 0 && e.Finish.Y <= win.Canvas.ActualHeight;
            var topBox = root.Children.OfType<Viewbox>().First();
            var topGrid = (FrameworkElement)topBox.Child;
            bool topFits = FindAll<TextBlock>(topGrid).Where(t => t.ActualHeight > 0).All(t => t.TransformToAncestor(topGrid).TransformBounds(new Rect(t.RenderSize)).Bottom <= topGrid.ActualHeight + 0.5);
            var valueTexts = cs.SelectMany(c => FindAll<TextBlock>(c)).Where(t => t.ActualWidth > 0 && t.Text.Trim().Length > 0).ToList();
            var trimmed = valueTexts.Where(t =>
            {
                var probe = new TextBlock { Text = t.Text, FontSize = t.FontSize, FontWeight = t.FontWeight, FontFamily = t.FontFamily };
                probe.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return probe.DesiredSize.Width > t.ActualWidth + 0.5;
            }).Select(t => t.Text).ToList();
            bool noTrim = trimmed.Count == 0;
            Ok(Math.Abs(rows.Top + rows.Course + rows.Cards - h) < 1 && rows.Course >= h * 0.55 && canvasRect.Width >= w * 0.95 && canvasRect.Height >= rows.Course - 1,
                $"{w}×{h}: üst {rows.Top:0} + parkur {rows.Course:0} + kartlar {rows.Cards:0} = ekran yüksekliği; parkur bütün genişlikte ({canvasRect.Width:0} px).");
            Ok(inside && apart && textInCards, $"{w}×{h}: 3 kart yan yana, tamamı ekranda, yazılar kart içinde ({string.Join(" | ", rects.Select(r => $"{r.Left:0}-{r.Right:0}×{r.Top:0}-{r.Bottom:0}"))}).");
            Ok(noScroll && topBox.ActualHeight <= rows.Top + 0.5 && topFits, $"{w}×{h}: kaydırma çubuğu yok, üst şeridin bütün yazıları kendi satırına sığıyor.");
            Ok(noTrim, noTrim ? $"{w}×{h}: kart yazıları ({valueTexts.Count}) kesilmeden tam görünüyor." : $"{w}×{h}: kesilen kart yazıları: {string.Join(" · ", trimmed)}");
            Ok(!overlap && labelsIn && endsIn && linesClear && labels.Count >= 3, $"{w}×{h}: {labels.Count} etiket çakışmıyor, parkur alanında, bağlantı çizgileri başka etiketin içinden geçmiyor; START ve FINISH görünür.");
            SaveImage(root, Theme.DarkBrush("BgBrush"), Path.Combine(outDir, $"r89-02-{w:0}x{h:0}.png"));
        }
        win.RestoreBroadcastLayoutForDiagnostics();
        Pump();
        Ok(Math.Abs(root.ActualWidth - win.ActualWidth) < 2 && root.ActualHeight <= win.ActualHeight + 1 && FindAll<Border>(root).Count(b => b.Tag is string t && t.StartsWith("track:b:card:", StringComparison.Ordinal)
            && b.TransformToAncestor(root).TransformBounds(new Rect(b.RenderSize)).Bottom <= root.ActualHeight + 0.5) == 3,
            $"Gerçek pencere boyutuna dönüldü ({root.ActualWidth:0}×{root.ActualHeight:0}); kartlar ekranda.");

        // ---- 4) İmleç gizleme; canlı takip sürüyor
        var nowBefore = win.LastSnapshot!.Now;
        win.SimulateMouseIdleForDiagnostics(5);
        Ok(win.CursorHidden, "Fare 3 sn'den uzun hareketsiz: imleç gizli.");
        MouseMove(win);
        Ok(!win.CursorHidden && !win.BroadcastControlsVisible, "Fare hareket edince imleç görünür; canlı modda oynatma denetimi yok.");
        await WaitFor(() => win.LastSnapshot!.Now > nowBefore, 6000);
        Ok(win.LastSnapshot!.Now > nowBefore, "Yayın görünümünde canlı takip sürüyor (kronometre ilerliyor).");

        // ---- 5) ESC: normal pencere geri gelir
        Key(win, System.Windows.Input.Key.Escape);
        Pump();
        Ok(!win.IsBroadcast && win.WindowStyle == WindowStyle.SingleBorderWindow && win.ResizeMode == ResizeMode.CanResize && !win.CursorHidden
            && FindAll<ComboBox>(win).Any(c => Equals(c.Tag, "track:race") && c.IsVisible) && win.CardCount == 3,
            "ESC: normal pencere geri geldi (araç çubuğu ve sağ sporcu paneli görünür, imleç görünür).");

        // ---- 6) Geçmiş oynatma: yayına geçiş oynatmayı durdurmaz; denetimler fare hareketinde görünür
        Click(win, "track:mode:history");
        await WaitFor(() => win.LastSnapshot?.Now == win.Player.From, 5000);
        FindAll<ComboBox>(win).First(c => Equals(c.Tag, "track:speed")).SelectedIndex = 5;   // 50x
        Click(win, "track:play");
        await Task.Delay(800);
        var clockBefore = win.Player.Clock;
        Key(win, System.Windows.Input.Key.F11);
        Pump();
        await Task.Delay(1200);
        Pump();
        Ok(win.IsBroadcast && win.Player.Playing && win.Player.Clock > clockBefore, $"Oynatma sürerken tam ekrana geçildi: oynatma durmadı ({clockBefore:HH:mm:ss} → {win.Player.Clock:HH:mm:ss}).");
        var simBadge = FindAll<Border>(root).First(b => Equals(b.Tag, "track:b:simulation"));
        Ok(simBadge.IsVisible, "Oynatmada küçük \"SİMÜLASYON\" notu görünür.");
        MouseMove(win);
        Pump();
        var playBtn = FindAll<Button>(root).FirstOrDefault(b => Equals(b.Tag, "track:pause"));
        var timeline = FindAll<Slider>(root).FirstOrDefault(s => Equals(s.Tag, "track:timeline"));
        Ok(win.BroadcastControlsVisible && playBtn is { IsVisible: true } && timeline is { IsVisible: true }, "Fare hareket edince oynatma denetimleri (Duraklat, zaman çubuğu) görünür.");
        MainWindow.SaveWindowImage(win, Path.Combine(outDir, "r89-03-oynatma-denetimleri.png"));
        win.SimulateMouseIdleForDiagnostics(5);
        Pump();
        Ok(!win.BroadcastControlsVisible && win.CursorHidden && win.Player.Playing, "Fare hareketsiz: denetimler ve imleç gizli, oynatma sürüyor.");
        MainWindow.SaveWindowImage(win, Path.Combine(outDir, "r89-04-oynatma-tam-ekran.png"));
        var c2 = win.Player.Clock;
        Key(win, System.Windows.Input.Key.Escape);
        Pump();
        await Task.Delay(600);
        Pump();
        var bar = FindAll<Slider>(win).FirstOrDefault(s => Equals(s.Tag, "track:timeline"));
        Ok(!win.IsBroadcast && win.Player.Playing && win.Player.Clock > c2 && bar is { IsVisible: true },
            "ESC: oynatma sürüyor, oynatma çubuğu normal pencerede yerinde ve görünür.");
        Click(win, "track:stop");
        Click(win, "track:mode:live");
        Pump();

        // ---- 7) Veri değişmedi
        long rawAfter = rt.Db.StreamTagReads((_, _, _) => { });
        Ok(rawAfter >= raw && rt.Engine.Races.All(r => guns.TryGetValue(r.Id, out var g) && g == r.GunTime), "Ham okumalar ve resmi start değişmedi (yayın görünümü veri yazmaz).");
        win.Close();
        return report.ToString();
    }
}
