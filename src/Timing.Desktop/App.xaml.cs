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
///   --r15b &lt;klasör&gt;          (--demo ile) Revizyon 15-B: Start / Finish aynı / farklı lokasyon, çevrimdışı geçiş dosyası içe aktarma
///                              (Finish önce, Start sonra; mükerrer yok), Saat Senkronizasyonu penceresi ve elle doğrulama
///   --r16 &lt;klasör&gt;           (--demo ile) Revizyon 16: mesafe bazlı bağımsız kontrol noktaları (5K TP → 10K / 21K etkilenmez)
///   --r18 &lt;klasör&gt;           (--demo ile) Revizyon 18: sadeleştirilmiş Mesafe Düzenle penceresi
///   --r24 &lt;klasör&gt;           (--demo ile) Revizyon 24: sonuç ekranı Sırala açılır kutusu
///   --r26 &lt;klasör&gt;           (--demo ile) Revizyon 26: YBT Asistan (eksik geçiş tahmini, onay, geri al)
///   --r27 &lt;klasör&gt;           (--demo ile) Revizyon 27: mesafe bazlı Geçiş Süreleri ve Sıra sütunu
///   --r29 &lt;klasör&gt;           (--demo ile) Revizyon 29: YBT Kontrol ekranı (sayaçlar, aşamalar, Detaylar; veri değişmez)
///   --r31 &lt;klasör&gt;           (--demo ile) Revizyon 31: çoklu Finish noktası (Mesafe Düzenle Finish seçimi, Finish TP, Reader Yönetimi satırları)
///   --r32 &lt;klasör&gt;           (--demo ile) Revizyon 32: mesafeye özel ara süreler (Sporcu Detayı, Geçiş Süreleri, Excel / PDF)
///   --r33 &lt;klasör&gt;           (--demo ile) Revizyon 33: Canlı Spiker Ekranı (canlı / geçmiş, mükerrer, süzgeç, durdurma, tam ekran)
///   --r34 &lt;klasör&gt;           (--demo ile) Revizyon 34: Manuel Derece Girişi ve Toplu Derece Hesaplama (ödül koruması, geri alma)
///   --r35 &lt;klasör&gt;           (--demo ile) Revizyon 35: Toplu Derece Hesaplama otomatik analizi (kural tanımsız / neden boş / aralık boş)
///   --r36 &lt;klasör&gt;           (--demo ile) Revizyon 36: Start Geçiş Penceresi (Mesafe Düzenle genel / özel, Ayarlar, yarış sürerken değişiklik)
///   --r37 &lt;klasör&gt;           (--demo ile) Revizyon 37: Dışa Aktar penceresi mesafe / kategori seçimi, kapsam ve sporcu sayısı
///   --r38 &lt;klasör&gt;           (--demo ile) Revizyon 38: sürüm etiketi, Hakkında, hata kaydı — Windows dosya özellikleriyle karşılaştırma
///   --r39 &lt;klasör&gt;           (--demo ile) Revizyon 39: program simgesi (EXE kaynağı, ICO boyutları, pencereler, Hakkında)
///   --r42 &lt;klasör&gt;           (--demo ile) Revizyon 42: En Kısa Geçerli Derece Saat / Dakika / Saniye girişi
///   --r47 &lt;klasör&gt;           (--demo ile) Revizyon 47: bütün pencerelerde özel başlık çubuğu, ekranı kaplama, küçültme, kapatma, tam ekran
///   --r57 &lt;klasör&gt;           (--demo ile) Revizyon 57: NOKTALAR VE GEÇİŞ SÜRELERİ — nokta başlıkları, hizalı kutucuklar, mesafe grupları, sabit başlık, canlı / manuel güncelleme
///   --r49 &lt;klasör&gt;           (--demo ile) Revizyon 49: bütün pencerelerde metin parçalarına (Run) fare olayları — Visual / Visual3D hatası regresyonu
///   --r19 &lt;klasör&gt;           (--demo ile) Revizyon 19-C: çevrimdışı FSLS klasörü içe aktarma
///   --r20 &lt;klasör&gt; [--r20-real &lt;eski yarış klasörü&gt;]  (--demo OLMADAN, ayrı --data-root ile) Revizyon 20-B: Yarış Aç ile eski yarış klasörü
///   --r21 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 21: yarış klasörü, ReaderData izleme, Yarış Aç listesi, klasör kaybı
///   --r41 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 41: yarış kurulum sihirbazı
///   --r43 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 43: bağımsız yeni yarış, sade Mesafeler adımı
///   --r44 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 44: kurulumda Mesafe → Nokta → Bilgisayar → Reader atamaları
///   --r60 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 60: merkezi envanter senkronizasyonu (Ayarlar + sihirbaz, sunucu kapalı)
///   --r74 &lt;klasör&gt;           (--demo ile) Revizyon 74: sporcu düzenleme (ülke listesi, iletişim / konum), Manuel Derece Ekle, Geri Al / Ctrl+Z
///   --r76 &lt;klasör&gt;           (--demo ile) Revizyon 76: ortak Saat / Dakika / Saniye derece bileşeni (Manuel Derece Girişi, Manuel Derece Ekle, Toplu Derece arıza aralığı); --r75 yerine
///   --r78 &lt;klasör&gt;           (--demo ile) Revizyon 78: Manuel Derece Ekle'de bütün derecelerin düzenlenmesi, oranla yeniden hesaplama, kayıt, Vazgeç, Geri Al
///   --r79 &lt;klasör&gt;           (--demo ile) Revizyon 79: Tüm Reader Dashboard (kartlar, renk standardı, özet, canlı güncelleme, kesinti, çift tıklama, tam ekran)
///   --r80 &lt;klasör&gt;           (--demo ile) Revizyon 80: Geri Al onay penceresi (Vazgeç varsayılan, ESC / kapatma, toplu, otomatik ara dereceler, bütün geri alma yolları)
///   --r81 &lt;klasör&gt;           (--demo ile) Revizyon 81: START görevi olan reader kartında manuel start hazırlığı (turuncu kart, START düğmesi, siyah / kırmızı pasif, iptal, resmi Gun Start)
///   --r82 &lt;klasör&gt;           (--demo ile) Revizyon 82: mesafe seçimli YARIŞ START (Mesafeler paneli seçim kutuları, turuncu / yeşil çerçeve, YARIŞ START (n), kısmi start yok, farklı zamanlarda start)
///   --r89 &lt;klasör&gt;           (--demo ile) Revizyon 89: Parkur Takibi tam ekran yayın görünümü (F11 / ESC, 1366×768–4K sığma, imleç / oynatma denetimi gizleme)
///   --r95 &lt;klasör&gt;           (--demo ile) Revizyon 95: Manuel Derece Girişi — bütün dereceler doğrudan düzenlenir, otomatik yeniden hesaplama, Kaydet, Geri Al, ortak START / FINISH adları
///   --r90 &lt;klasör&gt;           (--demo ile) Revizyon 90: DQ / DNS / DNF sporcu Parkur Takibi'nden anında çıkar (canlı, oynatma, tam ekran), Normal'e dönünce geri gelir
///   --r86 &lt;klasör&gt;           (--demo ile) Revizyon 86: Parkur Takibi Canlı Yarış / Geçmiş Yarış modu, Oynat / Duraklat / Durdur / Baştan Başlat, zaman çubuğu, hızlar
///   --r84 &lt;klasör&gt;           (--demo ile) Revizyon 84: fiziksel START (reader zaman damgası) ve Yarışı Sıfırla (kırmızı düğme, koyu onay penceresi, seçili mesafe, yeniden START)
///   --r83 &lt;klasör&gt;           (--demo ile) Revizyon 83: Parkur Takibi (sol menü, ilk üç + WR + CR işaretçileri, kartlar, Erkek / Kadın, GPX, yeniden oynatma, arka plan hesabı)
///   --r73 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 73: Yarışı Sunucuya Gönder, görev onayı, Yarış Hazırlığı
///   --r87 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 87: tek seferlik merkezi sunucu eşleştirmesi, envanter, yarış gönderme
///   --r91 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 91: Web Servisleri (sayısal yarış ID, sonuç gönderimi, yayın, bağlantı / QR, sunucu kapalı)
///   --r61 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 61: Envanter penceresi, gerçek HTTP yenileme, ekranlara yansıma
///                              (YBT_R61_URL / _ADMIN_USER / _ADMIN_PASS_FILE / _NGINX verilirse Docker ybt-test sunucusuyla)
///   --r46 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 46: nokta kartında süzülen bilgisayar / reader seçimi
///   --r63 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 63: Zamanı Eşitle (sahte IPICO kontrol portu, getdate / setdate)
///   --r50 &lt;klasör&gt;           (--demo OLMADAN, ayrı --data-root ile) Revizyon 50: Start / Finish Aynı Yer, tek ortak cihaz alanı
///   --r17 &lt;klasör&gt;           (--demo ile) Revizyon 17: ana ekran Geçiş Süreleri sütunu (canlı, çevrimdışı dosya, ipucu)
///   --r15 &lt;klasör&gt;           (--demo ile) Revizyon 15: Lap Type (Cumulative / Lap Time), Gun / Mat başlangıcı, F.Lap sütunu,
///                              Min / Max Lap Time şüpheli işareti, Lap Distance kaydı; resmi Gun / Mat Time değişmez
///   --r14 &lt;klasör&gt;           (--demo ile) Revizyon 14: Mesafe Düzenle penceresi — sabit Start/Finish, ara nokta ekle/sil/sırala,
///                              hata kuralları, kayıttan sonra kart / ana tablo sütunları / Canlı Geçişler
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
        string? r20 = GetArg(e.Args, "--r20");
        string? r21 = GetArg(e.Args, "--r21");
        string? r41 = GetArg(e.Args, "--r41");
        string? r43 = GetArg(e.Args, "--r43");
        string? r44 = GetArg(e.Args, "--r44");
        string? r46 = GetArg(e.Args, "--r46");
        string? r50 = GetArg(e.Args, "--r50");
        string? r60 = GetArg(e.Args, "--r60");
        string? r61 = GetArg(e.Args, "--r61");
        string? r73 = GetArg(e.Args, "--r73");
        string? r87 = GetArg(e.Args, "--r87");
        string? r91 = GetArg(e.Args, "--r91");
        string? r63 = GetArg(e.Args, "--r63");
        // Revizyon 63: gerçek IPICO reader için SALT OKUNUR deneme (help + getdate; setdate yok): --ipico-saat <ip> <çıktı klasörü>
        if (GetArg(e.Args, "--ipico-saat") is { } probeHost)
        {
            string outDir = e.Args.SkipWhile(a => a != "--ipico-saat").Skip(2).FirstOrDefault() ?? Path.GetTempPath();
            _ = RunDeviceProbeAsync(probeHost, outDir);
            return;
        }
        // Revizyon 65: GERÇEK reader'da SALT OKUNUR ölçüm karşılaştırması (help / getdate; saat değişmez): --ipico-olcum-karsilastir <ip> <klasör> [adet]
        if (GetArg(e.Args, "--ipico-olcum-karsilastir") is { } measureHost)
        {
            var rest = e.Args.SkipWhile(a => a != "--ipico-olcum-karsilastir").Skip(2).ToList();
            string outDir = rest.FirstOrDefault() ?? Path.GetTempPath();
            int count = rest.Count > 1 && int.TryParse(rest[1], out int n) && n is > 0 and <= 50 ? n : 10;
            _ = RunClockBenchmarkAsync(measureHost, outDir, count, measureOnly: true);
            return;
        }
        // Revizyon 100: GERÇEK reader'da SALT OKUNUR uzun süreli saat izleme (IP-X / getdate karşılaştırması; saat değişmez): --ipico-izle <ip> <klasör> [dakika]
        if (GetArg(e.Args, "--ipico-izle") is { } watchHost)
        {
            var rest = e.Args.SkipWhile(a => a != "--ipico-izle").Skip(2).ToList();
            string outDir = rest.FirstOrDefault() ?? Path.GetTempPath();
            int minutes = rest.Count > 1 && int.TryParse(rest[1], out int n) && n is > 0 and <= 240 ? n : 60;
            _ = RunClockMonitorAsync(watchHost, outDir, minutes);
            return;
        }
        // Revizyon 103: GERÇEK reader'da SALT OKUNUR bağlantı + zaman kararlılığı (varsayılan 60 dk; reader'a veri yazılmaz, saat değişmez):
        // --reader-kararlilik <ip> <klasör> [dakika] [veri portu] [kontrol portu]
        if (GetArg(e.Args, "--reader-kararlilik") is { } stabHost)
        {
            var rest = e.Args.SkipWhile(a => a != "--reader-kararlilik").Skip(2).ToList();
            string outDir = rest.FirstOrDefault() ?? Path.GetTempPath();
            int minutes = rest.Count > 1 && int.TryParse(rest[1], out int n) && n is > 0 and <= 600 ? n : 60;
            int dataPort = rest.Count > 2 && int.TryParse(rest[2], out int dp) && dp is > 0 and <= 65535 ? dp : 10000;
            int controlPort = rest.Count > 3 && int.TryParse(rest[3], out int cp) && cp is > 0 and <= 65535 ? cp : IpicoControlProtocol.DefaultPort;
            _ = RunStabilityMonitorAsync(stabHost, outDir, minutes, dataPort, controlPort);
            return;
        }
        // Revizyon 104: GERÇEK reader'ın veri portuna TEK salt okunur Get Date çerçevesi (ab00000222) — denetleyici komut kanalı denemesi.
        // Yalnızca kullanıcı onayıyla, yarış yokken, YBT / Dashboard reader'a bağlı değilken: --ipico-veri-portu-dene <ip> <klasör> [veri portu]
        if (GetArg(e.Args, "--ipico-veri-portu-dene") is { } dpHost)
        {
            var rest = e.Args.SkipWhile(a => a != "--ipico-veri-portu-dene").Skip(2).ToList();
            string outDir = rest.FirstOrDefault() ?? Path.GetTempPath();
            int port = rest.Count > 1 && int.TryParse(rest[1], out int dp) && dp is > 0 and <= 65535 ? dp : 10000;
            _ = RunDataPortProbeAsync(dpHost, outDir, port);
            return;
        }
        // Revizyon 65: GERÇEK reader'da eski / yeni eşitleme karşılaştırması (reader saatini değiştirir; yalnızca kullanıcı onayıyla, aktif yarış yokken):
        // --ipico-esitle-karsilastir <ip> <çıktı klasörü> [her algoritma için deneme sayısı, varsayılan 10]
        if (GetArg(e.Args, "--ipico-esitle-karsilastir") is { } benchHost)
        {
            var rest = e.Args.SkipWhile(a => a != "--ipico-esitle-karsilastir").Skip(2).ToList();
            string outDir = rest.FirstOrDefault() ?? Path.GetTempPath();
            int count = rest.Count > 1 && int.TryParse(rest[1], out int n) && n is > 0 and <= 50 ? n : 10;
            _ = RunClockBenchmarkAsync(benchHost, outDir, count);
            return;
        }
        bool r13 = r13Create is not null || r13Verify is not null || r20 is not null || r21 is not null || r41 is not null || r43 is not null || r44 is not null || r46 is not null || r50 is not null || r60 is not null || r61 is not null || r63 is not null || r73 is not null || r87 is not null || r91 is not null; // gerçek yarış oluşturan tanılamalar
        bool automated = demo is not null || r13;
        // Revizyon 13 tanılaması gerçek (simülasyon olmayan) yarış oluşturur: yalnızca ayrı bir --data-root klasöründe çalışır.
        static bool Same(string a, string b) => Path.GetFullPath(a).TrimEnd('\\').Equals(Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        if (r13 && (dataRoot is null || Same(dataRoot, DataPaths.DefaultRoot) || Same(dataRoot, DataPaths.LegacyRoot) || Same(dataRoot, DataPaths.DefaultAppRoot)))
        {
            Shutdown(3);
            return;
        }

        // Revizyon 21: yarış arşivi C:\YBT YALNIZCA yarış klasörlerini içerir; ayarlar, kayıtlar, simülasyon ve geçici kayıtlar uygulama verisi
        // klasöründe (%LOCALAPPDATA%\YBT). Önceki sürümlerin ayar dosyası kopyalanır; eski dosyalar yerinde kalır (taşınmaz, silinmez).
        // Tanılamada (--data-root X): uygulama verisi X, yarış arşivi X\YBT.
        string? rootNote = null;
        string root;
        if (dataRoot is not null) root = dataRoot;
        else (root, rootNote) = DataPaths.PrepareDefaultRoot();
        // Revizyon 38: program sürümü EXE'nin kendi bilgilerinden; hata kayıtlarına otomatik eklenir.
        ProgramVersion.Current = ProgramVersion.Read(typeof(App).Assembly);
        _log = new AppLog(Path.Combine(root, "kayitlar")) { ProgramTag = ProgramVersion.Current.ReportTag };
        if (rootNote is not null) _log.Info(rootNote);
        // Yarış klasörü ve tema, pencere oluşturulmadan önce ayarlardan okunur.
        var startup = AppSettings.Load(Path.Combine(root, "ayarlar.json"));
        if (startup.LoadProblem is not null) _log.Error(startup.LoadProblem); // Revizyon 49: bozuk ayar dosyası sessizce ezilmez
        var (racesRoot, racesNote) = DataPaths.PrepareRacesRoot(dataRoot is null ? startup.BaseFolder : Path.Combine(dataRoot, "YBT"), root);
        if (racesNote is not null) _log.Error(racesNote);
        // Önceki sürümlerin tek dosyalık yarışları (0.7.x: eski kullanıcı klasörü, 0.8.x: C:\YBT\yarislar) Yarış Aç'ta "önceki sürüm" olarak
        // görünür; açılınca yeni yarış klasörüne KOPYALANARAK geçirilir (yalnızca --data-root verilmediğinde).
        string[] previous = dataRoot is null ? [DataPaths.LegacyRoot, DataPaths.DefaultRoot] : [];
        var paths = new DataPaths(root, null, racesRoot)
        {
            LegacyDataRoots = [.. previous.Where(p => !Same(p, root) && Directory.Exists(Path.Combine(p, "yarislar")))],
        };
        Theme.Apply(this, GetArg(e.Args, "--theme") ?? startup.Theme);
        AppIcon.ApplyToAllWindows(); // Revizyon 39: bütün pencerelerin sol üst köşesinde resmi YBT simgesi
        WindowFrame.Register();      // Revizyon 47: taban sınıflardan türemeyen pencerelere de özel başlık çubuğu

        DispatcherUnhandledException += (_, args) =>
        {
            _log.Error("Beklenmeyen arayüz hatası", args.Exception);
            args.Handled = true;
            if (automated) Shutdown(2);
            else
            {
                MessageBox.Show("Beklenmeyen bir hata oluştu. Ayrıntılar hata kayıtlarına yazıldı.\n\n" + args.Exception.Message +
                    "\n\n" + ProgramVersion.Current.ReportTag,
                    "YBT", MessageBoxButton.OK, MessageBoxImage.Error);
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
            if (r20 is not null) _ = RunRevision20Async(window, r20, GetArg(e.Args, "--r20-real"));
            else if (r21 is not null) _ = RunDiagnosticAsync(window, r21, "Revizyon 21", () => window.RunRevision21DiagnosticsAsync(r21));
            else if (r41 is not null) _ = RunDiagnosticAsync(window, r41, "Revizyon 41", () => window.RunRevision41DiagnosticsAsync(r41));
            else if (r43 is not null) _ = RunDiagnosticAsync(window, r43, "Revizyon 43", () => window.RunRevision43DiagnosticsAsync(r43));
            else if (r44 is not null) _ = RunDiagnosticAsync(window, r44, "Revizyon 44", () => window.RunRevision44DiagnosticsAsync(r44));
            else if (r46 is not null) _ = RunDiagnosticAsync(window, r46, "Revizyon 46", () => window.RunRevision46DiagnosticsAsync(r46));
            else if (r50 is not null) _ = RunDiagnosticAsync(window, r50, "Revizyon 50", () => window.RunRevision50DiagnosticsAsync(r50));
            else if (r60 is not null) _ = RunDiagnosticAsync(window, r60, "Revizyon 60", () => window.RunRevision60DiagnosticsAsync(r60));
            else if (r61 is not null) _ = RunDiagnosticAsync(window, r61, "Revizyon 61", () => window.RunRevision61DiagnosticsAsync(r61));
            else if (r73 is not null) _ = RunDiagnosticAsync(window, r73, "Revizyon 73", () => window.RunRevision73DiagnosticsAsync(r73));
            else if (r87 is not null) _ = RunDiagnosticAsync(window, r87, "Revizyon 87", () => window.RunRevision87DiagnosticsAsync(r87));
            else if (r91 is not null) _ = RunDiagnosticAsync(window, r91, "Revizyon 91", () => window.RunRevision91DiagnosticsAsync(r91));
            else if (r63 is not null) _ = RunDiagnosticAsync(window, r63, "Revizyon 63", () => window.RunRevision63DiagnosticsAsync(r63));
            else _ = StartupAsync(window, vm, r13Create, r13Verify, e.Args.Contains("--r13-keep-open"));
        }
    }

    /// <summary>Revizyon 63: salt okunur IPICO kontrol portu denemesi; rapor ipico-saat.txt, pencere açılmaz.</summary>
    /// <summary>Revizyon 65: eski / yeni eşitleme karşılaştırması; rapor karsilastirma.txt, pencere açılmaz.</summary>
    private async Task RunClockBenchmarkAsync(string host, string outDir, int count, bool measureOnly = false)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            if (measureOnly) await ReaderClockBenchmark.RunMeasureOnlyAsync(host.Trim(), outDir, count);
            else await ReaderClockBenchmark.RunAsync(host.Trim(), outDir, count);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(1);
        }
    }

    /// <summary>Revizyon 100: salt okunur saat izleme; çıktı saat-izleme.csv + saat-izleme-ozet.txt, pencere açılmaz.</summary>
    private async Task RunClockMonitorAsync(string host, string outDir, int minutes)
    {
        try
        {
            await ReaderClockMonitor.RunAsync(host.Trim(), outDir, minutes);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(1);
        }
    }

    private async Task RunDataPortProbeAsync(string host, string outDir, int port)
    {
        try
        {
            await ReaderDataPortProbe.RunToFolderAsync(host.Trim(), outDir, port);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(1);
        }
    }

    private async Task RunStabilityMonitorAsync(string host, string outDir, int minutes, int dataPort, int controlPort)
    {
        try
        {
            await ReaderStabilityMonitor.RunAsync(host.Trim(), outDir, TimeSpan.FromMinutes(minutes), dataPort, controlPort, adapterEvents: NetworkAdapterEvents.Read);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(1);
        }
    }

    private async Task RunDeviceProbeAsync(string host, string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            string text = await ReaderDeviceProbe.RunAsync(host.Trim(), IpicoControlProtocol.DefaultPort);
            File.WriteAllText(Path.Combine(outDir, "ipico-saat.txt"), text, Encoding.UTF8);
            Shutdown(0);
        }
        catch (Exception ex)
        {
            Directory.CreateDirectory(outDir);
            File.WriteAllText(Path.Combine(outDir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(2);
        }
    }

    /// <summary>Ayrı --data-root gerektiren tanılama: sonuc.txt yazılır, pencere kapanır; hata hata.txt dosyasına.</summary>
    private async Task RunDiagnosticAsync(MainWindow window, string dir, string title, Func<Task<string>> run)
    {
        try
        {
            string report = await run();
            File.WriteAllText(Path.Combine(dir, "sonuc.txt"), report, Encoding.UTF8);
            window.Close();
        }
        catch (Exception ex)
        {
            _log?.Error(title + " tanılaması", ex);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(2);
        }
    }

    /// <summary>Revizyon 20-B tanılaması (--r20; ayrı --data-root): eski yarış klasörünün Yarış Aç ile tek işlemde açılması.</summary>
    private async Task RunRevision20Async(MainWindow window, string dir, string? realFolder)
    {
        try
        {
            string report = await window.RunRevision20DiagnosticsAsync(dir, realFolder);
            File.WriteAllText(Path.Combine(dir, "sonuc.txt"), report, Encoding.UTF8);
            window.Close();
        }
        catch (Exception ex)
        {
            _log?.Error("Revizyon 20 tanılaması", ex);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "hata.txt"), ex.ToString(), Encoding.UTF8);
            Shutdown(2);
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
        if (r13Create is null && r13Verify is null)
        {
            // Revizyon 20-B: eski klasörden oluşturulan yarışta sonradan eklenen ham reader dosyaları sorulur.
            if (opened) await window.CheckLegacyUpdatesAsync();
            return;
        }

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

            if (GetArg(Environment.GetCommandLineArgs(), "--r24") is { } r24Dir)
            {
                string report = await window.RunRevision24DiagnosticsAsync(r24Dir);
                File.WriteAllText(Path.Combine(r24Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r26") is { } r26Dir)
            {
                string report = await window.RunRevision26DiagnosticsAsync(r26Dir);
                File.WriteAllText(Path.Combine(r26Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r27") is { } r27Dir)
            {
                string report = await window.RunRevision27DiagnosticsAsync(r27Dir);
                File.WriteAllText(Path.Combine(r27Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r29") is { } r29Dir)
            {
                string report = await window.RunRevision29DiagnosticsAsync(r29Dir);
                File.WriteAllText(Path.Combine(r29Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r31") is { } r31Dir)
            {
                string report = await window.RunRevision31DiagnosticsAsync(r31Dir);
                File.WriteAllText(Path.Combine(r31Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r32") is { } r32Dir)
            {
                string report = await window.RunRevision32DiagnosticsAsync(r32Dir);
                File.WriteAllText(Path.Combine(r32Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r33") is { } r33Dir)
            {
                string report = await window.RunRevision33DiagnosticsAsync(r33Dir);
                File.WriteAllText(Path.Combine(r33Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r34") is { } r34Dir)
            {
                string report = await window.RunRevision34DiagnosticsAsync(r34Dir);
                File.WriteAllText(Path.Combine(r34Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r35") is { } r35Dir)
            {
                string report = await window.RunRevision35DiagnosticsAsync(r35Dir);
                File.WriteAllText(Path.Combine(r35Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r36") is { } r36Dir)
            {
                string report = await window.RunRevision36DiagnosticsAsync(r36Dir);
                File.WriteAllText(Path.Combine(r36Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r42") is { } r42Dir)
            {
                string report = await window.RunRevision42DiagnosticsAsync(r42Dir);
                File.WriteAllText(Path.Combine(r42Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r47") is { } r47Dir)
            {
                string report = await window.RunRevision47DiagnosticsAsync(r47Dir);
                File.WriteAllText(Path.Combine(r47Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r57") is { } r57Dir)
            {
                string report = await window.RunRevision57DiagnosticsAsync(r57Dir);
                File.WriteAllText(Path.Combine(r57Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r74") is { } r74Dir)
            {
                string report = await window.RunRevision74DiagnosticsAsync(r74Dir);
                File.WriteAllText(Path.Combine(r74Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r76") is { } r76Dir)
            {
                string report = await window.RunRevision76DiagnosticsAsync(r76Dir);
                File.WriteAllText(Path.Combine(r76Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r78") is { } r78Dir)
            {
                string report = await window.RunRevision78DiagnosticsAsync(r78Dir);
                File.WriteAllText(Path.Combine(r78Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r79") is { } r79Dir)
            {
                string report = await window.RunRevision79DiagnosticsAsync(r79Dir);
                File.WriteAllText(Path.Combine(r79Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r80") is { } r80Dir)
            {
                string report = await window.RunRevision80DiagnosticsAsync(r80Dir);
                File.WriteAllText(Path.Combine(r80Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r81") is { } r81Dir)
            {
                string report = await window.RunRevision81DiagnosticsAsync(r81Dir);
                File.WriteAllText(Path.Combine(r81Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r82") is { } r82Dir)
            {
                string report = await window.RunRevision82DiagnosticsAsync(r82Dir);
                File.WriteAllText(Path.Combine(r82Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r95") is { } r95Dir)
            {
                string report = await window.RunRevision95DiagnosticsAsync(r95Dir);
                File.WriteAllText(Path.Combine(r95Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r90") is { } r90Dir)
            {
                string report = await window.RunRevision90DiagnosticsAsync(r90Dir);
                File.WriteAllText(Path.Combine(r90Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r89") is { } r89Dir)
            {
                string report = await window.RunRevision89DiagnosticsAsync(r89Dir);
                File.WriteAllText(Path.Combine(r89Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r86") is { } r86Dir)
            {
                string report = await window.RunRevision86DiagnosticsAsync(r86Dir);
                File.WriteAllText(Path.Combine(r86Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r84") is { } r84Dir)
            {
                string report = await window.RunRevision84DiagnosticsAsync(r84Dir);
                File.WriteAllText(Path.Combine(r84Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r83") is { } r83Dir)
            {
                string report = await window.RunRevision83DiagnosticsAsync(r83Dir);
                File.WriteAllText(Path.Combine(r83Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r49") is { } r49Dir)
            {
                string report = await window.RunRevision49DiagnosticsAsync(r49Dir);
                File.WriteAllText(Path.Combine(r49Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r39") is { } r39Dir)
            {
                string report = await window.RunRevision39DiagnosticsAsync(r39Dir);
                File.WriteAllText(Path.Combine(r39Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r38") is { } r38Dir)
            {
                string report = await window.RunRevision38DiagnosticsAsync(r38Dir);
                File.WriteAllText(Path.Combine(r38Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r37") is { } r37Dir)
            {
                string report = await window.RunRevision37DiagnosticsAsync(r37Dir);
                File.WriteAllText(Path.Combine(r37Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r19") is { } r19Dir)
            {
                string report = await window.RunRevision19DiagnosticsAsync(r19Dir);
                File.WriteAllText(Path.Combine(r19Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r18") is { } r18Dir)
            {
                string report = await window.RunRevision18DiagnosticsAsync(r18Dir);
                File.WriteAllText(Path.Combine(r18Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r17") is { } r17Dir)
            {
                string report = await window.RunRevision17DiagnosticsAsync(r17Dir);
                File.WriteAllText(Path.Combine(r17Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r16") is { } r16Dir)
            {
                string report = await window.RunRevision16DiagnosticsAsync(r16Dir);
                File.WriteAllText(Path.Combine(r16Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r15b") is { } r15bDir)
            {
                string report = await window.RunRevision15BDiagnosticsAsync(r15bDir);
                File.WriteAllText(Path.Combine(r15bDir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r15") is { } r15Dir)
            {
                string report = await window.RunRevision15DiagnosticsAsync(r15Dir);
                File.WriteAllText(Path.Combine(r15Dir, "sonuc.txt"), report, Encoding.UTF8);
            }

            if (GetArg(Environment.GetCommandLineArgs(), "--r14") is { } r14Dir)
            {
                string report = await window.RunRevision14DiagnosticsAsync(r14Dir);
                File.WriteAllText(Path.Combine(r14Dir, "sonuc.txt"), report, Encoding.UTF8);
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
