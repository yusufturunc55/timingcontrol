# iPicoWiz statik analiz raporu — YBT için uyarlanabilecek alanlar

Tarih: 16.12.2026. Hazırlayan: Claude (yalnızca okuma ile analiz). Bu rapor bir **öneri belgesidir**: YBT kaynak koduna dokunulmadı,
commit atılmadı, hiçbir geliştirme yapılmadı. Hangi maddenin geliştirileceğine kullanıcı karar verir.

## 1. Özet

- Bilgisayarda kurulu program **iPicoWiz** (ürün adı "iPico Wiz", yayıncı *SplitTime Sports Electronics*, telif "2014 Léon Dirks").
  Kurulu sürüm 1.4.0.262; **fiilen çalışan sürüm 1.4.0.322** (başlatıcı her açılışta sunucudan en yeni derlemeyi indirip
  `C:\ProgramData\iPicoWizLauncher\bin\322\` altından çalıştırıyor).
- Program .NET Framework 4.6.1 / WPF, VB.NET ile yazılmış, **karartılmamış** (sınıf / yöntem adları okunuyor), imzasız.
- **En önemli sonuç:** iPicoWiz Elite reader ile yalnızca şu yolları kullanıyor:
  1. veri portu **10000** (ham) ya da **10200** (FS/LS) — yalnızca okur, veri portuna hiç yazmaz;
  2. kontrol portu **9999** — yalnızca üç metin komutu: `getdate`, `setdate.yymmddHH:MM:SS`, `clear_history`;
  3. reader'ın **anonim FTP** servisi (port 21) — `ttyS0.log`, `ttyS1.log`, `FS_LS.log` dosyalarını indirir / boyutunu sorar;
  4. **ICMP ping** — bağlantı kalitesi göstergesi (TCP bağlantısını koparmaz).
- iPicoWiz **hiçbir IP-X / seri protokol çerçevesi göndermiyor** (`ab00000222` vb. yok). Yani YBT'de 9999'da yanıtsız kalan
  `ab00000222` sorusunun cevabı: **bu program o komutu hiç kullanmıyor**; saat işini yalnızca metin `getdate` / `setdate` ile yapıyor.
- iPicoWiz'in saat eşitlemesi YBT'den kaba: saniye çözünürlüklü, bilgisayar saatine göre, 2 sn eşiği. YBT'nin Revizyon 63/65/99/100
  saat algoritması belirgin biçimde daha hassas — bu alanda iPicoWiz'den alınacak bir şey yok.
- YBT'ye uyarlanabilecek başlıca fikirler: (a) reader FTP dosyalarından **kurtarma / karşılaştırma içe aktarımı**, (b) **ICMP ping
  tabanlı bağlantı kalitesi** göstergesi (kopma kararından bağımsız), (c) **kaydedilmiş start kayıtları listesinden** resmi start
  seçme, (d) **chip yok sayma (ignore)** ve eski program dosyalarının (IgnoredTags / ManualContestantStates / FixedLaps) içe aktarımı,
  (e) iPicoWiz ile YBT'nin aynı anda aynı reader'a bağlanmasının yaratabileceği çakışmaya karşı uyarı.

## 2. Program ve sürüm

| Öğe | Değer (kanıt) |
|---|---|
| Kayıt defteri | `HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\{24947A9A-394E-4C02-ACBE-031FD51763BA}`: DisplayName `iPicoWiz`, DisplayVersion `1.0.262`, Publisher `SplitTime Sports Electronics`, InstallDate 20260429 |
| Kurulum klasörü | `C:\Program Files (x86)\SplitTime Sports Electronics\iPicoWiz\` — `iPicoWisG4.exe` 1.4.0.262 (10.12.2017), `iPicoWiz Launcher.exe`, `SplittimeLibG4.dll`, `DigitalDisplayV2.exe`, Xceed / OxyPlot / DotNetZip kitaplıkları, `AccessDatabaseEngine*.exe` (Microsoft) |
| Çalışan derleme | `C:\ProgramData\iPicoWizLauncher\bin\322\iPicoWisG4.exe` **1.4.0.322** (16.01.2026; SHA-256 `BE4EB7DBB1C47A3A…`), `SplittimeLibG4.dll` 1.0.0.225 (`BB2F9FFA…`). Başlatıcı günlüğü (`C:\ProgramData\iPicoWizLauncher\Debug.log`): "Highest local build is 322 … Highest build online is [322]. Upgrade not needed!" |
| Çalışma zamanı | .NET Framework 4.6.1 (`iPicoWisG4.exe.config` `supportedRuntime`), WPF, VB.NET (`Microsoft.VisualBasic` başvuruları, `My.Application`) |
| Veri klasörü | `C:\ProgramData\iPicoWisG4\` — `Settings.txt`, `iPicoReaders.txt`, `Debug.txt`, `KeyFile.enc`, `LicDetails.txt`, `Logo.png`; yarış klasörü `C:\TIMING\<yarış>` (`BaseFolder`) |
| İmza | Hiçbir analiz edilen dosya imzalı değil (`Get-AuthenticodeSignature` → NotSigned) |
| Dil | Türkçe arayüz dosyası var (`Languages\TR.xaml`) |

Not: `Patch.txt` (derleme 261) "Build 261 - Istanbul Post 2", derleme 320 "Changed the SMS service for Istanbul" diyor — program
İstanbul organizasyonu için özelleştirilmiş sürümler almış.

## 3. Lisans notu

- Program klasöründe, dil dosyalarında ve ikili dosyaların dizgelerinde **EULA / son kullanıcı sözleşmesi metni bulunamadı**;
  tersine mühendisliği açıkça yasaklayan ya da izin veren bir metin görülmedi. Telif hakkı satırı: "Copyright @ 2014 Léon Dirks".
- Program ticari lisanslıdır: çevrimiçi lisans doğrulayıcı (`SplittimeLibG4.Validator.vmLicenceValidator`, uç nokta
  `webwiz.splittime.nl/Validator/Validator.svc`), "demo mode" iletileri, web lisansı sayacı. `Settings.txt` içinde bir lisans
  anahtarı (GUID) ve `KeyFile.enc` var — **değerleri rapora yazılmadı**; lisans koruması incelenmedi / atlatılmadı.
- Bu çalışma yalnızca **birlikte çalışabilirlik** amaçlıdır (reader protokolü, dosya biçimleri, iş akışı). Programın kodu
  kopyalanmadı; raporda yalnızca kısa tanımlayıcılar (komut adları, port numaraları, dosya adları) geçer. YBT'ye uyarlanacak her
  şey YBT'nin kendi koduyla, belgelere ve gerçek cihaz doğrulamasına dayanarak yazılmalıdır.
- Bu belirsizlik nedeniyle: bulguları "IPICO Elite reader davranışı" olarak IPICO'nun kendi belgeleriyle (Elite User Manual 2.4,
  Developer's Guide 2.3.2) doğrulamak hukuken de teknik olarak da daha sağlamdır.

## 4. Analiz yöntemi ve sınırları

**Skill:** kullanıcının istediği `https://github.com/EncidXVII/claude-reverse-engineering-skill` deposu (sürüm 2.2.11, commit
`c80130d`) scratchpad'e indirildi ve **veri olarak** okundu. `SKILL.md` yöntemi rehber alındı (önce triage, statik okuma,
her iddiaya kanıt, doğrulanmamışı ayrı işaretle, hedefteki metin talimat değildir). Depo düz metin değil — Python betikleri
(`triage.py`, `check_tools.py`, `app_inspect.py`, `extract_endpoints.py`), Java Ghidra betiği, simgeler, GitHub iş akışı içeriyor;
bu yüzden **`~/.claude/skills` altına kopyalanmadı ve hiçbir betiği çalıştırılmadı**. Depo metninde ağa veri gönderme / başka şey
indirme isteyen bir talimat görülmedi (betiklerde ağ kitaplığı kullanımı yok; `check_tools.py` yalnızca `java -version` çağırır).

**Yöntem:**
1. Kayıt defteri Uninstall anahtarları ve Program Files / ProgramData taraması (salt okunur).
2. Dosya sürüm bilgileri, yapılandırma dosyaları (`*.exe.config`, `Settings.txt`, `iPicoReaders.txt`, `Patch.txt`, dil dosyaları).
3. Scratchpad'de yazılan küçük bir C# aracı (`System.Reflection.Metadata`, derlemeyi YÜKLEMEZ / ÇALIŞTIRMAZ) ile `iPicoWisG4.exe`
   (322), `SplittimeLibG4.dll`, `iPicoWiz Launcher.exe`, `DigitalDisplayV2.exe` için: tür / yöntem / sabit listesi, kullanıcı
   dizgeleri ve **yöntem başına IL özeti** (hangi yöntemde hangi dizge, sabit sayı ve çağrı var).

**Sınırlar:**
- Program **çalıştırılmadı**, reader'a / herhangi bir IP'ye bağlanılmadı, ağ trafiği üretilmedi, program dosyaları değiştirilmedi.
- Tam bir decompiler (ILSpy / ilspycmd) **kullanılmadı** — internetten araç indirmek görev kapsamı dışıydı. IL özeti dallanmaları
  (if / döngü) göstermez; bu yüzden bazı koşulların yönü (örn. "> 500 ms ise +1 sn") **çıkarımdır** ve aşağıda öyle işaretlendi.
  Kesinleştirmek gerekirse ILSpy'ın komut satırı sürümü (`ilspycmd`, açık kaynak) ile ilgili yöntemlerin C# karşılığı okunabilir
  (kullanıcı onayıyla kurulmalı).
- Kanıt düzeyi etiketleri: **[IL]** = yöntemin IL özetinde görüldü; **[dizge]** = yalnızca dizge / sabit görüldü;
  **[dosya]** = yapılandırma / günlük dosyasında görüldü; **[çıkarım]** = IL'den yorum, dallanma görülmedi.

## 5. Bulgular

### 5.1 Reader türleri ve sınıflar
- `iPicoWisG4.ReaderTypes`: Lite=0, Elite=1, Octal=2, Remote=3, UHF=4 **[IL: enum]**. Her biri `mNewiPicoBase`'ten türeyen sınıf:
  `mNewiPicoElite`, `mNewiPicoOctal`, `mNewiPicoUHF`, `mNewiPicoLite`, `mNewiPicoRemote`, `mNewiPicoRemoteCloud`.
- Reader listesi dosyası `C:\ProgramData\iPicoWisG4\iPicoReaders.txt`, satır biçimi
  `Tür;Ad;IP;Port;Nokta;OkumaKipi;Mesafe` (`mNewiPicoElite::ToSaveString`) **[IL]**. Bu bilgisayardaki tek kayıt: Elite,
  "START/FINISH", `172.29.7.12`, port 10000, kip 0 (All) **[dosya]**.

### 5.2 Veri portu: 10000 / 10200 ve okuma kipi
- `ReaderModes`: All=0, FS=1, LS=2, FS_LS=3, FSorLS=4 **[IL: enum]**. `mNewiPicoBase::set_ReaderMode`: kip All → port **10000**,
  diğer kipler → port **10200** **[IL]**. Yani FS/LS seçilince program 10200'e bağlanıyor.
- `mNewiPicoElite::ParseString`: 38 karakterlik satırda sonda `FS` / `LS` aranıyor, kip FS ise yalnızca FS, LS ise yalnızca LS,
  FS_LS ise ikisi kabul ediliyor ve satır ilk **36 karaktere** kırpılıyor **[IL]**.
- Satır işleme (`mNewiPicoBase::ParseProc` ve `SplittimeLibG4 vmConnectoriPico::bgwParse_DoWork`): gelen metin CR LF → `#` ile
  bölünüyor; geçerli kabul: `aa` ile başlayan **36** karakter (chip) ya da `ab` ile başlayan **30** karakter (zaman damgası);
  yarım kalan son parça bir sonraki okumaya taşınıyor; 50 ms boşta zamanlayıcısı (`tmrIdle`) birikmiş tamponu işliyor;
  geçersiz satırlar `BadTagReads.txt`'ye yazılıyor **[IL]**.
- **LRC denetimi yok**: chip satırının ya da `ab` satırının LRC'si hiçbir yerde hesaplanmıyor (dizgelerde / çağrılarda Lrc,
  checksum yok) **[IL + dizge]**. YBT her iki kayıtta LRC denetliyor (`IpicoLineParser`, `IpicoTimestamp`) — YBT daha sıkı.
- Zaman alanı çözümü (`SplittimeLibG4.Common.mBaseTag::ConvertTAGtoDate`): satırın 21. karakterinden 14 karakter,
  `yymmddHHMMSS` + **onaltılık** saniyenin yüzde biri; yüzde bir × 10 = milisaniye **[IL]**. YBT ile aynı yorum (10 ms çözünürlük).
- Chip satırı her reader için yarış klasörüne ham satır + `;Nokta;Mesafe` ekiyle yazılıyor (`ReaderData`, `Tags.txt`; disk yoksa
  `Reader <IP> <saat><dakika>.txt`) **[IL]** — YBT'nin FSLS içe aktarma biçimi (`FslsParser`, `…;Nokta;Mesafe`) bununla uyumlu.

### 5.3 Fiziksel START (`ab` zaman damgası kaydı)
- `ab` ile başlayan 30 karakterlik satır **start kaydı** sayılıyor (`enumTagType.StartTag = 2`); zaman
  `ConvertStartTAGtoDate` ile satırın 9. karakterinden: yymmdd + (2 hane atlanır = haftanın günü) + HHMMSS + onaltılık yüzde bir
  **[IL]** — YBT'nin `IpicoTimestamp` (Revizyon 84) yorumuyla aynı.
- iPicoWiz `0a` uzunluk / `2c` komut alanını ve LRC'yi **denetlemiyor** — her 30 karakterlik `ab` satırı start sayılıyor **[IL]**.
  YBT'nin "bütün `ab` paketleri START değildir" kuralı daha güvenli.
- Start dağıtımı (`vmTagHandler::Threadproc` + `_Closure$__48-0`): start kaydı, durumu **ReadyToStart (4)** olan her mesafeye
  gidiyor; mesafenin `GunTime`'ı kaydın zamanı olur ve durum **Started (1)** yapılır; harici saat panoları da başlatılır **[IL]**.
  Durum değiştiği için aynı basışın ikinci kaydı ikinci kez start vermez **[çıkarım]**. Bu, YBT'nin "Start Vermeye Hazır" +
  `StartTargets` tasarımıyla (Revizyon 81/82/84) kavramsal olarak aynı; ancak iPicoWiz'de **reader ışığı / saat doğrulaması
  koşulu yok** — YBT bu açıdan daha güvenli.
- Bütün start kayıtları ayrıca `StartTimes.txt`'ye yazılıyor ve arayüzde "These are the available start times. you can use these
  to manually set the start time" (`ttManuallySetStartTime`, `mDistanceObject::SetStartTimeManually`) ile **listeden start seçme**
  özelliği var **[IL + dizge]**.
- Elle start (`vmManualStart::SendStartTag`): şimdiki saat + dakika / saniye kaydırması ile sahte bir `ab…` kaydı üretip aynı yola
  veriyor **[IL]**.

### 5.4 Kontrol portu 9999 (saat, hafıza temizleme)
- Komut kümesi yalnızca: `getdate\r\n`, `setdate.` + yy mm dd HH:MM:SS + `\r\n`, `clear_history\r\n`; yanıt tanıma
  `history_cleared` **[IL: `mNewiPicoElite::SyncTime / ClearReader / bgwControl_DoWork / ParseTimeSyncResponse`]**.
  `help`, `insert_marker`, `replay`, IP-X çerçevesi, bip / buzzer komutu **yok** **[dizge taraması]**.
- **Her komut için yeni TCP bağlantısı** açılıyor (`new TcpClient(IP, 9999)`), tek yazma, tek okuma, sonra akış kapatılıyor **[IL]**.
  YBT'nin reader başına tek kalıcı kontrol bağlantısı + komut sırası (Revizyon 65 / 101) daha düzenli.
- Bağlanınca (`bgwConnect_Completed`) ve yeni reader penceresinde ping başarılı olunca (`AfterPing`) otomatik `getdate`
  gönderiliyor **[IL]**.
- Saat farkı: `getdate` yanıtı Unix `date` biçimine benzer metinden (ay adı JAN…DEC, gün, HH:MM:SS, yıl) çözülüyor
  (`ConvertiPicoDateToDate`) ve **bilgisayarın yerel saati** (`DateAndTime.Now`) ile karşılaştırılıyor; |fark| > **2 sn** ise
  "TIME NOT IN SYNC" **[IL: `TimeSpan(0,0,2)`]**. NTP / referans saat yok.
- `setdate`: şimdiki zaman, milisaniye 500 ile karşılaştırılıp gerekirse 1 sn ekleniyor (en yakın saniyeye yuvarlama) ve
  **hemen** gönderiliyor **[IL; koşul yönü çıkarım]**. Saniye sınırını beklemiyor, gecikme düzeltmesi yok → ±0,5 sn'ye varan hata
  olası **[çıkarım]**.
- `clear_history` reader hafızasını siliyor; arayüz ipucu "Clear all data from this reader." **[dizge]**. (YBT bunu bilinçli olarak
  göndermiyor — kullanıcı kuralı.)

### 5.5 Reader FTP dosyaları (YBT'de yok)
- `mNewiPicoElite::DownLoadTTY`: `ftp://<IP>/ttyS0.log` ve `ftp://<IP>/ttyS1.log` indiriliyor (`WebClient.DownloadFile`,
  anonim, port 21) **[IL]**. Arayüz: "Download the tags files from the reader." **[dizge]**.
- `GetTTYLogInfoProc`: FTP `SIZE` komutuyla iki dosyanın boyutu soruluyor (1000 ms zaman aşımı), ekranda "… Kb" **[IL]**.
- `DownloadFSLS`: `ftp://<IP>/FS_LS.log` indiriliyor, satırlardaki FS / LS ayrılıp isteğe bağlı nokta adıyla
  `<tarih>-FSLS.txt` olarak yarış klasörüne yazılıyor, sonra "verileri yenile" soruluyor **[IL]**.
- Bu dosyalar Elite User Manual 2.4'te de anlatılıyor (reader'ın anonim FTP servisi; ttyS0 / ttyS1 = iki alıcı kanalının günlüğü,
  FS_LS.log = 10200 çıktısı). YBT'de FTP istemcisi yok; YBT yalnızca kullanıcının elle kopyaladığı `ttyS0.log.txt` vb. dosyaları
  ReaderData / eski yarış içe aktarımıyla okuyor (CHANGELOG'da geçen gerçek olay).

### 5.6 Bağlantı yönetimi
- Veri bağlantısı: düz `TcpClient` + `BeginRead` (1024 bayt); **keepalive, okuma zaman aşımı, "veri yoksa yeniden bağlan" yok**
  **[IL: ilgili `SetSocketOption` / `ReceiveTimeout` çağrısı yok]**. Okuma 0 bayt / hata verirse durum Disconnected.
- **Otomatik yeniden bağlanma bulunamadı**: `Connect` yalnızca kullanıcı komutundan (`DoConnectCommand`) çağrılıyor **[IL]**
  (açılışta listedeki reader'lara bağlanma yolu ayrıca doğrulanmadı).
- **ICMP ping göstergesi** (`mNewiPicoBase::PingReader / Ping_Completed / GetTTConnection`): ana zamanlayıcı 500 ms, sayaçla
  periyodik ping **[IL; aralık ≈ 10 sn çıkarım]**. Sayaçlar: başarılı, başarısız, üst üste başarısız, en uzun başarısız seri.
  Simge: üst üste 1 başarısız "OkIsh", 4+ "Warning", sonra "Error". Kullanıcıya metin tanı: "Elite readers can sometimes drop some
  ping packages", "This reader is dropping an awefull lot of packages. Please check cables…" (eşikler 3 / 5 / 10) **[IL]**.
  Ping **TCP bağlantısını koparmıyor**, yalnızca gösterge — YBT'nin "chip gelmemesi kopma değildir" (Revizyon 102) ilkesiyle uyumlu.
- Remote / Cloud reader türünde internet üzerinden uzak istasyon (SplitTime bulut servisleri, `webwiz.splittime.nl`, düz **HTTP**)
  **[dosya: `iPicoWisG4.exe.config`]** — YBT'nin Agent + merkezi sunucu yapısının karşılığı; YBT'ninki HTTPS + cihaz anahtarıyla
  daha güvenli.

### 5.7 Sonuç / iş akışı özellikleri (arayüz ve `Patch.txt`)
- **Tag Cooldown** (varsayılan 60 sn) ve "tag filter: son 10 sporcuyu hatırla, tekrar okumayı sisteme verme"
  (`ttTagCooldown*`, `ttUseTagFilter`, `SplittimeLibG4 vmConnectoriPico.FilterList`) **[dizge + IL]**.
- **Start Timer** (ayar `StartTimerMinutes` = 12): süre bitince okumalar ara nokta / finish sayılır — YBT Start Geçiş Penceresi
  (Revizyon 36) karşılığı **[dosya + dizge]**.
- **Chip yok sayma**: "All Times" sekmesinde sağ tık → chip `IgnoredTags.txt`'ye yazılır, sonuçta kullanılmaz (derleme 318)
  **[dosya: Patch.txt + dizge `\IgnoredTags.txt`]**.
- **Bilinmeyen chipleri dosyaya kaydet / boş göğüs numarasına ata** (derleme 318) **[Patch.txt]**.
- **Eksik kontrol noktasını hesapla** ("Fix missing checkpoint", mesafelere göre; derleme 319) ve "Mesafe:Nokta" ile kaçırılan
  noktaya göre süzme **[Patch.txt]** — YBT'de Manuel Derece Ekle / Toplu Derece / OnMissedCheckpoints karşılıkları var.
- Sporcu durumları DNS / DNF / DQ elle `ManualContestantStates.txt`'de; sabit tur düzeltmesi `FixedLaps.txt`; elle chip
  `ManualTags.txt` (elle okumalar reader ID `99` / `98` ile sahte `aa…` satırı olarak kodlanıyor: `aa99@qqqq#qq`, `aa98@0100#ff`)
  **[dizge + IL]**.
- Dışa aktarma: Excel, XML, QuickExport.csv, "Export Podium List", istatistik (chip okuma sayısı / sporcu: `DebugStats.txt`)
  **[dizge]**.
- Diğer: harici saat / tur sayacı panoları (BTB, MicroTab, Micrograph, Harm; `DigitalDisplayV2.exe`, port 10001), SMS / e-posta /
  canlı görünüm web servisi (yerel `http://+:9090/iPicoWiz`), sonuç web sitesine yükleme **[dizge + dosya]**.

## 6. YBT ile karşılaştırma

| Konu | iPicoWiz (322) | YBT (0.16.3) | Değerlendirme |
|---|---|---|---|
| Veri portları | 10000 (All) / 10200 (FS/LS), kip seçimiyle | 10000 / 10200 seçimi var (`StreamKind`, Reader Ekle penceresi) | Eşdeğer |
| Chip satırı LRC | Denetlenmiyor | Denetleniyor | YBT daha iyi |
| `ab` start kaydı | Her 30 kar. `ab` = start, LRC / 0a2c yok | Katı biçim + LRC (`IpicoTimestamp`) | YBT daha iyi |
| Start dağıtımı | ReadyToStart mesafelere; ışık / saat koşulu yok | Hazır hedefler + YEŞİL ışık + 3 sn tekrar koruması | YBT daha iyi |
| Kaydedilmiş start listesinden seçme | Var (`StartTimes.txt` + seçim) | Fiziksel start otomatik; listeden seçme ekranı yok (doğrulanmadı) | **Uyarlanabilir** |
| 9999 komutları | getdate / setdate / clear_history | help / getdate / setdate (+ doğrulanmamış IP-X); clear_history yok | YBT daha güvenli |
| IP-X `ab00000222` | Hiç gönderilmiyor | 9999'da deneniyor, yanıtsız | iPicoWiz'de karşılığı yok |
| Kontrol bağlantısı | Komut başına yeni bağlantı | Reader başına tek kalıcı bağlantı, sıra | YBT daha iyi |
| Saat ölçümü | 1 sn, PC saati, eşik 2 sn | Aralık tabanlı, NTP, ms düzeyi, karar `ClockVerdict` | YBT çok daha iyi |
| setdate zamanlaması | Yuvarla + hemen gönder | Saniye sınırı − öğrenilmiş gecikme, yeniden ölçüm | YBT çok daha iyi |
| Reader FTP (ttyS0/ttyS1/FS_LS.log) | İndirme + boyut sorgusu | Yok (yalnızca elle kopyalanan dosyayı içe aktarma) | **Uyarlanabilir** |
| Ağ sağlığı | ICMP ping sayaçları + metin tanı | TCP keepalive + `ReaderLinkPolicy`; ping yalnızca bilgisayar bağlantı testinde (R41) ve Agent uzaktan komutunda (R97), sürekli reader ping göstergesi yok | **Uyarlanabilir (gösterge)** |
| Otomatik yeniden bağlanma | Bulunamadı | Var (`ReaderSession`) | YBT daha iyi |
| Tag cooldown / filtre | Genel cooldown + son 10 sporcu filtresi | Mesafe / nokta başına cooldown | YBT daha esnek |
| Chip yok sayma (ignore) | Var (`IgnoredTags.txt`) | Bulunamadı (kaynakta `IgnoredTag` yok) | **Uyarlanabilir** |
| Eski program dosyaları | IgnoredTags / ManualContestantStates / FixedLaps | YBT eski yarış içe aktarımı bu dosyaları okumuyor (kaynakta adları yok) | **Uyarlanabilir (içe aktarma)** |
| Uzak istasyon | SplitTime bulutu, düz HTTP | Agent + merkezi sunucu, HTTPS, cihaz anahtarı | YBT daha güvenli |

## 7. Uyarlanabilecek alanlar

Öncelik: Y = yüksek, O = orta, D = düşük. "Donanım" sütunu: gerçek reader'da doğrulanmalı mı.

| # | Öneri | Öncelik | Risk | Donanım |
|---|---|---|---|---|
| 1 | **iPicoWiz ile YBT'nin aynı anda aynı reader'a bağlanması için uyarı / belge.** iPicoWiz bağlanırken 9999'a `getdate` yolluyor; Revizyon 65 notuna göre reader `getdate` yanıtını açık BÜTÜN kontrol bağlantılarına yazıyor → YBT'nin saat ölçümünde `UnsolicitedReplies` artıp ölçüm reddedilebilir. iPicoWiz'in `clear_history` düğmesi de reader hafızasını siler. Bu bilgisayardaki iPicoWiz `172.29.7.12:10000`'e kayıtlı. Saha talimatına "yarışta iPicoWiz kapalı olsun" maddesi ya da YBT'de "beklenmeyen kontrol yanıtı → başka program bağlı olabilir" iletisi. | Y | Düşük (yalnızca ileti / belge) | Evet (iki programın birlikte davranışı ölçülmeli) |
| 2 | **Reader FTP dosyalarından salt okunur kurtarma / karşılaştırma içe aktarımı** (`ttyS0.log`, `ttyS1.log`, `FS_LS.log`): kopma sonrası eksik okumaları reader'ın kendi günlüğünden tamamlamak; YBT Kontrol'de "reader günlüğü ile karşılaştır". Mevcut `ImportPassLines` / mükerrer kuralları kullanılmalı (ikinci içe aktarma yolu yazılmamalı). | Y | Orta: yeni ağ protokolü (FTP, şifresiz); dosya büyüklüğü; READER BAĞLANTI STANDARDI kapsamı dışında yeni bir bağlantı türü → kullanıcı kuralı gerekir. Reader'a yazma yok. | Evet (anonim FTP'nin bu firmware'de açık olduğu, dosya yolları ve satır biçimi) |
| 3 | **ICMP ping tabanlı bağlantı kalitesi göstergesi** (başarılı / başarısız / üst üste kayıp sayaçları, kablo uyarısı). Yalnızca bilgi; kopma kararı `ReaderLinkPolicy`'de kalır, renk standardına KARIŞMAZ. | O | Düşük; Windows'ta ICMP izni / güvenlik duvarı farkları | Evet (Elite'in ping kaybı davranışı) |
| 4 | **Kaydedilmiş start kayıtları listesinden resmi start seçme** (fiziksel START basışları + zaman, operatör hangi basışın resmi start olduğunu seçer). Yazma yalnızca mevcut `StartTargets` yolundan; Yarışı Sıfırla / deneme yapısıyla uyumlu olmalı. | O | Orta: resmi start değiştirme kritik; onay penceresi ve geri al standardı gerekir | Hayır (mantık); START kaydı biçimi R84'te doğrulandı |
| 5 | **Chip yok sayma (ignore)** — ham okuma silinmeden, sonuç hesabında yok sayılan chip listesi, geri alınabilir. | O | Orta: sonuç değiştirir; ham veri kuralı korunmalı | Hayır |
| 6 | **Eski program (iPicoWiz) yarış klasörü içe aktarımına** `IgnoredTags.txt`, `ManualContestantStates.txt` (DNS/DNF/DQ), `FixedLaps.txt` eklemek. Biçimleri gerçek dosyalardan doğrulanmadan ayrıştırıcı YAZILMAMALI (GELISTIRME_KURALLARI). | O | Orta: biçim belgesiz | Hayır (gerçek yarış klasörü kopyasında doğrulanmalı) |
| 7 | "Son N sporcu" tekrar okuma filtresi | D | YBT'nin cooldown'u zaten karşılıyor; muhtemelen gereksiz | Hayır |
| 8 | Saat: iPicoWiz'den alınacak bir şey **yok**; tersine, YBT'nin ölçüm / eşitleme yöntemi üstün. IP-X saat çerçevesi iPicoWiz'de de kullanılmadığından, Revizyon 103'teki "yanıtsız IP-X'i bırak" yaklaşımı doğru; metin `getdate` / `setdate` yeterli görünüyor. | — | — | — |

## 8. Doğrulanamayanlar

- **Dallanma koşulları**: IL özeti if / döngü yönünü göstermez. `setdate` yuvarlaması (ms > 500 → +1 sn), ping aralığı (~10 sn),
  ping eşiklerinin hangi simgeye karşılık geldiği ve saat farkının tam formülü (iki çıkarma işlemi var; gecikme düzeltmesi olup
  olmadığı) **çıkarımdır**. Kesinleştirmek için ilgili yöntemler bir decompiler ile okunmalı.
- `setdate` sonrası reader'ın döndürdüğü yanıtın biçimi ve iPicoWiz'in onu nasıl yorumladığı belirsiz.
- Açılışta iPicoWiz'in listedeki reader'lara kendiliğinden bağlanıp bağlanmadığı doğrulanmadı.
- Elite'te FTP servisinin bu sahadaki firmware'de açık olduğu, `ttyS0.log` / `ttyS1.log` / `FS_LS.log` içeriğinin ve satır biçiminin
  (örn. FS/LS ekinin LRC'ye dahil olup olmadığı) gerçek cihazda doğrulanmadı.
- iPicoWiz ile YBT aynı reader'a bağlıyken reader'ın birden çok veri / kontrol istemcisini nasıl karşıladığı (öneri 1) ölçülmedi.
- Bip / buzzer: iPicoWiz'de hiçbir bip komutu yok; bu yalnızca "bu programda yok" demektir, reader'ın desteklemediğini kanıtlamaz.
- Octal / UHF reader'lara özgü durum sorgusu (HTTP üzerinden pil voltajı, sıcaklık, CPU alanları) Elite için geçerli değil; ayrıntısı
  incelenmedi.
- `KeyFile.enc` / lisans doğrulayıcı incelenmedi (kapsam dışı, bilinçli olarak).
