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
    /// Tanılama (--r60, --demo OLMADAN, ayrı --data-root zorunlu): merkezi envanter senkronizasyonu gerçek WPF pencerelerinde. Sunucu adresi
    /// DİNLEMEYEN bir yerel porttur (Docker kapalı / sunucuya ulaşılamıyor durumu); merkezi envanter tanılama klasörüne yazılmış SENTETİK önbellekten
    /// gelir (SPOR-COM1: 2 reader, SPOR-COM2: aynı yerel IP'li 1 reader, devre dışı bilgisayar ve reader). Senaryolar: Ayarlar → Merkezi Sunucu
    /// ("yakında" yok, anahtar şifreli, elle senkronizasyon başarısız → önbellek korunur), yeni yarış öncesi senkronizasyon yarışı engellemez,
    /// sihirbazda merkezi bilgisayar seçimi, yalnızca o bilgisayarın etkin reader'ları, bir noktaya birden çok reader, aynı IP farklı bilgisayarda,
    /// devre dışı cihaz seçilemez, merkezi değişiklik (ad / IP / devre dışı) yarıştaki atamayı değiştirmez, yerel envanter çalışmaya devam eder.
    /// Reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision60DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        Ok(!string.Equals(Path.GetFullPath(Vm.Paths.Root).TrimEnd('\\'), DataPaths.DefaultAppRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
            $"Uygulama verisi ayrı tanılama klasöründe: {Vm.Paths.Root}.");

        // ---- 1) Sentetik merkezi önbellek + dinlemeyen sunucu adresi + şifreli anahtar
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        int port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        string url = $"http://127.0.0.1:{port}";
        const string pc1 = "6f0c1a52-0000-4000-8000-000000000001", pc2 = "6f0c1a52-0000-4000-8000-000000000002", pc3 = "6f0c1a52-0000-4000-8000-000000000003";
        const string rd1 = "6f0c1a52-0000-4000-8000-0000000000a1", rd2 = "6f0c1a52-0000-4000-8000-0000000000a2", rd3 = "6f0c1a52-0000-4000-8000-0000000000a3",
            rd4 = "6f0c1a52-0000-4000-8000-0000000000a4";
        string cachePath = CentralInventoryCache.FileFor(Vm.Paths.Root, url);
        void WriteCache(long revision, string pc1Name, string rd1Ip, bool rd2Enabled)
        {
            var cache = new CentralInventoryCache
            {
                ServerUrl = url, Revision = revision, ContentSha256 = "r60-" + revision, FetchedUtc = DateTime.UtcNow, LastSuccessUtc = DateTime.UtcNow,
                Computers = [new(pc1, pc1Name, "10.5.0.10", true, ""), new(pc2, "SPOR-COM2", "", true, ""), new(pc3, "SPOR-COM3", "", false, "")],
                Readers =
                [
                    new(rd1, "COM1-RD1", rd1Ip, 10000, pc1, "field_computer", true, ""), new(rd2, "COM1-RD2", "192.168.1.101", 10000, pc1, "field_computer", rd2Enabled, ""),
                    new(rd3, "COM1-RD3", "192.168.1.102", 10000, pc1, "field_computer", false, ""), new(rd4, "COM2-RD1", "192.168.1.100", 10000, pc2, "field_computer", true, ""),
                ],
            };
            cache.Save(cachePath, DateTime.UtcNow);
        }
        WriteCache(1, "SPOR-COM1", "192.168.1.100", rd2Enabled: true);
        const string secret = "r60-tanilama-anahtari-0123456789";
        Vm.CentralSync.Secrets.Save(url, secret);
        var settings = Vm.Settings.Clone();
        settings.CentralServerUrl = url;
        settings.CentralAutoSync = true;
        Vm.ApplySettings(settings);
        Pump();
        string settingsText = File.ReadAllText(Vm.Paths.SettingsPath);
        string keyFile = File.ReadAllText(Vm.CentralSync.Secrets.Path);
        Ok(!settingsText.Contains(secret, StringComparison.Ordinal) && !keyFile.Contains(secret, StringComparison.Ordinal) && Vm.CentralSync.Secrets.Has(url),
            "API anahtarı ayarlar.json'da yok; anahtar dosyasında yalnızca DPAPI ile şifreli (açık metin yok).");
        string cacheBefore = File.ReadAllText(cachePath);

        // ---- 2) Ayarlar → Merkezi Sunucu: "yakında" yok; elle senkronizasyon sunucuya ulaşamaz, önbellek korunur
        var sw = new SettingsWindow(Vm, this);
        sw.Show();
        await WaitFor(() => sw.IsLoaded, 5000);
        Pump();
        var categories = sw.CategoryTextsForDiagnostics();
        int cloud = categories.ToList().FindIndex(c => c.Contains("Merkezi Sunucu", StringComparison.Ordinal));
        Ok(cloud >= 0 && !categories[cloud].Contains("yakında", StringComparison.Ordinal), $"Ayarlar menüsü: \"{(cloud >= 0 ? categories[cloud] : "?")}\" (\"yakında\" etiketi yok).");
        sw.SelectCategory(cloud);
        Pump();
        var syncButton = sw.TaggedForDiagnostics<Button>("central:sync");
        var details = sw.TaggedForDiagnostics<TextBlock>("central:details");
        var status = sw.TaggedForDiagnostics<TextBlock>("central:status");
        Ok(syncButton is not null && details is not null && status is not null && sw.TaggedForDiagnostics<Button>("central:pair") is not null
           && details.Text.Contains("Merkezi bilgisayar   : 3", StringComparison.Ordinal) && details.Text.Contains("Merkezi reader       : 4", StringComparison.Ordinal),
            "Merkezi Sunucu sayfası: yetkilendirme durumu + Sunucuyla Eşleştir, Envanteri Güncelle, son başarılı senk., merkezi bilgisayar / reader sayısı, önbellek durumu: " + details?.Text.Replace("\n", " | "));
        syncButton?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => Vm.CentralSync.State.Status is not (CentralSyncStatus.Running or CentralSyncStatus.NotSynced), 15000);
        await Task.Delay(300);
        Pump();
        Ok(Vm.CentralSync.State.Status == CentralSyncStatus.Unreachable && status!.Text.Contains("Bağlantı yok", StringComparison.Ordinal)
           && File.ReadAllText(cachePath) == cacheBefore && details!.Text.Contains("son sağlam önbellekten", StringComparison.Ordinal),
            $"Sunucuya ulaşılamadı → son sağlam önbellek korundu (dosya değişmedi), çalışma şekli önbellekten: {status?.Text}");
        Ok(!status!.Text.Contains("Online", StringComparison.OrdinalIgnoreCase) && !status.Text.Contains("çevrimiçi", StringComparison.OrdinalIgnoreCase)
           && !status.Text.Contains(secret, StringComparison.Ordinal), "Durum metninde \"Online / çevrimiçi\" ve anahtar yok.");
        SaveWindowImage(sw, Path.Combine(outDir, "r60-01-ayarlar.png"));
        details!.BringIntoView();
        Pump();
        SaveWindowImage(sw, Path.Combine(outDir, "r60-01b-senkronizasyon.png"));
        sw.Close();

        // ---- 3) Yeni yarış: senkronizasyon başarısız olsa da yarış oluşturulur
        var started = DateTime.UtcNow;
        await Vm.NewSetupRaceAsync("R60 Yaris", new DateTime(2027, 6, 6), "");
        var rt = Rt!;
        Ok(rt is not null && (DateTime.UtcNow - started).TotalSeconds < 15, $"Yeni yarış sunucuya ulaşılamasa da oluşturuldu ({(DateTime.UtcNow - started).TotalSeconds:0.0} sn).");
        string list = Path.Combine(outDir, "r60-startlist.xlsx");
        WriteStartList(list, ["Bib", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"], _ => "10K");
        await LoadStartList(rt!, list);
        var k10 = rt!.Engine.Races.Single(r => r.Name == "10K");
        var main = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(0, "TP3", PointKind.Checkpoint, 3000), new CourseEditItem(0, "TP7", PointKind.Checkpoint, 7000),
            new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var tp3 = rt.Engine.Points.Single(p => p.Name == "TP3");
        var tp7 = rt.Engine.Points.Single(p => p.Name == "TP7");

        // ---- 4) Sihirbaz: merkezi bilgisayar → yalnızca onun etkin reader'ları, çoklu seçim
        var w = ShowSetupWizard()!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        w.Go(SetupStep.Readers);
        Pump();
        var options = w.PointComputerOptions(tp3.Id);
        Ok(options.Contains("SPOR-COM1  · merkezi") && options.Contains("SPOR-COM2  · merkezi") && !options.Any(o => o.StartsWith("SPOR-COM3", StringComparison.Ordinal))
           && options.Contains("PC 01") && options.Contains(EventRuntime.MainMachineName),
            $"Bilgisayar listesi: yerel (PC 01…) ve merkezi (\"· merkezi\") ayrı; devre dışı SPOR-COM3 listede yok ({options.Count} seçenek).");
        string com1 = DeviceInventory.CentralPrefix + pc1, com2 = DeviceInventory.CentralPrefix + pc2;
        w.SelectPointComputer(tp3.Id, com1);
        Pump();
        var readers = w.PointReaderOptions(tp3.Id);
        var off = readers.FirstOrDefault(x => x.Key == DeviceInventory.CentralPrefix + rd3);
        Ok(readers.Count == 3 && readers.All(x => x.Key.StartsWith(DeviceInventory.CentralPrefix, StringComparison.Ordinal)) && !off.Enabled
           && off.Text.Contains("devre dışı", StringComparison.Ordinal) && readers.Where(x => x.Key != off.Key).All(x => x.Enabled),
            "SPOR-COM1 seçildi: yalnızca ona bağlı merkezi reader'lar (bağsız yerel reader'lar yok); devre dışı COM1-RD3 seçilemez: " + string.Join(" / ", readers.Select(x => x.Text)));
        Ok(!w.SetPointReaders(tp3.Id, DeviceInventory.CentralPrefix + rd3), "Devre dışı reader işaretlenemedi.");
        Ok(w.SetPointReaders(tp3.Id, DeviceInventory.CentralPrefix + rd1, DeviceInventory.CentralPrefix + rd2), "TP3'te COM1-RD1 ve COM1-RD2 işaretlendi (bir noktada birden çok reader).");
        Pump();
        var tp3Readers = rt.Readers.Where(r => r.Config.PointId == tp3.Id).Select(r => r.Config).OrderBy(c => c.Name).ToList();
        Ok(tp3Readers.Count == 2 && tp3Readers.All(c => c.ComputerName == "SPOR-COM1") && tp3Readers[0].DeviceId == DeviceInventory.CentralPrefix + rd1
           && tp3Readers[0].Host == "192.168.1.100" && rt.CentralComputerKeyOf("SPOR-COM1") == com1,
            $"Yarış kaydı: {string.Join(", ", tp3Readers.Select(c => $"{c.Name} {c.Host}:{c.Port} [{c.DeviceId}]"))}; bilgisayar kimliği yarış meta'sında.");

        // ---- 5) Aynı yerel IP başka bilgisayarda
        w.SelectPointComputer(tp7.Id, com2);
        Pump();
        Ok(w.SetPointReaders(tp7.Id, DeviceInventory.CentralPrefix + rd4), "TP7: SPOR-COM2 + COM2-RD1 (COM1-RD1 ile aynı 192.168.1.100:10000).");
        Pump();
        var tp7Reader = rt.Readers.SingleOrDefault(r => r.Config.PointId == tp7.Id)?.Config;
        Ok(tp7Reader is { Host: "192.168.1.100", Port: 10000, ComputerName: "SPOR-COM2" }, "Aynı yerel IP:port farklı bilgisayarda kaydedildi (IP kimlik değil).");
        SaveWindowImage(w, Path.Combine(outDir, "r60-02-sihirbaz.png"));

        // ---- 6) Web Admin'de değişiklik (yeni önbellek): ad / IP değişti, COM1-RD2 devre dışı — yarıştaki atamalar değişmez
        var before = rt.Readers.Select(r => r.Config).OrderBy(c => c.Id).ToList();
        WriteCache(2, "SPOR-COM1-YENI", "192.168.7.7", rd2Enabled: false);
        w.RefreshForDiagnostics();
        Pump();
        var after = rt.Readers.Select(r => r.Config).OrderBy(c => c.Id).ToList();
        string selected = w.PointComputerText(tp3.Id);
        var readers2 = w.PointReaderOptions(tp3.Id);
        Ok(before.SequenceEqual(after) && selected == "SPOR-COM1-YENI  · merkezi"
           && readers2.Single(x => x.Key == DeviceInventory.CentralPrefix + rd2) is { Checked: true, Enabled: true } r2 && r2.Text.Contains("devre dışı", StringComparison.Ordinal),
            $"Merkezi değişiklik yarıştaki reader kayıtlarını değiştirmedi (ad / IP / bilgisayar aynı); seçim GUID ile korunuyor (\"{selected}\"); zaten seçili devre dışı reader işaretli kalıyor.");

        // ---- 7) Yerel envanter ve yerel bilgisayar çalışmaya devam eder
        var tree = rt.GetDeviceTree();
        Ok(tree.Races.SelectMany(r => r.Points).Where(p => p.Point.Id is var id && (id == tp3.Id || id == tp7.Id)).All(p => p.Problems.Count == 0) && rt.ConnectedCount == 0,
            "TP3 / TP7 cihaz ataması tamam; hiçbir reader'a bağlanılmadı (Online gösterilmedi).");
        w.SelectPointComputer(main.Id, "PC05");
        Pump();
        Ok(w.SetPointReaders(main.Id, "RD01"), "Yerel envanter: Finish'e PC 05 + Reader 01 atanabildi (merkezi sunucu olmadan).");
        Pump();
        Ok(rt.Readers.Any(r => r.Config.PointId == main.Id && r.Config.DeviceId == "envanter:RD01"), "Yerel reader kaydı \"envanter:RD01\".");

        // ---- 8) Yeniden açılış
        string db = rt.Db.Path;
        int count = rt.Readers.Count;
        w.Close();
        await Vm.CloseEventAsync();
        await Vm.OpenEventAsync(db);
        await WaitFor(() => Rt is { } x && x.Db.Path == db, 10000);
        Pump();
        Ok(Rt!.Readers.Count == count && Rt.CentralComputerKeyOf("SPOR-COM1") == com1
           && Rt.Readers.Count(r => DeviceInventory.IsCentralKey(r.Config.DeviceId)) == 3, $"Yeniden açılışta {count} reader ve merkezi kimlikler korundu.");
        string logs = string.Concat(Directory.GetFiles(Vm.Paths.LogsDir).Select(File.ReadAllText));
        Ok(!logs.Contains(secret, StringComparison.Ordinal) && logs.Contains("Merkezi envanter senkronizasyonu", StringComparison.Ordinal),
            "Günlükte senkronizasyon kayıtları var, API anahtarı yok.");
        if (SetupWizard is { } open) open.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }
}
