using System.IO;
using System.Text;
using System.Windows;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r15b): Mesafe Düzenle penceresindeki Start / Finish lokasyonu seçenekleri (aynı / farklı), ortak halıda Min Lap Time
    /// zorunluluğu, uç nokta reader / bilgisayar bilgisi ve saat durumu; çevrimdışı geçiş dosyası içe aktarma (Finish ve TP önce, Start
    /// sonra: Gun Time hemen, Mat Time ve F.Lap Start dosyasıyla; aynı dosya ikinci kez mükerrer eklenmez); Saat Senkronizasyonu
    /// penceresi ve elle doğrulama kaydı. Yalnızca --demo SİMÜLASYON yarışında çalışır.
    /// </summary>
    public async Task<string> RunRevision15BDiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rt = Rt ?? throw new InvalidOperationException("Yarış açık değil.");
        if (rt.DataClass != DataClass.Sim) throw new InvalidOperationException("Tanılama yalnızca simülasyon yarışında çalışır.");
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);

        await WaitFor(() => Vm.Races.Any(c => c.IsRace), 15000);
        var race = rt.Engine.Races.Where(r => r.DistanceM > 0).OrderByDescending(r => r.DistanceM).First();
        var original = race;

        // ---- 1) Pencere: Start / Finish lokasyonu
        var w = ShowDistanceEditor(race.Id, modal: false);
        await WaitFor(() => w.IsVisible, 10000);
        Pump();
        // Revizyon 18: lokasyon seçimi pencerede yok; kayıtlı değer korunur (aşağıda).
        Ok(race.Layout == StartFinishLayout.Separate, "Varsayılan: Start ve Finish farklı lokasyonlarda (kayıtlı değer).");
        // Sabit Finish: son satır ana Finish, kilitli (sabit), "Ana Makine".
        var lastRow = w.Rows[^1];
        Ok(lastRow is { IsFixed: true, Kind: PointKind.Finish } && lastRow.PointId == rt.MainFinish?.Id && lastRow.Readers.Contains("Ana Makine", StringComparison.Ordinal),
            $"Finish satırı: sabit (kilit), en sonda, ana Finish noktası; reader'lar: {lastRow.Readers}");
        Ok(w.ClockText.Length == 0, $"Saat: simülasyonda pencerede uyarı yok (senkronizasyon Reader Yönetimi'nde): \"{w.ClockText}\"");
        SaveWindowImage(w, Path.Combine(outDir, "r15b-01-pencere.png"));
        w.ScrollPointsToEndForDiagnostics();
        Pump();
        SaveWindowImage(w, Path.Combine(outDir, "r15b-04-finish-ana-makine.png"));

        w.CloseForDiagnostics();

        // Revizyon 18: "aynı lokasyon" altyapısı korunur (Min Lap Time kuralı çalışma katmanında); pencere kaydı kayıtlı değeri değiştirmez.
        bool refused = false;
        try { rt.SaveRace(original with { Layout = StartFinishLayout.Shared, MinLapSeconds = 0 }); }
        catch (ArgumentException) { refused = true; }
        Ok(refused && rt.Engine.Races.Single(r => r.Id == race.Id) == original, "Aynı lokasyon + Min Lap Time yok → kaydedilmedi (çalışma katmanı kuralı).");
        rt.SaveRace(original with { Layout = StartFinishLayout.Shared, MinLapSeconds = 300 });
        var ws = ShowDistanceEditor(race.Id, modal: false);
        await WaitFor(() => ws.IsVisible, 10000);
        Pump();
        ws.LapTypeValue = LapType.LapTime;
        string? saved = ws.SaveForDiagnostics();
        Pump();
        ws.CloseForDiagnostics();
        var now = rt.Engine.Races.Single(r => r.Id == race.Id);
        Ok(saved is null && now.Layout == StartFinishLayout.Shared && now.MinLapSeconds == 300 && now.LapType == LapType.LapTime,
            "Kayıtlı \"aynı lokasyon\" değeri Mesafe Düzenle kaydında korundu (pencerede seçim yok).");
        rt.SaveRace(original);
        Ok(rt.Engine.Races.Single(r => r.Id == race.Id) == original, "Önceki değerler geri yüklendi.");

        // ---- 2) Çevrimdışı geçiş dosyaları: Finish + TP önce, Start sonra
        var points = rt.Engine.Points.ToList();
        var startPoint = points.First(p => p.Kind == PointKind.Start);
        var finishPoint = points.First(p => p.Kind == PointKind.Finish);
        var tp = rt.Engine.Checkpoints.First();
        int finishReader = rt.Readers.First(r => r.Config.PointId == finishPoint.Id).Config.Id;
        int tpReader = rt.Readers.First(r => r.Config.PointId == tp.Id).Config.Id;
        int offline = rt.SaveReader(new ReaderConfig(0, "Start-Saha (çevrimdışı)", "10.255.0.50", 10000, startPoint.Id, false, ComputerName: "Saha PC 1")).Config.Id;
        var officialGun = rt.Engine.Races.Single(r => r.Id == race.Id).GunTime!.Value;
        // IPICO satırı 1/100 sn çözünürlüklüdür: dosya zamanları resmi startın 1/100 sn'ye yuvarlanmış hâlinden üretilir.
        var gun = new DateTime(officialGun.Ticks - officialGun.Ticks % 100_000);
        var expectGun = gun.AddMinutes(50) - officialGun;
        // Okuması hiç olmayan (simülasyonda DNS) sporcu: canlı veriyle karışmaz.
        var athlete = rt.Engine.Athletes.Where(a => a.RaceId == race.Id && a.ChipId.Length == 12)
            .First(a => rt.Engine.GetResult(a.Id) is { ReadCount: 0, Status: AthleteStatus.Registered });
        string Line(DateTime t) => IpicoLineBuilder.BuildTagLine(0, athlete.ChipId, 0, 1, t);
        string Write(string name, params DateTime[] times)
        {
            string path = Path.Combine(outDir, name);
            File.WriteAllLines(path, times.Select(Line));
            return path;
        }
        // Revizyon 32: ham kayıt sayısı karşılaştırması simülasyon akışından bağımsız olsun (canlı sanal reader'lar ölçüm sırasında okuma
        // yazınca denetim zamanlamaya bağlı olarak [HATA] veriyordu; program davranışı değil). Önce akış durdurulur ve diske yazılır.
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        long raw0 = rt.Db.RawCount;
        var f = rt.ImportPassFile(Write("finish.txt", gun.AddMinutes(50), gun.AddMinutes(50).AddSeconds(2)), finishReader);
        var t = rt.ImportPassFile(Write("tp.txt", gun.AddMinutes(24)), tpReader);
        await WaitFor(() => Vm.Rows.FirstOrDefault(x => x.A.Id == athlete.Id)?.R.GunTime is not null, 10000);
        Pump();
        var row = Vm.Rows.Single(x => x.A.Id == athlete.Id);
        Ok(f.Added == 2 && t.Added == 1 && row.R.GunTime == expectGun && row.MatTime == "" && row.FirstLap == "",
            $"Finish + TP dosyası önce: #{athlete.Bib} Gun Time {TimeFormat.Gun(row.R.GunTime)}, Mat Time boş, F.Lap boş (Start bekleniyor).");

        string startFile = Write("start.txt", gun.AddSeconds(45));
        var s = rt.ImportPassFile(startFile, offline);
        await WaitFor(() => Vm.Rows.Single(x => x.A.Id == athlete.Id).R.MatTime is not null, 10000);
        Pump();
        row = Vm.Rows.Single(x => x.A.Id == athlete.Id);
        var expectMat = TimeSpan.FromMinutes(50) - TimeSpan.FromSeconds(45);
        var expectFirst = TimeSpan.FromMinutes(24) - TimeSpan.FromSeconds(45);
        Ok(s.Added == 1 && row.R.MatTime == expectMat && row.R.FirstLap == expectFirst && row.R.GunTime == expectGun,
            $"Start dosyası sonradan (çevrimdışı reader, Saha PC 1): Mat Time {row.MatTime}, F.Lap {row.FirstLap}, Gun Time değişmedi. Uyarılar: {string.Join(" | ", s.Warnings)}");
        long raw1 = rt.Db.RawCount;
        var again = rt.ImportPassFile(startFile, offline);
        long raw2 = rt.Db.RawCount;
        Ok(again.Added == 0 && again.Duplicates == 1 && raw2 == raw1 && raw1 - raw0 == 4 && rt.Engine.GetResult(athlete.Id)!.MatTime == expectMat,
            $"Aynı Start dosyası ikinci kez: {again.Duplicates} mükerrer atlandı, eklenen {again.Added}; ham kayıt {raw1:N0} → {raw2:N0} (dört dosya satırı: +{raw1 - raw0}), sonuç aynı.");
        Ok(PassImportSummary(s, oneLine: false).Contains("özgün reader zamanları", StringComparison.Ordinal), "İçe aktarma özeti: " + PassImportSummary(s, oneLine: true));

        // ---- 3) Saat Senkronizasyonu penceresi
        var c = new ClockSyncWindow(rt, this);
        c.Show();
        await WaitFor(() => c.IsVisible, 10000);
        Pump();
        int readers = rt.Readers.Count;
        Ok(c.RowsForDiagnostics.Count == readers && c.RowsForDiagnostics.All(r => r.State == "Simülasyon"),
            $"Saat penceresi: {c.RowsForDiagnostics.Count}/{readers} reader listelendi (simülasyon: ölçülmez).");
        c.VerifyForDiagnostics(offline, TimeSpan.FromMilliseconds(120), "tanılama");
        Pump();
        var check = rt.GetClockStatus(offline).LastCheck;
        Ok(check is { OffsetMs: 120 } && c.RowsForDiagnostics.Single(r => r.ReaderId == offline).Checked.Contains("+0", StringComparison.Ordinal),
            $"Elle doğrulama kaydedildi: Start-Saha fark {ClockSyncTracker.OffsetText(TimeSpan.FromMilliseconds(check?.OffsetMs ?? 0))}; okuma zamanları değişmedi (Mat {TimeFormat.Mat(rt.Engine.GetResult(athlete.Id)!.MatTime)}).");
        SaveWindowImage(c, Path.Combine(outDir, "r15b-03-saat.png"));
        c.Close();

        // ---- 4) Sabit Finish yapılandırması (Ana Makine)
        var main = rt.MainFinish!;
        int pointCount = rt.Engine.Points.Count;
        string Refuse(Action a)
        {
            try { a(); return ""; }
            catch (InvalidOperationException ex) { return ex.Message; }
        }
        string del = Refuse(() => rt.DeletePoint(main.Id));
        string kind = Refuse(() => rt.SavePoint(main with { Kind = PointKind.Checkpoint }));
        string other = Refuse(() => rt.SavePoint(tp with { Kind = PointKind.Finish }));
        // Revizyon 31: ayrı Finish noktası tanımlanabilir; var olan Finish ile aynı adda yeni Finish reddedilir.
        string extra = Refuse(() => rt.SavePoint(new TimingPoint(0, main.Name, PointKind.Finish, 99, 0)));
        Ok(del.Contains("silinemez", StringComparison.Ordinal) && kind.Contains("türü değiştirilemez", StringComparison.Ordinal) && other.Length > 0 && extra.Length > 0
           && rt.Engine.Points.Count == pointCount && rt.MainFinish?.Id == main.Id && rt.Engine.Points.Single(p => p.Id == tp.Id).Kind == PointKind.Checkpoint,
            $"Ana Finish silinemez / türü değişmez / başka nokta Finish yapılamaz / aynı adda ikinci Finish eklenemez: \"{del}\"");
        var finishCfg = rt.Readers.First(r => r.Config.PointId == main.Id).Config;
        var (pcText, _, _) = OpsStatus.Computer(finishCfg, sim: true, rt.IsMainMachineReader(finishCfg));
        var startCfg = rt.Readers.First(r => r.Config.Id == offline).Config;
        Ok(rt.IsMainMachineReader(finishCfg) && OpsStatus.ComputerLabel(rt, finishCfg) == "Ana Makine" && pcText.StartsWith("Ana Makine", StringComparison.Ordinal)
           && !rt.IsMainMachineReader(startCfg) && OpsStatus.ComputerLabel(rt, startCfg) == "Saha PC 1",
            $"Finish reader'ı bilgisayar: \"{OpsStatus.ComputerLabel(rt, finishCfg)}\" ({pcText}); Start-Saha bilgisayarı: \"{OpsStatus.ComputerLabel(rt, startCfg)}\"");
        var importable = ImportableReaders(rt);
        var kinds = rt.Engine.Points.ToDictionary(p => p.Id, p => p.Kind);
        Ok(importable.Count > 0 && importable.All(r => kinds[r.PointId] != PointKind.Finish) && importable.Any(r => r.Id == offline),
            $"Çevrimdışı içe aktarma listesi yalnızca Start / TP reader'ları: {importable.Count} reader (Finish yok).");
        var races = rt.Engine.Races.Where(r => r.DistanceM > 0).ToList();
        Ok(races.All(r => rt.GetCourse(r.Id).Points[^1].Point.Id == main.Id),
            $"Tüm mesafeler ({string.Join(", ", races.Select(r => r.Name))}) aynı ana Finish noktasıyla biter: {main.Name}");

        // ---- 5) Yeni mesafe: yalnızca Finish; Start ve TP kullanıcı tarafından eklenir / çıkarılır
        int pointsBefore = rt.Engine.Points.Count;
        var fresh = rt.SaveRace(new Race(0, "R15B 8K", 0, 8000, 1, null, 0));
        var nw = ShowDistanceEditor(fresh.Id, modal: false);
        await WaitFor(() => nw.IsVisible, 10000);
        Pump();
        Ok(nw.Rows.Count == 1 && nw.Rows[0] is { Kind: PointKind.Finish, IsFixed: true } && nw.Rows[0].PointId == main.Id && !nw.HasStart && nw.AddStartEnabled
           && rt.Engine.Points.Count == pointsBefore,
            $"Yeni mesafe \"{fresh.Name}\": yalnızca Finish (Ana Makine, kilitli); Start / TP kendiliğinden eklenmedi; \"Start Ekle\" etkin.");
        SaveWindowImage(nw, Path.Combine(outDir, "r15b-05-yeni-mesafe.png"));
        nw.AddStart();
        nw.AddPoint("R15B 4K", "4000");
        Pump();
        string? savedNew = nw.SaveForDiagnostics();
        Pump();
        var freshCourse = rt.GetCourse(fresh.Id).Points;
        Ok(savedNew is null && freshCourse.Select(e => e.Point.Kind).SequenceEqual([PointKind.Start, PointKind.Checkpoint, PointKind.Finish])
           && freshCourse[1].Point.Name == "R15B 4K" && freshCourse[1].DistanceM == 4000 && freshCourse[^1].Point.Id == main.Id && !nw.AddStartEnabled,
            $"Start Ekle + TP Ekle kaydedildi: {string.Join(" → ", freshCourse.Select(e => $"{e.Point.Name} ({e.DistanceM / 1000.0:0.###} km)"))}; \"Start Ekle\" artık pasif.");
        SaveWindowImage(nw, Path.Combine(outDir, "r15b-06-start-tp-eklendi.png"));
        int startPointId = nw.Rows[0].PointId;
        nw.Remove(nw.Rows[0]);
        string? savedNoStart = nw.SaveForDiagnostics();
        Pump();
        Ok(savedNoStart is null && rt.GetCourse(fresh.Id).Points.All(e => e.Point.Kind != PointKind.Start) && rt.Engine.Points.Any(p => p.Id == startPointId),
            "Start parkurdan çıkarıldı ve kaydedildi; Start noktası yarıştan silinmedi (diğer mesafeler ve reader'lar etkilenmez).");
        nw.CloseForDiagnostics();
        return report.ToString();
    }
}
