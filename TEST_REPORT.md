# TEST_REPORT.md — Test Kayıtları

Son güncelleme: 2026-12-03 · Sürüm 0.7.0

## Özet

| Konu | Durum |
|---|---|
| Derleme | 0 hata, 0 uyarı |
| Otomatik testler | **303 / 303 geçti** (son: T-028) |
| Uçtan uca kalıcılık (ayrı süreçler, normal / zorla kapatma, sürüm geçişi) | **Geçti** (T-028) |
| Simülasyon senaryoları (EXE içinde, 12 denetim) | **12 / 12 geçti** (T-013) |
| Ayarlar penceresi öz sınaması (10 denetim, EXE içinde) | **10 / 10 geçti** (T-011) |
| "Tag Threads" değerlendirmesi | Ölçüldü; hız farkı yok (T-012) |
| Yük testi: 100.000 sporcu, 10 milyon ham okuma | **Başarılı** (T-006) |
| Yük testi: 20 eş zamanlı reader, 1.000.000 satır | **Başarılı, kayıp yok** (T-007) |
| Arayüz: 24.000 ve 100.000 satırlık tablo | **Başarılı** (T-008) |
| Bağımsız EXE (simülasyon, uçtan uca) | **Başarılı** (T-009; 0.4.0 için T-014) |
| İletişim pencereleri (13 pencere, açılış duman testi) | **Başarılı**; 1 hata bulundu ve düzeltildi (T-010) |
| Gerçek reader ile bağlantı | **Kurulamadı** — bu bilgisayar reader ağında değil (T-002) |
| Gerçek reader verisiyle test | **Yapılmadı** |
| Reader'a gönderilen komut | **Yok** (uygulamada komut gönderen kod yok; testle doğrulanıyor) |

### Test edilmeyenler (açıkça)

- **Gerçek cihaz:** Uygulama gerçek IPICO reader'a hiç bağlanmadı. Satır biçimi yalnızca 2007–2008 tarihli resmi doküman örneklerine dayanıyor.
- **Elle kullanım:** Düğmelere fareyle tıklama, pencerelerde veri girip **Kaydet**'e basma, sütun sürükleme, panel ayırıcılarını çekme, çift tıklama elle denenmedi. Pencereler otomatik olarak açılıp görüntülendi ve kapatıldı (T-010); pencerelerin arkasındaki işlemler (reader kaydetme, manuel start, manuel zaman, sporcu kaydetme, içe/dışa aktarma) çalışma katmanı testleriyle doğrulandı (T-005), ancak "pencere → Kaydet düğmesi" yolu uçtan uca sınanmadı.
- **CSV içe aktarma penceresi ve dosya seçme pencereleri** arayüzden denenmedi (CSV çözümleme ve içe aktarma mantığı testli).
- **Uzun süreli çalışma:** Saatlerce kesintisiz çalışma, disk dolması, elektrik kesintisi denenmedi. Çökme kurtarma, açık veritabanı dosyalarının kopyası üzerinde sınandı (gerçek güç kesintisi değil).
- **Başka bilgisayar / ekran:** EXE yalnızca bu bilgisayarda (Windows 11 Pro, 12 çekirdek) çalıştırıldı. Çoklu monitör ve yüksek DPI denenmedi.
- **Referans yazılımla karşılaştırma:** Referans ekran görüntüleri ulaşmadığı için düzen yazılı tarife göre yapıldı.

## T-001 — LRC kuralının doküman örnekleriyle sağlaması

6 doküman örneğinin tamamında hesaplanan LRC beklenenle aynı. Bu örnekler artık otomatik testlerin parçası (Protocol.Tests). Kuralın **dokümanla** tutarlı olduğunu gösterir; **bizim cihazın** bu biçimde veri ürettiğini göstermez.

## T-002 — Ağ ayarı ve ping (2026-12-02)

| Ölçüm | Sonuç |
|---|---|
| Etkin ağ bağlantısı | Ethernet, `10.2.42.68/24`, ağ geçidi `10.2.42.1` |
| Ping 172.29.7.7 | 4 gönderildi, 0 yanıt |

Sonuç: **Başarısız — reader'a bu bilgisayardan erişilemiyor.** Reader'a TCP bağlantısı açılmadı, komut gönderilmedi.

## T-005 — Otomatik testler (2026-12-02)

Komut: `derle.ps1` (içinde `dotnet test TimingControlCenter.slnx -c Release`). Donanım kullanılmaz; TCP testleri aynı bilgisayardaki (127.0.0.1) sahte reader sunucusuna karşı yapılır.

| Test projesi | Geçen | Başlıca kapsam |
|---|---|---|
| Protocol.Tests | 35 | LRC (6 doküman örneği); tag satırı çözümü; yüzde bir alanının hex okunması; FS/LS eki; bozuk LRC; tanınmayan satırların ham korunması; geçersiz tarih; 2000 rastgele satırda üret-çöz |
| Reader.Tests | 15 | Satır bölme; 500 satırın eksiksiz alınması; **reader'a 0 bayt gönderilmesi**; kopunca yeniden bağlanma ve yeni oturum; reader kapalıyken deneyip açılınca bağlanma; hızlı durdurma |
| Racing.Tests | 28 | **Gun/chip time** (start son görülme, finish ilk görülme); tekrar okumaların tek geçiş, ayrı turların ayrı geçiş sayılması; tur sayısı tamamlanmadan finish sayılmaması; **okuma sırasından bağımsız sonuç** (50 rastgele sıra); start okuması yoksa işaretleme; start verilmeden sonuç üretilmemesi; starttan önceki finish okumasının sayılmaması; genel ve kategori sıralaması; DSQ'nun sıralamaya girmemesi; artımlı sıralama; bilinmeyen chip; manuel zaman; durum geçersiz kılma; en kısa geçerli süre; CSV içe aktarma (Türkçe/İngilizce başlık, yinelenen göğüs/chip); örnek veri benzersizliği (24.000) |
| Storage.Tests | 15 | Yarış dosyası oluştur-kapat-aç eşitliği; var olan dosyanın üstüne yazmama; **veri sınıfının değiştirilememesi**; ham okumaların aynen saklanması; **aynı chip'in birebir aynı satırlarının ayrı kayıt olması**; **UPDATE/DELETE'in veritabanı düzeyinde reddi**; sporculu mesafenin ve okumalı reader'ın silinememesi; **çökme benzetimi: kapatılmadan kopyalanan dosyada onaylanan 5000 kaydın eksiksiz olması**; gerçek/simülasyon klasör ayrımı |
| App.Tests | 6 | **Uçtan uca:** TCP → disk → sonuç; yeniden açınca aynı sonuç; **20 reader × 5000 satır kayıpsız**; **simülasyon yarışının yalnız sahte reader kullanması** ve sonuç üretmesi; **sahte verinin gerçek yarışa yüklenememesi**; bilinmeyen chip'in sporcuya atanınca eski okumalarının sonuca yansıması; manuel start/zamanın kalıcılığı, olay kaydına yazılması ve sonuç CSV'sinin içeriği |
| **Toplam** | **99** | 0 başarısız, 0 atlanan |

## T-006 — Yük testi: 100.000 sporcu, 10 milyon ham okuma (2026-12-02)

Program: `tests/LoadTests`. Tam çıktı: `docs/yuk-testi-sonucu.txt`. Makine: 12 çekirdek, SSD.
Yöntem: Veri hattının adımları (satır üret → çözümle → 5000'lik işlemlerle diske yaz → sonuç motoruna uygula) tek iş parçacığında doğrudan çalıştırıldı. Diske yazma tam eşitlemeli (her işlem sonunda veri diskte).

| Ölçüm | Sonuç | Hedef |
|---|---|---|
| Sporcu sayısı | 100.000 (yazma 0,6 sn) | 100.000 ✔ |
| Ham okuma sayısı | 10.000.012 | 10 milyon ✔ |
| Toplam süre | 64,9 sn | — |
| Ortalama hız | 154.149 satır/sn | — |
| En düşük 5 sn'lik hız (veritabanı büyürken) | 132.732 satır/sn | Yavaşlama sınırlı ✔ |
| İlk tam sonuç hesabı + sıralama (100.000 sporcu) | 290 ms | Arka planda ✔ |
| Artımlı hesap (1 yeni geçiş) | 0,18 ms | — |
| Veritabanı dosyası | 1.103 MB | — |
| Bellek (çalışma kümesi) | 328 MB | — |
| Tek chip'in okumalarını sorgulama | 1,4 ms | — |
| **Yeniden açma: 10 milyon okumadan sonuçları baştan kurma** | **9,6 sn** | Çökme sonrası kurtarma ✔ |
| Yeniden kurulan finish sayısı | 91.218 = 91.218 | Birebir aynı ✔ |
| Bütünlük denetimi | ok (3,9 sn) | ✔ |

Sonuç: **Başarılı.** Not: 10 milyon okumalı bir yarışı açmak yaklaşık 10 saniye sürer; bu sürede pencere açılmış ama yarış henüz yüklenmemiş olur.

## T-007 — Yük testi: 20 eş zamanlı reader (2026-12-02)

Yöntem: 20 sahte reader sunucusu (TCP), gerçek sınıflı deneme yarışına gerçek bağlantı yolundan bağlandı; her biri 50.000 satırı olabildiğince hızlı gönderdi. Tam veri hattı kullanıldı.

| Ölçüm | Sonuç |
|---|---|
| Gönderilen / diske yazılan | 1.000.000 / 1.000.000 |
| Reader başına satır | 50.000 – 50.000 (hepsi eksiksiz) |
| Süre / hız | 19,9 sn / 50.300 satır/sn |
| Kuyrukta en çok bekleyen | 984.000 satır (gönderim işlemeden hızlı olduğu için birikti, sonra eridi) |
| Geçersiz satır | 0 |
| Reader'lara gönderilen bayt | 0 |

Sonuç: **Başarılı, kayıp yok.** Karşılaştırma: referans yarıştaki ~385.000 kaydın tamamı bu hızda 8 saniyede işlenir; gerçek yarışta saniyede birkaç yüz okumadan fazlası beklenmez.

## T-008 — Arayüz performansı (2026-12-02)

Yöntem: EXE tanılama seçeneğiyle (`--demo N --perf`) çalıştırıldı: N sporculu simülasyon yarışı oluşturur, 5 sahte reader'ı bağlar, tüm mesafelere start verir, okumalar akarken tabloyu sıralar ve süzer.

| Ölçüm | 24.000 sporcu | 100.000 sporcu |
|---|---|---|
| Yarış oluşturma + tablo yükleme | 0,4–0,7 sn | 1,8 sn |
| Gun time'a göre sıralama | 20–42 ms | 93 ms |
| Ada göre sıralama | 42–75 ms | 298 ms |
| Göğüs numarasına göre sıralama | 14–16 ms | 97 ms |
| Metin araması ile süzme | 32–53 ms | 148 ms |
| Test sırasında alınan / işlenen ham kayıt | 206.126 / 206.126 | 950.988 / 950.988 |
| Bekleyen satır (test sonunda) | 0 | 0 |
| Bellek | ~440 MB | ~600 MB |

Tablo satır sanallaştırmalıdır (yalnızca görünen satırlar çizilir). Okumalar akarken arayüz iş parçacığında hata ya da uyarı kaydı oluşmadı. Sonuç: **Başarılı.** Elle kaydırma akıcılığı gözle değerlendirilmedi.

## T-009 — Bağımsız EXE (2026-12-02)

| Kontrol | Sonuç |
|---|---|
| Dosya (güncel) | `dist\TimingControlCenter-0.3.0.exe`, 60,2 MB, tek dosya, win-x64, kendi çalışma ortamını içerir |
| SHA-256 (0.3.0) | `B1E46F4B28A4DB27D37F3BE457B9D5F8F41361502F74B5481714DBBC9D3E1BDB` |
| 0.3.0 doğrulaması | .NET kurulu değilmiş gibi çalıştırıldı: 24.000 sporculu simülasyon, Ayarlar öz sınaması 10/10, 13 pencere, olay kaydında 0 hata |
| Önceki dosya | `dist\TimingControlCenter.exe` (0.2.0, SHA-256 `554F4013…5F0B4C`) — açık olduğu için üzerine yazılamadı; aşağıdaki satırlar o sürümün ölçümleridir |
| .NET kurulu değilmiş gibi (`DOTNET_ROOT` tanımsız, `dotnet` PATH'te yok) | Açıldı, çıkış kodu 0 |
| Simülasyon yarışı (24.000 sporcu, 18 sn) | 206.126 okuma alındı ve işlendi, 6.232 finish |
| Gerçek yarış klasörü | Oluşmadı (simülasyon gerçek veriye dokunmadı) ✔ |
| Olay kaydında hata/uyarı | 0 |
| İngilizce arayüz (`--lang en`) | Menü, sütun başlıkları, durum çubuğu çevrildi  |
| Derleme betiği | `derle.ps1` baştan sona çalıştı. İlk denemede geçici klasörü silerken hata verdi (kısa yol adı sorunu); betik düzeltildi |

## T-010 — İletişim pencereleri duman testi (2026-12-02)

Yöntem: Tanılama seçeneği (`--dialogs`) 13 pencereyi sırayla açar, görüntüsünü kaydeder, kapatır: Reader, Ayarlar, Veri, Manuel Zaman, Manuel Start, Bilinmeyen Chipler, Mesafe (yeni ve düzenle), Ara Kontrol Noktası, Sporcu (ayrıntı ve yeni), Yeni Yarış, Yarış Aç.

| Kontrol | Sonuç |
|---|---|
| Açılan / hatasız kapanan pencere | 13 / 13 |
| Bulunan hata | Açılır listelerde seçili değer "[Half Marathon, 2]" biçiminde görünüyordu → şablon düzeltildi, yeniden doğrulandı |
| Sporcu ayrıntısı | Geçişler tablosu (Start / 5K / Finish, ilk-son görülme, okuma sayısı) ve gun/chip time doğru göründü (`docs/ekran-sporcu-detayi.png`) |

Sınır: Pencerelerde **Kaydet / Tamam**'a basılmadı; yalnızca doğru kuruldukları ve göründükleri doğrulandı.

## T-011 — Ayarlar modülü (2026-12-02)

### Otomatik testler (39 yeni test; toplam 138)

| Konu | Doğrulanan |
|---|---|
| Tag cooldown | Varsayılan değerin geçiş sayısını belirlemesi (30/60/120 sn); mesafeye özel değerin varsayılanın, kontrol noktasına özel değerin mesafeninkinin önüne geçmesi; **cooldown'ın hiçbir okumayı yok saymaması** (okuma sayısı ve ilk/son zaman korunur); değer değişince aynı ham okumalardan yeni sonuç |
| Çalışma katmanı | **Cooldown değişince ham kayıtların birebir aynı kalması**, sonuçların yeniden hesaplanması, değerin yarış dosyasında saklanıp yeniden açılınca geri gelmesi, olay kaydına yazılması; **reader bağlıyken değişikliğin reddedilmesi** |
| Salt okunur mod | 12 değiştirici işlemin tamamının reddedilmesi, reader'ın bağlanamaması (sunucuya 0 bağlantı), dışa aktarmanın çalışması |
| Reader'a özel ayarlar | Cihaz kimliği, akış türü, zaman aşımı ve otomatik bağlantının saklanması; otomatik bağlantı kapalıyken kopunca yeniden denememe |
| Bağlantı testi | Açık port / kapalı port / erişilemeyen adres ayrımı; zaman aşımına uyma; **cihaza 0 bayt gönderme** |
| Yedekleme | Kayıt sürerken tutarlı yedek; var olan yedeğin üzerine yazmama; geri yüklemenin yeni dosya oluşturması ve özgün yarışa dokunmaması; simülasyon yedeğinin gerçek klasöre konmaması; eski yedeklerin seyreltilmesi, başka yarışın yedeklerine dokunmama |
| Şema yükseltme | Sürüm 0.2 biçimindeki yarış dosyasının açılırken yükseltilmesi ve verinin korunması; daha yeni şemalı dosyanın reddedilmesi |
| Genel ayarlar | Varsayılanlar (172.29.7.7, 10000, 25, 60 sn, 3); tüm alanların kaydet-oku eşitliği; kurulum kimliğinin sabit kalması; sınır dışı değerlerin güvenli aralığa çekilmesi; taslak kopyanın asıl ayarları etkilememesi (İptal); **ayar dosyasında parola/anahtar alanı bulunmaması** |
| Zaman biçimi | Ondalık basamak (kesme), gun/chip/tur biçimlerinin ayrı ayarlanması, 12/24 saat, tarih biçimi; **gösterim ayarlarının dışa aktarma biçimini değiştirmemesi** |
| Katı yükleme | Sorunsuz dosyanın alınması; 5 farklı sorunda hiçbir kaydın alınmaması |
| İş parçacığı | 1, 3 ve 8 iş parçacığında diskteki kayıt sırasının geliş sırasıyla aynı olması ve aynı sonuç |
| Mesaj şablonu | Alanların doldurulması, bilinmeyen alanın bildirilmesi |

### Ayarlar penceresi öz sınaması (EXE içinde, pencerenin kendi denetimleriyle)

Yöntem: tanılama seçeneği (`--settings`) simülasyon yarışı çalışırken Ayarlar penceresini açar, 11 kategorinin görüntüsünü kaydeder (`docs/ekran-ayarlar-*.png`), ardından pencerenin metin kutularına değer yazıp **Uygula** işlevini çağırır.

| # | Denetim | Sonuç |
|---|---|---|
| 1 | Sınır dışı sayı (LiveView Items = 9999) reddedilir, hiçbir şey kaydedilmez | Geçti |
| 2 | Reader bağlıyken tag cooldown değişikliği engellenir, diğer ayarlar da değişmez | Geçti |
| 3 | Bağlantılar kesilince aynı değişiklik uygulanır | Geçti |
| 4 | Cooldown değişikliği ham kayıtları silmez (17.572 → 17.572) | Geçti |
| 5 | Ayarlar dosyaya yazılır ve yeniden okunur | Geçti |
| 6 | Yarışa özel cooldown yarış dosyasında saklanır | Geçti |
| 7 | Varsayılana Dön taslağı sıfırlar; Uygula'ya basılana dek yürürlüğe girmez | Geçti |
| 8 | Salt okunur modda değişiklik reddedilir | Geçti |
| 9 | Şimdi yedekle | Geçti |
| 10 | Yedekten geri yükleme: yeni dosya, aynı veri, bütünlük "ok" | Geçti |

Ayrıca açık tema (`--theme light`) ile ana ekran görüntülendi; metinler okunaklı.

Elle denenmeyenler: klasör ve dosya seçme pencereleri (ana veri klasörü, yedek klasörü, logo, geri yükleme), logo görüntüsünün üst menüde çıkması, F11 tam ekran, pencere konumunun ikinci monitörde hatırlanması, arayüz ölçeği ve satır yüksekliğinin görünümü, İngilizce Ayarlar penceresi, otomatik yedeklemenin zamanlayıcıyla kendiliğinden tetiklenmesi, bağlantı testi düğmesinin gerçek bir reader'a karşı sonucu.

## T-012 — "Tag Threads" değerlendirmesi (2026-12-02)

Yöntem: 20 reader × 50.000 satır (1.000.000 satır, TCP, uçtan uca) yük testi 1, 3 ve 6 iş parçacığıyla çalıştırıldı. Tam çıktı: `docs/yuk-testi-tag-threads.txt`.

| Tag Threads | Süre | Hız | Kayıp |
|---|---|---|---|
| 1 | 18,0 sn | 55.606 satır/sn | Yok |
| 3 | 19,6 sn | 51.087 satır/sn | Yok |
| 6 | 17,7 sn | 56.639 satır/sn | Yok |

Sonuç: Farklar ölçüm gürültüsü içinde; **iş parçacığı sayısı hızı anlamlı biçimde değiştirmiyor.** Neden: satır çözümleme çok ucuz, darboğaz diske (tam eşitlemeli) yazma ve o bilinçli olarak tek ve sıralı. Her üç değerde de hız, gerçek yarışta beklenenin (saniyede birkaç yüz okuma) çok üzerinde. Ayar istendiği gibi var ve varsayılanı 3; zararsız ama fayda sağlamıyor. Kayıt sırası her değerde korunuyor (otomatik test).

## T-028 — Revizyon 13: kritik veri kalıcılığı hatası, sürüm 0.7.0 (2026-12-03)

**Neden incelemesi:** kullanıcının günlüğü (`tcc-20261203.log`) ve yarış dosyaları incelendi. Her "Yeni Yarış" ayrı dosya oluşturmuş (`test (6)`, `test (7)`, `test (8)`…); program her açılışta yarış açmadan başlamış (günlükte "Uygulama başladı" satırından sonra "Yarış açıldı" yok). `ayarlar.json` içindeki `LastEventPath` doğru dosyayı gösteriyor ama kodda yalnızca yazılıyor, hiç okunmuyordu. Dosyaların KOPYALARI bağımsız bir okuyucuyla (`EventDatabase.Open`) açıldı: `test (8)`, `test (7)`, `test (6)` = 200 sporcu, 200 chip, 5K / 10K / 21K; `test (5)` = 23.711 satır. Veri kaybı yok; özgün dosyalara dokunulmadı.

Otomatik testler: **303 / 303 geçti** (Protocol 35, Racing 114, Storage 38, Reader 15, App 101; Release). Yeni: `Revizyon13AppTests` (App: gerçek yarış — Tag List onayı, StartList, 3 mesafe, grup, kategori, parkur / TP, reader + bilgisayar ataması, Gun Time, manuel zaman, elle düzeltme — kapatılıp dosyadan açılınca aynı; mükerrer göğüs no / chip yok); `Revizyon13StorageTests` (Storage: son yarış yolu Türkçe karakter ve boşlukla kaydedilip okunur; yalnızca bu alanı içeren ayar dosyası okunur).

Uçtan uca (Release EXE 0.7.0; her adım AYRI SÜREÇ, ayrı `--data-root`; `docs/r13-kalicilik-sonucu.txt`):

| Senaryo | Sonuç |
|---|---|
| Boş veri klasöründe açılış | Yarış açılmadı, veritabanı oluşturulmadı |
| Süreç A: yeni gerçek yarış, 200 Tag List, 200 StartList (Excel), 3 mesafe, 2 grup, 6 nokta / parkur, 3 reader + bilgisayar, Gun Time, 27 manuel zaman, 1 elle düzeltme, 2 ayar → pencere normal kapatıldı | 6/6 [OK] |
| Süreç B (farklı PID): açılışta son yarış otomatik yüklendi; 461 satırlık durum özeti (yarış, mesafe, grup, nokta, parkur, reader, Tag List, sporcu, manuel zaman, sonuç / Gun / Mat Time, kart sayaçları, tablo, ayarlar) beklenenle aynı | 18/18 [OK] |
| Zorla kapatma: süreç A açıkken `Stop-Process -Force` (veriler o anda `.tcc-wal` içinde, 638.632 bayt) → yeni süreç | 18/18 [OK] |
| Sürüm geçişi: 0.6.9 ile elle oluşturulan `test (8)` kopyası 0.7.0'da otomatik açıldı (200 sporcu, 3 mesafe; özgün dosyanın SHA-256'sı değişmedi). 0.6.7 dosyası (`test (5)`, 23.711 satır) da açıldı (Debug) | [OK] |
| Simülasyon yarışı ham okuma alırken zorla kapatıldı → 6.619 ham okumanın tamamı geri yüklendi, sayaçlar yeniden hesaplandı (Debug) | [OK] |
| Son yarış dosyası yok → yeni dosya oluşturulmadı, ayar silinmedi, günlüğe uyarı (Debug) | [OK] |

Önceki revizyonlar (Release 0.7.0): `--r12` 6/6, `--r10` 8/8, `--r03` 15/15, `--r05` 24/24, `--r06` 25/25, `--scenarios` 12/12 GEÇTİ.

Doğrulanmamış: kullanıcının kendi bilgisayarında 0.7.0'ın elle açılması (`test (8)` otomatik gelmeli). Gerçek reader'dan gelen ham okumaların kalıcılığı yalnızca simülasyon reader'ı ile sınandı (aynı yazma yolu). Elektrik kesintisi (işletim sistemi çökmesi) sınanmadı; `synchronous=FULL` ile tamamlanan her işlem diske yazılmış olur.

## T-027 — Revizyon 12: mesafe kartlarının sadeleştirilmesi, sürüm 0.6.9 (2026-12-03)

Otomatik testler: **301 / 301 geçti** (Protocol 35, Racing 114, Storage 37, Reader 15, App 100; Release). Yeni: `Revizyon12StorageTests` (Storage, 1 durum: parkur bellek kopyası her değişiklikten sonra yenilenir); `Revizyon12Tests` (Racing, 3 durum: Start / TP / Finish sayaçları yalnızca geçerli geçiş — tekrar okuma, starttan önceki ısınma okuması ve resmi starttan önceki TP okuması sayılmaz, Finish = finish yapan; 2 turlu yarışta tur tamamlanmadan Finish sayılmaz; resmi start yoksa 0; sonradan eklenen okumalar sayaca yansır); `Revizyon12AppTests` (App, 3 durum: gösterge durumu — tümü bağlı = yeşil, biri bağlı değil / bağlanıyor / IP-port yok = kırmızı, reader yok = doğrulanamaz, simülasyon ayrı; gerekli reader'lar parkur noktalarından ve mesafeden belirlenir, etkin olmayan ve başka mesafeye bağlı reader sayılmaz, parkurdan çıkan noktanın reader'ı gerekmez; simülasyon yarışında gösterge simülasyon durumunda).

Uygulama içi tanılama (Release EXE 0.6.9, simülasyon): `--r12` 6/6 [OK] (`docs/r12-tanilama-sonucu.txt`, ekran görüntüleri `docs/ekran-mesafeler-paneli.png`, `docs/ekran-duzenle-penceresi.png`), `--r10` 8/8, `--r03` 15/15, `--r05` 24/24, `--r06` 25/25 (iki çalıştırma; süzme 146 / 214 ms), `--scenarios` 12/12 GEÇTİ.
Bulunan ve düzeltilen: (1) İlk 0.6.9 derlemesinde R06 süzme beklemesi 1.025 / 503 ms (0.6.8: 140 / 208 ms) — neden: kart bağlantı göstergesinin her 2 sn'de veritabanı kilidini beklemesi; parkur satırları bellekte tutuldu (yeni test `Revizyon12StorageTests`). (2) R12 tanılamasının sayaç karşılaştırması simülasyon akarken iki ayrı anda okuyordu; artık kart değeri tazelemeden önceki ve sonraki motor sayıları arasında olmalı. (3) `ScenarioTests.Bilinmeyen_chip_senaryosu…` ara sıra başarısız oluyordu (ikinci okumayı beklemiyordu); bekleme koşulu düzeltildi.
Doğrulanmamış: gerçek reader ile yeşil / kırmızı gösterge (yalnızca birim testi), fareyle elle kullanım, offline TP dosyası içe aktarma (böyle bir işlev henüz yok; sayaçlar ham okumalardan güncellenir).

Doğrulanmayanlar: gerçek reader'larla yeşil / kırmızı gösterge (yalnızca birim testi; simülasyonda gösterge bilinçli olarak gri); fareyle elle deneme (ok, Düzenle penceresindeki düğmeler, ipuçları); çevrimdışı ara nokta dosyası içe aktarma (programda yok).

## T-026 — Revizyon 10: mesafe kartlarında açılır parkur ve parkur düzenleme, sürüm 0.6.8 (2026-12-03)

Otomatik testler: **294 / 294 geçti** (Protocol 35, Racing 111, Storage 36, Reader 15, App 97). Yeni: `Revizyon10Tests` (Racing, 1 durum: nokta geçiş sayısı mesafeye göre, sporcu başına bir kez); `Revizyon10StorageTests` (Storage, 3 durum: parkur kaydet/oku/değiştir; şema 7 → 8 yükseltmesi, ham okuma ve reader korunur; nokta/mesafe silinince parkur satırları temizlenir, sporcu silinmez); `Revizyon10AppTests` (App, 6 durum: varsayılan parkur ve Finish km'si; yeni TP oluşturma, aynı adla ortak nokta, genel sıra Finish'in önünde; ad/tür değişikliği fiziksel noktaya yazılır, parkurdan çıkan nokta, reader ve ham okumalar korunur; hatalı parkur (boş, yinelenen ad, ters sıra, azalan km, negatif km, başka noktanın adı, 40+ karakter) kaydedilmez; yalnızca km/sıra değişince Gun/Mat aynı; mesafe silinince parkuru silinir, noktalar ve sporcu kalır). `SchemaMigrationTests` şema 8'e uyarlandı.

Uygulama içi tanılama: Release EXE 0.6.8 ile `--r10` 8/8 (kart kapalı başlar; Marathon açılınca 10 nokta, reader adları, km ve geçiş sayıları; seçili kart/süzgeç değişmez; düzenleme ekranında "+ TP Ekle" Finish'in önüne ekler; kaydet → parkur ve kart güncellendi; bitirmiş sporcuların Gun/Mat süresi aynı; ham okumalar ve 20 reader ataması değişmedi; kart yeniden kapanır), senaryolar 12/12. Debug EXE ile gerileme: `--r03` 15/15, `--r05` 25/25, `--r06` 25/25 (ilk çalıştırmada 24/25: "toplu yarış grubu ataması" kontrolü canlı simülasyon sürerken önce/sonra sonuç karşılaştırdığı için bir sporcunun durumu arada değişti; R10 bu koda dokunmuyor, yeniden çalıştırmada geçti). Ekran görüntüleri: `docs/ekran-mesafe-parkur-acik.png`, `docs/ekran-parkur-duzenleme.png`.

Doğrulanmayanlar: fareyle elle deneme (ok/kalem düğmeleri, tabloda hücre düzenleme, açılır tür listesi); gerçek reader verisi; ikinci referans görsel iletilmediği için onunla karşılaştırma yapılmadı. Sonuç hesabı mesafe parkuruna bağlanmadı (bilinçli; R10-07).

## T-025 — Revizyon 09: Gun Time, Mat Time ve tablo görünümü, sürüm 0.6.7 (2026-12-03)

Otomatik testler: **284 / 284 geçti** (Protocol 35, Racing 110, Storage 33, Reader 15, App 91; Release). `Revizyon09Tests` (Racing, 8 durum, simülasyon verisi): resmi start 09:00:00, start matı 09:02:15, finish 12:30:00 → Gun 3:30:00, Mat 3:27:45; start matı yoksa Mat boş, Gun hesaplanır; finish yoksa ikisi de boş; resmi start yoksa ikisi de boş, ham okumalar sayılmaya devam eder; tekrar eden start/finish okumaları tek geçiş ve tek sonuç, geç gelen tekrar sonucu değiştirmez; cihaz çözünürlüğü korunur (09:02:15.12 / 12:30:00.37 → Mat 3:27:45.25); farklı mesafeler farklı resmi start ile; eşit Gun Time'da Mat Time'ı boş olan sona sıralanır. `Revizyon09SettingsTests` (Storage, 2 durum): eski `ChipTime` sütun anahtarı `MatTime`a taşınır (genişlik, gizlilik, sıralama korunur), Mat Time ve ara geçişler Gun Time'ın arkasına alınır; taşıma bir kez yapılır. Eski "start yoksa chip = gun, *" kuralını bekleyen testler (motor, Canlı Geçişler, Excel, PDF, CSV) yeni kurala uyarlandı.

Uygulama içi tanılama (Release EXE 0.6.7): senaryolar 12/12 (67 finisher bağımsız hesapla denetlendi: Gun = finish − resmi start, Mat = finish − start matı, Mat ≤ Gun); Canlı Geçişler tutarlılığı: her finisher için tek finish satırı, Gun/Mat motorla aynı; `--r03` 15/15, `--r05` 24/24, `--r06` 25/25. Eski sütun ayarlarıyla açılış (debug): `ChipTime` → `MatTime`, sıra Gun, Mat, ara geçişler. Ekran görüntüleri: `docs/ekran-sonuclar.png`, `docs/ekran-canli-gecisler.png`.

Not: 25.000 satırlık Koşu Listesi ile Canlı Geçişler açılışındaki en uzun bekleme bu oturumda 472–1594 ms arasında değişti; aynı ölçümde 0.6.6 da 710–1312 ms verdi (önceki oturumda 394 ms). Fark bilgisayar yüküne bağlı görünüyor; R09'a bağlı bir yavaşlama ölçülmedi.

Doğrulanmayanlar: gerçek reader verisi; simülatör her finisher'a start okuması ürettiği için "start matı yok" durumu EXE tanılamasında değil, otomatik testlerde sınandı; seçili satırın turuncu rengi ve sütun genişliği/kaydırma fareyle elle denenmedi; yarış grubuna özel resmi start (henüz yok).

## T-024 — Revizyon 08 kesin gereksinimler: otomatik Tag List kontrolü, sürüm 0.6.6 (2026-12-03)

Otomatik testler: **274 / 274 geçti** (Protocol 35, Racing 102, Storage 31, Reader 15, App 91; Release). `Revizyon08Tests` (Racing, 17 durum): Num/Tag tanıma sekme, `;`, `,` ve boşluk ayırıcıyla, büyük/küçük harf ve sütun sırasından bağımsız; başlık satırı sayılmaz; baştaki sıfırlar korunur; Num/Tag yoksa (Chip/Bib başlıkları, başlıksız dosya, yalnız Num) eşleştirme yapılmaz; dosya sonundaki boş satırlar sayılmaz; yalnız başlıklı dosya onaylanamaz; tek tekrar okuma onayı engeller; geçersiz chip, boş chip, boş/hatalı göğüs no, çakışan göğüs no ve okunamayan kayıt onayı engeller. App: "Tekrar okunan chip bulunan Tag List hiçbir koşulda onaylanamaz" (3 dosya türü × otomatik + 4 farklı eşleştirmeyle doğrudan çalışma zamanı çağrısı; kayıt eklenmez, onay kaydı oluşmaz, dosya değişmez); çakışan/boş göğüs no onayı engeller; hatalı liste reddedilince özgün dosya ve saklanan kopya değişmez. Eski toleranslı onay testleri (tekrarlı/çakışmalı listeyi onaylayan) yeni kurala uyarlandı.

Uygulama içi tanılama (Release EXE 0.6.6): `--r03` 15/15 (hatalı dosyada onay kapalı ve doğrudan çağrı reddedildi; düzeltilmiş dosya aynı pencereden yüklendi, onay açıldı; ekran görüntüleri `docs/ekran-taglist-kontrol.png`, `docs/ekran-taglist-temiz.png`), `--r05` 25/25 (25.502 satır, 500 tekrar okuma + 1 çakışma → reddedildi; düzeltilmiş 25.001 satır → onaylandı, en uzun arayüz beklemesi debug 177 ms), `--r06` 25/25.

Doğrulanmayanlar: gerçek TagMap.txt dosyası (ayırıcı ve başlık yazımı örnek dosyalarla sınandı), fareyle elle deneme.
## T-023 — Revizyon 08: Tag List Veri Kontrolü sadeleştirme, sürüm 0.6.5 (2026-12-03)

Otomatik testler: **260 / 260 geçti** (Protocol 35, Racing 91, Storage 31, Reader 15, App 88; Release). 7 yeni `Revizyon08Tests`: başlıklı dosyada chip/göğüs no algılama; başlıksız ve sütun sırası farklı dosya (baştaki sıfırlar korunur); ek sütunlu dosyada başlık adıyla göğüs no seçimi; göğüs no sütunu yoksa onay verilemez; chip sütunu yoksa sorun bildirilir; geçersiz/boş satırlar algılamayı bozmaz ve toplam = geçerli kayıt; tekrar okumada temiz değil + fazladan tekrar sayısı + koşu listesinde tek satır. Not: ilk Release çalıştırmasında App testlerinden biri bir kez başarısız oldu, tekrarında 88/88 geçti (bilinen zamanlama duyarlı senaryo testi; bu revizyon App katmanına dokunmadı).

Uygulama içi tanılama: Release EXE `--r06` 25/25 (temiz Tag List ekran görüntüsü `docs/ekran-taglist-temiz.png`; onayda ek soru sorulmadığı denetlendi), `--r05` hatasız; Debug `--r03` 13/13 (tekrar/geçersiz/boş/çakışma örneği: `docs/ekran-taglist-kontrol.png`).

Doğrulanmayanlar: gerçek Tag List dosyası (biçimi henüz görülmedi; algılama örnek dosyalarla sınandı), fareyle elle deneme.
## T-022 — Veri modeli: parkur mesafesi / yarış grubu / yaş kategorisi, sürüm 0.6.4 (2026-12-03)

Otomatik testler: **253 / 253 geçti** (Protocol 35, Racing 84, Storage 31, Reader 15, App 88; Release derlemesi, `derle.ps1`). Yeni/uyarlanan testler: şema 6→7 yükseltmesi (yarış grubu türlü mesafe gruba dönüşür, sporcu/chip/okuma korunur, parkur mesafesi boş kalır); grup silindiğinde sporcu ve parkur mesafesinin korunması; üç alanın bağımsızlığı (aynı parkurda birden fazla grup, aynı grup farklı parkurlarda, boş grup tahmin edilmez); toplu grup atama ve grup silmenin sonuç, chip ve parkur mesafesini değiştirmemesi; ayrı "Mesafe" ve "Yarış Grubu" sütunlu başlangıç listesi; 25.000 kayıt (içe aktarma 0,5 sn, 10.000 kişilik parkur ataması 0,3 sn, grup ataması 0,09 sn).

Uygulama içi tanılama (`--r06`, simülasyon yarışı): Release EXE **23 / 23**. Debug yapıda `--r05` 22/22, `--r04` 20/20, `--r03` 12/12. Not: `--r05` bir çalıştırmada iki arayüz bekleme sınırını (≈600–700 ms) aştı; aynı makinede 0.6.3 ve 0.6.4 art arda çalıştırıldığında ikisi de geçti (228 ms / 0 ms) — makine yükü kaynaklı.

Doğrulanmayanlar: gerçek başlangıç listesi, gerçek reader, fareyle elle deneme.
## T-021 — Revizyon 06: Mesafe ve kategori yönetimi (2026-12-03)

Otomatik testler: **250 / 250 geçti** (10 yeni: 8 `Revizyon06Tests`, 2 Storage — şema 5→6 yükseltmesi ve mesafe silmede sporcuların korunması; 1 Revizyon 03 testi yeni kurala uyarlandı: Tag List onayından sonra sporcu mesafesiz kalır, mesafe atanınca Finished olur). Yeni testler: gerçek yapıdaki listeden mesafe oluşturma ve boş mesafenin atanmaması; panel sayılarının veritabanıyla aynı olması; start/finish sayılarının okumalardan gelmesi; elle oluşturma/ad/km/tür ve yeniden açılışta kalıcılık; toplu atamada chip ve ham okumaların korunması; silmede sporcu/chip/ham okumanın korunması ve yeniden içe aktarmada mesafenin bir kez oluşması; Tag List'siz yarışta "Genel" oluşmaması; 25.000 kayıt (içe aktarma 1,6 sn, 10.000 kişilik toplu atama 0,5 sn).

Uygulama içi doğrulama (`--demo 300 --r06`, Debug ve yayın EXE'si 0.6.3 ile ayrı ayrı: 6.000 numaralı Tag List; 5.000 satırlık başlangıç listesi, "Yarış Grubu" sütununda 7 farklı ad + farklı yazım "half  marathon", son 100 satır mesafesiz; arayüz 50 ms aralıkla yoklandı): **19 / 19 OK** (ayrıntı: `docs/r06-tanilama-sonucu.txt`). Gerileme: `--r03` 12/12, `--r04` 20/20, `--r05` 22/22 OK.

| Senaryo | Sonuç |
|---|---|
| Sütun eşleştirme | "Yarış mesafesi / yarış grubu" → "Yarış Grubu", kategori → "Kategori" kendiliğinden önerildi |
| İçe aktarma | 5.000 Kayıtsız satır güncellendi, 0 yeni; yalnızca eksik 2 mesafe (15K, Mile) oluştu; "half  marathon" mevcut Half Marathon'a bağlandı; 100 mesafesiz sporcu Mesafesi Atanmamış kaldı; kayıt sırasında arayüz beklemesi 0 ms |
| İkinci yükleme | 0 yeni sporcu, 0 yeni mesafe |
| Sol panel | Tüm kartların sayısı veritabanıyla aynı (6.300 / mesafeler / Kayıtsız 1.000 / Atanmamış 100); yeni mesafelerde start/finish 0 |
| Süzme | Marathon, Kayıtsız, Mesafesi Atanmamış, Tüm Sporcular kartları doğru satırları gösterdi; kategori ve cinsiyet+mesafe süzgeçleri beklenen sayıda; en uzun bekleme 112–341 ms |
| Elle | Oluştur → yeniden adlandır, km, tür (yarış grubu) kalıcı; aynı ad (" mile ") reddedildi |
| Toplu atama | 100 sporcu (veritabanında, chip korunur); 1.000 sporcu 115–162 ms, arayüz beklemesi 0 ms |
| Silme | "Mile" silindi: 686 sporcu Mesafesi Atanmamış'a geçti; sporcu sayısı, 6.000 chip bağlantısı ve ham okumalar değişmedi; liste tekrar yüklenince "Mile" bir kez oluştu |
| İçe/Dışa Aktar donma (`--r04`) | 100.000 kayıt okuma/eşleştirme/kayıt ve XLSX/PDF çıktısı sırasında en uzun arayüz beklemesi 0–109 ms; iptaller temiz; yeni donma yok |

| EXE 0.6.3 | `dist\TimingControlCenter-0.6.3.exe` (= `dist\TimingControlCenter.exe`), 60,4 MB, SHA-256 `7CA1D0BDBDB46AA5E1A9D322C04F368E3236859653C49DCEFD688FE653DD424C` | Geçti |
|---|---|---|

Dürüst notlar:
- Her kayıt ya da mesafe değişikliğinden sonra ana tablo bir kez yeniden yükleniyor (6.300 satırda 0,2–0,5 sn; mevcut davranış). Tanılama boyunca 200 ms üstü 9–17 bekleme ölçüldü; bunların bir kısmı tanılamanın kendi ekran görüntüleri.
- Ekle / Düzenle / Mesafe Ata / Sil düğmeleri fareyle elle denenmedi; arkalarındaki işlemler aynı kodla (onay pencereleri hariç) sürüldü. Gerçek başlangıç listesiyle deneme yapılmadı.
## T-020 — Revizyon 05: Tag List ve başlangıç listesi entegrasyonu (2026-12-03)

Otomatik testler: **240 / 240 geçti** (9 yeni, `Revizyon05Tests`; 4 Revizyon 03 testi yeni kurala uyarlandı: koşu listesi artık chip değil göğüs numarasından oluşuyor, onaylı Tag List varsa içe aktarma yeni satır açmıyor). Yeni testler: göğüs no başına bir satır ve küçükten büyüğe sıra; çakışmalı numarada chip bağlanmaması; göğüs no sütunu olmadan onayın reddi; başlangıç listesiyle güncelleme, rapor ve ikinci yüklemede mükerrer olmaması; önceki geçişlerin içe aktarmadan sonra bağlanması ve ham okumaların değişmemesi; yeniden açılışta kalıcılık; Tag List yoksa eski davranış; 25.000 (onay 0,8 sn / içe aktarma 0,5 sn) ve 100.000 (3,6 sn / 2,8 sn).

Uygulama içi doğrulama (`--demo 300 --r05`, Debug ve yayın EXE'si 0.6.2 ile ayrı ayrı: 25.502 satırlık karışık sıralı Tag List, 500 tekrar okuma, 1 çakışmalı numara; 20.006 satırlık başlangıç listesi, 1 tekrarlanan, 5 Tag List dışı numara; arayüz 50 ms aralıkla yoklandı): **22 / 22 OK**, 3 BİLGİ (ayrıntı: `docs/r05-tanilama-sonucu.txt`). Gerileme: `--r03` 12/12, `--r04` 20/20 OK.

| Senaryo | Sonuç |
|---|---|
| Tag List penceresi (25.502 satır) | En uzun arayüz beklemesi 209 ms (Debug) / 459 ms (yayın EXE'si); okuma ve analiz arka planda (önce 0,8–1,1 sn) |
| Onay | 25.001 Kayıtsız satır, küçükten büyüğe; 25.000'ine chip bağlandı, çakışmalı 1 numara chipsiz; 1,0 sn; iş sırasında bekleme 0 ms |
| Ana tablo / Koşu Listesi | Chip ID sütunu yok; 50001 → "Kayıtsız", mesafe boş |
| Canlı Geçişler açılışı (25.301 satır) | En uzun bekleme 0,6–1,2 sn; büyük kısmı pencerenin Windows tarafından gösterilmesi (önce ~10 sn) |
| Kayıtsız chip geçişi | Göğüs no 50001, "Kayıtsız" |
| İçe aktarma raporu | Tag List kaydı 25.301; içe aktarılan 20.006; eşleşen 19.999; Tag List'te bulunamayan 5 (eklenmedi); tekrarlanan 2; Kayıtsız kalan 5.002 |
| Kayıt | 0 yeni, 19.999 güncelleme; satır sayısı değişmedi; 2,2 sn; en uzun bekleme 221 ms |
| Sonrası | Koşu Listesi ve Canlı Geçişler kendiliğinden yenilendi; önceki geçiş sporcuya bağlandı; ham okumalar korunup arttı; ikinci yükleme mükerrer üretmedi; veritabanında kalıcı |

| EXE 0.6.2 | `dist\TimingControlCenter-0.6.2.exe` (= `dist\TimingControlCenter.exe`), 60,4 MB, SHA-256 `D737B1051D0AD6A284793C8D71B02142DDC48F2AF55B08AA58143CFE8096F79B` | Geçti |
|---|---|---|

Dürüst notlar:
- Kayıttan sonra ana tablo ve açık Koşu Listesi bir kez yeniden yükleniyor (0,2–0,6 sn; mevcut davranış). Canlı Geçişler penceresi 25.000 satırla 0,6–1,3 sn'de açılıyor (300 satırla 0,2–0,5 sn).
- Tanılama Debug derlemesiyle ve UI Otomasyonu ile yapıldı; fareyle elle deneme ve gerçek Tag List / gerçek başlangıç listesi ile deneme yapılmadı.

## T-019 — Revizyon 04: İçe Aktar / Dışa Aktar donma hatası (2026-12-03)

Otomatik testler: **231 / 231 geçti** (13 yeni, `Revizyon04Tests`): yüzde ilerleme bildirimi; boş ve yalnızca başlıklı Excel; bozuk Excel (sahte zip, yarım dosya, .xls); 25.000 ve 100.000 satırda okuma → çözümleme → eşleştirme → kayıt (ilerleme %100'e tekdüze, ham kayıt sayısı değişmedi); okuma/çözümleme iptali; kayıt ve dışa aktarma **sürerken** sanal TCP reader'dan 800 okuma (800 ham kayıt, 800 finisher, hiçbiri kaybolmadı); 25.000 / 100.000 sporcuyla Excel ve PDF; iptal edilen dışa aktarmada eski dosya aynen duruyor ve geçici dosya kalmıyor; yazma hatası; art arda 3 içe/dışa aktarma turu.

Uygulama içi doğrulama (`--demo 300 --r04`, gerçek Veri menüsü ve gerçek Windows dosya pencereleri otomasyonla sürüldü; arayüz iş parçacığı 50 ms aralıkla yoklandı, 500 ms üstü bekleme "donma" sayıldı): **20 / 20 OK** (ayrıntı: `docs/r04-tanilama-sonucu.txt`).

| Senaryo | Sonuç |
|---|---|
| Yarış açık değilken Veri | Uyarı gösterildi, menü açılmadı |
| İçe Aktar penceresi açılışı | Açıldı, sahibi ana pencere, **bekleme imleci yok** (önceki sürümde pencere kapanana kadar vardı) |
| Dosya seçimi iptal | Hiçbir iş yapılmadı |
| Boş Excel / bozuk Excel | 0 kayıt / hata iletisi; pencere açık, uygulama çalışıyor; hata ayrıntılı kaydedildi |
| 100.000 satır okuma, %11'de iptal | Önceki durum korundu |
| 100.000 satır okuma + denetim | 2,3 sn; iş sırasında en uzun arayüz beklemesi **0 ms**; sonuçların ekrana çizimi 0,3 sn |
| Eşleştirme (100.000) | 0,56 sn; en uzun bekleme 82 ms |
| Kayıt (100.000 yeni sporcu + yeniden hesap) | 2,4 sn (onay dahil); iş sırasında en uzun bekleme **0 ms** (düzeltmeden önce ~1 sn) |
| İşlemler sırasında reader verisi | Gelmeye devam etti, kaydedildi, bekleyen 0 |
| Art arda ikinci içe aktarma | Tüm kayıtlar güncelleme olarak eşleşti, çift kayıt yok |
| Dışa Aktar: kaydetme yeri iptal | Dosya oluşmadı |
| Excel (100.300 sporcu) | 2,0 sn; yazım sırasında en uzun bekleme 0 ms; dosya geçerli |
| PDF (100.300 sporcu) | 3,9 sn; yazım sırasında en uzun bekleme 78 ms; dosya geçerli |
| PDF %40'ta iptal | Dosya ve geçici dosya oluşmadı |
| Yazma hatası (geçersiz yol) | Yakalandı, bildirildi, uygulama çalışıyor |
| Son durum | Ham kayıtlar korunarak arttı; imleç normal; Veri menüsü yeniden kullanılabilir |

Dürüst notlar:
- Windows'un kendi dosya açma/kaydetme penceresi açılırken arayüz 0,3–2 sn bekleyebiliyor (ilk açılışta en uzun). Bu pencere kurala göre arayüz iş parçacığında ve doğru sahip pencereyle açılmak zorunda; süre Windows kabuğuna ait, uygulama kodu bu sırada çalışmıyor.
- 100.000 sporcu kaydedildikten sonra ana sonuç tablosu bir kez yeniden yükleniyor (~0,5 sn). Bu, yarış açılışındaki mevcut davranış; bu revizyonda tasarım değiştirilmedi.
- Elle (fareyle) deneme yapılmadı; düğmeler UI Otomasyonu ile, dosya pencereleri Win32 iletileriyle sürüldü.
## T-018 — Revizyon 03: Tag List, sporcu eşleştirme, Excel/PDF (2026-12-03)

Otomatik testler: **218 / 218 geçti** (48 yeni; 3 eski test yeni şemaya/kurala uyarlandı: chip ID artık küçük harfe çevrilmiyor, şema 5 yükseltmesi).

| Konu | Doğrulanan |
|---|---|
| Tekrar eden chip okumaları | 4 kayıt → 2 benzersiz, 1 tekrar okutulan chip, 2 fazladan okuma; listeye bir kez; satır numaraları; büyük/küçük harf farkı aynı chip, ilk metin korunur |
| Aynı chip iki göğüs no / aynı göğüs no iki chip | Raporlanır; numara tahmin edilmez (boş bırakılır), chip kaybolmaz |
| Geçersiz ve boş kayıtlar, boş dosya | Satır numarasıyla rapor; listeye girmez; boş dosya hata verir; chip sütunu seçilmeden analiz yok; eski .xls açık mesajla reddedilir |
| Baştaki sıfırlar | `0007` ≠ `007` ≠ `7`; CSV ve XLSX'te metin olarak korunur; eşleştirmede tahminle birleştirilmez |
| Ayırıcı ve biçim | ; , Tab \| ve tek sütun otomatik algılanır; Excel benzeri .xlsx: paylaşılan/satır içi/zengin metin, sayı, tarih biçimleri (dd.MM.yyyy), Excel'in atladığı boş satırlar |
| Sporcu listesi | Başlık önerisi yalnızca bilinen adlardan; eksik göğüs no ve geçersiz chip = hata; ad/soyad/cinsiyet/doğum/mesafe = uyarı; dosyada tekrarlanan göğüs no; sayı olarak saklanmış göğüs no/chip uyarısı; yalnızca başlıklı dosya |
| Eşleştirme | Göğüs numarasıyla (ters sıralı listede de doğru); satır sırasıyla atama yapılmaz; eşleşmeyen sporcu ve eşleşmeyen chip ayrı; açık chip ile numarasız kaydın birleşmesi; aynı chip iki sporcuya atanamaz; kayıtlı chip ile farklı chip çakışması; tekrarlanan göğüs no ve geçersiz satır uygulanmaz; ek eşleştirme listesi yalnızca boş chipleri doldurur |
| Büyük listeler | 25.000 satırlık Tag List (24.000 benzersiz) ve 20.000 sporcu eşleştirmesi < 5 sn |
| Çalışma katmanı | Onay: tekil liste, özgün dosya ve saklanan kopya bayt bayt aynı, geçiş sayılmaz (ham kayıt 0); ikinci Tag List'te tekrar eklenmez; onay öncesi bilinmeyen chip onaydan sonra sporcuya bağlanır ve finisher olur (start yok → chip = gun, "*"); Excel eşleştirmesi kaydedilir, mesafe oluşturulur, geçişler bağlanır; numarasız kayıt birleştirilir; çakışan satır kaydedilmez |
| Dışa aktarma | Kapsamlar (tümü, mesafe, kategori, finisher, filtrelenmiş liste) ve sıralama; .xlsx sütunları ve değerleri (gun 0:40:05.00, chip 0:40:00.00, "*"), simülasyon sayfa adı |
| PDF | Dikey ve yatay A4: xref ofsetlerinin her biri doğru nesneyi gösterir, akış uzunlukları, gömülü alt küme yazı tipleri, sayfa sayısı ≥ 2; her sayfada yarış adı, sonuç türü, logo ve "Sayfa X / Y"; ToUnicode ile metin çıkarma: Türkçe karakterler (ĞİŞÇÖÜ) ve tüm başlıklar; eşlenmemiş glif yok; simülasyon uyarısı. Yazı tipi alt kümesi geçerli TrueType olarak yeniden okunur |

Uygulama içi doğrulama (`--demo 300 --r03`, yayın EXE'si 0.6.0): Tag List kontrolü (13 kayıt, 9 benzersiz, 2 tekrar, 3 fazladan, 1 geçersiz, 2 boş, 1+1 çakışma), onay (6 eklendi, 3 zaten kayıtlı), özgün dosya değişmedi, eşleştirme (2 eşleşen, 1 chipsiz, 2 tekrarlı göğüs no, 1 geçersiz), kayıt, koşu listesi 307/307 ve isim uydurulmadı, aynı chip bir kez, Excel/PDF üretimi, Dışa Aktar ve Veri pencereleri: **12/12 OK**. Aynı çalıştırmada eski iletişim pencereleri testi 17/17 açıldı (önceki revizyonlar bozulmadı). Üretilen PDF'ler Windows'un kendi PDF motoruyla (Windows.Data.Pdf) açılıp görüntülendi: dikey 7 sayfa, yatay 11 sayfa, Türkçe karakterler doğru.

**Bulunan ve düzeltilen hata:** Koşu Listesi tablosu beyaz zeminde açık yazıyla çıkıyordu (koyu tema satır stili eksikti); satır stili Canlı Geçişler tablosuyla aynı yapıldı, görüntüyle doğrulandı.

| EXE 0.6.0 | `dist\TimingControlCenter-0.6.0.exe` (= `dist\TimingControlCenter.exe`), 60,4 MB, SHA-256 `B508BF9FB674B6AA7C2DE31DD2584DD370279082391EFEDAD113719EC6506BF8` | Geçti |
|---|---|---|

Görüntüler: `docs/ekran-taglist-kontrol.png`, `docs/ekran-sporcu-eslestirme.png`, `docs/ekran-kosu-listesi.png`, `docs/ornek-sonuc-pdf.png`.

Elle denenmeyenler: gerçek Tag List ve gerçek sporcu Excel'i (henüz paylaşılmadı); pencerelerde fareyle tıklama (tanılama aynı kod yollarını çağırdı; Onayla düğmeleri ve dosya seçme pencereleri tıklanmadı); "Seçili chipi seçili sporcuya ata" ve tablo hücresinde elle düzeltme; Excel dosyasının gerçek Microsoft Excel'de açılması (biçim testle doğrulandı); logolu PDF'in görüntüsü (logo testle doğrulandı, görüntülenmedi); yazıcıdan çıktı.

## T-017 — Sürüm 0.5.1: chip time kuralı (2026-12-03)

| Konu | Doğrulanan | Sonuç |
|---|---|---|
| Kural | Start okuması yoksa Canlı Geçişler'de ara nokta ve finish için chip time = gun time, işaretli; start varsa işaret yok; finish satırı sonuç tablosuyla aynı | 2 test (1 yeni, 1 güncellendi) |
| Toplam | | **170 / 170** |
| Pencereler (`--ops`, yayın EXE'si) | Chip time ve "*" işareti sonuç tablosuyla aynı; diğer 12 kontrol de OK | 13/13 OK |
| EXE 0.5.1 | `dist\TimingControlCenter-0.5.1.exe` (= `dist\TimingControlCenter.exe`), SHA-256 `453D84C411385CC3AEA17058B56192A2C589D158D62DDDFC3776650966217E55` | Geçti |

## T-016 — Revizyon 02: Bağımsız operasyon pencereleri (2026-12-02)

| Konu | Doğrulanan | Sonuç |
|---|---|---|
| Canlı geçiş izleyicisi (`LivePassTracker`) | Aynı geçişin tekrar okumaları yeni finish üretmez; start yoksa chip time boş; gun verilmeden finish geçerli sayılmaz, gun verilince bir kez finish olur; tur tamamlanmadan finish geçerli değil; gun öncesi finish sayılmaz; ara nokta bilgileri; açılışta mevcut geçişler sırayla | 7 test geçti |
| Şema 4 | Bilgisayar adı / IP / atanan yarış alanları; şema 1 ve 2 dosyaları yükseltilir, veri korunur; reader bazlı son okuma ve sayaç | 2 test eklendi, 2 test güncellendi |
| Çalışma katmanı | Simülasyonda reader sayaçları = ham kayıt sayısı; olay kaydında bağlantı olayları; her finisher için tek finish satırı; gun/chip motorla aynı; yeniden açılışta sayaçlar ham kayıtlardan | 1 test geçti |
| Toplam | | **169 / 169** |
| Pencereler (`--ops`, 400 sporcu, 20 sanal reader, ×400 hız) | 4 bağımsız pencere (sahipsiz, görev çubuğunda, boyutlandırılabilir); her pencereden tek kopya; 20 reader tabloda; bağlı olmayan reader ve doğrulanmamış bilgisayar Online gösterilmiyor; sayaçlar ham kayıtlarla aynı (7.807); 126 finisher = 126 finish satırı; geçerli olmayan satırda FINISHED yok; sıralama motorla aynı; en yeni en üstte | 14/14 OK |
| Gerileme | İletişim pencereleri 17/17 açıldı; senaryo testi 12/12; beş sekme görüntülendi | Geçti |
| EXE 0.5.0 | `dist\TimingControlCenter-0.5.0.exe` (= `dist\TimingControlCenter.exe`), SHA-256 `0B3F4885562A5C23B53CC76CF8AC6204205BC6C3958980FC6326ED46E7E9A14C`; yayın EXE'siyle `--ops` 14/14 OK | Geçti |

Görüntüler: `docs/ekran-reader-yonetimi.png`, `docs/ekran-canli-gecisler.png`, `docs/ekran-genel-dashboard.png`, `docs/ekran-reader-dashboard.png`.

Elle denenmeyenler: pencereleri gerçekten ikinci bir monitöre taşımak (bu bilgisayarda tek ekranla sınandı; pencereler sahipsiz ve serbest konumlu olduğu için Windows taşımaya izin verir); kontrol noktası düzenleyicisinde ekle/taşı/sil düğmeleri (arkasındaki `SavePoint`/`DeletePoint` testli, pencere uçtan uca tıklanarak sınanmadı); fiziksel reader ile Online/Offline geçişi. Simülatör her sporcuya start okuması ürettiği için "start yok → chip time boş" durumu arayüzde değil birim testinde doğrulandı.

## T-015 — Revizyon 01: Yeni Yarış ve Tag List (2026-12-02)

| Konu | Doğrulanan | Sonuç |
|---|---|---|
| Ön inceleme | Satırlar değiştirilmeden alınır (baştaki sıfırlar, boşluklar korunur); CRLF/LF/CR; `0123`, `123`, `00123` ayrı kayıt sayılır; yinelenenler satır numarasıyla; boş satırlar sayılmaz; denetim karakterli satır bildirilir ama atılmaz; UTF-8 BOM ve Windows-1254 doğru çözülür; SHA-256 | 6 test geçti |
| Saklama | Tag List yarış dosyasında bayt bayt aynı; özgün dosyanın içeriği ve değiştirilme zamanı değişmez; yarış yeniden açılınca kayıt ve içerik yerinde; saklanan içerik UPDATE ile değiştirilemez | 2 test geçti |
| Doğrulama | Olmayan / boş dosya reddedilir; salt okunur modda yüklenemez | 1 test geçti |
| Şema | Şema 2 dosyası açılırken Tag List tablosu eklenir | 1 test geçti |
| Toplam | | **160 / 160** |
| Pencereler | Yeni Yarış, Tag List özeti ve Test Modülü açılıp görüntülendi (18 pencere, 0 hata) | Geçti |
| EXE 0.4.1 | `dist\TimingControlCenter-0.4.1.exe`, SHA-256 `3CF35249928AA0DFE03DEBB1A6A32AB7A5C2BAF1A14A649DD81FF6CA685AE66E`; senaryo testi 12/12 | Geçti |

Elle denenmeyenler: Yeni Yarış penceresinde dosya seçip **Yarış Oluştur**'a basmak (bu yol arayüzden uçtan uca sınanmadı; arkasındaki `AttachTagList` testli), gerçek bir Tag List dosyası (henüz paylaşılmadı).

## T-014 — Sürüm 0.4.0 yük testi ve EXE (2026-12-02)

Tam çıktı: `docs/yuk-testi-sonucu.txt`. Örnek veri artık 10 zaman noktası ve 20 sanal reader içerdiği için ölçümler 0.3.0'dan biraz farklıdır.

| Ölçüm | Sonuç |
|---|---|
| 10.000.000 ham okuma: üret + çözümle + diske yaz + motora uygula | 74,9 sn (ortalama 133.582 satır/sn; en düşük 5 sn'lik dilim 83.775 satır/sn) |
| 100.000 sporcu: ilk tam sonuç hesabı ve sıralama | 422 ms |
| Artımlı hesap (1 yeni geçiş) | 0,03 ms |
| Yeniden açma: 10 milyon okumadan sonuçları baştan kurma | 11,3 sn; finish sayısı birebir aynı (96.925); bütünlük `ok` |
| 20 reader × 50.000 satır (TCP, uçtan uca), Tag Threads 1 / 3 / 6 | 21,3 / 20,9 / 20,7 sn; üçünde de 1.000.000 / 1.000.000, kayıp yok, reader'lara 0 bayt |
| Bellek | 393–431 MB |

| EXE | Değer |
|---|---|
| Dosya | `dist\TimingControlCenter.exe` (0.4.0), 60,3 MB, tek dosya, win-x64 |
| SHA-256 | `CF04B3CF838579FC9773BA56BFE1CD720CF0D1CC5D39B8621C1B06DA672BE363` |
| Doğrulama | .NET kurulu değilmiş gibi çalıştırıldı: 24.000 sporcu, 20 sanal reader; senaryo testi 12/12, 16 pencere, olay kaydında 0 hata |

## T-013 — Sürüm 0.4.0: yeni ana pencere ve simülasyon senaryoları (2026-12-02)

### Otomatik testler (12 yeni; toplam 150, hepsi geçti)

| Konu | Doğrulanan |
|---|---|
| Örnek veri | 20 sanal reader, hepsi adressiz ("simülatör"); 10 zaman noktası; her noktada en az bir reader |
| Kesinti senaryosu | Sanal reader'da kesinti → hata sayısı artar → otomatik yeniden bağlanır; "Tümünü Kes" sonrası bağlı reader 0, yeni satır gelmez |
| Bilinmeyen chip senaryosu | 4 bilinmeyen chip sayılır; her birinin ham kaydı saklanır |
| Senaryo koruması | Gerçek yarışta senaryolar reddedilir |
| Gun / chip time | Simülasyonda en az 30 finisher için: gun = finish − start, chip = finish − chip start, chip ≤ gun, finish zamanı finish geçişinin ilk görülmesi |
| Excel | Geçerli zip/XML; baştaki sıfırlar korunur; özel karakterler kaçışlı; sayfa adı temizlenir; sütun adları (A, Z, AA, ZZ, AAA); sporcular verilen sırayla yazılır |

### EXE içi senaryo testi (`--scenarios`, 24.000 sporcu, 20 sanal reader, 300× simülasyon saati)

| # | Denetim | Sonuç |
|---|---|---|
| 1 | 20 sanal reader tanımlı | Geçti |
| 2 | Tüm reader'lar bağlı (20/20) | Geçti |
| 3 | Bağlantı kesintisi algılanır, otomatik yeniden bağlanılır | Geçti (≈1,3 sn) |
| 4 | Yeniden bağlandıktan sonra okuma sürer | Geçti |
| 5 | Kesinti ve yeniden bağlanma uyarı olarak kaydedilir | Geçti |
| 6 | 5 bilinmeyen chip sayılır | Geçti |
| 7 | Bilinmeyen chip uyarısı kaydedilir | Geçti |
| 8 | Bilinmeyen chip ham kaydı saklanır | Geçti |
| 9 | Gun/chip time tüm finisherlarda geçişlerle tutarlı | Geçti (6.649 finisher, 0 hata) |
| 10 | Her mesafede sıralama 1'den başlayıp boşluksuz | Geçti |
| 11 | Bağlantılar kesilince kuyruk boşalır, veritabanı bütünlüğü "ok" | Geçti (446.504 ham kayıt) |
| 12 | Her ham kayıt ya sporcuya işlendi ya da bilinmeyen/geçersiz sayıldı | Geçti (446.504 = 446.494 + 10 + 0) |

Aynı çalıştırmada Ayarlar öz sınaması 10/10 geçti; olay kaydında 0 hata.

### Arayüz doğrulaması (`--tabs`, `--dialogs`)

- Beş sekmenin görüntüsü alındı (`docs/ekran-*.png`).
- 16 iletişim penceresi açılıp hatasız kapandı (yeni: Yarışlar, Raporlar, cihaz detayı, Reader Yönetimi).
- **Bulunan ve düzeltilen hata:** süzgeç açılır kutularında seçim 0 olduğu hâlde metin boş görünüyordu (WPF, aynı liste temizlenip doldurulunca seçim kutusunu yenilemiyor). Liste her yüklemede yeni nesne yapıldı; tanılamayla doğrulandı.
- 24.000 sporcuda: oluşturma + tablo 0,6 sn; sıralama 12–54 ms; arama 29 ms; 16 saniyede 394.208 okuma işlendi, bekleyen 0.

### Elle denenmeyenler (0.4.0)

Sütunları fareyle sürükleme, sütun genişliğini çekme ve kapat-aç sonrası korunması (kod yolu otomatik test edilmedi; ayar alanlarının kaydı test edildi), sağ tık menüsündeki toplu DNS/DNF/DSQ, seçim kutusu başlığından tümünü seçme, navigasyonu daraltma, Excel dosyasının gerçek Excel'de açılması (dosya biçimi testle doğrulandı, Excel yazılımı bu bilgisayarda denenmedi), Reader Yönetimi ve cihaz detayında düğmelere tıklama.

## Bilinen sınırlamalar

- Tema ve ana veri klasörü değişikliği yeniden başlatma gerektirir; klasör değişince mevcut yarış dosyaları taşınmaz.
- Daha az ondalık basamak seçildiğinde süreler yuvarlanmaz, kesilerek gösterilir.
- Otomatik yedekleme her seferinde tam kopya alır; 1 GB'lık yarışta süresi ölçülmedi.
- "Raw / First Seen / Last Seen" seçimi akış türünü ve önerilen portu kaydeder; program her iki akışın satırlarını da çözümler. Yalnızca FS ya da yalnızca LS kullanma seçeneği yok.
- Sıralama canlı değildir: değerler satırlarda canlı güncellenir, ancak satırların sırası ve süzgeç **Yenile** ya da başlığa yeniden tıklama ile tazelenir.
- Genel ve kategori sıralaması gun time'a göredir (chip time'a göre sıralama seçeneği yok).
- Start ve finish aynı halıdaysa (tek nokta) desteklenmez; ayrı zaman noktaları gerekir.
- Manuel Start saati bilgisayar saatinden önerilir; reader saatiyle farkı varsa süreler o kadar kayar. Reader saatini okuyup karşılaştırma henüz yok.
- Manuel zamanı arayüzden iptal etme düğmesi yok (veritabanı düzeyinde iptal desteği var).
- Zaman noktası düzenleme/silme ekranı yok (yalnızca ara nokta ekleme).
- FS/LS ekinin LRC'ye dahil olup olmadığı bilinmiyor; gerçek 10200 verisiyle teyit edilecek.
- Reader zamanında yüzyıl 2000 varsayılır; saat dilimi bilgisi yoktur. Gece yarısını geçen yarışlarda Manuel Start/Zaman pencereleri günü "bugün" kabul eder.
- EXE dijital olarak imzalı değil.
