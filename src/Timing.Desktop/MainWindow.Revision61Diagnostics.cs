using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Timing.App;
using Timing.Racing;
using Timing.Storage;

namespace Timing.Desktop;

public partial class MainWindow
{
    /// <summary>
    /// Tanılama (--r61, --demo OLMADAN, ayrı --data-root zorunlu): Envanter penceresi ve merkezi envanterin bütün ekranlara yansıması GERÇEK WPF
    /// pencerelerinde ve GERÇEK HTTP istekleriyle. Arka uç:
    ///  • varsayılan: tanılama içinde 127.0.0.1 üzerinde çalışan küçük HTTP sunucusu (YBT.Server snapshot biçimi, ETag / 304, Bearer anahtar);
    ///  • <c>YBT_R61_URL</c> + <c>YBT_R61_ADMIN_USER</c> + <c>YBT_R61_ADMIN_PASS_FILE</c> (+ <c>YBT_R61_NGINX</c>) verilirse Docker test sunucusu
    ///    (ybt-test): değişiklikler Web Admin API'siyle yapılır, sunucu Nginx konteyneri durdurularak kapatılır. Yalnızca "ybt-test-" konteynerine dokunur.
    /// Senaryo: üst menü Envanter düğmesi (Web Servisleri ile Bilinmeyen Chip arasında, aynı stil / yükseklik), açık yarış olmadan pencere,
    /// Envanteri Yenile (gerçek istek), PC01 → SPOR-COM1 yeniden başlatmadan, ikinci yenilemede 304, otomatik senkronizasyonla ad değişikliği,
    /// yeni yarış sihirbazında yeni ad, reader adı / bilgisayar eşleşmesi değişimi açık sihirbaza yansır, yeni bilgisayar / reader, silinen ve
    /// devre dışı kayıtlar, sunucu durunca önbellekten çalışma (turuncu), yeniden açılınca otomatik toparlanma (yeşil), yarış atamaları değişmez,
    /// anahtar arayüzde / günlükte yok, Web Admin'i Aç, sağ tık cihaz kimliği, arama ve sıralama. Reader'a bağlanılmaz.
    /// </summary>
    public async Task<string> RunRevision61DiagnosticsAsync(string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        void Ok(bool condition, string text) => report.AppendLine((condition ? "[OK] " : "[HATA] ") + text);
        await WaitFor(() => IsVisible, 10000);
        Pump();
        Ok(!string.Equals(Path.GetFullPath(Vm.Paths.Root).TrimEnd('\\'), DataPaths.DefaultAppRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase),
            $"Uygulama verisi ayrı tanılama klasöründe: {Vm.Paths.Root}.");

        string tag = "-" + DateTime.Now.ToString("HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        await using R61Backend backend = Environment.GetEnvironmentVariable("YBT_R61_URL") is { Length: > 0 } dockerUrl
            ? await R61DockerBackend.CreateAsync(dockerUrl, tag)
            : R61FakeBackend.Create(tag);
        report.AppendLine("Arka uç: " + backend.Description);
        string url = backend.Url;
        string secret = backend.ApiKey;

        // ---- 1) Üst menü: Envanter düğmesi Web Servisleri ile Bilinmeyen Chip arasında, aynı stil / yükseklik, tek satır
        var toolbar = UiTree.FindAncestor<WrapPanel>(InventoryButton);
        var items = toolbar?.Children.OfType<FrameworkElement>().ToList() ?? [];
        int at = items.IndexOf(InventoryButton);
        var web = at > 0 ? items[at - 1] as Button : null;
        // Revizyon 73: Envanter ile Bilinmeyen Chip arasında "Yarışı Sunucuya Gönder" var.
        var unknown = at >= 0 && at + 2 < items.Count && ReferenceEquals(items[at + 1], SendRaceHost) ? items[at + 2] : null;
        var unknownButton = (unknown as Grid)?.Children.OfType<Button>().FirstOrDefault();
        Ok(web?.Content?.ToString() == Loc.T("Menu.WebServices") && unknownButton?.Content?.ToString() == Loc.T("Menu.UnknownTags")
           && InventoryButton.Content?.ToString() == "Envanter" && ReferenceEquals(InventoryButton.Style, web.Style) && InventoryButton.Tag?.ToString() == "",
            "Üst menüde \"Envanter\" Web Servisleri ile Bilinmeyen Chip arasında, aynı ToolButton stili (turuncu çizgisel simge).");
        Point pw = web!.TranslatePoint(new Point(0, 0), toolbar), pi = InventoryButton.TranslatePoint(new Point(0, 0), toolbar);
        Ok(Math.Abs(InventoryButton.ActualHeight - web.ActualHeight) < 0.5 && Math.Abs(pw.Y - pi.Y) < 0.5 && InventoryButton.FontSize == web.FontSize,
            $"Düğme yüksekliği / yazı boyutu aynı, aynı satırda (yükseklik {InventoryButton.ActualHeight:0.#} = {web.ActualHeight:0.#}; araç çubuğu {toolbar!.ActualHeight:0.#} px).");
        Ok(Vm.Runtime is null, "Açık yarış yok (Envanter yarıştan bağımsız açılmalı).");

        // ---- 2) Ayarlar: kutudaki adresle senkronizasyon adresi AYARLARA yazar (kök neden), anahtar şifreli
        var settings = Vm.Settings.Clone();
        settings.CentralAutoSync = true;
        settings.CentralSyncIntervalSeconds = 15;
        settings.CentralServerUrl = "";
        Vm.ApplySettings(settings);
        Vm.CentralSync.Secrets.Save(url, secret);
        var sw = new SettingsWindow(Vm, this);
        sw.Show();
        await WaitFor(() => sw.IsLoaded, 5000);
        Pump();
        int cloud = sw.CategoryTextsForDiagnostics().ToList().FindIndex(c => c.Contains("Merkezi Sunucu", StringComparison.Ordinal));
        sw.SelectCategory(cloud);
        Pump();
        var urlBox = sw.TaggedForDiagnostics<TextBox>("central:url")!;
        urlBox.Text = url;
        Pump();
        sw.TaggedForDiagnostics<Button>("central:sync")!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => !Vm.CentralSync.IsRunning && Vm.CentralSync.State.Status is CentralSyncStatus.Ok or CentralSyncStatus.Unreachable or CentralSyncStatus.Unauthorized or CentralSyncStatus.InvalidResponse, 20000);
        Pump();
        Ok(Vm.CentralServerUrl == url && Vm.CentralSync.State.Status == CentralSyncStatus.Ok,
            $"Ayarlar'da kaydedilmemiş adresle \"Envanteri Güncelle\": adres ayarlara yazıldı ({Vm.CentralServerUrl}), senkronizasyon {Vm.CentralSync.State.Status} — Revizyon 60 kök nedeni (iki farklı adres) giderildi.");
        string settingsTexts = string.Join("\n", Texts(sw));
        sw.Close();
        Pump();

        // ---- 3) Envanter penceresi: üst menü düğmesiyle, açık yarış olmadan
        InventoryButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        var inv = OpsWindows.OpenWindows.OfType<InventoryWindow>().SingleOrDefault();
        await WaitFor(() => inv?.IsLoaded == true, 5000);
        Pump();
        Ok(inv is not null && inv.ResizeMode == ResizeMode.CanResize && inv.Tabs.Items.Count == 2,
            "Envanter penceresi açıldı (yeniden boyutlandırılabilir, Bilgisayarlar / Reader'lar sekmeleri).");
        if (inv is null) return report.ToString();
        var pcHeaders = inv.ComputerGrid.Columns.Select(c => c.Header?.ToString() ?? "").ToList();
        var rdHeaders = inv.ReaderGrid.Columns.Select(c => c.Header?.ToString() ?? "").ToList();
        Ok(pcHeaders.SequenceEqual(["SIRA", "BİLGİSAYAR ADI", "IP / BAĞLANTI ADRESİ", "BAĞLI READER", "AÇIKLAMA", "KAYIT", "BAĞLANTI DURUMU", "EŞLEŞEN CİHAZ", "YEREL IP", "AGENT SÜRÜMÜ", "SON BAĞLANTI"])
           && rdHeaders.SequenceEqual(["SIRA", "READER ADI", "BAĞLI OLDUĞU BİLGİSAYAR", "IP ADRESİ", "PORT", "AÇIKLAMA", "KAYIT", "BAĞLANTI DURUMU"])
           && !pcHeaders.Concat(rdHeaders).Any(h => h.Contains("KİMLİK", StringComparison.Ordinal) || h.Contains("UID", StringComparison.Ordinal)),
            "Sütunlar: " + string.Join(" | ", pcHeaders) + " // " + string.Join(" | ", rdHeaders) + " (cihaz kimliği ana tabloda yok).");
        Ok(inv.ComputerGrid.Style == (Style)Application.Current.FindResource("ExcelGrid"), "Tablolar Excel tarzı ince çizgili ortak stil (GridLook).");

        // ---- 4) Envanteri Yenile → gerçek istek
        var r1 = await ClickRefresh(inv);
        var pc01 = inv.ComputerRows.FirstOrDefault(c => c.Name == "PC01" + tag);
        Ok(r1?.Status == CentralSyncStatus.Ok && pc01 is { ReaderCount: 1, Enabled: true } && inv.LightLabel.StartsWith("Bağlı", StringComparison.Ordinal)
           && inv.LightBrush == Theme.Brush("GreenBrush") && backend.SnapshotRequests != 0,
            $"Envanteri Yenile sunucuya istek gönderdi ({(backend.SnapshotRequests < 0 ? "Docker" : backend.SnapshotRequests + " istek")}); PC01{tag} 1 reader; ışık yeşil: \"{inv.LightLabel}\".");
        // Revizyon 70: bilgisayar durumu heartbeat'ten (eşleştirilmemiş → "Henüz eşleştirilmemiş"; durum alınamazsa "Bilinmiyor"); reader hep "Bilinmiyor".
        await inv.RefreshDeviceStatusAsync();
        Pump();
        // Yalnızca BU çalıştırmanın kayıtları (adında etiket): kalıcı Docker test veritabanında önceki testlerin eşleştirdiği bilgisayarlar
        // doğru olarak "Çevrimdışı" görünür (ör. Revizyon 73 Agent testi) — onlar bu denetimin konusu değil.
        var ownPcs = inv.ComputerRows.Where(c => c.Name.Contains(tag, StringComparison.Ordinal)).ToList();
        Ok(ownPcs.Count > 0 && ownPcs.All(c => c.StateText is "Bilinmiyor" or "Henüz eşleştirilmemiş") && inv.ReaderRows.All(r => r.StateText == "Bağlı değil")
           && !inv.ComputerRows.Any(c => c.StateText.Contains("Online", StringComparison.OrdinalIgnoreCase) || c.EnabledText.Contains("Online", StringComparison.OrdinalIgnoreCase))
           && !inv.LightLabel.Contains("Online", StringComparison.OrdinalIgnoreCase) && !inv.LightLabel.Contains("çevrimiçi", StringComparison.OrdinalIgnoreCase),
            $"Eşleştirilmemiş bilgisayar çevrimiçi gösterilmedi (\"Henüz eşleştirilmemiş\" / \"Bilinmiyor\"; bu çalıştırmanın {ownPcs.Count} bilgisayarı); reader siyah \"Bağlı değil\"; hiçbir satırda Online yok.");
        Ok(inv.RevisionText != "—" && inv.LastSyncText != "—" && inv.AutoText.Contains("15 sn", StringComparison.Ordinal) && inv.ServerText == url
           && inv.CountsText == $"{backend.ComputerCount}/{backend.ReaderCount}",
            $"Üst bölüm: sunucu {inv.ServerText}, bilgisayar/reader {inv.CountsText}, revizyon {inv.RevisionText}, son senk. {inv.LastSyncText}, otomatik \"{inv.AutoText}\".");
        SaveWindowImage(inv, Path.Combine(outDir, "r61-01-envanter.png"));

        // ---- 5) Web Admin'de PC01 → SPOR-COM1; Envanteri Yenile → program yeniden başlatılmadan yeni ad
        await backend.RenameComputerAsync("PC01" + tag, "SPOR-COM1" + tag);
        long version = Vm.CentralInventoryVersion;
        var r2 = await ClickRefresh(inv);
        Ok(r2 is { Status: CentralSyncStatus.Ok, Changed: true } && inv.ComputerRows.Any(c => c.Name == "SPOR-COM1" + tag) && inv.ComputerRows.All(c => c.Name != "PC01" + tag)
           && Vm.CentralInventoryVersion > version && inv.ResultText.StartsWith("Envanter güncellendi", StringComparison.Ordinal),
            $"PC01{tag} → SPOR-COM1{tag} yeniden başlatmadan geldi: \"{inv.ResultText}\".");
        var r3 = await ClickRefresh(inv);
        Ok(r3 is { Status: CentralSyncStatus.Ok, Changed: false } && inv.ResultText.Contains("değişiklik yok", StringComparison.OrdinalIgnoreCase) && inv.ResultText.Contains("304", StringComparison.Ordinal),
            $"İkinci yenileme: \"{inv.ResultText}\".");
        // aynı anda iki istek açılmaz
        int before = backend.SnapshotRequests;
        var t1 = Vm.SyncCentralAsync("tanılama-1");
        var t2 = Vm.SyncCentralAsync("tanılama-2");
        Ok(ReferenceEquals(t1, t2), "Aynı anda iki yenileme isteği tek isteğe birleşti.");
        await t1;
        Ok(before < 0 || backend.SnapshotRequests == before + 1, before < 0 ? "Docker: tek istek görevle doğrulandı." : $"Sunucuya tek istek gitti ({backend.SnapshotRequests - before}).");

        // ---- 6) Otomatik senkronizasyon (tıklamadan) ad değişikliğini getirir
        await backend.RenameComputerAsync("SPOR-COM1" + tag, "SPOR-COM1" + tag + "-OTO");
        bool auto = await WaitFor(() => inv.ComputerRows.Any(c => c.Name == "SPOR-COM1" + tag + "-OTO"), 45000);
        Ok(auto, "Otomatik senkronizasyon (15 sn) ad değişikliğini Envanter penceresine tıklamadan yansıttı.");
        string com1Name = "SPOR-COM1" + tag + "-OTO";

        // ---- 7) Yeni yarış oluşturma ekranı (sihirbaz) yeni adı gösterir; cihaz ataması
        await Vm.NewSetupRaceAsync("R61 Yaris" + tag, new DateTime(2027, 6, 6), "");
        var rt = Rt!;
        string list = Path.Combine(outDir, "r61-startlist.xlsx");
        WriteStartList(list, ["Bib", "Ad", "Soyad", "Cinsiyet", "Kategori", "Mesafe", "Chip"], _ => "10K");
        await LoadStartList(rt, list);
        var k10 = rt.Engine.Races.Single(r => r.Name == "10K");
        var main = rt.MainFinish!;
        rt.SaveCourse(k10.Id, [new CourseEditItem(0, "TP3", PointKind.Checkpoint, 3000), new CourseEditItem(main.Id, main.Name, PointKind.Finish, 10000)]);
        var tp3 = rt.Engine.Points.Single(p => p.Name == "TP3");
        var w = ShowSetupWizard()!;
        await WaitFor(() => w.IsLoaded, 5000);
        Pump();
        w._skipQuestions = true;
        w.Go(SetupStep.Readers);
        Pump();
        string com1Key = DeviceInventory.CentralPrefix + backend.ComputerUid(com1Name);
        var options = w.PointComputerOptions(tp3.Id);
        Ok(options.Contains(com1Name + "  · merkezi") && !options.Any(o => o.StartsWith("PC01" + tag, StringComparison.Ordinal)),
            $"Yeni yarış sihirbazında yeni bilgisayar adı: \"{com1Name}  · merkezi\" ({options.Count} seçenek).");
        w.SelectPointComputer(tp3.Id, com1Key);
        Pump();
        string rdA = DeviceInventory.CentralPrefix + backend.ReaderUid("RD-A" + tag);
        Ok(w.SetPointReaders(tp3.Id, rdA), "TP3: merkezi bilgisayar + RD-A atandı.");
        Pump();
        var assigned = rt.Readers.Select(r => r.Config).OrderBy(c => c.Id).ToList();
        Ok(assigned.Any(c => c.PointId == tp3.Id && c.DeviceId == rdA && c.ComputerName == com1Name), "Yarış kaydında merkezi kimlik ve bilgisayar adı.");

        // ---- 8) Web Admin: reader adı + bilgisayar eşleşmesi, yeni bilgisayar / reader, devre dışı, silme → açık sihirbaz ve pencere yenilenir
        int reloads = w.InventoryReloads;
        await backend.RenameReaderAsync("RD-A" + tag, "RD-A2" + tag);
        await backend.MoveReaderAsync("RD-B" + tag, com1Name);
        await backend.AddComputerAsync("YENI-PC" + tag);
        await backend.AddReaderAsync("YENI-RD" + tag, "YENI-PC" + tag, "192.168.50.31");
        await backend.DisableReaderAsync("YENI-RD" + tag);
        await backend.DeleteComputerAsync("SIL-PC" + tag);
        var r4 = await ClickRefresh(inv);
        await WaitFor(() => w.InventoryReloads > reloads, 5000);
        Pump();
        options = w.PointComputerOptions(tp3.Id);
        var readers = w.PointReaderOptions(tp3.Id);
        Ok(r4 is { Status: CentralSyncStatus.Ok, Changed: true } && w.InventoryReloads > reloads, $"Envanter değişikliği açık sihirbazı kendiliğinden yeniledi ({w.InventoryReloads - reloads} kez); pencere yeniden açılmadı.");
        Ok(readers.Any(x => x.Text.StartsWith("RD-A2" + tag, StringComparison.Ordinal) && x.Checked) && readers.Any(x => x.Text.StartsWith("RD-B" + tag, StringComparison.Ordinal)),
            "Sihirbaz: RD-A yeni adıyla (RD-A2) seçili; RD-B artık bu bilgisayarın listesinde: " + string.Join(" / ", readers.Select(x => x.Text)));
        Ok(options.Contains("YENI-PC" + tag + "  · merkezi") && !options.Any(o => o.StartsWith("SIL-PC" + tag, StringComparison.Ordinal)),
            "Sihirbaz: yeni bilgisayar listede, silinen bilgisayar yok.");
        var rdRow = inv.ReaderRows.FirstOrDefault(x => x.Name == "RD-B" + tag);
        var newRd = inv.ReaderRows.FirstOrDefault(x => x.Name == "YENI-RD" + tag);
        Ok(inv.ReaderRows.Any(x => x.Name == "RD-A2" + tag) && rdRow?.ComputerName == com1Name && newRd is { Enabled: false, EnabledText: "Devre dışı", ComputerName: var nc } && nc == "YENI-PC" + tag
           && inv.ComputerRows.All(c => c.Name != "SIL-PC" + tag) && inv.ComputerRows.Single(c => c.Name == com1Name).ReaderCount == 2,
            $"Envanter penceresi: RD-A2, RD-B → {rdRow?.ComputerName}, YENI-RD devre dışı ({newRd?.ComputerName}), SIL-PC silindi, {com1Name} 2 reader.");
        // ---- 9) Yarışın atanmış cihazları değişmedi (ad / IP / bilgisayar / kimlik yarışın kendi kaydında)
        var after = rt.Readers.Select(r => r.Config).OrderBy(c => c.Id).ToList();
        Ok(after.Count > 0 && assigned.SequenceEqual(after), $"Yarıştaki reader kayıtları merkezi değişiklikten etkilenmedi: {string.Join(", ", after.Select(c => $"{c.Name} [{c.ComputerName}] {c.Host}:{c.Port}"))}.");
        w.SelectPointComputer(main.Id, DeviceInventory.CentralPrefix + backend.ComputerUid("YENI-PC" + tag));
        Pump();
        var newOptions = w.PointReaderOptions(main.Id);
        string yeniRd = DeviceInventory.CentralPrefix + backend.ReaderUid("YENI-RD" + tag);
        Ok(newOptions.Any(x => x.Key == yeniRd && !x.Enabled && x.Text.Contains("devre dışı", StringComparison.Ordinal)) && !w.SetPointReaders(main.Id, yeniRd),
            "Devre dışı YENI-RD listede \"devre dışı\" işaretli ve yeni seçimde işaretlenemez.");
        w.Close();
        Pump();

        // ---- 10) Sunucu durur → önbellekten çalışma (turuncu), önbellek silinmez
        string cachePath = Vm.CentralSync.CacheFile(url);
        string cacheBefore = File.ReadAllText(cachePath);
        int rows = inv.ComputerRows.Count;
        await backend.StopAsync();
        var r5 = await ClickRefresh(inv);
        Ok(r5 is { Status: CentralSyncStatus.Unreachable } && inv.ComputerRows.Count == rows && File.ReadAllText(cachePath) == cacheBefore
           && inv.LightBrush == Theme.Brush("AmberBrush") && inv.FreshnessText.StartsWith("GÜNCEL SUNUCU VERİSİ DEĞİL", StringComparison.Ordinal),
            $"Sunucu kapalı: \"{inv.LightLabel}\"; liste ({rows} bilgisayar) önbellekten; \"{inv.FreshnessText}\"; önbellek dosyası değişmedi.");
        SaveWindowImage(inv, Path.Combine(outDir, "r61-02-sunucu-kapali.png"));
        inv.Close();
        Pump();
        InventoryButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        inv = OpsWindows.OpenWindows.OfType<InventoryWindow>().Single();
        await WaitFor(() => inv.IsLoaded, 5000);
        Pump();
        Ok(inv.ComputerRows.Count == rows && inv.LightBrush == Theme.Brush("AmberBrush"), "Sunucu kapalıyken Envanter penceresi yeniden açıldı; son sağlam kayıtlar gösteriliyor.");

        // ---- 11) Sunucu yeniden açılır → otomatik toparlanma
        await backend.StartAsync();
        bool recovered = await WaitFor(() => Vm.CentralSync.State.Status == CentralSyncStatus.Ok && inv.LightBrush == Theme.Brush("GreenBrush"), 60000);
        Ok(recovered, $"Sunucu yeniden açılınca otomatik senkronizasyonla toparlandı (tıklamadan): \"{inv.LightLabel}\".");

        // ---- 12) Arama, sıralama, sağ tık cihaz kimliği, Web Admin'i Aç
        inv.SearchBox.Text = "SPOR-COM1" + tag;
        Pump();
        int visible = System.Windows.Data.CollectionViewSource.GetDefaultView(inv.ComputerRows).Cast<object>().Count();
        int visibleRd = System.Windows.Data.CollectionViewSource.GetDefaultView(inv.ReaderRows).Cast<object>().Count();
        Ok(visible == 1 && visibleRd == 2, $"Arama \"SPOR-COM1{tag}\": {visible} bilgisayar, {visibleRd} reader (bilgisayar adına göre).");
        inv.SearchBox.Text = "";
        Pump();
        var view = System.Windows.Data.CollectionViewSource.GetDefaultView(inv.ComputerRows);
        view.SortDescriptions.Clear();
        view.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(InventoryComputerRow.Name), System.ComponentModel.ListSortDirection.Descending));
        var sorted = view.Cast<InventoryComputerRow>().Select(c => c.Name).ToList();
        Ok(sorted.SequenceEqual(sorted.OrderByDescending(n => n, StringComparer.CurrentCulture)) && inv.ComputerGrid.CanUserSortColumns, "Tablo sütuna göre sıralanabiliyor.");
        view.SortDescriptions.Clear();
        inv.ComputerGrid.SelectedItem = inv.ComputerRows.First(c => c.Name == com1Name);
        string? idText = InventoryWindow.SelectedIdText(inv.ComputerGrid);
        string? copied = inv.CopyId(inv.ComputerGrid);
        Ok(idText is not null && idText.Contains(backend.ComputerUid(com1Name), StringComparison.OrdinalIgnoreCase) && copied == backend.ComputerUid(com1Name)
           && inv.ComputerGrid.ContextMenu?.Items.Count == 2,
            "Sağ tık menüsü: cihaz kimliğini göster / kopyala (teknik ayrıntı yalnızca menüde).");
        string? opened = null;
        ExternalBrowser.Override = u => { opened = u; return true; };
        try
        {
            inv.WebAdminButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Pump();
        }
        finally
        {
            ExternalBrowser.Override = null;
        }
        Ok(opened == url + "/", $"Web Admin'i Aç varsayılan tarayıcıya kayıtlı adresi verdi: {opened}.");

        // ---- 13) Gizli bilgiler arayüzde / günlükte / ayarlarda yok
        string logs = string.Concat(Directory.GetFiles(Vm.Paths.LogsDir).Select(File.ReadAllText));
        string all = inv.AllTextForDiagnostics() + settingsTexts + File.ReadAllText(Vm.Paths.SettingsPath) + logs + File.ReadAllText(cachePath);
        Ok(!all.Contains(secret, StringComparison.Ordinal) && (backend.AdminPassword.Length == 0 || !all.Contains(backend.AdminPassword, StringComparison.Ordinal)),
            "API anahtarı ve yönetici parolası Envanter / Ayarlar penceresinde, günlükte, ayarlar.json'da ve önbellekte yok.");
        Ok(logs.Contains("Merkezi envanter güncellendi", StringComparison.Ordinal), "Günlükte \"Merkezi envanter güncellendi\" kayıtları var.");
        SaveWindowImage(inv, Path.Combine(outDir, "r61-03-envanter-son.png"));
        inv.Close();
        if (SetupWizard is { } open) open.Close();
        await Vm.CloseEventAsync();
        return report.ToString();
    }

    private async Task<CentralSyncResult?> ClickRefresh(InventoryWindow inv)
    {
        await WaitFor(() => inv.RefreshButton.IsEnabled && !Vm.CentralSync.IsRunning, 20000);
        string before = inv.ResultText;
        inv.RefreshButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await WaitFor(() => inv.RefreshButton.IsEnabled && inv.ResultText != before && !inv.ResultText.EndsWith("…", StringComparison.Ordinal), 25000);
        await Task.Delay(200);
        Pump();
        return Vm.CentralSync.State.Status switch
        {
            CentralSyncStatus.Ok => new CentralSyncResult(CentralSyncStatus.Ok, inv.ResultText, inv.ResultText.StartsWith("Envanter güncellendi", StringComparison.Ordinal)),
            var s => new CentralSyncResult(s, inv.ResultText, false),
        };
    }

    private static IEnumerable<string> Texts(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && tb.Text.Length > 0) yield return tb.Text;
            if (child is TextBox box && box.Text.Length > 0) yield return box.Text;
            foreach (var t in Texts(child)) yield return t;
        }
    }
}

/// <summary>Revizyon 61 tanılaması: merkezi envanter arka ucu (Web Admin'deki değişiklikleri yapan taraf).</summary>
internal abstract class R61Backend : IAsyncDisposable
{
    public abstract string Url { get; }
    public abstract string ApiKey { get; }
    public virtual string AdminPassword => "";
    /// <summary>Revizyon 87: tek seferlik eşleştirmede kullanılan Web Admin yönetici adı.</summary>
    public virtual string AdminUser => "";
    /// <summary>Revizyon 87: bu tanılamanın eşleştirmeyle oluşturduğu yönetim kimliklerini iptal eder.</summary>
    public virtual Task RevokeManagementKeysAsync(string installId) => Task.CompletedTask;
    public abstract string Description { get; }
    public abstract int SnapshotRequests { get; }
    public abstract int ComputerCount { get; }
    public abstract int ReaderCount { get; }
    public abstract string ComputerUid(string name);
    public abstract string ReaderUid(string name);
    public abstract Task RenameComputerAsync(string name, string newName);
    public abstract Task RenameReaderAsync(string name, string newName);
    public abstract Task MoveReaderAsync(string reader, string computer);
    public abstract Task AddComputerAsync(string name);
    public abstract Task AddReaderAsync(string name, string computer, string ip);
    public abstract Task DisableReaderAsync(string name);
    public abstract Task DeleteComputerAsync(string name);
    /// <summary>Revizyon 73: yalnızca yarış gönderme yetkili (races:publish) anahtar; önceki test yarışları bitirilir.</summary>
    public abstract Task<string> CreateSendKeyAsync();
    /// <summary>Revizyon 73: saha bilgisayarı eşleşir, görevini alır ve "alındı" onayı gönderir.</summary>
    public abstract Task FieldAckAsync(string computer);
    /// <summary>Revizyon 73: etkin test yarışlarını bitirir.</summary>
    public abstract Task FinishRacesAsync();
    public abstract Task StopAsync();
    public abstract Task StartAsync();
    public abstract ValueTask DisposeAsync();
}

/// <summary>Tanılama içi HTTP sunucusu: YBT.Server <c>/api/v1/inventory/snapshot</c> biçimi, Bearer anahtar, ETag / 304, revizyon.</summary>
internal sealed class R61FakeBackend : R61Backend
{
    private sealed record Pc(string Uid, string Name, string Address, bool Enabled);
    private sealed record Rd(string Uid, string Name, string Ip, int Port, string? ComputerUid, bool Enabled);
    private readonly Lock _gate = new();
    private readonly List<Pc> _pcs = [];
    private readonly List<Rd> _rds = [];
    private long _revision = 1;
    private int _requests;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly int _port;
    private readonly string _key = "r61-tanilama-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    private readonly string _adminPassword = "r87-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
    private readonly Dictionary<string, string> _management = [];

    private R61FakeBackend(int port) => _port = port;

    public override string AdminUser => "tanilama";
    public override string AdminPassword => _adminPassword;

    private bool IsManagement(string? auth)
    {
        lock (_gate) return auth is { Length: > 7 } && _management.ContainsValue(auth[7..]);
    }

    /// <summary>Revizyon 87: YBT.Server <c>/api/v1/management/*</c> biçimi (kurulum başına tek etkin kimlik; yeniden eşleştirme eskisini iptal eder).</summary>
    private (string Status, string Body) Management(string method, string path, string body, Dictionary<string, string> headers)
    {
        if (method == "GET" && path == "/api/v1/management/me")
            return IsManagement(headers.GetValueOrDefault("Authorization")) ? ("200 OK", "{\"name\":\"YBT Y\\u00f6netim\",\"scopes\":[\"inventory:read\",\"races:write\",\"races:publish\"]}") : ("401 Unauthorized", "");
        if (headers.GetValueOrDefault("X-YBT-Istek") != "1") return ("403 Forbidden", "{\"error\":\"istek\"}");
        var node = JsonNode.Parse(body)!;
        if (node["userName"]?.GetValue<string>() != AdminUser || node["password"]?.GetValue<string>() != _adminPassword)
            return ("401 Unauthorized", "{\"error\":\"Kullan\\u0131c\\u0131 ad\\u0131 veya parola hatal\\u0131.\"}");
        string install = node["installId"]!.GetValue<string>();
        string secret = "ybt_r87-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        int replaced;
        lock (_gate)
        {
            replaced = _management.Remove(install) ? 1 : 0;
            _management[install] = secret;
        }
        return ("200 OK", JsonSerializer.Serialize(new { secret, name = "YBT Yönetim — R87", prefix = secret[..12], scope = "inventory:read races:write races:publish", replaced }));
    }

    public static R61FakeBackend Create(string tag)
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        var b = new R61FakeBackend(port);
        string pc1 = Guid.NewGuid().ToString(), pc2 = Guid.NewGuid().ToString(), pc3 = Guid.NewGuid().ToString();
        b._pcs.AddRange([new Pc(pc1, "PC01" + tag, "10.61.0.1", true), new Pc(pc2, "PC02" + tag, "10.61.0.2", true), new Pc(pc3, "SIL-PC" + tag, "", true)]);
        b._rds.AddRange([new Rd(Guid.NewGuid().ToString(), "RD-A" + tag, "192.168.50.11", 10000, pc1, true), new Rd(Guid.NewGuid().ToString(), "RD-B" + tag, "192.168.50.12", 10000, pc2, true)]);
        b.Listen();
        return b;
    }

    public override string Url => $"http://127.0.0.1:{_port}";
    public override string ApiKey => _key;
    public override string Description => "tanılama içi HTTP sunucusu " + Url;
    public override int SnapshotRequests => Volatile.Read(ref _requests);
    public override int ComputerCount { get { lock (_gate) return _pcs.Count; } }
    public override int ReaderCount { get { lock (_gate) return _rds.Count; } }
    public override string ComputerUid(string name) { lock (_gate) return _pcs.Single(p => p.Name == name).Uid; }
    public override string ReaderUid(string name) { lock (_gate) return _rds.Single(r => r.Name == name).Uid; }

    private Task Change(Action a)
    {
        lock (_gate)
        {
            a();
            _revision++;
        }
        return Task.CompletedTask;
    }

    public override Task RenameComputerAsync(string name, string newName) => Change(() => { int i = _pcs.FindIndex(p => p.Name == name); _pcs[i] = _pcs[i] with { Name = newName }; });
    public override Task RenameReaderAsync(string name, string newName) => Change(() => { int i = _rds.FindIndex(r => r.Name == name); _rds[i] = _rds[i] with { Name = newName }; });
    public override Task MoveReaderAsync(string reader, string computer) => Change(() => { int i = _rds.FindIndex(r => r.Name == reader); _rds[i] = _rds[i] with { ComputerUid = _pcs.Single(p => p.Name == computer).Uid }; });
    public override Task AddComputerAsync(string name) => Change(() => _pcs.Add(new Pc(Guid.NewGuid().ToString(), name, "", true)));
    public override Task AddReaderAsync(string name, string computer, string ip) => Change(() => _rds.Add(new Rd(Guid.NewGuid().ToString(), name, ip, 10000, _pcs.Single(p => p.Name == computer).Uid, true)));
    public override Task DisableReaderAsync(string name) => Change(() => { int i = _rds.FindIndex(r => r.Name == name); _rds[i] = _rds[i] with { Enabled = false }; });
    public override Task DeleteComputerAsync(string name) => Change(() => _pcs.RemoveAll(p => p.Name == name));

    public override Task StopAsync()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        return Task.CompletedTask;
    }

    public override Task StartAsync()
    {
        Listen();
        return Task.CompletedTask;
    }

    public override async ValueTask DisposeAsync() => await StopAsync();

    private void Listen()
    {
        _cts = new CancellationTokenSource();
        var listener = new TcpListener(IPAddress.Loopback, _port);
        listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        listener.Start();
        _listener = listener;
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient client;
                try { client = await listener.AcceptTcpClientAsync(ct); }
                catch (Exception) { return; }   // dinleme durduruldu (tanılamada sunucu kapatma)
                _ = Task.Run(() => Serve(client), CancellationToken.None);
            }
        }, CancellationToken.None);
    }

    private (string Json, string ETag) Snapshot()
    {
        lock (_gate)
        {
            var computers = _pcs.Select(p => new { deviceUid = p.Uid, name = p.Name, address = p.Address, enabled = p.Enabled, description = "r61" }).ToList();
            var readers = _rds.Select(r => new { deviceUid = r.Uid, name = r.Name, ip = r.Ip, tcpPort = r.Port, computerUid = r.ComputerUid, connectionMethod = "field_computer", enabled = r.Enabled, description = "" }).ToList();
            string sha = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { _revision, computers, readers }))).ToLowerInvariant();
            string json = JsonSerializer.Serialize(new { schema = 1, revision = _revision, generatedUtc = DateTime.UtcNow, contentSha256 = sha, computers, readers });
            return (json, "\"" + sha + "\"");
        }
    }

    private readonly string _sendKey = "r73-gonderme-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
    private readonly HashSet<string> _received = [];
    private string _raceBody = "", _raceUid = "";
    private int _raceRevision;

    public override Task<string> CreateSendKeyAsync() => Task.FromResult(_sendKey);

    public override Task FieldAckAsync(string computer)
    {
        lock (_gate) _received.Add(_pcs.Single(p => p.Name == computer).Uid);
        return Task.CompletedTask;
    }

    public override Task FinishRacesAsync() => Task.CompletedTask;

    /// <summary>Revizyon 73: yarış gönderme / durum uçlarının sunucu biçimi (devre dışı reader ön kontrolde reddedilir).</summary>
    private (string Status, string Body) Race(string method, string path, string body)
    {
        string uid = path.Split('/')[4];
        lock (_gate)
        {
            if (method == "GET")
            {
                if (uid != _raceUid) return ("404 Not Found", "{\"error\":\"yok\"}");
                var computers = JsonNode.Parse(_raceBody)!["assignments"]!.AsArray().Select(x => x!["computerUid"]!.GetValue<string>()).Where(x => x.Length > 0).Distinct()
                    .Select(x => new { computerUid = x, name = _pcs.First(p => p.Uid == x).Name, connection = _received.Contains(x) ? "online" : "offline", task = _received.Contains(x) ? "received" : "waiting", lastHeartbeatUtc = DateTime.UtcNow });
                return ("200 OK", JsonSerializer.Serialize(new { state = "active", revision = _raceRevision, published = true, computers }));
            }
            var node = JsonNode.Parse(body)!.AsObject();
            bool check = node["checkOnly"]!.GetValue<bool>();
            node.Remove("checkOnly");
            string config = node.ToJsonString();
            var off = node["assignments"]!.AsArray().SelectMany(x => x!["readers"]!.AsArray().Select(r => (Point: x["pointUid"]!.GetValue<string>(), Uid: r!["uid"]!.GetValue<string>())))
                .Where(x => _rds.Any(r => r.Uid == x.Uid && !r.Enabled)).ToList();
            var problems = off.Select(x => new
            {
                where = node["distances"]![0]!["points"]!.AsArray().First(p => p!["uid"]!.GetValue<string>() == x.Point)!["name"]!.GetValue<string>(),
                text = "\"" + _rds.First(r => r.Uid == x.Uid).Name + "\" reader'ı merkezi envanterde devre dışı.",
            }).ToList();
            bool changed = uid != _raceUid || config != _raceBody;
            if (!check && problems.Count == 0 && changed)
            {
                (_raceUid, _raceBody) = (uid, config);
                _raceRevision++;
                _received.Clear();
            }
            return (problems.Count > 0 && !check ? "409 Conflict" : "200 OK", JsonSerializer.Serialize(new { ok = problems.Count == 0, changed, revision = _raceRevision, existing = (object?)null, problems }));
        }
    }

    private async Task Serve(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 4096, leaveOpen: true);
                string? requestLine = await reader.ReadLineAsync();
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                {
                    int c = line.IndexOf(':', StringComparison.Ordinal);
                    if (c > 0) headers[line[..c].Trim()] = line[(c + 1)..].Trim();
                }
                string status, body = "", extra = "";
                if (requestLine is not null && requestLine.Contains(" /api/v1/management/", StringComparison.Ordinal))
                {
                    var buffer = new char[headers.TryGetValue("Content-Length", out var n) ? int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) : 0];
                    if (buffer.Length > 0) await reader.ReadBlockAsync(buffer);
                    var first = requestLine.Split(' ');
                    (status, body) = Management(first[0], first[1], new string(buffer), headers);
                    extra = "Content-Type: application/json; charset=utf-8\r\n";
                }
                else if (requestLine is not null && requestLine.Contains(" /api/v1/races/", StringComparison.Ordinal)
                    && (headers.GetValueOrDefault("Authorization") == "Bearer " + _sendKey || IsManagement(headers.GetValueOrDefault("Authorization"))))
                {
                    // Gövde ASCII'dir (System.Text.Json Türkçe harfleri kaçışlı yazar).
                    var buffer = new char[headers.TryGetValue("Content-Length", out var n) ? int.Parse(n, System.Globalization.CultureInfo.InvariantCulture) : 0];
                    if (buffer.Length > 0) await reader.ReadBlockAsync(buffer);
                    var first = requestLine.Split(' ');
                    (status, body) = Race(first[0], first[1], new string(buffer));
                    extra = "Content-Type: application/json; charset=utf-8\r\n";
                }
                else if (requestLine is null || !requestLine.StartsWith("GET /api/v1/inventory/snapshot", StringComparison.Ordinal)) status = "404 Not Found";
                else if (!headers.TryGetValue("Authorization", out var auth) || (auth != "Bearer " + _key && !IsManagement(auth))) status = "401 Unauthorized";
                else
                {
                    Interlocked.Increment(ref _requests);
                    var (json, etag) = Snapshot();
                    if (headers.TryGetValue("If-None-Match", out var inm) && inm == etag) { status = "304 Not Modified"; extra = $"ETag: {etag}\r\n"; }
                    else { status = "200 OK"; body = json; extra = $"ETag: {etag}\r\nContent-Type: application/json; charset=utf-8\r\n"; }
                }
                byte[] payload = Encoding.UTF8.GetBytes(body);
                byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\n{extra}Content-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(head);
                await stream.WriteAsync(payload);
                await stream.FlushAsync();
            }
            catch (IOException ex)
            {
                System.Diagnostics.Trace.WriteLine("R61 tanılama sunucusu: bağlantı kesildi — " + ex.Message);
            }
        }
    }
}

/// <summary>
/// Docker test sunucusu (ybt-test) arka ucu: değişiklikler Web Admin API'siyle (test yöneticisi), anahtar tanılama için oluşturulur ve sonda iptal
/// edilir; sunucu kapatma = Nginx konteynerini durdurma (yalnızca adı "ybt-test-" ile başlayan). Parola yalnızca dosyadan okunur, yazdırılmaz.
/// </summary>
internal sealed class R61DockerBackend : R61Backend
{
    private readonly HttpClient _http;
    private readonly string _url, _nginx, _password;
    private string _user = "";
    private string _key = "";
    private long _keyId;

    private R61DockerBackend(string url, string nginx, string password)
    {
        _url = url.TrimEnd('/');
        _nginx = nginx;
        _password = password;
        _http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true }) { BaseAddress = new Uri(_url + "/"), Timeout = TimeSpan.FromSeconds(20) };
    }

    public static async Task<R61DockerBackend> CreateAsync(string url, string tag)
    {
        string user = Environment.GetEnvironmentVariable("YBT_R61_ADMIN_USER") ?? "";
        string pass = File.ReadAllText(Environment.GetEnvironmentVariable("YBT_R61_ADMIN_PASS_FILE") ?? throw new InvalidOperationException("YBT_R61_ADMIN_PASS_FILE yok")).Trim();
        string nginx = Environment.GetEnvironmentVariable("YBT_R61_NGINX") ?? "";
        if (nginx.Length > 0 && !nginx.StartsWith("ybt-test-", StringComparison.Ordinal)) throw new InvalidOperationException("Yalnızca ybt-test konteynerine dokunulur: " + nginx);
        var b = new R61DockerBackend(url, nginx, pass) { _user = user };
        await b.Send(HttpMethod.Post, "api/v1/auth/login", new { userName = user, password = pass });
        var key = await b.Send(HttpMethod.Post, "api/v1/api-keys", new { name = "ybt-exe-r61" + tag });
        b._key = key!["secret"]!.GetValue<string>();
        b._keyId = key["key"]!["id"]!.GetValue<long>();
        var pc1 = await b.Send(HttpMethod.Post, "api/v1/computers", new { name = "PC01" + tag, address = "10.61.0.1", description = "R61 docker testi" });
        var pc2 = await b.Send(HttpMethod.Post, "api/v1/computers", new { name = "PC02" + tag, address = "10.61.0.2", description = "R61 docker testi" });
        await b.Send(HttpMethod.Post, "api/v1/computers", new { name = "SIL-PC" + tag, address = "", description = "R61 docker testi (silinecek)" });
        await b.Send(HttpMethod.Post, "api/v1/readers", new { name = "RD-A" + tag, ip = "192.168.50.11", tcpPort = 10000, computerId = pc1!["id"]!.GetValue<long>(), connectionMethod = "field_computer" });
        await b.Send(HttpMethod.Post, "api/v1/readers", new { name = "RD-B" + tag, ip = "192.168.50.12", tcpPort = 10000, computerId = pc2!["id"]!.GetValue<long>(), connectionMethod = "field_computer" });
        return b;
    }

    public override string Url => _url;
    public override string ApiKey => _key;
    public override string AdminPassword => _password;
    public override string AdminUser => _user;

    public override async Task RevokeManagementKeysAsync(string installId)
    {
        string tag = "[kurulum " + installId.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant()[..12] + "]";
        foreach (var k in (await Send(HttpMethod.Get, "api/v1/api-keys", null))!.AsArray().Where(k => k!["name"]!.GetValue<string>().EndsWith(tag, StringComparison.Ordinal) && k["revokedUtc"] is null))
            await Send(HttpMethod.Post, $"api/v1/api-keys/{k!["id"]}/revoke", new { });
    }
    public override string Description => "Docker test sunucusu " + _url + (_nginx.Length > 0 ? " (Nginx: " + _nginx + ")" : "");
    /// <summary>Docker sunucusunda YBT.exe isteklerini sayamayız (-1 = bilinmiyor; denetim sonuç / durumla yapılır).</summary>
    public override int SnapshotRequests => -1;

    public override int ComputerCount => Count("computers");
    public override int ReaderCount => Count("readers");

    private int Count(string what) => Send(HttpMethod.Get, "api/v1/" + what, null).GetAwaiter().GetResult()!.AsArray().Count;

    private async Task<JsonNode?> Send(HttpMethod method, string path, object? body)
    {
        using var req = new HttpRequestMessage(method, path);
        req.Headers.Add("X-YBT-Istek", "1");
        if (body is not null) req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var res = await _http.SendAsync(req).ConfigureAwait(false);
        string text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Web Admin API {method} {path}: HTTP {(int)res.StatusCode} {text}");
        return text.Length > 0 ? JsonNode.Parse(text) : null;
    }

    public override async Task<string> CreateSendKeyAsync()
    {
        await FinishRacesAsync();
        return (await Send(HttpMethod.Post, "api/v1/api-keys", new { name = "ybt-exe-r73-" + Guid.NewGuid().ToString("N")[..6], publishOnly = true }))!["secret"]!.GetValue<string>();
    }

    public override async Task FinishRacesAsync()
    {
        foreach (var r in (await Send(HttpMethod.Get, "api/v1/races", null))!.AsArray().Where(r => r!["state"]!.GetValue<string>() is "active" or "running"))
            await Send(HttpMethod.Post, $"api/v1/races/{r!["id"]}/state", new { state = r["state"]!.GetValue<string>() == "active" ? "stored" : "finished", rowVersion = r["rowVersion"]!.GetValue<int>() });
    }

    public override async Task FieldAckAsync(string computer)
    {
        var code = await Send(HttpMethod.Post, $"api/v1/computers/{Find("computers", computer)["id"]}/pairing-code", new { });
        using var field = new HttpClient { BaseAddress = new Uri(_url + "/"), Timeout = TimeSpan.FromSeconds(20) };
        string agent = Guid.NewGuid().ToString();
        async Task<JsonNode> Call(string path, string? key, object value)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
            req.Headers.Add("X-YBT-Istek", "1");
            if (key is not null) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            using var res = await field.SendAsync(req).ConfigureAwait(false);
            string text = await res.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!res.IsSuccessStatusCode) throw new InvalidOperationException($"Cihaz API {path}: HTTP {(int)res.StatusCode}");
            return JsonNode.Parse(text)!;
        }
        object Hello(object? ack) => new { agentId = agent, machineName = "R73-TANILAMA", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "", taskAck = ack };
        var pair = await Call("api/v1/device/pair", null, new { code = code!["code"]!.GetValue<string>(), agentId = agent, machineName = "R73-TANILAMA", agentVersion = "0", localIps = Array.Empty<string>(), osVersion = "" });
        string deviceKey = pair["deviceKey"]!.GetValue<string>();
        var task = (await Call("api/v1/device/heartbeat", deviceKey, Hello(null)))["task"]!;
        await Call("api/v1/device/heartbeat", deviceKey, Hello(new { raceUid = task["raceUid"]!.GetValue<string>(), revision = task["revision"]!.GetValue<int>() }));
    }

    private JsonNode Find(string what, string name)
    {
        var list = Send(HttpMethod.Get, "api/v1/" + what, null).GetAwaiter().GetResult()!.AsArray();
        return list.First(x => x!["name"]!.GetValue<string>() == name)!;
    }

    public override string ComputerUid(string name) => Find("computers", name)["deviceUid"]!.GetValue<string>().ToLowerInvariant();
    public override string ReaderUid(string name) => Find("readers", name)["deviceUid"]!.GetValue<string>().ToLowerInvariant();

    public override async Task RenameComputerAsync(string name, string newName)
    {
        var pc = Find("computers", name);
        await Send(HttpMethod.Put, $"api/v1/computers/{pc["id"]}", new { name = newName, address = pc["address"]?.GetValue<string>() ?? "", description = pc["description"]?.GetValue<string>() ?? "", rowVersion = pc["rowVersion"]!.GetValue<int>() });
    }

    private async Task PutReader(JsonNode rd, string name, long? computerId)
    {
        await Send(HttpMethod.Put, $"api/v1/readers/{rd["id"]}", new
        {
            name, ip = rd["ip"]?.GetValue<string>() ?? "", tcpPort = rd["tcpPort"]?.GetValue<int>(), computerId, connectionMethod = rd["connectionMethod"]?.GetValue<string>() ?? "field_computer",
            description = rd["description"]?.GetValue<string>() ?? "", rowVersion = rd["rowVersion"]!.GetValue<int>(),
        });
    }

    public override async Task RenameReaderAsync(string name, string newName)
    {
        var rd = Find("readers", name);
        await PutReader(rd, newName, rd["computerId"]?.GetValue<long?>());
    }

    public override async Task MoveReaderAsync(string reader, string computer)
    {
        var rd = Find("readers", reader);
        await PutReader(rd, reader, Find("computers", computer)["id"]!.GetValue<long>());
    }

    public override Task AddComputerAsync(string name) => Send(HttpMethod.Post, "api/v1/computers", new { name, address = "", description = "R61 docker testi" });

    public override Task AddReaderAsync(string name, string computer, string ip) =>
        Send(HttpMethod.Post, "api/v1/readers", new { name, ip, tcpPort = 10000, computerId = Find("computers", computer)["id"]!.GetValue<long>(), connectionMethod = "field_computer" });

    public override async Task DisableReaderAsync(string name)
    {
        var rd = Find("readers", name);
        await Send(HttpMethod.Post, $"api/v1/readers/{rd["id"]}/enabled", new { enabled = false, rowVersion = rd["rowVersion"]!.GetValue<int>() });
    }

    public override async Task DeleteComputerAsync(string name)
    {
        var pc = Find("computers", name);
        await Send(HttpMethod.Delete, $"api/v1/computers/{pc["id"]}?rowVersion={pc["rowVersion"]}", null);
    }

    private static async Task Docker(string args)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("docker", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        await p.WaitForExitAsync();
        if (p.ExitCode != 0) throw new InvalidOperationException("docker " + args + " başarısız: " + await p.StandardError.ReadToEndAsync());
    }

    public override Task StopAsync() => _nginx.Length > 0 ? Docker("stop " + _nginx) : throw new InvalidOperationException("YBT_R61_NGINX verilmedi");

    public override async Task StartAsync()
    {
        await Docker("start " + _nginx);
        for (int i = 0; i < 60; i++)
        {
            try
            {
                using var r = await _http.GetAsync("health/ready");
                if (r.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException ex)
            {
                System.Diagnostics.Trace.WriteLine("R61: sunucu henüz hazır değil — " + ex.Message);
            }
            await Task.Delay(1000);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            if (_keyId > 0) await Send(HttpMethod.Post, $"api/v1/api-keys/{_keyId}/revoke", new { });
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            System.Diagnostics.Trace.WriteLine("R61: tanılama anahtarı iptal edilemedi — " + ex.Message);
        }
        _http.Dispose();
    }
}
