# CHANGELOG.md — Değişiklik Günlüğü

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
