# CHANGELOG.md — Değişiklik Günlüğü

## 2026-12-16 — Sürüm 0.16.6: Revizyon 107 — Saat eşitlemesinde IPICO Dashboard yöntemi ve 10 dakikalık uyarının kök nedeni

Kaynaklar: IPICO Reader Serial Protocol v1.00 (§7.1 Set Date, §7.7 Aux, §7.13 Aux 1 darbe / bip, §7.23 IO), IPICO Dashboard 3.1.0.0 (kurulu dosyanın salt okunur IL incelemesi; program çalıştırılmadı), iPicoWiz analizi (`docs/IPICOWIZ_ANALIZ_RAPORU.md`), kullanıcının günlükleri (14–16.12.2026).

**Bulgular**
- Dashboard'un "Set Time" düğmesi Elite reader'da (9999 bağlıysa) kontrol portuna YALNIZCA tek bir IP-X Set-Date çerçevesi (`ab000701…`) gönderir, saniye sınırına zamanlanmış (ms .920'de saniye+1). Ayrı bir buzzer / ses komutu Dashboard'da YOKTUR. iPicoWiz yalnızca metin `setdate.` kullanır, ses komutu yoktur.
- Protokolde geçici "N kez bip" komutu yok. §7.7 (Aux çıkışı), §7.13 (Aux 1 darbe = chip okuma bip'i) ve §7.23 (IO yapılandırma, "Beep Override") ayarları KALICI belleğe yazılır ve chip okuma sesini değiştirir → GÖNDERİLMEZ.
- YBT bu reader'da IP-X Get-Date'e yanıt alamadığı için (36+ denemede hiç yanıt yok) saati metin `setdate.` ile ayarlıyordu: Dashboard'un gönderdiği çerçeve hiç gönderilmiyordu. İki kısa bip'in bu çerçeveye reader'ın kendi tepkisi olması EN OLASI açıklama — gerçek cihazda DOĞRULANMADI.
- "Yaklaşık 10 dakikada bir Reader saati okunamadı" = desteklenmeyen IP-X Get-Date'in 10 dakikada bir yeniden denenmesiydi ("1 sn içinde yanıt vermedi"). Aynı bağlantıda metin getdate her seferinde yanıtlandı (14–16.12: 2.253 ölçüm, ort. gidiş-dönüş 43 ms, en çok 147 ms). Ayrıca seyrek (günde 1–5) gerçek getdate zaman aşımı vardı; ilk yeniden denemede başarılıydı.

**Değişiklikler (ortak saat motoru — YBT.exe ve Agent aynı `ReaderClockService`; Client Agent'tan gösterir)**
- IP-X Get-Date'e SESSİZ kalan (yanıtsız; "unknown command" ile reddetmeyen, tutarsız yanıt vermeyen) ve help'te getdate / setdate listeleyen reader'da "Zamanı Eşitle" saati Dashboard Elite yöntemiyle ayarlar: tek `ab000701…` (izin listesinde zaten vardı), ölçüm ve DOĞRULAMA metin getdate yeniden ölçümüyle. Reader onayı beklenir ama zorunlu değildir. Reader çerçeveyi reddederse, saat yerinden oynamazsa ya da yanlış ayarlanırsa aynı eşitlemede belgelenmiş metin `setdate.` kullanılır ve o reader için bu program boyunca bir daha IP-X ayarı denenmez. Başarı yalnızca yeniden ölçümde tolerans (±500 ms, DEĞİŞMEDİ) içinde.
- Desteklenmeyen IP-X Get-Date reader başına BİR kez denenir (`IpxMaxUnanswered` 2 → 1) ve sonucu uyarı değil bilgi olarak yazılır ("Revizyon 107: … desteklenmiyor; saat ölçümü metin getdate ile").
- Saat sorgusu başarısızsa kontrollü yeniden deneme: 1 sn sonra yeni bağlantıyla (başka program çakışmasında rastgele 1,5–4 sn); ilk başarısızlık bilgi, ikincisi uyarı. Uyarı türüyle yazılır (SORGU YANITSIZ / BAŞKA PROGRAM ÇAKIŞMASI / YANIT GEÇERSİZ / KONTROL SERVİSİ MEŞGUL / BAĞLANTI HATASI) ve "saat farkı DEĞİL — karar doğrulanamadı" açıklaması taşır; gerçek saat farkı ayrı (ölçülmüş Verdict).
- Zaman aşımında kendi yanıtımızın geç gelip gelmediği en çok 3 sn dinlenir (reader'a bayt yazılmaz): "Yanıt GEÇ geldi: gönderimden N ms sonra" ya da "3 sn içinde de gelmedi" — 1 sn'de yanıt gelmemesinin nedeni günlükte kanıtla.
- Yanıt bekleme süresi 1 sn KALDI: ölçülen en uzun gidiş-dönüş 147 ms (≈7 kat pay); geç yanıt ölçümü sayesinde gerçek cihazda yeniden değerlendirilecek.
- Bilgisayardan ses YOK; ses / IO / Aux / kalıcı ayar komutu YOK; chip okuma sesi ve fiziksel START düğmesi ayarlarına dokunulmaz; veri portuna bayt yazılmaz.

**Revizyon 103 mekanizması neden "çalışmıyor" görünüyordu (günlük kanıtı, 16.12.2026)**
- Sayaç süreç içinde ÇALIŞIYORDU: 0.16.2 / 0.16.3 / 0.16.5'in her açılışında tam 2 satır (14:41 + 14:52, 16:36 + 16:46, 18:08 + 18:18), sonra kesildi; 14:41'den önceki sınırsız 10 dakikalık satırlar Revizyon 103 öncesi sürümdendi.
- Ama sayaç yalnızca BELLEKTEYDİ ve bağlantı anahtarı yerel ağ arayüzünü içeriyordu: program / yarış her açıldığında (ya da arayüz değişince) sıfırlanıyor, sınır 2 olduğundan ikinci deneme her açılışta 10 dk sonra geliyordu. Durum her periyodik denetimde yeniden OLUŞTURULMUYORDU.
- YBT.exe ve Agent aynı kodu ve aynı tercihi kullanır (`ReaderClockService`, IP-X tercihli); her biri kendi belleğinde ayrı öğreniyordu.

**Kalıcı çözüm — reader başına haberleşme yöntemi kaydı (`ReaderCapabilityStore`)**
- YBT.exe `%LOCALAPPDATA%\YBT\reader-yetenekleri.json`, Agent `Config\reader-yetenekleri.json` (yarış dosyasına yazılmaz; IP ve kontrol portu dışında kişisel / yarış verisi yok). Anahtar reader adresi + kontrol portu (yerel arayüz DEĞİL).
- "IP-X Get-Date desteklenmiyor" kararı YALNIZCA kanıtla yazılır: reader çerçeveyi açıkça reddettiyse ya da yanıtsız kalıp aynı bağlantıda metin getdate yanıtlandıysa. Metin getdate de yanıtsızsa bu bağlantı sorunudur: karar VERİLMEZ, kayıt yazılmaz.
- IP-X Set-Date sonucu (getdate ile doğrulandı / etkisiz) da kaydedilir; etkisizse yeni açılışta Set-Date yeniden denenmez.
- Kayıt reader'ın "help" yanıtının özetine bağlıdır (firmware / cihaz değişince geçersiz) ve 30 günde bir yeniden doğrulanır. Bozuk dosyaya YAZILMAZ (yalnızca bellek, uyarı).

## 2026-12-16 — Sürüm 0.16.5: Revizyon 106 — Reader kontrol portunda "başka program bağlı" uyarısı

iPicoWiz analizinin (`docs/IPICOWIZ_ANALIZ_RAPORU.md`) 1. önerisi. iPicoWiz her saat komutu için reader'ın 9999 kontrol portuna yeni bağlantı açar; IPICO Dashboard da aynı portu kullanır. Reader saat yanıtını açık BÜTÜN kontrol bağlantılarına yazar (Revizyon 65'te ölçüldü). YBT bu durumda ölçümü zaten reddediyordu, ama yalnızca genel bir "reader saati okunamadı" günlük satırı kalıyordu.

- `IpicoControlClient.ForeignReplies` + `ForeignRepliesSeen`: başka bir bağlantının sorgusuna verilmiş saat yanıtı (metin `date.` satırı ya da geçerli IP-X tarih çerçevesi). YBT'nin kendi zaman aşımına uğrayan sorgusunun 5 sn içinde düşen geç yanıtı başka program SAYILMAZ; `help` metnindeki "setdate." parçası sayılmaz. Ölçüm reddetme kuralı (`UnsolicitedReplies`) DEĞİŞMEDİ.
- `ReaderClockService.ForeignActivityOf(reader)`: reader (host:kontrol portu) başına son görülme / yanıt sayısı, 10 dk geçerli; günlüğe ayrı uyarı "Revizyon 106: BAŞKA PROGRAM: …" (aynı reader için en çok 5 dk'da bir).
- YBT.exe ortak reader ışığı metni "… · başka program bağlı olabilir" (ayrıntıda açıklama); Agent kartı `ReaderCard.ForeignControl` → Client kartında turuncu ayrı satır.
- Renk standardı DEĞİŞMEDİ (uyarı rengi etkilemez); reader'a hiçbir ek bayt gönderilmez; algılama yalnızca YBT'nin zaten açık olan kontrol bağlantısında (saat ölçülürken) çalışır — YBT saat ölçmüyorsa başka program görülemez.

## 2026-12-16 — Sürüm 0.16.4: Revizyon 105 — Kalite kapısındaki iki aralıklı hatanın kök nedeni

Revizyon 104 kalite kapısı iki kez, değişiklikle ilgisiz iki farklı yerde durdu (üçüncüde geçti). İkisi de tek başına çalıştırınca tekrar etmiyordu; kök nedenler araştırıldı:

- **YBT Client durum yenilemesi (ürün hatası):** kapıdaki Client tanılamasında merkez kapatıldıktan sonra ekran ~70 sn hiç güncellenmedi; günlükte tek hata yoktu, Agent durduruldukten sonraki elle yenileme bile hata kaydetmedi → bir yenileme bitmemiş, yenileme kilidi tutulu kalmıştı. `AgentConnection.RefreshAsync` kilidi yalnızca adımlar bitince bırakıyordu ve Windows hizmet (SCM) sorgusunun süre sınırı yoktu: bir adım askıda kalırsa sonraki bütün yenilemeler sessizce atlanıyor, ekran SON durumu (ör. "Merkezi sunucu: BAĞLI", reader rengi) süresiz gösteriyordu — "doğrulanmamış bağlantıyı Online gösterme" kuralına aykırı. Düzeltme: hizmet sorgusu en çok 5 sn, Agent durum isteği en çok 25 sn (`ServiceQueryTimeout`, `StatusTimeout`); aşılırsa günlüğe yazılır, durum "zamanında alınamadı" sayılır (Client "YBT Agent'a ulaşılamıyor" gösterir), kilit her zaman bırakılır. Hangi adımın askıda kaldığı artık günlükte görünür. O anki askıda kalmanın hangi Windows bileşeninde olduğu KANITLANAMADI (Sistem günlüğünde SCM olayı yok; yük altında 4 / 4 ve tek başına 3 / 3 yeniden üretilemedi).
- **`Revizyon10AppTests.Yalnizca_km_ve_sira_degisince_sonuclar_degismez` (test hatası, ürün doğru):** test parkura Start ekleyip sonucu hemen okuyordu. Sonuçlar arka planda 300 ms'de bir hesaplandığından çoğu zaman eski sonucu okuyup geçiyor, hesap araya girerse Start'lı (doğru) Mat Time'ı görüp başarısız oluyordu. 0.7.6'dan beri yeni mesafe yalnızca Finish ile oluşur; Start eklemek Mat Time'ı DOĞRU olarak değiştirir. Test artık Start + TP + Finish parkurundan başlar, yalnızca km değiştirir ve her değişiklikten sonra `RecalculateNow` çağırır.
- Client tanılaması (`--diag`) 2 yeni denetim: askıda kalan hizmet sorgusu + Agent isteğinde yenileme sınırlı sürede biter, sonraki yenileme atlanmaz.

## 2026-12-16 — Sürüm 0.16.3: Revizyon 104 — Reader veri portu komut kanalı denemesi (IPICO Serial Protocol v1.00)

- **Amaç:** IPICO Reader Serial Protocol v1.00 incelemesi (`docs/IPICO_SERI_PROTOKOL_ANALIZI.md`): `ab00000222` çerçevesi belgeyle birebir doğru (LRC `22`, CR LF) ama Finish R01'in 9999 portu buna hiç yanıt vermedi; 9999 bu reader'da metin komut sunucusu. Seri protokolün denetleyici kanalının VERİ portu (10000) olup olmadığı yalnızca gerçek cihazda, yazarak sınanabilir → kullanıcı onayıyla tek amaçlı tanılama aracı.
- **Yeni araç (kullanıcı çalıştırır):** `YBT.exe --ipico-veri-portu-dene <ip> <klasör> [veri portu]` (`Timing.App.ReaderDataPortProbe`): ortak `ReaderLinkPolicy` ile bağlanır, 15 sn yalnızca dinler, belge §7.2 Get Date çerçevesini (`ab00000222` + CR LF, 12 bayt) TEK KEZ gönderir, 15 sn dinler; bağlantı koparsa bir kez yeniden bağlanıp yalnızca dinler. Sonuç: geçerli Get Date yanıtı (LRC / tarih doğrulanır) / seri protokol hata çerçevesi (`ab..00f?`, LRC doğrulanır) / yanıt yok / bağlantı koptu / gönderilmedi. Bütün satırlar ham hâliyle `veri-portu-deneme.txt`'ye yazılır, chip akışı komuttan önce / sonra ayrı sayılır.
- **Güvenlik:** başka hiçbir bayt gönderilmez (saat ayarı, istatistik, IO, buzzer yok), yeniden deneme yok, reader ayarı / RF / hafıza / firmware değişmez. Revizyon 102 standardının ("veri portuna bayt yazılmaz") TEK istisnasıdır; YBT.exe canlı bağlantısı ve Agent veri portuna yazmaz (kaynak taraması). Yarış sırasında, YBT / Dashboard reader'a bağlıyken çalıştırılmaz.
- Yeni testler: `Revizyon104VeriPortuDenemeTests` (7): dört yanıt türü sahte reader'larla, tam olarak bir komut (12 bayt), chip akışı ve ham satırlar aynen, kopmada yalnızca dinleyerek yeniden bağlanma, bağlanılamazsa gönderilmez, hata çerçevesi belge örneğiyle + LRC, belgedeki çip satırı örneği, kaynakta veri portuna başka yazma yok.
- **Doğrulanmadı:** gerçek reader'da deneme henüz çalıştırılmadı (kullanıcı adımı: `docs/READER_SAAT_DONANIM_TESTI.md` Adım 9).

## 2026-12-16 — Sürüm 0.16.2: Revizyon 103 — Bağımsız mesafe startları, saha GEÇEN SPORCU sayacı, reader saat / bağlantı kök nedenleri

### 1. Bağımsız mesafe başlangıçları (kritik hata)
- **Kök neden (gerçek günlük `tcc-20261215.log`):** 22:35:04 "START verildi: 5K" ile AYNI anda "START verildi (yarış grubu): Genel" yazıldı; "Genel" grubu 5K ve 10K sporcularını birlikte içeriyordu. Motorda grup startı mesafe startının önüne geçer (`RaceEngine.OfficialStartOf`), bu yüzden 22:41'de verilen 10K startına rağmen 10K sporcuları 5K'nın saatinden hesaplandı. Hata reader kartındaki START hazırlığındaydı (Revizyon 81 `StartPrepCandidates`): Revizyon 82 panelinin "yalnızca mesafeye özgü grup" kuralı orada yoktu.
- **Düzeltme:** birden çok mesafede sporcusu olan grup (`EventRuntime.SpansDistances`) hiçbir START yolunda (reader kartı START, YARIŞ START, fiziksel START düğmesi — hepsi `StartTargets`) hedef olmaz; böyle bir hedef gelirse günlüğe yazılıp atlanır. Mesafeye özgü tek grup hedefi korunur. Elle Start penceresinde böyle bir grup seçilirse onay penceresi hangi mesafeleri etkileyeceğini açıkça yazar (özellik kaldırılmadı). Önceden verilmiş startlar, ham chip kayıtları değişmez; her mesafenin startı yeniden açılışta korunur.
- Test: `Revizyon103BagimsizMesafeStartTests` — 5K / 10K / 21K farklı saatlerde, ortak reader ve üç mesafeyi kapsayan ortak grupla; biri başlarken diğerleri başlamaz, sonra başlayan diğerini değiştirmez, yeniden açılış.

### 2. YBT Client GEÇEN SPORCU sayacı
- **Kök neden:** sayaç yalnızca ana YBT.exe'nin merkeze gönderdiği canlı anlık görüntüden besleniyordu; bu bilgisayardaki günlükte gönderim 404 ve sonra 403 ("Bu kimliğin web sonuçları yetkisi yok") ile hiç ulaşmamıştı → Client sayacı artmadı. Agent'ın elinde chip ↔ sporcu listesi yoktu; kendi okumalarını sayamıyor, internetsiz çalışamıyordu.
- **Düzeltme:** "Yarışı Sunucuya Gönder" paketine sporcu ↔ chip listesi (iç sporcu kimliği, mesafe, grup adı, chip; ad / göğüs no / telefon / e-posta / doğum tarihi YOK) ve mesafe başına Min Lap eklendi. Sunucu geçiş 12 (`ybt_race_chip_maps`, `ybt_device_passed`; yalnızca ekleme), `GET /api/v1/device/chip-map` (cihaz anahtarı; yalnızca o bilgisayarın mesafeleri). Agent listeyi `Config\chip-listesi.json`'a yazar ve kendi yerel `chip_reads` kayıtlarından sayar (`PassedCounter`): mesafe ve nokta rolü başına her kayıtlı sporcu BİR kez (birden çok chip / tekrar okuma / aynı noktadaki birden çok reader tekrar saymaz), yalnızca güncel deneme, resmi start − 2 sn'den sonraki okumalar, başlamamış mesafe 0, ortak Start / Finish'te FINISH yalnızca start + Min Lap'ten sonra; bilinmeyen chip sayılmaz. İnternet yokken ve Agent yeniden başlayınca sayım sürer. Ham okuma sayısı ile tekil sporcu sayısı ayrı. Yerel sayım yapılamıyorsa merkez değeri ve nedeni gösterilir. Web Admin Canlı Veriler bilgisayar tablosunda "Geçen sporcu (yerel)".
- **Kullanıcı adımı:** daha önce gönderilmiş yarış bir kez "güncelleme gerekir" görünür; saha yerel sayıma yarış YBT'den yeniden gönderilince geçer. Canlı anlık görüntünün 403 hatası için YBT.exe'de Ayarlar → Merkezi Sunucu → Sunucuyla Eşleştir (yönetim eşleştirmesi, Revizyon 87) gerekir.
- Testler: `Revizyon103GecenSporcuSayimTests`, `Revizyon103GecenSporcuAgentTests` (gerçek AgentRuntime), Server `WebAdminTests` (Revizyon103Tests.cs), App `Revizyon103ChipListesiTests`.

### 3. Reader saati: "−0,69 sn SAAT FARKI" uyarısı
- **Kök neden:** sistem uyarısı canlı chip paketinin bilgisayara VARIŞ anını reader'ın zaman damgasıyla ve WINDOWS saatiyle karşılaştırıyordu. Bu fark = (reader − Windows) − (gönderme + ağ gecikmesi); NTP kullanılmıyordu ve gecikme saat farkı sayılıyordu. Aynı akşamki doğrudan ölçüm (kontrol portu getdate, NTP'ye göre) reader'ı NTP'ye eşit buldu (22:34 eşitleme −1 ms; 22:37 reader − Windows −631 ms ±50 ms) → Windows saati NTP'den ~0,63 sn ilerideydi, kalan ~0,06 sn paket gecikmesiydi. Bu bilgisayarda `w32tm /stripchart` bugün Windows'u TÜBİTAK UME'den ~0,35 sn ileride ölçtü.
- **Düzeltme:** sistem uyarısı artık ortak saat kararını (`ReaderClockReport.Verdict`: önce doğrudan ölçüm, NTP referansıyla) kullanır. Canlı chip tahmini tek yönlü bir sınırdır: reader'ın NTP'nin GERİSİNDE görünmesi gecikmeden ayrılamaz → "zaman eşit değil" DENMEZ (karar "sınırda / doğrulanmadı"; yeşil de verilmez); İLERİDE görünmesi gecikmeyle açıklanamaz → gerçek uyuşmazlık. Doğrudan ölçüm iki yönlü kalır. Tolerans (500 ms) değişmedi. Uyarı metni Windows − NTP, reader − NTP ve (iki ölçüm birlikte varsa) aktarım gecikmesini AYRI yazar (`ReaderClockBreakdown`). Ham zaman damgaları ve reader saati değişmez; aktif yarışta otomatik saat değişikliği yok.
- Ortak karar YBT.exe, Agent → Client ve Web Admin'de aynı (`Timing.Clock.ReaderClockMath`).

### 4. Reader kırmızı / yeşil arasında gidip gelmesi ve bağlantı kopmaları — kanıtlar
- **Bu bilgisayarın Ethernet bağlantısı (Windows Sistem günlüğü, ağ kartı sürücüsü):** 14–16 Aralık arasında 48 kez "Network link is disconnected"; bağlantı her seferinde 10 Mbps, 100 Mbps ya da 1 Gbps ile yeniden kuruldu (şu an 100 Mbps). YBT'deki veri + kontrol portunun AYNI ANDA koptuğu anlar (23:37:48, 23:51:22) ve 20:36–20:40 arasındaki saat okuma hataları bu olaylarla saniyesine kadar örtüşüyor. Kaynak reader değil, bu bilgisayarın fiziksel bağlantısıdır (kablo / switch portu / ağ kartı; kartta "Energy Efficient Ethernet" ve "güç tasarrufunda hızı düşür" açık). Windows ağ ayarları DEĞİŞTİRİLMEDİ; yalnızca öneri (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 8).
- Ölçüm başarısız olunca eski ölçümle yeşil verilmez (Revizyon 99, bilerek) → bir sonraki başarılı ölçüme kadar kırmızı; 15.12'de 1329 başarılı ölçüme karşı 12 yanıtsız ölçüm ve 35 "meşgul" yanıtı.
- **Desteklenmeyen komut:** reader IP-X Get-Date (`ab00000222`) çerçevesine hiç yanıt vermedi (0 başarı, 23 yanıtsız); YBT 10 dk'da bir yeniden gönderiyordu. Artık üst üste 2 yanıtsız denemeden sonra o reader'a bu program çalıştığı sürece IP-X GÖNDERİLMEZ (`ReaderClockService.IpxMaxUnanswered`); metin getdate / setdate kullanılır. Destekleyen reader'da Revizyon 100 davranışı aynı.
- Aynı reader'a eş zamanlı kontrol komutu: süreç içinde reader başına tek komut sırası (Revizyon 101, statik kapı); günlükte başka bir programın yanıtı ("istenmeyen yanıt") görülmedi. Eşitlemeden sonra cihaz saati yeniden okunarak doğrulanır (Revizyon 65 / 99; başarı yalnızca yeniden ölçüm tolerans içindeyse). Bip: Revizyon 101'deki gibi (YBT ses komutu göndermez).
- **60 dakikalık tanılama:** `YBT.exe --reader-kararlilik <ip> <klasör> [dakika] [veri portu] [kontrol portu]` (`ReaderStabilityMonitor`): veri portunu ortak taşıyıcıyla YALNIZCA dinler, kopmaları türüyle, en uzun chip'siz süreyi, 30 sn'de bir reader − NTP (yalnızca getdate; saat değişmez, IP-X gönderilmez) ve AYRICA Windows − NTP farkını, karar değişimlerini ve bu bilgisayarın ağ kartı bağlantı olaylarını tek zaman çizgisinde yazar (`kararlilik.csv`, `kararlilik-ozet.txt`). Kullanıcı çalıştırır; o sırada YBT'nin aynı reader'a bağlı olmaması gerekir.
- Testler: `Revizyon103SaatKokNedenTests` (gerçek olayın canlandırılması: Windows NTP'den 630 ms ileride, reader NTP'ye eşit → uyarı yok, bileşenler ayrı; pasif tek yönlü karar; IP-X en çok 2 kez; tanılama aracı sahte reader'larla).

## 2026-12-15 — Sürüm 0.16.1: Revizyon 102 — Evrensel reader veri bağlantısı standardı (kalıcı TCP bağlantısı)

- **Kök neden (gerçek günlük, `tcc-20261215.log`, 0.15.9 / 0.16.0, Finish R01, Ethernet):** veri bağlantısı (10000) 26 sn – 12 dk düzensiz aralıklarla "Unable to read data from the transport connection" + Windows WSAETIMEDOUT (10060) ile kopuyor, 1 sn sonra yeniden bağlanıyordu. Uygulamada "veri yoksa kes" kuralı ya da okuma zaman aşımı YOKTU; bağlantıyı kesen, ortak taşıyıcıdaki (`TcpLineTransport`, YBT.exe + Agent) çok sert TCP canlılık ayarıydı: 10 sn boşta, sonra 5 sn arayla YALNIZCA 3 yoklama — reader'ın TCP yığını ~25 sn'lik bir pencerede üç yoklamaya üst üste yanıt vermezse Windows bağlantıyı kendisi kesiyordu. Kopma anlarında reader 9999 kontrol portundan saat sorularını normal yanıtlıyordu (ör. 21:30:46 ölçüm başarılı → 21:30:50 veri bağlantısı "zaman aşımı" → 21:30:51 yeniden bağlı); yani reader ve kablo çalışıyordu. Yoklamaların neden yanıtsız kaldığı paket yakalama olmadan kesin değildir (kanıt olmadan neden uydurulmadı).
- **IPICO Dashboard incelemesi (değiştirilmeden):** veri soketinde işletim sistemi canlılık yoklaması ve okuma zaman aşımı KULLANMAZ (yalın asenkron okuma, `LingerState(false,0)`); reader'ı yalnızca 40 sn boyunca ne chip ne saat yanıtı gelmezse kopuk sayar (saat 2 sn / 30 sn'de bir sorulduğundan reader canlıyken kopmaz).
- **Ortak çözüm — `Timing.Reader.ReaderLinkPolicy` (bütün reader'lar: YBT.exe doğrudan, Agent saha; Start / TP / Finish / ortak Start-Finish; sonradan eklenen her reader; IP / ad / bilgisayar ayrımı YOK):** chip gelmemesi kopma değildir (okuma zaman aşımı yok, reader'a bayt yazılmaz); gerçek kopma = reader'ın kapatması / sıfırlaması ya da ağ düzeyinde ~60 sn boyunca HİÇBİR TCP yanıtı olmaması (20 sn boşta + 10 yoklama × 4 sn; herhangi bir yanıt sayacı sıfırlar — tek tük kaybolan yoklama bağlantıyı KESMEZ). Kopmanın türü günlükte ayrı yazılır (reader kapattı / sıfırladı / ağ sessiz / bu bilgisayarda kesildi). Gerçek kopmada otomatik yeniden bağlanma ve her reader'ın bağımsız oturumu değişmedi. Saat sorgusu / eşitleme kontrol portundan (9999, reader başına tek komut sırası — Revizyon 101) yapılır, veri bağlantısına dokunmaz.
- **Uzak reader sahipliği:** yarış merkeze bağlıyken saha bilgisayarına atanmış merkezi envanter reader'ının veri bağlantısının sahibi o bilgisayardaki YBT Agent'tır; ana YBT.exe "Tümünü Bağla"da bu reader'a ikinci TCP bağlantısı AÇMAZ (nedeni reader olaylarına yazılır; okumalar merkez üzerinden gelir). Merkezsiz kurulumda ve reader satırından tek tek bağlanmada eski davranış korunur. Web Admin reader'a bağlanmaz (değişmedi).
- **Gerçek reader ölçümü (yalnızca dinleyen, reader'a bayt yazmayan 3 paralel veri bağlantısı, 30 dk):**
- 21:32:50–22:02:50: eski ayar (10 sn + 3 × 5 sn), yeni ayar (20 sn + 10 × 4 sn) ve keepalive'sız bağlantının HİÇBİRİ kopmadı (0 / 0 / 0; chip okutulmadı, 0 satır). Aynı pencerede kullanıcının YBT.exe'si de kendiliğinden kopmadı (21:46:48'deki tek olay elle bağlantı kesme). Sorun bu 30 dk'da TEKRARLANMADI; bu ölçüm yeni ayarın kopmaları önlediğini KANITLAMAZ, yalnızca yeni ayarın bağlantıyı bozmadığını gösterir.
  - Neden çıkarımı (kanıta dayalı): YBT veri portuna hiç veri yazmadığından Windows'un gönderdiği tek paket canlılık yoklamasıdır; okuma zaman aşımı da tanımlı değildi. Bu durumda okumanın WSAETIMEDOUT ile bitmesinin tek yolu canlılık yoklamalarının yanıtsız kalmasıdır → kesen, sert keepalive ayarıydı. Yoklamaların zaman zaman neden yanıtsız kaldığı (reader TCP yığını / ağ) paket yakalama olmadan bilinmiyor.
- **Değişmeyenler:** renk standardı (chip gelmemesi rengi değiştirmez), ham okumalar / yerel veritabanı / merkezi aktarım kuyruğu, mükerrer kuralı, Client sayaçları ve canlı chip tablosu, saat eşitleme kuralları. Reader'ın kayıt kurtarma komutları (replay) doğrulanmadığından KULLANILMADI — kopma anında reader'ın gönderip YBT'nin alamadığı okuma kurtarılamaz (Agent / YBT.exe yerel kayıtları korunur).
- Yeni testler: `Revizyon102ReaderBaglantiTests` (6) ve `Revizyon102SaatVeriAyrimiTests` (1): politika değerleri ve sokete uygulanması, okuma zaman aşımı yok, kopma türleri; bütün gerçek reader bağlantılarının ortak taşıyıcıdan geçmesi ve kaynakta başka keepalive ayarı olmaması; 30 sn sessizlik sonrası bağlantı korunur ve ilk chip alınır; 20 reader eş zamanlı (farklı port / adres biçimi), biri sıfırlanınca yalnızca o yeniden bağlanır, diğerleri kesintisiz; kapalı reader açılınca kendiliğinden bağlanma; merkezde Agent'a ait reader'a ikinci bağlantı yok (merkezsizde eski davranış); chip akarken saat ölçümü + eşitleme veri bağlantısını kesmez.

## 2026-12-15 — Sürüm 0.16.0: Revizyon 101 — "perl server down" zaman eşitleme hatası ve kontrol portu komut yönetimi

- **Kök neden (gerçek günlükten, `tcc-20261215.log`, Finish R01):** 20:36–20:38 arasında reader yeniden başlıyordu (veri portu 10000 reddediyor / ulaşılamıyor). 20:38:41'de bağlantı geri geldi; 20:38:43'teki ilk ölçümde reader'ın kontrol servisi henüz hazır değildi ve `help` ile IP-X okumasına "Sorry, perl server down, try again later" yanıtı verdi. YBT bu GEÇİCİ yanıtı help önbelleğine **kalıcı** yazdı (boş olmayan her yanıt saklanıyordu, hiç silinmiyordu) ve IP-X'i 10 dk "desteklenmiyor" saydı. 20:38:58'den itibaren getdate ölçümleri normaldi (±46 ms) ama her "Zamanı Eşitle" help'i yeniden sormadan önbellekteki hata metnine bakıp "help setdate'i listelemiyor" diyerek setdate GÖNDERMEDEN reddetti. Yani sorun firmware değil, geçici hata yanıtının cihaz yeteneği sanılmasıydı.
- **Düzeltme (ortak motor `Timing.Clock` — YBT.exe, Client → Agent ve Web Admin uzaktan komutu → Agent aynı kodu kullanır):**
  - "perl server down" / "try again later" GEÇİCİ hata olarak tanınır (`IpicoControlProtocol.IsTransientServiceReply`, `ReaderBusyException`); kalıcı firmware uyumsuzluğu sayılmaz, önbelleğe alınmaz, IP-X'i devre dışı bırakmaz.
  - Geçici hatada kontrol bağlantısı (yalnızca 9999) güvenle kapatılıp yeniden kurulur ve artan kısa beklemelerle (0,5 / 1 / 2 sn) en çok 3 kez yeniden denenir; hepsi başarısızsa "kalıcı bir firmware uyumsuzluğu DEĞİLDİR — kısa süre sonra yeniden deneyin" iletisiyle setdate gönderilmeden durur. Chip veri bağlantısına (10000) dokunulmaz.
  - help önbelleği yalnızca DOĞRULANMIŞ yeteneği (getdate + setdate listelendi) kalıcı tutar — aynı reader + yerel arayüz için help her Eşitle'de yeniden gönderilmez. Saat komutlarını listelemeyen yanıt 5 dk sonra yeniden sorulur; geçici yanıt hiç tutulmaz. Doğrulanmış destek yoksa setdate / IP-X saat ayarı GÖNDERİLMEZ (değişmedi).
  - Aynı fiziksel reader'ın 9999 portuna komut sırası artık SÜREÇ GENELİNDE tektir (önceden servis nesnesi başına): otomatik saat denetimi, Zamanı Eşitle, uzaktan komut, karşılaştırma araçları aynı reader'a aynı anda komut yazamaz. Farklı bilgisayarlardaki programların çakışması engellenemez, yalnızca algılanır (beklenmeyen yanıt → ölçüm reddedilir, değişmedi).
  - Eşitleme sırasında geçici yanıt gelirse eşitleme baştan (önce ölçüm) yapılır; saat yalnızca gerekiyorsa ayarlanır, her başarılı eşitlemeden sonra reader saati yeniden ölçülür. Yarış sürerken saat değiştirme kuralları aynen geçerli.
- **IPICO Dashboard incelemesi (değiştirilmeden; derlenmiş kod okunarak):** kontrol bağlantısını açınca `showversions` gönderir, saati 2 sn'de bir (3 okumadan sonra 30 sn) okur; "perl server down" için özel bir işlem YOK. "Set Time" düğmesi saati bir sonraki saniye sınırına zamanlayıp YALNIZCA tek komut gönderir: `Ipico.GetSetDateCmnd(şimdi + 1 sn)` = IP-X Set-Date `ab000701<yyMMdd><gün><HHmmss><LRC>` (Elite tipinde 9999 kontrol portuna, diğer tipte veri portuna). Ayrı bir bip / buzzer / ses komutu Dashboard'un hiçbir yerinde YOK (`ab000309…` çerçeveleri bip değil, mesaj kipi / arm-disarm; YBT bunları göndermez).
- **Reader'ın iki kısa bip sesi:** Dashboard ayrı ses komutu göndermediğinden bip, reader'ın saat ayarı çerçevesine KENDİ tepkisi olmalıdır (çıkarım; gerçek reader'da DOĞRULANMADI). YBT, IP-X reader'da Dashboard'la bayt bayt aynı tek Set-Date çerçevesini gönderir; ayrı ses komutu UYDURULMADI, bilgisayardan / Windows'tan ses çalınmaz. Otomatik saat denetimi yalnızca okur (ayar çerçevesi göndermez) → bip olmaz; kırmızı → yeşil geçişi ses üretmez. Fark zaten ±50 ms içindeyse YBT saati değiştirmez (çerçeve gönderilmez → bip olmaz; Dashboard her basışta gönderir). Metin `setdate.` yolunda bip olup olmadığı bilinmiyor.
- Yeni testler: `Revizyon101PerlServerDownTests` (8): geçici yanıt tanıma, reader açılırken gelen perl down sonrası Eşitle'nin setdate göndermesi (gerçek olay yeniden üretildi), doğrulanmış yetenekte help'in yeniden gönderilmemesi, eşitleme ortasında geçici yanıtın yeniden denenmesi, sürekli hata = 4 deneme / 4 bağlantı / setdate yok / "kalıcı değil" iletisi / hata geçince hemen çalışma, perl down'ın IP-X'i devre dışı bırakmaması ve tek `ab000701` çerçevesi, help saat komutlarını listelemezse setdate yok, kaynakta bilgisayar sesi yok. Sahte sunucu `FakeIpicoControlServer.BusyReplies`.

## 2026-12-15 — Sürüm 0.15.9: Revizyon 100 — IPICO Dashboard referansıyla reader zaman eşitleme

- **IPICO Dashboard incelendi (değiştirilmeden, çalıştırılmadan; derlenmiş kod okunarak):** Dashboard Elite reader saatini kontrol portundan (9999) iki IP-X çerçevesiyle okur / ayarlar: saat okuma `ab00000222` (yanıtta saniyenin YÜZDE BİRİ var) ve saat ayarı `ab000701<yyMMdd><haftanın günü><HHmmss><LRC>`; reader ayarı `ab…000121` ile onaylar, Dashboard 200 ms sonra saati yeniden okur. Fark Windows saatine göre (NTP yok, gidiş-dönüş düzeltmesi yok). Ayrı bir bip / buzzer komutu YOK — bip sesi büyük olasılıkla reader'ın saat ayarı komutuna kendi tepkisi (gerçek reader'da doğrulanmadı). SSH (plink / pscp) ile firmware / yama yükleme yolu YBT'de KULLANILMADI.
- **Yeni ölçüm yöntemi (ortak motor `Timing.Clock`, YBT.exe + Agent + Client):** reader help'te saat komutlarını listeliyorsa önce aynı bağlantıda IP-X okuması metin `getdate` ile ÇAPRAZ DOĞRULANIR (aralıklar kesişmeli); tutarlıysa ölçüm ve eşitleme IP-X ile yapılır (saniye geçişi beklemeden, 5'e kadar sorgu, en dar aralık). Desteklemeyen / tutarsız / yanıt vermeyen reader'da eski yöntem (getdate / setdate) aynen sürer, IP-X saat AYARI gönderilmez. Eşitlemede reader onayı (ACK) gelmezse başarı gösterilmez; her eşitlemeden sonra saat yeniden ölçülür. Tolerans değişmedi (500 ms).
- **Kendiliğinden kırmızı / yeşil değişiminin kök nedeni (gerçek günlükten, 814 ölçüm):** (1) metin getdate yalnızca tam saniye verir ve reader yanıtı ~42 ms'de işler; okuma anı bu aralıkta bilinmediğinden ardışık ölçümler ±42–45 ms sallanıyordu (IP-X yüzde bir saniye çözünürlükle bunu ortadan kaldırır). (2) Ölçüm uzun ömürlü kontrol bağlantısının tekdüze zaman çizgisine, NTP farkı Windows duvar saatine göreydi; ikisi karıştırıldığından Windows saati kaydıkça (bu bilgisayarda NTP'ye göre +0,75 … +0,94 sn) hesaplanan fark −11 … +174 ms testere dişi çiziyor, NTP yenilenince / yeniden bağlanınca sıfırlanıyordu. Şimdi reader ve NTP aynı tekdüze çizgide karşılaştırılır. (3) NTP ölçümünün yaşı belirsizliğe eklenmiyordu; artık ekleniyor (dürüst belirsizlik; "eşit değil" ile "doğrulanamadı" ayrımı korunur).
- **Donanım karşılaştırma aracı (salt okunur):** `YBT.exe --ipico-izle <ip> <klasör> [dakika]` — 30 sn'de bir aynı bağlantıda IP-X ve getdate ile ölçer, NTP'ye göre fark / belirsizlik / karar yazar (`saat-izleme.csv`), özet 0 / 5 / 15 / 30 / 60. dk farkları, sapma eğimi, kendiliğinden karar değişimleri ve başarısız sorgular (`saat-izleme-ozet.txt`). Reader saatini değiştirmez. Kullanıcı test adımları: `docs/READER_SAAT_DONANIM_TESTI.md`.
- **Değişmeyenler:** bilgisayardan ses yok; reader hafızası / firmware / ağ ayarına dokunulmaz; Windows saati değiştirilmez; yarış sürerken saat değiştirilmez; veri portu (10000) bağlantısı kesilmez; Dashboard dosyaları değiştirilmedi.
- Yeni testler: `Revizyon100DashboardSaatTests` (8): çerçeveler Dashboard ile bayt bayt aynı + LRC / alan denetimi, IP-X dar aralık, çapraz doğrulama sonrası IP-X ölçüm + eşitleme, desteklemeyen reader'da eski yöntem (IP-X ayarı gönderilmez), ACK yoksa başarı yok, ölçüm ve NTP'nin aynı çizgide karşılaştırılması, izleme özeti, kaynakta ses / SSH / belgesiz IP-X yok. `Revizyon63` / `Revizyon98` salt okunur komut denetimleri IP-X okumasını da kabul eder.

## 2026-12-15 — Sürüm 0.15.8: Revizyon 99 — YBT Client zaman eşitleme, GEÇEN SPORCU sayacı ve ekran boyutlandırma

- **Saat yanıp sönmesi (kök neden):** her 30 sn'lik ölçümün belirsizliği farklıydı; fark tolerans sınırına yakınsa karar ölçümden ölçüme kırmızı / yeşil değişiyordu. Ayrıca ölçüm başarısız olunca önceki (15 dk geçerli) ölçüm kullanılmaya devam ediyordu. Şimdi ortak saat motoru (`Timing.Clock`, YBT.exe + Agent) her ölçümü dört karara ayırır: ZAMAN EŞİT, ZAMAN EŞİT DEĞİL, sınırda (ölçüm hassasiyetiyle karar verilemiyor) ve referans yok. Sınırdaki ölçüm ya da önceki karardan farklı sonuç en çok 2 EK ölçümle (ve bir kez hassas NTP yenilemesiyle) doğrulanır; en dar aralıklı ölçüm kullanılır. Başarısız ölçüm bir kez yeniden denenir; yine başarısızsa eski ölçüm ve karar SİLİNİR (eski ölçümle yeşil yok). Tolerans DEĞİŞMEDİ (500 ms).
- **"1 sn fark varken ZAMAN EŞİT" (kök neden):** ekranda iki saat ayrı ayrı saniyeye kırpılıyordu (ör. 12:00:00,98 ↔ 12:00:01,02 → görünen 1 sn, gerçek 40 ms). Client saatleri artık aynı ölçüm anına hizalı ve saniyenin onda biriyle; altında gerçek fark ve ölçüm belirsizliği ("Fark (reader − NTP): +0,040 sn (±0,03 sn)").
- **Client durum metinleri:** "ZAMAN EŞİT", "ZAMAN EŞİT DEĞİL (fark …)", "ZAMAN DOĞRULANAMADI (tolerans sınırında / güvenilir NTP referansı yok / reader saati okunamadı)", "READER SAATİ DOĞRULANIYOR…", "ZAMAN EŞİTLENİYOR…". Renk standardı değişmedi (siyah bağlı değil, kırmızı eşit değil / doğrulanamadı, yeşil veri + doğrulanmış saat). YBT.exe ışık metni aynı ayrımı yapar ("Bağlı · zaman eşit değil" / "Bağlı · zaman doğrulanamadı").
- **Turuncu "ZAMANI EŞİTLE" düğmesi:** yalnızca reader bağlı ve zamanı eşit değil / doğrulanamadıysa görünür; eşitse ya da bağlı değilse görünmez. Güvenilir NTP yoksa, yarış sürüyorsa ya da yarış durumu doğrulanamıyorsa düğme görünür ama PASİF ve nedeni kartta yazılır. Basınca "ZAMAN EŞİTLENİYOR…", ardından mevcut ortak eşitleme (yeniden ölçüm dahil); eşitse yeşil olur ve düğme kalkar, değilse kırmızı kalır, neden kartta yazılır (beyaz Windows penceresi YOK), yeniden denenebilir. Otomatik saat değişikliği yok; veri bağlantısı ve aktarım etkilenmez. Yeni reader komutu YOK (yalnızca belgelenmiş `getdate` / `setdate`).
- **Dördüncü sayaç GEÇEN SPORCU (mavi):** OKUNAN CHIP · AKTARILAN · BEKLEYEN · GEÇEN SPORCU. Sayı Client'ta HESAPLANMAZ: ana YBT.exe'nin canlı anlık görüntüsündeki resmi geçişlerden (R96; geçişler artık rolüyle — start / checkpoint / finish — ve mesafenin yarış denemesiyle) sunucu, bilgisayarın atandığı noktalar için sayar ve heartbeat yanıtında verir. Aynı sporcunun tekrar okumaları, birden çok chip'i, bilinmeyen chip, min süre / start öncesi okumalar, manuel ve tahmini dereceler, DQ / DNS sayılmaz (YBT motorunun kuralları); ortak START / FINISH'te roller ayrı sayılır, rolü bilinmeyen eski kayıt ortak halıda sayılmaz. Yeni yarış denemesinde (sıfırlama) eski denemenin sayısı gösterilmez, sayaç 0'dan başlar. Sunucu kesilince son doğrulanmış değer "Güncel değil — son doğrulama SS:dd:ss" notuyla kalır, Agent diske yazar (Client / Agent yeniden başlasa da), bağlantı gelince kendiliğinden güncellenir.
- **Client ekranı:** dört sayaç tek satır, eşit genişlik, sayılar ve başlıklar kutuya göre ölçeklenir (kesilme yok); üst bölüm pencere boyutuna göre ölçeklenir, chip tablosu kalan alanı kullanır, yatay kaydırma yok. Pencere çalışma alanından büyük açılmaz.
- **Kurulum:** servis durduktan sonra bu kurulum klasöründen çalışan eski YBT.Agent süreci kalırsa 20 sn beklenir, sonra yalnızca o süreç sonlandırılır; kapanmazsa kurulum durur (eski Agent yeni sürüm gibi çalışmaz). Başlayan Agent'ın sürümü IPC ile doğrulanır (önceki davranış).
- Yeni testler: `Revizyon99SaatKarariTests` (App, 3), `WebAdminTests` (Revizyon99Tests.cs, 2), `Revizyon71AgentTests` GEÇEN SPORCU (Agent, 1) ve güncellenen metinler, `Revizyon99KurulumTests`; YBT Client tanılaması 68 denetim (12 çözünürlük / ölçek birleşimi dahil).

## 2026-12-15 — Sürüm 0.15.7: Revizyon 98 — Reader veri ve kontrol portları ayrıldı

- **Web Admin → Reader'lar → Reader Düzenle:** tek "TCP portu" alanı yerine yan yana iki alan: **Veri portu** (varsayılan 10000, ham chip okumaları) ve **Kontrol portu** (varsayılan 9999, saat okuma / NTP eşitleme / cihaz komutları). İkisi de değiştirilebilir; aynı olamaz; 1–65535. Reader listesinde "Veri Portu" ve "Kontrol Portu" sütunları; Uzaktan Yönetim reader satırında "IP · veri X · kontrol Y".
- **Kaynak koddan doğrulandı:** önceki tek alan (`tcp_port`) Revizyon 92'den beri ham chip VERİ portuydu (9999 veri portu olarak reddediliyordu); kontrol portu her yerde sabit 9999 idi. Mevcut veri portu değerleri DEĞİŞMEDİ (özel yapılandırmalar korunur).
- **Sunucu geçiş 11 (yalnızca ekleme):** ayrı tablo `ybt_reader_ports` (eski tablonun yapısı değişmez). Satırı olmayan mevcut reader = kontrol portu 9999 (önceki davranışla aynı). Alanı göndermeyen eski istemci kayıtlı kontrol portunu silmez. İşlem kaydı iki portu ayrı yazar.
- **API:** envanter anlık görüntüsü, cihaz reader listesi ve Web Admin reader yanıtı `dataPort` ve `controlPort`'u ayrı gönderir; `tcpPort` eski istemciler için korunur. Kontrol portu değişince envanter revizyonu artar.
- **Agent:** iki portu merkezden kendiliğinden alır (yeniden eşleştirme yok); chip okuması veri portundan, saat okuma / eşitleme / "Kontrol portunu test et" reader'ın kendi kontrol portundan. Veri portu = kontrol portu ise "PORT YAPILANDIRMA HATASI", bağlanılmaz. Yalnızca kontrol portu çalışan reader hazır GÖSTERİLMEZ (veri bağlantısı yok → siyah).
- **YBT.exe:** merkezi envanterden kontrol portunu okur (açılışta ve envanter yenilenince); mevcut yarışın reader kaydı DEĞİŞMEZ, yarışı yeniden oluşturmak gerekmez. Saat ölçümü / eşitlemesi reader'ın kendi kontrol portuna; envanterde değer yoksa (yerel reader, eski sunucu) 9999. Gerçek yarışta veri portu reader'ın kontrol portuyla aynıysa veri bağlantısı açılmaz. Client portları Agent üzerinden alır (kod değişikliği yok).
- Yeni testler: `WebAdminTests` (Revizyon98CiftPortTests.cs, 3), `Revizyon98CiftPortAgentTests` (gerçek Agent kodu, iki sahte kontrol sunucusu), `Revizyon98CiftPortTests` (App, 3). Geçiş sayısı testi 10 → 11.

## 2026-12-15 — Sürüm 0.15.6: Revizyon 97 — Web Admin "Uzaktan Yönetim" (Revizyon 96 talebinin 2. aşaması)

- **Web Admin → Uzaktan Yönetim artık etkin.** 20 bilgisayar + 20 reader tek ekranda kartlarla: bilgisayar adı, IP, çevrimiçi / çevrimdışı, son bağlantı, atanmış yarış / mesafe / kontrol noktası, reader ışıkları, Agent / Client sürümü ve durumu, işlemci / bellek / boş disk, chip sayaçları (okunan / aktarılan / bekleyen), süren komut sayısı. Karta tıklayınca yönetim paneli: ayrıntılar, Agent / Client işlemleri, reader başına işlem seçimi ve son komutlar (gönderilme, cihaza ulaşma, başlama, tamamlanma zamanları ve sonuç ayrıntısı).
- **Komutlar yalnızca önceden tanımlı 21 YBT işlemi** (serbest komut / PowerShell / CMD YOK): reader durumu, bağlan, bağlantıyı kes, yeniden bağlan, veri portu testi, kontrol portu testi (yalnızca belgelenmiş `help` / `getdate`), saati oku, NTP denetimi, saati eşitle, son okumalar (ham satır gönderilmez); Agent durumu, güvenli yeniden başlatma, görevi yenile, bekleyenleri yeniden gönder, sunucu / ağ testi, son günlük satırları, sürümler; Client durumu, aç, yeniden başlat.
- **Teslim mevcut güvenli bağlantıyla:** Agent komutları heartbeat yanıtında alır (saha bilgisayarında yeni port AÇILMAZ); cihaz anahtarı + HTTPS kuralları aynı. Agent komutu almadan önce sunucuya "alındı" der, sunucu süreyi / iptali yeniden denetler; izin yoksa UYGULANMAZ. Komut kimliği uygulamadan önce diske yazılır: aynı komut Agent yeniden başlasa da iki kez uygulanmaz. Sonuç sunucuya ulaşana kadar diskte bekler. "Başarılı" YALNIZCA Agent işlemi tamamlayıp bildirdiğinde.
- **Süre ve mükerrer:** her komutun geçerlilik süresi var (riskli / bağlantı / Client açma 2 dk, diğerleri 5 dk; en çok 15 dk). Süresi içinde alınmayan komut "Zaman aşımı" olur ve cihaz sonradan bağlansa da UYGULANMAZ; cihaza ulaşıp sonuç bildirmeyen komut süre + 3 dk sonra "doğrulanamadı" notuyla zaman aşımına düşer. Aynı istek iki kez gelirse tek komut; aynı bilgisayar + reader + işlem sürerken yenisi açılmaz. Yalnızca henüz cihaza ulaşmamış komut iptal edilebilir.
- **Yarış güvenliği:** yarış sürerken (resmi start verilmiş) reader saat eşitleme onayla da açılmaz (sunucu reddeder; Agent'taki mevcut saat değiştirme engeli de durur). Bağlantı kesme, yeniden bağlanma, Agent ve Client yeniden başlatma ayrıntılı uyarı + açık onay kutusu ister; yarış sürüyorsa "YARIŞ SÜRÜYOR" uyarısı eklenir. Web Admin'den kesilen reader bağlantısı kalıcıdır (Agent yeniden başlasa da kapalı kalır, kartta "BAĞLANTI WEB ADMIN'DEN KESİLDİ"); "Bağlan" ile açılır. Gun Start, reader hafızası, yazılım güncellemesi uzaktan YAPILMAZ.
- **Agent yeniden başlatma:** yalnızca Windows servisi olarak ve servis kurtarma ayarı (hata sonrası yeniden başlat) varken; Agent önce işaret dosyasını yazar, kontrollü çıkar, Windows servisi yeniden başlatır, sonuç yeniden başladıktan sonra bildirilir. Yerel chip kayıtları ve bekleyen veriler SQLite'ta korunur. Konsol kipinde reddedilir.
- **Client aç / yeniden başlat:** Windows servisi kullanıcı oturumunda program BAŞLATMAZ (güvenlik). Client açıkken Agent'a 2 sn'de bir bağlanır (yerel boru, yönetici yetkisi gerektirmeyen yeni `client-poll` / `client-ack`); istek Client'ın kendi oturumunda uygulanır. Client kapalıysa işlem dürüstçe "başarısız" döner. Client kapalıyken Agent chip okumaya ve aktarmaya devam eder.
- **Yetki ve kayıt:** komut göndermek / iptal yalnızca yönetici rolündeki Web Admin kullanıcısı; izleyici yalnızca görüntüler; cihaz / API anahtarları Web Admin uçlarını kullanamaz. Her komut, iptal, sonuç ve zaman aşımı Log Kayıtları'na (kullanıcı, zaman, bilgisayar / reader, komut, sonuç, hata) yazılır.
- **Durum bilgisi dürüst:** Agent heartbeat'te sağlık bildirir (işletim sistemi, Agent / Client sürümü, Client çalışıyor mu, işlemci %, bellek, disk, Web Admin'den kesilen reader'lar). Çevrimdışı bilgisayarın bilgileri "son bilinen" (soluk; Client / servis durumu "Bilinmiyor"); sağlık bildirmeyen eski Agent'a komut düğmeleri pasif.
- **Turuncu = START vermeye hazır:** YBT.exe'de "Start Vermeye Hazır" yapılan MERKEZİ reader'ın kimliği canlı anlık görüntüyle bildirilir; Web Admin bu reader YEŞİL ise (ve bildirim 90 sn'den eski değilse) turuncu gösterir. Hazırlık start vermez.
- Sunucu geçiş 10 (`ybt_device_commands`, `ybt_device_health`), yalnızca ekleme. Toplu işlemler, "Yarışa Hazırlık" ve imzalı uzaktan güncelleme (3. aşama) GELİŞTİRİLMEDİ — kullanıcı onayı gerekir.
- Bulunan ve düzeltilen hata (geliştirme sırasında, test yakaladı): aynı istek kimliğiyle yinelenen komut isteği var olan komutu döndürmek yerine "aynı işlem sürüyor" (409) veriyordu.
- Yeni testler: `WebAdminTests` (Revizyon 96 2. aşama: yaşam döngüsü, yetki, mükerrer, süre, iptal, geç sonuç, çevrimdışı, yarış güvenliği, turuncu), `Revizyon96UzaktanAgentTests` (gerçek Agent kodu: alındı → izin → bir kez uygulama, ret, kalıcı kesme, yeniden başlatma), `Revizyon96StartHazirTests` (YBT.exe START hazır bildirimi), `Revizyon92DockerTests` (gerçek PostgreSQL + gerçek Agent kodu ile uzaktan komutlar).

## 2026-12-15 — Sürüm 0.15.5: Revizyon 96 — Web Admin "Canlı Veriler" (1. aşama)

- **Web Admin → Canlı Veriler artık etkin.** Yarış seçilir; gerçek kayıtlardan 9 sayaç: toplam ham chip okuması, sunucuya aktarılan, aktarım bekleyen, geçerli sporcu geçişi (YBT resmi; chip / manuel ayrı), bilinmeyen chip, bağlı bilgisayar (son 30 sn heartbeat), bağlı reader, son 1 dakikadaki okuma, aktarım hatası. Ölçülmeyen değer "Bilinmiyor". Çevrimdışı bilgisayarın sayaçları güncel toplama girmez; "son bilinen" olarak ayrı ve italik gösterilir.
- **Chip akışı tablosu:** "Ham Okumalar" ve "Geçerli Geçişler" sekmeleri, 13 sütun (Sıra No, Chip No, Göğüs No, Ad Soyad, Mesafe, Kontrol Noktası, Bilgisayar, Reader, Gerçek Geçiş Saati, Gun Time Geçiş Derecesi, Sunucuya Ulaşma Saati, Aktarım Gecikmesi, Veri Durumu), en yeni üstte, 3 sn'de bir yenilenir, "Daha eski kayıtlar". Ham okumalar YBT'nin resmi geçişleriyle etiketlenir: geçerli, bilinmeyen chip, start öncesi, tekrar okuma, En Kısa Geçerli Derece dolmadan, sayılmadı, değerlendiriliyor. Start öncesi ve En Kısa Geçerli Derece dolmadan gelen ham okumalar da görünür (sonuca girmez).
- **Süzgeçler:** mesafe, kontrol noktası, bilgisayar, reader, chip, göğüs no, ad soyad, tarih / saat aralığı (reader saati), veri durumu (geçerli / bilinmeyen / sonuca sayılmayan / değerlendiriliyor).
- **Yoğunluk:** her kontrol noktası için son 60 dakikada dakika başına okuma grafiği.
- **Uyarılar:** reader bağlı değilse "bağlantı arızası"; reader bağlı ama 3 dakikadır okuma yoksa ve sonraki noktalardan en az 3 sporcu geçtiyse "reader / anten şüphesi", geçmediyse "henüz sporcu geçmemiş olabilir" (arıza denmez); bilgisayar çevrimdışı, atanmamış nokta, reader yok, aktarım sorunu ayrı.
- **Ekran akışını durdur:** yalnızca ekran donar; saha veri toplama ve aktarım sürer.
- **CSV / Excel:** süzgeçteki bütün kayıtlar (en çok 100.000), tarayıcının saat dilimiyle; CSV formül enjeksiyonuna karşı korumalı; her dışa aktarma işlem kaydına yazılır (kullanıcı, satır sayısı — ad / chip yazılmaz).
- **Veri kaynakları:** saha Agent'ı heartbeat ile yerel okuma / gönderilen / bekleyen / reddedilen sayaçlarını bildirir (geçiş 9 `ybt_device_transfer`). YBT.exe açık yarış merkeze gönderilmişse sporcu / chip / resmi geçiş anlık görüntüsünü 10 sn'de bir (değişince; 60 sn'de bir canlılık) `PUT /api/v1/races/{uid}/live` ile gönderir (yalnızca `races:write`, gerçek yarış; telefon / e-posta / doğum tarihi / tahmin GİTMEZ; herkese açık sayfalara girmez). Sunucu sonuç HESAPLAMAZ — resmi sonuç YBT'de kalır. Ana makineye doğrudan bağlı reader'ların okumaları merkezde yoktur (ekranda yazılır).
- **Uzaktan Yönetim (talebin 2. ve 3. aşaması) GELİŞTİRİLMEDİ:** menüde pasif; kullanıcı onayı bekleniyor.
- Yeni testler: `WebAdminTests` (Revizyon 96: sayaçlar, sınıflandırma, süzgeçler, yetki, dışa aktarma, çevrimdışı, uyarılar), `Revizyon96CanliVeriTests` (YBT.exe anlık görüntüsü ve gönderimi), `Revizyon92AktarimTests` (Agent heartbeat aktarım bildirimi), `Revizyon92DockerTests` (gerçek PostgreSQL ile canlı veri).

## 2026-12-15 — Sürüm 0.15.4: Revizyon 95 — Manuel Derece Girişi düzeltmesi ve kalıcı özellik koruma sistemi

- **Manuel Derece Girişi:** START, ara noktalar ve FINISH (gerçek reader ölçümleri dahil) Saat / Dakika / Saniye kutularında mevcut dereceyle dolu ve DOĞRUDAN düzenlenir — ayrı "Düzelt…" düğmesi kaldırıldı (düzeltme servisi duruyor). Varsayılan referans Gun Time. START / FINISH değişince ara dereceler mevcut etap oranıyla otomatik yeniden hesaplanır; elle değiştirilen ara dereceler sabit referans olarak korunur; değişen ve otomatik hesaplanan satırlar turuncu, Fark sütunuyla. Kaydet hepsini TEK işlemde uygular, Gun / Mat / sıralama yeniden hesaplanır; Geri Al onay penceresiyle tek seferde döner. Değiştirilmeyen gerçek ölçüm milisaniyesini korur; gerçek ölçüm değişikliği yetkili onayı ister; ham chip kayıtları değişmez; tahmin gerçek ölçüm olarak kaydedilmez; ödül koruması ve doğrulama kuralları aynı. Hesap ve kayıt Manuel Derece Ekle ile AYNI ortak planlayıcı / servis (ikinci hesap yok). Mat Time referansı (açık seçim) önceki eksik nokta girişi olarak korundu.
- **Ortak START / FINISH adları:** Manuel Derece Girişi ve Manuel Derece Ekle'de iki satırın da "Finish" görünmesi düzeltildi — satır adı parkurdaki rolden ("START" 0 m, "FINISH" mesafenin toplam metresi); fiziksel nokta / reader adı ayrı ("nokta Finish"). START satırındaki "—" metre "0 m" oldu. Ortak halıda START / FINISH düzeltmesi artık kilitli değil: motor düzeltmesi yuvaya özgü — FINISH düzeltmesi START geçişini, START düzeltmesi FINISH'i silmez. Diğer ekranlar incelendi: Parkur Takibi ("START"), Toplu Derece (yalnızca ara noktalar), Geçiş Süreleri ("Start"), web yüklemesi ("Start / Finish") etkilenmemiş.
- **Kök neden (kanıtlı):** Revizyon 78 talebi ve commit'i yalnızca Manuel Derece Ekle penceresini kapsıyordu; Manuel Derece Girişi'nde bu davranış hiç yoktu (silinmedi). İki pencere farklı hesap / kayıt yolları kullanıyordu; testler yalnızca Manuel Derece Ekle'yi sınıyordu; ortak halı satır adı fiziksel noktadan alınıyordu (Revizyon 50'den beri). Ayrıntı `docs/OZELLIK_DENETIM_RAPORU.md`.
- **Kalıcı özellik koruma sistemi:** `YBT_FEATURES.md` (64 özellik, zorunlu alanlar, dürüst durumlar), `docs/OZELLIK_DENETIM_RAPORU.md` (eksik / donanım bekleyen / geliştirilmemiş), `REGRESSION_TESTS.md` (sürüm başına senaryolar + kullanıcının elle sınama adımları), CLAUDE.md "ÖZELLİK KORUMA KURALI". Kapıya bağlı: `Revizyon95OzellikEnvanteriTests` (statik analiz) eksik alan / geçersiz durum / var olmayan test veya tanılama / sürüm uyuşmazlığında sürüm üretmez.
- **EXE kaynak izlenebilirliği:** kalite kapısı git commit kimliğini EXE'ye gömer (`ProgramVersion.SourceCommit`, günlük başlangıç satırında "kaynak …"), 9. aşamada doğrular ve `dist\YBT-<sürüm>.kaynak.txt` (sürüm, commit, derleme tarihi, EXE, test sayıları, donanım bekleyenler) yazar. Kaydedilmemiş değişiklikle üretilen EXE "-degisiklikli" eki taşır ve değişen dosyalar rapora yazılır (önceki 25 kapı çalıştırmasının hepsi kaydedilmemiş değişiklikle yapılmıştı).
- Yeni testler: `Revizyon95ManuelDereceGirisiTests` (ortak START / FINISH 5K / 10K / 21K / 42K, START / FINISH düzeltmesi, milisaniye, geri alma, kalıcılık), `Revizyon95OzellikEnvanteriTests`, arayüz tanılaması `--r95`; `--r34` yeni davranışa göre güncellendi.

## 2026-12-15 — Sürüm 0.15.3: Revizyon 94 — Client "Veri portu hatalı" uyarısı: port zinciri ve ayrı hata mesajları

- **Gerçek neden:** merkezi PostgreSQL'de (canlı ybt-dev) Reader01'in — ve Reader02'nin — veri portu **9999** kayıtlı (14 Aralık'ta Web Admin'den girilmiş, işlem kaydında "Port: — → 9999"; o tarihten sonra değiştirilmemiş). Envanter → cihaz API'si → Agent zinciri değeri doğru taşıyor; Agent 9999'u (IPICO kontrol / saat portu) veri portu olarak kullanmadığı için uyarı veriyordu. Uyarı doğru, kayıt yanlış. Canlı sunucu eski sürüm (0.13.2) olduğu için Web Admin 9999'u o gün reddetmemişti (Revizyon 92'den beri reddeder).
- **Ayrı hata mesajları (Client kartı):** "PORT YAPILANDIRMA HATASI (veri portu 9999)" + nereden düzeltileceği; "VERİ PORTU BAĞLANTIYI REDDETTİ (ip:port)" (reader'a ulaşıldı, o portta dinleyen yok); "READER'A ULAŞILAMIYOR (ip:port)" (zaman aşımı / ağ); bağlıyken "Chip veri bağlantısı var (ip:port)", 2 dakikadır hiç satır gelmediyse "… — bağlantıdan beri chip okuması gelmedi" (bilgi, hata değil — yarış öncesi sessizlik olağan).
- **Port aktarımı:** boş port = IPICO varsayılanı 10000; 0 ya da 1–65535 dışı değer varsayılana ÇEVRİLMEZ, yapılandırma hatası gösterilir (yanlış aktarım gizlenmez); kontrol portu veri portu yerine KULLANILMAZ (Agent ve ana YBT.exe bağlanmaz).
- **Web Admin:** reader listesinde 9999 kayıtlı eski kayıtlar kırmızı "Kontrol portu — veri portu değil; 10000 yapın" etiketiyle; boş port "10000 (varsayılan)".
- **Otomatik güncelleme:** Web Admin'de port değişince envanter revizyonu artar, Agent heartbeat'te fark edip reader listesini yeniden alır ve bağlantıyı yeni portla kurar — yeniden başlatma / yeniden eşleştirme gerekmez (artık otomatik testle ve gerçek Docker sunucusuyla doğrulandı).
- Eşleştirmeler, yarış kayıtları, envanter korunur; canlı veritabanındaki port kaydı KENDİLİĞİNDEN değiştirilmedi.

## 2026-12-15 — Sürüm 0.15.2: Revizyon 93 — Ortak START / FINISH'te Toplu Derece "Metre sırası hatalı" hatası

- **Gerçek neden (hesaplama, yarış yapılandırması değil):** ortak START / FINISH'te motor START yuvası olarak Finish noktasını kullanır (aynı fiziksel nokta ve reader). Toplu Derece, Bireysel Manuel Derece ve YBT Asistan parkur metresini FİZİKSEL NOKTA KİMLİĞİYLE okuyordu; o noktanın parkurdaki tek kaydı Finish (10000 m) olduğundan START yuvası da 10000 m alıyordu → "Metre sırası hatalı (Finish 10000 m, 4K 4000 m, Finish 10000 m)". Mesafe Yönetimi tanımları doğruydu.
- **Düzeltme:** yuva metresi artık yuvanın parkurdaki ROLÜNDEN (`EventRuntime.SlotMetres`): START her zaman 0 m, FINISH mesafenin metresi, ara noktalar kendi resmi metresi. 4K = START + (FINISH − START) × 4000 / 10000; daha yakın gerçek ara geçiş varsa mevcut etap yöntemi (en yakın önceki / sonraki gerçek geçiş). Tahminler turuncu "~" (değişmedi); ödül koruması değişmedi; gerçek START / FINISH, Gun / Mat Time ve ham chip kayıtları değişmez. Mevcut yarışlar yeniden oluşturulmadan düzelir (yalnızca hesap; kayıt değişmez).
- **Aynı hata:** Toplu Derece (hata), Bireysel Manuel Derece (START satırı 10.000 m görünüyordu ve hız denetimi START'ı 10000 m sayıyordu) ve YBT Asistan sporcu geçişleri / tahmin (aynı kural) düzeltildi. Parkur Takibi, geçmiş yarış oynatma (simülasyon), YBT Kontrol derece denetimi ve Web Sonuçları zaten rolü kullanıyordu — etkilenmemiş. "Kişisel Performans Analizi" adlı bir bölüm programda yok.
- Regresyon: 5K, 10K, yarı maraton (21.097,5 m), maraton ortak START / FINISH testleri; gerçek 15ARALIK kopyasında 10K / 4K artık hatasız (eski davranışla testler başarısız oluyor).

## 2026-12-15 — Sürüm 0.15.1: Revizyon 92 — Saha chip okumalarının merkeze aktarımı ve ana YBT'de ara derece

- **Kök nedenler ("uzak ara nokta Client chip okumaları gelmiyor"):** (1) Web Admin'de Reader01'in veri portu 9999 kayıtlıydı — 9999 IPICO **kontrol (saat)** portudur, chip verisi göndermez; Agent bağlanıp saati doğrulayabildiği için kart "Bağlı" görünüyordu ama tek chip gelmiyordu. (2) Agent → merkez chip aktarımı hiç geliştirilmemişti ("Merkeze aktarım henüz geliştirilmedi"). (3) "Merkezi sunucuya ulaşılamıyor": SPOR-COM1'in kayıtlı sunucu adresi bu bilgisayarın artık bulunmayan 192.168.0.133 adresine (kullanıcının portproxy yönlendirmesi) gidiyor; bilgisayarın adresleri değişti. (4) Canlı ybt-dev sunucusu 0.13.2 — yeni uç noktalar ancak güncellemeyle gelir (kullanıcı onayı + yedek).
- **Veri portu / kontrol portu ayrımı:** sunucu reader veri portu olarak 9999'u reddeder (Web Admin etiketi "Ham chip veri portu (boş = 10000; 9999 kontrol portudur)"); Agent 9999'a veri bağlantısı AÇMAZ, kartta "VERİ PORTU HATALI (9999)". Kartta bağlantı metni "Chip veri bağlantısı var" — saatin okunabilmesi veri bağlantısı sayılmaz.
- **Agent yerel kayıt + otomatik aktarım:** her okuma önce yerel SQLite'a (chip, orijinal reader zamanı, ham satır, reader, nokta, yarış, deneme, aktarım durumu) yazılır, sonra cihaz anahtarıyla `POST /api/v1/device/reads` (500'lük paketler). "Aktarıldı" yalnızca sunucu kalıcı kaydı onaylayınca; sunucu kapalıyken okuma sürer, artan beklemeyle yeniden denenir, bağlantı gelince kendiliğinden gider; Agent yeniden başlasa da bekleyenler kaybolmaz. Mükerrer = aynı reader + aynı ham satır (sunucuda benzersiz kısıt); farklı okumalar asla birleştirilmez. Geçersiz okuma "Aktarım hatası" olarak işaretlenir, silinmez.
- **Sunucu (geçiş 8, yalnızca ekleme):** `ybt_chip_reads` (bilgisayar, Agent okuma no, yarış, nokta, reader, chip, reader zamanı, ham satır, alınma / kayıt zamanı). `GET /api/v1/races/{uid}/reads?after=` (yarış anahtarı; cihaz anahtarı okuyamaz).
- **Client:** sayaçlar gerçek — Okunan / Aktarılan / Bekleyen (okunan = aktarılan + bekleyen; yarış ve deneme bazında); "henüz geliştirilmedi" yazısı kaldırıldı; "Merkezi sunucu: BAĞLI" / "Merkezi sunucuya ulaşılamıyor" reader renginden ayrı; "Son başarılı aktarım" zamanı; tabloda Aktarım durumu yeşil Aktarıldı / turuncu Bekliyor / kırmızı Aktarım hatası. Ayrı sonuç motoru YOK.
- **Ana YBT.exe:** açık gerçek yarış merkezi yarışa bağlıysa saha okumaları 3 sn'de bir kendiliğinden alınır (düğme yok), okumanın geldiği kontrol noktasının merkezi reader kaydına yazılır, sporcu chip eşleştirmesinden bulunur, mevcut motor (resmi Gun Start, deneme kesimi, en kısa süre kuralları) ara dereceyi hesaplar. İmleç yarış dosyasında (`central_reads_seq_r92`); aynı okuma ikinci kez gelirse eklenmez. Simülasyon yarışına uygulanmaz.
- **Yarışı Sıfırla / yeni deneme:** Agent okumaları görevdeki deneme bilgisiyle saklar; Client sayaçları geçerli denemeyi gösterir, eski deneme okumaları silinmez.
- Not: Revizyon 91'de "Revizyon 92" diye ertelenen web sonuçlarının canlı otomatik güncellemesi bu revizyona girmedi; ayrı onayla sonraki revizyonda.
- **Gerçek donanımla doğrulanmadı** (SPOR-COM1 ve Reader01 bu bilgisayardan erişilemiyor) — saha test adımları kullanıcıya verildi.

## 2026-12-15 — Sürüm 0.15.0: Revizyon 91 — Web Servisleri, sayısal yarış ID ve merkezi sonuç veritabanı

- **Web Servisleri ekranı (üst menü → Web Servisleri):** merkezi sunucudaki bütün yarışlar tek tabloda — Yarış ID, Yarış Adı, Tarih, Mesafeler, Sporcu, Start Alan, Finish, Yarış Durumu, Yayın Durumu, Web Bağlantısı, Son Güncelleme. Ad, tarih ya da ID ile arama. İşlemler: Web Sayfasını Aç (çift tıklama da açar), Bağlantıyı Kopyala, QR Kod Oluştur (PNG olarak kaydedilir), Sonuçları Güncelle (YBT'de açık yarış için), Yayına Al, Yayından Kaldır, Geçici Sonuç / Kesin Sonuç Olarak Yayınla, Yarış Bilgilerini Görüntüle; "Açık Yarışın Sonuçlarını Gönder". Yayından kaldırma ve kesin yayın onay sorar.
- **Sayısal web yarış ID:** sunucu her yarışa ilk sonuç gönderiminde benzersiz bir numara verir (1001'den başlar, PostgreSQL dizisi; silinen numara yeniden kullanılmaz). Aynı yarış tekrar gönderilince numara ve bağlantı değişmez; yarışın adı değişse de bağlantı aynı kalır (etkin olmayan yarışın adı / tarihi güncellenir). YBT'nin iç yarış kimliği (GUID) değişmez ve herkese açık sayfada görünmez.
- **Merkezi sonuç veritabanı (geçiş 7, yalnızca ekleme):** `ybt_web_races`, `ybt_web_distances`, `ybt_web_points`, `ybt_web_athletes`, `ybt_web_splits`. Her gönderim tam anlık görüntüdür (StartList + geçerli sonuçlar); mükerrer kayıt oluşmaz, eski revizyon yeni düzeltmenin üzerine yazılmaz. Her derece kaynağıyla saklanır: chip, manuel, tahmini; doğrulama durumu (YBT Kontrol incelemesi) ayrı alan.
- **Gönderilenler / gönderilmeyenler:** göğüs no, Sıra No, ad, ikinci ad, soyad, cinsiyet, mesafe, kulüp / kurum, kategori, ülke, il, ilçe, durum (DNS / DNF / DQ), Gun / Mat, genel / cinsiyet / kategori sırası, parkur sırasıyla ara dereceler. Telefon, e-posta, doğum tarihi ve chip numarası sunucuya GİTMEZ. İl / ilçe sunucuda saklanır ama yayınlanmaz.
- **Herkese açık sonuç sayfası `https://<adres>/<ID>`:** salt okunur, yalnızca yayındaki (geçici / kesin) yarış; mesafe, cinsiyet, kategori süzgeci ve arama; satır içi betik / stil yok (CSP). Yönetim uçları (`/api/v1/web/races`, yayın değişikliği, sonuç yükleme) yetki ister: sonuç yükleme `races:write`, yayın `races:publish`. Yayından kaldırma kayıt silmez.
- **Güvenli otomatik yetki:** gönderim ve yayın Revizyon 87 yönetim eşleştirmesinin kimliğini kullanır (DPAPI); elle API anahtarı girilmez. İlk kullanımda eşleştirme penceresi açılır.
- **Geçmiş yarış gönderimi saha görevlerini değiştirmez:** yarış tanımı "kayıtlı" olarak yüklenir (etkinleştirilmez), sonra sonuçlar; etkin / süren yarışın tanımına ve görevlerine dokunulmaz. "Yarışı Sunucuya Gönder" başarılı olunca sonuçlar da gönderilir. Simülasyon yarışı gönderilmez.
- **Web bağlantı durumu ölçülür:** "Erişilebilir" yalnızca herkese açık uç gerçekten yanıt verdiyse; "Yayında değil", "Erişilemedi", "Yapılandırılmadı" ayrı. Web sonuç adresi Ayarlar → Merkezi Sunucu → "Web sonuç adresi" (boşsa merkezi sunucu adresi kullanılır); adres uydurulmaz.
- **StartList:** yeni "Sıra No" ve "İkinci Ad" alanları; "Kulüp / Kurum" başlıkları kulüp alanına eşleşir. Sıra No göğüs numarası DEĞİLDİR (karıştırılmaz); ikinci ad tam ada eklenmez. Yeniden yüklemede sütun yoksa mevcut değer korunur. Yarış dosyası şeması 17 (`athletes.seq_no`, `middle_name`; açılışta eklenir, mevcut veri değişmez).
- **Değişmeyenler:** ham chip kayıtları, resmi startlar ve sonuçlar, yerel SQLite yarış dosyaları, saha Client / Agent eşleştirmeleri, mevcut merkezi kayıtlar. Canlı otomatik güncelleme ve çevrimdışı kuyruk bu revizyonda YOK (Revizyon 92, onay bekliyor).
- QR kodu `QRCoder` 1.9.0 (MIT) paketiyle bu bilgisayarda üretilir; dış servis kullanılmaz.
- Testler: sunucu `Revizyon91Tests` (5), YBT.exe `Revizyon91WebSonucTests` (5); tanılama `--r91` (`--demo` OLMADAN, ayrı `--data-root`; süreç içi sahte sunucu); Docker `tools\docker-testleri.ps1` 5h (gerçek PostgreSQL, ybt-test).

## 2026-12-14 — Sürüm 0.14.9: Revizyon 90 — Hatalı derece ve DQ sporcuların Parkur Takibi'nden çıkarılması

- **Kök neden 1 — DQ sporcu oynatmada görünüyordu:** canlı takip DNS / DNF / DQ sporcuları zaten dışarıda bırakıyordu, ama geçmiş yarış oynatması (Revizyon 86 `TrackingRaceData.Until`) bu kararları bilerek sıfırlıyordu ("karar sonradan verilmiş olabilir"). Gerçek kopyada (Istanbul Marathon 2024) DQ yapılan üç Maraton sporcusu (#4414, #5743, #4524) bu yüzden oynatmada koşuyor görünüyordu. Şimdi DNS / DNF / DQ sporcu canlıda ve oynatmada (her an, ileri / geri sarmada) işaretçi, kart ve lider sıralamasına girmez; durum değişikliği Yenile / yeniden başlatma olmadan bir sonraki ekran turunda (ölçüm 85–320 ms) işaretçiyi / kartı kaldırır, ilk üçü ve rekor karşılaştırmalarını yeniden hesaplar (anlık görüntü önbelleği yapı değişikliğinde saniyelik sınırı beklemez). Normal'e alınan sporcu geçerli verisiyle geri gelir. Durumlar yarış dosyasında (yeniden açılışta korunur).
- **Kök neden 2 — yanlış Mat Time ile öne / FINISH'e atlama:** Mat Time'ın kendisi değil, mesafenin Finish halısında yarış ortasında okunan sporcuydu: motor resmi starttan sonraki (ve En Kısa Geçerli Derece'den sonraki) ilk Finish okumasını finiş sayıyordu. #5743'te Finish okuması 5K–40K geçişlerinin çoğundan önce (Mat 1:56 — elitlerden hızlı), #4414'te 40K'dan iki saat önce, #4524'te 10K'dan 26 dk sonra (≈74 km/sa). Bu sporcular "bitirmiş" sayıldığı için takipte bir anda FINISH'e ve herkesin önüne geçiyordu; 2026 kopyasında Maraton Erkek "en hızlı bitireni" de böyle bir sporcuydu (1:37'de Finish, sonra 20K–40K).
- **Resmi sonuç (yalnızca kesin geçersiz engellenir):** Finish okumasından SONRA sporcu parkurundaki en az iki ara noktayı sırasıyla ve artan zamanla geçtiyse (yarışa devam etti) o okuma finiş sayılmaz (`RaceEngine.ContinuationEvidence`, `AthleteResult.ContradictedFinishReads`); ham okuma silinmez, elle girilen geçiş ve çok turlu mesafe bu kurala girmez. Gun / Mat zaten negatif olamaz; START FINISH'ten sonra olamaz. Hız / kronoloji şüphesi resmi sonucu DEĞİŞTİRMEZ, otomatik DQ yok.
- **Ortak doğrulama (`Timing.Racing.CrossingValidity` + `Timing.App.Processing.DegreeReview`):** YBT Kontrol (13. aşama "İnceleme gereken derece / geçiş", "Kesin geçersiz derece", "Finiş sayılmayan finish okuması"; 7. aşama "Kontrol noktası metresi şüpheli"), YBT Asistan denetimi ("Hatalı geçiş sırası", "Olanaksız etap hızı") ve Parkur Takibi aynı kuralı kullanır. Kesin geçersiz: negatif / sıfır Gun ya da Mat, START halısı FINISH'ten sonra. Şüpheli (operatör incelemesi): parkur sırasına ters geçiş, olanaksız etap hızı. Hız sınırı sabit değil: mesafedeki sporcuların KENDİ medyan hızlarının %99,9 değerinin iki katı (gerçek kopyalarda Maraton ≈ 39–40 km/sa; en hızlı elitler şüpheli sayılmaz); 50'den az sporcuda hız denetimi yapılmaz (ör. Wheelchair). Sporcuların çoğunun aynı etapta "olanaksız hızlı" göründüğü etap sporcuya değil noktanın metresine yazılır.
- **Parkur Takibi:** şüpheli / geçersiz geçiş tahmin motoruna verilmez (kesin geçersiz derecede FINISH de), sporcunun tutarlı gerçek geçişleri konumu düzeltmeye devam eder; fiziksel ilerleme resmi Gun Start'tan (kısa Mat Time lider yapmaz). Bilgi satırında "N sporcunun şüpheli derece / geçişi tahminde kullanılmadı (YBT Kontrol → inceleme)".
- **Gerçek kopya bulguları (yalnızca göğüs no):** 2024: 87 sporcu incelemede (hepsinin durumu kullanıcı tarafından zaten DNS / DNF / DQ yapılmış), 3 Maraton sporcusunda finiş sayılmayan okuma; **2024 Maraton parkurunda "TP" noktası 27.000 m tanımlı ama sporcu hızlarına göre ≈ 25,8 km'de** (25K → TP medyan 26 km/sa) — Mesafe Düzenle'de kontrol edilmeli (program değiştirmez). 2026: 165 sporcu incelemede (162'sinin durumu zaten değiştirilmiş), 4 Maraton sporcusunda finiş sayılmayan okuma; resmi en hızlı dereceler gerçek elitler.
- **Değişmeyenler:** ham chip kayıtları ve özgün zaman damgaları, resmi startlar, Gun / Mat sıralama ve ödül kuralları (yalnızca yarış ortasındaki finish okuması artık finiş değil), Revizyon 89 yayın görünümü.
- Testler `Revizyon90HataliDereceTests` (ortak kural, motor, YBT Kontrol / Asistan, takip, lider DQ, DQ → Normal, DNS / DNF, oynatmada ileri / geri, yeniden açılış, gerçek kopya `YBT_R35_REAL`); R83 oynatma testi kullanıcı kararıyla güncellendi. Tanılama `--r90` (`--demo` ile).

## 2026-12-14 — Sürüm 0.14.8: Revizyon 89 — Parkur Takibi tam ekran yayın tasarımı

- **Önceki durum:** "Tam Ekran" (F11) yalnızca pencereyi çerçevesiz büyütüyordu; araç çubuğu, ayar düğmeleri, sağdaki 430 px sporcu paneli (kaydırma çubuklu), teknik açıklamalar (tahmin yöntemi, GPX / şematik yazısı), uyarı ve durum satırları ekranda kalıyordu; kartlar küçük ekranda görünmüyordu.
- **Yayın görünümü (F11 / araç çubuğunda "Tam Ekran"):** üst menü, araç çubuğu, ayar düğmeleri, sağ ve sol paneller, teknik yazılar, tekrarlayan durum iletileri ve pencere kenarlığı gizlenir. Üstte solda Dünya Rekoru (mavi), ortada büyük yarış kronometresi + mesafe ve Erkek / Kadın, sağda Parkur Rekoru (mor); altında küçük "CANLI KONUM TAHMİNİ" notu (konumlar GPS değildir). Ortada mümkün olan en büyük parkur: START, FINISH, kontrol noktaları, ilk üç sporcu, WR ve CR sanal koşucuları (GPX ekrana ölçeklenir; şematik çizgi bütün genişliği kullanır). Altta yan yana 1 / 2 / 3 kartları (altın / gümüş / bronz): sıra, göğüs no, ad, ülke, tahmini km, liderle fark (metre ve süre), pace, tahmini FINISH.
- **Otomatik boyut:** üst şerit ve kartlar ekran genişliğiyle orantılı ölçeklenir, ikisi birlikte yüksekliğin en çok %42'sini alır, kalan parkura verilir (`BroadcastLayout`); kaydırma çubuğu yok, hiçbir kart ekran dışına taşmaz. İşaretçi ve etiketler ekran yüksekliğiyle büyür; etiketler birbirinin üstüne binmez (aynı şeritte sola kaydırılır, bağlantı çizgisiyle işaretçiye bağlanır; bağlantı çizgisi başka etiketin içinden geçmez) ve parkur alanının dışına taşmaz. Pencere hangi monitördeyse onu kaplar (ikinci monitör dahil).
- **Denetimler:** F11 açar / kapatır, ESC çıkar. Fare 3 sn hareketsiz kalınca imleç gizlenir. Geçmiş yarış oynatmada oynatma denetimleri (yarış, Oynat / Duraklat / Durdur / Baştan Başlat, hız, zaman çubuğu) fare hareket edince altta görünür, hareketsizlikte gizlenir; küçük "SİMÜLASYON" notu görünür. Tam ekrana geçiş / çıkış canlı takibi ya da oynatmayı durdurmaz (aynı hesap, aynı oynatıcı); çıkışta normal pencere aynen geri gelir.
- **Değişmeyenler:** tahmin motoru (`LiveTracker`), yarış hesapları, ham okumalar, resmi startlar ve sonuçlar; normal pencere görünümü. Yayın görünümü yalnızca gösterir, veri yazmaz.
- Kod `CourseTrackingWindow.Broadcast.cs`, `Timing.App.Tracking.BroadcastLayout`, `CourseCanvas.Broadcast` / `Scale`. Testler `Revizyon89TamEkranTests`; tanılama `--r89` (`--demo` ile; 1366×768, 1920×1080, 2560×1440, 3840×2160).
- **Kalite kapısı:** bu sürüm ayrı çalıştırılmadı; Revizyon 90 ile birlikte (T-105, T-106). Ayrı EXE / etiket yok.

## 2026-12-14 — Sürüm 0.14.7: Revizyon 88 — Parkur Takibi'nde FINISH'e atlama hatası

- **Kök neden 1 — eksik kontrol noktasında donma:** tahmini konum, son gerçek geçişten sonraki ilk kontrol noktasında gerçek geçiş gelene kadar TUTULUYORDU. O noktanın okuması yoksa (reader kaydı eksik ya da chip okunmamış) sporcu noktanın hemen önünde donuyor, ilk üçten düşüyor ve ancak bir sonraki gerçek geçişte / gerçek FINISH zamanında yeniden beliriyordu. Gerçek kopyada Istanbul marathon 2025ww maratonunda 35KM noktasında hiçbir sporcunun okuması yok: ilk üç 30K'dan sonra 35.000 m'de duruyordu.
- **Kök neden 2 — uzunluğu 0 olan mesafe:** 2025ww Marathon ve Wheelchair mesafelerinin resmi uzunluğu 0 kayıtlı (bitiş noktası da 0 m). Gerçek FINISH zamanı gelince sporcular "FINISH" yazısıyla 0 m'de FINISHED görünüyordu — ekranda "FINISH'e atladı".
- **Kök neden 3 — geçersiz bitiş okuması:** sonuç motorunun FINISH saymadığı bitiş halısı okuması (gerçek kopyada 10K'dan 26 dk sonra 42,2 km; sporcu DNF) Parkur Takibi'nde gerçek geçiş sayılıyor, sporcuyu bitiş çizgisine taşıyor ve gerçek kontrol noktası sırasında öne alıyordu.
- **Düzeltme:** konum son gerçek geçiş, önceki etap hızları ve (varsa) geçmiş yarış profiliyle START'tan FINISH'e kesintisiz ilerler; geçişi olmayan noktalarda durmaz ("<nokta> geçiş kaydı yok — konum tahmini", güvenilirlik düşük); yeni gerçek geçiş gelince konum o noktaya düzeltilir. Gerçek FINISH kaydı gelmeden sporcu FINISHED yapılmaz ve bitiş çizgisinin 5 m gerisinde kalır; işaretçide "bitiş doğrulanmadı". Motorun FINISH saymadığı bitiş okuması konum ve gerçek sıra vermez. Uzunluğu tanımsız mesafede konum uydurulmaz: "Bu mesafenin uzunluğu tanımlı değil — takip için Mesafe Düzenle'de parkur uzunluğunu girin." (Mesafe adından uzunluk tahmin edilmez.)
- **Zaman yönetimi:** oynatmada her an yalnızca o ana kadar gerçekleşmiş geçişler ve FINISH'ler kullanılır (Revizyon 86 `Until`, değişmedi); bütün hızlarda (1x–50x) ve ileri / geri sarmada aynı konum. Canlı Parkur Takibi aynı tahmin motorunu kullandığı için hata canlı modda da vardı; düzeltme ikisine birden uygulanır.
- **Değişmeyenler:** ham chip okumaları, resmi sonuçlar, Gun / Mat, sıralama, ödül, resmi startlar ve yarış dosyaları (Parkur Takibi yalnızca okur). GPX eşleştirmesi resmi metrelerle (değişmedi).
- Testler: `Revizyon88KesintisizIlerlemeTests` (dört tahmin yöntemi, 25K sonrası geçiş yok, 30K + 35K eksik, son geçişten FINISH'e uzun boşluk, 5K / 10K / 21,1K / 42,195K / 15,5K, tahmini bitirişi geçen sporcu, bütün oynatma hızları ve ileri / geri sarma, uzunluğu tanımsız mesafe, geçersiz bitiş okuması, gerçek geçmiş maraton KOPYASINDA dört senaryo `YBT_R35_REAL`); `Revizyon83ParkurTakibiTests` eski "konum sonraki noktada durur" beklentisi yeni kurala göre güncellendi.
- **Kalite kapısı:** 7/9'da durdu (T-104) — gerçek 2026 kopyasında yarış ortasında Finish halısında okunan bir sporcuyu motor finişer sayıyordu (Revizyon 90'da düzeltildi). Bu sürüm için EXE üretilmedi, etiket yok.

## 2026-12-14 — Sürüm 0.14.6: Revizyon 87 — Merkezi sunucu API anahtarı zorunluluğu kaldırıldı

- **Kök neden:** ana YBT.exe envanteri okumak ve yarış göndermek için iki ayrı API anahtarı istiyordu (`inventory:read`, `races:publish`). Kullanıcı anahtarları Web Admin'de elle oluşturup Ayarlar → Merkezi Sunucu'ya kopyalamak zorundaydı; yarış göndermede ayrı anahtar sorusu çıkıyordu.
- **Tek seferlik güvenli eşleştirme:** ilk "Envanteri Güncelle", "Yarışı Sunucuya Gönder" ya da Ayarlar'daki "Sunucuyla Eşleştir" bir kez Web Admin yönetici adı ve parolasını sorar. Sunucu (`POST /api/v1/management/pair`) bilgileri doğrular, açtığı oturumu hemen kapatır ve bu YBT kurulumuna özgü kimlik üretir (kapsam yalnızca `inventory:read races:write races:publish`; Web Admin → API Anahtarları'nda "YBT Yönetim — <bilgisayar>" adıyla görünür ve oradan iptal edilebilir). Kimlik Windows DPAPI ile saklanır; parola hiçbir yere kaydedilmez. Program sonraki açılışlarda bir şey sormaz.
- **Güvenlik sınırları:** kimlik doğrulamasız uç nokta yok; ortak / sabit anahtar yok (her kurulum kendi anahtarı; yeniden eşleştirme yalnızca o kurulumun eski anahtarını iptal eder). İzleyici ya da parolasını değiştirmesi gereken kullanıcı eşleştiremez. Yönetim kimliği kullanıcı / anahtar / bilgisayar yönetimi ve saha cihaz uç noktalarına erişemez; saha Client / Agent bu kimliği kullanmaz. Uzak sunucuda şifresiz HTTP üzerinden parola gönderilmez (yalnızca HTTPS; yerel / özel ağ adresinde HTTP).
- **Güvenli geçiş:** önceki sürümde kaydedilen anahtarlar eşleştirme doğrulanana kadar (yeni kimlikle envanter ve yetki denetimi) çalışmaya devam eder; doğrulama başarısızsa (yanlış parola, eksik yetki, eski sunucu) eski anahtarlar korunur.
- **Ayarlar → Merkezi Sunucu:** API anahtarı alanları, Anahtarı Kaydet / Sil düğmeleri ve anahtar açıklamaları kaldırıldı. Kalanlar: sunucu adresi, bağlantı durumu, yetkilendirme durumu (eşleştirildi / eski anahtarla / eşleştirilmedi), otomatik envanter senkronizasyonu, aralık ve "Envanteri Güncelle". Planlanan "YBT Agent ve veri aktarımı" bilgi bölümü kaldırıldı.
- **Değişmeyenler:** Docker veritabanı, Web Admin kayıtları, bilgisayar / reader envanteri, Client / Agent cihaz eşleştirmeleri, yarış gönderme akışı ve saha görevi dağıtımı. Şema değişikliği yok.
- Sunucu `Admin/ManagementPairing.cs`, YBT.exe `CentralCredentials` / `CentralManagementPairing`, pencere `CentralPairDialog`. Testler `Revizyon87Tests` (sunucu), `Revizyon87MerkeziYetkiTests`; tanılama `--r87` (`--demo` OLMADAN, ayrı `--data-root`); Docker `tools\docker-testleri.ps1` 5g.

## 2026-12-14 — Sürüm 0.14.5: Revizyon 86 — Geçmiş yarışları yeniden oynatma

- **Kök neden (geçmiş yarış baştan oynatılamıyordu):** oynatma Revizyon 83'ten beri vardı ama araç çubuğunda tek bir "Geçmiş Yarış Simülasyonu" düğmesinin arkasındaydı; denetimler pencerenin altındaki gizli çubuktaydı, Durdur yoktu, arşiv yarışı ayrı bir pencereden seçiliyordu ve oynatma saati bütün mesafelerin en erken startından 30 sn ÖNCE başlıyordu (kronometre "--:--:--", seçilen mesafenin START'ı değil).
- **İki mod (üstte):** "Canlı Yarış" / "Geçmiş Yarış" — seçili mod turuncu. Canlı mod önceki gibi.
- **Geçmiş Yarış:** üstte her zaman görünür oynatma çubuğu — Yarış (açık yarış ya da arşiv klasörlerindeki yarışlar; arşiv yarışı geçici kopyadan okunur, kaynak değişmez), ▶ Oynat, ❚❚ Duraklat, ■ Durdur, ⟲ Baştan Başlat, Hız (1x, 2x, 5x, 10x, 20x, 50x), ileri / geri alınabilen zaman çubuğu, geçen / toplam süre. Mesafe ve Erkek / Kadın seçimi aynı.
- **Kronometre:** yarış açılınca ve mesafe değişince seçilen mesafenin ORİJİNAL resmi Gun Start'ında 00:00:00 bekler; Oynat ile gerçek geçen süre × hız kadar ilerler; Durdur 00:00:00'a döner; son geçişten 1 dk sonra kendiliğinden durur (Oynat yeniden baştan). Kronometre, sporcu işaretçileri, WR / CR koşucuları ve gerçek geçişler aynı oynatma saatiyle (hız hepsine birlikte uygulanır).
- **Geleceği bilmeyen tahmin:** her an yalnızca o ana kadar gerçekleşmiş geçişler, FINISH'ler ve resmi startlar kullanılır (`TrackingRaceData.Until`); DNS / DNF / DQ kararı önceden bilinmez. İlk kontrol noktasına kadar geçmiş yarış analizi (oynatılan yarış ve kopyaları modelden çıkarılır), sonra gerçek geçişlerle güncellenir. Zaman çubuğu ileri / geri alınınca bütün konumlar, sıralama, farklar ve tahminler o ana göre yeniden hesaplanır.
- **Değişmeyenler:** oynatma YALNIZCA okur — gerçek yarış kayıtları, resmi dereceler, resmi startlar, ham chip okumaları değişmez; merkezi sunucuya START / FINISH olayı gönderilmez; koyu antrasit / turuncu tasarım korunur. Canlı takip, GPX, rekor ayarları, geçmiş analiz değişmedi.
- Çekirdek `Timing.App.Tracking.ReplayPlayer` (saf durum makinesi). Testler: `Revizyon86OynatmaTests` (oynatıcı, gelecek veri sızmaması, ileri / geri, Kadın klasmanı, arayüzün kayıt yazmadığı / merkeze göndermediği, gerçek geçmiş yarış KOPYASINDA baştan sona oynatma `YBT_R35_REAL`), tanılama `--r86` (`--demo` ile); `--r83` yeni mod düğmelerine uyarlandı.

## 2026-12-14 — Sürüm 0.14.4: Revizyon 85 — Kontrol noktası dereceleri Gun Time referansına göre

- **Kök neden (START herkeste 00:00:00):** okumalar doğruydu; zaman referansı yanlıştı. Mesafe ayarındaki "Zaman Referansı" (Revizyon 15, Kurulum Sihirbazı Zamanlama adımı ve Mesafe Düzenle) **Mat** seçiliyken Geçiş Süreleri sporcunun kendi start halısından sayılıyordu: START sütunu tanım gereği herkese 00:00:00, ara noktalar ve FINISH Mat Time'a göre. Gerçek yarış kopyalarında yalnızca TEST5K'nın 5K mesafesinde Mat seçiliydi (Istanbul Marathon 2024 / 2025 ve TEST: Gun). Dışa aktarma (Excel / PDF / CSV), Sporcu Detayı ve Manuel Derece Ekle zaten resmi starttan (`CourseSplits`) hesaplıyordu — yalnızca ana sonuç ekranındaki Geçiş Süreleri etkileniyordu.
- **Düzeltme:** `LapCalculator` Geçiş Süreleri'ni HER ZAMAN resmi yarış başlangıcından hesaplar: START = start halısı geçişi − resmi start, ara nokta / FINISH = geçiş − resmi start (FINISH = Gun Time). Her mesafe / grup kendi resmi startını kullanır (mouse ve fiziksel START aynı); milisaniye korunur, gösterim SS:dd:ss; geçiş yoksa boş. Mevcut yarışlar açılışta gerçek geçiş kayıtlarından kendiliğinden yeniden hesaplanır (ayrıca işlem gerekmez); kayıtlı eski "Mat" değeri yalnızca okunur, hesapta kullanılmaz.
- **Arayüz:** Mesafe Düzenle ve Kurulum Sihirbazı'nda Zaman Referansı yalnızca "Gun Time (resmi start)", değiştirilemez (ipucuyla). Lap Time (etap) görünümü korunur, ilk etap resmi starttan.
- **Değişmeyenler:** Mat Time (finish − start halısı), Gun Time, sıralama, ödül kuralları, ham chip okumaları ve zaman damgaları; Manuel Derece Girişi'ndeki açıkça etiketli "Mat Time derecesi" seçeneği.
- Test kararlılığı: Revizyon 83 Parkur Takibi performans testi paralel olmayan koleksiyonda, tur ortancasıyla ölçülür (sınır 1 sn değişmedi; paralel koşuda ölçüm gürültüsü kapıyı durdurmuştu).
- Testler: `Revizyon85GunReferansTests` (16:00:00 örneği: 00:00:01 / 00:00:02 / 00:00:15, milisaniye, boş geçiş, start halısı olmayan sporcu, mesafeye özgü start, eski Mat ayarı Gun / Mat / sıra değiştirmez), `Revizyon85GercekYarisTests` (`YBT_R35_REAL` geçici kopya), Revizyon 15 / 17 testleri ve `--r15` yeni kurala göre güncellendi.

## 2026-12-14 — Sürüm 0.14.3: Revizyon 84 — Fiziksel START düğmesi ve Yarışı Sıfırla

- **Kök neden (fiziksel START çalışmıyordu):** reader'ın START / Trigger düğmesine basılınca 172.29.7.10'dan veri portu 10000 üzerinden `ab010a2c…` kayıtları geliyordu (ham TCP incelendi; her basışta ~0,2–0,3 sn arayla iki kayıt). Bu kayıtlar Elite Reader User Manual 2.4 s. 54–55 / Ek A.2'deki **Date-Time (zaman damgası) kaydıdır**: `ab` + reader no + uzunluk `0a` + komut `2c` + YYMMDD + haftanın günü + HHMMSS + salise (hex) + 2 bayt + LRC. Program bunları geçerli ham satır olarak kaydediyor ama hiçbir işleme bağlamıyordu. Sondaki 2 bayt (`31 82` / `31 83`) belgede tanımlı değil — yorumlanmaz, günlüğe ham yazılır.
- **Fiziksel START** (`Timing.Protocol.IpicoTimestamp`, `EventRuntime.Revision84.cs`): kayıt ancak tam uzunluk, onaltılık, uzunluk / komut, LRC, geçerli tarih / saat ile kabul edilir (bütün `ab` paketleri START sayılmaz). Yalnızca CANLI bağlantıda, START görevi olan reader'dan (Revizyon 81 `HasStartRole`), ışık YEŞİL (bağlı + saat doğrulanmış) iken, START için seçili (hazır) mesafe varsa ve hepsi hazırsa (kısmi start yok) kabul edilir; resmi Gun Start = reader'ın zaman damgası (ağ gecikmesi yok, saat dilimi ve salise korunur, kullanıcıdan saat istenmez). Mouse YARIŞ START ile aynı `StartTargets` yolu (kart turuncu → yeşil, kronometre, YARIŞ BAŞLADI, merkezi bildirim, Parkur Takibi). Reddedilenler: aynı basışın ikinci kaydı (3 sn), başlamış yarışta ikinci basış (resmi start değişmez), 10 sn'den eski / yeniden gönderilen kayıt, sıfırlama öncesine ait kayıt, saati değişen reader (eşitleme sırasında), dosyadan içe aktarılan kayıt, START görevi olmayan reader. Kayıt sporcu chip okuması DEĞİLDİR; hiçbir sporcuya bireysel START yazılmaz. Her sinyal günlükte: alındı, ham paket, reader zamanı, mesafeler, kabul / red nedeni, kaydedilen Gun Start; red arayüzde koyu bildirimle.
- **Yarışı Sıfırla:** YARIŞ START / YARIŞ BAŞLADI'nın sağında küçük kırmızı düğme (ipucu "Yarışı Sıfırla"; başlamış yarış yokken pasif). Koyu antrasit onay penceresi (standart Windows uyarısı yok): mesafe başına resmi start, geçen süre, start alan / finish yapan sporcu, sıfırlanacak sonuçlar; birden çok başlamış mesafede seçim kutuları; "Evet, Yarışı Sıfırla" / "Vazgeç" (varsayılan, ESC, kapatma = Vazgeç); onayda durum yeniden denetlenir, pencere açıkken değiştiyse yeniden sorulur.
- **Sıfırlama sonucu:** önce güvenlik yedeği; resmi start (ve mesafeye özgü grup startları) geçmişe alınır, mesafe yeni **deneme** numarası alır (meta `race_attempts_r84`); motor bu mesafede kesim zamanından önceki okumaları sonuca katmaz (`RaceEngine.SetReadCutoff`) — START, ara, FINISH, Gun / Mat, sıralama, sayaçlar boş, sporcular bekliyor, Parkur Takibi sıfır; YARIŞ START'a döner, yeşil reader'da mesafe yeniden turuncu START bekler. Ham chip okumaları SİLİNMEZ / DEĞİŞMEZ (önceki deneme arşivde kalır, geç gelen eski okumalar ve eski zaman damgaları yeni denemeye girmez); tahmini ara geçişler "yerini aldı" işaretlenir. Reader bağlantısı, hafızası, saati DEĞİŞMEZ, veri toplama sürer. Sporcu, StartList, chip eşleştirmesi, parkur, yapılandırma ve diğer mesafeler korunur. Günlük "YARIŞ SIFIRLANDI".
- **Merkezi:** `POST /api/v1/races/{uid}/official-starts/reset` (mevcut yarış bildirimi yetkisi; yetki genişletilmedi; işlem kaydı `yaris-sifirlama`) — start sunucuda geçmişe (`StartHistory`), mesafe `Attempt`; eski denemenin geç gelen start bildirimi yazılmaz; hiç start kalmazsa yarış Etkin'e döner. Görev `attempts` → Agent günlüğü "Yarış sıfırlandı"; bağlanan bilgisayar güncel denemeyi görevden alır. Bekleyen sıfırlamalar (meta `central_resets_r84`) start bildiriminden ÖNCE gönderilir.
- Testler: `Revizyon84ZamanDamgasiTests` (gerçek iki kayıt + belgedeki örnek, 11 geçersiz biçim), `Revizyon84FizikselStartTests` (6; yerel TCP reader ile ham paket), `Revizyon84Tests` (sunucu), tanılama `--r84` (`--demo` ile).

## 2026-12-14 — Sürüm 0.14.2: Revizyon 83 — Canlı Parkur Takibi, konum tahmini ve rekor simülasyonu

- **Sol menüde turuncu simgeli "Parkur Takibi"** → ayrı, sahipsiz pencere (ikinci monitöre taşınır, tam ekran düğmesi). Koyu antrasit / turuncu: üstte kronometre (resmi START'tan), Dünya Rekoru (WR) ve Parkur Rekoru (CR) kutuları, uyarı satırı; ortada büyük parkur; sağda ilk üç sporcunun büyük kartları. Parkur Takibi YALNIZCA analiz / tahmin ekranıdır — ham okuma, START / ara / FINISH zamanı, Gun / Mat Time, resmi sıralama, ödül, sporcu durumu (DNS / DNF / DQ / FINISHED) DEĞİŞMEZ; tahmini konumlar hiçbir yere kaydedilmez.
- **Parkur:** mesafe başına GPX yüklenebilir (`Import\GPX` altına kopyalanır; DTD kapalı). Resmi kontrol noktası metreleri esas — GPX bu metrelere oranlanır, tur / gidiş-dönüş / üst üste binen bölümler km üzerinden çözülür; GPX uzunluğu resmi mesafeden %3'ten fazla farklıysa uyarı, %15'ten fazlaysa şüpheli. GPX yoksa ŞEMATİK düz parkur (koordinat uydurulmaz). Yakınlaştırma (tekerlek), kaydırma (sürükleme), ilk üçe otomatik odak; START / FINISH / kontrol noktaları sabit; etiketler çakışmayacak şeritlere dizilir.
- **İşaretçiler:** altın / gümüş / bronz ilk üç + mavi WR + mor CR sanal koşucusu. İşaretçi renkleri reader renk standardından bağımsız (reader siyah / kırmızı / yeşil standardı değişmedi).
- **Mesafe ve klasman:** mesafeler yarış ayarlarından; Erkek / Kadın seçimi; her mesafe + cinsiyet için ayrı ilk üç, her sporcu KENDİ resmi startından (yarış grupları desteklenir). DNS / DNF / DQ izlenmez; gerçek FINISH'teki sporcu FINISH'e sabitlenir (otomatik FINISHED durumu YAZILMAZ). Tahmini sıra ile gerçek kontrol noktası sırası ayrı gösterilir.
- **Konum tahmini:** saniyede en az bir hesap (250 ms ekran turu, hesap arka planda, anlık görüntü sonuç değişince en çok saniyede bir); gerçek geçişte işaretçi kontrol noktasına oturur; beklenen geçiş gecikince güven düşer ("beklenenden geç"), uzun süre veri yoksa bildirilir; bağlantısı kopuk reader'ın noktası "veri gelmeyebilir" notuyla. Yalnızca GERÇEK reader geçişleri kullanılır (manuel / tahmini / yeniden hesaplanmış ara dereceler ve Start rolü dışarıda); ayrı chip toplama sistemi YOK (mevcut motor sonuçları). Merkezi sunucudan bağımsız, yerel çalışır.
- **Tahmin yöntemleri:** sabit ortalama hız, son etap hızı, ağırlıklı etap hızı, geçmiş yarış profili (seviye eğrisi). Aykırı etap koruması (≥3 etapta medyanın 0,5–1,5 katı dışı), hız sınırları. Hangi yöntemin kullanılacağı geçmiş yarışlarla yapılan GERİ TESTTE ölçülen en düşük hatayla seçilir; geçmiş analiz yoksa ağırlıklı etap hızı. İlk kontrol noktasından önce yalnızca geçmişten "tahmini favoriler" (ilk noktayı geçmeyen konum), gerçek veri gelince düzelir.
- **Geçmiş yarış analizi ("Geçmiş Analizi"):** seçilen arşiv klasörlerindeki YBT yarışları GEÇİCİ KOPYADAN okunur (kaynak dosyaya yazılmaz; Backup / Export / kilit kopyalanmaz; şu an açık yarış atlanır); mesafe sınıfı (±%2) + cinsiyet başına seviye profilleri; aynı içerikli arşiv kopyaları tek yarış sayılır (kopya test edilen yarışın tahminine sızmaz); okunamayan yarış günlüğe yazılıp atlanır. Kesin kişi eşleştirmesi YAPILMAZ (ad / göğüs no güvenilir kimlik değil) — benzer seviyedeki sporcuların profili kullanılır. Sonuç `%LOCALAPPDATA%\YBT\parkur-takibi\gecmis-analiz.json`.
- **Rekorlar ("Rekor Ayarları"):** WR yalnızca kaynağı yazılarak (zorunlu) elle girilir ve "güncelliği doğrulanmadı" olarak gösterilir — program WR değeri İÇERMEZ. Kadın WR'de karma / yalnızca kadın yarışı ayrı kategori. CR yarışa özel (YBT.db meta): elle ya da geçmiş YBT yarışlarındaki bitirenden seçilir; sahibinin gerçek ara geçişleri varsa sanal koşucu profili, yoksa ortalama tempo ("modellenmiş tempo"). Süre Saat / Dakika / Saniye kutularıyla (`DegreeBoxes`); seçilen kaydın özgün kesirli saniyesi korunur.
- **Farklar:** ilk üç için WR / CR'ye anlık fark (metre + saniye) ve tahmini bitiriş farkı ayrı; önde yeşil, geride kırmızı. "PARKUR / DÜNYA REKORU İHTİMALİ" yalnızca güven iyi ve parkurun en az %25'i gerçek geçişle geçilmişken, yoksa "güvenilirliği yetersiz"; "rekor kırıldı" İLAN EDİLMEZ.
- **Kartlar:** sıra, ad, göğüs no, ülke, tahmini konum / hız, ortalama pace, son gerçek nokta ve etap, sonraki nokta tahmini, finişe kalan, tahmini bitiriş, lidere / WR / CR farkları; çift tıklama etap analizi penceresi.
- **Geçmiş Yarış Simülasyonu (yeniden oynatma):** açık ya da arşivden seçilen yarış (geçici kopya); Başlat / Duraklat / Baştan / kaydırıcı / 1x–50x; o andan SONRAKİ geçişler ve FINISH görünmez (gelecek veri sızmaz), oynatılan yarış geçmiş modelden dışlanır; mor "GEÇMİŞ YARIŞ SİMÜLASYONU" şeridi; canlı sonuçlar değişmez.
- **Hata düzeltmesi (`Timing.Storage`):** SQLite olmayan / bozuk `YBT.db` açılmaya çalışılınca açılan bağlantı kapatılmıyor, dosya kilitli kalıyordu (`EventDatabase.OpenConnection` hata yolunda bağlantıyı kapatır).
- Testler: `Revizyon83ParkurTakibiTests` (21; 5.000 / 10.000 sporcu performansı, veri güvenliği, geçici kopya, gerçek arşiv geri testi `YBT_R35_REAL` + `YBT_R83_OUT`), tanılama `--r83` (`--demo` ile).

## 2026-12-14 — Sürüm 0.14.1: Revizyon 82 — Mesafe seçimli YARIŞ START

- **Mesafeler panelinde seçim kutusu:** her mesafe kartının başında küçük bir kutu (çoklu seçim, varsayılan seçili değil). Reader bağlantı göstergesinden ve sonuç tablosu süzgecinden bağımsızdır; kartın genişliği, sporcu sayıları, kontrol noktaları, kronometre ve düzenleme düğmesi korunur.
- **Seçilince:** kart turuncu çerçeve ve "START VERMEYE HAZIR" — cihaz koşulu sağlanmıyorsa (Start noktasında reader yok, reader bağlı değil, reader saati doğrulanmadı) kırmızı uyarı. Yarış başlamaz; seçim kaldırılınca hazırlık iptal olur. Aynı START / FINISH reader'ını kullanan mesafeler bağımsız seçilir. Mesafede birden çok yarış grubu varsa YALNIZCA o mesafeye özgü gruplar kartta ayrıca seçilebilir (grup startı birden çok mesafeyi kapsıyorsa kartta gösterilmez — diğer mesafeleri başlatırdı).
- **Üst araç çubuğunda büyük turuncu "YARIŞ START (n)":** yalnızca seçili ve koşulu sağlanmış mesafeleri başlatır; hepsine aynı resmi Gun Start (Master Clock: gerçek yarışta doğrulanmış referans / NTP saati). Saat girişi ve onay penceresi YOK. Seçilen mesafelerden biri koşulu sağlamıyorsa HİÇBİRİ başlatılmaz (kısmi start yok), sorunlu mesafe bildirilir. Başlayanların kronometresi çalışır, kart yeşil çerçeve + "START VERİLDİ", kutusu pasif; düğme yeşil "YARIŞ BAŞLADI" (pasif). İkinci tıklama hiçbir şeyi değiştirmez. Yarış sürerken başka mesafe seçilirse düğme yeniden turuncu olur — farklı zamanda start verilebilir, önceki startlar değişmez. Seçilmeyen mesafeye dokunulmaz.
- **Ortak altyapı:** reader kartındaki START (Revizyon 81) ve YARIŞ START aynı hazırlık / start yolunu kullanır (`EventRuntime.Revision81.cs` hedef başına hazırlık, `EventRuntime.Revision82.cs`). Manuel Start, sağ tık hazırlığı ve reader renk standardı (siyah / kırmızı / yeşil; hazırlıkta turuncu) değişmedi; mesafe durumu reader ışığına karışmaz.
- **Merkezi sunucu ve saha:** resmi start (mesafe ve yarış grubu) START anında `POST /api/v1/races/{uid}/official-starts` ile bildirilir (sunucuya ulaşılamazsa 10 sn'lik merkezi tur yeniden dener; sunucuda kayıtlı start DEĞİŞTİRİLMEZ, farklıysa çakışma olarak döner; işlem kaydı "yaris-resmi-start"). Yetki mevcut yarış raporu yetkisi (`races:publish` / `races:write`; `inventory:read` ve cihaz anahtarı gönderemez). Etkin yarış Sürüyor'a geçer; yeniden yayımlama kayıtlı startları silmez. Saha bilgisayarının görevine `officialStarts` eklenir (Agent yalnızca bilgi olarak saklar; zamanlama yapmaz). Şema değişmedi (tanım JSON'unda isteğe bağlı alan).
- Testler: `Revizyon82MesafeStartTests` (4), `Revizyon82Tests` (sunucu, 4), Agent görevi testi (1), tanılama `--r82` (`--demo` ile).
- Test düzeltmesi: Docker `--r61` bağlantı durumu denetimi yalnızca o çalıştırmanın oluşturduğu bilgisayarlara bakar (kalıcı `ybt-test` veritabanında önceki Agent testinin eşleştirdiği bilgisayar doğru olarak "Çevrimdışı" görünüyor ve denetimi yanlışlıkla düşürüyordu).
- Tanılama zamanlaması düzeltmeleri (yalnızca test): YBT Client `--diag` sihirbazda adım değişimiyle birlikte Agent durumunun IPC ile yenilenmesini de bekler; `--r82` demo START'ı temizledikten sonra kart kronometresinin saniyelik yenilemesini bekler (yük altında kalite kapısında yanlış hata veriyorlardı).

## 2026-12-14 — Sürüm 0.14.0: Revizyon 81 — START / FINISH reader'ında manuel start hazırlığı

- **Reader kartının sağ tık menüsünde "Start Vermeye Hazır"** — START görevi olan bütün reader'larda (ortak Start / Finish halısı ve ayrı Start noktası; görev motorun parkur yuvalarından). Ana ekrandaki reader kartında ve sağ paneldeki reader satırında aynı menü; mevcut seçenekler (Bağlan / Bağlantıyı Kes, Ayarlar, Reader'ı Temizle, Zamanı Eşitle, Sil) korunur.
- **Hazırlık:** kart turuncu olur, "START BEKLENİYOR" yazar ve büyük, okunaklı **START** düğmesi görünür. Yarış başlamaz, resmi start yazılmaz, kronometre çalışmaz; reader bağlantısına dokunulmaz, ham chip okumaları gelmeye devam eder. Hazırlıktayken menüde "Start Hazırlığını İptal Et" (resmi start yazılmaz).
- **Güvenlik:** hazırlığa yalnızca reader gerçekten bağlı ve saati doğrulanmış şekilde eşitken (ortak ışık YEŞİL) geçilir; değilse seçenek pasif, nedeni ipucunda. Hazırlık sırasında bağlantı kesilirse kart SİYAH, saat doğruluğu bozulursa KIRMIZI olur ve START pasifleşir; START anında da yeniden denetlenir (manuel hazırlık bağlantı / saat denetimlerini geçersiz kılmaz).
- **START:** basıldığı anda resmi Gun Start zamanı kaydedilir — gerçek yarışta doğrulanmış referans (NTP) saatinden (reader saatleri bununla eşit; bilgisayar saatinin sapması resmi starta geçmez). Kayıt mevcut yoldan (`SetGun` / `SetGroupGun`: günlük, sonuç hesabı, merkezi sunucuya resmi start bildirimi ve saha saat eşitleme kilidi). Mesafe kartındaki yarış kronometresi çalışmaya başlar, reader kartı normal ışığına (yeşil) döner.
- **Tekrar yok, gruplar bağımsız:** START verilmiş mesafe / yarış grubu için yeniden hazırlık yapılamaz ve verilmiş start'ın üzerine yazılmaz. Reader'ın noktasında henüz başlamamış başka mesafe / grup varsa bağımsız olarak hazırlanıp START alabilir; birden çok başlamamış hedef varsa hazırlıkta hangilerine START verileceği sorulur (varsayılan hepsi). Aynı hedef aynı anda iki kartta beklemez.
- Servis `EventRuntime.Revision81.cs` (`StartPrepCandidates`, `StartPrepBlocker`, `PrepareStart`, `CancelStartPrep`, `GiveStart`, `StartClockNow`), arayüz `MainWindow.Revision81.cs`. Hazırlık yalnızca bellektedir (program kapanınca kalkar; resmi start değildir).
- Testler: `Revizyon81StartHazirlikTests` (4; yerel TCP reader + sahte referans saat), tanılama `--r81` (`--demo` ile).

## 2026-12-14 — Sürüm 0.13.9: Revizyon 80 — Geri Al işlemine onay penceresi

- **Geri Al artık doğrudan geri almaz:** önce ayrı, koyu antrasit / turuncu temalı onay penceresi açılır (standart beyaz Windows uyarısı değil). Soru: "Aşağıdaki işlemi geri almak istediğinizden emin misiniz?" Pencerede: geri alınacak işlemin açıklaması, işlem tarihi ve saati (ve yapan kullanıcı), etkilenen sporcular (göğüs no + ad soyad), her kayıt için şu anki değer ve geri yüklenecek önceki değer, toplam etkilenen sporcu / kayıt / derece sayısı. E-posta ve telefon değerleri gösterilmez ("değişti (gizli)").
- **Düğmeler:** "Evet, Geri Al" ve "Vazgeç". Varsayılan ve odaklı düğme Vazgeç (Enter = Vazgeç); ESC ya da pencereyi kapatmak Vazgeç sayılır ve hiçbir şey değişmez.
- **Bütün geri alma yolları aynı pencereden geçer:** ana ekran Geri Al düğmesi ve Ctrl+Z, Manuel Derece Girişi penceresindeki Geri Al, Toplu Derece penceresindeki Geri Al, YBT Asistan'ın Geri Al düğmesi ve "geri al" komutu. Bu yollardaki bilgi / hata iletileri de koyu temalı.
- **Toplu işlemlerde** kaç sporcunun ve kaç derecenin etkileneceği yazılır. **Manuel Derece Ekle** gibi otomatik yeniden hesaplanan ara dereceler içeren işlemlerde bunların da geri alınacağı ayrıca belirtilir (sayısıyla; tabloda "otomatik" işaretli satırlar).
- **Yeniden doğrulama:** "Evet, Geri Al"a basıldığında önizleme yeniden kurulur; pencere açıkken yeni veri geldiyse (sporcunun yeni gerçek okuması) ya da kayıt / geri alınacak işlem değiştiyse hiçbir şey yazılmaz ve pencere güncel bilgilerle, "kayıtlar değişti" notuyla yeniden açılır. Geri alınamayan işlemde (sporcu sonradan değişti, göğüs no / chip başka sporcuda, işlem zaten geri alınmış) neden pencerede kırmızı yazılır, "Evet, Geri Al" pasiftir.
- Geri alma mantığı değişmedi (`UndoLast`, `UndoPassOperation`; ham chip okumaları hiçbir yolda değişmez, kayıtlar silinmez). Servis `EventRuntime.PreviewNextUndo` / `PreviewPassUndo` / `ConfirmUndo` (`EventRuntime.Revision80.cs`), pencere `UndoConfirmDialog`, ortak akış `UndoConfirm`.
- Testler: `Revizyon80GeriAlOnayTests` (5), tanılama `--r80` (`--demo` ile); `--r26`, `--r74`, `--r78` tanılamaları onay penceresini otomatik yanıtlar.
## 2026-12-14 — Sürüm 0.13.8: Revizyon 79 — Tüm Reader Dashboard

- **Reader Yönetimi'nde yeni düğme "Tüm Reader Dashboard"** (Genel Dashboard'un hemen yanında): açık yarışa tanımlı bütün reader'lar tek pencerede ayrı kartlar halinde. Ayrı, büyütülebilir, görev çubuğunda görünen ve ikinci monitöre taşınabilir pencere (tek pencere; son konumunda açılır), F11 / düğme ile tam ekran. Reader sayısı sabit değil — yarış yapılandırmasından; kartlar pencere boyutuna göre otomatik yerleşir (1920×1080 tam ekranda 24 reader'a kadar kaydırmasız, daha çoksa en küçük okunur boyutta dikey kaydırma) ve içerik kart boyutuna ölçeklenir.
- **Kart:** reader adı, kontrol noktası, mesafe(ler), bilgisayar adı, reader IP, bağlantı durumu, reader saati, NTP saati, zaman eşitleme durumu, toplam ham chip okuma, son chip numarası ve zamanı, son 1 dakikadaki okuma (reader sayacından; pencere açıldıktan sonra 60 sn dolana kadar "son N sn"), sunucuya aktarılan / aktarılmayı bekleyen veri. Kaynağı olmayan bilgi uydurulmaz ("—"): merkezi sunucuya chip aktarımı henüz geliştirilmediği için aktarım değerleri "—"; saha bilgisayarındaki (YBT Agent) reader'ın chip sayısı ve saati bu bilgisayara gelmiyorsa "—" (0 gösterilmez); ölçülmemiş reader saati "--:--:--".
- **Üst özet:** toplam reader, bağlı, yarışa hazır (yeşil), zaman eşitlemesi gereken (kırmızı), bağlı olmayan (siyah), toplam chip okuması, aktarılmayı bekleyen veri.
- **READER RENK STANDARDI:** kart çerçevesi, durum noktası, durum yazısı ve reader saati ortak ışıktan (`GetReaderLight`; SİYAH bağlı değil / doğrulanamıyor, KIRMIZI bağlı ama saat eşit değil / doğrulanmadı, YEŞİL bağlı ve saat doğrulanmış) — saniyede bir kendiliğinden güncellenir. Ana makineye doğrudan bağlı reader'lar ve uzak YBT Agent reader'ları (merkezi durum, Revizyon 71) aynı ekranda; dosyadan içe aktarılmış geçmiş kaynaklar canlı reader kartı olarak gösterilmez (yalnızca sayısı yazılır), yarıştan kaldırılmış reader gösterilmez.
- **Canlı ve güvenli:** veri mevcut bağlantıların sayaçlarından ve saat ölçümünden okunur (`EventRuntime.GetReaderDashboard`, salt okunur): kart başına yeni TCP bağlantısı açılmaz, reader'a komut gönderilmez, veritabanı sorgusu yapılmaz; reader bağlantıları ve chip veri toplama etkilenmez.
- **Reader detayı:** karta çift tıklama mevcut tekil Reader Dashboard'u açar. "Zamanı Eşitle" kartta yalnızca gerektiğinde (kırmızı) ve yarış güvenliği izin verdiğinde görünür: bu bilgisayar reader'a bağlı, NTP referansı var, reader IP'si tanımlı, aktif yarış / simülasyon / salt okunur engeli yok (`ClockChangeBlocker`). Mevcut eşitleme penceresini açar; kart yalnızca gerçek cihaz yanıtıyla yeniden ölçülüp doğrulanınca yeşile döner (eşitleme mantığı değişmedi). Uzak (Agent) reader'ın saati bu ekrandan eşitlenmez.
- Mevcut Genel Dashboard, tekil Reader Dashboard ve nokta dashboard'u değişmedi; koyu antrasit / turuncu tema korunur.
- Testler: `Revizyon79TumReaderDashboardTests` (17), tanılama `--r79` (`--demo` ile).

## 2026-12-13 — Sürüm 0.13.7: Revizyon 78 — Tüm manuel derecelerin düzenlenebilmesi ve otomatik yeniden hesaplama

- **Manuel Derece Ekle'de bütün dereceler düzenlenebilir:** START, bütün ara kontrol noktaları ve FINISH; chip kaynağından gelen, kayıtlı manuel, yetkili düzeltilmiş ve tahmini dereceler. Her satırda ortak Saat : Dakika : Saniye kutuları (salise yok), mevcut derece kutulara kendiliğinden gelir. Değiştirilmeyen gerçek derecenin milisaniyesi korunur (kutudaki tam saniye değer aynen yeniden yazılırsa değişiklik sayılmaz).
- **Tablo sütunları:** Kontrol Noktası · Mesafe · Mevcut Derece (salt okunur, milisaniyesiyle) · Yeni Derece (Saat : Dakika : Saniye) · Fark · Kaynak. Otomatik yeniden hesaplanan dereceler turuncu ("Tahmini (otomatik)"), operatörün değiştirdiği "Manuel" (kalın). Satır açıklaması ipucunda, bulgular pencerenin altında.
- **Otomatik yeniden hesaplama** (`ManualDegreePlanner`): START, FINISH ve elle değiştirilen ara noktalar sabit referanstır; iki referans arasındaki bütün diğer dereceler (mevcut chip dahil) sporcunun eski etap oranları korunarak hesaplanır — yeni = yeni START + (eski − eski START) · (yeni FINISH − yeni START) / (eski FINISH − eski START); referanslar değişmediyse satır aynen kalır. Geçerli eski dağılım yoksa (ör. eski FINISH yok) mevcut geçişler korunur, geçişi olmayan noktalar metreyle orantılı hesaplanır (metresi bilinmeyen nokta uydurulmaz). Eski START yoksa oran hesabında resmi start kullanılır. Kronolojik sıra, start penceresi ve En Kısa Geçerli Derece kuralları denetlenir. Resmi Gun Start değişmez.
- **Kayıt:** Kaydet = tek atomik işlem (tek işlem kaydı, tek Geri Al). Sonuçta zamanı olan noktadaki yeni derece ayrı yetkili düzeltme kaydıdır (ham chip okuması silinmez / değişmez, sonuç düzeltilmiş dereceyi kullanır); otomatik hesaplananlar giriş biçimi "otomatik yeniden hesaplanan" (`ManualInputMode.Recalculated`) olarak işaretlenir ve gerçek geçiş / kanıt sayılmaz; geçişi olmayan noktadaki otomatik derece tahmini ara geçiştir (sonuca girmez, Revizyon 74 kuralı). Mevcut ölçüm değişiyorsa yetkili onayı (ad) zorunlu — "Onaylayan yetkili" kutusu her zaman görünür. Gun Time, Mat Time, genel klasman ve kategori sıralaması hemen güncellenir. Geri Al bu işlemle değişen bütün dereceleri tek seferde önceki durumuna döndürür; Vazgeç hiçbir şey yazmaz.
- **Kilitli kalanlar (mevcut kural):** çok turlu mesafede ve ortak Start / Finish halısının START / FINISH satırında mevcut ölçüm bu pencerede değiştirilemez (düzeltme bütün turların / start ile finişin yerine geçerdi); bu satırlar sabit referanstır ve nedeni ipucunda yazılır.
- **Pencere:** tasarım korundu; Kaydet / Vazgeç ayrı alt şeritte ve pencere ekranın çalışma alanına sığdırılır — en küçük boyutta da düğmeler tamamen görünür, uzun bulgu listesi kaydırılır. Ana tablodaki ipucu otomatik yeniden hesaplanan dereceyi ayrıca belirtir.
- Testler: `Revizyon78DereceDuzenlemeTests` (8), tanılama `--r78` (`--demo` ile); `--r74` sütun başlığı beklentisi güncellendi.

## 2026-12-13 — Sürüm 0.13.6: Revizyon 77 — StartList e-posta ve telefon aktarım hatası

- **Kök neden:** eski program klasöründen dönüştürülen yarışlarda sporcu dosyası (`Contestants.txt`, "…;Email;Phone;…") okunurken Email / Phone alanları atlanıyordu (`LegacyFormats.ParseContestants`); Revizyon 74'ten önce yüklenen StartList'lerde de bu alanlar yoktu. Sporcu düzenleme penceresindeki alanlar bu yüzden boştu. Yeni StartList aktarımı (sütun önerisi → `SheetAthlete` → `Athlete` → `athletes.email / phone` → pencere) çalışıyordu; zincir uçtan uca testle doğrulandı.
- **Mevcut yarışlar yeniden oluşturulmadan / StartList yeniden yüklenmeden tamamlanır:** yarış açılırken BİR KEZ (meta `contacts_r77`, değişiklik varsa önce işlem öncesi güvenlik yedeği) yarış klasöründeki kaynaklardan — `Import` klasörüne kopyalanmış StartList'ler (başlıktan göğüs no + ad / soyad + iletişim sütunu kesin bulunursa) ve eski programın özgün sporcu dosyası (`Import\Eski program\Contestants.txt`). Eşleştirme göğüs numarası + ad / soyad doğrulamasıyla (Türkçe karakter / büyük-küçük harf / boşluk farkı yok sayılır, ikinci ad ayrı olabilir); ad uyuşmayan, adsız, kaynakta tekrarlanan göğüs no yazılmaz. **Yalnızca boş alan doldurulur**; dolu (elle girilmiş / düzeltilmiş) değer korunur. Biçimi e-posta / telefon olmayan değer yazılmaz (eski program Email alanına ülke adı yazmış olabilir). Yeni yarışlarda çalışmaz.
- **Telefon metin olarak** (baştaki 0 ve +90 korunur); StartList yeniden yüklenince boş hücre dolu e-posta / telefonu artık SİLMEZ. "Telephone" sütun adı da tanınır (Email, E-mail, Mail, E-posta, Phone, Mobile, GSM, Telefon, Cep Telefonu zaten tanınıyordu; büyük / küçük harf, Türkçe karakter ve boşluk farkı yok sayılır).
- Motorda yalnızca iletişim alanları güncellenir (`RaceEngine.SetContacts`): derece, chip, kategori, mesafe, grup, sıralama ve ham okumalar değişmez. E-posta / telefon sonuç ekranlarına, dışa aktarmalara, merkezi sunucuya ve saha Client'ına gitmez (Revizyon 74 kuralı); günlüğe yalnızca sayılar yazılır.
- Testler: `Revizyon77IletisimTamamlamaTests` (39), gerçek yarış kopyası `Revizyon77GercekYarisTests` (`YBT_R35_REAL`; isteğe bağlı `YBT_R77_STARTLIST` / `YBT_R77_BIB` ile StartList karşılaştırması).

## 2026-12-13 — Sürüm 0.13.5: Revizyon 76 — Standart manuel derece giriş bileşeni

- **Ortak WPF bileşeni `DegreeBoxes`** (`src\Timing.Desktop\DegreeBoxes.cs`): yan yana üç sayısal kutu **Saat · Dakika · Saniye** (Türkçe etiketler); salise / milisaniye kutusu YOK, mutlak geçiş saati istenmez. Varsayılan 00 : 00 : 00; saat 24 ile sınırlı değil (0–999), dakika / saniye 0–59; harf, eksi işareti, boşluk ve aralık dışı değer klavyeden ve yapıştırmayla yazılamaz; TAB ile Saat → Dakika → Saniye; kutudan çıkınca iki haneye tamamlanır (HH:mm:ss). Koyu antrasit / turuncu tema stilleri kullanılır. Tablo satırı için etiketsiz `CompactDegreeBoxes`.
- **Kullanılan bütün manuel derece ekranları:** Manuel Derece Girişi (her eksik satır; yalnızca yazılan satır kaydedilir — dokunulmayan 00:00:00 kaydedilmez), Ölçüm düzeltme (Düzelt), Manuel Derece Ekle (START, FINISH ve tablodaki düzenlenebilir ara satırlar; chip / kayıtlı satırlar metin olarak, milisaniyesiyle), Toplu Derece Hesaplama arıza aralığı (her uç onay kutusuyla isteğe bağlı). En Kısa Geçerli Derece kutuları (`DurationBoxes`) aynı bileşenin üzerine taşındı (saat sınırı 99, önceki davranış).
- **Kesirli saniye:** manuel derecenin kesirli saniyesi arka planda 0 (`RaceDegree.WholeSeconds`; `ManualTimeInput` derece kipi ve `SaveManualDegree` da uygular). Gerçek chip okumalarının milisaniyesi ve otomatik hesaplanan ara geçişlerin hassasiyeti DEĞİŞMEDİ (testli).
- YBT Asistan kesinti aralığı metin komutu olarak kaldı (sohbet metni; kutu yok) — artık salise kabul etmez, saat 3 haneye kadar.
- Revizyon 75'in metin biçimli derece kutularının yerine geçer; tanılama `--r75` yerine `--r76`.
- Testler: `Revizyon76DereceKutulariTests` (15); R74 / R75 testlerinde milisaniyeli manuel derece beklentileri tam saniyeye güncellendi.

## 2026-12-13 — Sürüm 0.13.4: Revizyon 75 — Evrensel manuel derece giriş standardı

- **Kural:** operatörden manuel yarış derecesi istenen her yerde günün saati yerine **yarış başlangıcından geçen süre** girilir: `SS:dd:ss` ya da `SS:dd:ss.fff` (milisaniye isteğe bağlı; saat 0–99, dakika / saniye 0–59). Örnek: `02:50:03`. İki parçalı "50:03" belirsiz olduğu için reddedilir. Ortak ayrıştırma / gösterim `Timing.Racing.RaceDegree` (tek kaynak).
- **Referans:** varsayılan **Gun Time** (resmi yarış ya da grup startı); Mat Time yalnızca açıkça seçilince (sporcunun start matı geçişinden) — iki referans karıştırılmaz, ekranda yazılır. Mutlak geçiş zamanı arka planda resmi start + derece olarak hesaplanır (gece yarısı aşılır). **Resmi start bilinmiyorsa hesap yapılmaz, sahte saat oluşturulmaz** (giriş reddedilir).
- **Manuel Derece Girişi:** "Geçiş saati" giriş kutusu kaldırıldı; satırda tek kutu "Derece (Gun Time / Mat Time)", geçiş saati salt okunur (gerçek reader okuması özgün biçimde). **Düzelt** penceresinde mutlak saat seçeneği kaldırıldı; varsayılan Gun derecesi, mevcut derece önceden dolu.
- **Manuel Derece Ekle:** START derecesi varsayılan **00:00:00** (geç start alan sporcu için değiştirilir), FINISH ve ara satırlar derece; tablo "DERECE (GUN TIME)" düzenlenebilir + "GEÇİŞ SAATİ (SALT OKUNUR)"; START / FINISH girilince eksik ara dereceler metre oranıyla hesaplanır (Revizyon 74 kuralı). Kayıt Gun derecesi biçimiyle ve operatörün gördüğü derece metniyle saklanır.
- **Toplu Derece Hesaplama arıza aralığı** ve **YBT Asistan kesinti aralığı** ("01:20:00-01:40:00") resmi starttan geçen süre; saat biçimi aralık sayılmaz.
- **Sporcu penceresi** geçiş tablosuna "Derece (Gun Time)" sütunu (salt okunur).
- İşlem özeti / Geri Al metinlerinde manuel geçiş derece olarak yazılır. Bütün manuel derece işlemleri mevcut Geri Al altyapısıyla (aynı işlem kaydı).
- **Dışında kalanlar (değişmedi):** reader saatleri, NTP, resmi Gun Start girişi, Start Geçiş Penceresi / Min / Max Lap süre ayarları, ham chip okumaları ve biçimleri. Önceki sürümlerde "mutlak saat" olarak kaydedilmiş manuel girişler aynen okunur (`ManualInputMode.Clock` yalnızca eski kayıt ve iç API için).
- Testler: `Revizyon75DereceGirisTests` (23), tanılama `--r75`; mevcut testlerde iki parçalı derece metinleri üç parçalı yapıldı.

## 2026-12-13 — Sürüm 0.13.3: Revizyon 74 — Sporcu bilgileri, Manuel Derece Ekle ve Geri Al

- **Sporcu düzenleme penceresi** (mevcut pencere korunarak büyütüldü, yeniden boyutlandırılabilir): **Ülke** aranabilir / süzülebilir açılır liste — yalnızca bu yarışın StartList'indeki ülke değerleri (sabit dünya listesi yok, biçim dönüştürülmez), alfabetik, kod ya da ad yazarak aranır; StartList değişince liste kendiliğinden güncellenir. **Cinsiyet**, **Yaş Kategorisi** (seçili mesafenin mevcut kategorileri, mesafe değişince yenilenir), **Mesafe**, **Durum** açılır liste. Yeni alanlar **E-posta**, **Telefon** (metin — baştaki 0 ve uluslararası kod korunur), **Şehir**, **İlçe**; eşleştirilmemiş StartList sütunları **Ek Bilgiler** tablosunda (alan / değer). Geçiş tablosu korundu; tahmini geçişler turuncu "~".
- **StartList:** E-posta (Email, E-mail, Mail, E-posta), Telefon (Phone, Mobile, GSM, Telefon, Cep Telefonu), Şehir (City, Şehir, İl), İlçe (Town, District, İlçe) sütunları mevcut eşleştirme ekranında kendiliğinden önerilir; birden çok aday sütun varsa TAHMİN EDİLMEZ (kullanıcı seçer). Sütunu olmayan yeni liste mevcut iletişim bilgisini silmez. Özgün StartList dosyasına yazılmaz.
- **Manuel Derece Ekle** (sporcu penceresinde turuncu düğme → ayrı pencere): mesafenin START, bütün ara noktaları ve FINISH'i yarış yapılandırmasından. START ve FINISH (tarih + saat, kesirli saniye; yalnızca saat yazılırsa gün START'tan, gece yarısını aşan saat ertesi güne) girilince eksik ara noktalar **metre oranıyla** hesaplanır; gerçek chip geçişleri korunur ve en yakın güvenilir geçişler arasında hesap yapılır. Tablo: Kontrol noktası, Mesafe, Geçiş tarihi ve saati, Başlangıçtan itibaren geçen süre, Kaynak (Chip / Manuel / Tahmini — turuncu). Hesaplanan ara zaman elle değiştirilebilir (→ Manuel). Kronolojik sıra ve En Kısa Geçerli Derece denetlenir. **Kaydet** = tek atomik işlem; **Vazgeç** hiçbir şey yazmaz. Manuel START resmi Gun Start'ı değiştirmez; Gun / Mat mevcut kurallarla. Tahmini geçişler sonuca / sıralamaya girmez, gerçek ölçüm gibi gösterilmez, sonradan gerçek chip gelince geçmişe alınır. Ham chip okumaları değişmez.
- **Geri Al** (üst menüde turuncu geri dönüş oku + Ctrl+Z; metin kutusundaki Ctrl+Z kutunun kendi geri almasıdır): DQ / DNS / DNF / Normal, sporcu bilgileri (ülke, e-posta / telefon, şehir / ilçe, chip / göğüs no, mesafe / kategori, grup), sporcu ekleme / silme, toplu durum değişikliği (tek işlem), manuel zaman ekleme / düzeltme, Manuel Derece Ekle (tek işlem), asistan tahminleri. Her basış son işlemi geri alır; ipucu ne geri alınacağını söyler; işlem yoksa pasif. Geçmiş yarış veritabanında (program kapanınca kaybolmaz, silinemez); veritabanı bütünüyle geri yüklenmez, yalnızca o işlem tersine çevrilir; sonradan başka yoldan değişen kaydın üzerine yazılmaz (ret + günlük). Ham okuma, canlı veri toplama, merkezi aktarım, resmi start ve reader komutları geri alınmaz. StartList içe aktarma geri alma kapsamında değildir.
- **Kişisel veri:** e-posta / telefon yalnızca sporcu yönetiminde; sonuç dışa aktarmaları (Excel / PDF / CSV), QuickExport, Contestants.txt, merkezi sunucu ve saha Client'ına yazılmaz; geri alma açıklamaları ve günlüğe değerleri yazılmaz.
- **Düzeltme (kök neden):** uygulamanın ortak ComboBox şablonunda düzenlenebilir metin kutusu yoktu → yazılabilir açılır kutular (ör. Manuel Derece Girişi "Kaynak") boş görünüyor ve içine yazılamıyordu. Yazılabilir kutulara ayrı şablon (`EditableComboBoxTemplate`, `PART_EditableTextBox`) eklendi; seçimli kutuların görsel ağacı değişmedi.
- **Saat ölçümü (kararlılık):** reader saat yanıtları tutarsız çıktığında nedeni belirlemek için beklenen süre en az 100 ms (ağır yükte "başka program bağlı" nedeni "tutarsız" olarak yazılabiliyordu; ölçüm her iki durumda da zaten reddediliyordu). Başarılı ölçüm yolu değişmedi.
- **Veri:** şema 16 — `athletes` tablosuna `email`, `phone`, `city`, `town`, `extra_json`; yeni `undo_history` (silme / değiştirme tetikleyicili). Eski yarışlar açılışta veri kaybı olmadan yükseltilir.

## 2026-12-11 — Sürüm 0.13.2: Revizyon 73 — Yarışı Sunucuya Gönder ve otomatik saha görevi dağıtımı

- **YBT.exe:** üst menüde Envanter'in yanında **Yarışı Sunucuya Gönder**. Tek tıklama: ön kontrol (hangi mesafe / nokta / cihaz sorunlu yazılır) → gönderme → görevlerin dağıtılması. Durum çubuğu: gri gönderilmedi, turuncu güncelleme gerekli, yeşil eşit, kırmızı başarısız. Sonuç penceresi yalnızca Agent'ların gerçek "alındı" onaylarını sayar. Yeni **Yarış Hazırlığı** ekranı (Reader Yönetimi). Envanter'deki eski aktarma düğmesi yeni akışa bağlandı.
- **Merkezi sunucu:** `POST /api/v1/races/{uid}/publish`, `GET /api/v1/races/{uid}/status`; yeni en az yetkili anahtar `races:publish` (yalnızca gönderme + durum; envanteri okuyamaz). Aynı içerik yeni revizyon üretmez; başka etkin yarışta çakışma bildirilir; yarış sürerken görev değişikliği reddedilir. Gönderme resmi start DEĞİLDİR. Geçiş 6 (yalnızca ekleme: `ybt_race_configs`, `ybt_task_receipts`).
- **Web Admin → Yarışlar:** görev dağıtım tablosu (bağlantı, görev alındı / bekliyor, nokta, reader'lar, son bağlantı), revizyon, son güncelleme, ana makine noktaları.
- **YBT Agent / Client:** görevi kendiliğinden alır, yerel diske kaydettikten SONRA onay gönderir; kapalıyken gönderilen görevi açılınca alır. Ham okumaya alındığı andaki kontrol noktası da yazılır; sonraki görev eski okumayı başka yarışa / noktaya bağlayamaz.
- **Ayarlar → Merkezi Sunucu:** ayrı "Yarış gönderme anahtarı" (aynı DPAPI şifreli depo).
- **Henüz yok:** chip okumalarının sunucuya aktarımı.

## 2026-12-11 — Sürüm 0.13.1: Revizyon 72 — YBT Client "Cihazı Eşleştir" düğmesi

- Eşleştirilmemiş bilgisayarda "Merkezi cihaz ataması bekleniyor" yazısının altında turuncu **Cihazı Eşleştir** düğmesi. Mevcut güvenli eşleştirme penceresini açar (yeni sistem yok); sunucu adresi kayıtlıysa doğrudan kod adımı, değilse önce sunucu adresi adımı.
- Başarılı eşleştirmede pencere kendiliğinden kapanır, düğme kaybolur, yarış / kontrol noktası / reader bilgileri gelir. Başarısızlıkta ayrı hata penceresi. Eşleştirme kaldırılırsa düğme yeniden görünür.

## 2026-12-11 — Sürüm 0.13.0: Revizyon 71 — Client sadeleştirme, merkezi yarış yönetimi ve evrensel reader renk standardı

- **Reader renk standardı (siyah / kırmızı / yeşil):** tek karar yeri `Timing.Clock.ReaderStatusStandard` (YBT.exe, Agent, Client, YBT.Server). Siyah = bağlı değil / güncel bilgi yok; kırmızı = bağlı ama saati eşit değil ya da doğrulanmadı; yeşil = bağlı ve saati doğrulanmış. Reader durumunda turuncu / sarı / gri kalmadı; eski (30 sn'den yaşlı) bildirimle eski yeşil gösterilmez.
- **YBT Client:** tek saha ekranı — yarış adı, mesafeler, kontrol noktası, bilgisayar adı, reader kartları (reader / NTP saati), OKUNAN CHİP / AKTARILAN / BEKLEYEN kutuları, son okumalar tablosu. Menü, Ayarlar, Bağlantıyı Sına, Durumu Yenile, Cihazı Eşleştir kaldırıldı. Tek işlem: ZAMANI EŞİTLE (yalnızca gerektiğinde ve yarış güvenliği izin verdiğinde). Eşleştirilmemişse yalnızca "Merkezi cihaz ataması bekleniyor"; yetkili kurulum Ctrl+Shift+K.
- **YBT Agent:** merkezden atanan reader'lara kendiliğinden bağlanır, okumaları yerel veritabanına yazar, saatlerini 30 sn'de bir denetler (yalnızca getdate), durumu heartbeat ile bildirir; sunucu kesilse de son doğrulanmış görev / atamalarla sürer. Yarış sürerken ya da yarış durumu güvenilir bilinmiyorken reader saati DEĞİŞTİRİLMEZ. Saat algoritması YBT.exe ile ortak (`Timing.Clock`).
- **Web Admin → Yarışlar:** YBT.exe'den aktarılan yarışlar, yönetici etkinleştirmesi, kontrol noktası ↔ bilgisayar ataması, yarış sürerken kilit. Son aktarılan yarış tek başına hiçbir saha görevini değiştirmez. Reader durumu Dashboard / Reader'lar / Bilgisayarlar / Yarışlar'da aynı renkle. Saat denetim aralığı ve tolerans merkezden ayarlanır. Geçiş 5 (yalnızca ekleme).
- **YBT.exe:** Envanter → "Yarışı Merkezi Sunucuya Aktar" (races:write yetkili anahtar); saha reader'larının rengi merkezden (10 sn); ana makineye bağlı reader'lar sunucudan bağımsız.
- **Henüz yok (açıkça):** chip okumalarının sunucuya aktarımı (kutularda "—"), Web Admin'den uzaktan saat eşitleme, reader buzzer sesi (belgelenmiş komut yok).

## 2026-12-09 — Sürüm 0.12.9: Revizyon 70 — YBT Client güvenli cihaz eşleştirme ve canlı bağlantı takibi

- **Web Admin:** her bilgisayar satırında **Eşleştir** → yalnızca o bilgisayar kaydına bağlı, tek kullanımlık, 10 dk geçerli kod (`XXXX-XXXX`, kopyalanabilir; sunucuda yalnızca PBKDF2 özeti). Hatalı deneme sınırı (IP başına 15 dk'da 5, toplam 30 → 429). **Eşleştirmeyi Kaldır** cihaz anahtarını iptal eder (Agent bir sonraki heartbeat'te 401 alır, anahtarı siler). Durum rozetleri: yeşil Çevrimiçi / kırmızı Çevrimdışı (30 sn heartbeat yok) / gri Henüz eşleştirilmemiş; eşleşen cihazın gerçek makine adı, yerel IP'leri, Agent sürümü, son bağlantı zamanı. Dashboard "bağlı bilgisayar" sayısı yalnızca gerçek heartbeat'ten. Geçiş 4 (yalnızca ekleme).
- **YBT Client / Agent:** sihirbazın 3. adımı "Güvenli cihaz eşleştirme" çalışır (kod + Eşleştir); ana ekranda "Cihazı Eşleştir". Eşleştirme yönetici işlemidir (yükseltilmemiş Client UAC ile yardımcı kipi çalıştırır). Başarıda merkezi bilgisayar kimliği / adı, Agent ID `Config\pairing.json`'a (gizli değer yok), cihaz anahtarı makineye özel DPAPI ile `Config\secrets\device-key.bin`'e. Yeniden başlatma / güncelleme / IP değişikliğinde kod istenmez; sunucu adresi değişirse istek GÖNDERİLMEZ ("Sunucu değişti"). Heartbeat 10 sn; merkezden atanan reader'lar "MERKEZDEN ATANAN READER'LAR" panelinde "Bağlantı doğrulanmadı" ile (reader'a bağlanılmaz). Kod ve anahtar günlüğe yazılmaz. Sihirbazdaki Geri düğmesi hatası da düzeltildi (denetimler eski üst öğeden ayrılıyor).
- **YBT.exe Envanter:** pencere açıkken 10 sn'de bir `/api/v1/inventory/status` (inventory:read anahtarı — cihaz kimliği DEĞİL); yeni sütunlar EŞLEŞEN CİHAZ, YEREL IP, AGENT SÜRÜMÜ, SON BAĞLANTI; ulaşılamazsa "Bilinmiyor" (önbellek yok).
- **Güvenlik:** cihaz başına anahtar (yalnızca SHA-256 özeti sunucuda), yönetici parolası cihaza verilmez, kimlik IP'den bağımsız. Cihaz uç noktaları HTTPS ister; HTTP yalnızca `Ybt:Devices:AllowDevelopmentHttp=true` VE özel / döngü istemci IP'sinde (Docker geliştirme / test ortamında açık).
- **Docker yerel ağ testi:** `docker\YBT-YerelAg.ps1` (`-Ac -Ip <bu bilgisayarın özel IPv4'ü> [-SahaIp]` / `-Kapat` / durum) + `docker\compose.yerel-ag.yaml` — 127.0.0.1 yayını korunur, YALNIZCA verilen yerel IP eklenir (0.0.0.0 / genel IP reddedilir), PostgreSQL / YBT.Server yayın yapmaz. Güvenlik duvarı kuralı betik tarafından EKLENMEZ, yalnızca önerilir (yalnızca saha IP'si, Özel profil).
- **Reader saati testlerinin aralıklı hatası (kesin neden kanıtlanmadı):** `IpicoControlClient` zaman çizgisinin başlangıcı UTC + Stopwatch'ı aynı ana bağlar (`CaptureAnchor`; ölçüm kuralı, tolerans ve komutlar değişmedi); sahte test reader'ının işleme süresi sabitlendi; Revizyon 63 / 65 saat testleri diğer testlerle aynı anda çalışmaz. Beklentiler gevşetilmedi.
- Docker `ybt-test` ve `ybt-dev` 0.11.8 → 0.12.9 güncellendi (önce yedek; yönetici, 20 bilgisayar, 20 reader, işlem kayıtları korundu).

## 2026-12-09 — Sürüm 0.12.8: Revizyon 69 — YBT Client yükseltme hatasının nedenini kanıtla ayıran kurulum tanılaması

Saha bildirimi (SPOR-COM1): 0.12.3 (imzasız) Agent çalışıyor; 0.12.6 (kurum içi imzalı) kurulumunda Agent başlamıyor, kurulum geri alıp 0.12.3'ü koruyor.

- **İnceleme (bu bilgisayar):** 0.12.3 → 0.12.6 Agent kaynak kodu fiilen aynı (yalnızca imza metni); farklar paketleme (Revizyon 66: DLL'ler program klasöründe) ve imza (Revizyon 67). **Gerçek 0.12.3 → 0.12.6 ve 0.12.3 → 0.12.8 yükseltmesi burada BAŞARILI**: servis LocalService olarak başladı, IPC yeni sürümle yanıt verdi, Agent ID korundu — sertifikası kurulmamış (0x800B0109) imzalı Agent servis olarak çalışıyor. Sonuç: sertifika güven hatası tek başına başlatma hatası DEĞİL; SPOR-COM1'deki neden o bilgisayara özgü (Revizyon 66'da orada Smart App Control engeli kaydedilmişti). Gerçek neden SPOR-COM1 kayıtları gelmeden KESİNLEŞMİŞ sayılmaz.
- **Kurulum artık nedeni kanıtla kaydeder** (`StartFailureDiagnosis`, yalnızca okur): servis Win32 / servise özgü çıkış kodları, Agent'ın servis dışında `--version` ile doğrudan çalıştırılması (Windows engeli 4551 ↔ program çalışıyor ayrımı), Code Integrity 3004 / 3033 / 3034 / 3076 / 3077 / 3089, Service Control Manager, .NET Runtime / Application Error olayları, bütün dosyaların imza durumu, Agent'ın bu denemedeki kaydı → `Logs\kurulum-tanilama-<zaman>.txt`; sınıf `ApplicationControl` / `AgentError` / `Timeout` / `Ipc` / `Unknown`. Kanıt geri almadan ÖNCE toplanır; pencerede "Neden:" satırı.
- **Servis başlatma beklemesi:** 30 sn → en çok 90 sn (ilk çalıştırmada Windows dosya denetimi gecikmesi); servis hata koduyla durursa hemen sonuç (Windows'un 5 / 30 / 60 sn yeniden başlatmaları başarısızlığı gizlemez); başarıda başlama süresi kayda yazılır.
- **Gerçek yükseltme testi** `tools\client-yukseltme-testi.ps1` (yönetici; yalnızca `YBTAgentTest` / `C:\YBT-Client-Test`): eski paket kurulur → yeni paketle yükseltilir → sonra güvenlik ayarına dokunmadan zorlanan başlatma hatası (aynı veri klasörünü tutan ikinci Agent) → kurulum BAŞARISIZ, tanılama `AgentError` + çıkış kodu 3 + Agent'ın hata satırı, eski sürüm geri kondu ve aynı Agent ID ile çalıştı.
- **Sertifika dağıtımı** (`docs/CLIENT_KURULUM.md`): 3.5 dağıtım sonrası denetim listesi, 3.6 SPOR-COM1 pilot sırası, 3a tanılama dosyasının okunması. Sertifika dağıtımı Smart App Control için YETMEZ (kural değişmedi).
- Değişmeyen: Agent / Client kodu, imzalama, geri alma (önceki dosyalar geri konur, önceki sürüm yeniden başlatılır), veri / Agent ID / ayarlar. Windows güvenlik ayarı, politika, güven deposu değiştirilmedi.

## 2026-12-09 — Sürüm 0.12.7: Revizyon 68 — Sade Zamanı Eşitle penceresi

Kullanıcı isteği: kalabalık pencere sadeleştirildi; yalnızca arayüz değişti, iş mantığı aynı.

- Pencerede yalnızca iki büyük kutu: **Reader Saati** ve **NTP Saati (UTC+03)** (saat 44 pt, tarih ayrı satırda); altta **Eşitle** ve **Kapat**. Saat dilimi metni yarışın referans saat diliminden.
- Kaldırıldı (ekrandan): tahmini saat, bilgisayar saati, son ölçüm farkı, eşitleme öncesi / sonrası fark, belirsizlik, bağlantı gecikmesi, toplam süre, sorgu sayısı, protokol, son eşitleme / ölçüm zamanı, kontrol bağlantısı, help doğrulaması, açıklama metinleri, "Yeniden Ölç" / "Referansı Yeniden Ölç" düğmeleri ve "NTP yoksa bilgisayar saatini referans al" kutusu. Bu ayrıntılar artık yalnızca günlüğe yazılır ("Zamanı Eşitle ölçümü", "Zamanı Eşitle sonucu").
- **Eşitle ek onay sormaz.** Başarıda pencerede tek satır: "Reader saati başarıyla eşitlendi." (zaten doğruysa "değişiklik gerekmedi"). Hata (aktif yarış, NTP yok, reader'a ulaşılamadı, doğrulanamadı) ayrı kısa pencerede; teknik metin kısaltılır (`ClockErrorText`).
- Değişmeyen: pencere açılınca doğrudan getdate ölçümü, NTP referansı (açılışta tazelenir), aktif yarış engeli (`ClockChangeBlocker`), setdate + yeniden ölçüm, tolerans ve ±50 ms hedef. NTP doğrulanmamışken bilgisayar saatini referans alma seçeneği arayüzden kalktı (NTP yoksa eşitleme yapılmaz, hata penceresi).
- Testler: `Revizyon68ZamanEsitlePencereTests`, tanılama `--r63` yeni pencereye göre (20 denetim).

## 2026-12-09 — Sürüm 0.12.6: Revizyon 67 — Kurum içi (kendinden imzalı) kod imzalama ve otomatik imza doğrulama

Kullanıcı kararı: ücretli sertifika alınmadan, yalnızca şirketin saha bilgisayarlarında kullanım için ücretsiz kendinden imzalı sertifika. Ayrıntı: `docs/CLIENT_KURULUM.md`, `docs/GUVENLIK_UYUMLULUGU.md` 3d.

- **Sertifika oluşturuldu:** `CN=YBT Kurum Ici Kod Imzalama, O=YBT`, RSA 3072, SHA-256, yalnızca Kod İmzalama, CA=false, 3 yıl. Özel anahtar yalnızca geliştirme bilgisayarında, **dışa aktarılamaz** (PFX / parola yok). Genel anahtar `sertifika\YBT-CodeSigning.cer` (depoda). Her sürümde AYNI sertifika; oluşturma / yenileme yalnızca `tools\sertifika-olustur.ps1` (elle).
- **Otomatik imzalama:** `tools\imza.ps1` kurum içi kip — `.cer` depodayken imza ZORUNLU; `YBT.exe`, `YBT.Client.exe`, `YBT.Agent.exe`, imzasız `e_sqlite3.dll` imzalanır, Microsoft imzalı WPF DLL'leri korunur, Setup en son imzalanır (signtool gerekmez; `Set-AuthenticodeSignature`). Ticari kip (YBT_SIGN_THUMBPRINT) değişmedi ve kendinden imzalıyı hâlâ reddeder.
- **Doğrulama kalite kapısında:** imza bütün mü (HashMismatch yok), imzalayan YBT sertifikası mı, özet SHA-256 mı (imzadaki PKCS#7'den) ve — AYRICA — bu bilgisayar yayıncıya güveniyor mu. "Geçerli imza" ile "güvenilir yayıncı" her raporda ayrı. YBT dosyasında beklenmeyen imzalayan kapıyı durdurur. Kurulum günlüğü / SURUM.txt güvenilmeyen kökü ayrı yazar (`Authenticode.Describe`, 0x800B0109).
- **Teslim klasörü `C:\YBT-Client-Deploy`** (`tools\client-teslim.ps1`, kapı sonunda): imzalı `YBT-Client-Setup.exe`, `YBT-CodeSigning.cer`, `SHA256SUMS.txt`, `imza-dogrulama-raporu.txt`, `KURULUM.md`. Özel anahtar dosyası (.pfx / .p12 / .pvk / .key) ya da özel anahtarlı .cer varsa başarısız; `.gitignore` bu uzantıları dışlar.
- **Kılavuz `docs/CLIENT_KURULUM.md`:** kurumsal yetkilendirme adımları, parmak izinin ayrı kanaldan teyidi, GPO / Intune / tek bilgisayar dağıtımı (Root + TrustedPublisher), geri alma, Client kurulumu, SAC ve App Control for Business değerlendirmesi, SPOR-COM1 pilot planı, yenileme.
- **Smart App Control:** Microsoft'a göre SAC yalnızca güvenilir sağlayıcıların sertifikalarını dikkate alır → kendinden imzalı sertifikayla SAC açık bilgisayarda engel BEKLENİR. **SPOR-COM1'de doğrulanmadı; SAC engeli çözülmüş sayılmaz.**
- **Ek düzeltme — YBT Client açılışında E/H sorusu:** kök neden: soru Client'tan değil kurulum paketinden geliyordu — `YBT-Client-Setup.exe` bir konsol (CMD) programıydı, her çalıştırmada "Devam edilsin mi? (E/H)" soruyor ve sonda "Enter'a basın" bekliyordu (ayrıca "İMZALANMAMIŞTIR" uyarısı yazıyordu). Şimdi Setup penceresiz konsolsuz (WinExe) bir ilerleme penceresi açar, soru sormaz; yetki onayı yalnızca Windows izin penceresi (UAC, atlatılmaz). Kaldırma (Uygulamalar listesinden) bir kez Evet / Hayır sorar (gerçek değişiklik). İmza durumu Windows doğrulamasından yazılır. Client açılışta soru sormadan Agent'a bağlanır; Agent servisi durmuşsa Client'ın kendi yetkisiyle bir kez başlatmayı dener (UAC açmaz; başaramazsa durumu gösterir, Ayarlar → Başlat yönetici izni ister); kayıtlı merkezi sunucuyu hemen denetletir; bağlantı olmasa da açılır. İlk kurulum sihirbazı yalnızca Agent'ta kurulum tamamlanmamışsa açılır (değişmedi). Ayarlar, Agent kimliği, sunucu adresi korunur.
- Yapılmayan: sertifika bu bilgisayarın ya da saha bilgisayarlarının güven deposuna EKLENMEDİ (bilgi işlem yetkisi); Defender / SmartScreen / SAC / güvenlik duvarı / politika değişmedi. Ana `YBT.exe` imzalı ama `e_sqlite3.dll`'yi hâlâ geçici klasöre imzasız çıkarıyor (bilinen risk).

## 2026-12-09 — Sürüm 0.12.5: Revizyon 66 — YBT Agent Smart App Control engeli: kök neden, DLL'lerin geçici klasörden kaldırılması, başarısız kurulumun gösterilmesi

SPOR-COM1'de Smart App Control (VerifiedAndReputableDesktop, CodeIntegrity 3077 / 3089) `YBT.Agent.exe`'yi engelledi. Ayrıntı ve sertifika araştırması: `docs/GUVENLIK_UYUMLULUGU.md` (3a–3c).

- **Kesin neden:** `YBT.Agent.exe`, `YBT.Client.exe`, `YBT-Client-Setup.exe`, `YBT.exe` İMZASIZ (Windows doğrulaması NotSigned); üçüncü taraf `e_sqlite3.dll` İMZASIZ; .NET / WPF DLL'leri geçerli Microsoft imzalı. Ayrıca 0.12.0 – 0.12.4'te tek dosya EXE'ler (Setup dahil) imzasız `e_sqlite3.dll`'yi çalışma anında `%TEMP%\.net` klasörüne çıkarıp oradan yüklüyordu — EXE imzalansa bile SAC bu DLL'i engellerdi. 0.12.3'teki "kurulum %TEMP%'e dosya açmaz" ifadesi bu yüzden eksikti.
- **Paketleme:** `IncludeNativeLibrariesForSelfExtract=false` — yerel DLL'ler program klasörüne açık dosya olarak kurulur (Client kökü + `Agent\`), geçici klasöre hiçbir şey çıkarılmaz (gerçek denemede Agent `e_sqlite3.dll`'yi kendi klasöründen yükledi; Client tanılaması 40/40). Yükteki BÜTÜN EXE / DLL'lerin imzası denetlenir: geçerli imzalı Microsoft / üçüncü taraf dosyaları korunur, imzasızlar sertifika varsa imzalanır, bozuk / güvenilmeyen imza paketi durdurur; sıra iç bileşenler → yük → Setup. Rapor `dist\YBT-Client-imza-raporu.txt`; program klasörü ağacı `dist\YBT-Client-Dosyalar` (tek başına `dist\YBT.Client.exe` / `dist\YBT.Agent.exe` artık yazılmaz — DLL'leri olmadan çalışmazlar).
- **Kurulum:** yük yalnızca program klasörüne `.exe` / `.dll` yazabilir (alt yol / `..` reddedilir), SHA-256 listesi bütün dosyaları kapsar, `kurulu-dosyalar.txt` kaldırmada kullanılır, `SURUM.txt` her dosyanın imza durumunu yazar. **Agent başlatılamazsa ya da IPC doğrulanamazsa kurulum BAŞARISIZ** (çıkış kodu ≠ 0, Client açılmaz, kısayol / kaldırma kaydı yazılmaz): CodeIntegrity / Operational günlüğü (3077, 3033) YALNIZCA OKUNUR, engellenen dosya + politika + imza durumu gösterilir; önceki program dosyaları geri konur, yeni kurulumda servis kaydı silinir. Agent ID, yapılandırma, yerel veri, masaüstü kısayolu korunur.
- **Sertifika:** GEÇERLİ KOD İMZALAMA SERTİFİKAMIZ YOK — paket İMZASIZ ve Smart App Control açık bilgisayarda Agent YİNE ENGELLENİR (bu sürüm engeli kaldırmaz; engeli açıkça gösterir). Azure Artifact Signing Türkiye'deki kuruluşlar için uygun değil (yalnızca ABD / Kanada / AB / Birleşik Krallık ve bazı kaynaklara göre birkaç ülke daha; Türkiye yok). Öneri: Microsoft Güvenilir Kök Programı'ndaki bir kuruluştan şirket adına OV Code Signing sertifikası (donanım anahtarı / bulut HSM).
- **Yapılmayan:** Smart App Control açıkken gerçek kurulum ve servis testi (bu bilgisayarda SAC kapalı; açmak güvenlik politikası değişikliği — yapılmadı). Windows güvenlik ayarlarına, Defender'a, SmartScreen'e, SAC'a dokunulmadı; istisna eklenmedi.
- Bilinen risk (değiştirilmedi): ana `YBT.exe` de tek dosya ve `e_sqlite3.dll`'yi geçici klasöre çıkarıyor; SAC açık bilgisayarda aynı engel beklenir.

## 2026-12-09 — Sürüm 0.12.4: Revizyon 65 — IPICO hızlı ve yüksek hassasiyetli zaman eşitleme

Ana YBT.exe'de; Docker / merkezi sunucu / YBT Client gerekmez. Yalnızca belgelenmiş `help`, `getdate`, `setdate.yymmddHH:MM:SS` (9999 kontrol portu).

- **Gerçek cihazda ölçülen sınırlar (salt okunur):** ağ gidiş-dönüşü ~1–1,6 ms (TCP bağlantı süresi), `getdate` yanıtı ~41–60 ms → gecikmenin neredeyse tamamı reader'ın komut işleme süresi; aynı yazımda iki `getdate` sırayla işlenir (+48 ms, paralel sorgu hızlandırmaz). Reader saatini bu ~42 ms'nin hangi anında okuduğunu bildirmez → kesin ölçüm belirsizliğinin alt sınırı ~±21 ms; ASCII protokol saniye çözünürlüğündedir. IP-X Get-Date / Set-Date belgede yalnızca adıyla geçiyor (bayt biçimi yok; FSLS kayıtlarındaki `ab…a2c` saat kaydı salise içerir ama istenme komutu belgelenmemiş) → milisaniyeli ayar KULLANILMADI.
- **Gerçek cihaz bulgusu:** reader bir bağlantıya verdiği `getdate` yanıtını açık BÜTÜN kontrol bağlantılarına da yazıyor. YBT her komuttan önce bekleyen veriyi atar, reader başına tek kontrol bağlantısı tutar; ölçüm sırasında istenmeyen saat yanıtı görülürse (başka program aynı porta bağlı) ölçüm açık nedenle REDDEDİLİR (yanlış değer sessizce kabul edilmez).
- **Hız (eski algoritmanın kayıpları ölçüldü):** her ölçümde 6'ya kadar ince ayar turu (her biri bir saniye geçişi ~1 sn), her eşitlemede yeni bağlantı + 300 ms bekleme + `help`, setdate öncesi sabit 600 ms, sonrası 300 ms. Yeni: kontrol bağlantısı reader başına açık tutulur (60 sn boşta kalınca kapanır), `help` sonucu aynı bağlantı ayarında yeniden sorulmaz, sabit beklemeler kaldırıldı, sorgu sayısı dinamik — önceki ölçümden beklenen saniye geçişinin hemen önüne zamanlanan 2–4 sorgu; ek ince ayar YALNIZCA karar gerektiriyorsa. Zamanı Eşitle penceresinin açılış ölçümü (son 60 sn, aynı bağlantı) "önce" ölçümü olarak kullanılır (reader sapması belirsizliğe eklenir). Reader yanıt sınırı 3 sn → 1 sn. Farklı reader'lar bağımsız kilitlerle paralel (en çok 4).
- **Hassasiyet:** ince ayar sorgusu aralığı dengeli böler (genişlik → (genişlik + gidiş-dönüş) / 2). setdate referans saniye sınırına, reader'ın ÖLÇÜLEN setdate işleme gecikmesi kadar erken gönderilir (ilk eşitlemede getdate gidiş-dönüşü varsayılır; her eşitlemenin artığından gerçek gecikme hesaplanır, reader IP'si başına saklanır, yarış kaydına `ApplyDelayMs`). Artık anlamlıysa (> 10 ms ve ölçüm yarı genişliğinden büyük) EN ÇOK bir düzeltme daha; sonsuz döngü yok. NTP eşitlemeyle AYNI ANDA 4 sorguyla yenilenir, en kısa gidiş-dönüşlü yanıt kullanılır; referans, kontrol bağlantısının tekdüze (Stopwatch) zaman çizgisine taşınır — ölçüm sırasında ya da sonrasında Windows saati değişse de fark kaymaz; NTP yaşı belirsizliğe eklenir (sayaç sapması varsayımı 100 ppm). Windows saati değiştirilmez.
- **Gereksiz değişiklik yok:** taze ölçümle |fark| + ölçüm yarı genişliği ≤ 50 ms ise saat DEĞİŞTİRİLMEZ ("zaten hedef aralıkta"). Başarı ölçütü yine yarışın saat toleransı (varsayılan ±500 ms); ±50 ms hedefi ayrıca bildirilir, ölçülemeyen hassasiyet başarı gösterilmez.
- **Zamanı Eşitle penceresi:** doğrudan ölçülen reader saati (± ile, ham yanıt) ve "TAHMİN: son ölçüm bilgisayar saatiyle ilerletiliyor" satırı ayrı; bilgisayar saati, NTP referansı, eşitleme öncesi / sonrası fark, ölçüm belirsizliği, bağlantı gecikmesi (ağ + reader komut işleme), toplam eşitleme süresi ve aşamaları, sorgu sayısı (setdate dahil), kullanılan protokol, son eşitleme zamanı.
- **Sesli bildirim kaldırıldı (kullanıcı kararı):** bilgisayardan hiçbir ses çalınmaz; reader buzzer'ı için belgelenmiş komut olmadığından ses yok. "Zaman eşitlemesinde sesli bildirim" ayarı kaldırıldı (eski ayar dosyası sorunsuz okunur).
- **Güvenlik değişmedi:** aktif yarışta (resmi start, kesinleşmemiş) saat değiştirilmez; ham chip verisi, reader hafızası, firmware, ayarlar değişmez; reader yeniden başlatılmaz.
- **Gerçek cihaz karşılaştırma araçları:** `YBT.exe --ipico-olcum-karsilastir <ip> <klasör> [adet]` (SALT OKUNUR: help / getdate) ve `YBT.exe --ipico-esitle-karsilastir <ip> <klasör> [adet]` (eski / yeni eşitleme dönüşümlü; her denemeden önce reader saati bilerek 1–3 sn kaydırılır, sonra bağımsız hassas ölçüm; YALNIZCA kullanıcı onayıyla ve aktif yarış yokken). Eski algoritma yalnızca bu araçta (`LegacyReaderClockSync`).
- Testler: `Revizyon65ZamanEsitlemeTests` (sahte IPICO sunucusu ~40 ms işleme gecikmesiyle; gerçek cihaz değil), `Revizyon63ReaderSaatTests` güncellendi, `--r63` tanılaması yeni alanlar / ses yok / zaten hedefteyse değiştirilmez.

## 2026-12-09 — Sürüm 0.12.3: Revizyon 64 — YBT Client kurulumunda Windows güvenlik uyumluluğu ve kod imzalama altyapısı

Sorun: YBT-Client-Setup.exe başka bir saha bilgisayarında Windows Güvenliği tarafından engellendi. Ayrıntı: `docs/GUVENLIK_UYUMLULUGU.md`.

- **İnceleme (bu geliştirme bilgisayarı):** Smart App Control kapalı; Defender / CodeIntegrity / AppLocker kayıtlarında YBT olayı yok — engel burada yeniden üretilemedi. Dört dosya Defender ile tarandı: tehdit yok. Dosyaların hiçbiri dijital imzalı değil (sertifika yok): Smart App Control ve SmartScreen'in imzasız, itibarı olmayan dosyaları engellemesinin temel nedeni. Kesin neden saha bilgisayarının kayıtlarıyla belirlenecek.
- **Saha tanılaması:** `tools\saha-guvenlik-tanilama.ps1` (dist'e de kopyalanır) — SALT OKUNUR: Smart App Control durumu, Defender tespitleri (tespit adı, dosya), CodeIntegrity (SAC / WDAC), AppLocker, SmartScreen, WDAC politikaları, dosya imzası / SHA-256 / .sha256 karşılaştırması / "internetten indirildi" işareti → Masaüstüne rapor. Hiçbir ayar değiştirilmez.
- **Kurulum paketi düzeltmesi:** imzasız EXE'ler artık `%TEMP%` klasörüne açılmaz ve oradan çalıştırılmaz (güvenlik yazılımlarının "zararlı yükleyici" sezgisine uyan kalıp). Yük gömülü SHA-256 listesiyle (`payload.sha256`) bellekte doğrulanır, dosyalar korumalı program klasörüne `.yeni` adıyla açılıp yeniden denetlenir, Agent sürümü dosya çalıştırılmadan sürüm bilgisinden okunur. PowerShell kurulumda kullanılmaz; servis Windows SCM API'siyle kurulur; yönetici yetkisi yalnızca kurulum paketinde.
- **Dosya bilgileri:** YBT.exe ürün adı "YBT" (önceki: Timing Control Center), açıklamalar "YBT yarış zamanlama" / "YBT Client" / "YBT Agent servisi" / "YBT Client Kurulum", sürüm, orijinal YBT simgesi. Şirket alanı mevcut "YBT" marka adı; tüzel şirket adı ve telif metni uydurulmadı.
- **Kod imzalama altyapısı:** `tools\imza.ps1` — gerçek sertifika tanımlanınca (`YBT_SIGN_THUMBPRINT`, `YBT_SIGN_TIMESTAMP_URL`, signtool) YBT.exe, YBT.Client.exe / YBT.Agent.exe (yüke girmeden) ve YBT-Client-Setup.exe SHA-256 + RFC 3161 zaman damgasıyla imzalanır ve doğrulanır. Kendinden imzalı / süresi geçmiş / Code Signing olmayan / güvenilmeyen köke bağlı sertifika reddedilir. `YBT_SIGN_REQUIRED=1` imzasız paketi kapıda durdurur. **Geçerli sertifikamız yok: paket İMZASIZ teslim edilir ve öyle raporlanır.**
- **Kalite kapısı 8. aşama:** `tools\guvenlik-denetimi.ps1` — dosya bilgisi, simge, imza durumu, Microsoft Defender taraması (dışlanmamış klasördeki kopya üzerinde; tespit = kapı başarısız). `SURUM.txt` ve kurulum günlüğü imza durumunu Windows doğrulamasıyla (WinVerifyTrust, `Ybt.Agent.Core.Security.Authenticode`) yazar.
- Kalite kapısı: `dist\YBT-<sürüm>.exe` açık programca kilitliyse `-yeni` adıyla yazılır (0.12.2'de kapı bu adımda duruyordu).
- Korunan: masaüstü / Başlat menüsü kısayolu, Agent otomatik servis, kalıcı Agent ID, yapılandırma ve yerel veri, Client kapanınca Agent'ın çalışması.

## 2026-12-09 — Sürüm 0.12.2: Revizyon 63 — IPICO reader saatini doğrudan okuma ve gerçek Zamanı Eşitle

Ana YBT.exe'de doğrudan Ethernet ile bağlı IPICO Elite reader için. YBT Client / Agent / Docker / merkezi sunucudan bağımsız.

- **Kaynak:** IPICO Elite Reader User Manual 2.4 (bölüm 6.3.2.(B), s. 42–44) ve Developers Guide 2.3.2: "9999" (Control) portu, `getdate` → `date.Www Mmm d HH:MM:SS [saat dilimi] yyyy`, `setdate.yymmddHH:MM:SS`. IP-X Get-Date / Set-Date'in bayt biçimi kılavuzlarda YOK ("programatik kullanıma ayrılmış", ayrıntılı belge istek üzerine) → KULLANILMADI. `clear_history`, `insert_marker`, `replay` gönderilmez (`IpicoControlProtocol.IsAllowed` yalnızca help / getdate / setdate).
- **Ayrı kontrol bağlantısı:** `Timing.Reader.IpicoControlClient` 9999 portuna kısa ömürlü TCP açar; ham chip veri bağlantısı kesilmez. Bağlantı reader ile AYNI ALT AĞDAKİ yerel adresten açılır (`LocalRoute.SameSubnet`, kablolu öncelikli) — Ethernet'teki reader'a Wi-Fi üzerinden gidilmez; veri bağlantısı (`TcpLineTransport`) da aynı kuralla. Windows ağ ayarları DEĞİŞTİRİLMEZ. Ulaşılamazsa açık hata: adres:port, seçilen yerel arayüz.
- **Doğrudan saat okuma:** Zamanı Eşitle penceresi açılınca chip beklenmeden `getdate` sorgulanır. Yanıt saniye çözünürlüğünde olduğundan art arda sorgularla reader saniyesinin değiştiği an yakalanır: her yanıt "gönderim ile alım arasında reader saati [R, R+1 sn) idi" kanıtıdır, aralıkların kesişimi kesin sınırdır (`ReaderClockInterval`; tutarsızsa ölçüm reddedilir). Belirsizlik gidiş-dönüş süresi düzeyine iner; milisaniye uydurulmaz. Ekranda: reader tarihi / saati (ve saat dilimi metni, son ham yanıt), bilgisayar saati, NTP referansı, fark, belirsizlik (getdate + NTP), bağlantı gecikmesi, son ölçüm, kontrol bağlantısı / yerel arayüz, help doğrulaması. Taze doğrudan ölçüm (15 dk) durum ışığında canlı okuma tahminine tercih edilir.
- **Eşitle:** sıra — aktif yarış denetimi (resmi start verilmiş ve sonuçları kesinleşmemiş yarışta REDDEDİLİR; ölçüm serbest), referans (NTP; yoksa yalnızca "bilgisayar saatini referans al" onayıyla, "NTP doğrulanmadı" yazılır, ışık yeşil olmaz), `help` çıktısında getdate / setdate listesi (yoksa setdate gönderilmez), önce ölçüm, saat dilimi KORUNUR (reader'ın saat dilimi varsayılmaz: ölçülen 15 dk katı fark aynen bırakılır, yalnızca sapma düzeltilir), kullanıcı onayı, saniye sınırına zamanlanmış `setdate`, yanıt denetimi, yeniden ölçüm (gerekirse ölçülen artıkla bir düzeltme daha). Başarı yalnızca yeniden ölçümde fark + belirsizlik ±500 ms içindeyse gösterilir. Belirsizlik toleransı aşarsa açıkça yazılır.
- **Kayıt:** önce / sonra farklar, gönderilen komutlar, ham yanıtlar, onaylayan günlüğe ve YBT.db meta `reader_clock_operations_r63` (son 200) yazılır. Ham chip kayıtları, sporcu süreleri, reader hafızası DEĞİŞMEZ; reader yeniden başlatılmaz, firmware'e dokunulmaz.
- **Sesli bildirim (ek talimat):** IPICO Elite kılavuzu 2.4 ve Developers Guide 2.3.2 dahili buzzer'ı yalnızca okuma / pil / ayar uyarısı olarak anlatır; **uzaktan buzzer komutu belgelenmemiş** → reader'a hiçbir ses komutu gönderilmez (sahte chip kaydı, yeniden başlatma, okuma davranışı değişikliği yok). Eşitleme setdate sonrası yeniden ölçümle tolerans içinde doğrulanınca **bilgisayardan iki kısa bip** çalınır (her reader kendi bildirimi; başarısız / reddedilen eşitlemede ses yok). Ayarlar → Reader Ayarları → "Zaman eşitlemesinde sesli bildirim" (varsayılan açık, `AppSettings.ClockSyncSound`). Başarı metni: "Reader saati başarıyla eşitlendi — eşitleme sonrası fark …". Reader kartı yeşili mevcut kuraldır: veri bağlantısı açık + NTP doğrulanmış + fark tolerans içinde.
- **Gerçek cihaz denemesi (salt okunur):** `YBT.exe --ipico-saat <reader IP> <çıktı klasörü>` — ağ arayüzleri, karşılama metni, help çıktısı, getdate ham yanıtları ve ölçüm `ipico-saat.txt`'ye yazılır; setdate GÖNDERİLMEZ.
- Testler: `Revizyon63ReaderSaatTests` (14; sahte IPICO kontrol sunucusu 127.0.0.1 — gerçek cihaz değil), arayüz tanılaması `--r63` (Zamanı Eşitle penceresi, Eşitle tıklaması, aktif yarışta red, sesli bildirim: tek reader / iki reader / ayar kapalı / başarısız eşitleme).

## 2026-12-09 — Sürüm 0.12.1: Revizyon 62 — ek talimat: masaüstü kısayolu ve kurulum sonrası açılış

- **Kısayollar (bütün kullanıcılar):** masaüstünde ve Başlat menüsünde (artık doğrudan Programlar altında, "YBT" alt klasörü yok) **YBT Client**; hedef doğrudan `YBT.Client.exe`, simge EXE'nin içindeki özgün YBT logosu (`Assets\YBT.ico`). Oturum açılışı kısayolu (bildirim alanı) sürdü.
- **Güncelleme / tekrar kurulum:** doğru kısayol zaten varsa yeniden yazılmaz (korunur); hedefi / bağımsız değişkeni farklıysa düzeltilir. Ortak masaüstü / Başlat menüsü / oturum açılışında aynı Client'a giden başka adlı kopyalar (mükerrer) ve 0.12.0'ın "YBT" alt klasöründeki kısayol kaldırılır. Başka programların kısayollarına ve kullanıcıların kendi masaüstlerine dokunulmaz.
- **Kurulum sonunda Client açılır:** `--quiet` ile de (yalnızca `--no-launch` engeller). Client artık YÖNETİCİ olarak değil, Windows Gezgini üzerinden oturumdaki kullanıcı olarak başlar (bildirim alanında kalıcı çalıştığı için yükseltilmiş bırakılmaz); ilk kurulumda sihirbazı Client kendisi açar. Client günlüğü "yönetici yetkisi: evet / hayır" yazar.
- **Kök neden düzeltmesi:** güncellemede Client açık (bildirim alanında) iken `YBT.Client.exe` az önce kapatılan sürecin tutamacı yüzünden kilitli kalabiliyordu → kurulum "dosya kullanımda" hatasıyla geri dönüyordu. Kopyalama artık paylaşım ihlalinde açık Client'ları yeniden kapatıp en çok ~20 sn bekler.
- **Kaldırma:** bu Client'a giden bütün kısayollar (masaüstü, Başlat, oturum açılışı, eski YBT klasörü) silinir.
- Gerçek kurulum testi (`tools\client-kurulum-testi.ps1`, yalıtılmış `YBTAgentTest`): 61 / 61 — kısayol hedefi / simgesi / bütün kullanıcılar, Başlat menüsü, tam 3 kısayol, tekrar kurulumda korunma ve mükerrer temizliği, kurulum sonunda yönetici olmadan açılan Client, Client kapatılınca Agent'ın sürmesi, Client açıkken güncelleme, kaldırmada temizlik.

## 2026-12-09 — Sürüm 0.12.0: Revizyon 62 — YBT Client, YBT Agent ve Windows kurulum paketi

Saha bilgisayarları için üç yeni program: **YBT.Client.exe** (WPF durum ekranı), **YBT.Agent.exe** (Windows servisi) ve **YBT-Client-Setup.exe** (kurulum / yükseltme / kaldırma). Ana YBT.exe'nin zamanlama işlevleri, Docker sunucusu, merkezi envanter ve yarış dosyaları DEĞİŞMEDİ (YBT.exe'de yalnızca bir etiket düzeltildi). Reader TCP bağlantısı, chip toplama, veri aktarımı, güvenli eşleştirme, merkezi kayıt / heartbeat, uzaktan yönetim ve otomatik güncelleme bu revizyonda YOK — ekranlarda "Henüz geliştirilmedi".

- **YBT Agent** (`src/YBT.Agent`, `src/YBT.Agent.Core`): gerçek Windows servisi `YBTAgent` ("YBT Agent - Yarış Veri Aktarım Servisi"); otomatik başlangıç, oturum gerektirmez, Client kapanınca çalışmayı sürdürür; `NT AUTHORITY\LocalService` + sınırsız servis SID'i (klasör izinleri yalnızca bu servise), ayrıcalıklar SeChangeNotify / SeImpersonate ile sınırlı; çökme sonrası 5 sn / 30 sn / 60 sn yeniden başlatma (1 gün). Ek NuGet servis paketi yok (advapi32 / crypt32 P/Invoke). Bilgisayar başına tek örnek (`agent.lock` + `FirstPipeInstance`; ikinci örnek çıkış kodu 3).
- **Agent ID:** ilk çalışmada rastgele GUID (`Config\agent-id.json`), IP / bilgisayar adı / MAC'ten bağımsız; yeniden başlatma, yükseltme, kaldırıp kurma sonrası aynı; kurulum paketi kimlik taşımaz. MachineGuid'in yalnızca SHA-256 özeti saklanır → klon şüphesi (`CloneSuspected`) bildirilir, kimlik değiştirilmez; bozuk kimlik / yapılandırma dosyasının üzerine yazılmaz.
- **Veri:** `C:\ProgramData\YBT\Agent` (Config, Data, Logs, Backups), kalıtımı kesik ACL (SYSTEM / Yöneticiler tam, servis değiştir, kullanıcılar erişemez); SQLite `Data\agent.db` temeli (tablolar boş; chip toplanmaz); cihaz anahtarı altyapısı makineye özel DPAPI (R63 için, kullanılmıyor).
- **IPC:** yerel named pipe `YBT.Agent.v1` (ACL: oturum açmış kullanıcı okur / yazar, ağ reddedilir, 64 KB, 5 sn). Yönetim işlemleri (sunucu adresi, sihirbazı tamamla) yalnızca yükseltilmiş yöneticiden — kimlik Windows belirtecinden (tanımlama düzeyi; `WindowsIdentity` 0x542 verdiği için Win32 ile okunur). Client önce doğrudan dener; yetki reddinde Windows izni (UAC) ister; parola sorulmaz / saklanmaz.
- **Merkezi sunucu:** adres sabit kodlanmaz; HTTPS her zaman; HTTP yalnızca "Yerel geliştirme ortamı" işaretliyse ve yerel ağ adresinde. Sağlık denetimi `GET /health/ready` (+ sürüm `/health/live`), yönlendirme izlenmez, kimlik bilgisi gönderilmez. Sunucu kapalıyken Agent çalışmayı sürdürür.
- **YBT Client** (`src/YBT.Client`): koyu antrasit / turuncu tema, YBT logosu, özel başlık, bildirim alanı simgesi; üst menü Ana Ekran, Reader'lar, Geçişler, Log Kayıtları, Ayarlar. Ana ekran BİLGİSAYAR DURUMU (Windows adı, merkezi ad "Eşleştirilmedi", Agent ID, yerel IP'ler, sunucu adresi ve erişimi, eşleştirme, servis durumu, sürümler, çalışma süresi, saat, Windows Saat servisi), READER'LAR ve SON CHIP OKUMALARI (Excel tarzı boş tablo + "Henüz geliştirilmedi"), VERİ AKTARIMI (sayılar "Henüz geliştirilmedi", yerel depolama gerçek). Bağlantıyı Sına / Durumu Yenile Agent'tan gerçek durum; Agent'a ulaşılamazsa son durum "güncel değil" işaretlenir. Kullanıcı başına tek örnek.
- **İlk kurulum sihirbazı (4 adım):** bilgisayar bilgileri (ad değiştirilmez, sabit IP istenmez), merkezi sunucu (gerçek sağlık denetimi), cihaz eşleştirme (yalnızca hazırlık; eşleştirilmiş gösterilmez, ad / IP ile yetkilendirme yok), özet (Agent'tan doğrulanmış durumlar).
- **YBT-Client-Setup.exe** (`src/YBT.Client.Setup`, `tools\client-paketle.ps1`): lisans sorunu olmayan kendi .NET kurucumuz (üçüncü taraf araç indirilmez), self-contained tek dosya, USB'den çalışır, yönetici ister; Client + Agent gömülü yük; servis, klasör / ACL (program klasörü de kullanıcıya salt okunur), kısayollar (masaüstü, Başlat, oturum açılışı), Program Ekle / Kaldır kaydı, IPC ile sürüm doğrulaması, ardından sihirbaz. Yükseltme dosyaları `.eski` ile yedekler / geri koyar, veri ve kimliği korur; kaldırma yalnızca bilinen program dosyalarını siler, veriyi korur. **Dijital olarak imzalanmamıştır** (pakette ve SURUM.txt'de yazılı; SHA-256 `.sha256` dosyasında). C:\YBT altına kurulum reddedilir.
- **YBT.exe:** Ayarlar'daki "Agent ID (bu kurulum)" satırı "YBT.exe kurulum kimliği" oldu (cihazın Agent ID'siyle karıştırılmasın; değer ve dosya aynı). Ortak `Theme.cs` paket adresi derleme adından alınır (Client da kullanır).
- **Kalite kapısı:** `tests/Agent.Tests` birim aşamasında; YBT Client `--diag` arayüz aşamasında; paketleme ve sürüm denetimi Client / Agent / Setup'ı kapsar; `dist` klasörüne `YBT.Client.exe`, `YBT.Agent.exe`, `YBT-Client-Setup.exe` (+ sürümlü kopya, `.sha256`).
- **Testler:** `tests/Agent.Tests` (36: kimlik, adres kuralı, yapılandırma, sağlık denetimi gerçek kapalı port dahil, yerel depo, DPAPI, ACL, gerçek pipe IPC, yetkisiz yönetim reddi, tek örnek, bozuk istek, gerçek `YBT.Agent.exe` süreci: ikinci örnek, zorla sonlandırma sonrası aynı kimlik, düzgün kapanış); YBT Client WPF `--diag` (40); gerçek kurulum testi `tools\client-kurulum-testi.ps1` (yönetici, yalıtılmış `YBTAgentTest`). Kılavuz `docs/SAHA_BILGISAYARI_KURULUMU.md`.

## 2026-12-09 — Sürüm 0.11.9: Revizyon 61 — Merkezi envanter ekranı ve senkronizasyon düzeltmesi

Web Admin'de değiştirilen bilgisayar / reader adlarının YBT.exe'de görünmemesi kök nedeninden düzeltildi; üst menüye salt okunur **Envanter** ekranı eklendi. Sunucu kodu ve veritabanı şeması DEĞİŞMEDİ. YBT Agent, canlı chip aktarımı, uzaktan yönetim geliştirilmedi.

- **Kök neden:** Ayarlar'daki "Envanteri Senkronize Et" kutudaki KAYDEDİLMEMİŞ adresi kullanıyordu; kurulum sihirbazı ve yeni yarış öncesi senkronizasyon ise kayıtlı ayarı (boş) okuyordu → sihirbaz yalnızca yerel PC01… listesini gösterdi. Ayrıca açık sihirbaz senkronizasyondan sonra listesini yenilemiyordu. Sunucu tarafı (revizyon, ETag / 304) ve önbellek doğruydu (kullanıcı günlüğü ve önbellek dosyası incelendi).
- **Kalıcı düzeltme — tek veri kaynağı:** Ayarlar'da "Envanteri Senkronize Et" ve "Anahtarı Kaydet" adresi hemen ayarlara yazar (`MainViewModel.CommitCentralServerUrl`, kritik ayar günlüğü); Ayarlar, Envanter penceresi ve kurulum sihirbazı aynı `CentralInventorySync` servisini ve aynı önbelleği kullanır. Senkronizasyon durumunda revizyon ve içerik özeti var; içerik değişince `MainViewModel.CentralInventoryUpdated` olayı (arayüz iş parçacığında) bütün açık ekranları yeniler — program yeniden başlatılmaz. Açık sihirbaz Reader adımında listesini kendiliğinden yeniler (açılır liste açıksa kapanınca); yarışta atanmış cihazlar ve çalışan reader bağlantıları DEĞİŞMEZ.
- **Envanter düğmesi** (Web Servisleri ile Bilinmeyen Chip arasında, aynı turuncu çizgisel stil; yarış açık olmadan çalışır) → **Envanter penceresi** (koyu antrasit / turuncu, özel başlık, büyütülebilir): sunucu adresi, sunucu bağlantısı (ışık), bilgisayar / reader sayısı, son başarılı senkronizasyon, envanter revizyonu, otomatik senkronizasyon; **Envanteri Yenile** (gerçek API isteği, arka planda, tek istek; "değişiklik yok (HTTP 304)" bildirilir) ve **Web Admin'i Aç** (kayıtlı adres varsayılan tarayıcıda). Bilgisayarlar / Reader'lar sekmeleri Excel tarzı ince çizgili tablo, sıralanabilir, aranabilir; cihaz kimliği yalnızca sağ tık menüsünde (göster / kopyala). Salt okunur: ekleme / düzenleme / silme Web Admin'de.
- **Durum renkleri** (`CentralInventoryLight`): yeşil = envanter sunucudan doğrulandı; turuncu = sunucuya erişilemiyor, son sağlam önbellek (pencerede "GÜNCEL SUNUCU VERİSİ DEĞİL"); kırmızı = erişilemiyor ve önbellek yok; gri = yapılandırılmadı. Yenileme sırasında ışık bir önceki sonuçta kalır. Cihaz fiziksel bağlantı durumu her satırda "Bilinmiyor" (Agent yok; etkin ≠ çevrimiçi).
- **Çevrimdışı:** sunucu kapalıyken pencere son sağlam kayıtları gösterir; başarısız senkronizasyon önbelleği silmez; sunucu açılınca otomatik senkronizasyonla kendiliğinden toparlanır.
- **Testler:** `tests/App.Tests/Revizyon61EnvanterEkraniTests.cs`; WPF tanılaması `--r61` (tanılama içi HTTP sunucusu ya da `YBT_R61_*` ile gerçek Docker ybt-test); `tools\docker-testleri.ps1` 5c bölümü (gerçek WPF + gerçek API, Nginx durdur / başlat).

## 2026-12-08 — Sürüm 0.11.8: Revizyon 60 — Merkezi bilgisayar ve reader envanteri senkronizasyonu

Web Admin'deki bilgisayar / reader envanteri YBT.exe'ye çekilir ve yeni yarış kurulumunda cihaz seçiminde kullanılır. Merkezi sunucu İSTEĞE BAĞLI: sunucu, Docker, PostgreSQL ya da internet kapalıyken yerel zamanlama, reader'lar, ham okumalar, Gun / Mat Time ve sonuçlar değişmeden çalışır. YBT Agent, heartbeat, canlı chip aktarımı, uzaktan masaüstü / reader komutu, Cloudflare / VPN geliştirilmedi. Ubuntu sunucusuna dokunulmadı.

- **Ayarlar → Merkezi Sunucu** (menüdeki "yakında" etiketi kaldırıldı): sunucu adresi, Bağlantıyı Sına, **Envanter API anahtarı** (gizli giriş; Anahtarı Kaydet / Anahtarı Sil), **Envanteri Senkronize Et**, **Otomatik envanter senkronizasyonu** + aralık (varsayılan 60 sn, 15–3600), son başarılı senkronizasyon zamanı, merkezi bilgisayar / reader sayısı, envanter bağlantı durumu, yerel önbellek durumu ve çalışma şekli (yalnızca yerel / yerel + merkezi güncel / yerel + merkezi son sağlam önbellekten). Geliştirilmemiş alt özellikler ayrı bölümde "geliştirilmedi" (YBT Agent, eşleştirme, veri aktarımı). Agent ID'nin Web Admin bilgisayar kimliği olmadığı ve otomatik eşleştirilmediği yazılır.
- **API anahtarı güvenliği:** yalnızca salt okunur `inventory:read` anahtarı (yönetici parolası istenmez / saklanmaz). Windows DPAPI (geçerli kullanıcı + uygulamaya özel ek entropi) ile şifreli, sunucu adresine özel kayıt (`%LOCALAPPDATA%\YBT\merkezi-anahtar.json`). `ayarlar.json`'a, yarış klasörlerine, günlüklere, önbelleğe ve dışa aktarılan dosyalara yazılmaz.
- **Senkronizasyon** (`Timing.App.CentralInventorySync`): `GET /api/v1/inventory/snapshot` + `Authorization: Bearer`. Tetikleyiciler: program açılışı, elle, yeni yarış oluşturmadan önce (en çok ~6 sn beklenir, sonuç ne olursa olsun yarış oluşturulur) ve otomatik aralık. Arka planda (arayüz donmaz), aynı anda tek istek; ETag / `If-None-Match` ile değişiklik yoksa içerik indirilmez (HTTP 304). Yalnızca tam ve doğrulanmış (GUID kimlikler, tekil, reader'ın bilgisayarı listede, port aralığı) yanıt önbelleğe atomik yazılır. Ulaşılamayan sunucu, zaman aşımı, yarıda kopan bağlantı, geçersiz / iptal anahtar (401 / 403), 404, bozuk yanıt → son sağlam önbellek SİLİNMEZ, değişmez. Önbellek sunucu adresine göre ayrı dosya (`%LOCALAPPDATA%\YBT\merkezi-envanter\<özet>.json`; içindeki adres de denetlenir) — farklı sunucular karışmaz. Bozuk önbellek silinmez (yeni sağlam görüntüden önce `.bozuk-<zaman>` kopyası).
- **Birleşik envanter** (`DeviceInventory.WithCentral`): yerel envanter korunur; merkezi kayıtlar kendi kimlikleriyle (`merkezi:<GUID>`) ayrı ve salt okunur. Ad / IP benzerliğinden birleştirme YOK; ad yerel kayıtla çakışırsa görünen ada "(merkezi)" eklenir. Merkezi bilgisayarda yalnızca Web Admin'de ona bağlı reader'lar listelenir; bilgisayarsız doğrudan Ethernet reader'ı ana makinede; bilgisayarsız diğer reader hiçbir listede değil; SIM / VPN reader'ı "doğrudan ağ (henüz desteklenmiyor)". Birleşik görünüm yerel envanter dosyasına yazılmaz.
- **Kurulum sihirbazı:** bilgisayar listesinde kaynak yazılır ("· merkezi"); önce bilgisayar, sonra yalnızca o bilgisayarın reader'ları, bir noktaya birden çok reader. Web Admin'de devre dışı bilgisayar / reader yeni seçimde kullanılamaz (servis de reddeder); yarışta zaten seçili olan korunur. Merkezi reader yarış kaydında `DeviceId = merkezi:<GUID>`, ad / IP / port seçildiği andaki değerle; merkezi bilgisayar kimliği yarış meta'sında (`central_computer_uids`, şema değişmedi). Web Admin'de ad / IP değişse ya da cihaz devre dışı kalsa da geçmiş ve açık yarışların atamaları, reader bağlantıları değişmez. Yerel envanter, Ana Makine'ye doğrudan reader ekleme ve START / FINISH / TP / ortak Start-Finish kuralları aynen çalışır.
- **Sunucu (YBT.Server):** reader IP çakışması artık yalnızca AYNI bilgisayarda (ya da ikisi de bilgisayarsız) reddedilir — farklı bilgisayarların arkasındaki reader'lar aynı yerel IP:port'u kullanabilir (IP kimlik değildir). Web Admin Bilgisayarlar sayfasında reader sayısı, Reader'lar sayfasında bağlı bilgisayar. Docker container'da saat denetimi `timedatectl` çağırmaz (Win32Exception kök nedeni: container'da systemd yok): "Doğrulanmadı — Docker container: saat ana makineden gelir…"; NTP eşitli gösterilmez, container'a ek yetki verilmedi. Dashboard sunucunun UTC saatini gösterir. Ubuntu (systemd) davranışı değişmedi.
- **Veritabanı:** şema değişikliği YOK (sunucuda yeni migration yok; YBT.db'de yalnızca yeni meta anahtarı).
- **Testler:** `tests/App.Tests/Revizyon60MerkeziEnvanterTests.cs`, `Revizyon60DockerTests.cs` (gerçek Docker, yalnızca `tools\docker-testleri.ps1` ile), `tests/Server.Tests/Revizyon60Tests.cs`; WPF tanılaması `--r60`; `tools\docker-testleri.ps1` Revizyon 60 bölümü.

## 2026-12-08 — Sürüm 0.11.7: Revizyon 59 — Docker tabanlı YBT sunucu altyapısı

Sunucu geliştirme ve testinin standart ortamı artık Windows'taki Docker Desktop. Ubuntu sunucusuna (`<sunucu>`) dokunulmadı; üretim geçişi yalnızca plan olarak hazırlandı (`docs/DOCKER_UBUNTU_GECIS_PLANI.md`, ayrı onay ister). Yarış zamanlaması (YBT.exe, reader, ham okuma, Gun / Mat Time, çevrimdışı çalışma) Docker'dan bağımsız; Docker kapalıyken değişmeden çalışır.

- **Docker Compose (`docker/compose.yaml`):** PostgreSQL 18 (`ybt` veritabanı, uygulama için ayrı yetkisiz `ybt_app` rolü, kalıcı volume), YBT.Server (çok aşamalı Linux imajı, root olmayan kullanıcı), Nginx ters vekil. Dışarıya yalnızca Nginx yayın yapar ve yalnızca `127.0.0.1`'e (Geliştirme 8088, Test 8089; port doluysa alternatif bildirilir). PostgreSQL ve YBT.Server port yayınlamaz, iç ağ internet erişimsiz. Parolalar rastgele üretilen Docker secret dosyalarında (`%LOCALAPPDATA%\YBT\docker\<proje>\secrets`, yalnızca bu Windows kullanıcısı okur); kodda, imajda, depoda ve günlüklerde parola yok. Sağlık denetimleri: PostgreSQL `pg_isready`, YBT.Server `--saglik-denetimi` (veritabanı + şema), Nginx kendisi + YBT.Server'a ulaşım. Yeniden başlama politikası `unless-stopped`.
- **Yönetim betikleri (`docker\YBT-*.ps1`):** Baslat, Durdur, YenidenBaslat, Durum, Guncelle (önce yedek, başarısızlıkta önceki imaja otomatik geri dönüş, veritabanı korunur), Yedekle (`pg_dump` + doğrulama + SHA-256), GeriYukle (varsayılan ayrı Test ortamına; Geliştirme verisine yalnızca açık onay ve önce güvenlik yedeğiyle), AdminOlustur, WebAdmin-Ac (servisler hazır değilse açmaz). Hiçbir betik `down -v`, volume silme ya da genel Docker temizliği çalıştırmaz; yalnızca `ybt-dev` / `ybt-test` projelerine dokunur.
- **Web Admin giriş sorunu — kök neden:** PowerShell 5.1 boru hattı (`"parola" | docker exec -i …`) yerel komuta metnin başına görünmez UTF-8 BOM ekler; parola BOM ile birlikte saklanıyor, tarayıcıda yazılan parola eşleşmiyordu ("Kullanıcı adı veya parola hatalı"). Düzeltme: `--parola-stdin` baştaki BOM'u atar; parola kuralı görünmez / denetim karakteri ve baştaki / sondaki boşluğu reddeder. Güvenlik denetimleri (kilit, genel hata metni, PBKDF2) değiştirilmedi. Ubuntu'daki `ybtadmin` girişi ise SSH tüneliyle Ubuntu sunucusuna gidiyor; orada parola sıfırlama kullanıcının kendi işlemi (`yonetici-olustur.sh --parola-sifirla`).
- **Container modu (YBT.Server):** yalnızca `Ybt:Deployment:Mode=Container` VE gerçekten container içinde iken açılır; tüm arayüzde http dinleme ve Compose servis adıyla PostgreSQL'e izin verir. Windows / systemd kurulumunda güvenlik kuralları değişmedi. Nginx'in X-Forwarded başlıkları yalnızca tanımlı iç ağdan kabul edilir. Dockerfile kök nedeni: paketteki `appsettings.json` "Urls" değeri `ASPNETCORE_URLS`'i eziyordu (Nginx 502) → öneksiz `Urls`.
- **Web Admin cihaz silme:** Bilgisayarlar ve Reader'lar sayfasında "Sil" (onaylı). Yalnızca hiç bağlantı kurmamış cihaz silinir; bağlantı geçmişi olan cihaz devre dışı bırakılır; reader'ı olan bilgisayar silinmez. Silme işlem kaydına cihazın bütün bilgileriyle yazılır. Cihaz kimliği IP'den bağımsız GUID, adres değişince aynı kalır; bağlanmamış cihaz "Bilinmiyor" (çevrimiçi gösterilmez). Agent geliştirmesine başlanmadı.
- **YBT.exe merkezi sunucu adresi:** Ayarlar → Merkezi Sunucu → "Sunucu adresi" (varsayılan boş, sabit kodlanmaz) ve "Bağlantıyı Sına" (yalnızca `GET /health/ready`; kimlik bilgisi / yarış verisi gönderilmez; sonuç "çevrimiçi" sayılmaz). Veri aktarımı yok.
- **Üretim hazırlığı (uygulanmadı):** `docker/compose.uretim.yaml` ve Ubuntu geçiş / yedek / doğrulama / geri dönüş planı.
- **Testler:** `tests/Server.Tests/Revizyon59Tests.cs`, `tests/App.Tests/Revizyon59MerkeziSunucuTests.cs`; gerçek Docker entegrasyon testleri `tools\docker-testleri.ps1` (yalnızca `ybt-test`).

## 2026-12-08 — Sürüm 0.11.6: Revizyon 58 — YBT Web Admin ve merkezi cihaz envanteri

Kullanıcı Web Admin aşamasını başlattı. Web Admin mevcut `YBT.Server` içinde (ayrı uygulama değil); sunucu yine yalnızca `127.0.0.1:5080`'de dinler, Windows'tan SSH tüneliyle açılır. Windows YBT.exe'nin işlevleri DEĞİŞMEDİ (yalnızca sürüm numarası arttı); yarış klasörleri, SQLite veritabanları, yerel cihaz envanteri ve çevrimdışı çalışma sunucudan bağımsız. Canlı reader veri aktarımı ve uzaktan masaüstü yönetimine başlanmadı.

- **Web Admin arayüzü** (Türkçe; koyu antrasit / mavi / beyaz; YBT simgesi — Windows uygulamasıyla aynı dosya). Sol menü: Dashboard, Bilgisayarlar, Reader'lar, Yarışlar, Canlı Veriler, Uzaktan Yönetim, Kullanıcılar, Log Kayıtları, Ayarlar. Yarışlar, Canlı Veriler ve Uzaktan Yönetim **pasif** ("Henüz yok"); tıklanınca neden geliştirilmediği yazar. Sayfa dosyaları sunucu DLL'ine gömülü; satır içi betik yok (CSP `default-src 'self'`), çerçeveye alınamaz.
- **Dashboard (gerçek değerler):** sunucu durumu, sürüm, çalışma süresi, CPU, RAM, disk, PostgreSQL bağlantısı ve şema sürümü, sistem saati eşitlemesi (`timedatectl`), kayıtlı / pasif bilgisayar ve reader sayıları. Ölçülemeyen değer "Ölçülemedi" yazar. Bağlı bilgisayar / reader sayısı "—": cihazlar henüz sunucuya bağlanmıyor, sahte durum üretilmez. 15 sn'de bir yenilenir.
- **Bilgisayarlar:** PC01–PC20 hazır kayıt (adres boş). Alanlar: ad, benzersiz cihaz kimliği, IP / adres, bağlantı durumu, son bağlantı, bağlı reader'lar, açıklama. Ekle / düzenle / pasifleştir; 20 ile sınırlı değil.
- **Reader'lar:** Reader01–Reader20 hazır kayıt (IP ve port boş — gerçek adres girilene kadar). Alanlar: ad, benzersiz kimlik, IP, TCP port, bilgisayar, bağlantı yöntemi (ana makineye doğrudan Ethernet / saha bilgisayarı üzerinden / SIM router + VPN), bağlantı durumu, saat eşitlemesi, son bağlantı, açıklama. Bir bilgisayara birden çok reader bağlanabilir. Doğrulama: geçerli IPv4 / IPv6 (0.0.0.0, yayın, çoklu yayın reddedilir), port 1–65535, "saha bilgisayarı üzerinden" yöntemi bilgisayar ister, pasif bilgisayara yeni atama yok, etkin reader'larda aynı IP:port reddedilir. Eşzamanlı düzenleme çakışması (satır sürümü) bildirilir.
- **Kullanıcı girişi ve güvenlik:**
  - Varsayılan / sabit yönetici parolası YOK. İlk yönetici sunucu terminalinde `deploy/yonetici-olustur.sh <ad>` ile (parola gizli, iki kez); erişim kaybında `--parola-sifirla`.
  - Parola PBKDF2-SHA256 (600.000 tekrar, rastgele tuz); kural en az 12 karakter, kullanıcı adını içermez.
  - Oturum: rastgele belirteç, HttpOnly + SameSite=Strict çerez, veritabanında yalnızca SHA-256 özeti; 60 dk işlemsizlik / 12 saat mutlak süre; 5 hatalı girişte 15 dk kilit; genel hata metni (kullanıcı adı var mı belli olmaz).
  - Roller Yönetici / İzleyici; yeni kullanıcı ilk girişte parolasını değiştirir; son etkin yönetici kaldırılamaz; kullanıcı pasifleştirilince oturumları kapanır.
  - İstek sahteciliğine karşı başlık + Origin denetimi. Bütün girişler, çıkışlar, başarısız denemeler, kullanıcı ve envanter değişiklikleri işlem kaydında (Log Kayıtları sayfası, arama).
- **Merkezi envanter API'si (Windows kurulum sihirbazı için hazırlık):** `GET /api/v1/inventory/snapshot` (revizyon, SHA-256 içerik özeti, ETag / 304). Erişim oturum ya da `inventory:read` API anahtarı (Ayarlar → API Anahtarları; anahtar bir kez gösterilir, yalnızca özeti saklanır, iptal edilebilir). Windows YBT bu sürümde sunucuya bağlanmaz.
- **Veritabanı:** mevcut `ybt` PostgreSQL veritabanında sürüm numaralı geçişler (`ybt_schema_migrations`, sağlama özeti, danışma kilidi, tek işlem). Yalnızca ekleme: veritabanı silinmez / yeniden oluşturulmaz. Tablo oluşturma yetkisi yoksa (SQLSTATE 42501) hata KURULUM.md "Veritabanı yetkisi" bölümünü gösterir. `/health/ready` artık şemayı da denetler.
- **Kurulum / güncelleme:** `deploy/guncelle.sh` (paket ve yapılandırma denetimi, `pg_dump` yedeği — alınamazsa güncelleme yapılmaz, önceki program `/opt/ybt-server.onceki`, sağlık denetimi, başarısızlıkta otomatik geri dönüş; ortam dosyası ve veritabanı parolası okunmaz / değiştirilmez), `deploy/geri-al.sh` (elle geri dönüş), `deploy/yonetici-olustur.sh`. Mevcut kurulumda `kur.sh` güncelleme betiğine devreder. Nginx, VPN, güvenlik duvarı ayarlarına dokunulmaz. `YBT.Server.dll --surum` sürümü yazar.
- **Teslim:** `C:\YBT-Server-Deploy` (YBT.Server-linux-x64.tar.gz, .sha256, KURULUM.md); paket denetimleri yeni betikleri de kapsar (varlık, LF satır sonu).
- **Testler:** `tests/Server.Tests/WebAdminTests.cs` (32 yeni test; bellek içi depo `MemoryAdminStore` — gerçek PostgreSQL testi yalnızca `YBT_SERVER_TEST_DB` tanımlıysa).

## 2026-12-07 — Sürüm 0.11.5: Revizyon 57 — Noktalar ve geçiş süreleri tablo düzeni

Sonuç tablosundaki "Geçiş Süreleri" sütunu yeniden düzenlendi. Yalnızca görünüm değişti: Gun Time, Mat Time, F.Lap, Cumulative / Lap Time hesapları, resmi süreler, ham okumalar ve dışa aktarma (Excel / PDF / CSV / QuickExport) DEĞİŞMEDİ.

- **Başlık:** ana sütun başlığı "NOKTALAR VE GEÇİŞ SÜRELERİ". Altında mesafenin parkur noktaları (Start, kontrol noktaları, Finish) açık mavi kutucuklar halinde, yalnızca bir kez. Nokta adları artık satırlarda tekrar edilmiyor.
- **Kutucuklar:** her derece aynı genişlikte, köşeli, ince çerçeveli kutucukta; Excel hücreleri gibi başlıkla aynı hizada. Satır yüksekliği değişmedi (ölçüldü: 24 px, sütun gizliyken de 24 px). Gerçek dereceler beyaz; manuel / yetkili düzeltme mavi, tahmini turuncu "~", geçilmemiş nokta soluk `--:--:--`. Tablo çizgileri ve tema korundu. Her kutucuğun ipucu eskisi gibi (nokta, tür, metre, kaynak).
- **Mesafeye göre:** sol panelde seçilen mesafenin GERÇEK parkurundaki noktalar başlığa gelir (sabit nokta / mesafe yok). Tanımsız nokta için boş sütun açılmaz; sütun genişliği nokta sayısına göre kendiliğinden ayarlanır.
- **Tüm Sporcular:** görünen mesafelerin nokta dizileri farklıysa satırlar mesafeye göre gruplanır. Her grubun başlığında mesafe adı, sporcu sayısı ve kendi nokta kutucukları satırlarla aynı hizada bulunur. Dizileri aynı olan mesafeler gruplanmaz. Bir mesafenin derecesi başka mesafenin nokta başlığı altında gösterilmez. Gruplu görünümde sıralama (Sırala kutusu ya da sütun başlığı) her mesafe grubunun içinde yapılır; Sıra numarası görünüm boyunca kesintisiz sürer. Tanılamalar `--r24` / `--r27` buna göre güncellendi.
- **Ortak Start / Finish:** aynı reader / nokta olsa da Start ve Finish iki ayrı kutucuk (motorun parkur yuvaları).
- **Kaydırma:** nokta başlıkları dikey kaydırmada sabit kalır. Gruplu görünümde sütun başlığı ekranın en üstündeki grubun (mesafenin) noktalarına geçer ve yanında mesafe adı yazar. Çok noktalı mesafelerde tablo yatay kaydırılır. Gruplamada da satır sanallaştırması sürer (300 satırda yalnızca görünür 44 satır nesnesi).
- **Canlı:** reader'dan gelen geçiş, manuel derece ve yetkili düzeltme ilgili kutucuğa kendiliğinden yansır (tanılamada ölçüldü).
- **Kod:**
  - Düzen kararı arayüzden bağımsız `Timing.App.PassColumnLayout` (`Decide`, `PointNames`, `SlotName`).
  - Arayüz `MainWindow.Revision57.cs`: `PassesHeader`, `PassGroupDescription`, girintisiz grup kabı. WPF'in varsayılan grup kabı satırları 5 px içeri alıp hizayı bozuyordu; bu nedenle girintisiz kap kullanılıyor.
  - Tema renkleri `PassHeadBrush`, `PassHeadTextBrush`, `PassBoxBrush`.
  - `PassesText` (arama / tanılama) virgülle ayrılır.
- **Testler:**
  - `Revizyon57NoktaSutunTests` (6): düzen kararı, gerçek parkurdan başlıklar, boş sütun yokluğu, ortak Start / Finish, kaynak denetimi.
  - Yeni arayüz tanılaması `--r57` (kalite kapısı 6. aşamada): başlık / satır hizası, satır yüksekliği, gruplar, sabit başlık, sanallaştırma, canlı ve manuel güncelleme.
  - `--r50`'ye ortak Start / Finish başlık denetimi eklendi. `--r17` sütun denetimi yeni otomatik genişliğe göre güncellendi.

## 2026-12-07 — Sürüm 0.11.4: Revizyon 56 — YBT merkezi sunucu altyapısı (YBT.Server)

Kullanıcı merkezi sunucu aşamasını başlattı (Ubuntu, ASP.NET Core 10, PostgreSQL). Bu revizyonda yalnızca temel sunucu altyapısı var. Windows YBT.exe'nin işlevleri DEĞİŞMEDİ: yalnızca sürüm numarası arttı. Yerel SQLite yarış dosyaları ve ana makinedeki reader'lar sunucudan bağımsız; sunucu ya da internet kesilse de zamanlama durmaz.

- **Yeni proje `src/YBT.Server`** (ASP.NET Core 10, Linux x64, framework-dependent). Hiçbir `Timing.*` projesine başvurmaz.
  - `GET /health/live`: süreç çalışıyor.
  - `GET /health/ready`: PostgreSQL bağlantısı (200 / 503).
  - `GET /health`: özet.
  - `GET /api/v1/server/info`: sürüm, revizyon, başlama zamanı, çalışma süresi.
  - `GET /api/v1/time`: UTC zaman ve sistem saatinin NTP eşitleme durumu (`timedatectl`; okunamazsa "doğrulanmadı", eşitli varsayılmaz).
- **Veritabanı denetimi:** yalnızca okuma sorgusu (sürüm, veritabanı, kullanıcı, gecikme). Tablo oluşturulmaz, veri yazılmaz. Hata yanıtında yalnızca genel neden ve SQLSTATE bulunur; ayrıntı günlüğe yazılır, aynı hata tekrar tekrar yazılmaz.
- **Güvenli yapılandırma:**
  - Parola kaynak kodda ve pakette yok. Kaynak sırası: systemd `LoadCredential` (`/etc/ybt-server/db-password`, yalnızca root okur), ya da `Ybt__Database__PasswordFile`.
  - Bağlantı metni ortam dosyasında, parolasız. JSON ayar dosyasında parola bulunursa kullanılmaz.
  - Dinleme adresi yalnızca 127.0.0.1 / ::1 / localhost olabilir. `0.0.0.0`, `*`, `HTTP_PORTS` ya da dış IP verilirse sunucu BAŞLAMAZ; başladıktan sonra adresler bir kez daha denetlenir.
  - PostgreSQL ana makinesi yalnızca localhost ya da Unix soketi olabilir.
  - Yanıtlarda `Server` üst bilgisi yok, `nosniff` ve `no-store` var; istek boyutu en çok 1 MB.
- **Kayıtlar:** konsol (systemd journal) ve günlük dosyası (`/var/log/ybt-server/ybt-server-YYYYMMDD.log`, UTC, 30 gün saklanır). Her istek süresi ve iz numarasıyla kaydedilir. İşlenmeyen hata yanıtta ayrıntısız, günlükte iz numarasıyla tam. Başlangıç ve durma da kaydedilir.
- **Kurulum paketi `dist\YBT.Server-linux-x64.tar.gz`** (`tools\sunucu-paketle.ps1`; kalite kapısının 8. aşaması): uygulama + `deploy\kur.sh`, `ybt-server.service` (sertleştirilmiş systemd), `ybt-server.env.example`, `KURULUM.md`.
  - `kur.sh` parolayı yalnızca sunucu terminalinde gizli olarak sorar.
  - Nginx, güvenlik duvarı ve PostgreSQL ayarlarına dokunmaz.
- **Teslim klasörü (kullanıcı isteği):** paket ayrıca `C:\YBT-Server-Deploy\YBT.Server-linux-x64.tar.gz` olarak yazılır, yanında `.sha256` (sunucuda `sha256sum -c`) ve `KURULUM.md` bulunur. `tools\sunucu-teslim.ps1` kopyayı açıp doğrular; kalite kapısı her başarılı derlemede bunu çağırır.
- **Mimari:** API `/api/v1` altında. Web Admin, cihaz yönetimi, Agent, chip aktarımı, senkronizasyon ve uzaktan yönetim ileride ayrı modüller olarak eklenecek — HİÇBİRİ geliştirilmedi.
- **Kalite kapısı:** birim aşamasına `Server.Tests`; sürüm denetimi YBT.Server sürümünü de karşılaştırıyor (tek kaynak `Timing.Desktop.csproj`). Linux satır sonları `.gitattributes` ile sabit.
- **Testler:** `Server.Tests/SunucuTests` (20):
  - sağlık, sürüm, UTC;
  - veritabanı yapılandırılmamış / ulaşılamaz;
  - parola yanıtta ve günlükte yok;
  - parola dosyası / LoadCredential / JSON reddi / uzak PostgreSQL reddi;
  - yerel olmayan dinleme adresleri;
  - hata yanıtı ve iz numarası;
  - günlük temizliği ve yazılamayan günlük;
  - bağımsızlık ve kaynakta parola taraması.

  Gerçek PostgreSQL testi yalnızca `YBT_SERVER_TEST_DB` tanımlıysa çalışır.
- **Doğrulanmadı:** Ubuntu sunucusunda kurulum ve gerçek PostgreSQL bağlantısı. Bu bilgisayarda PostgreSQL yok; sunucuya erişim yok.

## 2026-12-07 — Sürüm 0.11.3: Revizyon 55 — Ortak Start / Finish ve reader gösterim düzeni

Yalnızca cihazların hangi ekranda nasıl gösterildiği düzenlendi. Reader bağlantıları, canlı veri akışı, parkur tanımları ve sonuç hesabı değişmedi.

- **Reader Yönetimi'nde ortak nokta:** "Start / Finish Aynı Yer" işaretli mesafelerin ortak noktası artık şöyle görünür:
  - Reader adı: "Start / Finish";
  - KM / Kontrol: "Start / Finish";
  - Atanan yarış: noktayı kullanan bütün mesafeler;
  - Bilgisayar: Ana Makine ya da gerçekten atanmış saha bilgisayarı.
- **Ad yalnızca doğrulanınca değişir:** sonuç motorunun parkurunda nokta en az bir mesafede hem Start hem Finish görevindeyse (`EventRuntime.StartFinishRacesAt`) "Start / Finish" yazar. Ayrı Start'lı yarışlarda Finish adı aynen kalır. Start ve Finish için ikinci reader kaydı oluşturulmaz; noktanın kayıtlı adı değişmez.
- **Bilgisayar sütunu:** önceden ana Finish noktasındaki her reader "Ana Makine" görünüyordu. Artık reader'ın gerçek bilgisayarı yazıyor (`IsMainMachineDevice`): uzak Finish'te saha bilgisayarının adı.
- **Sonuçların üstündeki kartlar:** yalnızca ana makineye doğrudan bağlı reader'lar gösterilir (Start / Finish, Start, Finish ve ana makineye kablolu diğer reader'lar, her fiziksel cihaz ayrı kart). Saha bilgisayarlarına ve uzak noktalara bağlı reader'lar burada görünmez ama silinmez, pasif yapılmaz; hepsi Reader Yönetimi'nde izlenir. "+ Reader Ekle", IP ile bağlantı ve sağ tık menüsü aynen duruyor.
- **Sol panel:** tasarım ve sayaçlar aynı; ortak Start / Finish'te Start ve Finish ayrı satır. Nokta simgesinin rengi artık noktanın cihaz ışığı (yeşil / turuncu / kırmızı; cihaz yoksa kırmızı). Mesafe bağlantı göstergesi: hepsi bağlı ama bir reader'ın saati doğrulanmamışsa turuncu (`RaceLinkState.ClockUnverified`; önceden yeşildi).
- **Testler:** `Revizyon55GosterimTests` (5): ortak Start / Finish tek satır + motor doğrulaması, ayrı Start / karışık kullanım, kartlarda yalnızca ana makine, uzak Finish, ortak ışık kuralı. `--r50` tanılamasına kart ve Reader Yönetimi denetimleri eklendi.
- **Doğrulanmadı:** gerçek IPICO reader ile ekranlar.

## 2026-12-07 — Sürüm 0.11.2: Revizyon 54 — Doğrudan reader bağlantısı, reader kartları ve zaman senkronizasyonu

- **Ortak Start / Finish ana makinede:** "Start / Finish Aynı Yer" işaretli mesafelerin ortak noktası ana makineye bağlıdır (IPICO reader Ethernet ile ana makinede). Kurulum sihirbazı bu nokta için bilgisayar / reader SORMAZ; kartta "Bilgisayar: Ana Makine / Reader: ana ekrandan bağlanır" yazar. Reader bağlı değilse kurulum engellenmez, hazırlık kontrolünde kırmızı satır ve Reader adımında uyarı görünür. Ayrı Start / TP / uzak Finish için bağımsız atama aynen sürer.
- **Reader Ekle:** sonuç tablosunun üstünde "+ Reader Ekle" düğmesi → küçük pencere: IP, port (Gelişmiş), ölçüm noktası (varsayılan Ortak Start / Finish), Bağlan / Vazgeç. Mevcut TCP altyapısı kullanılır; aynı IP:port ikinci kayıt oluşturmaz; birden çok reader eklenebilir; reader ortak noktayı kullanan bütün mesafelere uygulanır.
- **Reader kartları:** tablonun üstünde yatay kaydırılabilir kartlar (fiziksel reader başına bir kart): ad, nokta, renkli ışık, toplam ham okuma, IP. Sol tık Dashboard'u açar.
- **Sağ tık menüsü (her reader için ortak):** Bağlan / Bağlantıyı Kes, Ayarlar, Reader'ı Temizle, Zamanı Eşitle, Sil. Bağlantı kesme / yeniden bağlanma veriyi korur, mevcut yeniden okuma / kurtarma yolu kullanılır.
- **Ayarlar görünümü:** ad, IP, port, bilgisayar, nokta, kullanan mesafeler, reader saati (tahmini), referans saat (Türkiye), fark (ms), tolerans, bağlantı durumu, cihaz / firmware (doğrulanmadıysa "doğrulanmadı").
- **Referans saat:** Türk NTP kaynağı (varsayılan `time.ume.tubitak.gov.tr`, yedek `tr.pool.ntp.org`; Ayarlar → Reader saat doğrulaması). Ölçüm yalnızca gerçek yarışta arka planda (başarılı 10 dk, başarısız 1 dk). Fark = reader − bilgisayar (canlı okumalardan, en küçük gecikme) + bilgisayar − referans (NTP); saat dilimi farkı gerçek kaymadan ayrılır; ağ gecikmesi belirsizlik olarak eklenir; tolerans ayarlanabilir (varsayılan 500 ms). İnternet yoksa referans "doğrulanamadı" yazar, reader yeşil GÖSTERİLMEZ; okuma ve hesaplar etkilenmez.
- **Renkler:** YEŞİL = bağlı + referans doğrulanmış + tolerans içinde; TURUNCU = bağlı ama saat uyumsuz / doğrulanmamış; KIRMIZI = bağlantı yok. Ana kartlar, sağ panel, Reader Yönetimi, Dashboard ve kurulum bağlantı kontrolü aynı kuralı kullanır.
- **Reader'ı Temizle ve Zamanı Eşitle:** IPICO için doğrulanmış komut olmadığından reader'a HİÇBİR komut gönderilmez. Temizle pasiftir (nedeni yazılı). Zamanı Eşitle penceresi saati ve farkı gösterir, referansı yeniden ölçebilir; "Eşitle" onay ister, denemeyi günlüğe "UYGULANMADI" diye yazar ve başarı göstermez. Geçmiş ham zamanlar hiçbir durumda değişmez.
- **Sil:** etkilenen mesafeleri gösterip onay ister; bağlantıyı ve atamayı kaldırır. Ham okumalar, sonuçlar ve geçmiş korunur (okuması olan reader kaydı pasif tutulur), envanter kaydı silinmez.
- **Eksik Start satırı:** sol panel mesafe kartı da artık ortak halıda Start 0 m + TP'ler + Finish gösterir (Mesafe Düzenle / sihirbaz Revizyon 53'ten beri aynı satırlar); Start geçişi Finish sayacına eklenmez (`RaceEngine.CountAthletesAtCourse`).
- **Testler:** `Revizyon54ReaderTests` (10), `Racing.Tests/Revizyon54Tests` (2), `Revizyon50OrtakStartFinishTests` güncellendi, `--r50` tanılaması Reader Ekle / kartlar / menü / bağlantı kesme / silme ile genişletildi.
- **Doğrulanmadı:** gerçek IPICO reader ile bağlantı ve saat ölçümü; reader temizleme / saat ayarlama komutları (bilinmiyor → pasif).

## 2026-12-07 — Sürüm 0.11.1: Revizyon 53 — Ortak Start / Finish'te eksik Start satırı

Kullanıcı bildirimi: "Start / Finish Aynı Yer" işaretli mesafelerin Mesafe Düzenle ekranında yalnızca Finish görünüyordu, Start satırı yoktu.

- **Kök neden:** ortak halının Start'ı sonuç motorunda Finish noktasından türetiliyordu (Revizyon 50, Start yuvası), ama Mesafe Düzenle ve kurulum tablosu yalnızca kayıtlı parkur noktalarını okuyordu. Kayıtlı parkurda Start bilerek yok: ayrı bir Start noktası, Revizyon 52'deki mükerrer cihaz seçimine yol açıyordu.
- **Tek kaynak:** yeni `EventRuntime.GetCourseRows(raceId)` motorun parkur yuvalarından (`GetCourseSlots`) üretilir. Ortak halıda sıra şöyledir:
  1. Start (0 m, Finish ile aynı fiziksel nokta ve cihazlar);
  2. ara kontrol noktaları;
  3. Finish.
  Mesafe Düzenle, kurulumdaki parkur metni ve denetimler aynı satırları kullanır. Görünüm ile sonuç hesabı ayrışamaz.
- **Mesafe Düzenle:**
  - Start satırı en üstte, Finish en altta, ayrı satırlardadır.
  - Start satırı "Finish ile aynı yer" etiketini taşır, 0 m'de kilitlidir ve silinemez.
  - Ara kontrol noktaları "+ TP Ekle" ile eklenir.
  - Kayıtta Start satırı ayrı nokta OLUŞTURMAZ (Revizyon 52 kuralı korunur).
  - İşaret kaldırılınca Start satırı kalkar; nokta ve cihaz silinmez.
- **Mükerrer Start yok:** parkurda ayrı Start kalmışsa (önceki sürümden, geçiş kayıtlı olduğu için korunmuş) yalnızca o Start görünür, ikinci satır eklenmez.
- **Mevcut yarışlar:** ortak Start önceden işaretlenmiş her mesafede kayıtlı Finish'ten türetildiği için ek kayıt yazılmadan tamamlanır. Açılışta `AuditSharedCourses` her ortak mesafede tek Start + Finish olduğunu denetler ve sorunu günlüğe yazar.
  - Ham okuma, derece ve elle düzeltme değişmez.
  - Sahte start zamanı üretilmez.
- **Değişmeyenler:** cihaz seçimi ortak alanda bir kez yapılır (Revizyon 50 / 52). Gun Time, Mat Time, Start Geçiş Penceresi ve En Kısa Geçerli Derece kuralları değişmedi; Geçiş Süreleri'nde Start ve Finish ayrı sütundur.
- **Testler:**
  - `Revizyon53OrtakStartSatiriTests` (5): üç mesafede Start + Finish, mükerrer Start yok, TP ekleme ve yeniden açılış, ayrı Start ve uzak Finish, geçişli ayrı Start'ta tek Start satırı.
  - Mat Time + Start Penceresi + En Kısa Geçerli Derece aynı halıda: start okuması yoksa Mat Time boş kalır.
  - `Revizyon52GercekYarisTests` gerçek yarış kopyalarında satır denetimi.
  - `--r50` tanılamasına Mesafe Düzenle satırları ve TP ekleyip kaydetme eklendi.

## 2026-12-07 — Sürüm 0.11.0: Revizyon 52 — Ortak Start / Finish'te mükerrer cihaz ataması hatası

Kullanıcı bildirimi: 5K, 10K ve 21K'da "Start / Finish Aynı Yer" işaretliyken Reader adımında üstteki "Ortak Start / Finish" alanına ek olarak her mesafe için ayrı Start bilgisayarı / reader'ı hâlâ isteniyordu. (Revizyon 51 tarafımıza ulaşmadı.)

- **Kök neden:** Revizyon 50'de işaretten sonra Mesafe Düzenle'deki "Start Ekle" her mesafeye yeni, ayrı bir Start noktası yazabiliyordu. Kullanıcının günlüğünde 5K, 10K ve 21K için üç ayrı "Start" noktası görülüyor. Kurulum bu noktalar için ayrıca cihaz istiyor ve İleri'yi engelliyordu. Sorun arayüz gizlemesiyle değil, veri modelinde çözüldü.
- **Veri modeli kuralı:** "aynı yer" işaretli mesafenin parkuruna ayrı Start yazılmaz.
  - Kural hangi ekrandan gelirse gelsin servis katmanında uygulanır: `SaveCourse` reddeder, `ValidateDistanceCourse` açık mesaj verir.
  - Mesafe Düzenle'de "Start Ekle" kapalıdır; nedeni ipucunda yazar.
  - Ayrı Start gerekiyorsa önce işaret kaldırılır.
  - Eski program yarışları (ortak halıları parkurda ayrı Start ile dönüştürülmüş) muaftır; davranışları değişmez.
- **Önceki revizyondan kalan kayıtlar:** yarış açılırken ortak halılı mesafelerin parkurundaki ayrı Start'lar bu mesafelerin parkurundan çıkarılır.
  - Noktalar, reader'lar ve ham okumalar SİLİNMEZ.
  - O Start'ta bu mesafenin geçişi varsa dokunulmaz (sonuç sessizce değişmez); kurulumda sorun olarak gösterilir.
  - Ham okuma varsa önce güvenlik yedeği alınır; yapılan değişiklik günlüğe yazılır.
- **Reader adımı:**
  - Ortak noktanın bilgisayar ve reader'ları yalnızca üstteki alanda seçilir.
  - Mesafe kutularında ortak nokta için yalnızca "Ortak Start / Finish kullanılıyor." satırı vardır; seçim kartı yalnızca bağımsız ara kontrol noktalarında bulunur.
  - Mesafe kutusunun eksik / reader sayaçları ortak noktayı tekrar saymaz.
- **Kurulum doğrulaması:** ortak alanda bilgisayar ve reader seçilince bütün ilgili mesafelerin Start ve Finish ataması tamam sayılır. Ayrı Start eksikliği gerekçesiyle İleri engellenmez. Aynı fiziksel reader için ikinci kayıt ya da bağlantı oluşmaz.
- **Değişmeyenler:** sonuç hesabında Start ve Finish iki ayrı mantıksal geçiştir (Revizyon 50). İşaretsiz mesafelerin bağımsız atamaları ve uzak Finish noktaları değişmedi.
- **Testler:**
  - `Revizyon52OrtakStartTekrarTests` (4): kullanıcının durumu (3 mesafe, ayrı Start'lar, tek bilgisayar + 3 reader), servis reddi, geçişli Start'ın korunması, eski program muafiyeti. Bunlardan 3'ü eski kodda BAŞARISIZ.
  - `Revizyon52GercekYarisTests` (veri güvenliği): C:\YBT yarışlarının geçici kopyalarında açılış düzeltmesi.
  - `--r50` tanılamasına Mesafe Düzenle "Start Ekle" kapalı, mesafe kutularında yalnızca TP kartı ve doğru eksik sayacı eklendi.

## 2026-12-07 — Sürüm 0.10.9: Revizyon 50 — Ortak Start / Finish ve otomatik cihaz ataması

Kullanıcı isteği: Kurulumun "Mesafeler ve Parkurlar" adımında her mesafe için "Start / Finish Aynı Yer" seçimi olsun. Aynı fiziksel noktayı kullanan mesafeler için cihazlar tek alanda bir kez seçilsin ve bütün ilgili mesafelere uygulansın. Start ile Finish aynı noktada olsa da iki ayrı geçiş olarak hesaplansın.

- **Mesafeler tablosu:** yeni "START / FINISH AYNI YER" onay kutusu sütunu; her mesafe bağımsız.
  - İşaretsiz: Start ve Finish ayrı noktalar (önceki davranış).
  - İşaretli: Start ve Finish aynı ölçüm noktası. Kayıt yarışın YBT.db'sindeki mesafe kaydındadır (`Race.Layout = Shared`; şema değişmedi).
  - Parkur sütunu "Start (Finish ile aynı yer, 0 m) → … → Finish" gösterir.
  - İşaretli mesafede En Kısa Geçerli Derece girilmemişse durum kırmızıdır ve İleri kapalıdır. Aynı halıda start'ın tekrar okumasının finiş sayılmaması için bu değer gerekir.
- **Bilgisayarlar ve Reader'lar adımı:** aynı fiziksel noktayı Start / Finish olarak kullanan mesafeler için TEK "Ortak Start / Finish" alanı gösterilir. Alanda şunlar vardır:
  - bilgisayar açılır listesi;
  - reader çoklu seçimi (üç ve daha fazla reader);
  - noktayı kullanan mesafelerin listesi; noktayı yalnızca Finish olarak kullanan mesafeler ayrıca yazılır.
  - Mesafe kutularında bu nokta için ikinci seçim alanı yoktur; yalnızca durum ve yönlendirme satırı vardır.
  - Gruplama fiziksel nokta kimliğiyle yapılır: aynı adlı farklı noktalar birleştirilmez. Başka lokasyondaki ortak Start / Finish (ek Finish noktası) ayrı bir alandır.
- **Varsayılan ve atama:**
  - Ortak nokta ana Finish ise ve noktada henüz cihaz yoksa Ana Makine kendiliğinden bağlanır (reader seçilmez).
  - Uzak noktaya ana makine bağlanmaz.
  - Seçilen reader'lar nokta başına TEK kayıttır; bütün ilgili mesafeler aynı kayıtları kullanır (mesafe başına kopya yok, Reader Yönetimi'nde tek satır, tek bağlantı).
  - Eksik atama uyarılır ve İleri'yi engeller.
- **İşaret kaldırılınca:** mesafe ayrı Start / Finish düzenine döner. Ortak cihazlar ve noktalar silinmez; diğer mesafeler kullanmaya devam eder. Start isteğe bağlıdır (Mesafe Düzenle → Start Ekle).
- **Ayrı Start noktası olan mesafe işaretlenirse:** Start noktası yalnızca bu mesafenin parkurundan çıkar. Nokta, reader'ı ve ham okumaları silinmez.
  - O Start noktasında bu mesafenin sporcularına ait geçiş varsa değişiklik yapılmaz; açık mesajla reddedilir, sonuç sessizce değişmez.
  - Değişiklik öncesi ham okuma varsa güvenlik yedeği alınır.
- **Zamanlama:** ortak halıda Start ve Finish iki ayrı mantıksal geçiştir. Geçiş Süreleri'nde Start (0 m) ve Finish ayrı gösterilir; Gun Time ve Mat Time korunur.
  - Start / finish ayrımı mevcut motor kuralıyladır: resmi start, Start Geçiş Penceresi, ilk TP geçişi, En Kısa Geçerli Derece ve mevcut start kaydı. Yalnızca zaman penceresine bakılmaz.
  - Min Lap dolmadan gelen tek geçiş finiş sayılmaz.
  - Eski program yarışlarında parkurda ayrı Start bulunduğundan sonuçları değişmez.
- **Bağlı düzeltmeler** (aynı nokta artık iki satırda görünebildiği için):
  - Manuel Derece girişi satır numarasıyla eşleşir (Start satırına yazılan değer Finish satırına gitmez).
  - Spiker ekranı ortak noktadaki geçişi Finish olarak değerlendirir (finiş kararı motorun).
  - YBT Kontrol ve sonuç tablosu ipuçları noktanın türüne değil parkurdaki rolüne bakar.
- **Testler:**
  - `Revizyon50OrtakStartFinishTests` (7 test): ortak alan, üç reader, bütün mesafelere uygulama, ayrı Start / Finish, uzak Finish, aynı yarışta ortak ve bağımsız nokta, mükerrer bağlantı yok, Gun / Mat Time, belirsiz geçiş, manuel satır, yeniden açılışta kalıcılık, yeni yarışın devralmaması, geçişli Start'ın reddi.
  - Motor değişikliğine bağlı 3 test eski motorda BAŞARISIZ.
  - Tanılama `--r50` (`--demo` OLMADAN, ayrı `--data-root`) kalite kapısının arayüz aşamasına eklendi.

## 2026-12-06 — Sürüm 0.10.8: Revizyon 49 — Genel yazılım denetimi, mimari güçlendirme ve kalıcı kalite kontrolü

Kullanıcı isteği: Yeni özellik eklenmeden bütün yazılım denetlensin; tekrarlayan hataların kök nedeni bulunsun, her doğrulanmış hataya regresyon testi yazılsın; gerçek WPF arayüz testleri, gerçek yarış kopyalarında veri güvenliği testleri, her EXE'den önce zorunlu kalite kapısı kurulsun. (Revizyon 48 tarafımıza ulaşmadı; bu revizyon 47'nin ardından gelir.)

Düzeltilen hatalar (her biri için eski kodda BAŞARISIZ olan regresyon testi yazıldı):
- **"… bir Visual veya Visual3D değil" (Run) hatası — kök neden:** tıklama / çift tıklama olayının kaynağı metin parçası (`Run`) olabiliyordu; `VisualTreeHelper.GetParent` ona uygulanınca istisna. Ağaçta yürüme artık yalnızca ortak `UiTree` servisinden (mantıksal ağaca geçerek); doğrudan `VisualTreeHelper.GetParent` kullanımı mimari kural testiyle yasak. Tanılama `--r49` bütün pencerelerde ~1.700 metin parçasına ~8.000 fare olayı gönderir (eski kodda 36 hata).
- **Canlı kayıt:** veritabanına yazılamayan canlı okuma paketi motora işlenip kayboluyordu; artık yazılmadan motora verilmez, artan bekleme ile yeniden denenir, kapanışta yazılamayan ham satırlar günlüğe ayrıntılı yazılır. Yarım kalan yazmada oturum kimliği önbelleğe girmez (yetim oturum yok).
- **ReaderData içe aktarma:** yazma hatasında aynı dosyadaki satırlar "görüldü" sayılıp sonraki taramada atlanıyordu; artık yalnızca yazılan bölüm görüldü sayılır.
- **Grup startı:** sporcu kendi resmi startı olan gruba atanınca / gruptan çıkınca sonuç yeniden hesaplanmıyordu.
- **Çok turlu yarışta yetkili düzeltme** bütün tur geçişlerinin yerine tek geçiş koyup bitirmiş sporcuyu "Yarışta"ya düşürüyordu; artık açık nedenle reddedilir, hiçbir şey yazılmaz.
- **İşlem öncesi güvenlik yedekleri** düzenli yedek seyreltmesiyle siliniyordu; artık ayrı adla (`islem-oncesi_`) saklanır, seyreltilmez.
- **Aynı yarış iki YBT penceresinde** açılabiliyordu (aynı ham satırlar iki kez yazılabilirdi). Yarış dosyasının yanında paylaşımsız `YBT.db.kilit`; ikinci açılış açık mesajla durur, kurtarma önerilmez; program kapanınca / çökünce kilit kalkar.
- **Silinen mesafe / noktanın Id'si yeni kayda veriliyordu** (en büyük Id + 1): yeni mesafe eskisinin ödül kuralını ve planlanan startını, yeni nokta eskisinin elle zamanlarını devralıyordu. Yeni Id artık başvuran bütün sütunlar hesaba katılarak verilir; bağlı kayıtlar silinmez.
- **Ondalıklı tur uzunluğu** (43-C'den beri metre ondalıklı) kurtarmada / eski yarış yeniden işlemede 0'a düşüyordu.
- **"Tümünü Bağla":** aynı reader adresi farklı bilgisayarlara kayıtlıysa iki bilgisayar aynı reader'a bağlanıyordu; artık yalnızca bu bilgisayarın kaydı bağlanır, belirsiz durum atlanıp günlüğe yazılır (simülasyonda değişiklik yok).
- **Yarış değişince** Manuel Derece eski sporcunun sayfasıyla yeni yarışa yazabiliyor, Toplu Derece ödül korumasını kapatan yetkili onayını yeni yarışa taşıyordu; artık pencereler yeni yarışta temiz başlar.
- **Bozuk `ayarlar.json`** sessizce varsayılana dönüyordu; artık bozuk dosyanın kopyası saklanır (`ayarlar.json.bozuk-<zaman>`) ve hata günlüğe yazılır.
- Zaman uyumsuz (`async void`) iki olay işleyicisi hatayı yakalamıyordu (program kapanabilirdi); 12 boş `catch` bloğuna neden açıklaması yazıldı.
- Kalite kapısının ilk çalıştırmalarında bulunanlar: (a) gerçek yarış kopyası testi (`YBT_R27_REAL`) kapatılmamış yarışta yalnızca `YBT.db`'yi kopyalayıp boş veritabanı açıyordu (veri `-wal` dosyasındaydı); değişken şimdiye kadar hiç verilmediği için görünmüyordu. (b) `--r34` tanılaması duvar saatine bağlıydı: akşam geç saatte simülasyon gece yarısını geçince saat kutusuna yazılan değer yarış gününe yerleşiyor, sınanmak istenen kural sınanmıyordu. (c) `--r38` tanılaması tek dosyalı EXE'de her zaman boş olan `Assembly.Location`'ı kullanıyordu; bu uyarı yalnızca paketlemede görünüyordu, artık 1. aşamada tek dosya çözümleyicisiyle yakalanır.

Kalıcı kalite kontrolü:
- **Derleme:** her derleyici / çözümleyici uyarısı hata (`TreatWarningsAsErrors`).
- **Mimari kural testleri** (`Revizyon49MimariKurallarTests`, kaynak kodu tarar): görsel ağaçta yürüme yalnızca `UiTree`; açıklamasız boş `catch` yok; her pencere `WindowFrame.Apply`; `async void` gövdesi hatayı yakalar; ham okumayı silen / değiştiren SQL yok; kodda kullanıcıya özel yol yok; IP adresi sabit kodlanmaz.
- **`derle.ps1` kalite kapısı (9 aşama, sırayla):** statik analiz → derleme → birim → entegrasyon → regresyon → arayüz (`tools\arayuz-testleri.ps1`, 12 WPF tanılaması) → veri güvenliği (C:\YBT ve Masaüstü yarışlarının GEÇİCİ KOPYALARI) → paketleme → sürüm denetimi. Bir aşama başarısızsa `dist` klasörüne hiçbir şey yazılmaz (mevcut EXE değişmez). Rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\<zaman>\rapor.txt`.
- **Performans ölçümü:** 5.000 sporcu + 200.000 ham okuma (`Revizyon49PerformansTests`).
- Tanılama `--r49` (`--demo` ile): bütün pencerelerde tıklama taraması, sporcu arama kutusu ve durum süzgeci, yarış değişiminde Manuel / Toplu Derece.

## 2026-12-06 — Sürüm 0.10.7: Revizyon 47 — Özel pencere başlığı ve modern pencere tasarımı

Kullanıcı isteği: Bütün YBT pencerelerinde Windows'un standart beyaz başlık çubuğu kaldırılsın; tek ortak, temaya uygun özel başlık kullanılsın; pencere davranışları bozulmasın.

- **Ortak şablon (`WindowFrame`):** solda program simgesi ve pencere başlığı, sağda Simge Durumuna Küçült / Ekranı Kapla–Önceki Boyut / Kapat. Boyutlandırılamayan küçük pencerelerde (onay ve form kutuları, Mesafe Düzenle, Saat Senkronizasyonu, ilerleme penceresi) yalnızca Kapat. Kapat üzerine gelince kırmızı, diğerleri hafif vurgu. Renkler pencerenin zemininden (tema renkleri; Spiker Ekranı'nın koyu zemini dahil); ek çerçeve yok (normal boyutta 1 piksellik ince kenar, ekranı kaplarken kenarsız). Ana ekrandaki sürüm numarası yerinde.
- **Kapsam:** ana pencere, kurulum sihirbazı, Reader Yönetimi, Reader / nokta / genel dashboard'lar, Canlı Geçişler, Spiker, Manuel Derece, Toplu Derece, Mesafe Düzenle, Ayarlar, içe aktarma pencereleri, YBT Asistan, YBT Kontrol, iletişim kutuları, ilerleme penceresi. Taban sınıflar (`FormDialog`, `ToolWindow`, `OpsWindow`, `SettingsWindow`, `OperationProgressWindow`, `MainWindow`) kurucuda uygular; başka her pencere yüklenirken (`WindowFrame.Register`). Windows'un kendi ileti kutuları (MessageBox) ve dosya / klasör seçme pencereleri işletim sisteminindir, değişmedi.
- **Davranış (WPF WindowChrome — Windows'un kendi yolları):** başlıktan sürükleme, çift tıkla ekranı kaplama / önceki boyut, kenardan boyutlandırma, Aero Snap, sistem menüsü, görev çubuğu, Alt+F4, çoklu monitör ve DPI ölçekleme. Ekranı kaplarken pencere görev çubuğunu örtmez ve kenarları ekran dışına taşmaz (Windows'un çerçeve taşması iç pay olarak verilir). Tam ekran (ana pencere, Spiker) başlığı gizler ve monitörü kaplar; çıkınca başlık geri gelir.
- **Ekran dışına taşma:** pencere açılırken bulunduğu monitörün çalışma alanına sığdırılır (büyükse küçültülür — en küçük boyut korunur — ve içeri kaydırılır). Hesap `Timing.App.ScreenFit` (testli).
- Pencerelerin içeriği, düğmeleri ve çalışan fonksiyonları değişmedi.
- Tanılama `--r47` (`--demo` ile).

## 2026-12-06 — Sürüm 0.10.6: Revizyon 46 — Filtreli ve basit bilgisayar / reader seçimi

Kullanıcı isteği: Reader adımında her noktada önce bilgisayar, sonra o bilgisayarın reader'ları seçilsin; liste bilgisayara göre süzülsün; ekran sadeleşsin (daha az kırmızı kutu, uzun metin ve düğme). Finish ana makineye zorunlu olmasın.

- **Nokta kartı:** her noktada tek kart — başlık "Start · Start — 0 m" / "TP · CP2 — 5.000 m" (ortak noktada "· ortak: 21K"), altında cihaz özeti ("PC 04: Reader 03 (IP yok), …") ve durum ("● Tamam" yeşil ya da kısa eksik turuncu). Sağda iki açılır kutu: **Bilgisayar** ("— seçilmedi —", Ana Makine, PC 01–PC 20; metin girişi yok) ve **Reader** (çoklu seçim). Kırmızı çerçeveli kutular, "Bilgisayar Ekle / Seç…", "Reader Seç…" düğmeleri ve kutucuklu seçim penceresi kaldırıldı. Başka mesafede aynı türden noktanın cihazları "Başka mesafenin cihazlarını kullan…" ile seçilir (önceki "Ortak Cihaz Kullan", yeni kayıt yok).
- **Süzülen reader listesi:** bilgisayar seçilmeden reader listesi kapalıdır ("önce bilgisayar seçin"). Liste yalnızca seçilen bilgisayarın envanter reader'larını (başta) ve bilgisayar bağı henüz tanımlanmamış reader'ları gösterir; başka bilgisayara bağlı reader listelenmez ve servis de reddeder. Başka noktada kullanılan reader soluk ve seçilemez, nerede kullanıldığı yazar ("PC 04 · CP2 (10K)").
- **Envanterde reader → bilgisayar bağı:** `cihaz-envanteri.json` içinde reader başına isteğe bağlı `Computer` alanı (ör. "PC03", ana makine "ANA"). Varsayılan BOŞ — program bağ uydurmaz; boşken her reader her bilgisayarın listesinde görünür. Bilinmeyen bilgisayar kimliği dosya hatasıdır (dosyaya yazılmaz). Envanter sonradan değişirse nokta kartında "envanterde başka bilgisayara bağlı" sorunu görünür.
- **Bilgisayar değiştirme:** noktanın bilgisayarı değişince eski bilgisayarın o noktadaki envanter reader'ları kaldırılır (önce sorulur). Elle eklenmiş, bağlı ya da ham okuması olan reader varsa değişiklik yapılmaz (ham okumalar silinmez).
- **Uzak Finish:** Finish noktasına ana makine artık kendiliğinden bağlanmaz; Finish de diğer noktalar gibi Ana Makine ya da herhangi bir saha bilgisayarıyla kurulur. Ortak Finish iki mesafede aynı kayıtlarla görünür.
- **Kısa metinler:** eksik varken adım durumu ve alttaki kırmızı neden yalnızca eksikleri yazar; tamamlandığında "N bilgisayar, M reader; çevrimdışı (bağlantı gerekmez); K reader'ın IP adresi henüz tanımlanmadı". Bağlantı testi gerekmez (çevrimdışı kurulum).
- Tanılama `--r46` (`--demo` OLMADAN, ayrı `--data-root`); `--r45` kaldırıldı (kutucuklu pencere yok).

## 2026-12-06 — Sürüm 0.10.5: Revizyon 45 — Hazır bilgisayar ve reader seçim sistemi

Kullanıcı isteği: Kurulumda bilgisayar adı, bilgisayar IP'si, reader IP'si ve port girilmesin; cihazlar yarışlardan bağımsız bir envanterden kutucuklarla seçilsin (ileride merkezi sunucu yönetecek).

- **Cihaz envanteri (yarışlardan bağımsız):** `Timing.Storage.DeviceInventory`, uygulama verisi klasöründe `cihaz-envanteri.json` (yarış dosyalarına yazılmaz). Başlangıçta PC 01–PC 20 ve Reader 01–Reader 20; adresler BOŞ (sahte IP / port üretilmez). Kapasite artırılabilir (dosyada daha fazla cihaz olabilir). Alanlar: cihaz kimliği, ad, bağlantı bilgisi / IP, port, bağlantı yöntemi. Online / Offline envanterde saklanmaz (yalnızca gerçek bağlantıdan). Bozuk ya da kimliği tekrarlı dosyanın üzerine yazılmaz, günlüğe yazılır. Envanter düzenleme ekranı yok (merkezi sunucuya bırakıldı).
- **Kutucuklu seçim (Bilgisayar Ekle / Seç):** Ana Makine + PC 01–PC 20 kutucukları (simgeli; kullanıldığı noktalar altta). Bilgisayar seçilince altta 20 reader kutucuğu açılır (ad, kayıtlı IP — yoksa boş — ve seçim kutusu); bir bilgisayara birden çok reader. Metin girişi yok; altta yalnızca Kaydet / Vazgeç. Seçilenler turuncu vurgulu.
- **Otomatik nokta ataması:** pencere hangi noktadan açıldıysa seçimler oraya atanır (mesafe / nokta sorulmaz). Bilgisayar yarışta yoksa envanterdeki adla oluşturulur, varsa aynı kayıt kullanılır; işareti kaldırılan reader bu noktadan çıkar (ham okuması olan çıkarılmaz, hiçbir şey değişmez).
- **Atama kontrolü:** bir envanter reader'ı yarışta tek kayıttır — başka bilgisayar / noktada kullanılıyorsa kutucuğu soluk ve seçilemez, "PC 04 · CP2 (10K)" gibi nerede kullanıldığı yazar; servis ve `SaveReader` da reddeder. Ortak Start / Finish / TP kullanan mesafelerde aynı kayıt ortak görünür. Yeni yarışta envanter kullanılabilir, önceki yarışın atamaları gelmez.
- **IP'siz reader:** kayıt geçerli (kurulum tamamlanabilir, çevrimdışı); bağlanılmaz ("IP adresi henüz tanımlanmadı"), bağlantı testinde "test edilmedi", kurulum özetinde bilgi notu. Sihirbazda "IP tanımlanmadı".
- **Bilgisayarsız reader hazırlığı:** envanterde `DeviceLink.DirectNetwork` (SIM'li router üzerinden merkeze); şimdilik seçilemez ("doğrudan ağ — henüz desteklenmiyor"), atanamaz, bağlanılmaz.
- Sihirbazda bilgisayar satırında "Reader Ekle…" yerine "Reader Seç…" (aynı pencere, bilgisayar seçili açılır); reader / bilgisayar ad-adres düzenleme pencereleri kaldırıldı (Reader Yönetimi'ndeki elle düzenleme korunur). Revizyon 44 hiyerarşisi, ortak cihaz ve denetimler aynen.
- Düzeltme (tanılama bulgusu): ana Finish'e atanmış saha bilgisayarının reader'ı kullanım / ortak cihaz metninde "Ana Makine" görünüyordu (ana Finish'teki her reader ana makineye sayılıyordu); artık bilgisayar kaydına göre.
- Tanılama `--r45` (`--demo` OLMADAN, ayrı `--data-root`; envanter de o klasörde).

## 2026-12-06 — Sürüm 0.10.4: Revizyon 44 — Kurulumda bilgisayar ve reader atamalarının sadeleştirilmesi

Kullanıcı isteği: Sihirbazın "Bilgisayarlar ve Reader'lar" adımı Mesafe → Kontrol noktası → Bilgisayar → Reader hiyerarşisinde, yalnızca aktif yarışın parkurlarından kurulsun; ortak cihazlar tekrar kaydedilmesin; eksik atamada İleri kapalı olsun.

- **Mesafe kutuları:** her mesafe ayrı açılır kutu (ad · uzunluk · nokta / reader sayısı · "● Tamam" ya da "● N eksik"); içinde yalnızca o mesafenin parkurundaki Start / TP / Finish noktaları ve metreleri. Bu adımda mesafe ya da nokta oluşturulmaz; Mesafeler adımında eklenen TP kutuda kendiliğinden görünür, mevcut atamalar korunur. Önceki yarışın cihazları yeni yarışa gelmez (her yarış kendi YBT.db'si).
- **Bilgisayar Ekle / Seç (her noktada):** var olan bilgisayarı seç ya da yeni ana makine / saha bilgisayarı; yalnızca ad ve IP ya da bağlantı kimliği (ör. AnyDesk) sorulur; kimlik numarasını program verir. Bir noktada birden çok bilgisayar, bir bilgisayar birden çok noktada olabilir (bağ meta `computer_points`; şema değişmedi). İkinci ana makine eklenmez. Reader'ı olmayan bilgisayar noktadan kaldırılabilir (kayıt silinmez); reader'ı varsa kaldırılmaz.
- **Reader Ekle (her bilgisayarın altında):** yalnızca ad, IP, port; nokta ve bilgisayar kutudan gelir. Reader sayısı sınırsız (sabit sayı yok); ad önerisi "Nokta Rnn". Her reader satırında düzenle / sil simgesi (ortak noktadaki reader silinirken hangi mesafelerin etkileneceği sorulur; ham okuması olan reader silinmez — önceki kural).
- **Ortak cihaz:** aynı yarışın başka mesafesindeki aynı türden nokta cihazları "Ortak Cihaz Kullan…" ile seçilir — yeni reader / bilgisayar kaydı açılmaz, mesafeler aynı fiziksel noktayı kullanır, metre her mesafede ayrı kalır (ara süreler bağımsız). Kutuda "ortak: 10K" etiketi. Ortak Finish: mesafenin boş Finish'i için mevcut Finish cihazları seçilebilir (`SetRaceFinish`). Ayrı Finish noktasının kendi bilgisayar / reader'ları tanımlanır.
- **Mükerrer koruması:** aynı bilgisayarda aynı IP:port ile ikinci reader kaydı açılmaz (`SaveReader` reddeder); farklı saha bilgisayarlarında aynı yerel IP kabul edilir. Bu bilgisayardan aynı adrese zaten bağlantı varsa ikinci bağlantı açılmaz (`Connect`, olay ve günlük kaydı).
- **Denetim:** zorunlu eksik (bilgisayar / reader yok, bilgisayarı belirtilmemiş reader, bilgisayarda reader yok, aynı bilgisayarda aynı adres, birden çok ana makine) ilgili nokta kutusunda kırmızı yazar, kutu kırmızı çerçeveli; İleri kapalı ve kırmızı neden altta. IP / port doğrulanır. "Bağlantıları Test Et" duruyor (yalnızca TCP; komut yok). Çevrimdışı kurulumda bağlantı gerekmez; gerçek bağlantı olmadan "Bağlı" / Online gösterilmez, uzak bilgisayar bağlı gösterilmez.
- **Reader Yönetimi:** sihirbaz aynı kayıtları kullanır (ikinci cihaz sistemi yok). "Atanan yarış" sütunu, kayıtta mesafe yoksa noktanın kullanıldığı mesafeleri gösterir (önce her satırda "Tüm mesafeler" yazıyordu; yalnızca görünüm).
- Alt düğmeler yalnızca Geri / İleri; arka planda otomatik kayıt sürüyor. Ayrı yeni Finish ölçüm noktası oluşturma bu adımda yok (Reader Yönetimi / Mesafe Düzenle'de kaldı).
- Tanılama `--r44` (`--demo` OLMADAN, ayrı `--data-root`).

## 2026-12-06 — Sürüm 0.10.3: Revizyon 43-C — Zorunlu kurulum kontrolü ve metre bazlı mesafe girişi

Kullanıcı isteği: Kurulum sihirbazında her adım tamamlanmadan sonrakine geçilmesin; "Kaydet ve Çık" kalksın; bütün mesafe girişleri metre olsun.

- **Alt düğmeler:** yalnızca Geri ve İleri; son adımda İleri'nin yerinde "Kurulumu Tamamla ve Yarışı Aç". "Kaydet ve Çık" ve StartList'teki "Bu Adımı Daha Sonra Yap" kaldırıldı. Kurulum her adım değişiminde ve pencere kapanırken arka planda kaydedilir (beklenmedik kapanmada veri kaybolmaz, yarış yeniden açılınca kaldığı adımdan).
- **İleri pasif + kırmızı neden:** açık adımda ya da önceki adımlarda zorunlu eksik varsa İleri pasif olur ve alt satırda kısa nedeni yazar. Sol listeden ileri atlanamaz (ilerideki adımlar soluk, seçilemez); tamamlanmış önceki adımlara her zaman dönülür. Önceki bir adım sonradan bozulursa (ör. mesafe silinip sporcular mesafesiz kalırsa) sonraki adımlar yeniden kilitlenir. Özet'te "Kurulumu Tamamla" yalnızca bütün zorunlu denetimler geçince etkin; servis tarafında da (`CompleteSetup`) zorunlu eksik varsa tamamlanmaz.
- **Zorunlu denetimler (`GetSetupSummary`):** yarış adı ve tarihi; Tag List (yüklenmiş, onaylı; tekrar eden chip / geçersiz göğüs no engeller); StartList (yüklenmemişse, mesafesi boş / hatalı ya da chip eşleşmesi olmayan sporcu varsa — göğüs no ile); mesafe uzunluğu (m) ve parkur (Start 0 m, kontrol noktaları sıralı, metresi girilmiş, uzunluğu aşmıyor, Finish = uzunluk); parkurdaki her noktada reader KAYDI, bilinmeyen bilgisayar adı ve birden çok ana makine; zamanlama ayarları; ödül kuralları için açık seçim. Tag List'te StartList'te olmayan göğüs no ve parkur dışındaki reader yalnızca uyarıdır.
- **Çevrimdışı kurulum:** reader'ın bağlı olmaması hata değildir (bağlantı hiçbir adımda zorunlu değil); yalnızca reader kaydı (IP / port / nokta) istenir.
- **Ödül Kuralları:** her mesafe satırında "ÖDÜL YOK" kutusu; işaretlenince sayılar 0 ve kilitli. Seçim yapılmamış mesafe "Seçim yapılmadı" (kırmızı, zorunlu); "Ödül yok" açık seçimdir (tüm sayılar 0 olarak kaydedilir, yeni alan yok).
- **Mesafeler adımı:** tabloya DURUM sütunu (Tamam yeşil / sorun kırmızı kısa açıklama), uzunluk ve parkur metre ile ("21.097,5 m").
- **Metre girişi (`Timing.App.MetreInput`):** "Parkur uzunluğu (m)", "Kontrol noktası mesafesi (m)", "Tur uzunluğu (m)" — sihirbaz, Mesafe Düzenle (Start / TP / Finish), Yeni Parkur Mesafesi, Gelişmiş Zamanlama. Örnek: 350, 750, 1500, 5000, 10000, 21097,5, 42195. Ondalık metre desteklenir (virgül ya da nokta, en çok 3 hane; binlik ayırıcı yalnızca boşluk; sonda "m" yazılabilir). "10.000" ve "42.195" gibi noktadan sonra tam 3 haneli değerler belirsiz olduğu için reddedilir (10 bin m mi, 10 m mi); 50 m'den kısa parkur uzunluğu "km ile karıştırılmış olabilir" uyarısıyla kaydedilmez. Mesafe adları değişmez.
- **Kök neden düzeltmesi:** uzunluk ve nokta metreleri veritabanından tam sayı olarak okunuyordu; ondalıklı değer (21097,5) yeniden açılışta kırpılıyordu ve uzunluk değişince parkurun Finish metresi güncellenemiyordu. Artık metre ondalıklı okunur/yazılır (şema değişmedi; mevcut tam sayı uzunluklar aynen kalır).
- Oransal tahmin (Toplu Derece / Asistan) ondalıklı metreyle aynı formülü kullanır (yarı maratonun yarısı tam yarı süre — testli).

## 2026-12-06 — Sürüm 0.10.2: Revizyon 43-B — StartList'ten otomatik mesafe oluşturma

Kullanıcı isteği: Mesafeler ve Parkurlar adımındaki "Mesafe Ekle" tamamen kaldırılsın; mesafeler yalnızca yüklenen StartList'in mesafe bilgisinden oluşsun.

- **Mesafe Ekle kaldırıldı:** kurulum sihirbazında elle mesafe oluşturma ve silme yok. Satırda yalnızca düzenle (kalem / çift tık). Elle mesafe yönetimi (ana ekrandaki Mesafe Yönetimi; ekleme, silme, yarış grubu) eski yarışlar için korunur.
- **Mesafeler yalnızca StartList'ten:** aynı mesafedeki sporcular tek mesafe altında; önceki yarışlardan mesafe gelmez; StartList'te olmayan mesafe oluşturulmaz. Her yeni mesafe yalnızca Finish ile başlar.
- **Uzunluk addan yalnızca kesinse:** ad yalnızca "sayı + K / KM" ise (ör. 10K, 5 km, 15,5K, 21.1 KM) uzunluk o sayıdır (`Timing.App.StartListDistance.TryExactMeters`). "Maraton", "Half", "10M" (mil olabilir), "10K Elite" gibi adlardan uzunluk çıkarılmaz; tabloda "— doğrulanmalı" görünür, adım **zorunlu eksik** olur, kurulum tamamlanamaz. Kullanıcı Düzenle'de girer.
- **Düzenle penceresi (kurulum düzeni):** Uzunluk, Tur ve En Kısa Geçerli Derece ana bölümde; Start / TP / Finish sağda (`DistanceEditorWindow(..., setup: true)`).
- **Hatalı / boş mesafe bildirimi:** "#N/A", "#REF!", "-" gibi değerler mesafe oluşturmaz; boş ve hatalı satırlar (göğüs no ile) sihirbazda ve günlükte bildirilir (YBT.db meta `startlist_distance_issues`). Sporcu kaydı silinmez; mesafesiz kalır.
- **StartList yüklenmemişse** Mesafeler adımı "Henüz yapılandırılmadı (zorunlu)" — tamamlanmış görünmez.
- **StartList güncellenince** mesafeler ve sporcu sayıları kendiliğinden güncellenir (pencereye dönünce tablo yeniden kurulur); parkur düzenlemeleri, doğrulanmış uzunluk, resmi start, reader ve ham okumalar korunur. Listede artık olmayan mesafe kendiliğinden silinmez.
- Mesafe Yönetimi'ndeki silme onayı Revizyon 43'ün etki özetini kullanır (`DistanceDeleteImpact.Question`).
- Testler: `Revizyon43BStartListMesafeTests` (27 durum). Tanılama `--r43` güncellendi (34 denetim), `--r41` Mesafeler düğme denetimi güncellendi.

## 2026-12-06 — Sürüm 0.10.1: Revizyon 43 — Yeni yarışın bağımsız kurulumu ve Mesafeler ekranının sadeleştirilmesi

Kullanıcı isteği: Yeni Yarış önceki yarışların yapılandırmasını getirmesin; Mesafeler ve Parkurlar adımı sade olsun.

**Kök neden (düzeltildi)**
- Veri tarafında kopyalama yoktu: yeni yarış yalnızca varsayılan Finish noktasıyla oluşuyordu.
- Sorun arayüzdeydi: Yarış Kurulum Sihirbazı tek pencere olarak saklanıyor, yarış kapanınca kapatılmıyordu. Yeni yarışta aynı pencere yeniden kullanılıyor, önceki yarışın mesafelerini (ör. Marathon) gösteriyor ve kayıtlar önceki yarışa gidebiliyordu.
- Düzeltme:
  - Yarış kapanırken / değişirken sihirbaz kapanır (`MainViewModel.RuntimeClosing` → `CloseSetupWizard`; kaldığı adım önce kaydedilir).
  - Sihirbaz her zaman açık yarışa bağlı açılır (`SetupWizardWindow.Runtime`); başka yarışa bağlı pencere yeniden kullanılmaz.

**Mesafeler ve Parkurlar adımı (sade)**
- Tablo: Mesafe, Uzunluk, Sporcu, Parkur, Düzenle (kalem), Sil (çöp kutusu). Satıra çift tıklama ya da kalem parkur düzenleyiciyi açar.
- Tek düğme: "+ Mesafe Ekle". Altında toplam mesafe ve sporcu sayısı.
- Kaldırılanlar: Mesafe / Yarış Grubu Ekle, Parkuru Düzenle, Planlanan Start, Mesafe Yönetimi, Ortak Fiziksel Nokta Ekle, Ek Finish Ölçüm Noktası düğmeleri; Planlanan Start, Yarış Grupları ve Finish sütunları; uzun açıklamalar.
  - Servisler silinmedi; Mesafe Yönetimi ve Reader Yönetimi eskisi gibi çalışır.
- Mesafe Ekle penceresi: ad, uzunluk (km, ondalıklı), tur, En Kısa Geçerli Derece (Saat / Dakika / Saniye). Tür ve yarış grubu seçimi yok; gruplar ve yaş kategorileri StartList'ten gelir. Yeni mesafe yalnızca Finish ile oluşur.
- Mesafe silme: ilişkili kayıt varsa (sporcu, chip, reader, ham okuma) sayılarıyla kısa uyarı. Sporcu, chip eşleşmesi, nokta, reader ve ham okuma silinmez; sporcular mesafesiz kalır. Resmi start verilmiş mesafe kurulum ekranından silinmez.
- Alt düğmeler: Geri / İleri / Kaydet ve Çık. "Kurulumu Tamamla ve Yarışı Aç" yalnızca son adımda (Kurulum Özeti). Tamamlama saati başlatmaz.

**Aynı reader birden çok mesafede (Bilgisayarlar ve Reader'lar adımı)**
- Reader satırında "Başka Mesafede de Kullan…": başka mesafenin aynı türdeki (Start / TP) noktası seçilir; o mesafede bu reader'ın noktası aynı sıra ve km ile yerine konur.
- Yeni reader kaydı açılmaz; diğer parkurlar değişmez. Kendi reader'ı, ham okuması, elle ya da tahmini geçişi olan nokta aday olmaz (veri birleştirilmez). Boş kalan nokta kaldırılır.
- Servis: `EventRuntime.ReaderShareCandidates` / `ShareReaderPoint`. Silme özeti: `GetDistanceDeleteImpact` (yalnızca okur).

**Testler**
- `Revizyon43BagimsizKurulumTests` (7): yeni yarış önceki yarıştan hiçbir şey almaz; StartList yalnızca kendi mesafelerini yalnızca Finish ile oluşturur; iki bağımsız yarış yeniden açılınca kendi parkur / reader / bilgisayar / yarım kurulum verisini korur; mesafe silme sporcu / chip / ham okumayı korur; reader paylaşımı yeni reader açmaz, parkurları karıştırmaz; verisi olan nokta paylaşılmaz.
- `--r43` tanılaması (yeni, `--demo` olmadan, ayrı `--data-root`): gerçek pencerelerle 24 denetim.
- `--r41` güncellendi: yeni düğmeler, "Kaydet ve Çık", tamamlama düğmesi yalnızca son adımda.

## 2026-12-06 — Sürüm 0.10.0: Revizyon 42-B — En Kısa Geçerli Derece altındaki finish okumalarının uyarı olarak işaretlenmesi

Kullanıcı kararı (0.9.9 sonrası, "Evet, işaretle"): En Kısa Geçerli Derece dolmadan gelen ve bu yüzden finiş sayılmayan finish okumaları ayrıca uyarı olarak işaretlensin.

**Yeni (yalnızca uyarı; sonuç kuralı aynı)**
- Motor, sonucu değiştirmeden bu durumları sayar: `AthleteResult.EarlyFinishReads`.
  - Sayılan: mesafenin kendi Finish noktasında, resmi starttan sonra, sporcunun startı + En Kısa Geçerli Derece dolmadan gelen reader geçişi.
  - Sayılmayan:
    - resmi starttan önceki okumalar (ör. donanım denemesi);
    - elle girilen geçişler (zaten Manuel Derece doğrulamasında uyarılıyor);
    - değer 00:00:00 olan (kontrolü kapalı) mesafeler;
    - ortak Start / Finish halısında start tarafındaki okumalar (start geçişi, tekrarları ve ilk ara nokta geçişinden önceki her okuma), çünkü bunlar normaldir.
- Gösterim:
  - Ana tabloda Gun Time hücresinde "⚠"; süre metni değişmez, sporcunun geçerli finişi varsa süresi ve sırası aynen durur.
  - Sporcu Detayı'nda turuncu açıklama satırı: kaç geçiş, hangi sınır; finiş sayılmadı, ham okuma silinmedi.
  - Sonuçlar → Sırala → "Uyarılar": her erken geçiş kritik uyarı sayılır.
  - YBT Asistan yarış denetiminde ayrı bulgu: "En Kısa Geçerli Derece altında finish okuması" (sporcu listesi ve olası nedenler).
- Değişmeyenler: finiş seçimi, Gun / Mat Time, sıralama, ham reader kayıtları, dışa aktarılan dosyalar.

**Testler**
- `Revizyon42DereceTests` +2 (toplam 25):
  - erken okuma işaretlenir; resmi start öncesi okuma işaretlenmez; geçerli finiş gelince süre, sıra ve uyarı doğru; denetim bulgusu; 00:00:00'da uyarı kalkar;
  - ortak halıda start tarafı okumalar işaretlenmez, ara noktadan sonraki erken okuma işaretlenir.
- `--r42` tanılaması +2 denetim: demo mesafesinde ana tablodaki ⚠ sayısı motorla aynı.

## 2026-12-06 — Sürüm 0.9.9: Revizyon 42 — En Kısa Geçerli Derece girişi

Kullanıcı isteği: "En kısa geçerli süre (sn)" alanı "En Kısa Geçerli Derece" olsun ve saniye yerine Saat / Dakika / Saniye kutucuklarıyla girilsin. Kısa mesafede saat 0 kalabilsin. Varsayılan 00:00:00 (kontrol kapalı). Mesafe başına bağımsız olsun. Mevcut ayarlar kaybolmasın. Aynı giriş Mesafe Düzenle ve Kurulum Sihirbazı'nda da kullanılsın. Mevcut minimum süre işlevi değişmesin.

**İnceleme sonucu**
- "En kısa geçerli süre (sn)" ile Mesafe Düzenle'deki "Min Lap Time" aynı ayardır (`Race.MinLapSeconds`). Bu yüzden üç ekran aynı değeri gösterir.
- Değer yarış dosyasında saniye olarak saklanmaya devam ediyor. Şema ve veri değişmedi, dönüştürme gerekmedi. Kayıtlı değer kutucuklara kayıpsız bölünür (ör. 300 sn → 00 : 05 : 00).

**Yeni**
- Ortak giriş denetimi `DurationBoxes`: Saat / Dakika / Saniye kutucukları.
  - Boş kutucuk 0 sayılır. Saat 0–99, dakika ve saniye 0–59 olabilir.
  - Hatalı kutucuk kaydedilmez; ileti hangi kutucuğun hatalı olduğunu söyler.
- Çevirme `Timing.App.DurationInput` sınıfında (birim testli).
- Kullanıldığı yerler:
  - Yeni Parkur Mesafesi / Yarış Grubu penceresi ve mevcut mesafenin düzenlenmesi. Alanın altında kısa açıklama var: 00:00:00 = kontrol kapalı; kısa süreli finish okuması ve ⚠.
  - Mesafe Düzenle → Gelişmiş Ayarlar: "EN KISA GEÇERLİ DERECE (MIN LAP)" tam genişlikte kendi satırında.
  - Yarış Kurulum Sihirbazı → Zamanlama → Gelişmiş ayarlar: her mesafe için ayrı satır.
- Max Lap Time istekte olmadığı için ss:dd:sn metin olarak kaldı.

**Doğrulanan ve değiştirilmeyen davranış**
- Starttan sonra bu süre dolmadan gelen finish okuması finiş sayılmaz. Ham reader kaydı silinmez ve değişmez; sonraki geçerli okuma finiş olur.
- Süreden kısa etap ya da tur ⚠ (şüpheli) ile işaretlenir; resmi Gun / Mat Time değişmez.
- 00:00:00 = kontrol kapalı. Ortak Start / Finish halısında bu değer zorunlu kalmaya devam ediyor (mevcut kural).
- Erken gelip finiş sayılmayan finish okumasının ayrıca ⚠ ile işaretlenmesi mevcut programda yok; bu revizyonda eklenmedi.

**Testler**
- `Revizyon42DereceTests` (23).
- Tanılama `--r42` (`--demo` ile).

## 2026-12-06 — Sürüm 0.9.8: Revizyon 41 — Adım adım yarış kurulum sihirbazı

Kullanıcı isteği: yeni yarışın kurulumu tek tek menüler yerine sıralı bir sihirbazla yapılsın; yarım kalan kurulum kaldığı yerden sürsün; tamamlanmış ve eski yarışlarda sihirbaz kendiliğinden açılmasın.

**Sihirbaz (8 adım, `SetupWizardWindow`)**
- Solda adım listesi, her adımda durum: Tamamlandı / Eksik / Uyarı / Henüz yapılandırılmadı, ayrıca "zorunlu" ya da "isteğe bağlı".
- Durumlar her zaman yarışın gerçek verisinden hesaplanır (`EventRuntime.GetSetupSummary`). Ayrı bir kurulum kopyası yok.
- Alt düğmeler: Geri, İleri, Kaydet ve Daha Sonra Devam Et, Kurulumu Tamamla ve Yarışı Aç. Geri dönünce girilen veri kaybolmaz.
- Adımlar:
  1. **Yarış Bilgileri:** ad, tarih, organizasyon (isteğe bağlı).
     - Yeni Yarış penceresi bu üç alanı sorar ve `C:\YBT\<ad>` klasörünü standart yapıyla (Export, Import, ReaderData, Backup, YBT.db) oluşturur.
     - Aynı adlı yarış (klasör ya da yarış adı, büyük/küçük harf duyarsız) varsa oluşturulmaz; mevcut yarışın üzerine yazılmaz.
     - Ad değişikliği yalnızca yarış adını değiştirir, klasörü taşımaz.
  2. **Tag List:** mevcut doğrulama ve onay ekranı.
     - Toplam, benzersiz chip, tekrar eden chip, göğüs no denetimi ve geçersiz satır gösterilir.
     - Yüklenip onaylanmamış liste "Eksik" sayılır; onaylanan liste mevcut düzenle kaydedilir.
  3. **StartList:** mevcut Excel / CSV içe aktarma (göğüs noyla eşleştirme; mesafe, grup ve kategori Excel'den).
     - "Bu Adımı Daha Sonra Yap" ile atlanabilir.
  4. **Mesafeler ve Parkurlar:** uzunluk, yarış grupları, planlanan start, Finish, parkur (km).
     - Düğmeler: Mesafe / Yarış Grubu Ekle, Parkuru Düzenle (mevcut Mesafe Düzenle), Planlanan Start, Mesafe Yönetimi, Ortak Fiziksel Nokta Ekle, Ek Finish Ölçüm Noktası.
     - Planlanan start yalnızca bilgidir; resmi start (Gun Time) DEĞİLDİR.
  5. **Bilgisayarlar ve Reader'lar:** "Bilgisayar Ekle" (ad, kimlik, IP, rol ana / saha, nokta); her bilgisayarın altında "Reader Ekle".
     - Bir bilgisayarda ve bir noktada birden çok reader olabilir.
     - "Bağlantıları Test Et": reader'a yalnızca TCP bağlantı denemesi yapılır, komut gönderilmez.
     - Bilgisayar için "Bu bilgisayar" ya da yalnızca ping yapılır. Uzak YBT bağlantısı doğrulanamaz (merkezi sunucu yok); Online gösterilmez.
     - Çevrimdışı kurulum yapılabilir; reader'ın bağlı olmaması kritik hata değildir.
  6. **Zamanlama:** mesafe başına Cumulative / Lap Time, Gun / Mat ve Start Geçiş Penceresi (genel 15:00, mesafeye özel değer bağımsız).
     - Min / Max Lap ve Lap Distance kapalı "Gelişmiş ayarlar" bölümündedir.
     - Değerler mesafe uzunluğundan otomatik üretilmez.
  7. **Ödül Kuralları:** mesafe başına genel, erkek, kadın, yaş kategorisi, grup, yedek ve sıralama (Gun / Mat).
     - Toplu Derece'nin kullandığı kural kaydıyla aynıdır; kural yoksa korumasız toplu derece yapılmaz.
     - Daha sonra tamamlanabilir.
  8. **Kurulum Özeti:** sayılar ve adım tablosu; satıra çift tıklayınca o adıma gidilir.
     - Zorunlu eksik varsa tamamlanamaz ve eksikler listelenir.
     - "Kurulumu Tamamla ve Yarışı Aç" resmi start VERMEZ, saati başlatmaz ve reader'a bağlanmaz.

**Açılış davranışı**
- Yeni Yarış ve "[Kurulmamış]" boş klasör (Yarış Aç listesinde) açıldığında sihirbaz kendiliğinden açılır.
  - Boş klasörde YBT.db yerinde oluşturulur.
- Kurulumu yarım kalan yarış açıldığında sihirbaz kaldığı adımdan kendiliğinden açılır.
  - Durum YBT.db meta `setup_state` alanındadır; program yeniden başlasa da kaybolmaz.
- Tamamlanmış kurulumda ve kurulum kaydı olmayan yarışta (sihirbaz öncesi ya da eski program yarışı) sihirbaz kendiliğinden AÇILMAZ.
  - Eski yarışların sonuçlarına, ham okumalarına ve elle düzeltmelerine dokunulmaz.
- Veri → "Yarış Kurulumu / Kurulum Özeti…" ile her zaman açılır; tamamlanmış yarışta özet adımıyla açılır.
- Parkurdan reader atanmış bir nokta çıkarılırken (nokta başka mesafede kullanılmıyorsa) Mesafe Düzenle kayıttan önce sorar.

**Depolama (şema 15)**
- `computers` tablosu (ad, kimlik, IP, rol, nokta). Reader'lar bilgisayara mevcut `ComputerName` alanıyla bağlanır.
- `race_setup` tablosu (planlanan start, ödül sıralama dayanağı).
- Yalnızca ekleme yapıldı; eski yarışlar açılışta yükseltilir, mevcut veri değişmez.
- `C:\YBT` kökünde yeni sistem klasörü yok.

**Sınırlar (açıkça)**
- Grup bazında ayrı zamanlama ayarı sonuç motorunda yok; ayarlar mesafe başınadır.
- Ödül sıralama dayanağı (Gun / Mat) kural bilgisi olarak saklanır. Toplu Derece koruması güvenli olsun diye her iki sıralamayı da korumaya devam eder.
- Uzak saha bilgisayarı ve gerçek reader bağlantısı gerçek donanımda denenmedi.

**Testler**
- `Revizyon41KurulumTests` (18), `Revizyon41StorageTests` (2).
- Tanılama `--r41` (`--demo` OLMADAN, ayrı `--data-root` ile).

## 2026-12-06 — Sürüm 0.9.7: Revizyon 39 — YBT program simgesi

Kullanıcı isteği: mavi-beyaz koşucu ve kronometre görseli YBT'nin resmi program simgesi olsun; görsel değiştirilmesin.

**Kaynak görsel**
- İki dosya incelendi:
  - `Masaüstü\ybt-simge.png` (282 × 281): kenarı kesik bir ekran görüntüsü; solda ve üstte 2 piksellik beyaz şerit var, sağ kenar eksik.
  - `İndirilenler\YBT.ico` içindeki 256 × 256 kare: aynı tasarımın tam ve simetrik hâli.
- Ana kaynak olarak ikincisi alındı ve `src\Timing.Desktop\Assets\ybt-simge-256.png` olarak saklandı.
- Renk, şekil ve köşelere dokunulmadı; köşeler görseldeki gibi siyah ve opak.

**Yeni**
- `Assets\YBT.ico`: 16, 20, 24, 32, 40, 48, 64, 96, 128 ve 256 piksellik kareler, 32 bit.
  - 256 piksellik kare özgün görselin baytlarıyla aynı.
  - Küçük boyutlar yalnızca yüksek kaliteli küçültme.
  - Üretim betiği `tools\simge-olustur.ps1` (tekrar üretilebilir).
- EXE'ye gömüldü (`ApplicationIcon`). Masaüstü kısayolu, görev çubuğu, Başlat menüsü ve Dosya Gezgini simgeyi EXE'den alır.
- Bütün program pencerelerinin sol üst köşesinde bu simge var (`AppIcon.ApplyToAllWindows`; simgesi olmayan her pencereye atanır).
- Hakkında: Windows mesaj kutusu yerine programın kendi penceresi açılıyor. Solda 64 piksellik simge, sağda önceki metin (sürüm, revizyon, derleme tarihi).
- Sonraki sürümler için:
  - Simge proje dosyasında sabit.
  - Otomatik test özgün görselin özet değerini, ICO boyutlarını ve 256 piksellik karenin özgün görselle aynı olduğunu denetler.
- Kurulum dosyası: YBT kurulum gerektirmeyen tek EXE olarak dağıtılıyor, ayrı bir kurulum programı yok. Simge EXE'nin içinde.
- Arayüz renkleri, ana ekran düzeni ve diğer işlevler değişmedi. Ayarlardaki şirket logosu ayrı bir özellik, olduğu gibi kaldı.

**Testler**
- `Revizyon39SimgeTests` (3): özgün görsel değişmedi; ICO boyutları ve içerik; csproj ve pencere bağlantısı.
- Tanılama `--r39` (`--demo` ile): EXE kaynağındaki simge grubu ve boyutları; ana pencere, Hakkında, Spiker Ekranı ve Mesafe Düzenle pencerelerinin simgesi; Hakkında'daki görsel.

## 2026-12-06 — Sürüm 0.9.6: Revizyon 38 — Program sürüm numarası

Kullanıcı isteği: ana ekranda logonun yanında küçük, gri sürüm numarası; Hakkında'da sürüm, revizyon ve derleme tarihi; hata raporlarında sürüm.

**Sürüm numaralandırma**
- Önceki düzen korundu: 0.x.y, her revizyonda son hane +1, .9'dan sonra orta hane +1 (0.8.9 → 0.9.0). Bu revizyon 0.9.6.
- İstekteki "v0.9.38" örneği revizyon numarasını sürüme koyuyor; önceki düzene uymadığı için kullanılmadı. Revizyon numarası ayrı gösterilir.

**Yeni**
- Ana ekran: logonun yanında küçük gri etiket ("YBT v0.9.6"). Üzerine gelince tam bilgi (revizyon, derleme tarihi).
- Sürüm hiçbir ekranda sabit metin olarak yazılmaz. Değerler çalışan EXE'nin kendi bilgilerinden okunur (`Timing.App.ProgramVersion`):
  - sürüm = `Timing.Desktop.csproj` → `<Version>`, Windows dosya özelliklerindeki "Ürün sürümü" (0.9.6) ve "Dosya sürümü" (0.9.6.0) ile aynı;
  - ürün sürümüne artık "+commit" eki eklenmez (`IncludeSourceRevisionInInformationalVersion=false`);
  - revizyon = csproj → `<YbtRevision>`;
  - derleme tarihi = derleme anında EXE'ye yazılır.
- Hakkında: sürüm, dosya sürümü, revizyon, derleme tarihi. Derleme tarihi önceden EXE dosyasının değiştirilme tarihinden okunuyordu; kopyalanınca değişebiliyordu.
- Hata raporları:
  - günlükteki her HATA satırı "Program: YBT v0.9.6 (Revizyon 38, derleme …)" içerir (ekrandaki olay listesi değişmedi);
  - açılış satırı "Uygulama başladı (v0.9.6). Program: …";
  - beklenmeyen hata penceresi ve YBT Kontrol raporu sürümü yazar.
- Her revizyonda yapılacak: csproj'da `<Version>` ve `<YbtRevision>` birlikte güncellenir. Otomatik test, CHANGELOG'un en üst kaydıyla ve numaralandırma düzeniyle uyumu denetler.

**Testler**
- `Revizyon38SurumTests` (6): sürüm / revizyon / derleme tarihi okuma, eksik bilgi uydurulmaz, csproj ayarları, kaynak kodda sabit sürüm metni yok, CHANGELOG ve numaralandırma düzeni uyumu.
- `Revizyon38LogTests` (2): hata satırında sürüm, bilgi / uyarı satırları ve ekrandaki kayıt değişmez.
- Tanılama `--r38` (`--demo` ile): etiket = Windows dosya özellikleri, Hakkında, hata kaydı, YBT Kontrol raporu.

## 2026-12-06 — Sürüm 0.9.5: Revizyon 36 — Start Geçiş Penceresi (Start Window Time)

Kullanıcı isteği: eski programdaki Start Window Time özelliği; genel varsayılan, mesafeye özel süre, yarış sürerken değişiklik.

**Önceki durum**
- Motor start halısı okumasını resmi starttan sonra sabit 1 saat içinde kabul ediyordu (kodda sabit; ayarlanamıyordu).

**Yeni**
- Ayarlar → Genel:
  - "Start Geçiş Penceresi — yeni yarışlar için varsayılan (dd:ss)", varsayılan 15:00.
  - "Start Geçiş Penceresi — bu yarış": açık yarışın genel değeri, YBT.db'de saklanır.
- Mesafe Düzenle: "START GEÇİŞ PENCERESİ" seçimi.
  - "Genel ayar" ya da "Mesafeye özel" + süre (dakika:saniye). Örnek: 5K 30:00, 10K 25:00, maraton 10:00.
  - Parkur uzunluğundan türetilmez, sabit süre yok.
  - Bilgi satırı: etkin pencere, geçerli start sayısı, pencereden sonra start okuması olan sporcu sayısı.
- Kural (`RaceEngine.StartOf`):
  - Pencere her sporcunun yarış grubunun kendi resmi startından işler.
  - Yarıştan önce biten okuma start değildir (2 sn saat toleransı korunur).
  - Pencereden sonra başlayan okuma start sayılmaz; silinmez, ham kayıt olarak durur.
  - Geçerli start yoksa Mat Time boş kalır (sahte Mat Time yok); Gun Time resmi starttan.
  - Ayrı Start noktasında elle girilen / yetkili düzeltilmiş start pencereden bağımsız korunur.
- Ortak halı (Start ve Finish aynı reader) — yalnızca zamana bakılmaz:
  - Start yalnızca sporcunun resmi starttan sonraki İLK geçişi olabilir; ilk ara nokta geçişinden önce olmalıdır.
  - Ayrıca ya Min Lap Time dolmadan başlamış olmalı ya da sonrasında ara nokta geçişi bulunmalıdır.
  - Pencere açıkken gelen, ara nokta kanıtı olmayan ve Min Lap Time'dan sonraki tek geçiş finish'tir (start okuması kaçmış sporcunun finish'i start yapılmaz).
  - Halıdaki elle girilen geçiş de pencereye uyar.
- Yarış sürerken değişiklik:
  - Reader bağlıyken de yapılabilir; yalnızca sonuç hesabı ham geçişlerden yenilenir.
  - Sonuç: kaç sporcunun startı yeni bulundu / kayboldu / değişti — ekranda ve günlükte.
  - Ham okumalar ve elle düzeltmeler değişmez.
  - Kesinleşmiş sonuçta açık onay istenir; onaysız değişiklik reddedilir.
- Manuel Derece Girişi start doğrulaması mesafenin penceresini kullanır (önceden sabit 1 saat).
- Kalıcılık:
  - Genel varsayılan `ayarlar.json` → `StartWindowSeconds`.
  - Yarışın değeri YBT.db meta `start_window_seconds`.
  - Mesafeye özel değer `races.start_window_seconds` (şema 14; yalnızca sütun eklenir).
  - Ayrıca EventSettings.txt ve YBT-Event.json (kurtarma için).
- Mevcut yarışlar:
  - Değeri olmayan (önceki sürüm) yarış açılışta önceki kuralla aynı 60:00 alır; sonuçları değişmez.
  - Eski program klasöründen dönüştürmede de 60:00 (eski dosyalarda değer yok, uydurulmaz).
  - Ortak halı + ara nokta kanıtı kuralı Min Lap Time tanımlı ortak halı mesafelerinde geç startları kabul eder. C:\YBT'deki 7 yarışın kopyasında bu kuralla değişen sporcu: 0.
- Uyarı: eski programdan gelen, Min Lap Time'ı olmayan ortak halı mesafesinde Mesafe Düzenle uyarır. Pencere uzatılırsa start okuması kaçmış sporcunun finish okuması start sayılabilir; Min Lap Time girilmelidir.

**Testler**
- `Revizyon36StartPenceresiTests` (9): dakika:saniye doğrulaması; yeni yarışa genel ayar ve kalıcılık; önceki sürüm yarışı 60:00; yoğun 5K / 10K ve maraton kendi pencereleriyle; yarış öncesi okuma; farklı resmi startlı gruplar; ortak halıda pencere açıkken finish; ara nokta kanıtıyla geç start; yarış sürerken uzatma / kısaltma (ham kayıt ve elle düzeltme korunur, Mat Time); kesinleşmiş sonuçta onay; manuel start doğrulaması.
- `Revizyon36GercekYarisTests`: C:\YBT'deki 7 yarışın geçici kopyasında pencere 6 saate uzatılınca hiçbir sporcu startını kaybetmez, 1 dakikaya kısaltılınca ham kayıt / manuel kayıt değişmez, eski değere dönünce startlar aynı.
- Tanılama `--r36` (`--demo` ile): Mesafe Düzenle ve Ayarlar gerçek pencereleriyle — 16 [OK].

## 2026-12-06 — Sürüm 0.9.4: Revizyon 37 — Dışa Aktar ekranı mesafe ve kategori seçim hatası

Kullanıcı bildirimi: Dışa Aktar ekranında Mesafe ve Kategori kutuları tıklanamıyor; tek mesafe + tek kategori aktarılamıyor. (Revizyon 36 numarası kullanıcı tarafından atlandı.)

**Kök neden**
- `ExportDialog` Mesafe kutusunu yalnızca kapsam "Mesafe", Kategori kutusunu yalnızca kapsam "Kategori" iken etkinleştiriyordu (`IsEnabled = Scope == …`). Varsayılan kapsam "Tüm yarış sonuçları" olduğundan ikisi de kapalıydı.
- Kapsam tek seçimliydi: mesafe ve kategori aynı anda seçilemiyordu.
- Kategori listesi yarışın tamamından geliyordu; seçilen mesafeye göre değişmiyordu.

**Düzeltme**
- Mesafe ve Kategori her kapsamda etkin, birbirinden bağımsız süzgeçler (`ExportRequest.RaceId` + `Category`; motor `ResultExport.SelectAthletes`).
  - Mesafe: "Tüm mesafeler" + yarışın mesafeleri.
  - Kategori: "Tüm kategoriler" + seçilen mesafedeki gerçek yaş kategorileri (`ResultExport.CategoriesOf`); mesafe değişince liste yenilenir, önceki seçim yeni listede yoksa "Tüm kategoriler"e döner.
  - Kategori = sporcunun yaş kategorisi alanı; cinsiyet ayrı alandır, karıştırılmaz.
- "Hangi sonuçlar aktarılsın?" artık yalnızca: Tüm sonuçlar / Sadece finish yapan sporcular / Mevcut filtrelenmiş liste; mesafe ve kategori süzgeçleri bunlarla birlikte uygulanır.
- Kapsam satırı ve "Aktarılacak sporcu" sayısı seçim değişince hemen yenilenir (ör. "Kapsam: 15.5K / FEMALE · Aktarılacak sporcu: N"). Sayı, dosyaya yazılacak sporcu listesinin kendisinden hesaplanır; boş seçimde aktarım başlamaz.
- Excel ve PDF korunur; PDF sayfa yönü ve logo notu yalnızca PDF seçiliyken görünür.
- Asistanın ve eski kodun kullandığı eski Mesafe / Kategori kapsamları aynı sonucu verir.
- Ham okumalar, sonuç hesabı ve dosya biçimleri değişmedi.

**Testler**
- `Revizyon37DisaAktarTests` (5): tüm sonuçlar, yalnızca mesafe, yalnızca kategori, mesafe + kategori (Excel'deki göğüs numaraları seçimle birebir), mesafeye göre kategori listesi (cinsiyet değeri yok), finish yapanlar ve filtrelenmiş liste süzgeçlerle, eski kapsamlar, PDF dikey / yatay sayı = seçim.
- Tanılama `--r37` (`--demo` ile): pencere açılır, kutular varsayılan kapsamda etkin, listeler, canlı sayı, Excel / PDF yazılan sayı, PDF yönü görünürlüğü — 16 [OK].
- Sürüm derlemesi 585 / 585 (C:\YBT yarışlarının geçici kopyası dahil). `dist\YBT-0.9.4.exe`.

 — Toplu Derece Hesaplama otomatik analiz ve aksiyon hatası

Kullanıcı bildirimi: Toplu Derece Hesaplama'da Marathon + 10K seçilince hiçbir sonuç gelmiyor, tüm sekmeler 0.

**Kök neden**
- Önizleme, ödül kuralı tanımlı değilse (yeni ve eski yarışların hepsinde başlangıçta tanımsız) sporcuları hiç incelemeden BOŞ bir önizleme döndürüyordu.
- Engel metni pencerenin altında küçük ve sönük bir satırdaydı.
- Analiz yalnızca "Önizle" düğmesine basılınca yapılıyordu.
- Sonuç: kullanıcı mesafe / nokta seçince ekran boş kalıyor, sayaçlar 0 görünüyordu. Gerçek yarışta veriler ve hesaplama doğruydu; ekrana gelmeyen analizdi.

**Düzeltme**
- Analiz ile uygulama ayrıldı (`BatchEstimator.Analyze`).
  - Mesafe ve nokta geçerliyse ödül kuralı, hesaplama nedeni, göğüs no aralığı ve kesinleşmiş sonuç durumundan bağımsız olarak tüm sporcular sınıflandırılır.
  - Ödül kuralı tanımsızlığı, salt okunurluk, korumanın yetkilisiz kapatılması ve kesinleşmiş sonuç yalnızca **uygulama engeli** olur.
  - Geçersiz seçim (Start / Finish, parkurda olmayan nokta, eksik arıza aralığı) ve teknik hata ayrı **analiz hatası** olarak gösterilir; teknik hata günlüğe yazılır. Hiçbir durumda sessizce boş sonuç verilmez.
- Analiz kendiliğinden başlar: mesafe / nokta seçilince, göğüs no ya da arıza aralığı değişince ve koruma seçeneği değişince (kısa gecikmeyle, arka planda, ilerleme göstergesiyle). "Önizle" düğmesi "Yeniden analiz et" oldu.
- Analiz yalnızca okur; onay olmadan hiçbir şey yazılmaz.
- Göğüs no aralığı varsayılan boş = mesafedeki tüm sporcular; sabit aralık yok. Yalnızca başlangıç ya da yalnızca bitiş de girilebilir.
- Hesaplama nedeni analizi engellemez; yalnızca "Onayla ve Uygula"da zorunludur ("N tahmin uygulanmaya hazır. Uygulamak için hesaplama nedenini yazın.").
- Ödül kuralı tanımsızken:
  - analiz yapılır;
  - pencerenin üstünde turuncu uyarı şeridi ve "Ödül Kurallarını tanımla…" düğmesi çıkar;
  - kayıt engellenir;
  - ödül adayları sekmesi kuralların tanımsız olduğunu yazar.
  - Kurallar tanımlanınca analiz yenilenir.
- Canlı özet sayaçları (her sporcu tek grupta):
  - Mesafedeki sporcu;
  - Geçişi mevcut (manuel dahil);
  - Tahmini geçişi mevcut (varsa);
  - Geçişi eksik;
  - Hesaplanabilir;
  - Ödül koruması nedeniyle hariç;
  - Hesaplanamayan;
  - Henüz değerlendirilemeyen.
- "Hesaplanacak" sekmesi sütunları: göğüs no, ad soyad, önceki nokta, önceki gerçek geçiş, tahmini geçiş, tahmini Gun, tahmini Mat, sonraki nokta, sonraki gerçek geçiş.
- Boş sekmede her zaman neden yazılır:
  - eksik geçiş yok (varsa mevcut tahmin sayısıyla);
  - göğüs no aralığında sporcu yok;
  - mesafede kayıtlı sporcu yok;
  - yarış verileri henüz işlenmemiş;
  - metre bilgileri eksik;
  - önceki / sonraki gerçek geçiş eksik;
  - tümü ödül koruması nedeniyle hariç;
  - analiz hatası / teknik hata.
- "Önceki gerçek geçiş yok" nedeni artık start matının da okunmadığını ve resmi startın sporcunun ölçümü sayılmadığını açıkça söyler.
- Uygulama Revizyon 34'teki gibi: onay anında gerçek okumalar ve ödül adayları yeniden denetlenir, geçerli geçişin üzerine yazılmaz, tahmin gerçek okuma olarak saklanmaz, tek işlem grubu olarak geri alınır.

**Gerçek yarış denetimi (yalnızca geçici kopyada)**
- C:\YBT altındaki YBT.db içeren yarışların tüm mesafe / ara noktaları analiz edildi.
- Hesaplanabilir eksiği olan her noktada sırasıyla denendi: kural tanımsız → engellendi; neden boş → engellendi; eşleşmeyen aralık → neden yazıldı; uygulandı → geri alındı.
- Özgün yarış klasörlerine yazılmadı.

**Canlı Geçişler: mükerrer finiş satırı düzeltildi** (sürüm derlemesinde ortaya çıkan, eskiden beri var olan aralıklı hata)
- Kök neden:
  - Finish'te önce geç zamanlı okuma işlenip geçerli finiş satırı gösterildikten sonra, aynı sporcunun birkaç saniye erken okuması sırasız gelebiliyor (ör. ikinci Finish reader'ı).
  - Bu okuma aynı geçişle birleşip resmi finiş zamanını doğru şekilde öne çekiyordu.
  - Ama Canlı Geçişler aynı sporcu için İKİNCİ bir geçerli finiş satırı ekliyordu.
- Sonuç tablosu ve dereceler etkilenmiyordu.
- Artık düzeltilmiş finiş satırı eskisinin yerine geçer (`LivePass.Supersedes`); sporcu başına tek finiş satırı kalır ve süre sonuç motoruyla aynıdır. Ham okumalar değişmez.

**Teknik**
- `derle.ps1` test sonuçlarını ayrıntılı kaydeder (`%LOCALAPPDATA%\YBT\test-sonuclari`, trx); başarısız testin iletisini ve yığın izini yazar.
- `BatchPreview`: `AnalysisError` / `ApplyBlocker` (`Blocker` ikisinin birleşimi, Revizyon 34 uyumlu), `Total`, `Passed`, `PassedManual`, `AlreadyEstimated`, `Pending`, `WithAnyPass`, `EmptyReason`, `RulesMissing`, `ReasonMissing`.
- `BatchEstimateWindow` yeniden yazıldı (otomatik analiz, uyarı şeridi, sayaçlar, sekme boş durum metinleri).
- `derle.ps1` `YBT_R35_REAL` değişkenini C:\YBT'deki YBT.db içeren yarışlarla kendiliğinden doldurur.
- Tanılama `--r35` (`--demo` ile).

## 2026-12-04 — Sürüm 0.9.2: Revizyon 34 — Manuel Derece Girişi, Toplu Derece Hesaplama ve Ödül Sıralaması Koruması

Kullanıcı isteği: eksik ara geçişlerin sporcunun kendi parkuru üzerinde satır satır elle girilmesi; reader arızasında eksik ara geçişlerin toplu hesaplanması; ödül alabilecek sporcuların toplu tahminden korunması. Ham okumalar hiçbir adımda silinmez ya da değiştirilmez.

**Menü**
- Araç çubuğundaki **Manuel Zaman** iki seçenek açar: **Manuel Derece Girişi** ve **Toplu Derece Hesaplama**.
- Sonuç tablosu sağ tık menüsü ve Sporcu Detayı'ndaki "Manuel zaman" da yeni Manuel Derece Girişi penceresini açar (seçili göğüs no ile). Eski tek noktalı manuel zaman penceresi kaldırıldı.

**Manuel Derece Girişi**
- Göğüs no + Enter: göğüs no, ad soyad, mesafe, ülke, cinsiyet, yaş kategorisi, Gun / Mat Time, genel / cinsiyet / kategori sırası ve durum.
- Sporcunun KENDİ parkurundaki tüm noktalar satır satır (açılır liste yok): kontrol noktası, geçiş saati, geçiş derecesi, veri durumu (Gerçek / Manuel / Düzeltilmiş / Tahmini / Eksik).
  - Birden çok Finish noktalı yarışta mesafenin kendi Finish'i; başka mesafenin noktası gösterilmez ve girilemez.
- Eksik satıra mutlak geçiş saati ya da geçiş derecesi girilir. Derece referansı açıkça seçilir: Gun (resmi start) / Mat (start matı); ikisi karıştırılmaz.
- Birden çok eksik satır aynı pencerede doldurulur ve tek işlem olarak kaydedilir; sonuçlar hemen yeniden hesaplanır.
- Doğrulama:
  - Hata (kayıt engellenir, sonuca işlenmez): önceki noktadan erken, sonraki noktadan geç, geçersiz saat / derece, negatif derece (resmi starttan önce), start matı resmi startla uyumsuz, Min Lap Time altında Finish, resmi start yok.
  - Uyarı (ayrıca onay kutusuyla kaydedilir): olağan dışı etap süresi (sporcunun çevredeki ortalama hızının 2 katı / yarısı dışında).
- İşlem nedeni zorunlu; veri kaynağı (kamera, yedek reader, görevli formu…) kaydedilir.
- Gerçek reader ölçümü kilitlidir. "Düzelt…" ile yalnızca işlem nedeni + onaylayan yetkilinin adı + onay kutusuyla düzeltilir. Ham okuma silinmez / değişmez; sonuç düzeltilmiş zamanı kullanır, geri alınınca ham ölçüm yeniden geçerlidir.
- Ortak Start / Finish halısında tek noktanın düzeltilmesi desteklenmez (açıkça reddedilir).
- "Bu sporcunun son işlemini geri al": işlem iptal edilir, kayıt silinmez.

**Toplu Derece Hesaplama**
- Alanlar: mesafe, kontrol noktası (yalnızca mesafenin parkurundaki ara noktalar), isteğe bağlı göğüs no aralığı, arıza başlangıç / bitiş, hesaplama nedeni (zorunlu).
- Eksik sporcular kendiliğinden bulunur: noktada gerçek / onaylı manuel geçişi ve etkin tahmini olmayan, sonraki bir noktadan geçmiş sporcular.
- Yöntem Revizyon 26 doğrusal interpolasyonu: sporcunun kendi parkurundaki önceki ve sonraki GERÇEK ölçümü ve metreleri.
  - Önceki ya da sonraki gerçek ölçüm, metre bilgisi yoksa ya da tahmin arıza aralığının dışındaysa derece üretilmez ("hesaplanamayan").
  - Start ve Finish tahmin edilmez. Gerçek, manuel ya da tahmini geçişin üzerine yazılmaz.
- Önizleme: eksik geçişi bulunan, hesaplanabilir, ödül koruması nedeniyle hariç, yetersiz veri nedeniyle hesaplanamayan ve oluşturulacak tahmin sayıları; üç sekmede satır satır liste.
- Önizleme hiçbir şey yazmaz. "Onayla ve Uygula"da güncel sonuçlar ve ödül adayları yeniden kontrol edilir; tahminler tek işlem grubu olarak yazılır ve tek seferde geri alınır.

**Ödül sıralaması koruması**
- Mesafe başına ödül kuralları ("Ödül Kuralları…"): genel, erkek, kadın, yaş kategorisi, yarış grubu ve yedek sıra sayısı. Sabit sayı yok; 0 = o klasmanda ödül yok. Boş bırakılan mesafenin kuralı tanımsız olur.
- Kural tanımlanmamış mesafede toplu hesaplama yapılmaz. Koruma varsayılan açıktır; kapatmak için onaylayan yetkilinin adı gerekir.
- Korunan (toplu tahmin yazılmayan) sporcular:
  - her klasmanda Gun Time ya da Mat Time ödül sırası (+ yedek) içindekiler ve sınırdaki süreyle eşit olanlar;
  - ödül sırası içinde parkuru eksik sporcu kadar sonraki sıralar (onlar düşerse ödüle girebilecekler);
  - henüz bitirmemiş ama son gerçek geçişi sınır süresinden kısa olanlar (klasmanda sınır kadar finiş yoksa koşan herkes).
- Ödül adayları listesi: göğüs no, ad soyad, mesafe, Gun / Mat, genel / cinsiyet / kategori sırası, eksik kontrol noktaları, koruma nedeni. Çift tıkla Manuel Derece Girişi'nde incelenir.
- DNS / DNF / DSQ verilmez; sporcu resmi sıralamadan çıkarılmaz.

**Veri ayrımı ve görünüm**
- Gerçek, manuel ve tahmini veri ayrı saklanır:
  - manuel geçiş `manual_times` + işlem bilgisi `manual_time_info` (kaynak, neden, giriş biçimi, referans, kaydeden, onaylayan, düzeltilen değer, onaylanan uyarılar);
  - tahmin `estimated_passes`;
  - ödül kuralları `award_rules`.
- Geçiş Süreleri renkleri: gerçek beyaz, manuel / düzeltilmiş mavi, tahmini turuncu "~", eksik `--:--:--`. İpucunda kaynak, neden, tarih ve onaylayan.
- Tahmin gerçek geçiş kanıtı değildir; Gun / Mat Time'a ve reader sayaçlarına girmez.
- Excel / PDF: manuel değer " (M)", tahmini ara süre "~" ile işaretlenir. Kullanılmışsa Excel'de "Veri türleri" sayfası ve PDF'te açıklama satırı eklenir. CSV / QuickExport değişmedi.

**Geç gelen gerçek veri, kesinleşmiş sonuç, geri alma**
- Sonradan gelen ReaderData / canlı okuma kendiliğinden işlenir; gerçek veri tahminin yerini alır (tahmin geçmişte "gerçek veriyle değiştirildi" olarak kalır).
- Manuel geçişin noktasına farklı zamanlı gerçek okuma gelirse kullanıcıya bildirilir; hiçbir kayıt silinmez.
- Kesinleşmiş sonuçta manuel giriş / düzeltme yetkili onayı ister; toplu tahmin uygulanmaz.
- Geri alma kayıtları silmez ("geri alındı" / iptal) ve sonradan gelen gerçek veriyi etkilemez. Her şey YBT.db'de kalır, yeniden açılışta korunur.

**YBT Asistan**
- "10K mesafesinde CP2 verileri eksik. Önceki ve sonraki noktalara göre hesapla ama ödül alabilecek sporculara dokunma." gibi komutlar aynı motoru, ödül korumasını ve önizleme / onay akışını kullanır (internetsiz). Asistan korumayı kapatamaz.

**Teknik**
- Yarış dosyası şema 13 (12'den kendiliğinden yükseltilir; eski manuel zamanlar korunur). Manuel geçiş ve bilgisi tetikleyicilerle silinemez, bilgisi değiştirilemez.
- `RaceEngine.SetOverride` (yalnızca sonuç hesabındaki düzeltme; ham geçiş değişmez), `AthleteResult.CourseManual`, `Timing.Racing.ManualPassValidator`, `Timing.App.Manual` (`AwardGuard`, `BatchEstimator`), `EventRuntime.Revision34.cs`.
- Pencereler: `ManualEntryWindow`, `BatchEstimateWindow`, `AwardRulesDialog`.
- Tanılama `--r34` (`--demo` ile).
- Revizyon 26 asistan testleri ve `--r26` tanılaması ödül kuralı (0) tanımlayacak şekilde güncellendi (tanımsız kuralda toplu tahmin artık bilerek engelleniyor).

## 2026-12-04 — Sürüm 0.9.1: Revizyon 33 — Canlı Spiker Ekranı

Kullanıcı isteği: spiker için son geçen sporcuları büyük ve uzaktan okunur gösteren, ana ekrandan bağımsız, ikinci monitöre taşınabilir canlı ekran. Yalnızca görüntüleme; sporcu kayıtları, ham okumalar ve resmi sonuçlar değişmez.

**Ekran**
- Sol menüde mikrofon simgeli **Spiker Ekranı**.
  - Her seçim yeni ve bağımsız bir pencere açar (sahipsiz, görev çubuğunda, yeniden boyutlandırılabilir, ikinci monitöre taşınabilir). Ana ekran aynı anda kullanılır.
  - Birden çok pencere farklı süzgeçlerle aynı anda çalışabilir.
- Son 10 geçerli geçiş büyük kutucuklarda (2 sütun × 5 satır). Yazılar pencere boyutuna göre ölçeklenir; A− / A+ ile ×0,6–×2.
  - Kutucukta: göğüs no (turuncu), ad soyad (beyaz), mesafe, ülke, cinsiyet, yaş kategorisi, kulüp / takım (başlangıç listesinde varsa), büyük süre (yeşil) ve küçük ikinci süre.
  - Finişte ayrıca geçici genel ve kategori sırası ("geçici"; sonuçlar kesinleşince yazılmaz).
  - Kontrol noktası süzgecinde nokta adı, geçiş saati ve o noktanın süresi gösterilir (Finish süresi değil).
- En yeni geçiş sol üstte ve turuncu çerçeveli; öncekiler sırayla kayar. Sıra gerçek geçiş zamanına göredir (reader'ın ilk görülme zamanı), Mat Time'a göre değil.
- Süre: varsayılan Mat Time büyük, Gun Time küçük; "Büyük süre" düğmesiyle Gun Time büyük.
  - Seçilen süre hesaplanmamışsa diğer süre kendi etiketiyle gösterilir; ikisi de yoksa "—". Sahte zaman üretilmez (ör. start matı yoksa Mat Time boş).
- Seçili temadan bağımsız olarak koyu antrasit zemin, turuncu vurgu, ince kenarlıklar.

**Süzgeçler ve kontroller**
- **Mesafe:** Tüm mesafeler / tanımlı her mesafe.
- **Nokta:** Tüm Finish noktaları (varsayılan) / belirli bir Finish noktası (Revizyon 31: ayrı yerdeki 15K / 21K Finish) / kontrol noktaları.
  - Kontrol noktası yalnızca parkurunda o nokta ara nokta olan sporcular için listelenir (Revizyon 32 kuralı). Başka mesafenin Finish'i bu mesafede ara nokta olarak seçilebilir.
- **Durdur / Devam:**
  - Durdurulunca ekran sabit kalır. Okuma kaydı ve zamanlama sürer, yeni geçişler kaybolmaz; rozet "N yeni geçiş" gösterir.
  - Devam son 10'a döner.
- **Önceki / Sonraki:** geçmiş inceleme (10'arlı sayfalar), "Son 10 (canlı)" ile canlıya dönüş.
- **Tam ekran:** F11 / düğme; Esc ile çıkış.
- **Göğüs no arama:** geçmiş dahil; bilinmeyen numara bildirilir, bitirmemiş sporcuda süre gösterilmez.

**Canlı ile geçmiş ayrımı (kök kural)**
- Canlı geçiş yalnızca bağlı bir reader'dan bağlantı üzerinden gelen ve bir sporcuya eşleşen okumadan doğar. Bunun için yeni olay `EventRuntime.LiveTagApplied` eklendi. Okuma kaydedilip motora işlendikten sonra çağrılır; dinleyici yalnızca kuyruğa ekler; dinleyici hatası okuma akışını durdurmaz.
- Şunlar canlı akışa **düşmez**: sonradan içe aktarılan dosyalar (Çevrimdışı Dosya / USB, ReaderData klasörü, FSLS klasörü), açılışta yeniden kurulan geçmiş ve elle zaman girişi.
- Pencere açıldığında var olan tüm geçişler "bilinen" sayılır. Geçmiş bir yarış açılınca binlerce sporcu yeni görünmez; bunlar Önceki / arama ile geçmiş incelemede görülür.
- **Mükerrer yok:**
  - Aynı geçişin tekrar okumaları (motorun tag cooldown ile birleştirdiği geçiş) yeni kutucuk üretmez.
  - Finişte sporcu başına tek kayıt; aynı halıdan yeniden geçiş yeni finiş sayılmaz.
- **Finiş kuralı:** yalnızca sonuç motorunun geçerli saydığı finiş gösterilir.
  - Sonuç henüz hesaplanmadıysa bir sonraki turda bakılır.
  - Resmi start sonradan verilirse finiş o zaman gelir.
  - Finiş sonradan geçersiz olursa (ör. DSQ) kutucukta süre yerine durum yazılır.

**Teknik**
- `Timing.App.Speaker.SpeakerFeed` arayüzden bağımsız akış modelidir (yalnızca okur). `SpeakerSubscription` onu yarışa bağlar.
  - Okumalar kuyruktan pencere zamanlayıcısında (250 ms) işlenir; reader akışını bekletmez.
  - Simülasyonda iki pencere için ölçülen güncelleme turu yaklaşık 1 ms.
- `RaceEngine.GetLiveState`: geçişler, sonuç ve "hesap bekliyor" bilgisi tek kilit altında (yalnızca okur).
- Geliştirmede bulunan hata: aynı geçişin okumaları karışık sırayla gelirse (ör. aynı noktada iki reader) kayıt ilk işlenen okumanın zamanında kalıyordu. Kayıt artık geçişin ilk görülme zamanına taşınır (regresyon testi).

**Testler**
- Yeni `Revizyon33SpikerTests` (14 test, sentetik):
  - açılıştaki geçmiş;
  - içe aktarılan dosya;
  - tekrar okuma ve yeniden geçiş;
  - geliş sırası ≠ geçiş sırası;
  - 400 sporcu × 5 okuma karışık sırayla;
  - iki Finish noktası ve kontrol noktası süzgeçleri;
  - durdurma sayacı;
  - hesaplanmamış sonuç ve sonradan verilen resmi start;
  - start matı yoksa Mat Time;
  - DSQ;
  - yalnızca okuma;
  - göğüs no arama;
  - karışık sıralı okuma regresyonu;
  - gerçek TCP reader + Çevrimdışı Dosya uçtan uca.
- Yeni tanılama `--r33` (`--demo` ile, EXE içinde):
  - bağımsız pencere;
  - canlı finişler (mükerrersiz, sıralı, turuncu en yeni);
  - ikinci pencerede bağımsız kontrol noktası süzgeci;
  - durdur / devam sayacı;
  - geçmiş;
  - arama;
  - Gun / Mat;
  - yazı boyutu;
  - tam ekran;
  - yalnızca görüntüleme;
  - çevrimdışı dosyanın canlı akışa düşmemesi;
  - güncelleme süresi.
- İkinci monitör (iki ekranlı bilgisayarda, Windows API ile): spiker penceresi ana pencerenin olmadığı monitöre taşındı, ana pencere kendi monitöründe kullanılabilir kaldı, tam ekran o monitörü tam kapladı.

## 2026-12-04 — Sürüm 0.9.0: Revizyon 32 — Mesafeye özel geçiş sürelerinin kalıcı olarak düzeltilmesi

Kullanıcı bildirimi: 5K parkurunda CP2 kullanılmadığı halde ara sürelerde CP2 için boş alan görünüyordu (Revizyon 27'de de bildirilmişti). Geçici görsel düzeltme değil, kök neden düzeltilsin. Her sporcu yalnızca kendi mesafesinin parkur noktalarını görsün; parkurda olmayan nokta sütun, boş alan, eksik nokta, uyarı ya da tahmin olarak görünmesin; parkurda tanımlı ama geçilmemiş nokta `--:--:--` olsun.

**Kök neden (iki parça)**
1. Sonuç modelindeki resmi ara süreler (`Splits`) organizasyonun TÜM ara noktalarına göre diziliydi (parkurda olmayan nokta hep boş). Sporcu Detayı "ARA SÜRELER", Excel, PDF ve CSV çıktıları bu genel listeyi dolaşıyordu. Bu yüzden 5K sporcusuna CP2 alanı açılıyordu. Ana tablodaki Geçiş Süreleri (Revizyon 17 / 27) zaten parkura göreydi.
2. Parkuru hiç kaydedilmemiş (varsayılan kurallı) mesafe, Reader Yönetimi → Kontrol Noktaları'ndan eklenen yeni noktayı kendiliğinden parkuruna alıyordu. Bu, organizasyonun noktalarının mesafelere sızmasıdır. Mesafe Düzenle yolu Revizyon 16'dan beri bunu önlüyordu; Reader Yönetimi yolu önlemiyordu.

**Motor**
- `AthleteResult.CourseSplits`: resmi ara süreler (resmi starttan, gösterim ayarından bağımsız) sporcunun KENDİ parkur düzeninde (`CoursePasses` ile aynı sıra ve uzunluk; Finish = Gun Time).
- `RaceEngine.GetCourseSlots(raceId)`: mesafenin kendi noktaları ve parkurdaki rolü (Start / TP / Finish). Rol noktanın türünden değil yerinden gelir: Revizyon 31'deki "başka mesafenin Finish'i bu mesafede TP" doğru sayılır.
- Genel `Splits` / `Engine.Checkpoints` yalnızca motorun iç dizini olarak kaldı; görünüm ve çıktılarda kullanılmıyor. Arayüz modelindeki genel `Checkpoints` listesi kaldırıldı.
- Yeni nokta eklenince ya da noktanın türü / km'si / sırası değişince, parkuru hiç kaydedilmemiş mesafelerin o anki parkuru önce sabitlenir. Böylece nokta diğer mesafelere kendiliğinden girmez (`SavePoint` → `FreezeDefaultCourses`).

**Aynı kuralı kullanan yerler**
- **Sporcu Detayı:** ARA SÜRELER = sporcunun parkur noktaları ve ana tablodaki Geçiş Süreleri değerleri. Geçilmemiş nokta `--:--:--`; tahmini geçiş turuncu `~`.
- **Excel:** tek mesafe → tek sayfa (önceki gibi). Birden çok mesafe → mesafe başına bir sayfa; her sayfanın ara nokta sütunları yalnızca o mesafenin TP'leri. Çok sayfalı yazıcı: `Xlsx.Write(path, sheets)`.
- **PDF:** her mesafe kendi başlığı ve kendi sütun başlığıyla yazılır. Yatayda ara sütunlar yalnızca o mesafenin noktaları; sayfa taşınca "(devam)".
- **CSV** (sonuç ve seçili sporcular): her mesafe kendi başlık satırıyla, aralarında boş satır. Tek mesafede önceki biçim.
- **Uyarılar ve sıralama, YBT Asistan, Kontrol denetimi:** "Eksik Kontrol Noktaları", "eksik TP" ve kritik uyarı yalnızca parkurdaki TP rolündeki noktalar için. Tahmini geçiş zaten yalnızca noktayı parkurunda bulunduran mesafeye öneriliyordu; artık testle denetleniyor.
- **Değişmeyenler:** Gun / Mat Time, F.Lap ve Geçiş Süreleri hesabı (zaten parkura göreydi). Canlı Geçişler okuma listesidir (nokta sütunu yok). Mesafe kartları zaten mesafenin parkurunu gösteriyordu.
- QuickExport.csv eski programın dosya biçimidir (tek başlık satırı; karşılaştırma ve eski program uyumu). Değerleri zaten parkura göre; biçimi değiştirilmedi.

**Eski yarışlar**
- İçe aktarma zaten her mesafenin EventData CheckPoints tanımını ayrı kaydediyordu; ReaderData noktalarını mesafelere eklemiyordu (testle denetlendi).
- Yeni denetim `AuditLegacyCourses`: her mesafenin parkuru özgün EventData tanımıyla karşılaştırılır (YBT Kontrol 7. aşama).
  - **Parkuru hiç kaydedilmemiş mesafe** (organizasyonun noktalarıyla kuruluyor): güvenli düzeltme olarak özgün tanıma göre kaydedilir (önce yedek; ham okuma değişmez). Özgün noktalardan biri yarışta yoksa nokta uydurulmaz; Problem olarak raporlanır.
  - **Kayıtlı parkur özgünden farklıysa:** kullanıcı düzenlemesi sayılır, değiştirilmez, bilgi olarak bildirilir.
- İşleme motoru sürümü 29 → 32: eski yarışlar açılışta bir kez denetlenir. Düzeltilecek bir şey yoksa yalnızca sürüm yazılır, yedek alınmaz.
- C:\YBT'deki dört eski yarışın kayıtlı parkurları özgün EventData ile aynı; aykırı nokta bulunmadı.

**Bulgu (hata değil)**
- Asya Etabı 5K'nın özgün EventData tanımında CP1 vardır (`Start#CP1#CP3#Finish`), ama sporcuların çok azı CP1'de okunmuş. Bu yüzden 5K sporcularının çoğunda CP1 `--:--:--` görünür. Bu doğru davranıştır: nokta mesafenin parkurunda tanımlı, geçiş yok.

**Testler**
- Yeni `Revizyon32ParkurTests` (sentetik):
  - 3 / 4 / 12 noktalı mesafeler tek tabloda;
  - tanımlı-geçilmemiş ve tanımsız nokta: eksik nokta, uyarı, asistan, tahmin, Kontrol;
  - TP eklemek ve nokta km'si değiştirmek diğer mesafeleri etkilemez (Reader Yönetimi yolu dahil);
  - Excel / PDF / CSV;
  - eski yarış aktarımı, hatalı parkurun güvenli düzeltilmesi, kullanıcı düzenlemesinin korunması.
- Yeni `--r32` tanılaması: Sporcu Detayı, Geçiş Süreleri, Excel / PDF.
- Gerçek yarış kopyası testleri (`YBT_R27_REAL`, `YBT_R29_REAL`) `CourseSplits` uzunluğunu ve kaydedilmemiş eski parkur kalmadığını da denetler.
- Uyarlanan testler (yeni kurala göre, gizlenmedi):
  - `Revizyon03RuntimeTests` Excel testi: "5 km" sütunu artık nokta mesafenin parkuruna eklenince çıkar. Önceden parkurda olmayan nokta da sütun oluyordu; bildirilen hata buydu.
  - `Revizyon31FinishTests` varsayılan parkur testi: yeni Finish eklenince parkur önce sabitlenir; Revizyon 31 kuralı ayrıca parkur kaydı silinerek denetlenir.

## 2026-12-04 — Sürüm 0.8.9: Revizyon 31 — Çoklu Finish noktası ve mesafe bazlı Finish ataması

Kullanıcı talebi: "Finish her zaman ana makinedeki tek noktadır" kuralı değişsin. Farklı mesafelerin Finish alanları farklı fiziksel yerlerde olabilsin; her mesafe kendi Finish ölçüm noktasını seçsin, varsayılan yine ana makinedeki ortak Finish olsun. Sporcunun geçerli finish'i yalnızca kendi mesafesinin Finish noktasından alınsın; yanlış Finish'teki ham okuma silinmesin, uyarı olarak görünsün.

**Finish noktaları**
- Reader Yönetimi → Kontrol Noktaları → Ekle: tür listesinde "FINISH (ayrı Finish ölçüm noktası)". Ad sabit kodlanmaz; var olan Finish ile aynı ad reddedilir. Her Finish noktasının kendi reader'ı, IP'si ve saha bilgisayarı olabilir.
- Ana Finish (sıradaki ilk Finish) ana makinedir; silinemez, türü değişmez. Diğer Finish noktaları ana makine sayılmaz: reader penceresinde bilgisayar adı / IP sorulur, çevrimdışı dosya içe aktarma listesinde görünür.
- Bir mesafede (Finish ya da TP olarak) kullanılan Finish noktası silinemez; kullanılmayan ek Finish noktası silinebilir. Mevcut bir nokta Finish yapılamaz, Finish türü değişmez (önceki kural).
- Kontrol Noktaları listesinde tür: "FINISH · Ana Makine (kilitli)" ya da "FINISH · <onu kullanan mesafeler>".

**Mesafe Düzenle**
- Yeni mesafe yine yalnızca ana Finish ile oluşur. Birden fazla Finish noktası varsa Finish satırında ölçüm noktası seçimi çıkar (ana Finish "(Ana Makine)" ile işaretli, varsayılan). Finish en altta kalır, km = mesafe uzunluğu, silinemez. Tek Finish varken pencere önceki gibi "Ana Makine" yazar.
- "+ TP Ekle": başka Finish noktası varsa menü — yeni ara nokta ya da "Finish noktası TP olarak" (ör. 10K'nın Finish alanı 21K için 10. km geçişi). Finish noktasının adı Mesafe Düzenle'den değiştirilmez.
- Parkurun ortasında yeni Finish noktası oluşturulamaz; aynı Finish noktası bir parkurda iki kez yer alamaz.

**Sonuç motoru**
- Mesafenin Finish'i parkurunun SON Finish türü noktasıdır. Gun / Mat Time, Geçiş Süreleri, finish sayaçları ve sıralar yalnızca bu noktadan; başka mesafenin Finish noktasındaki okuma bu sporcu için finish sayılmaz.
- Parkurun ortasındaki Finish noktası (başka mesafenin Finish'i) bu mesafede ara geçiştir: Geçiş Süreleri'nde ve nokta sayaçlarında görünür. Resmi `Splits` ve dışa aktarma sütunları değişmedi.
- Parkuru hiç kaydedilmemiş mesafenin Finish'i ana Finish'tir; ek Finish noktaları varsayılan parkura kendiliğinden eklenmez (--r31 tanılamasında bulunan hata düzeltildi, regresyon testi eklendi).

**Yanlış Finish uyarısı**
- Sporcunun kendi parkurunda olmayan bir Finish noktasındaki okuması: ham kayıt silinmez, sonuca girmez. YBT Kontrol 13. aşamada "Yanlış Finish noktasında okunan sporcu" uyarısı (sporcu / okuma sayısı, örnekler).

**Reader Yönetimi**
- Her Finish ölçüm noktası TEK satır: aynı noktanın reader, anten ve dosya kaynakları ayrı satır oluşturmaz; aynı Finish'i kullanan mesafeler ayrı satır oluşturmaz; gerçekten farklı Finish noktaları ayrı satır ve ayrı dashboard. Revizyon 25 kuralları korundu.

**Çevrimdışı ReaderData**
- USB ile kopyalanan saha bilgisayarı dosyasındaki satır nokta adını taşıyorsa (`ham;Finish 15K`) okuma o Finish noktasına kendiliğinden yazılır (dosya adına bakılmaz). Sporcu kendi mesafesinin Finish'i olmayan bir Finish noktasında okunmuşsa ve ad tüm parkurlarda TEK fiziksel Finish noktasıysa okuma o noktada saklanır (yanlış Finish uyarısı); ad belirsiz ya da tanımsızsa atanmaz, nokta oluşturulmaz. Aynı dosyanın kopyası mükerrer oluşturmaz.

**Eski yarışlar**
- Tek Finish'li yarışlar değişmez (C:\YBT'deki dört eski yarışın hepsinde son nokta adı "Finish"). Eski program EventData'sında mesafelerin son noktası farklı adlıysa her ad ayrı Finish ölçüm noktası olur (ilk ad ana Finish), not düşülür. Veritabanı şeması değişmedi (birden fazla Finish türü nokta zaten saklanabiliyordu); zorunlu yeniden kurma / içe aktarma yok. İşleme motoru sürümü artırılmadı: önceki sürümlerde birden fazla Finish noktası oluşamadığı için mevcut yarışlarda yeniden işlenecek bir şey yok.

**Bulunan ve düzeltilen hata**
- Eski yarış aktarımında TagMap tanınmayınca aktarım `NullReferenceException` ile duruyordu (Revizyon 29 kodu). Artık chip bağlanmaz, nedeni notlarda yazar, aktarım sürer. Regresyon testi eklendi.

## 2026-12-04 — Sürüm 0.8.8: Revizyon 29 — Kalıcı veri işleme motoru, otomatik hata tespiti ve veri kurtarma

Kullanıcı talebi: C:\YBT'ye kopyalanan maraton yarışında sporcu adları geldiği halde derece oluşmuyordu; Avrupa / Asya etaplarında da ReaderData sorunları vardı. Yalnızca bu yarışlar değil, ortak veri işleme motoru kalıcı olarak düzeltilsin; her açılışta bütünlük denetimi, güvenli otomatik kurtarma, mesaj kutuları yerine "YBT Kontrol" ekranı, eski sonuçlarla karşılaştırma, 9 yeni asistan komutu ve her EXE öncesi kalıcı regresyon testleri.

**Gerçek kök nedenler (gerçek yarış kopyalarında ölçüldü)**
- Maraton: TagMap'te 1 mükerrer chip + 1 çelişkili göğüs no vardı. Tag List onayı "hepsi ya da hiçbiri" olduğu için **hiç chip bağlanmadı** → 0 derece; aktarım yine de "Eksik: yok" diyordu.
- Maraton: bazı Finish satırları `ham:Finish;A:B:C` biçimindeydi (iki nokta ayırıcı + mesafe listesi); okunmuyordu / mesafe listesi eşleşmiyordu.
- Avrupa Etabı: TagMap başlıksızdı ("göğüs no, chip") → reddediliyordu (0 chip).
- Avrupa Etabı: yerel reader'ın adsız kayıt dosyaları (`Reader <IP> N.txt`, satırda nokta adı yok) hiçbir noktaya atanmıyordu.

**Ortak motor düzeltmeleri**
- Ham satır içerikle ayrılır (`ReaderLineSplit`): ham paketten sonraki ayırıcı `;`, `:`, `,` ya da sekme; mesafe alanı `:` / `|` ile liste (virgül ondalık sayılır). Boşluk ayırıcı sayılmaz.
- Mesafe listesi: listedeki bütün mesafeler yarışta varsa sporcunun kendi mesafesine göre yönlendirilir; biri yoksa atanamayan + neden.
- Aynı fiziksel nokta kuralı: satırdaki mesafe etiketi sporcunun mesafesi değilse ama nokta iki mesafede de aynı fiziksel noktaysa okuma o noktaya yazılır.
- Eski program TagMap'i içerikle tanınır (Num / Tag başlıklı ya da yalnızca eski yarış aktarımında başlıksız iki sütun: %95 satır geçerli chip + geçerli göğüs no). Etkileşimli Tag List ekranı başlıksız dosyayı hâlâ tahmin etmez (Revizyon 08 kararı).
- Eski yarışta Tag List KISMİ bağlanır: çakışmasız satırlar bağlanır, sorunlu göğüs numaralarına chip bağlanmaz (tahmin yok), Kontrol ekranında listelenir.
- Adsız kaynaklar ortak Start / Finish halısı için yalnızca İÇERİKLE doğrulanır: ham kopyalar çıkarılır; start okuması ilk TP'den önce, finish son TP'den sonra (TP yoksa: start tabancadan sonraki 20 dk içinde, ikinci okuma ≥ 5 dk sonra); sporcuların en az yarısında. Ara nokta kopyası olan kaynak (ör. seri port) ortak halı sayılmaz.
- Elle kayıt biçimi + nokta adı (`aa99…qq;35KM`) geçiş üretmez; "anlamı doğrulanmadı" nedeniyle atanamayan olarak saklanır.
- Aynı saniyede ikinci yedek "Yedek dosyası zaten var" hatasıyla işlemi durduruyordu → sıra ekli ad (`_2`, `_3`), üzerine yazılmaz.
- `EventRuntime.DisposeAsync` ikinci çağrıda hata vermez.

**Veri işleme motoru sürümü ve otomatik kurtarma**
- `processing_version` (29). Yarış açılırken sürüm eskiyse önce yedek alınır, sonra: TagMap bağlanır (eski yarış), adsız kaynaklar doğrulanır, eksik okunmuş / hiç okunmamış ReaderData dosyaları güncel okuyucuyla okunur (yalnızca yeni ham satır eklenir), atanamayanlar güncel kurallarla değerlendirilir, sonuçlar yeniden hesaplanır. Yeni yarışa güncel sürüm yazılır.
- Ham okumalar, elle düzeltmeler, mevcut chip bağlantıları değişmez; geçiş uydurulmaz; yarışı silip yeniden kurmak istenmez.
- Sonuçlar kesinleştirilmişse hiçbir şey değiştirilmez: düzeltmeler "onay bekliyor" olarak gösterilir, yalnızca onayla uygulanır.

**YBT Kontrol ekranı** (Veri → YBT Kontrol; yarış açılınca arka planda denetlenir, yalnızca dikkat gerekirse kendiliğinden açılır)
- 12 sayaç: toplam sporcu, eşleşen chip, toplam ham kayıt, başarıyla işlenen, mükerrer, atanamayan, bilinmeyen chip, Gun Time, Mat Time, Finish yapan, otomatik düzeltilen, çözülemeyen hata.
- 18 işleme aşamasının durumu; Detaylar listesinde her bulgunun aşaması, kaynak dosyası, ayrıntısı ve örnekleri.
- "Yeniden Denetle", "Güvenli Düzeltmeleri Uygula…" (önizleme + onay; önce yedek), "Raporu Dışa Aktar" (yarışın Export klasörüne metin), "Eski Program Sonuçlarıyla Karşılaştır".
- Denetim yalnızca okur. "KRİTİK" öz denetim: sporcular ve Finish okumaları varken 0 Gun Time → nedenleriyle hata.

**Eski sonuçlarla karşılaştırma** (QuickExport.csv): finişer sayısı, Gun / Mat Time, sıra, DQ / DNF / DNS, ara geçişler (±1 sn). Eski sonuç doğru kabul edilmez, farklar gizlenmez, YBT değerleri değiştirilmez.

**YBT Asistan — 9 yeni komut:** "Bu yarışın dereceleri neden gelmedi?", "Bütün yarış verilerini kontrol et.", "İşlenmeyen reader kayıtlarını bul.", "Eksik dereceleri yeniden hesapla.", "ReaderData dosyalarını tekrar değerlendir.", "Chip eşleştirmelerini kontrol et.", "Yarıştaki bütün veri hatalarını göster.", "Güvenli şekilde düzeltilebilen hataları düzelt.", "Eski program sonuçlarıyla YBT sonuçlarını karşılaştır." Düzeltme komutları önizlenir, onayla uygulanır.

**Kalıcı kurallar ve regresyon testleri**
- `docs/GELISTIRME_KURALLARI.md`: Revizyon 29 kuralları ve 14. bölüm (kök neden, regresyon testi, doğrulanmamış başarı bildirmeme) kalıcı belge.
- `derle.ps1`: EXE'den önce `C:\YBT` altındaki eski program yarışlarını bulur ve `Revizyon29GercekYarisTests` ile GEÇİCİ KOPYA üzerinde dener (kurtarma + sıfırdan aktarım). Test başarısızsa EXE üretilmez; yarış yoksa "DENETLENMEDİ" yazar.

## 2026-12-04 — Sürüm 0.8.7: Revizyon 26 — YBT Asistan ve eksik geçiş tahmini

Kullanıcı talebi:
- Sağ altta turuncu sohbet düğmesiyle açılan "YBT Asistan" paneli olsun; aktif yarışın verileriyle Türkçe komutlara yanıt versin.
- Kesinti nedeniyle okunmayan ara nokta (TP) geçişleri, önceki ve sonraki gerçek geçişlere göre metre oranıyla tahmin edilebilsin.
- Tahminler gerçek okumalardan ayrı tutulsun, önizlensin, onayla uygulansın, geri alınabilsin.

**YBT Asistan paneli**
- Ana pencerenin sağ altında turuncu yuvarlak düğme. Panel bağımsız penceredir: boyutlandırılır, simge durumuna küçültülür, kapatılır. Ana ekran kullanılmaya devam eder, reader okumaları durmaz (komutlar arka planda işlenir).
- Başlıkta aktif yarışın adı ve SİMÜLASYON / GERÇEK işareti; sohbet geçmişi; komut kutusu + Gönder (Enter); Geri Al.
- Değişiklik isteyen komutta önizleme kutusu: yarış, mesafe, nokta, etkilenecek sporcu sayısı, değişiklik türü, yöntem, hesaplanamayanlar ve nedenleri, örnek hesaplar. "Onayla ve Uygula" / "İptal".
- Sohbet ve işlem geçmişi yarışın kendi `YBT.db` dosyasında saklanır; yarış yeniden açılınca geri gelir.
- Asistan **yerel, kurallı bir komut motorudur**: internet ve yapay zekâ servisi gerekmez, veri dışarı gönderilmez, serbest metinden SQL ya da sistem komutu üretilmez. Tanımadığı isteğe "anlayamadım" der ve hiçbir işlem yapmaz; serbest sohbet yapmaz.

**Desteklenen komutlar** (yazım farkları, büyük / küçük harf ve Türkçe karakter farkları tolere edilir)
- "CP2 neden veri göndermiyor?" — noktanın reader / kaynakları, durum, mükerrersiz okuma, son geçiş, olası nedenler (doğrulanmamış olarak; elektrik kesintisi kesin olarak söylenmez).
- "CP2 noktasındaki eksik geçişleri bul." — sonraki noktalardan geçip bu noktada okunmayan sporcular.
- "CP2 eksik geçişlerini tahmin et" (isteğe bağlı "10K yarışındaki …" ve "09:30-10:15" kesinti aralığı) — önizleme, onayla uygulanır.
- "125 numaralı sporcunun bütün geçişlerini göster." — gerçek ve TAHMİNİ geçişler ayrı yazılır, ham okuma sayısı.
- "Start yapmadan Finish yapan sporcuları listele.", "10K yarışındaki eksik kontrol noktalarını bul.", "Son 5 dakikada kaç sporcu Finish yaptı?"
- "Reader bağlantılarını kontrol et." — yalnızca doğrulanmış bağlantı Online; dosya kaynakları bağlantısız; saat farkı uyarısı.
- "Mükerrer chip kayıtlarını bul." — aynı reader'da ve aynı noktanın farklı kaynaklarında tekrarlanan ham okumalar; birden fazla sporcuya verilmiş Chip ID. Hiçbir kayıt silinmez.
- "Yarış sonuçlarını Excel olarak dışa aktar." — önizleme; onayla yarışın Export klasörüne yazılır (resmi değerler; tahmin yazılmaz).
- "Yarıştaki bütün uyarıları kontrol et." — akıllı denetim (aşağıda).
- "Son yaptığın işlemi geri al."

**Eksik geçiş tahmini (interpolasyon)**
- Formül: Tahmini = Önceki + (Sonraki − Önceki) × (EksikM − ÖncekiM) / (SonrakiM − ÖncekiM). Örnek: CP1 5000 m 00:25:00, CP3 15000 m 01:20:00 → CP2 10000 m 00:52:30.
- Her sporcu için **kendi mesafesinin parkur metreleri** ve kendi gerçek geçişleri kullanılır. Önceki / sonraki, eksik noktaya en yakın gerçek geçişlerdir (Start da önceki olabilir).
- Tahmin üretilmez ("hesaplanamadı", nedeniyle raporlanır):
  - Start ya da Finish;
  - önceki ya da sonraki gerçek geçiş yok;
  - metre eksik;
  - metre ya da zaman sırası hatalı;
  - ilgili noktalardan birinde ölçülmüş saat farkı var;
  - tahmin bildirilen kesinti aralığının dışında.
- Yalnızca o noktadan sonra gerçek geçişi olan sporcular hesaplanır (koşmaya devam edenler ve başlamayanlar listeye girmez). Aynı ada sahip farklı mesafe noktaları ayrı ayrı, kendi metreleriyle hesaplanır.
- Hesap tam sayı (tick) aritmetiğiyle yapılır; aynı girdi her zaman aynı sonucu verir.

**Tahminlerin saklanması ve gösterimi**
- Ayrı tabloda saklanır (şema 12; `estimated_passes`): zaman, yöntem, önceki / sonraki nokta ve zaman, neden, oluşturma tarihi, onaylayan kullanıcı (Windows kullanıcı adı), işlem numarası, durum.
- Kayıtlar silinemez; değerleri değiştirilemez. Yalnızca durum değişir: etkin / gerçek veriyle değiştirildi / geri alındı.
- Tahmin **ham okuma değildir**. Reader sayaçlarına, Gun / Mat Time'a, F.Lap'a, sıralamaya ve parkur tamamlama kanıtına girmez; sonuç motoruna hiç verilmez.
- Geçiş Süreleri'nde turuncu ve "~" ile görünür (ör. `~02:52:56`), mesafenin hesap biçimiyle (Cumulative / Lap Time).
  - İpucunda: tahmini zaman, yöntem, önceki ve sonraki gerçek geçiş, neden, oluşturma tarihi, onaylayan.
- Uygulama tek veritabanı işlemindedir (hata olursa hiçbiri yazılmaz). Onay anında hesap yeniden yapılır: önizlemeden sonra gerçek verisi gelen sporcuya tahmin eklenmez. Aynı sporcu + nokta için ikinci etkin tahmin oluşmaz.
- Sonuçlar kesinleştirilmişse tahmin uygulanmaz.
- **Sonradan gerçek veri gelirse** (canlı okuma ya da ReaderData dosyası): tahmin "gerçek veriyle değiştirildi" olur ve geçmişte kalır. Ekranda gerçek değer görünür, durum çubuğunda ve panelde bildirim yapılır. Kontrol, etkin tahmin varken 5 saniyede bir yapılır.
- **Geri Al:** son geri alınmamış işlemin etkin tahminleri "geri alındı" olur. Sonradan gelen gerçek veri ve ham okumalar etkilenmez. Yeniden açılışta da geri alınabilir.

**Akıllı denetim (yalnızca okur, sonuç değiştirmez)**
- Veri gelmeyen nokta.
- Eksik geçiş yoğunluğu: sonraki noktadan geçenlerin %20'sinden fazlası bu noktada yok.
- Bağlı olmayan etkin canlı reader (yalnızca gerçek yarışta).
- Saat farkı (ölçülmüş) ve doğrulanmamış saat.
- Start okuması olmayan finişer.
- Finişerde eksik TP.
- Hatalı geçiş sırası (sonraki noktanın zamanı öncekinden erken).
- Olağan dışı etap (⚠ Min / Max Lap).
- Okunmayan kayıtlı chip.
- Bilinmeyen chip.
- Aynı Chip ID birden fazla sporcuda.
- Mükerrer ham okuma.
- Sporcunun kendi parkurunda olmayan noktadaki okuma (yanlış mesafe eşleştirmesi şüphesi).

Her bulgu "olası nedenler (doğrulanmadı)" ile birlikte verilir.

**Sınırlar (bilinçli)**
- Tahminler Excel / PDF / CSV dışa aktarmaya **yazılmaz**; dışa aktarma yalnızca resmi değerleri içerir. Tahminin resmi sonuçta kullanılması organizasyon kuralı ve kullanıcı kararı gerektirir. İstenirse işaretli ayrı sütun olarak eklenebilir.
- Tahmin yalnızca ana tablodaki Geçiş Süreleri'nde ve asistan yanıtlarında görünür. Sporcu Detayı ve Canlı Geçişler'de görünmez.
- Excel dosyası yazma geri alınmaz (dosya kullanıcı tarafından silinebilir).
- "Saati güvenilir değil" yalnızca ölçülmüş saat farkı (Drift) olan reader'lar için uygulanır. Doğrulanmamış saat raporda belirtilir ama tahmini engellemez.

**Teknik**
- `Timing.Racing.PassInterpolator`.
- `AthleteResult.CourseTimes`: Geçiş Süreleri düzeninde gerçek geçiş zamanları, yalnızca bilgi.
- `Timing.App.Assistant`: `AssistantParser`, `YbtAssistant`, `RaceAudit`. Erişim `EventRuntime.Assistant` üzerinden.
- `EventDatabase.Assistant.cs`: şema 12 — `assistant_operations`, `estimated_passes`, `assistant_messages`; silme / değer değiştirme tetikleyicileri.
- Masaüstü: `AssistantWindow`, `MainWindow.Revision26.cs` (düğme), `MainViewModel.Revision26.cs` (tahmin yükleme, gerçek veri kontrolü). `PassCell.Estimated`.
- Tanılama `--r26` (`--demo` ile).

## 2026-12-04 — Sürüm 0.8.6: Revizyon 27 — Mesafe bazlı Geçiş Süreleri ve Sıra sütunu

Kullanıcı talebi:
- Geçiş Süreleri her sporcunun kendi mesafesinin parkuruna göre oluşsun; başka mesafelerin noktaları görünmesin.
- Soldaki seçim kutuları kalksın, yerine aktif sıralamaya göre değişen bir "Sıra" sütunu gelsin.

**Geçiş Süreleri (mesafe bazlı)**
- Kayıtlı parkuru olan mesafelerde değişiklik yok: Geçiş Süreleri zaten yalnızca o mesafenin parkur noktalarındandır (Revizyon 16 / 17).
  - Kullanıcının gerçek yarışının kopyasında denetlendi: 10K (Start, CP1, CP2, Finish) ve 5K (Start, CP1, CP3, Finish). 5.350 sporcunun hepsinde dizi kendi parkur uzunluğunda.
- **Düzeltilen durum:** parkuru hiç kaydedilmemiş mesafe (simülasyon / demo yarışları, 0.7.6 öncesi dosyalar) yarışın TÜM noktalarını kullanıyordu. Örneğin 10K sporcusunda 15K … 40K da görünüyordu.
  - Artık böyle bir mesafede ara nokta yalnızca km değeri mesafe uzunluğundan küçükse parkura dahil.
  - Örnek: 10K → Start, 5K, Finish · Half Marathon → Start, 5K … 20K, Finish.
  - Start ve Finish her zaman dahil. Mesafe uzunluğu ya da noktanın km'si bilinmiyorsa (0) nokta eskisi gibi dahil edilir.
  - Kural motorda (`RaceEngine.InDefaultCourse`) ve mesafe kartı / Mesafe Düzenle görünümünde (`GetCourse`) aynıdır. Mesafe uzunluğu değişince yeniden kurulur.
- Başka mesafenin noktasındaki okuma sporcunun geçiş dizisini uzatmaz ve kısaltmaz. Eksik geçiş kendi yerinde `--:--:--`; sonraki değerler kaymaz.
- Resmi Gun Time / Mat Time değişmedi. Parkuru kaydedilmemiş mesafede, başka mesafenin noktasındaki okuma artık bu sporcuya ara süre üretmez (ör. 10K sporcusunun 15K halısından geçişi).

**Sıra sütunu**
- Sonuç tablosunun en solundaki seçim kutuları kaldırıldı; yerine dar "Sıra" sütunu geldi.
- Numara, tablonun o anki görünen sırasıdır: önce süzgeçler (mesafe, durum, kategori, cinsiyet, ülke, arama), sonra aktif sıralama (Sırala açılır kutusu ya da sütun başlığı).
- Süzgeç ya da sıralama değişince 1'den yeniden numaralanır. Göğüs numarası, kayıt sırası ya da resmi derece değildir.
- Mat Time / Gun Time sıralamasında en iyi süre 1 olur; süresi olmayan sporcular altta kalır.
- Toplu işlemler (durum, mesafe atama, seçilileri dışa aktarma) tabloda seçili satırlara uygulanır (Ctrl / Shift ile çoklu seçim). "Tüm işaretleri kaldır" menüsü kaldırıldı.

## 2026-12-04 — Sürüm 0.8.5: Revizyon 25 — Reader Yönetimi'nde mükerrer kayıtların düzeltilmesi

Kullanıcı talebi:
- Reader Yönetimi'nde "Start (dosya)", "CP1 (dosya)", "Finish (dosya)", "Finish R01", "Finish R02" gibi tekrarlı satırlar görünüyordu.
- Finish tek satır olsun, "(dosya)" ibaresi kalksın, bilinmeyen IP / port gösterilmesin, sayaçlar doğru olsun.

**Satırlar (görünüm)**
- Reader Yönetimi ve sağ paneldeki reader listesi artık ölçüm noktası satırlarıdır.
- **Finish her zaman TEK satır.** Finish noktasındaki tüm kayıtlar (fiziksel reader'lar, IPICO R01 / R02, ham veri dosyaları) bu satırda toplanır.
- Diğer noktalarda her fiziksel reader kendi satırıdır. Dosya kaynakları noktanın ilk fiziksel reader'ının satırına katılır. Noktada fiziksel reader yoksa nokta adıyla tek satır görünür.
- Kayıtlar arka planda ayrı kalır: cihaz kimliği, bağlantı ayarları ve ham okumalar taşınmaz, birleştirilmez.
- Yeni **Nokta Dashboard** penceresi: satırdaki dashboard düğmesi ya da çift tıklama ile açılır (tek kaynaklı satırda eskisi gibi reader dashboard'u).
  - Alt kaynaklar ayrı ayrı: kayıt, veri kaynağı (Canlı reader / ReaderData dosyası / Eski program dosyası), dosya, IPICO reader no, IP, port, bilgisayar, durum.
  - Her kaynak için ham satır, mükerrersiz okuma, benzersiz chip ve son chip geçişi.

**Ad, IP ve port**
- "(dosya)" ibaresi adlardan kaldırıldı. Kaynak türü `DeviceId`'de saklanır, dashboard'da gösterilir.
- Dosya kaynaklarında IP `0.0.0.0` ve port `10000` gösterilmez; "—" yazılır. Kayıtta gerçek bilgi varsa (fiziksel reader) o gösterilir.
- Cihaz sayısı yalnızca fiziksel reader'ları sayar; dosya kaynakları "N dosya kaynağı" olarak ayrıca yazılır.

**Sayaçlar**
- "Toplam okuma": satırdaki kaynakların ham kayıtlarından mükerrersiz chip okuması. Aynı chip + aynı reader zamanı bir kez sayılır (ör. hem R01'de hem dosyada olan okuma).
- Ipucunda ham satır sayısı ve benzersiz chip sayısı ayrıca yazılır. Benzersiz chip sayısı sporcu / finisher sayısı değildir.
- "Son chip okuma": içe aktarma zamanı değil, reader'ın ürettiği gerçek son chip geçiş zamanı. Bugün değilse tarih de yazılır.
- Canlı akışta özet en fazla 2 sn'de bir veritabanından yeniden okunur.

**Daha önce dönüştürülmüş yarışlar**
- Yarış açılırken bir kez düzeltilir (meta `reader_records_r25`). Önce yarış klasörünün `Backup` klasörüne veritabanı yedeği alınır.
- "(dosya)" adları düzeltilir.
- Hiç ham okuması, geçiş dosyası aktarımı ve saat denetimi olmayan yapay dosya kayıtları kaldırılır. Ham kaydı olan kayıt asla silinmez; veritabanı da reddeder.
- Ham okumalar, fiziksel reader bilgileri ve sonuçlar değişmez. Kullanıcıdan silme / yeniden içe aktarma istenmez.
- Yeni ReaderData kayıtları "(dosya)" eki almadan noktanın adıyla oluşturulur.
- Eski program aktarımında içe aktarmadan sonra okuması olmayan kaynak kayıtları kaldırılır.

## 2026-12-04 — Sürüm 0.8.4: Revizyon 24 — Sonuçlar ekranına sıralama seçenekleri

Kullanıcı talebi: sonuç tablosunu eski programdaki gibi bir açılır kutuyla sıralamak (Göğüs No, Gun Time, Mat Time, Uyarılar, Eksik Kontrol Noktaları, En Hızlı Etap).

**Sırala açılır kutusu**
- Sonuçlar sekmesinde, durum düğmelerinin (Tümü / FINISHED / …) sağında. Etiketler Türkçe; iç adlar `OnBib`, `OnGunResult`, `OnMatResult`, `OnWarnings`, `OnMissedCheckpoints`, `FastestLap`.
- Önce mevcut süzgeçler uygulanır (mesafe, kategori, cinsiyet, ülke, durum, arama), sonra görünen satırlar sıralanır. Eşitlikte göğüs numarası.
- Sütun başlığına tıklamak açılır kutu seçimini kaldırır; o sütuna göre sıralanır (önceki davranış).
- İlk denemede kutu üst satıra konmuştu ve dar pencerede "Dışa Aktar" / "Sütunlar" düğmelerini ekran dışına itiyordu; ikinci satıra taşındı.

**Seçeneklerin anlamı**
- **Göğüs No:** sayısal göğüs numarası (2, 3, …, 10, 100), sonra sayısal olmayanlar.
- **Gun Time / Mat Time:** önce geçerli derecesi olanlar (FINISHED), süreye göre. Sonra süresi olup derecesi olmayanlar (ör. elle DSQ / DNF). En altta süresi olmayanlar.
- **Uyarılar:** yalnızca programın zaten işaretlediği durumlar; yeni kural eklenmedi. Kritik uyarısı çok olan önce, sonra toplam uyarı; uyarısızlar altta.
  - Kritik: Min / Max Lap Time dışındaki her etap (⚠).
  - Kritik: Finish'i olan sporcuda parkurda geçilmemiş her TP.
  - Uyarı: Finish'i olan sporcuda, parkurda Start varken start halısı okuması olmaması (Mat Time boş).
- **Eksik Kontrol Noktaları:** parkurdaki geçişi olmayan Start / TP / Finish sayısı; çok olan önce, eksiksizler sonra. Parkurda hiç geçişi olmayan (başlamamış) sporcular en altta; yoksa liste başlamayanlarla dolardı.
- **En Hızlı Etap:** F.Lap ve çok turlu yarışta tur süreleri arasından en kısası; kısa olan önce. ⚠ (Min / Max dışı) değerler geçerli sayılmaz. Geçerli etap verisi olmayanlar altta. Etaplar arası ara noktalardan süre türetilmedi.

**Kalıcılık**
- Seçim aktif yarış için `ayarlar.json` → `ResultSortByEvent` alanına yazılır (anahtar: yarışın YBT.db yolu). Yarış ya da program yeniden açılınca geri yüklenir.
- Yarış dosyasına yazılmaz. Yarışın kaydı yoksa önceki sütun sıralaması geçerlidir.

**Motor**
- `AthleteResult.CourseReached` yeni bir bilgi alanıdır: parkur sırasıyla her noktada geçerli geçiş var mı. Gun / Mat Time, F.Lap, Geçiş Süreleri, derece ve dışa aktarma değişmedi.
- Sıralama `Timing.Racing.ResultOrdering` modülündedir; yalnızca okur.

## 2026-12-04 — Sürüm 0.8.3: Revizyon 22 / 23 — Eski yarışların otomatik listelenmesi, farklı ReaderData biçimleri, reader geçmişi

Kullanıcı talebi:
- `C:\YBT` içine kopyalanan eski program yarışları mevcut Yarış Aç ekranında görünsün ve açılsın.
- Nokta adı yazılmamış ReaderData dosyaları (START-FINISH, ttyS0 / ttyS1, ManualTags) doğru işlensin.
- Daha önce dönüştürülmüş yarış silinmeden düzelsin.
- Reader bilgileri Reader Yönetimi'nde kendiliğinden görünsün.

**Gerçek neden (0.8.2)**
- ReaderData yönlendirmesi her satırda `;Nokta` ekini zorunlu tutuyordu. START-FINISH.txt, ttyS0.log.txt ve ttyS1.log.txt satırlarında bu ek yok. Gerçek yarışta 126.183 okuma bu yüzden atanamadı ve Start / Finish sonucu çıkmadı.
- ManualTags.txt "IPICO verisi yok" sayılıp okunmadı.
- "Unused" grubu gerçek mesafe olarak oluşturuldu.
- Yerinde dönüştürmede kökteki özgün EventData / Contestants / TagMap / EventSettings, YBT.db'den yeniden yazıldı (özgünlerin kopyası Import\Eski program'daydı).

**Yarış Aç (Revizyon 22)**
- Listenin tek kaynağı `C:\YBT` içindeki fiziksel klasörlerdir:
  - YBT yarış klasörleri (YBT.db). Okunamayan da "kurtarma önerilir" ile görünür.
  - Eski program klasörleri (EventData.txt). YBT.db'nin olmaması listelemeyi engellemez.
- Önceki sürümlerin başka dizinlerdeki `.tcc` yarışları ve simülasyon yarışları bu listede görünmez. Silinmezler; "Başka Klasör Seç" ile açılabilirler.
- `C:\YBT` boşsa liste boştur. Kopyalama, silme, taşıma ve geri getirme listeye kendiliğinden yansır.
- Dönüştürülmüş eski yarışlar "[Eski program — YBT'ye dönüştürüldü]" etiketiyle görünür.
- Eski program klasörü açılınca aynı klasörde YBT.db oluşturulur. Kökteki özgün dosyalar değiştirilmez (`legacy_original_files`). Ayrı klasör, mükerrer yarış ya da ayrı içe aktarma menüsü yoktur.

**Nokta tanıma (Revizyon 23)**
- Satırda nokta adı varsa o esas alınır (FSLS `…;Nokta[;Mesafe]` eskisi gibi).
- Nokta adı yoksa sırasıyla şunlar denenir:
  1. **Dosya adı:** adında sporcunun parkurundaki bir nokta adı geçiyorsa o nokta. Hem Start hem Finish geçiyorsa (START-FINISH) ortak halıdır; okuma Finish noktasına yazılır, ama yalnızca mesafe ortak halı olarak doğrulanmışsa.
  2. **Ham kopya:** aynı chip başka dosyada 1 sn içinde tek bir noktada kayıtlıysa satır o okumanın ham kopyasıdır (ttyS0 / ttyS1 ↔ RemoteStations CP okumaları). Yeni geçiş üretmez, mükerrer sayılır, ham satır saklanır.
  3. **Belirlenemiyorsa** atanamayan olarak saklanır, sonuca girmez. ttyS0 / ttyS1'e dosya adından Start / Finish atanmaz.
- Cihaz paketleri (`ab…`) dosya adındaki noktada ham saklanır, geçiş sayılmaz.
- **Ortak Start / Finish doğrulaması:**
  - Adında iki noktanın adı geçen dosyada, mesafenin okunan sporcularının en az yarısını aynı reader hem resmi starttan sonraki 1 saat içinde hem en az 5 dk sonra okumuş olmalı.
  - Doğrulanırsa mesafe "ortak halı" olur. Min Lap Time kaynakta yoksa uydurulmaz.
  - Start / finish ayrımını motor yapar: resmi start, geçiş sırası, ara nokta geçişleri. Starttan önceki okumalar sayılmaz.
  - Doğrulanmazsa mesafe değişmez, okumalar atanamayan kalır.
- **ManualTags biçimi** (`aa` + reader + chip + `qqqq` + yyMMddHHmmss + yüzde + `qq`) tanınır ve ham saklanır. Satırda nokta yok ve anlamı doğrulanmadı, bu yüzden atanamayan kalır.
- CP3 okuması 10K sporcusuna, CP2 okuması 5K sporcusuna zorlanmaz; atanamayan kalır.

**Eski yarış aktarımı**
- "Unused" grubu mesafe olarak oluşturulmaz. Bu gruptaki sporcular silinmez, "mesafesi atanmamış" olarak aktarılır.
- Metresi olmayan noktalar işlemi engellemez (km boş kalır). QuickExport.csv yoksa açılış engellenmez.
- YBT.db, YBT.db-shm, YBT.db-wal ve YBT-Event.json "tanınmayan dosya" sayılmaz.
- Ham okumalar kaynak dosya + IPICO reader numarası başına ayrı, bağlantısız reader kaydına yazılır (ör. "Finish · R01 · START-FINISH.txt").

**Daha önce dönüştürülmüş yarış**
- Yarış açılırken bir kez, önce Backup klasörüne veritabanı yedeği alınır. Sonra:
  - özgün kök dosyalar Import\Eski program'dan geri konur (YBT'nin yazdığı hali Backup\Onceki-Dosyalar'da);
  - "Unused" mesafesi kaldırılır (sporcular mesafesiz kalır, silinmez);
  - ortak halı doğrulanır;
  - daha önce okunmayan dosyalar (ManualTags) yeniden okunur;
  - atanamayan okumalar yeni kurallarla yeniden değerlendirilir.
- Sporcular, chip'ler, elle düzeltmeler ve mevcut geçişler korunur. Ham kayıtlar silinmez / değiştirilmez.
- Önceki okumalar 0.8.2'nin "(dosya)" reader kaydında kalır (ham kayıtlar taşınamaz). Yeni atananlar kaynak dosya reader'ına yazılır.

**Kısa aktarım özeti**
- Uzun Windows mesaj kutusunun yerine YBT görünümünde kısa özet gelir: sporcu, chip, toplam ham okuma, işlenen, mükerrer, atanamayan, bilinmeyen chip.
- Satır denetimi gösterilir: satır = işlenen + mükerrer + atanamayan + okunmayan.
- Dosya / nokta dökümü ve notlar kapalı "Detaylar" bölümündedir.
- Yeniden işlemede önce / sonra sayıları ve yedek yolu gösterilir.

**Reader Yönetimi**
- Dosyadan oluşturulan reader kayıtları kaynağıyla görünür: "kaynak START-FINISH.txt · IPICO R01 · IP / port / bilgisayar doğrulanmadı".
- Bu oturumda canlı satır yoksa kayıtlı geçmiş gösterilir (kayıtlı chip okuması · son okuma). Bağlantı gerekmez.
- Bu kayıtlar kapalıdır ve OFFLINE görünür. Gerçek yarışta bunlara bağlanma isteği reddedilir; geçmiş bilgilerle bağlantı kurulmaz.
- Bilgisayar kaydı oluşturulmadı. İncelenen iki gerçek eski yarışın EventSettings.txt dosyasında bilgisayar adı, IP, port ya da konum yok; bu alanlar boş ve "doğrulanmadı".

**Gerçek klasör kopyasında doğrulama (2026 IK ASYA ETABI; özgün klasör değişmedi)**
- 5.350 sporcu, 5.350 chip.
- 142.571 satırın dökümü: 27.573 işlendi, 87.257 mükerrer, 27.741 atanamayan. Mükerrerlerin 86.324'ü ttyS0 / ttyS1'deki ham kopya.
- Atanamayanların dökümü:
  - ttyS0 / ttyS1: 27.703 kayıt, karşılığı olan noktalı okuma yok; 570'i yarıştan önceki günlerde (dosyadaki birebir tekrarlar mükerrer sayıldı).
  - ManualTags: 26 kayıt (27 satır; biri birebir tekrar).
  - RemoteStations: 12 satır (parkurda olmayan CP).
- Ortak halı doğrulandı: 10K'da 2.753 / 2.879, 5K'da 765 / 800.
- Gun Time: 10K 2.766, 5K 775. Mat Time: 10K 2.754, 5K 765.
- 0.8.2 ile dönüştürülmüş kopyanın yeniden işlenmesi aynı sonucu verdi: atanamayan 126.183 → 27.741.

## 2026-12-04 — Sürüm 0.8.2: Revizyon 21 — Yarış klasörü mimarisi, otomatik ReaderData ve yarış yönetimi

Kullanıcı talebi: her yarış kendi fiziksel klasörüyle var olsun. `C:\YBT` yalnızca yarış klasörlerini içersin. Bütün veriler otomatik saklansın. ReaderData dosyaları elle eşleştirme gerektirmeden işlensin.

**Klasör düzeni**
- `C:\YBT` içinde yalnızca yarış klasörleri bulunur (`Yarislar` ara klasörü yok).
- Ayarlar, günlükler, simülasyon yarışları, geçici kayıtlar ve önceki sürüm yedekleri ayrı uygulama klasöründedir: `%LOCALAPPDATA%\YBT` (`ayarlar.json`, `kayitlar`, `Simulasyon`, `Gecici`).
- Ayarlar → "Yarış klasörü (Base Folder)" ile arşiv başka bir yere alınabilir.

**Yeni yarış**
- Yeni yarış `C:\YBT\<ad>\` klasörünü kendiliğinden oluşturur: `Export`, `Import`, `ReaderData`, `Backup`, `Contestants.txt`, `EventData.txt`, `EventSettings.txt`, `TagMap.txt`, `QuickExport.csv`, `YBT.db`.
- `C:\YBT` yoksa oluşturulur.
- Aynı ad için klasör "Ad (2)" olur; mevcut yarışın üzerine yazılmaz.
- Her yarışın benzersiz kimliği vardır.
- Klasör ya da dosyalar oluşturulamazsa yarış oluşturulmuş sayılmaz.

**Dosya eşitleme**
- Metin dosyaları veritabanıyla eşitlenir:
  - TagMap `Num,Tag` (baştaki sıfırlar korunur);
  - Contestants (Türkçe karakter, Normal / DNS / DNF / DQ);
  - EventData (StartTimeInTicks, metre, Cumulative / Lap Time, Min / Max, Lap Distance; manuel start da yazılır);
  - EventSettings.
- QuickExport.csv her okumada değil, aralıklarla, kesinleştirmede ve kapanışta yazılır.
- Asıl kaynak `YBT.db`'dir; eski metin dosyaları sonraki açılışta düzeltmelerin üzerine yazmaz.
- Yüklenen Tag List / başlangıç listesinin özgün kopyası `Import` klasörüne alınır (aynı içerik tekrar kopyalanmaz, üzerine yazılmaz).

**ReaderData**
- Canlı ham okumalar `ReaderData\<Nokta>-FSLS-<Reader>-<Bilgisayar>.txt` dosyalarına eklenerek yazılır. Ad sabit kodlanmaz; yeniden başlatmada devam eder.
- ReaderData klasörü (alt klasörler dahil) izlenir: açılışta taranır, yeni dosyalar ve sona eklenen satırlar kendiliğinden işlenir. Elle yenileme yoktur.
- Kopyalaması süren dosya bitene kadar beklenir. Program kapalıyken eklenen dosyalar sonraki açılışta işlenir.
- Nokta, satırın içeriğinden okunur (`…;10K`). Dosya adı içerikle çelişirse içerik esas alınır ve fark günlüğe yazılır.
- Yönlendirme: chip → Tag List → sporcu → mesafesi → o mesafenin parkurundaki nokta.
- Bilinmeyen chip, nokta adı yalnızca tek noktada varsa ona atanır. Belirsiz satır yanlış noktaya atanmaz: ham satır "atanamayan okumalar"da saklanır, uyarılır, sporcu eklenince kendiliğinden çözülür. Hiçbir satır silinmez.
- `ab` paketleri geçiş sayılmaz, ayrıca saklanır.
- Mükerrer kontrolü dosya ve kayıt düzeyindedir: aynı dosyanın yeniden kopyalanması, başka adla kopyası, aynı satırın farklı dosyalarda olması, canlı + USB, sona ekleme ve yükleme sırası (sıra bağımsız).
- Sonuçları kesinleştirilmiş yarışta yeni dosya algılanır ama onay olmadan sonuç değişmez (Veri → "Sonuçları Kesinleştir… / Kesinleştirmeyi Kaldır…").

**Resmi start**
- Resmi start mesafe başına ve yarış grubu başına (Manuel Start'ta gruplar ayrıca listelenir) verilir; şema 11: `race_groups.gun_ticks`.
- Gun = Finish − resmi start; Mat = Finish − start halısı.
- Test okuması start sayılmaz; ilk okumadan start üretilmez.

**Yarış Aç**
- Liste `C:\YBT` klasörlerinden gelir.
- Pencere açıkken klasör kopyalanır, silinir, taşınır ya da yeniden adlandırılırsa liste kendiliğinden yenilenir. Hayalet yarış yoktur; silinen yarış yeniden oluşturulmaz.
- Açılabilenler: YBT yarış klasörleri; `C:\YBT` içindeki eski program klasörleri ("[Eski program]"); önceki sürümlerin `.tcc` dosyaları ("[Önceki sürüm]"). Biçim kendiliğinden tanınır, ayrı eski yarış menüsü yoktur.
- `C:\YBT` içindeki eski program klasörü **yerinde** YBT yarış klasörüne dönüştürülür:
  - özgün metin dosyalarının birebir kopyası `Import\Eski program` klasörüne alınır;
  - ReaderData yerinde okunur;
  - hiçbir dosya silinmez;
  - dönüştürme yarıda kalırsa yarım veritabanı `Backup\Yarim-Aktarim-<zaman>` klasörüne alınır ve klasör eski haliyle kalır.
- `C:\YBT` dışındaki (ör. USB, Masaüstü) eski klasör önce `C:\YBT` içine kopyalanır, kaynak değişmez. Aynı kaynak yeniden seçilirse oluşturulan yarış açılır, yeniden kopyalanmaz.
- Önceki sürümün `.tcc` yarışı açılırken yeni yarış klasörüne kopyalanarak geçirilir. Özgün dosya değişmez, taşınmaz, silinmez ve listede bir daha görünmez.

**Açık yarışın klasörü kaybolursa**
- Açık yarışın klasörü, veritabanı ya da ReaderData'sı silinir / taşınırsa kullanıcı uyarılır ve klasöre yazma durur. Klasör kendiliğinden yeniden oluşturulmaz.
- Canlı ham kayıtlar `C:\YBT` dışındaki geçici klasöre yazılır.
- "Klasörü Onar" (klasör geri geldiyse) ya da "Güvenli Kopya Kaydet…" (başka yere tutarlı kopya) seçilebilir.

**Taşınabilirlik ve kurtarma**
- Göreli yollar kullanılır; klasör başka bilgisayarda `C:\YBT` içine kopyalanıp açılabilir.
- Otomatik yedek yarışın `Backup` klasörüne alınır (Ayarlar'daki aralıkla, SQLite güvenli yedekleme).
- Bozuk veritabanı en yeni yedekten ve ReaderData'dan kurtarılır; yedek yoksa metin dosyalarından kurtarılır. Bozuk dosya silinmez, `Bozuk-<zaman>` klasörüne alınır; kaybolan bilgiler raporlanır.
- Geri yüklenen yedek yeni yarış klasörü ve yeni kimlik alır.

**Diğer**
- Şema 11: `reader_files`, `unassigned_reads` (silme tetikleyicisiyle korunur), `race_groups.gun_ticks`, meta `event_id`.
- Yeni tanılama: `--r21` (ayrı `--data-root`).

**Bilinen sınırlar**
- FS / LS paketlerinin anlamı IPICO protokolüne göre doğrulanmadı. Motorun mevcut kuralı (start halısında son okuma) değişmedi; Mat Time ilk / son okuma kararı kullanıcıda bekliyor.
- Windows açık `YBT.db` dosyasını kilitlediği için açık yarışın tüm klasörü çoğu zaman silinemez / taşınamaz. Klasör kaybı güvenliği ReaderData'nın taşınmasıyla ve otomatik testte sınandı.
- 0.8.0 / 0.8.1'in `C:\YBT\ayarlar.json`, `C:\YBT\kayitlar`, `C:\YBT\Offline` ve `C:\YBT\yarislar` öğeleri silinmez:
  - ayarlar ilk açılışta yeni uygulama klasörüne kopyalanır;
  - `C:\YBT\yarislar` içindeki `.tcc` yarışlar "[Önceki sürüm]" olarak listelenir.
- Gerçek reader ile ve arayüzden fareyle elle denenmedi.

## 2026-12-04 — Sürüm 0.8.1: Revizyon 20-B — Yarış Aç ve eski yarış klasörünün otomatik okunması

Kullanıcı talebi: eski programın yarış klasörü "Yarış Aç" ile tek işlemde, tüm verileriyle ana ekrana gelsin; ayrı içe aktarma menüsü olmasın; biçim kendiliğinden tanınsın.

Eklendi / değişti:
- **Yarış Aç penceresi:** `C:\YBT\Yarislar` (Windows'ta `C:\YBT\yarislar` ile aynı klasör) altındaki YBT yarış dosyaları ve eski program yarış klasörleri (kökünde `EventData.txt` olan klasör, en fazla 3 düzey) tek listede. "[Eski program]" satırı ilk açılışta YBT'ye aktarılır; "Başka Klasör Seç…" ile başka bir yerdeki eski yarış klasörü ya da YBT yarış dosyaları seçilir. Biçim seçimi sorulmaz. Ayrı "Eski Yarış İçe Aktar" menüsü YOK (önceki bir sürümde de yoktu; Revizyon 20-A bu oturuma iletilmedi).
- **Otomatik dosya tanıma (büyük / küçük harf duyarsız):** EventData.txt, EventSettings.txt, Contestants.txt, TagMap.txt, QuickExport.csv, ReaderData klasörü ve tüm alt klasörleri (ör. Archief), klasör kökündeki diğer TXT'ler. Export, Import, TMP / Temp klasörleri ve `.tmp` dosyaları ham ölçüm verisi olarak işlenmez; QuickExport.csv yalnızca eski sonuçlarla karşılaştırmada kullanılır; tanınmayan dosyalar listelenir, dokunulmaz.
- **Yarışın otomatik oluşması:** mesafeler EventData'dan (resmi start = StartTimeInTicks, uzunluk = Finish metresi, Lap Type, Lap Distance); parkurlar: Start (StartMats = True ise), ara TP'ler (km EventData'dan) ve ana Finish — aynı ad ve türdeki nokta tüm mesafelerde aynı fiziksel nokta (ör. tek Start halısı, tek 5K halısı), km mesafeye özel. Her noktaya bağlantısız bir "dosya" reader'ı (ör. "5K (dosya)", 0.0.0.0, kapalı) eklenir; ham geçişler bu reader'ın kaydı olarak saklanır. TagMap.txt mevcut Tag List kurallarıyla onaylanır (onaylanamazsa nedeni raporlanır). Contestants.txt: ad (Firstname + Middlename), soyad, göğüs no, mesafe, kategori, cinsiyet (ExtraInfo "Gender"), Affiliation (3 büyük harf → ülke, değilse kulüp), durum (DNS / DNF / DQ). ReaderData FSLS dosyaları Revizyon 19-C kurallarıyla işlenir. Gun / Mat / F.Lap, Geçiş Süreleri, kart sayaçları, genel ve kategori sıralaması mevcut motorla hesaplanır.
- **Tahmin yok:** Mintime / Maxtime (birim doğrulanmadı), Status, NoLaps ve Lapcorrection kullanılmaz ve özette belirtilir; Finish metresi yazılmamış mesafenin uzunluğu boş kalır; Finish okuması olmayan sporcuya sonuç üretilmez; eski durum (DNF vb.) korunur.
- **Kontrol özeti:** aktarım sonunda bulunan / eksik / işlenmeyen / tanınmayan dosyalar, sayılar, eşleşmeyen noktalar, notlar ve QuickExport karşılaştırması (Gun Time ve Mat Time, ±1 sn) gösterilir.
- **Kalıcılık:** eski klasör ilk açılışta `C:\YBT\yarislar\gercek\<klasör adı>.tcc` dosyasına aktarılır (eski dosyalar değişmez); yarış dosyası klasörü hatırlar (`legacy_source`), sonraki açılışlarda (listeden, klasörden ya da program açılışında) bu dosya kullanılır, elle yapılan düzeltmeler korunur. Klasöre sonradan eklenen / değişen ham reader dosyaları açılışta algılanır ve kullanıcı onayıyla işlenir; aynı dosya ya da aynı ham satır tekrar eklenmez. Aktarım yarıda kalırsa dosya klasöre bağlanmaz.
- Büyük klasör ilerleme penceresiyle arka planda açılır (gerçek İstanbul Maratonu 2026 klasörü: 23.711 sporcu, 811.813 okuma, yaklaşık 20–40 sn).
- Yeni Yarış değişmedi: normal yeni yarışta Start ve TP elle eklenir.
- Yeni tanılama `--r20` (ayrı `--data-root`, isteğe bağlı `--r20-real <eski yarış klasörü>`).

Bilinen sınırlar / karar bekleyen: Gerçek klasörde Gun Time eski programla 2.400 / 2.409 aynı; **Mat Time 2.396 sporcuda yaklaşık 2 sn kısa** — YBT motoru start halısındaki geçişin SON okumasını, eski program büyük olasılıkla İLK okumasını kullanıyor. Kural değiştirilmedi (IPICO / FS-LS kuralı doğrulanmadan kesinleştirilmeyecek; kullanıcı kararı bekleniyor). Archief alt klasörü de tarandığı için (talep gereği) eski arşiv dosyalarındaki okumalar da ham kayıt olarak eklendi; mükerrerler atlandı. Dosya reader'ları Reader Yönetimi'nde OFFLINE görünür (bağlantı kurulmaz). Mesafe kartındaki geçen süre resmi starttan bu yana geçen süredir (eski yarışta çok büyük görünür; mevcut davranış). Eski dosyaların UTF-8 olduğu varsayılır (ANSI kodlu dosyada Türkçe karakter bozulabilir). Arayüz fareyle elle denenmedi.

## 2026-12-04 — Sürüm 0.8.0: Revizyon 19-C — Genel FSLS dosya okuma sistemi; program adı YBT

(0.8.0 için ayrı EXE üretilmedi; bu değişiklikler 0.8.1 EXE'sindedir.)

Kullanıcı talebi: tüm FSLS reader dosyaları (5K, 10K, 25K, 30K, 35K, Start, Finish…) tek ortak okuyucuyla okunsun; nokta adı dosyadan alınsın; `C:\YBT\Offline` klasörü seçilince tüm dosyalar otomatik işlensin; program adı YBT, EXE adı YBT.exe, varsayılan veri klasörü `C:\YBT`.

Eklendi / değişti:
- **Ortak FSLS okuyucu (`FslsParser`):** her satır `IPICO ham chip satırı;NOKTA ADI` (ör. `…;25K`, `…;Start`, `…;HM`) ya da `…;NOKTA ADI;MESAFE ADI` (ör. `…;Finish;15.5K`, gerçek 15.5K Finish dosyalarındaki biçim). Nokta ve mesafe adları sabit kodlanmaz; km'ye özel okuyucu yok. Özgün IPICO satırı ve reader zamanı değiştirilmeden saklanır; LRC işareti korunur.
- **Veri → Çevrimdışı Klasör İçe Aktar — FSLS dosyaları (Start / TP / Finish)…:** klasör seçilir (varsayılan `C:\YBT\Offline`), klasördeki tüm TXT dosyaları ad sırasıyla okunur. Nokta adı mesafelerin parkurlarındaki noktalarla (büyük / küçük harf duyarsız) eşleştirilir; satırda mesafe adı yazılıysa yalnızca o mesafenin parkurunda aranır. **Parkurda olmayan nokta ya da mesafe oluşturulmaz**; okumaları aktarılmaz ve sonuç penceresinde "Eşleşmeyen noktalar" altında bildirilir. Reader'ı atanmamış nokta da bildirilir. FSLS olmayan TXT dosyaları okunmaz, listelenir.
- **Mükerrer ve sıra:** aynı noktanın birden fazla dosyası (ör. `5K-FSLS` + `5K-01-FSLS`) birlikte işlenir; noktanın herhangi bir reader'ında zaten bulunan ham satır eklenmez. Böylece aynı dosya ikinci kez yüklenince hiçbir şey eklenmez, ana makinedeki canlı / önceki Finish kayıtları korunur ve yükleme sırası sonucu değiştirmez.
- **Sonuçlar:** aktarım sonunda sonuçlar bir kez yeniden hesaplanır; Gun Time, Mat Time, F.Lap, Geçiş Süreleri sütunu ve TP sayaçları geçerli verilerden ve resmi starttan güncellenir. Eksik geçiş uydurulmaz. Hangi okumanın (ilk / son görülme) geçerli sayılacağı IPICO protokolü doğrulanmadığı için kesinleştirilmedi; motorun mevcut kuralı kullanılır.
- **Program adı YBT:** pencere başlığı, raporlar ve dışa aktarma başlıkları "YBT"; EXE `dist\YBT.exe` / `dist\YBT-0.8.0.exe`.
- **Veri klasörü `C:\YBT`:** yarışlar, ayarlar, günlükler (`C:\YBT\kayitlar`) ve `C:\YBT\Offline` burada. Eski `%LOCALAPPDATA%\TimingControlCenter` klasöründeki yarış dosyaları **taşınmaz ve silinmez**, açılış listesinde görünmeye devam eder; `C:\YBT\ayarlar.json` yoksa eski ayarlar kopyalanır (son açık yarış otomatik açılır). `C:\YBT`'ye yazılamazsa eski klasör kullanılır ve günlüğe yazılır.
- Yeni tanılama `--r19`.

Bilinen sınırlar: Her nokta için Reader Yönetimi'nde bir reader atanmış olmalı (okumalar o reader'ın ham kaydı olarak saklanır). Aynı ad birden fazla mesafenin bağımsız noktasıyla eşleşirse (mesafe adı yazılmamışsa) okumalar her birine eklenir. Alt klasörler okunmaz. Gerçek İstanbul Maratonu dosyalarındaki "TP" noktası örnek kurguda parkurda olmadığından aktarılmadı ve bildirildi (doğru davranış). Gerçek reader ile ve arayüzden fareyle elle denenmedi.

## 2026-12-04 — Sürüm 0.7.9: Revizyon 18 — Mesafe Düzenle penceresi sadeleştirildi

Kullanıcı talebi: Mesafe Düzenle penceresi kompakt ve kolay kullanılır olsun; teknik açıklamalar ve gereksiz kontroller kalksın.

Değişti (yalnızca Mesafe Düzenle / Mesafe Yönetimi penceresi):
- **Sol panel (Mesafe Ayarları):** yalnızca mesafe adı, uzunluk (km), Gun Time (resmi başlangıç; yalnızca gösterilir, Manuel Start'tan verilir), durum, Select Lap Type (Cumulative / Lap Time) ve zaman referansı (Gun Time / Mat Time). Min Lap Time, Max Lap Time ve Lap Distance (Mesafe Yönetimi'nde Tur da) varsayılan olarak kapalı **"Gelişmiş Ayarlar"** bölümünde; bu alanlardan birinde hata varsa bölüm kendiliğinden açılır.
- **Sağ panel (Kontrol Noktaları):** üstte yalnızca "+ Start Ekle" ve "+ TP Ekle". Noktalar kompakt satırlarda: ikon, düzenlenebilir ad, km, silme ikonu. Start elle eklenir / silinir, km 0 sabit. TP'lerin adı ve km'si kullanıcıdan; satırlar **km'ye göre kendiliğinden sıralanır** (km kutusundan çıkınca ve kayıtta). Finish en altta sabit, km = mesafe uzunluğu, "Ana Makine" ve kilit ikonu; silinemez.
- **Kaldırılanlar:** Start / Finish aynı / farklı lokasyon seçimi, "+ Ortak TP" düğmesi, reader atama açıklamaları, uzun açıklama paragrafları, sıra numarası sütunu ve taşıma okları, TÜR sütunu, sporcu sayaçları (kayıtlı / start / finish), Saat Senkronizasyonu düğmesi, ayrı Geri Al ve Kapat düğmeleri. Açıklamalar kısa ipuçlarına (tooltip) taşındı.
- **Alt düğmeler:** sağ altta yalnızca **Kaydet** (kaydeder, ana ekranı günceller ve pencereyi kapatır; hata varsa pencere açık kalır ve mesaj gösterilir) ve **Vazgeç** (kaydetmeden kapatır). Pencere köşesindeki × ile kapatırken kaydedilmemiş değişiklik sorulur (önceki gibi).
- **Saat:** saat senkronizasyonu Reader Yönetimi / Veri menüsünde kalır; pencerede yalnızca bu mesafenin bir reader'ının saati doğrulanmadıysa kısa bir uyarı satırı görünür.
- **Korunanlar:** her mesafenin Start ve TP noktaları bağımsız (Revizyon 16); yeni mesafe yalnızca Finish ile oluşur; aynı fiziksel reader'ı birden fazla mesafede kullanma altyapısı (ortak nokta, `SharedCandidates` / `AddShared`) ve kayıtlı Start / Finish lokasyonu değeri (Min Lap Time kuralı dahil) silinmedi — pencere kaydı bu değeri değiştirmez. Hesaplama kuralları, ham veriler, kalıcı kayıt ve koyu antrasit / turuncu tasarım değişmedi. Mesafe Yönetimi (dişli) penceresindeki mesafe listesi, Yeni / Sil / Sporculara Ata düğmeleri yerinde.
- Yeni tanılama `--r18` (14 denetim); `--r14` (taşıma yerine km sıralaması) ve `--r15b` (lokasyon seçimi yerine çalışma katmanı kuralı ve değerin korunması) uyarlandı.

Bilinen sınırlar: Pencerede "Ortak TP" düğmesi olmadığından aynı reader'ı yeni bir mesafede ortak TP olarak eklemenin arayüz yolu şu an yok (mevcut ortak noktalar çalışmaya devam eder). Start / Finish lokasyonu artık arayüzden değiştirilemez (kayıtlı değer korunur). Gun Time bu pencerede yalnızca gösterilir. Gerçek reader ile denenmedi; pencere fareyle elle denenmedi.

Sınandı: 369/369 otomatik test (Debug; Release paketleme betiği üçüncü çalıştırmada 369/369 — `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli` ilk iki çalıştırmada başarısız oldu, tek başına ve App.Tests tek başına çalıştırıldığında geçti; yük altında aralıklı). `--r18` 14/14 [OK] (Debug ve Release EXE). Regresyon (Debug): R17 6/6, R16 14/14, R15B 19/19 (bir çalıştırmada çevrimdışı dosya satırı 18/19, iki tekrarında 19/19), R15 10/10, R14 21/21 (Release de), R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-04 — Sürüm 0.7.8: Revizyon 17 — Ana ekran canlı geçiş süreleri

Kullanıcı talebi: ana tabloda, F.Lap'tan hemen sonra, sporcunun kendi mesafesindeki tüm kontrol noktası sürelerini tek hücrede gösteren geniş bir "Geçiş Süreleri" sütunu.

Değişti:
- **Tek "GEÇİŞ SÜRELERİ" sütunu (F.Lap'tan hemen sonra):** sporcunun mesafesindeki Start (yalnızca elle tanımlandıysa), tüm TP'ler ve en sonda Finish, parkur sırasıyla tek hücrede virgülle ayrılır (ör. `00:02:10, 00:25:22, 00:48:30, 01:12:40, 01:36:15, 01:45:30`). TP başına ayrı sütun artık yok (0.7.7'deki TP sütunları bu sütunla değiştirildi). Sütun genişletilebilir (varsayılan 380 px); değerler Consolas ile hizalı.
- **Geçilmemiş nokta `--:--:--`:** eksik bir TP sonraki değerleri kaydırmaz; her değer kendi yerindedir.
- **Mesafe bazlı:** her sporcu yalnızca kendi mesafesinin parkurundaki noktaları görür; bir mesafeye eklenen nokta diğerlerini etkilemez (Revizyon 16).
- **Cumulative / Lap Time:** değerler mesafenin Select Lap Type ve başlangıç (Gun / Mat) ayarına göre hesaplanır. Start değeri: Gun başlangıçta resmi starttan start halısına geçen süre, Mat başlangıçta 00:00:00. Finish değeri Cumulative'de resmi finish geçişidir.
- **İpucu:** her değerin üzerine gelince hangi noktaya ait olduğu yazılır (ör. "10K (TP · 10 km) — Cumulative — resmi starttan").
- **Canlı:** yeni geçiş, elle girilen zaman ve çevrimdışı dosya (Geçiş Dosyası İçe Aktar) yenileme gerekmeden tabloya işlenir; çevrimdışı dosya yalnızca boş yeri doldurur, mevcut geçerli değerleri değiştirmez, ikinci yüklemede mükerrer eklenmez.
- Gun Time, Mat Time, F.Lap, resmi `Splits` ve dışa aktarma (Excel / PDF / CSV) değişmedi. Veriler yarış dosyasında olduğundan yeniden açılışta aynı değerler gelir (şema değişmedi).
- Yeni tanılama `--r17` (6 denetim); `--r14`, `--r15` ve `--r16` tanılamaları tek sütuna uyarlandı.

Bilinen sınırlar: Lap Time'da bir TP eksikse sonraki etap da boş kalır (iki nokta arası köprülenmez; Revizyon 15 kuralı). Simülasyon örnek verisinin mesafelerinde parkur kayıtlı olmadığından tüm noktalar (Start dahil) gösterilir. Senaryo tanılamasındaki "Gun / Mat Time" satırı yoğun simülasyonda ara sıra 1 sporcuda KALDI veriyor; aynı durum 0.7.7 EXE'sinde de görüldü (3 denemede 1), bu revizyondan kaynaklanmıyor. Gerçek reader ile denenmedi.

Sınandı: 369/369 otomatik test (Debug ve Release; Protocol 35, Racing 142, Storage 44, Reader 15, App 133; yeni `Racing.Tests/Revizyon17Tests` 3, `App.Tests/Revizyon17Tests` 4). `--r17` 6/6 [OK] (Debug ve Release EXE). Regresyon: R16 14/14, R15B 19/19, R15 10/10, R14 21/21, R12 6/6, R10 8/8, R03 15/15, R05 24 [OK] + 1 [BİLGİ] (performans satırı), R06 25/25, senaryolar 12/12 (bir çalıştırmada 11/12, yukarıdaki not), R13 6/6 + 18/18.

## 2026-12-04 — Sürüm 0.7.7: Revizyon 16 — Mesafe bazlı bağımsız kontrol noktaları

Kullanıcı talebi: her mesafenin Start ve ara TP noktaları birbirinden tamamen bağımsız yönetilsin; 5K'ya eklenen TP 10K ve 21K'ya yansımasın.

Değişti:
- **Yeni nokta yalnızca kendi mesafesine aittir:** Mesafe Düzenle'de "Start Ekle" ya da "TP Ekle" ile eklenen nokta, başka mesafede aynı adlı nokta olsa bile her zaman o mesafeye ait yeni bir nokta olarak kaydedilir (eskiden aynı ad = ortak nokta). "Start Ekle" artık başka mesafenin Start'ını almaz.
- **Düzenleme / silme diğer mesafeleri etkilemez:** bir mesafede nokta adı, km'si, sırası değişir ya da nokta çıkarılırsa yalnızca o mesafe değişir. Ortak kullanılan bir noktanın (ör. tüm mesafelerin Finish'i) adı / türü tek mesafeden değiştirilemez; pencerede adı gri ve kilitli görünür, kayıtta açık hata mesajı verilir.
- **Ortak TP yalnızca elle (yeni "+ Ortak TP" düğmesi):** aynı fiziksel reader birden fazla mesafenin TP'si olacaksa, başka mesafedeki TP listeden seçilerek bu mesafeye eklenir. km değeri her mesafede ayrıdır.
- **Eski yarışlar:** parkuru hiç kaydedilmemiş (tüm noktaları kullanan) eski mesafeler, başka bir mesafeye ilk kez yeni nokta eklendiğinde o anki noktalarıyla sabitlenir; böylece yeni nokta onlara eklenmez. Mevcut noktalar, parkurlar, reader'lar ve ham okumalar silinmez.
- **Geçiş süreleri mesafeye göre:** sonuç motoru ara geçiş sürelerini yalnızca sporcunun kendi mesafesinin parkurundaki TP'lerden üretir (başka mesafenin halısından geçmek geçiş süresi yazmaz). Kart sayaçları da yalnızca o mesafenin parkur noktalarını sayar.
- **Ana tablo:** bir mesafe kartı seçiliyken yalnızca o mesafenin TP sütunları görünür; Tüm Sporcular'da tüm TP sütunları görünür (sporcunun yalnızca kendi parkurundaki hücreleri dolar). Aynı adlı TP'lerin başlığında mesafe adı yazılır (ör. "5K · 10K").
- Reader ayarları ve Manuel Zaman pencerelerindeki nokta listesinde nokta adının yanında kullanıldığı mesafeler yazılır (ör. "Start (5K)").
- Gun Time, Mat Time, F.Lap ve Cumulative / Lap Time mesafenin kendi parkuru ve ayarlarıyla (önceki sürümlerdeki gibi) hesaplanır.
- Yeni tanılama `--r16` (14 denetim). `--r13` tanılaması yeni kurala uyarlandı (ortak TP artık PointId ile).

Bilinen sınırlar: Reader Yönetimi'ndeki genel "Kontrol Noktaları" penceresinde eklenen nokta, parkuru hiç kaydedilmemiş eski mesafelerde (varsayılan parkur) eskisi gibi görünür. Dışa aktarma (Excel / PDF / CSV) sütunları tüm TP'leri içerir; sporcunun parkurunda olmayan hücreler boştur. Gerçek reader ile denenmedi.

Sınandı: 362/362 otomatik test (Debug ve Release; Protocol 35, Racing 139, Storage 44, Reader 15, App 129; yeni `Revizyon16Tests` 4; Revizyon 10'un "aynı ad = ortak nokta" testleri yeni kurala göre güncellendi). `--r16` 14/14 [OK] (Debug ve Release EXE). Regresyon (Debug): R15B 19/19, R15 10/10, R14 21/21, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-03 — Sürüm 0.7.6: Revizyon 15-B (düzeltme) — Start ve Finish noktaları

Kullanıcı talebi: yeni mesafede yalnızca Finish kendiliğinden oluşsun; Start ve ara TP'leri kullanıcı eklesin.

Değişti:
- **Yeni yarış:** "Yeni Yarış" artık yalnızca "Finish" (Ana Makine) noktasıyla açılır; Start noktası kendiliğinden oluşturulmaz.
- **Yeni mesafe:** elle eklenen ya da başlangıç listesinden oluşan her yeni mesafenin parkuru yalnızca Finish'tir (km = mesafe uzunluğu; uzunluk değişince Finish km'si de güncellenir). Start ve ara TP kendiliğinden eklenmez.
- **Mesafe Düzenle penceresi:** "+ Start Ekle" ve "+ TP Ekle" düğmeleri. Start en üste 0 km olarak eklenir (yarışta Start noktası varsa o kullanılır, yoksa yeni "Start" noktası oluşur); parkurda zaten Start varken "Start Ekle" pasiftir. Start satırının silme düğmesi var (parkurdan çıkarır; nokta, reader ataması ve ham okumalar yarışta kalır). Ara TP'lerin adı ve km değeri kullanıcı tarafından girilir. Finish kilitli, en altta, Ana Makine.
- **Start olmadan hesap:** parkurunda Start bulunmayan mesafede Gun Time = Finish geçişi − resmi start (Manuel Start); Mat Time ve F.Lap boş kalır. Başka mesafenin Start halısındaki okuma ya da Manuel Start, start halısı geçişi sayılmaz. Start sonradan eklenirse aynı ham okumalardan Mat Time ve F.Lap hesaplanır.
- Parkur kuralı: Start isteğe bağlıdır; varsa en üstte ve 0 km olmalıdır. Finish zorunlu ve en sondadır.
- **Mevcut yarışlar korunur:** eski dosyalardaki kontrol noktaları, parkurlar, reader'lar ve ham okumalar silinmez ya da değiştirilmez. Parkuru hiç kaydedilmemiş eski mesafe eskisi gibi tüm noktaları kullanır.
- Start ve TP noktalarına reader / bilgisayar ataması eskisi gibi Reader ayarlarından yapılır; Finish reader'ı her zaman Ana Makine'dir.
- `--r15b` tanılamasına yeni mesafe denetimleri eklendi (19 denetim); `--r14` ve `--r13` yeni kurala uyarlandı.

Bilinen sınırlar: simülasyon örnek verisindeki mesafelerin parkuru kayıtlı olmadığından tüm noktaları (Start dahil) kullanmaya devam eder. Gerçek reader ile denenmedi.

Sınandı: 358/358 otomatik test (Debug; Protocol 35, Racing 139, Storage 44, Reader 15, App 125; yeni `Revizyon15BStartDuzeltmeTests` 5). `--r15b` 19/19 [OK] (Debug ve Release EXE). Regresyon (Debug): R15 10/10, R14 21/21, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-03 — Sürüm 0.7.5: Revizyon 15-B (güncelleme) — Sabit Finish yapılandırması

Kullanıcı talebi: Finish her zaman ana bilgisayardır; Finish reader'ı ana bilgisayara Ethernet ile bağlı fiziksel reader'dır. Finish için bilgisayar / reader seçimi sorulmaz. Start ve ara TP'ler ana bilgisayarda ya da saha bilgisayarında olabilir.

Değişti:
- **Finish sabit (Ana Makine):** Finish noktası her yarışta bulunur; silinemez, türü değiştirilemez, başka bir nokta Finish yapılamaz ve ikinci Finish noktası eklenemez (kural çalışma zamanında: `SavePoint`, `DeletePoint`, `SaveCourse`; parkur kaydı hiçbir şey yazmadan önce denetlenir). Finish her zaman parkurun son noktasıdır.
- **Eski dosya:** Finish noktası olmayan bir yarış dosyası açıldığında "Finish" noktası en sona eklenir (günlüğe yazılır). Diğer noktalar, reader'lar ve ham okumalar değişmez; salt okunur modda hiçbir şey yazılmaz.
- **Mesafe Düzenle penceresi:** Finish satırında kilit ikonu ve "Ana Makine" ifadesi. Uç nokta satırı "Finish (Ana Makine): …". Alt nottaki kural metni güncellendi.
- **Reader ayarları:** noktası Finish olan reader'da "Bağlı bilgisayar adı / Bilgisayar IP" alanları gizlenir; yerine "BİLGİSAYAR: Ana Makine (kilitli)" notu çıkar. Reader IP adresi, port, akış türü, zaman aşımı ve yeniden bağlanma ayarları eskisi gibi değiştirilebilir. Kaydedilirken Finish reader'ının saha bilgisayarı bilgisi tutulmaz.
- **Reader Yönetimi / Reader Dashboard / Saat Senkronizasyonu:** Finish reader'larının bilgisayarı "Ana Makine" olarak görünür (simülasyonda "Ana Makine (simülasyon)").
- **Kontrol Noktaları penceresi (Reader Yönetimi):** Finish satırı "FINISH · Ana Makine (kilitli)"; Finish silinemez, taşınamaz, düzenlemede türü kilitli; Finish varken tür listesinde FINISH yok.
- **Geçiş Dosyası İçe Aktar** artık yalnızca Start / TP reader'larını listeler ("çevrimdışı Start / TP…"); Finish ana makinedir ve canlı okunur.
- **Ortak Finish:** 5K, 10K ve 21K aynı Finish reader'ını kullanabilir; sporcunun mesafesi Tag List / StartList eşleştirmesinden gelir, Gun ve Mat Time kendi mesafesinin startına göre hesaplanır (aynı halı Start + Finish dahil). Bu davranış 0.7.4'te de vardı; yeni testlerle doğrulandı.
- `--r15b` tanılamasına sabit Finish denetimleri eklendi (16 denetim).

Bilinen sınırlar: Finish noktasının adı değiştirilebilir (yalnızca ad; tür ve konum sabit). Programın çalışma zamanı API'si (testler ve tanılama) Finish reader'ı için dosya içe aktarmayı hâlâ kabul eder; yalnızca menüdeki ekran Finish'i listelemez. Daha önce birden fazla Finish noktası olan eski dosyalarda bu noktalar silinmez; yeni Finish eklenemez. Gerçek reader ve gerçek ana bilgisayar / Ethernet bağlantısıyla denenmedi.

Sınandı: 353/353 otomatik test (Debug; Protocol 35, Racing 139, Storage 44, Reader 15, App 120; yeni `Revizyon15BSabitFinishTests` 6). `--r15b` 16/16 [OK] (Debug ve Release EXE). Önceki revizyonlar (Debug): R15 10/10, R14 20/20, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-03 — Sürüm 0.7.4: Revizyon 15-B — Farklı Start ve Finish lokasyonları

Kullanıcı talebi: Start ve Finish'in farklı fiziksel lokasyonlarda olduğu yarışlar; Start ve ara TP'lerin ayrı reader / saha bilgisayarı; internetsiz Start verisinin sonradan içe aktarılması; ortak Start / Finish halısı; cihazlar arası saat senkronizasyonu takibi. Sunucu / uzak bağlantı kurulmadı.

Değişti:
- **Mesafe Düzenle penceresi — START / FINISH LOKASYONU** (mesafe başına, kalıcı): "Start ve Finish aynı lokasyonda" / "Start ve Finish farklı lokasyonlarda" (varsayılan; önceki davranış). Altında Start ve Finish noktalarına bağlı reader'lar ve bilgisayarları, bu mesafenin reader'larının saat durumu ve **Saat Senkronizasyonu…** düğmesi. Kontrol noktası satırının ipucunda reader ve bilgisayar adı.
- **Mesafe başına Start / Finish noktası:** parkuru tanımlı mesafede sonuç hesabı parkurdaki Start ve Finish noktalarını kullanır (her mesafe kendi start lokasyonuna sahip olabilir; başka mesafenin start halısındaki okuma start sayılmaz). Parkuru olmayan mesafe eskisi gibi tüm Start / Finish noktalarını kullanır.
- **Ortak Start / Finish halısı (aynı lokasyon):** Finish reader'ları start matı olarak da kullanılır. Start = resmi starttan sonraki ilk halı geçişi (Min Lap Time dolmadan ve ilk ara nokta geçişinden önce); finish = ondan sonraki, Min Lap Time'ı dolduran ve (varsa) ilk ara nokta geçişinden sonraki geçiş. Start geçişi ve starttaki tekrar okumalar finish sayılmaz. Bu yerleşimde **Min Lap Time zorunludur** (girilmezse kaydedilmez). Turlu yarışlarda tur süreleri start halısından.
- **Çevrimdışı geçiş dosyası içe aktarma (yeni): Veri → "Geçiş Dosyası İçe Aktar — çevrimdışı Start / TP / Finish…".** Reader seçilir (okumaların noktasını belirler), dosya seçilir. Kabul edilen: satır başına IPICO ham satırı ya da bu programın "Ham okumaları dışa aktar" CSV dosyası. Reader'ın özgün geçiş zamanları ve ham satır olduğu gibi saklanır; bu reader için zaten kayıtlı satırlar tekrar eklenmez (aynı dosya iki kez yüklense de mükerrer kayıt / sonuç yok). Her içe aktarma (dosya adı, SHA-256, sayılar, uyarılar) yarış dosyasına ve günlüğe yazılır. Not: önceki sürümlerde ara TP için de dosya içe aktarma yoktu; bu özellik Start, TP ve Finish için ortaktır.
- **Finish verisi gelmiş, Start henüz gelmemişse:** resmi start varsa Gun Time hesaplanır, Mat Time boş, F.Lap boş (start bekleniyor). Start dosyası içe aktarıldığında Mat Time, F.Lap ve Mat başlangıçlı ara süreler kendiliğinden hesaplanır. Okumaların geliş sırası sonucu değiştirmez; yalnızca orijinal geçiş zamanları kullanılır.
- **Saat senkronizasyonu takibi (yeni): Veri → "Saat Senkronizasyonu…"** ve Mesafe Düzenle penceresi. Canlı bağlı reader'larda her chip okumasında reader saati bu bilgisayarın saatiyle karşılaştırılır (son okumalardaki en küçük gecikme; en az 5 okuma). ±0,5 sn içi "Doğrulandı"; aşan fark "Saat farkı" olarak Sistem Uyarıları'na yazılır. Canlı ölçümü olmayan (dosyayla gelen) reader "Doğrulanmadı" görünür; sahada ölçülen fark "Elle Doğrula…" ile kaydedilir (değiştirilemez kayıt). **Okuma zamanları hiçbir durumda düzeltilmez.** Reader'a komut gönderilmez. Simülasyonda ölçüm yapılmaz ("Simülasyon").
- Yarış dosyası **şema 10** (`races.start_finish_layout`, `pass_imports`, `reader_clock_checks`); eski dosyalar açılışta kendiliğinden yükseltilir (varsayılan: farklı lokasyon).
- Mesafe kartındaki Start sayacı artık sonuçta kullanılan start geçişinin noktasını sayar (ortak halıda Start satırına yazılır).
- Yeni tanılama `--r15b`.

Bilinen sınırlar: gerçek IPICO reader'ın kendi hafızasından alınan dosya biçimi gerçek cihazla doğrulanmadı (biçim reader'ın canlı akışıyla aynı ham satır varsayıldı). Saat ölçümü yalnızca bu bilgisayara canlı bağlı reader'lar için yapılır; saha bilgisayarlarının kendi saatleri ölçülmez. Tolerans (0,5 sn) sabit, ayar ekranı yok. Sağ paneldeki "Son chip geçişleri" listesi yalnızca canlı okumaları gösterir (içe aktarılanlar sonuçlarda, sporcu detayında ve Canlı Geçişler penceresinde görünür).

Sınandı: 347/347 otomatik test (Release; Protocol 35, Racing 139, Storage 44, Reader 15, App 114; yeni `Revizyon15BTests` 12, `Revizyon15BStorageTests` 4, `Revizyon15BAppTests` 7). Release EXE ile `--r15b` 11/11 [OK]. Önceki revizyonlar (Debug): R15 10/10, R14 20/20, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-03 — Sürüm 0.7.3: Revizyon 15 — Lap Type, Cumulative ve F.Lap

Kullanıcı talebi: mesafe düzenleme penceresine Lap Type, Min / Max Lap Time ve Lap Distance alanları; ana tabloda F.Lap sütunu. Resmi Gun Time ve Mat Time değişmez. (Referans görsel bu kez de iletilmedi.)

Değişti:
- **Mesafe Düzenle penceresi (sol):** Mesafe adı, uzunluk, **Gun Time** (resmi start; salt okunur, Manuel Start'tan değişir), Durum ve yeni "ARA SÜRE VE ETAP" bölümü: **Select Lap Type** (Cumulative — varsayılan / Lap Time), **Başlangıç** (Gun Time / Mat Time), **Min Lap Time**, **Max Lap Time** (ss:dd:sn; 00:00:00 = sınır yok), **Lap Distance (m)** (0 = kullanılmıyor). Sağdaki Start → TP → Finish yapısı aynı.
- **Cumulative:** ara süre = geçiş − başlangıç (Gun Time ya da sporcunun start matı). Varsayılan (Cumulative + Gun) önceki ara sürelerle birebir aynıdır.
- **Lap Time:** her ara nokta için bir önceki noktadan geçen süre (ör. 5K 25:00, 10K 23:00, 15K 24:00). Önceki noktada geçiş yoksa o etap boş kalır; eksik geçişten tahmini süre üretilmez.
- **F.Lap sütunu** (ana tablo: Gun Time, Mat Time, F.Lap, ara süreler): sporcunun start matı geçişinden parkurdaki ilk sonraki noktaya kadar geçen süre. Start matı ya da o noktadaki geçiş yoksa boş. Kural tek yerde (`LapCalculator.FirstLap`), kolayca değiştirilebilir.
- **Min / Max Lap Time:** sınır dışındaki etaplar tabloda ⚠ ile işaretlenir; ham okuma silinmez, resmi sonuç değişmez. Min Lap Time önceki kuralını da sürdürür (bu süreden önceki finish okumaları sayılmaz).
- Ayarlar mesafe başına bağımsızdır, Kaydet ile yarış dosyasına yazılır, kapatıp açınca korunur (yarış dosyası **şema 9**; eski dosyalar açılışta kendiliğinden yükseltilir, varsayılan Cumulative / Gun / sınır yok).
- Hesap motordaki ham geçişlerden her yeniden hesapta yapılır; sonradan yüklenen offline TP verileri de hesaba girer. Parkur kaydı (nokta sırası) da hesabı günceller.
- Yeni tanılama `--r15`.

Bilinen sınırlar: Lap Distance şimdilik yalnızca kaydedilir, hesaplamada kullanılmaz. Excel / PDF / CSV dışa aktarma ara süreleri eskisi gibi (Cumulative, Gun Time'dan) verir. Yeni Mesafe iletişim penceresi en kısa turu hâlâ saniye olarak sorar. Daha önce Min Lap Time girilmiş mesafelerde bu süreden kısa etaplar artık ⚠ ile işaretlenir.

Sınandı: 324/324 otomatik test (Release; Protocol 35, Racing 127, Storage 40, Reader 15, App 107; yeni `Revizyon15Tests`, `Revizyon15StorageTests`, `Revizyon15AppTests`). Release EXE ile `--r15` 10/10 [OK]. Önceki revizyonlar (Debug): R14 20/20, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-03 — Sürüm 0.7.2: Revizyon 14 (güncelleme) — Mesafe kartı üzerinden tek tek düzenleme

Kullanıcı talebi: genel "Düzenle" yaklaşımı yerine her mesafe kartının sağ üst köşesinde kendi düzenleme ikonu; ikon yalnızca o mesafenin küçük düzenleme penceresini açsın. (Referans görsel bu kez de iletilmedi.)

Değişti:
- **Kart başına düzenleme ikonu** (kalem, turuncu): her mesafe kartının sağ üst köşesinde, aç/kapat okunun yanında. "Tüm Sporcular" kartında yok. Karta çift tıklama da aynı pencereyi açar.
- **Küçük Mesafe Düzenle penceresi** (yalnızca o mesafe; başlık "Mesafe Düzenle — <ad>"): solda yalnızca mesafe adı, uzunluk (= Finish km), durum / resmi start bilgisi ve sayılar; sağda Start → ara noktalar → Finish. Mesafe listesi, tur ve en kısa tur alanları bu pencerede yok (değerleri değişmeden korunur). Nokta kuralları ve kayıt sonrası güncellemeler 0.7.1 ile aynı.
- **Genel "Düzenle" düğmesi kaldırıldı.** Kullanıcının seçimiyle Mesafeler başlığında sade bir **Mesafe Yönetimi** ikonu (dişli) kaldı: yeni mesafe / yarış grubu, sil, sporculara ata ve grup adı burada (bu işlevler başka yerden erişilemediği için).

Sınandı: 307/307 otomatik test (Release). Release EXE ile `--r14` 20/20 [OK] (yeni: kart ikonları ve küçük pencere denetimi). Önceki revizyonlar (Debug): R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18.

## 2026-12-03 — Sürüm 0.7.1: Revizyon 14 — Mesafe Düzenle penceresi

Kullanıcı talebi: Mesafeler > Düzenle bağımsız, iki bölmeli bir düzenleme penceresi açsın; solda mesafe bilgileri, sağda o mesafenin kontrol noktaları (Start → ara TP'ler → Finish). Yalnızca Mesafe Düzenle penceresi değişti; ana ekran, Tag List, StartList, sporcu eşleştirme ve reader yönetimi değişmedi. (Kullanıcının bahsettiği "eski program" örnek görseli iletilmedi; tasarım yazılı tarife göre yapıldı.)

Değişti:
- **Mesafeler > Düzenle** (ve karttaki kalem düğmesi) yeni **Mesafe Düzenle** penceresini açar (`DistanceEditorWindow`). Eski tablo görünümlü Düzenle penceresi ve ayrı parkur düzenleme penceresi (`CourseEditorDialog`) bu pencerede birleşti.
- **Sol bölme:** mesafe / yarış grubu listesi (+ Yeni, Sil, Sporculara Ata… — mevcut pencereler kullanılır), Mesafe adı, Uzunluk (km), Tur, En kısa tur; Durum (Başladı · resmi start · geçen süre ya da Başlamadı) ve kayıtlı / start / finish sayıları.
- **Sağ bölme:** noktalar sırayla; her satırda sıra, ▲▼, nokta adı, tür, km ve sil simgesi; "+ Ara Nokta Ekle". **Start ve Finish sabit:** silinemez, taşınamaz, türü değişmez (kilit simgesi); Start 0 km; Finish her zaman en sonda ve km'si mesafe uzunluğudur (soldaki Uzunluk alanından). Ara noktalar serbest adlı, kullanıcı km'si ile eklenir, km sırasına göre Finish'in önüne yerleşir.
- **Kurallar** (`EventRuntime.ValidateDistanceCourse`): aynı ad iki kez kullanılamaz (büyük/küçük harf duyarsız); km negatif olamaz; ara noktanın km'si girilmeli (0'dan büyük) ve Finish'i geçemez; Finish km'si mesafe uzunluğuyla aynı; km değerleri sırayla artmalı. Hata pencerede kırmızı açıklamayla gösterilir, hiçbir şey kaydedilmez.
- **Kaydet** sonrası sol kartın TP satırları, ana tablodaki km (ara geçiş) sütunları ve Canlı Geçişler yapısı kendiliğinden yenilenir. Kaydedilmemiş değişiklik varken başka mesafeye geçince ya da pencere kapatılınca Kaydet / Bırak / İptal sorulur.
- Parkurdan çıkarılan ara nokta yarıştan silinmez; reader atamaları, ham okumalar ve özgün reader zamanları değişmez.
- Yeni tanılama `--r14`.

Sınandı: 307/307 otomatik test (Release; Protocol 35, Racing 114, Storage 38, Reader 15, App 105; yeni `Revizyon14AppTests`). Release EXE ile `--r14` 19/19 [OK]. Önceki revizyonlar: R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 kalıcılık 6/6 + 18/18 (Debug).

## 2026-12-03 — Sürüm 0.7.0: Revizyon 13 — Kritik veri kalıcılığı hatası

Kullanıcı bildirimi: 0.6.9'da yeni yarış oluşturulup Tag List ve StartList yüklendikten sonra program kapatılıp açıldığında veriler kayboluyordu.

**Gerçek neden:** veriler kaybolmuyordu. Her işlem zaten anında yarış dosyasına (SQLite, `journal_mode=WAL`, `synchronous=FULL`) yazılıyor ve son açık yarışın yolu `ayarlar.json` içine (`LastEventPath`) kaydediliyordu; ancak program açılışta bu ayarı **hiç okumuyordu**. Bu yüzden program her açılışta yarış seçilmemiş boş ekranla başlıyordu; kullanıcı "Yeni Yarış" ile tekrar başladığında aynı ad için yeni dosya oluşuyordu (`test (6)`, `test (7)`, `test (8)`…). Önceki veriler diskte eksiksiz duruyor (kurtarılabilir; "Yarış Aç" ile ya da 0.7.0 ile otomatik açılır).

Değişti:
- **Açılışta son açık yarış otomatik yüklenir** (`MainViewModel.OpenLastEventAsync`, `App.StartupAsync`): Tag List, StartList, sporcu tablosu, mesafeler, gruplar, kategoriler, parkur / TP, reader ve bilgisayar atamaları, Gun Time, manuel zamanlar, ham okumalar; sonuçlar ve kart sayaçları ham okumalardan yeniden hesaplanır. Yeniden içe aktarma yapılmadığı için mükerrer sporcu / chip oluşmaz.
- Son yarış dosyası bulunamazsa ya da açılamazsa **yeni / boş veritabanı oluşturulmaz**, mevcut dosya silinmez veya değiştirilmez, ayar silinmez; durum günlüğe ayrıntılı yazılır, durum çubuğunda ve (açılamadıysa) pencerede bildirilir. Program boş ekranla başlar; yarış "Yarış Aç" ile seçilebilir.
- Veri konumu değişmedi; EXE'den bağımsız kalıcı klasör: `%LOCALAPPDATA%\TimingControlCenter\yarislar\gercek\<yarış adı>.tcc` (bu bilgisayarda `C:\Users\hazır2\AppData\Local\TimingControlCenter\yarislar\gercek\`; simülasyon yarışları `...\yarislar\simulasyon\`), ayarlar `%LOCALAPPDATA%\TimingControlCenter\ayarlar.json`. Yeni EXE sürümleri bu klasördeki yarışları kullanır.
- Yeni tanılama: `--r13-create` / `--r13-verify` (ayrı süreçlerle uçtan uca kalıcılık; yalnızca ayrı `--data-root` klasöründe çalışır, kullanıcının gerçek verisine dokunmaz).

Sınandı: 303/303 otomatik test (Release; Protocol 35, Racing 114, Storage 38, Reader 15, App 101). Release EXE ile uçtan uca: normal kapanış → yeni süreçte açılış (461 satırlık durum özeti aynen), zorla kapatma (`Stop-Process -Force`) → yeni süreçte açılış (aynen), 0.6.9 ile oluşturulmuş gerçek yarış dosyasının kopyası 0.7.0'da otomatik açıldı (200 sporcu, 3 mesafe). Simülasyon yarışı zorla kapatıldıktan sonra 6.619 ham okumanın tamamı geri yüklendi. Önceki revizyon tanılamaları: R12 6/6, R10 8/8, R03 15/15, R05 24/24, R06 25/25, senaryolar 12/12.

## 2026-12-03 — Sürüm 0.6.9: Revizyon 12 — Mesafe kartlarının sadeleştirilmesi

Kullanıcı talebi: ana ekrandaki sol Mesafeler paneli sade ve kompakt olsun; kartta bağlantı göstergesi, geçen süre, açılır TP satırları ve TP sporcu sayaçları. Yalnızca Mesafeler panelinin görünümü, bağlantı göstergeleri ve TP sayaçları değişti. (Revizyon 11 iletilmedi; bu sürüm 0.6.8'in üzerine yapıldı.)

Değişti:
- **Panel**: yalnızca Tüm Sporcular ve parkur mesafesi kartları görünür. Üstte yalnızca **Düzenle** düğmesi; Ekle, Sil ve "Mesafe / Grup…" düğmeleri ile alttaki "Genel Yarış İstatistiği" bloğu kaldırıldı. Yarış grubu, Kayıtsız ve Mesafesi Atanmamış kartları panelde gösterilmiyor; süzgeç altyapısı ve verileri değişmedi.
- **Düzenle penceresi** ("Mesafeler"): mesafe ve yarış grubu listesi (tür, ad, uzunluk, sporcu sayısı); + Yeni Mesafe / Grup, Düzenle (parkur; mevcut Mesafe ve Parkur ekranı, grup için ad), Sil (sporcu ve chip silinmez), Sporculara Mesafe / Grup Ata (tablodaki işaretli sporculara). Hiçbir menüden açılmayan eski "Yarışlar" penceresinin yerini aldı (kod tekrarı yok). Karta çift tıklamak o mesafenin parkur ekranını açmaya devam eder.
- **Mesafe kartı**: solda yuvarlak bağlantı göstergesi, mesafe adı, sağda aç/kapat oku; başlığın altında ince turuncu çizgi; ortada resmi starttan beri geçen süre (ss:dd:sn; yarış başlamadıysa `--:--:--`, resmi start saati ipucunda); en altta üç ikon ve sayı: kayıtlı sporcu, start alan, finish yapan. "YARIŞTA" etiketi, "parkur · km" satırı ve "Start: …" satırı kaldırıldı. Kartın kalem düğmesi kaldırıldı (parkur Düzenle penceresinden ya da çift tıklamayla).
- **Bağlantı göstergesi**: gerekli reader'lar = mesafenin parkur noktalarına atanmış, etkin ve bu mesafeye (ya da tüm mesafelere) bağlı reader'lar (yedekler dahil). Hepsi doğrulanmış bağlantıdaysa yeşil; biri bile bağlı değil / bağlanıyor / IP-port girilmemişse ya da parkura hiç reader atanmamışsa kırmızı. Durum reader'ların gerçek bağlantı durumundan alınır. Simülasyon yarışında gösterge gri ("Simülasyon: sanal reader'lar, gerçek bağlantı değil").
- **Açılır TP satırları**: ok açılınca parkur noktaları ince kenarlıklı satırlar olarak alt alta; solda nokta ikonu (Start / TP / Finish) ve adı, sağda sayı. Noktalar mesafenin parkur tanımından gelir; sabit km noktası üretilmez. Tür, km ve reader ataması satırın ipucunda. Açık kartlar 2 sn'de bir, yalnızca değişen satırlar yerinde güncellenir.
- **TP sporcu sayaçları** artık yalnızca **geçerli** geçişleri sayar (sonuç hesabıyla aynı kurallar): Start = geçerli start matı geçişi (Mat Time'da kullanılan; starttan çok önceki ısınma okumaları sayılmaz); ara TP = resmi starttan sonraki geçiş; Finish = geçerli finish yapan (gerekli tur tamamlanmış; Finish satırı = kartın finish sayısı). Resmi start yoksa geçerli geçiş yoktur (0). Tekrar okumalar sayıyı artırmaz; her sporcu bir noktada bir kez sayılır. Sayaçlar ham okumalardan beslendiği için sonradan eklenen okumalar da yansır. 0.6.8'de sayaç "en az bir okuma" sayıyordu.
- `derle.ps1`: PATH'te yalnızca .NET çalışma zamanı (SDK'sız) varsa kullanıcı klasöründeki .NET 10 SDK'sını kullanır (VS Code terminalinde "No .NET SDKs were found" hatası).

Değişmedi: Tag List, başlangıç listesi, sporcu eşleştirme, Gun Time, Mat Time, sonuç ve sıralama hesabı, parkur düzenleme ekranı.

Not: çevrimdışı ara nokta dosyalarını içe aktaran bir işlev programda henüz yok; bu revizyonda eklenmedi. Böyle kayıtlar ham okuma olarak işlendiğinde sayaçlar kendiliğinden güncellenir (otomatik testle sınandı).

Performans: mesafe kartlarının bağlantı göstergesi parkuru 2 sn'de bir okur; parkur satırları artık bellekte tutulur (`EventDatabase.GetCoursePoints`, parkura yazan her işlemde yenilenir). İlk derlemede her okuma veritabanı kilidini beklediği için kart süzme 500–1.000 ms donuyordu (R06 tanılaması yakaladı); düzeltmeden sonra 146 / 214 ms (0.6.8 ile aynı).
Test düzeltmesi: `Bilinmeyen_chip_senaryosu…` testi her chip'in ikinci okumasını beklemeden denetliyordu (yük altında ara sıra başarısız); bekleme koşulu düzeltildi (yalnızca test kodu).
Sınandı: 301/301 otomatik test (Release; Protocol 35, Racing 114, Storage 37, Reader 15, App 100). Release EXE tanılamaları: R12 6/6, R10 8/8, R03 15/15, R05 24/24, R06 25/25, senaryolar 12/12 GEÇTİ. Gerçek reader ile yeşil gösterge yalnızca birim testleriyle doğrulandı.
## 2026-12-03 — Sürüm 0.6.8: Revizyon 10 — Mesafe kartlarında açılır TP / kontrol noktası yapısı

Kullanıcı talebi: sol paneldeki mesafe kartları açılıp kapanabilsin, içinde Start / TP / Finish noktaları görünsün; her mesafenin parkuru (noktalar, km, sıra, tür) ayrı bir ekranda düzenlenebilsin. Yalnızca sol mesafe kartları ve mesafe bazlı parkur düzenleme akışı değişti.

Değişti:
- **Açılır mesafe kartı**: her parkur mesafesi kartının sağ üstünde aç/kapat oku ve düzenle (kalem) düğmesi. Açılınca kartın altında parkur listesi: nokta adı, reader ataması (yoksa "Atanmadı"), tür (START / TP / FINISH), km ve geçiş sayısı (o mesafeden o noktadan en az bir kez geçen sporcu; açık kartlarda 2 sn'de bir tazelenir). Kartlar kapalı başlar, kompakt kalır; animasyon yok. Ok düğmesi kartı seçmez, süzgeci değiştirmez; karta tıklamak sporcu tablosunu eskisi gibi süzer. Tüm Sporcular, Kayıtsız, Mesafesi Atanmamış ve yarış grubu kartlarında bu düğmeler yok.
- **Mesafe ve Parkur düzenleme ekranı** (kalem düğmesi, üstteki "Düzenle" ya da karta çift tıklama): mesafe adı, uzunluk, tur, en kısa süre; parkur tablosunda nokta adı, tür (Start / TP / Finish) ve km doğrudan düzenlenir. Düğmeler: + TP Ekle (Finish'in önüne), + Start, + Finish, Sil, ▲ Yukarı, ▼ Aşağı, mevcut (başka mesafede kullanılan) noktayı ekle. Denetim: ad boş/yinelenen olamaz, sıra Start → TP → Finish, km sırayla artmalı.
- **Ortak nokta kuralı**: parkur fiziksel zaman noktalarına başvurur. Sıra ve km mesafeye özeldir; nokta adı ve türü noktanın kendisine aittir — aynı nokta başka mesafelerin parkurunda da varsa değişiklik onlara da yansır (ekran "Diğer mesafeler" sütununda gösterir ve kaydetmeden önce onay ister). Yeni bir noktaya var olan bir noktanın adı verilirse o nokta ortak kullanılır.
- **"Sil" noktayı yalnızca o mesafenin parkurundan çıkarır**: nokta, reader atamaları ve ham okumalar silinmez (noktanın yarıştan tamamen silinmesi yine Reader Yönetimi'nden).
- Düzenlenmemiş mesafe, yarışın tüm noktalarını gösterir ("Parkur henüz düzenlenmedi" notu); Finish km'si mesafe uzunluğundan gelir.
- Yarış dosyası şema 8: `course_points` tablosu (mesafe, nokta, sıra, km). Eski dosyalar açılışta kendiliğinden yükseltilir; veri silinmez. Mesafe ya da nokta silinince ilgili parkur satırları temizlenir.

Değişmedi: sonuç hesabı. Motor noktaları hâlâ türlerine göre tüm mesafelere uygular (Start = start matı, TP = ara süre, Finish = bitiş); parkur tanımı (km, sıra, noktanın parkurda olup olmaması) Gun/Mat süresini ve sıralamayı değiştirmez. Nokta türü değiştirilirse sonuçlar ham okumalardan yeniden hesaplanır (önceki sürümlerdeki Reader Yönetimi davranışıyla aynı).

İkinci referans görsel iletilmedi; tasarım mevcut koyu tema ve turuncu vurgu ile yapıldı.

Sınandı: 294 / 294 otomatik test (Release; Protocol 35, Racing 111, Storage 36, Reader 15, App 97). Yeni: `Revizyon10Tests`, `Revizyon10StorageTests`, `Revizyon10AppTests`. Tanılama: Release EXE 0.6.8 ile `--r10` 8/8 (kart kapalı başlar; Marathon açılınca 10 nokta, reader adları, km ve geçiş sayıları; seçili kart/süzgeç değişmez; düzenleme ekranında "+ TP Ekle" Finish'in önüne ekler; kaydet → parkur ve kart güncellendi; bitirmiş sporcuların Gun/Mat süresi aynı; ham okumalar ve 20 reader ataması değişmedi; kart yeniden kapanır), senaryolar 12/12. Debug EXE ile gerileme: `--r03` 15/15, `--r05` 25/25, `--r06` 25/25 (ilk çalıştırmada 24/25: "toplu yarış grubu ataması" kontrolü canlı simülasyon sürerken önce/sonra sonuç karşılaştırdığı için bir sporcunun durumu arada değişti; R10 bu koda dokunmuyor, yeniden çalıştırmada geçti). Ekran görüntüleri: `docs/ekran-mesafe-parkur-acik.png`, `docs/ekran-parkur-duzenleme.png`.
## 2026-12-03 — Sürüm 0.6.7: Revizyon 09 — Gun Time, Mat Time ve tablo görünümü

Kullanıcı talebi: Gun Time ve Mat Time yan yana; Chip Time adı Mat Time; Excel benzeri tablo görünümü. Yalnızca zaman sütunları, ilgili hesaplama ve tablo görünümü değişti.

Değişti:
- **Gun Time** = geçerli finish geçişi − sporcunun yarış grubunun resmi start zamanı. Resmi start ya da finish yoksa boş. Resmi start tek noktadan çözülür (`RaceEngine.OfficialStartOf` / `GetOfficialStart`): şimdilik parkur mesafesinin start zamanı (farklı mesafeler farklı start alabilir). Gruba özel start zamanı Manuel Start ekranıyla eklenecek; bu sürümde yok.
- **Mat Time** (eski adıyla Chip Time) = geçerli finish matı geçişi − sporcunun kendi geçerli start matı geçişi. **Kural değişikliği:** 2026-12-02'de onaylanan "start okuması yoksa chip time = gun time, `*`" kuralı kaldırıldı; start matı okuması yoksa Mat Time **boş** bırakılır, tahmin edilmez, `*` işareti yok. Resmi start yoksa geçerli start/finish geçişi belirlenemediği için iki süre de boş.
- Sıralama Gun Time'a göre; eşitlikte Mat Time (Mat Time'ı boş olan sona), sonra göğüs no.
- Tekrar eden mat okumaları tek geçiş sayılır (değişmedi); ham okumalar ve cihaz çözünürlüğü (1/100 sn) korunur.
- **Adlar ve sıra:** ana tablo, sporcu detayı, Canlı Geçişler (Canlı Geçişler ve Koşu Listesi sekmeleri), Excel, PDF ve CSV çıktılarında "Mat Time" (CSV başlığı `mat_time`). Ana tabloda sıra: Gun Time, Mat Time, ardından ara geçiş süreleri; İlk/Son geçiş saatleri ara geçişlerin arkasına alındı. Kayıtlı sütun ayarlarındaki eski `ChipTime` anahtarı bir kez `MatTime`a taşınır (genişlik, gizlilik, sıralama korunur); Mat Time ve ara geçişler Gun Time'ın arkasına yerleştirilir. Yeni yarışın ara nokta sütunları da bu bloğa eklenir.
- **Excel benzeri tablo** (ana tablo, Canlı Geçişler, Koşu Listesi): tüm ızgara çizgileri ince, yarı saydam beyaz; başlıklar kalın; kompakt satırlar; zaman değerleri sağa hizalı, eşit genişlikli yazı; hafif almaşık satır rengi; seçili satır turuncu; yatay/dikey kaydırma ve sütun genişliği ayarı. Koyu antrasit + turuncu tema korunur (`ExcelGrid` stili, `GridLook.Apply`).
- Ayarlar → Zaman Biçimi'nde "Chip Time biçimi" → "Mat Time biçimi" (ayar dosyasındaki ad değişmedi).

Sınandı: 284 / 284 otomatik test (Release; Racing 110, Storage 33, App 91). Yeni: `Revizyon09Tests` (8 durum; örnek 09:00:00 / 09:02:15 / 12:30:00 → Gun 3:30:00, Mat 3:27:45), `Revizyon09SettingsTests` (2 durum). Eski kurala dayanan testler yeni kurala uyarlandı. Tanılama (Release EXE): senaryolar 12/12, Canlı Geçişler tutarlılığı (Gun/Mat motorla aynı), `--r03` 15/15, `--r05` 24/24, `--r06` 25/25.

## 2026-12-03 — Sürüm 0.6.6: Revizyon 08 (kesin gereksinimler) — Otomatik Tag List kontrolü

Kullanıcı talebi: Tag List Veri Kontrolü, kullandığımız TagMap.txt biçimine göre otomatik çalışsın; tekrar okunan chip varsa onay kesinlikle verilmesin. Yalnızca bu ekran ve onun onay adımı değişti; başlangıç listesi eşleştirmesi ve diğer modüller aynı.

Değişti:
- **Biçim tanıma (TagMap.txt)**: ilk satır her zaman başlık; `Num` = göğüs no, `Tag` = Chip ID (büyük/küçük harf ve sütun sırası önemsiz). Ayırıcı otomatik (sekme, `;`, `,`, `|`; bunlar yoksa boşluk). Num ve Tag bulunamazsa sütun tahmini yapılmaz: "Dosya desteklenen Tag List biçiminde değil" mesajı, onay kapalı, hata kaydı. 0.6.5'teki içerikten tahmin eden algılama kaldırıldı.
- **Kaldırıldı**: satır sütunu, başlık kutusu, ayırıcı seçimi, chip/göğüs no sütun seçimleri ve açıklamaları, çakışma kartları, fazladan tekrar okuma kartı, geçersiz chip ve boş kayıt kartları/metni, ekrandaki dosya boyutu, SHA-256, biçim/kodlama satırı (bilgiler günlükte ve yarış dosyasında saklanmaya devam ediyor).
- **Sol tablo**: yalnızca GÖĞÜS NO ve CHIP ID; başlık satırı ve boş satırlar gösterilmez; dosyadaki tüm kayıtlar.
- **Sağ panel**: üç gösterge — toplam chip okuma kaydı, benzersiz chip sayısı, tekrar okunan chip sayısı; dosya açılır açılmaz hesaplanır.
- **Onay kuralı**: yalnızca toplam = benzersiz, tekrar okunan chip 0 ve arka plan kontrolleri hatasızsa yeşil "Tag List temiz. Tekrarlanan chip bulunamadı." ve düğme açık (ek soru yok). Tek bir tekrar okunan chip bile varsa kırmızı uyarı + "Tekrar okunan chipler" tablosu (Chip ID, göğüs no, kaç kez okutuldu); düğme kapalı, atlama yok, kayıtlar otomatik silinmez.
- **Arka plan kontrolleri** (kart yok; yalnızca hata varsa kırmızı "Hatalı kayıtlar" tablosu ve onay engeli): geçersiz chip, boş chip, boş/hatalı göğüs numarası (kural: 1–10 karakter, harf/rakam/tire), çakışan göğüs numarası (aynı chip farklı numara / aynı numara farklı chip), okunamayan kayıt, boş dosya. Dosya sonundaki (ve aradaki) tamamen boş satırlar sayılmaz, onayı engellemez.
- **Düzeltilmiş Dosyayı Yükle…** düğmesi: kullanıcı Tag List dosyasını düzeltip aynı pencereden yeniden yükler; önceki dosyanın kopyası silinmez.
- **Onay engeli çalışma zamanında da**: `EventRuntime.ApproveTagList` aynı kuralı uygular; hatalı/tekrarlı liste hiçbir yoldan onaylanamaz (günlüğe nedeniyle yazılır). Önceki sürümlerde çakışmalı numaralar "chipsiz satır" olarak eklenebiliyordu; artık onay reddedilir.
- Koşu listesi oluşturma (göğüs numaralarından Kayıtsız satırlar, Chip ID arka planda) değişmedi.

Sınandı: 274 / 274 otomatik test (Release; Racing 102, App 91). Yeni: 17 biçim/kontrol testi (`Revizyon08Tests`) ve 3 "tekrar okunan chip hiçbir koşulda onaylanamaz" testi (otomatik eşleştirme + tüm başlık/ayırıcı eşleştirmeleriyle doğrudan çağrı; dosya ve kayıtlar değişmez). Eski toleranslı onay testleri yeni kurala uyarlandı. Tanılama (Release EXE): `--r03` 15/15, `--r05` 25/25 (25.502 satırlık tekrarlı liste reddedildi, düzeltilmiş 25.001 satırlık liste yeniden yüklenip onaylandı), `--r06` 25/25.
## 2026-12-03 — Sürüm 0.6.5: Revizyon 08 — Tag List Veri Kontrolü ekranı sadeleştirildi

Kullanıcı talebi: ekran teknik seçim ekranı değil, hızlı tekrar okuma kontrolü gibi çalışsın. Yalnızca bu ekran değişti; diğer modüller ve tasarım dili korundu.

Kaldırıldı:
- Önizlemedeki "SATIR" sütunu; "Chip ID sütunu" ve "Göğüs no sütunu" seçimleri; "Aynı chip → farklı göğüs no" ve "Aynı göğüs no → farklı chip" kartları.
- Aynı gerekçeyle (teknik seçim istenmemesi): "İlk satır başlık satırı" kutusu ve "Ayırıcı" seçimi; sonuç sekmeleri (Göğüs No Çakışmaları, Geçersiz / Boş, Koşu Listesine Girecek).

Değişti:
- **Dosya yapısı otomatik algılanır** (`TagListFormatDetector`): chip sütunu = değerleri chip kuralına (12 hex karakter) uyan sütun; başlık satırı = ilk satırın chip hücresi chip değilse; göğüs no sütunu = kısa, rakam içeren, chip olmayan değerlerin sütunu. Başlık adları (Chip / Tag ID / EPC, Bib / Göğüs No / No) varsa önceliklidir. Ayırıcı zaten otomatik. Algılanan yapı üstte tek satırda yazılır. Chip ya da göğüs no sütunu bulunamazsa tahmin edilmez: kırmızı durum mesajı, onay kapalı, ayrıntı hata kayıtlarına yazılır.
- **Önizleme** yalnızca dosyadaki veri sütunlarını gösterir (başlık satırı ve boş satırlar önizlemede yok).
- **Sağ taraf**: durum şeridi + dört kart — Toplam chip okuma kaydı, Benzersiz chip sayısı, Birden fazla okutulan chip, Fazladan tekrar okuma (son ikisi vurgulu: temizse yeşil, tekrar varsa turuncu çerçeve). "Toplam chip okuma kaydı" geçerli chip okumalarıdır; böylece tekrar yoksa toplam = benzersiz.
- **Geçersiz chip ve boş satır** ikinci seviye: 0 ise tek satır soluk metin ("Geçersiz chip: 0 · boş satır: 0"); 0'dan büyükse turuncu uyarı satırı ve açılır "Uyarı ayrıntıları" tablosu (satır, değer, açıklama). Göğüs no çakışması ve numarasız chip de bu uyarı satırında gösterilir (kart yok).
- **Onay akışı**: toplam = benzersiz → yeşil "Tag List temiz" mesajı, düğme aktif, ek soru sorulmaz. Eşit değil → turuncu mesaj, "Tekrar okunan chipler" tablosu (Chip ID, kaç kez okundu, fazladan tekrar); onaylanabilir, onaydan önce durum bir kez daha yazılıp sorulur.
- Veri modeli değişmedi: koşu listesi göğüs numaralarından, Chip ID arka planda, tekrarlanan chip tek satır, özgün dosyanın kopyası yarış dosyasında, ham veri değişmez.

Sınandı: 260 / 260 otomatik test (Release; 7 yeni: yapı algılama ve tekrar okuma). Tanılama (Release EXE): `--r06` 25/25 (temiz liste, ek soru sorulmadan onay), `--r05` hatasız (25.502 satır, 500 tekrar okuma, otomatik algılama, en uzun arayüz beklemesi 228 ms debug), `--r03` 13/13 (debug; algılanan yapı denetimi eklendi).
## 2026-12-03 — Sürüm 0.6.4: Veri modeli — parkur mesafesi, yarış grubu ve yaş kategorisi ayrı alanlar

Kullanıcı kararı (0.6.3 sonrası): bir sporcu aynı anda bir parkur mesafesine, bir yarış grubuna ve bir yaş kategorisine sahip olabilmeli; üçü birbirinden bağımsız. Parkur, reader ataması ve başlangıç saati fonksiyonları geliştirilmedi.

Değişti:
- **Veri modeli**: sporcu kaydında üç ayrı alan — **Course Distance** (parkur mesafesi; sonuç hesabı buna göre), **Race Group** (Genel, Elite, Wheelchair…; yeni `race_groups` tablosu ve `athletes.group_id`), **Age Category** (metin, olduğu gibi). Aynı parkurda birden çok grup olabilir; bir grup birden çok parkurda kullanılabilir. Grup ve mesafe adları sabit değildir, kullanıcı düzenler. (Başlangıç saati henüz yok; ileride grup başına verilebilmesi için grup ayrı kayıt olarak tutuluyor.)
- 0.6.3'teki "mesafe türü = yarış grubu" yaklaşımı kaldırıldı. **Yarış dosyası şema 7**: eski dosya açılırken "yarış grubu" türündeki mesafe kayıtları yarış grubuna dönüştürülür; o kayda bağlı sporcuların grubu korunur, parkur mesafesi bilinmediği için **boş bırakılır** (tahmin edilmez). Sporcu, göğüs no, Chip ID, Tag List ve ham okumalar silinmez; dönüştürülen grupların adları yarış dosyasına not edilir.
- **Veri → İçe Aktar**: sütun eşleştirmede ayrı alanlar — "Parkur mesafesi", "Yarış grubu", "Kategori (yaş kategorisi)". Öneriler: Mesafe/Parkur/Distance → parkur mesafesi; Yarış Grubu/Grup/Race Group → yarış grubu; Kategori/Category → yaş kategorisi. Her biri yalnızca kendi sütunundan alınır; boşsa yeni kayıtta atanmaz, mevcut kayıtta korunur; birinden diğeri çıkarılmaz. Grup adları da büyük/küçük harf ve boşluk duyarsız eşleşir; tekrar yüklemede mükerrer grup oluşmaz. Önizleme ve eşleştirme raporunda GRUP sütunu.
- **Sol panel**: önce parkur mesafeleri (parkur · km), sonra yarış grupları (yarış grubu) kartları; her grubun kayıtlı / start / finish sayısı veritabanı kayıtlarından. Grup kartına tıklayınca ana tablo o gruba süzülür. Ana tabloda yeni **GRUP** sütunu (Sütunlar menüsünden gizlenebilir).
- **Ekle**: tür seçilir (parkur mesafesi ya da yarış grubu). **Düzenle**: seçili mesafe ya da grup. **Sil**: grup silinince sporcular, parkur mesafeleri, chip ve ham okumalar silinmez; yalnızca grupları boş kalır.
- **Mesafe / Grup…** (panel ve sağ tık): seçili sporculara parkur mesafesi ve/veya yarış grubu toplu atanır ("değiştirme" seçeneğiyle biri olduğu gibi bırakılabilir). Grup ataması sonuçları yeniden hesaplamaz (grup süreyi etkilemez).
- Sporcu düzenleme penceresinde "Yarış grubu" alanı; pencerede olmayan alanlar (doğum tarihi vb.) kayıtta artık korunuyor (önceden kaydedince siliniyordu).
- Simülasyon örnek verisi: Elites/Wheelchair artık Marathon parkurunda Elite/Wheelchair yarış grubu; diğerleri Genel.

Sınandı: 253 / 253 otomatik test (Release). Tanılama: `--r06` 23/23 (Release EXE), `--r05` 22/22, `--r04` 20/20, `--r03` 12/12.

## 2026-12-03 — Sürüm 0.6.3: Revizyon 06 — Mesafe ve kategori yönetimi

Kullanıcı talebi: mesafelerin başlangıç listesinden otomatik oluşturulması, sol panelde mesafe bazlı sayılar ve süzme, mesafelerin elle düzenlenmesi, kategori/cinsiyet süzgeçleri, veri bütünlüğü; içe/dışa aktarma donmasının yeniden sınanması. Parkur, km kontrol noktaları, reader ataması ve yarış başlangıcına dokunulmadı; yeni sol navigasyon sekmesi eklenmedi; tasarım korundu.

Değişti:
- **Veri → İçe Aktar**: Excel'deki mesafe / yarış grubu sütunundaki her farklı ad (Marathon, Half Marathon, 15K, 10K, Elites, Wheelchair…; sabit liste yok) bir mesafe olarak oluşturulur. Ad karşılaştırması büyük/küçük harf ve fazla boşluk duyarsız ("half  marathon" = "Half Marathon"); aynı liste tekrar yüklenince mükerrer mesafe oluşmaz. Sütun eşleştirme ekranında alan adı "Yarış mesafesi / yarış grubu"; "Yarış Grubu", "Grup", "Race Group" başlıkları kendiliğinden önerilir.
- **Mesafe kendiliğinden atanmaz**: mesafesi boş sporcu "Mesafesi Atanmamış" kalır. Önceki sürümlerdeki gizli "Genel" mesafe artık oluşturulmaz; Tag List onayıyla açılan Kayıtsız satırlar da mesafesizdir.
- **Sol panel**: Tüm Sporcular, her mesafe (ad, tür/uzunluk, kayıtlı / start / finish), **Kayıtsız** (başlangıç listesinde bilgisi olmayan) ve **Mesafesi Atanmamış** (kayıtlı ama mesafe boş) ayrı kartlar. Sayılar veritabanından yüklenen kayıtlardan hesaplanır; yarış başlamadan start/finish 0. Karta tıklamak ana tabloyu süzer.
- **Elle düzenleme**: panelin üstünde "Ekle" ve "Düzenle"; mesafe oluşturma, ad değiştirme, uzunluk (km), tür (**Parkur mesafesi** ya da **Yarış grubu** — Elites, Wheelchair gibi gruplar fiziksel parkurdan ayrı tutulur). Aynı adla ikinci mesafe reddedilir. Panelin altında "Mesafe Ata…" ve tablo sağ tık "Mesafe ata…": seçili/işaretli sporculara toplu mesafe atama ya da mesafeyi kaldırma (arka planda, ilerleme penceresiyle).
- **Mesafe silme**: sporcular, chip bağlantıları ve ham okumalar silinmez; o mesafedeki sporcular "Mesafesi Atanmamış"a geçer (onay penceresinde sayı yazılır).
- **Kategori**: Excel'de varsa alınır, yoksa boş kalır; yaş kategorisi hesaplanmaz. Kategori ve cinsiyet süzgeçleri mesafe kartıyla birlikte çalışır.
- Panel başlığı "MESAFELER" olarak kısaltıldı (Ekle düğmesi kesiliyordu).
- Yarış dosyası şema 6 (mesafe türü sütunu); eski dosyalar açılırken kendiliğinden yükseltilir, veri silinmez.

Sınandı (donma): `--r04` İçe/Dışa Aktar akışları (100.000 kayıt okuma/eşleştirme/kayıt, XLSX ve PDF çıktısı, iptaller) yeniden çalıştırıldı: 20/20 OK; işler sırasında en uzun arayüz beklemesi 0–109 ms. Yeni donma bulunmadı. Kalan bilinen davranış: kayıt ya da mesafe değişikliğinden sonra ana tablonun bir kez yeniden yüklenmesi (6.300 satırda 0,2–0,5 sn).

Eklendi:
- Tanılama: `--r06 <klasör>` (yalnızca `--demo` simülasyon yarışında).
## 2026-12-03 — Sürüm 0.6.2: Revizyon 05 — Tag List ve başlangıç listesi entegrasyonu

Kullanıcı talebi: koşu listesinin Tag List göğüs numaralarından oluşturulması, Chip ID'nin ana tablolarda gizlenmesi, Excel başlangıç listesinin göğüs numarasıyla mevcut satırları güncellemesi, Canlı Geçişler'in otomatik güncellenmesi. Yalnızca bu revizyondaki değişiklikler yapıldı; tasarım ve Revizyon 04 donma düzeltmeleri korundu.

Değişti:
- **Tag List onayı**: koşu listesi artık göğüs numaralarından oluşur — her benzersiz göğüs no bir satır, küçükten büyüğe (sayısal; sayı olmayanlar sonda). Ad Soyad "Kayıtsız"; mesafe, kategori, ülke, kulüp, dereceler boş. Numara uydurulmaz, chip sırasından tahmin edilmez, mevcut numara ikinci kez eklenmez. Göğüs no sütunu seçilmeden onay verilmez. Göğüs numarası yazılmamış chipler satır oluşturmaz (chip kaydı saklanır). Çakışan numaralara (bir numara → birden çok chip / bir chip → birden çok numara) satır açılır ama chip bağlanmaz; raporlanır. Onay arka planda, % ilerlemeyle yapılır.
- "Kayıtsız" yalnızca görüntü etiketidir; veritabanına yazılmaz (ad/soyad boş kalır).
- **Chip ID** sütunu ana sporcu tablosundan ve Koşu Listesi'nden kaldırıldı; veritabanında, Ham Chip Verileri'nde, Bilinmeyen Chipler'de, hata kayıtlarında ve sağ tık "Chip ID'yi kopyala"da duruyor. Koşu Listesi'nde chip ile arama sürüyor.
- **Veri → İçe Aktar**: yarışta onaylı Tag List varsa yalnızca göğüs numarası eşleşen mevcut satırlar güncellenir (Kayıtsız → ad soyad, mesafe, cinsiyet, kategori, ülke, kulüp…); yeni satır açılmaz, Chip ID bağlantısı ve ham geçişler korunur. Tag List'te olmayan numaralar eklenmez, ayrı sekmede raporlanır. Aynı liste tekrar yüklenince mükerrer kayıt oluşmaz. Onaylı Tag List yoksa önceki davranış (yeni kayıt ekleme) sürer.
- İçe aktarma raporu ve bitiş özeti: toplam Tag List kaydı, içe aktarılan sporcu, başarıyla eşleşen, Kayıtsız kalan göğüs no, Tag List'te bulunamayan, tekrarlanan/çakışan göğüs no.
- **Canlı Geçişler**: Kayıtsız chipin geçişi göğüs numarası ve "Kayıtsız" ile görünür; içe aktarmadan sonra önceki geçişler sporcuya bağlanır; Koşu Listesi ana ekranda ve ayrı pencerede otomatik yenilenir.

Düzeltildi (donma):
- Canlı Geçişler penceresi 25.000 satırlık Koşu Listesi ile ~10 sn donuyordu (satırlar tek tek ekleniyordu); liste artık tek seferde bağlanıyor (~0,6 sn).
- Tag List penceresi: dosya okuma ve analiz arka planda (25.502 satırda en uzun bekleme 0,8 sn → 0,2 sn).

Eklendi:
- Tanılama: `--r05 <klasör>` (yalnızca `--demo` simülasyon yarışında; 25.000 göğüs numaralı Tag List ve 20.000 kişilik başlangıç listesiyle uçtan uca).

## 2026-12-03 — Sürüm 0.6.1: Revizyon 04 — Veri → İçe Aktar / Dışa Aktar donma hatası

Kullanıcı talebi: İçe Aktar ve Dışa Aktar'a basınca programın donması. Yalnızca donma ve veri aktarım sorunları çözüldü; tasarım değişmedi, yeni özellik eklenmedi.

Bulunan kök nedenler (ölçümle doğrulandı):
1. Veri menüsü komutları ortak `Guard` yardımcısından geçiyordu; bu yardımcı **tüm uygulamanın imlecini** (`Mouse.OverrideCursor = Wait`) bekleme imlecine çeviriyor, sonra İçe/Dışa Aktar penceresi **kapanana kadar** bekliyordu. Pencere ~90 ms'de açılsa da üzerinde sürekli kum saati vardı; program donmuş görünüyordu.
2. Ağır işler arayüz iş parçacığında çalışıyordu: Excel okuma + çözümleme (100.000 satırda ~1,5–2 sn), eşleştirme planı (~0,3 sn), kayıt + tüm ham okumaların yeniden hesabı (~1,3 sn+), Dışa Aktar'da her kapsam değişiminde sporcu seçimi, Excel/PDF yazımı.
3. Toplu kayıt sırasında ana ekran ve operasyon pencerelerinin zamanlayıcıları, kaydın tuttuğu veritabanı/motor kilidini arayüz iş parçacığında bekliyordu (~1 sn takılma).

Değişti:
- Veri menüsü ve Veri/Raporlar pencerelerindeki İçe/Dışa Aktar komutları genel bekleme imleci kullanmıyor; aynı komut ikinci kez başlatılamıyor (çift tıklama koruması); hata ya da iptalden sonra yeniden kullanılabiliyor.
- İçe Aktar: dosya seçilmeden hiçbir iş yapılmaz; okuma, çözümleme, eşleştirme ve kayıt **arka planda**, **% ilerleme** ve **İptal** düğmesiyle (kayıt adımı tek veritabanı işlemidir; yarıda kesilmez, bu açıkça yazılır). Bitince eşleştirme raporu açılır.
- Dışa Aktar: biçim → kapsam → kaydetme yeri → dosya arka planda, % ilerleme ve İptal ile. Dosya önce geçici adla yazılır, yalnızca tamamlanınca seçilen ada taşınır: iptal ya da hata durumunda yarım dosya kalmaz, aynı adlı eski dosya bozulmaz. Başarı/iptal/hata bildirilir.
- Toplu kayıt sürerken arayüz zamanlayıcıları kilitli verileri okumaz (kayıt bitince normal yenileme sürer). Reader verisi kayıt sırasında da kaybolmadan alınır.
- Hatalar ayrıntılı (dosya yolu, istisna ve yığın izi) hata kaydına yazılır.

Eklendi:
- Tanılama: `--r04 <klasör>` (yalnızca `--demo` simülasyon yarışında) İçe/Dışa Aktar akışlarını gerçek menü ve Windows dosya pencereleriyle sürer, arayüz beklemelerini ölçer.
## 2026-12-03 — Sürüm 0.6.0: Revizyon 03 — Tag List, sporcu eşleştirme ve veri yönetimi

Kullanıcı talebi: Tag List veri kontrolü ve yarış chip listesi, sporcu kayıt listesinin (Excel) içe aktarılıp göğüs numarasıyla eşleştirilmesi, Excel/PDF sonuç dışa aktarma. Yalnızca bu revizyondaki değişiklikler yapıldı.

Eklendi:
- **Tag List veri kontrolü** (Yeni Yarış'ta dosya yüklenir yüklenmez açılır; ayrıca Veri → Tag List Yükle / Kontrol Et). Sütun yapısı tahmin edilmez: kullanıcı chip sütununu (zorunlu) ve varsa göğüs no sütununu seçer; başlık satırı ve ayırıcı (; , Tab | ya da tek sütun) seçilebilir; .txt/.csv/.xlsx okunur. Gösterilenler: toplam chip okuma kaydı, benzersiz chip, birden fazla okutulan chip, fazladan tekrar okuma, geçersiz chip, boş kayıt, aynı chip → farklı göğüs no, aynı göğüs no → farklı chip; tekrarlanan chipler tablosu (chip ID, göğüs no, okutma sayısı, satırlar).
- **Onay → yarış koşu listesi**: her benzersiz geçerli chip listeye **bir kez** girer; göğüs no yalnızca Tag List'te açıkça ve çakışmasız yazıyorsa atanır; çakışanlar numarasız eklenip raporlanır (otomatik düzeltme yok); sporcu bilgisi uydurulmaz. Tag List yüklemesi start/finish geçişi sayılmaz. Onay ve chip kayıtları değiştirilemez/silinemez tablolarda saklanır (şema 5); özgün dosya değişmez.
- **Veri menüsü** açılır menü oldu: **İçe Aktar** (sporcu kayıt listesi) ve **Dışa Aktar** (sonuçlar Excel/PDF); altında Tag List, tek sporcu, ara nokta, ham okumalar CSV, veri klasörü.
- **İçe Aktar**: Excel (.xlsx) ya da CSV; Bib, Ad, Soyad, Cinsiyet, Doğum tarihi/yılı, Yaş kategorisi, Yarış mesafesi, Ülke, Kulüp, Chip ID (isteğe bağlı) için sütun eşleştirme (başlık adına göre yalnızca öneri), önizleme, eksik/hatalı kayıt raporu. Göğüs no ve chip metin olarak korunur; Excel'de sayı olarak saklanmış hücreler uyarılır.
- **Eşleştirme** (göğüs numarasıyla; satır sırası asla kullanılmaz): toplam sporcu, benzersiz chip, eşleşen, chipi bulunamayan sporcu, sporcusu bulunamayan chip, tekrarlanan göğüs no, çakışan chip, geçersiz kayıt. Sorunlu satırlar düzenlenip **Yeniden Kontrol Et** ile denetlenir; boştaki chip elle atanabilir; **Ek Eşleştirme Listesi** (chip ↔ göğüs no) yüklenebilir. Onaylanan eşleşmeler yerel veritabanına kaydedilir; sorunlu satırlar kaydedilmez.
- **Yeniden değerlendirme**: Tag List onayı ve eşleştirme kaydından sonra tüm ham okumalar baştan değerlendirilir; önceden "bilinmeyen" olan chip okumaları sporcuya bağlanır. Ham okumalar değişmez.
- **Canlı Geçişler penceresi** üç sekme: **Koşu Listesi** (tüm kayıtlar; bilgisi olmayan kayıtta yalnızca chip ve göğüs no, "(sporcu bilgisi yok)"), **Canlı Geçişler** (yalnızca gerçek geçişler), **Bilinmeyen Chipler**.
- **Dışa Aktar**: önce biçim (Excel/PDF), sonra kapsam (tüm sonuçlar, seçili mesafe, seçili kategori, sadece finisherlar, ana ekrandaki filtrelenmiş liste); kapsam ve sporcu sayısı dosya oluşturulmadan gösterilir; dosya adı ve klasör kullanıcı seçer. Excel: gerçek .xlsx; Genel sıra, Kategori sırası, Göğüs no, Chip ID, Ad soyad, Cinsiyet, Kategori, Mesafe, Ülke, Kulüp, Gun Time, Chip Time, ara geçişler (dinamik), Yarış durumu. PDF: A4 dikey ya da yatay (çok sütun); şirket logosu (Ayarlar → Genel), yarış adı ve tarihi, sonuç türü, sıra, göğüs no, ad soyad, kategori, gun/chip time, durum, her sayfada "Sayfa X / Y"; Türkçe karakterler için yazı tipi gömülür (bağımlılıksız PDF yazıcı).
- Sporcuya **doğum tarihi/yılı** alanı.
- Tanılama: `--r03 <klasör>` (yalnızca `--demo` simülasyon yarışında) yeni pencereleri açıp görüntüler ve sonuçları denetler.

Değişti:
- Chip ID artık veritabanına **olduğu gibi** yazılır (önceden küçük harfe çevriliyordu); karşılaştırma büyük/küçük harf duyarsız.
- Yeni Yarış'ta eski "Tag List özeti" yerine veri kontrolü penceresi açılır.
- Raporlar penceresine "Sonuçlar — Excel / PDF (kapsam seçerek)" eklendi.
- Yarış dosyası şema 5 (eski dosyalar açılırken yalnızca sütun/tablo eklenir, veri silinmez).

## 2026-12-03 — Sürüm 0.5.1: Chip time kuralı (kullanıcı kararı)

Kullanıcı kararı (S16): start okuması olmayan sporcuda **onaylı eski kural kalır**: chip time = gun time, "*" ile işaretli.

Değişti:
- **Canlı Geçişler** de bu kurala uyar: start okuması yoksa chip time = gun time ve " *" işareti (sporcu tablosu ve dışa aktarmayla aynı). 0.5.0'daki "—" gösterimi kaldırıldı.
- Testler yeni kurala göre güncellendi, 1 test eklendi (toplam 170).

## 2026-12-02 — Sürüm 0.5.0: Revizyon 02 — Ana ekran ve bağımsız operasyon pencereleri

Kullanıcı talebi: Reader Yönetimi ve Canlı Geçişler ayrı, ikinci monitörde açık tutulabilen pencereler; yalnızca bu revizyondaki değişiklikler yapıldı.

Değişti:
- **Sol menü**: Yarışlar, Sporcular, Sonuçlar öğeleri kaldırıldı (işlevleri ana ekranda ve menülerde duruyor). Yeni sıra: Ana Ekran, Reader Yönetimi, Canlı Geçişler, Veri Yönetimi, Raporlar, Ayarlar, Hakkında. Ana ekrandaki yarış/kategori paneli korundu.
- Sağ paneldeki reader'a tıklayınca eski küçük detay penceresi yerine yeni **Reader Dashboard** açılır.
- Reader ayarları penceresine **bağlı bilgisayar adı**, **bilgisayar IP** ve **atanan yarış/mesafe** alanları eklendi.

Eklendi:
- **Reader Yönetimi** (bağımsız pencere): ID, ad, atanan yarış, km/kontrol noktası, bilgisayar adı ve IP, reader IP ve TCP port, **bilgisayar durumu** ve **reader durumu** (ayrı ayrı; Online yeşil / Offline kırmızı / Bağlanıyor sarı / yapılandırılmadı gri), son chip okuma, toplam okuma; satır ikonları: uzak masaüstü (**pasif** — altyapı yok), dashboard, ayarlar. Üstte Genel Dashboard, Reader Ekle, **Kontrol Noktaları** (kullanıcı tanımlı: ekle/düzenle/sil/sırala), Tümünü Bağla/Kes.
- **Reader Dashboard** (reader başına bağımsız pencere): kimlik ve bağlantı bilgileri, son 300 chip okuması (ham kayıtlardan; reader saati ve PC alış zamanı ayrı), toplam okuma, bu oturumun bağlantı/hata kaydı. Reader saati ve anten/mat durumu **"doğrulanmadı"** olarak gösterilir (doğrulanmış komut yok, uydurulmadı).
- **Genel Dashboard**: tüm reader'lar kutucuk olarak.
- **Canlı Geçişler** (bağımsız pencere): Tüm Geçişler / Start / Finish / Kontrol Noktaları filtreleri ve yarış/mesafe seçimi; Bib, Ad Soyad, Chip ID, Yarış mesafesi, Kategori, Geçiş noktası, Geçiş saati, Gun Time, Chip Time, Sıralama, Yarış durumu. En yeni geçiş üstte; yeni finish satırları 6 sn vurgulanır; sıralama motordan saniyede bir tazelenir.
- Çekirdekte `LivePassTracker` (arayüzden bağımsız): geçişleri sporcu+nokta başına sayar; tekrar eden ham okumalar yeni satır üretmez; FINISHED yalnızca motorun kabul ettiği geçerli finish için; start okuması yoksa chip time **boş**.
- Reader başına toplam chip okuma sayacı ve olay kaydı (açılışta ham kayıtlardan kurulur).
- Yarış dosyası **şema 4** (reader: bilgisayar adı/IP, atanan yarış; reader bazlı okuma dizini). Eski dosyalar açılırken kendiliğinden yükseltilir; veri silinmez.
- Simülasyon reader'larına **sanal** bilgisayar adları (`SIM-PC-…`); IP adresi uydurulmadı.
- Tanılama: `--ops <klasör>` (bağımsız pencereleri açar, görüntüler ve içeriklerini doğrular).
- 9 yeni otomatik test (toplam 169).
- `derle.ps1` her derlemede ayrı geçici klasör kullanır (açık bir eski sürüm derlemeyi durdurmaz).

Bilinçli olarak yapılmadı:
- Uzak masaüstü bağlantısı: Timing Agent ve güvenli erişim altyapısı olmadan kurulmadı; ikon pasif. RDP internete açılmadı.
- Uzak saha bilgisayarlarının durumu doğrulanamadığı için **Online gösterilmez** ("Doğrulanamıyor"); yalnızca programın çalıştığı bilgisayar doğrulanabilir.
- Sunucu kurulmadı; diğer modüller değiştirilmedi.

## 2026-12-02 — Sürüm 0.4.1: Revizyon 01 — Yeni Yarış penceresi

Kullanıcı talebi: Yeni Yarış penceresi gerçek operasyon akışına göre sadeleştirildi; yalnızca bu aşama değiştirildi.

Değişti:
- **Yeni Yarış** penceresinde yalnızca iki alan: **Yarış adı** ve **Tag List dosyası**. Düğmeler: **Yarış Oluştur**, **Vazgeç**.
- Kaldırıldı: yarış türü (gerçek/simülasyon) seçimi, örnek sporcu sayısı, ilk fiziksel reader'ı ekleme seçeneği ve açıklama metinleri. Yeni Yarış her zaman GERÇEK yarış oluşturur; reader'lar sonradan eklenir.
- Simülasyon ayrı **Test Modülü**ne taşındı (Ctrl+Shift+T).

Eklendi:
- **Tag List bağlama**: dosya yalnızca okunur, özgün dosyaya dokunulmaz; içeriği bayt bayt (baştaki sıfırlar dahil) yarış dosyasında saklanır, değiştirilemez (veritabanı tetikleyicisi), SHA-256 özetiyle.
- **Biçimden bağımsız ön inceleme**: toplam kayıt satırı, yinelenmeyen, yinelenen satırlar (satır numarasıyla), okunamayan satırlar, boş satırlar, kodlama (UTF-8 / BOM / UTF-16 / Windows-1254). Özet penceresi yükleme sonrası açılır; sonuç olay kaydına yazılır.
- Yarış dosyası şeması 3 (`tag_list_files` tablosu); eski dosyalar açılırken kendiliğinden yükseltilir.
- 10 yeni otomatik test (toplam 160).

Bilinçli olarak yapılmadı:
- Tag List'in sütun yapısı, ayırıcısı, başlık satırı ve chip biçimi **varsayılmadı**; chip'ler sporculara atanmıyor. Örnek dosya paylaşılınca içe aktarma kesinleşecek.
- Diğer modüller değiştirilmedi.

## 2026-12-02 — Sürüm 0.4.0: Onaylı tasarım sistemi ve yeni ana pencere

Kullanıcı talebi: "UI/UX Design Master Prompt" — onaylanmış ana arayüz tasarımı temel referans. Referans görsel oturuma ulaşmadı; yazılı tarif (palet, bölümler, sütunlar, durum renkleri) uygulandı. Tasarım kuralları yeni `DESIGN_SYSTEM.md` dosyasında.

Eklendi:
- **Onaylı renk paleti** (#12161C, #1C2128, #252B33, #363D46, #FF9800, #E88A00, #F1F3F5, #9CA3AF, #22C55E, #EF4444, #3B82F6, #F59E0B) merkezi kaynakta (`Theme.cs`); Segoe UI Variable yazı tipi.
- **Başlık**: program adı + "Yarış Zamanlama ve Sonuç Yönetimi", yarış adı ve sınıfı, tarih/saat.
- **Sol dikey navigasyon** (10 öğe, daraltılabilir, aktif öğe turuncu): Ana Ekran, Yarışlar, Sporcular, Sonuçlar, Reader Yönetimi, Canlı Geçişler, Veri Yönetimi, Raporlar, Ayarlar, Hakkında.
- **Üst operasyon menüsüne Ayarlar**; bilinmeyen chip rozeti canlı sayı gösterir.
- **Yarış paneli altına genel istatistik** (kayıtlı / start / finish).
- **Merkezde beş sekme**: Canlı Geçişler, Sonuçlar, Sporcu Detayı, Ham Chip Verileri, Log Kayıtları.
- **Sporcu tablosu**: seçim kutusu sütunu (başlıktan tümünü seç), Finish sütunu, renkli durum etiketleri (FINISHED/RUNNING/WAITING/DNS/DNF/DSQ), kategori / cinsiyet / ülke süzgeçleri, çoklu seçim, sütun sırası değiştirme, sağ tık menüsü (detay, düzenle, manuel zaman, toplu DNS/DNF/DSQ, chip kopyala, ham veri, seçilenleri Excel'e aktar), Ctrl+F. **Sütun genişliği, sırası, gizli sütunlar ve sıralama kalıcı**.
- **Excel (.xlsx) dışa aktarma** (bağımlılıksız; tüm hücreler metin — göğüs numarasındaki baştaki sıfırlar korunur). Ekrandaki görünüm, işaretli/seçili sporcular ya da tüm sonuçlar.
- **Sağ panel dört bölüm**: Sistem Durumu (reader, son okuma, bilinmeyen chip, veritabanı, işleme kuyruğu), Reader Yönetimi (tıklayınca cihaz detayı), Son Chip Geçişleri (tablo), Sistem Uyarıları (önem rengine göre).
- **Cihaz detay ekranı**: tür (fiziksel/sanal), nokta, IP, port, akış, açıklama, durum, son bağlantı, son okuma, toplam satır, hata sayısı ve son hata, saat farkı ("doğrulanmadı"), bağlan/kes, düzenle, sil, bağlantı testi.
- **Reader Yönetimi penceresi** (tüm reader'lar tek tabloda, canlı), **Yarışlar penceresi**, **Raporlar**, **Hakkında**.
- **Yeni gerçek yarışta ilk fiziksel reader** seçeneği: IPICO Elite, 172.29.7.7:10000, Finish (açıklama: 2 halı, harici buzzer). Başka cihaz adresi uydurulmaz.
- **Simülasyon**: 10 zaman noktası (Start, 5K…40K, Finish), **20 sanal reader** (ana + yedek hatlar), **bağlantı kesintisi** ve **bilinmeyen chip** senaryoları (cihaz detay ekranından), gun/chip time doğrulaması.
- Uyarılar: bilinmeyen chip (chip başına bir kez), hatalı veri paketi, yeniden bağlanma.
- **Bağımlılık enjeksiyonu** (Microsoft.Extensions.DependencyInjection) ile kompozisyon kökü.
- Otomatik test sayısı 138 → 150; uygulama içi senaryo testi (12 denetim).

Değişti:
- Ana pencere üç dosyaya ayrıldı: yerleşim/tablo (`MainWindow.xaml.cs`), pencereler (`MainWindow.Dialogs.cs`), tanılama (`MainWindow.Diagnostics.cs`).
- Satıra çift tıklama artık Sporcu Detayı sekmesini açar; düzenleme sağ tık → Düzenle ya da detaydaki "Düzenle".
- Manuel Start her zaman onay ister; reader bağlantısını kesme (gerçek yarış) ve "Tümünü Kes" onay ister.
- Sağ panel varsayılan genişliği 350 → 400 px.

Düzeltildi:
- Süzgeç açılır kutularında seçili değerin boş görünmesi (liste yeniden yüklenince).

## 2026-12-02 — Sürüm 0.3.0: Ayarlar modülü

Kullanıcı talebi: mevcut timing yazılımının Settings bölümünü referans alan, solda kategori menüsü ve sağda ayarlar bulunan modül. Referans ekran görüntüsü ulaşmadı; yazılı tarife göre yapıldı.

Eklendi:
- **Ayarlar penceresi**: 11 kategori; Kaydet / Uygula / İptal / Varsayılana Dön; her bölümde kapsam etiketi (GENEL, BU YARIŞ, READER'A ÖZEL, GELİŞTİRME AŞAMASINDA).
- **Genel**: ana veri klasörü, dil, canlı liste kayıt sayısı (25), tag cooldown (60 sn; yarışa, mesafeye ve kontrol noktasına göre ayrı), iş parçacığı sayısı (3), salt okunur mod, katı yükleme, canlı listeyi otomatik temizleme, cinsiyet sütunu, şirket logosu.
- **Zaman biçimi**: 12/24 saat, tarih biçimi, saniye kesri, gun/chip/tur-ara süre biçimleri, saat dilimi (yalnız bilgisayar alış saatleri için).
- **Görüntü**: koyu/açık tema, arayüz ölçeği, satır yüksekliği, sütunlar, panel genişlikleri, durum renkleri (renk körlüğüne uygun seçenek), tam ekran (F11), pencere konumunu hatırlama.
- **Reader**: yeni reader varsayılanları; reader başına cihaz kimliği, akış türü, otomatik yeniden bağlantı, zaman aşımı; **bağlantı testi** (cihaza veri göndermez).
- **Lisans**: şirket adı, sürüm, build numarası, kurulum kimliği.
- **Mesaj şablonları**: üç şablon, dinamik alanlar, canlı önizleme, bilinmeyen alan denetimi.
- **Veritabanı ve yedekleme**: disk durumu, otomatik yedekleme, şimdi yedekle, ham veriyi arşivle, yedekten geri yükleme (var olan dosyanın üzerine yazmaz), eski yedekleri seyreltme.
- Yarış dosyası şeması 2: yeni alanlar; sürüm 0.2 dosyaları açılırken kendiliğinden yükseltilir.
- Otomatik test sayısı 99 → 138; Ayarlar penceresi için 10 maddelik uygulama içi öz sınama.

Değişti:
- Varsayılan tag cooldown 30 sn → **60 sn** (kullanıcı talebi). Daha önce oluşturulmuş yarışlar da, ayrı bir değer kaydedilmediyse 60 sn ile açılır.
- Gösterim biçimleri ayarlanabilir oldu; dışa aktarılan dosyalar ve olay kayıtları her zaman tam çözünürlükle yazılır.
- Renkler ve stiller ayrıldı (`Theme.cs`, `Styles.xaml`); tema açılışta seçilir.

Pasif gösterilenler (geliştirilmedi, çalışıyormuş gibi görünmez): web servisleri, dijital ekran, SMS gateway, merkezi sunucu, e-posta, kontrol noktası adlarının üzerine yazma, reader saat farkı ve senkronizasyonu, receiver/halı tanımlama, buzzer, reader saat kontrolü.

Düzeltildi:
- `derle.ps1`: program açıkken EXE kilitli olduğunda yeni sürümü ayrı adla yazar.

## 2026-12-02 — Sürüm 0.2.0: Yarış yönetim ekranı, sonuç motoru, çoklu reader

Kullanıcı talebi: şirkette kullanılan mevcut timing yazılımı işlev ve düzen açısından referans alınsın (birebir kopya değil); büyük maraton ölçeğinde (100.000 sporcu, 10 milyon okuma, 20 reader) çalışsın. Referans ekran görüntüleri ulaşmadı; düzen yazılı tarife göre yapıldı.

Eklendi:
- `Timing.Racing`: yarış modeli (mesafe, zaman noktası, sporcu), **sonuç motoru** (geçiş gruplama, gun/chip time, ara süreler, tur süreleri, genel ve kategori sıralaması, DNS/DNF/DSQ/FINISHED, bilinmeyen chip takibi), örnek veri üretici, CSV içe aktarma.
- `Timing.Storage.EventDatabase`: her yarış için tek dosyalık SQLite veritabanı (`.tcc`); veri sınıfı dosyaya gömülü ve değiştirilemez; ham okumalar yalnız eklenir.
- `Timing.App.EventRuntime`: arayüzden bağımsız çalışma katmanı — çoklu reader yönetimi, "çözümle → diske yaz → motora uygula" veri hattı, arka planda sonuç hesabı, manuel start/zaman, içe/dışa aktarma.
- `Timing.Simulator`: yarış senaryosu (tempo, start gecikmesi, DNS/DNF) ve hızlandırılmış simülasyon saatiyle çalışan sahte reader'lar.
- Yeni arayüz: üst menü (10 işlev + sağ panel düğmesi), sol mesafe paneli, sanallaştırılmış sporcu tablosu (arama, sıralama, süzme, sütun gizleme/genişletme), gizlenebilir sağ panel, alt durum çubuğu, 13 iletişim penceresi. Antrasit zemin, turuncu vurgu. Yeniden boyutlandırılabilir paneller.
- Türkçe / İngilizce dil altyapısı (Ayarlar → Dil; anında geçiş).
- Yük testi programı (`tests/LoadTests`) ve sonuçları (`docs/yuk-testi-sonucu.txt`).
- Otomatik test sayısı 68 → 99.

Değişti:
- Sürüm 0.1'in tek reader ekranı ve ayrı okuma deposu (`ReadingStore`) kaldırıldı; yerini yarış dosyası ve çoklu reader paneli aldı. Sürüm 0.1 ile kaydedilmiş veriler (`gercek\okumalar.db`, `simulasyon\okumalar-sim.db`) silinmez ama yeni sürümde açılmaz.
- Veri klasörü düzeni: `yarislar\gercek\` ve `yarislar\simulasyon\`.

Düzeltildi:
- Açılır listelerde seçili değerin "[ad, numara]" biçiminde görünmesi (pencere duman testinde bulundu).
- `derle.ps1`: geçici yayın klasörünü silerken kısa yol adı (`HAZR2~1`) nedeniyle oluşan hata.
- Simülasyon senaryosunda sporcu temposunun program her açıldığında değişmesi (süreçten bağımsız sabit tohum).

Yapılmadı (bilinçli olarak):
- Merkezi sunucu, Web Admin, web servisleri, display/skor ekranları — menüde ve sağ panelde "henüz geliştirilmedi" olarak belirtilir.
- Reader kontrol komutları (saat, başlat/durdur, buzzer) — sahada doğrulanmadı; arayüzde hiç gösterilmez.
- Gerçek reader ile test.

## 2026-12-02 — Sürüm 0.1.0: Windows masaüstü uygulamasının temeli

Öncelik değişikliği (kullanıcı kararı): sunucu ve Web Admin ertelendi; önce sunucusuz, internetsiz çalışan bağımsız Windows EXE. Fiziksel cihaz testleri EXE hazırlandıktan sonra kullanıcı tarafından yapılacak.

Eklendi:
- .NET 10 SDK (10.0.404) kullanıcı klasörüne kuruldu (kullanıcı onayıyla, yönetici izni olmadan).
- `Timing.Protocol`: "aa" chip satırı ve "ab" rapor çerçevesi çözümleme, LRC, FS/LS eki, satır üretici.
- `Timing.Reader`: salt okuyan TCP taşıyıcı, satır bölücü, oturum yönetimi, otomatik yeniden bağlanma.
- `Timing.Simulator`: bellek içi sahte reader ve yerel TCP sahte reader sunucusu.
- `Timing.Storage`: SQLite kayıt deposu (güncelleme/silme tetikleyicilerle engelli; GERÇEK ve SİMÜLASYON ayrı dosyada), CSV dışa aktarma, olay/hata kaydı, ayarlar.
- `Timing.Desktop`: koyu temalı Türkçe WPF arayüzü — bağlantı paneli, durum göstergesi, canlı okumalar, ham veri terminali, olay ve hata kayıtları, CSV dışa aktarma.
- 68 otomatik test (3 test projesi).
- `derle.ps1`: testleri çalıştırıp bağımsız x64 EXE üreten betik.
- `dist\TimingControlCenter.exe`: tek dosya, .NET kurulumu gerektirmeyen x64 EXE (60 MB).

Düzeltildi:
- Gömülü SQLite kitaplığındaki bilinen güvenlik açığı (GHSA-2m69-gcr7-jv3q) için yamalı paket sürümüne geçildi.

Yapılmadı (bilinçli olarak):
- Reader'a komut gönderen hiçbir kod yazılmadı; uygulama yalnızca dinler.
- Gerçek reader ile test yapılmadı.
- Sunucu, Web Admin, Excel (.xlsx) dışa aktarma, çoklu reader.

## 2026-12-02 — Mimari sürüm 2: Timing Cloud Web Admin

Değişti:
- Merkezi yönetim Windows uygulamasından (Timing Manager.exe) tarayıcı tabanlı Timing Web Admin'e çevrildi (kullanıcı kararı).
- ARCHITECTURE.md yeniden yazıldı: Linux VPS'te çalışabilir sunucu, yerel → ofis içi → VPS taşıma aşamaları, Agent/Reader durumlarının ayrı izlenmesi, agent kimliği, web güvenliği, yedekleme.
- PROJECT_CONTEXT.md ve TASKS.md güncellendi: bileşen listesi, Faz 6–10 içerikleri, yeni riskler R17–R20, S9 yanıtlandı.

Faz 1 saha adımı:
- Bu bilgisayarın ağ ayarı okundu (Ethernet 10.2.42.68/24).
- 172.29.7.7'ye ping atıldı: yanıt yok. Reader'a erişim sağlanamadı (TEST_REPORT.md, T-002).
- Reader'a TCP bağlantısı açılmadı, komut gönderilmedi, bilgisayarın ağ ayarı değiştirilmedi.

## 2026-12-02 — Faz 1 başlangıcı (masa başı analiz)

Eklendi:
- Proje hafıza dosyaları oluşturuldu: PROJECT_CONTEXT.md, ARCHITECTURE.md, HARDWARE_PROTOCOL.md, TASKS.md, CHANGELOG.md, TEST_REPORT.md, README.md.
- IPICO'nun iki resmi dokümanı bulundu ve incelendi (Reader Serial Protocol v1.00, 2007; Developer's Guide / Elite User Manual 2.3, 2008).
- Elite reader TCP portları, tag kaydı biçimi, FS/LS eki, saat kaydı, control portu komutları ve alt seviye komut çerçevesi belgelendi.
- LRC kuralı 6 doküman örneğiyle sağlandı (TEST_REPORT.md, T-001).
- Mimari önerisi, teknoloji değerlendirmesi, 16 maddelik risk listesi, 15 açık soru ve Faz 1 kabul kriterleri yazıldı.
- Komut yasak listesi tanımlandı (`clear_history`, fabrika ayarı, bootloader, bellek yazma vb.).

Yapılmadı (bilinçli olarak):
- Üretim kodu yazılmadı.
- Gerçek reader'a bağlanılmadı, hiçbir komut gönderilmedi.
- Resmi PDF'ler proje klasörüne kopyalanmadı (kullanıcı indirecek — görev F1-02).
