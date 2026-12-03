# PROJECT_CONTEXT.md — Timing Control Center

Son güncelleme: 2026-12-02 · Etkin faz: **Faz 1 — Donanım ve protokol analizi**

## Amaç

Şirkete ait 20 adet IPICO Sports Elite RFID timing reader'ı, kendi geliştirdiğimiz Windows uygulamalarıyla çalıştırmak, izlemek ve farklı lokasyonlardan internet üzerinden merkezi olarak yönetmek. Kullanım alanı: maraton, yarı maraton, koşu ve diğer spor yarışları.

## Bilinen donanım

| Konu | Bilgi | Durum |
|---|---|---|
| Marka / aile | IPICO Sports — Elite Reader | Kullanıcı beyanı |
| Reader sayısı | 20 | Kullanıcı beyanı |
| Windows PC sayısı | 20 (reader başına bir) | Kullanıcı beyanı |
| Bağlantı | Ethernet TCP/IP | Kullanıcı beyanı |
| Timing halısı | İncelenen cihazda 2 adet | Kullanıcı beyanı |
| Harici buzzer, receiver modülleri, transmitter modülü | Mevcut | Kullanıcı beyanı |
| İlk test cihazı IP | 172.29.7.7 | Kullanıcı beyanı |
| Firmware sürümü | — | **Bilinmiyor** |
| Donanım revizyonu | — | **Bilinmiyor** |
| Diğer 19 cihazın model/konfigürasyonu | — | **Doğrulanacak** |

## Yazılım bileşenleri

Mimari sürüm 2 (2026-12-02, kullanıcı kararı): merkezi yönetim tarayıcı tabanlı **Timing Cloud Web Admin** oldu; Timing Manager.exe kaldırıldı.

1. IPICO Reader Test.exe — ilk fiziksel cihaz test uygulaması
2. Timing Agent.exe — her saha PC'sinde; reader ile Ethernet üzerinden haberleşir, yerelde kaydeder, sunucuya dışarı yönlü güvenli bağlantıyla aktarır
3. Timing Server — Linux VPS'te çalışabilen ASP.NET Core + PostgreSQL; canlı haberleşme, cihaz kimlik doğrulaması, güvenli komut yönetimi, kayıt ve yedekleme
4. Timing Web Admin — tarayıcıdan (bilgisayar, tablet, telefon); Türkçe, koyu temalı; kullanıcı girişi ve yetkilendirme

Web Admin fonksiyonları: 20 reader canlı izleme · bağlantı durumları · IP adresleri · Reader ve Agent durumu ayrı · tekli/toplu kontrol · saat ve senkronizasyon durumu · canlı chip geçişleri · yarış oluşturma · Start/Finish/Checkpoint · sporcu ve chip yönetimi · sonuçlar · CSV/Excel · cihaz logları · kullanıcı ve yetki yönetimi · sistem ayarları · veri yedekleme.

Geliştirme sırası kısıtları (kullanıcı): önce yerel sunucu, sonra VPS'e taşıma; VPS satın alınması şimdilik istenmeyecek; Web Admin geliştirmesine henüz başlanmayacak. **İlk öncelik: 172.29.7.7'deki reader'dan gerçek chip verisini doğru almak.**

## Değişmez kurallar (kullanıcı tarafından konuldu)

Veri ve timing:
- Reader'ın ürettiği orijinal zaman korunur; PC alış zamanı ayrı tutulur.
- Ham chip okumaları silinmez, değiştirilmez.
- Aynı chip'in farklı geçişleri tekrar kayıt sanılıp silinmez.
- İnternet kesintisinde kalıcı yerel kayıt; teslim onayı mekanizması.
- Reader portları doğrudan internete açılmaz; haberleşme şifreli.
- Bilinmeyen reader komutu uydurulmaz; resmi protokol dokümanına bağlı kalınır.
- Donanım ayarları izinsiz değiştirilmez. Gerçek yarış verisi silinmez.
- Simülasyon verisi gerçek veriden kesin olarak ayrılır.

Geliştirme:
- Modüler mimari, her modül için otomatik test, ayrıntılı hata kaydı.
- Arayüz Türkçe, koyu temalı, operasyon odaklı. Hedef: Windows x64 bağımsız EXE.
- Tamamlanmamış fonksiyon çalışıyormuş gibi gösterilmez; derlenmemiş kod test edilmiş diye sunulmaz.
- Her aşamada yapılanlar ve test sonuçları açıklanır.
- **Kullanıcı onayı olmadan bir sonraki kritik faza geçilmez.**

Çalışma biçimi:
- Kullanıcının ileri düzey yazılım bilgisi olduğu varsayılmaz; her adımda hangi dosyanın açılacağı ve hangi komutun çalıştırılacağı yazılır.
- Tüm yanıtlar Türkçe.

## Fazlar

| Faz | Konu | Durum |
|---|---|---|
| 1 | Donanım ve protokol analizi | Masa başı kısmı tamam; saha kısmı Faz 2 EXE'siyle kullanıcı tarafından yapılacak |
| 2 | Windows masaüstü uygulaması | **Sürüyor** — v0.2.0: yarış yönetim ekranı, sonuç motoru, çoklu reader; simülasyon ve yük testleriyle doğrulandı; gerçek cihaz testi kullanıcıda. (Faz 9'daki yarış yönetiminin çekirdeği kullanıcı talebiyle öne alındı) |
| 3 | Gerçek chip verilerinin doğrulanması | Bekliyor |
| 4 | Reader kontrol fonksiyonları | Bekliyor |
| 5 | Timing Agent | Bekliyor |
| 6 | Merkezi sunucu (önce yerelde) | Bekliyor |
| 7 | Timing Web Admin | Bekliyor |
| 8 | 20 cihaz entegrasyonu | Bekliyor |
| 9 | Yarış yönetim sistemi | Bekliyor |
| 10 | Saha testleri ve final EXE paketleme | Bekliyor |

## Alınan kararlar

| Tarih | Karar | Gerekçe |
|---|---|---|
| 2026-12-02 | Protokol kaynağı olarak IPICO'nun iki resmi dokümanı esas alındı | Bkz. HARDWARE_PROTOCOL.md "Kaynaklar" |
| 2026-12-02 | `clear_history` ve cihaz konfigürasyonunu/firmware'ini değiştiren alt seviye komutlar kalıcı olarak yasaklandı | Geri alınamaz veri kaybı / cihazı bozma riski |
| 2026-12-02 | Mimari öneri: agent dışa doğru bağlanır, önce yerel diske yazar, teslim `(agent_id, local_seq)` onayıyla yapılır | Bkz. ARCHITECTURE.md — **kullanıcı onayı bekliyor** |
| 2026-12-02 | Teknoloji önerisi: C# / .NET 10 LTS / WPF (yalnız Reader Test ve Agent) / ASP.NET Core + SignalR / SQLite + PostgreSQL | Bkz. ARCHITECTURE.md §4 — **kullanıcı onayı bekliyor** |
| 2026-12-02 | **Kullanıcı kararı:** merkezi yönetim Web Admin (tarayıcı); sunucu Linux VPS'te çalışabilir ASP.NET Core + PostgreSQL; agent dışarı yönlü bağlanır; her agent'a benzersiz kimlik | Kullanıcının "Mimari güncelleme" talimatı |
| 2026-12-02 | Sunucu Docker Compose ile paketlenecek; ortam farkları yalnız ayarlarda; aşamalar: yerel → ofis içi → VPS | Bkz. ARCHITECTURE.md §5 — öneri |
| 2026-12-02 | Web Admin arayüzü için Blazor önerildi; kesin karar Faz 7 başında | Tek dil (C#); alternatif React |
| 2026-12-02 | **Kullanıcı kararı (öncelik):** sunucu ve Web Admin ertelendi; önce sunucu bağımlılığı olmayan, internetsiz çalışan bağımsız Windows x64 EXE. Fiziksel testleri kullanıcı EXE hazır olunca yapacak; o zamana kadar geliştirme simülasyonla | Kullanıcının "Geliştirme öncelikleri" talimatı |
| 2026-12-02 | .NET 10 SDK kullanıcı klasörüne kuruldu (yönetici izni olmadan) | Kullanıcı onayı |
| 2026-12-02 | Sürüm 0.1 reader'a **hiçbir bayt göndermez**; taşıyıcı arayüzünde yazma metodu yok | "Doğrulanmamış protokol uydurma" kuralı; komutlar sahada doğrulanınca eklenecek |
| 2026-12-02 | Veri sınıfını (GERÇEK/SİMÜLASYON) taşıyıcının türü belirler; her sınıf ayrı SQLite dosyasında; okuma tablosunda güncelleme ve silme tetikleyicilerle engelli | Ham verinin korunması ve simülasyonun ayrılması kuralları |
| 2026-12-02 | Uygulama verisi `%LOCALAPPDATA%\TimingControlCenter` altında tutulur | EXE'nin bulunduğu klasör yazılamaz olabilir; OneDrive eşitlemesi SQLite'ı bozabilir |

| 2026-12-02 | **Kullanıcı kararı:** şirketin mevcut timing yazılımı işlev ve düzen açısından referans (birebir kopya değil); ana yarış yönetim ekranı, menüler, tablo ve reader modülü; hedef 100.000 sporcu / 10 milyon okuma / 20 reader; Türkçe + İngilizce altyapı; antrasit zemin, turuncu vurgu | Kullanıcının "Arayüz ve yazılım tasarımı güncellemesi" talimatı |
| 2026-12-02 | Her yarış tek SQLite dosyası (`.tcc`); veri sınıfı (GERÇEK/SİMÜLASYON) dosyaya gömülü, değiştirilemez; sınıfa göre taşıyıcı seçimi tek yerde (`EventRuntime.CreateTransport`) | Gerçek/simülasyon ayrımının kesin olması |
| 2026-12-02 | Sonuçlar veritabanında saklanmaz; bellekteki motor ham okumalardan her açılışta yeniden kurar (10 milyon okuma ≈ 10 sn) | Ham veri tek doğruluk kaynağı; kural değişince sonuçlar yeniden hesaplanabilir |
| 2026-12-02 | Tablo sıralaması canlı değil; **Yenile** ile tazelenir | 100.000 satırda yoğun akış sırasında arayüzün donmaması |
| 2026-12-02 | Geliştirilmemiş işlevler (web servisleri, display, reader kontrolü) arayüzde ya "henüz geliştirilmedi" olarak belirtilir ya da hiç gösterilmez | "Çalışıyormuş gibi gösterme" kuralı |

| 2026-12-02 | **Kullanıcı kararı:** Ayarlar modülü — solda kategori, sağda ayarlar; 11 kategori; geliştirilmeyen servisler pasif; harici lisans doğrulaması yok; merkezi sunucu kurulmayacak | Kullanıcının "Settings – Ayarlar modülü" talimatı |
| 2026-12-02 | **Kullanıcı kararı:** tag cooldown başlangıç değeri 60 sn (önceki onaylı değer 30 sn idi); yarışa ve kontrol noktasına göre değiştirilebilir; ham kayıtları silmez | Aynı talimat |
| 2026-12-02 | Ayar kapsamları: genel → `ayarlar.json`; yarışa özel → yarış dosyası; reader'a özel → yarış dosyasındaki reader kaydı. Tag cooldown yarış oluşturulurken yarış dosyasına yazılır | "Genel ile yarışa özel ayarlar ayrılmalı" kuralı |
| 2026-12-02 | Ayarlar ve olay kayıtları her zaman kullanıcının yerel klasöründe kalır; "ana veri klasörü" yalnız yarış dosyalarını, yedekleri ve dışa aktarımı taşır | Veri diski çıkarılsa bile program açılabilsin |
| 2026-12-02 | "Tag Threads" yalnızca satır çözümlemeyi paralelleştirir; diske yazma tek ve sıralı kalır. Ölçümde hız farkı çıkmadı; varsayılan 3 bırakıldı | Kayıt sırasının ve veri bütünlüğünün korunması |
| 2026-12-02 | Hiçbir parola/API anahtarı saklanmaz; SMS, e-posta ve sunucu modülleri eklendiğinde Windows veri koruması (DPAPI) kullanılacak | "Açık metin saklanmamalı" kuralı |

| 2026-12-02 | **Kullanıcı kararı:** onaylı ana arayüz tasarımı temel referans; palet, sol navigasyon, beş sekme, dört bölümlü sağ panel, durum renkleri, tablo özellikleri; bundan sonraki tüm modüller aynı tasarım dilini kullanır | "UI/UX Design Master Prompt"; kurallar `DESIGN_SYSTEM.md` |
| 2026-12-02 | Referans görseller (ana ekran, Settings, onaylı tasarım) oturuma hiç ulaşmadı; tasarım yazılı tarife göre yapıldı | Görsel gelince oranlar ayarlanacak |
| 2026-12-02 | Diğer reader'ların adresleri uydurulmaz; simülasyon reader'ları adressiz ve "sanal" etiketli. Yalnızca ilk fiziksel cihaz (IPICO Elite, 172.29.7.7) öneri olarak sunulur | Kullanıcı kuralı |
| 2026-12-02 | DI yalnızca kompozisyon kökünde (App) kullanılır; alt katmanlar yapıcı parametreleriyle bağımlılık alır, kapsayıcıya bağımlı değildir | Katmanların sunucu/servis tarafında aynen kullanılabilmesi |
| 2026-12-02 | **Kullanıcı kararı (Revizyon 01):** Yeni Yarış yalnızca yarış adı + Tag List; yarış türü/örnek sporcu/ilk reader seçenekleri kaldırıldı; simülasyon ayrı test modülünde; reader'lar yarıştan sonra eklenir. Tag List biçimi tahmin edilmeyecek; örnek dosya gelince kesinleşecek | Gerçek yarış iş akışı adım adım revize ediliyor |
| 2026-12-03 | **Kullanıcı kararı (geliştirme stratejisi):** geliştirme gerçek yarış organizasyonunun kronolojik iş akışına göre 13 aşamada yapılır (Tag List → yeni yarış → başlangıç listesi → mesafe/kategori → parkur/kontrol noktaları → reader/bilgisayar → donanım testleri → yarış başlangıcı → canlı geçişler → finish/sonuç → sonuç düzeltme → Excel/PDF → merkezi sunucu). Talep edilmeyen yeni özellik geliştirilmez; bir aşama tamamlanmadan sonrakine geçilmez; şu anki aşama Tag List ve başlangıç listesi entegrasyonu | Ayrıntı ve aşama durumu: TASKS.md "Geliştirme stratejisi" |

## Mevcut yazılım durumu (v0.7.0)

`dist\TimingControlCenter-0.7.0.exe` (= `dist\TimingControlCenter.exe`) — Revizyon 13 (0.7.0): açılışta son açık yarış (`AppSettings.LastEventPath`) otomatik açılır (`MainViewModel.OpenLastEventAsync`, `App.StartupAsync`; `--demo` çalıştırmalarında açılmaz). Dosya yoksa / açılamazsa yeni veritabanı oluşturulmaz, dosya ve ayar değiştirilmez. Veriler zaten her işlemde yarış dosyasına yazılıyordu (WAL, `synchronous=FULL`); 0.6.9'a kadar hata, açılışta bu ayarın okunmamasıydı. Uçtan uca kalıcılık tanılaması `--r13-create` / `--r13-verify` (yalnızca ayrı `--data-root`). Revizyon 12 (0.6.9): sol panel sade. `RaceCard.PanelVisibility`: yalnızca Tüm Sporcular ve mesafe kartları görünür; grup / Kayıtsız / Mesafesi Atanmamış kartları `Races` listesinde kalır (süzgeç altyapısı). Düzenle penceresi `MainWindow.ShowDistanceManager` (`MainWindow.Revision12.cs`; eski `ShowRaceManager` kaldırıldı). Bağlantı göstergesi `EventRuntime.GetRaceLinkStatus` / `RaceLinkStatus.Evaluate` (gerekli reader = parkur noktasına atanmış, etkin, RaceId 0 ya da bu mesafe; yalnızca Connected online; simülasyonda `Simulation`). `RaceEngine.CountAthletesAtPoints` artık yalnızca geçerli geçişleri sayar (Start = `ChipStartOf` kuralı, TP = resmi starttan sonra, Finish = `FinishTime` olan sporcu). Tanılama `--r12`. Revizyon 11 iletilmedi. Revizyon 10 (0.6.8): mesafe parkuru. Şema 8, `course_points` (race_id, point_id, sort_order, distance_m); `EventRuntime.GetCourse / SaveCourse / ValidateCourse / RacesUsingPoint` (`EventRuntime.Course.cs`). Parkur fiziksel `TimingPoint`lara başvurur: sıra ve km mesafeye özel, ad ve tür noktanın kendisinde (ortak noktada tüm mesafeleri etkiler). Parkuru olmayan mesafe tüm noktaları gösterir (varsayılan). Parkurdan çıkarma noktayı silmez. Sonuç motoru parkuru KULLANMAZ: nokta türleri hâlâ tüm mesafelere uygulanır. Arayüz: `RaceCard.IsExpanded / CoursePoints`, `MainViewModel.ToggleCourse / RefreshCourse`, `CourseEditorDialog`, `MainWindow.Revision10.cs`; geçiş sayısı `RaceEngine.CountAthletesAtPoints`. Tanılama `--r10`. Revizyon 09 (0.6.7): Gun Time = geçerli finish − resmi start (`RaceEngine.OfficialStartOf`; şimdilik parkur mesafesinin start zamanı, gruba özel start Manuel Start ekranıyla eklenecek); Mat Time (eski Chip Time; `AthleteResult.MatTime`, `LivePass.MatTime`) = geçerli finish matı − sporcunun start matı geçişi. Start matı yoksa Mat Time boş — 2026-12-02 onaylı "chip = gun, *" kuralının yerini aldı (aşağıdaki eski açıklamalar bu noktada geçersiz); resmi start yoksa ikisi de boş. Sıralama Gun, eşitlikte Mat (boş olan sona). Ana tablo sırası Gun, Mat, ara geçişler; kayıtlı ayarlar `AppSettings.ColumnLayoutVersion` = 2 ile bir kez taşınır. Excel benzeri tablo: `Styles.xaml` `ExcelGrid` / `ExcelHeader` / `ExcelCell` / `TimeCellText`, `GridLook.Apply` (örtük başlık/hücre stilleri DataGrid.ColumnHeaderStyle'ı bastırdığı için sütun düzeyinde). CSV sütunu `mat_time`. Revizyon 08 kesin (0.6.6): Tag List biçimi TagMap.txt — ilk satır başlık, Num = göğüs no, Tag = Chip ID (`TagListFormatDetector`, tahmin yok). Onay yalnızca temiz listede: tekrar okunan chip, geçersiz/boş chip, boş/hatalı/çakışan göğüs no, okunamayan kayıt ya da boş dosya onayı hem ekranda hem `EventRuntime.ApproveTagList`te engeller (`TagListAnalysis.BlockingReasons`); kayıtlar otomatik silinmez, dosya düzeltilip yeniden yüklenir. Aşağıdaki 0.6.5 açıklaması (içerikten tahmin, tekrarlı listeyi onaylayabilme) artık geçerli değil. Revizyon 08 (0.6.5): Tag List Veri Kontrolü hızlı kontrol ekranı; dosya yapısı (başlık, chip ve göğüs no sütunları) içerikten otomatik algılanır (`TagListFormatDetector`), kullanıcı sütun seçmez; bulunamazsa tahmin yok, onay kapalı. Ana kontrol tekrar okuma (geçerli okuma = benzersiz chip → temiz, ek soru yok); geçersiz/boş/çakışma ikinci seviye uyarı. Aşağıdaki "sütunları kullanıcı seçer; biçim tahmin edilmez" ifadesi 0.6.4 ve öncesi içindi. Veri modeli (0.6.4): sporcuda üç bağımsız alan — parkur mesafesi (`races`, `athletes.race_id`; 0 = atanmamış), yarış grubu (`race_groups`, `athletes.group_id`; 0 = yok; adlar kullanıcı tanımlı, aynı parkurda birden fazla grup olabilir) ve yaş kategorisi (metin). `races.kind` kaldırıldı; şema 7 yükseltmesi 0.6.3'teki "yarış grubu" türlü mesafeleri gruba çevirir, bu sporcuların parkur mesafesi boş bırakılır. Grup değişikliği sonuçları yeniden hesaplamaz. Başlangıç saati, parkur tanımı ve reader ataması henüz yok. Aşağıdaki "sporcu tek bir mesafe/gruba bağlı" ve "races.kind, şema 6" ifadeleri 0.6.3 için geçerliydi. Revizyon 06 (0.6.3): mesafeler İçe Aktar'daki mesafe / yarış grubu sütunundan oluşur (ad karşılaştırması büyük/küçük harf ve boşluk duyarsız, mükerrer yok); mesafe kendiliğinden atanmaz, gizli "Genel" mesafe yok (race_id 0 = Mesafesi Atanmamış). Sol panel: Tüm Sporcular / mesafeler / Kayıtsız / Mesafesi Atanmamış, sayılar motordaki (veritabanından yüklenen) kayıtlardan, karta tıklayınca süzme. Mesafe türü: parkur mesafesi ya da yarış grubu (races.kind, şema 6). Mesafe silinince sporcular race_id 0'a geçer; sporcu/chip/ham okuma silinmez. Kategori Excel'den, yaş kategorisi hesaplanmaz. Sporcu tek bir mesafe/gruba bağlı. Revizyon 05 (0.6.2): Tag List onayı koşu listesini göğüs numaralarından kurar (her numara bir satır, küçükten büyüğe; ad "Kayıtsız" yalnızca görüntü etiketi, veritabanına yazılmaz; göğüs no sütunu zorunlu; numarasız/çakışmalı chip bağlanmaz). Chip ID ana tablo ve Koşu Listesi'nde gizli, veritabanı / Ham Chip Verileri / hata kayıtlarında duruyor. Onaylı Tag List varsa İçe Aktar yalnızca mevcut göğüs numaralarını günceller, Tag List dışı numaraları ayrı raporlar; onaylı Tag List yoksa eski davranış (yeni kayıt ekleme). Canlı Geçişler 25.000 satırda donmuyor. Revizyon 04 (0.6.1): Veri → İçe Aktar / Dışa Aktar donması giderildi; okuma, eşleştirme, kayıt ve Excel/PDF üretimi arka planda, % ilerleme ve İptal ile; dosyalar geçici adla yazılıp tamamlanınca taşınır; toplu kayıtta arayüz zamanlayıcıları kilit beklemez. Revizyon 03 (0.6.0): Tag List veri kontrolü (sütunları kullanıcı seçer; biçim tahmin edilmez) ve onayla yarış koşu listesi (her chip bir kez; çakışmalar otomatik düzeltilmez; sporcu bilgisi uydurulmaz); Veri → İçe Aktar (sporcu Excel'i, sütun eşleştirme, göğüs numarasıyla eşleştirme, düzenlenebilir sorunlu kayıtlar) ve Veri → Dışa Aktar (gerçek .xlsx; A4 dikey/yatay PDF, logo, sayfa numarası, Türkçe karakter); Canlı Geçişler penceresinde Koşu Listesi / Canlı Geçişler / Bilinmeyen Chipler sekmeleri; eşleştirme değişince ham okumalar yeniden değerlendirilir. Yarış dosyası şema 5 (0.6.3'te 6). Chip ID artık olduğu gibi saklanır (karşılaştırma büyük/küçük harf duyarsız). Aşağıdaki 0.5.x açıklamaları da geçerlidir.

## Önceki sürüm durumu (v0.5.1)

`dist\TimingControlCenter-0.5.1.exe` — 0.5.0'a ek olarak: start okuması olmayan sporcuda onaylı kural (chip time = gun time, "*") Canlı Geçişler'de de uygulanır (kullanıcı kararı 2026-12-03).

## Önceki sürüm durumu (v0.5.0)

`dist\TimingControlCenter-0.5.0.exe` (= `dist\TimingControlCenter.exe`) — Revizyon 02: sadeleşmiş sol menü; **Reader Yönetimi**, **Reader Dashboard**, **Genel Dashboard** ve **Canlı Geçişler** bağımsız pencerelerde (ikinci monitörde açık tutulabilir); kullanıcı tanımlı kontrol noktaları; reader ve saha bilgisayarı durumu ayrı izlenir (doğrulanmamış bağlantı Online gösterilmez); uzak masaüstü pasif. Yarış dosyası şema 4. Aşağıdaki 0.4.0 açıklaması da geçerlidir.

## Önceki sürüm durumu (v0.4.0)

`dist\TimingControlCenter.exe` (0.4.0) — onaylı tasarım sistemi, sol navigasyon, beş sekmeli çalışma alanı, dört bölümlü sağ panel, Excel dışa aktarma, 20 sanal reader ve senaryolarla simülasyon. Aşağıdaki 0.3.0 açıklaması da geçerlidir.

## Önceki sürüm durumu (v0.3.0)

`dist\TimingControlCenter-0.3.0.exe` — tek dosya, bağımsız x64 (60 MB). Yarış yönetim ekranı, sonuç motoru, çoklu reader, simülasyon, ayarlar modülü, yedekleme. Modüller: `Timing.Protocol`, `Timing.Reader`, `Timing.Racing`, `Timing.Simulator`, `Timing.Storage`, `Timing.App`, `Timing.Desktop`. İş kuralları arayüzden ayrıdır; ileride Timing Agent, sunucu ve Web Admin aynı modülleri kullanır. Ayrıntı: README.md, TEST_REPORT.md.

Sonuç hesabı kuralları (TASKS.md, "Sonuç hesabı kuralları") kullanıcı tarafından 2026-12-02'de onaylandı (geçiş aralığı sonradan kullanıcı talebiyle 60 sn'ye çıkarıldı): 60 sn tag cooldown; chip start = start son görülme; finish = finish ilk görülme; sıralama gun time'a göre (0.6.7: start matı yoksa Mat Time boş); kategori = mesafe + cinsiyet + yaş; DNS/DNF/DSQ elle.

Kullanıcıdan beklenenler: referans ekran görüntüleri (ana ekran ve Settings; ikisi de ulaşmadı), EXE'nin elle denenmesi, "Overwrite Checkpoint Names" davranışının tarifi, gerçek reader testi.

## Test ortamı bulguları

| Tarih | Bulgu |
|---|---|
| 2026-12-02 | Bu geliştirme bilgisayarının tek etkin ağ bağlantısı Ethernet: `10.2.42.68/24`, ağ geçidi `10.2.42.1`. Wi-Fi bağlı değil. |
| 2026-12-02 | `172.29.7.7` bu bilgisayardan ping'e yanıt vermiyor (4/4 zaman aşımı). Bilgisayar reader'ın ağında (172.29.7.x) değil; paketler şirket ağ geçidine gidiyor. Reader'a bu bilgisayardan şu an **erişilemiyor**. |

## Kullanıcıdan beklenen kritik bilgiler

Ayrıntılı liste ve durumları: TASKS.md → "Açık sorular".

## Bu bilgisayardaki geliştirme ortamı (2026-12-02)

- Windows 11 Pro. .NET 10 SDK (10.0.404) `%LOCALAPPDATA%\Microsoft\dotnet` altında kurulu (PATH'e eklenmedi; `derle.ps1` kendisi bulur). Git, Python, Node.js kurulu değil.
