using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Timing.App;
using Timing.Protocol;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r87, --demo OLMADAN, ayrı --data-root zorunlu): ana YBT.exe'nin merkezi sunucuyla TEK SEFERLİK yönetim eşleştirmesi — GERÇEK WPF
    /// pencereleri ve GERÇEK HTTP. Arka uç --r61 ile aynı (varsayılan tanılama içi sunucu; YBT_R61_* verilirse Docker ybt-test). Eski elle girilmiş
    /// anahtarlar → eşleştirme (hatalı parolada eski yetki korunur) → envanter güncelleme → yarış gönderme (anahtar sorulmaz) → yeniden açılış.
    /// </summary>
    public async Task<string> RunRevision87DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        string tag = "-" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        await using R61Backend backend = Environment.GetEnvironmentVariable("YBT_R61_URL") is { Length: > 0 } dockerUrl
            ? await R61DockerBackend.CreateAsync(dockerUrl, tag)
            : R61FakeBackend.Create(tag);
        report.AppendLine("Arka uç: " + backend.Description);
        string url = backend.Url;
        var secrets = Vm.CentralSync.Secrets;
        string sendSlot = CentralRaceClient.SendKeySlot(url), mgmtSlot = CentralCredentials.ManagementSlot(url);
        int shownBefore = CentralPairDialog.ShownCount;
        try
        {
            // ---- 1) Önceki sürümün elle girilmiş anahtarları (Revizyon 60 envanter + Revizyon 73 yarış gönderme) çalışmaya devam eder
            string legacySend = await backend.CreateSendKeyAsync();
            var settings = Vm.Settings.Clone();
            settings.CentralServerUrl = url;
            settings.CentralAutoSync = true;
            settings.CentralSyncIntervalSeconds = 60;
            Vm.ApplySettings(settings);
            secrets.Save(url, backend.ApiKey);
            secrets.Save(sendSlot, legacySend);
            var legacySync = await Vm.SyncCentralAsync("tanılama (eski anahtar)");
            Ok(CentralCredentials.KindOf(secrets, url) == CentralAuthKind.Legacy && legacySync.Status == CentralSyncStatus.Ok,
                $"Eski anahtarlar kayıtlı: yetkilendirme \"eski API anahtarı\", envanter senkronizasyonu çalışıyor ({legacySync.Message}).");

            // ---- 2) Ayarlar → Merkezi Sunucu: anahtar alanı / Anahtarı Kaydet / Sil YOK; yetkilendirme durumu + Sunucuyla Eşleştir + Envanteri Güncelle
            var sw = new SettingsWindow(Vm, this);
            sw.Show();
            await WaitFor(() => sw.IsLoaded, 5000);
            sw.SelectCategory(sw.CategoryTextsForDiagnostics().ToList().FindIndex(c => c.Contains("Merkezi Sunucu", StringComparison.Ordinal)));
            Pump();
            var pair = sw.TaggedForDiagnostics<Button>("central:pair");
            var syncButton = sw.TaggedForDiagnostics<Button>("central:sync");
            var auth = sw.TaggedForDiagnostics<TextBlock>("central:auth");
            var status = sw.TaggedForDiagnostics<TextBlock>("central:status");
            var pageTexts = string.Join("\n", Texts(sw));
            Ok(!FindAll<PasswordBox>(sw).Any() && sw.TaggedForDiagnostics<Button>("central:savekey") is null && sw.TaggedForDiagnostics<Button>("central:removekey") is null
               && sw.TaggedForDiagnostics<Button>("central:savesendkey") is null && !pageTexts.Contains("Anahtarı Kaydet", StringComparison.Ordinal) && !pageTexts.Contains("API anahtarı", StringComparison.Ordinal),
                "Merkezi Sunucu sayfasında API anahtarı alanı, Anahtarı Kaydet / Anahtarı Sil ve anahtar açıklaması yok.");
            Ok(pair is not null && syncButton?.Content?.ToString() == "Envanteri Güncelle" && auth is not null && status is not null && sw.TaggedForDiagnostics<TextBox>("central:url") is not null,
                $"Sayfada sunucu adresi, bağlantı durumu, yetkilendirme durumu (\"{auth?.Text}\"), otomatik senkronizasyon, aralık ve \"{syncButton?.Content}\" var.");
            Ok(auth!.Text.Contains("eski", StringComparison.OrdinalIgnoreCase), "Eski anahtarla çalışırken yetkilendirme durumu bunu açıkça yazıyor: " + auth.Text);
            SaveWindowImage(sw, Path.Combine(outDir, "r87-01-ayarlar-eski.png"));

            // ---- 3) Hatalı parola: eşleştirme yapılmaz, çalışan eski yetkilendirme KALDIRILMAZ
            CentralPairDialog.AutoAnswer = () => (backend.AdminUser, "yanlis-parola-r87");
            pair!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => CentralPairDialog.ShownCount == shownBefore + 1 && CentralPairDialog.LastResult is not null && !Vm.CentralPairing, 20000);
            Pump();
            var bad = CentralPairDialog.LastResult;
            Ok(bad is { Ok: false } && CentralCredentials.KindOf(secrets, url) == CentralAuthKind.Legacy && secrets.Read(url, out _) == backend.ApiKey && secrets.Read(sendSlot, out _) == legacySend && !secrets.Has(mgmtSlot),
                $"Hatalı parola reddedildi (HTTP {bad?.HttpStatus}); eski anahtarlar yerinde, yeni kimlik yazılmadı: {bad?.Message}");

            // ---- 4) Doğru yönetici bilgisi: tek seferlik eşleştirme → kimlik DPAPI ile saklanır, eski anahtarlar doğrulamadan SONRA kaldırılır
            CentralPairDialog.AutoAnswer = () => (backend.AdminUser, backend.AdminPassword);
            pair.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => CentralPairDialog.ShownCount == shownBefore + 2 && CentralPairDialog.LastResult is { Ok: true } && !Vm.CentralPairing, 20000);
            await WaitFor(() => auth.Text.Contains("eşleştirildi", StringComparison.OrdinalIgnoreCase), 5000);
            Pump();
            var good = CentralPairDialog.LastResult;
            string? secret = secrets.Read(mgmtSlot, out _);
            Ok(good is { Ok: true, LegacyRemoved: true } && CentralCredentials.KindOf(secrets, url) == CentralAuthKind.Paired && !secrets.Has(url) && !secrets.Has(sendSlot) && secret is not null,
                $"Eşleştirildi (\"{good?.KeyName}\"); eski anahtarlar kaldırıldı; yetkilendirme: {auth.Text}");
            Ok(Vm.CentralSync.State.Status == CentralSyncStatus.Ok, "Eşleştirmeden hemen sonra envanter yeni kimlikle güncellendi: " + Vm.CentralSync.State.Message);

            // ---- 5) Envanteri Güncelle: anahtar sorulmaz, merkezi envanter doğrudan güncellenir
            await backend.RenameComputerAsync("PC02" + tag, "PC02Y" + tag);
            syncButton!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => Vm.CentralSync.State.Status is not (CentralSyncStatus.Running or CentralSyncStatus.NotSynced) && syncButton.IsEnabled, 20000);
            await Task.Delay(200);
            Pump();
            var cache = Vm.CentralSync.LoadCache(url, out _);
            Ok(Vm.CentralSync.State.Status == CentralSyncStatus.Ok && cache?.Computers.Any(c => c.Name == "PC02Y" + tag) == true && CentralPairDialog.ShownCount == shownBefore + 2,
                $"\"Envanteri Güncelle\" pencere / anahtar sormadan Web Admin değişikliğini getirdi: {status!.Text}");
            SaveWindowImage(sw, Path.Combine(outDir, "r87-02-ayarlar-eslesti.png"));
            sw.Close();
            await backend.RenameComputerAsync("PC02Y" + tag, "PC02" + tag);
            await Vm.SyncCentralAsync("tanılama");

            // ---- 6) Yarışı Sunucuya Gönder: yarış, mesafeler, noktalar, bilgisayar / reader atamaları ve saha görevleri — anahtar sorulmaz
            await Vm.NewSetupRaceAsync("R87 Yarış" + tag, new DateTime(2027, 6, 6), "");
            var rt = Rt!;
            if (SetupWizard is { } wizard) wizard.Close();
            rt.SaveRace(new Race(0, "21K", 0, 21097.5, 1, null, 1200));
            var race = rt.Engine.Races.Single(r => r.Name == "21K");
            var main = rt.MainFinish!;
            rt.SaveCourse(race.Id, [new CourseEditItem(0, "5K", PointKind.Checkpoint, 5000), new CourseEditItem(0, "10K", PointKind.Checkpoint, 10000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 21097.5)]);
            rt.SetSharedStartFinish(race.Id, true);
            var inv = Vm.LoadInventory();
            rt.Inventory = inv;
            string k1 = DeviceInventory.CentralPrefix + backend.ComputerUid("PC01" + tag), k2 = DeviceInventory.CentralPrefix + backend.ComputerUid("PC02" + tag);
            rt.AssignInventoryDevices(rt.Engine.Points.Single(p => p.Name == "5K").Id, inv.Computer(k1), [.. inv.ReadersFor(k1)]);
            rt.AssignInventoryDevices(rt.Engine.Points.Single(p => p.Name == "10K").Id, inv.Computer(k2), [.. inv.ReadersFor(k2)]);
            Vm.UpdateRaceSendState();
            Pump();
            SendRaceButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => Application.Current.Windows.OfType<RaceSendWindow>().Any(), 10000);
            var window = Application.Current.Windows.OfType<RaceSendWindow>().Single();
            await WaitFor(() => window.IsLoaded && window.Running is { IsCompleted: true }, 60000);
            await Task.Delay(150);
            Pump();
            Ok(window.ResultText.StartsWith("Yarış sunucuya başarıyla gönderildi. 2 bilgisayara görev atandı.", StringComparison.Ordinal) && rt.CentralRaceSent?.Revision == 1
               && CentralPairDialog.ShownCount == shownBefore + 2, "Yarış gönderildi, saha görevleri dağıtıldı; anahtar / parola sorulmadı: " + window.ResultText);
            await backend.FieldAckAsync("PC01" + tag);
            bool got = await WaitFor(() => window.ResultText.Contains("1 bilgisayar görevi aldı", StringComparison.Ordinal), 20000);
            Ok(got, "Saha görev onayı (Agent taskAck) yeni kimlikle okunan durumda göründü: " + window.ResultText);
            SaveWindowImage(window, Path.Combine(outDir, "r87-03-yaris-gonderildi.png"));
            window.Close();

            // ---- 7) Yeniden açılış: aynı kullanıcı + aynı uygulama verisi → kimlik DPAPI'den okunur, hiçbir şey sorulmaz
            var reopened = new CentralInventorySync(Vm.Paths.Root);
            reopened.Refresh(url);
            var again = await reopened.SyncAsync(url, "tanılama (yeniden açılış)");
            Ok(again.Status == CentralSyncStatus.Ok && CentralPairDialog.ShownCount == shownBefore + 2, "Program yeniden açılmış gibi yeni servis: kimlik şifreli depodan okundu, parola / anahtar istenmedi (" + again.Message + ").");

            // ---- 8) Kimlik yoksa "Envanteri Güncelle" eşleştirmeyi kendiliğinden açar; yeniden eşleştirme önceki kimliği iptal eder
            secrets.Remove(mgmtSlot);
            var sw2 = new SettingsWindow(Vm, this);
            sw2.Show();
            await WaitFor(() => sw2.IsLoaded, 5000);
            sw2.SelectCategory(sw2.CategoryTextsForDiagnostics().ToList().FindIndex(c => c.Contains("Merkezi Sunucu", StringComparison.Ordinal)));
            Pump();
            var auth2 = sw2.TaggedForDiagnostics<TextBlock>("central:auth")!;
            Ok(auth2.Text.Contains("eşleştirilmedi", StringComparison.OrdinalIgnoreCase), "Kimlik yokken yetkilendirme durumu: " + auth2.Text);
            sw2.TaggedForDiagnostics<Button>("central:sync")!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await WaitFor(() => CentralPairDialog.ShownCount == shownBefore + 3 && !Vm.CentralPairing && Vm.CentralSync.State.Status is not CentralSyncStatus.Running && secrets.Has(mgmtSlot), 30000);
            await Task.Delay(300);
            Pump();
            Ok(CentralPairDialog.ShownCount == shownBefore + 3 && secrets.Has(mgmtSlot) && Vm.CentralSync.State.Status == CentralSyncStatus.Ok, "Kimlik yokken \"Envanteri Güncelle\" önce eşleştirmeyi açtı, sonra envanteri güncelledi.");
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) })
            using (var req = new HttpRequestMessage(HttpMethod.Get, url + "/api/v1/inventory/snapshot"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
                using var res = await http.SendAsync(req);
                Ok((int)res.StatusCode == 401, $"Yeniden eşleştirme bu kurulumun önceki kimliğini sunucuda iptal etti (eski kimlik: HTTP {(int)res.StatusCode}).");
            }
            sw2.Close();

            // ---- 9) Gizli bilgi: parola ve kimlik açık metin olarak hiçbir yerde yok
            string current = secrets.Read(mgmtSlot, out _) ?? "";
            string logs = string.Concat(Directory.GetFiles(Vm.Paths.LogsDir).Select(File.ReadAllText));
            string all = logs + File.ReadAllText(Vm.Paths.SettingsPath) + File.ReadAllText(secrets.Path) + pageTexts;
            Ok(current.Length > 0 && !all.Contains(current, StringComparison.Ordinal) && !all.Contains(secret ?? "-", StringComparison.Ordinal) && !all.Contains(backend.AdminPassword, StringComparison.Ordinal)
               && !all.Contains("yanlis-parola-r87", StringComparison.Ordinal), "Yönetici parolası ve kurulum kimliği günlükte, ayarlarda, anahtar dosyasında (DPAPI) ve ekranda açık metin değil.");
            await Vm.CloseEventAsync();
            await backend.FinishRacesAsync();
        }
        finally
        {
            CentralPairDialog.AutoAnswer = null;
            await backend.RevokeManagementKeysAsync(Vm.Settings.InstallationId);
        }
        return report.ToString();
    }
}
