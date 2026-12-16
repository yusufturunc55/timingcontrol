# YBT — Regresyon Test Senaryoları

Bu dosya her sürümde çalıştırılan regresyon senaryolarının kalıcı kaydıdır. Özelliklerin listesi ve her özelliğin testleri: `YBT_FEATURES.md`.
Kalite kapısı (`derle.ps1`) ve `Revizyon95OzellikEnvanteriTests` bu dosyada geçerli sürümün başlığını (`## <sürüm> — Revizyon <n>`) arar;
yoksa sürüm üretilmez.

## Her revizyonda zorunlu süreç

**Geliştirmeden ÖNCE**

1. `CLAUDE.md`, `YBT_FEATURES.md`, `REGRESSION_TESTS.md` okunur.
2. `git status` ve `git log` incelenir; kaydedilmemiş değişiklik varsa kimin / hangi revizyonun olduğu belirlenir (silinmez).
3. Değişiklikten etkilenecek özellikler envanterden seçilir (ekran, bileşen ve hesaplama kuralı alanları).
4. Bu özelliklerin regresyon testleri ÇALIŞTIRILIR (başlangıç ölçümü); başarısız olan varsa önce o raporlanır.

**Geliştirmeden SONRA**

1. Yeni testler + etkilenen özelliklerin testleri + ilgili arayüz tanılamaları çalıştırılır.
2. Eski özellikler kontrol edilir: aynı işi yapan BAŞKA ekran var mı (ör. Manuel Derece Girişi ↔ Manuel Derece Ekle)? Davranışları aynı mı?
3. `YBT_FEATURES.md` (durum, son doğrulama, yeni özellik), `docs/OZELLIK_DENETIM_RAPORU.md`, bu dosya (yeni sürüm bölümü), CHANGELOG,
   TEST_REPORT güncellenir.
4. Revizyon dosyaları commit edilir, kalite kapısı KAYDEDİLMEMİŞ DEĞİŞİKLİK OLMADAN çalıştırılır (EXE'ye commit kimliği gömülür; kirli ağaçta
   kimlik "-degisiklikli" ekini taşır ve değişen dosyalar rapora yazılır).
5. Kapı "Tamam:" ile bitmezse sürüm teslim edilmez; `v<sürüm>` etiketi yalnızca geçen kapıdan sonra.
6. Teslim raporu: sürüm, git commit, derleme tarihi, EXE konumu, geçen / başarısız test sayıları, donanım testi bekleyen özellikler, Client /
   Agent / Docker uyumluluğu (`dist\YBT-<sürüm>.kaynak.txt`).

## Otomatik regresyon paketi (kalite kapısı, her sürümde)

| Aşama | İçerik |
|---|---|
| 1 Statik analiz | `[Trait("Kategori","StatikAnaliz")]`: mimari kurallar (`Revizyon49MimariKurallarTests`), özellik envanteri (`Revizyon95OzellikEnvanteriTests`), imza / SAC kuralları |
| 2 Derleme | Release, uyarı = hata |
| 3 Birim | Racing / Protocol / Reader / Storage / Agent / Server testleri |
| 4 Entegrasyon | App.Tests (Revizyon olmayanlar) |
| 5 Regresyon | App.Tests `Revizyon*` (gerçek yarış kopyaları `YBT_R23/R27/R29/R35_REAL` dahil) |
| 6 Arayüz | `tools\arayuz-testleri.ps1` — bütün `--rNN` tanılamaları + Client tanılaması |
| 7 Veri güvenliği | `[Trait("Kategori","VeriGuvenligi")]` |
| 8 Paketleme | YBT.exe, sunucu paketi, Client / Agent / Setup, imza, Defender taraması |
| 9 Sürüm denetimi | csproj = EXE = CHANGELOG = Server = Client / Agent / Setup; EXE kaynak commit'i |

Docker sunucu değişikliğinde ek: `tools\docker-testleri.ps1` (YALNIZCA ybt-test).

## 0.16.6 — Revizyon 107

Kapsam: saat eşitlemesinde IPICO Dashboard yöntemi (tek IP-X Set-Date, getdate ile doğrulama), 10 dakikalık saat okuma uyarısının kök nedeni, kontrollü yeniden deneme.

Etkilenen özellikler: reader saati ölçümü ve eşitleme (Revizyon 63 / 65 / 99 / 100 / 101 / 103 / 106), YBT Client / Agent saat eşitleme, Web Admin uzaktan saat eşitleme.

Otomatik:

| Senaryo | Test |
|---|---|
| Get-Date'e sessiz reader: saat tek IP-X Set-Date ile (onaylı / onaysız), getdate ile doğrulanır; setdate gönderilmez | `Revizyon107SaatEsitlemeBipTests` |
| Set-Date etkisiz → aynı eşitlemede setdate; sonraki eşitlemede Set-Date denenmez | `Revizyon107SaatEsitlemeBipTests` |
| Reddeden / tutarsız IP-X reader'a Set-Date gönderilmez | `Revizyon107SaatEsitlemeBipTests`, `Revizyon100DashboardSaatTests` |
| Desteklenmeyen IP-X Get-Date tek kez, uyarı yok | `Revizyon107SaatEsitlemeBipTests`, `Revizyon103SaatKokNedenTests` |
| Kalıcı yöntem kaydı: program yeniden açılınca çerçeve gönderilmez; bağlantı sorunu kayıt yazmaz; help / 30 gün geçersizliği; bozuk dosya korunur; açık ret ve etkisiz Set-Date kalıcı | `Revizyon107SaatEsitlemeBipTests` |
| Yanıtsız sorgu kontrollü yeniden denenir, geç yanıt ölçülür; iki başarısızlıkta tek türlü uyarı, karar doğrulanamadı | `Revizyon107SaatEsitlemeBipTests` |
| Kalıcı IO / Aux / bip komutu yok, bilgisayar sesi yok | `Revizyon107SaatEsitlemeBipTests` |
| Hassas eşitleme / perl server down / başka program aynen | `Revizyon65ZamanEsitlemeTests`, `Revizyon101PerlServerDownTests`, `Revizyon106CiftBaglantiTests` |

Elle (gerçek donanım): `docs/READER_SAAT_DONANIM_TESTI.md` Adım 11 (60 dk periyodik denetim) ve Adım 12 (iki kısa bip).

## 0.16.5 — Revizyon 106

Kapsam: reader kontrol portunda başka program uyarısı.

Etkilenen özellikler: reader saati ölçümü (Revizyon 63 / 65 / 100 / 101), ortak reader ışığı (Revizyon 54 / 71), Client reader kartı (Revizyon 99).

Otomatik:

| Senaryo | Test |
|---|---|
| İkinci bağlantının sorgusu başka program sayılır; kendi geç yanıtımız ve help metni sayılmaz | `Revizyon106CiftBaglantiTests` |
| Saat servisi reader başına kaydeder, günlüğe ayrı uyarı, yalnızca help / getdate gönderilir | `Revizyon106CiftBaglantiTests` |
| Client kartında turuncu satır, ışık rengi değişmez | YBT Client `--diag` |
| Ölçüm reddi / perl server down / hassas eşitleme aynen | `Revizyon65ZamanEsitlemeTests`, `Revizyon101PerlServerDownTests`, `Revizyon100DashboardSaatTests` |

Elle (gerçek donanım): `docs/READER_SAAT_DONANIM_TESTI.md` Adım 10.

## 0.16.4 — Revizyon 105

Kapsam: Client durum yenilemesi süre sınırları; zamanlamaya bağlı Revizyon 10 testi.

Etkilenen özellikler: Client durum gösterimi (Revizyon 62 / 71), parkur kaydı (Revizyon 10).

Otomatik:

| Senaryo | Test |
|---|---|
| Askıda kalan hizmet sorgusu / Agent isteği: yenileme sınırlı sürede biter, sonraki yenileme atlanmaz | YBT Client `--diag` (kalite kapısı 6. aşama) |
| Yalnızca km değişince Gun / Mat aynı (zamanlamadan bağımsız) | `Revizyon10AppTests` |

## 0.16.3 — Revizyon 104

Kapsam: reader veri portu komut kanalı deneme aracı (tek salt okunur komut).

Etkilenen özellikler: F-069, F-071, F-075 (yeni).

Otomatik:

| Senaryo | Test |
|---|---|
| Get Date yanıtı / hata çerçevesi / yanıt yok / bağlantı koptu; tam olarak bir komut; ham satırlar | `Revizyon104VeriPortuDenemeTests` |
| Bağlanılamazsa gönderilmez; belge örnekleri (hata çerçevesi, çip satırı LRC) | `Revizyon104VeriPortuDenemeTests` |
| Canlı veri bağlantısı standardı (yazma yok, keepalive) | `Revizyon102ReaderBaglantiTests`, `Revizyon104VeriPortuDenemeTests` |

Elle sınama: `docs/READER_SAAT_DONANIM_TESTI.md` Adım 9.

## 0.16.2 — Revizyon 103

Kapsam: bağımsız mesafe startları (çok mesafeli grup), saha yerel GEÇEN SPORCU, reader saat kararı (pasif tek yönlü, bileşenler), IP-X tekrarı, 60 dk kararlılık tanılaması.

Etkilenen özellikler: F-013, F-015, F-016, F-017, F-068, F-069, F-072 / F-073 / F-074 (yeni).

Otomatik:

| Senaryo | Test |
|---|---|
| 5K / 10K / 21K farklı saatlerde; ortak reader + ortak grup startları bağlamaz; yeniden açılış | `Revizyon103BagimsizMesafeStartTests` |
| START hazırlığı / YARIŞ START / fiziksel START mevcut davranış | `Revizyon81StartHazirlikTests`, `Revizyon82MesafeStartTests`, `Revizyon84FizikselStartTests`, `Revizyon49GrupStartTests` |
| Yerel sayım kuralları (çok chip, iki reader, bilinmeyen chip, 3 mesafe, grup, ortak S/F Min Lap, deneme, yeniden başlatma) | `Revizyon103GecenSporcuSayimTests` |
| Gerçek AgentRuntime: okuma → artış, merkez kesik, yeniden başlatma | `Revizyon103GecenSporcuAgentTests` |
| Sunucu chip listesi / görev / heartbeat `passed` / Canlı Veriler | `WebAdminTests` (Revizyon103Tests.cs) |
| YBT.exe chip listesi (kişisel veri yok) | `Revizyon103ChipListesiTests` |
| Windows NTP'den ileride, reader NTP'ye eşit → uyarı yok; pasif tek yönlü karar; IP-X en çok 2; tanılama aracı | `Revizyon103SaatKokNedenTests` |
| Saat motoru regresyonu | `Revizyon99SaatKarariTests`, `Revizyon100DashboardSaatTests`, `Revizyon101PerlServerDownTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon54ReaderTests` |

Elle sınama: `docs/READER_SAAT_DONANIM_TESTI.md` Adım 8 (60 dk tanılama, Ethernet önerileri); SPOR-COM1'de GEÇEN SPORCU (yarışı yeniden gönderdikten sonra).

## 0.16.1 — Revizyon 102

Kapsam: evrensel reader veri bağlantısı standardı (ortak TCP canlılık politikası, kopma türü, Agent sahipliği).

Etkilenen özellikler: F-063, F-065, F-070, F-071 (yeni) ve reader bağlantısı kullanan bütün ekranlar.

Otomatik:

| Senaryo | Test |
|---|---|
| Politika değerleri, sokete uygulanması, okuma zaman aşımı yok, kopma türleri | `Revizyon102ReaderBaglantiTests` |
| Bütün gerçek reader bağlantıları ortak taşıyıcıdan; kaynakta başka keepalive ayarı yok | `Revizyon102ReaderBaglantiTests` |
| 30 sn sessizlik → bağlantı korunur, ilk chip alınır | `Revizyon102ReaderBaglantiTests` |
| 20 reader eş zamanlı; biri sıfırlanınca yalnızca o yeniden bağlanır | `Revizyon102ReaderBaglantiTests` |
| Kapalı reader açılınca kendiliğinden bağlanma | `Revizyon102ReaderBaglantiTests` |
| Merkezde Agent'a ait reader'a ikinci bağlantı yok; merkezsizde eski davranış | `Revizyon102ReaderBaglantiTests`, `Revizyon49TumunuBaglaTests` |
| Chip akarken saat ölçümü + eşitleme veri bağlantısını kesmez | `Revizyon102SaatVeriAyrimiTests` |
| Canlı kayıt, Agent reader yönetimi, saat motoru | `Revizyon49CanliKayitTests`, `Revizyon71AgentTests`, `Revizyon94*`, `Revizyon101PerlServerDownTests` |

Elle sınama: `docs/READER_SAAT_DONANIM_TESTI.md` Adım 7 (chip'siz 5 / 15 / 30 / 60 dk, Ethernet kesintisi, çoklu reader, saha bilgisayarı).

## 0.16.0 — Revizyon 101

Kapsam: kontrol portu geçici hata ("perl server down") yönetimi, help önbelleği, reader başına süreç genelinde komut sırası, eşitleme sonrası bip (reader'ın kendi tepkisi).

Etkilenen özellikler: F-063, F-065, F-067, F-068, F-069, F-070 (yeni).

Otomatik:

| Senaryo | Test |
|---|---|
| Geçici yanıt tanınır, firmware yeteneği sayılmaz; 3 artan bekleme; komut kapısı statik | `Revizyon101PerlServerDownTests` |
| Reader açılırken perl down → ölçüm başarılı, sonraki Eşitle setdate gönderir, yeniden ölçümde EŞİT | `Revizyon101PerlServerDownTests` |
| Doğrulanmış yetenekte help her Eşitle'de gönderilmez | `Revizyon101PerlServerDownTests` |
| Eşitleme ortasında geçici yanıt → yeni bağlantı, yeniden deneme | `Revizyon101PerlServerDownTests` |
| Sürekli perl down → 4 deneme, setdate yok, "kalıcı değil"; hata geçince çalışır | `Revizyon101PerlServerDownTests` |
| Perl down IP-X'i kapatmaz; tek `ab000701` çerçevesi | `Revizyon101PerlServerDownTests` |
| help saat komutlarını listelemezse setdate yok; kaynakta bilgisayar sesi yok | `Revizyon101PerlServerDownTests` |
| Önceki saat davranışı | `Revizyon100DashboardSaatTests`, `Revizyon63ReaderSaatTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon98CiftPortTests`, `Revizyon99SaatKarariTests`, `Revizyon71AgentTests`, `Revizyon98CiftPortAgentTests` |

Elle sınama: `docs/READER_SAAT_DONANIM_TESTI.md` Adım 6 (reader yeniden başlarken Eşitle, iki kısa bip — YBT.exe, Client, Web Admin uzaktan).

## 0.15.9 — Revizyon 100

Kapsam: IPICO Dashboard yöntemiyle (IP-X) reader saat ölçümü / eşitleme, kırmızı / yeşil kök nedenleri, salt okunur izleme aracı.

Etkilenen özellikler: F-063, F-065, F-067, F-068, F-069 (yeni).

Otomatik:

| Senaryo | Test |
|---|---|
| IP-X çerçeveleri Dashboard ile aynı; LRC / uzunluk / gün / alan denetimi; izin listesi | `Revizyon100DashboardSaatTests` |
| IP-X ölçümü dar aralık; çapraz doğrulama sonrası IP-X ile ölçüm ve eşitleme, yeniden ölçümde EŞİT | `Revizyon100DashboardSaatTests` |
| Desteklemeyen / tutarsız reader'da eski yöntem, IP-X ayarı gönderilmez; ACK yoksa başarı yok | `Revizyon100DashboardSaatTests` |
| Ölçüm ve NTP aynı tekdüze çizgide; NTP yaşı belirsizlikte | `Revizyon100DashboardSaatTests` |
| İzleme özeti (dakika farkları, eğim, kendiliğinden karar değişimi, başarısız sorgu) | `Revizyon100DashboardSaatTests` |
| Önceki saat davranışı (ölçüm, eşitleme, karar, çift port, Agent kartı) | `Revizyon63ReaderSaatTests`, `Revizyon65ZamanEsitlemeTests`, `Revizyon98CiftPortTests`, `Revizyon99SaatKarariTests`, `Revizyon71AgentTests`, `Revizyon98CiftPortAgentTests` |

Elle sınama: `docs/READER_SAAT_DONANIM_TESTI.md` (Dashboard ↔ YBT 5 / 15 / 30 / 60 dk karşılaştırması, bip, SPOR-COM1 Client).

## 0.15.8 — Revizyon 99

Kapsam: YBT Client saat kararı ve ZAMANI EŞİTLE, GEÇEN SPORCU sayacı, dört sayaçlı ekran, kurulumda eski Agent.

Etkilenen özellikler: F-063, F-065, F-067, F-068 (yeni).

Otomatik:

| Senaryo | Test |
|---|---|
| Eşit / sınırda / eşit değil / doğrulanamadı ayrımı, tolerans 500 ms | `Revizyon99SaatKarariTests` |
| Karar değişiminde ek ölçüm; başarısız ölçümde eski ölçüm ve karar silinir | `Revizyon99SaatKarariTests` |
| Canlı anlık görüntü geçiş rolü + deneme; ortak halıda START / FINISH ayrı | `Revizyon99SaatKarariTests`, `WebAdminTests` (Revizyon99Tests.cs) |
| 28 okuma = 1 sporcu, çoklu chip, manuel / DQ hariç, DQ kaldırma, sıfırlama, geçersiz rol | `WebAdminTests` (Revizyon99Tests.cs) |
| Agent: merkezden gelen sayı, diske yazma, kesintide güncel değil, deneme değişiminde gizleme | `Revizyon71AgentTests` |
| Yarışta düğme pasif + neden, eşitleme hatası kartta, NTP yokken ZAMAN DOĞRULANAMADI | `Revizyon71AgentTests` |
| Client: düğme göster / gizle, eşitleme, saat metinleri, GEÇEN SPORCU, 12 çözünürlük / ölçek, yeniden başlatma | `YBT.Client.exe --diag` |
| Kurulumda eski Agent süreci | `Revizyon99KurulumTests` (kaynak taraması) |

Elle sınama: SPOR-COM1'de Reader01 bağlıyken saat kartı kararlı; fark varken turuncu düğme, basınca eşitleme ve yeşil; yarış sürerken düğme pasif; GEÇEN SPORCU ana YBT'deki geçiş sayısıyla aynı.

## 0.15.7 — Revizyon 98

Kapsam: reader veri portu ve kontrol portu ayrı alanlar (Web Admin, sunucu, Agent, YBT.exe).

Etkilenen özellikler: F-049, F-063, F-065, F-067 (yeni).

Otomatik:

| Senaryo | Test |
|---|---|
| Varsayılan 10000 / 9999, iki port değiştirilebilir, eski istemci kontrol portunu silmez, API iki portu ayrı gönderir | `WebAdminTests` (Revizyon98CiftPortTests.cs) |
| Aynı port / geçersiz port / veri 9999 reddi; geçiş 11 yalnızca ekler | `WebAdminTests` |
| Agent saat ölçümü reader'ın kendi kontrol portundan; yalnız kontrol portu = hazır değil; veri = kontrol = yapılandırma hatası; değişiklik kendiliğinden alınır | `Revizyon98CiftPortAgentTests` |
| YBT.exe envanter ayrıştırma; mevcut yarış kaydı değişmeden kendi kontrol portu; çakışma reddi | `Revizyon98CiftPortTests` |
| Gerçek PostgreSQL geçiş 11 | `tools\docker-testleri.ps1` |

Elle sınama: Web Admin → Reader'lar → bir reader'ı düzenle → iki alan; listede iki sütun; aynı değer girilince hata. Client'ta saat okuma kontrol portundan.

## 0.15.6 — Revizyon 97

Kapsam: Web Admin "Uzaktan Yönetim" (Revizyon 96 talebinin 2. aşaması): bilgisayar / reader kartları, yönetim paneli, 21 tanımlı komut, heartbeat ile
teslim, süre / mükerrer / iptal / işlem kaydı, yarış güvenliği, Agent sağlık bildirimi, Client köprüsü, turuncu START hazır. 3. aşama GELİŞTİRİLMEDİ.

Etkilenen özellikler: F-013, F-045, F-046, F-047, F-062, F-063, F-065 (yeni içerik), F-066 (yeni kayıt, geliştirilmedi).

Otomatik:

| Senaryo | Test |
|---|---|
| Sağlık bildirmeyen Agent'a komut verilmez; sağlık bildirimi ve çevrimdışı "son bilinen" | `WebAdminTests` |
| Yetki: oturumsuz 401, cihaz anahtarı ve izleyici komut gönderemez / iptal edemez | `WebAdminTests` |
| Yalnızca tanımlı komut; reader gereksinimi; riskli işlem onaysız reddedilir, reddedilen istek kayıt açmaz | `WebAdminTests` |
| Aynı istek kimliği tek komut; aynı işlem etkinken 409; iptal yalnızca Bekliyor | `WebAdminTests` |
| Alındı → uygulanıyor → başarılı; "başarılı" yalnızca Agent bildirince; bitmiş komut değişmez; süresi dolan / iptal edilen uygulanmaz; sonuçsuz komut zaman aşımı | `WebAdminTests` |
| Yarış sürerken saat eşitleme onayla da reddedilir; riskli işlemde "YARIŞ SÜRÜYOR"; turuncu yalnızca yeşil + taze START hazır | `WebAdminTests` |
| Gerçek Agent kodu: bir kez uygulama, sunucu izni, ret, kalıcı kesme, yeniden başlatmada yineleme yok, konsol kipinde yeniden başlatma reddi | `Revizyon96UzaktanAgentTests` |
| YBT.exe canlı anlık görüntüsünde START hazır yalnızca merkezi reader kimliği | `Revizyon96StartHazirTests` |
| Gerçek PostgreSQL (geçiş 10) + gerçek Agent kodu: aynı istek, 409, reader durumu, onaylı kesme / bağlan, yeniden başlatma reddi, son okumalar, işlem kaydı | `Revizyon92DockerTests` |

Kullanıcının uygulayacağı elle sınama (ybt-test ya da onaylanırsa güncellenmiş ybt-dev; yarış YOKKEN):

1. Web Admin → Uzaktan Yönetim: bütün bilgisayarlar kart olarak; eşleşmiş ve Agent'ı güncel olan kartta işlemci / bellek / disk ve sürümler.
2. Karta tıkla → "Agent durumu" → birkaç saniyede "Başarılı", Ayrıntı'da sürüm ve servis bilgisi.
3. Reader satırında "Bağlantıyı kes (onay ister)" → uyarıları oku, onay kutusu, Gönder → Client'ta reader "BAĞLANTI WEB ADMIN'DEN KESİLDİ"; "Bağlan" ile geri gelir.
4. Saha bilgisayarının ağını kes, bir komut gönder; 2–5 dk sonra "Zaman aşımı"; ağ gelince komut UYGULANMAMALI.
5. Log Kayıtları'nda "uzaktan-komut" ve "uzaktan-komut-sonuc" kayıtları.
6. YBT.exe'de START görevli merkezi reader için "Start Vermeye Hazır" → Web Admin'de o reader turuncu (yeşilse).

Gerçek donanım / saha gerektiren: SPOR-COM1'de servis yeniden başlatma, Client aç / yeniden başlat, gerçek reader'da saat okuma / eşitleme (yapılmadı).

## 0.15.5 — Revizyon 96

Kapsam: Web Admin "Canlı Veriler" (1. aşama): merkezi sayaçlar, ham okuma / geçerli geçiş tabloları, süzgeçler, yoğunluk, uyarılar, CSV / Excel;
Agent heartbeat aktarım sayaçları; YBT.exe canlı anlık görüntüsü. Uzaktan Yönetim (2. / 3. aşama) GELİŞTİRİLMEDİ.

Etkilenen özellikler: F-046, F-048, F-050, F-062 (yeni içerik), F-065 (yeni kayıt, pasif).

Otomatik:

| Senaryo | Test |
|---|---|
| Sayaçlar yalnızca kayıtlı veriden; kaynak yokken "Bilinmiyor"; anlık görüntü yalnızca `races:write` ile, eski revizyon yeniyi ezmez, başka yarışın noktası / tahmin kaynağı reddedilir | `WebAdminTests` |
| Ham okuma etiketleri (geçerli, bilinmeyen, start öncesi, tekrar), Gun Time derecesi, reader zamanı değişmeden; süzgeçler (durum, göğüs no, ad, tarih, reader), sayfalama | `WebAdminTests` |
| Geçerli Geçişler sekmesi saha okumasıyla eşleşir; yoğunluk; oturumsuz 401, anahtarla 403; CSV (BOM, formül koruması) / XLSX; işlem kaydı ad içermez | `WebAdminTests` |
| Çevrimdışı bilgisayar: sayaçlar güncel toplama girmez, "son bilinen" | `WebAdminTests` |
| Uyarı: reader bağlı değil = arıza; bağlı ve sessiz = bilgi; sonraki noktadan ≥ 3 sporcu geçti = arıza şüphesi; bilgisayar çevrimdışı ayrı | `WebAdminTests` |
| Menü: Canlı Veriler etkin, Uzaktan Yönetim pasif ve uç noktası yok | `WebAdminTests` |
| Agent heartbeat'i aktarım sayaçlarını bildirir (bekleyen ve reddedilen ayrı, anahtar yok) | `Revizyon92AktarimTests` |
| YBT.exe anlık görüntüsü: resmi geçişler kaynaklı, kişisel bilgi / tahmin yok, geçilmeyen nokta uydurulmaz; gönderim ayrı uç nokta, 404'te tanım gönderilmez; yalnızca gerçek ve merkeze gönderilmiş yarış | `Revizyon96CanliVeriTests` |
| Gerçek PostgreSQL (Docker ybt-test): gerçek Agent kodu + sahte reader okumaları → sayaçlar, sınıflandırma, süzgeçler, yoğunluk, uyarı, dışa aktarma | `Revizyon92DockerTests` |

Kullanıcının uygulayacağı elle sınama (ybt-test ya da onaylanırsa güncellenmiş ybt-dev):

1. YBT.exe'de yarışı aç, merkezi sunucuya gönderilmiş olduğunu gör (Yarışı Sunucuya Gönder).
2. Web Admin → Canlı Veriler → yarışı seç; sayaçlar ve "YBT'den canlı bilgi" uyarısı olmamalı (YBT açıkken ~10 sn içinde gelir).
3. Saha bilgisayarında reader okurken Ham Okumalar sekmesinde en yeni okuma üstte belirmeli; göğüs no / ad dolu, durum "Geçerli" ya da nedeni.
4. "Ekran akışını durdur": tablo donar, saha aktarımı sürer (Client sayaçları artmaya devam eder); "sürdür" ile yeni okumalar gelir.
5. Saha bilgisayarının ağını kes: 30 sn sonra bilgisayar "Çevrimdışı", sayaçları italik "son bilinen", "Aktarım bekleyen" kartında ayrı yazılır.
6. CSV ve Excel düğmeleri: dosyalar açılmalı, Log Kayıtları'nda "canli-veri-disa-aktarim" kaydı.

Gerçek donanım gerektiren: gerçek IPICO reader + SPOR-COM1 Agent'ı ile canlı akış (yapılmadı).

## 0.15.4 — Revizyon 95

Kapsam: Manuel Derece Girişi doğrudan düzenleme, ortak START / FINISH adları ve metreleri, özellik koruma sistemi, EXE kaynak izlenebilirliği.

Etkilenen özellikler: F-008, F-027, F-028, F-029, F-033, F-054.

Otomatik:

| Senaryo | Test |
|---|---|
| Ortak START / FINISH 5K / 10K / 21K / 42K: satırlar "START" 0 m ve "FINISH" toplam metre, fiziksel ad ayrı, kilit yok | `Revizyon95ManuelDereceGirisiTests` |
| FINISH +60 sn: START korunur, ara dereceler yeniden hesaplanır, tahmin sonuca girmez, ham chip sayısı aynı, Geri Al, yeniden kaydet, yarışı kapatıp açınca kalıcı | `Revizyon95ManuelDereceGirisiTests` |
| Ortak halıda START doğrudan değişir, FINISH korunur | `Revizyon95ManuelDereceGirisiTests` |
| Değişmeyen gerçek ölçüm milisaniyesini korur; aynı tam saniye değişiklik sayılmaz | `Revizyon95ManuelDereceGirisiTests` |
| Pencerede: göğüs no ile bulma, bütün satırlar Saat / Dakika / Saniye kutularında dolu, "Düzelt…" yok, FINISH değişince ara dereceler turuncu, yetkili onayı olmadan kayıt yok, tek işlem, Gun Time güncel, ham chip aynı, Geri Al, ortak halı START 0 m / FINISH 10.000 m | `--r95` |
| Önceki Manuel Derece Girişi / Ekle / Toplu Derece / Geri Al davranışları | `--r34`, `--r76`, `--r78`, `--r80`, `--r49`, `Revizyon34ManuelDereceTests`, `Revizyon78DereceDuzenlemeTests`, `Revizyon93OrtakStartFinishDereceTests`, `Revizyon80GeriAlOnayTests` |
| Envanter / regresyon dosyası / kural tutarlılığı | `Revizyon95OzellikEnvanteriTests` |

Kullanıcının uygulayacağı elle sınama (gerçek yarış KOPYASINDA):

1. Manuel Zaman → Manuel Derece Girişi; göğüs no yaz, Enter.
2. Bütün satırların (START, ara noktalar, FINISH) Saat / Dakika / Saniye kutularında mevcut dereceyle dolu olduğunu gör.
3. FINISH'in saniyesini değiştir: ara dereceler turuncu ve "Otomatik yeniden hesaplandı" yazmalı; START değişmemeli.
4. Bir ara noktayı elle değiştir, sonra FINISH'i yeniden değiştir: elle değiştirdiğin ara derece korunmalı.
5. Neden + onaylayan yetkili adını yaz, Kaydet: ana tabloda Gun / Mat ve sıra güncellenmeli.
6. Geri Al (onay penceresi → "Evet, Geri Al"): bütün dereceler eski değerlerine (milisaniyesiyle) dönmeli.
7. Ortak START / FINISH mesafesinde bir sporcu aç: ilk satır "START · 0 m", son satır "FINISH · <toplam metre>".

Gerçek donanım gerektiren: yok (bu revizyon reader / saha bilgisayarı davranışını değiştirmedi).

## 0.15.3 — Revizyon 94

Kapsam: Client "Veri portu hatalı" uyarısı — port yapılandırma hatası, bağlantı reddi, ulaşılamama ve veri gelmemesi ayrı.

| Senaryo | Test |
|---|---|
| Port 0 / 9999 → yapılandırma hatası; kapalı port → reddedildi; envanter değişince Agent yeni portu alır ve chip okur | `Revizyon92AktarimTests` |
| Docker: kapalı portla reader, Web Admin'den port düzeltme, kendiliğinden bağlanma | `Revizyon92DockerTests` |

Gerçek donanım gerektiren: SPOR-COM1'de Reader01 / Reader02 veri portu 10000 yapıldıktan sonra chip okuması (kullanıcı).

## 0.15.2 — Revizyon 93

| Senaryo | Test |
|---|---|
| Ortak START / FINISH'te Toplu Derece "Metre sırası hatalı" hatası yok (5K / 10K / 21K / 42K + gerçek kopya) | `Revizyon93OrtakStartFinishDereceTests` |

## 0.15.1 — Revizyon 92

| Senaryo | Test |
|---|---|
| Saha chip okumasının merkeze ve ana YBT'ye aktarımı, mükerrer ayrımı, kesinti | `Revizyon92AktarimTests`, `Revizyon92DockerTests`, `Revizyon92SahaOkumaTests` |

Gerçek donanım gerektiren: gerçek reader + SPOR-COM1 ile uçtan uca aktarım (`docs/SAHA_CHIP_AKTARIM_TESTI.md`).

## Önceki sürümler

0.15.0 ve öncesi için senaryolar `TEST_REPORT.md` (T-nnn kayıtları) ve `YBT_FEATURES.md` regresyon alanlarındadır; her sürümde kalite kapısı
hepsini yeniden çalıştırır.
