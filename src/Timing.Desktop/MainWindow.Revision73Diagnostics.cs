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
    /// Tanılama (--r73, --demo OLMADAN, ayrı --data-root zorunlu): Yarışı Sunucuya Gönder — GERÇEK WPF pencereleri ve GERÇEK HTTP. Arka uç --r61 ile aynı
    /// (varsayılan tanılama içi sunucu; YBT_R61_* verilirse Docker ybt-test). Fiziksel saha bilgisayarı ve gerçek reader YOKTUR.
    /// </summary>
    public async Task<string> RunRevision73DiagnosticsAsync(string outDir)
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
        string url = backend.Url, sendKey = await backend.CreateSendKeyAsync();

        // ---- 1) Düğme: Envanter'in yanında, aynı stil / yükseklik / satır; yarış yokken pasif
        var bar = UiTree.FindAncestor<WrapPanel>(InventoryButton)!;
        var items = bar.Children.OfType<FrameworkElement>().ToList();
        Point pi = InventoryButton.TranslatePoint(new Point(0, 0), bar), ps = SendRaceButton.TranslatePoint(new Point(0, 0), bar);
        Ok(items.IndexOf(SendRaceHost) == items.IndexOf(InventoryButton) + 1 && SendRaceButton.Content?.ToString() == "Yarışı Sunucuya Gönder" && SendRaceButton.Tag?.ToString() == ""
           && ReferenceEquals(SendRaceButton.Style, InventoryButton.Style), "\"Yarışı Sunucuya Gönder\" Envanter'in hemen yanında; bulut yükleme simgesi, aynı düğme stili.");
        Ok(Math.Abs(SendRaceButton.ActualHeight - InventoryButton.ActualHeight) < 0.5 && Math.Abs(pi.Y - ps.Y) < 0.5, $"Aynı yükseklik ({SendRaceButton.ActualHeight:0.#}) ve aynı satır; araç çubuğu {bar.ActualHeight:0.#} px.");
        Ok(!SendRaceButton.IsEnabled && SendRaceIndicator.Visibility != Visibility.Visible, "Açık yarış yokken düğme pasif, gösterge gizli.");

        // ---- 2) Anahtarlar: envanter anahtarı + AYRI gönderme anahtarı (Ayarlar)
        var settings = Vm.Settings.Clone();
        settings.CentralAutoSync = true;
        settings.CentralSyncIntervalSeconds = 15;
        settings.CentralServerUrl = url;
        Vm.ApplySettings(settings);
        Vm.CentralSync.Secrets.Save(url, backend.ApiKey);
        await Vm.SyncCentralAsync("tanılama");
        var sw = new SettingsWindow(Vm, this);
        sw.Show();
        await WaitFor(() => sw.IsLoaded, 5000);
        sw.SelectCategory(sw.CategoryTextsForDiagnostics().ToList().FindIndex(c => c.Contains("Merkezi Sunucu", StringComparison.Ordinal)));
        Pump();
        // Revizyon 87: Ayarlar'da anahtar alanı YOK; önceki sürümde girilmiş yarış gönderme anahtarı şifreli depoda (geçiş öncesi durum) çalışmaya devam eder.
        Vm.CentralSync.Secrets.Save(CentralRaceClient.SendKeySlot(url), sendKey);
        bool noKeyField = sw.TaggedForDiagnostics<PasswordBox>("central:sendkey") is null && sw.TaggedForDiagnostics<Button>("central:pair") is not null;
        Pump();
        string settingsTexts = string.Join("\n", Texts(sw));
        SaveWindowImage(sw, Path.Combine(outDir, "r73-00-ayarlar.png"));
        sw.Close();
        Ok(noKeyField && CentralRaceClient.HasSendKey(Vm.CentralSync, url) && Vm.CentralSync.Secrets.Read(url, out _) == backend.ApiKey, "Eski yarış gönderme anahtarı şifreli depoda çalışıyor; Ayarlar'da anahtar alanı yok (Sunucuyla Eşleştir var); envanter anahtarı değişmedi.");

        // ---- 3) Yarış: 21K (Start / Finish + 5K + 10K); cihaz yok → ön kontrol
        await Vm.NewSetupRaceAsync("R73 Yarış" + tag, new DateTime(2027, 6, 6), "");
        var rt = Rt!;
        if (SetupWizard is { } wizard) wizard.Close();
        rt.SaveRace(new Race(0, "21K", 0, 21097.5, 1, null, 1200));
        var race = rt.Engine.Races.Single(r => r.Name == "21K");
        var main = rt.MainFinish!;
        rt.SaveCourse(race.Id, [new CourseEditItem(0, "5K", PointKind.Checkpoint, 5000), new CourseEditItem(0, "10K", PointKind.Checkpoint, 10000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 21097.5)]);
        rt.SetSharedStartFinish(race.Id, true);
        var p5 = rt.Engine.Points.Single(p => p.Name == "5K");
        var p10 = rt.Engine.Points.Single(p => p.Name == "10K");
        Vm.UpdateRaceSendState();
        Pump();
        Ok(SendRaceButton.IsEnabled && Vm.RaceSendState == RaceSendState.NotSent && SendRaceIndicator.Background == Theme.Brush("MutedBrush"), "Yarış açılınca düğme etkin; gösterge GRİ (gönderilmedi).");

        RaceSendWindow? window = null;
        async Task Send()
        {
            SendRaceButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            window = Application.Current.Windows.OfType<RaceSendWindow>().Single();
            await WaitFor(() => window.IsLoaded && window.Running is { IsCompleted: true }, 60000);
            await Task.Delay(150);
            Pump();
        }
        await Send();
        Ok(window!.Lines.Any(l => l.Contains("21K / 5K", StringComparison.Ordinal)) && window.Lines.Any(l => l.Contains("21K / 10K", StringComparison.Ordinal)) && Vm.RaceSendState == RaceSendState.Failed
           && SendRaceIndicator.Background == Theme.Brush("RedBrush") && rt.CentralRaceSent is null, "Ön kontrol hangi mesafe / nokta olduğunu bildirdi, hiçbir şey gönderilmedi, gösterge KIRMIZI: " + string.Join(" ; ", window.Lines));
        SaveWindowImage(window, Path.Combine(outDir, "r73-01-on-kontrol.png"));

        // ---- 4) Atama + gönderme
        var inv = Vm.LoadInventory();
        rt.Inventory = inv;
        string k1 = DeviceInventory.CentralPrefix + backend.ComputerUid("PC01" + tag), k2 = DeviceInventory.CentralPrefix + backend.ComputerUid("PC02" + tag);
        rt.AssignInventoryDevices(p5.Id, inv.Computer(k1), [.. inv.ReadersFor(k1)]);
        rt.AssignInventoryDevices(p10.Id, inv.Computer(k2), [.. inv.ReadersFor(k2)]);
        await Send();
        string uid = rt.CentralRaceUid ?? "";
        Ok(window!.ResultText.StartsWith("Yarış sunucuya başarıyla gönderildi. 2 bilgisayara görev atandı. 0 bilgisayar görevi aldı.", StringComparison.Ordinal) && window.ResultText.Contains("2 bilgisayarın bağlantısı bekleniyor", StringComparison.Ordinal),
            "Gönderildi; sahte \"alındı\" yok: " + window.ResultText);
        Ok(Vm.RaceSendState == RaceSendState.Synced && SendRaceIndicator.Background == Theme.Brush("GreenBrush") && rt.CentralRaceSent?.Revision == 1, "Gösterge YEŞİL: " + Vm.RaceSendTip);
        SaveWindowImage(window, Path.Combine(outDir, "r73-02-gonderildi.png"));
        SaveWindowImage(this, Path.Combine(outDir, "r73-03-ana-ekran.png"));

        // ---- 5) Saha bilgisayarı görevi alır → gerçek onay pencereye kendiliğinden yansır
        await backend.FieldAckAsync("PC01" + tag);
        bool got = await WaitFor(() => window.ResultText.Contains("1 bilgisayar görevi aldı", StringComparison.Ordinal), 20000);
        Ok(got && window.Lines.Any(l => l.StartsWith("PC01" + tag, StringComparison.Ordinal) && l.Contains("Görev alındı", StringComparison.Ordinal)), "Alındı onayı açık pencereye kendiliğinden geldi: " + window.ResultText);
        SaveWindowImage(window, Path.Combine(outDir, "r73-04-alindi.png"));

        // ---- 6) Yarış Hazırlığı
        var ready = OpsWindows.ShowReadiness(this);
        await WaitFor(() => ready.IsLoaded && ready.Rows.Any(r => r.TaskText == "Alındı"), 15000);
        Pump();
        var r5 = ready.Rows.FirstOrDefault(r => r.Point == "5K");
        var r10 = ready.Rows.FirstOrDefault(r => r.Point == "10K");
        var sf = ready.Rows.FirstOrDefault(r => r.Computer == EventRuntime.MainMachineName);
        Ok(r5 is { Distance: "21K" } && r5.Computer == "PC01" + tag && r5.TaskText == "Alındı" && r10?.TaskText == "Bekliyor" && sf is not null,
            $"Yarış Hazırlığı: 5K {r5?.Computer} görev \"{r5?.TaskText}\" bağlantı \"{r5?.PcText}\"; 10K görev \"{r10?.TaskText}\"; Start / Finish \"{sf?.Computer}\".");
        Ok(r5?.ReaderBrush == OpsStatus.LightBrush(Timing.Clock.ReaderLightColor.Black) && r5.TaskBrush == Theme.Brush("InfoBrush") && r10?.TaskBrush == Theme.Brush("AmberBrush") && r5.Warning.Contains("Reader bağlı değil", StringComparison.Ordinal),
            "Reader durumu evrensel standarttan (bağlı değil = siyah); görev / bilgisayar renkleri ayrı; sorunlu nokta işaretli: " + r5?.Warning);
        SaveWindowImage(ready, Path.Combine(outDir, "r73-05-hazirlik.png"));
        ready.Close();

        // ---- 7) Yeniden gönderme / güncelleme
        await Send();
        Ok(window.ResultText.StartsWith("Yarış sunucuda zaten güncel.", StringComparison.Ordinal) && rt.CentralRaceSent?.Revision == 1, "Yeniden gönderme: yeni revizyon / mükerrer kayıt yok — " + window.ResultText);
        rt.SaveRaceInfo("R73 Yeni Ad" + tag, new DateTime(2027, 6, 6), "");
        Vm.UpdateRaceSendState();
        Pump();
        Ok(Vm.RaceSendState == RaceSendState.NeedsUpdate && SendRaceIndicator.Background == Theme.Brush("AmberBrush"), "Yarış değişince gösterge TURUNCU: " + Vm.RaceSendTip);
        await Send();
        Ok(rt.CentralRaceSent?.Revision == 2 && rt.CentralRaceUid == uid && Vm.RaceSendState == RaceSendState.Synced, "Güncelleme: aynı yarış kimliği, revizyon 2, gösterge yeniden YEŞİL.");

        // ---- 8) Devre dışı reader → gönderme engellenir, cihazın adı yazılır
        await backend.DisableReaderAsync("RD-B" + tag);
        rt.SaveRaceInfo("R73 Son Ad" + tag, new DateTime(2027, 6, 6), "");
        await Send();
        Ok(Vm.RaceSendState == RaceSendState.Failed && window.Lines.Any(l => l.Contains("10K", StringComparison.Ordinal) && l.Contains("RD-B" + tag, StringComparison.Ordinal) && l.Contains("devre dışı", StringComparison.Ordinal)) && rt.CentralRaceSent?.Revision == 2,
            "Devre dışı reader gönderimi durdurdu: " + string.Join(" ; ", window.Lines));

        // ---- 9) Sunucu kapalı: sahte başarı yok, yerel yarış çalışır
        await backend.StopAsync();
        await Send();
        Ok(Vm.RaceSendState == RaceSendState.Failed && !window.ResultText.Contains("başarıyla", StringComparison.Ordinal) && window.ResultText.Length > 0, "Sunucu kapalı: " + window.ResultText);
        rt.SaveRaceInfo("R73 Yerel" + tag, new DateTime(2027, 6, 6), "");
        Ok(rt.CentralRaceUid == uid && rt.CentralRaceSent?.Revision == 2, "Sunucu kapalıyken yerel yarış yönetimi çalışıyor; kimlik ve son gönderim korunuyor.");
        await backend.StartAsync();
        await backend.FinishRacesAsync();

        // ---- 10) Gizli bilgi
        string logs = string.Concat(Directory.GetFiles(Vm.Paths.LogsDir).Select(File.ReadAllText));
        string all = logs + settingsTexts + File.ReadAllText(Vm.Paths.SettingsPath) + string.Join("\n", Texts(window));
        Ok(!all.Contains(sendKey, StringComparison.Ordinal) && !all.Contains(backend.ApiKey, StringComparison.Ordinal) && (backend.AdminPassword.Length == 0 || !all.Contains(backend.AdminPassword, StringComparison.Ordinal)),
            "Anahtarlar ve yönetici parolası günlükte, ayarlarda, ekranlarda yok.");

        await Vm.CloseEventAsync();
        Pump();
        Ok(!Application.Current.Windows.OfType<RaceSendWindow>().Any() && !SendRaceButton.IsEnabled, "Yarış kapanınca gönderme penceresi kapandı, düğme pasif.");
        return report.ToString();
    }
}
