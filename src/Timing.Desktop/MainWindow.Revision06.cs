using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r06): Revizyon 06 akışını gerçek pencerelerle sürer — Excel'deki "Yarış Grubu" sütunundan mesafelerin
    /// oluşturulması (mükerrer yok, kendiliğinden atama yok), sol paneldeki Tüm Sporcular / mesafeler / Kayıtsız /
    /// Mesafesi Atanmamış sayılarının veritabanıyla karşılaştırılması, kart tıklamasıyla süzme, kategori ve cinsiyet
    /// süzgeçleri, elle mesafe oluşturma/düzenleme, toplu mesafe atama ve mesafe silme (sporcu, chip, ham kayıt korunur).
    /// Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision06DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        using var watchdog = new UiWatchdog(Dispatcher);
        using var driver = new R04Driver { Watchdog = watchdog };
        const long Smooth = 500;
        const int TagFrom = 40_001, TagCount = 6_000, ListCount = 5_000, NoDistance = 100;
        static string ChipOf(int bib) => "06E0" + bib.ToString("D8");
        string[] courses = ["Marathon", "Half Marathon", "15K", "10K", "Mile"];
        string[] groups = ["Genel", "Genel", "Elite", "Wheelchair", "Masters"];

        // ---- Dosyalar: Tag List 40001..46000; başlangıç listesi 40001..45000 ("Yarış Grubu" sütunu; son 100 satırda boş)
        string tagPath = Path.Combine(outDir, "r06-taglist.csv");
        string startList = Path.Combine(outDir, "r06-baslangic-listesi.xlsx");
        await Task.Run(() =>
        {
            var sb = new StringBuilder("Tag;Num\n"); // TagMap biçimi
            for (int b = TagFrom; b < TagFrom + TagCount; b++) sb.Append(ChipOf(b)).Append(';').Append(b).Append('\n');
            File.WriteAllText(tagPath, sb.ToString(), new UTF8Encoding(false));
            // Parkur mesafesi, yarış grubu ve yaş kategorisi AYRI sütunlarda.
            string[] header = ["Göğüs No", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Yarış Grubu", "Ülke"];
            var rows = Enumerable.Range(TagFrom, ListCount).Select(i =>
            {
                int k = i - TagFrom;
                // Aynı mesafe/grup farklı yazımlarla da gelir ("half  marathon", " elite ") → yine tek kayıt.
                string dist = k >= ListCount - NoDistance ? "" : k % 50 == 7 ? "half  marathon" : courses[k % courses.Length];
                string group = k % 10 == 9 ? "" : k % 50 == 11 ? " elite " : groups[(k / 7) % groups.Length]; // mesafeden bağımsız dağılım
                return (IReadOnlyList<string>)[i.ToString(), "Ad" + i, "Soyad" + i, i % 2 == 0 ? "K" : "E", k % 3 == 0 ? "" : (i % 2 == 0 ? "K" : "E") + "35-39", dist, group, "TUR"];
            });
            Xlsx.Write(startList, "Başlangıç", header, rows);
        });
        int athletes0 = rt.Engine.AthleteCount;
        long raw0 = rt.Db.RawCount;
        var racesBefore = rt.Engine.Races.Select(r => Race.NameKey(r.Name)).ToHashSet();
        var groupsBefore = rt.Groups.Select(g => Race.NameKey(g.Name)).ToHashSet();
        report.AppendLine($"[BİLGİ] Başlangıç: {athletes0:N0} demo sporcu, {rt.Engine.Races.Count} parkur mesafesi ({string.Join(", ", rt.Engine.Races.Select(r => r.Name))}), " +
            $"{rt.Groups.Count} yarış grubu ({string.Join(", ", rt.Groups.Select(g => g.Name))}), {raw0:N0} ham okuma.");

        // ---- 1) Tag List onayı → 6.000 Kayıtsız satır (mesafe atanmaz)
        var (file, _) = await Task.Run(() => rt.AttachTagList(tagPath));
        var tagWindow = new TagListImportWindow(this, rt, file);
        ShowModalForDiagnostics(tagWindow);
        await WaitFor(() => tagWindow.IsVisible, 10000);
        await tagWindow.AnalysisTask;
        Pump();
        SaveWindowImage(tagWindow, Path.Combine(outDir, "r06-00-taglist-temiz.png"));
        var tagAn = tagWindow.AnalysisForDiagnostics;
        Ok(tagAn is { CanApprove: true, TotalRecords: TagCount, UniqueChips: TagCount, MultiReadChips: 0 } && tagWindow.DetectionForDiagnostics is { CanBuildRunList: true } && tagWindow.ApproveEnabledForDiagnostics && tagWindow.StatusForDiagnostics.Contains("Tag List temiz. Tekrarlanan chip bulunamadı.", StringComparison.Ordinal),
            $"Temiz Tag List (Revizyon 08): toplam okuma = benzersiz chip = {tagAn?.UniqueChips:N0}; sütunlar otomatik algılandı; onay ek soru sormadan yapılır.");
        int messagesBefore = driver.Messages.Count;
        await tagWindow.ApproveForDiagnostics();
        driver.Sync();
        var askedMessages = driver.Messages.Skip(messagesBefore).Where(m => m.Contains("oluşturulsun mu", StringComparison.Ordinal)).ToList();
        Ok(askedMessages.Count == 0, $"Temiz Tag List onayında ek soru sorulmadı (iletiler: {string.Join(" | ", driver.Messages.Skip(messagesBefore).Select(m => m.Length > 80 ? m[..80] + "…" : m))}).");
        if (tagWindow.IsVisible) tagWindow.Close();
        var unregRows = rt.Engine.Athletes.Where(a => a.IsUnregistered && a.Bib.StartsWith("4", StringComparison.Ordinal) && a.Bib.Length == 5).ToList();
        Ok(unregRows.Count == TagCount && unregRows.All(a => a.RaceId == Race.Unassigned),
            $"Tag List onayı: {unregRows.Count:N0} Kayıtsız satır; hiçbirine mesafe atanmadı (race_id = 0).");

        // ---- 2) Veri → İçe Aktar: eşleştirme ekranında mesafe alanı, kaydet → yalnızca eksik mesafeler oluşur
        var w = new AthleteImportWindow(this, rt);
        ShowModalForDiagnostics(w);
        await WaitFor(() => w.IsVisible, 10000);
        var t0 = DateTime.Now;
        var sw = Stopwatch.StartNew();
        bool loaded = await w.LoadFileAsync(startList);
        Pump();
        SaveWindowImage(w, Path.Combine(outDir, "r06-01-sutun-eslestirme-mesafe-alani.png"));
        var (distLabel, distCol) = w.MappingForDiagnostics(AthleteField.Distance);
        var (catLabel, catCol) = w.MappingForDiagnostics(AthleteField.AgeCategory);
        var (grpLabel, grpCol) = w.MappingForDiagnostics(AthleteField.RaceGroup);
        Ok(loaded && distCol.Contains("Mesafe", StringComparison.Ordinal) && grpCol.Contains("Yarış Grubu", StringComparison.Ordinal) && catCol.Contains("Kategori", StringComparison.Ordinal),
            $"Sütun eşleştirme (üç ayrı alan): \"{distLabel}\" → {distCol}; \"{grpLabel}\" → {grpCol}; \"{catLabel}\" → {catCol} (otomatik önerildi, kullanıcı değiştirebilir).");
        bool matched = loaded && await w.MatchForDiagnostics();
        driver.ConfirmYes = true;
        await w.SaveForDiagnostics();
        await WaitFor(() => !w.IsVisible, 15000);
        long importMs = sw.ElapsedMilliseconds;
        driver.Sync();
        long importBlock = watchdog.MaxBlockBetween(t0, DateTime.Now);
        var racesAfter = rt.Engine.Races.ToList();
        var newRaces = racesAfter.Where(r => !racesBefore.Contains(Race.NameKey(r.Name))).Select(r => r.Name).ToList();
        Ok(matched && w.Saved is { Added: 0, Updated: ListCount } && rt.Engine.AthleteCount == athletes0 + TagCount,
            $"İçe aktarma: {w.Saved?.Updated:N0} Kayıtsız satır güncellendi, {w.Saved?.Added} yeni; {importMs} ms; kayıt sırasında en uzun arayüz beklemesi {driver.WorkBlockMs} ms (toplam {importBlock} ms).");
        Ok(newRaces.Order().SequenceEqual(new[] { "15K", "Mile" }.Order()) && racesAfter.Count(r => Race.NameKey(r.Name) == "HALF MARATHON") == 1,
            $"Parkur mesafeleri: yalnızca eksik olanlar oluşturuldu ({string.Join(", ", newRaces)}); \"half  marathon\" yazımı mevcut \"Half Marathon\" ile birleşti. Toplam {racesAfter.Count} mesafe.");
        var newGroups = rt.Groups.Where(g => !groupsBefore.Contains(Race.NameKey(g.Name))).Select(g => g.Name).ToList();
        Ok(newGroups.SequenceEqual(["Masters"]) && rt.Groups.Count(g => Race.NameKey(g.Name) == "ELITE") == 1 && rt.LastImportCreatedGroups == 1,
            $"Yarış grupları: yalnızca eksik olan oluşturuldu ({string.Join(", ", newGroups)}); \" elite \" yazımı mevcut \"Elite\" ile birleşti. Toplam {rt.Groups.Count} grup.");
        var marathonId = racesAfter.Single(r => r.Name == "Marathon").Id;
        var listed = rt.Engine.Athletes.Where(a => int.TryParse(a.Bib, out int b) && b >= TagFrom && b < TagFrom + ListCount).ToList();
        var marathonGroups = listed.Where(a => a.RaceId == marathonId && a.GroupId != RaceGroup.None).Select(a => a.GroupId).Distinct().Count();
        var eliteId = rt.Groups.Single(g => g.Name == "Elite").Id;
        var eliteCourses = listed.Where(a => a.GroupId == eliteId).Select(a => a.RaceId).Distinct().Count();
        int noGroup = listed.Count(a => a.GroupId == RaceGroup.None);
        Ok(marathonGroups >= 3 && eliteCourses >= 2 && noGroup == ListCount / 10,
            $"Bağımsız alanlar: Marathon parkurunda {marathonGroups} farklı yarış grubu; Elite grubu {eliteCourses} farklı parkurda; grubu boş {noGroup} sporcuya grup atanmadı.");
        var noDist = rt.Engine.Athletes.Where(a => int.TryParse(a.Bib, out int b) && b >= TagFrom + ListCount - NoDistance && b < TagFrom + ListCount).ToList();
        Ok(noDist.Count == NoDistance && noDist.All(a => !a.IsUnregistered && a.RaceId == Race.Unassigned),
            $"Mesafesi boş {noDist.Count} kayıtlı sporcuya mesafe kendiliğinden ATANMADI (Mesafesi Atanmamış).");
        var a40001 = rt.Engine.FindByBib("40001")!;
        Ok(a40001.ChipId == ChipOf(40_001) && racesAfter.Single(r => r.Id == a40001.RaceId).Name == "Marathon" && a40001.AgeCategory == "",
            $"40001: mesafe \"Marathon\", chip bağlantısı korundu, kategori boş (Excel'de boştu; yaş kategorisi hesaplanmadı).");

        // ---- 3) Aynı liste tekrar: yeni mesafe yok, mükerrer sporcu yok
        var w2 = new AthleteImportWindow(this, rt);
        ShowModalForDiagnostics(w2);
        await WaitFor(() => w2.IsVisible, 10000);
        await w2.LoadFileAsync(startList);
        await w2.MatchForDiagnostics();
        await w2.SaveForDiagnostics();
        await WaitFor(() => !w2.IsVisible, 15000);
        Ok(w2.Saved is { Added: 0 } && rt.Engine.Races.Count == racesAfter.Count && rt.Engine.AthleteCount == athletes0 + TagCount && rt.LastImportCreatedRaces == 0 && rt.LastImportCreatedGroups == 0,
            $"Aynı liste ikinci kez: {w2.Saved?.Added} yeni sporcu, {rt.LastImportCreatedRaces} yeni mesafe, {rt.LastImportCreatedGroups} yeni grup; mesafe sayısı {rt.Engine.Races.Count}, grup sayısı {rt.Groups.Count}.");

        // ---- 4) Sol panel sayıları = veritabanı kayıtları
        await WaitFor(() => Vm.Rows.Count == rt.Engine.AthleteCount && Vm.Races.Any(c => c.Name == "Mile"), 15000);
        await Task.Delay(1500); // panel sayıları zamanlayıcıyla yenilenir
        string panelCheck = CheckPanel(out bool panelOk);
        Ok(panelOk, "Sol panel sayıları veritabanındaki kayıtlarla aynı: " + panelCheck);
        var mile = Vm.Races.Single(c => c.Name == "Mile");
        Ok(mile is { Started: 0, Finished: 0 } && Vm.Races.Single(c => c.Name == "15K") is { Started: 0, Finished: 0 },
            $"Yeni mesafelerde başlayan/bitiren 0 (başlangıç yapılmadı): Mile {mile.Registered}/{mile.Started}/{mile.Finished}.");
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r06-02-sol-panel.png"));

        // ---- 5) Kart tıklaması ile süzme; kategori ve cinsiyet süzgeçleri
        async Task<(int Visible, long Block)> Select(RaceCard card)
        {
            var t = DateTime.Now;
            Vm.SelectedRace = card;
            await Task.Delay(600);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
            return (_view?.Count ?? -1, watchdog.MaxBlockBetween(t, DateTime.Now, overlapping: true));
        }
        var all = Vm.Races.Single(c => c.Id == RaceCard.AllId);
        var unregCard = Vm.Races.Single(c => c.Id == RaceCard.UnregisteredId);
        var unassignedCard = Vm.Races.Single(c => c.Id == RaceCard.UnassignedId);
        var marathon = Vm.Races.Single(c => c.Name == "Marathon");
        var (vMar, bMar) = await Select(marathon);
        bool marOnly = _view!.Cast<AthleteRow>().All(r => r.A.RaceId == marathon.Id);
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r06-03-marathon-suzuldu.png"));
        var (vUnreg, bUnreg) = await Select(unregCard);
        bool unregOnly = _view!.Cast<AthleteRow>().All(r => r.A.IsUnregistered);
        var (vUna, bUna) = await Select(unassignedCard);
        bool unaOnly = _view!.Cast<AthleteRow>().All(r => !r.A.IsUnregistered && r.A.RaceId == Race.Unassigned);
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r06-04-mesafesi-atanmamis.png"));
        var eliteCard = Vm.Races.Single(c => c.IsGroup && c.Name == "Elite");
        var (vElite, bElite) = await Select(eliteCard);
        bool eliteOnly = _view!.Cast<AthleteRow>().All(r => r.A.GroupId == eliteCard.GroupId && r.GroupName == "Elite");
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r06-04b-yaris-grubu-elite.png"));
        var (vAll, bAll) = await Select(all);
        Ok(vMar == marathon.Registered && marOnly && vUnreg == unregCard.Registered && unregOnly && vUna == unassignedCard.Registered && unaOnly
           && vElite == eliteCard.Registered && eliteOnly && vAll == Vm.Rows.Count,
            $"Kart tıklaması süzüyor: Marathon {vMar:N0} satır, Elite (yarış grubu) {vElite:N0}, Kayıtsız {vUnreg:N0}, Mesafesi Atanmamış {vUna:N0}, Tüm Sporcular {vAll:N0} (kart sayılarıyla aynı).");
        long filterBlock = new[] { bMar, bUnreg, bUna, bElite, bAll }.Max();
        Ok(filterBlock < Smooth, $"Süzme sırasında en uzun arayüz beklemesi {filterBlock} ms ({Vm.Rows.Count:N0} satır).");

        int catIdx = Vm.CategoryOptions.IndexOf("K35-39");
        Vm.CategoryFilter = catIdx;
        await Task.Delay(600);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        int vCat = _view!.Count;
        bool catOk = _view!.Cast<AthleteRow>().All(r => r.AgeCategory == "K35-39");
        int expectedCat = rt.Engine.Athletes.Count(a => a.AgeCategory == "K35-39");
        Vm.CategoryFilter = 0;
        int genIdx = Vm.GenderOptions.IndexOf("E");
        Vm.GenderFilter = genIdx;
        Vm.SelectedRace = marathon;
        await Task.Delay(600);
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        int vGen = _view!.Count;
        bool genOk = _view!.Cast<AthleteRow>().All(r => r.Gender == "E" && r.A.RaceId == marathon.Id);
        int expectedGen = rt.Engine.Athletes.Count(a => a.Gender == "E" && a.RaceId == marathon.Id);
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r06-05-marathon-erkek.png"));
        Vm.GenderFilter = 0;
        Vm.SelectedRace = all;
        Ok(catIdx > 0 && catOk && vCat == expectedCat && genIdx > 0 && genOk && vGen == expectedGen,
            $"Kategori süzgeci K35-39: {vCat:N0} satır (beklenen {expectedCat:N0}); Cinsiyet E + Marathon: {vGen:N0} (beklenen {expectedGen:N0}).");

        // ---- 6) Elle: mesafe oluştur, adını/uzunluğunu/türünü değiştir
        var created = rt.SaveRace(new Race(0, "5 Mil", 99, 8047, 1, null, 0));
        var renamed = rt.SaveRace(created with { Name = "Five Mile", DistanceM = 8046 });
        bool dupRejected = false;
        try { rt.SaveRace(new Race(0, " mile ", 100, 1609, 1, null, 0)); } catch (ArgumentException) { dupRejected = true; }
        var storedRace = rt.Db.GetRaces().SingleOrDefault(r => r.Id == created.Id);
        var vet = rt.SaveGroup(new RaceGroup(0, "Veteran", 0));
        vet = rt.SaveGroup(vet with { Name = "Veterans" });
        bool dupGroupRejected = false;
        try { rt.SaveGroup(new RaceGroup(0, " ELITE ", 0)); } catch (ArgumentException) { dupGroupRejected = true; }
        Ok(storedRace is { Name: "Five Mile", DistanceM: 8046 } && dupRejected && rt.Db.GetGroups().Any(g => g.Id == vet.Id && g.Name == "Veterans") && dupGroupRejected,
            $"Elle: parkur mesafesi oluşturuldu → \"{storedRace?.Name}\", {storedRace?.KmText} km; yarış grubu oluşturuldu → \"Veterans\"; aynı adla ikinci mesafe (\" mile \") ve grup (\" ELITE \") reddedildi.");

        // ---- 7) Toplu atama: Mesafesi Atanmamış 100 sporcu → Five Mile
        var ids = noDist.Select(a => a.Id).ToList();
        t0 = DateTime.Now;
        int moved = await AssignRaceCoreAsync(ids, renamed.Id);
        long assignBlock = watchdog.MaxBlockBetween(t0, DateTime.Now);
        var dbAthletes = rt.Db.GetAthletes();
        Ok(moved == NoDistance && dbAthletes.Where(a => ids.Contains(a.Id)).All(a => a.RaceId == renamed.Id && a.ChipId == ChipOf(int.Parse(a.Bib))),
            $"Toplu mesafe atama: {moved} sporcu → Five Mile (veritabanında); chip bağlantıları korundu; en uzun arayüz beklemesi {assignBlock} ms.");
        // Büyük toplu atama: Kayıtsız 1.000 satır → Mile ve geri
        var big = rt.Engine.Athletes.Where(a => a.IsUnregistered).Take(1000).Select(a => a.Id).ToList();
        var mileId = rt.Engine.Races.Single(r => r.Name == "Mile").Id;
        t0 = DateTime.Now;
        sw.Restart();
        int movedBig = await AssignRaceCoreAsync(big, mileId);
        long bigMs = sw.ElapsedMilliseconds;
        long bigBlock = watchdog.MaxBlockBetween(t0, DateTime.Now);
        await AssignRaceCoreAsync(big, Race.Unassigned);
        Ok(movedBig == big.Count && bigBlock < Smooth,
            $"Toplu atama {movedBig:N0} satır: {bigMs} ms, en uzun arayüz beklemesi {bigBlock} ms (sonra geri alındı).");

        // Toplu yarış grubu ataması: parkur mesafesi, kategori, chip ve sonuç değişmez.
        var grpTargets = rt.Engine.Athletes.Where(a => a.RaceId == marathonId && !a.IsUnregistered).Take(500).ToList();
        var resultsBefore = grpTargets.ToDictionary(a => a.Id, a => rt.Engine.GetResult(a.Id)!);
        t0 = DateTime.Now;
        sw.Restart();
        int grpMoved = AssignGroupCore([.. grpTargets.Select(a => a.Id)], vet.Id);
        long grpMs = sw.ElapsedMilliseconds;
        long grpBlock = watchdog.MaxBlockBetween(t0, DateTime.Now);
        var byIdBefore = grpTargets.ToDictionary(a => a.Id);
        var grpAfter = rt.Db.GetAthletes().Where(a => byIdBefore.ContainsKey(a.Id)).ToList();
        bool unchanged = grpAfter.All(a => a.GroupId == vet.Id && a.RaceId == marathonId && byIdBefore[a.Id].AgeCategory == a.AgeCategory && byIdBefore[a.Id].ChipId == a.ChipId)
            && grpTargets.All(a => rt.Engine.GetResult(a.Id) is { } r && r.Status == resultsBefore[a.Id].Status && r.MatTime == resultsBefore[a.Id].MatTime);
        Ok(grpMoved == grpTargets.Count && unchanged,
            $"Toplu yarış grubu ataması: {grpMoved} Marathon sporcusu → Veterans (veritabanında); parkur mesafesi, yaş kategorisi, chip ve sonuçlar değişmedi; {grpMs} ms, en uzun arayüz beklemesi {grpBlock} ms.");
        int vetDeleted = DeleteGroupCore(vet.Id, "Veterans");
        var afterGroupDelete = rt.Db.GetAthletes();
        Ok(vetDeleted == grpMoved && afterGroupDelete.Count == rt.Engine.AthleteCount && afterGroupDelete.Where(a => byIdBefore.ContainsKey(a.Id)).All(a => a.GroupId == RaceGroup.None && a.RaceId == marathonId),
            $"\"Veterans\" grubu silindi: {vetDeleted} sporcu silinmedi, grubu boş kaldı; parkur mesafeleri (Marathon) korundu.");

        // ---- 8) Mesafe silme: sporcular, chip'ler, ham okumalar kalır; sporcular Mesafesi Atanmamış olur
        int athletesBeforeDelete = rt.Engine.AthleteCount;
        long rawBeforeDelete = rt.Db.RawCount;
        int mileAthletes = rt.Engine.Athletes.Count(a => a.RaceId == mileId);
        int deletedMoved = await DeleteRaceCoreAsync(mileId, "Mile", this);
        var dbAfter = rt.Db.GetAthletes();
        Ok(deletedMoved == mileAthletes && rt.Engine.Races.All(r => r.Id != mileId) && dbAfter.Count == athletesBeforeDelete
           && rt.Db.RawCount >= rawBeforeDelete && dbAfter.Count(a => a.ChipId.StartsWith("06E0", StringComparison.Ordinal)) == TagCount,
            $"\"Mile\" silindi: {deletedMoved:N0} sporcu Mesafesi Atanmamış'a geçti; sporcu {dbAfter.Count:N0} (değişmedi), chip bağlantıları {TagCount:N0}, ham okuma {rawBeforeDelete:N0} → {rt.Db.RawCount:N0}.");

        // Silinen mesafe yeniden içe aktarılınca BİR kez oluşur
        var w3 = new AthleteImportWindow(this, rt);
        ShowModalForDiagnostics(w3);
        await WaitFor(() => w3.IsVisible, 10000);
        await w3.LoadFileAsync(startList);
        await w3.MatchForDiagnostics();
        await w3.SaveForDiagnostics();
        await WaitFor(() => !w3.IsVisible, 15000);
        Ok(rt.Engine.Races.Count(r => r.Name == "Mile") == 1 && rt.LastImportCreatedRaces == 1 && rt.Engine.AthleteCount == athletesBeforeDelete,
            $"Liste tekrar içe aktarıldı: \"Mile\" bir kez yeniden oluştu ({rt.LastImportCreatedRaces} yeni mesafe); sporcu sayısı değişmedi.");

        await Task.Delay(1500);
        panelCheck = CheckPanel(out panelOk);
        Ok(panelOk, "İşlemlerden sonra sol panel = veritabanı: " + panelCheck);
        Ok(rt.Db.RawCount >= raw0, $"Ham okumalar silinmedi: {raw0:N0} → {rt.Db.RawCount:N0}.");
        Pump();
        SaveWindowImage(this, Path.Combine(outDir, "r06-06-son-durum.png"));
        report.AppendLine($"200 ms üstü arayüz beklemeleri: {watchdog.Blocks.Count}");
        File.WriteAllLines(Path.Combine(outDir, "olaylar.txt"), driver.Events.Concat(["--- 200 ms üstü arayüz beklemeleri"]).Concat(watchdog.Blocks));
        return report.ToString();

        string CheckPanel(out bool ok)
        {
            var db = rt.Db.GetAthletes();
            var raceIds = rt.Db.GetRaces().Select(r => r.Id).ToHashSet();
            var parts = new List<string>();
            ok = true;
            foreach (var card in Vm.Races)
            {
                int expected = card.Id switch
                {
                    RaceCard.AllId => db.Count,
                    RaceCard.UnregisteredId => db.Count(a => a.IsUnregistered),
                    RaceCard.UnassignedId => db.Count(a => !a.IsUnregistered && !raceIds.Contains(a.RaceId)),
                    _ when card.IsGroup => db.Count(a => a.GroupId == card.GroupId),
                    _ => db.Count(a => a.RaceId == card.Id),
                };
                if (expected != card.Registered) ok = false;
                parts.Add($"{card.Name} {card.Registered:N0}" + (expected != card.Registered ? $" (DB {expected:N0}!)" : ""));
            }
            return string.Join(" · ", parts);
        }

        void ShowModalForDiagnostics(Window window) => Dispatcher.BeginInvoke(() => window.ShowDialog());
    }
}
