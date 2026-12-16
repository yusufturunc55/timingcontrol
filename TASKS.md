# TASKS.md — Görevler, Riskler, Açık Sorular

Son güncelleme: 2026-12-13 · Güncel sürüm: 0.13.5

İşaretler: ✅ tamam (otomatik test ve/veya simülasyonla doğrulandı) · 🟡 yapıldı, gerçek veri/donanımla **doğrulanmadı** · 🔄 sürüyor · ⏳ kullanıcıyı bekliyor · ⬜ yapılmadı

## Geliştirme stratejisi (2026-12-03, kullanıcı kararı)

Yazılım bundan sonra **gerçek bir yarış organizasyonunun kronolojik iş akışına göre**, aşağıdaki 13 aşama sırasıyla geliştirilir.

- Mevcut proje silinmez, sıfırdan kurulmaz; çalışan fonksiyonlar korunur.
- **Kullanıcının talep etmediği yeni özellik geliştirilmez.**
- Bir aşama eksiksiz tamamlanmadan sonrakinin geliştirilmesine geçilmez.
- İlerleyen aşamaları kullanıcı, gerçek yarış operasyonu üzerinden adım adım anlatır.
- Gerçek reader bağlantısı ve ham chip verisi okuma protokolü, mümkün olan ilk donanım testiyle doğrulanır.

Her revizyonda yapılacaklar:

1. Mevcut iş akışını kontrol et.
2. Değişikliğin diğer modüllere etkisini değerlendir.
3. Veri bütünlüğünü koru.
4. Gereksiz kod tekrarını önle.
5. Çalışan fonksiyonları bozma.
6. Otomatik testleri çalıştır.
7. Güncellenmiş EXE oluştur.
8. Tamamlanan ve doğrulanmamış özellikleri ayrı ayrı belirt.

Önceki öncelik kararı (2026-12-02: sunucu ve Web Admin ertelendi; önce bağımsız EXE, sonra fiziksel test) bu sıralamayla uyumludur: sunucu 13. aşamadır, donanım testleri 7. aşamadır.

### Aşama durumu

**Şu anki aşama: 1–3 — Tag List ve başlangıç listesi entegrasyonu.** 4. aşamadan sonraki yeni geliştirmeler bu aşama kapanana kadar başlamaz.

| # | Aşama | Durum |
|---|---|---|
| 1 | Chip hazırlığı ve Tag List | 🔄 şu anki aşama |
| 2 | Yeni yarış oluşturma | 🔄 şu anki aşama (1 ile birlikte) |
| 3 | Başlangıç listesi ve sporcu eşleştirme | 🔄 şu anki aşama |
| 4 | Mesafe ve kategori yönetimi | 🔄 Revizyon 06 (0.6.3) ve veri modeli (0.6.4: parkur mesafesi / yarış grubu / yaş kategorisi ayrı) uygulandı; kullanıcı denemesi ve onayı bekleniyor |
| 5 | Parkur ve kontrol noktaları | Önceki fazlardan temel var; gerçek iş akışına göre ele alınmadı |
| 6 | Reader ve bilgisayar tanımlama | Önceki fazlardan temel var; gerçek iş akışına göre ele alınmadı |
| 7 | Gerçek donanım testleri | ⏳ hiç yapılmadı; reader'a ağ erişimi bekleniyor |
| 8 | Yarış başlangıcı | Önceki fazlardan temel var; gerçek iş akışına göre ele alınmadı |
| 9 | Canlı geçişler | Önceki fazlardan temel var; gerçek iş akışına göre ele alınmadı |
| 10 | Finish ve sonuç hesaplama | Kurallar onaylı (2026-12-02); gerçek veriyle denenmedi |
| 11 | Sonuç doğrulama ve düzeltme | Önceki fazlardan temel var; gerçek iş akışına göre ele alınmadı |
| 12 | Excel ve PDF sonuç çıktıları | Önceki fazlardan temel var; gerçek iş akışına göre ele alınmadı |
| 13 | Merkezi sunucu ve uzaktan yönetim | 🔶 Revizyon 56: kullanıcı başlattı — yalnızca temel sunucu altyapısı (YBT.Server); Web Admin / Agent / dış erişim kullanıcı onayına kadar başlamaz |

"Temel var" demek: o işlev önceki fazlarda kullanıcı talebiyle yapıldı ve çalışıyor, ama o aşama sırası geldiğinde kullanıcının anlatacağı gerçek iş akışına göre yeniden gözden geçirilecek. O sırada yeni bir şey eklenmez; yalnızca kullanıcının istediği değişiklikler yapılır.

### 1. Chip hazırlığı ve Tag List

| Tamamlanan (testli) | Kaynak |
|---|---|
| Tag List'in özgün dosyası bayt bayt saklanır, yarışla ilişkilendirilir, değiştirilemez | R01-04 |
| Yüklenince otomatik veri kontrolü: toplam, benzersiz, tekrar okutulan, fazladan okuma, geçersiz, boş, chip → çok göğüs no, göğüs no → çok chip | R01-05, R03-01 |
| Biçim tahmin edilmez: sütun, başlık satırı, ayırıcı kullanıcı seçer; .txt/.csv/.xlsx; baştaki sıfırlar korunur | R03-02 |
| Onay → koşu listesi: göğüs no başına bir "Kayıtsız" satır, küçükten büyüğe; numara uydurulmaz/tahmin edilmez; çakışmalara chip bağlanmaz; Tag List yüklemesi geçiş sayılmaz | R03-03, R05-01 |
| 25.000 satırlık listede donmadan açılış ve onay (arka planda, % ilerleme) | R05-06 |

| Doğrulanmamış / açık | Durum |
|---|---|
| **Kullanıcı:** gerçek bir Tag List dosyası paylaşmak (sütunlar, başlık satırı, chip ve göğüs no sütunu) | ⏳ (R01-06) |
| Gerçek dosyayla içe aktarmanın ve chip biçimi denetiminin doğrulanması | ⏳ R01-06'ya bağlı (R01-07) |
| Gerçek Tag List'teki Chip ID'nin reader'ın okuduğu Tag ID ile aynı yazılıp yazılmadığı | ⏳ 7. aşamaya (donanım testi) bağlı |
| Eski Excel .xls biçimi | ⬜ desteklenmiyor; açık mesaj verilir (R03-11) |

### 2. Yeni yarış oluşturma

| Tamamlanan (testli) | Kaynak |
|---|---|
| Yeni Yarış: yalnızca yarış adı + Tag List; yüklenir yüklenmez veri kontrolü açılır | R01-01, R01-02 |
| Simülasyon ayrı test modülünde (Ctrl+Shift+T); simülasyon verisi gerçek veriden ayrı | R01-03 |

| Doğrulanmamış / açık | Durum |
|---|---|
| Yeni Yarış penceresinde dosya seçip **Yarış Oluştur**'a basmak — uçtan uca elle denenmedi | ⏳ kullanıcı denemesi |
| Test modülüne menüden erişim | ⬜ kullanıcı tercihine bağlı (R01-08) |

### 3. Başlangıç listesi ve sporcu eşleştirme

| Tamamlanan (testli) | Kaynak |
|---|---|
| Veri → İçe Aktar: Excel/CSV, sütun eşleştirme, önizleme, eksik/hatalı kayıt raporu; arka planda, % ilerleme ve İptal | R03-06, R04-02 |
| Göğüs numarasıyla eşleştirme (satır sırası kullanılmaz); mevcut Kayıtsız satır güncellenir, yeni satır açılmaz; Chip ID ve ham geçişler korunur | R03-07, R05-03 |
| Tag List'te olmayan numaralar eklenmez, ayrı raporlanır; tekrar yüklemede mükerrer yok; eşleştirme raporu | R05-04 |
| Chip ID ana tablo ve Koşu Listesi'nde gizli; veritabanı, Ham Chip Verileri ve hata kayıtlarında duruyor | R05-02 |
| İçe aktarmadan önce yapılmış geçişler sonradan sporcuya bağlanır; Canlı Geçişler / Koşu Listesi kendiliğinden yenilenir | R03-08, R05-05 |

| Doğrulanmamış / açık | Durum |
|---|---|
| **Kullanıcı:** gerçek başlangıç listesi (Excel) ve gerçek Tag List ile elle deneme | ⏳ (R03-10, R05-07) |
| Gerçek başlangıç listesinin sütun adları/biçimi (mesafe, kategori, doğum tarihi yazımı) | ⏳ gerçek dosyaya bağlı |
| "Seçili chipi seçili sporcuya ata", tablo hücresinde elle düzeltme, Ek Eşleştirme Listesi — fareyle denenmedi | ⏳ kullanıcı denemesi |
| Kayıttan sonra ana tablo ve Koşu Listesi'nin bir kez yenilenmesi 0,2–0,6 sn | ⬜ mevcut davranış (R05-08) |

**Aşama 1–3'ün kapanma koşulu:** gerçek Tag List ve gerçek başlangıç listesiyle kullanıcı denemesi yapılmış, bulunan sorunlar düzeltilmiş ve kullanıcı aşamayı onaylamış olmalı.

### 4. Mesafe ve kategori yönetimi (Revizyon 06)

| Tamamlanan (testli) | Kaynak |
|---|---|
| İçe Aktar: Excel'deki mesafe / yarış grubu sütunundan mesafe oluşturma (sabit ad listesi yok); ad karşılaştırması büyük/küçük harf ve boşluk duyarsız; tekrar yüklemede mükerrer mesafe yok | R06-01 |
| Mesafe kendiliğinden atanmaz; gizli "Genel" mesafe kaldırıldı; mesafesi boş sporcu "Mesafesi Atanmamış" | R06-02 |
| Sol panel: Tüm Sporcular / mesafeler / Kayıtsız / Mesafesi Atanmamış; kayıtlı-start-finish sayıları veritabanı kayıtlarından; karta tıklayınca ana tablo süzülür | R06-03 |
| Elle: mesafe ekle, ad, km, tür (parkur mesafesi / yarış grubu); aynı ad reddedilir; toplu mesafe atama (panel düğmesi ve sağ tık) | R06-04 |
| Mesafe silme: sporcu, chip, ham okuma silinmez; sporcular Mesafesi Atanmamış'a geçer | R06-05 |
| Kategori Excel'den (yoksa boş, yaş kategorisi hesaplanmaz); kategori ve cinsiyet süzgeçleri | R06-06 |
| İçe/Dışa Aktar donma yeniden sınandı (`--r04` 20/20) | R06-07 |

| Doğrulanmamış / açık | Durum |
|---|---|
| **Kullanıcı:** gerçek başlangıç listesindeki mesafe/grup sütunuyla elle deneme; Ekle/Düzenle/Mesafe Ata/Sil düğmelerinin fareyle denenmesi | ⏳ (R06-08) |
| Bir sporcunun hem parkur mesafesi hem yarış grubu olması | ✅ kullanıcı kararı verildi (2026-12-03): üç alan bağımsız; 0.6.4'te uygulandı (R06-09) |
| Mesafe/grup değişikliğinden sonra ana tablonun bir kez yeniden yüklenmesi (6.300 satırda 0,2–0,5 sn, 25.000 satırda ~0,5 sn) | ⬜ mevcut davranış |

**Aşama 4'ün kapanma koşulu:** gerçek başlangıç listesiyle kullanıcı denemesi ve kullanıcı onayı.
### 4–13. Sonraki aşamalara ait mevcut işler (yalnızca envanter — sırası gelince ele alınacak)

| # | Aşama | Önceki fazlardan var olan | Açık kalan |
|---|---|---|---|
| 4 | Mesafe ve kategori | → yukarıdaki \
| 5 | Parkur ve kontrol noktaları | Kontrol noktası ekle/düzenle/sil/sırala (START, KONTROL, FINISH) (R02-03); nokta/mesafe bazlı tag cooldown | Start/finish aynı halı (F2b-19); turlu parkur ayrıntıları; manuel zaman iptali ekranı (F2b-17) |
| 6 | Reader ve bilgisayar | Reader Yönetimi penceresi, 20 reader, durum renkleri, dashboard (R02-02…06); reader ayarları ve bağlantı testi | Uzak bilgisayar durumu Agent olmadan doğrulanamıyor; receiver/halı tanımlama pasif |
| 7 | Gerçek donanım testleri | Salt okuyan TCP bağlantısı, protokol çözümleyici (dokümana göre), otomatik yeniden bağlanma | **Hepsi:** F1-11b – F1-19, F2-12, F2-13, Faz 2 kabul kriterleri 7–10, R02-10, F2d-03; açık sorular S1–S8 |
| 8 | Yarış başlangıcı | Manuel Start (start tabancası saati) | Reader saatiyle fark kontrolü yok (R24) |
| 9 | Canlı geçişler | Canlı Geçişler penceresi, filtreler, Kayıtsız/bilinmeyen chip ayrımı; tekrar okumalar yeni geçiş üretmez (R02-07, R02-08) | Gerçek reader akışıyla denenmedi |
| 10 | Finish ve sonuç | Onaylı 8 kural (aşağıda, Faz 2b bölümünde); start yoksa chip = gun, "*" | Tablonun canlı yeniden sıralanması (F2b-16, F2d-05); chip time'a göre sıralama seçeneği |
| 11 | Sonuç doğrulama ve düzeltme | DNS/DNF/DSQ, manuel zaman, sporcu detayı, ham okumaların yeniden değerlendirilmesi | Manuel zamanı arayüzden iptal (F2b-17) |
| 12 | Excel ve PDF | Dışa Aktar: .xlsx, PDF A4 dikey/yatay, logo, sayfa no; arka planda, iptalli (R03-09, R04-03) | Ödül listesi, sertifika (F2d-04); gerçek Excel'de açılması denenmedi |
| 13 | Merkezi sunucu ve uzaktan yönetim | Ayarlar'da ilgili modüller pasif ("geliştirme aşamasında") | Timing Agent, Timing Server, Web Admin, uzak masaüstü (R02-09), SMS/e-posta/dijital ekran (F2d-02) — aşağıdaki "Sonraki fazlar" planı bu aşamanın ayrıntısıdır |

---

# Geçmiş kayıtlar (revizyon ve faz arşivi)

Aşağıdaki bölümler yapılan işlerin ayrıntılı kaydıdır. Yukarıdaki aşama tabloları bunlara "Kaynak" sütunundaki numaralarla bağlanır.

## Revizyon 06 — Mesafe ve kategori yönetimi, sürüm 0.6.3

| No | Görev | Durum |
|---|---|---|
| R06-01 | İçe Aktar: mesafe/yarış grubu sütunundan mesafe oluşturma; ad normalize; mükerrer yok | ✅ testli |
| R06-02 | Mesafe kendiliğinden atanmaz; "Genel" kaldırıldı; Kayıtsız ≠ Mesafesi Atanmamış | ✅ testli |
| R06-03 | Sol panel kartları, sayılar (veritabanı), karta tıklayınca süzme | ✅ testli |
| R06-04 | Elle mesafe ekle/düzenle (ad, km, tür), toplu mesafe atama | ✅ testli |
| R06-05 | Mesafe silme sporcu/chip/ham okuma silmez | ✅ testli |
| R06-06 | Kategori Excel'den; yaş kategorisi hesaplanmaz; kategori/cinsiyet süzgeçleri | ✅ testli |
| R06-07 | İçe/Dışa Aktar donmasının yeniden sınanması | ✅ yeni sorun yok |
| R06-08 | **Kullanıcı:** gerçek başlangıç listesiyle ve fareyle elle deneme | ⏳ |

## Revizyon 107 — Saat eşitlemesinde Dashboard yöntemi, 10 dakikalık uyarının kök nedeni (sürüm 0.16.6)

- ✅ Dashboard (IL) ve iPicoWiz saat / bip davranışı incelendi: Dashboard yalnızca tek IP-X Set-Date gönderir, ayrı ses komutu yok
- ✅ Protokol §7.7 / §7.13 / §7.23 incelendi: bip / Aux / IO ayarları kalıcı → kullanılmadı
- ✅ IP-X Get-Date'e sessiz reader'da saat IP-X Set-Date ile ayarlanır, getdate ile doğrulanır; reddedilir / etkisizse metin setdate
- ✅ 10 dakikalık uyarının kök nedeni (IP-X Get-Date yeniden denemesi) giderildi; kontrollü yeniden deneme, türlü uyarı, geç yanıt ölçümü
- ✅ Revizyon 103 sayacı bellekteydi (her açılışta sıfırlanıyordu): reader başına kalıcı yöntem kaydı (YBT.exe ve Agent), yalnızca kanıtla; bağlantı sorunu protokol kararı sayılmaz
- ⏳ Gerçek reader'da iki kısa bip duyulmadı / doğrulanmadı (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 12)
- ⏳ Gerçek reader'da 60 dakikalık periyodik saat denetimi (Adım 11)

## Revizyon 106 — Kontrol portunda başka program uyarısı (sürüm 0.16.5)

- ✅ Başka bağlantının saat yanıtı ayrı sayılır (kendi geç yanıtımız hariç); reader başına kayıt ve günlük uyarısı
- ✅ YBT.exe reader durum metni ve Client kartında turuncu satır; renk standardı değişmedi
- ⏳ Gerçek reader + açık iPicoWiz / Dashboard ile doğrulanmadı (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 10)

## Revizyon 105 — Kalite kapısı aralıklı hataları (sürüm 0.16.4)

- ✅ Client durum yenilemesi süre sınırlı, kilit her zaman bırakılır (askıda kalan adım eski durumu süresiz göstermez); tanılama denetimi
- ✅ Revizyon 10 testi zamanlamaya bağlı değil (Start'lı parkurdan başlar, `RecalculateNow`)
- ⏳ Askıda kalan Windows bileşeni kanıtlanamadı — günlükte artık görünür

## Revizyon 104 — Reader veri portu komut kanalı denemesi (sürüm 0.16.3)

- ✅ IPICO Reader Serial Protocol v1.00 incelendi, YBT ile karşılaştırma belgesi (`docs/IPICO_SERI_PROTOKOL_ANALIZI.md`)
- ✅ Tek salt okunur komutla veri portu deneme aracı (`--ipico-veri-portu-dene`), sahte reader testleri
- ⏳ **Donanım:** kullanıcı gerçek reader'da çalıştırır (yarış yokken, YBT bağlı değilken); sonuca göre IP-X ölçümü için ayrı onay

## Revizyon 103 — Bağımsız mesafe startları, saha GEÇEN SPORCU, reader saat / bağlantı kök nedenleri (sürüm 0.16.2)

- ✅ Kök neden: çok mesafeli grup reader kartı START'ıyla başlatılıyor, 10K 5K saatinden hesaplanıyordu → hiçbir START yolunda hedef değil; 3 mesafeli regresyon testi
- ✅ Saha Agent'ı yerel GEÇEN SPORCU sayımı (chip listesi, çevrimdışı, yeniden başlatma), Web Admin "Geçen sporcu (yerel)"
- ✅ "−0,69 sn SAAT FARKI" kökü (Windows saati + paket gecikmesi) → ortak NTP kararı, pasif tahmin tek yönlü, bileşenler ayrı
- ✅ Desteklenmeyen IP-X çerçevesi tekrar gönderilmez
- ✅ 60 dk bağlantı + zaman kararlılığı tanılaması (`--reader-kararlilik`)
- ⏳ **Donanım / saha:** gerçek reader'da 60 dk tanılama (kullanıcı çalıştırır), bu bilgisayarın Ethernet bağlantı kopmaları (kablo / switch / ağ kartı — kullanıcı tarafı), SPOR-COM1'de yerel sayaç, gerçek PostgreSQL'de geçiş 12 (Docker ybt-test), bip

## Revizyon 102 — Evrensel reader veri bağlantısı standardı (sürüm 0.16.1)

- ✅ Kök neden gerçek günlükten: sert TCP canlılık ayarı (10 sn + 3 × 5 sn) reader canlıyken veri bağlantısını kesiyordu
- ✅ Dashboard incelemesi: veri soketinde keepalive / okuma zaman aşımı yok, 40 sn uygulama düzeyi canlılık
- ✅ Ortak `ReaderLinkPolicy` (YBT.exe + Agent, bütün reader'lar), kopma türü günlükte, chip gelmemesi kopma değil
- ✅ Merkezde Agent'a ait uzak reader'a ana YBT.exe toplu bağlantıda ikinci bağlantı açmaz
- ✅ 20 reader / bağımsız kopma / sessizlik / yeniden bağlanma / saat-veri ayrımı otomatik testleri; gerçek reader 30 dk salt dinleme ölçümü
- ⏳ **Donanım / saha:** 5 / 15 / 30 / 60 dk chip'siz bekleme (0.16.1 ile), gerçek Ethernet kesintisi, bip, birden çok gerçek reader / saha bilgisayarı, SPOR-COM1 Agent; canlı ybt-dev güncellemesi kullanıcı onayıyla

## Revizyon 101 — "perl server down" zaman eşitleme hatası ve kontrol portu komut yönetimi (sürüm 0.16.0)

- ✅ Kök neden gerçek günlükten bulundu: reader yeniden başlarken gelen geçici "perl server down" yanıtı help önbelleğine kalıcı yazılıyordu
- ✅ Geçici hata tanıma, güvenli yeniden bağlanma ve en çok 3 artan beklemeli tekrar; help önbelleği yalnızca doğrulanmış yetenek; IP-X geçici hatayla kapanmaz
- ✅ Aynı reader'a 9999 komut sırası süreç genelinde tek (otomatik denetim / Eşitle / uzaktan komut çakışmaz); veri portu kesilmez
- ✅ Dashboard incelemesi: ayrı bip komutu yok; Set Time = tek IP-X Set-Date çerçevesi (YBT aynısını gönderir)
- ⏳ **Donanım / saha:** reader yeniden başlarken Zamanı Eşitle; gerçek reader'da iki kısa bip (IP-X ve metin setdate yollarında), Client / Agent ve Web Admin uzaktan eşitleme ile bip; SPOR-COM1; canlı ybt-dev güncellemesi kullanıcı onayıyla

## Revizyon 100 — IPICO Dashboard referansıyla reader zaman eşitleme (sürüm 0.15.9)

- ✅ Dashboard incelemesi (değiştirilmeden): IP-X Get-Date / Set-Date çerçeveleri, gün / LRC, ACK + 200 ms yeniden okuma; ayrı bip komutu yok
- ✅ Ortak motorda IP-X ölçüm / eşitleme (çapraz doğrulama, desteklemeyen reader'da eski yöntem, ACK yoksa başarı yok, eşitleme sonrası yeniden ölçüm)
- ✅ Kırmızı / yeşil kök nedenleri: getdate ±42 ms belirsizliği, tekdüze çizgi ile duvar saati karışması (testere dişi), NTP yaşı — düzeltildi, tolerans aynı
- ✅ Salt okunur izleme aracı `--ipico-izle` ve kullanıcı test adımları (`docs/READER_SAAT_DONANIM_TESTI.md`)
- ⏳ **Donanım / saha:** gerçek reader'da IP-X desteği ve hassasiyet, eşitleme sonrası bip, Dashboard ile 5 / 15 / 30 / 60 dk karşılaştırması, SPOR-COM1 Client / Agent; canlı ybt-dev güncellemesi kullanıcı onayıyla

## Revizyon 99 — YBT Client zaman eşitleme, GEÇEN SPORCU, ekran boyutlandırma (sürüm 0.15.8)

- ✅ Saat kararı: eşit / eşit değil / sınırda / doğrulanamadı ayrı; sınırda ve karar değişiminde ek ölçüm; başarısız ölçümde eski ölçüm silinir; tolerans aynı
- ✅ Client saatleri aynı ölçüm anına hizalı, onda bir saniye + fark satırı
- ✅ Turuncu ZAMANI EŞİTLE yalnızca gerektiğinde; yarışta / NTP yokken pasif + neden; hata kartta
- ✅ GEÇEN SPORCU: YBT.exe anlık görüntüsü (rol + deneme) → sunucu sayımı → heartbeat → Agent (diskte) → Client; sunucu kesilince "güncel değil"
- ✅ Dört sayaç tek satır, ölçeklenen üst bölüm (12 çözünürlük / ölçek tanılaması)
- ✅ Kurulumda eski Agent süreci kalırsa durdurulur / kurulum durur
- ⏳ **Donanım / saha:** gerçek Reader01'de saat kararı ve ZAMANI EŞİTLE (SPOR-COM1), gerçek 4K / %150 ekranda görünüm, gerçek yarışta GEÇEN SPORCU; canlı ybt-dev güncellemesi kullanıcı onayıyla

## Revizyon 98 — Reader veri ve kontrol portları ayrıldı (sürüm 0.15.7)

- ✅ Web Admin Reader Düzenle: Veri portu (10000) + Kontrol portu (9999) yan yana; listede iki sütun
- ✅ Sunucu geçiş 11 (ayrı tablo, mevcut kayıtlar korunur), API'de `dataPort` / `controlPort`
- ✅ Agent: saat / kontrol testi reader'ın kendi kontrol portundan; veri = kontrol portu → yapılandırma hatası; yalnız kontrol portu = hazır değil
- ✅ YBT.exe: kontrol portu merkezi envanterden (yarış kaydı değişmez)
- ⏳ **Donanım / saha:** gerçek IPICO reader'da özel kontrol portuyla saat okuma (SPOR-COM1); canlı ybt-dev güncellemesi kullanıcı onayıyla

## Revizyon 97 — Web Admin "Uzaktan Yönetim" (sürüm 0.15.6, Revizyon 96 talebinin 2. aşaması)

- ✅ Bilgisayar kartları (20 + 20), yönetim paneli, 21 tanımlı komut, onay penceresi (uyarılar), komut geçmişi ve sonuç ayrıntısı
- ✅ Heartbeat ile teslim, alındı → sunucu izni → uygulama → sonuç; süre, zaman aşımı, mükerrer önleme, iptal, işlem kaydı
- ✅ Yarış sürerken saat eşitleme reddi; riskli işlemlerde ayrıntılı uyarı + onay; kalıcı bağlantı kesme; servis kipinde güvenli Agent yeniden başlatma
- ✅ Client aç / yeniden başlat (Client'ın kendi oturumunda, yerel boru üzerinden); sağlık bildirimi; turuncu START hazır
- ⏳ **Onay bekliyor:** 3. aşama (toplu işlemler, Yarışa Hazırlık, imzalı uzaktan güncelleme)
- ⏳ **Kullanıcı onayı:** canlı ybt-dev (0.13.2) güncellemesi (önce yedek)
- ⏳ **Donanım / saha:** SPOR-COM1'de servis olarak Agent yeniden başlatma, Client aç / yeniden başlat, gerçek reader'da bağlantı kesme / saat okuma / eşitleme

## Revizyon 96 — Web Admin "Canlı Veriler" (sürüm 0.15.5, 1. aşama)

- ✅ Sayaçlar (9), Ham Okumalar / Geçerli Geçişler (13 sütun), süzgeçler, yoğunluk, uyarılar, ekran durdurma, CSV / Excel
- ✅ Agent heartbeat aktarım sayaçları; YBT.exe canlı anlık görüntüsü (races:write, kişisel bilgi / tahmin yok)
- ✅ Çevrimdışı bilgisayar sayaçları "son bilinen" (güncel toplama girmez); reader arızası ile "sporcu geçmedi" ayrı
- ⏳ **Onay bekliyor:** 2. aşama Uzaktan Yönetim (komutlar, Agent yönetimi), 3. aşama toplu yönetim / Yarışa Hazırlık / güncelleme
- ⏳ **Kullanıcı onayı:** canlı ybt-dev (0.13.2) güncellemesi (önce yedek)
- ⏳ **Donanım:** gerçek reader + SPOR-COM1 Agent'ıyla canlı akış

## Revizyon 95 — Manuel Derece Girişi düzeltmesi ve kalıcı özellik koruma sistemi (sürüm 0.15.4)

- ✅ Manuel Derece Girişi: bütün satırlar doğrudan düzenlenir (Düzelt… yok), otomatik yeniden hesaplama (turuncu), tek işlem Kaydet, Geri Al
- ✅ Ortak START / FINISH: satırlar START 0 m / FINISH toplam metre, fiziksel ad ayrı; START / FINISH düzeltmesi yuvaya özgü (kilit kalktı)
- ✅ Kök neden kanıtlarla `docs/OZELLIK_DENETIM_RAPORU.md`
- ✅ `YBT_FEATURES.md` (64 özellik), `REGRESSION_TESTS.md`, CLAUDE.md özellik koruma kuralı; `Revizyon95OzellikEnvanteriTests` kapıya bağlı
- ✅ EXE'ye kaynak commit kimliği, `dist\YBT-<sürüm>.kaynak.txt`
- ⏳ **Kullanıcı:** gerçek yarış KOPYASINDA `REGRESSION_TESTS.md` → 0.15.4 elle sınama adımları

## Revizyon 94 — Client "Veri portu hatalı": port zinciri ve ayrı hata mesajları (sürüm 0.15.3)

- ✅ Gerçek neden: canlı merkezi veritabanında Reader01 / Reader02 veri portu 9999 (14 Aralık'ta elle girilmiş); zincir değeri doğru taşıyor
- ✅ Yapılandırma hatası / bağlantı reddi / ulaşılamama / veri gelmiyor ayrı metinler; 0 ve geçersiz port varsayılana çevrilmez; YBT.exe 9999'a bağlanmaz
- ✅ Web Admin'de 9999 kayıtları kırmızı etiketli; port değişince Agent kendiliğinden güncellenir (Agent testi + Docker 5i)
- ⏳ **Kullanıcı:** Web Admin → Envanter → Reader01 (ve Reader02) → Ham chip veri portu 10000 (ya da boş)
- ⏳ SPOR-COM1 ve gerçek Reader01 ile doğrulama — bu bilgisayardan erişilemiyor

## Revizyon 93 — Ortak START / FINISH'te Toplu Derece metre hatası (sürüm 0.15.2)

- ✅ Kök neden: yuva metresi fiziksel nokta kimliğiyle okunuyordu (ortak halıda START = Finish noktası → 10000 m)
- ✅ Toplu Derece, Bireysel Manuel Derece (gösterim + hız denetimi), YBT Asistan düzeltildi; Parkur Takibi / oynatma / YBT Kontrol / Web Sonuçları etkilenmemiş
- ✅ 5K / 10K / 21K / 42K regresyon + gerçek 15ARALIK kopyası (`Revizyon93OrtakStartFinishDereceTests`)
- ⏳ **Kullanıcı:** 15ARALIK'ta 10K / 4K Toplu Derece'yi yeni sürümle yeniden deneme

## Revizyon 92 — Saha chip okumalarının merkeze aktarımı ve ana YBT'de ara derece (sürüm 0.15.1)

- ✅ Kök nedenler: Reader01 veri portu 9999 (kontrol portu); aktarım geliştirilmemişti; SPOR-COM1 sunucu adresi artık olmayan 192.168.0.133; ybt-dev eski sürüm (0.13.2)
- ✅ 9999 veri portu olarak reddedilir (sunucu + Agent); kart "Chip veri bağlantısı var" yalnızca veri portunda
- ✅ Agent yerel kayıt + otomatik aktarım, kesintide bekleme, yeniden başlatmada kalıcılık, mükerrer yok, geçersiz okuma silinmez (`Revizyon92AktarimTests`, Docker 5i gerçek PostgreSQL + gerçek Nginx kesintisi)
- ✅ Sunucu geçiş 8 `ybt_chip_reads`, `/device/reads`, `/races/{uid}/reads` (`Revizyon92Tests`)
- ✅ Client gerçek sayaçlar, sunucu durumu, son aktarım, renkli aktarım sütunu (`--diag`)
- ✅ Ana YBT.exe otomatik alım → doğru nokta + chip eşleştirmesi → resmi Gun Start'a göre ara derece (`Revizyon92SahaOkumaTests`)
- ⏳ **Kullanıcı:** Web Admin'de Reader01 portu 10000 (ya da boş); ybt-dev güncellemesi (önce yedek) ve sunucuya yerel ağdan erişim (onay gerekir); SPOR-COM1 yeniden eşleştirme ve yeni Client Setup; saha test adımları
- ⏳ Gerçek Reader01 / SPOR-COM1 ile uçtan uca deneme — bu bilgisayardan erişilemiyor, doğrulanmadı
- ⏸ Web sonuçlarının canlı otomatik güncellemesi — kullanıcı onayı bekliyor

## Revizyon 91 — Web Servisleri, sayısal yarış ID ve merkezi sonuç veritabanı (sürüm 0.15.0)

- ✅ Sayısal web ID 1001'den, tekrar gönderimde aynı, silinen numara yeniden kullanılmaz (`Revizyon91Tests`, Docker 5h gerçek PostgreSQL)
- ✅ Merkezi sonuç tabloları (geçiş 7, yalnızca ekleme); anlık görüntü, eski revizyon reddi, derece kaynağı (chip / manuel / tahmini) ve doğrulama durumu
- ✅ Herkese açık salt okunur sayfa `/<ID>` + `/api/v1/public/races/<ID>`; telefon / e-posta / doğum tarihi / chip / il / ilçe / iç kimlik yayınlanmaz; yönetim uçları yetkili
- ✅ Web Servisleri ekranı: liste, arama, aç / çift tıklama, kopyala, QR (PNG), güncelle, yayın durumları, yarış bilgisi (`--r91`)
- ✅ Geçmiş yarış gönderimi saha görevini değiştirmez; elle API anahtarı yok (Revizyon 87 kimliği); simülasyon gönderilmez
- ✅ StartList Sıra No / İkinci Ad / Kulüp-Kurum; şema 17
- ⏳ Gerçek alan adı ve HTTPS ile dışarıdan erişim: yapılandırılmadı (Docker yalnızca 127.0.0.1 / yerel ağ) — web bağlantısı "Erişilebilir" yalnızca ölçülünce
- ⏳ **Kullanıcı:** gerçek bir yarışı açık YBT'den sunucuya gönderip sayfayı telefonda kontrol
- ⏸ Revizyon 92 (canlı otomatik güncelleme, çevrimdışı kuyruk) — kullanıcı onayı bekliyor

## Revizyon 90 — Hatalı derece ve DQ sporcuların Parkur Takibi'nden çıkarılması (sürüm 0.14.9)

- ✅ Kök neden: oynatma DNS / DNF / DQ kararını sıfırlıyordu; motor yarış ortasındaki Finish halısı okumasını finiş sayıyordu (gerçek kopya incelemesi, #4414 / #5743 / #4524)
- ✅ DQ / DNS / DNF canlıda, oynatmada (ileri / geri), tam ekranda takipte yok; Yenile olmadan kalkar, Normal'e dönünce geri gelir, yeniden açılışta korunur (`Revizyon90HataliDereceTests`, `--r90`)
- ✅ Sonrasında yarışa devam edilen Finish okuması finiş sayılmaz (ham okuma silinmez); otomatik DQ yok
- ✅ Ortak doğrulama: YBT Kontrol, YBT Asistan, Parkur Takibi aynı kural (`CrossingValidity`, `DegreeReview`); kronolojiye ters / olanaksız hız → inceleme; metresi şüpheli etap ayrı bulgu
- ✅ Gerçek kopyalar (2024, 2026) geçici kopyada; ham okuma sayısı değişmedi
- ⏳ **Kullanıcı:** Istanbul Marathon 2024 Maraton parkurunda "TP" noktası 27.000 m — sporcu hızlarına göre ≈ 25,8 km; Mesafe Düzenle'de kontrol (program değiştirmez)
- ⏳ **Kullanıcı:** YBT Kontrol'deki inceleme listesindeki sporcular için karar (DQ / düzeltme operatörde)

## Revizyon 89 — Parkur Takibi tam ekran yayın tasarımı (sürüm 0.14.8)

- ✅ F11 / ESC; menü, araç çubuğu, ayar düğmeleri, sağ sporcu paneli, teknik yazılar, durum satırı ve pencere kenarlığı gizli (`--r89`)
- ✅ Üstte WR (mavi) · kronometre + mesafe / klasman · CR (mor), "CANLI KONUM TAHMİNİ"; ortada parkur; altta yan yana 3 kart (sıra, göğüs no, ad, ülke, km, liderle fark m + süre, pace, tahmini FINISH) (`--r89`)
- ✅ 1366×768, 1920×1080, 2560×1440, 3840×2160: kaydırma yok, kartlar ve yazıları tam, etiketler / bağlantı çizgileri çakışmıyor (`--r89`, `Revizyon89TamEkranTests`)
- ✅ İmleç hareketsizlikte gizli; oynatmada denetimler fare hareketinde görünür, "SİMÜLASYON" notu; geçiş canlı takibi / oynatmayı durdurmaz (`--r89`)
- ⏳ İkinci monitörde tam ekran: bu bilgisayarda tek monitör — gerçek ortamda elle sınanmalı
- ⏳ **Kullanıcı:** gerçek yayın ekranında (TV / projektör) görsel kontrol
- ⚠ Kalite kapısı Revizyon 90 ile birlikte çalıştırılır (ayrı EXE / `v0.14.8` etiketi yok)

## Revizyon 88 — Parkur Takibi'nde FINISH'e atlama hatası (sürüm 0.14.7)

- ✅ Kök neden: eksik kontrol noktasında konum tutuluyordu; uzunluğu 0 mesafede FINISH 0 m; motorun saymadığı bitiş okuması konum veriyordu (gerçek kopya incelemesi)
- ✅ Konum geçişsiz noktalarda durmaz, gerçek geçişle düzeltilir; gerçek FINISH olmadan FINISHED yok, "bitiş doğrulanmadı" (`Revizyon88KesintisizIlerlemeTests`)
- ✅ Bütün mesafeler, bütün oynatma hızları, ileri / geri sarma; canlı mod aynı motor (testli)
- ✅ Gerçek geçmiş maraton kopyasında eksik geçiş senaryoları (`YBT_R35_REAL`)
- ⚠ Kalite kapısı 7/9'da durdu: `istanbul marathon 2026` kopyasında yarış ortasında Finish halısında okunan sporcu "en hızlı bitiren" sayıldı (motorun finiş kuralı — Revizyon 90 ile çözüldü). Bu sürümde EXE / `v0.14.7` etiketi yok
- ⏳ **Kullanıcı:** Istanbul marathon 2025ww Marathon / Wheelchair mesafelerinin uzunluğu 0 — takip için Mesafe Düzenle'de resmi uzunluk girilmeli (program kendiliğinden değiştirmez)

## Revizyon 87 — Merkezi sunucu API anahtarı zorunluluğu kaldırıldı (sürüm 0.14.6)

- ✅ Ayarlar → Merkezi Sunucu'da API anahtarı alanı / Anahtarı Kaydet / Sil yok; yetkilendirme durumu + Sunucuyla Eşleştir + Envanteri Güncelle (`--r87`)
- ✅ Tek seferlik yönetim eşleştirmesi (`POST /api/v1/management/pair`), kurulum başına anahtar, DPAPI, parola saklanmaz (`Revizyon87Tests`, `Revizyon87MerkeziYetkiTests`)
- ✅ Eski anahtarlardan güvenli geçiş: doğrulanmadan kaldırılmaz (testli + `--r87`)
- ✅ Envanteri Güncelle ve Yarışı Sunucuya Gönder anahtar sormadan (testli + `--r87`, gerçek Docker ybt-test)
- ⏳ **Kullanıcı:** ybt-dev / gerçek sunucu güncellemesi ve kendi bilgisayarında bir kez eşleştirme

## Revizyon 86 — Geçmiş yarışları yeniden oynatma (sürüm 0.14.5)

- ✅ Kök neden: oynatma gizli düğme / alt çubukta, Durdur yok, saat bütün mesafelerin en erken startından −30 sn ("--:--:--")
- ✅ Üstte "Canlı Yarış" / "Geçmiş Yarış" modları; görünür Oynat / Duraklat / Durdur / Baştan Başlat, zaman çubuğu, 1x–50x, yarış kaynağı (açık yarış + arşiv) (`--r86`)
- ✅ Kronometre seçilen mesafenin resmi Gun Start'ında 00:00:00 bekler, Durdur 00:00:00'a döner, sonda durur (testli + `--r86`)
- ✅ Gelecek geçiş / FINISH görünmez; ileri / geri alınca yeniden hesap; Erkek / Kadın (testli + `--r86`)
- ✅ Gerçek geçmiş yarış kopyasında baştan sona oynatma; ham okuma / resmi start / kaynak dosya değişmez (`Revizyon86OynatmaTests`, `YBT_R35_REAL`)
- ⏳ **Kullanıcı:** Parkur Takibi → Geçmiş Yarış ile arşiv yarışını izleyerek deneme

## Revizyon 85 — Kontrol noktası dereceleri Gun Time referansına göre (sürüm 0.14.4)

- ✅ Kök neden: mesafede "Mat" zaman referansı (TEST5K 5K) — START herkese 00:00:00; okumalar doğru (gerçek kopya incelemesi)
- ✅ START / ara noktalar / FINISH her zaman resmi starttan, milisaniye korunur, geçiş yoksa boş, mesafe başına kendi resmi start (testli)
- ✅ Mat referansı seçeneği kaldırıldı (Mesafe Düzenle, Sihirbaz) (`--r15`)
- ✅ Gun / Mat Time, sıralama, ödül, ham okuma değişmez (testli); gerçek yarış kopyalarında ekran = resmi ara süreler (`Revizyon85GercekYarisTests`)
- ⏳ **Kullanıcı:** TEST5K'yı 0.14.4 ile açıp START sütununu kontrol

## Revizyon 84 — Fiziksel START düğmesi ve Yarışı Sıfırla (sürüm 0.14.3)

- ✅ Ham TCP incelemesi: düğme basışı veri portu 10000'de `ab010a2c` Date-Time kaydı (Elite manual 2.4 s. 54–55); sondaki 2 bayt belgesiz, yorumlanmaz
- ✅ Kayıt doğrulaması (uzunluk, komut, LRC, tarih / saat) — bütün `ab` paketleri START sayılmaz (testli)
- ✅ Fiziksel START mouse YARIŞ START ile aynı yoldan; Gun Start = reader zaman damgası; yalnızca START görevli + yeşil reader, hazır mesafe, kısmi start yok (testli + `--r84`)
- ✅ İkinci basış / aynı basışın ikinci kaydı / eski / yeniden gönderilen / sıfırlama öncesi kayıt / dosyadan içe aktarma START vermez; sporcu okuması sayılmaz (testli + `--r84`)
- ✅ Yarışı Sıfırla düğmesi, koyu onay penceresi, mesafe seçimi, Vazgeç varsayılan (`--r84`)
- ✅ Sıfırlama: deneme numarası, kesim zamanı, ham okuma / sporcu / reader korunur, diğer mesafe etkilenmez, yeniden START (fare ve fiziksel) (testli + `--r84`)
- ✅ Merkezi sıfırlama bildirimi, deneme numarası, görev `attempts`, Agent (sunucu testi + Docker)
- ⏳ **Kullanıcı:** gerçek reader'ın fiziksel START düğmesiyle yeni test yarışında doğrulama (yalnızca yazılımsal simülasyonla başarılı sayılmaz)

## Revizyon 83 — Canlı Parkur Takibi, konum tahmini ve rekor simülasyonu (sürüm 0.14.2)

- ✅ Sol menü "Parkur Takibi" (turuncu simge), ayrı / tam ekran pencere, kronometre, WR / CR kutuları, uyarılar (`--r83`)
- ✅ Parkur: GPX (resmi metrelere oranlama, tur, uzunluk uyarısı) ya da şematik; yakınlaştırma / kaydırma / otomatik odak; çakışmayan etiketler (testli + `--r83`)
- ✅ Beş işaretçi (ilk üç + WR + CR), mesafe ve Erkek / Kadın başına bağımsız ilk üç, kendi resmi startından (testli + `--r83`)
- ✅ Saniyelik konum tahmini, gerçek geçişte noktaya oturma, gecikmede güven düşüşü, tahmini / gerçek sıra ayrı, DNS / DNF / DQ dışarıda (testli)
- ✅ Dört tahmin yöntemi, aykırı etap koruması, geri testte ölçülen en düşük hatayla seçim (testli; gerçek arşivde ölçüldü)
- ✅ Geçmiş yarış analizi geçici kopyadan, kopya yarışlar tek sayılır, okunamayan atlanıp günlüğe yazılır (testli)
- ✅ Rekor Ayarları: kaynaklı WR (önyüklü değer yok), yarışa özel CR (elle ya da geçmiş yarıştan), DegreeBoxes; sanal koşucular; anlık / bitiriş farkı; "ihtimal" uyarısı, rekor ilanı yok (testli)
- ✅ Üç büyük sporcu kartı, çift tıklama etap analizi (`--r83`)
- ✅ Geçmiş yarış simülasyonu: gelecek veri sızmaz, hız 1x–50x, mor şerit, canlı sonuç değişmez (testli + `--r83`)
- ✅ 5.000 / 10.000 sporcuda hesap < 100 ms; arayüz kilitlenmez (testli + `--r83`)
- ✅ Veri güvenliği: ham okuma / start / Gun-Mat / durum değişmez, elle geçiş analize girmez (VeriGuvenligi testi)
- 🟡 Gerçek IPICO reader ile canlı yarışta, gerçek GPX dosyasıyla sahada, ikinci monitörde denenmedi; GPS'siz olduğundan iki reader arasındaki konum hatası ölçülemez

## Revizyon 82 — Mesafe seçimli YARIŞ START (sürüm 0.14.1)

- ✅ Mesafeler panelinde kart başına seçim kutusu (çoklu, varsayılan boş, bağlantı göstergesinden ve tablo süzgecinden bağımsız; panel genişliği korunur) (`--r82`)
- ✅ Seçili kart turuncu "START VERMEYE HAZIR" ya da cihaz uyarısı; seçim kaldırılınca iptal; ortak reader'daki mesafeler bağımsız (testli + `--r82`)
- ✅ Üst araç çubuğunda "YARIŞ START (n)": yalnızca seçili + koşulu sağlanmış mesafeler, ortak tek resmi Gun Start (referans saat), giriş / onay yok, kısmi start yok (testli + `--r82`)
- ✅ Başlayan kart yeşil, kutu pasif; düğme yeşil "YARIŞ BAŞLADI"; ikinci tıklama etkisiz; farklı zamanda yeni mesafe, önceki startlar değişmez (testli + `--r82`)
- ✅ Mesafeye özgü yarış grubu seçimi ve bağımsız grup startı (testli)
- ✅ Resmi startların merkezi sunucuya bildirimi (`official-starts`, kayıtlı start değişmez) ve saha görevine eklenmesi (sunucu + Agent testleri)
- 🟡 Gerçek IPICO reader / gerçek NTP ile sahada; YBT.exe → Docker sunucu → saha Agent zinciri uçtan uca (ayrı ayrı test edildi)

## Revizyon 81 — START / FINISH reader'ında manuel start hazırlığı (sürüm 0.14.0)

- ✅ START görevli reader kartının sağ tık menüsünde "Start Vermeye Hazır"; mevcut seçenekler korunur (`--r81`)
- ✅ Hazırlık: turuncu kart, "START BEKLENİYOR", büyük START düğmesi; yarış / kronometre başlamaz, reader okumaya devam eder (testli + `--r81`)
- ✅ Hazırlık yalnızca bağlı + saati doğrulanmış (yeşil) reader'da; hazırlıkta bağlantı kesilirse siyah, saat bozulursa kırmızı ve START pasif (testli + `--r81`)
- ✅ "Start Hazırlığını İptal Et" (resmi start yazılmaz) (testli + `--r81`)
- ✅ START: resmi Gun Start referans (NTP) saatiyle, mevcut kayıt / merkezi bildirim yolu; kronometre çalışır, kart normale döner (testli + `--r81`)
- ✅ Verilmiş starta yeniden hazırlık / üzerine yazma yok; başlamamış mesafe / grup bağımsız (testli)
- 🟡 Gerçek IPICO reader ve gerçek NTP ile sahada denenmedi (testler yerel TCP reader + sahte referans saat; arayüz tanılaması simülasyonda ışığı programdan verir)

## Revizyon 80 — Geri Al işlemine onay penceresi (sürüm 0.13.9)

- ✅ Geri Al önce koyu temalı onay penceresi açar: işlem açıklaması, tarih / saat, sporcu (göğüs no + ad), şu anki / geri yüklenecek değer, toplam sayı (testli + `--r80`)
- ✅ "Evet, Geri Al" / "Vazgeç"; Vazgeç varsayılan ve odaklı; Enter, ESC ve pencereyi kapatmak = Vazgeç (`--r80`, gerçek modal pencere ve tuş olayları)
- ✅ Bütün geri alma yolları: ana ekran düğmesi + Ctrl+Z, Manuel Derece Girişi, Toplu Derece, YBT Asistan düğmesi ve "geri al" komutu (`--r80`)
- ✅ Toplu işlemde sporcu / derece sayısı; otomatik yeniden hesaplanan ara dereceler ayrıca belirtilir (testli + `--r80`)
- ✅ Pencere açıkken yeni veri / kayıt değişikliği → işlem yapılmaz, güncel bilgi yeniden sorulur (testli + `--r80`)
- ✅ Ham chip okumaları değişmez; e-posta / telefon değeri pencerede gösterilmez (testli + `--r80`)
- 🟡 Gerçek klavyeyle Ctrl+Z ve fareyle elle deneme yapılmadı (tuş olayları programdan üretildi; Ctrl+Z aynı işleyiciyi çağırır)

## Revizyon 79 — Tüm Reader Dashboard (sürüm 0.13.8)

- ✅ Reader Yönetimi'nde Genel Dashboard'un yanında "Tüm Reader Dashboard"; ayrı, büyütülebilir, ikinci monitöre taşınabilir pencere, tam ekran (`--r79`)
- ✅ Yarıştaki bütün reader'lar kart olarak, sayı yapılandırmadan; kartlar pencereye göre yerleşir, 20+ reader tek ekranda (testli: 1 / 5 / 10 / 20 / 24 / 25 / 40 + `--r79` 20 reader)
- ✅ Kart bilgileri (ad, nokta, mesafe, bilgisayar, IP, durum, reader / NTP saati, eşitleme durumu, toplam / son chip, son 1 dakika); kaynağı olmayan bilgi "—" (chip aktarımı yok → aktarım değerleri "—") (testli)
- ✅ READER RENK STANDARDI kartlarda, canlı güncelleme, bağlantı kesintisinde siyah, uzak Agent reader merkez rengiyle, dosya kaynakları canlı gösterilmez (testli + `--r79`)
- ✅ Üst özet sayıları (testli + `--r79`)
- ✅ Çift tıklama tekil Reader Dashboard; Zamanı Eşitle yalnızca kırmızı + bağlı + NTP + yarış güvenliği izin verdiğinde (testli + `--r79`)
- ✅ Yeni TCP bağlantısı açılmaz, veri toplama / sonuç hesabı sürer, güncelleme 20 reader'da birkaç ms (testli + `--r79`)
- 🟡 Gerçek IPICO reader, gerçek YBT Agent saha bilgisayarı, gerçek zaman eşitlemesi ve ikinci monitörle elle deneme yapılmadı (simülasyon, sahte TCP sunucusu, sentetik merkezi durum)

## Revizyon 78 — Tüm manuel derecelerin düzenlenebilmesi ve otomatik yeniden hesaplama (sürüm 0.13.7)

- ✅ Manuel Derece Ekle: START, bütün ara noktalar, FINISH (chip / manuel / düzeltilmiş / tahmini) Saat : Dakika : Saniye kutularıyla düzenlenebilir, mevcut derece önceden dolu; değişmeyen chip milisaniyesi korunur (testli + `--r78`)
- ✅ FINISH / START değişince bütün ara dereceler etap oranıyla (kullanıcının formülü); eski dağılım yoksa mesafeye orantılı (testli + `--r78`)
- ✅ Elle değiştirilen ara nokta Manuel ve sabit referans; diğerleri referanslar arasında; sıra ve En Kısa Geçerli Derece denetimi (testli + `--r78`)
- ✅ Sütunlar Kontrol Noktası / Mesafe / Mevcut / Yeni / Fark / Kaynak; otomatik turuncu, Manuel işaretli (`--r78`)
- ✅ Kaydet tek atomik işlem (ayrı düzeltme kayıtları, ham chip değişmez), Gun / Mat / klasman / kategori güncellenir, tek Geri Al, Vazgeç yazmaz (testli + `--r78`)
- ✅ Kaydet / Vazgeç en küçük pencere boyutunda görünür (`--r78`)
- 🟡 Gerçek fare / klavyeyle ve gerçek yarış verisiyle elle deneme yapılmadı (olaylar programdan üretildi; simülasyon yarışı)

## Revizyon 77 — StartList e-posta ve telefon aktarım hatası (sürüm 0.13.6)

- ✅ Kök neden: eski yarış dönüştürmede sporcu dosyasının Email / Phone alanları okunmuyordu (düzeltildi, testli)
- ✅ Mevcut yarışlarda açılışta bir kez tamamlama (göğüs no + ad doğrulaması, yalnızca boş alan, önce yedek) (testli + gerçek yarış kopyası)
- ✅ Telefon metin; StartList yeniden yüklemede boş hücre dolu değeri silmez; "Telephone" sütun adı (testli)
- ✅ Gerçek yarış kopyası (Istanbul marathon 2025ww): 17.547 telefon tamamlandı, derece / sıralama / chip / kategori değişmedi, yeniden açılışta korundu
- 🟡 Gerçek StartList'te e-posta sütunu yok → e-posta tamamlanamadı (uydurulmadı)
- 🟡 Kullanıcının açık yarışında programdan elle deneme yapılmadı (yalnızca kopyada)

## Revizyon 76 — Standart manuel derece giriş bileşeni (sürüm 0.13.5)

- ✅ Ortak `DegreeBoxes` (Saat / Dakika / Saniye, salise yok, varsayılan 0, saat 0–999, harf / eksi engeli, TAB, HH:mm:ss) (`--r76`)
- ✅ Manuel Derece Girişi, Düzelt, Manuel Derece Ekle (START / FINISH / tablo), Toplu Derece arıza aralığı, En Kısa Geçerli Derece aynı bileşen (`--r76`, `--r74`, `--r34`, `--r42`)
- ✅ Manuel derecenin kesirli saniyesi 0; chip milisaniyesi ve hesaplanan ara geçiş hassasiyeti korunur (testli)
- 🟡 Gerçek fare / klavyeyle elle deneme yapılmadı (TAB ve metin girişi olayları programdan üretildi)

## Revizyon 75 — Evrensel manuel derece giriş standardı (sürüm 0.13.4)

- ✅ Ortak derece biçimi `SS:dd:ss[.fff]` (`RaceDegree`), iki parçalı belirsiz giriş reddi (testli)
- ✅ Manuel Derece Girişi + Düzelt: yalnızca derece, varsayılan Gun Time, Mat ayrı (testli + `--r75`, `--r34`)
- ✅ Manuel Derece Ekle: START 00:00:00 varsayılan, derece girişi, Gun derecesi olarak kayıt, resmi start yoksa red (testli + `--r74`)
- ✅ Toplu Derece arıza aralığı ve Asistan kesinti aralığı resmi starttan derece (testli + `--r75`)
- ✅ Sporcu penceresinde Gun derecesi sütunu; işlem özeti / Geri Al metinlerinde derece
- 🟡 Gerçek yarış verisi ve gerçek kullanıcı faresiyle elle deneme yapılmadı

## Revizyon 74 — Sporcu bilgileri, Manuel Derece Ekle ve Geri Al (sürüm 0.13.3)

- ✅ Ülke aranabilir liste (StartList ülkeleri), Cinsiyet / Yaş Kategorisi / Mesafe açılır liste, E-posta / Telefon / Şehir / İlçe, Ek Bilgiler (testli + `--r74`)
- ✅ StartList sütun tanıma (belirsizde tahmin yok, baştaki 0 korunur), eski yarış şema 15 → 16 yükseltmesi (testli)
- ✅ Manuel Derece Ekle: START / FINISH → metre oranlı tahmini ara geçişler, gerçek chip korunur, elle düzeltme, gece yarısı, tek işlem / Vazgeç (testli + `--r74`)
- ✅ Geri Al düğmesi + Ctrl+Z, kalıcı geçmiş, toplu işlem tek geri alma, çakışmada ret (testli + `--r74`)
- ✅ Ortak ComboBox şablonu düzenlenebilir kip (yazılabilir kutular boş görünüyordu — kök neden düzeltildi)
- 🟡 Gerçek yarış verisi / gerçek kullanıcı faresiyle elle deneme yapılmadı (olaylar programdan üretildi)
- ⬜ StartList içe aktarmanın geri alınması kapsam dışı (raporlandı)

## Revizyon 72 — YBT Client "Cihazı Eşleştir" düğmesi (sürüm 0.13.1)

- [x] Eşleştirilmemiş ekranda turuncu düğme → mevcut eşleştirme penceresi; başarıda kapanır, hatada ayrı pencere
- [ ] SPOR-COM1'de gerçek eşleştirme (kullanıcı)

## Revizyon 71 — Client sadeleştirme, merkezi yarış yönetimi, reader renk standardı (sürüm 0.13.0)

- ✅ Reader renk standardı (siyah / kırmızı / yeşil) tek kaynaktan bütün uygulamalarda
- ✅ YBT Client tek saha ekranı; Agent reader'a kendiliğinden bağlanır, saatini denetler ve eşitler
- ✅ Web Admin → Yarışlar: aktarım, etkinleştirme, bilgisayar ataması, yarış sürerken kilit
- 🟡 Gerçek IPICO reader + saha bilgisayarı (SPOR-COM1) ile **doğrulanmadı** (sahte reader / Docker ile sınandı)
- ⏳ Chip okumalarının sunucuya aktarımı — kullanıcı onayı bekliyor
- ⏳ Web Admin'den uzaktan saat eşitleme (Uzaktan Yönetim) — kullanıcı onayı bekliyor
- ⬜ Reader buzzer sesi — belgelenmiş / doğrulanmış komut yok

## Revizyon 70 — Güvenli cihaz eşleştirme ve canlı bağlantı takibi (sürüm 0.12.9)

| No | İş | Durum |
|---|---|---|
| R70-01 | Sunucu: tek kullanımlık 10 dk kod, deneme sınırı, cihaz anahtarı, heartbeat, atanmış reader'lar, kaldırma, geçiş 4 | ✅ |
| R70-02 | Web Admin: Eşleştir / Eşleştirmeyi Kaldır, rozetler, makine adı / IP / sürüm / son bağlantı, dashboard sayısı | ✅ (tarayıcıda giriş arkası görsel olarak denenmedi) |
| R70-03 | Agent: eşleştirme, DPAPI anahtar, 10 sn heartbeat, iptalde anahtar silme, sunucu değişimi | ✅ |
| R70-04 | Client: sihirbaz eşleştirme adımı, Cihazı Eşleştir, atanmış reader paneli | ✅ |
| R70-05 | YBT.exe Envanter canlı durumu | ✅ |
| R70-06 | Docker yerel ağ katmanı + betik (güvenlik duvarı yalnızca öneri) | ✅ betik / yapılandırma; LAN yayını AÇILMADI |
| R70-07 | Gerçek Docker uçtan uca test (gerçek Agent süreci) | ✅ |
| R70-08 | SPOR-COM1'den yerel ağ üzerinden gerçek eşleştirme | ⏳ kullanıcı (güvenlik duvarı kuralı kullanıcıda) |
| R70-09 | Üretim HTTPS sunucusu | ⏳ ayrı onay (Ubuntu geçiş planı) |

## Revizyon 69 — Client yükseltme hatası tanılaması (sürüm 0.12.8)

| No | İş | Durum |
|---|---|---|
| R69-01 | 0.12.3 ↔ 0.12.6 Agent başlangıç kodu / paketleme / imza karşılaştırması | ✅ kod aynı; fark paketleme + imza |
| R69-02 | Gerçek 0.12.3 → 0.12.6 / 0.12.8 yükseltmesi (bu bilgisayar, SAC kapalı) | ✅ başarılı |
| R69-03 | Başlatma hatasında kanıt toplama ve sınıflandırma (sertifika güveni ayrı) | ✅ |
| R69-04 | Bekleme 90 sn, hata koduyla durunca hemen sonuç | ✅ |
| R69-05 | Zorlanan başarısız yükseltme + geri alma testi | ✅ |
| R69-06 | Sertifika dağıtım denetim listesi, SPOR-COM1 pilot sırası | ✅ belge |
| R69-07 | SPOR-COM1'de 0.12.8 denemesi ve `kurulum-tanilama-*.txt` | ⏳ kullanıcı / bilgi işlem |

## Revizyon 68 — Sade Zamanı Eşitle penceresi (sürüm 0.12.7)

| No | İş | Durum |
|---|---|---|
| R68-01 | Yalnızca Reader Saati / NTP Saati kutuları, Eşitle + Kapat | ✅ |
| R68-02 | Eşitle ek onay sormaz; başarı pencerede, hata ayrı kısa pencerede | ✅ |
| R68-03 | Teknik ayrıntılar yalnızca günlükte | ✅ |
| R68-04 | Gerçek reader ile pencere denemesi | ⏳ kullanıcı |

## Revizyon 67 — Kurum içi kod imzalama (sürüm 0.12.6)

| No | İş | Durum |
|---|---|---|
| R67-01 | RSA 3072 / SHA-256 kendinden imzalı kod imzalama sertifikası (dışa aktarılamaz anahtar) | ✅ |
| R67-02 | YBT.exe, Client, Agent, e_sqlite3.dll, Setup otomatik imzalama (Microsoft imzaları korunur) | ✅ |
| R67-03 | Kalite kapısında zorunlu imza + doğrulama (bütünlük, imzalayan, SHA-256, güven ayrı) | ✅ |
| R67-04 | C:\YBT-Client-Deploy teslim (Setup, .cer, SHA256SUMS, rapor, KURULUM.md) | ✅ |
| R67-05 | Sertifika dağıtım + kurumsal yetkilendirme kılavuzu, SAC / App Control araştırması | ✅ belge |
| R67-08 | Client açılışındaki E/H sorusu (kök neden: konsol kurulum paketi) kaldırıldı; pencereli kurulum, Client otomatik bağlantı | ✅ |
| R67-06 | Sertifikanın saha bilgisayarlarına dağıtımı | ⏳ bilgi işlem birimi (yetkili) |
| R67-07 | SPOR-COM1 (SAC açık) gerçek kurulum pilotu | ⏳ kullanıcı / bilgi işlem — yapılmadı |

## Revizyon 66 — YBT Agent Smart App Control engeli (sürüm 0.12.5)

| No | İş | Durum |
|---|---|---|
| R66-01 | Client / Agent / Setup / DLL imza durumu (Windows doğrulaması) | ✅ YBT dosyaları + e_sqlite3.dll İMZASIZ; Microsoft DLL'leri geçerli |
| R66-02 | Yerel DLL'lerin %TEMP%\.net'e çıkarılması kaldırıldı (program klasörüne açık dosya) | ✅ gerçek Agent / Client denemesi |
| R66-03 | Yükteki bütün EXE / DLL imzalama, geçerli imzaları koruma, sıra iç → yük → Setup, imza raporu | ✅ altyapı; ⛔ gerçek imza (sertifika yok) |
| R66-04 | Agent başlamazsa kurulum BAŞARISIZ + Code Integrity engeli gösterimi + geri alma | ✅ kod + testler; ⏳ gerçek kurulum testi (yönetici onayı) |
| R66-05 | Azure Artifact Signing uygunluğu / sertifika önerisi | ✅ araştırıldı: Türkiye uygun değil → OV sertifika |
| R66-06 | Smart App Control açıkken gerçek kurulum / servis testi | ⛔ bu bilgisayarda SAC kapalı (açmak politika değişikliği); SPOR-COM1'de kullanıcı |
| R66-07 | Kod imzalama sertifikası temini | ⏳ kullanıcı (gerçek şirket bilgileriyle) |
| R66-08 | Ana YBT.exe'de aynı DLL çıkarma riski | ⏳ kullanıcı kararı |

## Revizyon 65 — IPICO hızlı ve yüksek hassasiyetli zaman eşitleme (sürüm 0.12.4)

| No | İş | Durum |
|---|---|---|
| R65-01 | Eski eşitlemede zaman kayıplarının ölçülmesi (gerçek reader, salt okunur) | ✅ |
| R65-02 | Kalıcı kontrol bağlantısı, help önbelleği, sabit beklemelerin kaldırılması, dinamik sorgu sayısı | ✅ |
| R65-03 | Dengeli ince ayar, ölçülen setdate işleme gecikmesi, tekdüze zaman çizgisi, paralel NTP (en kısa gidiş-dönüş) | ✅ |
| R65-04 | Zaten hedefteyse (±50 ms) saat değiştirilmez; en çok 2 setdate | ✅ |
| R65-05 | Başka bağlantının yanıtı (reader yanıtları bütün bağlantılara yazar) → ölçüm reddi | ✅ |
| R65-06 | Pencere alanları (önce / sonra, belirsizlik, süre, sorgu, protokol, son eşitleme, ölçülen ↔ tahmin) | ✅ `--r63` 18/18 |
| R65-07 | Bilgisayar sesli bildirimi kaldırıldı (reader buzzer komutu belgelenmemiş) | ✅ |
| R65-08 | Gerçek reader salt okunur ölçüm karşılaştırması (eski / yeni, 8'er deneme) | ✅ |
| R65-09 | Gerçek reader ESİTLEME karşılaştırması (`--ipico-esitle-karsilastir`, saat değiştirir) | ⏳ kullanıcı onayı + aktif yarış olmadığı teyidi |
| R65-10 | IP-X Get-Date / Set-Date (milisaniye) | ⛔ bayt biçimi belgelenmemiş |

## Revizyon 64 — YBT Client Windows güvenlik uyumluluğu ve kod imzalama altyapısı (sürüm 0.12.3)

| No | İş | Durum |
|---|---|---|
| R64-01 | Bu bilgisayarda engel kayıtları (SAC, Defender, CodeIntegrity, AppLocker) | ✅ olay yok, engel burada üretilemedi |
| R64-02 | Saha bilgisayarı salt okunur tanılama betiği | ✅ bu bilgisayarda çalıştırıldı |
| R64-03 | Kurulum: %TEMP% açma / oradan çalıştırma kaldırıldı, yük SHA-256 doğrulaması | ✅ derleme + paketleme; ⏳ gerçek kurulum testi (yönetici onayı) |
| R64-04 | Dosya bilgileri (ürün / açıklama / sürüm / simge) | ✅ |
| R64-05 | Authenticode imzalama altyapısı + kapı denetimi + Defender taraması | ✅ altyapı; ⛔ gerçek imza (sertifika yok) |
| R64-06 | Temiz Windows 11 (SAC açık) ortamında kurulum | ⛔ ortam yok (Sandbox / sanal makine yok) |
| R64-07 | Saha bilgisayarının tanılama raporu ile gerçek nedenin belirlenmesi | ⏳ kullanıcı |
| R64-08 | Kod imzalama sertifikası temini | ⏳ kullanıcı (gerçek şirket / kişi bilgileriyle) |

## Revizyon 63 — IPICO reader saatini doğrudan okuma ve gerçek Zamanı Eşitle (sürüm 0.12.2)

| No | İş | Durum |
|---|---|---|
| R63-01 | IPICO Elite kılavuzu 2.4 ve Developers Guide 2.3.2 incelendi (9999 portu, getdate / setdate; IP-X Get/Set-Date biçimi belgelenmemiş → kullanılmadı) | ✅ |
| R63-02 | Ayrı kontrol bağlantısı, reader alt ağındaki yerel adrese bağlanma (Ethernet / Wi-Fi), açık hata mesajı | ✅ birim + sahte sunucu |
| R63-03 | getdate ile doğrudan saat okuma, saniye geçişi aralık ölçümü (belirsizlik, gecikme, son ölçüm) | ✅ birim + sahte sunucu + `--r63` |
| R63-04 | Zamanı Eşitle: aktif yarış engeli, NTP / bilgisayar saati referansı, help doğrulaması, saat dilimi korunur, setdate, yanıt denetimi, yeniden ölçüm, kayıt | ✅ birim + sahte sunucu + `--r63` |
| R63-08 | Ek talimat: eşitleme sesli bildirimi — reader buzzer komutu belgelenmemiş (gönderilmez), bilgisayardan iki bip, ayar varsayılan açık | ✅ birim + `--r63` (ses çağrısı sayılır; gerçek hoparlör duyulmadı) |
| R63-05 | Salt okunur gerçek cihaz deneme komutu `--ipico-saat` | ✅ (cihaz kapalıyken: Ethernet seçildi, bağlantı hatası açıkça yazıldı) |
| R63-06 | GERÇEK reader'da getdate (salt okunur) | ⏳ reader 172.29.7.7 erişilemez (ping / ARP yok) — kullanıcı reader'ı açınca |
| R63-07 | GERÇEK reader'da setdate | ⏳ getdate doğrulanınca, aktif yarış yokken ve kullanıcı onayıyla |

## Revizyon 62 — YBT Client, YBT Agent ve Windows kurulum paketi (sürüm 0.12.0)

| No | İş | Durum |
|---|---|---|
| R62-01 | R61 kalite kapısı (9 / 9) ve commit `v0.11.9` | ✅ |
| R62-02 | YBT Agent Windows servisi (LocalService, servis SID, otomatik başlangıç, çökme sonrası yeniden başlatma, tek örnek), kalıcı Agent ID, ProgramData veri klasörü + ACL, SQLite temeli | ✅ `Agent.Tests` 36 + gerçek kurulum testi 46 |
| R62-03 | Güvenli yerel IPC (named pipe ACL, yönetim işlemi yalnızca yükseltilmiş yönetici; kimlik Win32 belirtecinden) | ✅ birim + gerçek servis |
| R62-04 | YBT Client WPF (Ana Ekran, Reader'lar, Geçişler, Log Kayıtları, Ayarlar; bildirim alanı; "Henüz geliştirilmedi") + 4 adımlı ilk kurulum sihirbazı | ✅ WPF `--diag` 40 / 40 |
| R62-05 | YBT-Client-Setup.exe (kurulum / yükseltme / kaldırma, kısayollar, Program Ekle / Kaldır, imzasız olduğu yazılı) | ✅ gerçek kurulum testi (yalıtılmış `YBTAgentTest`) |
| R62-06 | YBT.exe "Agent ID (bu kurulum)" → "YBT.exe kurulum kimliği" (cihaz Agent ID'siyle karışmasın) | ✅ |
| R62-07 | Kalite kapısına Agent testleri, Client tanılaması, Client paketi | ✅ |
| R62-08 | Temiz Windows / sanal makinede kurulum, yeniden başlatma (reboot) sonrası otomatik başlangıç, fiziksel saha bilgisayarı, ikinci bilgisayardan LAN testi | ⏳ doğrulanmadı (ortam yok / kullanıcı) |
| R62-09 | Kod imzalama sertifikası | ⏳ yok (paket imzasız) |
| R62-11 | Ek talimat (0.12.1): masaüstü + Başlat menüsü "YBT Client" kısayolu (bütün kullanıcılar, özgün logo), kurulum sonunda Client açılır (yönetici olmadan), güncellemede kısayol korunur, mükerrer yok, kaldırmada temizlik; Client açıkken güncelleme kilidi düzeltildi | ✅ gerçek kurulum testi 61 / 61 |
| R62-10 | Güvenli eşleştirme kodu, merkezi kayıt / heartbeat, reader TCP, chip toplama / aktarım, uzaktan yönetim, otomatik güncelleme | ⏳ kapsam dışı (R63+, ayrı onay) |

## Revizyon 61 — Merkezi envanter ekranı ve senkronizasyon düzeltmesi (sürüm 0.11.9)

| No | İş | Durum |
|---|---|---|
| R61-01 | Kök neden: Ayarlar kaydedilmemiş adresle, sihirbaz kayıtlı (boş) adresle çalışıyordu; açık sihirbaz yenilenmiyordu | ✅ günlük + önbellek incelendi |
| R61-02 | Tek veri kaynağı (`CommitCentralServerUrl`), değişiklik bildirimi (`CentralInventoryUpdated`), açık sihirbaz / pencere yeniden başlatmadan yenilenir; yarış atamaları değişmez | ✅ test + WPF `--r61` |
| R61-03 | Üst menü Envanter düğmesi + salt okunur Envanter penceresi (özet, Envanteri Yenile, Web Admin'i Aç, arama, sıralama, sağ tık kimlik) | ✅ WPF `--r61` |
| R61-04 | Durum renkleri (yeşil / turuncu / kırmızı / gri), çevrimdışı önbellek, otomatik toparlanma; cihaz durumu "Bilinmiyor" | ✅ test + WPF `--r61` + gerçek Docker |
| R61-05 | **Kullanıcı:** kendi ybt-dev ortamında Web Admin'de ad değiştirip Envanter penceresinde / sihirbazda görme | ⏳ |
| R61-06 | YBT Agent, cihaz çevrimiçi durumu, canlı chip aktarımı, uzaktan yönetim | ⏳ kapsam dışı (ayrı onay) |

## Revizyon 60 — Merkezi bilgisayar ve reader envanteri senkronizasyonu (sürüm 0.11.8)

| No | İş | Durum |
|---|---|---|
| R60-01 | Ayarlar → Merkezi Sunucu: envanter API anahtarı (DPAPI şifreli), Envanteri Senkronize Et, otomatik senkronizasyon + aralık, durum / sayılar / önbellek / çalışma şekli; "yakında" kaldırıldı, geliştirilmeyenler ayrı | ✅ test + WPF `--r60` |
| R60-02 | Senkronizasyon: açılış / elle / yeni yarış öncesi / otomatik; tek istek; ETag / 304; başarısızlıkta sağlam önbellek korunur; sunucuya özel önbellek | ✅ test + gerçek Docker |
| R60-03 | Birleşik envanter (yerel + merkezi, kaynak etiketi, benzerlikten birleştirme yok, devre dışı seçilemez) | ✅ test + WPF `--r60` |
| R60-04 | Kurulum sihirbazı: merkezi bilgisayar → o bilgisayarın etkin reader'ları, çoklu reader, kimlik yarış kaydında; merkezi değişiklik eski / açık yarışı değiştirmez | ✅ test + WPF `--r60` |
| R60-05 | Sunucu: aynı yerel IP farklı bilgisayarda; reader sayısı / bilgisayar sütunu; Docker'da saat denetimi (timedatectl yok, NTP eşitli gösterilmez) | ✅ test + gerçek Docker + tarayıcı |
| R60-06 | **Kullanıcı:** Web Admin'de `inventory:read` anahtarı oluşturup YBT.exe'ye girme, gerçek SPOR-COM bilgisayarlarıyla deneme | ⏳ |
| R60-07 | Docker Desktop'ın TAMAMEN kapatıldığı durumda deneme (bu revizyonda yalnızca test ortamının Nginx'i durduruldu / dinlemeyen port kullanıldı) | ⏳ kullanıcı |
| R60-08 | YBT Agent, güvenli eşleştirme, heartbeat, canlı veri aktarımı | ⏳ kapsam dışı (ayrı onay) |

## Revizyon 59 — Docker tabanlı YBT sunucu altyapısı (sürüm 0.11.7)

| No | İş | Durum |
|---|---|---|
| R59-01 | Docker Compose: PostgreSQL 18 + YBT.Server (non-root imaj) + Nginx (yalnızca 127.0.0.1); secret dosyaları; sağlık denetimleri | ✅ gerçek Docker testi |
| R59-02 | Ayrı Geliştirme (`ybt-dev`, 8088) ve Test (`ybt-test`, 8089) ortamları; gerçek yarış verisi kullanılmaz | ✅ |
| R59-03 | Web Admin giriş sorunu kök nedeni (PowerShell boru hattı BOM) ve kalıcı düzeltme + regresyon testleri | ✅ test + gerçek Docker |
| R59-04 | Yönetim betikleri (Baslat / Durdur / YenidenBaslat / Durum / Guncelle / Yedekle / GeriYukle / AdminOlustur / WebAdmin-Ac) | ✅ gerçek Docker |
| R59-05 | Web Admin bilgisayar / reader silme (yalnızca bağlanmamış cihaz, işlem kaydı) | ✅ test + gerçek Docker |
| R59-06 | YBT.exe yapılandırılabilir merkezi sunucu adresi + salt okunur bağlantı denetimi | ✅ test |
| R59-07 | Üretim yapılandırması ve Ubuntu geçiş planı | ✅ hazırlandı; uygulama ⏳ (ayrı onay) |
| R59-08 | **Kullanıcı:** Docker geliştirme ortamında kendi yöneticisini `YBT-AdminOlustur.ps1` ile oluşturup tarayıcıda giriş | ⏳ |
| R59-09 | **Kullanıcı:** Ubuntu'daki `ybtadmin` parolasını sunucuda `yonetici-olustur.sh --parola-sifirla` ile sıfırlama (isteğe bağlı) | ⏳ |

## Revizyon 58 — YBT Web Admin ve merkezi cihaz envanteri (sürüm 0.11.6)

| No | İş | Durum |
|---|---|---|
| R58-01 | Web Admin `YBT.Server` içinde (gömülü sayfalar, Türkçe, koyu tema, YBT simgesi), sol menü; geliştirilmeyenler pasif | ✅ test + yerel önizleme |
| R58-02 | Kullanıcı girişi: varsayılan parola yok, ilk yönetici sunucu terminalinden, PBKDF2, oturum yönetimi, kilit, roller, işlem kaydı | ✅ test |
| R58-03 | Dashboard gerçek değerler (sunucu, sürüm, çalışma süresi, CPU / RAM / disk, PostgreSQL, saat, cihaz sayıları); bağlı cihaz sayısı ölçülmediği için "—" | ✅ test (Linux /proc ayrıştırması örnek metinle) |
| R58-04 | Bilgisayarlar: PC01–PC20, ekle / düzenle / pasifleştir, sınırsız | ✅ test + önizleme |
| R58-05 | Reader'lar: Reader01–Reader20 (IP / port boş), bağlantı yöntemi, bilgisayar ataması, doğrulama | ✅ test + önizleme |
| R58-06 | Envanter API'si (snapshot + `inventory:read` API anahtarı) | ✅ test |
| R58-07 | Sürüm numaralı geçişler (mevcut `ybt` veritabanı, yalnızca ekleme) | ✅ test (bellek içi); gerçek PostgreSQL ⏳ |
| R58-08 | `guncelle.sh` (yedek + otomatik geri dönüş), `geri-al.sh`, `yonetici-olustur.sh`, KURULUM.md; teslim `C:\YBT-Server-Deploy` | ✅ `bash -n` + paket denetimi; Ubuntu'da çalıştırma ⏳ |
| R58-09 | **Kullanıcı:** Ubuntu'da güncelleme, ilk yönetici, SSH tüneliyle Web Admin denemesi | ⏳ |

## Revizyon 57 — Noktalar ve geçiş süreleri tablo düzeni (sürüm 0.11.5)

| No | İş | Durum |
|---|---|---|
| R57-01 | "NOKTALAR VE GEÇİŞ SÜRELERİ" başlığı, altında mesafenin nokta kutucukları (açık mavi, bir kez) | ✅ test + `--r57` |
| R57-02 | Köşeli, ince çerçeveli, başlıkla hizalı derece kutucukları; satır yüksekliği aynı; manuel / tahmini renkleri korunur | ✅ `--r57` (ölçüm) |
| R57-03 | Mesafeye göre dinamik noktalar (gerçek parkur), boş sütun yok, geçilmeyen `--:--:--` | ✅ test + `--r57` |
| R57-04 | Tüm Sporcular: farklı parkurlar mesafe gruplarında, grup başına kendi nokta başlıkları | ✅ test + `--r57` |
| R57-05 | Ortak Start / Finish iki ayrı kutucuk | ✅ test + `--r50` |
| R57-06 | Sabit başlık (gruplu görünümde üstteki mesafe), yatay kaydırma, sanallaştırma, canlı / manuel anında güncelleme | ✅ `--r57` |
| R57-07 | **Kullanıcı:** gerçek yarışta ve fareyle görsel kontrol | ⏳ |

## Revizyon 56 — YBT merkezi sunucu altyapısı (sürüm 0.11.4)

| No | İş | Durum |
|---|---|---|
| R56-01 | `YBT.Server` (ASP.NET Core 10, Linux x64), Windows uygulamasından bağımsız | ✅ test |
| R56-02 | Sağlık, veritabanı denetimi, sürüm, çalışma süresi, UTC zamanı | ✅ test + yerel süreç denemesi (127.0.0.1) |
| R56-03 | Güvenli yapılandırma: parola koddan / paketten değil (LoadCredential), yalnızca localhost dinleme ve PostgreSQL | ✅ test |
| R56-04 | Hata ve işlem kayıtları (journal + günlük dosyası, iz numarası, parola yok) | ✅ test |
| R56-05 | `dist\YBT.Server-linux-x64.tar.gz`, systemd servisi, `kur.sh`, `KURULUM.md` | ✅ kalite kapısı (paket içeriği denetimi) |
| R56-05b | Teslim: `C:\YBT-Server-Deploy\YBT.Server-linux-x64.tar.gz` + `.sha256` + `KURULUM.md` (`tools\sunucu-teslim.ps1`: SHA-256, açma, içerik, sürüm; `bash -n kur.sh`) | ✅ |
| R56-06 | **Kullanıcı:** paketi SCP ile aktarıp Ubuntu'da kurma, `/health/ready` ile PostgreSQL doğrulaması | ⏳ |
| R56-07 | Web Admin, 20 PC / 20 reader yönetimi, envanter, Agent, chip aktarımı, senkronizasyon, uzaktan yönetim, SIM router | ⬜ kullanıcı onayı bekliyor |

## Revizyon 55 — Ortak Start / Finish ve reader gösterim düzeni (sürüm 0.11.3)

| No | İş | Durum |
|---|---|---|
| R55-01 | Reader Yönetimi: ortak nokta "Start / Finish" (ad, KM / Kontrol), bütün mesafeler, gerçek bilgisayar; motor parkuruyla doğrulama, mükerrer reader yok | ✅ test + `--r50` (ekran görüntüsü) |
| R55-02 | Sonuç kartları yalnızca ana makineye doğrudan bağlı reader'lar; saha / uzak reader'lar Reader Yönetimi'nde | ✅ test + `--r50` |
| R55-03 | Sol panel aynı; nokta simgesi ve mesafe göstergesi ortak ışık kuralıyla | ✅ test |
| R55-04 | Ortak, ayrı Start / Finish, uzak Finish, bir noktada çok reader senaryoları | ✅ test |
| R55-05 | **Kullanıcı:** gerçek yarışta Reader Yönetimi ve kartlar | ⏳ |

## Revizyon 54 — Doğrudan reader bağlantısı, reader kartları ve zaman senkronizasyonu (sürüm 0.11.2)

| No | İş | Durum |
|---|---|---|
| R54-01 | Ortak Start / Finish ana makinede; sihirbaz cihaz sormaz, eksik bağlantı kurulumu engellemez, hazırlıkta görünür | ✅ test + `--r50` |
| R54-02 | "+ Reader Ekle" penceresi (IP, port, nokta), çoklu reader, mükerrer kayıt yok | ✅ test + `--r50` (yerel TCP dinleyici) |
| R54-03 | Yatay reader kartları (ad, nokta, ışık, ham okuma, IP), sol tık Dashboard | ✅ `--r50` (ekran görüntüsü) |
| R54-04 | Sağ tık menüsü: Bağlan / Kes, Ayarlar, Temizle, Zamanı Eşitle, Sil | ✅ `--r50` |
| R54-05 | Referans saat (TÜBİTAK UME NTP), fark / dilim / belirsizlik / tolerans | ✅ test (sahte kaynak); gerçek NTP uygulama içinde ⏳ |
| R54-06 | Yeşil / turuncu / kırmızı kuralı bütün ekranlarda | ✅ test |
| R54-07 | Temizle / Zamanı Eşitle: doğrulanmış komut yok → komut gönderilmez, günlüğe "UYGULANMADI" | ✅ test |
| R54-08 | Sil: veri korunur, envanter kaydı silinmez | ✅ test |
| R54-09 | Sol panel mesafe kartında ortak Start satırı | ✅ test + `--r50` |
| R54-10 | **Kullanıcı:** gerçek IPICO reader ile Reader Ekle, kart rengi ve saat farkı | ⏳ |

## Revizyon 53 — Ortak Start / Finish'te eksik Start satırı (sürüm 0.11.1)

| No | İş | Durum |
|---|---|---|
| R53-01 | Kök neden: Mesafe Düzenle yalnızca kayıtlı parkuru okuyordu; ortak halının Start'ı yalnızca motorda vardı | ✅ |
| R53-02 | Ortak kaynak `GetCourseRows` (motor yuvalarından): Start 0 m ilk, TP'ler, Finish son | ✅ test |
| R53-03 | Mesafe Düzenle: Start satırı kilitli, silinemez, kayıtta ayrı nokta oluşturmaz; TP eklenebilir | ✅ test + `--r50` (ekran görüntüsü) |
| R53-04 | Mükerrer Start yok (geçişli ayrı Start korunmuşsa tek satır) | ✅ test |
| R53-05 | Mevcut yarışlar: açılış denetimi `AuditSharedCourses`; veri yazılmaz, sahte zaman yok | ✅ test + C:\YBT kopyaları |
| R53-06 | Mat Time / Start Penceresi / En Kısa Geçerli Derece aynı halıda | ✅ test |
| R53-07 | **Kullanıcı:** yeni EXE ile Mesafe Düzenle'yi kontrol | ⏳ |

## Revizyon 52 — Ortak Start / Finish'te mükerrer cihaz ataması hatası (sürüm 0.11.0)

Revizyon 51 ulaşmadı.

| No | İş | Durum |
|---|---|---|
| R52-01 | Kök neden: işaretli mesafede "Start Ekle" ayrı Start noktası oluşturuyordu (kullanıcı günlüğüyle doğrulandı) | ✅ |
| R52-02 | Servis kuralı: ortak Start / Finish parkuruna ayrı Start yazılmaz (`SaveCourse`, `ValidateDistanceCourse`); Mesafe Düzenle "Start Ekle" kapalı | ✅ test + `--r50` |
| R52-03 | Açılışta önceki kayıtların düzeltilmesi (noktalar / okumalar silinmez, geçişli Start korunur, yedek) | ✅ test + kullanıcı yarışının kopyası |
| R52-04 | Mesafe kutularında yalnızca "Ortak Start / Finish kullanılıyor" ve bağımsız TP kartları; sayaçlar ortak noktayı tekrar saymaz | ✅ `--r50` |
| R52-05 | Ortak alan seçimi bütün mesafeleri tamamlar; İleri engellenmez; mükerrer kayıt / bağlantı yok | ✅ test + `--r50` |
| R52-06 | Eski program yarışları muaf | ✅ test |
| R52-07 | **Kullanıcı:** yeni EXE ile aynı yarışı açıp Reader adımını kontrol | ⏳ |

## Revizyon 50 — Ortak Start / Finish ve otomatik cihaz ataması (sürüm 0.10.9)

| No | İş | Durum |
|---|---|---|
| R50-01 | Mesafeler tablosunda "Start / Finish Aynı Yer" onay kutusu (mesafe başına, YBT.db `Race.Layout`) | ✅ `--r50` |
| R50-02 | Reader adımında fiziksel nokta başına tek "Ortak Start / Finish" alanı, kullanan mesafeler listesi | ✅ `--r50` + `Revizyon50OrtakStartFinishTests` |
| R50-03 | Varsayılan Ana Makine (yalnızca ana Finish, cihaz yoksa); uzak noktaya bağlanmaz | ✅ test |
| R50-04 | Reader bir kez seçilir, bütün mesafelere uygulanır; Reader Yönetimi / bağlantı planında mükerrer yok | ✅ test |
| R50-05 | İşaret kaldırma: yeniden değerlendirme, ortak cihazlar silinmez | ✅ test + `--r50` |
| R50-06 | Geçişli ayrı Start varsa reddedilir; geçişsiz Start yalnızca bu parkurdan çıkar | ✅ test |
| R50-07 | Motor: ortak halıda Start yuvası (Geçiş Süreleri), Gun / Mat Time, belirsiz geçiş finiş sayılmaz | ✅ test (eski motorda 3 test başarısız) |
| R50-08 | Ortak halıda Min Lap zorunlu (kurulum adımı engellenir) | ✅ test + `--r50` |
| R50-09 | Manuel Derece satır eşleşmesi, Spiker rolü, YBT Kontrol / ipucu rolleri | ✅ manuel test · Spiker yalnızca mevcut `--r33` ile ⏳ ayrı test yok |
| R50-10 | **Kullanıcı:** gerçek fare, gerçek reader ve gerçek ortak halıyla deneme | ⏳ |

## Revizyon 49 — Genel yazılım denetimi, mimari güçlendirme, kalıcı kalite kontrolü (sürüm 0.10.8)

Revizyon 48 ulaşmadı; 49 doğrudan 47'nin ardından. Yeni özellik eklenmedi.

| No | İş | Durum |
|---|---|---|
| R49-01 | Run / Visual hatasının kök nedeni (`UiTree`), program genelinde mimari kuralla yasak | ✅ regresyon `--r49` (eski kodda 36 hata) + `Revizyon49MimariKurallarTests` |
| R49-02 | Canlı kayıt: yazılamayan paket motora verilmez, yeniden denenir; yetim oturum yok | ✅ `Revizyon49CanliKayitTests` (eski kodda zaman aşımı) |
| R49-03 | ReaderData: yazma hatasında satır "görüldü" sayılmaz | ✅ `Revizyon49ReaderDataYazmaTests` |
| R49-04 | Grup startı değişince yeniden hesap | ✅ `Revizyon49GrupStartTests` |
| R49-05 | Çok turlu yarışta yetkili düzeltme reddi | ✅ `Revizyon49TurluDuzeltmeTests` |
| R49-06 | İşlem öncesi güvenlik yedeği seyreltilmez | ✅ `Revizyon49YedekTests` |
| R49-07 | Yarış kilidi (aynı yarış iki pencerede açılamaz; kurtarma önerilmez) | ✅ `Revizyon49YarisKilidiTests` |
| R49-08 | Silinen mesafe / noktanın Id'si yeniden verilmez | ✅ `Revizyon49IdYenidenKullanimTests` |
| R49-09 | Ondalıklı tur uzunluğu kurtarmada / yeniden işlemede korunur | ✅ `Revizyon49KurtarmaOndalikTests` |
| R49-10 | Tümünü Bağla: aynı reader'a iki bilgisayardan bağlanmaz | ✅ `Revizyon49TumunuBaglaTests` · gerçek ağda ⏳ |
| R49-11 | Yarış değişince Manuel / Toplu Derece temiz başlar | ✅ `--r49` |
| R49-12 | Bozuk ayarlar.json kopyalanır ve günlüğe yazılır | ✅ `Revizyon49AyarDosyasiTests` |
| R49-13 | `async void` hata yakalama, boş catch açıklamaları, her uyarı hata | ✅ derleme + mimari kurallar |
| R49-14 | `derle.ps1` 9 aşamalı kalite kapısı, `tools\arayuz-testleri.ps1` | ✅ (sonuç TEST_REPORT T-066) |
| R49-15 | Performans ölçümü (5.000 sporcu, 200.000 okuma) | ✅ 4,1 sn içe aktarma, 0,85 sn tam yeniden kurma (bu bilgisayar) |
| R49-16 | Raporlanan, düzeltilmeyen Orta / Düşük bulgular (TEST_REPORT T-066 "Kalan riskler") | ⏳ kullanıcı kararı |
| R49-17 | **Kullanıcı:** gerçek fare ve gerçek reader ile deneme | ⏳ |

## Revizyon 47 — Özel pencere başlığı ve modern pencere tasarımı (sürüm 0.10.7)

| No | İş | Durum |
|---|---|---|
| R47-01 | Ortak özel başlık çubuğu (simge + başlık; Küçült / Ekranı Kapla–Önceki Boyut / Kapat; küçük sabit pencerede yalnızca Kapat; Kapat kırmızı hover) | ✅ `--r47` |
| R47-02 | Bütün pencere türlerine uygulama (taban sınıflar + yüklenme anında genel kanca) | ✅ `--r47` |
| R47-03 | Sürükleme, çift tık, kenardan boyutlandırma, Alt+F4, görev çubuğu, tam ekran (WindowChrome) | ✅ `--r47` (isabet testi + Windows kapatma komutu) |
| R47-04 | Ekranı kaplarken görev çubuğunu örtmeme / taşmama; açılışta çalışma alanına sığdırma | ✅ testli + `--r47` |
| R47-05 | Çoklu monitör | ⏳ bu bilgisayarda tek monitör; tanılama ikinci monitör varsa otomatik denetler |
| R47-06 | **Kullanıcı:** fareyle sürükleme / çift tık / yüksek DPI ekranda görsel kontrol | ⏳ |

## Revizyon 46 — Filtreli ve basit bilgisayar / reader seçimi (sürüm 0.10.6)

| No | İş | Durum |
|---|---|---|
| R46-01 | Nokta kartı: nokta adı + metre ("Start — 0 m"), Bilgisayar açılır listesi (Ana Makine + envanter; metin girişi yok), çoklu Reader listesi, cihaz özeti, kısa durum | ✅ `--r46` |
| R46-02 | Reader listesi seçilen bilgisayara göre süzülür (envanterde `Computer` bağı; bağsız reader'lar her listede); bilgisayar seçilmeden kapalı | ✅ testli + `--r46` |
| R46-03 | Her noktada bağımsız atama; bilgisayar değişince eski reader'lar noktadan kaldırılır (elle / bağlı / ham okumalı reader korunur) | ✅ testli + `--r46` |
| R46-04 | Finish ana makineye zorunlu değil (uzak Finish); ana makinede Finish de mümkün; ortak Finish tek kayıt | ✅ testli + `--r46` |
| R46-05 | Çakışma: aynı reader başka noktada / başka bilgisayara bağlıysa seçilemez, nerede kullanıldığı yazar | ✅ testli + `--r46` |
| R46-06 | Sadeleştirme: kırmızı kutular, "Bilgisayar Ekle / Seç", "Reader Seç" düğmeleri ve kutucuk penceresi kaldırıldı; eksikte yalnızca eksikler yazar | ✅ `--r46`, `--r44`, `--r41` |
| R46-07 | **Kullanıcı:** envanterde reader → bilgisayar bağlarının doldurulması (dosya ya da ileride merkezi sunucu); fareyle deneme | ⏳ |

## Revizyon 45 — Hazır bilgisayar ve reader seçim sistemi (sürüm 0.10.5)

| No | İş | Durum |
|---|---|---|
| R45-01 | Yarışlardan bağımsız yerel cihaz envanteri (`cihaz-envanteri.json`; PC 01–20, Reader 01–20; adresler boş; kapasite artırılabilir; bozuk dosyaya yazılmaz) | ✅ testli + `--r45` |
| R45-02 | Kutucuklu seçim penceresi: Ana Makine + 20 bilgisayar; bilgisayar seçilince 20 reader (ad, IP, seçim kutusu); yalnızca Kaydet / Vazgeç | ✅ `--r45` |
| R45-03 | Seçimler pencerenin açıldığı noktaya otomatik atanır; tek bilgisayara çok reader; işaret kaldırılınca çıkar | ✅ testli + `--r45` |
| R45-04 | Aynı reader iki bilgisayara / iki noktaya atanamaz; kullanıldığı bilgisayar ve nokta kutucukta yazar | ✅ testli + `--r45` |
| R45-05 | Ortak Start / Finish ve farklı mesafelerde ortak cihaz (tek kayıt); yeni yarış boş atamayla başlar | ✅ testli + `--r45` |
| R45-06 | IP'si tanımlanmamış reader: kayıt geçerli, bağlanılmaz, Online gösterilmez | ✅ testli + `--r45` |
| R45-07 | Bilgisayarsız (doğrudan ağ) reader için model hazırlığı; şimdilik seçilemez / atanamaz | ✅ testli |
| R45-08 | Reader Yönetimi atamaları otomatik gösterir | ✅ testli + `--r45` |
| R45-09 | **Kullanıcı:** gerçek kurulumda fareyle deneme; envantere gerçek reader IP / port bilgilerinin nasıl girileceğine karar (şimdilik dosya; merkezi sunucu aşaması) | ⏳ |

## Revizyon 44 — Kurulumda bilgisayar ve reader atamalarının sadeleştirilmesi (sürüm 0.10.4)

| No | İş | Durum |
|---|---|---|
| R44-01 | Reader adımı Mesafe → Nokta → Bilgisayar → Reader; her mesafe açılır kutu, yalnızca aktif yarışın parkurlarından (nokta / mesafe oluşturulmaz) | ✅ testli + `--r44` |
| R44-02 | Her noktada "Bilgisayar Ekle / Seç" (ad + IP ya da bağlantı kimliği; ana makine seçilebilir; çok bilgisayar; kimliği program verir) | ✅ testli + `--r44` |
| R44-03 | Her bilgisayarda "Reader Ekle" (ad / IP / port; sınırsız; düzenle / sil simgeleri) | ✅ testli (3 ve 5 reader) + `--r44` |
| R44-04 | Ortak bilgisayar / reader başka mesafede (yeni kayıt yok, metre bağımsız); ortak Finish seçimi | ✅ testli + `--r44` |
| R44-05 | Farklı Start ve Finish noktalarına bağımsız cihaz; farklı bilgisayarda aynı yerel IP | ✅ testli + `--r44` |
| R44-06 | Aynı bilgisayarda aynı IP:port reddi; aynı adrese ikinci bağlantı açılmaz | ✅ testli |
| R44-07 | Eksikte İleri kapalı, sorun ilgili kutuda; çevrimdışı kurulumda bağlantı gerekmez, Online gösterilmez | ✅ testli + `--r44` |
| R44-08 | Yeni yarışa önceki yarışın cihazı gelmez; Reader Yönetimi sihirbaz atamalarını gösterir ("Atanan yarış" = noktanın mesafeleri) | ✅ testli + `--r44` |
| R44-09 | **Kullanıcı:** gerçek kurulumda fareyle deneme (Bilgisayar Ekle / Seç ve Reader Ekle pencereleri, ortak cihaz seçimi) ve gerçek reader / saha bilgisayarıyla bağlantı testi | ⏳ |

## Revizyon 43-C — Zorunlu kurulum kontrolü ve metre bazlı mesafe girişi (sürüm 0.10.3)

| No | İş | Durum |
|---|---|---|
| R43C-01 | "Kaydet ve Çık" ve "Bu Adımı Daha Sonra Yap" kaldırıldı; alt düğmeler Geri / İleri, son adımda Tamamla; arka planda otomatik kayıt | ✅ `--r43` + `--r41` |
| R43C-02 | Zorunlu eksikte İleri pasif + kırmızı neden; sol listeden ileri atlama yok; önceki adım bozulunca yeniden kilit | ✅ testli + `--r43` + `--r41` |
| R43C-03 | Zorunlu denetimler: yarış bilgisi, Tag List, StartList (mesafe / chip), uzunluk + parkur metre kuralları, reader kaydı, zamanlama, ödül açık seçimi | ✅ testli |
| R43C-04 | Çevrimdışı yarışta bağlantı yokluğu hata değil (yalnızca reader kaydı zorunlu) | ✅ testli + `--r43` |
| R43C-05 | "Ödül yok" kutusu (tüm sayılar 0 = açık seçim) | ✅ testli + `--r41` |
| R43C-06 | Metre girişi her yerde (`MetreInput`; ondalık, belirsiz "10.000" reddi, km karışıklığı uyarısı) | ✅ testli + `--r43` / `--r14` / `--r10` / `--r15b` / `--r16` / `--r18` / `--r31` |
| R43C-07 | Kök neden: metreler veritabanından tam sayı okunuyordu (21097,5 kırpılıyordu) → ondalıklı okuma; mevcut uzunluklar değişmedi | ✅ testli |
| R43C-08 | Çocuk koşusu (350 / 750 m), 5K, 10K, yarı maraton (21097,5), maraton (42195) parkurları ve oransal tahmin | ✅ testli |
| R43C-09 | **Kullanıcı:** gerçek yarış kurulumunu fareyle baştan sona deneme (özellikle İleri pasifken kırmızı nedenin anlaşılırlığı) | ⏳ |

## Revizyon 43-B — StartList'ten otomatik mesafe oluşturma (sürüm 0.10.2)

| No | İş | Durum |
|---|---|---|
| R43B-01 | Sihirbazda "Mesafe Ekle" ve mesafe silme simgesi kaldırıldı; satırda yalnızca düzenle (Mesafe Yönetimi altyapısı korunur) | ✅ `--r43` + `--r41` |
| R43B-02 | Mesafeler yalnızca StartList'in geçerli mesafe değerlerinden; aynı mesafe tek kayıt; önceki yarıştan mesafe gelmez | ✅ testli + `--r43` |
| R43B-03 | Uzunluk addan yalnızca "sayı + K / KM" ise; diğerleri "— doğrulanmalı", adım zorunlu eksik | ✅ testli + `--r43` |
| R43B-04 | Düzenle (kurulum düzeni): Uzunluk, Tur, En Kısa Geçerli Derece ana bölümde; Start / TP / Finish | ✅ `--r43` |
| R43B-05 | Hatalı (#N/A, "-") / boş mesafe değeri mesafe oluşturmaz; göğüs no ile bildirilir (meta `startlist_distance_issues`) | ✅ testli + `--r43` |
| R43B-06 | StartList yokken Mesafeler adımı "Henüz yapılandırılmadı (zorunlu)" | ✅ testli + `--r43` |
| R43B-07 | StartList güncellenince mesafe / sporcu sayıları güncellenir; parkur, uzunluk, resmi start, reader, ham okuma korunur; listede olmayan mesafe silinmez | ✅ testli + `--r43` |
| R43B-08 | **Kullanıcı:** gerçek StartList ile elle deneme (özellikle "Marathon" / "Half Marathon" gibi adlarda uzunluk doğrulaması) | ⏳ |

## Revizyon 43 — Yeni yarışın bağımsız kurulumu ve Mesafeler ekranının sadeleştirilmesi (sürüm 0.10.1)

| No | İş | Durum |
|---|---|---|
| R43-01 | Kök neden: önceki yarışa bağlı sihirbaz penceresi yeniden kullanılıyordu → yarış kapanınca kapanır, her zaman açık yarışa bağlı açılır | ✅ `--r43` |
| R43-02 | Yeni yarış önceki yarıştan mesafe, grup, nokta, bilgisayar, reader, sporcu, chip, resmi start, geçiş almaz | ✅ testli + `--r43` |
| R43-03 | StartList yalnızca kendi mesafelerini oluşturur; her yeni mesafe yalnızca Finish ile | ✅ testli + `--r43` |
| R43-04 | Mesafeler tablosu: Mesafe, Uzunluk, Sporcu, Parkur, kalem, çöp kutusu; çift tık = parkur; yalnızca "Mesafe Ekle"; toplam satırı | ✅ `--r43` |
| R43-05 | Mesafe Ekle: ad, uzunluk (ondalıklı), tur, En Kısa Geçerli Derece; tür / grup seçimi yok | ✅ `--r43` |
| R43-06 | Planlanan start sütunu / düğmesi, ortak nokta, ek Finish, Mesafe Yönetimi düğmeleri bu adımdan kaldırıldı (servisler korunur) | ✅ `--r41` + `--r43` |
| R43-07 | Mesafe silme: ilişkili kayıt uyarısı; sporcu / chip / nokta / reader / ham okuma silinmez; resmi startlı mesafe kurulumdan silinmez | ✅ testli + `--r43` |
| R43-08 | Aynı reader başka mesafede ("Başka Mesafede de Kullan"); yeni reader kaydı yok, parkurlar karışmaz | ✅ testli + `--r43` |
| R43-09 | Alt düğmeler Geri / İleri / Kaydet ve Çık; "Kurulumu Tamamla ve Yarışı Aç" yalnızca son adımda | ✅ `--r41` + `--r43` |
| R43-10 | **Kullanıcı:** gerçek StartList ile ve fareyle elle deneme (kalem / çöp kutusu / çift tık, silme uyarısı) | ⏳ |

## Revizyon 42 / 42-B — En Kısa Geçerli Derece girişi ve erken finish uyarısı (sürüm 0.9.9 / 0.10.0)

| No | İş | Durum |
|---|---|---|
| R42-01 | "En Kısa Geçerli Derece": Saat / Dakika / Saniye kutucukları (`DurationBoxes`, çevirme `DurationInput`) | ✅ testli + `--r42` |
| R42-02 | Yeni Parkur Mesafesi / Yarış Grubu ve düzenleme penceresi | ✅ `--r42` |
| R42-03 | Mesafe Düzenle (Gelişmiş Ayarlar) ve Kurulum Sihirbazı (Zamanlama) aynı giriş | ✅ `--r42` |
| R42-04 | Saklama saniye (şema değişmedi); mevcut değerler kayıpsız; mesafe başına bağımsız | ✅ testli |
| R42-05 | Motor davranışı değişmedi: erken finish okuması sayılmaz / silinmez, kısa etap ⚠, 00:00:00 = kapalı | ✅ testli |
| R42-06 | Erken (sayılmayan) finish okuması için ayrı ⚠ — kullanıcı kararıyla eklendi (0.10.0, 42-B): Gun Time ⚠, Sporcu Detayı, Uyarılar sıralaması, Asistan denetimi | ✅ testli + `--r42` |

## Revizyon 41 — Adım adım yarış kurulum sihirbazı (sürüm 0.9.8)

| No | İş | Durum |
|---|---|---|
| R41-01 | 8 adımlı sihirbaz (`SetupWizardWindow`), durumlar gerçek veriden (`GetSetupSummary`); Geri / İleri / Kaydet ve Daha Sonra / Tamamla | ✅ testli + `--r41` |
| R41-02 | Yeni Yarış: ad + tarih + organizasyon, standart klasör + YBT.db, aynı adlı yarış engeli | ✅ testli + `--r41` |
| R41-03 | Tag List / StartList adımları mevcut ekranlarla; StartList "daha sonra" | ✅ `--r41` |
| R41-04 | Mesafeler: planlanan start (resmi start değil), ortak fiziksel nokta, ek Finish, çok mesafe | ✅ testli + `--r41` |
| R41-05 | Bilgisayarlar (şema 15 `computers`) + çok reader; bağlantı testi yalnızca TCP / ping, Online gösterilmez | ✅ testli + `--r41` (yerel kapalı port) |
| R41-06 | Zamanlama (mesafe başına, gelişmiş ayarlar kapalı), Ödül kuralları (Toplu Derece kaydı) | ✅ testli + `--r41` |
| R41-07 | Yarım kurulum kaldığı adımdan; tamamlanmış / kurulum kaydı olmayan yarışta açılmaz; boş klasör "[Kurulmamış]" | ✅ testli + `--r41` |
| R41-08 | Reader'lı noktayı parkurdan çıkarırken uyarı | ✅ testli + `--r41` |
| R41-09 | Grup bazında zamanlama — motorda yok, mesafe başına | ℹ️ sınır |
| R41-10 | **Kullanıcı:** gerçek reader ve uzak saha bilgisayarıyla bağlantı testi | ⏳ |

## Revizyon 39 — YBT program simgesi (sürüm 0.9.7)

| No | İş | Durum |
|---|---|---|
| R39-01 | Kullanıcının görseli (tam 256 px hâli) `Assets\ybt-simge-256.png` olarak saklandı; renk / şekil değişmedi | ✅ testli (özet değeri) |
| R39-02 | `Assets\YBT.ico` 16 – 256 px (10 boyut, 32 bit), `tools\simge-olustur.ps1`; 256 px kare piksel piksel özgün | ✅ testli + `--r39` |
| R39-03 | EXE'ye gömüldü (`ApplicationIcon`) — kısayol, görev çubuğu, Başlat menüsü | ✅ `--r39` (EXE kaynağı 16 – 256) |
| R39-04 | Bütün pencerelerin sol üst köşesi (`AppIcon.ApplyToAllWindows`) | ✅ `--r39` |
| R39-05 | Hakkında: simgeli pencere (metin aynı) | ✅ `--r39` |
| R39-06 | Kurulum dosyası: YBT kurulumsuz tek EXE; ayrı kurulum programı yok | ℹ️ |
| R39-07 | **Kullanıcı:** masaüstü kısayolu / görev çubuğu / Başlat menüsünde gözle kontrol (Windows simge önbelleği eski simgeyi bir süre gösterebilir) | ⏳ |

## Revizyon 38 — Program sürüm numarası (sürüm 0.9.6)

| No | İş | Durum |
|---|---|---|
| R38-01 | Logonun yanında küçük gri sürüm etiketi (EXE'den, sabit metin yok) | ✅ `--r38` |
| R38-02 | `Timing.App.ProgramVersion`: sürüm, dosya sürümü, revizyon (`<YbtRevision>`), derleme tarihi (derleme meta verisi) | ✅ testli |
| R38-03 | Windows dosya özellikleri (ürün 0.9.6 / dosya 0.9.6.0) = arayüz; "+commit" eki kaldırıldı | ✅ `--r38` |
| R38-04 | Hakkında: sürüm, dosya sürümü, revizyon, derleme tarihi | ✅ `--r38` |
| R38-05 | Hata kayıtları, açılış satırı, beklenmeyen hata penceresi, YBT Kontrol raporu sürümü yazar | ✅ testli + `--r38` |
| R38-06 | Numaralandırma düzeni (0.x.y) ve CHANGELOG uyumu otomatik testle denetlenir | ✅ testli |
| R38-07 | **Kullanıcı:** "v0.9.38" biçimi istenirse düzen değişikliği kararı | ⏳ |

## Revizyon 36 — Start Geçiş Penceresi / Start Window Time (sürüm 0.9.5)

| No | İş | Durum |
|---|---|---|
| R36-01 | Sabit 1 saatlik start kuralı ayarlanabilir pencereye çevrildi (`RaceEngine.StartWindow`, `StartWindowOf`) | ✅ testli |
| R36-02 | Ayarlar → Genel: yeni yarışlar için varsayılan 15:00 (dd:ss) + bu yarışın genel değeri | ✅ `--r36` |
| R36-03 | Mesafe Düzenle: Genel ayar / Mesafeye özel süre; bilgi satırı (geçerli start, pencere dışı) | ✅ `--r36` |
| R36-04 | Pencere grubun kendi resmi startından; yarış öncesi okuma start değil; pencere dışı okuma silinmez; sahte Mat Time yok | ✅ testli |
| R36-05 | Ortak halı: ilk geçiş + ara nokta sırası + Min Lap Time birlikte; pencere açıkken finish start sayılmaz | ✅ testli |
| R36-06 | Yarış sürerken değişiklik (reader bağlıyken), etki sayıları, ham kayıt / elle düzeltme korunur | ✅ testli + `--r36` |
| R36-07 | Kesinleşmiş sonuçta onaysız değişiklik reddedilir | ✅ testli |
| R36-08 | Kalıcılık: ayarlar.json, YBT.db (meta + şema 14 sütunu), EventSettings / YBT-Event.json | ✅ testli |
| R36-09 | Mevcut / eski program yarışları 60:00 (önceki kural) — sonuç değişmez | ✅ testli + 7 gerçek kopya |
| R36-10 | Manuel start doğrulaması mesafenin penceresini kullanır | ✅ testli |
| R36-11 | **Kullanıcı:** gerçek yarışta / gerçek reader ile deneme | ⏳ |

## Revizyon 37 — Dışa Aktar ekranı mesafe ve kategori seçim hatası (sürüm 0.9.4)

(Revizyon 36 numarası kullanıcı tarafından atlandı.)

| No | İş | Durum |
|---|---|---|
| R37-01 | Kök neden: Mesafe / Kategori kutuları yalnızca ilgili kapsamda etkindi (varsayılan "Tüm yarış sonuçları"nda ikisi kapalı), kapsam tek seçimli, kategori listesi genel | ✅ bulundu, düzeltildi |
| R37-02 | Mesafe ve Kategori her kapsamda etkin, bağımsız süzgeç (`ExportRequest.RaceId` + `Category`) | ✅ testli + `--r37` |
| R37-03 | Kategori listesi seçilen mesafenin gerçek yaş kategorileri (`CategoriesOf`), mesafe değişince yenilenir; cinsiyet karışmaz | ✅ testli + `--r37` |
| R37-04 | Canlı kapsam satırı ve "Aktarılacak sporcu" sayısı = dosyaya yazılan liste | ✅ testli + `--r37` |
| R37-05 | Excel / PDF korunur; PDF sayfa yönü yalnızca PDF'te görünür | ✅ `--r37` |
| R37-06 | Eski Mesafe / Kategori kapsamları (asistan) aynı sonuç | ✅ testli |
| R37-07 | **Kullanıcı:** gerçek yarışta fareyle elle deneme | ⏳ |

## Revizyon 35 — Toplu Derece Hesaplama otomatik analiz ve aksiyon hatası (sürüm 0.9.3)

| No | İş | Durum |
|---|---|---|
| R35-01 | Kök neden: ödül kuralı tanımsızken önizleme sporcuları incelemeden boş dönüyordu; analiz yalnızca düğmeyle; engel metni sönük | ✅ bulundu, düzeltildi |
| R35-02 | Analiz / uygulama engeli ayrımı (`AnalysisError` / `ApplyBlocker`); teknik hata günlüğe ve ekrana | ✅ testli |
| R35-03 | Mesafe / nokta / aralık / koruma değişince kendiliğinden analiz (arka planda, ilerleme göstergesi, eski sonuç yenisini ezmez) | ✅ `--r35` |
| R35-04 | Göğüs no aralığı boş = tümü; sabit aralık yok | ✅ testli + `--r35` |
| R35-05 | Neden yalnızca uygulamada zorunlu | ✅ testli + `--r35` |
| R35-06 | Kural tanımsızken analiz + uyarı şeridi + Ödül Kuralları düğmesi; kayıt engelli; ödül adayları ayrı sekmede | ✅ testli + `--r35` |
| R35-07 | Tekil canlı sayaçlar (mesafedeki, mevcut, tahmini mevcut, eksik, hesaplanabilir, ödül hariç, hesaplanamayan, değerlendirilemeyen) | ✅ testli |
| R35-08 | Hesaplanacak sütunları: önceki nokta / gerçek geçiş, tahmini geçiş / Gun / Mat, sonraki nokta / gerçek geçiş | ✅ testli + `--r35` |
| R35-09 | Boş ekranlarda neden (eksik yok, aralıkta sporcu yok, veri işlenmemiş, metre eksik, önceki / sonraki eksik, kural tanımsız, teknik hata) | ✅ testli (teknik hata yolu yalnızca kod incelemesiyle) |
| R35-10 | Onayda gerçek okuma ve ödül koruması yeniden denetlenir; üzerine yazma yok; geri alma | ✅ testli + gerçek kopya |
| R35-11 | Gerçek yarış kopyası testi (`Revizyon35GercekYarisTests`, `YBT_R35_REAL`; Marathon / 10K dahil tüm ara noktalar) | ✅ 7 yarış kopyası |
| R35-12 | Sentetik testler (`Revizyon35TopluAnalizTests` 11) ve tanılama `--r35` | ✅ |
| R35-13 | Fareyle elle deneme (pencere, uyarı şeridi düğmesi, Ödül Kuralları penceresi sonrası yenileme) | ⏳ doğrulanmadı |
| R35-14 | Canlı Geçişler mükerrer finiş satırı (sırasız gelen erken Finish okuması): düzeltilmiş satır eskisinin yerine geçer; sürüm derlemesini aralıklı durduran testin kök nedeni | ✅ testli (2 regresyon testi; simülasyon testi 15 / 15) |
| R35-15 | `derle.ps1`: başarısız testin iletisi ve trx kaydı | ✅ |

## Revizyon 34 — Manuel Derece Girişi, Toplu Derece Hesaplama ve Ödül Sıralaması Koruması (sürüm 0.9.2)

| No | İş | Durum |
|---|---|---|
| R34-01 | Manuel Zaman menüsü: "Manuel Derece Girişi" ve "Toplu Derece Hesaplama"; sağ tık / Sporcu Detayı yeni pencereyi açar | ✅ derlendi; menü açılışı fareyle denenmedi |
| R34-02 | Göğüs no + Enter → sporcu bilgileri ve sporcunun KENDİ parkurundaki tüm noktalar satır satır (saat, derece, veri durumu); çoklu Finish | ✅ testli + `--r34` |
| R34-03 | Eksik satıra mutlak saat ya da açıkça seçilen Gun / Mat derecesi; birden çok satır tek işlemde; sonuçlar hemen güncellenir | ✅ testli + `--r34` |
| R34-04 | Doğrulama: önceki / sonraki sıra, geçersiz saat, negatif derece, resmi startla uyumsuz start, Min Lap; olağan dışı etap uyarısı (ayrı onay); hatalı kayıt sonuca işlenmez | ✅ testli + `--r34` |
| R34-05 | Gerçek ölçüm kilitli; düzeltme yalnızca neden + onaylayan yetkili + onay kutusuyla; ham okuma değişmez; geri alınınca ham ölçüm geçerli | ✅ testli (yetki = ad + neden kaydı; parola / rol sistemi YOK) |
| R34-06 | Toplu hesaplama: mesafe, ara nokta, göğüs no aralığı, arıza aralığı, neden; eksikler kendiliğinden; Revizyon 26 interpolasyonu (önceki / sonraki gerçek ölçüm + metre) | ✅ testli + `--r34` |
| R34-07 | Ödül kuralları mesafe başına (genel, erkek, kadın, yaş kat., grup, yedek); tanımsız kuralda işlem yok; koruma varsayılan açık, kapatmak yetkili onayı ister | ✅ testli + `--r34` |
| R34-08 | Ödül riski: ödül sırası (Gun / Mat) + eşit süre + ödül sırasındaki eksik parkur kadar sonraki sıra + bitirirse girebilecek koşanlar; ödül adayları listesi ve manuel inceleme | ✅ testli + `--r34` |
| R34-09 | Önizleme sayaçları ve üç liste; önizleme yazmaz; onayda yeniden kontrol; tek grup uygulama / geri alma | ✅ testli + `--r34` |
| R34-10 | Ayrı saklama (manual_times + manual_time_info, estimated_passes, award_rules; şema 13); renkler beyaz / mavi / turuncu "~" / `--:--:--`; ipucunda kaynak, neden, tarih, onaylayan | ✅ testli + `--r34` (mavi hücre) |
| R34-11 | Excel / PDF'te " (M)" ve "~" işaretleri ve açıklama | ✅ testli (tablo); oluşturulan Excel / PDF dosyası gözle incelenmedi |
| R34-12 | Geç gelen gerçek veri tahminin yerini alır; manuel / gerçek çakışma bildirimi; kesinleşmiş sonuçta yetkili onayı; geri alma gerçek veriyi silmez; yeniden açılışta korunur | ✅ testli |
| R34-13 | YBT Asistan örnek komutu aynı motor + ödül koruması + onay | ✅ testli |
| R34-14 | Kalıcı testler (`Revizyon34ManuelDereceTests` 10, `Revizyon34StorageTests` 3, `Revizyon34ValidatorTests` 4) ve tanılama `--r34` | ✅ |
| R34-15 | Gerçek yarışta ve fareyle elle deneme (pencereler, Ödül Kuralları penceresi, Düzelt penceresi) | ⏳ doğrulanmadı |
| R34-16 | **Kullanıcı kararı bekliyor:** "yetkili onayı" şu an onaylayanın adı + neden kaydı; parola / kullanıcı rolü istenirse ayrıca tasarlanmalı. Tahmini geçişler CSV / QuickExport'a yazılmıyor | ⏳ |

## Revizyon 33 — Canlı Spiker Ekranı (sürüm 0.9.1)

| No | İş | Durum |
|---|---|---|
| R33-01 | Sol menüde mikrofon simgeli "Spiker Ekranı"; her seçimde yeni bağımsız pencere (ikinci monitör, tam ekran, boyutlandırma; ana ekran kullanılabilir) | ✅ `--r33` (ikinci monitör Windows API ile denetlendi) |
| R33-02 | Son 10 geçiş, 2 × 5 kutucuk, pencereye göre ölçekleme, A− / A+; göğüs no turuncu, ad beyaz, süre yeşil, en yeni turuncu çerçeve | ✅ `--r33` görüntü |
| R33-03 | Canlı / geçmiş ayrımı: yalnızca bağlı reader okuması (`EventRuntime.LiveTagApplied`); açılıştaki geçmiş, içe aktarılan dosya, ReaderData, FSLS, elle zaman canlı değil | ✅ testli + `--r33` |
| R33-04 | Mükerrer yok (tekrar okuma, yeniden geçiş); sıra gerçek geçiş zamanına göre; yoğun finiş | ✅ testli |
| R33-05 | Süzgeç: tüm / tek mesafe; tüm Finish / belirli Finish (Revizyon 31) / kontrol noktası (sporcunun kendi parkuru); pencereler bağımsız | ✅ testli + `--r33` |
| R33-06 | Durdur / Devam (yeni geçiş sayacı, kayıp yok), Önceki / Sonraki (geçmiş inceleme), Son 10, göğüs no arama, Gun / Mat seçimi | ✅ testli + `--r33` |
| R33-07 | Sahte süre yok (hesaplanmamış süre "—", start matı yoksa Mat Time boş, DSQ'da durum) | ✅ testli |
| R33-08 | Yalnızca görüntüleme (sonuç / ham kayıt değişmez), okuma akışını bekletmeme | ✅ testli + `--r33` (güncelleme turu ~1 ms) |
| R33-09 | Kalıcı testler (`Revizyon33SpikerTests`, 14) ve tanılama `--r33` | ✅ |
| R33-10 | Gerçek reader ile sahada elle deneme (fareyle kullanım dahil) | ⏳ doğrulanmadı |
| R33-11 | **Kullanıcı kararı bekliyor:** elle zaman girişi ve yarış sırasında ReaderData klasörüne gelen dosyalar canlı spiker akışına girsin mi (şu an girmiyor) | ⏳ |

## Revizyon 32 — Mesafeye özel geçiş süreleri, kalıcı düzeltme (sürüm 0.9.0)

| No | İş | Durum |
|---|---|---|
| R32-01 | Kök neden: genel `Splits` / `Checkpoints` görünüm ve çıktılarda; varsayılan parkurun Reader Yönetimi'nden eklenen noktayı alması | ✅ bulundu, düzeltildi |
| R32-02 | Motor: `AthleteResult.CourseSplits`, `RaceEngine.GetCourseSlots` (parkurdaki rol) | ✅ testli |
| R32-03 | `SavePoint`: yeni / türü-km'si-sırası değişen noktada varsayılan parkurlar önce sabitlenir | ✅ testli |
| R32-04 | Sporcu Detayı ARA SÜRELER: kendi parkuru, `--:--:--`, tahmin `~` | ✅ `--r32` |
| R32-05 | Excel: mesafe başına sayfa (tek mesafe tek sayfa); PDF: mesafe başına başlık ve sütunlar; CSV: mesafe başına başlık | ✅ testli + `--r32` |
| R32-06 | Uyarılar / sıralama / YBT Asistan / Kontrol "eksik TP": parkurdaki TP rolü | ✅ testli |
| R32-07 | Eski yarış: `AuditLegacyCourses` (YBT Kontrol 7. aşama), kaydedilmemiş parkur özgün EventData'ya göre güvenli düzeltme, kullanıcı düzenlemesi korunur; işleme motoru 32 | ✅ testli |
| R32-08 | Kalıcı regresyon testleri (`Revizyon32ParkurTests`, gerçek kopya denetimleri) | ✅ |
| R32-09 | Arayüzde fareyle elle deneme (Sporcu Detayı, Excel'i Excel programında açma) | ⏳ doğrulanmadı |

## Revizyon 31 — Çoklu Finish noktası ve mesafe bazlı Finish ataması (sürüm 0.8.9)

| No | İş | Durum |
|---|---|---|
| R31-01 | Birden fazla Finish ölçüm noktası (Reader Yönetimi → Kontrol Noktaları → Ekle); ad sabit kodlanmaz, aynı ad reddedilir; ana Finish silinemez | ✅ testli |
| R31-02 | Mesafe Düzenle Finish satırında ölçüm noktası seçimi (varsayılan ana Finish), `SetRaceFinish` | ✅ testli + `--r31` |
| R31-03 | Finish noktası başka mesafede TP ("+ TP Ekle" menüsü); Geçiş Süreleri ve sayaçlarda; resmi Splits değişmedi | ✅ testli + `--r31` |
| R31-04 | Motor: geçerli finish yalnızca kendi Finish'ten; sayaç / sıra mesafe bazlı; parkuru kaydedilmemiş mesafe yalnızca ana Finish | ✅ testli |
| R31-05 | Yanlış Finish okuması: ham kayıt korunur, sonuca girmez, YBT Kontrol uyarısı (`WrongFinishReads`) | ✅ testli |
| R31-06 | Reader Yönetimi: her Finish noktası tek satır; ayrı Finish reader'ı saha bilgisayarı (ana makine değil) | ✅ testli + `--r31` |
| R31-07 | Çevrimdışı ReaderData: satırdaki Finish adından tanıma, yanlış Finish fiziksel noktada saklanır, belirsiz ad atanmaz, kopya dosya mükerrer değil | ✅ testli |
| R31-08 | Eski yarış: farklı adlı Finish istasyonları ayrı Finish noktası; tek Finish'li yarış değişmez | ✅ testli; C:\YBT'deki dört eski yarışın hepsi tek Finish |
| R31-09 | Eski yarış aktarımında tanınmayan TagMap'te NullReferenceException | ✅ düzeltildi, regresyon testi |
| R31-10 | Gerçek donanımla (iki ayrı Finish bilgisayarı / reader) deneme | ⏳ doğrulanmadı — donanım yok |

## Revizyon 29 — Kalıcı veri işleme motoru, otomatik hata tespiti ve veri kurtarma (sürüm 0.8.8)

| No | İş | Durum |
|---|---|---|
| R29-01 | Maratonda derece gelmemesinin kök nedeni (TagMap'te 1 çakışma → hiç chip bağlanmadı; `:` ayırıcı; mesafe listesi) | ✅ gerçek kopyada ölçüldü |
| R29-02 | Avrupa Etabı: başlıksız TagMap, adsız yerel reader kayıtları | ✅ gerçek kopyada ölçüldü |
| R29-03 | İçerikle ayırıcı / mesafe listesi / aynı fiziksel nokta / kısmi Tag List / içerikle ortak halı doğrulaması (ortak motor) | ✅ testli |
| R29-04 | İşleme motoru sürümü: açılışta yedek + yeniden işleme; kesinleşmiş sonuçta onay | ✅ testli |
| R29-05 | Bütünlük denetimi (18 aşama, 12 sayaç, KRİTİK öz denetim), yalnızca okur | ✅ testli |
| R29-06 | YBT Kontrol ekranı (Veri menüsü; açılışta yalnızca dikkat gerekirse) | ✅ `--r29` (simülasyonda); gerçek yarışta kendiliğinden açılması ekranda denenmedi |
| R29-07 | Eski sonuçlarla karşılaştırma (finişer, Gun / Mat, sıra, durum, ara geçiş) | ✅ testli; Mat ~2 sn ve sıra farklarının nedeni belirlenmedi |
| R29-08 | 9 asistan komutu | ✅ testli |
| R29-09 | Kalıcı kurallar belgesi, `derle.ps1` gerçek yarış kopyası testi | ✅ |
| R29-10 | NotManualTags / ManualTags satırlarının anlamı (sonuca alınmıyor) | ⏳ kullanıcı / eski program bilgisi gerekli |
| R29-11 | Eski programla Mat Time (~2 sn sistematik) ve sıra farkının nedeni (FS / LS seçimi doğrulanmadı) | ⏳ |
| R29-12 | **Kullanıcı:** C:\YBT'deki yarışları 0.8.8 ile açıp YBT Kontrol ekranını incelemek | ⏳ |

## Revizyon 26 — YBT Asistan ve eksik geçiş tahmini (sürüm 0.8.7)

| No | İş | Durum |
|---|---|---|
| R26-01 | Sağ altta turuncu düğme; bağımsız, boyutlandırılabilir panel (yarış adı, geçmiş, komut kutusu, Gönder, Geri Al); ana ekran ve okumalar bloklanmaz | ✅ `--r26` (fareyle denenmedi) |
| R26-02 | Yerel kurallı komut motoru: 11 örnek komut + tahmin; tanımsız komut işlem yapmaz; internet / yapay zekâ servisi yok | ✅ testli, `--r26` |
| R26-03 | Eksik TP tahmini: metre oranı, sporcunun kendi parkuru, Start / Finish yok, yetersiz veri / metre / sıra / saat / kesinti aralığı → hesaplanamadı | ✅ testli (CP2 örneği 00:52:30) |
| R26-04 | Önizleme → "Onayla ve Uygula" (tek veritabanı işlemi) → Geri Al; işlem ve sohbet geçmişi YBT.db'de, yeniden açılışta korunuyor | ✅ testli, `--r26` |
| R26-05 | Tahmin ayrı tabloda; ham okuma, Gun / Mat, sayaçlar değişmez; Geçiş Süreleri'nde turuncu "~" ve ipucu | ✅ testli, `--r26` |
| R26-06 | Sonradan gelen gerçek veri tahminin yerini alır (geçmişte kalır, bildirim); kesinleştirilmiş sonuçta tahmin uygulanmaz | ✅ testli |
| R26-07 | Akıllı denetim (yalnızca okur, olası nedenlerle) | ✅ testli; gerçek yarışta denenmedi |
| R26-08 | Tahminlerin dışa aktarmada işaretli sütun olarak yer alması | ⏳ kullanıcı kararı (şu an dışa aktarmaya yazılmıyor) |
| R26-09 | **Kullanıcı:** gerçek yarış KOPYASINDA paneli denemek, tahmin ve denetim yanıtlarını kontrol etmek | ⏳ |

## Revizyon 27 — Sonuçlar tablosunda mesafe bazlı geçişler ve sıra numarası (sürüm 0.8.6)

| No | İş | Durum |
|---|---|---|
| R27-01 | Geçiş Süreleri her sporcunun kendi mesafe parkuruna göre; parkuru kaydedilmemiş mesafede km kuralı (başka mesafenin noktaları yok) | ✅ testli, `--r27`; gerçek yarış kopyasında denetlendi |
| R27-02 | Başka mesafenin okumaları diziyi uzatmıyor / kısaltmıyor; eksik geçiş yerinde `--:--:--` | ✅ testli |
| R27-03 | Seçim kutuları kaldırıldı; en solda dar "Sıra" sütunu | ✅ `--r27` (fareyle denenmedi) |
| R27-04 | Sıra numarası aktif sıralamaya ve süzgeçlere göre (Mat / Gun Time'da en iyi = 1, süresiz altta, süzgeçte 1'den) | ✅ testli, `--r27` |
| R27-05 | Toplu işlemler seçili satırlara (Ctrl / Shift); resmi sonuçlar değişmedi | ✅ `--r27` |
| R27-06 | **Kullanıcı:** gerçek yarışta Sıra sütununu ve Geçiş Süreleri'ni kontrol etmek | ⏳ |


## Revizyon 25 — Reader Yönetimi'nde mükerrer kayıtların düzeltilmesi (sürüm 0.8.5)

| No | İş | Durum |
|---|---|---|
| R25-01 | Finish her zaman tek satır; R01 / R02 / dosya kaynakları altında, kayıtlar arka planda ayrı | ✅ testli, `--ops` |
| R25-02 | "(dosya)" ibaresi kaldırıldı; kaynak türü arka planda, Nokta Dashboard'da gösteriliyor | ✅ testli |
| R25-03 | Dosya kaynağı fiziksel reader sayılmıyor; diğer noktalarda kaynaklar noktanın satırına toplanıyor | ✅ testli |
| R25-04 | Bilinmeyen IP / port "—" (0.0.0.0 ve 10000 gösterilmez) | ✅ testli |
| R25-05 | Toplam okuma mükerrersiz; ham satır ve benzersiz chip ayrı; son chip = reader zamanı | ✅ testli, `--ops` |
| R25-06 | Dönüştürülmüş yarışlar açılışta bir kez, yedekle düzeltiliyor; ham kayıtlı kayıt silinmiyor; sonuçlar aynı | ✅ testli |
| R25-07 | Nokta Dashboard penceresi (alt kaynaklar ayrı) | ✅ `--ops` görüntüsü (fareyle denenmedi) |
| R25-08 | **Kullanıcı:** gerçek yarışta Reader Yönetimi'ni açıp Finish satırını ve Nokta Dashboard'u kontrol etmek | ⏳ |


## Revizyon 24 — Sonuçlar ekranına sıralama seçenekleri (sürüm 0.8.4)

| No | İş | Durum |
|---|---|---|
| R24-01 | Sonuçlar sekmesinde "Sırala" açılır kutusu: Göğüs No, Gun Time, Mat Time, Uyarılar, Eksik Kontrol Noktaları, En Hızlı Etap (Türkçe etiket, İngilizce iç ad) | ✅ testli, `--r24` (fareyle denenmedi) |
| R24-02 | Gun / Mat Time: geçerli derece üstte, süresi olmayan altta | ✅ testli |
| R24-03 | Uyarılar: kritik (⚠ etap, finişerde atlanan TP) önce, sonra toplam; uyarısız altta (yalnızca motorun mevcut işaretleri) | ✅ testli; eski programla karşılaştırılmadı |
| R24-04 | Eksik Kontrol Noktaları: eksik sayısı çok olan önce; hiç geçişi olmayan en altta | ✅ testli |
| R24-05 | En Hızlı Etap: F.Lap / çok turlu yarışta tur; ⚠ değer geçersiz; verisi olmayan altta | ✅ testli; eski programla karşılaştırılmadı |
| R24-06 | Süzgeçlerle birlikte: önce süzgeç, sonra sıralama; sonuçlar değişmez | ✅ testli, `--r24` |
| R24-07 | Yarış başına kalıcılık (`ayarlar.json` → `ResultSortByEvent`), yeniden açılışta geri yükleme; sütun başlığı seçimi kaldırır | ✅ testli, `--r24` |
| R24-08 | **Kullanıcı:** gerçek yarışta açılır kutuyu deneyip Uyarılar / En Hızlı Etap tanımlarını onaylamak | ⏳ |

## Revizyon 22 / 23 — Eski yarışların listelenmesi, farklı ReaderData biçimleri, reader geçmişi (sürüm 0.8.3)

| No | İş | Durum |
|---|---|---|
| R23-01 | Yarış Aç'ın tek kaynağı `C:\YBT` fiziksel klasörleri (YBT ve eski program). YBT.db yokluğu listelemeyi engellemez. Başka dizinlerdeki `.tcc` ve simülasyon yarışları listelenmez (silinmez, "Başka Klasör Seç" ile açılır). Boş klasörde boş liste | ✅ testli, `--r20`, `--r21` (pencere fareyle denenmedi) |
| R23-02 | Eski klasör aynı yerde YBT.db ile açılır; kökteki özgün dosyalar değiştirilmez (yeni ve eski dönüştürmeler) | ✅ testli, gerçek klasör kopyası |
| R23-03 | Nokta adı olmayan satırlar: dosya adındaki nokta, ortak START-FINISH (içerikle doğrulanırsa), ham kopya (ttyS0 / ttyS1), belirlenemeyen atanamayan | ✅ testli, gerçek klasör kopyası |
| R23-04 | Ortak Start / Finish halısı: aynı reader start ve finish anında okuyorsa doğrulanır; Min Lap Time uydurulmaz; starttan önceki okuma sayılmaz | ✅ testli; gerçek klasörde 10K 2.753 / 2.879, 5K 765 / 800 |
| R23-05 | ManualTags biçimi tanınır, ham saklanır; anlamı doğrulanmadığı için sonuca girmez | 🟡 biçim tanındı; eski programdaki anlamı doğrulanmadı |
| R23-06 | CP3 / CP2 sporcunun parkuruna göre; yanlış mesafeye zorlanmaz | ✅ testli |
| R23-07 | "Unused" gerçek mesafe değil; sporcuları mesafesiz olarak korunur | ✅ testli |
| R23-08 | Metresiz parkur ve QuickExport yokluğu açılışı engellemez; YBT dosyaları "tanınmayan" değil | ✅ testli |
| R23-09 | Daha önce dönüştürülmüş yarış açılışta bir kez yedeklenip yeni kurallarla yeniden işlenir; sporcu, chip, elle düzeltme, geçiş korunur | ✅ testli, gerçek klasör kopyası (atanamayan 126.183 → 27.741) |
| R23-10 | Kısa aktarım özeti (YBT görünümü, 7 sayaç, satır denetimi, Detaylar) | 🟡 derlendi, sayılar testli; pencere ekranda görülmedi |
| R23-11 | Reader Yönetimi: kaynak dosya + IPICO reader başına kayıt, kayıtlı geçmiş, OFFLINE, bağlantı isteği reddedilir | 🟡 testli (çalışma katmanı); ekranda görülmedi |
| R23-12 | Bilgisayar bilgisi: eski program dosyalarında yok; uydurulmadı, boş ve "doğrulanmadı" | ✅ incelendi (iki gerçek yarış) |
| R23-13 | **Kullanıcı:** 10K'da 0:23:04 ve 5K'da 2:29:49 gibi uç değerler — ortak halıda ek kural (Min / Max süre ya da tüm ara noktalar zorunlu) istenip istenmediği | ⏳ |
| R23-14 | **Kullanıcı:** gerçek `C:\YBT\2026 IK ASYA ETABI` yarışını 0.8.3 ile açıp özeti kontrol etmek (açılışta bir kez yeniden işlenir, önce yedek) | ⏳ |

## Revizyon 21 — Yarış klasörü mimarisi, otomatik ReaderData ve yarış yönetimi (sürüm 0.8.2)

| No | İş | Durum |
|---|---|---|
| R21-01 | `C:\YBT` yalnızca yarış klasörleri; ayarlar, günlükler, simülasyon ve geçici kayıtlar `%LOCALAPPDATA%\YBT` | ✅ testli, `--r13`, `--r21` |
| R21-02 | Yeni yarış klasörü (Export / Import / ReaderData / Backup, 5 metin dosyası, YBT.db); benzersiz ad ve kimlik; oluşturulamazsa yarış yok sayılır | ✅ testli, `--r21` |
| R21-03 | Metin dosyaları veritabanıyla eşit; QuickExport aralıklı; Tag List / başlangıç listesi kaynağı `Import`'a | ✅ testli |
| R21-04 | ReaderData canlı kaydı (nokta / reader / bilgisayar adına göre dosya, ekleyerek) | 🟡 simülasyon ve testle; gerçek reader ile denenmedi |
| R21-05 | ReaderData izleme: açılış taraması, yeni dosya / eklenen satır, kopyalama bitişini bekleme, kapalıyken eklenen; elle yenileme yok | ✅ testli, `--r20`, `--r21` |
| R21-06 | Satır içeriğine göre yönlendirme (chip → sporcu → mesafe → nokta); belirsiz satır saklanır, yanlış noktaya atanmaz; `ab` paketi geçiş değil | ✅ testli |
| R21-07 | Mükerrer: dosya ve kayıt düzeyi, sıra bağımsız, canlı + USB | ✅ testli |
| R21-08 | Kesinleştirilmiş yarışta yeni dosya onay bekler | ✅ testli (onay penceresi fareyle denenmedi) |
| R21-09 | Mesafe ve yarış grubu başına resmi start; test okuması start değil | ✅ testli |
| R21-10 | Yarış Aç: fiziksel klasör listesi, canlı yenileme, hayalet yok, silinen yeniden oluşmaz | ✅ testli, `--r21` (pencere fareyle denenmedi) |
| R21-11 | Eski program klasörü arşivde yerinde dönüştürülür, arşiv dışındaki kopyalanır; önceki sürüm `.tcc` kopyalanarak geçirilir | ✅ testli, `--r20` (gerçek klasör kopyası dahil) |
| R21-12 | Açık yarışın klasörü kaybolursa uyarı, yazma durur, arşiv dışında geçici kayıt, onarım / güvenli kopya | ✅ testli, `--r21` (yalnızca ReaderData taşınarak; tüm klasör Windows kilidi nedeniyle denenmedi) |
| R21-13 | Bozuk veritabanı kurtarma (yedek, metin dosyaları, ReaderData), kayıp raporu; yarış Backup klasörüne otomatik yedek | ✅ testli |
| R21-14 | **Karar bekliyor:** FS / LS anlamı ve Mat Time için start halısında ilk / son okuma | ⏳ IPICO protokolü doğrulanınca |
| R21-15 | **Kullanıcı:** gerçek USB ve reader ile, fareyle elle deneme; eski `C:\YBT\ayarlar.json`, `kayitlar`, `Offline`, `yarislar` öğelerinin ne yapılacağı (silinmedi) | ⏳ |

## Revizyon 20-B — Yarış Aç ve eski yarış klasörünün otomatik okunması (sürüm 0.8.1)

| No | İş | Durum |
|---|---|---|
| R20-01 | Tüm açma işlemleri "Yarış Aç" altında; ayrı eski yarış menüsü yok | ✅ `--r20` |
| R20-02 | `C:\YBT\Yarislar` listesi; "Başka Klasör Seç…"; biçim kendiliğinden tanınır | ✅ testli, `--r20` (klasör seçme penceresi fareyle denenmedi) |
| R20-03 | EventData / EventSettings / Contestants / TagMap / QuickExport / ReaderData (alt klasörler) büyük-küçük harf duyarsız; Export / Import / TMP işlenmez | ✅ testli |
| R20-04 | Mesafeler, resmi start (StartTimeInTicks), Start / TP / Finish, uzunluklar, Tag List, sporcular, kategori, durum | ✅ testli (gerçek klasör) |
| R20-05 | Ham geçişler; Gun / Mat / F.Lap / Geçiş Süreleri / sayaçlar / sıralamalar | ✅ testli; Gun Time eski programla %99,6 aynı |
| R20-06 | Kontrol özeti (eksik / uyuşmayan dosyalar, QuickExport karşılaştırması) | ✅ `--r20` |
| R20-07 | Kalıcı kayıt; sonraki açılış YBT dosyası; elle düzeltme korunur; yeni dosya onayla, mükerrersiz | ✅ testli, `--r20` |
| R20-08 | Eski dosyalar değişmez | ✅ testli (SHA-256) |
| R20-09 | Mat Time start okuması (ilk / son) | ⏸ **Kullanıcı kararı:** eski program ile ~2 sn fark; kural değiştirilmedi |
| R20-10 | **Kullanıcı:** gerçek klasörü `C:\YBT\Yarislar`'a kopyalayıp Yarış Aç ile elle deneme | ⏳ |

## Revizyon 19-C — Genel FSLS dosya okuma sistemi, program adı YBT (sürüm 0.8.0)

| No | İş | Durum |
|---|---|---|
| R19-01 | Tüm FSLS dosyaları için tek ortak okuyucu; nokta adı `;` sonrasından, sabit kod yok; `…;Nokta;Mesafe` biçimi | ✅ testli (gerçek 18 dosya) |
| R19-02 | Gerçek 25K / 30K / 35K dosyaları kullanıcı analiziyle tutarlı (okuma, tekil chip, birebir tekrar) | ✅ testli |
| R19-03 | Noktalar mesafelerin parkurlarıyla eşleşir; parkurda olmayan nokta / mesafe oluşturulmaz, bildirilir | ✅ testli, `--r19` |
| R19-04 | `C:\YBT\Offline` (ya da seçilen) klasördeki tüm TXT dosyaları otomatik; Tag List ile chip eşleşmesi | ✅ testli (gerçek TagMap) |
| R19-05 | Aynı noktanın birden fazla dosyası; yükleme sırası sonucu değiştirmez; ikinci yükleme mükerrer eklemez | ✅ testli (gerçek ve örnek) |
| R19-06 | Start / TP / Finish dosyaları; ana makinedeki Finish kayıtları korunur | ✅ testli |
| R19-07 | Gun / Mat / F.Lap / Geçiş Süreleri / TP sayaçları güncellenir; eksik geçiş uydurulmaz | ✅ testli |
| R19-08 | Özgün dosyalar değişmez; ham satırlar saklanır | ✅ testli (SHA-256) |
| R19-09 | Geçerli ölçüm (FS / LS) kuralı | ⏸ IPICO protokolü doğrulanana kadar kesinleştirilmedi; motorun mevcut kuralı |
| R19-10 | Program adı YBT, EXE YBT.exe, varsayılan veri klasörü `C:\YBT` (eski veriler taşınmaz / silinmez) | ✅ testli |
| R19-11 | **Kullanıcı:** menüden gerçek `C:\YBT\Offline` klasörüyle elle deneme | ⏳ |

## Revizyon 18 — Mesafe Düzenle penceresinin sadeleştirilmesi (sürüm 0.7.9)

| No | İş | Durum |
|---|---|---|
| R18-01 | Sol panel: ad, uzunluk, Gun Time, durum, Lap Type, zaman referansı; Min / Max Lap ve Lap Distance kapalı "Gelişmiş Ayarlar"da | ✅ `--r18` |
| R18-02 | Sağ panel: yalnızca Start Ekle / TP Ekle; satır = ikon, ad, km, sil | ✅ `--r18` |
| R18-03 | Start elle eklenir / silinir, km 0; TP'ler km'ye göre sıralanır | ✅ `--r18`, `--r14` |
| R18-04 | Finish en altta, km = uzunluk, "Ana Makine" + kilit, silinemez | ✅ `--r18` |
| R18-05 | Lokasyon seçimi, Ortak TP, reader açıklamaları, uzun metinler, sıra sütunu, sayaçlar, saat düğmesi, Geri Al / Kapat kaldırıldı | ✅ `--r18` |
| R18-06 | Altta yalnızca Kaydet / Vazgeç; Kaydet kalıcı ve ana ekran güncel; Vazgeç uygulamaz | ✅ `--r18` (Vazgeç düğmesi fareyle tıklanmadı) |
| R18-07 | Ortak nokta altyapısı ve kayıtlı lokasyon değeri korundu; saat uyarısı yalnızca doğrulanmamış reader varsa | ✅ `--r15b`, `--r16` |
| R18-08 | **Kullanıcı:** pencereyi fareyle elle deneme | ⏳ |

## Revizyon 17 — Ana ekran canlı geçiş süreleri (sürüm 0.7.8)

| No | İş | Durum |
|---|---|---|
| R17-01 | F.Lap'tan hemen sonra tek, genişletilebilir "Geçiş Süreleri" sütunu; TP başına ayrı sütun yok | ✅ `--r17` |
| R17-02 | Start (yalnızca tanımlıysa) → TP'ler → Finish, kendi mesafesinin parkur sırasıyla; Finish en sonda | ✅ testli, `--r17` |
| R17-03 | Geçilmemiş nokta `--:--:--`; eksik TP sonraki değerleri kaydırmaz | ✅ testli, `--r17` |
| R17-04 | Canlı güncelleme (yenileme yok): yeni geçiş / elle zaman tabloya işlenir | ✅ `--r17` |
| R17-05 | Cumulative / Lap Time ve Gun / Mat başlangıcına göre değerler; Gun / Mat / F.Lap değişmez | ✅ testli |
| R17-06 | Her değerde nokta adını gösteren ipucu | ✅ `--r17` (fareyle elle denenmedi) |
| R17-07 | Çevrimdışı Start / TP dosyası boş yeri doldurur, mevcut değerleri değiştirmez, mükerrer eklenmez | ✅ testli, `--r17` |
| R17-08 | Yeniden açılışta aynı değerler | ✅ testli |
| R17-09 | **Kullanıcı:** gerçek yarış dosyasıyla ve fareyle elle deneme | ⏳ |

## Revizyon 16 — Mesafe bazlı bağımsız kontrol noktaları (sürüm 0.7.7)

| No | İş | Durum |
|---|---|---|
| R16-01 | Start Ekle / TP Ekle ile eklenen nokta yalnızca o mesafeye ait (aynı ad ortak nokta yapmaz) | ✅ testli, `--r16` |
| R16-02 | 5K'ya eklenen Start / TP 10K, 21K ve eski mesafelere yansımaz; kalıcı | ✅ testli, `--r16` |
| R16-03 | Bir mesafedeki ad / km / silme diğer mesafeleri etkilemez; ortak noktanın adı tek mesafeden değişmez | ✅ testli, `--r16` |
| R16-04 | "Ortak TP": aynı reader'ı başka mesafede TP olarak kullanmak yalnızca elle; km mesafeye özel | ✅ testli, `--r16` (menü fareyle tıklanmadı) |
| R16-05 | Geçiş süreleri ve kart sayaçları sporcunun kendi parkuruna göre | ✅ testli |
| R16-06 | Ana tabloda geçiş sütunları seçili mesafenin parkuruna göre; aynı adlı TP başlığında mesafe adı | ✅ `--r16` |
| R16-07 | Finish ana makine, kilitli (önceki sürümden; değişmedi) | ✅ testli |
| R16-08 | **Kullanıcı:** 5K / 10K / 21K ile elle deneme | ⏳ |

## Revizyon 15-B — Farklı Start ve Finish lokasyonları (sürüm 0.7.4)

| No | İş | Durum |
|---|---|---|
| R15B-01 | Mesafe penceresinde "aynı lokasyon / farklı lokasyon" seçimi, kalıcı (şema 10) | ✅ testli, `--r15b` |
| R15B-02 | Mesafe başına Start / Finish noktası (parkurdan); Start ve TP ayrı reader / bilgisayar (Reader Yönetimi) | ✅ testli |
| R15B-03 | Gun / Mat / F.Lap / Cumulative / Lap Time farklı cihazların zamanlarıyla; geliş sırasından bağımsız | ✅ testli |
| R15B-04 | Çevrimdışı Start / TP / Finish geçiş dosyası içe aktarma; mükerrer yok, özgün zaman korunur | ✅ testli, `--r15b` |
| R15B-05 | Start gelmeden: Gun var, Mat ve F.Lap boş; Start gelince otomatik hesap | ✅ testli, `--r15b` |
| R15B-06 | Ortak halı: start / finish ayrımı (Min Lap Time zorunlu, ara nokta sırası), tekrar okuma finish değil | ✅ testli |
| R15B-07 | Saat senkronizasyonu takibi: canlı ölçüm, elle doğrulama kaydı, uyarı | ✅ testli (gerçek reader ile ölçülmedi) |
| R15B-08 | Gerçek reader hafıza dosyası biçimiyle deneme | ⏳ gerçek cihaz gerekli |
| R15B-09 | **Kullanıcı:** pencereleri ve içe aktarmayı elle deneme | ⏳ |
| R15B-10 | Sabit Finish (0.7.5): her yarışta var, silinemez, türü değişmez, başka nokta Finish yapılamaz, en sonda | ✅ testli, `--r15b` |
| R15B-11 | Finish satırında kilit + "Ana Makine"; Finish reader'ında bilgisayar alanları yok (IP / bağlantı ayarları kaldı) | ✅ `--r15b` (reader iletişim penceresi elle sınanmadı) |
| R15B-12 | Geçiş dosyası içe aktarma ekranı yalnızca Start / TP reader'ları | ✅ `--r15b` |
| R15B-13 | Ortak Finish reader'ı: 5K / 10K / 21K kendi startlarına göre; aynı halı Start + Finish iki mesafe | ✅ testli |
| R15B-14 | **Kullanıcı:** Finish ve reader ayarlarını elle deneme | ⏳ |
| R15B-15 | Düzeltme (0.7.6): yeni yarış / yeni mesafe yalnızca Finish ile başlar; Start ve TP kendiliğinden oluşmaz | ✅ testli, `--r15b` |
| R15B-16 | Mesafe Düzenle: "Start Ekle" / "TP Ekle"; Start eklenir ve çıkarılır (nokta yarışta kalır) | ✅ `--r15b`, `--r14` (fareyle elle tıklanmadı) |
| R15B-17 | Start yoksa Gun Time resmi start + Finish; Mat Time ve F.Lap boş; Manuel Start halı geçişi sayılmaz | ✅ testli |
| R15B-18 | Mevcut yarışların noktaları / parkurları korunur; değişiklikler kalıcı | ✅ testli |
| R15B-19 | **Kullanıcı:** yeni mesafede Start / TP ekleme ve reader atamayı elle deneme | ⏳ |

## Revizyon 15 — Lap Type, Cumulative ve F.Lap (sürüm 0.7.3)

| No | İş | Durum |
|---|---|---|
| R15-01 | Pencerede Gun Time, Durum, Select Lap Type, başlangıç (Gun / Mat), Min / Max Lap Time, Lap Distance | ✅ `--r15` |
| R15-02 | Cumulative (Gun ya da Mat başlangıcı); varsayılan önceki değerlerle aynı | ✅ testli |
| R15-03 | Lap Time: önceki noktadan geçen süre; eksik geçişte boş (tahmin yok) | ✅ testli |
| R15-04 | F.Lap sütunu (Gun, Mat, F.Lap, ara süreler); start matı → ilk sonraki nokta | ✅ testli |
| R15-05 | Min / Max Lap Time dışındaki etaplar ⚠; ham okuma silinmez, resmi sonuç değişmez | ✅ testli |
| R15-06 | Ayarlar mesafe başına, yarış dosyasında (şema 9), yeniden açılışta korunur | ✅ testli |
| R15-07 | Lap Distance hesaplamada kullanımı | ⏳ yalnızca kaydediliyor |
| R15-08 | Dışa aktarma (Excel / PDF / CSV) Lap Type'a göre | ⏳ yapılmadı (kapsam dışı) |
| R15-09 | **Kullanıcı:** pencereyi elle deneme; referans görsel (iletilmedi) | ⏳ |

## Revizyon 14 — Mesafe Düzenle penceresi (sürüm 0.7.1, kart başına düzenleme 0.7.2)

| No | Görev | Durum |
|---|---|---|
| R14-01 | Düzenle → bağımsız iki bölmeli pencere (solda mesafe listesi / bilgileri, sağda kontrol noktaları) | ✅ |
| R14-02 | Start ve Finish sabit (silinemez, taşınamaz, türü değişmez; Finish en sonda, km = uzunluk) | ✅ testli |
| R14-03 | Ara nokta ekle / sil / yeniden adlandır / km / sırala | ✅ testli |
| R14-04 | Kurallar: aynı ad, negatif km, TP > Finish, Finish = uzunluk, sıra | ✅ testli |
| R14-05 | Kayıttan sonra kart TP'leri, ana tablo km sütunları, Canlı Geçişler | ✅ `--r14` |
| R14-06 | Diğer modüllerin regresyonu (R03, R05, R06, R10, R12, R13, senaryolar) | ✅ |
| R14-07 | **Kullanıcı:** pencereyi fareyle elle deneme; "eski program" örnek görseli (iletilmedi) | ⏳ |
| R14-08 | (0.7.2) Genel Düzenle düğmesi kaldırıldı; her mesafe kartında düzenleme ikonu (Tüm Sporcular'da yok) | ✅ `--r14` |
| R14-09 | (0.7.2) Kart ikonu yalnızca o mesafenin küçük penceresini açar (ad, uzunluk, durum; sağda noktalar) | ✅ `--r14` |
| R14-10 | (0.7.2) Yeni / sil / ata / grup yönetimi başlıktaki Mesafe Yönetimi ikonunda (kullanıcı seçimi) | ✅ `--r12` |

## Revizyon 13 — Kritik veri kalıcılığı hatası (sürüm 0.7.0)

| No | Görev | Durum |
|---|---|---|
| R13-01 | Nedeni bul: veriler diskte (SQLite, her işlemde yazılıyor); açılışta son açık yarış (`LastEventPath`) okunmuyordu | ✅ günlük + yarış dosyaları incelendi |
| R13-02 | Önceki verilerin kurtarılması: `test (5)`…`test (8)` dosyaları eksiksiz, hiçbir dosya silinmedi / değiştirilmedi | ✅ |
| R13-03 | Açılışta son açık yarışın otomatik yüklenmesi; dosya yoksa / açılamazsa yeni veritabanı oluşturmadan bildirme | ✅ |
| R13-04 | Otomatik testler (yarışı kapatıp diskten açınca tüm veriler aynı; son yarış yolu ayarı) | ✅ |
| R13-05 | Uçtan uca test: ayrı süreçler, normal kapanış, zorla kapatma, sürüm geçişi, ham okumalar | ✅ Release EXE |
| R13-06 | **Kullanıcı:** 0.7.0'ı açınca son yarışın (`test (8)`) otomatik geldiğini elle doğrulama | ⏳ |

## Revizyon 12 — Mesafe kartlarının sadeleştirilmesi (sürüm 0.6.9)

Not: Revizyon 11 iletilmedi.

| No | Görev | Durum |
|---|---|---|
| R12-01 | Panelde yalnızca Tüm Sporcular ve mesafe kartları; üstte yalnızca Düzenle; Ekle / Sil / Mesafe-Grup ve genel istatistik bloğu kaldırıldı | ✅ tanılama + ekran görüntüsü |
| R12-02 | Düzenle penceresi: yeni mesafe / grup, parkur düzenleme, silme, sporculara atama (eski "Yarışlar" penceresinin yerine) | ✅ tanılama + ekran görüntüsü |
| R12-03 | Yarış grubu / Kayıtsız / Mesafesi Atanmamış süzgeç altyapısı korunur (kartlar yalnızca gizli) | ✅ tanılama |
| R12-04 | Kart: gösterge, ad, ok, turuncu çizgi, geçen süre (`--:--:--`), alt satırda kayıtlı / start / finish | ✅ tanılama + ekran görüntüsü |
| R12-05 | Bağlantı göstergesi gerçek reader durumundan; simülasyon gri | ✅ testli (yeşil durum yalnızca birim testinde; gerçek reader'la denenmedi) |
| R12-06 | Açılır TP satırları (ince kenarlık, ikon + ad, sayı), noktalar parkur tanımından | ✅ tanılama + ekran görüntüsü |
| R12-07 | TP sayaçları yalnızca geçerli geçiş; tekrar okuma sayılmaz; Finish = geçerli finish | ✅ testli |
| R12-08 | Çevrimdışı ara nokta dosyası içe aktarma | ⬜ programda yok; eklenmedi. Okumalar işlendiğinde sayaçlar güncellenir |
| R12-09 | **Kullanıcı:** fareyle elle deneme, gerçek reader'larla gösterge kontrolü | ⏳ |
| R12-10 | Kart göstergesinin süzmeyi yavaşlatması (R06 tanılaması yakaladı) | ✅ parkur satırları bellekte; süzme 146 / 214 ms |

## Revizyon 10 — Mesafe kartlarında açılır TP / kontrol noktası yapısı (sürüm 0.6.8)

| No | Görev | Durum |
|---|---|---|
| R10-01 | Mesafe kartında aç/kapat oku; açılınca Start / TP / Finish listesi (ad, tür, km, reader ataması / "Atanmadı", geçiş sayısı) | ✅ tanılama + ekran görüntüsü |
| R10-02 | Kartlar kompakt, kapalı başlar; ok kartı seçmez; karta tıklama sporcu tablosunu süzmeye devam eder; diğer kartlar değişmez | ✅ tanılama |
| R10-03 | Mesafe ve Parkur düzenleme ekranı: mesafe adı, nokta ekle / sil / yeniden adlandır, km, sıra, Start / TP / Finish türü | ✅ testli + tanılama |
| R10-04 | Parkur kaydı (şema 8, `course_points`), eski dosyaların yükseltilmesi, silmelerde temizlik | ✅ testli |
| R10-05 | Parkurdan çıkarılan nokta yarıştan silinmez; reader atamaları ve ham okumalar korunur; ortak nokta uyarısı | ✅ testli |
| R10-06 | Parkur tanımı sonuçları değiştirmez (km/sıra değişikliği Gun/Mat'ı etkilemez) | ✅ testli |
| R10-07 | Sonuç hesabının mesafe parkuruna göre yapılması (her mesafe yalnızca kendi noktaları) | ⬜ yapılmadı; istenirse ayrı onayla |
| R10-08 | **Kullanıcı:** fareyle elle deneme; ikinci referans görselin iletilmesi (gelmedi) | ⏳ |

## Revizyon 09 — Gun Time, Mat Time ve tablo görünümü (sürüm 0.6.7)

| No | Görev | Durum |
|---|---|---|
| R09-01 | Gun Time = geçerli finish − resmi start; resmi start ya da finish yoksa boş | ✅ testli |
| R09-02 | Mat Time = geçerli finish matı − sporcunun start matı; start ya da finish yoksa boş (eski "chip = gun, *" kuralı kaldırıldı) | ✅ testli |
| R09-03 | Tekrar mat okumaları tek sonuç; ham zaman ve cihaz çözünürlüğü korunur | ✅ testli |
| R09-04 | Chip Time → Mat Time: ana tablo, sporcu detayı, Canlı Geçişler, Excel/PDF/CSV | ✅ testli |
| R09-05 | Sütun sırası Gun Time, Mat Time, ara geçişler (kayıtlı ayarlar bir kez taşınır) | ✅ testli |
| R09-06 | Excel benzeri tablo görünümü (ana tablo, Canlı Geçişler) | ✅ ekran görüntüsüyle (`docs/ekran-sonuclar.png`, `docs/ekran-canli-gecisler.png`) |
| R09-07 | Yarış grubuna özel resmi start zamanı (veri alanı + Manuel Start ekranı) | ⬜ sonraki adım; şimdilik parkur mesafesinin start zamanı kullanılıyor |
| R09-08 | **Kullanıcı:** fareyle elle deneme (seçili satır rengi, sütun genişliği/kaydırma) ve gerçek reader verisiyle Gun/Mat kontrolü | ⏳ |

## Revizyon 08 (kesin gereksinimler) — Otomatik Tag List kontrolü (sürüm 0.6.6)

| No | Görev | Durum |
|---|---|---|
| R08-07 | TagMap.txt: Num = göğüs no, Tag = Chip ID; ilk satır başlık; tanınmazsa tahmin yok, "desteklenmiyor" | ✅ testli |
| R08-08 | Kaldırılan alanlar (sütun/başlık/ayırıcı seçimleri, kartlar, SHA-256 ve teknik bilgiler) | ✅ |
| R08-09 | Sol tablo yalnızca Göğüs No + Chip ID; sağda üç gösterge | ✅ |
| R08-10 | Tekrar okunan chip → kırmızı uyarı + ayrıntı tablosu, onay kesinlikle kapalı (ekran ve çalışma zamanı) | ✅ testli |
| R08-11 | Arka plan kontrolleri (geçersiz chip, hatalı/çakışan göğüs no, okunamayan kayıt, boş dosya) onayı engeller | ✅ testli |
| R08-12 | Düzeltilmiş dosyayı aynı pencereden yeniden yükleme | ✅ testli (`--r03`, `--r05`) |
| R08-13 | **Kullanıcı:** gerçek TagMap.txt ile deneme (ayırıcı ve başlıkların gerçekten "Num"/"Tag" olduğunu doğrulamak) | ⏳ |

## Revizyon 08 — Tag List Veri Kontrolü ekranının sadeleştirilmesi (sürüm 0.6.5)

| No | Görev | Durum |
|---|---|---|
| R08-01 | Satır sütunu, chip/göğüs no sütun seçimleri, iki çakışma kartı kaldırıldı (başlık kutusu ve ayırıcı seçimi de) | ✅ |
| R08-02 | Dosya yapısının içerikten otomatik algılanması; bulunamazsa tahmin yok, onay kapalı, hata kaydı | ✅ testli |
| R08-03 | Sade önizleme (yalnızca veri sütunları) | ✅ |
| R08-04 | Dört ana kart; tekrar okuma vurgulu; geçersiz/boş ikinci seviye uyarı | ✅ |
| R08-05 | Onay: temizse ek soru yok; tekrar varsa ayrıntı tablosu + onaylanabilir | ✅ testli (--r05, --r06) |
| R08-06 | **Kullanıcı:** gerçek Tag List dosyamızla deneme (algılanan yapının doğru olduğunu görmek) | ⏳ — gerçek dosya henüz görülmedi (R01-06) |

## Revizyon 06 ek — Veri modeli: parkur mesafesi, yarış grubu, yaş kategorisi (sürüm 0.6.4)

| No | Görev | Durum |
|---|---|---|
| R06-09 | Sporcuda üç bağımsız alan: Course Distance (races, `race_id`), Race Group (`race_groups`, `group_id`), Age Category (metin) | ✅ testli |
| R06-10 | Şema 7 yükseltmesi: 0.6.3'teki "yarış grubu" türlü mesafeler gruba dönüşür; bu sporcuların parkur mesafesi boş kalır (tahmin edilmez); sporcu, chip, ham okuma, sonuç korunur | ✅ testli |
| R06-11 | İçe Aktar: parkur mesafesi ve yarış grubu ayrı sütunlardan eşleştirilir; boş değer tahmin edilmez; yeni ad yalnızca listede varsa oluşturulur | ✅ testli |
| R06-12 | Yarış grubu ekle / yeniden adlandır / sil (sporcu ve parkur mesafesi korunur); toplu grup atama; sol panelde grup kartları, ana tabloda GRUP sütunu | ✅ testli |
| R06-13 | Sporcu düzenleme penceresinde YARIŞ GRUBU; kaydetmede doğum tarihi artık silinmiyor | ✅ testli |
| R06-14 | Grupların başlangıç saati, parkur tanımı, reader ataması | ⛔ bilinçli olarak yapılmadı (sonraki faz, onay bekliyor) |
| R06-15 | Excel/PDF dışa aktarma ve Canlı Geçişler'de grup sütunu | ⏳ henüz yok (talep edilirse) |
| R06-16 | **Kullanıcı:** gerçek listeyle (ayrı mesafe ve grup sütunları) elle deneme | ⏳ |
## Revizyon 05 — Tag List ve başlangıç listesi entegrasyonu, sürüm 0.6.2

| No | Görev | Durum |
|---|---|---|
| R05-01 | Tag List onayı: göğüs no başına bir "Kayıtsız" satır, küçükten büyüğe; numara uydurulmaz/tahmin edilmez; mevcut numara korunur | ✅ testli (25.000 ve 100.000) |
| R05-02 | Chip ID ana tablo ve Koşu Listesi'nden gizlendi; veritabanı, Ham Chip Verileri ve hata kayıtlarında duruyor | ✅ |
| R05-03 | İçe Aktar: göğüs numarasıyla mevcut Kayıtsız satırı güncelleme; yeni satır yok; Chip ID ve ham geçişler korunur | ✅ testli |
| R05-04 | İçe aktarma raporu (Tag List kaydı, içe aktarılan, eşleşen, Kayıtsız kalan, Tag List'te olmayan, tekrarlanan/çakışan); tekrar yüklemede mükerrer yok | ✅ testli |
| R05-05 | Canlı Geçişler: Kayıtsız geçişi göğüs no ile; içe aktarma sonrası eski geçişlerin bağlanması; otomatik yenileme | ✅ testli |
| R05-06 | Canlı Geçişler 25.000 satırda ~10 sn donma; Tag List penceresi analizinin arka plana alınması | ✅ düzeltildi |
| R05-07 | **Kullanıcı:** gerçek Tag List ve gerçek başlangıç listesiyle elle deneme | ⏳ |
| R05-08 | Kayıt sonrası ana tablo ve açık Koşu Listesi'nin bir kez yenilenmesi ~0,2–0,6 sn | ⬜ mevcut davranış, kapsam dışı |

## Revizyon 04 — Veri → İçe Aktar / Dışa Aktar donma hatası, sürüm 0.6.1

| No | Görev | Durum |
|---|---|---|
| R04-01 | Kök nedeni ölçümle bulmak (komut bağlama, UI thread, dialog owner, kilitler, async kullanımı) | ✅ 3 neden: genel bekleme imleci, UI thread'de ağır iş, toplu kayıtta kilit bekleyen zamanlayıcılar |
| R04-02 | İçe Aktar: dosya seçilmeden iş yok; arka planda okuma/eşleştirme; % ilerleme; iptal; sonunda eşleştirme raporu | ✅ testli (25.000 ve 100.000 satır) |
| R04-03 | Dışa Aktar: biçim → kapsam → kayıt yeri → onaydan sonra arka planda üretim; % ilerleme; başarı/hata bildirimi | ✅ testli (Excel ve PDF, 100.300 sporcu) |
| R04-04 | İptal/hatada yarım dosya kalmaması; eski dosyanın korunması; boş/bozuk Excel; ayrıntılı hata kaydı | ✅ testli |
| R04-05 | İşlem sırasında reader verisinin kaybolmaması; ham okumaların değişmemesi | ✅ testli |
| R04-06 | **Kullanıcı:** kendi bilgisayarında İçe/Dışa Aktar'ı elle denemek | ⏳ |
| R04-07 | 100.000 sporcu eklendikten sonra ana tablonun bir kez yeniden yüklenmesi ~0,5 sn sürüyor (yarış açılışındaki mevcut davranış) | ⬜ bu revizyonun kapsamı dışında bırakıldı |
## Revizyon 03 — Tag List, sporcu eşleştirme ve veri yönetimi, sürüm 0.6.0

| No | Görev | Durum |
|---|---|---|
| R03-01 | Tag List yüklenince otomatik veri kontrolü: toplam kayıt, benzersiz, tekrar okutulan, fazladan okuma, geçersiz, boş; chip → farklı göğüs no; göğüs no → farklı chip; tekrar tablosu | ✅ testli |
| R03-02 | Biçim tahmin edilmez: sütun, başlık satırı ve ayırıcı kullanıcı seçer; .txt/.csv/.xlsx | ✅ gerçek Tag List dosyası henüz görülmedi (R01-06) |
| R03-03 | Onayla koşu listesi: tekrarlar bir kez; çakışmalar otomatik düzeltilmez; sporcu bilgisi uydurulmaz; özgün dosya ve ham kayıtlar değişmez; geçiş sayılmaz | ✅ testli |
| R03-04 | Koşu listesi ana ekranda ve Canlı Geçişler penceresinde (Koşu Listesi / Canlı Geçişler / Bilinmeyen Chipler sekmeleri) | ✅ |
| R03-05 | Veri menüsü: İçe Aktar / Dışa Aktar | ✅ |
| R03-06 | İçe Aktar: Excel sporcu listesi, sütun eşleştirme, önizleme, eksik/hatalı rapor, baştaki sıfırlar korunur | ✅ testli |
| R03-07 | Göğüs numarasıyla eşleştirme; satır sırası kullanılmaz; sonuç penceresi (8 sayı); sorunlu kayıtlar düzenlenebilir; ek eşleştirme listesi; yerel veritabanına kayıt | ✅ testli |
| R03-08 | Canlı kullanımda chip → sporcu; bilinmeyen chip ayrı; eşleştirme düzeltilince ham okumalar yeniden değerlendirilir | ✅ testli |
| R03-09 | Dışa Aktar: biçim → kapsam → sayı önizlemesi → dosya adı/klasör; gerçek .xlsx; PDF A4 dikey/yatay, logo, sayfa numarası, Türkçe karakter | ✅ testli; PDF Windows PDF motorunda açılıp görüntülendi |
| R03-10 | **Kullanıcı:** gerçek Tag List ve sporcu Excel'iyle elle denemek | ⏳ |
| R03-11 | Excel'in eski .xls biçimi | ⬜ desteklenmiyor; dosya .xlsx olarak kaydedilmeli (açık mesaj verilir) |

## Revizyon 02 — Ana ekran ve bağımsız operasyon pencereleri, sürüm 0.5.0

| No | Görev | Durum |
|---|---|---|
| R02-01 | Sol menüden Yarışlar, Sporcular, Sonuçlar kaldırıldı (işlevler duruyor); sıra: Ana Ekran, Reader Yönetimi, Canlı Geçişler, Veri Yönetimi, Raporlar, Ayarlar, Hakkında | ✅ |
| R02-02 | Reader Yönetimi bağımsız pencere; 20 reader; istenen tüm sütunlar | ✅ |
| R02-03 | Kontrol noktalarını kullanıcı tanımlar (ekle / düzenle / sil / sırala; START, KONTROL, FINISH türü) | ✅ |
| R02-04 | Bilgisayar ve reader durumu ayrı; Online yeşil, Offline kırmızı, Bağlanıyor sarı, yapılandırılmadı gri; doğrulanmamış bağlantı Online gösterilmez | ✅ uzak bilgisayar Agent olmadan "Doğrulanamıyor" (gri) |
| R02-05 | Satır ikonları: uzak masaüstü (pasif), dashboard, ayarlar; üstte Genel Dashboard | ✅ |
| R02-06 | Reader dashboard: kimlik, IP, bilgisayar, km, durum, son okumalar, toplam, olay kaydı | ✅ reader saati ve anten/mat durumu "doğrulanmadı" |
| R02-07 | Canlı Geçişler bağımsız pencere; filtreler; istenen sütunlar; finish anında sıralamayla, en yeni üstte, vurgulu | ✅ |
| R02-08 | Tekrar eden ham okumalar yeni finish üretmez; geçerli finish yoksa FINISHED yok; start yoksa onaylı kural (chip = gun, "*") | ✅ testli |
| R02-09 | Uzak masaüstü altyapısı (Timing Agent + güvenli tünel) | ⬜ sonraki faz; RDP internete açılmayacak |
| R02-10 | Reader saati / anten durumu: resmi dokümanda doğrulanmış komutla, cihazda test edildikten sonra | ⬜ fiziksel teste bağlı |
| R02-11 | Start okuması olmayan sporcuda chip time kuralı (S16) | ✅ 2026-12-03 kullanıcı kararı: eski kural kalır (chip = gun, "*"); Canlı Geçişler de buna uyar (0.5.1). **Revizyon 09 (0.6.7) ile değişti:** start matı yoksa Mat Time boş |

## Revizyon 01 — Yeni Yarış oluşturma, sürüm 0.4.1

| No | Görev | Durum |
|---|---|---|
| R01-01 | Yeni Yarış: yalnızca yarış adı + Tag List dosyası; Yarış Oluştur / Vazgeç | ✅ |
| R01-02 | Yarış türü, örnek sporcu, ilk reader seçeneklerini kaldırmak | ✅ |
| R01-03 | Simülasyonu ayrı test modülüne almak | ✅ Ctrl+Shift+T |
| R01-04 | Tag List: özgün dosyayı korumak, bayt bayt saklamak, yarışla ilişkilendirmek | ✅ |
| R01-05 | Yinelenen ve okunamayan kayıtları tespit, toplamı göstermek | ✅ satır bazında (biçim bilinmediği için) |
| R01-06 | **Kullanıcı:** örnek Tag List dosyasını paylaşmak (biçim, sütunlar, başlık satırı var mı, chip sütunu hangisi) | ⏳ |
| R01-07 | Örnek dosyaya göre içe aktarmayı kesinleştirmek: chip sütununu çözümlemek, chip biçimi denetimi, chip'leri sporcularla ilişkilendirmek | 🔄 0.6.0'da kullanıcının sütun seçtiği esnek içe aktarma var (R03); gerçek dosyayla doğrulama R01-06'ya bağlı |
| R01-08 | Test modülüne menüden erişim (şu an yalnızca Ctrl+Shift+T) | ⬜ kullanıcı tercihine bağlı |
| R01-09 | Yarış kurulumunun sonraki adımları | ⏳ kullanıcı ekran görüntüleriyle anlatacak |

## Faz 2d — Onaylı tasarım sistemi ve yeni ana pencere, sürüm 0.4.0

### Tamamlanan (çalışır)

| İstek | Durum |
|---|---|
| Tasarım kimliği, palet, Segoe UI, merkezi kaynak sözlükleri | ✅ `Theme.cs` + `Styles.xaml`; belgesi `DESIGN_SYSTEM.md` |
| Sol dikey navigasyon (10 öğe, daraltılabilir, aktif turuncu) | ✅ |
| Üst operasyon menüsü (10 düğme, bilinmeyen chip sayısı, kritik işlemlerde onay) | ✅ |
| Yarış kartları (ad, durum, kayıtlı, start, finish, start saati, geçen süre), ekleme, tıklayınca süzme, turuncu seçim, alt istatistik | ✅ |
| Beş sekme | ✅ Canlı Geçişler, Sonuçlar, Sporcu Detayı, Ham Chip Verileri, Log Kayıtları |
| Tablo sütunları (seçim kutusu … durum), ara noktalar dinamik | ✅ |
| Durum renkleri | ✅ |
| Arama, yarış/kategori/cinsiyet/ülke/durum süzgeci, çoklu seçim, sıralama, genişlik, gizleme, yer değiştirme | ✅ |
| Excel ve CSV dışa aktarma | ✅ |
| Çift tık → sporcu detayı; sağ tık menüsü | ✅ |
| Satır sanallaştırma | ✅ |
| Tablo tercihlerinin kalıcılığı | ✅ genişlik, sıra, gizli sütunlar, sıralama |
| Sağ panel: Sistem Durumu, Reader Yönetimi, Son Chip Geçişleri, Sistem Uyarıları; gizlenebilir | ✅ |
| Reader detay ekranı (tüm alanlar) | ✅ saat farkı "doğrulanmadı" olarak |
| İlk fiziksel reader (IPICO Elite, 172.29.7.7) | ✅ yeni gerçek yarışta isteğe bağlı |
| Alt durum çubuğu (10 bilgi) | ✅ |
| Ayarlar ekranı tasarım sistemine dahil | ✅ (paleti ve stilleri otomatik alır) |
| MVVM, veri bağlama, DI, asenkron işleme, katman ayrımı | ✅ DI yalnızca kompozisyon kökünde (bkz. ARCHITECTURE.md) |
| Simülasyon: örnek yarışlar, sentetik sporcular, 20 sanal reader, start/ara/finish geçişleri, canlı akış, kesinti, bilinmeyen chip, gun/chip doğrulama | ✅ |

### Henüz çalışmayan / sınırlı

| No | Konu | Durum |
|---|---|---|
| F2d-01 | **Kullanıcı:** onaylı tasarım görselini yeniden göndermek (dört mesajdır ulaşmıyor) | ⏳ |
| F2d-02 | Web servisleri, merkezi sunucu, Web Admin, SMS, e-posta, dijital ekran | ⬜ pasif / "geliştirilmedi" |
| F2d-03 | Reader saat farkı göstergesi | ⬜ cihazda saat okuma komutu doğrulanınca |
| F2d-04 | Basılı / PDF raporlar, ödül listeleri | PDF sonuç listesi ✅ (0.6.0); ödül listesi ve sertifika ⬜ |
| F2d-05 | Tablonun canlı yeniden sıralanması | ⬜ Yenile ile |
| F2d-06 | Navigasyondaki Sporcular / Sonuçlar ayrı sayfa değil; aynı tablonun farklı süzgeç ve sıralamasıdır | Bilinçli; istenirse ayrı sayfa yapılır |
| F2d-07 | Kontrol noktası adına göre sabit sütunlar (5K…40K) yalnızca simülasyon örneğinde var; gerçek yarışta kullanıcının tanımladığı noktalar sütun olur | Bilinçli (dinamik) |

## Faz 2c — Ayarlar modülü, sürüm 0.3.0

| Kategori | Çalışan ayarlar | Pasif (geliştirme aşamasında) |
|---|---|---|
| Genel | Ana veri klasörü, dil, canlı liste sayısı, tag cooldown (genel varsayılan + yarış + mesafe + kontrol noktası), iş parçacığı, salt okunur, katı yükleme, otomatik temizleme, cinsiyet sütunu, logo | Web servisleri; kontrol noktası adlarının üzerine yazma. "Sporcuları otomatik kaydet" her zaman açık, kapatılamaz |
| Zaman biçimi | 12/24 saat, tarih, saniye kesri, gun/chip/tur biçimleri, saat dilimi | Reader saat farkı göstergesi; zaman senkronizasyonu |
| Görüntü | Tema (yeniden başlatınca), ölçek, satır yüksekliği, sütunlar, panel genişlikleri, durum renkleri, tam ekran, pencere konumu | — |
| Reader | Varsayılanlar; reader başına ad, IP, port, cihaz kimliği, kontrol noktası, akış türü, otomatik yeniden bağlantı, zaman aşımı; bağlantı testi | Receiver/halı tanımlama; buzzer; reader saat kontrolü |
| Lisans | Şirket adı; sürüm, build, kurulum kimliği (bilgi) | — (harici lisans doğrulaması yok) |
| Dijital ekran | — | Tümü |
| SMS gateway | — | Tümü |
| Merkezi sunucu | Agent ID gösterimi | Tümü |
| E-posta | — | Tümü |
| Mesaj şablonları | Üç şablon: düzenleme, kaydetme, önizleme, alan denetimi | Gönderim; SMS/e-posta şablon seçimi |
| Veritabanı ve yedekleme | Disk durumu, otomatik yedekleme, sıklık, klasör, saklanacak sayı, şimdi yedekle, ham veri arşivi, geri yükleme | — |

Kurallar ve nasıl karşılandıkları:

| Kural | Durum |
|---|---|
| Ayarlar kapat-aç sonrası korunur | ✅ `ayarlar.json` (geçici dosyaya yazıp değiştirerek), yarış dosyası, reader kaydı |
| Kaydet / Uygula / İptal / Varsayılana Dön | ✅ taslak üzerinde çalışır; İptal hiçbir şeyi değiştirmez |
| Genel ve yarışa özel ayarlar ayrı | ✅ genel → `ayarlar.json`; yarışa özel (cooldown) → yarış dosyası |
| Reader bazlı ayarlar ayrı | ✅ yarış dosyasında reader başına |
| Hatalı IP, port, sayı engellenir | ✅ sayı kutularına rakam dışı giriş yapılamaz; aralık ve adres denetimi; hata olan kategori açılır |
| Parola ve API anahtarı açık metin saklanmaz | ✅ bu sürümde hiçbir parola/anahtar saklanmıyor (ilgili modüller pasif); test ile denetleniyor. Modüller eklenince Windows veri koruması (DPAPI) kullanılacak |
| Kritik değişiklikler loglanır | ✅ "AYAR DEĞİŞTİ" kayıtları (klasör, cooldown, iş parçacığı, salt okunur, katı yükleme, yedekleme, tema) |
| Etkin yarışta riskli değişiklik engellenir | ✅ reader bağlıyken cooldown, salt okunur mod ve geri yükleme engellenir |
| Geliştirilmeyen servisler pasif | ✅ soluk, kullanılamaz, "geliştirme aşamasında" etiketli |
| Yalnız görsel değil, çalışır | ✅ 138 otomatik test + pencere öz sınaması (TEST_REPORT T-011) |

Açık kalanlar:

| No | Görev | Durum |
|---|---|---|
| F2c-01 | **Kullanıcı:** referans Settings ekran görüntüsünü yeniden göndermek | ⏳ ulaşmadı |
| F2c-02 | **Kullanıcı:** "Overwrite Checkpoint Names" ve "Auto Save Contestants"ın referans yazılımdaki davranışını tarif etmek | ⏳ |
| F2c-03 | Temanın yeniden başlatmadan değişmesi | ⬜ |
| F2c-04 | Ana veri klasörü değişince mevcut dosyaları taşıma seçeneği | ⬜ |
| F2c-05 | Ana pencere için monitör seçme listesi (şu an: pencere bırakıldığı ekranda açılır) | ⬜ |

## Faz 2b — Yarış yönetim ekranı ve altyapısı, sürüm 0.2.0

Kullanıcı talebi (2026-12-02): mevcut timing yazılımını işlev ve düzen açısından referans alan, büyük maraton ölçeğinde çalışan ana ekran.

| No | Görev | Durum |
|---|---|---|
| F2b-01 | Yarış modeli ve sonuç motoru | ✅ |
| F2b-02 | Yarış veritabanı (yarış başına tek dosya) | ✅ |
| F2b-03 | Çoklu reader çalışma katmanı ve veri hattı | ✅ |
| F2b-04 | Yarış simülasyonu (örnek sporcular, sahte reader'lar, geçişler) | ✅ |
| F2b-05 | Üst menü: 10 işlev | ✅ (Web Servisleri dürüstçe "geliştirilmedi" der) |
| F2b-06 | Sol panel: mesafeler, sayılar, start saati, durum, canlı süre; ekle/düzenle/sil | ✅ |
| F2b-07 | Sporcu tablosu: 16 sütun + ara noktalar; arama, sıralama, süzme, sütun gizleme/genişletme; çift tık ayrıntı | ✅ |
| F2b-08 | Sağ panel: reader'lar, canlı okumalar, son geçiş, bilinmeyen chip, uyarılar; gizlenebilir | ✅ (display ve web servisi satırları "geliştirilmedi") |
| F2b-09 | Alt durum çubuğu: 9 gösterge | ✅ |
| F2b-10 | Görsel tasarım: antrasit/turuncu, kompakt tablo, yeniden boyutlanan paneller | ✅ |
| F2b-11 | Türkçe/İngilizce altyapı | ✅ |
| F2b-12 | Yük testleri: 100.000 sporcu, 10 milyon okuma, 20 reader | ✅ (TEST_REPORT T-006, T-007, T-008) |
| F2b-13 | Çökme sonrası kurtarma | ✅ (benzetimle; gerçek güç kesintisi denenmedi) |
| F2b-14 | **Kullanıcı:** referans yazılımın ekran görüntülerini yeniden göndermek | ⏳ ulaşmadı |
| F2b-15 | **Kullanıcı:** EXE'yi elle denemek; düzen ve iş akışı hakkında geri bildirim | ⏳ |
| F2b-16 | Tablonun canlı yeniden sıralanması (yoğun akışta performansı koruyarak) | ⬜ |
| F2b-17 | Zaman noktası düzenleme/silme, manuel zaman iptali ekranları | ⬜ |
| F2b-18 | Excel (.xlsx) dışa aktarma | ⬜ |
| F2b-19 | Start/finish aynı halıda parkur desteği; chip time'a göre sıralama seçeneği | ⬜ kullanıcının yarış kurallarına bağlı |

### Sonuç hesabı kuralları — **kullanıcı tarafından onaylandı (2026-12-02)**

Motor şu kurallarla çalışıyor. Değişiklik gerekirse önce kullanıcı onayı alınır ve ilgili testler güncellenir:

1. Aynı noktada birbirine tag cooldown süresinden (varsayılan **60 saniye**; ilk onayda 30 idi, kullanıcı talebiyle 2026-12-02'de 60 yapıldı) yakın okumalar **tek geçiş** sayılır. Yarışa, mesafeye ve kontrol noktasına göre Ayarlar'dan değişir.
2. Chip start = start noktasındaki geçişin **son** görülme zamanı (IPICO önerisi).
3. Finish = finish noktasındaki geçişin **ilk** görülme zamanı.
4. Gun time = finish − start saati. Chip time = finish − chip start; start okuması yoksa gun time'a eşit alınır ve `*` ile işaretlenir. **Revizyon 09 (0.6.7) ile değişti:** adı Mat Time; start matı okuması yoksa Mat Time boş (eşitlenmez, `*` yok); resmi start yoksa Gun Time da boş.
5. Sıralama gun time'a göre; eşitlikte chip time (0.6.7: Mat Time; boş olan sona), sonra göğüs numarası.
6. Kategori = mesafe + cinsiyet + yaş kategorisi.
7. DNS/DNF/DSQ elle verilir ve sıralamadan çıkarır; ham okumalar ve süreler silinmez.
8. Start saatinden önceki finish ve ara nokta okumaları sayılmaz.

## Faz 2 — Windows masaüstü uygulaması, sürüm 0.1.0 (yerini 0.2.0 aldı)

| No | Görev | Durum |
|---|---|---|
| F2-01 | .NET 10 SDK kurulumu | ✅ |
| F2-02 | Çözüm iskeleti, modüler proje yapısı | ✅ |
| F2-03 | Protokol modülü: satır çözümleme, LRC, FS/LS | ✅ |
| F2-04 | Reader modülü: salt okuyan TCP bağlantı, otomatik yeniden bağlanma | ✅ |
| F2-05 | Simülatör modülü | ✅ |
| F2-06 | Yerel kayıt (SQLite), CSV, olay/hata kaydı, ayarlar | ✅ |
| F2-07 | Koyu temalı Türkçe arayüz: bağlantı, durum, canlı okumalar, ham terminal, kayıtlar | ✅ |
| F2-08 | Otomatik testler (68 test) | ✅ |
| F2-09 | Bağımsız x64 EXE ve derleme betiği | ✅ |
| F2-10 | EXE'nin simülasyonla doğrulanması | ✅ |
| F2-11 | **Kullanıcı:** EXE'yi simülasyon modunda elle denemek, arayüz hakkında geri bildirim | ⏳ |
| F2-12 | **Kullanıcı:** EXE ile gerçek reader'a bağlanmak (reader ile aynı ağdaki bilgisayardan) | ⏳ |
| F2-13 | Gerçek veriden gelen ham satırlara göre çözümleyiciyi doğrulamak/düzeltmek | ⬜ F2-12'ye bağlı |

### Faz 2 kabul kriterleri

| # | Kriter | Durum |
|---|---|---|
| 1 | Çözüm 0 hata ile derlenir | ✅ |
| 2 | Tüm otomatik testler geçer | ✅ 68/68 |
| 3 | Tek dosya x64 EXE, .NET kurulu olmadan açılır | ✅ (bu bilgisayarda) |
| 4 | Simülasyonda okumalar ekranda görünür, diske yazılır, CSV'ye aktarılır | ✅ |
| 5 | Simülasyon verisi gerçek veri deposuna yazılamaz | ✅ (test + çalıştırma) |
| 6 | Uygulama reader'a hiçbir bayt göndermez | ✅ (test) |
| 7 | Kullanıcı EXE'yi kendi bilgisayarında açıp simülasyonu çalıştırabilir | ⏳ |
| 8 | Gerçek reader'dan en az 200 satır alınır; tamamı çözülür ve LRC'si doğrudur | ⏳ |
| 9 | Kablo çekilip takıldığında uygulama kendiliğinden yeniden bağlanır | ⏳ |
| 10 | Bilinen bir chip'in numarası ekrandaki Chip ID ile eşleşir | ⏳ |

7–10 sağlanmadan Faz 2 "tamamlandı" sayılmaz.

### Sürüm 0.1.0'da bilinçli olarak olmayanlar

Reader'a komut gönderme (saat okuma/ayarlama, işaretçi, replay) · sunucu bağlantısı · çoklu reader · Excel (.xlsx) · yarış yönetimi · kullanıcı girişi · kaçan veriyi reader dosyalarından kurtarma.

## Faz 1 — Donanım ve protokol analizi

### Masa başı kısmı

| No | Görev | Durum |
|---|---|---|
| F1-01 | Resmi IPICO protokol dokümanlarını bulmak ve okumak | ✅ |
| F1-02 | İki resmi PDF'i `docs/vendor/` klasörüne indirip saklamak (kullanıcı indirir) | ⏳ |
| F1-03 | Port, kayıt biçimi, LRC ve komutları HARDWARE_PROTOCOL.md'ye işlemek | ✅ |
| F1-04 | Dokümandaki örneklerle LRC kuralını yeniden hesaplayarak doğrulamak (6 örnek) | ✅ |
| F1-05 | Genel mimari, risk ve plan önerisi | ✅ (onay bekliyor) |
| F1-06 | Komut izin listesi / yasak listesi taslağı | ✅ (onay bekliyor) |
| F1-07 | Açık soruların kullanıcıya iletilmesi | ⏳ |

### Saha kısmı (her adım ayrı kullanıcı onayı ister; yalnızca dinleme ve salt okunur sorgu)

| No | Görev | Durum |
|---|---|---|
| F1-10 | Test PC'sinin ağ ayarını kaydetmek | ✅ Ethernet `10.2.42.68/24` |
| F1-11 | `172.29.7.7` ping testi | ✅ yapıldı — **yanıt yok** (PC reader'ın ağında değil) |
| F1-11b | Reader'a ağ erişimini sağlamak (kablo/ağ ayarı — kullanıcıyla birlikte, onayla) | ⏳ S3 yanıtını bekliyor |
| F1-12 | Port erişilebilirlik kontrolü: 9999, 10000, 10200, 10201, 21 ve Webmin | ⬜ |
| F1-13 | Webmin'den firmware/OS sürümü, seri no, FS/LS zaman aşımı değerini elle okumak | ⬜ |
| F1-14 | Port 10000'i komut göndermeden dinlemek; en az 10 farklı test chip'i ile en az 200 satır yakalamak | ⬜ |
| F1-15 | Port 10200'ü komut göndermeden dinlemek; FS ve LS kayıtlarını yakalamak | ⬜ |
| F1-16 | Yakalanan tüm satırlarda biçim ve LRC denetimi | ⬜ |
| F1-17 | İki halıdan ayrı geçişlerle receiver alanının eşlenmesi | ⬜ |
| F1-18 | Onay verilirse 9999 portunda yalnızca `help` ve `getdate` | ⬜ |
| F1-19 | Sonuçları HARDWARE_PROTOCOL.md ve TEST_REPORT.md'ye işlemek | ⬜ |

### Faz 1 kabul kriterleri

Faz 1, aşağıdakilerin **tamamı** sağlandığında kapanır ve Faz 2 için onay istenir:

1. Resmi doküman kaynakları kayıt altında ve PDF'ler proje klasöründe.
2. Test reader'ının firmware sürümü, donanım/seri bilgisi ve model adı PROJECT_CONTEXT.md'de yazılı.
3. Hangi TCP portlarının açık olduğu ölçülmüş ve belgelenmiş.
4. Port 10000'den en az 200 gerçek satır yakalanmış; satırların **%100'ü** belgelenen biçime uyuyor ve LRC'si doğru çıkıyor. Uymayan tek satır varsa nedeni açıklanmış.
5. Port 10200'den FS ve LS kayıtlarının her ikisi de yakalanmış; ek biçimi doğrulanmış.
6. Bilinen bir chip'in üzerindeki numara ile akıştaki Tag ID eşleştirilmiş.
7. Reader saati ile PC saati arasındaki fark ölçülmüş (yalnızca okuma ile).
8. HARDWARE_PROTOCOL.md'deki her madde etiketlenmiş; Faz 2 için gerekli maddeler **[SAHADA DOĞRULANDI]** durumunda.
9. Reader'a hiçbir ayar değiştiren komut gönderilmemiş; gönderilen her şey TEST_REPORT.md'de listeli.
10. Komut izin/yasak listesi kullanıcı tarafından onaylanmış.
11. Açık sorulardan "Faz 2 için zorunlu" işaretli olanlar yanıtlanmış.
12. Mimari ve teknoloji önerisi kullanıcı tarafından onaylanmış ya da düzeltilmiş.

Faz 1'de **yapılmayacaklar**: üretim kodu, saat ayarlama, herhangi bir konfigürasyon değişikliği, `replay_start`, FTP'ye yazma.

## Sonraki fazlar (özet plan)

> 2026-12-03'ten itibaren geliştirme sırası en üstteki 13 aşamalı plana göredir. Aşağıdaki faz 3–4 işleri 7. aşamanın (gerçek donanım testleri), faz 5–10 işleri 13. aşamanın (merkezi sunucu ve uzaktan yönetim) ayrıntısı olarak saklanır; faz 9'daki yarış yönetimi işleri masaüstü uygulamasında 2–12. aşamalarda ele alınır.

| Faz | Teslim edilecek | Kabulün özü |
|---|---|---|
| 2 | Timing Control Center masaüstü uygulaması v0.1 (yukarıdaki Faz 2 bölümü) | Simülasyon kısmı ✅; gerçek reader kısmı kullanıcı testini bekliyor |
| 3 | Chip doğrulama: bilinen chip listesiyle karşılaştırma, kaçırma oranı, iki halı analizi, FS/LS karşılaştırması | Bilinen N geçişin tamamı kayıtlarda; zamanlar referansla tutarlı |
| 4 | Kontrol fonksiyonları: saat okuma, saat ayarlama, işaretçi; destek varsa başlat/durdur ve buzzer | Her komut için önce/sonra kanıtı; desteklenmeyenler arayüzde "desteklenmiyor" |
| 5 | Timing Agent: servis, SQLite, yeniden bağlanma, boşluk kurtarma | Kablo çekme ve elektrik kesme testlerinde sıfır kayıp |
| 6 | Timing Server (**yerelde**, Docker Compose): agent kimlik kaydı, onaylı veri kabulü, komut kanalı, denetim kaydı, yedekleme | İnternet kes/aç testinde sıfır kayıp, sıfır tekrar; yedekten geri yükleme denenmiş |
| 7 | Timing Web Admin: giriş ve roller, canlı cihaz paneli (Agent/Reader ayrı), IP ve saat durumu, canlı geçişler, tekli/toplu komut, cihaz logları, kullanıcı yönetimi, ayarlar, yedekleme ekranı | 20 simüle agent ile bilgisayar, tablet ve telefonda akıcı çalışma |
| 8 | 20 cihaz entegrasyonu: cihaz envanteri, agent kurulum paketi | 20 gerçek reader aynı anda panelde |
| 9 | Yarış yönetimi (Web Admin içinde): yarış, Start/Finish/Checkpoint, sporcu-chip, sonuç, CSV/Excel | Örnek yarışın sonuçları elle hesapla aynı |
| 10 | **VPS'e taşıma** (kullanıcı onayı ve satın alma bu fazda), saha testi, kurulum paketleri, kılavuz | VPS'te TLS ile çalışır; gerçek etkinlikte gölge çalışma başarılı |

Not: VPS'e taşıma, kullanıcı isterse Faz 8 öncesine çekilebilir (farklı lokasyonlardaki gerçek cihazları bağlamak için gerekir). Web Admin geliştirmesi Faz 7'den önce başlamaz.

## Teknik riskler

| No | Risk | Etki | Önlem |
|---|---|---|---|
| R1 | Resmi dokümanlar 2007–2008 tarihli; bizim firmware farklı davranabilir | Yüksek | Hiçbir bilgi sahada doğrulanmadan kesin sayılmaz; Faz 1 saha adımı |
| R2 | 20 cihaz aynı model/firmware olmayabilir (Elite, Lite, Super Elite karışık) | Yüksek | Faz 8 öncesi envanter; protokol katmanı sürüm farkına göre ayarlanabilir |
| R3 | Başlat/durdur ve buzzer için belgelenmiş Elite komutu yok | Orta | Uydurulmayacak; destek kanıtlanırsa eklenecek, yoksa arayüzde "desteklenmiyor" |
| R4 | Canlı akışta teslim onayı yok; bağlantı koparsa o andaki satırlar kaçar | Yüksek | Reader içi kayıt dosyaları + `replay_start` ile boşluk kurtarma (Faz 5) |
| R5 | "Sessiz kopma": bağlantı açık görünür ama veri gelmez | Yüksek | Gözcü zamanlayıcı, keepalive, saat kayıtlarının izlenmesi |
| R6 | Reader saati kayar; `setdate` yalnızca 1 sn çözünürlüklü | Yüksek | Fark sürekli ölçülür ve kaydedilir; yarış sırasında saat **ayarlanmaz**; hedef doğruluk Faz 4'te belirlenir |
| R7 | Kayıtta yüzyıl ve saat dilimi yok; yüzde bir alanı hex | Orta | Ayrıştırıcı testleri; yaz/kış saati ve gece yarısı geçişi senaryoları |
| R8 | `clear_history` gibi geri alınamaz komutlar mevcut | Çok yüksek | Kodda hiç yer almaz; komut katmanı izin listeli |
| R9 | Saha interneti zayıf/kesintili (mobil veri) | Yüksek | Önce diske yaz; onaylı, kaldığı yerden devam eden aktarım |
| R10 | Tekrar önleme yanlışlıkla gerçek geçişleri siler | Çok yüksek | Tekrar kontrolü yalnızca aktarım kimliğiyle; chip/zaman bazlı silme yok |
| R11 | Saha PC'si uykuya geçer, güncelleme için yeniden başlar, saati yanlıştır | Orta | Servis olarak çalışma, kurulum denetim listesi, PC saat alarmı |
| R12 | Uzaktan komut kanalı kötüye kullanılır | Yüksek | Rol tabanlı yetki, imzalı komut, denetim kaydı, toplu komutta ikinci onay |
| R13 | Reader'ın Telnet/FTP'si şifresiz | Orta | Yalnızca yalıtılmış yerel ağda; internete asla açılmaz |
| R14 | Yoğun start anında yüksek okuma hızı | Orta | Simülatörle yük testi; yazma gruplama |
| R15 | Simülasyon verisi gerçek yarışa karışır | Yüksek | Ayrı depo, değiştirilemez sınıf etiketi, sunucu tarafında ret |
| R16 | ~~Geliştirme PC'sinde araçlar kurulu değil~~ | Kapandı | .NET 10 SDK kuruldu (2026-12-02). Git hâlâ kurulu değil; sürüm takibi için önerilir |
| R21 | Uygulama gerçek reader verisiyle hiç denenmedi; biçim yalnız dokümana dayanıyor | Yüksek | Tanınmayan her satır ham haliyle saklanır ve terminalde görünür; ilk gerçek testte ham satırlar incelenecek |
| R22 | EXE imzasız; Windows SmartScreen ya da kurumsal güvenlik yazılımı engelleyebilir | Orta | README'de açma adımı; ileride kod imzalama sertifikası |
| R23 | Sonuç hesabı kuralları (chip start, sıralama ölçütü, geçiş aralığı) şirketin/federasyonun uygulamasından farklı olabilir | Kapandı | Kurallar kullanıcı tarafından onaylandı (2026-12-02); motor testlerle korunuyor |
| R24 | Manuel Start saati bilgisayar saatinden girilir; reader saatiyle fark varsa tüm süreler kayar | Yüksek | Reader saati okunabilir hale gelince (Faz 4) fark gösterilecek; şimdilik pencerede uyarı ve olay kaydı |
| R25 | Arayüz pencereleri elle kullanılarak sınanmadı | Orta | Otomatik açılış testi yapıldı; kullanıcı denemesi (F2b-15) bekleniyor |
| R26 | 10 milyon okumalı yarışın açılması ~10 sn sürer | Düşük | Ölçüldü; ileride ilerleme göstergesi ya da özet tablo |
| R27 | Tag cooldown 60 sn, turlu (pist) yarışlarda 60 sn'den kısa turları tek geçiş sayar | Orta | Mesafeye ve kontrol noktasına özel değer verilebilir; değişiklik ham veriyi etkilemez, sonuçlar yeniden hesaplanır |
| R28 | "Tag Threads" ayarı beklenen hız artışını vermiyor (darboğaz diske yazma) | Düşük | Ölçüldü (TEST_REPORT T-012); ayar zararsız, varsayılan 3 bırakıldı |
| R29 | Otomatik yedekleme büyük yarışta (1 GB) her seferinde tam kopya alır | Orta | Sıklık ve saklanacak sayı ayarlanabilir; yalnız yeni veri varsa alınır; büyük dosyada süre ölçülmedi |
| R17 | Web Admin internete açık; parola tahmini, oturum çalma, yetkisiz komut | Çok yüksek | İki adımlı doğrulama, giriş sınırı, roller, komutta ikinci onay, denetim kaydı |
| R18 | Tek VPS tek hata noktası; çökerse merkezi izleme durur | Orta | Saha ölçümü sunucudan bağımsız sürer; şifreli ve sunucu dışı yedek; denenmiş geri yükleme |
| R19 | Telefon/tablet ekranında yanlış dokunuşla toplu komut | Orta | Kritik işlemlerde ikinci onay, hedef cihaz listesinin açıkça gösterilmesi |
| R20 | Geliştirme PC'si reader'ın ağında değil (10.2.42.x ↔ 172.29.7.x) | Yüksek (Faz 1'i durdurur) | Bağlantı şekli öğrenilecek; ağ ayarı ancak kullanıcı onayıyla değişir |

## Açık sorular (kullanıcıdan beklenen bilgiler)

"Z" = Faz 2'ye geçmek için zorunlu.

| No | Soru | Z |
|---|---|---|
| S1 | Test reader'ının firmware / işletim sistemi sürümü nedir? (Webmin ekranından ya da cihaz etiketinden) | Z |
| S2 | Cihaz üzerindeki tam model adı ve seri numarası nedir? (etiket fotoğrafı yeterli) | Z |
| S3 | Reader şu an fiziksel olarak nereye bağlı? Bu bilgisayar (10.2.42.68) reader'ın ağında değil ve ping yanıt vermiyor. Reader'ın bağlı olduğu ayrı bir bilgisayar mı var, yoksa bu bilgisayara mı bağlanacak? | Z |
| S4 | Reader'ın Webmin arayüzüne giriş bilgisi sizde var mı? (parolayı bana yazmayın; yalnızca "var/yok") | Z |
| S5 | Şu an bu reader'ları hangi yazılımla kullanıyorsunuz? O yazılım çalışırken aynı anda bağlanmamız sorun olur mu? | Z |
| S6 | Test için elinizde kaç chip var ve türü nedir (ayakkabı chip'i, göğüs numarası chip'i)? Üzerlerinde yazan numaralar okunuyor mu? | Z |
| S7 | Diğer 19 reader aynı model mi? IP adresleri aynı mı (hepsi 172.29.7.7) yoksa farklı mı? |  |
| S8 | Harici buzzer ve transmitter modülü reader'a nasıl bağlı? Buzzer şu an her okumada ötüyor mu? |  |
| S9 | ~~Merkezi sunucu nerede çalışsın?~~ **Yanıtlandı (2026-12-02):** önce yerel, sonra Linux VPS. VPS sağlayıcısı ve alan adı Faz 10 öncesi sorulacak |  |
| S10 | Saha lokasyonlarında internet türü nedir (sabit hat, 4G/5G modem)? |  |
| S11 | Merkezi uygulamayı kaç kişi, hangi rollerle kullanacak? |  |
| S12 | Hedef zaman doğruluğu nedir (ör. 0,1 sn)? Start silah zamanı mı, chip zamanı mı esas? |  |
| S13 | Sonuçlar başka bir sisteme (web sitesi, canlı sonuç ekranı, federasyon) aktarılacak mı? |  |
| S14 | Bir yarışta tipik katılımcı sayısı ve en kalabalık start ne kadar? |  |
| S15 | Proje dosyalarının kalıcı olarak duracağı klasör neresi olsun? |  |
| S16 | Start okuması olmayan sporcu: önceki onaylı kural "chip time = gun time, * ile işaretli"; Revizyon 02 "chip time uydurma" diyor. Şu an Canlı Geçişler'de chip time **boş ("—")**, sporcu tablosu ve dışa aktarmada hâlâ eski kural. Her yerde boş mu bırakılsın? | **Hayır, eski kural kalsın** (2026-12-03). Canlı Geçişler de chip = gun, "*" gösterir |
