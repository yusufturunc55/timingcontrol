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

## Mevcut yazılım durumu (v0.12.9)

### Revizyon 107 (0.16.6): Saat eşitlemesinde IPICO Dashboard yöntemi

IPICO Dashboard'un Elite reader'da saat ayarı için gönderdiği tek IP-X Set-Date çerçevesi artık IP-X Get-Date'e yanıt vermeyen reader'larda da kullanılır (doğrulama metin getdate ile); reader'ın iki kısa bip'i büyük olasılıkla bu çerçeveye kendi tepkisidir (gerçek cihazda doğrulanacak). 10 dakikada bir görülen "Reader saati okunamadı" uyarısı desteklenmeyen IP-X Get-Date'in yeniden denenmesiydi; artık bir kez denenir. Saat sorgusu hataları kontrollü yeniden denenir ve saat farkından ayrı türle yazılır. Revizyon 103'ün "tekrar deneme" sayacı yalnızca bellekte olduğundan her açılışta sıfırlanıyordu; yöntem bilgisi artık reader başına kalıcı kaydedilir (YBT.exe ve Agent), yalnızca kanıtla.

### Revizyon 106 (0.16.5): Kontrol portunda başka program uyarısı

Reader saat yanıtlarını bütün kontrol bağlantılarına yazdığından, iPicoWiz / IPICO Dashboard / başka YBT aynı reader'ın 9999 portunu kullanırken YBT bunu görür; artık reader başına ayrı uyarı olarak gösterilir (renk değişmez, reader'a komut gönderilmez).

### Revizyon 105 (0.16.4): Kalite kapısı aralıklı hataları

Client durum yenilemesi bir adım askıda kalınca ekran son durumu süresiz gösteriyordu; her adım süre sınırlı yapıldı. Revizyon 10 testi arka plan hesabının zamanlamasına bağlıydı; düzeltildi.

### Revizyon 104 (0.16.3): Reader veri portu komut kanalı denemesi

IPICO seri protokol belgesi incelendi; reader'ın 9999 portu seri protokol çerçevelerine yanıt vermiyor. Denetleyici komut kanalının veri portu olup olmadığını gerçek cihazda tek salt okunur Get Date komutuyla sınayan, kullanıcının çalıştıracağı tanılama aracı eklendi.

### Revizyon 103 (0.16.2): Bağımsız mesafe startları, saha GEÇEN SPORCU, reader saat / bağlantı kök nedenleri

Çok mesafeli grup artık hiçbir START yolunda başlatılmaz (5K startı 10K'yı kendi saatine bağlıyordu). Saha Agent'ı GEÇEN SPORCU'yu chip listesiyle kendi yerel okumalarından sayar (internetsiz çalışır). Saat uyarısı ortak NTP kararından gelir; canlı chip tahmini tek yönlü sınır olarak yorumlanır, Windows saati / reader saati / aktarım gecikmesi ayrı raporlanır. Reader'ın kırmızı-yeşil gidip gelmesinin ana kanıtı bu bilgisayarın Ethernet bağlantı kopmaları; 60 dk kararlılık tanılaması eklendi.

### Revizyon 102 (0.16.1): Evrensel reader veri bağlantısı standardı

Reader veri bağlantısının ~dakikalık kopmalarının kökü ortak taşıyıcıdaki sert TCP canlılık ayarıydı (reader canlıyken 25 sn'lik yanıtsız pencerede Windows bağlantıyı kesiyordu). Bütün reader'lar için ortak `ReaderLinkPolicy`: chip gelmemesi kopma değil, gerçek kopma ~60 sn tam ağ sessizliği ya da reader'ın kapatması; kopma türü günlükte. Merkeze bağlı yarışta Agent'a ait uzak reader'a ana YBT.exe ikinci bağlantı açmaz.

### Revizyon 101 (0.16.0): "perl server down" zaman eşitleme hatası

Reader yeniden başlarken kontrol servisinin verdiği geçici "Sorry, perl server down, try again later" yanıtı help önbelleğine kalıcı yazıldığından sonraki bütün Zamanı Eşitle işlemleri setdate göndermeden reddediliyordu. Ortak `Timing.Clock` motoru artık bu yanıtı geçici hata sayar, kontrol bağlantısını yeniden kurup artan beklemeyle en çok 3 kez dener, yalnızca doğrulanmış yeteneği önbelleğe alır; aynı reader'a komut sırası süreç genelinde tektir. Dashboard'da ayrı bip komutu yok; bip, reader'ın Set-Date çerçevesine kendi tepkisi olabilir — gerçek reader'da doğrulanmadı.

### Revizyon 100 (0.15.9): IPICO Dashboard referansıyla reader zaman eşitleme

Dashboard'un derlenmiş kodu okunarak (değiştirilmeden) Elite reader'ın IP-X saat çerçeveleri doğrulandı; ortak `Timing.Clock` motoru reader destekliyor ve metin getdate ile tutarlıysa yüzde bir saniye çözünürlüklü IP-X ile ölçer / eşitler (ACK zorunlu), aksi halde eski yöntem. Kırmızı / yeşil değişiminin kök nedenleri (getdate belirsizliği, tekdüze çizgi ile duvar saatinin karışması, NTP yaşı) giderildi; tolerans aynı. Salt okunur izleme aracı `--ipico-izle`. Gerçek reader'da doğrulanmadı.

### Revizyon 99 (0.15.8): Client zaman eşitleme, GEÇEN SPORCU, ekran boyutlandırma

Saat kararı ortak `Timing.Clock` (`ClockVerdict`; sınırda / değişen kararda ek ölçüm, başarısızlıkta eski ölçüm silinir). Agent kartı karar, pasif düğme nedeni ve eşitleme hatasını taşır; Client saatleri aynı ölçüm anından onda bir saniyeyle gösterir. GEÇEN SPORCU zinciri: YBT.exe `LiveSnapshotBuilder` (geçiş rolü + mesafe denemesi) → sunucu `PassedAthleteService` (bilgisayarın atandığı noktalar) → heartbeat `passedAthletes` → Agent `AgentRuntime.Passed.cs` (diskte, deneme imzası) → Client mavi sayaç. Client ekranı dört eşit sayaç ve ölçeklenen üst bölüm. Kurulum eski Agent sürecini durdurur.

### Revizyon 98 (0.15.7): Reader çift port standardı

Önceki tek port alanı (`tcp_port`) kaynak koddan doğrulandığı üzere ham chip VERİ portudur (Revizyon 92 9999'u veri portu olarak reddeder); kontrol portu genel sabit 9999 idi. Geçiş 11 kontrol portunu ayrı tabloya (`ybt_reader_ports`) koyar; satırı olmayan reader 9999. Sunucu `dataPort` / `controlPort` gönderir; Agent `AssignedReader.ControlPort` ile saat ölçümünü reader'ın kendi kontrol portuna yapar, envanter revizyonu artınca yeni değeri alır; YBT.exe `EventRuntime.ControlPortFor` (merkezi envanter haritası) — yarış reader kaydı değişmez. Veri = kontrol portu her katmanda yapılandırma hatası.

### Revizyon 97 (0.15.6): Web Admin Uzaktan Yönetim

Sunucu `RemoteCommandService` (komut yaşam döngüsü: pending → delivered → running → succeeded / failed; timeout / cancelled) + `RemoteViewService` (bilgisayar kartları, sağlık, sayaçlar, turuncu) + `RemoteEndpoints`; depo `IAdminStore.CreateCommandAsync` / `GetCommandAsync` / `ListCommandsAsync` / `ListActiveCommandsAsync` / `UpdateCommandAsync(beklenen durum)` / `SaveDeviceHealthAsync` / `ListDeviceHealthAsync` (Postgres `PostgresAdminStore.Remote.cs`, bellek `MemoryAdminStore.Remote.cs`), geçiş 10. Heartbeat: `DeviceHello.Health` → `ybt_device_health`, yanıt `commands`. Agent `AgentRuntime.Commands.cs` (komut döngüsü, defter, sonuç kutusu, Client köprüsü), `MachineHealth.cs`, `AgentReaderManager.Remote.cs`, `LocalStore.LastReadsOf`. Client `ClientBridge.cs`, `--restarted`. YBT.exe `LiveSnapshotBuilder.StartReadyOf`. Web Admin `app.js` `remote()`.

### Revizyon 96 (0.15.5): Web Admin Canlı Veriler

Sunucu `LiveDataService` bağlamı (yarış, bilgisayarlar, reader'lar, durumlar, atamalar, noktalar, anlık görüntü; anlık görüntü revizyonuna göre önbellek) → `SummaryAsync` / `ReadsAsync` (ham: 1000'lik sayfalarla sunucuda durum süzgeci; geçerli: anlık görüntü geçişleri + `MatchReadsAsync`) / `DensityAsync` / `AlertsAsync` / `ExportAsync`. Depo `IAdminStore.QueryChipReadsAsync` / `AggregateChipReadsAsync` / `SaveDeviceTransferAsync` / `ListDeviceTransfersAsync` / `SaveLiveSnapshotAsync` / `GetLiveSnapshotAsync` (Postgres `PostgresAdminStore.Live.cs`, bellek `MemoryAdminStore.Live.cs`). Heartbeat `DeviceHello.Transfer` → `ybt_device_transfer`. YBT.exe `LiveSnapshot.cs`, `CentralRaceClient.Revision96.cs`, `MainViewModel.Revision96.cs`. Web Admin `app.js` `live()`.

### Revizyon 95 (0.15.4): Manuel Derece Girişi ve özellik koruma

`ManualEntryWindow` Gun Time referansında her satır için `DegreeBoxes` (mevcut tam saniye derece), `UserChanged` → `EventRuntime.PlanManualDegree` önizlemesi (`ManualDegreePlanner`; değiştirilen + otomatik yeniden hesaplanan satırlar turuncu çerçeve), Kaydet → `SaveManualDegree(ManualDegreeRequest(..., Origin))` (tek `AddManualEntries` işlemi). Mat Time referansı `SaveManualPasses` (eski yol). `ManualSheetRow.Name` rolden (START / FINISH), `PhysicalName` fiziksel nokta. `RaceEngine.SetSlotOverride` + `State.SlotOverrides`: ortak halıda yalnızca değiştirilen geçiş (eski zamana göre) yerine konur; `EventRuntime.ApplyCorrection` seçer. Özellik envanteri `YBT_FEATURES.md` + `docs/OZELLIK_DENETIM_RAPORU.md` + `REGRESSION_TESTS.md`, denetim `Revizyon95OzellikEnvanteriTests`. `ProgramVersion.SourceCommit` (AssemblyMetadata `YbtSourceCommit`, `derle.ps1 -p:YbtSourceCommit`).

### Revizyon 94 (0.15.3): veri portu hata türleri

`AgentReaderManager`: `DataPortProblem` (kontrol portu / geçersiz port → "Port yapılandırma hatası", bağlantı açılmaz), iç `ProbeTransport` (`TcpLineTransport` sarmalayıcı; `SocketError.ConnectionRefused` → `DataLinkFailure.Refused`, diğer soket hatası / zaman aşımı → `Unreachable`; son satır zamanı), `Entry.ConnectedSinceUtc` / `LastLineUtc`, `NoDataNotice`. Kartın ayrıntı satırı yapılandırma hatasında doğrudan neden. `EventRuntime.Connect` gerçek yarışta `IpicoControlProtocol.DefaultPort`'a bağlanmaz. Web Admin `app.js` reader tablosu 9999 etiketi. Docker `Revizyon92DockerTests` port düzeltme akışı.

### Revizyon 93 (0.15.2): ortak START / FINISH yuva metresi

`EventRuntime.SlotMetres(CourseLayoutSlot, metreler)` (Revision34): rol Start → 0, aksi halde parkur metresi (nokta kimliğiyle sözlük yalnızca Start dışı yuvalar için anlamlı). Kullananlar `RealSlotsOf` (Toplu Derece), `GetManualSheet` (Manuel Derece Girişi / Ekle, `ManualPassValidator` hız denetimi), `YbtAssistant.SlotsOf` (`GetCourseSlots` rolleri). `ManualEntryWindow` Start satırında "0 m". Testler `Revizyon93OrtakStartFinishDereceTests`.

### Revizyon 92 (0.15.1): saha chip okumalarının merkeze aktarımı

Sunucu: geçiş 8 `ybt_chip_reads` (seq, computer_id, agent_read_id, race_uid, point_uid, reader_uid, chip, reader_time, raw_line, received_utc, stored_utc; UNIQUE (reader_uid, raw_line); dizin race_uid, seq). `Admin/ChipReadService.cs` (`SaveAsync`: paket ≤ 1000, okuma doğrulaması — GUID yarış, ASCII chip ≤ 64, reader zamanı "yyyy-MM-dd HH:mm:ss.fff", denetim karakteri olmayan ham satır ≤ 512; reddedilen okuma nedeniyle döner; `ListAsync` sayfalı), `PostgresAdminStore.ChipReads.cs` (ON CONFLICT DO NOTHING). `InventoryService` 9999 veri portunu reddeder. Agent: `LocalStore` (`chip_read_attempt`, `transfer_state`, `PendingTransfer`, `MarkTransfer`, `Transfer`), `AgentReaderManager` (`ReadsStored` olayı, `DataPortProblem`), `AgentRuntime.Transfer.cs` (`TransferLoopAsync`: 500'lük paket, başarısızlıkta en çok 30 sn bekleme, okuma gelince uyanır; yalnızca Paired), `CentralDevice.SendReadsAsync`. Client `ClientMainWindow` gerçek sayaçlar + `client:server` + `client:lasttransfer`. YBT.exe `CentralRaceClient.Revision92.cs` (`FieldReadsAsync`), `EventRuntime.Revision92.cs` (`ApplyCentralReads`, `CentralReadsCursor`), `MainViewModel.Revision92.cs` (`FieldReadsTick`, 3 sn). Testler `Revizyon92Tests`, `Revizyon92AktarimTests`, `Revizyon92SahaOkumaTests`, Docker `Revizyon92DockerTests` (5i).

### Revizyon 91 (0.15.0): Web Servisleri ve merkezi sonuç veritabanı

Sunucu: geçiş 7 (`ybt_web_race_id_seq` START 1001; `ybt_web_races` (yarış başına tek satır, `web_id`, yayın, sonuç revizyonu, sayaçlar), `ybt_web_distances`, `ybt_web_points`, `ybt_web_athletes`, `ybt_web_splits`). `Admin/WebResultsService.cs` (doğrulama, `CountsOf`, `ListAsync`, `SetPublicationAsync` — sonuçsuz yarış 409, `PublicAsync` — il / ilçe / anahtar / sıra no / iç GUID yok, alt kimlikler yalnızca yarış içi kısım), `PostgresAdminStore.WebResults.cs` (eski revizyon yok sayılır; çocuk tablolar DELETE + COPY tek işlemde), `WebResultsEndpoints.cs`: `PUT /api/v1/races/{uid}/results` (races:write; yarış tanımı yoksa 404; gövdedeki ad / tarih etkin olmayan yarışın başlığını günceller), `GET /api/v1/web/races`, `POST /api/v1/web/races/{webId}/publication` (races:publish), anonim `GET /api/v1/public/races/{webId}` (yayında değilse 404) ve `GET /{webId}` (`wwwroot/sonuc.html|css|js`). YBT.exe: `Timing.App.WebResults` (`WebResultsBuilder.Build`: noktalar `GetCourseRows`, dereceler `CourseSplits`, kaynak `CourseManual` / aktif tahmin, durum `StatusOverride ?? Status`, sıralar yalnızca finişerde, doğrulama `DegreeReview`), `CentralRaceClient.Revision91.cs` (`SendResultsAsync`: 404'te önce `UploadAsync` tanım → yeniden dene; `NextRevision` tik tabanlı artan; `PublicLink`; `CheckPublicAsync` kimliksiz). `MainViewModel.Revision91.cs`, `WebServicesWindow` (+ `WebQrWindow`, QRCoder), Ayarlar `central:weburl` (`AppSettings.CentralWebBaseUrl`). Şema 17: `athletes.seq_no`, `middle_name` (`AthleteField.SeqNo` / `MiddleName`). Tanılama `--r91`.

### Revizyon 90 (0.14.9): Hatalı derece ve DQ sporcular

Motor (`RaceEngine.Derive`): mesafenin Finish okuması, sonrasında sporcu parkurundaki en az `ContinuationEvidence` (2) ara noktayı parkur sırasıyla ve artan zamanla (gerçek okumayla) geçtiyse finiş sayılmaz (`ContinuedAfter`; çok turlu mesafe ve elle geçiş hariç) → `AthleteResult.ContradictedFinishReads`. Ortak kural `Timing.Racing.CrossingValidity` (`Check`: NegativeTime / StartAfterFinish kesin geçersiz, OutOfOrder / ImpossibleSpeed şüpheli; `BuildModel`: sınır = 2 × sporcuların kendi medyan etap hızlarının %99,9 değeri, ≥ 50 sporcu; `MetreSuspects` = parkurda ardışık iki nokta arasında medyan hız > 1,8 × genel medyan → hız denetiminde kullanılmaz). Uygulama `Timing.App.Processing.DegreeReview.Run(rt)` (yuvalar `TrackingRaceData.PointsOf` resmi metreleriyle; yalnızca okur) → `RaceIntegrity` 13. / 7. aşama, `RaceAudit`, `TrackingRaceData.FromRuntime` (şüpheli yuva geçişe alınmaz, kesin geçersizde FINISH yok; `TrackAthlete.Review` / `UnderReview`; `TrackingRaceData.Review`). `Until` artık `Out` / `OutText`'i KORUR (kullanıcı kararı). `EventRuntime.TrackingSnapshot`: `StructureChanged` (sporcu durumu dahil) saniyelik sınırı beklemez (`_trackStructure`). Pencere bilgi satırında inceleme sayısı. Tanılama `--r90`.

### Revizyon 89 (0.14.8): Parkur Takibi tam ekran yayın görünümü

`CourseTrackingWindow.Broadcast.cs` (partial): `ToggleFullScreen` → `EnterBroadcast` pencere içeriğini (`Content`) yayın köküne (`track:broadcast` Grid: üst Viewbox 1920×150 — `track:b:wr` / `track:b:clock` / `track:b:race` / `track:b:estimate` / `track:b:simulation` / `track:b:cr`; parkur satırı; alt Viewbox 1920×250 — `track:b:cards` UniformGrid, `track:b:card:1..3`) çevirir; aynı `_canvas` ve `_replayBar` nesneleri taşınır (hesap zamanlayıcısı, `ReplayPlayer` kesilmez), `ExitBroadcast` geri koyar. Satırlar `Timing.App.Tracking.BroadcastLayout.Decide` (ölçek = min(genişlik / 1920, yükseklik·0,42 / 400); YILDIZ oranlı satırlar — sabit piksel yükseklik monitör / boyut değişince kökü eski boyutta tutuyordu). `CourseCanvas.Broadcast` (alt teknik yazı yok, etiketler alan içinde, çakışan etiket aynı şeritte sola kayar, en öndeki önce), `Scale` = `BroadcastLayout.LabelScale`. İmleç `IdleHide` 3 sn (`_idleTimer`), oynatma denetimi katmanı `track:b:controls`. Tanılama erişimi `IsBroadcast`, `BroadcastRoot`, `CursorHidden`, `BroadcastControlsVisible`, `SimulateMouseIdleForDiagnostics`, `ResetMouseForDiagnostics`, `ArrangeBroadcastForDiagnostics(w, h)`, `RestoreBroadcastLayoutForDiagnostics`, `CourseCanvas.LastLeaders` / `EndsScreen` / `FooterTextDrawn`. Tanılama `--r89`.

### Revizyon 88 (0.14.7): Parkur Takibi kesintisiz ilerleme

`LiveTracker.StateOf`: tavan artık sonraki geçişsiz nokta DEĞİL, `L − UnverifiedFinishGap` (5 m; gerçek FINISH yoksa); `expected` (son gerçek geçişten sonraki ilk nokta) yalnızca güvenilirlik / not için ("geçiş kaydı yok — konum tahmini"), gösterilen `NextPointName` tahmini konumun önündeki nokta; bitiş okuması (`Meters ≥ L`) yalnızca `Finished` ise kullanılır. `Compute`: `race.Meters ≤ 0` → konum yok, açıklayıcı ileti. `TrackingRaceData.FromRuntime`: Finish rolündeki geçiş yalnızca motor `Status == Finished` ise. `CourseTrackingWindow` işaretçi alt metni "bitiş doğrulanmadı".

### Revizyon 87 (0.14.6): Merkezi sunucu yönetim eşleştirmesi

Sunucu `Admin/ManagementPairing.cs`: `POST /api/v1/management/pair` (anonim, `X-YBT-Istek: 1`, HTTPS ya da `AllowDevelopmentHttp` + özel IP) → `AuthService.LoginAsync` (oturum hemen kapatılır; admin + parola değişimi gerekmeyen kullanıcı) → kurulum etiketli (`[kurulum <12 hex>]`) API anahtarı, kapsam `inventory:read races:write races:publish`; aynı kurulumun önceki anahtarı iptal (işlem kaydı `yonetim-eslestirme`, `yonetim-eslestirme-yenilendi`). `GET /api/v1/management/me` kapsamları döner. YBT.exe `CentralCredentials` (yuva `<url>#yonetim`; öncelik yönetim → eski envanter / gönderme yuvaları; `KindOf` Paired / Legacy / None; `TransportProblem`), `CentralManagementPairing.PairAsync` (kaydet → `/me` + snapshot doğrula → başarısızsa geri al, eski anahtarlar korunur → başarıda eski yuvalar silinir). `CentralPairDialog` (`pair:user`, `pair:password`; tanılamada `AutoAnswer`). Ayarlar `central:auth`, `central:pair`, `central:sync`. Tanılama `--r87`.

### Revizyon 86 (0.14.5): Geçmiş yarışları yeniden oynatma

`Timing.App.Tracking.ReplayPlayer` (WPF yok, veri yazmaz): `RangeFor(veri, mesafe)` = mesafenin resmi startı (grup startları dahil en erken) → son gerçek geçiş / FINISH + 1 dk; `Load` (saat START'ta, duraklatılmış), `Play` (sondaysa baştan), `Pause`, `Stop` (START'a), `Restart`, `SetSpeed` (1/2/5/10/20/50), `Seek(oran)` / `SeekTo`, `Advance(gerçek süre)` (tur başına en çok 2 sn × hız, sonda durur). `CourseTrackingWindow`: üst mod düğmeleri `track:mode:live` / `track:mode:history` (`SetMode`), üstte oynatma çubuğu (`track:source` açık yarış + `HistoryAnalysis.FindRaces` arşivleri → `LoadArchiveAsync`; `track:play|pause|stop|restart`, `track:timeline`, `track:speed`); hesap `full.Until(_player.Clock)`; kronometre oynatmada `Now − Player.From`. Eski `track:replay` / "Arşivden Yarış Seç…" penceresi kaldırıldı. Tanılama `--r86` (`--demo` ile).

### Revizyon 85 (0.14.4): Kontrol noktası dereceleri Gun Time referansına göre

`LapCalculator.Compute` başlangıcı her zaman resmi start (`origin = gun`; START yuvası `Between(gun, chipStart)`); `SplitBase.Mat` yalnızca saklı eski değer, hesapta yok sayılır (şema değişmedi). `DistanceEditorWindow` / `SetupWizardWindow` zaman referansı kutusu tek seçenekli ve pasif. Dışa aktarma ve Sporcu Detayı zaten `CourseSplits` (resmi starttan) kullanıyordu. Gerçek kopya testi `Revizyon85GercekYarisTests` (`YBT_R35_REAL`).

### Revizyon 84 (0.14.3): Fiziksel START düğmesi ve Yarışı Sıfırla

Fiziksel START: `Timing.Protocol.IpicoTimestamp.TryParse` (Elite manual 2.4 Ek A.2 Date-Time kaydı `ab..0a2c`, LRC; sondaki 2 bayt yorumlanmaz) → `EventRuntime.ApplyWrittenLine` yalnızca canlı bağlantıda `QueuePhysicalStart` → `HandlePhysicalStart` (sıra: reader, aynı basış `SamePressWindow` 3 sn, salt okunur / kesinleşmiş, `HasStartRole`, saat değişim penceresi `MarkClockChange`, tazelik `PhysicalStartFreshness` 10 sn, ortak ışık yeşil, hazır hedefler, hepsi hazır, deneme kesiminden sonra) → `StartTargets(…, timeSource)` (Revizyon 81/82 ile tek yol; Gun = reader zamanı). Olay `PhysicalStartReceived` → `MainViewModel.Revision84.cs`, `MainWindow.Revision84.cs`. Yarışı Sıfırla: `PreviewRaceReset` / `ResetRaces(ids, kullanıcı, parmak izi)` (güvenlik yedeği, deneme geçmişi meta `race_attempts_r84`, `RaceEngine.SetReadCutoff` — `At` kesimden önce biten geçişi sonuca katmaz, `GetCrossings` ham kalır; `SetGun(null)`, tahminler `SupersedeEstimates`, yeniden hazırlık), pencere `RaceResetDialog` / `RaceResetConfirm`. Merkezi `CentralPendingResets` (meta `central_resets_r84`) → `CentralRaceClient.ResetStartsAsync` → sunucu `RaceService.Revision84.cs` (`ResetOfficialStartsAsync`, `RaceDistanceDef.Attempt` / `StartHistory`, `IsStaleAttempt`) → görev `attempts` → Agent `RaceTask.Attempts`.

### Revizyon 83 (0.14.2): Canlı Parkur Takibi, konum tahmini ve rekor simülasyonu

Çekirdek `src/Timing.App/Tracking` (WPF yok): `TrackingRaceData.FromRuntime` motorun sonuçlarından salt okunur anlık görüntü (yalnızca gerçek reader geçişleri — `CourseManual` ve Start rolü dışarıda; FinishTime yalnızca Finished durumunda; DNS / DNF / DQ = Out) ve `Until(saat)` (oynatma kesiti, gelecek veri yok). `PacePredictor` dört yöntem (`PredictionMethod`), `PaceProfile` (51 noktalı zaman oranı eğrisi), `LiveTracker.Compute` (ilk üç, gerçek sıra ayrı, güven `TrackConfidence`, WR / CR `RecordRunner`, farklar, uyarılar). `HistoryAnalysis` (geçici kopya `CopyForAnalysis` + `EventRuntime.Open(FolderServices = false)`; `UniqueSources` içerik parmak izi `HistorySource.Content` ile kopyaları ayıklar; `ModelFor(metre, cinsiyet, dışlanan)` — `WithCopies` dışlananın kopyalarını da dışlar). `TrackingBacktest.Run` her yarışı dışarıda bırakarak (leave-one-race-out) yöntem başına MAE / en büyük hata / finiş hatası / ilk üç doğruluğu ölçer, `Best` en düşük MAE. `GpxCourse` / `GpxFit` (resmi metrelere oranlama), `RecordStore` (WR `parkur-takibi\rekorlar.json`, kaynak zorunlu; CR yarış meta `course_records_r83`). `TrackingHistoryService` arşiv klasörleri ve arka plan analizi. `EventRuntime.Revision83.cs`: `TrackingSnapshot` (sonuç / yapı / reader olaylarıyla sürüm, en çok saniyede bir yeniden kurulur), GPX (`Import\GPX`, meta `gpx_r83_<id>`), CR kayıtları; meta okumaları bellekte. Arayüz: `CourseTrackingWindow` (OpsWindow, 250 ms tur, hesap `Task.Run`), `CourseCanvas` (OnRender, şerit etiketleri), `RecordSettingsDialog`. Tanılama `--r83` (`--demo` ile). `EventDatabase.OpenConnection` hata yolunda bağlantıyı kapatır (bozuk dosya kilitli kalıyordu).

### Revizyon 82 (0.14.1): Mesafe seçimli YARIŞ START

Mesafeler panelinde kart başına START seçim kutusu (`MainWindow.Revision82.cs`, `Rows.Revision82.cs`; `RaceCard` partial) ve üst araç çubuğunda `RaceStartButton`. Hazırlık artık HEDEF başına (`StartPrepTarget` eşitliği RaceId + GroupId; `StartPrepEntry.ReaderId` 0 = panel) — reader kartı START'ı (Revizyon 81) ve YARIŞ START aynı `StartTargets` yolundan yazar. `GetStartReadiness`: hedefin her mesafesinde Start yuvası noktasında (yoksa Finish) en az bir YEŞİL reader. `GiveRaceStart`: seçililerden biri hazır değilse hiçbir şey yazılmaz; hepsine aynı `StartClockNow`. Kartta grup satırları yalnızca mesafeye özgü gruplar ve ≥2 grup (`GroupTargetsOf`). Merkezi bildirim `MainViewModel.Revision82.cs` → `CentralRaceClient.OfficialStartsAsync` → sunucu `RaceService.Revision82.cs` (`RecordOfficialStartsAsync`; `RaceDistanceDef.GroupStarts`, kayıtlı start değişmez, `KeepOfficialStarts` yeniden yayımlamada) → görev `officialStarts` → Agent `RaceTask.OfficialStarts`.

### Revizyon 81 (0.14.0): START / FINISH reader'ında manuel start hazırlığı

START görevi olan reader'ın (motor parkur yuvasında Start rolü: ayrı Start ya da ortak Start / Finish halısı) ortak sağ tık menüsünde "Start Vermeye Hazır" / "Start Hazırlığını İptal Et". Servis `EventRuntime.Revision81.cs`: hazırlık yalnızca bellekte (`StartPrep`), yalnızca ortak ışık YEŞİL iken (`StartPrepBlocker`); hedefler = noktada resmi startı olmayan mesafeler ve grupları (`StartPrepCandidates`). `GiveStart` saati basıldığı anda referans (NTP) saatinden alır (`StartClockNow`), ışığı yeniden denetler, yalnızca startı verilmemiş hedeflere `SetGun` / `SetGroupGun` yazar (merkezi bildirim mevcut `OfficialStartRunning` yolu). Kart `MainWindow.Revision81.cs`: turuncu + "START BEKLENİYOR" + büyük START; siyah / kırmızıda START pasif. Simülasyonda ışık yalnızca tanılama için `StartPrepLightOverride` ile verilebilir (gerçek yarışta yok sayılır).

### Revizyon 80 (0.13.9): Geri Al işlemine onay penceresi

YBT'deki bütün geri alma yolları (ana ekran Geri Al + Ctrl+Z, Manuel Derece Girişi, Toplu Derece, YBT Asistan düğmesi ve "geri al" komutu) ortak `UndoConfirm` akışından geçer: `EventRuntime.PreviewNextUndo` / `PreviewPassUndo` (yalnızca okur: açıklama, zaman, sporcu, şu anki / önceki değer, sayılar, otomatik yeniden hesaplanan ara dereceler, engel, parmak izi) → koyu temalı `UndoConfirmDialog` ("Evet, Geri Al" / "Vazgeç"; Vazgeç varsayılan, ESC / kapatma = Vazgeç) → `ConfirmUndo` (önizleme yeniden kurulur; parmak izi değiştiyse yazılmaz, güncel önizleme yeniden sorulur). Geri alma mantığı ve ham okumalar değişmedi; e-posta / telefon değeri gösterilmez.

### Revizyon 79 (0.13.8): Tüm Reader Dashboard

Reader Yönetimi → "Tüm Reader Dashboard" (`ReaderWallWindow`, `OpsWindows.ShowReaderWall`): yarıştaki bütün reader'lar kart olarak, sayı yapılandırmadan, pencereye göre yerleşim (`ReaderCardLayout`), tam ekran. Veri `EventRuntime.GetReaderDashboard` (salt okunur; mevcut sayaçlar, ortak ışık, saat ölçümü; yeni bağlantı / komut / veritabanı sorgusu yok; son 1 dakika `ReaderRateTracker`). Kaynağı olmayan bilgi "—" (chip aktarımı yok; Agent reader sayacı / saati bu bilgisayara gelmez). Dosya kaynakları canlı kart değildir. Çift tıklama tekil Reader Dashboard; Zamanı Eşitle yalnızca kırmızı + bu bilgisayar bağlı + NTP + `ClockChangeBlocker` yok.

### Revizyon 78 (0.13.7): Tüm manuel derecelerin düzenlenebilmesi

Manuel Derece Ekle'de START, ara noktalar ve FINISH'in hepsi (chip dahil) Saat : Dakika : Saniye ile değiştirilebilir. START / FINISH ya da elle değiştirilen ara nokta sabit referanstır; aradaki dereceler eski etap oranları korunarak yeniden hesaplanır (turuncu), eski dağılım yoksa mesafeye orantılı. Mevcut ölçümün yerine geçen değer ayrı yetkili düzeltme kaydıdır (ham chip okuması değişmez; otomatik olanlar `ManualInputMode.Recalculated`); tek atomik işlem, tek Geri Al. Çok turlu mesafe ve ortak halının START / FINISH ölçümü kilitli kalır.

### Revizyon 77 (0.13.6): StartList e-posta / telefon aktarım hatası

Eski program yarışlarında sporcu dosyasının Email / Phone alanları okunmuyordu. Mevcut yarışlarda eksik e-posta / telefon açılışta bir kez yarış klasöründeki kaynaklardan (Import'taki StartList kopyaları, eski programın özgün sporcu dosyası) göğüs no + ad doğrulamasıyla tamamlanır; yalnızca boş alan, önce yedek, biçimsiz değer yazılmaz. Derece / sıralama / chip değişmez.

### Revizyon 76 (0.13.5): Standart manuel derece giriş bileşeni

Manuel derece girilen bütün ekranlarda ortak WPF bileşeni `DegreeBoxes`: Saat / Dakika / Saniye kutuları (salise ve mutlak saat istenmez, varsayılan 0, saat 24'ü aşabilir, harf / eksi engelli, TAB). Manuel derecenin kesirli saniyesi 0; chip okumalarının ve hesaplanan ara geçişlerin hassasiyeti korunur. Kalıcı kural CLAUDE.md'de.

### Revizyon 75 (0.13.4): Evrensel manuel derece giriş standardı

Operatör manuel yarış derecesini günün saati olarak değil, resmi yarış / grup startından geçen süre olarak girer (`SS:dd:ss[.fff]`, `Timing.Racing.RaceDegree`). Varsayılan referans Gun Time, Mat Time ayrı seçilir. Mutlak geçiş zamanı resmi start + derece; resmi start yoksa giriş reddedilir. Kapsam: Manuel Derece Girişi, Düzelt, Manuel Derece Ekle (START varsayılanı 00:00:00), Toplu Derece arıza aralığı, Asistan kesinti aralığı, Sporcu penceresi derece sütunu. Reader / NTP saatleri, resmi Gun Start ve süre ayarları kapsam dışı. Kalıcı kural CLAUDE.md'de.

### Revizyon 74 (0.13.3): Sporcu bilgileri, Manuel Derece Ekle, Geri Al

Sporcu kaydında e-posta, telefon, şehir, ilçe ve StartList ek sütunları (kişisel veri; çıktılara / sunucuya gitmez). Ülke yalnızca yarışın StartList değerlerinden aranabilir listeden. Manuel Derece Ekle START / FINISH'ten eksik ara noktaları metre oranıyla tahmin eder (tahmin sonuca girmez). Geri Al geçmişi yarış veritabanında (`undo_history`), yalnızca ilgili işlemi tersine çevirir. Şema 16.

### Revizyon 73 (0.13.2): Yarışı Sunucuya Gönder

YBT.exe yarış yapılandırmasını (kişisel sporcu verisi olmadan) `races:publish` anahtarıyla gönderir; sunucu ön kontrolden geçen yarışı etkinleştirip her bilgisayara yalnızca kendi görevini heartbeat yanıtıyla verir; Agent diske kaydedince onaylar. Yerel zamanlama sunucudan bağımsızdır. Ayrıntı CHANGELOG / CLAUDE.md.

### Revizyon 72 (0.13.1): YBT Client "Cihazı Eşleştir" düğmesi

Eşleştirilmemiş Client'ta tek düğme; mevcut `SetupWizardWindow` eşleştirme adımını açar (`GoToPairing`). Başarıda pencere kapanır.

### Revizyon 71 (0.13.0): Client sadeleştirme, merkezi yarış yönetimi, reader renk standardı

Reader durumu bütün uygulamalarda üç renk: siyah (bağlı değil), kırmızı (bağlı, saati doğrulanmadı), yeşil (bağlı, saati doğrulandı) — karar `src/Timing.Clock`. Yarış YBT.exe'den merkeze aktarılır; saha görevi yalnızca Web Admin'de yöneticinin etkinleştirip atamasıyla değişir. Agent reader'lara kendiliğinden bağlanır, okumaları yerelde tutar. Okumaların merkeze aktarımı yoktur.

### Revizyon 70 (0.12.9): Güvenli cihaz eşleştirme ve canlı bağlantı takibi

- Web Admin bilgisayar başına tek kullanımlık 10 dk kod üretir; YBT Client (sihirbaz 3. adım / Cihazı Eşleştir) kodla eşleşir, Agent cihaz anahtarını DPAPI ile saklar, 10 sn'de bir heartbeat gönderir. Web Admin ve YBT.exe Envanter Çevrimiçi / Çevrimdışı (30 sn) / Henüz eşleştirilmemiş gösterir; atanmış reader'lar Client'ta "Bağlantı doğrulanmadı". Eşleştirmeyi Kaldır anahtarı iptal eder. Docker LAN testi `docker\YBT-YerelAg.ps1` (güvenlik duvarı kullanıcıda). SPOR-COM1'de doğrulanmadı.

### Revizyon 69 (0.12.8): Client yükseltme hatası tanılaması

- 0.12.3 → 0.12.6 / 0.12.8 yükseltmesi bu bilgisayarda başarılı; SPOR-COM1'deki başarısızlık o bilgisayara özgü. Setup artık başlatma hatasında Windows kodlarını, doğrudan çalıştırmayı, Code Integrity / SCM / .NET kayıtlarını ve Agent kaydını `kurulum-tanilama-*.txt`'ye yazar ve nedeni sınıflandırır (sertifika güveni ayrı).

### Revizyon 68 (0.12.7): Sade Zamanı Eşitle penceresi

- Yalnızca Reader Saati / NTP Saati büyük kutuları ve Eşitle (ek onay yok); başarı pencerede tek satır, hata ayrı kısa pencerede, teknik ayrıntılar günlükte. Ölçüm / eşitleme iş mantığı değişmedi.

### Revizyon 67 (0.12.6): Kurum içi kod imzalama

- Kendinden imzalı YBT sertifikası (RSA 3072, SHA-256, anahtar dışa aktarılamaz) ile bütün YBT dosyaları ve Setup her sürümde otomatik imzalanır; kalite kapısı doğrular. Teslim `C:\YBT-Client-Deploy`. Windows'un güvenmesi bilgi işlem biriminin `.cer` dağıtımına bağlı; **SAC açık bilgisayarda engel beklenir, SPOR-COM1'de doğrulanmadı.**

## Önceki sürüm durumu (v0.12.5)

### Revizyon 66 (0.12.5): YBT Agent Smart App Control engeli

- Neden: paket imzasız + imzasız `e_sqlite3.dll` geçici klasöre çıkarılıp yükleniyordu. DLL'ler artık program klasöründe; Agent başlamazsa kurulum başarısız + CodeIntegrity engeli gösterilir. **Sertifika yok → SAC açık bilgisayarda engel sürer.** Azure Artifact Signing Türkiye için uygun değil; OV sertifika önerildi. Client geliştirmesi bu çözülmeden ilerlemez (kullanıcı kuralı).

### (v0.12.4)

### Revizyon 65 (0.12.4): IPICO hızlı ve yüksek hassasiyetli zaman eşitleme

- `Timing.App.ReaderClockSync` (`ReaderClockProbeSession`, `ReaderClockSynchronizer`), `EventRuntime.Revision65.cs` (reader başına kalıcı kontrol bağlantısı, help önbelleği, öğrenilen setdate gecikmesi, paralel en çok 4), `ReferenceTimeline` / `RefreshPreciseAsync`. Gerçek cihaz ölçümü: ölçüm süresi 4,4 sn → 1,1–2,9 sn; belirsizlik alt sınırı ~±21 ms (reader komut işleme ~42 ms). Gerçek cihaz eşitleme karşılaştırması kullanıcı onayı bekliyor.
- Bilgisayar sesli bildirimi kaldırıldı (kullanıcı kararı); reader buzzer komutu belgelenmemiş → ses yok.

### (v0.12.3)

### Revizyon 64 (0.12.3): Windows güvenlik uyumluluğu ve kod imzalama altyapısı

- YBT-Client-Setup.exe başka saha bilgisayarında Windows Güvenliği tarafından engellendi. Bu bilgisayarda engel yeniden üretilemedi (SAC kapalı, kayıt yok); neden saha raporuyla (`saha-guvenlik-tanilama.ps1`) belirlenecek. Olası neden: imzasız, itibarı olmayan paket + Smart App Control / SmartScreen.
- Kurulum %TEMP%'e dosya açmıyor / oradan çalıştırmıyor; yük SHA-256 doğrulaması. İmzalama altyapısı `tools\imza.ps1` hazır, sertifika YOK. `docs/GUVENLIK_UYUMLULUGU.md`.

## Önceki sürüm durumu (v0.12.2)

### Revizyon 63 (0.12.2): IPICO reader saatini doğrudan okuma ve gerçek Zamanı Eşitle

- `Timing.Reader.IpicoControl` (protokol + istemci, yalnızca help / getdate / setdate), `Timing.App.ReaderClockProbe` (saniye geçişi aralık ölçümü, salt okunur cihaz denemesi), `EventRuntime.Revision63.cs` (`MeasureReaderClockAsync`, `SyncReaderClockAsync`, `ClockChangeBlocker`, meta `reader_clock_operations_r63`).
- Kaynak: IPICO Elite Reader User Manual 2.4 s. 42–44. IP-X Get/Set-Date belgelenmemiş → yok. Reader'ın saat dilimi varsayılmaz (korunur).
- Eşitleme sesli bildirimi: IPICO'da uzaktan buzzer komutu belgelenmemiş → bilgisayardan iki kısa bip (ayar "Zaman eşitlemesinde sesli bildirim", varsayılan açık).
- Gerçek reader (172.29.7.7) bu revizyonda erişilemezdi; doğrulama sahte kontrol sunucusuyla. Gerçek cihaz testi `YBT.exe --ipico-saat <ip> <klasör>` (salt okunur) ile bekliyor.

## Önceki sürüm durumu (v0.12.1)

### Revizyon 62 (0.12.0): YBT Client, YBT Agent ve Windows kurulum paketi

- Yeni projeler: `src/YBT.Agent.Core` (kimlik, yapılandırma, adres kuralı, sağlık denetimi, SQLite temeli, IPC, servis yönetimi / barındırma P/Invoke, ACL, DPAPI), `src/YBT.Agent` (servis / konsol giriş noktası), `src/YBT.Client` (WPF; Desktop'ın `Theme`, `GridLook`, `WindowFrame`, `UiTree`, `AppIcon`, `Styles.xaml` dosyalarını bağlantıyla kullanır), `src/YBT.Client.Setup` (kurucu), `tests/Agent.Tests`. Sürüm `src/YbtClientVersion.targets` ile Timing.Desktop.csproj'tan.
- Agent servisi `YBTAgent` LocalService + servis SID; veri `C:\ProgramData\YBT\Agent`; Agent ID rastgele GUID + MachineGuid özeti (klon şüphesi); IPC `YBT.Agent.v1` (yönetim işlemi yalnızca yükseltilmiş yönetici).
- Client yalnızca Agent'tan (IPC) ve Hizmet Denetim Yöneticisi'nden okur; Client'ta parola / anahtar yok. Geliştirilmemiş alanlar "Henüz geliştirilmedi".
- Kurulum paketi imzasız; kaldırma veriyi korur. Gerçek kurulum testi yalıtılmış `YBTAgentTest` ile yapıldı; temiz Windows, yeniden başlatma ve fiziksel saha testi yapılmadı.
- 0.12.1 (ek talimat): masaüstü ve Başlat menüsü "YBT Client" kısayolu bütün kullanıcılar için (özgün logo, doğrudan YBT.Client.exe), kurulum sonunda Client oturum kullanıcısı olarak açılır, güncellemede kısayol korunur / mükerrer temizlenir, kaldırmada silinir; Client açıkken güncellemedeki dosya kilidi düzeltildi.
- YBT.exe'nin "Agent ID (bu kurulum)" satırı "YBT.exe kurulum kimliği" oldu (cihaz Agent ID'si Client / Agent'ta).

## Önceki sürüm durumu (v0.11.9)

### Revizyon 61 (0.11.9): Merkezi envanter ekranı ve senkronizasyon düzeltmesi

- Kök neden: Ayarlar senkronizasyonu kaydedilmemiş adresle, sihirbaz kayıtlı (boş) adresle çalışıyordu; açık sihirbaz senkronizasyondan sonra yenilenmiyordu. Sunucu / ETag / önbellek doğruydu.
- Düzeltme: `MainViewModel.CommitCentralServerUrl` (adres hemen kaydedilir), `MainViewModel.Revision61.cs` (`CentralInventoryUpdated`, `CentralStateChanged`; içerik özeti / revizyon değişince), `SetupWizardWindow.OnCentralInventoryUpdated`, `InventoryWindow` (üst menü Envanter; salt okunur). `CentralSyncState.Light` (yeşil / turuncu / kırmızı / gri), `Revision`, `ContentSha256`.
- Yarış atamaları ve reader bağlantıları merkezi değişiklikten etkilenmez; zamanlama sunucudan bağımsız.

## Önceki sürüm durumu (v0.11.8)

### Revizyon 60 (0.11.8): Merkezi bilgisayar ve reader envanteri senkronizasyonu

- YBT.exe: `Timing.Storage.CentralSecretStore` (API anahtarı Windows DPAPI, sunucuya özel), `Timing.Storage.CentralInventoryCache` (sunucuya özel atomik önbellek, `%LOCALAPPDATA%\YBT\merkezi-envanter`), `Timing.App.CentralInventorySync` (tek istek, ETag / 304, başarısızlıkta önbellek korunur), `DeviceInventory.WithCentral` (birleşik seçim görünümü, `merkezi:<GUID>` anahtarları), `MainViewModel.Revision60.cs` (açılış / otomatik / yeni yarış öncesi), Ayarlar → Merkezi Sunucu, sihirbaz bilgisayar / reader seçimi.
- Yarış: merkezi reader `DeviceId = merkezi:<GUID>`, bilgisayar kimliği meta `central_computer_uids`; seçilen değerler yarışta sabit.
- Sunucu: reader IP çakışması bilgisayar başına; Docker'da saat denetimi container'ı tanır.
- Merkezi sunucu isteğe bağlı; zamanlama ondan bağımsız. Agent / canlı aktarım yok.

## Önceki sürüm durumu (v0.11.7)

### Revizyon 59 (0.11.7): Docker tabanlı YBT sunucu altyapısı

- Sunucu geliştirme / testinin standart ortamı Docker Desktop: `docker/compose.yaml` (PostgreSQL 18, YBT.Server, Nginx), `docker/ybt-server.Dockerfile`, `docker/nginx/ybt.conf`, `docker/postgres/init/10-ybt-app.sh`, yönetim betikleri `docker/YBT-*.ps1`, gerçek entegrasyon testleri `tools/docker-testleri.ps1`. Projeler `ybt-dev` (127.0.0.1:8088) ve `ybt-test` (8089); veri `%LOCALAPPDATA%\YBT\docker\<proje>`.
- YBT.Server container modu (`ServerSecurity.IsContainerMode`, `ProxySettings`, `HealthProbe`); `--parola-stdin` (BOM atılır), parola kuralı görünmez karakterleri reddeder; cihaz silme (`DELETE /api/v1/computers|readers/{id}`, yalnızca bağlanmamış cihaz).
- YBT.exe `AppSettings.CentralServerUrl` + `Timing.App.CentralServer` (salt okunur `/health/ready` denetimi). Zamanlama sunucudan bağımsız.
- Ubuntu sunucusuna dokunulmadı; geçiş planı `docs/DOCKER_UBUNTU_GECIS_PLANI.md` ve `docker/compose.uretim.yaml` (uygulanmadı).

## Önceki sürüm durumu (v0.11.6)

### Revizyon 58 (0.11.6): YBT Web Admin ve merkezi cihaz envanteri

- Web Admin `src/YBT.Server` içinde: `Admin/` (modeller, `IAdminStore` → `PostgresAdminStore`, `AuthService`, `InventoryService`, `ApiKeyService`, `SessionAuthHandler` kimlik doğrulama şeması + ilkeler Oturum / Okuma / Yonetici / EnvanterOkuma, `AdminEndpoints` `/api/v1/...`, `AdminCli`), `Database/Migrations.cs` (v1 kullanıcı / oturum / işlem kaydı / meta, v2 bilgisayar / reader + PC01–PC20, Reader01–Reader20, v3 API anahtarları), `Diagnostics/SystemMetrics.cs` (/proc), `wwwroot/` gömülü sayfalar.
- Güvenlik: varsayılan parola yok (`--yonetici-olustur` / `--parola-sifirla` CLI, `deploy/yonetici-olustur.sh`), PBKDF2-SHA256 600k, oturum belirteci özeti, 60 dk / 12 sa, 5 hata → 15 dk kilit, CSRF başlık + Origin, CSP, işlem kaydı değişiklikle aynı işlemde.
- Bağlantı durumu / saat eşitlemesi / son bağlantı alanları cihazlar sunucuya bağlanana kadar "Bilinmiyor" (uydurulmaz). Windows YBT sunucuya bağlanmaz; yerel `DeviceInventory` ve çevrimdışı mantık değişmedi.
- Kurulum: `guncelle.sh` (pg_dump yedeği, `/opt/ybt-server.onceki`, otomatik geri dönüş), `geri-al.sh`. Testler `tests/Server.Tests/WebAdminTests.cs` (`MemoryAdminStore`, `ManualTime`).

## Önceki sürüm durumu (v0.11.5)

### Revizyon 57 (0.11.5): Noktalar ve geçiş süreleri tablo düzeni

- Sonuç tablosunda tek "NOKTALAR VE GEÇİŞ SÜRELERİ" sütunu (`ColumnDef.PassesKey`). Başlık `PassesHeader` (ana başlık + nokta kutucukları), hücre kutucukları `MainWindow.PassBoxTemplate` (sabit genişlik `PassBoxWidth`, köşeli, ince çerçeve).
- Düzen kararı `Timing.App.PassColumnLayout.Decide`: seçili mesafe → o parkur; görünen mesafelerin nokta dizileri farklıysa mesafe grupları (`PassGroupDescription`, girintisiz grup kabı, `IsVirtualizingWhenGrouping`). Gruplu görünümde sütun başlığı en üstteki grubun noktaları (`UpdateStickyPassHeader`).
- Nokta adları `PassColumnLayout.SlotName` (ortak halıda Start yuvası "Start"); değerler `AthleteRow.Passes` (değişmedi). Hesap / dışa aktarma değişmedi.
- Tanılama `--r57` (`--demo` ile; kalite kapısı arayüz aşamasında).

### Revizyon 56 (0.11.4): YBT merkezi sunucu altyapısı

- `src/YBT.Server` (ASP.NET Core 10, `Microsoft.NET.Sdk.Web`, Npgsql 10.0.4; Timing.* başvurusu YOK). `ServerHost.Build(args, configure)` — uç noktalar `/health/live`, `/health/ready`, `/health`, `/api/v1/server/info`, `/api/v1/time`.
- `Configuration/ServerSecurity` (yalnızca döngü adresi; `HTTP_PORTS` ve Kestrel uç noktaları da denetlenir), `Database/DatabaseSettings` (parola: LoadCredential / PasswordFile; JSON'da parola reddi; yalnızca yerel PostgreSQL; maskeli açıklama), `Database/DatabaseProbe` (salt okuma sorgusu), `Diagnostics/ServerClock` (çalışma süresi, `timedatectl` NTP durumu), `Logging/FileLoggerProvider`.
- Sürüm `Timing.Desktop.csproj`'tan derlemede okunur (`YbtServerVersion` hedefi). Paket `tools\sunucu-paketle.ps1` → `dist\YBT.Server-linux-x64.tar.gz`; kurulum `deploy/kur.sh`, `ybt-server.service`, `KURULUM.md`.
- Sunucu sohbet / depo bilgisi: sunucu IP'si ve parola depoya yazılmaz.

### Önceki: v0.11.3

### Revizyon 55 (0.11.3): Ortak Start / Finish ve reader gösterim düzeni

- `EventRuntime.Revision55.cs` (yalnızca okur): `StartFinishRacesAt` / `IsStartFinishPoint` (motor `GetCourseSlots`'ta aynı nokta hem Start hem Finish), `PointRoleName` ("Start / Finish"), `IsMainMachineDevice` / `ComputerDisplayName` (gerçek bilgisayar; uzak Finish saha bilgisayarı), `GetPointLight`.
- `GetReaderGroups` Finish satır adı `PointRoleName`; `ReaderManagerRow` ortak noktada bütün mesafeler; `OpsStatus.ComputerLabel` cihazın bilgisayarına göre. `CardReaders` yalnızca ana makine cihazları. `GetRaceLinkStatus` → `ClockUnverified` (turuncu); sol panel nokta simgesi `GetPointLight`.

### Önceki: v0.11.2

### Revizyon 54 (0.11.2): Doğrudan reader bağlantısı, reader kartları, zaman senkronizasyonu

- `EventRuntime.Revision54.cs`: `IsMainDirectPoint` (ortak halının ana Finish'i, başka bilgisayar / reader yok → sihirbaz cihaz sormaz, `PointDevices.MainDirect`), `AddDirectReader` (aynı IP:port yeniden kullanılır), `GetReaderLight` (Kırmızı / Turuncu / Yeşil), `GetReaderClock` + `ReaderClockMath` (reader − PC + PC − referans + dilim farkı; dilim 15 dk katı, belirsizlik RTT/2 + 10 ms), `RemoveReaderFromRaceAsync` (okumalı reader pasif + meta `readers_removed_r54`), `ReaderCommands` (Temizle / saat ayarı doğrulanmadı → komut yok, günlük "UYGULANMADI"), `GetReaderDetails`.
- `ReferenceClock.cs`: SNTP (`SntpTimeSource`, yanıt doğrulaması), 30 dk geçerlilik, RTT > 1 sn red. `MainViewModel.Revision54.cs` yalnızca gerçek yarışta arka planda ölçer.
- Arayüz `MainWindow.Revision54.cs`: Reader Ekle, kartlar, sağ tık menüsü, Ayarlar / Temizle / Zamanı Eşitle / Sil pencereleri. Ayarlar: `ClockToleranceMs`, `ReferenceTimeServers`.
- `RaceEngine.CountAthletesAtCourse`: ortak halıda Start ayrı sayılır (sol panel).

### Önceki: v0.11.1

### Revizyon 53 (0.11.1): Ortak Start / Finish'te eksik Start satırı

- `EventRuntime.GetCourseRows(raceId)` → `CourseRow(Point, Role, DistanceM, SharedMat)`: motorun `GetCourseSlots`'u ile aynı sıra; ortak halıda ilk satır Start (Finish noktası, 0 m, `SharedMat`). `SharedStartOf(raceId)`.
- `DistanceEditorWindow`: `DistancePointRow.IsSharedMat` satırı kilitli, `Remove` reddeder, `BuildItems` atlar (ayrı nokta kaydı yok). Sihirbaz parkur metni aynı satırlardan.
- Açılış `AuditSharedCourses` (yalnızca denetler, günlüğe yazar). Testler `Revizyon53OrtakStartSatiriTests`, `Revizyon52GercekYarisTests` genişletildi, `--r50` 23 [OK].

### Önceki: v0.11.0

### Revizyon 52 (0.11.0): Ortak Start / Finish'te mükerrer cihaz ataması

- Kök neden: Revizyon 50'de işaretten sonra Mesafe Düzenle "Start Ekle" her mesafeye ayrı Start yazabiliyordu.
- Kural: `EventRuntime.ForbidsSeparateStart(race)` (Shared ve eski program yarışı değil) → `SaveCourse` reddeder, `ValidateDistanceCourse` hata verir (`SharedStartError`), `DistanceEditorWindow` "Start Ekle" kapalı.
- Açılış: `NormalizeSharedStarts` (`EventRuntime.Open`, Reprocess'ten önce) ayrı Start'ı yalnızca parkurdan çıkarır; geçiş varsa dokunmaz; yedek ve günlük.
- Sihirbaz: mesafe kutusunda ortak nokta yalnızca bilgi satırı (`SharedRefLines`); sayaçlar yalnızca bağımsız noktalardan; tanılama erişimi `PointCardIds`.
- Testler `Revizyon52OrtakStartTekrarTests`, `Revizyon52GercekYarisTests` (VeriGuvenligi), `--r50` genişletildi.

### Revizyon 50 (0.10.9): Ortak Start / Finish ve otomatik cihaz ataması

- Mesafe başına "Start / Finish Aynı Yer" = `Race.Layout` (`StartFinishLayout.Shared`, YBT.db `races`; şema değişmedi). Servis `EventRuntime.Revision50.cs`:
  - `SetSharedStartFinish(raceId, bool)`: ayrı Start yalnızca o parkurdan çıkar; o Start'ta bu mesafenin geçişi varsa red; ana Finish'te cihaz yoksa Ana Makine bağlanır.
  - `GetSharedStartFinishGroups()`: Finish PointId'sine göre gruplar; yalnızca Finish olarak kullananlar `FinishOnly`.
- Motor:
  - `RaceEngine.SharedMatIndex`: ortak halıda parkurda ayrı Start yoksa Start yuvası = mesafenin Finish noktası (`GetCourseSlots`, `courseHasStart`).
  - Start / finish ayrımı mevcut `StartOf` kuralı (Revizyon 36). Eski program yarışlarında parkurda ayrı Start olduğundan davranış aynı.
  - Aynı nokta iki yuvada görünebilir: tüketiciler noktaya değil yuva sırası / rolüne bakmalı (`ManualInput.Slot`, Spiker rol haritasında Finish öncelikli, `RaceAudit` rolü).
- Sihirbaz:
  - Mesafeler tablosunda onay kutusu sütunu (`SetupWizardWindow.SharedColumnHeader`).
  - Reader adımında grup başına tek kart: `PointBox(..., group)`; mesafe kutularında yalnızca yönlendirme satırı.
  - Ortak halıda Min Lap yoksa `DistanceSetupProblem` engeller.
- Tanılama `--r50` (`--demo` OLMADAN). Doğrulanmadı: gerçek fare, gerçek reader ve gerçek ortak halı verisi.

### Revizyon 49 (0.10.8): Genel denetim, mimari güçlendirme, kalite kapısı

- Yeni özellik yok. Denetimde doğrulanan hatalar düzeltildi, her birine eski kodda başarısız olan regresyon testi yazıldı (ayrıntı CHANGELOG / TEST_REPORT T-066).
- Ortak servisler: `Timing.Desktop.UiTree` (görsel / mantıksal ağaç), `Timing.Storage.RaceLock` (yarış kilidi), `EventDatabase.NextId` (başvuru güvenli Id), `EventRuntime.SafetyBackup` + `BackupManager.Prune(protect:)`, `EventRuntime.PlanConnectAll`, canlı kayıt `TryAppendReads` / `ApplyWrittenBatch`, `AppSettings.LoadProblem`.
- Kalıcı kurallar otomasyonda: `TreatWarningsAsErrors`, `Revizyon49MimariKurallarTests`, `derle.ps1` kalite kapısı (9 aşama; başarısızsa `dist` değişmez), `tools\arayuz-testleri.ps1` (12 WPF tanılaması), test kategorileri `VeriGuvenligi` / `StatikAnaliz`.
- Doğrulanmadı: gerçek fareyle tıklama (olaylar WPF yönlendirmesiyle), gerçek reader / ağ kesintisi, gerçek elektrik kesintisi, başka bilgisayar.

### Revizyon 47 (0.10.7): Özel pencere başlığı

- `Timing.Desktop.WindowFrame`: `Apply(Window)` — `WindowChrome` (CaptionHeight 34, GlassFrame 0, ResizeBorder yalnızca boyutlandırılabilir pencerede) + ortak `ControlTemplate` (XamlReader; parçalar PART_Root / PART_TitleBar / PART_Title / PART_Min / PART_Max / PART_Close, düğmeler `WindowChrome.IsHitTestVisibleInChrome`). Düğme görünürlüğü `ResizeMode`'dan (NoResize → yalnızca Kapat; CanMinimize → Küçült + Kapat). `WindowStyle` None (tam ekran) → başlık gizli, pay 0. Ekranı kaplarken `PART_Root.Padding` = pencerenin monitör çalışma alanından taşan kısmı (Win32 `GetWindowRect` + `GetMonitorInfo`, `ScreenFit.MaximizedOverflow`), CaptionHeight buna göre. Renk `Colorize`: zemin parlaklığına göre (pencereye özel kod yok). Açılışta `FitOnScreen` (`ScreenFit.Fit`, en çok örtüşen çalışma alanı). `WindowStyle` / `ResizeMode` / `Background` değişimleri izlenir, pencere kapanınca bırakılır.
- Uygulama: `FormDialog`, `ToolWindow`, `OpsWindow`, `SettingsWindow`, `OperationProgressWindow` kurucularının sonunda ve `MainWindow` `InitializeComponent` sonrası; `App` açılışında `WindowFrame.Register()` (diğer pencereler Loaded'da). Tanılama erişimi `Describe`, `Click`, `Bounds`; `MainWindow.SaveFullImage` başlık dahil görüntü.
- Tanılama `--r47` (`--demo` ile). Doğrulanmadı: gerçek fareyle sürükleme / çift tık, ikinci monitör (bu bilgisayarda tek), farklı DPI ölçeği.

### Revizyon 46 (0.10.6): Filtreli ve basit bilgisayar / reader seçimi

- Sihirbaz Reader adımı (`SetupWizardWindow.PointBox`): her nokta tek kart — sol başlık / özet (`DeviceSummary`: "PC 04 [adres]: Reader 03 (IP yok)") / durum; sağda Bilgisayar `ComboBox` (Tag "pc:Id"; "— seçilmedi —", Ana Makine = `DeviceInventory.MainOwnerKey` "ANA", envanter bilgisayarları; envanter dışı bilgisayar "(elle)"; noktada >1 bilgisayar varsa kapalı) ve Reader `ToggleButton` + `Popup` içinde `CheckBox` listesi (Tag "readers:Id"; kapanınca `AssignInventoryDevices`). Bilgisayar değişince `ChangePointComputer` → `EventRuntime.ClearPointComputer(pointId, ad)` (bu bilgisayarın noktadaki envanter reader'ları kaldırılır, bağ çözülür; elle / bağlı / ham okumalı reader varsa reddedilir) + yeni bilgisayar `AssignInventoryDevices(point, pc, [])`. `DevicePickerDialog` silindi.
- Envanter `InventoryReader.Computer` (envanter bilgisayar kimliği, "ANA" ya da boş = bağ tanımlanmadı); `ReadersFor(key)` (kendi reader'ları + bağsızlar), `BelongsElsewhere`, `ComputerDisplay`; `Validate` bilinmeyen kimliği reddeder. `AssignInventoryDevices` başka bilgisayara bağlı reader'ı reddeder. `EventRuntime.Inventory` (sihirbaz verir) ayarlıysa `GetDeviceTree` envanter bağı uyuşmayan reader'ı sorun yazar.
- `GetDeviceTree`: bilgisayar noktaya yalnızca kendi `PointId`'si ya da `computer_points` ile bağlıdır — ana Finish'e ana makine kendiliğinden bağlanmaz (uzak Finish). Sorun metinleri "bilgisayar ve reader seçilmedi", "reader seçilmedi". `GetComputers`: kayıtsız bilgisayar adı ana Finish'te de saha bilgisayarı sayılır.
- Kurulum özeti (Readers): eksikte yalnızca eksikler; tamamda "N bilgisayar, M reader; çevrimdışı (bağlantı gerekmez); K reader'ın IP adresi henüz tanımlanmadı".
- Tanılama `--r46` (`--demo` OLMADAN, ayrı `--data-root`); `--r45` kaldırıldı. Doğrulanmadı: fareyle kullanım, gerçek IP'li reader, doldurulmuş reader → bilgisayar bağlarıyla gerçek envanter.

### Revizyon 45 (0.10.5): Hazır bilgisayar ve reader seçim sistemi

- Envanter `Timing.Storage.DeviceInventory` (`DataPaths.InventoryPath` = uygulama verisi `cihaz-envanteri.json`; yarıştan bağımsız; `InventoryComputer(Key "PC04", Name, Address, ConnectionMethod)`, `InventoryReader(Key "RD03", Name, Ip, Port, DeviceLink Link, ConnectionMethod)`). Varsayılan 20 + 20, adresler boş; `EnsureCapacity` ile büyür; `Validate` (tekrarlı kimlik / ad, port); bozuk dosya `LoadFailed` (üzerine yazılmaz). Masaüstü `MainViewModel.LoadInventory()` her açılışta dosyadan okur (ileride merkezi sunucu).
- Atama `EventRuntime.AssignInventoryDevices(pointId, computer|null=ana makine, readers)` (`EventRuntime.Revision45.cs`): önce tüm denetimler, sonra kayıt; bilgisayar ada göre (yoksa envanterdeki ad / adresle oluşturulur), reader kaydı `DeviceId = "envanter:RDnn"` (`InventoryKeyOf`), IP boşsa Host "" / Port 0 (`HasNoAddress`). Bir envanter reader'ı yarışta tek kayıt (`SaveReader` de reddeder). Kullanım `InventoryReaderUses()` (bilgisayar · nokta (mesafeler)); `ComputerPointNames`. DirectNetwork reader reddedilir (hazırlık). `Connect` IP'siz reader'a bağlanmaz; bağlantı testi "test edilmedi"; kurulum özetinde not.
- Arayüz `DevicePickerDialog` (FormDialog; Ana Makine + bilgisayar kutucukları, reader kutucukları; `SelectComputer`, `SetReader`, `Save` tanılamada da kullanılır). Sihirbazda "Bilgisayar Ekle / Seç…" ve bilgisayar satırında "Reader Seç…" bu pencereyi açar; Revizyon 44'ün ad / IP / port pencereleri kaldırıldı.
- Tanılama `--r45` (`--demo` OLMADAN, ayrı `--data-root`). Doğrulanmadı: fareyle kullanım, gerçek IP'li reader.

### Revizyon 44 (0.10.4): Kurulumda bilgisayar ve reader atamalarının sadeleştirilmesi

- Servis `EventRuntime.Revision44.cs`: `GetDeviceTree()` → `DeviceTree` (mesafe başına `RaceDevices`, nokta başına `PointDevices`: metre, ortak mesafeler, `PointComputer` (bilgisayar + o noktadaki reader'lar + bağ), bilgisayarı belirtilmemiş reader'lar, dosya kaynağı sayısı, sorunlar); yalnızca aktif yarışın parkurlarından, yalnızca okur. Parkur dışındaki reader'lar `Outside` (uyarı).
- Bilgisayar ↔ nokta bağı: kaydın kendi `PointId`'si + YBT.db meta `computer_points` (JSON `[[bilgisayarId, noktaId], …]`; şema değişmedi). `AddComputerAtPoint` (ikinci ana makine yok), `AssignComputerToPoint`, `RemoveComputerFromPoint` (reader'ı varsa reddeder, kayıt silinmez), `UpdateComputer`, `SplitComputerAddress` (IPv4 doğrulanır; IP olmayan metin bağlantı kimliği → DeviceId).
- Reader: `AddReaderAt(bilgisayar, nokta, ad, IP, port)` (ana Finish'te ana makine → bilgisayar adı boş, önceki kural), `UpdateReaderAddress`, `SuggestReaderName`. `SaveReader` aynı bilgisayarda (`ComputerKey`) aynı IP:port'u reddeder; farklı bilgisayarda aynı yerel IP serbest. `Connect` aynı adrese açık oturum varsa ikinci bağlantıyı açmaz (`SameAddressSession`, yalnızca gerçek yarış).
- Ortak cihaz: `SharedDeviceCandidates` / `UseSharedDevices` (verisiz nokta, aynı tür; Finish → `SetRaceFinish`, diğerleri → `ShareReaderPoint`); yeni reader / bilgisayar kaydı yok, metre mesafe başına.
- Kurulum özeti Readers adımı `GetDeviceTree().AllProblems()` ile (zorunlu: bilgisayar / reader yok, bilgisayarsız reader, readersız bilgisayar, aynı bilgisayarda aynı adres, birden çok ana makine).
- Arayüz `SetupWizardWindow` ReadersPage: mesafe başına `Expander` (Tag `race:Id`), nokta kartı (sorunda kırmızı çerçeve), düğme etiketleri `pc-add:`, `shared:`, `reader-add:`, `pc-edit:`, `pc-remove:`, `reader-edit:`, `reader-delete:`. Reader Yönetimi "Atanan yarış" = noktanın kullanıldığı mesafeler (kayıtta mesafe yoksa).
- Tanılama `--r44` (`--demo` OLMADAN, ayrı `--data-root`). Doğrulanmadı: fareyle diyalog kullanımı, gerçek reader / saha bilgisayarı.

### Revizyon 43-C (0.10.3): Zorunlu kurulum kontrolü ve metre bazlı mesafe girişi

- Metre her yerde `double` (Race.DistanceM / LapDistanceM, TimingPoint / CoursePoint / CourseEditItem.DistanceM, CourseSlot.Metres …); SQLite INTEGER sütunları ondalığı REAL olarak saklar, şema değişmedi; `EventDatabase` artık `GetDouble` ile okur (kök neden: `GetInt32` 21097,5'i kırpıyordu). Giriş / gösterim `Timing.App.MetreInput` (`TryParse`, `Text`, `Display`, `CheckRaceLength`; noktadan sonra tam 3 hane reddedilir, < 50 m parkur uzunluğu reddedilir).
- Parkur kuralları `ValidateDistanceCourse` (Start 0 m, TP > 0 ve sıralı, TP ≤ uzunluk, Finish = uzunluk) + `DistanceSetupProblem(raceId)` (kurulum için uzunluk + Finish ile biten parkur).
- `GetSetupSummary`: RaceInfo, TagList, StartList, Distances, Readers, Timing, Awards ZORUNLU (`Critical`); `Blocking` = zorunlu ve Missing / NotConfigured; Warning engellemez. Readers: parkurdaki her noktada reader kaydı (bağlantı değil), bilinmeyen bilgisayar, birden çok ana makine. Awards: her mesafe için `AwardRules` kaydı (hepsi 0 = "Ödül yok").
- `SetupWizardWindow`: alt düğmeler `_back`, `_next`, `_complete` + kırmızı `_gate`; `Go` ileri yönde `BlockerBefore(target)` ile engeller; `FurthestAllowed`ten ötesi sol listede pasif; `UpdateGate`; kapanırken adım kaydedilir. "Kaydet ve Çık" / "Daha Sonra" yok (`skipped` alanı eski kayıtlarda okunur, yeni yazılmaz).
- Testler `Revizyon43CMetreKurulumTests`; tanılama `--r43` (45), `--r41` (45).

### Revizyon 43-B (0.10.2): StartList'ten otomatik mesafe oluşturma

- Sihirbazın Mesafeler adımında elle mesafe ekleme / silme YOK (`BuildAddDistanceDialog` ve `distanceOnly` kaldırıldı; Mesafe Yönetimi, `EditRace`, `DeleteRace` ana ekranda korunur). Tablo: Mesafe, Uzunluk, Sporcu, Parkur + yalnızca DÜZENLE simgesi; düzenle = `ShowDistanceEditor(..., setup: true)` (Uzunluk, Tur, En Kısa Geçerli Derece ana bölümde).
- Mesafe yalnızca StartList'ten: `FindOrCreateRace` uzunluğu `Timing.App.StartListDistance.TryExactMeters` ile (yalnızca "sayı + K / KM"; başka ad → 0 = kullanıcı doğrular). `ApplyAthleteMatch` / `ImportAthletes`: `StartListDistance.Classify` — yalnızca `Valid` mesafe oluşturur; `Invalid` (#…, harf / rakam yok) ve `Empty` mevcut mesafeyi korur ya da mesafesiz bırakır; sorunlar YBT.db meta `startlist_distance_issues` (`GetStartListDistanceIssues`, her yüklemede yeniden yazılır).
- `GetSetupSummary` Mesafeler: kayıtlı sporcu yok → NotConfigured (zorunlu); geçerli mesafe yok → NotConfigured; uzunluğu 0 olan mesafe → Missing (zorunlu); StartList sorunları → Warning metni.
- Sihirbaz Mesafeler adımında pencere etkinleşince sayfa veriden yeniden kurulur (StartList ana ekrandan güncellenmiş olabilir). Listede olmayan mesafe kendiliğinden silinmez (parkur ve geçiş kayıtları korunur).
- Testler `Revizyon43BStartListMesafeTests`; tanılama `--r43` (34 denetim).

### Revizyon 43 (0.10.1): Yeni yarışın bağımsız kurulumu, sade Mesafeler adımı

- Kök neden: `MainWindow._setupWizard` yarış kapanınca kapatılmıyor, yeni yarışta önceki yarışın `EventRuntime`'ına bağlı pencere yeniden kullanılıyordu. Düzeltme: `MainViewModel.RuntimeClosing` (yarış kapanmadan hemen önce) → `MainWindow.CloseSetupWizard` → `SetupWizardWindow.CloseForRaceChange`; `ShowSetupWizard` başka yarışa bağlı pencereyi (`SetupWizardWindow.Runtime`) kapatıp yenisini açar. Veri katmanında kopyalama yoktu (`CreateNew` yalnızca Finish).
- Mesafeler adımı: `DistancesPage` tablo (Mesafe, Uzunluk, Sporcu, Parkur + `OpsWindow.IconColumn` kalem / çöp kutusu; çift tık = `ShowDistanceEditor`), tek düğme "+ Mesafe Ekle" (`MainWindow.BuildAddDistanceDialog` = `BuildEditRaceDialog(..., distanceOnly: true)`; tür / grup yok), toplam satırı. Planlanan start / ortak nokta / ek Finish / Mesafe Yönetimi düğmeleri kaldırıldı; servisler (`SetPlannedStart`, `AddSharedPoint`, Reader Yönetimi) duruyor.
- Silme: `EventRuntime.GetDistanceDeleteImpact` (yalnızca okur) → `SetupWizardWindow.DeleteQuestion`; `DeleteRace` sporcu / chip / nokta / reader / ham okuma silmez. Resmi startlı mesafe sihirbazdan silinmez.
- Aynı reader birden çok mesafede: `ReaderShareCandidates` / `ShareReaderPoint` (Reader'lar adımı "Başka Mesafede de Kullan"): aynı türde (Start / TP), verisiz nokta yerine reader'ın noktası aynı sıra ve km ile; yeni reader kaydı yok; boş kalan nokta silinir.
- Alt düğmeler: Geri / İleri / "Kaydet ve Çık"; "Kurulumu Tamamla ve Yarışı Aç" yalnızca Kurulum Özeti adımında.
- Testler `Revizyon43BagimsizKurulumTests`; tanılama `--r43` (`--demo` olmadan, ayrı `--data-root`).

### Revizyon 42 (0.9.9): En Kısa Geçerli Derece girişi

- `Race.MinLapSeconds` (= Min Lap Time = "En Kısa Geçerli Derece") saniye olarak saklanır (şema değişmedi). Giriş `Timing.Desktop.DurationBoxes` (Saat / Dakika / Saniye; `Seconds`, `TryGetSeconds`, `RawText`, `Text`, tanılama `SetParts` / `Parts`), çevirme `Timing.App.DurationInput` (`Split`, `Text`, `TryCombine`).
- Kullanım: `MainWindow.BuildEditRaceDialog` (Yeni Parkur Mesafesi / Yarış Grubu; `EditRace` = kur + `ShowDialog`), `DistanceEditorWindow` (`MinLapBoxes`; `MinLapText` önceki tanılamalarla uyumlu), `SetupWizardWindow` Zamanlama.
- Motor kuralı değişmedi (`RaceEngine` finish adayı `start + MinLap` sonrası; `LapCalculator.OutOfRange` ⚠). 42-B (0.10.0): `AthleteResult.EarlyFinishReads` yalnızca uyarı (Gun Time ⚠, Sporcu Detayı, `ResultOrdering.WarningsOf`, `RaceAudit`); ortak halıda yalnızca ilk TP geçişinden sonraki ve start geçişi dışındaki okumalar. Tanılama `--r42`.

### Revizyon 41 (0.9.8): Adım adım yarış kurulum sihirbazı

- Pencere `SetupWizardWindow` (8 adım: Yarış Bilgileri, Tag List, StartList, Mesafeler ve Parkurlar, Bilgisayarlar ve Reader'lar, Zamanlama, Ödül Kuralları, Kurulum Özeti); ana pencereye bağlantı `MainWindow.Revision41.cs` (`ShowSetupWizard`, `ScheduleSetupWizard`, yeni `NewEvent_Click`).
- Servis `EventRuntime.Revision41.cs`: `GetSetupState` / `SetupPending` / `BeginSetup` / `SaveSetupProgress` / `CompleteSetup` (meta `setup_state` JSON; kayıt yok = tamamlanmış sayılır → eski yarışta sihirbaz açılmaz), `SaveRaceInfo` (meta ad, `event_date`, `organization`; klasör taşınmaz), `GetSetupSummary` (adım durumları her zaman gerçek veriden), bilgisayarlar (`GetComputers`, `SaveComputer`, `DeleteComputer`), `TestSetupConnectionsAsync` (reader: yalnızca TCP; bilgisayar: bu bilgisayar / ping, doğrulanmış sayılmaz), `ReadersLeftWithoutCourse`, `SharedPointCandidates` / `AddSharedPoint`, `GetPlannedStart` / `SetPlannedStart`, `AwardOnMat` / `SetAwardBasis`.
- Şema 15 (`EventDatabase.Revision41.cs`): `computers` (ad, kimlik, IP, rol 0 ana / 1 saha, nokta), `race_setup` (planlanan start, ödül dayanağı). Reader → bilgisayar bağı `ReaderConfig.ComputerName` (büyük/küçük harf duyarsız); ana Finish reader'ları boş ad = ana makine.
- `RaceFolder.IsUnconfiguredFolder` / `FindUnconfiguredFolders`: Yarış Aç'ta "[Kurulmamış]" (`MainViewModel.CreateInFolderAsync`).
- Tamamlama resmi start vermez, saat başlatmaz, reader'a bağlanmaz. Grup bazında zamanlama motorda yok. Tanılama `--r41` (`--demo` OLMADAN, ayrı `--data-root`).

### Revizyon 39 (0.9.7): YBT program simgesi

- Kaynak `src\Timing.Desktop\Assets\ybt-simge-256.png` (kullanıcının görseli; SHA-256 testte sabit, DEĞİŞTİRİLMEZ). ICO `Assets\YBT.ico` (16, 20, 24, 32, 40, 48, 64, 96, 128, 256; 32 bit RGBA PNG kareler — 24 bit kareyi WIC atlıyor) `tools\simge-olustur.ps1` ile üretilir.
- csproj `ApplicationIcon` (EXE kaynağı: kısayol, görev çubuğu, Başlat menüsü) + `Resource` (WPF). `AppIcon` (`Icon`, `Frames`, `Frame(size)`, `ApplyToAllWindows` — simgesiz her pencereye Loaded'da). Hakkında `MainWindow.BuildAboutDialog()` (FormDialog + 64 px simge + `AboutText`).
- Ayarlardaki şirket logosu (`LogoSource`) ayrı özellik, değişmedi. Kurulum programı yok (tek EXE). Tanılama `--r39`.

### Revizyon 38 (0.9.6): Program sürüm numarası

- Sürüm tek kaynaktan: `src\Timing.Desktop\Timing.Desktop.csproj` → `<Version>` (+ `<YbtRevision>`). Derleme meta verisi `YbtRevision` / `YbtBuildTime`. Ürün sürümünde "+commit" eki yok (`IncludeSourceRevisionInInformationalVersion=false`).
- `Timing.App.ProgramVersion` (`Read(Assembly)`, `FromAttributes`, `Current`, `Short`, `ReportTag`). Masaüstü açılışta `ProgramVersion.Current = Read(typeof(App).Assembly)`.
- Gösterim: ana ekran `ProgramVersionLabel` (MutedBrush), Hakkında `MainWindow.AboutText()`, `AppLog.ProgramTag` (yalnızca dosyadaki HATA satırına "Program: …"), beklenmeyen hata penceresi, `RaceIntegrity.ToText`.
- Numaralandırma: 0.x.y, her revizyonda y+1, 9'dan sonra x+1. `Revizyon38SurumTests` CHANGELOG'un en üst kaydını ve düzeni denetler. Tanılama `--r38`.

### Revizyon 36 (0.9.5): Start Geçiş Penceresi

- Önceden `RaceEngine.StartOf` start halısı okumasını resmi starttan sabit 1 saat içinde kabul ediyordu.
- Pencere: mesafeye özel `Race.StartWindowSeconds` (0 = genel; şema 14 `races.start_window_seconds`) → yarışın genel değeri `RaceEngine.StartWindow` (YBT.db meta `start_window_seconds`) → yeni yarışta `AppSettings.StartWindowSeconds` (900) `RuntimeOptions.StartWindow` ile `CreateNew`'da yazılır. Değeri olmayan yarış / eski program dönüştürmesi `RaceEngine.LegacyStartWindow` (60:00).
- Kural: grubun resmi startı (−2 sn) ile pencere sonu arasında BAŞLAYAN geçiş; ayrı Start'ta elle girilen start pencereden bağımsız. Ortak halıda ilk geçiş, ilk TP'den önce ve (Min Lap içinde ya da TP kanıtı). `GetStartWindowStats` (bilgi).
- `EventRuntime.Revision36.cs`: `SetStartWindow(sn, approveFinal)`, `SaveRace(race, approveFinal)`, `StartWindowChange` (Gained / Lost / Moved), `LastStartWindowChange`, `TryParseStartWindow` / `StartWindowText` (dd:ss). Kesinleşmiş sonuçta onaysız `InvalidOperationException`. Reader bağlıyken izinli (yalnızca yeniden hesap).
- Arayüz: `SettingsWindow` (Genel: yeni yarış varsayılanı + bu yarış), `DistanceEditorWindow` (Genel ayar / Mesafeye özel, bilgi satırı, ortak halıda Min Lap yoksa uyarı). Tanılama `--r36`.

### Revizyon 37 (0.9.4): Dışa Aktar mesafe ve kategori seçimi

- Kök neden: `ExportDialog` Mesafe / Kategori kutularını yalnızca kapsam "Mesafe" / "Kategori" iken etkinleştiriyordu; varsayılan "Tüm yarış sonuçları"nda ikisi kapalıydı, kapsam tek seçimliydi, kategori listesi yarış genelindendi.
- `ExportRequest(Scope, RaceId, Category, FilteredIds)`: `RaceId` ve `Category` her kapsamda bağımsız süzgeç; kapsamlar Tüm / Finishers / Filtered (eski Distance / Category kapsamları asistan için aynı sonucu verir). `ResultExport.CategoriesOf(rt, raceId)` mesafedeki `AgeCategory` değerleri (cinsiyet ayrı alan). `ScopeLabel` "Mesafe / Kategori" metni.
- `ExportForm` (`ExportDialog.cs`): kutular her zaman etkin, kategori listesi mesafeyle yenilenir, sayı arka planda `SelectAthletes` ile (sürüm korumalı), PDF yönü yalnızca PDF'te. Tanılama `--r37` (`--demo` ile).

### Revizyon 35 (0.9.3): Toplu Derece Hesaplama otomatik analiz

- Kök neden: `BatchEstimator.Preview` ödül kuralı tanımsızken (yarışlarda başlangıçta hep tanımsız) sporcuları incelemeden boş önizleme döndürüyordu; pencere yalnızca "Önizle" ile analiz ediyordu; engel metni sönüktü → Marathon / 10K seçilince tüm sekmeler 0.
- `BatchEstimator.Analyze` (`Preview` aynısı): analiz hatası (`AnalysisError`: mesafe / nokta yok, parkurda değil, Start / Finish, eksik ya da ters arıza aralığı, teknik hata → `LogError`) ile uygulama engeli (`ApplyBlocker`: salt okunur, kural tanımsız, koruma yetkilisiz kapalı, kesinleşmiş sonuç) ayrıldı; `Blocker` ikisinin birleşimi (Revizyon 34 / asistan uyumlu). Neden yalnızca `CanApply` / `Apply` içinde.
- Sayaçlar tekil: `Total = Passed + AlreadyEstimated + MissingTotal + Pending`, `MissingTotal = Computable + Protected + Insufficient`; `PassedManual`, `WithAnyPass` (0 → "Yarış verileri henüz işlenmemiş"). `EmptyReason` boş listenin nedenini sırayla verir. Kural tanımsızken koruma değerlendirilmez (`RulesMissing`), cinsiyet sırası sıfır kurallı `AwardGuard.Evaluate` ile.
- `BatchEstimateWindow`: 300 ms gecikmeli otomatik analiz (`Task.Run`, sıra numarasıyla eski sonuç atılır, ilerleme göstergesi), kural uyarı şeridi + "Ödül Kurallarını tanımla…", 7–8 sayaç kutusu, Hesaplanacak sütunları (önceki nokta / gerçek, tahmini geçiş / Gun / Mat, sonraki nokta / gerçek), her sekmede boş durum metni, "Yeniden analiz et". Uygulamadan / geri almadan sonra eşzamanlı yenileme (`RunPreview`).
- `PassInterpolator` "Önceki gerçek geçiş yok" metni start matının da okunmadığını açıklar (resmi start sporcunun ölçümü sayılmaz — kural değişmedi).
- Testler: `Revizyon35TopluAnalizTests` (11, sentetik), `Revizyon35GercekYarisTests` (`YBT_R35_REAL`; `derle.ps1` C:\YBT'deki YBT.db içeren yarışları kendisi yazar; yalnızca geçici kopyada tüm mesafe / ara noktalar analiz, hesaplanabilir her noktada kural tanımsız / neden boş / aralık / uygulama / geri alma). Tanılama `--r35`.

### Revizyon 34 (0.9.2): Manuel Derece Girişi, Toplu Derece Hesaplama, ödül sıralaması koruması

- Menü: `ManualTimes_Click` → bağlam menüsü (Manuel Derece Girişi `OpsWindows.ShowManualEntry(main, bib)` / Toplu Derece Hesaplama `OpsWindows.ShowBatchEstimate`). `ShowManualTime(bib)` artık yeni pencereyi açar (eski tek noktalı FormDialog kaldırıldı).
- Motor (`Timing.Racing`): `Crossing.RealReads` (manuel geçiş 0); `RaceEngine.SetOverride / GetOverrides` — yetkili düzeltme yalnızca sonuç hesabında noktanın geçişlerinin yerine geçer (`At(state, pi)`), ham geçişler (`GetCrossings`) değişmez. `AthleteResult.CourseManual` (parkur düzeninde, manuel / düzeltilmiş geçiş). `ManualPassValidator` (hata: no-start, slot, twice, start-window, negative, before-prev, after-next, min-lap; uyarı: unusual-leg ×2) ve `ManualTimeInput` (Clock / GunDegree / MatDegree).
- Uygulama: `EventRuntime.Revision34.cs` — `GetManualSheet`, `CheckManualInputs`, `SaveManualPasses`, `CorrectPass` (neden zorunlu; düzeltmede ve kesinleşmiş sonuçta onaylayan zorunlu; uyarı `AcceptWarnings` ile), `UndoPassOperation` (manuel / düzeltme / tahmin işlemi tek grup; kayıtlar iptal edilir), `GetManualConflicts / CheckManualConflicts`, `Get/Save/RemoveAwardRules`, `RealSlotsOf` (yalnızca gerçek reader geçişleri — toplu tahmin dayanağı). `Timing.App.Manual`: `AwardGuard.Evaluate` (genel / erkek / kadın / (cinsiyet, yaş kategorisi) / yarış grubu; sınır = ödül + yedek; Gun ve Mat sırası, eşit süre, sınır içindeki eksik parkur sayısı kadar sonraki sıra, bitirirse girebilecek koşanlar), `BatchEstimator.Preview / Apply` (asistan da kullanır).
- Depolama (şema 13): `manual_time_info` (silinemez / değiştirilemez), `manual_times_no_delete`, `award_rules`. Geri almada `manual_times.deleted = 1`.
- Görünüm: `PassCell.Manual` (InfoBrush mavi) ve ipucu (`AthleteRow.ManualInfo`); çakışma bildirimi 5 sn'de bir `TickAssistant`. Dışa aktarma: `ResultExporter.ManualMark` " (M)", `EstimateMark` "~", `ResultTable.Legend` (Excel "Veri türleri" sayfası, PDF alt bilgi).
- Pencereler: `ManualEntryWindow`, `BatchEstimateWindow`, `AwardRulesDialog`.
- Testler: `Revizyon34ManuelDereceTests` (10), `Revizyon34StorageTests` (3), `Revizyon34ValidatorTests` (4); tanılama `--r34` (`--demo` ile).
- Sınır: "yetkili onayı" = onaylayanın adı + neden + onay kutusu kaydı; parola / rol sistemi yok.

### Revizyon 33 (0.9.1): Canlı Spiker Ekranı

- Arayüz: `SpeakerWindow` (`OpsWindow`; `OpsWindows.ShowSpeaker` her seçimde yeni pencere, anahtar `speaker:N`), sol menü `Tag="speaker"` (mikrofon E720, `Nav.Speaker`). 2 × 5 `SpeakerTileView` (yazı boyutu kutucuk yüksekliğinden × kullanıcı ölçeği), koyu palet `Theme.DarkBrush` (temadan bağımsız). Kipler: Canlı / Durduruldu (`_pauseSeq`, `CountSince`) / Geçmiş (`History`, 10'arlı sayfa) / Arama. Tam ekran: `WindowStyle.None` + `Maximized`, F11 / Esc.
- Akış: `Timing.App.Speaker.SpeakerFeed` (yalnızca okur) + `SpeakerSubscription` (`LiveTagApplied`, `ResultsChanged`, `StructureChanged`). Canlı = `EventRuntime.LiveTagApplied` (reader bağlantı döngüsünde, eşleşen okuma motora işlendikten sonra; içe aktarma yolları çağırmaz). Kurulumda var olan geçişler "bilinen"; aynı geçiş = aynı sporcu + nokta + çakışan zaman aralığı; geçiş zamanı ilk görülme (karışık sırada gelen okumada kayıt öne taşınır). Finiş = motorun geçerli finişi, sporcu başına tek kayıt; geçerliliği sonradan gelen finiş `_watch` ile izlenir. Rol = `GetCourseSlots` (Finish / Checkpoint; Start ve parkur dışı nokta gösterilmez).
- Motor: `RaceEngine.GetLiveState(athleteId)` (geçişler + sonuç + hesap bekliyor; tek kilit).
- Kutucuk değerleri her turda motordan (`BuildTile`): Finish = resmi Gun / Mat / sıra; kontrol noktası = geçiş − resmi start / start matı (yoksa boş).
- Testler: `Revizyon33SpikerTests` (14), tanılama `--r33` (`--demo` ile).

### Revizyon 32 (0.9.0): Mesafeye özel geçiş süreleri (kalıcı düzeltme)

- Kök neden 1: sonuç modelindeki genel `Splits` (organizasyonun tüm TP'leri) Sporcu Detayı, Excel, PDF ve CSV'de dolaşılıyordu → 5K sporcusuna CP2 alanı. Kök neden 2: parkuru hiç kaydedilmemiş mesafe Reader Yönetimi'nden eklenen noktayı kendiliğinden alıyordu.
- Motor: `AthleteResult.CourseSplits` (resmi ara süreler, sporcunun parkur düzeninde; `CoursePasses` ile aynı sıra / uzunluk), `RaceEngine.GetCourseSlots` (nokta + parkurdaki rol Start / Checkpoint / Finish; başka mesafenin Finish'i TP rolündedir). `Splits` / `Engine.Checkpoints` yalnızca iç dizin; görünüm ve çıktılarda kullanılmaz. `MainViewModel.Checkpoints` kaldırıldı.
- `EventRuntime.SavePoint`: yeni nokta ya da türü / km'si / sırası değişen nokta → önce `FreezeDefaultCourses(0)`.
- Çıktılar: `ResultExporter.BuildTable` → `ResultTable(Sections)` (`ResultSection`: mesafe, başlık, kendi TP adları, satırlar). Excel tek mesafede tek sayfa, birden çokta mesafe başına sayfa (`Xlsx.Write(path, IReadOnlyList<XlsxSheet>)`). PDF bölüm başına başlık + sütunlar (`ResultExporter.PdfColumns`). CSV (`ExportResultsCsv`, `ExportAthletes`) mesafe başına başlık satırı. QuickExport.csv eski program biçimi olarak değişmedi (değerleri zaten parkura göre).
- Uyarı / sıralama (`AthleteRow.RaceInfo` rolleri), YBT Asistan "eksik kontrol noktaları", `RaceAudit` eksik TP: parkurdaki TP rolü.
- Eski yarış: `EventRuntime.AuditLegacyCourses` (`EventRuntime.Revision32.cs`; özgün EventData = `Import\Eski program` ya da kökteki özgün dosya). Kaydedilmemiş parkur → güvenli düzeltme (yeniden işleme, `ProcessingVersion` 32, önce yedek). Kayıtlı ama farklı parkur → kullanıcı düzenlemesi, bilgi. YBT Kontrol 7. aşama.
- Testler: `Revizyon32ParkurTests` (5), gerçek kopya denetimleri (`YBT_R27_REAL`, `YBT_R29_REAL`), tanılama `--r32`.

### Revizyon 31 (0.8.9): Çoklu Finish noktası ve mesafe bazlı Finish ataması

- Model: birden fazla Finish türü nokta (şema değişmedi). Ana Finish = sıradaki ilk Finish (`EventRuntime.MainFinish`, ana makine; silinemez). `FinishPoints`, `FinishOf(raceId)` (kayıtlı parkurun SON Finish türü noktası, parkur yoksa ana Finish), `RacesFinishingAt`, `SetRaceFinish`, `WrongFinishReads` (`EventRuntime.Finish.cs`).
- Kurallar: yeni Finish noktası eklenebilir (ad benzersiz), mevcut nokta Finish yapılamaz, Finish türü değişmez; ana Finish ya da bir parkurda kullanılan Finish silinemez (`FinishDeleteProblem`). Parkurun ortasında yeni Finish oluşturulamaz, aynı Finish iki kez yer alamaz (`ValidateCourse`). `IsMainMachineReader` yalnızca ana Finish.
- Motor (`RaceEngine`): `EndsOf` → mesafenin kendi Finish'i; parkurun ortasındaki Finish türü nokta sanal durak (`StopPoint`, k ≥ TP sayısı → `_finishIdx`), Geçiş Süreleri ve `CountAthletesAtPoints`'te görünür; resmi `Splits` yalnızca TP. Parkuru kaydedilmemiş mesafede yalnızca ana Finish (`MainFinishIndex`; `GetCourse` aynı kural).
- Arayüz: Mesafe Düzenle Finish satırı `FinishPicker` (yalnızca >1 Finish), "+ TP Ekle" menüsü `AddFinishAsTp`; Reader Yönetimi her Finish noktası tek satır, Kontrol Noktaları türü "FINISH · Ana Makine (kilitli)" / "FINISH · mesafeler"; reader penceresi ana Finish dışında bilgisayar adı / IP sorar; `ImportableReaders` ana Finish dışındaki Finish reader'larını da listeler.
- ReaderData: sporcunun parkurunda olmayan ama tüm parkurlarda tek fiziksel Finish noktası olan ad → okuma o noktada saklanır (yanlış Finish), belirsiz ad atanmaz. `RaceIntegrity` 13. aşama "Yanlış Finish noktasında okunan sporcu".
- Eski yarış (`CreateFromLegacyFolder`): mesafelerin son noktası farklı adlıysa her ad ayrı Finish noktası; tanınmayan TagMap NRE düzeltildi.
- Testler: `Revizyon31FinishTests` (10), `Revizyon15BSabitFinishTests` yeni kurala uyarlandı; tanılama `--r31` (`--demo` ile).

## Önceki sürüm durumu (v0.8.8)

### Revizyon 29 (0.8.8): Kalıcı veri işleme motoru, otomatik hata tespiti ve veri kurtarma

- Kök nedenler (gerçek yarış kopyalarında ölçüldü): maratonda TagMap'teki tek çakışma bütün Tag List onayını engelliyordu (0 chip → 0 derece); `ham:Finish;A:B:C` satırları; Avrupa Etabı'nda başlıksız TagMap ve adsız yerel reader dosyaları.
- Ortak motor: `ReaderLineSplit` (içerikle ayırıcı + mesafe listesi), aynı fiziksel nokta kuralı, eski yarışta kısmi Tag List (`BindLegacyTagList`, `PartialTagListPrefix`), başlıksız TagMap yalnızca eski yarış (`ReadLegacy`), adsız kaynakların içerikle ortak halı doğrulaması (`UnnamedSharedEvidence`, meta `verified_shared_sources`), elle kayıt + nokta adı atanamayan.
- `EventRuntime.Processing.cs`: `ProcessingVersion` 29, `Counters()`, `ReprocessIfNeeded` (açılışta; önce yedek; kesinleşmiş sonuçta `Pending`), `PlanRepairs`, `UnassignedSummary` (güncel kurallarla neden).
- `Processing/RaceIntegrity.cs`: 18 aşama, 12 sayaç, bulgular (aşama, düzey, kaynak, güvenli düzeltme, örnekler), KRİTİK öz denetim; yalnızca okur.
- Masaüstü: `ControlCenterWindow` (YBT Kontrol), `MainWindow.Revision29.cs` (açılışta arka planda denetim; yalnızca gerçek yarışta ve `NeedsAttention` ise pencere), `--r29`.
- Eski sonuç karşılaştırması: `CompareWithLegacy` (finişer, Gun / Mat, sıra, durum, ara geçiş). Asistan: 9 komut.
- Kalıcı kurallar: `docs/GELISTIRME_KURALLARI.md`. `derle.ps1` C:\YBT eski yarışlarını geçici kopyada test eder.

### Revizyon 26 (0.8.7): YBT Asistan ve eksik geçiş tahmini

- Motor: `AthleteResult.CourseTimes` — Geçiş Süreleri düzeninde gerçek geçiş zamanları (Start: geçerli start halısı, TP: resmi starttan sonraki ilk geçiş, Finish: resmi finish). Tahminler burada YOK.
- `Timing.Racing.PassInterpolator.Estimate(slots, index, güvenilmezNoktalar, kesintiAralığı)`: doğrusal, metre oranı, tick aritmetiği; Start / Finish ve yetersiz veri "hesaplanamadı".
- Depolama şema 12 (`EventDatabase.Assistant.cs`):
  - `assistant_operations`, `estimated_passes`, `assistant_messages`;
  - tahmin silinemez, değeri değiştirilemez; durum Active / Superseded / Undone.
- `Timing.App.Assistant`:
  - `AssistantParser` — Türkçe kurallı çözümleme; nokta / mesafe adları yarışın kayıtlarından.
  - `YbtAssistant` (`EventRuntime.Assistant`): `Ask`, `Confirm(önizlemeId)`, `Cancel`, `UndoLast`, `CheckRealData`; olaylar `EstimatesChanged`, `Notice`.
  - `RaceAudit` — yalnızca okur.
- Masaüstü:
  - `AssistantWindow` (OpsWindow, `OpsWindows.ShowSingle("assistant")`); düğme `MainWindow.Revision26.cs`.
  - `MainViewModel.Revision26.cs`: `AthleteRow.Estimates` yükleme, 5 sn'de bir `CheckRealData`.
  - `PassCell.Estimated` → turuncu "~".
- Tahminler dışa aktarmaya yazılmaz (kullanıcı kararı bekleniyor). Tanılama `--r26`.

### Revizyon 27 (0.8.6): mesafe bazlı Geçiş Süreleri ve Sıra sütunu

- Kayıtlı parkurlu mesafelerde düzen değişmedi (`GetCourseLayout` → `AthleteRow.Layouts[RaceId]`).
- Parkuru kaydedilmemiş mesafe `RaceEngine.InDefaultCourse(nokta, uzunluk)` kuralını kullanır: Start / Finish her zaman; TP yalnızca km < mesafe uzunluğu; km ya da uzunluk 0 ise dahil.
  - Motorda `StopsOf` / `InCourse`, görünümde `EventRuntime.GetCourse` aynı kuralı uygular.
  - `UpsertRace` mesafenin önbelleğini (`_courseStops` / `_courseChecks`) yeniler.
- Sonuç tablosu:
  - İlk sütun `BuildRankColumn` ("Sıra", `AthleteRow.Rank` / `RankText`).
  - `AttachRankNumbering` görünümün `CollectionChanged` olayında (birleştirilerek) `Renumber` çağırır: görünen sıra 1…n, görünmeyen 0.
  - Seçim kutusu (`IsChecked`, `CheckedRows`) kaldırıldı; `TargetRows` = `AthleteGrid.SelectedItems`.
  - Dosya `MainWindow.Revision27.cs`; tanılama `--r27` (`MainWindow.Revision27Diagnostics.cs`).


### Revizyon 25 (0.8.5): Reader Yönetimi satırları

- `EventRuntime.GetReaderGroups()` (`EventRuntime.ReaderGroups.cs`): görünüm satırları.
  - Finish tek satır (`P{noktaId}`).
  - Diğer noktalarda fiziksel reader başına satır (`R{id}`); dosya kaynakları ilk fiziksel reader'a, yoksa nokta adlı tek satıra (`P{noktaId}`).
  - Reader kayıtları, bağlantılar ve ham okumalar değişmez.
- `SourceKindOf` kaynak türünü ayırır: `ReaderData:` öneki → eski program dosyası; adres 0.0.0.0 değil → canlı reader; aksi halde ReaderData dosyası.
- `DisplayName` "(dosya)" ekini atar; `KnownHost` / `KnownPort` dosya kaynağında null döndürür (arayüzde "—").
- Sayaçlar `EventDatabase.ReadStatsForReaders`: ham satır, mükerrersiz (chip + reader zamanı), benzersiz chip, en büyük reader zamanı.
  - `GetGroupStats` en fazla 2 sn'de bir sorgular; tanılama `InvalidateGroupStats`.
- `NormalizeReaderRecordsIfNeeded` (açılışta, meta `reader_records_r25`): yedek, "(dosya)" adlarını düzeltme, geçmişi olmayan (`ReaderHasHistory`) dosya kayıtlarını kaldırma.
- Arayüz:
  - `ReaderManagerRow` / `ReaderRow` grup taşır (`Runtime` = birincil fiziksel reader, dosya-yalnız satırda null).
  - `PointDashboardWindow` alt kaynakları gösterir.
  - `OpsWindows.ShowPointDashboard(main, key)`.


### Revizyon 24 (0.8.4): sonuç tablosu sıralama seçenekleri

- **Modül:** `Timing.Racing.ResultOrdering`; yalnızca okur.
  - `ResultSortMode`: `OnBib`, `OnGunResult`, `OnMatResult`, `OnWarnings`, `OnMissedCheckpoints`, `FastestLap`.
  - `KeyOf` → `ResultSortKey`; `Compare` her zaman artan, boşlar sonda, eşitlikte göğüs no.
  - `WarningsOf`: kritik = ⚠ etap, finişerde geçilmemiş TP; uyarı = parkurda Start varken start halısı yok.
  - `MissedCheckpoints`: hiç geçiş yoksa null.
  - `FastestLap`: F.Lap ve çok turlu yarışta turlar; ⚠ hariç.
- **Motor:** `AthleteResult.CourseReached` (parkur sırası, `GetCourseLayout` ile aynı) yalnızca bilgi alanıdır; resmi değerler değişmedi.
- **Arayüz:** `MainWindow.Revision24.cs`, `SortCombo` durum düğmeleri satırında.
  - `ResultModeComparer` → `AthleteRow.SortKey` (önbellek; `Update` temizler). `AthleteRow.RaceInfo` mesafe + parkur türleri.
  - Süzgeç `Vm.Matches` önce uygulanır.
  - Sütun başlığı tıklanınca seçim kalkar.
- **Kalıcılık:** `AppSettings.ResultSortByEvent` (yarış YBT.db tam yolu → iç ad; `GetResultSort` / `SetResultSort`); yarış dosyasına yazılmaz.
- **Tanılama:** `--r24 <klasör>` (`--demo` ile).

### Revizyon 22 / 23 (0.8.3): eski yarışlar, farklı ReaderData biçimleri, reader geçmişi

**Yarış Aç (`MainWindow.Revision20.cs` → `OpenChoices`)**
- Liste yalnızca `RacesRoot` (`C:\YBT`) içindeki klasörlerden kurulur: `RaceFolder.FindRaceFolders` (YBT.db) + `LegacyRaceFolder.FindRaceFolders` (EventData.txt).
- `DataPaths.ListEvents` (eski `.tcc`, simülasyon) listede kullanılmaz; yalnızca "daha önce bağlanmış eski klasör" araması için duruyor.

**Özgün dosyalar**
- Meta `legacy_original_files` (`EventRuntime.Legacy23.cs`): yerinde dönüştürülen eski yarışta kökteki özgün dosya adları.
- `SyncRaceFiles` / `WriteQuickExport` bu dosyaların üzerine yazmaz.

**Nokta tanıma (`EventRuntime.ReaderData.cs` → `RouteContext.Route(line, fileStem, …, out copy)`)**
- Satırda nokta varsa içerik esastır.
- Yoksa sırayla denenir:
  1. **Dosya adı** (`FromFileName`): sporcunun parkurundaki nokta adı dosya adı sözcüklerinde geçiyor mu; Start + Finish birlikte geçiyorsa yalnızca `Layout == Shared` ise Finish.
  2. **Ham kopya** (`CopyOf`): aynı chip ±1 sn, tek noktada kayıtlı. Çözülmüş atanamayan olarak saklanır, mükerrer sayılır.
  3. Atanamayan.
- ManualTags (`Timing.Protocol.LegacyManualTag`) IPICO ayrıştırmasından önce tanınır, atanamayan olarak saklanır.
- Cihaz paketi dosya adındaki noktada ham saklanır.

**Ortak halı ve reader kayıtları**
- **Ortak halı doğrulaması** (`DetectSharedStartFinish`): mesafenin okunan sporcularının en az yarısını aynı IPICO reader [gun−2 sn, gun+1 sa] içinde ve ≥5 dk sonra okumuş olmalı. Sonra `SaveRaceCore(…, requireMinLapForShared: false)`; Min Lap Time uydurulmaz. Motor değişmedi.
- **Kaynak reader'lar:** meta `legacy_source_readers` = "1" ise ham okumalar `EnsureSourceReader(nokta, kaynak dosya, IPICO reader no)` kaydına yazılır. DeviceId `ReaderData:<göreli yol>#R01`, 0.0.0.0, kapalı.
- `EventRuntime.IsFileReader`: gerçek yarışta bu kayıtlara `Connect` reddedilir.
- `RefreshReaderHistory`: kayıtlı okuma ve son zaman, Reader Yönetimi'nde canlı satır yoksa gösterilir.

**Yeniden işleme (`UpgradeLegacyRaceIfNeeded`, `EventRuntime.Open` içinde)**
- Koşul: meta `legacy_imported_utc` var, `legacy_r23` ≠ "1".
- Sırası:
  1. yedek (`Backup`, budamasız);
  2. özgün kök dosyalar geri;
  3. `legacy_source_readers`;
  4. "Unused" mesafesi `DeleteRace` (sporcular kalır);
  5. ortak halı;
  6. okunmamış dosyalar meta `readerdata_rescan` ile yeniden okunur;
  7. `ResolveUnassignedDetailed`.
- Rapor: `LastLegacyUpgrade`. Yeni aktarımlar `legacy_r23` = "1" yazar.

**Sayaçlar ve özet**
- `ReaderDataScanResult`: `Lines` / `Skipped` / `Manual` / `Copies`, `Consistent` (satır = eklenen + mükerrer + atanamayan + okunmayan), `Final*` (tarama sonu yeniden değerlendirme dahil).
- `unassigned_reads` artık `resolved` değeriyle eklenebiliyor.
- Kısa özet: `ImportSummaryDialog` + `MainWindow.Revision23.cs`.

**Gerçek veri bulguları (2026 IK ASYA ETABI, salt okunur / kopya)**
- START-FINISH: iki reader (01 / 02) aynı ortak halıda.
- ttyS0 / ttyS1: reader 01 / 02'nin seri port kayıtları; RemoteStations CP okumalarıyla aynı anlar.
- EventSettings'te bilgisayar / IP / port yok.
- Özgün QuickExport yok; eski sonuçlarla karşılaştırma yapılamadı.
- Uç değerler (10K 0:23:04, 5K 2:29:49) kullanıcıya soruldu (TASKS R23-13).

### Revizyon 21 (0.8.2): yarış klasörü mimarisi

**Yollar (`Timing.Storage/DataPaths.cs`)**
- `DataPaths(root, baseFolder, racesRoot)`.
- `DefaultRoot = C:\YBT` — yarış arşivi; yalnızca yarış klasörleri.
- `DefaultAppRoot = %LOCALAPPDATA%\YBT` — `ayarlar.json`, `kayitlar`, `Simulasyon` (`SimRacesRoot`), `Gecici` (`TempRoot`), `Offline`, önceki sürüm yedek / dışa aktarma klasörleri.
- `RacesRoot` tam yola normalleştirilir.
- `PrepareDefaultRoot(appRoot, previousRoots)`: ayarları önceki köklerden kopyalar, üzerine yazmaz.
- `PrepareRacesRoot(racesRoot, appRoot)`: yazılamazsa `<appRoot>\Yarislar`.
- `--data-root X`: uygulama kökü X, arşiv `X\YBT`.
- `NewRaceFolderDb`.
- `MigrateOldEvent(.tcc)`: yeni klasöre `YBT.db` kopyası, meta `migrated_from`; listede gizlenir.
- `ListEvents`: yarış klasörleri (bozuksa `Damaged`) + geçirilmemiş `.tcc` dosyaları (`LegacyDataRoots`: `LOCALAPPDATA\TimingControlCenter`, 0.8.x `C:\YBT`).
- `BackupManager.Restore` yeni klasör ve yeni `event_id` verir.

**Klasör yardımcıları (`RaceFolder`)**
- `NewFolder` klasörü oluşturur, aynı adda "(2)" verir.
- `EnsureStructure`, `MissingParts`, `CopyTree` (üzerine yazmaz, tarih korur), `FindRaceFolders`, `Relative`, `WriteTextAtomic`.

**Şema 11**
- `reader_files`, `unassigned_reads` (silme tetikleyicisi; `AddUnassignedBatch` / `ResolveUnassignedBatch` toplu işlem).
- `race_groups.gun_ticks`, meta `event_id`.

**`Timing.App`**
- `EventRuntime.Folder.cs`:
  - klasör servisleri: izleyici 2,5 sn gecikme, 20 sn güvenlik taraması, metin eşitleme 1,5 sn, QuickExport 60 sn;
  - klasör yedeği (`FolderBackupMinutes` / `Keep`);
  - `CopySourceToImport`, `RecoverFolder` (`Bozuk-<zaman>-n`).
- Klasör güvenliği:
  - `CheckFolderHealth` her saniye denetler;
  - `FolderProblem` / `FolderProblemChanged`;
  - `RepairRaceFolder` klasör yoksa hata verir, yeni klasör oluşturmaz;
  - `SaveSafeCopy`.
- `EventRuntime.ReaderData.cs`:
  - `ScanCore`: kararlı dosya ≥ 2 sn; ReaderData yoksa yeniden oluşturmaz;
  - yönlendirme chip → sporcu → mesafe parkuru; belirsiz satır `unassigned_reads`'e;
  - `ReaderDataLog`: canlı kayıt `<Nokta>-FSLS-<Reader>-<Bilgisayar>.txt`, klasör yoksa `<TempRoot>\<EventId>\ReaderData`, `CopyFallbackInto`.
- `EventRuntime.Legacy.cs`:
  - `CreateFromLegacyFolder`: hedef `YBT.db` eski klasörün içindeyse yerinde dönüştürür (`ConvertInPlace`: özgün metin dosyaları `Import\Eski program`'a); hata olursa yarım db `Backup\Yarim-Aktarim-<zaman>`'a alınır;
  - yerinde dönüştürülende `legacy_source` boş, `legacy_converted_in_place` var.
- `LegacyRaceFolder.IsRaceFolder` YBT klasörlerini (YBT.db) dışlar.
- `CreateNew`: `MissingParts` doluysa hata, yarış oluşmuş sayılmaz.

**Masaüstü**
- `MainWindow.Revision20.cs`:
  - `OpenChoices`: klasörler, sonra "[Eski program]", sonra "[Önceki sürüm]";
  - `RaceListWatcher` ile canlı liste;
  - `OpenLegacyFolderAsync`: arşiv dışındaysa `CopyTree` + dönüştürme, kaynağı `migrated_from` olarak yazar; aynı kaynak yeniden seçilince o yarış açılır.
- `MainWindow.Revision21.cs`: kesinleştirme, bekleyen dosya onayı, klasör sorunu penceresi ("Klasörü Onar", "Güvenli Kopya Kaydet…"), `OpenRaceFolderAsync` (açılamazsa kurtarma).
- Manuel Start'ta yarış grupları.

**Tanılamalar ve testler**
- `--r21` (`MainWindow.Revision21Diagnostics.cs`); `App.RunDiagnosticAsync` ortak çalıştırıcı.
- `--r20` yerinde dönüştürmeye uyarlandı.
- Testler: `App.Tests/Revizyon21Tests`, `Revizyon21KlasorTests`, `Storage.Tests/Revizyon21StorageTests`, `Revizyon19StorageTests`.

**Değişmeyenler**
- Motor kuralları (Mat Time: start halısında son okuma). FS / LS anlamı doğrulanmadı.

Revizyon 18 (0.7.9, Mesafe Düzenle sadeleştirme; yalnızca `DistanceEditorWindow`): `FormDialog` tabanı "Kaydet" (OK → `Validate = SaveCore`; başarıda pencere kapanır) ve "Vazgeç" (`showCancel`; `OnClosing` DialogResult false/true'da sormaz, × ile kapatmada `ConfirmLeave`). Sol: ad, uzunluk, Gun Time (salt gösterim) + durum, Lap Type + zaman referansı (`Pair`); `AdvancedOpen` (varsayılan kapalı): Min / Max Lap, Lap Distance (yönetimde Tur); gelişmiş alan hatası bölümü açar (`Advanced`). Sağ: "+ Start Ekle", "+ TP Ekle"; `RowGrid` ikon | ad | (Finish: Ana Makine) | km | sil / kilit; `SortByKm` (km kutusu odağı bırakınca ve `SaveCore` başında; okunamayan km Finish önüne). Kaldırıldı: lokasyon radyoları ve `RefreshEnds`, `_addShared` / `ShowSharedMenu`, saat düğmesi (yerine `RefreshClock`: yalnızca `NeedsWarning` reader varsa kısa uyarı), sayaçlar, sıra / tür sütunları, `Move`, Geri Al, açıklama paragrafları. Korunan: `SharedCandidates` / `AddShared` (Revizyon 16 altyapısı, `--r16`), `Race.Layout` (kayıtta `race with {...}` Layout'a dokunmaz). Tanılama `--r18`; `--r14`, `--r15b` uyarlandı.

Revizyon 19-C (0.8.0, genel FSLS okuma; program adı YBT): `Timing.Protocol.FslsParser` (`FslsRead(Line, PointName, RaceName?)`, `FslsFile.Groups`, `FslsGroupComparer`) — satır `IPICO;Nokta` ya da `IPICO;Nokta;Mesafe`, ad sabit kodlanmaz; dosya `FileShare.ReadWrite` ile yalnızca okunur. `EventRuntime.Offline.cs`: `ImportPassFile` → `ReadPassFileLines` + `ImportPassLines` (yeniden hesaplamasız çekirdek). `EventRuntime.Fsls.cs` `ImportFslsFolder(folder, progress)` → `FslsFolderImportResult` (`Files: FslsFileReport`, `Unsupported`, `UnmatchedPoints`, toplamlar): üst klasördeki `*.txt` ad sırasıyla; grup (nokta, mesafe) başına satırlar; mesafe adı varsa yalnızca o mesafenin parkuru; aynı adlı her parkur noktası (`DistinctBy Id`) için en küçük Id'li reader; mükerrer kümesi noktanın tüm reader'larının ham satırları (canlı Finish korunur, sıra bağımsız); sonda tek `RecalculateNow`. Nokta / mesafe / reader yoksa oluşturulmaz, raporlanır ve günlüğe uyarı. Arayüz: `MainWindow.Revision19.cs` (Veri menüsü, `OpenFolderDialog` → `OperationProgressWindow`, `FslsSummary`); tanılama `--r19`. Veri kökü: `DataPaths.DefaultRoot = C:\YBT`, `LegacyRoot`, `OfflineDir`, `PrepareDefaultRoot` (yazılabilirlik denemesi, eski `ayarlar.json` üzerine yazmadan kopya, `Offline` klasörü; yazılamazsa eski kök), `LegacyDataRoots` (eski yarış klasörleri listelenir, taşınmaz). `AssemblyName = YBT` (pack URI `/YBT;component/…`), `derle.ps1` → `dist\YBT.exe`. Testler: `Protocol.Tests/FslsParserTests`, `App.Tests/Revizyon19Tests` (gerçek İstanbul 2026 klasörü varsa tam aktarım), `Storage.Tests/Revizyon19StorageTests`.

Revizyon 20-B (0.8.1, Yarış Aç ve eski yarış klasörü): `Timing.App/LegacyRace.cs` — `LegacyFormats` (`ParseEventData` → `LegacyDistance` / `LegacyCheckpoint`, `ParseContestants` → `LegacyContestant` (ExtraInfo `Extra("Gender")`, `Status`), `ParseQuickExport` → `LegacyResult`, `ParseDuration`; `'` açıklama satırı), `LegacyRaceFolder` (`IsRaceFolder` = kökte EventData.txt, `FindRaceFolders(root, 3)`, `Scan` → `LegacyFolderScan`: ReaderData özyinelemeli, Export / Import / TMP / Temp / `.tmp` atlanır, `ReadLines` paylaşımlı salt okuma). `EventRuntime.Legacy.cs`: `CreateFromLegacyFolder(folder, path, log, options, progress)` (yeni gerçek yarış + `ImportLegacyFolder` + kapatma), `ImportLegacyFolder` (yalnızca boş yarışa; mesafeler `SaveRace`, parkurlar `SaveCourse` — fiziksel nokta anahtarı (ad, tür), son nokta `MainFinish` (adı EventData'dakiyle eşitlenir); nokta başına kapalı "(dosya)" reader'ı 0.0.0.0; `AttachTagList` + `ReadTagMap` + `ApproveTagList`; `ImportAthletes` + `StatusOverride` toplu; `ImportFslsFiles`; `CompareWithLegacy`; en sonda meta `legacy_source`, `legacy_imported_utc`), `LegacySource`, `FindNewLegacyReaderFiles` / `ImportNewLegacyReaderFiles` (meta `legacy_files` = "sha256|göreli yol"). `EventInfo.SourceFolder` (Peek meta'dan), `DataPaths.RacesRoot`. `EventRuntime.Fsls.cs`: `ImportFslsFiles(baseFolder, paths)` (rapor adları göreli). Arayüz `MainWindow.Revision20.cs`: `ShowOpenEventAsync` (`OpenChoices`: YBT dosyaları + bağlanmamış eski klasörler; "Başka Klasör Seç…"), `OpenChoiceAsync`, `OpenLegacyFolderAsync` (bağlı dosya varsa onu açar; yoksa `OperationProgressWindow` + `Vm.OpenEventAsync` + `LegacySummary`), `CheckLegacyUpdatesAsync` (Yarış Aç sonrası ve program açılışında). `MainViewModel.Log` / `Options` internal. Tanılama `--r20` (`App.RunRevision20Async`, r13 gibi ayrı `--data-root`). Motor kuralları değişmedi (Mat Time: start halısı geçişinin son okuması). Testler: `App.Tests/Revizyon20Tests` (gerçek klasör `YBT_LEGACY_DIR` ya da `Masaüstü\istanbul marathon 2026`).

Revizyon 17 (0.7.8, ana ekran canlı geçiş süreleri): `LapCalculator.Compute(..., course, courseHasStart, finish)` parkur sırasıyla `LapView.Course` (`TimeSpan?[]`) üretir: Start varsa ilk eleman (Gun başlangıçta resmi start → start halısı, Mat başlangıçta 0), ardından `StopsOf` sırasıyla TP'ler ve Finish; Lap Time'da önceki noktadan etap, Cumulative'de başlangıçtan; Finish Cumulative'de resmi finish geçişi. `RaceEngine.Derive` bunu `AthleteResult.CoursePasses` olarak taşır; `RaceEngine.GetCourseLayout(raceId)` aynı sırayla `TimingPoint` listesi verir. Arayüz: `MainViewModel.BuildPassLayouts` (`ReloadStructure`'da `AthleteRow.Layouts`; ipucu "ad (tür · km) — mod"), `AthleteRow.Passes` (`PassCell`: metin, ipucu, renk), `PassesText`, `PassedCount`; `ColumnDef.PassesKey` ("Passes", `Col.Passes`) F.Lap'tan sonra, `MainWindow.BuildPassesColumn` (ItemsControl, Consolas, değer başına ToolTip, genişletilebilir). 0.7.7'deki TP başına Split sütunları, `ApplySplitScope` ve `SplitHeader` kaldırıldı. Canlı güncelleme mevcut `row.Update(result)` ile. Resmi `Splits`, Gun / Mat / F.Lap ve dışa aktarma değişmedi. Tanılama `--r17`.

Revizyon 16 (0.7.7, mesafe bazlı bağımsız kontrol noktaları): `EventRuntime.SaveCourse` PointId 0 satır için her zaman yeni nokta oluşturur (ad eşleşmesiyle ortak nokta kullanılmaz); yeni nokta oluşturulmadan önce `FreezeDefaultCourses` parkuru kaydedilmemiş diğer mesafelerin o anki varsayılan parkurunu yazar. `ValidateCourse`: ad yalnızca parkur içinde benzersiz; başka mesafede kullanılan (`RacesUsingPoint(id, race, includeDefault: true)`) noktanın adı / türü değiştirilemez. `PointLabel(p)` seçim listelerinde "Ad (mesafeler)". `RaceEngine.InCourse(raceId, k)` (`_courseChecks`): ara geçiş süreleri (`Splits`) ve `CountAthletesAtPoints` TP sayımı yalnızca mesafenin parkurundaki TP'lerden; parkuru olmayan mesafede tümü. Arayüz: `DistanceEditorWindow` "+ Ortak TP" (`SharedCandidates`, `AddShared(pointId)`), `AddStart` yalnızca bu parkurun önceki Start'ını (`_courseStartId`) ya da yeni nokta kullanır, ortak noktanın adı salt okunur. `MainWindow.ApplySplitScope` (seçili mesafe kartına göre TP sütun görünürlüğü; `RefreshFilter` ve `RebuildTable` sonrası), `SplitHeader` (aynı adlı TP'lerde mesafe adı). Tanılama `--r16`.

`dist\TimingControlCenter-0.7.9.exe` (= `dist\TimingControlCenter.exe`). Önceki: Revizyon 15-B düzeltmesi (0.7.6, Start ve Finish noktaları): `EventRuntime.CreateNew` (örneksiz) yalnızca Finish noktası oluşturur. `EventRuntime.InitNewRaceCourse(race)` (`SaveRace` yeni mesafe ve `FindOrCreateRace` başlangıç listesi) yeni mesafeye yalnızca ana Finish'li parkur yazar (km = `DistanceM`); `SyncCourseFinishKm` uzunluk değişince Finish km'sini izler. `RaceEngine.EndsOf`: parkur varsa start = parkurdaki Start noktaları (yoksa boş; genel Start'a geri düşmez) → Mat Time ve F.Lap boş, Gun Time resmi starttan. `ValidateDistanceCourse`: Start isteğe bağlı (varsa ilk sırada ve 0 km). `DistanceEditorWindow`: `_addStart` ("+ Start Ekle", `AddStart()`), "+ TP Ekle", `HasStart`, `FirstTpIndex`, Start satırında silme; `Load` Start eklemez. Parkuru kaydedilmemiş eski mesafe varsayılan (tüm noktalar) kalır. Testlerde `TestEvents.CreateNew` / `AddStartToCourses`. Önceki: Revizyon 15-B güncellemesi (0.7.5, sabit Finish): `EventRuntime.Finish.cs` — `MainFinish` (sıradaki ilk Finish), `IsMainMachineReader(config)` (noktası Finish olan reader = ana makine), `EnsureMainFinish()` (`Open` sonrası; Finish yoksa en sona "Finish" ekler, salt okunurda yazmaz), `CheckFinishRule` (`SavePoint` ve `SaveCourse` ön denetimi; Finish türü değişmez, Finish varken başka nokta / yeni nokta Finish olamaz); `DeletePoint` Finish'i reddeder. Arayüz: `OpsStatus.Computer(c, sim, mainMachine)` ve `OpsStatus.ComputerLabel(rt, c)` ("Ana Makine"); `EditReader` Finish noktasında bilgisayar satırını gizler (`FormDialog.AddRow` artık satırı döndürür) ve kayıtta bilgisayar adı / IP'yi boş yazar; `DistanceEditorWindow` Finish satırında sütun 2'de "Ana Makine" rozeti (sütun genişliği 74), `ScrollPointsToEndForDiagnostics`; Kontrol Noktaları penceresinde Finish kilitli; `MainWindow.ImportableReaders(rt)` (içe aktarma ekranı yalnızca Start / TP). Revizyon 15-B (0.7.4): şema 10. `Race.Layout` (`StartFinishLayout` Separate = 0 varsayılan / Shared = 1; `races.start_finish_layout`). `RaceEngine.EndsOf(raceId)`: parkurdaki Start / Finish noktaları (yoksa tüm Start / Finish türündekiler), `GetEndPoints`. `StartOf(...)` (eski `ChipStartOf` yerine): Shared'da finish noktası da start adayı — yalnızca ilk geçiş, Min Lap dolmadan ve `FirstCoursePass` (ilk TP) öncesi; finish adayları start geçişinden ve ilk TP'den sonra. `EventRuntime.SaveRace`: Shared için MinLap > 0 zorunlu. `CountAthletesAtPoints`: Start sayısı kullanılan start geçişinin noktası (Shared'da parkurun Start noktası). Çevrimdışı içe aktarma `EventRuntime.ImportPassFile` (`EventRuntime.Offline.cs`; IPICO ham satırı ya da ham CSV'nin alanı, `FindTagLine`; mükerrer = aynı reader'da aynı ham satır, `Db.GetTagLinesForReader`; yeni oturum GUID, `PcReceivedUtc` = içe aktarma anı; `pass_imports` kaydı). Saat: `ClockSyncTracker` (`ClockSync.cs`; canlı okumada `ObserveClock` → PC alış − reader zamanı, son 200 okumanın en küçüğü; tolerans 0,5 sn, en az 5 örnek; simülasyonda ölçüm yok), `GetClockStatus(es)`, `AddClockCheck` (`reader_clock_checks`, güncellenemez), `CheckClockDrift` (yaklaşık 6 sn'de bir, durum değişince Sistem Uyarıları). Arayüz: `DistanceEditorWindow` sağ üstte START / FINISH LOKASYONU (`LayoutValue`, `EndsText`, `ClockText`), `ClockSyncWindow` ve Veri menüsü `ShowPassImportAsync` (`MainWindow.Revision15B.cs`). Tanılama `--r15b`. Revizyon 15 (0.7.3): şema 9, `races` tablosuna `lap_type`, `split_base`, `max_lap_seconds`, `lap_distance_m` (varsayılan 0 = Cumulative / Gun / sınır yok / kullanılmıyor); `Race` kaydında `LapType`, `SplitBase`, `MaxLapSeconds`, `LapDistanceM`. Görünüm hesabı `Timing.Racing.LapCalculator` (`Compute`; bağımsız F.Lap kuralı `FirstLap`; sınır `OutOfRange`): `RaceEngine.Derive` parkur sırasıyla (`SetCourses`, `EventRuntime.PushCourses` — `Rebuild` ve `SaveCourse` sonrası) `AthleteResult.SplitView / SplitSuspicious / FirstLap / FirstLapSuspicious / LapSuspicious` üretir. Resmi `GunTime`, `MatTime`, `Splits` (Gun Time'dan kümülatif; dışa aktarma bunu kullanır) değişmez. `MinLapSeconds` hem eski finish kuralı hem Min Lap Time. Ana tablo `ColumnDef.FirstLapKey` ("FLap") Mat'tan sonra; şüpheli hücre " ⚠". Pencere `DistanceEditorWindow` (`DurationText` / `TryParseDuration`). Lap Distance yalnızca kaydedilir. Tanılama `--r15`. Revizyon 14 güncellemesi (0.7.2): kart şablonunda düzenleme ikonu (`RaceEdit_Click` → `EditCourse` → `ShowDistanceEditor(raceId)` = `DistanceEditorWindow` `single: true`: liste, tur ve en kısa tur gizli). Başlıkta `ManageRacesButton` (dişli, `EditRace_Click` → `ShowDistanceManager`: liste, yeni, sil, ata, grup); `EditRaceButton` ve `Left.Edit` kaldırıldı. Revizyon 14 (0.7.1): Mesafe Düzenle penceresi `DistanceEditorWindow` (`DistanceEditorWindow.cs`), `MainWindow.ShowDistanceManager(modal, selectRaceId)` ve kart kalemi (`EditCourse`) bunu açar; `CourseEditorDialog` kaldırıldı. Liste işlemleri (yeni, sil, ata) `DistanceEditorActions` ile mevcut `EditRace` / `DeleteRaceCoreAsync` / `DeleteGroupCore` / `AssignRaceAsync` çağrılarına gider. Pencere her mesafede sabit Start (0 km) ve Finish (km = `Race.DistanceM`) garanti eder; parkuru olmayan mesafede yarışın mevcut Start/Finish noktaları kullanılır. Kural `EventRuntime.ValidateDistanceCourse` (genel `ValidateCourse` + Start/Finish, km kuralları); `SaveCourse` hâlâ yalnızca genel kuralı uygular (R10 testleri). Kayıt `StructureChanged` ile tablo sütunlarını ve Canlı Geçişler'i yeniler. Tanılama `--r14`. Revizyon 13 (0.7.0): açılışta son açık yarış (`AppSettings.LastEventPath`) otomatik açılır (`MainViewModel.OpenLastEventAsync`, `App.StartupAsync`; `--demo` çalıştırmalarında açılmaz). Dosya yoksa / açılamazsa yeni veritabanı oluşturulmaz, dosya ve ayar değiştirilmez. Veriler zaten her işlemde yarış dosyasına yazılıyordu (WAL, `synchronous=FULL`); 0.6.9'a kadar hata, açılışta bu ayarın okunmamasıydı. Uçtan uca kalıcılık tanılaması `--r13-create` / `--r13-verify` (yalnızca ayrı `--data-root`). Revizyon 12 (0.6.9): sol panel sade. `RaceCard.PanelVisibility`: yalnızca Tüm Sporcular ve mesafe kartları görünür; grup / Kayıtsız / Mesafesi Atanmamış kartları `Races` listesinde kalır (süzgeç altyapısı). Düzenle penceresi `MainWindow.ShowDistanceManager` (`MainWindow.Revision12.cs`; eski `ShowRaceManager` kaldırıldı). Bağlantı göstergesi `EventRuntime.GetRaceLinkStatus` / `RaceLinkStatus.Evaluate` (gerekli reader = parkur noktasına atanmış, etkin, RaceId 0 ya da bu mesafe; yalnızca Connected online; simülasyonda `Simulation`). `RaceEngine.CountAthletesAtPoints` artık yalnızca geçerli geçişleri sayar (Start = `ChipStartOf` kuralı, TP = resmi starttan sonra, Finish = `FinishTime` olan sporcu). Tanılama `--r12`. Revizyon 11 iletilmedi. Revizyon 10 (0.6.8): mesafe parkuru. Şema 8, `course_points` (race_id, point_id, sort_order, distance_m); `EventRuntime.GetCourse / SaveCourse / ValidateCourse / RacesUsingPoint` (`EventRuntime.Course.cs`). Parkur fiziksel `TimingPoint`lara başvurur: sıra ve km mesafeye özel, ad ve tür noktanın kendisinde (ortak noktada tüm mesafeleri etkiler). Parkuru olmayan mesafe tüm noktaları gösterir (varsayılan). Parkurdan çıkarma noktayı silmez. Sonuç motoru parkuru KULLANMAZ: nokta türleri hâlâ tüm mesafelere uygulanır. Arayüz: `RaceCard.IsExpanded / CoursePoints`, `MainViewModel.ToggleCourse / RefreshCourse`, `CourseEditorDialog`, `MainWindow.Revision10.cs`; geçiş sayısı `RaceEngine.CountAthletesAtPoints`. Tanılama `--r10`. Revizyon 09 (0.6.7): Gun Time = geçerli finish − resmi start (`RaceEngine.OfficialStartOf`; şimdilik parkur mesafesinin start zamanı, gruba özel start Manuel Start ekranıyla eklenecek); Mat Time (eski Chip Time; `AthleteResult.MatTime`, `LivePass.MatTime`) = geçerli finish matı − sporcunun start matı geçişi. Start matı yoksa Mat Time boş — 2026-12-02 onaylı "chip = gun, *" kuralının yerini aldı (aşağıdaki eski açıklamalar bu noktada geçersiz); resmi start yoksa ikisi de boş. Sıralama Gun, eşitlikte Mat (boş olan sona). Ana tablo sırası Gun, Mat, ara geçişler; kayıtlı ayarlar `AppSettings.ColumnLayoutVersion` = 2 ile bir kez taşınır. Excel benzeri tablo: `Styles.xaml` `ExcelGrid` / `ExcelHeader` / `ExcelCell` / `TimeCellText`, `GridLook.Apply` (örtük başlık/hücre stilleri DataGrid.ColumnHeaderStyle'ı bastırdığı için sütun düzeyinde). CSV sütunu `mat_time`. Revizyon 08 kesin (0.6.6): Tag List biçimi TagMap.txt — ilk satır başlık, Num = göğüs no, Tag = Chip ID (`TagListFormatDetector`, tahmin yok). Onay yalnızca temiz listede: tekrar okunan chip, geçersiz/boş chip, boş/hatalı/çakışan göğüs no, okunamayan kayıt ya da boş dosya onayı hem ekranda hem `EventRuntime.ApproveTagList`te engeller (`TagListAnalysis.BlockingReasons`); kayıtlar otomatik silinmez, dosya düzeltilip yeniden yüklenir. Aşağıdaki 0.6.5 açıklaması (içerikten tahmin, tekrarlı listeyi onaylayabilme) artık geçerli değil. Revizyon 08 (0.6.5): Tag List Veri Kontrolü hızlı kontrol ekranı; dosya yapısı (başlık, chip ve göğüs no sütunları) içerikten otomatik algılanır (`TagListFormatDetector`), kullanıcı sütun seçmez; bulunamazsa tahmin yok, onay kapalı. Ana kontrol tekrar okuma (geçerli okuma = benzersiz chip → temiz, ek soru yok); geçersiz/boş/çakışma ikinci seviye uyarı. Aşağıdaki "sütunları kullanıcı seçer; biçim tahmin edilmez" ifadesi 0.6.4 ve öncesi içindi. Veri modeli (0.6.4): sporcuda üç bağımsız alan — parkur mesafesi (`races`, `athletes.race_id`; 0 = atanmamış), yarış grubu (`race_groups`, `athletes.group_id`; 0 = yok; adlar kullanıcı tanımlı, aynı parkurda birden fazla grup olabilir) ve yaş kategorisi (metin). `races.kind` kaldırıldı; şema 7 yükseltmesi 0.6.3'teki "yarış grubu" türlü mesafeleri gruba çevirir, bu sporcuların parkur mesafesi boş bırakılır. Grup değişikliği sonuçları yeniden hesaplamaz. Başlangıç saati, parkur tanımı ve reader ataması henüz yok. Aşağıdaki "sporcu tek bir mesafe/gruba bağlı" ve "races.kind, şema 6" ifadeleri 0.6.3 için geçerliydi. Revizyon 06 (0.6.3): mesafeler İçe Aktar'daki mesafe / yarış grubu sütunundan oluşur (ad karşılaştırması büyük/küçük harf ve boşluk duyarsız, mükerrer yok); mesafe kendiliğinden atanmaz, gizli "Genel" mesafe yok (race_id 0 = Mesafesi Atanmamış). Sol panel: Tüm Sporcular / mesafeler / Kayıtsız / Mesafesi Atanmamış, sayılar motordaki (veritabanından yüklenen) kayıtlardan, karta tıklayınca süzme. Mesafe türü: parkur mesafesi ya da yarış grubu (races.kind, şema 6). Mesafe silinince sporcular race_id 0'a geçer; sporcu/chip/ham okuma silinmez. Kategori Excel'den, yaş kategorisi hesaplanmaz. Sporcu tek bir mesafe/gruba bağlı. Revizyon 05 (0.6.2): Tag List onayı koşu listesini göğüs numaralarından kurar (her numara bir satır, küçükten büyüğe; ad "Kayıtsız" yalnızca görüntü etiketi, veritabanına yazılmaz; göğüs no sütunu zorunlu; numarasız/çakışmalı chip bağlanmaz). Chip ID ana tablo ve Koşu Listesi'nde gizli, veritabanı / Ham Chip Verileri / hata kayıtlarında duruyor. Onaylı Tag List varsa İçe Aktar yalnızca mevcut göğüs numaralarını günceller, Tag List dışı numaraları ayrı raporlar; onaylı Tag List yoksa eski davranış (yeni kayıt ekleme). Canlı Geçişler 25.000 satırda donmuyor. Revizyon 04 (0.6.1): Veri → İçe Aktar / Dışa Aktar donması giderildi; okuma, eşleştirme, kayıt ve Excel/PDF üretimi arka planda, % ilerleme ve İptal ile; dosyalar geçici adla yazılıp tamamlanınca taşınır; toplu kayıtta arayüz zamanlayıcıları kilit beklemez. Revizyon 03 (0.6.0): Tag List veri kontrolü (sütunları kullanıcı seçer; biçim tahmin edilmez) ve onayla yarış koşu listesi (her chip bir kez; çakışmalar otomatik düzeltilmez; sporcu bilgisi uydurulmaz); Veri → İçe Aktar (sporcu Excel'i, sütun eşleştirme, göğüs numarasıyla eşleştirme, düzenlenebilir sorunlu kayıtlar) ve Veri → Dışa Aktar (gerçek .xlsx; A4 dikey/yatay PDF, logo, sayfa numarası, Türkçe karakter); Canlı Geçişler penceresinde Koşu Listesi / Canlı Geçişler / Bilinmeyen Chipler sekmeleri; eşleştirme değişince ham okumalar yeniden değerlendirilir. Yarış dosyası şema 5 (0.6.3'te 6). Chip ID artık olduğu gibi saklanır (karşılaştırma büyük/küçük harf duyarsız). Aşağıdaki 0.5.x açıklamaları da geçerlidir.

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
