using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Timing.App;
using Timing.Racing;
using Timing.Reader;
using Timing.Protocol;
using Timing.Storage;

namespace Timing.Desktop;

/// <summary>
/// Komut satırı seçenekleri (tanılama amaçlı; normal kullanımda gerekmez):
///   --data-root &lt;klasör&gt;     Veri klasörünü değiştirir.
///   --lang &lt;tr|en&gt;           Arayüz dili.
///   --demo &lt;sporcu sayısı&gt;    Geçici bir SİMÜLASYON yarışı oluşturur, sahte reader'ları bağlar ve tüm mesafelere start verir.
///   --speed &lt;kat&gt;             Simülasyon saat hızı (varsayılan 60).
///   --seconds &lt;sn&gt;            Demo süresi (varsayılan 8).
///   --screenshot &lt;dosya.png&gt;  Süre sonunda pencere görüntüsünü kaydedip kapanır.
///   --perf &lt;dosya.txt&gt;        Tablo yükleme, sıralama ve süzme sürelerini dosyaya yazar.
///   --hide-panel               Sağ panel kapalı başlar.
///   --theme &lt;dark|light&gt;     Temayı bu çalıştırma için değiştirir.
///   --dialogs &lt;klasör&gt;       (--demo ile) İletişim pencerelerini açıp görüntülerini kaydeder.
///   --settings &lt;klasör&gt;      (--demo ile) Ayarlar penceresinin tüm kategorilerini görüntüler ve Uygula yolunu sınar.
///   --tabs &lt;klasör&gt;          (--demo ile) Ana penceredeki beş sekmenin görüntüsünü kaydeder.
///   --scenarios &lt;dosya.txt&gt;  (--demo ile) Simülasyon senaryolarını (kesinti, bilinmeyen chip, süre doğrulama) çalıştırır.
///   --ops &lt;klasör&gt;           (--demo ile) Bağımsız operasyon pencerelerini açar, görüntüler ve içeriklerini doğrular.
///   --r04 &lt;klasör&gt;           (--demo ile) Revizyon 04: Veri → İçe/Dışa Aktar akışlarını gerçek menü ve Windows dosya
///                              pencereleriyle sürer; arayüz beklemelerini ölçer, sonuc.txt ve olaylar.txt yazar.
///   --r05 &lt;klasör&gt;           (--demo ile) Revizyon 05: 25.000 numaralı Tag List → Kayıtsız satırlar, Excel başlangıç listesi
///                              eşleştirmesi, Kayıtsız chip geçişi, Chip ID sütununun gizlenmesi; sonuc.txt ve olaylar.txt yazar.
///   --r13-create &lt;klasör&gt;   (--demo OLMADAN, ayrı --data-root ile) Revizyon 13: gerçek yarış + 200 Tag List + 200 StartList,
///                            mesafe, parkur, reader, Gun, manuel zaman, ayar; beklenen.txt yazar, normal kapanır
///                            (--r13-keep-open: açık bekler, dış betik zorla kapatır).
///   --r13-verify &lt;klasör&gt;   (ayrı --data-root ile) Yeni süreçte son yarışın otomatik yüklendiğini ve beklenen.txt ile aynı olduğunu doğrular.
///   --r12 &lt;klasör&gt;           (--demo ile) Revizyon 12: sade Mesafeler paneli, gösterge, süre, TP sayaçları, Düzenle penceresi
    ///   --r10 &lt;klasör&gt;           (--demo ile) Revizyon 10: açılır parkur kartı, parkur düzenleme ve kayıt denetimi
    ///   --r06 &lt;klasör&gt;           (--demo ile) Revizyon 06: Excel'den mesafe oluşturma, sol panel sayıları/süzme, elle mesafe
///                              düzenleme, toplu atama ve mesafe silme; sonuc.txt ve olaylar.txt yazar.
/// </summary>
public partial class App : Application
{
    private AppLog? _log;

    /// <summary>Bağımlılık kapsayıcısı (kompozisyon kökü).</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("tr-TR");

        string? dataRoot = GetArg(e.Args, "--data-root");
        string? demo = GetArg(e.Args, "--demo");
        string? r13Create = GetArg(e.Args, "--r13-create");
        string? r13Verify = GetArg(e.Args, "--r13-verify");
        bool r13 = r13Create is not null || r13Verify is not null;
        bool automated = demo is not null || r13;
        // Revizyon 13 tanılaması gerçek (simülasyon olmayan) yarış oluşturur: yalnızca ayrı bir --data-root klasöründe çalışır.
        if (r13 && (dataRoot is null || Path.GetFullPath(dataRoot).TrimEnd('\\').Equals(Path.GetFullPath(DataPaths.DefaultRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(3);
            return;
        }

        string root = dataRoot ?? DataPaths.DefaultRoot;
        _log = new AppLog(Path.Combine(root, "kayitlar"));
        // Ana veri klasörü ve tema, pencere oluşturulmadan önce ayarlardan okunur.
        var startup = AppSettings.Load(Path.Combine(root, "ayarlar.json"));
        string? baseFolder = startup.BaseFolder;
        if (!string.IsNullOrWhiteSpace(baseFolder) && DataPaths.CheckWritableFolder(baseFolder) is { } problem)
        {
            _log.Error($"Ana veri klasörü kullanılamıyor ({baseFolder}); varsayılan klasöre dönüldü.", problem);
            baseFolder = null;
        }
        var paths = new DataPaths(root, baseFolder);
        Theme.Apply(this, GetArg(e.Args, "--theme") ?? startup.Theme);

        DispatcherUnhandledException += (_, args) =>
        {
            _log.Error("Beklenmeyen arayüz hatası", args.Exception);
            args.Handled = true;
            if (automated) Shutdown(2);
            else
            {
                MessageBox.Show("Beklenmeyen bir hata oluştu. Ayrıntılar hata kayıtlarına yazıldı.\n\n" + args.Exception.Message,
                    "Timing Control Center", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            _log.Error("Beklenmeyen hata (arka plan)", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _log.Error("Gözlenmeyen görev hatası", args.Exception);
            args.SetObserved();
        };

        // Kompozisyon kökü: altyapı nesneleri tek yerde kurulur, pencere ve görünüm modeli kapsayıcıdan alınır.
        var services = new ServiceCollection();
        services.AddSingleton(paths);
        services.AddSingleton(_log);
        services.AddSingleton(Dispatcher);
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        Services = services.BuildServiceProvider();

        var vm = Services.GetRequiredService<MainViewModel>();
        if (GetArg(e.Args, "--lang") is { } lang) Loc.Instance.SetLanguage(lang);
        if (e.Args.Contains("--hide-panel")) vm.RightPanelVisible = false;
        if (double.TryParse(GetArg(e.Args, "--speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out double speed)) vm.SimSpeed = speed;

        var window = Services.GetRequiredService<MainWindow>();
        window.DataContext = vm;
        MainWindow = window;
        window.Show();

        if (demo is not null)
        {
            _ = RunDemoAsync(window, vm, int.Parse(demo, CultureInfo.InvariantCulture),
                int.TryParse(GetArg(e.Args, "--seconds"), out int s) ? s : 8,
                GetArg(e.Args, "--screenshot"), GetArg(e.Args, "--perf"));
        }
        else
        {
            _ = StartupAsync(window, vm, r13Create, r13Verify, e.Args.Contains("--r13-keep-open"));
        }
    }

    /// <summary>
    /// Revizyon 13: normal açılışta son açık yarış diskteki yarış dosyasından otomatik yüklenir. Açılamazsa kullanıcıya
    /// bildirilir; yeni / boş veritabanı oluşturulmaz, dosya değiştirilmez.
    /// </summary>
    private async Task StartupAsync(MainWindow window, MainViewModel vm, string? r13Create, string? r13Verify, bool keepOpen)
    {
        bool opened = false;
        try
        {
            opened = await vm.OpenLastEventAsync();
        }
        catch (Exception ex)
        {
            if (r13Create is null && r13Verify is null)
            {
                FormDialog.Error(window, "Son açık yarış açılamadı:\n" + (vm.Settings.LastEventPath ?? "") + "\n\n" + ex.Message +
                                         "\n\nDosya silinmedi ve değiştirilmedi. Ayrıntılar hata kayıtlarına yazıldı. Yarışı \"Yarış Aç\" ile yeniden deneyebilirsiniz.");
            }
        }
        if (r13Create is null && r13Verify is null) return;

        string dir = (r13Create ?? r13Verify)!;
        try
        {
            string report = r13Create is not null
                ? await window.RunRevision13CreateAsync(dir, opened)
                : await window.RunRevision13VerifyAsync(dir, opened);
            File.WriteAllText(Path.Combine(dir, r13Create is not null ? "olusturma.txt" : "dogrulama.txt"), report, Encoding.UTF8);
            if (r13Create is not null && keepOpen)
            {
                // Zorla kapatma senaryosu: dış betik bu dosyayı görünce süreci sonlandırır (normal kapanış yolu çalışmaz).
                File.WriteAllText(Path.Combine(dir, "hazir.txt"), "hazir", Encoding.UTF8);
                return;
            }
            window.Close(); // normal kapanış yolu (kullanıcının pencereyi kapatması gibi)
        }
        catch (Exception ex)
        {
            _log?.Error("Revizyon 13 tanılaması", ex);
            File.WriteAllText(Path.Combine(dir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(2);
        }
    }

    private async Task RunDemoAsync(MainWindow window, MainViewModel vm, int athletes, int seconds, string? png, string? perfPath)
    {
        try
        {
            if (GetArg(Environment.GetCommandLineArgs(), "--r04") is not null) await window.RunRevision04NoRaceCheckAsync();
            var perf = new StringBuilder();
            var sw = Stopwatch.StartNew();
            await vm.NewEventAsync($"Demo {athletes:N0}", DataClass.Sim, athletes);
            perf.AppendLine($"Yarış oluşturma + tablo yükleme ({athletes:N0} sporcu): {sw.ElapsedMilliseconds} ms");

            var rt = vm.Runtime!;
            rt.ConnectAll();
            await Task.Delay(600);
            foreach (var race in rt.Engine.Races.Where(r => r.DistanceM > 0)) rt.SetGun(race.Id, rt.Now, "demo");
            await Task.Delay(TimeSpan.FromSeconds(seconds));

            if (perfPath is not null)
            {
                perf.AppendLine($"Gun time'a göre sıralama: {window.MeasureSort("Gun")} ms");
                perf.AppendLine($"Ada göre sıralama: {window.MeasureSort("Name")} ms");
                perf.AppendLine($"Göğüs numarasına göre sıralama: {window.MeasureSort("Bib")} ms");
                vm.SearchText = "yıl";
                perf.AppendLine($"Metin araması ile süzme (\"yıl\"): {window.MeasureFilter()} ms");
                vm.SearchText = "";
                perf.AppendLine($"Süzgeci kaldırma: {window.MeasureFilter()} ms");
                window.MeasureSort("Overall");
                perf.AppendLine($"Ham kayıt: {rt.Db.RawCount:N0}, işlenen: {rt.Engine.ProcessedReads:N0}, finish: {rt.Engine.FinishedCount:N0}, bekleyen: {rt.PendingLines:N0}");
                perf.AppendLine($"Süreç belleği: {Process.GetCurrentProcess().WorkingSet64 / 1048576} MB");
                await Task.Delay(700);
                File.WriteAllText(perfPath, perf.ToString(), Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--dialogs") is { } dialogDir)
            {
                int shots = window.RunDialogSmokeTest(dialogDir);
                File.WriteAllText(Path.Combine(dialogDir, "sonuc.txt"), $"{shots} pencere acildi ve kapatildi.", Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--settings") is { } settingsDir)
            {
                string report = await window.RunSettingsSmokeTestAsync(settingsDir);
                File.WriteAllText(Path.Combine(settingsDir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--scenarios") is { } scenarioFile)
            {
                File.WriteAllText(scenarioFile, await RunScenariosAsync(rt), Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--ops") is { } opsDir)
            {
                string report = await OpsWindows.RunDiagnosticsAsync(window, rt, opsDir);
                File.WriteAllText(Path.Combine(opsDir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r03") is { } r03Dir)
            {
                string report = await window.RunRevision03DiagnosticsAsync(r03Dir);
                File.WriteAllText(Path.Combine(r03Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r04") is { } r04Dir)
            {
                string report = await window.RunRevision04DiagnosticsAsync(r04Dir);
                File.WriteAllText(Path.Combine(r04Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r05") is { } r05Dir)
            {
                string report = await window.RunRevision05DiagnosticsAsync(r05Dir);
                File.WriteAllText(Path.Combine(r05Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r06") is { } r06Dir)
            {
                string report = await window.RunRevision06DiagnosticsAsync(r06Dir);
                File.WriteAllText(Path.Combine(r06Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r12") is { } r12Dir)
            {
                string report = await window.RunRevision12DiagnosticsAsync(r12Dir);
                File.WriteAllText(Path.Combine(r12Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r10") is { } r10Dir)
            {
                string report = await window.RunRevision10DiagnosticsAsync(r10Dir);
                File.WriteAllText(Path.Combine(r10Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--tabs") is { } tabsDir)
            {
                window.CaptureTabs(tabsDir);
            }

            if (png is not null)
            {
                await Task.Delay(500);
                var content = (FrameworkElement)window.Content;
                var bitmap = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(content);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(png);
                encoder.Save(file);
            }
            window.Close();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            _log?.Error("Demo çalıştırılamadı", ex);
            Shutdown(3);
        }
    }

    /// <summary>
    /// Tanılama: simülasyon senaryolarını çalışan yarış üzerinde sınar ve sonucu metin olarak döner.
    ///  1) Bağlantı kesintisi → otomatik yeniden bağlanma, uyarı kaydı
    ///  2) Bilinmeyen chip → sayaç artışı, uyarı kaydı
    ///  3) Gun / Mat Time: her finisher için Gun = finish − resmi start; Mat = finish − start matı (start matı yoksa boş), Mat ≤ Gun
    /// </summary>
    private async Task<string> RunScenariosAsync(EventRuntime rt)
    {
        var report = new StringBuilder();
        void Line(string name, bool ok, string detail = "") => report.AppendLine($"{(ok ? "GEÇTİ " : "KALDI ")} {name}{(detail.Length > 0 ? " — " + detail : "")}");
        var warnings = new List<string>();
        _log!.EntryAdded += e =>
        {
            if (e.Level != LogLevel.Bilgi || e.Message.Contains("yeniden bağlandı", StringComparison.Ordinal))
            {
                lock (warnings) warnings.Add(e.Message);
            }
        };

        // Başka bir tanılama adımı bağlantıları kesmiş olabilir.
        rt.ConnectAll();
        var wait = Stopwatch.StartNew();
        while (rt.ConnectedCount < rt.Readers.Count && wait.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(50);
        await Task.Delay(1000);

        Line("20 sanal reader tanımlı", rt.Readers.Count == 20, $"{rt.Readers.Count} reader");
        Line("Tüm reader'lar bağlı", rt.ConnectedCount == rt.Readers.Count, $"{rt.ConnectedCount}/{rt.Readers.Count}");

        // 1) Kesinti
        var reader = rt.Readers.First(r => r.Config.Name.StartsWith("Finish-1", StringComparison.Ordinal));
        long before = reader.Lines;
        int errorsBefore = reader.ErrorCount;
        rt.SimulateDisconnect(reader.Config.Id);
        var sw = Stopwatch.StartNew();
        bool sawReconnect = false;
        while (sw.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(50);
            if (reader.ErrorCount > errorsBefore && reader.State == ConnectionState.Connected)
            {
                sawReconnect = true;
                break;
            }
        }
        Line("Bağlantı kesintisi algılanır ve otomatik yeniden bağlanılır", sawReconnect, $"{sw.ElapsedMilliseconds} ms, hata sayısı {reader.ErrorCount}");
        await Task.Delay(1500);
        Line("Yeniden bağlandıktan sonra okuma sürer", reader.Lines > before, $"{before:N0} → {reader.Lines:N0} satır");
        lock (warnings)
        {
            Line("Kesinti ve yeniden bağlanma uyarı olarak kaydedilir",
                warnings.Any(w => w.Contains("bağlantı sorunu", StringComparison.Ordinal)) && warnings.Any(w => w.Contains("yeniden bağlandı", StringComparison.Ordinal)));
        }

        // 2) Bilinmeyen chip
        int unknownBefore = rt.Engine.UnknownTagCount;
        rt.InjectUnknownChips(reader.Config.Id, 5);
        sw.Restart();
        while (rt.Engine.UnknownTagCount < unknownBefore + 5 && sw.Elapsed < TimeSpan.FromSeconds(10)) await Task.Delay(50);
        Line("5 bilinmeyen chip sayılır", rt.Engine.UnknownTagCount == unknownBefore + 5, $"{unknownBefore} → {rt.Engine.UnknownTagCount}");
        await Task.Delay(400);
        lock (warnings) Line("Bilinmeyen chip uyarısı kaydedilir", warnings.Count(w => w.StartsWith("Bilinmeyen chip", StringComparison.Ordinal)) >= 5);
        Line("Bilinmeyen chip ham kaydı saklanır", rt.Engine.GetUnknownTags().All(u => rt.Db.ReadsForTag(u.TagId, 10).Count > 0));

        // 3) Gun / Mat Time doğrulaması (bağımsız hesap: geçişlerden)
        await rt.FlushAsync(TimeSpan.FromSeconds(10));
        var races = rt.Engine.Races.ToDictionary(r => r.Id);
        var points = rt.Engine.Points.ToDictionary(p => p.Id);
        int checkedCount = 0, bad = 0, matBlank = 0;
        string? firstBad = null;
        foreach (var a in rt.Engine.Athletes)
        {
            var r = rt.Engine.GetResult(a.Id)!;
            if (r.Status != AthleteStatus.Finished || races[a.RaceId].GunTime is not DateTime gun) continue;
            checkedCount++;
            var crossings = rt.Engine.GetCrossings(a.Id);
            var start = crossings.Where(c => points[c.PointId].Kind == PointKind.Start && c.Last >= gun.AddSeconds(-2)).Select(c => (DateTime?)(c.Last < gun ? gun : c.Last)).Min();
            var finish = r.FinishTime!.Value;
            if (start is null) matBlank++;
            bool ok = r.GunTime == finish - gun
                      && r.MatTime == (start is DateTime s ? finish - s : null)
                      && (r.MatTime is null || r.MatTime <= r.GunTime)
                      && crossings.Any(c => points[c.PointId].Kind == PointKind.Finish && c.First == finish);
            if (!ok)
            {
                bad++;
                firstBad ??= $"#{a.Bib} gun {r.GunTime} mat {r.MatTime}";
            }
        }
        Line("Gun Time = finish − resmi start; Mat Time = finish − start matı (yoksa boş); Mat ≤ Gun", checkedCount > 0 && bad == 0, $"{checkedCount:N0} finisher denetlendi, {matBlank:N0} start matı yok (Mat boş), {bad} hata{(firstBad is null ? "" : ", ilk: " + firstBad)}");
        Line("Sıralama: her mesafede 1'den başlayıp boşluksuz", rt.Engine.Races.All(race =>
        {
            var ranks = rt.Engine.Athletes.Where(a => a.RaceId == race.Id).Select(a => rt.Engine.GetResult(a.Id)!.OverallRank).OfType<int>().Order().ToList();
            return ranks.SequenceEqual(Enumerable.Range(1, ranks.Count));
        }));
        // Akış sürerken kuyrukta satır olması normaldir; bağlantılar kesilip kuyruk boşalınca denetlenir.
        await rt.DisconnectAllAsync();
        await rt.FlushAsync(TimeSpan.FromSeconds(20));
        long processed = rt.Engine.ProcessedReads + rt.InvalidLines;
        Line("Bağlantılar kesilince kuyruk boşalır, veritabanı sağlıklı", rt.DatabaseOk && rt.PendingLines == 0 && rt.Db.QuickCheck() == "ok", $"{rt.Db.RawCount:N0} ham kayıt, bekleyen {rt.PendingLines}");
        Line("Her ham kayıt ya sporcuya işlendi ya da bilinmeyen/geçersiz olarak sayıldı", rt.Db.RawCount == processed + rt.Engine.GetUnknownTags().Sum(u => (long)u.Count), $"ham {rt.Db.RawCount:N0} = işlenen {rt.Engine.ProcessedReads:N0} + bilinmeyen {rt.Engine.GetUnknownTags().Sum(u => u.Count):N0} + geçersiz {rt.InvalidLines:N0}");
        return report.ToString();
    }

    private static string? GetArg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
