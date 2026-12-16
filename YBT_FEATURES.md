# YBT — Kalıcı Özellik Envanteri

Sürüm: 0.16.6 (Revizyon 107)

Bu dosya YBT'nin bütün özelliklerinin kalıcı kaydıdır. **Kullanıcının açık onayı olmadan burada listelenen hiçbir özellik kaldırılamaz,
pasifleştirilemez, sadeleştirme gerekçesiyle yok edilemez ya da çalışma mantığı değiştirilemez** (CLAUDE.md → "ÖZELLİK KORUMA KURALI").

Kurallar:

- Her revizyonda geliştirmeye başlamadan önce bu dosya okunur, değişiklikten etkilenecek özellikler belirlenir ve o özelliklerin regresyon
  testleri çalıştırılır. Değişiklikten sonra aynı testler yeniden çalıştırılır.
- Yeni özellik eklendiğinde yeni bir `F-nnn` kaydı açılır; numara yeniden kullanılmaz, kayıt silinmez (kaldırılan özellik yalnızca kullanıcı
  onayıyla ve durum satırında gerekçesiyle kalır).
- Her kayıtta şu alanlar ZORUNLUDUR: Amaç, Beklenen davranış, Ekranlar, Bileşenler, Hesaplama kuralları, Kabul kriterleri, Regresyon testleri,
  Durum, Son doğrulama. Eksik alan, geçersiz durum ya da var olmayan bir test / tanılama adı `Revizyon95OzellikEnvanteriTests` testini, dolayısıyla
  kalite kapısını DURDURUR. Dosyadaki sürüm satırı `Timing.Desktop.csproj` sürümüyle aynı olmalıdır.
- Durum yalnızca şu değerlerden biridir: **Tamamlandı ve doğrulandı** · **Geliştirildi ancak gerçek donanım testi bekliyor** ·
  **Eksik geliştirildi** · **Henüz geliştirilmedi** · **Regresyon nedeniyle bozuldu**.
- "Tamamlandı ve doğrulandı" = otomatik testleri / arayüz tanılamaları kalite kapısında geçti. Gerçek reader, saha bilgisayarı (SPOR-COM1) ya da
  canlı sunucu gerektiren adım otomatik testle kanıtlanamıyorsa durum "Geliştirildi ancak gerçek donanım testi bekliyor" olur — yapılmamış donanım
  testi yapılmış gibi yazılmaz.
- Regresyon testleri alanında test sınıfları `` `SinifAdiTests` ``, arayüz tanılamaları `` `--rNN` `` biçiminde yazılır (ikisi de otomatik denetlenir).
  Senaryo listesi ve sürüm başına sınama adımları: `REGRESSION_TESTS.md`.

Eksik / bozuk özelliklerin ayrı raporu: `docs/OZELLIK_DENETIM_RAPORU.md`.

---

## A. Yarış hazırlığı

### F-001 — Yarış oluşturma ve Kurulum Sihirbazı
- **Amaç:** Yeni yarışı ad + tarih + organizasyonla oluşturup 8 adımlık sihirbazla eksiksiz kurmak.
- **Beklenen davranış:** Yeni Yarış ve Yarış Aç "[Kurulmamış]" sihirbazı açar; yarım kurulum kaldığı adımdan sürer; zorunlu eksik varsa ileri gidilemez, "Kurulumu Tamamla" yalnızca Özet adımında; aynı adlı yarış engellenir.
- **Ekranlar:** Yeni Yarış, Yarış Aç, Yarış Kurulum Sihirbazı.
- **Bileşenler:** `SetupWizardWindow`, `EventRuntime.Revision41.cs`, `GetSetupSummary`, meta `setup_state`.
- **Hesaplama kuralları:** Adım durumları her zaman gerçek veriden; 7 adımın hepsi zorunlu; `Blocking` = zorunlu ve Missing / NotConfigured.
- **Kabul kriterleri:** Kurulum tamamlanmadan yarış açılmaz; sihirbaz yarış değişince kapanır; eski yarışta kendiliğinden açılmaz.
- **Regresyon testleri:** `Revizyon41KurulumTests`, `Revizyon43BagimsizKurulumTests`, `Revizyon43CMetreKurulumTests`, `--r41`, `--r43`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-002 — Yarış klasörü, kalıcılık ve yarış kilidi
- **Amaç:** Her yarışı kendi klasöründe (`C:\YBT\<ad>\YBT.db`) güvenle saklamak; aynı yarışın iki kez açılmasını önlemek.
- **Beklenen davranış:** Açılışta son yarış açılır; kapanış / çökme sonrası veri kaybı yok; ikinci açılış `RaceLockedException`; kaybolan klasör yeniden oluşturulmaz.
- **Ekranlar:** Ana ekran, Yarış Aç.
- **Bileşenler:** `EventRuntime.CreateNew` / `Open`, `RaceLock`, `RaceFolder`, `DataPaths`.
- **Hesaplama kuralları:** Kilit dosyası `YBT.db.kilit` paylaşımsız; yalnızca paylaşım ihlali kilit sayılır.
- **Kabul kriterleri:** Zorla kapatma sonrası yeni süreçte bütün veriler aynı; kilitli yarış ikinci kez açılmaz.
- **Regresyon testleri:** `Revizyon13AppTests`, `Revizyon21KlasorTests`, `Revizyon49YarisKilidiTests`, `--r13-create`, `--r21`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-003 — Tag List içe aktarma
- **Amaç:** Chip ↔ göğüs no eşleştirme listesini güvenle içe aktarmak.
- **Beklenen davranış:** Biçim algılanır; başlıksız TagMap yalnızca eski yarış okuyucusunda; çakışma ve tekrarlar raporlanır.
- **Ekranlar:** Tag List içe aktarma, sihirbaz Tag List adımı.
- **Bileşenler:** `TagListFormatDetector`, `TagListInspector`, `TagListStorage`.
- **Hesaplama kuralları:** Etkileşimli ekran biçim tahmin etmez; bilinmeyen biçime doğrulanmamış ayrıştırıcı yazılmaz.
- **Kabul kriterleri:** Aynı chip iki göğüs noya bağlanmaz; hatalı satırlar sessizce atlanmaz.
- **Regresyon testleri:** `TagListStorageTests`, `TagListInspectorTests`, `TagListAnalysisTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-004 — StartList ve sporcu bilgileri
- **Amaç:** StartList'ten sporcu, mesafe, kategori ve iletişim bilgilerini almak; sporcuyu elle düzenlemek.
- **Beklenen davranış:** Sütun eşleştirme; e-posta / telefon / il / ilçe / Sıra No / ikinci ad; belirsiz sütunda öneri yok; yeniden yüklemede boş hücre dolu değeri silmez; eski yarışlarda iletişim bir kez tamamlanır.
- **Ekranlar:** StartList içe aktarma, Sporcu penceresi.
- **Bileşenler:** `AthleteSheet`, `StartListDistance`, `BuildAthleteDialog`, `ContactBackfill`.
- **Hesaplama kuralları:** Mesafe uzunluğu yalnızca "sayı + K / KM" adından; aksi halde "doğrulanmalı". E-posta / telefon dışa aktarma, sunucu, Client ve günlüğe yazılmaz.
- **Kabul kriterleri:** StartList'te olmayan bilgi uydurulmaz; kişisel veri herkese açık çıktılara girmez.
- **Regresyon testleri:** `Revizyon43BStartListMesafeTests`, `Revizyon74SporcuGeriAlTests`, `Revizyon77IletisimTamamlamaTests`, `AthleteSheetTests`, `--r74`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-005 — Mesafe ve kategori yönetimi
- **Amaç:** Mesafeleri (uzunluk metre, tur, en kısa geçerli derece) ve yaş kategorilerini yönetmek.
- **Beklenen davranış:** Metre girişi virgül / nokta, en çok 3 ondalık; < 50 m red; kategori = `AgeCategory` (cinsiyet ayrı).
- **Ekranlar:** Mesafe Yönetimi, Mesafe Düzenle, sihirbaz Mesafeler adımı.
- **Bileşenler:** `DistanceEditorWindow`, `MetreInput`, `DurationBoxes`, `EventRuntime.SaveRace`.
- **Hesaplama kuralları:** Metre her yerde `double`; gösterim `MetreInput.Display`.
- **Kabul kriterleri:** Ondalık metre kırpılmaz; belirsiz giriş ("1.000") reddedilir.
- **Regresyon testleri:** `Revizyon43CMetreKurulumTests`, `Revizyon16Tests`, `Revizyon49KurtarmaOndalikTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-006 — Parkur ve kontrol noktaları
- **Amaç:** Her mesafenin kendi nokta sırasını ve metrelerini tanımlamak.
- **Beklenen davranış:** Bağımsız noktalar (aynı ad ortak yapmaz); ortak kullanım yalnızca PointId ile; varsayılan parkur kuralı `InDefaultCourse`.
- **Ekranlar:** Mesafe Düzenle, sihirbaz, Sporcu Detayı.
- **Bileşenler:** `RaceEngine.GetCourseSlots`, `EventRuntime.GetCourseRows`, `SaveCourse`, `FreezeDefaultCourses`.
- **Hesaplama kuralları:** Ara süreler ve çıktılar sporcunun KENDİ parkurundan (`CourseSplits`); yuva metresi yalnızca `SlotMetres` (Start = 0 m).
- **Kabul kriterleri:** Başka mesafenin noktası sporcunun parkuruna sızmaz.
- **Regresyon testleri:** `Revizyon10AppTests`, `Revizyon16Tests`, `Revizyon32ParkurTests`, `--r32`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-007 — Finish noktaları (ana ve ek Finish)
- **Amaç:** Ana Finish'i korumak; ek Finish ölçüm noktalarını ayrı reader'larla tanımlamak.
- **Beklenen davranış:** Ana Finish silinemez / türü değişmez; mesafenin Finish'i = parkurun son Finish'i; başka Finish'teki okuma sonuca girmez, silinmez.
- **Ekranlar:** Reader Yönetimi, Mesafe Düzenle.
- **Bileşenler:** `EventRuntime.MainFinish`, `FinishOf`, `WrongFinishReads`.
- **Hesaplama kuralları:** Ortadaki Finish türü nokta başka mesafenin Finish'i olarak TP'dir (sanal durak).
- **Kabul kriterleri:** Yanlış Finish okuması sonuca girmez ama ham kayıt kalır.
- **Regresyon testleri:** `Revizyon31FinishTests`, `--r31`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-008 — Ortak START / FINISH (aynı halı)
- **Amaç:** START ve FINISH'in aynı fiziksel halıda olduğu mesafeleri doğru hesaplamak ve göstermek.
- **Beklenen davranış:** "START / FINISH AYNI YER" seçimi; ayrı Start yasak; START satırı "START" ve 0 m, FINISH satırı "FINISH" ve mesafe metresi (fiziksel nokta adı ayrı gösterilir); Min Lap zorunlu.
- **Ekranlar:** Sihirbaz Mesafeler / Reader adımı, Mesafe Düzenle, Manuel Derece Girişi, Manuel Derece Ekle, Toplu Derece, Parkur Takibi.
- **Bileşenler:** `SetSharedStartFinish`, `RaceEngine.SharedMatIndex`, `StartOf`, `ManualSheetRow.Name` / `PhysicalName`, `RaceEngine.SetSlotOverride`.
- **Hesaplama kuralları:** Start / finish ayrımı `StartOf` + Min Lap; düzeltme yuvaya özgü (`SetSlotOverride`) — FINISH düzeltmesi START geçişini silmez, START düzeltmesi FINISH'i silmez.
- **Kabul kriterleri:** 5K / 10K / 21K / 42K mesafelerinde adlar, metreler, START ve FINISH düzeltmesi, geri alma, kalıcılık doğru.
- **Regresyon testleri:** `Revizyon50OrtakStartFinishTests`, `Revizyon52OrtakStartTekrarTests`, `Revizyon53OrtakStartSatiriTests`, `Revizyon93OrtakStartFinishDereceTests`, `Revizyon95ManuelDereceGirisiTests`, `--r50`, `--r95`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-009 — Start geçiş penceresi ve en kısa / en uzun geçerli derece
- **Amaç:** Start okumasını resmi starta yakın pencereyle, finişi en kısa geçerli dereceyle sınırlamak.
- **Beklenen davranış:** Mesafe → yarış → ayar sırasıyla pencere; En Kısa Geçerli Derece Saat / Dakika / Saniye kutularıyla; erken finiş okuması yalnızca uyarı.
- **Ekranlar:** Mesafe Düzenle, sihirbaz Zamanlama, Sporcu Detayı.
- **Bileşenler:** `Race.StartWindowSeconds`, `RaceEngine.StartWindow`, `Race.MinLapSeconds`, `AthleteResult.EarlyFinishReads`.
- **Hesaplama kuralları:** Start = resmi start −2 sn ile pencere sonu arası; MinLap dolmadan gelen finiş okuması finiş sayılmaz (silinmez).
- **Kabul kriterleri:** Eski program yarışında pencere 60:00 (sonuç değişmez).
- **Regresyon testleri:** `Revizyon36StartPenceresiTests`, `Revizyon42DereceTests`, `CooldownTests`, `--r36`, `--r42`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

## B. Reader ve saat

### F-010 — Reader yönetimi ve cihaz atamaları
- **Amaç:** Reader'ları noktalara ve bilgisayarlara atamak, bağlamak, kaldırmak.
- **Beklenen davranış:** Finish tek satır; aynı bilgisayarda aynı IP:port reddedilir; okumalı reader silinmez (pasif); gerçek yarışta 9999 (kontrol portu) veri portu olarak reddedilir.
- **Ekranlar:** Reader Yönetimi, sihirbaz Reader adımı, ana ekran "+ Reader Ekle".
- **Bileşenler:** `EventRuntime.GetReaderGroups`, `AssignInventoryDevices`, `AddDirectReader`, `RemoveReaderFromRaceAsync`, `Connect`.
- **Hesaplama kuralları:** Bilgisayar anahtarı `ComputerKey`; ana makine cihazı `IsMainMachineDevice`.
- **Kabul kriterleri:** İkinci cihaz sistemi yok; envanter reader'ı yarışta tek kayıt.
- **Regresyon testleri:** `Revizyon25ReaderTests`, `Revizyon44CihazAtamaTests`, `Revizyon46CihazSecimTests`, `Revizyon54ReaderTests`, `Revizyon55GosterimTests`, `--r44`, `--r46`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-011 — Reader renk standardı
- **Amaç:** Bütün ekranlarda aynı reader rengini göstermek.
- **Beklenen davranış:** SİYAH = bağlı değil; KIRMIZI = bağlı ama saat eşit değil / doğrulanmamış; YEŞİL = bağlı ve saat doğrulanmış eşit.
- **Ekranlar:** Ana ekran kartları, Reader Yönetimi, Tüm Reader Dashboard, Client, Web Admin.
- **Bileşenler:** `Timing.Clock.ReaderStatusStandard`, `OpsStatus.LightBrush`, `GetReaderLight`.
- **Hesaplama kuralları:** Yeşil yalnızca bağlı + referans (NTP) doğrulanmış + tolerans içinde.
- **Kabul kriterleri:** Doğrulanmamış bağlantı yeşil / Online gösterilmez.
- **Regresyon testleri:** `Revizyon54ReaderTests`, `Revizyon71MerkeziYarisTests`, `Revizyon79TumReaderDashboardTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-012 — Tüm Reader Dashboard
- **Amaç:** Yarışın bütün reader'larını tek ekranda kartlarla izlemek.
- **Beklenen davranış:** Salt okunur; son 1 dakika okuma hızı; kaynağı olmayan bilgi "—"; kırmızı kartta (koşullar sağlanırsa) Zamanı Eşitle.
- **Ekranlar:** Reader Yönetimi → Tüm Reader Dashboard.
- **Bileşenler:** `ReaderWallWindow`, `EventRuntime.GetReaderDashboard`, `ReaderCardLayout`.
- **Hesaplama kuralları:** Yeni TCP bağlantısı / reader komutu / sorgu yok.
- **Kabul kriterleri:** Renk ortak ışıkla aynı; dosya kaynağı kart değil.
- **Regresyon testleri:** `Revizyon79TumReaderDashboardTests`, `--r79`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-013 — NTP referans saati ve reader saat ölçümü / eşitleme
- **Amaç:** Reader saatini NTP referansına göre ölçmek ve (yarış güvenliği izin verirse) eşitlemek.
- **Beklenen davranış:** Yalnızca belgelenmiş `help`, `getdate`, `setdate`; yarış sürerken / resmi startlı yarışta eşitleme reddedilir; ±50 ms içindeyse saat değiştirilmez; bilgisayardan ses yok.
- **Ekranlar:** Zamanı Eşitle penceresi (Reader Saati / NTP Saati).
- **Bileşenler:** `IpicoControlProtocol`, `IpicoControlClient`, `ReaderClockSync`, `ReferenceClock`, `ClockChangeBlocker`.
- **Hesaplama kuralları:** Aralık yalnızca gerçek yanıtlardan; uydurma milisaniye yok.
- **Kabul kriterleri:** Doğrulanmamış komut gönderilmez; firmware ayarı değişmez.
- **Regresyon testleri:** `Revizyon63ReaderSaatTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon68ZamanEsitlePencereTests`, `--r63`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — sahte IPICO sunucusuyla otomatik testler; bu revizyonda gerçek reader ile yeniden sınanmadı

### F-014 — Master Clock (resmi start saati)
- **Amaç:** Resmi Gun Start'ı tek, doğrulanmış saatten (gerçek yarışta referans / NTP saati) almak.
- **Beklenen davranış:** START basıldığı anda saat alınır; verilmiş start değişmez; resmi start yoksa derece / mutlak saat hesaplanmaz (sahte saat üretilmez).
- **Ekranlar:** Mesafeler paneli, reader kartı START.
- **Bileşenler:** `EventRuntime.StartClockNow`, `StartTargets`.
- **Hesaplama kuralları:** Mutlak zaman = resmi start + derece.
- **Kabul kriterleri:** Aynı anda başlatılan mesafelere aynı saat yazılır.
- **Regresyon testleri:** `Revizyon81StartHazirlikTests`, `Revizyon82MesafeStartTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-015 — Mouse ile START (start hazırlığı)
- **Amaç:** START görevli yeşil reader kartından resmi startı vermek.
- **Beklenen davranış:** "Start Vermeye Hazır" → turuncu kart, büyük START; siyah / kırmızı reader'da START pasif; iptal edilebilir.
- **Ekranlar:** Reader kartı menüsü.
- **Bileşenler:** `EventRuntime.Revision81.cs`, `StartPrepBlocker`, `GiveStart`.
- **Hesaplama kuralları:** Hazırlık yalnızca bellekte; resmi start değildir.
- **Kabul kriterleri:** Verilmiş starta yeniden yazılmaz.
- **Regresyon testleri:** `Revizyon81StartHazirlikTests`, `--r81`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-016 — Bağımsız mesafe başlangıçları (YARIŞ START)
- **Amaç:** Seçili mesafeleri (ve grupları) farklı zamanlarda başlatmak.
- **Beklenen davranış:** "YARIŞ START (n)"; seçililerden biri hazır değilse hiçbiri başlamaz (kısmi start yok); merkezi sunucuya resmi start bildirilir.
- **Ekranlar:** Mesafeler paneli, araç çubuğu.
- **Bileşenler:** `MainWindow.Revision82.cs`, `GetStartReadiness`, `GiveRaceStart`, `POST /api/v1/races/{uid}/official-starts`.
- **Hesaplama kuralları:** Grup startı değişen sporcu yeniden hesaplanır.
- **Kabul kriterleri:** İkinci tıklama hiçbir şeyi değiştirmez.
- **Regresyon testleri:** `Revizyon82MesafeStartTests`, `Revizyon49GrupStartTests`, `Revizyon103BagimsizMesafeStartTests`, `--r82`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-16 — 0.16.2 otomatik testler: reader kartı START'ında çok mesafeli grubun birlikte başlatılması hatası düzeltildi (3 mesafe, farklı saatler, yeniden açılış)

### F-017 — Fiziksel START (reader zaman damgası)
- **Amaç:** IPICO reader'ın Date-Time kaydıyla resmi startı vermek.
- **Beklenen davranış:** Yalnızca START görevli yeşil reader + hazır hedef; aynı basış 3 sn; tazelik 10 sn; eşitleme penceresinde red.
- **Ekranlar:** Reader kartı (START BEKLENİYOR).
- **Bileşenler:** `Timing.Protocol.IpicoTimestamp`, `EventRuntime.HandlePhysicalStart`.
- **Hesaplama kuralları:** Gun = reader zaman damgası; kayıt chip okuması değildir; LRC zorunlu.
- **Kabul kriterleri:** Kısmi start yok; ikinci start yolu yok.
- **Regresyon testleri:** `Revizyon84FizikselStartTests`, `Revizyon84ZamanDamgasiTests`, `--r84`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — belgeye göre üretilmiş paketlerle otomatik testler; gerçek reader düğmesiyle sınanmadı

### F-018 — Yarışı sıfırlama (deneme startı)
- **Amaç:** Deneme / hatalı startı ham okumaları silmeden geçersiz kılıp yeniden start vermek.
- **Beklenen davranış:** Koyu onay penceresi; seçili mesafe; güvenlik yedeği; reader bağlantısı kesilmez, reader hafızası / saati değişmez.
- **Ekranlar:** Yarışı Sıfırla penceresi.
- **Bileşenler:** `PreviewRaceReset`, `ResetRaces`, `RaceEngine.SetReadCutoff`, `RaceResetDialog`.
- **Hesaplama kuralları:** Deneme kesiminden önceki okumalar sonuca girmez, silinmez.
- **Kabul kriterleri:** Ham okuma sayısı değişmez.
- **Regresyon testleri:** `Revizyon84FizikselStartTests`, `--r84`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

## C. Veri ve hesaplama

### F-019 — Test modu / simülasyon ayrımı
- **Amaç:** Simülasyon verisini gerçek veriden kesin olarak ayırmak.
- **Beklenen davranış:** Simülasyon ayrı test modülünde (Ctrl+Shift+T), ayrı klasörde (`Simulasyon`); simülasyonda merkeze gerçek START / FINISH gönderilmez.
- **Ekranlar:** Test modülü.
- **Bileşenler:** `DataClass.Sim`, `RuntimeOptions`, tanılama `--demo`.
- **Hesaplama kuralları:** Simülasyon yarışı Yarış Aç listesinde görünmez.
- **Kabul kriterleri:** Gerçek yarış klasörüne simülasyon verisi yazılmaz.
- **Regresyon testleri:** `ScenarioTests`, `EventRuntimeTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-020 — Ham chip okumalarının korunması ve canlı kayıt
- **Amaç:** Reader'dan gelen her ham satırı değiştirmeden, silmeden kalıcı kaydetmek.
- **Beklenen davranış:** Okuma DB'ye yazılmadan motora verilmez; yazılamayan satır günlüğe; `raw_reads` silen / değiştiren SQL yok.
- **Ekranlar:** — (arka plan).
- **Bileşenler:** `TryAppendReads`, `ApplyWrittenBatch`, `EventDatabase`.
- **Hesaplama kuralları:** Reader zamanı / biçimi değiştirilmez.
- **Kabul kriterleri:** Hiçbir düzeltme / geri alma / sıfırlama ham okuma sayısını değiştirmez.
- **Regresyon testleri:** `Revizyon49CanliKayitTests`, `Revizyon49MimariKurallarTests`, `Revizyon49ReaderDataYazmaTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-021 — Bilinmeyen / atanamayan chip okumaları
- **Amaç:** Sporcuya ya da noktaya bağlanamayan okumaları kaybetmeden saklamak ve göstermek.
- **Beklenen davranış:** Atanamayan olarak saklanır; YBT Kontrol ve Asistan raporlar; güncel kurallarla yeniden işlenir.
- **Ekranlar:** YBT Kontrol, YBT Asistan.
- **Bileşenler:** `RaceIntegrity`, `ReprocessIfNeeded`, `RaceAudit`.
- **Hesaplama kuralları:** Doğrulanmamış eşleştirme yapılmaz.
- **Kabul kriterleri:** Satır denetimi tutarlı (satır = eklenen + mükerrer + atanamayan + okunmayan).
- **Regresyon testleri:** `Revizyon23EskiYarisTests`, `Revizyon29IslemeMotoruTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-022 — Çevrimdışı dosya, ReaderData ve FSLS içe aktarma
- **Amaç:** Reader dosyalarını ve klasörlerini mükerrer üretmeden içe aktarmak.
- **Beklenen davranış:** Mükerrer = aynı reader + aynı ham satır; parkurda olmayan nokta / mesafe oluşturulmaz, raporlanır; taze dosya beklenir.
- **Ekranlar:** Veri → Çevrimdışı Dosya / Klasör İçe Aktar.
- **Bileşenler:** `FslsParser`, `ImportPassFile`, `ImportFslsFolder`, `ReaderLineSplit`.
- **Hesaplama kuralları:** Nokta / mesafe adı sabit kodlanmaz; dosya adına bağımlı ayrıştırma yok.
- **Kabul kriterleri:** İçe aktarma canlı (Spiker) sayılmaz.
- **Regresyon testleri:** `FslsParserTests`, `Revizyon19Tests`, `Revizyon23EskiYarisTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-023 — Eski program yarışları
- **Amaç:** Eski zamanlama programının yarış klasörlerini kaybetmeden açmak ve dönüştürmek.
- **Beklenen davranış:** Klasör yerinde dönüştürülür, özgünler `Import\Eski program`; anlamı doğrulanmamış alanlar kullanılmaz.
- **Ekranlar:** Yarış Aç.
- **Bileşenler:** `CreateFromLegacyFolder`, `UpgradeLegacyRaceIfNeeded`, `AuditLegacyCourses`.
- **Hesaplama kuralları:** Ortak halı içerikle doğrulanır; Min Lap uydurulmaz.
- **Kabul kriterleri:** Gerçek eski yarış kopyalarında sonuç tutarlı.
- **Regresyon testleri:** `Revizyon20Tests`, `Revizyon23GercekKlasorTests`, `Revizyon29GercekYarisTests`, `--r20`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (gerçek yarış kopyalarıyla otomatik testler)

### F-024 — Gun Time ve Mat Time hesaplama
- **Amaç:** Resmi sonuçları (Gun = resmi starttan, Mat = kişisel start halısından) hesaplamak.
- **Beklenen davranış:** Parkurda Start yoksa Mat Time boş; Gun Time resmi starttan; geçiş süreleri her zaman resmi starttan.
- **Ekranlar:** Ana sonuç tablosu, Sporcu Detayı, dışa aktarma, web.
- **Bileşenler:** `RaceEngine`, `LapCalculator`, `AthleteResult`.
- **Hesaplama kuralları:** Gun = finiş − resmi start; Mat = finiş − start geçişi; manuel / düzeltilmiş geçiş aynı motordan.
- **Kabul kriterleri:** Bütün ekranlar aynı değeri gösterir (tek motor).
- **Regresyon testleri:** `RaceEngineTests`, `Revizyon85GunReferansTests`, `Revizyon85GercekYarisTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-025 — Noktalar ve geçiş süreleri sütunu
- **Amaç:** Ana tabloda her sporcunun kendi parkurundaki geçişlerini tek sütunda göstermek.
- **Beklenen davranış:** Geçilmemiş `--:--:--`; manuel mavi, tahmin turuncu "~"; farklı parkurlar mesafe gruplarıyla.
- **Ekranlar:** Ana sonuç tablosu.
- **Bileşenler:** `PassColumnLayout`, `BuildPassesColumn`, `AthleteResult.CoursePasses`.
- **Hesaplama kuralları:** Ortak halıda Start yuvası "Start" (`PassColumnLayout.SlotName`).
- **Kabul kriterleri:** Satır yüksekliği değişmez; başlık kutucukları hizalı.
- **Regresyon testleri:** `Revizyon17Tests`, `Revizyon27AppTests`, `Revizyon57NoktaSutunTests`, `--r57`, `--r27`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-026 — Sonuç sıralama
- **Amaç:** Sonuçları göğüs no, Gun, Mat, uyarı, eksik nokta, en hızlı tura göre sıralamak.
- **Beklenen davranış:** Seçim yarış başına `ayarlar.json`'da; sütun başlığı seçimi kaldırır.
- **Ekranlar:** Ana ekran sıralama kutusu.
- **Bileşenler:** `ResultOrdering`, `MainWindow.Revision24.cs`.
- **Hesaplama kuralları:** Yalnızca okur; yeni kural yok.
- **Kabul kriterleri:** Yarış dosyasına yazılmaz.
- **Regresyon testleri:** `Revizyon24Tests`, `--r24`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

## D. Manuel düzeltme ve doğrulama

### F-027 — Manuel Derece Girişi
- **Amaç:** Göğüs no ile bulunan sporcunun START, ara nokta ve FINISH derecelerini tek pencerede doğrudan düzeltmek / girmek.
- **Beklenen davranış:** Bütün satırlar (gerçek chip ölçümleri dahil) Saat / Dakika / Saniye kutularında mevcut dereceyle dolu ve doğrudan düzenlenebilir — ayrı "Düzelt…" düğmesi yok; varsayılan referans Gun Time; START / FINISH değişince ara dereceler otomatik yeniden hesaplanır, elle sabitlenen ara dereceler korunur; değişen dereceler turuncu; Kaydet hepsini tek işlemde uygular ve Gun / Mat / sıralamayı yeniden hesaplar; gerçek ölçüm değişikliği yetkili onayı ister; Geri Al onay penceresiyle; Mat Time referansı (açık seçimle) eksik nokta girişi için korunur.
- **Ekranlar:** Manuel Zaman → Manuel Derece Girişi.
- **Bileşenler:** `ManualEntryWindow`, `DegreeBoxes`, `ManualDegreePlanner`, `EventRuntime.PlanManualDegree` / `SaveManualDegree`, `SaveManualPasses`, `UndoConfirm`.
- **Hesaplama kuralları:** Aradaki dereceler eski etap oranıyla; değişmeyen gerçek ölçüm milisaniyesini korur, aynı tam saniyeye düşen değer değişiklik sayılmaz; zamanı olan noktada düzeltme (ham okuma değişmez), zamansız noktada manuel geçiş ya da sonuca girmeyen tahmin.
- **Kabul kriterleri:** Ham chip sayısı değişmez; tahmin gerçek ölçüm olarak kaydedilmez; ödül koruması ve doğrulama kuralları geçerli; yeniden açınca kayıt aynı.
- **Regresyon testleri:** `Revizyon34ManuelDereceTests`, `Revizyon34ValidatorTests`, `Revizyon75DereceGirisTests`, `Revizyon76DereceKutulariTests`, `Revizyon95ManuelDereceGirisiTests`, `--r34`, `--r76`, `--r95`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-028 — Manuel Derece Ekle
- **Amaç:** Bir sporcunun bütün parkurunu tablo halinde düzenlemek (START, FINISH, ara noktalar).
- **Beklenen davranış:** Kontrol Noktası · Mesafe · Mevcut Derece · Yeni Derece · Fark · Kaynak; bütün satırlar düzenlenebilir; oranla yeniden hesaplama; Vazgeç; Geri Al.
- **Ekranlar:** Manuel Derece Ekle.
- **Bileşenler:** `ManualDegreeWindow`, `ManualDegreePlanner`, `SaveManualDegree`.
- **Hesaplama kuralları:** F-027 ile aynı planlayıcı ve kayıt servisi (ikinci hesap yok).
- **Kabul kriterleri:** Tek kayıt işlemi; ham okuma değişmez.
- **Regresyon testleri:** `Revizyon78DereceDuzenlemeTests`, `--r78`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-029 — Toplu Derece Hesaplama
- **Amaç:** Reader kesintisinde eksik ara noktaları gerçek geçişlerden toplu tahmin etmek.
- **Beklenen davranış:** Otomatik analiz; ödül kuralı tanımsızsa uygulanamaz; ödül adayları manuel incelemeye; tek grup geri alma.
- **Ekranlar:** Toplu Derece.
- **Bileşenler:** `BatchEstimator`, `BatchEstimateWindow`, `EventRuntime.RealSlotsOf`.
- **Hesaplama kuralları:** Yalnızca gerçek reader geçişlerinden; tahmin sonuca girmez; yuva metresi `SlotMetres`.
- **Kabul kriterleri:** Ortak START / FINISH'te "Metre sırası hatalı" hatası yok.
- **Regresyon testleri:** `Revizyon35TopluAnalizTests`, `Revizyon93OrtakStartFinishDereceTests`, `--r35`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-030 — Otomatik ara derece (tahmin)
- **Amaç:** Eksik ara noktayı metre oranıyla tahmin edip işaretli göstermek.
- **Beklenen davranış:** Tahmin `estimated_passes`'a; motora verilmez; gerçek veri gelince Superseded; Excel / PDF'te "~".
- **Ekranlar:** Geçiş Süreleri, YBT Asistan, Manuel Derece Ekle / Girişi.
- **Bileşenler:** `PassInterpolator`, `estimated_passes`.
- **Hesaplama kuralları:** Sporcunun kendi parkuru; Start / Finish tahmin edilmez.
- **Kabul kriterleri:** Gun / Mat / sayaç / ham okuma değişmez.
- **Regresyon testleri:** `Revizyon26InterpolationTests`, `Revizyon26AssistantTests`, `--r26`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-031 — Ödül koruması
- **Amaç:** Ödül sıralamasını etkileyebilecek sporcuya otomatik derece yazılmasını önlemek.
- **Beklenen davranış:** Mesafe başına ödül kuralı (hepsi 0 = "Ödül yok"); sınır içindeki eksikler kadar sonraki sıra korunur; Gun ve Mat sıralaması birlikte.
- **Ekranlar:** Toplu Derece, sihirbaz Ödül adımı.
- **Bileşenler:** `AwardRules`, `AwardGuard`.
- **Hesaplama kuralları:** Yetkili onayı = ad + neden kaydı.
- **Kabul kriterleri:** Korunan sporcuya tahmin yazılmaz.
- **Regresyon testleri:** `Revizyon34ManuelDereceTests`, `Revizyon35TopluAnalizTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-032 — Sporcu durumları (DQ / DNS / DNF) ve hatalı derece incelemesi
- **Amaç:** Durum değişikliğini her ekrana anında yansıtmak; kesin geçersiz ve şüpheli dereceleri tek kuralla bulmak.
- **Beklenen davranış:** DQ / DNS / DNF sporcu Parkur Takibi'nden (oynatma dahil) çıkar; otomatik DQ yok; hız sınırı sabit değil.
- **Ekranlar:** Sporcu Detayı, YBT Kontrol, Asistan, Parkur Takibi.
- **Bileşenler:** `CrossingValidity`, `DegreeReview`, `ContinuationEvidence`.
- **Hesaplama kuralları:** < 50 sporcu = hız denetimi yok; sonrasında ≥ 2 ara nokta geçilen Finish okuması finiş değil (silinmez).
- **Kabul kriterleri:** Yeni ekran kendi geçerlilik kuralını yazmaz.
- **Regresyon testleri:** `Revizyon90HataliDereceTests`, `--r90`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-033 — Kaydet / Geri Al ve onay penceresi
- **Amaç:** Her değişikliği geri alınabilir kaydetmek; geri almayı her zaman onayla yapmak.
- **Beklenen davranış:** Ana ekran Geri Al + Ctrl+Z; koyu antrasit / turuncu onay penceresi (Vazgeç varsayılan, ESC = Vazgeç); pencere açıkken kayıt değiştiyse yeniden sorar.
- **Ekranlar:** Ana ekran, Manuel Derece Girişi / Ekle, Toplu Derece, Asistan.
- **Bileşenler:** `undo_history`, `EventRuntime.PreviewNextUndo` / `PreviewPassUndo` / `ConfirmUndo`, `UndoConfirm`, `UndoConfirmDialog`.
- **Hesaplama kuralları:** Geri alma ham okumaya dokunmaz; otomatik ara dereceler de geri alınır.
- **Kabul kriterleri:** Standart beyaz Windows uyarısı kullanılmaz.
- **Regresyon testleri:** `Revizyon74SporcuGeriAlTests`, `Revizyon80GeriAlOnayTests`, `--r80`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-034 — YBT Kontrol (veri bütünlüğü denetimi)
- **Amaç:** Yarış verisini 18 aşamada denetleyip dikkat gerektiren durumları göstermek.
- **Beklenen davranış:** Yalnızca okur; gerçek yarışta açılışta arka planda; eski programla karşılaştırma.
- **Ekranlar:** Veri → YBT Kontrol.
- **Bileşenler:** `RaceIntegrity`, `ControlCenterWindow`, `CompareWithLegacyFile`.
- **Hesaplama kuralları:** Ortak derece incelemesi (`DegreeReview`).
- **Kabul kriterleri:** Hiçbir veriyi değiştirmez.
- **Regresyon testleri:** `Revizyon29IslemeMotoruTests`, `--r29`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-035 — YBT Asistan
- **Amaç:** Yerel kurallı komutlarla denetim, tahmin önizleme ve geri alma.
- **Beklenen davranış:** Yapay zekâ / ağ yok; tanınmayan komut işlem yapmaz; "geri al" onay penceresiyle.
- **Ekranlar:** YBT Asistan paneli.
- **Bileşenler:** `AssistantParser`, `YbtAssistant`, `RaceAudit`.
- **Hesaplama kuralları:** Serbest metinden SQL / sistem komutu üretilmez.
- **Kabul kriterleri:** Kesinleşmiş sonuçta tahmin uygulanmaz.
- **Regresyon testleri:** `Revizyon26AssistantTests`, `--r26`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

## E. Canlı izleme ve yayın

### F-036 — Canlı Spiker Ekranı
- **Amaç:** Canlı geçiş ve finişleri spikere göstermek.
- **Beklenen davranış:** Yalnızca canlı reader okumaları; içe aktarma / elle zaman canlı sayılmaz; sporcu başına tek finiş.
- **Ekranlar:** Spiker penceresi.
- **Bileşenler:** `SpeakerWindow`, `SpeakerFeed`, `EventRuntime.LiveTagApplied`.
- **Hesaplama kuralları:** Ortak halıda Finish rolü öncelikli.
- **Kabul kriterleri:** Yalnızca görüntüleme.
- **Regresyon testleri:** `Revizyon33SpikerTests`, `--r33`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-037 — Parkur Takibi
- **Amaç:** Sporcuların parkurdaki tahmini konumunu ve ilk üçü canlı göstermek.
- **Beklenen davranış:** Yalnızca analiz; geçişi olmayan noktada konum tutulmaz; FINISHED yalnızca gerçek FINISH; GPX yoksa şematik.
- **Ekranlar:** Sol menü → Parkur Takibi.
- **Bileşenler:** `CourseTrackingWindow`, `Timing.App.Tracking`, `EventRuntime.Revision83.cs`.
- **Hesaplama kuralları:** Yöntem geri testte en düşük MAE; uydurma başarı yüzdesi yok.
- **Kabul kriterleri:** Ham okuma / sonuç / sıralama yazılmaz.
- **Regresyon testleri:** `Revizyon83ParkurTakibiTests`, `Revizyon88KesintisizIlerlemeTests`, `--r83`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-038 — Geçmiş yarış simülasyonu (oynatma)
- **Amaç:** Biten yarışı Parkur Takibi'nde zaman çubuğuyla yeniden oynatmak.
- **Beklenen davranış:** Canlı / Geçmiş mod; 00:00:00 bekler; Oynat / Duraklat / Durdur / Baştan; 1x–50x; gelecek veri görünmez.
- **Ekranlar:** Parkur Takibi oynatma çubuğu.
- **Bileşenler:** `ReplayPlayer`, `TrackingRaceData.Until`.
- **Hesaplama kuralları:** Oynatma kayıt yazmaz, start vermez, merkeze göndermez.
- **Kabul kriterleri:** Denetimler görünür (gizli menüye taşınmaz).
- **Regresyon testleri:** `Revizyon86OynatmaTests`, `--r86`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-039 — Dünya rekoru (WR) ve parkur rekoru (CR)
- **Amaç:** Rekor çizgisini Parkur Takibi'nde göstermek.
- **Beklenen davranış:** WR program içinde YOK — yalnızca kaynağıyla elle ve "güncelliği doğrulanmadı"; CR yarış meta'sında; "rekor kırıldı" ilan edilmez.
- **Ekranlar:** Parkur Takibi, Rekor Ayarları.
- **Bileşenler:** `RecordSettingsDialog`, meta `course_records_r83`.
- **Hesaplama kuralları:** "İhtimal" yalnızca güven iyi + parkurun ≥ %25'i gerçek geçişle.
- **Kabul kriterleri:** Rekor değeri uydurulmaz.
- **Regresyon testleri:** `Revizyon83ParkurTakibiTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-040 — Tam ekran yayın görünümü
- **Amaç:** Parkur Takibi'ni yayın için tam ekranda göstermek.
- **Beklenen davranış:** F11 / ESC; takip / oynatma durmaz; 1366×768 – 4K sığar; etiketler çakışmaz.
- **Ekranlar:** Parkur Takibi tam ekran.
- **Bileşenler:** `CourseTrackingWindow.Broadcast.cs`, `BroadcastLayout`.
- **Hesaplama kuralları:** Yıldız oranlı satırlar; sabit piksel yükseklik yok.
- **Kabul kriterleri:** Tahmin motoru / yarış verisine dokunmaz.
- **Regresyon testleri:** `Revizyon89TamEkranTests`, `--r89`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-041 — Dışa aktarma (Excel, PDF, CSV, QuickExport)
- **Amaç:** Sonuçları mesafe / kategori süzgeçleriyle dışa aktarmak.
- **Beklenen davranış:** Mesafe başına sayfa / başlık; tahminler "~" ile (yalnızca Excel / PDF); QuickExport eski program biçimi.
- **Ekranlar:** Dışa Aktar.
- **Bileşenler:** `ResultExporter`, `ExportForm`, `XlsxSheet`, `PdfWriter`.
- **Hesaplama kuralları:** Sporcunun kendi parkurundan (`CourseSplits`); e-posta / telefon yazılmaz.
- **Kabul kriterleri:** Ekrandaki sayı = dosyaya yazılan.
- **Regresyon testleri:** `Revizyon37DisaAktarTests`, `XlsxTests`, `PdfWriterTests`, `--r37`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

## F. Merkezi sunucu ve saha

### F-042 — Merkezi envanter (20 bilgisayar, 20 reader)
- **Amaç:** Cihaz envanterini merkezden almak ve yarış kurulumunda kullanmak.
- **Beklenen davranış:** Salt okunur ekran; ETag / 304; hata → son sağlam önbellek değişmez; devre dışı cihaz yeni seçimde reddedilir.
- **Ekranlar:** Envanter, sihirbaz Reader adımı.
- **Bileşenler:** `CentralInventorySync`, `CentralInventoryCache`, `InventoryWindow`.
- **Hesaplama kuralları:** Anahtar DPAPI ile; ayarlara / günlüğe yazılmaz.
- **Kabul kriterleri:** Ölçülmeyen değer "Bilinmiyor".
- **Regresyon testleri:** `Revizyon60MerkeziEnvanterTests`, `Revizyon61EnvanterEkraniTests`, `Revizyon60DockerTests`, `--r60`, `--r61`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı + Docker ybt-test

### F-043 — Web Admin
- **Amaç:** Bilgisayar, reader, yarış, kullanıcı ve kayıtları merkezden yönetmek.
- **Beklenen davranış:** Varsayılan yönetici / parola yok; değişiklik `X-YBT-Istek: 1` ister ve işlem kaydı yazar; reader veri portu 9999 uyarısı; pasif menüler ("Canlı Veriler", "Uzaktan Yönetim") "Henüz yok".
- **Ekranlar:** Web Admin.
- **Bileşenler:** `YBT.Server/Admin`, `wwwroot/app.js`, `Migrations`.
- **Hesaplama kuralları:** Şema yalnızca ekleme; CSP `default-src 'self'`.
- **Kabul kriterleri:** Kimlik doğrulamasız uç nokta yok (herkese açık sonuç hariç).
- **Regresyon testleri:** `SunucuTests`, `Revizyon59MerkeziSunucuTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı + Docker ybt-test (canlı ybt-dev 0.13.2'de)

### F-044 — Merkezi yetki (yönetim eşleştirmesi) ve yarışı sunucuya gönderme
- **Amaç:** YBT.exe'nin sunucuya yarış gönderme yetkisini tek seferlik eşleştirmeyle almak; yarışı sahaya dağıtmak.
- **Beklenen davranış:** Yönetici adı + parola yalnızca eşleştirmede (saklanmaz); kapsam yalnızca `inventory:read races:write races:publish`; "Alındı" yalnızca Agent onayıyla.
- **Ekranlar:** Yarışı Sunucuya Gönder, Hazırlık penceresi.
- **Bileşenler:** `CentralManagementPairing`, `CentralCredentials`, `CentralRaceClient`, `RaceSendWindow`.
- **Hesaplama kuralları:** Yetki genişletilmez; elle API anahtarı alanı yok.
- **Kabul kriterleri:** Sunucuya ulaşma ≠ saha alındı.
- **Regresyon testleri:** `Revizyon87MerkeziYetkiTests`, `Revizyon71MerkeziYarisTests`, `Revizyon73YarisGonderTests`, `Revizyon73DockerTests`, `--r73`, `--r87`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı + Docker ybt-test

### F-045 — YBT Client (saha uygulaması)
- **Amaç:** Saha bilgisayarında veri toplama ve durum izleme.
- **Beklenen davranış:** Tek ekran; atanmış reader'lar; "Cihazı Eşleştir"; geliştirilmemiş alan "Henüz geliştirilmedi"; saha personeli yalnızca reader saatini eşitleyebilir.
- **Ekranlar:** YBT Client.
- **Bileşenler:** `src/YBT.Client`, `YBT.Client.Setup`.
- **Hesaplama kuralları:** Client'ta sonuç motoru yok.
- **Kabul kriterleri:** Sahte sayı / chip / bağlantı gösterilmez.
- **Regresyon testleri:** `AgentIpcTests`, `Revizyon69BaslatmaTanilamaTests`, `Revizyon66SmartAppControlTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — Client tanılaması (kapı 6. aşama) + otomatik testler; SPOR-COM1'de gerçek kurulum doğrulanmadı

### F-046 — YBT Agent (Windows servisi) ve yerel chip kaydı
- **Amaç:** Saha bilgisayarında reader'a bağlanıp okumaları önce yerel diske yazmak.
- **Beklenen davranış:** Servis `YBTAgent`; `Config\gorev.json`; okuma önce yerel `chip_reads`'e; veri portu ≠ kontrol portu (9999 bağlanılmaz).
- **Ekranlar:** Client (Agent durumu).
- **Bileşenler:** `YBT.Agent.Core`, `AgentReaderManager`, `LocalStore`.
- **Hesaplama kuralları:** Reader komutu yalnızca doğrulanmış saat komutları.
- **Kabul kriterleri:** Ağ kesilse de yerel kayıt sürer.
- **Regresyon testleri:** `AgentCoreTests`, `Revizyon71AgentTests`, `Revizyon92AktarimTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — gerçek Agent süreciyle otomatik testler; gerçek IPICO reader ve SPOR-COM1 ile doğrulanmadı

### F-047 — Güvenli cihaz eşleştirme
- **Amaç:** Saha bilgisayarını tek kullanımlık kodla sunucuya güvenle bağlamak.
- **Beklenen davranış:** 8 karakter kod, 10 dk, tek kullanımlık; anahtar DPAPI; HTTPS (geliştirme HTTP yalnızca özel IP).
- **Ekranlar:** Client eşleştirme, Web Admin bilgisayar kartı.
- **Bileşenler:** `DeviceService`, `CentralDevice`, `DeviceKeyStore`.
- **Hesaplama kuralları:** Kod / anahtar günlüğe yazılmaz.
- **Kabul kriterleri:** Sunucu değişince anahtar gönderilmez.
- **Regresyon testleri:** `Revizyon70EslestirmeTests`, `Revizyon70DockerTests`, `Revizyon70CihazDurumuTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — Docker ybt-test ile gerçek Agent süreci; SPOR-COM1'den eşleştirme doğrulanmadı

### F-048 — Merkezi chip aktarımı ve internet kesintisi
- **Amaç:** Saha okumalarını merkeze, oradan ana YBT'ye kayıpsız taşımak.
- **Beklenen davranış:** "Gönderildi" yalnızca sunucunun `accepted` listesiyle; kesintide bekleyenler birikir, bağlantı gelince gönderilir; mükerrer = aynı reader + aynı ham satır; ana YBT 3 sn'de bir alır.
- **Ekranlar:** Client sayaçları, ana YBT (ara derece).
- **Bileşenler:** `AgentRuntime.Transfer.cs`, `ChipReadService`, `CentralRaceClient.FieldReadsAsync`, `EventRuntime.ApplyCentralReads`.
- **Hesaplama kuralları:** Farklı okumalar birleştirilmez.
- **Kabul kriterleri:** Gerçek farklı okuma mükerrer sayılıp silinmez.
- **Regresyon testleri:** `Revizyon92AktarimTests`, `Revizyon92DockerTests`, `Revizyon92SahaOkumaTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — Docker ybt-test (Nginx durdurularak gerçek kesinti); gerçek reader + SPOR-COM1 ile doğrulanmadı

### F-049 — Reader veri portu hata ayrımı
- **Amaç:** Port yapılandırma hatası, bağlantı reddi, ulaşılamama ve "veri gelmiyor" durumlarını ayrı göstermek.
- **Beklenen davranış:** "PORT YAPILANDIRMA HATASI", "VERİ PORTU BAĞLANTIYI REDDETTİ", "READER'A ULAŞILAMIYOR", "Chip veri bağlantısı var"; envanter değişince Agent yeni portu kendiliğinden alır.
- **Ekranlar:** Client reader kartı, Web Admin reader tablosu.
- **Bileşenler:** `AgentReaderManager.DataPortProblem`, `ProbeTransport`, `DataLinkFailure`.
- **Hesaplama kuralları:** Boş port = 10000; 0 varsayılana çevrilmez.
- **Kabul kriterleri:** Kontrol portu veri portuyla karıştırılmaz.
- **Regresyon testleri:** `Revizyon92AktarimTests`, `Revizyon92DockerTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — Docker ybt-test; SPOR-COM1'de Reader01 / Reader02 portu (9999) kullanıcı tarafından düzeltilmeli

### F-050 — Web Servisleri, sayısal yarış ID ve web sonuç sayfaları
- **Amaç:** Sonuçları merkezi veritabanına yükleyip herkese açık sayfada yayınlamak.
- **Beklenen davranış:** Web ID 1001'den, yeniden kullanılmaz; yayın yalnızca `races:publish`; herkese açık yanıtta kişisel veri yok; her derece kaynağıyla (chip / manual / estimated).
- **Ekranlar:** Web Servisleri, herkese açık `/{id}` sayfası.
- **Bileşenler:** `WebResults`, `WebResultsBuilder`, `WebServicesWindow`, `Admin/WebResults*.cs`.
- **Hesaplama kuralları:** Telefon / e-posta sunucuya hiç gitmez.
- **Kabul kriterleri:** Yayında olmayan yarış 404.
- **Regresyon testleri:** `Revizyon91WebSonucTests`, `--r91`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı + Docker ybt-test

### F-051 — PostgreSQL merkezi veritabanı ve Docker altyapısı
- **Amaç:** Merkezi sunucuyu Docker Desktop'ta (ybt-dev / ybt-test) güvenle çalıştırmak.
- **Beklenen davranış:** Yalnızca 127.0.0.1 yayını; parola dosyadan; şema yalnızca ekleme; güncelleme öncesi yedek.
- **Ekranlar:** — (`docker\YBT-*.ps1`).
- **Bileşenler:** `YBT.Server`, `docker/`, `Migrations`.
- **Hesaplama kuralları:** `down -v`, volume silme, prune yok.
- **Kabul kriterleri:** Gerçek entegrasyon testleri ybt-test'te geçer.
- **Regresyon testleri:** `SunucuTests`, `Revizyon59MerkeziSunucuTests`, `Revizyon60DockerTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — Docker ybt-test (`tools\docker-testleri.ps1`)

### F-052 — Yerel veritabanı (SQLite) ve şema geçişi
- **Amaç:** Yarış verisini SQLite (WAL) ile saklamak, şemayı veri kaybetmeden yükseltmek.
- **Beklenen davranış:** Şema geçişleri sırayla; yeni Id `NextId`; tetikleyicilerle korunan tablolar.
- **Ekranlar:** — (arka plan).
- **Bileşenler:** `EventDatabase`, `SchemaMigration`.
- **Hesaplama kuralları:** Metre `GetDouble` ile okunur.
- **Kabul kriterleri:** Eski şema dosyası açılır, veri korunur.
- **Regresyon testleri:** `EventDatabaseTests`, `SchemaMigrationTests`, `Revizyon49IdYenidenKullanimTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-053 — Yedekleme ve geri yükleme
- **Amaç:** Yarış ve merkezi veritabanını düzenli ve işlem öncesi yedeklemek.
- **Beklenen davranış:** İşlem öncesi güvenlik yedeği (seyreltilmez); düzenli yedek seyreltmesi; Docker `YBT-Yedekle` / `YBT-GeriYukle`.
- **Ekranlar:** Veri menüsü, Docker betikleri.
- **Bileşenler:** `BackupManager`, `EventRuntime.SafetyBackup`, `docker\YBT-Yedekle.ps1`.
- **Hesaplama kuralları:** Aynı saniyede `_2` eki.
- **Kabul kriterleri:** Geri yükleme testi verinin aynısını getirir.
- **Regresyon testleri:** `BackupTests`, `Revizyon49YedekTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-054 — Sürüm bilgisi ve EXE kaynak izlenebilirliği
- **Amaç:** Çalışan EXE'nin sürümünü, revizyonunu, derleme tarihini ve kaynak commit'ini kesin göstermek.
- **Beklenen davranış:** Sürüm EXE'den okunur; kalite kapısı commit kimliğini EXE'ye gömer ve `dist\YBT-<sürüm>.kaynak.txt` yazar; kaydedilmemiş değişiklikle üretilen EXE "-degisiklikli" ekini taşır.
- **Ekranlar:** Hakkında, günlük başlangıç satırı.
- **Bileşenler:** `ProgramVersion`, `derle.ps1` 9. aşama.
- **Hesaplama kuralları:** Kaynakta sürüm metni yazılmaz.
- **Kabul kriterleri:** csproj = EXE = CHANGELOG = Server = Client / Agent / Setup sürümü; EXE commit'i kapının commit'i.
- **Regresyon testleri:** `Revizyon38SurumTests`, `Revizyon95OzellikEnvanteriTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı

### F-055 — Kod imzalama ve Windows güvenlik uyumluluğu
- **Amaç:** Dağıtılan dosyaları kurum içi sertifikayla imzalamak; Windows güvenliğini atlatmadan çalışmak.
- **Beklenen davranış:** Defender / SmartScreen / SAC / güvenlik duvarı kapatılmaz; istisna eklenmez; imzasız dosya imzalı gösterilmez.
- **Ekranlar:** — (paketleme).
- **Bileşenler:** `tools\imza.ps1`, `tools\guvenlik-denetimi.ps1`, `Authenticode`.
- **Hesaplama kuralları:** Geçerli imza ≠ güvenilir yayıncı.
- **Kabul kriterleri:** Özel anahtar / PFX pakete girmez.
- **Regresyon testleri:** `Revizyon64ImzaTests`, `Revizyon66SmartAppControlTests`, `Revizyon67KurumIciImzaTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — kapı 8. aşama; SAC açık SPOR-COM1'de engel çözülmedi (geçerli ticari sertifika yok)

### F-056 — Pencere çerçevesi ve tema
- **Amaç:** Bütün pencerelerde ortak koyu antrasit / turuncu tasarım ve başlık.
- **Beklenen davranış:** `WindowFrame.Apply`; NoResize → yalnızca Kapat; ekrana sığma.
- **Ekranlar:** Bütün pencereler.
- **Bileşenler:** `WindowFrame`, `Theme`, `ScreenFit`.
- **Hesaplama kuralları:** Pencerenin `Template`'i değiştirilmez.
- **Kabul kriterleri:** İlk karede Windows başlığı görünmez.
- **Regresyon testleri:** `Revizyon47PencereTests`, `--r47`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler + arayüz tanılaması)

### F-057 — Ayarlar dosyası
- **Amaç:** Program ayarlarını güvenle saklamak.
- **Beklenen davranış:** Bozuk `ayarlar.json` → uyarı + `ayarlar.json.bozuk-<zaman>` kopyası; parola / API anahtarı açık metin yok.
- **Ekranlar:** Ayarlar.
- **Bileşenler:** `AppSettings`.
- **Hesaplama kuralları:** Yoksa önceki kökten kopyalanır.
- **Kabul kriterleri:** Bozuk dosyanın üzerine yazılmaz.
- **Regresyon testleri:** `Revizyon49AyarDosyasiTests`, `AppSettingsTests`
- **Durum:** Tamamlandı ve doğrulandı
- **Son doğrulama:** 2026-12-15 — 0.15.4 kalite kapısı (otomatik testler)

### F-062 — Web Admin "Canlı Veriler"
- **Amaç:** Yarış sırasında saha bilgisayarlarından merkeze gelen chip okumalarını, aktarım durumunu ve YBT'nin resmi geçişlerini Web Admin'de gerçek verilerle izlemek (Revizyon 96, 1. aşama). Revizyon 95'e kadar bu kayıt "Canlı Veriler ve Uzaktan Yönetim" idi; Uzaktan Yönetim F-065'e ayrıldı.
- **Beklenen davranış:** Menüde etkin. Yarış seçilir; 9 sayaç (toplam ham okuma, sunucuya aktarılan, aktarım bekleyen, geçerli sporcu geçişi, bilinmeyen chip, bağlı bilgisayar / reader, son 1 dakikadaki okuma, aktarım hatası); "Ham Okumalar" / "Geçerli Geçişler" sekmeleri (13 sütun, en yeni önce, 3 sn'de bir yenilenir, "Daha eski kayıtlar"); süzgeçler (mesafe, nokta, bilgisayar, reader, chip, göğüs no, ad, tarih aralığı, durum); nokta başına dakikalık yoğunluk; uyarılar; ekran akışını durdurma (veri toplama sürer); CSV / Excel. Ölçülmeyen değer "Bilinmiyor"; çevrimdışı bilgisayarın sayaçları "son bilinen" olarak ayrı gösterilir, güncel toplama girmez.
- **Ekranlar:** Web Admin → Canlı Veriler.
- **Bileşenler:** `Admin/LiveDataService.cs`, `Admin/LiveEndpoints.cs`, `Admin/LiveExport.cs`, `Admin/LiveModels.cs`, `PostgresAdminStore.Live.cs`, geçiş 9 (`ybt_device_transfer`, `ybt_live_snapshots`), `DeviceService` heartbeat `transfer`, Agent `AgentRuntime.CurrentTransfer`, YBT.exe `LiveSnapshotBuilder` + `CentralRaceClient.SendLiveAsync` + `MainViewModel.LiveSnapshotTick`, `wwwroot/app.js` (`live`).
- **Hesaplama kuralları:** Sunucu sonuç HESAPLAMAZ: geçerli geçiş = YBT.exe'nin canlı anlık görüntüsündeki resmi geçiş (`PUT /api/v1/races/{uid}/live`, yalnızca `races:write`, 10 sn'de bir değişince, 60 sn'de bir canlılık; yalnızca gerçek yarış + merkeze gönderilmiş yarış; telefon / e-posta / doğum tarihi / tahmin YOK). Ham okuma etiketi: resmi geçişle ±500 ms = geçerli; chip listede yok = bilinmeyen; start öncesi; tekrar okuma (geçiş aralığı içinde); En Kısa Geçerli Derece dolmadan (Finish); anlık görüntüden yeni = değerlendiriliyor. Bekleyen = yalnızca çevrimiçi (30 sn) ve bu yarışı bildiren bilgisayarların Agent sayacı. Uyarı: reader bağlı değil = bağlantı arızası; bağlı ama 3 dk okuma yok → ≥ 3 sporcu sonraki noktadan geçtiyse arıza şüphesi, yoksa "henüz sporcu geçmemiş olabilir".
- **Kabul kriterleri:** Sayılar yalnızca kayıtlı veriden; oturumsuz / anahtarla okunamaz; dışa aktarma işlem kaydına yazılır (ad / chip değil, satır sayısı); CSV formül enjeksiyonu engellenir; eski anlık görüntü yenisini ezmez; ana makine reader'larının okumaları sunucuda yoktur (ekranda yazılır).
- **Regresyon testleri:** `WebAdminTests`, `Revizyon96CanliVeriTests`, `Revizyon92AktarimTests`, `Revizyon92DockerTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.15.5 otomatik testler (bellek içi sunucu, gerçek Agent kodu + sahte reader, Docker ybt-test PostgreSQL); gerçek reader + SPOR-COM1 ile sınanmadı

### F-063 — Merkezden uzaktan reader saat eşitleme
- **Amaç:** Reader saatini merkezden (Web Admin) uzaktan okumak ve eşitlemek.
- **Beklenen davranış:** Revizyon 97: Web Admin → Uzaktan Yönetim → reader "Saati oku" / "Saati eşitle (onay ister)". Agent mevcut güvenli yolu kullanır (belgelenmiş `getdate` / `setdate`, `ClockChangeBlocker`). Yarış sürerken sunucu reddeder (onayla da), Agent'taki engel de durur. Ana YBT.exe'den uzaktan eşitleme yok.
- **Ekranlar:** Web Admin → Uzaktan Yönetim (reader işlemleri).
- **Bileşenler:** `RemoteCommands` (`reader.read-clock`, `reader.sync-clock`), Agent `AgentRuntime.Commands.cs` → `AgentReaderManager.SyncAsync` / `ReadClockAsync`.
- **Hesaplama kuralları:** Saat algoritması ortak `Timing.Clock` (değişmedi).
- **Kabul kriterleri:** Yarış sürerken eşitleme reddedilir; riskli işlem onay ister; sonuç yalnızca Agent ölçüp bildirince.
- **Regresyon testleri:** `WebAdminTests`, `Revizyon71AgentTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.15.6 otomatik testler (yarış sürerken red; Agent eşitleme sahte IPICO sunucusuyla R71'den); gerçek reader'da uzaktan sınanmadı

### F-065 — Web Admin "Uzaktan Yönetim"
- **Amaç:** Saha bilgisayarlarını, reader'ları, Client / Agent'ı yetkili Web Admin kullanıcısıyla uzaktan izlemek ve tanımlı güvenli işlemlerle yönetmek (Revizyon 96 talebinin 2. aşaması, Revizyon 97). 3. aşama F-066.
- **Beklenen davranış:** Menüde etkin. Kartlar (20 + 20 tek ekran): bilgisayar, IP, çevrimiçi / çevrimdışı, son bağlantı, yarış / mesafe / nokta, reader ışıkları (siyah / kırmızı / yeşil; turuncu = START vermeye hazır), Agent / Client sürüm ve durumu, işlemci / bellek / disk, chip sayaçları. Panel: ayrıntı, 21 tanımlı işlem, onay penceresi (uyarılar, yarış durumu, geçerlilik), son komutlar ve sonuç ayrıntısı, Bekliyor komutu iptal.
- **Ekranlar:** Web Admin → Uzaktan Yönetim; YBT Client (bağlantı kesildi metni); Log Kayıtları.
- **Bileşenler:** `Admin/RemoteModels.cs`, `Admin/RemoteCommandService.cs`, `Admin/RemoteViewService.cs`, `Admin/RemoteEndpoints.cs`, `PostgresAdminStore.Remote.cs`, geçiş 10 (`ybt_device_commands`, `ybt_device_health`), `DeviceService` heartbeat (`health`, `commands`), Agent `AgentRuntime.Commands.cs` + `MachineHealth.cs` + `AgentReaderManager.Remote.cs` + `LocalStore.LastReadsOf`, Client `ClientBridge.cs`, YBT.exe `LiveSnapshotBuilder.StartReadyOf`, `wwwroot/app.js` (`remote`).
- **Hesaplama kuralları:** Teslim yalnızca heartbeat yanıtı (yeni port yok). Durumlar: Bekliyor → Cihaza ulaştı → Uygulanıyor → Başarılı / Başarısız; Zaman aşımı; İptal. "Cihaza ulaştı" yalnızca Agent "alındı" deyince; sunucu o anda süre / iptal denetler, izin yoksa Agent uygulamaz. Geçerlilik: riskli / bağlantı / Client açma 2 dk, diğer 5 dk (30 sn–15 dk); ulaşıp sonuç bildirmeyen komut süre + 3 dk sonra zaman aşımı. Aynı istek kimliği = aynı komut; aynı bilgisayar + reader + komut etkinken yenisi 409. Yarış sürerken saat eşitleme yasak; riskli = açık onay. Turuncu = reader YEŞİL + YBT.exe canlı bildiriminde START hazır (≤ 90 sn). Çevrimdışı bilgisayarın sağlık / sayaçları "son bilinen".
- **Kabul kriterleri:** Serbest komut / betik yok; "başarılı" yalnızca Agent bildirince; süresi dolan komut sonradan uygulanmaz; aynı komut iki kez uygulanmaz (yeniden başlatmada da); komut / sonuç işlem kaydında; yalnızca yönetici gönderir; Agent servis yeniden başlatmada yerel kayıtlar korunur; Client kapalıyken Agent okumaya devam eder; servis kullanıcı oturumunda program başlatmaz.
- **Regresyon testleri:** `WebAdminTests`, `Revizyon96UzaktanAgentTests`, `Revizyon96StartHazirTests`, `Revizyon92DockerTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.15.6 otomatik testler (bellek içi sunucu, gerçek Agent kodu + sahte merkez / reader, Docker ybt-test PostgreSQL); SPOR-COM1'de servis kipi ve gerçek reader ile sınanmadı

### F-067 — Reader çift port standardı (veri portu / kontrol portu)
- **Amaç:** Ham chip okumalarının geldiği VERİ portu ile saat okuma, NTP eşitleme ve cihaz komutlarının gittiği KONTROL portunu her katmanda ayrı tutmak (Revizyon 98; kalıcı standart).
- **Beklenen davranış:** Web Admin Reader Düzenle'de iki alan yan yana: Veri portu (varsayılan 10000) ve Kontrol portu (varsayılan 9999), ikisi de düzenlenebilir, aynı olamaz. Reader listesinde iki sütun. Sunucu iki portu ayrı saklar ve ayrı gönderir. Agent ve YBT.exe iki portu merkezden kendiliğinden alır; chip okuması yalnızca veri portundan, saat / komut yalnızca kontrol portundan. Her port için ayrı test (Uzaktan Yönetim "Veri portunu test et" / "Kontrol portunu test et"). Yalnızca kontrol portu çalışan reader hazır gösterilmez. Mevcut yarışlar yeniden oluşturulmaz, cihazlar yeniden eşleştirilmez.
- **Ekranlar:** Web Admin → Reader'lar (liste, Reader Düzenle); Web Admin → Uzaktan Yönetim; YBT Client reader kartı; YBT.exe Zamanı Eşitle.
- **Bileşenler:** Sunucu geçiş 11 `ybt_reader_ports`, `Reader.ControlPort` / `DataPort`, `InventoryService.ValidReader`, `AdminEndpoints.ReaderDto`, `DeviceService` reader listesi; Agent `AssignedReader.ControlPort`, `AgentReaderManager.ControlPortOf` / `DataPortProblem`, `ReaderClockService.PortOf`; YBT.exe `CentralReader.ControlPort`, `InventoryReader.ControlPort`, `EventRuntime.ControlPortFor` / `DataPortConflict`, `MainViewModel.RefreshControlPorts`.
- **Hesaplama kuralları:** Kontrol portu tanımsızsa 9999 (IPICO belgelenmiş). Veri portu boşsa 10000. Veri = kontrol portu ve veri = 9999 yapılandırma hatasıdır (bağlanılmaz). Yarış reader kaydındaki veri portu değiştirilmez; kontrol portu envanterden canlı okunur.
- **Kabul kriterleri:** İki alan ayrı kaydedilir; eski kayıtlar 9999 ile gelir; saat komutu genel porta değil reader'ın kendi kontrol portuna gider; veri portuna komut yazılmaz; yalnızca kontrol portu yanıt verirken reader siyah.
- **Regresyon testleri:** `WebAdminTests`, `Revizyon98CiftPortAgentTests`, `Revizyon98CiftPortTests`, `Revizyon92AktarimTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.15.7 otomatik testler (bellek içi sunucu, gerçek Agent kodu + sahte IPICO kontrol sunucuları, YBT.exe çalışma zamanı); gerçek reader'da özel kontrol portuyla sınanmadı

### F-068 — YBT Client zaman eşitleme, GEÇEN SPORCU sayacı ve ekran boyutlandırma
- **Amaç:** Saha Client'ında reader saatinin güvenilir ve kararlı gösterilmesi, gerektiğinde güvenli eşitleme, noktadan geçen sporcu sayısının merkezden doğrulanmış olarak görülmesi ve dört sayacın her ekrana sığması (Revizyon 99).
- **Beklenen davranış:** Saat durumu ZAMAN EŞİT / ZAMAN EŞİT DEĞİL / ZAMAN DOĞRULANAMADI ayrı; sınırdaki ya da değişen karar ek ölçümle doğrulanır, başarısız ölçümde eski ölçümle yeşil gösterilmez; saatler aynı ölçüm anından onda bir saniyeyle ve fark satırıyla. Turuncu ZAMANI EŞİTLE yalnızca bağlı + eşit değil / doğrulanamadı iken görünür; yarış sürerken, durum doğrulanamazken ya da NTP yokken pasif ve nedeni yazılı; eşitleme sonrası yeniden ölçüm, eşitse yeşil + düğme kalkar, değilse kırmızı + neden. Dört sayaç OKUNAN CHIP · AKTARILAN · BEKLEYEN · GEÇEN SPORCU tek satır, eşit genişlik; GEÇEN SPORCU mavi, merkezden; sunucu kesilince son değer "güncel değil"; yeni denemede 0'dan.
- **Ekranlar:** YBT Client ana ekranı (reader kartı, sayaçlar); YBT.exe reader ışık metni.
- **Bileşenler:** `Timing.Clock` `ClockVerdict` / `ReaderClockMath.VerdictOf` / `ReaderClockService.MeasureAsync` (`ConfirmProbes`, `DecidedVerdictOf`); Agent `AgentReaderManager.Cards` (`ReaderCard.Verdict` / `SyncBlockedReason` / `SyncError`), `AgentRuntime.Passed.cs`, `AgentStatus.PassedAthletes`; sunucu `Admin/PassedAthletes.cs`, `DeviceService` heartbeat `passedAthletes`, `LivePassUpload.Role`, `LiveDistanceUpload.Attempt`; YBT.exe `LiveSnapshotBuilder.RoleCode`, `EventRuntime.DecidedClockVerdictOf`; Client `ClientMainWindow` (`Counter`, `Rescale`, `ReaderView`); Setup `EnsureOldAgentStopped`.
- **Hesaplama kuralları:** Tolerans merkezden (500 ms), değişmez. Eşit = |fark| + belirsizlik ≤ tolerans; eşit değil = |fark| − belirsizlik > tolerans ya da saat dilimi farkı; arası sınırda (doğrulanamadı). GEÇEN SPORCU = YBT.exe resmi geçişlerinde (kaynak chip) bu bilgisayarın noktasında, aynı rolde, aynı denemede geçişi olan sporcu sayısı (DQ / DNS hariç); mesafe başına birincil rol FINISH > ara nokta > START toplanır; deneme uyuşmazlığı ya da ortak halıda rolsüz kayıt = sayı yok.
- **Kabul kriterleri:** Aynı sporcunun 28 okuması = 1; ikinci sporcu = 2; DQ kaldırılınca sayı artar; sıfırlamada eski sayı gösterilmez; sunucu kesilince son değer + "güncel değil"; Client / Agent yeniden başlasa da son değer; yarışta düğme pasif + neden; 12 çözünürlük / ölçek birleşiminde dört kutu tek satır, kesilmeden.
- **Regresyon testleri:** `Revizyon99SaatKarariTests`, `WebAdminTests`, `Revizyon71AgentTests`, `Revizyon99KurulumTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon96CanliVeriTests`, `Revizyon103GecenSporcuAgentTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.15.8 otomatik testler (sahte IPICO kontrol sunucusu, bellek içi sunucu, gerçek Agent kodu) ve YBT Client tanılaması 68 / 68; gerçek Reader01 / SPOR-COM1 ve gerçek 4K / %150 ekranda sınanmadı

### F-069 — IPICO Dashboard yöntemiyle reader saat ölçümü ve eşitleme
- **Amaç:** Reader saatini IPICO Dashboard'un gerçek yöntemiyle (IP-X, saniyenin yüzde biri) daha hassas ölçmek / eşitlemek ve kendiliğinden kırmızı / yeşil değişimini kök nedeninden gidermek (Revizyon 100).
- **Beklenen davranış:** Reader help'te saat komutlarını listeliyorsa aynı bağlantıda IP-X okuması metin getdate ile çapraz doğrulanır; tutarlıysa ölçüm ve eşitleme IP-X ile (5'e kadar sorgu, ACK zorunlu, eşitleme sonrası yeniden ölçüm), değilse eski yöntem ve IP-X ayarı gönderilmez. Reader ve NTP aynı tekdüze zaman çizgisinde karşılaştırılır, NTP yaşı belirsizliğe eklenir. Tolerans 500 ms değişmez. Bilgisayardan ses yok; reader hafızası / firmware / ağ ayarı ve Windows saati değiştirilmez; yarış sürerken eşitleme yok.
- **Ekranlar:** YBT.exe Reader Saati / Zamanı Eşitle, Tüm Reader Dashboard ışıkları; YBT Client reader kartı (Agent aracılığıyla); salt okunur `YBT.exe --ipico-izle`.
- **Bileşenler:** `Timing.Reader.IpicoControlProtocol` (`IpxGetDateFrame`, `IpxSetDateFrame`, `IsValidIpxSetDate`, `IsIpxSetDateAck`, `TryParseIpxDate`), `IpicoControlClient.GetDateIpxAsync` / `SetDateIpxAsync`; `Timing.Clock` `ReaderClockProbeSession(ipx)`, `ReaderClockSynchronizer.SyncAsync(ipx)`, `ReaderClockService.IpxUsableAsync` / `ReportFor`; `Timing.App.ReaderClockMonitor`; `EventRuntime.PreferIpxClock` / `ClockIpxVerified`.
- **Hesaplama kuralları:** IP-X okuma aralığı = [okuma − 10 ms, okuma + 10 ms] ∩ gönderim / alım anları; metin getdate [R, R + 1 sn). Çapraz doğrulama: iki aralık (5 ms payla) kesişmeli. Fark = ölçüm (bağlantının tekdüze çizgisi) + çizgi − referans farkı − NTP farkı; belirsizlik = ölçüm yarı genişliği + NTP belirsizliği + NTP yaşı (100 ppm). Karar `ReaderClockMath.VerdictOf` (değişmedi).
- **Kabul kriterleri:** Çerçeveler Dashboard ile bayt bayt aynı; desteklenen reader'da IP-X yarı genişliği < 40 ms ve 1,7 sn kaymış saat eşitlenip yeniden ölçümde EŞİT; desteklemeyen reader'a IP-X ayarı gönderilmez; ACK yoksa başarı gösterilmez; duvar saati kayması fark hesabını bozmaz.
- **Regresyon testleri:** `Revizyon100DashboardSaatTests`, `Revizyon63ReaderSaatTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon98CiftPortTests`, `Revizyon99SaatKarariTests`, `Revizyon71AgentTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.15.9 otomatik testler (sahte IPICO kontrol sunucusu IP-X kipiyle); gerçek reader'da IP-X desteği, hassasiyet ve bip sesi sınanmadı (`docs/READER_SAAT_DONANIM_TESTI.md`)

### F-070 — Kontrol portu geçici hata yönetimi ve eşitleme sonrası reader bip sesi
- **Amaç:** Reader kontrol servisinin geçici "perl server down" yanıtında zaman eşitlemenin kalıcı olarak reddedilmesini önlemek, aynı reader'a 9999 komutlarının çakışmasını engellemek ve başarılı fiziksel zaman eşitlemesinde reader'ın IPICO Dashboard'daki gibi iki kısa bip sesi çıkarmasını sağlamak (Revizyon 101).
- **Beklenen davranış:** "Sorry, perl server down, try again later" geçici hata sayılır: kontrol bağlantısı (yalnızca 9999) güvenle yeniden kurulur, 0,5 / 1 / 2 sn beklemelerle en çok 3 kez yeniden denenir; başarısızsa setdate gönderilmeden "kalıcı uyumsuzluk değil" iletisi. Doğrulanmış komut desteği (help getdate + setdate) reader + yerel arayüz başına hatırlanır, help her Eşitle'de gönderilmez; geçici yanıt hatırlanmaz, IP-X'i kapatmaz. Destek doğrulanmadan saat ayarı gönderilmez. Aynı reader'a komut sırası süreç genelinde tek. Başarılı eşitlemeden sonra reader saati yeniden ölçülür. Bip: YBT ayrı ses komutu göndermez (Dashboard'da yok); bip yalnızca reader'ın Set-Date çerçevesine kendi tepkisi olarak beklenir — otomatik saat denetiminde, kırmızı → yeşil geçişinde ve başarısız eşitlemede ayar çerçevesi gönderilmediğinden bip olmaz. Bilgisayardan / Windows'tan ses çalınmaz. Veri portu (10000) bağlantısı kesilmez; yarış sürerken saat değiştirme kuralları değişmez.
- **Ekranlar:** YBT.exe Zamanı Eşitle / Reader Saati, Tüm Reader Dashboard; YBT Client reader kartı (Agent); Web Admin Uzaktan Yönetim saat eşitleme komutu (Agent).
- **Bileşenler:** `Timing.Reader.IpicoControlProtocol.IsTransientServiceReply`, `ReaderBusyException`, `IpicoControlClient` (okuma sırasında algılama); `Timing.Clock.ReaderClockService` (`HelpForAsync`, `BusyBackoffAsync`, `BusyRetryDelays`, `NegativeHelpRetry`, statik `HostGates`, `MeasureCoreAsync`), `ReaderClockSyncOutcome.Busy`; Agent `AgentReaderManager` ve uzaktan komutlar aynı servisi kullanır.
- **Hesaplama kuralları:** Yeniden deneme sayısı 3 (toplam 4 deneme), beklemeler 500 / 1000 / 2000 ms; olumsuz help 5 dk; IP-X olumsuz sonucu yalnızca gerçek "desteklenmiyor" / zaman aşımında 10 dk (değişmedi). Saat farkı / karar / tolerans Revizyon 99–100 kuralları (değişmedi; ±50 ms içinde saat değiştirilmez).
- **Kabul kriterleri:** Reader açılırken iki perl down yanıtından sonra ölçüm başarılı ve sonraki Eşitle setdate gönderir; doğrulanmış yetenekte ikinci Eşitle help göndermez; eşitleme ortasındaki geçici yanıt yeni bağlantıyla yeniden denenip başarılır; sürekli hata 4 denemede durur, setdate gönderilmez, hata geçince hemen çalışır; IP-X reader'da perl down sonrası tek `ab000701` çerçevesiyle eşitlenir; kaynakta bilgisayar sesi yok. Gerçek reader'da: yeniden başlarken Eşitle düzeliyor ve başarılı eşitlemede iki kısa bip duyuluyor.
- **Regresyon testleri:** `Revizyon101PerlServerDownTests`, `Revizyon100DashboardSaatTests`, `Revizyon63ReaderSaatTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon98CiftPortTests`, `Revizyon99SaatKarariTests`, `Revizyon71AgentTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.16.0 otomatik testler (sahte IPICO kontrol sunucusu `BusyReplies` kipi); gerçek reader'da geçici hata davranışı ve iki kısa bip sesi sınanmadı (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 6)

### F-071 — Evrensel reader veri bağlantısı standardı (kalıcı TCP bağlantısı)
- **Amaç:** Bütün reader'ların chip veri bağlantısını, chip gelmese bile gerçek bir kopma olmadıkça açık tutmak; gereksiz kopma / yeniden bağlanma döngülerini ve bunların yol açabileceği okuma kaybını önlemek (Revizyon 102).
- **Beklenen davranış:** Mevcut ve sonradan eklenen bütün reader'lar (YBT.exe doğrudan, Agent saha; Start / TP / Finish / ortak Start-Finish) aynı ortak taşıyıcı ve politikayı kullanır. Okuma zaman aşımı yok; reader'a veri portundan bayt yazılmaz. Gerçek kopma = reader kapatma / sıfırlama ya da ~60 sn boyunca ağ düzeyinde hiç TCP yanıtı olmaması; o zaman otomatik yeniden bağlanılır. Kopma türü günlükte ayrı yazılır. Bir reader'ın sorunu diğerlerini etkilemez. Saat ölçümü / eşitleme kontrol portundan, veri bağlantısını kesmeden. Merkeze bağlı yarışta saha bilgisayarına atanmış merkezi reader'a ana YBT.exe toplu bağlantıda ikinci bağlantı açmaz. Renk standardı değişmez (chip gelmemesi rengi değiştirmez).
- **Ekranlar:** YBT.exe reader kartları / Reader Yönetimi / Tüm Reader Dashboard ışıkları ve olayları; YBT Client reader kartları (Agent); Web Admin cihaz durumu (Agent heartbeat'inden).
- **Bileşenler:** `Timing.Reader.ReaderLinkPolicy`, `ReaderLinkDrop`, `PeerClosedException`, `TcpLineTransport`, `ReaderSession`; `EventRuntime.PlanConnectAll` (`AgentOwned`); Agent `AgentReaderManager` (aynı taşıyıcı).
- **Hesaplama kuralları:** Canlılık yoklaması 20 sn boşta sonra başlar, 4 sn arayla 10 yoklama; hepsi yanıtsızsa (≈ 60 sn tam sessizlik) kopma. Herhangi bir TCP yanıtı sayacı sıfırlar. Yeniden bağlanma beklemeleri değişmedi.
- **Kabul kriterleri:** Chip'siz 5 / 15 / 30 / 60 dk boyunca bağlantı tek oturumda kalır, sonra ilk chip alınır; gerçek Ethernet kesintisinde ~1 dk içinde kopma anlaşılır ve kablo takılınca kendiliğinden bağlanır; biri koparken diğer reader'lar etkilenmez; 20 reader eş zamanlı; saat sorgusu / eşitleme sırasında veri bağlantısı kesilmez; sonradan eklenen reader aynı standarda uyar.
- **Regresyon testleri:** `Revizyon102ReaderBaglantiTests`, `Revizyon102SaatVeriAyrimiTests`, `Revizyon49TumunuBaglaTests`, `Revizyon49CanliKayitTests`, `Revizyon101PerlServerDownTests`, `Revizyon71AgentTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-15 — 0.16.1 otomatik testler (yerel sahte reader'lar, 20 reader); gerçek reader'da 0.16.0 ile 30 dk salt dinleme karşılaştırması (aşağıdaki TEST_REPORT T-118); 5 / 15 / 30 / 60 dk chip'siz bekleme (0.16.1), Ethernet kesintisi, çoklu gerçek reader / saha bilgisayarı sınanmadı (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 7)

### F-072 — Reader saat doğrulamasında saat bileşenlerinin ayrılması
- **Amaç:** Reader saatini yalnızca güvenilir referansla (NTP) doğrulanmış bir farka göre "eşit değil" saymak; chip paketinin aktarım gecikmesini ve Windows saatinin farkını reader saat farkı saymamak (Revizyon 103).
- **Beklenen davranış:** Sistem uyarısı, reader ışığı, Client ve Web Admin aynı ortak kararı kullanır: doğrudan ölçüm (kontrol portu getdate) önce, NTP referansıyla. Canlı chip tahmini tek yönlü sınırdır — reader NTP'nin gerisinde görünüyorsa "eşit değil" denmez (sınırda / doğrulanmadı, yeşil de değil), ileride görünüyorsa gerçek uyuşmazlık. Uyarı metni Windows − NTP, reader − NTP ve aktarım gecikmesini (iki ölçüm varsa) ayrı yazar. Tolerans 500 ms değişmez. Ham zaman damgaları ve reader saati değişmez. Desteklemediği anlaşılan IP-X çerçevesi reader'a tekrar gönderilmez.
- **Ekranlar:** YBT sistem uyarıları / günlük, reader ışıkları, Reader Yönetimi saat durumu; Client reader kartları; Web Admin.
- **Bileşenler:** `Timing.Clock.ReaderClockMath` (`Compute`, `VerdictOf`), `EventRuntime.StatusFor` / `GetClockStatus` / `CheckClockDrift` / `GetClockBreakdown`, `ReaderClockBreakdown`, `ReaderClockService.IpxMaxUnanswered`.
- **Hesaplama kuralları:** Pasif tahmin = −min(PC varış − reader zamanı); gerçek fark ≥ bu değer. Karar: doğrulanmışsa Equal; pasif ve negatif fark → Borderline; aksi halde ortak tolerans kuralı. Aktarım gecikmesi = doğrudan (reader − PC) − pasif tahmin (yalnızca ikisi varken).
- **Kabul kriterleri:** Windows saati NTP'den ileri ve reader NTP'ye eşitken "SAAT FARKI" uyarısı yok ve ışık yeşil; reader gerçekten ileride ya da doğrudan ölçümde ±500 ms dışında ise uyarı; IP-X yanıtlamayan reader'a en çok 2 deneme.
- **Regresyon testleri:** `Revizyon103SaatKokNedenTests`, `Revizyon99SaatKarariTests`, `Revizyon100DashboardSaatTests`, `Revizyon54ReaderTests`, `Revizyon65ZamanEsitlemeTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-16 — 0.16.2 otomatik testler (gerçek olayın değerleriyle sahte reader + sahte NTP); gerçek reader'da 0.16.2 ile sınanmadı

### F-073 — Reader bağlantı ve zaman kararlılığı tanılaması (60 dk)
- **Amaç:** Gerçek reader'da uzun süreli bağlantı ve saat kararlılığını salt okunur ölçüp kopmaların ve renk değişimlerinin kaynağını (reader / ağ / bu bilgisayar) kanıtla ayırmak (Revizyon 103).
- **Beklenen davranış:** `YBT.exe --reader-kararlilik <ip> <klasör> [dakika] [veri portu] [kontrol portu]` (varsayılan 60 dk, 10000, 9999): veri portunu ortak taşıyıcıyla yalnızca dinler (bayt yazmaz), kontrol portundan yalnızca help / getdate (saat değişmez, IP-X yok); kopma türleri, chip sayısı, en uzun chip'siz süre, 30 sn'de bir reader − NTP ve Windows − NTP, karar değişimleri, ağ kartı bağlantı olayları; `kararlilik.csv` + `kararlilik-ozet.txt`.
- **Ekranlar:** Yok (komut satırı tanılaması).
- **Bileşenler:** `Timing.App.ReaderStabilityMonitor`, `ReaderClockMonitor.ProbeAsync`, `Timing.Desktop.NetworkAdapterEvents`, `App.RunStabilityMonitorAsync`.
- **Hesaplama kuralları:** Karar ortak tolerans kuralıyla (±500 ms); ölçüm ile NTP aynı tekdüze zaman çizgisinde.
- **Kabul kriterleri:** Sahte reader'da kopma türüyle sayılır, yeniden bağlanılır, saat kararı ve Windows farkı ayrı yazılır, reader'a setdate / IP-X gönderilmez.
- **Regresyon testleri:** `Revizyon103SaatKokNedenTests`, `Revizyon100DashboardSaatTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-16 — 0.16.2 sahte veri reader'ı + sahte kontrol sunucusuyla; gerçek reader'da 60 dk kullanıcı tarafından çalıştırılmadı (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 8)

### F-074 — Saha bilgisayarında yerel GEÇEN SPORCU sayımı
- **Amaç:** Client GEÇEN SPORCU sayacını saha bilgisayarının kendi chip okumalarından, internet / ana YBT bağlantısından bağımsız ve doğru (tekil sporcu) saymak (Revizyon 103).
- **Beklenen davranış:** Agent yarış görevindeki chip listesiyle (TagList / StartList eşleşmesi; kişisel veri yok) kendi yerel okumalarını sayar: mesafe ve nokta rolü başına her kayıtlı sporcu bir kez; birden çok chip, tekrar okuma, aynı noktadaki birden çok reader tekrar saymaz; yalnızca güncel deneme ve resmi start − 2 sn sonrası; başlamamış mesafe 0; ortak Start / Finish'te FINISH start + Min Lap'ten sonra; bilinmeyen chip sayılmaz. Ham okuma sayısı ayrı. Çevrimdışı ve yeniden başlatmada sürer. Yerel sayım yoksa merkez değeri ve nedeni gösterilir.
- **Ekranlar:** YBT Client sayaç kutusu (`count:passed`) ve notu; Web Admin Canlı Veriler bilgisayar tablosu "Geçen sporcu (yerel)".
- **Bileşenler:** `EventRuntime.CentralChipMap`, `CentralRaceClient`, sunucu `RaceService.Revision103.cs`, `PostgresAdminStore.Passed.cs`, geçiş 12; Agent `PassedCounter`, `AgentRuntime.LocalPassed.cs`, `LocalStore.ReadsForCount`, `AgentStatus.PassedSource / PassedNote`.
- **Hesaplama kuralları:** Toplam = her mesafenin birincil yuvası (finish > checkpoint > start); grup startı (grup adıyla) mesafe startının yerine geçer (motorla aynı).
- **Kabul kriterleri:** Aynı sporcu çok chip / çok reader ile bir kez; üç mesafe farklı startlarla; başlamamış mesafe 0, start gelince geriye dönük sayılır; deneme sıfırlamasında yeni denemeden; internet kesikken artar; yeniden başlatmada korunur.
- **Regresyon testleri:** `Revizyon103GecenSporcuSayimTests`, `Revizyon103GecenSporcuAgentTests`, `Revizyon103ChipListesiTests`, `Revizyon99SaatKarariTests`, `WebAdminTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-16 — 0.16.2 otomatik testler (gerçek Agent kodu, bellek içi sunucu); gerçek PostgreSQL'de yalnızca Docker ybt-test, SPOR-COM1 ve gerçek reader'da sınanmadı

### F-075 — Reader veri portu komut kanalı denemesi
- **Amaç:** Elite reader denetleyicisinin seri protokol komutlarını (IPICO Reader Serial Protocol v1.00) veri portundan kabul edip etmediğini gerçek cihazda tek salt okunur komutla kanıtlamak (Revizyon 104).
- **Beklenen davranış:** `YBT.exe --ipico-veri-portu-dene <ip> <klasör> [veri portu]` 15 sn dinler, `ab00000222` + CR LF'yi bir kez gönderir, 15 sn dinler, koparsa bir kez yeniden bağlanıp dinler; sonucu (Get Date yanıtı / hata çerçevesi / yanıt yok / koptu / gönderilmedi) ve bütün ham satırları `veri-portu-deneme.txt`'ye yazar. Başka bayt gönderilmez, reader ayarı değişmez.
- **Ekranlar:** Yok (komut satırı tanılaması).
- **Bileşenler:** `Timing.App.ReaderDataPortProbe`, `App.RunDataPortProbeAsync`, `ReaderLinkPolicy`, `LineSplitter`, `IpicoControlProtocol.TryParseIpxDate`, `Lrc`.
- **Hesaplama kuralları:** Get Date yanıtı `TryParseIpxDate` (LRC, uzunluk, tarih); hata çerçevesi `ab` + ID + `00` + `f0..f5` + doğru LRC; yalnızca komuttan sonraki satırlar sonucu belirler.
- **Kabul kriterleri:** Tam olarak 12 bayt gönderilir; chip satırları aynen kaydedilir; dört yanıt türü ayrılır; bağlanılamazsa hiçbir şey gönderilmez.
- **Regresyon testleri:** `Revizyon104VeriPortuDenemeTests`, `Revizyon102ReaderBaglantiTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-16 — 0.16.3 sahte reader'larla otomatik testler; gerçek reader'da çalıştırılmadı

### F-076 — Reader kontrol portunda başka program uyarısı
- **Amaç:** Aynı reader'ın 9999 kontrol portuna başka bir programın (iPicoWiz, IPICO Dashboard, başka YBT / Agent) bağlı olduğunu operatöre ayrı ve anlaşılır biçimde bildirmek (Revizyon 106).
- **Beklenen davranış:** YBT'nin açık kontrol bağlantısına başka bağlantının sorgusuna verilmiş saat yanıtı düşünce reader başına kayıt tutulur (10 dk geçerli), günlüğe "Revizyon 106: BAŞKA PROGRAM" uyarısı yazılır; YBT.exe reader durum metnine "başka program bağlı olabilir" eklenir, Client kartında turuncu satır görünür. Renk ve ölçüm reddetme kuralı değişmez.
- **Ekranlar:** YBT.exe reader kartları / Reader Yönetimi / Reader Dashboard (ortak ışık metni ve ayrıntısı), YBT Client reader kartı.
- **Bileşenler:** `IpicoControlClient.ForeignReplies` / `ForeignRepliesSeen`, `ReaderClockService.ForeignActivityOf`, `ForeignControlActivity`, `EventRuntime.ForeignControlOf`, `ReaderCard.ForeignControl`, `ReaderView` (`reader:foreign`).
- **Hesaplama kuralları:** Yalnızca gerçek tarih yanıtı satırları (`date.` ya da geçerli IP-X tarih çerçevesi) sayılır; YBT'nin zaman aşımına uğrayan kendi sorgusunun `LateReplyWindow` (5 sn) içinde gelen yanıtı ve bağlantı açılışındaki kalıntı sayılmaz.
- **Kabul kriterleri:** İkinci bağlantının getdate sorgusu YBT bağlantısında 1 başka program yanıtı sayılır; kendi geç yanıtı sayılmaz; reader'a ek komut gönderilmez; ışık rengi değişmez; uyarı 10 dk sonra kalkar.
- **Regresyon testleri:** `Revizyon106CiftBaglantiTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon101PerlServerDownTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-16 — 0.16.5 sahte reader ile otomatik testler ve Client tanılaması; gerçek reader + iPicoWiz ile denenmedi

### F-077 — Saat eşitlemesinde IPICO Dashboard yöntemi ve saat sorgusu hatalarının ayrılması
- **Amaç:** Reader saatini IPICO Dashboard'un Elite reader'da kullandığı yöntemle ayarlamak (reader'ın kendi iki kısa bip'i bu çerçeveye tepki olabilir) ve periyodik saat denetiminde başarısız sorguyu gerçek saat farkından ayırmak (Revizyon 107).
- **Beklenen davranış:** IP-X Get-Date'e sessiz kalan reader'da "Zamanı Eşitle" tek IP-X Set-Date gönderir, sonucu metin getdate ile doğrular; çerçeve reddedilir / etkisiz kalırsa aynı eşitlemede metin setdate. Desteklenmeyen IP-X Get-Date reader başına kanıtla kalıcı kaydedilir (help değişince / 30 günde bir yeniden doğrulanır; bağlantı sorunu karar sayılmaz), program yeniden açılınca gönderilmez, uyarı üretmez. Başarısız saat sorgusu bir kez kontrollü yeniden denenir; ikincisi de başarısızsa türüyle ve "saat farkı değil" açıklamasıyla tek uyarı; karar "doğrulanamadı".
- **Ekranlar:** YBT.exe Zamanı Eşitle penceresi ve reader kartları, YBT Client reader kartı (Agent), Web Admin Uzaktan Yönetim saat eşitleme komutu (Agent yolu).
- **Bileşenler:** `ReaderCapabilityStore` (kalıcı yöntem kaydı; YBT.exe `reader-yetenekleri.json`, Agent `Config\reader-yetenekleri.json`), `ReaderClockService` (`Capabilities`, `ConfirmIpxSilent`, `AbandonIpxProbe`, `_ipxSilent`, `_ipxSetIneffective`, `PreferIpxSet`, `MeasureAsync` yeniden deneme, `MeasureRetryDelay`, `LateReplyProbe`), `ReaderClockSynchronizer.SyncAsync(ipxSet)`, `ReaderClockSyncOutcome.IpxSet / IpxSetIneffective`, `IpicoControlClient.TrySetDateIpxAsync / AwaitLateReplyAsync / LastLateReplyDelay`, `ReaderControlReport.ForeignActivity`.
- **Hesaplama kuralları:** Tolerans ±500 ms ve hedef ±50 ms DEĞİŞMEDİ; |fark| + belirsizlik ≤ 50 ms ise saat değiştirilmez (çerçeve gönderilmez, bip beklenmez). IP-X Set-Date etkisiz sayılır: açık ret, onaysız ve fark değişmemiş, ya da sonrası ≥ 500 ms.
- **Kabul kriterleri:** Sessiz reader'da metin setdate gönderilmeden saat Set-Date ile ayarlanır ve doğrulanır (onaylı / onaysız); etkisizse setdate ile tamamlanır ve bir daha Set-Date denenmez; reddeden / tutarsız reader'a Set-Date gönderilmez; 4 ölçümde ve 3 program açılışında IP-X Get-Date tek kez; getdate de yanıtsızsa kayıt yazılmaz; help değişince / 30 gün sonra kayıt geçersiz; bozuk kayıt dosyasına yazılmaz; geç yanıt ölçülür; kalıcı IO / ses komutu izin listesinde yok; bilgisayar sesi yok.
- **Regresyon testleri:** `Revizyon107SaatEsitlemeBipTests`, `Revizyon100DashboardSaatTests`, `Revizyon103SaatKokNedenTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon106CiftBaglantiTests`
- **Durum:** Geliştirildi ancak gerçek donanım testi bekliyor
- **Son doğrulama:** 2026-12-16 — 0.16.6 sahte reader ile otomatik testler; gerçek reader'da iki kısa bip ve 60 dk periyodik denetim yapılmadı

## G. Geliştirilmemiş / eksik (kayıt amaçlı)

### F-058 — Test modülüne menüden erişim
- **Amaç:** Simülasyon modülünü menüden açmak (şu an yalnızca Ctrl+Shift+T).
- **Beklenen davranış:** Kullanıcı tercihine bağlı.
- **Ekranlar:** Ana menü.
- **Bileşenler:** —
- **Hesaplama kuralları:** —
- **Kabul kriterleri:** Kullanıcı karar verince tanımlanacak.
- **Regresyon testleri:** —
- **Durum:** Henüz geliştirilmedi
- **Son doğrulama:** —

### F-059 — Lap Distance (tur uzunluğu) hesapta kullanımı
- **Amaç:** Tur uzunluğunu hız / tur hesabında kullanmak.
- **Beklenen davranış:** Şu an yalnızca saklanır, hesapta kullanılmaz.
- **Ekranlar:** Mesafe Düzenle.
- **Bileşenler:** `Race.LapDistance`.
- **Hesaplama kuralları:** —
- **Kabul kriterleri:** Kullanıcı tanımlayınca.
- **Regresyon testleri:** `Revizyon15AppTests`
- **Durum:** Eksik geliştirildi
- **Son doğrulama:** 2026-12-15 — saklama testleri

### F-060 — Reader hafızasını temizleme komutu
- **Amaç:** Reader'daki okuma geçmişini temizlemek.
- **Beklenen davranış:** Doğrulanmış IPICO komutu yok; reader'a bayt yazılmaz, günlük "UYGULANMADI".
- **Ekranlar:** Reader menüsü.
- **Bileşenler:** `ReaderCommands.ClearSupported` (false).
- **Hesaplama kuralları:** —
- **Kabul kriterleri:** Belgelenmiş komut olmadan geliştirilmez.
- **Regresyon testleri:** `Revizyon54ReaderTests`
- **Durum:** Henüz geliştirilmedi
- **Son doğrulama:** —

### F-061 — Web sonuçlarının canlı otomatik güncellenmesi ve çevrimdışı kuyruk
- **Amaç:** Yarış sürerken web sonuçlarını kendiliğinden güncellemek.
- **Beklenen davranış:** Şu an yükleme elle (Web Servisleri); onay gerekir.
- **Ekranlar:** Web Servisleri.
- **Bileşenler:** —
- **Hesaplama kuralları:** —
- **Kabul kriterleri:** Kullanıcı onayıyla tanımlanacak.
- **Regresyon testleri:** —
- **Durum:** Henüz geliştirilmedi
- **Son doğrulama:** —

### F-064 — Çok turlu mesafede yetkili derece düzeltmesi
- **Amaç:** Çok turlu mesafede belirli bir turun derecesini düzeltmek.
- **Beklenen davranış:** Tur seçimi olmadığından düzeltme reddedilir (satır kilitli, neden yazılır).
- **Ekranlar:** Manuel Derece Girişi / Ekle.
- **Bileşenler:** `ManualDegreePlanner.LockReason`.
- **Hesaplama kuralları:** —
- **Kabul kriterleri:** Yanlış tura yazılmaz.
- **Regresyon testleri:** `Revizyon49TurluDuzeltmeTests`
- **Durum:** Eksik geliştirildi
- **Son doğrulama:** 2026-12-15 — reddetme davranışı otomatik testte

### F-066 — Web Admin toplu yönetim, "Yarışa Hazırlık" ve imzalı uzaktan güncelleme
- **Amaç:** Revizyon 96 talebinin 3. aşaması: birden çok bilgisayar / reader'a toplu işlem, yarış öncesi hazırlık denetimi, imzalı Client / Agent uzaktan güncelleme.
- **Beklenen davranış:** Geliştirilmedi; kullanıcı onayıyla başlanır.
- **Ekranlar:** Web Admin → Uzaktan Yönetim (ileride).
- **Bileşenler:** —
- **Hesaplama kuralları:** —
- **Kabul kriterleri:** Kullanıcı onayıyla tanımlanacak.
- **Regresyon testleri:** —
- **Durum:** Henüz geliştirilmedi
- **Son doğrulama:** —
