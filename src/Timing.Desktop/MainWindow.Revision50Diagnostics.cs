using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r50, --demo OLMADAN, ayrı --data-root zorunlu): kurulum sihirbazında "Start / Finish Aynı Yer" onay kutusu ve Reader adımında
    /// tek "Ortak Start / Finish" alanı. Senaryo: StartList'ten 5K / 10K / 21K; üçü işaretlenir → tek alan, Ana Makine varsayılan, üç reader bir kez
    /// seçilir ve bütün mesafelere uygulanır; işaret kaldırılınca yeniden değerlendirme; yeniden açılışta kalıcılık. Onay kutusu tıklaması WPF
    /// yönlendirilmiş olayıyla üretilir (gerçek fare değil). Reader'a bağlanılmaz; envanter adresleri boş.
    /// </summary>
    public async Task<string> RunRevision50DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        Ok(!string.Equals(Path.GetFullPath(Vm.Paths.RacesRoot).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase),
            "Yarış kökü ayrı tanılama klasöründe.");

        await Vm.NewSetupRaceAsync("R50 Yaris", new DateTime(2027, 5, 9), "");
        var rt = Rt!;
        string list = Path.Combine(outDir, "r50-startlist.xlsx");
        WriteStartList(list, ["Bib", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"], n => (n % 3) switch { 0 => "5K", 1 => "10K", _ => "21K" });
        await LoadStartList(rt, list);
        foreach (var r in rt.Engine.Races) rt.SaveAwardRules(new Timing.App.Manual.AwardRules(r.Id, 0, 0, 0, 0, 0, 0));
        var main = rt.MainFinish!;
        Ok(rt.Engine.Races.Count == 3 && rt.Engine.Races.All(r => r.Layout == StartFinishLayout.Separate) && rt.Readers.Count == 0,
            "Yeni yarış: 3 mesafe, hepsi ayrı Start / Finish (önceki yarıştan seçim ya da cihaz gelmedi).");

        var w = ShowSetupWizard()!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        w.Go(SetupStep.Distances);
        Pump();
        Ok(w.DistanceHeaders().Contains(SetupWizardWindow.SharedColumnHeader), "Mesafeler tablosunda \"Start / Finish Aynı Yer\" sütunu var: " + string.Join(" | ", w.DistanceHeaders()));
        var boxes = SharedBoxes(w);
        Ok(boxes.Count == 3 && boxes.All(b => b.IsChecked != true && b.IsEnabled), $"Her mesafede bağımsız, işaretsiz onay kutusu ({boxes.Count}).");

        // ---- 1) Üç mesafe işaretlenir (WPF tıklama olayı)
        foreach (string name in new[] { "5K", "10K", "21K" }) ClickShared(w, name);
        Pump();
        Ok(rt.Engine.Races.All(r => r.Layout == StartFinishLayout.Shared) && SharedBoxes(w).All(b => b.IsChecked == true),
            "Onay kutuları işaretlendi: üç mesafe ortak Start / Finish olarak kaydedildi.");
        var row5 = w.DistanceGridRows().Single(r => r.Name == "5K");
        Ok(!row5.Ok && row5.Status.Contains("En Kısa Geçerli Derece", StringComparison.Ordinal) && row5.Course.StartsWith("Start (Finish ile aynı yer", StringComparison.Ordinal),
            $"Min Lap girilmeden durum kırmızı: \"{row5.Status}\"; parkur: \"{row5.Course}\".");
        foreach (var r in rt.Engine.Races.ToList()) rt.SaveRace(r with { MinLapSeconds = 600 });
        w.Go(SetupStep.Distances);
        Pump();
        Ok(w.DistanceGridRows().All(r => r.Ok && r.Shared), "En Kısa Geçerli Derece girildi: üç mesafe Tamam, işaretler korundu.");
        // ---- 1a) Revizyon 57: ortak Start / Finish ana tabloda iki ayrı nokta kutucuğu (Start ve Finish; aynı fiziksel nokta)
        await WaitFor(() => rt.Engine.Races.All(r => AthleteRow.Layouts.TryGetValue(r.Id, out var l) && l.Count >= 2 && l[0].PointId == l[^1].PointId), 10000);
        var mainCard = Vm.SelectedRace;
        foreach (var r in rt.Engine.Races.ToList())
        {
            Vm.SelectedRace = Vm.Races.First(c => c.Id == r.Id);
            RefreshFilter();
            Pump();
            var head = PassesHeaderForDiagnostics!;
            var hs = head.Slots;
            int shown = head.Boxes.Items.Count;   // başlık kutucuğu öğeleri (pencere çizilmeden de sayılır)
            Ok(hs.Count >= 2 && hs[0].Name == "Start" && hs[0].PointId == hs[^1].PointId && shown == hs.Count && hs[^1].Name != "Start",
                $"Revizyon 57: {r.Name} ortak Start / Finish ana tabloda ayrı sütunlar: {string.Join(" | ", hs.Select(s => s.Name))} ({shown} kutucuk).");
        }
        Vm.SelectedRace = mainCard;
        RefreshFilter();
        SaveWindowImage(w, Path.Combine(outDir, "r50-01-mesafeler.png"));

        // ---- 1b) Revizyon 52: işaretli mesafede Mesafe Düzenle ayrı Start eklemez (kullanıcının hatası: her mesafeye yeni Start oluşuyordu)
        var k5race = rt.Engine.Races.Single(r => r.Name == "5K");
        var ed = ShowDistanceEditor(k5race.Id, modal: false, owner: w, setup: true);
        await WaitFor(() => ed.IsLoaded, 5000);
        Pump();
        Ok(!ed.AddStartEnabled && ed.AddStart() is null && rt.Engine.Points.All(p => p.Kind != PointKind.Start),
            "Ortak Start / Finish işaretli 5K'da \"Start Ekle\" kapalı; ayrı Start noktası oluşmadı.");
        // Revizyon 53: Mesafe Düzenle'de Start (0 m) en üstte, Finish en altta — ikisi ayrı satır, Start'ın noktası Finish noktası.
        Ok(ed.Rows.Count == 2 && ed.Rows[0] is { Kind: PointKind.Start, IsSharedMat: true, Km: "0" } s0 && s0.PointId == main.Id
           && ed.Rows[1] is { Kind: PointKind.Finish, IsFixed: true } f1 && f1.PointId == main.Id && !ed.Remove(ed.Rows[0]),
            $"Mesafe Düzenle: Start (0 m) ve Finish ayrı satırlarda ({string.Join(" | ", ed.Rows.Select(r => $"{r.KindText} {r.Km}"))}); Start silinemez.");
        SaveWindowImage(ed, Path.Combine(outDir, "r50-01b-mesafe-duzenle.png"));
        ed.AddPoint("TP 3000", "3000");
        Ok(ed.Save() && ed.Rows.Count == 3 && ed.Rows[0].IsSharedMat && ed.Rows[1].Name == "TP 3000" && ed.Rows[2].Kind == PointKind.Finish
           && rt.Engine.Points.All(p => p.Kind != PointKind.Start),
            "Ara TP eklenip kaydedildi: Start → TP 3000 → Finish; ayrı Start noktası oluşmadı.");
        if (ed.IsLoaded) ed.Close();
        var tp = rt.Engine.Points.Single(p => p.Name == "TP 3000");

        // ---- 2) Reader adımı: tek ortak alan, Ana Makine varsayılan
        w.Go(SetupStep.Readers);
        Pump();
        var cards = FindAll<Border>(w).Where(b => b.Tag is string t && t.StartsWith("sharedsf:", StringComparison.Ordinal)).ToList();
        string races = FindAll<TextBlock>(w).FirstOrDefault(t => t.Tag is string s && s == "sharedraces:" + main.Id)?.Text ?? "";
        Ok(w.Step == SetupStep.Readers && cards.Count == 1 && (string)cards[0].Tag == "sharedsf:" + main.Id,
            $"Reader adımında TEK \"Ortak Start / Finish\" alanı ({cards.Count}); üç ayrı Start / Finish yapılandırması yok.");
        Ok(races.Contains("5K", StringComparison.Ordinal) && races.Contains("10K", StringComparison.Ordinal) && races.Contains("21K", StringComparison.Ordinal),
            "Alan kullanan mesafeleri gösteriyor: " + races);
        // Revizyon 54: ortak Start / Finish ana makinede — kurulumda bilgisayar / reader SEÇİMİ İSTENMEZ (reader ana ekrandan IP ile bağlanır).
        Ok(w.MainDirectCardIds.Contains(main.Id) && !w.PointCardIds.Contains(main.Id)
           && FindAll<TextBlock>(w).Any(t => t.Tag is string m && m == "maindirect:" + main.Id),
            "Ortak Start / Finish kartı: \"Ana Makine\" — bilgisayar / reader seçim kutusu yok.");
        Ok(rt.GetDeviceTree().AllProblems() is { Count: 1 } onlyTp && onlyTp[0].StartsWith(tp.Name, StringComparison.Ordinal),
            $"Reader'sız ortak nokta kurulumu engellemiyor; yalnızca 5K'nın TP'si eksik ({string.Join("; ", rt.GetDeviceTree().AllProblems())}).");

        // ---- 3) Ana ekrandan Reader Ekle: IP ile doğrudan bağlantı (yerel test dinleyicisi; gerçek IPICO cihazı yok), iki reader ana makinede
        _skipReaderQuestions = true;
        var l1 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        var l2 = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l1.Start();
        l2.Start();
        int p1 = ((System.Net.IPEndPoint)l1.LocalEndpoint).Port, p2 = ((System.Net.IPEndPoint)l2.LocalEndpoint).Port;
        try
        {
            ShowAddReader("127.0.0.1", null, p1);
            var first = LastAddedReader!;
            ShowAddReader("127.0.0.1", null, p2);
            var second = LastAddedReader!;
            ShowAddReader("127.0.0.1", null, p1);   // aynı cihaz tekrar → aynı kayıt
            var repeat = LastAddedReader!;
            using var c1 = await l1.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
            using var c2 = await l2.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(10));
            await WaitFor(() => first.Reader.State == Timing.Reader.ConnectionState.Connected && second.Reader.State == Timing.Reader.ConnectionState.Connected, 10000);
            Ok(first.Created && second.Created && !repeat.Created && repeat.Reader.Config.Id == first.Reader.Config.Id
               && first.Reader.Config.PointId == main.Id && first.Reader.Config.ComputerName.Length == 0 && rt.Readers.Count(r => r.Config.PointId == main.Id) == 2,
                $"Reader Ekle: varsayılan nokta ortak Start / Finish, bilgisayar sorulmadı, 2 reader bağlandı, aynı IP tekrar → aynı kayıt ({rt.Readers.Count} kayıt).");
            Vm.SelectedTab = 1;
            _cardShape = "";
            RefreshReaderCards();
            Pump();
            var readerCards = FindAll<Border>(this).Where(b => b.Tag is string t && t.StartsWith("readercard:", StringComparison.Ordinal)).ToList();
            Ok(readerCards.Count == 2, $"Sonuç tablosunun üstünde fiziksel reader başına TEK kart ({readerCards.Count}); 3 mesafe ortak kullansa da kopya yok.");
            var light = rt.GetReaderLight(first.Reader);
            Ok(light.Color == ReaderLightColor.Red && readerCards.All(c => c.BorderBrush == OpsStatus.LightBrush(ReaderLightColor.Red)),
                $"Bağlı ama saat doğrulanmadı → kırmızı (yeşil değil): {light.Detail}");
            SaveWindowImage(this, Path.Combine(outDir, "r54-01-reader-kartlari.png"));

            var menu = BuildReaderMenu(first.Reader);
            var items = menu.Items.OfType<MenuItem>().ToDictionary(i => (string)i.Tag, i => i);
            // Revizyon 81: START görevi olan reader'da ek "Start Vermeye Hazır" (kırmızıda pasif) — mevcut beş seçenek aynen korunur.
            bool startRole = rt.HasStartRole(first.Reader);
            Ok(startRole == items.ContainsKey("startprep") && (!startRole || !items["startprep"].IsEnabled),
                "START görevi olan reader'da \"Start Vermeye Hazır\" var; saat doğrulanmadığı için (kırmızı) pasif.");
            items.Remove("startprep");
            Ok(items.Keys.Order().SequenceEqual(new[] { "clear", "clock", "connect", "delete", "settings" }) && (string)items["connect"].Header == "Bağlantıyı Kes"
               && !items["clear"].IsEnabled && items["clock"].IsEnabled && items["settings"].IsEnabled && items["delete"].IsEnabled,
                "Sağ tık menüsü: Bağlantıyı Kes, Ayarlar, Reader'ı Temizle (pasif: komut doğrulanmadı), Zamanı Eşitle, Sil.");
            ShowReaderSettings(first.Reader.Config.Id);
            ShowSyncClock(first.Reader.Config.Id);
            Ok(LastClockResult is { Done: false } && rt.GetReaderLight(first.Reader).Color != ReaderLightColor.Green,
                "Zamanı Eşitle: saat ayarlama komutu doğrulanmadığından başarılı gösterilmedi, gösterge yeşile dönmedi.");
            ToggleReaderConnection(second.Reader.Config.Id);
            await WaitFor(() => !second.Reader.HasSession && second.Reader.State == Timing.Reader.ConnectionState.Disconnected, 5000);
            Ok(second.Reader.State == Timing.Reader.ConnectionState.Disconnected && rt.GetReaderLight(second.Reader).Color == ReaderLightColor.Black
               && (string)BuildReaderMenu(second.Reader).Items.OfType<MenuItem>().First().Header == "Bağlan",
                "Bağlantıyı Kes → siyah, menüde \"Bağlan\".");
            string? removed = await RemoveReaderAsync(second.Reader.Config.Id);
            RefreshReaderCards();
            Pump();
            Ok(removed is not null && rt.Readers.Count(r => r.Config.PointId == main.Id) == 1
               && FindAll<Border>(this).Count(b => b.Tag is string t && t.StartsWith("readercard:", StringComparison.Ordinal)) == 1,
                "Sil: okuması olmayan reader kaldırıldı, kart kalktı. " + removed);
            // Sağ panelde de aynı menü (ortak altyapı).
            Ok(Vm.Readers.Any(r => r.Runtime?.Config.Id == first.Reader.Config.Id), "Sağ panelde reader satırı var (aynı sağ tık menüsü).");
            // Sol panel mesafe kartı: Start (0 m) satırı + TP + Finish.
            var card5 = Vm.Races.First(c => c.IsRace && c.Name == "5K");
            Vm.RefreshCourse(card5);
            Ok(card5.CoursePoints.Select(c => c.Name).ToList() is [ "Start", "TP 3000", _ ] && card5.CoursePoints[0].Kind == "Start" && card5.CoursePoints[^1].Kind == "Finish",
                "Sol panel 5K kartı: " + string.Join(" → ", card5.CoursePoints.Select(c => $"{c.Name} ({c.Kind})")));
            await rt.DisconnectAllAsync();
        }
        finally
        {
            l1.Stop();
            l2.Stop();
            _skipReaderQuestions = false;
        }
        w.Go(SetupStep.Readers);
        Pump();

        // ---- 3b) Revizyon 52: mesafe kutularında ayrı Start / Finish seçimi yok; yalnızca bağımsız TP kartı ve kısa bilgi satırı
        var cardIds = w.PointCardIds.ToList();
        Ok(cardIds.Count == 1 && cardIds.Contains(tp.Id) && rt.GetDeviceTree().Races.SelectMany(r => r.Points).All(p => p.Point.Kind != PointKind.Start),
            $"Seçim kartı yalnızca 5K'nın TP'si ({cardIds.Count}); hiçbir mesafede Start seçimi istenmiyor.");
        Ok(w.SharedRefLines.Count == 3 && w.SharedRefLines.All(l => l.EndsWith("Ortak Start / Finish kullanılıyor.", StringComparison.Ordinal)),
            "Mesafe kutularında kısa bilgi: " + string.Join(" | ", w.SharedRefLines));
        w.SelectPointComputer(tp.Id, "PC03");
        Pump();
        Ok(w.SetPointReaders(tp.Id, "RD04"), "TP'ye PC 03 + Reader 04 seçildi.");
        Pump();
        Ok(w.NextEnabled && rt.GetDeviceTree().AllProblems().Count == 0 && rt.Readers.Count == 2,
            $"TP seçilince bütün mesafeler tamam, İleri etkin ({rt.Readers.Count} reader kaydı; mesafe başına kopya yok).");
        var readyStep = rt.GetSetupSummary().Items.Single(i => i.Step == SetupStep.Readers);
        Ok(readyStep.Status == SetupStatus.Warning && readyStep.Detail.Contains("Reader Ekle", StringComparison.Ordinal),
            "Hazırlık kontrolü: ortak Start / Finish reader'ı bağlı değil → uyarı (engellemez): " + readyStep.Detail);
        SaveWindowImage(w, Path.Combine(outDir, "r50-02-ortak-alan.png"));

        // ---- 3c) Revizyon 55: sonuç ekranı kartlarında yalnızca ana makine reader'ı; Reader Yönetimi bütün cihazlar, ortak nokta "Start / Finish"
        _cardShape = "";
        RefreshReaderCards();
        Pump();
        var tpReader = rt.Readers.Single(r => r.Config.PointId == tp.Id);
        var mainCards = FindAll<Border>(this).Where(b => b.Tag is string t && t.StartsWith("readercard:", StringComparison.Ordinal)).Select(b => (string)b.Tag).ToList();
        Ok(mainCards.Count == 1 && mainCards[0] == "readercard:" + rt.Readers.Single(r => r.Config.PointId == main.Id).Config.Id && !rt.IsMainMachineDevice(tpReader.Config),
            $"Sonuç kartları: yalnızca ana makinedeki Start / Finish reader'ı ({mainCards.Count}); saha bilgisayarındaki TP reader'ı (PC 03) kart değil.");
        OpsWindows.ShowReaderManager(this);
        Pump();
        await Task.Delay(1500);
        Pump();
        if (OpsWindows.OpenWindows.OfType<ReaderManagerWindow>().FirstOrDefault() is { } rm55)
        {
            var rows = rm55.RowsForDiagnostics;
            var sf = rows.SingleOrDefault(r => r.Group.Point?.Id == main.Id);
            Ok(sf is not null && sf.Name == "Start / Finish" && sf.Point == "Start / Finish" && sf.PcName == "Ana Makine"
               && sf.Race.Split(", ").Order(StringComparer.Ordinal).SequenceEqual(["10K", "21K", "5K"]) && rt.StartFinishRacesAt(main.Id).Count == 3,
                $"Reader Yönetimi ortak nokta: ad \"{sf?.Name}\", KM / Kontrol \"{sf?.Point}\", yarış \"{sf?.Race}\", bilgisayar \"{sf?.PcName}\" (motorda 3 mesafede Start + Finish).");
            Ok(rows.Any(r => r.Runtime?.Config.Id == tpReader.Config.Id && r.PcName.Contains("PC 03", StringComparison.Ordinal)) && rows.Count == rt.GetReaderGroups().Count,
                $"Reader Yönetimi saha bilgisayarı reader'ını da gösteriyor ({rows.Count} satır, {rt.Readers.Count} reader).");
            SaveWindowImage(rm55, Path.Combine(outDir, "r55-01-reader-yonetimi.png"));
            rm55.Close();
        }
        else
        {
            Ok(false, "Reader Yönetimi penceresi açılamadı.");
        }

        // ---- 4) 5K işareti kaldırılır: yeniden değerlendirme, ortak cihazlar silinmez
        w.Go(SetupStep.Distances);
        Pump();
        ClickShared(w, "5K");
        Pump();
        var k5 = rt.Engine.Races.Single(r => r.Name == "5K");
        var groups = rt.GetSharedStartFinishGroups();
        Ok(k5.Layout == StartFinishLayout.Separate && groups.Count == 1 && groups[0].Races.Count == 2 && groups[0].FinishOnly.Any(r => r.Id == k5.Id)
           && rt.Readers.Count(r => r.Config.PointId == main.Id) == 1,
            "5K işareti kaldırıldı: 5K ayrı düzende, ortak alan 10K / 21K; cihazlar silinmedi (diğer mesafeler kullanıyor).");

        // ---- 5) Yeniden açılış
        string db = rt.Db.Path;
        w.Close();
        await Vm.CloseEventAsync();
        await Vm.OpenEventAsync(db);
        await WaitFor(() => Rt is { } x && x.Db.Path == db, 10000);
        Pump();
        var again = Rt!;
        Ok(again.Engine.Races.Count(r => r.Layout == StartFinishLayout.Shared) == 2 && again.Readers.Count(r => r.Config.PointId == main.Id) == 1
           && again.Engine.Races.Where(r => r.Layout == StartFinishLayout.Shared).All(r => again.Engine.GetCourseSlots(r.Id)[0].Role == PointKind.Start),
            "Yeniden açılışta ortak seçim ve atamalar korundu; ortak halılı mesafelerde Start yuvası var.");
        if (SetupWizard is { } sw) sw.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }

    private static List<CheckBox> SharedBoxes(SetupWizardWindow w) =>
        [.. FindAll<CheckBox>(w).Where(c => c.Tag is "shared" && c.DataContext is SetupWizardWindow.RaceRow)];

    /// <summary>Onay kutusuna tıklama: IsChecked değişir ve Click olayı yönlendirilir (tablonun işleyicisi kaydeder).</summary>
    private void ClickShared(SetupWizardWindow w, string raceName)
    {
        var box = SharedBoxes(w).Single(c => ((SetupWizardWindow.RaceRow)c.DataContext).Name == raceName);
        box.IsChecked = box.IsChecked != true;
        box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, box));
        Pump();
    }
}
