# TASKS.md — Görevler, Riskler, Açık Sorular

Son güncelleme: 2026-12-03 · Güncel sürüm: 0.6.2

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
| 13 | Merkezi sunucu ve uzaktan yönetim | ⬜ başlamadı (sunucu kurulmayacak, VPS istenmeyecek, Web Admin başlamayacak — kullanıcı onayına kadar) |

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
