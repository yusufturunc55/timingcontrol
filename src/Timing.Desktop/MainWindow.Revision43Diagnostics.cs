using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Controls;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r43, --demo OLMADAN, ayrı --data-root zorunlu): yeni yarışın bağımsız kurulumu ve sade Mesafeler adımı gerçek pencerelerle.
    /// Senaryolar: A yarışı kurulurken (sihirbaz açık) B yarışı oluşturulur → eski sihirbaz kapanır, B'de A'nın mesafe / nokta / reader / bilgisayar /
    /// sporcu kaydı yok; StartList yalnızca kendi mesafelerini (yalnızca Finish ile) oluşturur; Mesafeler tablosu ve Mesafe Ekle penceresi; silme uyarısı
    /// (sporcu / chip / ham okuma silinmez); aynı reader başka mesafede (yeni reader kaydı yok); A yeniden açılınca kendi verisi ve kaldığı adım.
    /// Tüm veriler sentetiktir; reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision43DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        string root = Vm.Paths.RacesRoot;
        Ok(!string.Equals(Path.GetFullPath(root).TrimEnd('\\'), DataPaths.DefaultRoot, StringComparison.OrdinalIgnoreCase), $"Yarış kökü ayrı tanılama klasörü: {root}.");

        // ---- 1) A yarışı: Marathon + TP + reader + bilgisayar + sporcu; sihirbaz açık kalır
        await Vm.NewSetupRaceAsync("R43 Yaris A", new DateTime(2027, 4, 25), "");
        var a = Rt!;
        string dbA = a.Db.Path;
        var wa = ShowSetupWizard()!;
        await WaitFor(() => wa.IsLoaded, 5000);
        Pump();
        wa._skipQuestions = true;
        var marathon = a.SaveRace(new Race(0, "Marathon", 0, 42195, 1, null, 0));
        int tpA = AddOwnTp(a, marathon.Id, "Kopru A", 21000);
        a.SaveComputer(new ComputerRecord(0, "A-PC", "", "192.0.2.20", (int)ComputerRole.Field, tpA));
        a.SaveReader(new ReaderConfig(0, "Kopru A 1", "127.0.0.1", FreeLocalPort(), tpA, true, ComputerName: "A-PC"));
        a.SaveAthlete(new Athlete(0, "1", "058143000001", "Ad", "Soyad", marathon.Id, "", "", "", "", null));
        wa.Go(SetupStep.Distances);
        Pump();
        Ok(wa.DistanceGridRows().Any(r => r.Name == "Marathon"), "A yarışının sihirbazında Marathon görünüyor.");

        // ---- 2) B yarışı (A'nın sihirbazı açıkken): eski pencere kapanır, B boş başlar
        await Vm.NewSetupRaceAsync("R43 Yaris B", new DateTime(2027, 5, 9), "");
        var b = Rt!;
        Pump();
        Ok(!ReferenceEquals(a, b) && !wa.IsLoaded && wa.ClosedForRaceChange, "Yarış değişince A'nın sihirbazı kapandı (kök neden: önceki yarışa bağlı pencere yeniden kullanılıyordu).");
        var wb = ShowSetupWizard()!;
        await WaitFor(() => wb.IsLoaded, 5000);
        Pump();
        wb._skipQuestions = true;
        Ok(!ReferenceEquals(wa, wb) && ReferenceEquals(wb.Runtime, b), "B için yeni sihirbaz açıldı; açık yarışa (B) bağlı.");
        Ok(b.Engine.Races.Count == 0 && b.Groups.Count == 0 && b.Engine.Athletes.Count == 0 && b.Readers.Count == 0 && b.GetComputers().Count == 0
           && b.Engine.Points.Count == 1 && b.Engine.Points[0].Kind == PointKind.Finish && b.Engine.Races.All(r => r.GunTime is null),
            $"B boş başladı: mesafe {b.Engine.Races.Count}, grup {b.Groups.Count}, sporcu {b.Engine.Athletes.Count}, reader {b.Readers.Count}, bilgisayar {b.GetComputers().Count}, nokta {b.Engine.Points.Count} (yalnızca Finish).");

        // ---- 3) Revizyon 43-C: Tag List / StartList yokken ileri geçilemez (sol listeden atlama da yok)
        wb.Go(SetupStep.Distances);
        Pump();
        Ok(wb.Step < SetupStep.Distances && wb.MessageText.StartsWith("Önce", StringComparison.Ordinal),
            $"Tag List / StartList yokken Mesafeler'e atlanamadı (adım: {wb.Step}); mesaj: {wb.MessageText}");
        wb.Go(SetupStep.TagList);
        Pump();
        var enabled = wb.StepEnabled();
        Ok(wb.Step == SetupStep.TagList && !wb.NextEnabled && wb.GateText.Length > 0,
            $"Tag List adımında İleri pasif, kırmızı neden: {wb.GateText}");
        Ok(enabled.Count == 8 && enabled[0] && enabled[1] && enabled.Skip(2).All(x => !x),
            "Sol listede ilerideki adımlar seçilemez: " + string.Join(" ", enabled.Select(x => x ? "■" : "□")));
        Ok(wb.BottomButtons().SequenceEqual(["◀ Geri", "İleri ▶"]), "Alt düğmeler yalnızca Geri / İleri (Kaydet ve Çık yok): " + string.Join(" | ", wb.BottomButtons()));
        SaveWindowImage(wb, Path.Combine(outDir, "r43-01-yeni-yaris-bos.png"));
        var before = b.GetSetupSummary().Of(SetupStep.Distances);
        Ok(before is { Status: SetupStatus.NotConfigured, Critical: true } && before.Detail.Contains("StartList", StringComparison.Ordinal),
            $"StartList yokken Mesafeler adımı: {EventRuntime.StatusText(before.Status)} (zorunlu) — {before.Detail}");

        // ---- 4) StartList: yalnızca listedeki mesafeler; addan kesin uzunluk; hatalı / boş değer bildirilir
        string startPath = Path.Combine(outDir, "startlist.xlsx");
        string[] header = ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"];
        static string Dist1(int n) => n <= 8 ? "5K" : n <= 16 ? "10K" : n <= 22 ? "21K" : n <= 26 ? "Maraton" : n <= 28 ? "#N/A" : "";
        WriteStartList(startPath, header, Dist1);
        await LoadStartList(b, startPath);
        var names = b.Engine.Races.Select(r => r.Name).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Ok(names.SequenceEqual(["10K", "21K", "5K", "Maraton"]), "StartList yalnızca kendi geçerli mesafelerini oluşturdu (hatalı / boş değer mesafe olmadı): " + string.Join(", ", names));
        double Len(string n) => b.Engine.Races.Single(r => r.Name == n).DistanceM;
        Ok(Len("5K") == 5000 && Len("10K") == 10000 && Len("21K") == 21000 && Len("Maraton") == 0,
            $"Uzunluk addan: 5K {Len("5K")} m, 10K {Len("10K")} m, 21K {Len("21K")} m; \"Maraton\" addan çıkarılamadı → {Len("Maraton")} (doğrulanacak).");
        Ok(b.Engine.Races.All(r => b.GetCourse(r.Id).Points.Select(e => e.Point.Kind).SequenceEqual([PointKind.Finish])),
            "Her yeni mesafe yalnızca varsayılan Finish ile; Start / TP kendiliğinden eklenmedi.");
        var issues = b.GetStartListDistanceIssues();
        Ok(issues.EmptyRows == 2 && issues.Invalid.Count == 1 && issues.Invalid[0] is { Value: "#N/A", Rows: 2 },
            "StartList sorunları kaydedildi: " + issues.Text());
        // Revizyon 43-C: mesafesi boş / hatalı sporcu çözülmemiş StartList hatasıdır → Mesafeler'e geçilmez; kullanıcı listeyi düzeltip yeniden yükler.
        wb.Go(SetupStep.Distances);
        Pump();
        Ok(wb.Step < SetupStep.Distances && wb.MessageText.Contains("mesafesi boş / hatalı", StringComparison.Ordinal) && wb.MessageText.Contains("27", StringComparison.Ordinal),
            $"Hatalı / boş mesafeli StartList ile ilerlenemedi (adım {wb.Step}): {wb.MessageText}");
        static string Dist1Fixed(int n) => n <= 26 ? Dist1(n) : "5K";
        WriteStartList(startPath, header, Dist1Fixed);
        await LoadStartList(b, startPath);
        Ok(!b.GetStartListDistanceIssues().Any && b.Engine.Races.Count == 4, "Düzeltilmiş StartList yüklendi: sorun kalmadı, yeni mesafe oluşmadı.");

        // ---- 5) Mesafeler tablosu: yalnızca düzenle simgesi, doğrulanmalı uzunluk, toplam
        wb.Go(SetupStep.Distances);
        Pump();
        Ok(wb.Step == SetupStep.Distances, $"StartList yüklendikten sonra Mesafeler adımına geçildi (adım: {wb.Step}; mesaj: {wb.MessageText}).");
        var heads = wb.DistanceHeaders();
        Ok(heads.SequenceEqual(["MESAFE", "UZUNLUK", "SPORCU", "PARKUR", SetupWizardWindow.SharedColumnHeader, "DURUM", "DÜZENLE"]), "Tablo sütunları (silme yok): " + string.Join(" | ", heads));
        Ok(wb.PageButtons().Where(x => x.Length > 1).ToList() is { Count: 0 }, "Mesafe Ekle düğmesi yok.");
        var gridRows = wb.DistanceGridRows();
        string len10 = MetreInput.Display(10000);
        Ok(gridRows.FirstOrDefault(r => r.Name == "Maraton") is { Length: "— doğrulanmalı", Ok: false } && gridRows.FirstOrDefault(r => r.Name == "10K") is { Ok: true, Athletes: "8" } k10row && k10row.Length == len10,
            $"Uzunluk sütunu metre: Maraton \"— doğrulanmalı\" (kırmızı durum: {gridRows.FirstOrDefault(r => r.Name == "Maraton")?.Status}), 10K \"{len10}\" / 8 sporcu.");
        Ok(!wb.NextEnabled && wb.GateText.Contains("Maraton", StringComparison.Ordinal), "Uzunluk eksikken İleri pasif: " + wb.GateText);
        string page = wb.PageText();
        Ok(page.Contains("Toplam: 4 mesafe · 30 sporcu", StringComparison.Ordinal), "Toplam satırı: 4 mesafe · 30 sporcu.");
        Ok(!page.Contains("#N/A", StringComparison.Ordinal), "Düzeltilmiş listede hatalı mesafe bildirimi kalmadı.");
        var missing = b.GetSetupSummary().Of(SetupStep.Distances);
        Ok(missing is { Status: SetupStatus.Missing, Critical: true } && missing.Detail.Contains("Maraton", StringComparison.Ordinal),
            $"Uzunluğu doğrulanmamış mesafe varken adım zorunlu eksik: {missing.Detail}");
        Ok(!page.Contains("PLANLANAN", StringComparison.Ordinal) && !page.Contains("Ortak Fiziksel", StringComparison.Ordinal) && !page.Contains("Mesafe Yönetimi", StringComparison.Ordinal),
            "Planlanan start, ortak nokta ve Mesafe Yönetimi bu adımda yok.");
        var bottom = wb.BottomButtons();
        Ok(bottom.SequenceEqual(["◀ Geri", "İleri ▶"]), "Alt düğmeler: " + string.Join(" | ", bottom));
        SaveWindowImage(wb, Path.Combine(outDir, "r43-02-mesafeler.png"));

        // ---- 6) Düzenle penceresi (kurulum düzeni): uzunluk, tur, en kısa geçerli derece ana bölümde
        var maraton = b.Engine.Races.Single(r => r.Name == "Maraton");
        var ed = ShowDistanceEditor(maraton.Id, modal: false, owner: wb, setup: true);
        await WaitFor(() => ed.IsLoaded, 5000);
        Pump();
        SaveWindowImage(ed, Path.Combine(outDir, "r43-03-mesafe-duzenle.png"));
        var labels = FindAll<TextBlock>(ed).Where(t => t.IsVisible).Select(t => t.Text).ToList();
        Ok(labels.Contains("PARKUR UZUNLUĞU (m)") && labels.Contains("TUR") && labels.Contains("EN KISA GEÇERLİ DERECE"),
            "Kurulum düzeninde Parkur uzunluğu (m), Tur ve En Kısa Geçerli Derece görünür (gelişmiş bölümde değil).");
        // Revizyon 43-C: km alışkanlığıyla yazılan uzunluk kaydedilmez (metre zorunlu); 42195 kabul edilir.
        ed.LengthText = "42,195";
        string? kmError = ed.SaveForDiagnostics();
        Ok(kmError is not null && kmError.Contains("METRE", StringComparison.Ordinal) && b.Engine.Races.Single(r => r.Id == maraton.Id).DistanceM == 0,
            "Düzenle penceresinde \"42,195\" reddedildi: " + kmError);
        ed.LengthText = "42195";
        string? okError = ed.SaveForDiagnostics();
        Ok(okError is null && b.Engine.Races.Single(r => r.Id == maraton.Id).DistanceM == 42195, "Düzenle penceresinde 42195 m kaydedildi" + (okError is null ? "." : ": " + okError));
        if (ed.IsLoaded) ed.Close();
        wb.RefreshForDiagnostics();
        Pump();
        Ok(b.GetSetupSummary().Of(SetupStep.Distances).Status is not SetupStatus.Missing and not SetupStatus.NotConfigured && wb.NextEnabled,
            "Kullanıcı Maraton uzunluğunu metre olarak girince (42195) adım zorunlu eksik olmaktan çıktı, İleri etkin.");

        // ---- 7) Aynı reader başka mesafede: yeni reader kaydı açılmaz, parkurlar karışmaz
        var k10 = b.Engine.Races.Single(r => r.Name == "10K");
        var k21 = b.Engine.Races.Single(r => r.Name == "21K");
        int km5 = AddOwnTp(b, k10.Id, "KM5", 5000);
        int km5b = AddOwnTp(b, k21.Id, "KM5 21K", 5000);
        Ok(km5 != km5b, "Aynı adlı / aynı km'li TP her mesafede ayrı nokta (otomatik ortak yapılmadı).");
        var km5Pc = b.AddComputerAtPoint("KM5-PC", "192.0.2.21", ComputerRole.Field, km5);
        b.AddReaderAt(km5Pc.Id, km5, "KM5 Reader", "127.0.0.1", FreeLocalPort());
        var cand = b.ReaderShareCandidates(km5);
        Ok(cand.Any(c => c.RaceId == k21.Id && c.PointId == km5b) && cand.All(c => c.RaceId != k10.Id), "Reader'ın paylaşım adayı: 21K'nın KM5 noktası.");
        wb.Go(SetupStep.Readers);
        Pump();
        Ok(wb.PageButtons().Contains("Başka mesafenin cihazlarını kullan…"), "Reader adımında \"Başka mesafenin cihazlarını kullan\" seçeneği.");
        int readersBefore = b.Readers.Count;
        var course10Before = b.GetCourse(k10.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList();
        b.UseSharedDevices(k21.Id, km5b, km5);
        var c21 = b.GetCourse(k21.Id).Points;
        Ok(c21.Any(e => e.Point.Id == km5 && e.DistanceM == 5000) && c21.All(e => e.Point.Id != km5b) && b.Readers.Count == readersBefore
           && b.GetCourse(k10.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).SequenceEqual(course10Before)
           && b.Engine.Points.All(p => p.Id != km5b),
            "21K artık aynı reader'ın noktasını kullanıyor (5 km); yeni reader kaydı yok; boş kalan nokta kaldırıldı; 10K parkuru değişmedi.");
        SaveWindowImage(wb, Path.Combine(outDir, "r43-04-readerlar.png"));

        // ---- 8) StartList güncellenir: mesafe / sporcu sayıları güncellenir; parkur düzenlemesi, reader ve ham okuma korunur
        var coursesBefore = b.Engine.Races.ToDictionary(r => r.Name, r => b.GetCourse(r.Id).Points.Select(e => (e.Point.Id, e.DistanceM)).ToList());
        var lengthsBefore = b.Engine.Races.ToDictionary(r => r.Name, r => r.DistanceM);
        long rawBefore = b.Db.RawCount;
        static string Dist2(int n) => n <= 4 ? "10K" : n <= 8 ? "5K" : n <= 16 ? "10K" : n <= 22 ? "21K" : n <= 26 ? "Maraton" : n <= 28 ? "5K" : "21K";
        WriteStartList(startPath, header, Dist2);
        await LoadStartList(b, startPath);
        int Count(string n) => b.Engine.Athletes.Count(x => x.RaceId == b.Engine.Races.Single(r => r.Name == n).Id);
        Ok(b.Engine.Races.Count == 4 && Count("5K") == 6 && Count("10K") == 12 && Count("21K") == 8 && Count("Maraton") == 4 && !b.GetStartListDistanceIssues().Any,
            $"Güncel StartList: 5K {Count("5K")}, 10K {Count("10K")}, 21K {Count("21K")}, Maraton {Count("Maraton")} sporcu; yeni mesafe yok, sorun kalmadı.");
        Ok(b.Engine.Races.All(r => coursesBefore[r.Name].SequenceEqual(b.GetCourse(r.Id).Points.Select(e => (e.Point.Id, e.DistanceM))) && lengthsBefore[r.Name] == r.DistanceM)
           && b.Readers.Count == readersBefore && b.Db.RawCount == rawBefore,
            "Parkur düzenlemeleri (TP / paylaşılan reader noktası), doğrulanmış uzunluklar, reader kayıtları ve ham okumalar korundu.");
        wb.Go(SetupStep.Distances);
        Pump();
        Ok(wb.PageText().Contains("Toplam: 4 mesafe · 30 sporcu", StringComparison.Ordinal) && !wb.PageText().Contains("#N/A", StringComparison.Ordinal),
            "Mesafeler tablosu yeniden yüklemeden sonra güncellendi: 4 mesafe · 30 sporcu.");

        // ---- 9) Silme yalnızca Mesafe Yönetimi'nde (altyapı korunur); uyarı sporcu / chip / ham okuma silinmez der
        var k5 = b.Engine.Races.Single(r => r.Name == "5K");
        var impact = b.GetDistanceDeleteImpact(k5.Id);
        string question = impact.Question();
        int athletesBefore = b.Engine.Athletes.Count;
        int chipsBefore = b.Engine.Athletes.Count(x => x.ChipId.Length > 0);
        Ok(impact.Athletes == 6 && question.Contains("6 sporcu", StringComparison.Ordinal) && question.Contains("silinmez", StringComparison.Ordinal),
            "Mesafe Yönetimi silme uyarısı: " + question.Replace("\n", " ", StringComparison.Ordinal));
        b.DeleteRace(k5.Id);
        Ok(b.Engine.Races.All(r => r.Id != k5.Id) && b.Engine.Athletes.Count == athletesBefore && b.Engine.Athletes.Count(x => x.ChipId.Length > 0) == chipsBefore && b.Db.RawCount == rawBefore,
            "5K silindi; sporcu, chip eşleşmesi ve ham okuma sayısı değişmedi (sporcular mesafesiz kaldı).");
        // Revizyon 43-C: önceki adım (StartList) bozuldu → sonraki adımlar yeniden denetlenir; mesafesiz sporcu düzeltilene kadar ileri geçilemez.
        wb.Go(SetupStep.Distances);
        Pump();
        Ok(b.GetSetupSummary().Of(SetupStep.StartList).Status == SetupStatus.Missing && !wb.NextEnabled && wb.GateText.StartsWith("Önceki adım eksik", StringComparison.Ordinal),
            "Mesafe silinince StartList adımı yeniden zorunlu eksik; Mesafeler'de İleri pasif: " + wb.GateText);
        static string Dist3(int n) => Dist2(n) == "5K" ? "10K" : Dist2(n);
        WriteStartList(startPath, header, Dist3);
        await LoadStartList(b, startPath);
        Ok(b.GetSetupSummary().Of(SetupStep.StartList).Status is SetupStatus.Done or SetupStatus.Warning && b.Engine.Races.Count == 3,
            "5K'sız StartList yeniden yüklendi: mesafesiz sporcu kalmadı, silinen mesafe yeniden oluşmadı.");

        // ---- 10) Pencere kapatılır (Kaydet ve Çık yok; kurulum arka planda kaydedilir) → B'nin yarım kurulumu kendi verisiyle; A yeniden açılınca kendi verisi
        wb.Go(SetupStep.Distances);
        Pump();
        wb.Close();
        await WaitFor(() => !wb.IsLoaded, 5000);
        string dbB = b.Db.Path;
        await Vm.OpenEventAsync(dbA);
        await WaitFor(() => SetupWizard is not null, 10000);
        Pump();
        var ra = Rt!;
        var resumedA = SetupWizard;
        Ok(resumedA is not null && ReferenceEquals(resumedA.Runtime, ra) && ra.Engine.Races.Select(r => r.Name).SequenceEqual(["Marathon"])
           && ra.Engine.Points.Any(p => p.Name == "Kopru A") && ra.Readers.Any(r => r.Config.Name == "Kopru A 1") && ra.GetComputers().Any(c => c.Name == "A-PC")
           && ra.Engine.Athletes.Count == 1,
            "A yeniden açıldı: kendi mesafesi (Marathon), TP'si, reader'ı, bilgisayarı ve sporcusu korundu; B'nin verisi A'ya karışmadı.");
        await Vm.OpenEventAsync(dbB);
        await WaitFor(() => SetupWizard is { } sw && ReferenceEquals(sw.Runtime, Rt), 10000);
        Pump();
        var rb = Rt!;
        var resumedB = SetupWizard;
        Ok(resumedB is { Step: SetupStep.Distances } && rb.Engine.Races.Select(r => r.Name).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(["10K", "21K", "Maraton"])
           && rb.Engine.Races.All(r => r.Name != "Marathon"),
            $"B yeniden açıldı: yarım kurulum kaldığı adımdan ({resumedB?.Step}), yalnızca kendi mesafeleriyle.");
        // Revizyon 43-C: Finish'e reader kaydı yok, ödül seçimi yapılmadı → Özet'e geçilemez, kurulum tamamlanamaz.
        resumedB!.Go(SetupStep.Summary);
        Pump();
        Ok(resumedB.Step != SetupStep.Summary && !rb.GetSetupSummary().CanComplete,
            $"Zorunlu eksik varken Özet'e geçilemedi (adım {resumedB.Step}): {resumedB.MessageText}");
        rb.SaveReader(new ReaderConfig(0, "Finish 1", "192.0.2.50", 10000, rb.MainFinish!.Id, false));
        foreach (var r in rb.Engine.Races) rb.SaveAwardRules(new Timing.App.Manual.AwardRules(r.Id, 0, 0, 0, 0, 0, 0));   // "Ödül yok" açık seçimi
        resumedB.Go(SetupStep.Summary);
        Pump();
        Ok(resumedB.Step == SetupStep.Summary && resumedB.BottomButtons().SequenceEqual(["◀ Geri", "Kurulumu Tamamla ve Yarışı Aç"]) && resumedB.CompleteEnabled
           && rb.Engine.Races.All(r => r.GunTime is null),
            $"Çevrimdışı reader kaydı + \"Ödül yok\" ile Özet'e geçildi; \"Kurulumu Tamamla ve Yarışı Aç\" etkin (bağlantı aranmadı); resmi start verilmedi. {resumedB.MessageText}");
        SaveWindowImage(resumedB, Path.Combine(outDir, "r43-05-ozet.png"));
        resumedB.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }

    private static void WriteStartList(string path, string[] header, Func<int, string> distance) =>
        Xlsx.Write(path, "StartList", header, Enumerable.Range(1, 30).Select(n => (IReadOnlyList<string>)
        [
            n.ToString(CultureInfo.InvariantCulture), "Ad" + n, "Soyad" + n, n % 2 == 0 ? "K" : "E", "40-44", distance(n),
            "0581" + (430000 + n).ToString("D8", CultureInfo.InvariantCulture),
        ]));

    private static async Task LoadStartList(EventRuntime rt, string path)
    {
        var data = TabularReader.Read(await File.ReadAllBytesAsync(path));
        var sheet = AthleteSheet.Parse(data, true, AthleteSheet.SuggestColumns(data.Rows[0].Cells));
        await Task.Run(() => rt.ApplyAthleteMatch(rt.PlanAthleteMatch(sheet.Rows)));
    }
}
