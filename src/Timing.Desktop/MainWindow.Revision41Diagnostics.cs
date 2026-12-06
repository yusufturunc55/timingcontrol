using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r41, --demo OLMADAN, ayrı --data-root zorunlu): Yarış Kurulum Sihirbazı gerçek pencerelerle. Senaryolar: yeni yarış (aynı ad
    /// engeli), Tag List doğrulama / onay, StartList, çok mesafe + ek Finish + ortak nokta + planlanan start, çok bilgisayar / çok reader,
    /// bağlantı testi, zamanlama, ödül, özet, kaydet ve daha sonra devam et (yeniden açılınca kaldığı adım), kurulumu tamamla (resmi start yok),
    /// tamamlanmış ve kurulum kaydı olmayan yarışta sihirbaz açılmaz, boş klasörde yarış kurma, parkurdan reader'lı nokta çıkarma uyarısı.
    /// Tüm veriler sentetiktir; reader'a bağlanılmaz, komut gönderilmez (bağlantı testi yalnızca yerel kapalı porta TCP dener).
    /// </summary>
    public async Task<string> RunRevision41DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();

        string root = Vm.Paths.RacesRoot;
        Ok(!string.Equals(Path.GetFullPath(root).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase), $"Yarış kökü ayrı tanılama klasörü: {root} (C:\\YBT'ye yazılmaz).");

        // ---- 1) Yeni Yarış penceresi (1. adım) ve yarış klasörü
        var dlg = BuildNewRaceDialog(out var nameBox, out var dateBox, out var orgBox);
        dlg.Show();
        await WaitFor(() => dlg.IsLoaded, 5000);
        Pump();
        SaveWindowImage(dlg, Path.Combine(outDir, "r41-01-yeni-yaris.png"));
        Ok(nameBox.Text.Length == 0 && DateTime.TryParseExact(dateBox.Text, "dd.MM.yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) && orgBox.Text.Length == 0,
            "Yeni Yarış: ad, tarih (bugün), organizasyon (isteğe bağlı) alanları.");
        dlg.Close();
        const string RaceName = "R41 Tanilama Kosusu";
        await Vm.NewSetupRaceAsync(RaceName, new DateTime(2027, 4, 25), "Test Org");
        var rt = Rt ?? throw new InvalidOperationException("Yarış oluşturulamadı.");
        string folder = rt.RaceFolderPath!;
        string dbPath = rt.Db.Path;
        Ok(Path.GetDirectoryName(folder)!.Equals(root, StringComparison.OrdinalIgnoreCase) && RaceFolder.SubFolders.All(s => Directory.Exists(Path.Combine(folder, s))) && File.Exists(dbPath),
            $"Yarış klasörü standart yapıyla oluştu: {folder} (Export, Import, ReaderData, Backup, YBT.db).");
        Ok(rt.EventDate == new DateTime(2027, 4, 25) && rt.Organization == "Test Org" && rt.SetupPending && rt.GetSetupState()!.CurrentStep == (int)SetupStep.TagList,
            "Yarış bilgileri ve kurulum durumu YBT.db'de; sihirbaz Tag List adımından devam eder.");
        Ok(Vm.FindSameNamedRace(RaceName.ToLowerInvariant()) is not null, "Aynı adlı yarış bulunuyor (büyük / küçük harf duyarsız).");
        int foldersBefore = Directory.GetDirectories(root).Length;
        try
        {
            await Vm.NewSetupRaceAsync(RaceName, DateTime.Today, "");
            Ok(false, "Aynı adla ikinci yarış oluşturulmamalıydı.");
        }
        catch (InvalidOperationException ex)
        {
            Ok(Directory.GetDirectories(root).Length == foldersBefore && ReferenceEquals(Rt, rt) && ex.Message.Contains("zaten var", StringComparison.Ordinal),
                "Aynı adlı yarış oluşturulmadı; mevcut yarışın üzerine yazılmadı, açık yarış değişmedi.");
        }

        var w = ShowSetupWizard(SetupStep.TagList)!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        Ok(w.Step == SetupStep.TagList && w.StepTexts().Count == 8, $"Sihirbaz açıldı: 8 adım, açık adım {w.Step}.");
        var bottom = w.BottomButtons();
        // Revizyon 43-C: alt düğmeler yalnızca Geri / İleri ("Kaydet ve Çık" yok; kurulum arka planda kaydedilir); "Kurulumu Tamamla" yalnızca son adımda.
        Ok(bottom.Any(b => b.Contains("Geri")) && bottom.Any(b => b.Contains("İleri")) && !bottom.Any(b => b.Contains("Kaydet"))
           && !bottom.Any(b => b.StartsWith("Kurulumu Tamamla", StringComparison.Ordinal)), "Alt düğmeler: " + string.Join(" | ", bottom));
        Ok(w.StepTexts()[1].Contains("Henüz yapılandırılmadı", StringComparison.Ordinal), "Tag List adımı: Henüz yapılandırılmadı (" + w.StepTexts()[1] + ").");
        SaveWindowImage(w, Path.Combine(outDir, "r41-02-taglist-bos.png"));

        // ---- 2) Tag List: yükle → yüklendi ama onaylanmadı (Eksik) → mevcut doğrulamayla onay
        string tagPath = Path.Combine(outDir, "taglist.txt");
        var tl = new StringBuilder("Num,Tag\n");
        for (int b = 1; b <= 60; b++) tl.Append(b).Append(',').Append(Chip41(b)).Append('\n');
        File.WriteAllText(tagPath, tl.ToString(), new UTF8Encoding(false));
        var (file, _) = rt.AttachTagList(tagPath);
        w.Go(SetupStep.TagList);
        Pump();
        Ok(w.StepTexts()[1].Contains("Eksik", StringComparison.Ordinal) && w.PageButtons().Any(b => b.StartsWith("Yüklenen Dosyayı Kontrol Et", StringComparison.Ordinal)),
            "Yüklenen ama onaylanmayan Tag List: Eksik; \"Yüklenen Dosyayı Kontrol Et / Onayla\" düğmesi.");
        var (_, detection) = rt.ReadTagMap(file.Id);
        var approval = await Task.Run(() => rt.ApproveTagList(file.Id, detection.Mapping!));
        w.Go(SetupStep.TagList);
        Pump();
        string tagPage = w.PageText();
        Ok(approval.Created == 60 && w.StepTexts()[1].Contains("Tamamlandı", StringComparison.Ordinal) && tagPage.Contains("Benzersiz chip", StringComparison.Ordinal)
           && tagPage.Contains("Tekrar eden chip", StringComparison.Ordinal) && tagPage.Contains("Geçersiz satır", StringComparison.Ordinal),
            $"Tag List onaylandı ({approval.Created} kayıt): toplam / benzersiz / tekrar eden / geçersiz / göğüs no denetimleri gösteriliyor.");
        SaveWindowImage(w, Path.Combine(outDir, "r41-03-taglist-onayli.png"));

        // ---- 3) StartList: atlanamaz (Revizyon 43-C), ardından içe aktarma (Excel'den mesafe / grup / kategori)
        w.Go(SetupStep.StartList);
        Pump();
        Ok(w.Step == SetupStep.StartList && w.PageButtons().Any(b => b.StartsWith("StartList", StringComparison.Ordinal)) && !w.PageButtons().Any(b => b.Contains("Daha Sonra", StringComparison.Ordinal)),
            "StartList adımı: yükleme düğmesi var, \"Bu Adımı Daha Sonra Yap\" yok.");
        Ok(!w.NextEnabled && w.GateText.Contains("StartList", StringComparison.Ordinal), "StartList yüklenmeden İleri pasif: " + w.GateText);
        w.Go(SetupStep.Distances);
        Pump();
        Ok(w.Step == SetupStep.StartList, $"StartList yüklenmeden Mesafeler'e geçilemedi: {w.MessageText}");
        string startPath = Path.Combine(outDir, "startlist.xlsx");
        string[] header = ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Yarış Grubu", "Ülke", "Kulüp"];
        Xlsx.Write(startPath, "StartList", header, Enumerable.Range(1, 60).Select(b => (IReadOnlyList<string>)
        [
            b.ToString(CultureInfo.InvariantCulture), "Ad" + b, "Soyad" + b, b % 2 == 0 ? "K" : "E", b % 3 == 0 ? "35-39" : "40-44",
            b <= 30 ? "10K" : "21K", b <= 5 ? "Elite" : "Genel", "TUR", "",
        ]));
        var data = TabularReader.Read(await File.ReadAllBytesAsync(startPath));
        var sheet = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells));
        var applied = await Task.Run(() => rt.ApplyAthleteMatch(rt.PlanAthleteMatch(sheet.Rows)));
        Ok(applied.Updated == 60 && rt.Engine.Races.Count == 2 && rt.Groups.Count == 2,
            $"StartList eşleştirildi: {applied.Updated} sporcu; mesafeler ({string.Join(", ", rt.Engine.Races.Select(r => r.Name))}) ve gruplar Excel'den.");

        // ---- 4) Mesafeler: uzunluk, parkur (TP), ek Finish, ortak fiziksel nokta, planlanan start
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var k21 = rt.Engine.Races.Single(r => r.Name == "21K");
        k10 = rt.SaveRace(k10 with { DistanceM = 10000 });
        k21 = rt.SaveRace(k21 with { DistanceM = 21000 });
        var main = rt.MainFinish!;
        var start = rt.SavePoint(new TimingPoint(0, "Start", PointKind.Start, 1, 0));
        rt.SaveCourse(k10.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(0, "Kopru", PointKind.Checkpoint, 5000),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var bridge = rt.Engine.Points.Single(p => p.Name == "Kopru");
        var finishB = rt.SavePoint(new TimingPoint(0, "Finish B", PointKind.Finish, 99, 0));
        rt.SaveCourse(k21.Id, [new CourseEditItem(start.Id, start.Name, PointKind.Start, 0), new CourseEditItem(finishB.Id, finishB.Name, PointKind.Finish, 21000)]);
        rt.AddSharedPoint(k21.Id, bridge.Id, 7000);   // servis korunur (Revizyon 43: düğmesi kaldırıldı)
        w.Go(SetupStep.Distances);
        Pump();
        string distPage = w.PageText();
        var buttons = w.PageButtons().Where(b => b.Length > 1).ToList();   // satır simgesi (kalem) tek karakter
        Ok(buttons.Count == 0, "Mesafeler adımında sayfa düğmesi yok (Revizyon 43-B: mesafeler yalnızca StartList'ten): " + string.Join(" | ", buttons));
        Ok(rt.GetCourse(k21.Id).Points.Select(e => e.Point.Id).SequenceEqual([start.Id, bridge.Id, finishB.Id]) && rt.FinishOf(k21.Id)!.Id == finishB.Id
           && w.StepTexts()[3].Contains("Tamamlandı", StringComparison.Ordinal),
            "Çok mesafe: 21K ortak Start + ortak Köprü (7 km) + ek Finish B; 10K ana Finish; adım Tamamlandı.");
        Ok(rt.Engine.Races.All(r => r.GunTime is null) && !distPage.Contains("PLANLANAN", StringComparison.Ordinal),
            "Planlanan start sütunu yok; resmi start (Gun Time) boş kaldı.");
        SaveWindowImage(w, Path.Combine(outDir, "r41-04-mesafeler.png"));
        _ = distPage;

        // ---- 5) Bilgisayarlar ve reader'lar: 3 bilgisayar, 5 reader; bağlantı testi
        rt.SaveComputer(new ComputerRecord(0, "ANA-PC", "", "127.0.0.1", (int)ComputerRole.Main, main.Id));
        rt.SaveComputer(new ComputerRecord(0, "START-PC", "", "192.0.2.10", (int)ComputerRole.Field, start.Id));
        rt.SaveComputer(new ComputerRecord(0, "FINISHB-PC", "", "", (int)ComputerRole.Field, finishB.Id));
        rt.SaveReader(new ReaderConfig(0, "Finish 1", "127.0.0.1", FreeLocalPort(), main.Id, true));
        rt.SaveReader(new ReaderConfig(0, "Finish 2", "127.0.0.1", FreeLocalPort(), main.Id, true));
        rt.SaveReader(new ReaderConfig(0, "Start 1", "127.0.0.1", FreeLocalPort(), start.Id, true, ComputerName: "START-PC", ComputerIp: "192.0.2.10"));
        rt.SaveReader(new ReaderConfig(0, "Start 2", "127.0.0.1", FreeLocalPort(), start.Id, true, ComputerName: "START-PC", ComputerIp: "192.0.2.10"));
        rt.SaveReader(new ReaderConfig(0, "Kopru 1", "127.0.0.1", FreeLocalPort(), bridge.Id, true, ComputerName: "START-PC", ComputerIp: "192.0.2.10"));
        rt.SaveReader(new ReaderConfig(0, "Finish B 1", "127.0.0.1", FreeLocalPort(), finishB.Id, true, ComputerName: "FINISHB-PC"));
        w.Go(SetupStep.Readers);
        Pump();
        var computers = rt.GetComputers();
        string readerPage = w.PageText();
        Ok(computers.Count == 3 && computers.Single(c => c.Name == "ANA-PC").Readers.Count == 2 && computers.Single(c => c.Name == "START-PC").Readers.Count == 3
           && readerPage.Contains("ANA-PC [127.0.0.1]: Finish 1", StringComparison.Ordinal) && readerPage.Contains("START-PC [192.0.2.10]: Start 1", StringComparison.Ordinal)
           && readerPage.Contains("FINISHB-PC: Finish B 1", StringComparison.Ordinal),
            "Çok bilgisayar / çok reader: ANA-PC 2 reader, START-PC 3 reader (iki nokta), FINISHB-PC 1 reader; nokta kartlarının özetinde görünüyor.");
        var pageButtons = w.PageButtons();
        Ok(w.PointComboCount() == 6 && !pageButtons.Contains("Reader Seç…") && !pageButtons.Contains("Bilgisayar Ekle / Seç…") && pageButtons.Contains("Bağlantıları Test Et"),
            "Her mesafe kutusunda her noktanın kartında Bilgisayar listesi (2 mesafe × 3 nokta = 6); ek düğme yok; \"Bağlantıları Test Et\" duruyor.");
        int shownReaders = rt.GetDeviceTree().Races.Sum(r => r.Points.Sum(p => p.Computers.Sum(c => c.Readers.Count)));
        Ok(rt.Readers.Count == 6 && shownReaders == 9 && !readerPage.Contains("Online", StringComparison.OrdinalIgnoreCase),
            "Ortak Start / Köprü cihazları iki mesafede de görünüyor (6 reader kaydı, 9 gösterim); doğrulanmamış bağlantı Online gösterilmiyor.");
        ClickPageButton(w, "Bağlantıları Test Et");
        await WaitFor(() => w.MessageText.StartsWith("Bağlantı testi bitti", StringComparison.Ordinal), 20000);
        Pump();
        string tested = w.PageText();
        Ok(w.MessageText.StartsWith("Bağlantı testi bitti", StringComparison.Ordinal) && tested.Contains("test:", StringComparison.OrdinalIgnoreCase)
           && tested.Contains("YBT bağlantısı doğrulanmadı", StringComparison.Ordinal) || tested.Contains("IP girilmemiş", StringComparison.Ordinal),
            "Bağlantı testi: bilgisayar ve reader ayrı sonuçlandı (" + w.MessageText + ").");
        Ok(rt.Readers.All(r => r.State == Timing.Reader.ConnectionState.Disconnected) && rt.ConnectedCount == 0, "Test reader bağlantı durumunu değiştirmedi; hiçbir reader bağlanmadı.");
        SaveWindowImage(w, Path.Combine(outDir, "r41-05-bilgisayar-reader.png"));

        // ---- 6) Zamanlama: mesafeye özel Start penceresi sayfadan kaydedilir
        w.Go(SetupStep.Timing);
        Pump();
        var boxes = FindAll<TextBox>(w).ToList();
        Ok(boxes.Count >= 3 && boxes[0].Text == EventRuntime.StartWindowText(rt.StartWindowSeconds), $"Zamanlama: genel Start penceresi {boxes.FirstOrDefault()?.Text} (yeni yarışta genel ayar).");
        boxes[1].Text = "20:00";
        ClickPageButton(w, "Zamanlama Ayarlarını Kaydet");
        Pump();
        Ok(rt.Engine.Races.Single(r => r.Id == k10.Id).StartWindowSeconds == 1200 && rt.Engine.Races.Single(r => r.Id == k21.Id).StartWindowSeconds == 0,
            "10K Start penceresi 20:00 kaydedildi; 21K genel değerde kaldı (mesafeye özel, bağımsız).");
        Ok(w.PageText().Contains("Gelişmiş ayarlar", StringComparison.Ordinal), "Gelişmiş ayarlar (Min / Max Lap, Lap Distance) kapalı bölümde.");
        SaveWindowImage(w, Path.Combine(outDir, "r41-06-zamanlama.png"));

        // ---- 7) Ödül kuralları: yalnızca 10K tanımlanır → Uyarı
        w.Go(SetupStep.Awards);
        Pump();
        var awardBoxes = FindAll<TextBox>(w).ToList();
        awardBoxes[0].Text = "3";
        awardBoxes[1].Text = "3";
        awardBoxes[2].Text = "3";
        ClickPageButton(w, "Ödül Kurallarını Kaydet");
        Pump();
        Ok(rt.GetAwardRules(k10.Id) is { Overall: 3, Male: 3, Female: 3 } && rt.GetAwardRules(k21.Id) is null && w.StepTexts()[6].Contains("Eksik", StringComparison.Ordinal),
            "Ödül kuralı 10K için kaydedildi (Toplu Derece'nin kullandığı kayıt); 21K seçim yapılmadı → Eksik (zorunlu açık seçim).");
        Ok(!w.NextEnabled && w.GateText.Contains("21K", StringComparison.Ordinal), "Ödül seçimi eksikken İleri pasif: " + w.GateText);
        SaveWindowImage(w, Path.Combine(outDir, "r41-07-odul-eksik.png"));
        var noneBoxes = FindAll<CheckBox>(w).ToList();
        if (noneBoxes.Count == 2) noneBoxes[1].IsChecked = true;   // 21K: "Ödül yok"
        ClickPageButton(w, "Ödül Kurallarını Kaydet");
        Pump();
        Ok(noneBoxes.Count == 2 && rt.GetAwardRules(k21.Id) is { Overall: 0, Male: 0, Female: 0 } && w.StepTexts()[6].Contains("Tamamlandı", StringComparison.Ordinal) && w.NextEnabled,
            $"21K için \"Ödül yok\" açık seçimi kaydedildi (tüm sayılar 0); adım Tamamlandı, İleri etkin ({noneBoxes.Count} \"Ödül yok\" kutusu).");
        SaveWindowImage(w, Path.Combine(outDir, "r41-07-odul.png"));

        // ---- 8) Özet
        w.Go(SetupStep.Summary);
        Pump();
        string summary = w.PageText();
        Ok(summary.Contains("Zorunlu eksik yok", StringComparison.Ordinal) && summary.Contains("resmi start VERMEZ", StringComparison.Ordinal),
            "Özet: zorunlu eksik yok; tamamlama resmi start vermez notu.");
        SaveWindowImage(w, Path.Combine(outDir, "r41-08-ozet.png"));

        // ---- 9) Pencere kapatılır (Kaydet ve Çık yok; arka planda kayıt) → yeniden açılınca kaldığı adımdan
        w.Go(SetupStep.Awards);
        Pump();
        w.Close();
        await WaitFor(() => !w.IsLoaded, 5000);
        Ok(!w.IsVisible && rt.GetSetupState() is { Finished: false, CurrentStep: (int)SetupStep.Awards }, "Sihirbaz kapatıldı; adım (Ödül) arka planda kaydedilmişti.");
        await Vm.CloseEventAsync();
        await Vm.OpenEventAsync(dbPath);
        await WaitFor(() => SetupWizard is not null, 10000);
        Pump();
        var resumed = SetupWizard;
        Ok(resumed is { Step: SetupStep.Awards } && Rt!.Db.GetTagListFiles().Count == 1 && Rt.Engine.AthleteCount == 60,
            $"Yarış yeniden açılınca sihirbaz kendiliğinden kaldığı adımdan açıldı ({resumed?.Step}); Tag List / StartList yeniden istenmedi.");
        rt = Rt!;

        // ---- 10) Kurulumu Tamamla: resmi start yok, reader bağlantısı yok
        resumed!.Go(SetupStep.Summary);   // Revizyon 43: tamamlama düğmesi yalnızca son adımda
        Pump();
        Ok(resumed.BottomButtons().Any(b => b.StartsWith("Kurulumu Tamamla", StringComparison.Ordinal)), "Son adımda \"Kurulumu Tamamla ve Yarışı Aç\" görünüyor.");
        resumed.ClickBottom("Kurulumu Tamamla");
        await WaitFor(() => !resumed.IsLoaded, 5000);
        Ok(resumed.Completed && !rt.SetupPending && rt.Engine.Races.All(r => r.GunTime is null) && rt.Groups.All(g => g.GunTime is null) && rt.ConnectedCount == 0,
            "Kurulum tamamlandı: resmi start verilmedi, saat başlatılmadı, reader'a bağlanılmadı.");
        await Vm.CloseEventAsync();
        await Vm.OpenEventAsync(dbPath);
        await Task.Delay(800);
        Pump();
        Ok(SetupWizard is null, "Tamamlanmış kurulumda sihirbaz kendiliğinden açılmadı.");
        var reopened = ShowSetupWizard();
        await WaitFor(() => reopened!.IsLoaded, 5000);
        Pump();
        Ok(reopened is not null && reopened.Step == SetupStep.Summary, "Kurulum özeti menüden yeniden açılabiliyor (Veri → Yarış Kurulumu / Kurulum Özeti).");
        reopened!.Close();
        Ok(!Rt!.SetupPending, "Özet açılıp kapanınca kurulum yeniden \"yarım\" sayılmadı.");

        // ---- 11) Parkurdan reader'lı nokta çıkarma uyarısı (Mesafe Düzenle)
        rt = Rt!;
        var editor = ShowDistanceEditor(k10.Id, modal: false);
        await WaitFor(() => editor.IsLoaded, 5000);
        Pump();
        var bridgeRow = editor.Rows.FirstOrDefault(r => r.Name == "Kopru");
        bool removed = bridgeRow is not null && editor.Remove(bridgeRow);
        string? saveError = editor.SaveForDiagnostics(_ => false);
        Ok(removed && saveError is null, "Köprü 21K'da da kullanılıyor: 10K'dan çıkarılınca soru sorulmadan kaydedildi (ortak nokta reader'sız kalmıyor).");
        editor.CloseForDiagnostics();
        rt.SaveReader(new ReaderConfig(0, "TP9 Reader", "127.0.0.1", FreeLocalPort(), AddOwnTp(rt, k10.Id, "TP9", 9000), true, ComputerName: "START-PC"));
        editor = ShowDistanceEditor(k10.Id, modal: false);
        await WaitFor(() => editor.IsLoaded, 5000);
        Pump();
        var tp9 = editor.Rows.First(r => r.Name == "TP9");
        editor.Remove(tp9);
        string? refused = editor.SaveForDiagnostics(_ => false);
        Ok(refused is not null && editor.LastQuestion is { } q && q.Contains("TP9", StringComparison.Ordinal) && q.Contains("TP9 Reader", StringComparison.Ordinal)
           && rt.GetCourse(k10.Id).Points.Any(e => e.Point.Name == "TP9"),
            "Reader'lı nokta (TP9) parkurdan çıkarılırken soruldu; \"Hayır\" ile hiçbir şey kaydedilmedi.");
        editor.CloseForDiagnostics();

        // ---- 12) Kurulum kaydı olmayan (eski / sihirbaz öncesi) yarış: sihirbaz açılmaz
        await Vm.NewEventAsync("R41 Eski Usul", DataClass.Real, 0);
        await Task.Delay(800);
        Pump();
        Ok(SetupWizard is null && Rt!.GetSetupState() is null, "Kurulum kaydı olmayan yarışta sihirbaz kendiliğinden açılmadı.");

        // ---- 13) Boş klasör: Yarış Aç'ta [Kurulmamış], açılınca yerinde YBT.db + sihirbaz 1. adım
        string empty = Path.Combine(root, "Bos Bahar Kosusu");
        Directory.CreateDirectory(Path.Combine(empty, RaceFolder.ReaderDataDir));
        var choice = OpenChoices().FirstOrDefault(c => c.UnconfiguredFolder is { } f && string.Equals(Path.GetFullPath(f), Path.GetFullPath(empty), StringComparison.OrdinalIgnoreCase));
        Ok(choice is not null && choice.Text.StartsWith("[Kurulmamış]", StringComparison.Ordinal), "Yarış Aç: boş klasör \"[Kurulmamış]\" olarak listelendi.");
        Ok(OpenChoices().All(c => c.UnconfiguredFolder is null || !string.Equals(Path.GetFullPath(c.UnconfiguredFolder), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)),
            "Kurulmuş yarış klasörü \"[Kurulmamış]\" listelenmedi.");
        await Vm.CreateInFolderAsync(empty);
        await WaitFor(() => SetupWizard is not null, 10000);
        Pump();
        var ew = SetupWizard;
        Ok(ew is { Step: SetupStep.RaceInfo } && File.Exists(Path.Combine(empty, RaceFolder.DbFileName)) && Rt!.Name == "Bos Bahar Kosusu",
            "Boş klasörde yerinde YBT.db oluşturuldu; sihirbaz 1. adımdan (Yarış Bilgileri) kendiliğinden açıldı.");
        ew!.SetRaceInfoForDiagnostics("Bahar Kosusu 2027", "12.05.2027", "");
        ew.Go(SetupStep.TagList);
        Pump();
        Ok(Rt!.Name == "Bahar Kosusu 2027" && Rt.EventDate == new DateTime(2027, 5, 12) && ew.Step == SetupStep.TagList && Directory.Exists(empty),
            "1. adım İleri ile kaydedildi (ad, tarih); klasör taşınmadı.");
        SaveWindowImage(ew, Path.Combine(outDir, "r41-09-bos-klasor.png"));
        ew.SetRaceInfoForDiagnostics("x", "x", "x");   // artık 1. adımda değil; yalnızca etkisiz olmalı
        ew.Close();

        // ---- 14) Önceki işlevler: ana pencerede Yeni Yarış düğmesi ve Veri menüsünde kurulum girişi
        Ok(DataMenuItems().Any(i => i.Text == "Yarış Kurulumu / Kurulum Özeti…") && DataMenuItems().Any(i => i.Text == "Tag List Yükle / Kontrol Et…"),
            "Veri menüsü: \"Yarış Kurulumu / Kurulum Özeti…\" eklendi; mevcut girişler duruyor.");
        await Vm.CloseEventAsync();
        return report.ToString();
    }

    private static string Chip41(int n) => "0581" + (410000 + n).ToString("D8", CultureInfo.InvariantCulture);

    private static int FreeLocalPort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        int port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static int AddOwnTp(EventRuntime rt, int raceId, string name, int km)
    {
        var items = rt.GetCourse(raceId).Points.Select(e => new CourseEditItem(e.Point.Id, e.Point.Name, e.Point.Kind, e.DistanceM)).ToList();
        items.Insert(items.Count - 1, new CourseEditItem(0, name, PointKind.Checkpoint, km));
        rt.SaveCourse(raceId, items);
        return rt.Engine.Points.Single(p => p.Name == name).Id;
    }

    private static void ClickPageButton(SetupWizardWindow w, string text)
    {
        var b = FindAll<Button>(w).First(x => (x.Content?.ToString() ?? "") == text);
        b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var inner in FindAll<T>(child)) yield return inner;
        }
    }
}
