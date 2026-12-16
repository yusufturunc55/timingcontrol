# TEST_REPORT.md — Test Kayıtları

Son güncelleme: 2026-12-16 · Sürüm 0.16.6

## Özet

| Konu | Durum |
|---|---|
| Derleme | 0 hata, 0 uyarı |
| Otomatik testler | **1325 / 1325 geçti** (son: T-103 kalite kapısı, 9 aşama; gerçek yarışların geçici kopyası dahil) |
| Arayüz tanılamaları (gerçek WPF pencereleri, programdan üretilen olaylar) | **29 / 29 geçti** + YBT Client 43 / 43 (T-103) |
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

## T-123 — Revizyon 107: saat eşitlemesinde Dashboard yöntemi, 10 dakikalık uyarının kök nedeni, sürüm 0.16.6 (2026-12-16)

- **Kök neden kanıtı (kullanıcı günlükleri, 14–16.12.2026, yalnızca okundu):** metin getdate 2.253 başarılı ölçüm (ort. gidiş-dönüş 43 ms, en çok 147 ms), 7 metin getdate zaman aşımı (hepsi ilk yeniden denemede başarılı), IP-X Get-Date 36 deneme 0 yanıt — 10 dakikalık "1 sn içinde yanıt vermedi" satırları bu denemelerdi.
- **Dashboard 3.1.0.0 (salt okunur IL):** Set Time = tek `ab000701…` (Elite: 9999), ayrı ses komutu yok. Protokol §7.7 / §7.13 / §7.23 kalıcı IO / bip ayarları — kullanılmadı.
- **Revizyon 103 sayacı (günlük):** 0.16.2 / 0.16.3 / 0.16.5'in her açılışında 2 satır (10 dk arayla) sonra kesildi — sayaç süreç içinde çalışıyordu ama bellekteydi; kalıcı yöntem kaydı eklendi.
- **Otomatik:** `Revizyon107SaatEsitlemeBipTests` 13 / 13 (kalıcılık testleriyle); saat regresyonları + mimari kurallar (R49 / R63 / R65 / R71 / R99–R107) 93 / 93; Agent.Tests 101 / 101 (kalıcı kayıt sonrası); tam takım 1449 / 1449 (Racing 178, Protocol 72, Storage 63, Reader 15, Server 116, Agent 101, App 904); Client `--diag` 73 / 73. İlk aşama: R107 testleri 8 / 8; saat regresyonları (R63 / R65 / R99–R107) 66 / 66; tam takım (commit öncesi, R106 kalite kapısıyla eşzamanlı): Racing 178, Protocol 72, Storage 63, Reader 15, Server 116, App 899 geçti; Agent 100 / 101 — `Revizyon70EslestirmeTests.Sunucu_adresi_degisince_eslestirme_kullanilmaz_ve_cevrimdisi_gosterilir` bir kez başarısız, tek başına 3 / 3 ve Agent takımı ayrıca 101 / 101 geçti (aralıklı; R107 eşleştirme koduna dokunmadı; kök nedeni kanıtlanmadı, kalite kapısında izlenecek).
- **Kalite kapısı (Revizyon 107, commit 3c25857):** GEÇTİ — 9 / 9 aşama, 1580 / 1580 otomatik test; rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261216-183913`; `dist\YBT-0.16.6.exe`, `dist\YBT-Client-Setup-0.16.6.exe`; etiket `v0.16.6`.
- **Kalite kapısı (Revizyon 106, commit 016bd5e):** GEÇTİ — 1567 / 1567; rapor `20261216-172706`; `dist\YBT-0.16.5.exe`; etiket `v0.16.5`.
- **Docker ybt-test (127.0.0.1:8089):** 0.16.3 → 0.16.6 güncellendi (geri dönüş imajı `ybt-server:onceki-ybt-test`), `tools\docker-testleri.ps1` 135 / 135. Sunucu kodu R105–R107'de değişmedi. Canlı ybt-dev (8088) GÜNCELLENMEDİ.
- **Doğrulanmadı:** gerçek reader'da iki kısa bip (Adım 12), 60 dk periyodik denetim (Adım 11).

## T-122 — Revizyon 106: kontrol portunda başka program uyarısı, sürüm 0.16.5 (2026-12-16)

- **Otomatik:** `Revizyon106CiftBaglantiTests` 5 / 5 (sahte reader yanıtları bütün bağlantılara yazar — `BroadcastReplies`); saat regresyonları (R63 / R65 / R99–R104) 67 / 67; Agent.Tests 101 / 101; Client `--diag` 73 / 73.
- **Doğrulanmadı:** gerçek reader + açık iPicoWiz / IPICO Dashboard (Adım 10).

## T-121 — Revizyon 105: kalite kapısı aralıklı hataları, sürüm 0.16.4 (2026-12-16)

- **Kanıt (Client):** Revizyon 104 kapısının 2. çalıştırmasında Client tanılaması 15:42:14'te merkezi kapattı; Agent günlüğü heartbeat hatasını (15:42:14) ve "Unreachable"ı (15:42:56) yazdı, ama Client ekranı 15:43:27'ye kadar hiç değişmedi (siyah / Agent yok ekran görüntüleri birebir aynı), Agent durduktan sonraki elle yenileme `Error`'ı güncellemedi ve Client günlüğünde hata yok → yenileme kilidi tutulu. Süre sınırı olmayan tek adım Windows hizmet sorgusu; Sistem günlüğünde o aralıkta SCM olayı yok, yük altında 4 / 4 ve tek başına 3 / 3 yeniden üretilemedi → askıda kalan bileşen KANITLANAMADI; tasarım açığı (kilit + sınırsız adım) düzeltildi ve günlüğe bağlandı.
- **Kanıt (Revizyon 10 testi):** `SaveCourse` sonucu yalnızca "kirli" işaretler, hesap 300 ms'lik arka plan döngüsünde (`RecalcLoopAsync`); test bekletmeden okuyordu.
- **Otomatik:** Client `--diag` 70 / 70 (2 yeni); `Revizyon10AppTests` 6 / 6.
- **Kalite kapısı (temiz çalışma ağacı, ff0a5d3):** 9 / 9 aşama GEÇTİ, ilk çalıştırmada; otomatik testler 1562 / 1562; rapor `kalite-kapisi\20261216-164938`. `dist\YBT-0.16.4.exe`, `dist\YBT-Client-Setup-0.16.4.exe`, etiket `v0.16.4`.
- **Docker:** sunucu kodu değişmedi; ybt-test güncellemesi Revizyon 106 ile birlikte yapılacak.

## T-120 — Revizyon 104: reader veri portu komut kanalı denemesi, sürüm 0.16.3 (2026-12-16)

- **Belge incelemesi:** IPICO Reader Serial Protocol v1.00 — çip kaydı, komut / yanıt çerçevesi, LRC, Get / Set Date, Aux / darbe, istatistik, IO, TTO; YBT ile karşılaştırma `docs/IPICO_SERI_PROTOKOL_ANALIZI.md`. Belgedeki çip satırı örneği YBT ayrıştırıcısında geçerli (LRC doğru, 10 ms korunur).
- **Gerçek günlük (salt okunur):** Finish R01 9999'da `ab00000222`'ye 23+ denemede yanıt / hata çerçevesi yok; metin `getdate` yanıtlanıyor.
- **Otomatik testler:** `Revizyon104VeriPortuDenemeTests` 7 / 7 (sahte reader'lar); aşağıda kapı sonucu.
- **Kalite kapısı (temiz çalışma ağacı, commit `17b2f58`):** üçüncü çalıştırmada GEÇTİ 9/9, otomatik testler 1562 / 1562 (rapor `kalite-kapisi\20261216-154711`). İlk iki çalıştırma bu revizyonla ilgisiz iki farklı zamanlama hatasında durdu: (1) 5. aşamada `Revizyon10AppTests.Yalnizca_km_ve_sira_degisince_sonuclar_degismez` (Mat Time önce boş, sonra 00:39:55) — tek başına 6 / 6 geçti; (2) 6. aşamada YBT Client `--diag` "merkez kesildi" bildirimi 60 sn içinde görünmedi ve ardından gelen 3 adım — tek başına 3 / 3 (68 / 68) geçti. Sınırlar ve testler değiştirilmedi; kök nedenleri araştırılmadı (açık iş). `dist\YBT-0.16.3.exe`, `dist\YBT-Client-Setup-0.16.3.exe`, etiket `v0.16.3`.
- **Docker ybt-test:** 0.16.2 → 0.16.3 (önce yedek), `tools\docker-testleri.ps1` 135 / 135. Canlı ybt-dev güncellenmedi.
- **Doğrulanmamış:** gerçek reader'da veri portu denemesi (kullanıcı çalıştırır).

## T-119 — Revizyon 103: bağımsız mesafe startları, saha GEÇEN SPORCU, reader saat / bağlantı kök nedenleri, sürüm 0.16.2 (2026-12-16)

- **Kanıt (gerçek günlük `tcc-20261215.log`, salt okunur):** 22:35:04 5K START ile "Genel" grubu birlikte başlatıldı (grup 5K + 10K sporcuları) → 10K 5K saatinden; canlı anlık görüntü merkeze 404 / 403 ile hiç ulaşmadı (Client sayacı); "SAAT FARKI" uyarıları −1,07 … −0,68 sn, aynı anda doğrudan ölçüm reader'ı NTP'ye eşit buldu (Windows ~+0,63 sn); IP-X Get-Date 0 başarı / 23 yanıtsız; 12 yanıtsız saat ölçümü, 35 meşgul yanıtı, 1329 başarılı ölçüm.
- **Windows Sistem günlüğü (salt okunur):** 14–16.12 arasında 48 Ethernet "link is disconnected" olayı, yeniden bağlanma 10 Mbps / 100 Mbps / 1 Gbps; YBT veri + kontrol kopmaları (23:37:48, 23:51:22) ile saniyesi saniyesine örtüşme. `w32tm /stripchart` (TÜBİTAK UME): Windows ~0,35 sn ileride.
- **Otomatik testler (Debug, kapı öncesi):** bütün çözüm 1424 / 1424 (Racing 178, Protocol 72, Storage 63, Reader 15, Server 116, Agent 101, App 879); belge güncellemesinden sonra yeniden çalıştırıldı (aşağıda kapı sonucu).
- **Kalite kapısı (temiz çalışma ağacı, commit `82961b1`):** GEÇTİ 9/9, otomatik testler 1555 / 1555; ilk denemede 6. aşamada `--r83` "ana pencere yanıt veriyor" 778 ms (eşik 500 ms) ile durdu — tek başına üç çalıştırmada 53 / 2 / 1 ms; eşik değiştirilmeden yeniden çalıştırılan kapı geçti (yük kaynaklı tek seferlik ölçüm). `dist\YBT-0.16.2.exe`, `dist\YBT-Client-Setup-0.16.2.exe` (kurum içi sertifikayla imzalı; bu bilgisayar sertifikaya güvenmiyor), etiket `v0.16.2`.
- **Docker ybt-test:** 0.16.1 → 0.16.2 (önce yedek; geçiş 12 gerçek PostgreSQL'de uygulandı), `tools\docker-testleri.ps1` 135 / 135. Canlı ybt-dev güncellenmedi.
- **Doğrulanmamış:** gerçek reader'da 60 dk `--reader-kararlilik` (kullanıcı çalıştırır), Ethernet kopmalarının kablo / switch / ağ kartı kaynağı (kullanıcı tarafı), SPOR-COM1'de yerel sayaç, bip; canlı ybt-dev güncellenmedi.

## T-118 — Revizyon 102: evrensel reader veri bağlantısı standardı, sürüm 0.16.1 (2026-12-15)

- **Gerçek günlük (`tcc-20261215.log`):** 20:40–21:30 arasında 13 kopma, hepsi "Unable to read data from the transport connection" + WSAETIMEDOUT (ilki WSAECONNABORTED), aralıklar 26 sn – 12 dk, her biri ~1 sn'de yeniden bağlandı; kopma anlarında 9999 saat ölçümleri başarılı.
- **Gerçek reader salt dinleme ölçümü (172.29.7.10:10000, reader'a bayt yazılmadı, kontrol portuna bağlanılmadı, 30 dk, aynı anda kullanıcının YBT.exe'si de bağlıydı):**
- 21:32:50–22:02:50: eski ayar (10 sn + 3 × 5 sn), yeni ayar (20 sn + 10 × 4 sn) ve keepalive'sız bağlantının HİÇBİRİ kopmadı (0 / 0 / 0; chip okutulmadı, 0 satır). Aynı pencerede kullanıcının YBT.exe'si de kendiliğinden kopmadı (21:46:48'deki tek olay elle bağlantı kesme). Sorun bu 30 dk'da TEKRARLANMADI; bu ölçüm yeni ayarın kopmaları önlediğini KANITLAMAZ, yalnızca yeni ayarın bağlantıyı bozmadığını gösterir.
  - Neden çıkarımı (kanıta dayalı): YBT veri portuna hiç veri yazmadığından Windows'un gönderdiği tek paket canlılık yoklamasıdır; okuma zaman aşımı da tanımlı değildi. Bu durumda okumanın WSAETIMEDOUT ile bitmesinin tek yolu canlılık yoklamalarının yanıtsız kalmasıdır → kesen, sert keepalive ayarıydı. Yoklamaların zaman zaman neden yanıtsız kaldığı (reader TCP yığını / ağ) paket yakalama olmadan bilinmiyor.
- **App.Tests:** `Revizyon102ReaderBaglantiTests` 6 / 6, `Revizyon102SaatVeriAyrimiTests` 1 / 1; bağlantı regresyonu (`EventRuntimeTests`, `Revizyon04`, `Revizyon33Spiker`, `Revizyon44`, `Revizyon49CanliKayit`, `Revizyon49TumunuBagla`, `Revizyon50`, `Revizyon94`, `SettingsRuntimeTests`) geçti; Agent.Tests 95 / 95.
- **Kalite kapısı (temiz çalışma ağacı, commit 9bdb22b):** GEÇTİ — 9/9 aşama, 1537 / 1537 otomatik test; `dist\YBT-0.16.1.exe`, `dist\YBT-Client-Setup-0.16.1.exe` (YBT kurum içi sertifikasıyla imzalı — Windows güvenilir yayıncı DEĞİL). Etiket `v0.16.1`.
- **Docker ybt-test (127.0.0.1:8089):** önce yedek, 0.16.0 → 0.16.1; `tools\docker-testleri.ps1` 135 / 135. Canlı ybt-dev (8088) GÜNCELLENMEDİ.
- **Doğrulanmamış:** 0.16.1 ile gerçek reader'da 5 / 15 / 30 / 60 dk chip'siz bekleme, gerçek Ethernet kesintisi ve kablo takılınca yeniden bağlanma, birden çok gerçek reader / saha bilgisayarı / SPOR-COM1 Agent, 20 bilgisayar + 20 gerçek reader, bip — `docs/READER_SAAT_DONANIM_TESTI.md` Adım 7.

## T-117 — Revizyon 101: "perl server down" zaman eşitleme hatası ve kontrol portu komut yönetimi, sürüm 0.16.0 (2026-12-15)

- **Gerçek günlük analizi (`tcc-20261215.log`, Finish R01):** 20:36–20:38 veri portu reddi / ulaşılamama (reader yeniden başlıyor), 20:38:41 yeniden bağlantı, 20:38:43 ilk ölçümde help ve IP-X'e "Sorry, perl server down, try again later", 20:38:44–45 iki getdate zaman aşımı, 20:38:58'den sonra getdate ölçümleri normal (±46 ms); sonraki her Zamanı Eşitle 0 sorguyla, setdate göndermeden "help setdate: YOK" ile reddedildi → kök neden geçici yanıtın help önbelleğine kalıcı yazılması.
- **Dashboard incelemesi (IL):** `BTN_SetTime_Click` → `SetDateCmndString = Ipico.GetSetDateCmnd(şimdi + 1 sn)`, `SetTimeTimer` saniye sınırında `SetReaderTime` → tek `Send(SetDateCmndString + "\r\n")` (ReaderType 1 → kontrol portu, diğer → veri portu). Ayrı ses / buzzer komutu yok; perl down işlemesi yok.
- **App.Tests:** yeni `Revizyon101PerlServerDownTests` 8 / 8 (sahte sunucu `BusyReplies`). `Revizyon54|63|65|79|98|99|100` App 66 / 66; Agent `Revizyon71|96|98|99` 13 / 13.
- **Kalite kapısı (temiz çalışma ağacı, commit 221a8ce):** GEÇTİ — 9/9 aşama, 1530 / 1530 otomatik test, arayüz tanılamaları ve veri güvenliği (233 / 233) dahil; `dist\YBT-0.16.0.exe`, `dist\YBT-Client-Setup-0.16.0.exe` (YBT kurum içi sertifikasıyla imzalı — Windows güvenilir yayıncı DEĞİL), `C:\YBT-Client-Deploy`, `C:\YBT-Server-Deploy`. Etiket `v0.16.0`.
- **Docker ybt-test (127.0.0.1:8089):** önce yedek, 0.15.9 → 0.16.0; `tools\docker-testleri.ps1` 135 / 135. Canlı ybt-dev (8088) GÜNCELLENMEDİ.
- **Doğrulanmamış:** gerçek reader'da geçici hata sonrası davranış, iki kısa bip (IP-X ve metin setdate yollarında; YBT.exe, Client / Agent, Web Admin uzaktan), SPOR-COM1 — kullanıcı adımları `docs/READER_SAAT_DONANIM_TESTI.md` Adım 6.

## T-116 — Revizyon 100: IPICO Dashboard referansıyla reader zaman eşitleme, sürüm 0.15.9 (2026-12-15)

- **IPICO Dashboard incelemesi (değiştirilmeden, çalıştırılmadan; IL kodu):** saat okuma `ab00000222` (bağlanınca + 2 sn'de bir, 3 okumadan sonra 30 sn), yanıt alanları yy MM dd gün HH mm ss + yüzde bir saniye (Dashboard LRC denetlemez); saat ayarı `ab000701` + yyMMdd + gün + HHmmss + LRC (karakter toplamı, son iki onaltılık hane), yerel milisaniye ≈ 920'de bir sonraki saniye için gönderilir; reader `…000121` ile onaylar, Dashboard 200 ms sonra yeniden okur. Fark = reader − Windows saati (NTP yok). Ayrı bip / buzzer komutu bulunmadı.
- **Gerçek günlük analizi (`tcc-20261215.log`, Finish R01, 814 ölçüm):** yarı genişlik ortancası ±47 ms; ardışık ölçümler ±42–45 ms sallanıyor, ara sıra ±80–138 ms; bilgisayar saati NTP'ye göre +0,75 … +0,94 sn ileri ve kayıyor; hesaplanan reader − NTP −11 … +174 ms testere dişi, NTP yenilenince / yeniden bağlanınca sıfırlanıyor → kök neden ölçüm (tekdüze çizgi) ile NTP farkının (duvar saati) karıştırılması; düzeltildi. 0.15.8 açıldıktan sonra (39 ölçüm) karar değişimi günlüğe düşmedi.
- **App.Tests:** yeni `Revizyon100DashboardSaatTests` 8 / 8 (sahte sunucu IP-X kipi). `Revizyon54|63|65|71|79|81|98|99` App 70 / 70 (iki salt okunur komut denetimi IP-X okumasını da kabul edecek şekilde güncellendi — saat ayarlanmadığı denetimi korunur); Agent `Revizyon71|98|99` 11 / 11.
- **Kalite kapısı:** GEÇTİ — commit 3364ef7, temiz ayrı çalışma klasöründe, 9 / 9 aşama, otomatik testler 1522 / 1522; `dist\YBT-0.15.9.exe` (etiket `v0.15.9`), `YBT-Client-Setup-0.15.9.exe` (kurum içi sertifikayla imzalı; bu bilgisayar sertifikaya güvenmiyor — beklenen), `YBT.Server-linux-x64.tar.gz` (0.15.9); `C:\YBT-Client-Deploy` ve `C:\YBT-Server-Deploy` güncellendi. Docker ybt-test 0.15.8 → 0.15.9 (önce yedek), `tools\docker-testleri.ps1` 135 / 135. Canlı ybt-dev GÜNCELLENMEDİ (0.15.7; kullanıcı onayı gerekir).
- **Kalite kapısı 1. deneme (9f9add0):** 7. aşamada `Revizyon85GercekYarisTests` bugünkü gerçek yarış kopyasında (`15ARALIK`) başarısız; aynı kopyada R99 kodu da aynı şekilde başarısız (R100'den bağımsız). Kök neden testte: yarışta iki mesafeyi (5K + 10K) kapsayan "Genel" grubunun kendi resmi startı var (10K start saati); motor kuralı gereği 5K sporcularının resmi startı grup startı, test ise mesafenin startını varsayıyordu. Test `GetOfficialStart` kullanacak şekilde düzeltildi (ürün davranışı değişmedi). Kullanıcıya bildirildi: bu yarışta 5K sporcuları 10K start saatinden hesaplanıyor (14,7 sn fark).
- **Doğrulanmamış:** gerçek reader'da IP-X desteği ve gerçek hassasiyet (reader'ın IP-X işleme süresi bilinmiyor), eşitleme sonrası bip, Dashboard ile karşılaştırma, SPOR-COM1 Client / Agent — kullanıcı adımları `docs/READER_SAAT_DONANIM_TESTI.md`.

## T-115 — Revizyon 99: YBT Client zaman eşitleme, GEÇEN SPORCU, ekran boyutlandırma, sürüm 0.15.8 (2026-12-15)

- **Kalite kapısı:** GEÇTİ — commit 3ab2e4f, temiz ayrı çalışma klasöründe, 9 / 9 aşama, otomatik testler 1514 / 1514; `dist\YBT-0.15.8.exe` (etiket `v0.15.8`), `YBT-Client-Setup-0.15.8.exe` (kurum içi sertifikayla imzalı; bu bilgisayar sertifikaya güvenmiyor — beklenen), `YBT.Server-linux-x64.tar.gz` (0.15.8). Docker ybt-test 0.15.7 → 0.15.8 (önce yedek), `tools\docker-testleri.ps1` 135 / 135. Canlı ybt-dev GÜNCELLENMEDİ (0.15.7; kullanıcı onayı gerekir).
- **Geliştirme ağacında tam paket:** Racing 178, Protocol 72, Storage 63, Reader 15, Server 113, App 847, Agent 95 — hepsi geçti. İlk koşuda 3 statik App testi belgeler henüz yazılmadığı için (sürüm başlığı) ve `Revizyon92AktarimTests` yük altında başarısızdı; belgelerden sonra statik testler 11 / 11. R92 kök nedeni testte: Agent'ın "çevrimdışı" sayılması için son başarılı heartbeat'ten 30 sn (OnlineWindow) geçmesi gerekiyor, test de 30 sn bekliyordu → paralel yükte sınırda; test donanımında OnlineWindow 5 sn (ürün davranışı değişmedi), Agent 95 / 95.
- **App.Tests:** yeni `Revizyon99SaatKarariTests` 3 / 3 — karar ayrımı (eşit / sınırda / eşit değil / referans yok / saat dilimi; tolerans 500 ms değişmedi), karar değişiminde ek ölçüm (getdate sayısı artar), sahte kontrol sunucusu kapanınca ölçüm ve karar silinir (eski ölçümle yeşil yok), canlı anlık görüntü rol + deneme. `Revizyon65` / `Revizyon63` / `Revizyon96` ilgili testler geçti.
- **Server.Tests:** yeni 2 test — heartbeat `passedAthletes`: anlık görüntü yokken null, 28 okumalı sporcu + çoklu chip'li sporcu = 2 (manuel ve DQ hariç), DQ kaldırılınca 3, sıfırlamada eski deneme null, yeni denemede 0, geçersiz rol 400; ortak START / FINISH rolleri ayrı, rolsüz eski kayıt ortak halıda sayılmaz, tek yuvada sayılır.
- **Agent.Tests:** `Revizyon71AgentTests` yeni GEÇEN SPORCU testi (merkezden gelir, diske yazılır, kesintide "güncel değil", deneme değişince gizlenir); yarışta düğme pasif + neden, eşitleme hatası kartta; NTP yokken "ZAMAN DOĞRULANAMADI (güvenilir NTP referansı yok)". `Revizyon99KurulumTests` (kaynak taraması: eski Agent süreci denetimi dosyalardan önce, yalnızca kurulum klasörü).
- **YBT Client tanılaması:** 68 / 68 — düğme göster / gizle ve eşitleme sonrası yeşil, saat metinleri (onda bir saniye + fark), GEÇEN SPORCU "—" / 1 / 2 / sunucu kesilince "Güncel değil", Agent + Client yeniden başlatıldıktan sonra son değer, yarışta pasif düğme ve neden; 1366×768, 1920×1080, 2560×1440, 3840×2160 × %100 / %125 / %150 (12 birleşim): dört kutu eşit, tek satır, kesilmeden, tablo ≥ 80 px. 4K birleşimleri bu bilgisayarın ekranı (daha küçük) nedeniyle pencere yüksekliği kısıtlı ölçüldü — gerçek 4K / %150 monitörde sınanmadı.
- **IPICO Dashboard incelemesi (yalnızca okuma, çalıştırılmadı):** `Dashboard.exe` saat ayarını reader'ın kontrol portundan (Command_port) tarih komutuyla yapıyor; ayrı bir "bip" komutu metni bulunmadı. Ayrıca SSH (plink / pscp, `root@`) ile firmware / yama yükleme ve yeniden başlatma içeriyor — YBT'de KULLANILMADI (firmware değişikliği yasak). YBT yeni reader komutu göndermiyor.
- **Doğrulanmamış:** gerçek Reader01 / SPOR-COM1'de saat kararı, ZAMANI EŞİTLE ve bip; gerçek yarışta GEÇEN SPORCU; gerçek kurulumda eski Agent süreci senaryosu (yönetici gerekir); canlı ybt-dev hâlâ 0.15.7.

## T-114 — Revizyon 98: reader veri ve kontrol portları ayrıldı, sürüm 0.15.7 (2026-12-15)

- **Kalite kapısı:** GEÇTİ — commit 59b9381, temiz ayrı çalışma klasöründe, 9 / 9 aşama, otomatik testler 1507 / 1507; `dist\YBT-0.15.7.exe` (etiket `v0.15.7`), `YBT-Client-Setup-0.15.7.exe` (kurum içi sertifikayla imzalı; bu bilgisayar sertifikaya güvenmiyor — beklenen), `YBT.Server-linux-x64.tar.gz` (0.15.7).
- **Canlı ybt-dev güncellemesi (kullanıcı onayıyla, 2026-12-15):** 0.13.2 → 0.15.7, `docker\YBT-Guncelle.ps1` önce yedek aldı (`guncelleme-oncesi-0.13.2.dump`, 15 tablo), PostgreSQL konteynerine dokunulmadı; şema 6 → 11 (7–11 uygulandı). Öncesi / sonrası aynı: 20 bilgisayar, 20 reader (2'sinde veri portu tanımlı, değerler değişmedi), 1 cihaz eşleştirmesi, 4 API anahtarı, 1 kullanıcı, 2 yarış (kayıtlı 1, bitmiş 1; süren yarış yoktu). `/health/ready` hazır. SPOR-COM1 son bağlantısı güncellemeden ~43 dk önceydi (çevrimdışı; güncellemeyle ilgisiz) — yeniden bağlanması ve Uzaktan Yönetim komutları için 0.15.7 Client / Agent kurulumu doğrulanmadı.
- **Server.Tests:** 111 / 111 — yeni 3 test: yeni reader 10000 / 9999, geçiş öncesi reader 9999, iki port değiştirilebilir, alanı göndermeyen istemci kontrol portunu silmez, Agent ve envanter anlık görüntüsü iki portu ayrı alır, işlem kaydı; aynı port / geçersiz port / veri 9999 reddi, reddedilen istek kaydı değiştirmez; geçiş 11 yalnızca ekler, veri portuna dokunmaz; Web Admin formu iki alan. Geçiş sayısı testi 11'e güncellendi.
- **Agent.Tests:** yeni `Revizyon98CiftPortAgentTests` 1 / 1 (gerçek Agent kodu, sahte merkez, sahte veri portu, üç sahte IPICO kontrol sunucusu): saat reader'ın kendi kontrol portundan (genel porta komut yok), veri portuna yazılmaz; yalnızca kontrol portu çalışan reader siyah / bağlı değil; veri = kontrol portu → "PORT YAPILANDIRMA HATASI"; kontrol portu Web Admin'de değişince yeniden eşleştirmesiz yeni porttan ölçüm.
- **App.Tests:** yeni `Revizyon98CiftPortTests` 3 / 3: envanter `controlPort` ayrı okunur, eski sunucuda varsayılan, geçersiz değer doğrulamadan geçmez; mevcut yarışın merkezi reader kaydı değişmeden saat kendi kontrol portundan ölçülür; veri = kontrol portu çakışması.
- **Docker ybt-test (0.15.5 → 0.15.7, `docker\YBT-Guncelle.ps1` önce yedek aldı; PostgreSQL'e dokunulmadı):** geçiş 11 gerçek PostgreSQL'de uygulandı; mevcut 189 reader kaydı korundu, veri portu değerleri değişmedi, hepsi kontrol portu 9999 ile okunuyor. `tools\docker-testleri.ps1` ilk çalıştırmada 134 / 1: `Revizyon71DockerTests` sahte kontrol sunucusunun portunu yalnızca Agent ayarından veriyordu — sunucu artık reader'ın kendi kontrol portunu (9999) gönderdiği için Agent doğru biçimde onu kullandı (yeni davranış). Test, sahte sunucunun portunu Web Admin reader kaydına `controlPort` olarak yazacak şekilde güncellendi; yeniden çalıştırma **135 / 135**.
- **Doğrulanmadı:** gerçek IPICO reader'da özel kontrol portuyla saat okuma; SPOR-COM1 Agent'ı; canlı ybt-dev (0.13.2) güncellenmedi.

## T-113 — Revizyon 97: Web Admin "Uzaktan Yönetim" (Revizyon 96 talebinin 2. aşaması), sürüm 0.15.6 (2026-12-15)

- **Kalite kapısı:** GEÇTİ — commit 6a279ab, temiz ayrı çalışma klasöründe, 9 / 9 aşama, otomatik testler 1500 / 1500, YBT Client --diag 48 / 0; `dist\YBT-0.15.6.exe` (etiket `v0.15.6`), `YBT-Client-Setup-0.15.6.exe` (kurum içi sertifikayla imzalı; bu bilgisayar sertifikaya güvenmiyor — beklenen), `YBT.Server-linux-x64.tar.gz` (0.15.6).
- **Server.Tests (Revizyon 96 süzgeci):** 5 / 5 — yeni `Revizyon96UzaktanTests.cs` 2 test: eski Agent'a komut verilmez; sağlık bildirimi; yetki (oturumsuz 401, cihaz anahtarı / izleyici 403, izleyici görüntüler); tanımsız komut / reader eksik / gereksiz reader / onaysız riskli → 400 ve kayıt açılmaz; aynı istek kimliği tek komut; aynı işlem etkinken 409; heartbeat'te görmek "ulaştı" sayılmaz; alındı / uygulanıyor / başarılı; bitmiş komut değişmez; iptal yalnızca Bekliyor; iptal edilen ve süresi dolan komut uygulanmaz; sonuç bildirilmeyen komut zaman aşımı + geç sonuç notu; çevrimdışı "son bilinen"; işlem kaydı; yarış sürerken saat eşitleme reddi, "YARIŞ SÜRÜYOR" uyarısı; turuncu yalnızca yeşil + taze START hazır; kesilen reader bayrağı. Menü testi güncellendi (pasif bölüm yok).
- **Geliştirmede bulunan hata:** aynı istek kimliğiyle yinelenen istek 409 alıyordu (test yakaladı, düzeltildi).
- **Agent.Tests:** yeni `Revizyon96UzaktanAgentTests` 1 / 1 (gerçek Agent kodu + sahte merkez + sahte reader): sağlık bildirimi, bir kez uygulama, sunucu izin vermezse uygulamama, tanımsız / onaysız riskli ret, konsol kipinde yeniden başlatma reddi, son okumalarda ham satır yok, kalıcı kesme, yeniden başlatmada komutların yinelenmemesi ve kesik reader'ın kapalı kalması, "Bağlan".
- **App.Tests:** yeni `Revizyon96StartHazirTests` 1 / 1 (yalnızca merkezi reader kimliği, hazırlık start vermez, iptal içerik değişikliği); Revizyon 96 süzgeci 4 / 4.
- **Docker ybt-test** (`tools\docker-testleri.ps1`, önce `YBT-Guncelle.ps1 -Ortam Test` ile yedek alınıp imaj yenilendi): **135 geçti, 0 hata**; `Revizyon92DockerTests` gerçek PostgreSQL (geçiş 10) + gerçek Agent koduyla uzaktan komutları sınadı (aynı istek kimliği, 409, reader durumu, onaylı kesme / bağlan, konsol kipinde yeniden başlatma reddi, son okumalarda ham satır yok, işlem kaydı). Canlı ybt-dev'e dokunulmadı.
- **Web Admin ekranı:** sahte API yanıtlarıyla tarayıcıda denendi (20 kart tek ekranda, yönetim paneli, yarış sürerken saat eşitleme engeli, onay kutusu işaretlenmeden riskli komut gönderilmiyor). Gerçek sunucuyla elle denenmedi.
- **Tam test paketi** (`dotnet test TimingControlCenter.slnx`): **1369 / 1369 geçti** (Racing 178, Protocol 72, Storage 63, Reader 15, Server 108, App 841, Agent 92).
- **Değişen eski test:** `Revizyon71Tests` reader ışık sınıfları artık yeşil / kırmızı / turuncu (kullanıcının Revizyon 96 renk kuralı: turuncu = START vermeye hazır).
- **Doğrulanmadı:** SPOR-COM1'de Windows servisi olarak Agent yeniden başlatma (servis kurtarma ayarıyla), Client aç / yeniden başlat (gerçek kullanıcı oturumu), gerçek IPICO reader'da uzaktan bağlantı kesme / saat okuma / eşitleme; Web Admin ekranı tarayıcıda gerçek sunucuyla elle; canlı ybt-dev güncellemesi kullanıcı onayı bekliyor.

## T-112 — Revizyon 96: Web Admin "Canlı Veriler" (1. aşama), sürüm 0.15.5 (2026-12-15)

- **Kalite kapısı:** **GEÇTİ — `dist\YBT-0.15.5.exe`, etiket `v0.15.5`, commit `a2d3799` (EXE ile aynı, temiz ağaç)** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261215-145146\rapor.txt`, derleme 2026-12-15 15:18): 9 / 9 aşama, otomatik testler 1496 / 1496, 33 arayüz tanılaması 0 hata; sunucu paketi `C:\YBT-Server-Deploy` (YBT.Server 0.15.5), Client `C:\YBT-Client-Deploy` (Setup 0.15.5, kurum içi imza, bu bilgisayar sertifikaya güvenmiyor).
- **Server.Tests:** 106 / 106 (yeni `Revizyon96Tests.cs` 2 test + menü testi: sayaçlar, ham okuma sınıflandırması, süzgeçler, sayfalama, geçerli geçiş eşleşmesi, yoğunluk, yetki 401 / 403, CSV / XLSX, işlem kaydı, çevrimdışı "son bilinen", uyarı türleri; geçiş sayısı sabitlemesi 8 → 9). Çevrimdışı bilgisayar denetimi koddan çıkarılınca 2 / 2 test BAŞARISIZ (hata yakalanıyor).
- **Agent.Tests:** 91 / 91 (yeni: heartbeat aktarım bildirimi — bekleyen ve reddedilen ayrı, anahtar yok; gerçek Agent kodu + sahte reader).
- **App.Tests:** 840 testin 839'u ilk çalıştırmada geçti; başarısız olan `Revizyon95OzellikEnvanteriTests` sürüm denetimiydi (envanter 0.15.5'e çekilmiş, csproj henüz değil — çalışma sırasındaki ara durum); yeniden çalıştırmada geçti. `Revizyon96CanliVeriTests` 3 / 3.
- **Docker ybt-test (0.15.3 → 0.15.5, önce yedek, geçiş 9 uygulandı):** 135 / 135 geçti; R92 testine eklenen R96 denetimleri gerçek PostgreSQL'de: 4 okuma → sayaçlar (ham 4, geçerli 1, bilinmeyen chip 2, bekleyen 0 Agent bildiriminden, bağlı bilgisayar / reader 1), sınıflandırma (bilinmeyen, start öncesi, geçerli), süzgeçler (chip + tarih, durum + bilgisayar + reader + nokta), geçerli sekme, yoğunluk, uyarılar, CSV / XLSX, yarış anahtarıyla okuma 403. ybt-dev'e dokunulmadı.
- **Arayüz denemesi (tarayıcı, sahte API yanıtları, sunucu / parola yok):** sayfa hatasız çizildi; 9 sayaç, notlar, uyarılar, yoğunluk, bilgisayar tablosu (çevrimdışı italik), 13 sütun, sekme değişimi, süzgeç isteği, "Daha eski kayıtlar", ekran durdurmada 7 sn'de 0 istek. Bulunan ve düzeltilen hata: tarih / saat kutuları beyaz zemin üzerine açık yazı (okunmuyordu).
- **Doğrulanmadı:** gerçek IPICO reader + SPOR-COM1 Agent'ıyla canlı akış (erişim yok); YBT.exe'nin gerçek ybt-test'e canlı anlık görüntü göndermesi uçtan uca (birim testi sahte HTTP ile); canlı ybt-dev (0.13.2) güncellemesi kullanıcı onayı bekliyor. Uzaktan Yönetim (2. / 3. aşama) geliştirilmedi.

## T-111 — Revizyon 95: Manuel Derece Girişi ve kalıcı özellik koruma, sürüm 0.15.4 (2026-12-15)

- **Kalite kapısı:** **GEÇTİ — `dist\YBT-0.15.4.exe`, etiket `v0.15.4`, commit `09128a5` (EXE ile aynı, temiz ağaç)** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261215-142009\rapor.txt`): 9 / 9 aşama, otomatik testler 1490 / 1490, 33 arayüz tanılaması 0 hata, Defender taraması tehditsiz.
- **`Revizyon95ManuelDereceGirisiTests`:** 6/6 — ortak START / FINISH 5K / 10K / 21K / 42K: satır adları START / FINISH, metreler 0 / toplam, fiziksel ad ayrı, kilit yok; FINISH +60 sn → START korunur, Mat Time aynı farkla, ara noktalar oranla yeniden hesaplanır (tahmin sonuca girmez), ham chip sayısı aynı, Geri Al, yeniden kayıt, yarışı kapatıp açınca kalıcı; START doğrudan değişir, FINISH korunur; değişmeyen gerçek ölçüm milisaniyesi korunur. Ortak halı dalı devre dışı bırakılınca 5/6 başarısız (test hatayı yakalıyor).
- **Arayüz tanılamaları (hata ayıklama derlemesi, simülasyon):** `--r95` 19/19 (göğüs no ile bulma, 10 / 10 satır düzenlenebilir, Düzelt yok, kutular dolu, FINISH değişince 8 ara derece turuncu, yetkili onayı olmadan kayıt yok, tek işlem, Gun Time güncel, ham chip aynı, Geri Al, ortak halı START 0 m / FINISH 10.000 m); `--r34` 18/18, `--r76` 18/18, `--r78` 20/20, `--r80` 23/23, `--r49` 30/30.
- **Bulunan ve düzeltilen ek hata (tanılama sırasında):** START satırında metre "—" (Manuel Derece Girişi ve Ekle); yeni not metninde çift kesir eki (`--r95` denetimi eklendi).
- **Test paketleri (hata ayıklama derlemesi):** App.Tests 837 / 837 (ilk çalıştırmada 1 test kararsız başarısız oldu, ikinci çalıştırmada bütün paket geçti — o çalıştırma test adını kaydetmediğinden hangisi olduğu belirlenemedi; kapı sonucunda her test adıyla raporlanır), Racing.Tests 178 / 178, Storage.Tests 63 / 63. `Revizyon95OzellikEnvanteriTests` 5 / 5 (64 özellik, bütün başvurulan test sınıfları ve tanılamalar mevcut).
- **Doğrulanmadı:** gerçek yarış kopyasında kullanıcının elle sınaması (`REGRESSION_TESTS.md` 0.15.4); bu revizyon reader / saha davranışını değiştirmedi (donanım testi gerekmiyor).

## T-110 — Revizyon 94: Client "Veri portu hatalı" uyarısı, sürüm 0.15.3 (2026-12-15)

- **Kalite kapısı:** **GEÇTİ — `dist\YBT-0.15.3.exe`, etiket `v0.15.3`** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261215-134845\rapor.txt`): statik 11, birim 72 + 178 + 63 + 15 + 104 + 90, entegrasyon 47, regresyon 667, veri güvenliği 232 — toplam 1479, 0 başarısız; 32 WPF tanılaması geçti, paketleme ve sürüm denetimi.
- **İnceleme (canlı ybt-dev, yalnızca okuma sorgusu):** `ybt_readers` Reader01 172.29.7.11 port 9999, Reader02 172.29.7.10 port 9999; `ybt_audit_log` 2026-12-14 10:36 "Port: — → 9999" (iki kayıt). Başka tabloda port kopyası yok (yalnızca `ybt_readers.tcp_port`).
- **Agent `Revizyon92AktarimTests`:** 3/3 (iki kez ardışık) — kontrol portu: bağlanılmaz, "PORT YAPILANDIRMA HATASI" + Web Admin yönlendirmesi; merkezden 0 gelirse varsayılana çevrilmez; dinlemeyen port "VERİ PORTU BAĞLANTIYI REDDETTİ (127.0.0.1:port)"; envanter revizyonu artınca Agent yeniden başlatılmadan doğru porta bağlanır ve okuma alır; ham veri bağlantısına yazılmaz.
- **Docker ybt-test (5i):** 135 / 135 geçti (ybt-test 0.15.1 → 0.15.3); R92 / R94: gerçek Web Admin API'siyle dinlemeyen porta kaydedilen reader için Agent "VERİ PORTU BAĞLANTIYI REDDETTİ" gösterdi, port `PUT /api/v1/readers/{id}` ile düzeltilince Agent yeniden başlatılmadan bağlandı; ardından okuma → PostgreSQL → kesinti → otomatik aktarım akışı geçti. ybt-dev'e dokunulmadı.
- **Doğrulanmadı:** SPOR-COM1 + gerçek Reader01 (erişim yok); canlı veritabanındaki 9999 kaydının düzeltilmesi kullanıcıda.

## T-109 — Revizyon 93: ortak START / FINISH'te Toplu Derece metre hatası, sürüm 0.15.2 (2026-12-15)

- **Kalite kapısı:** **GEÇTİ — `dist\YBT-0.15.2.exe`, etiket `v0.15.2`** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261215-115913\rapor.txt`): statik 11, birim 521, entegrasyon 47, regresyon 667, 32 WPF tanılaması 0 hata, YBT Client `--diag` 48/48, veri güvenliği 232 (C:\YBT yarışlarının geçici kopyaları dahil), paketleme (Defender taraması tehditsiz) ve sürüm denetimi.
- **`Revizyon93OrtakStartFinishDereceTests`:** 6/6 — 5K, 10K, yarı maraton (21.097,5 m), maraton: sporcu parkur satırları START 0 m / FINISH mesafe (Toplu Derece, Bireysel Manuel Derece, YBT Asistan), tek ara noktada START → FINISH oranı, iki ara noktada en yakın gerçek ara geçiş → FINISH, "Metre sırası" hatası yok, tahmin kaydı; gerçek START / FINISH, Gun / Mat Time ve ham okuma sayısı değişmedi; START okuması olmayan sporcuya tahmin uydurulmadı; ödül koruması sürüyor. Eski davranışla (rol yok sayılınca) 5/5 sentetik test BAŞARISIZ — hata yakalanıyor.
- **Gerçek kopya (geçici kopyada, yalnızca okuma):** 15ARALIK 10K / 4K: 29 sporcu, 1 hesaplanabilir, "Metre sırası" yok; TEST5K 5K / 2K hatasız; ham kayıt sayıları değişmedi.
- **Doğrulanmadı:** kullanıcının açık 15ARALIK yarışında uygulama (programın açık kopyası eski sürüm).

## T-108 — Revizyon 92: saha chip okumalarının merkeze aktarımı ve ana YBT'de ara derece, sürüm 0.15.1 (2026-12-15)

- **Kalite kapısı:** **GEÇTİ — `dist\YBT-0.15.1.exe`, etiket `v0.15.1`** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261215-112607\rapor.txt`): statik 11, birim 521 (72 + 178 + 63 + 15 + 104 + 89), entegrasyon 47, regresyon 662, 32 WPF tanılaması 0 hata, YBT Client `--diag` 48/48, veri güvenliği 217, paketleme (Defender taraması tehditsiz; Client Setup 0.15.1 kurum içi sertifikayla imzalı — bu bilgisayar sertifikaya güvenmiyor, güvenilir yayıncı DEĞİL) ve sürüm denetimi.
- **Sunucu `Revizyon92Tests` (bellek içi):** 2/2 — kayıt, mükerrer (aynı reader + ham satır), geçersiz okuma reddi (nedeniyle), yetkisiz 401, paket sınırı 400, sayfalı liste, cihaz anahtarıyla liste 403; veri portu 9999 reddi. Sunucu toplamı 104/104.
- **Agent `Revizyon92AktarimTests` (gerçek Agent kodu, sahte reader + sahte sunucu):** 2/2 — sunucu kapalıyken okuma ve bekleme, açılınca kendiliğinden aktarım, mükerrer yok, reddedilen okuma silinmez, Agent yeniden başlatmada bekleyenler korunur, deneme ayrımı; 9999'a veri bağlantısı açılmaz. Agent toplamı 88/88.
- **YBT.exe `Revizyon92SahaOkumaTests`:** 3/3 — 4K okuması doğru noktaya ve merkezi reader kaydına, derece = reader zamanı − resmi Gun Start (milisaniye korunur), ikinci kez gelen okuma eklenmez, bilinmeyen merkezi reader için bağlanılmayan kayıt (sahte IP yok), başka yarış / yanlış nokta işlenmez, imleç yeniden açılışta korunur, simülasyon reddi; HTTP sayfalama, yarış anahtarı, geri giden sıra reddi, eski sunucu (404) açık iletisi.
- **YBT Client `--diag`:** 48/48 — sayaçlar gerçek (0 / 0 / 0 → 1 / 1 / 0), "henüz geliştirilmedi" yok, sunucu durumu ayrı, okuma kendiliğinden aktarıldı, Aktarıldı yeşil, son aktarım zamanı, merkez kesilince reader ve görev korunur.
- **Docker ybt-test (gerçek PostgreSQL, 5i):** 135 / 135 geçti (ybt-test önce 0.15.0 → 0.15.1 güncellendi, geri dönüş imajı saklandı); R92: sahte veri portundan okunan 4 farklı chip satırı gerçek Agent kodundan PostgreSQL'e aktarıldı (milisaniye ve ham satır değişmeden), Nginx gerçekten durdurulunca okumalar beklemede kaldı ve reader bağlı kaldı, Nginx açılınca kendiliğinden gitti, aynı satırın yeniden okunması sunucuda ikinci kayıt oluşturmadı (`ybt_chip_reads` 4 satır), 9999 veri portu reddedildi, yarış anahtarıyla liste okundu. ybt-dev'e dokunulmadı.
- **Doğrulanmadı:** gerçek Reader01 (172.29.7.11) ve SPOR-COM1 ile chip okuma, kesinti, yeniden başlatma ve sıfırlama — bu bilgisayardan erişilemiyor; ybt-dev güncellenmedi (kullanıcı onayı gerekir); 20 bilgisayar / 20 reader eşzamanlı yük gerçek ağda.

## T-107 — Revizyon 91: Web Servisleri, sayısal yarış ID ve merkezi sonuç veritabanı, sürüm 0.15.0 (2026-12-15)

- **Kalite kapısı GEÇTİ — `dist\YBT-0.15.0.exe`, etiket `v0.15.0`** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261215-011046\rapor.txt`): statik 11, birim 516 (72 + 178 + 63 + 15 + 102 + 86), entegrasyon 47, regresyon 659, 32 WPF tanılaması 0 hata (`--r91` 18/0), veri güvenliği 209, paketleme (Defender taraması tehditsiz, sunucu ve Client paketleri) ve sürüm denetimi.
- **Sunucu `Revizyon91Tests` (bellek içi):** 5/5 — ID 1001'den, tekrar gönderimde aynı, silinen numara yeniden kullanılmaz; eski revizyon yok sayılır; sonuç gönderimi etkin olmayan yarışın adını günceller, etkin yarışa / duruma dokunmaz; herkese açık yanıtta il / ilçe / anahtar / iç GUID yok; yayın `races:publish` ister; geçersiz veri ve başka yarışın kimliği reddedilir.
- **YBT.exe `Revizyon91WebSonucTests`:** 5/5 — telefon / e-posta / doğum tarihi / chip gönderilmez, ara dereceler parkur sırasıyla, sıralar; StartList Sıra No / İkinci Ad (yeniden yüklemede korunur, şema 17); geçmiş yarış önce tanım sonra sonuç, yayın çağrısı yok, aynı kimlik; ağ kesintisi, anahtarsız, simülasyon yarışı; bağlantı ve erişilebilirlik ölçümü.
- **Docker ybt-test (gerçek PostgreSQL, `tools\docker-testleri.ps1` 5h):** 133 / 133 geçti; R91: dizi en küçük değer 1001, tanımsız yarışa sonuç 404, benzersiz ID, eski revizyon reddi + ad güncellemesi + tek satır, yayında değilken herkese açık 404, yayın yetkisi 403 / kesin yayın 200 (il / ilçe ve iç kimlik yok), herkese açık uçtan yazma yok, yayından kaldırma kayıt silmedi. ybt-dev'e dokunulmadı.
- **`--r91` (gerçek WPF, süreç içi sahte sunucu):** gönderim, liste, arama, aç / çift tıklama, kopyala, QR PNG, geçici / kesin yayın, yayından kaldırma onayı, adı değişen yarışın aynı ID ile yeniden gönderimi.
- **Doğrulanmadı:** gerçek alan adı / HTTPS ile dışarıdan erişim (yapılandırılmadı); kullanıcının gerçek yarışının açık YBT'den gönderilmesi ve sayfanın telefonda görünümü; büyük yarışta (≈ 30.000 sporcu) gönderim süresi gerçek ağda.

## T-106 — Revizyon 90: Hatalı derece ve DQ sporcuların Parkur Takibi'nden çıkarılması, sürüm 0.14.9 (2026-12-15)

- **Kalite kapısı GEÇTİ — `dist\YBT-0.14.9.exe`, etiket `v0.14.9`** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-235029\rapor.txt`; Revizyon 88 ve 89 kodunu da kapsar): statik 11, birim 511 (72 + 178 + 63 + 15 + 97 + 86), entegrasyon 47, regresyon 654, 31 WPF tanılaması 0 hata (`--r90` 12/0, `--r89` 41/0, `--r86` 22/0, `--r83` 23/0), YBT Client `--diag` 43/43, veri güvenliği 209 (gerçek kopyalar dahil; R88 gerçek kopya testi artık geçiyor), paketleme ve sürüm denetimi.
- **Önceki iki deneme (kodla ilgisiz):** (1) 8. aşamada sunucu paketi sıkıştırılırken Git Bash'in `tar`'ı çalıştı ("C:" adresini uzak makine sandı) — kapı PowerShell'den yeniden çalıştırıldı (Windows `tar.exe`). (2) `--r57` gece yarısında 1 hata: tanılama yetkili düzeltmeyi günün saati metniyle ("HH:mm:ss") giriyordu, simülasyon gece yarısını geçince tarih kayboluyordu → tanılama resmi starttan Gun Time derecesiyle girer (Revizyon 75 standardı); tek başına gece yarısını geçen çalıştırmada geçti.
- **Kök nedenler (gerçek kopyalarda, yalnızca geçici kopyada doğrulandı):** oynatma (`Until`) DNS / DNF / DQ'yu sıfırlıyordu; motor yarış ortasındaki Finish halısı okumasını finiş sayıyordu (2024: 3, 2026: 4 Maraton sporcusu). Ham okuma sayıları değişmedi.
- **`Revizyon90HataliDereceTests`:** 8/8 (ortak kural, motor, YBT Kontrol / Asistan, takip, lider DQ → ilk üç yenilenir, DQ → Normal, DNS / DNF, oynatmada ileri / geri, yeniden açılışta durum korunur, gerçek kopya).
- **`--r90` (gerçek WPF):** DQ sonrası işaretçi / kart 85 ms'de kalkar, yeni lider eski ikinci, tam ekran kartları, oynatmada ileri / geri sarma, Normal'e dönüş 320 ms, DNS / DNF, resmi startlar ve ham okumalar değişmedi.
- **Doğrulanmadı:** kullanıcının gerçek yarışında canlı DQ (programın açık kopyası 0.14.5); 2024 Maraton "TP" metresinin (27.000 m, sporcu hızlarına göre ≈ 25,8 km) düzeltilmesi kullanıcıda.

## T-105 — Revizyon 89: Parkur Takibi tam ekran yayın tasarımı, sürüm 0.14.8 (2026-12-14)

- **Ayrı kalite kapısı çalıştırılmadı** — Revizyon 88 kapısı (T-104) gerçek veri nedeniyle durduğu ve kök neden Revizyon 90'da çözüldüğü için Revizyon 89 kodu Revizyon 90 ile birlikte tek kapıdan geçirilir (T-106). Bu sürüm için ayrı EXE / `v0.14.8` etiketi yok.
- **`--r89` (gerçek WPF, simülasyon yarışı):** 41 OK, 0 HATA, 1 ATLANDI (bu bilgisayarda tek monitör — ikinci monitör denetimi çalıştırılmadı). F11 / ESC, gizlenen menü / panel / teknik yazılar, WR · kronometre · CR, 3 kart, 1366×768 / 1920×1080 / 2560×1440 / 3840×2160 sığma (kaydırma yok, kartlar ve yazılar tam), etiket / bağlantı çizgisi çakışması yok, imleç ve oynatma denetimi gizleme, geçişte takip / oynatma durmuyor.
- **Testler:** `Revizyon89TamEkranTests` + R83 / R86 / R88 / R49 mimari: 62/62.
- **Tanılamada bulunup düzeltilen hatalar:** sabit piksel satır yükseklikleri pencereyi büyütüyordu (yıldız satırlar); kırpılan "CANLI KONUM TAHMİNİ" / kart değerleri; çakışan bağlantı çizgileri.
- **Doğrulanmadı:** ikinci monitör; gerçek TV / projektörde görsel kontrol; gerçek fareyle elle kullanım.

## T-104 — Revizyon 88: Parkur Takibi FINISH'e atlama hatası, sürüm 0.14.7 (2026-12-14)

- **Kalite kapısı 7/9'da DURDU — EXE üretilmedi, `v0.14.7` etiketi yok** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-220829\rapor.txt`): 1–6. aşamalar geçti (statik 11, birim 511, entegrasyon 47, regresyon 639, 29 WPF tanılaması 0 hata, YBT Client `--diag` 43/43). 7. aşamada (veri güvenliği) 193 testten 1'i başarısız: `Revizyon88KesintisizIlerlemeTests` gerçek kopya testi, `Masaüstü\istanbul marathon 2026` Maraton Erkek — testin "en hızlı bitiren" olarak seçtiği sporcunun 1:37'de Finish okuması var, ama sporcu sonra 20K, 21,1K, 25K, 30K, 35K, 40K noktalarını geçmiş (yarış ortasında Finish halısında okunmuş). Motor bu okumayı finiş sayıyordu; Revizyon 88 kodunun değil verinin / motorun finiş kuralının sorunu — Revizyon 90'ın kök nedeniyle aynı. Revizyon 90 motor kuralıyla aynı test geçiyor (T-106).
- **Kök neden (Revizyon 88):** tahmini konum son gerçek geçişten sonraki ilk kontrol noktasında (gerçek geçişi gelene kadar) tutuluyordu; o noktanın kaydı yoksa sporcu donuyor, ancak gerçek FINISH zamanında FINISH'te beliriyordu.
- **`Revizyon88KesintisizIlerlemeTests` + R83 güncellemesi:** takip testleri 59/59; `--r83` 23/0, `--r86` 22/0; gerçek kopya (`YBT_R35_REAL`): Istanbul Marathon 2024 Maraton Erkek / Kadın 4 eksik geçiş senaryosu geçti; 2025 Maraton uzunluğu 0 olduğu için denetlenmedi.
- **Doğrulanmadı:** bu sürümün kalite kapısı tamamlanmadı (yukarıda); gerçek fareyle elle kullanım.

## T-103 — Revizyon 87: Merkezi sunucu API anahtarı zorunluluğu kaldırıldı, sürüm 0.14.6 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-213643\rapor.txt`), ilk denemede: 1325 otomatik test (statik 11, birim 511, entegrasyon 47, regresyon 625, veri güvenliği 131), 29 WPF tanılaması 0 hata (yeni `--r87`), YBT Client `--diag` 43/43, Defender taramasında tehdit yok. **Not:** veri güvenliği sayısı T-102'den az çünkü bu koşuda `YBT_R35_REAL` elle verildi ve yalnızca `C:\YBT` altındaki 6 yarış kopyası denetlendi (T-102: Masaüstü klasörleri dahil 14); R87 yarış verisi koduna dokunmuyor.
- **Sunucu (`Revizyon87Tests`, 4; Server.Tests 97/97):** eşleştirme kapsamı yalnızca `inventory:read races:write races:publish`, anahtar özetle, işlem kaydı, açılan oturum kapanır / çerez yok, `/me` kapsamları, kullanıcı / anahtar / bilgisayar / cihaz uç noktalarına erişim yok; aynı kurulumda yeniden eşleştirme eski anahtarı iptal eder, başka kuruluma dokunmaz; hatalı parola 401, izleyici 403, geçersiz kurulum 400, güvenlik üst bilgisi yoksa 403; uzak şifresiz HTTP 403 `https-required`, eski anahtarlar çalışmaya devam eder. İlk koşuda bir test kendi verisinde parolaya kullanıcı adını koyduğu için sunucunun parola kuralına takıldı — yalnızca test verisi düzeltildi.
- **YBT.exe (`Revizyon87MerkeziYetkiTests`, 6):** kimlik önceliği, taşıma güvenliği (9 adres), eşleştirme eski anahtarları kaldırır ve parolayı saklamaz, yeniden açılışta yeni kimlik; yanlış parola / eksik yetki (geri alma) / eski sunucu (404) eski anahtarları korur; uzak HTTP'de istek gönderilmez.
- **Tanılamalar:** `--r87` 15/0 (Ayarlar'da anahtar alanı yok, eski anahtarla çalışma, hatalı parola, eşleştirme, Envanteri Güncelle, yarış gönderme + saha onayı, yeniden açılış, kimlik yokken otomatik eşleştirme, gizli bilgi taraması), `--r60` 20/0, `--r61` 34/0, `--r73` 19/0.
- **Docker (`tools\docker-testleri.ps1`, yalnızca `ybt-test`, 0.14.6 imajı `YBT-Guncelle.ps1 -Ortam Test` ile önce yedekli):** 125 geçti / 0 başarısız — gerçek sunucuda eşleştirme, envanter güncelleme (Web Admin değişikliği), yarış gönderme, Agent görev onayı, yeniden eşleştirmede eski kimliğin 401 alması.
- **Doğrulanmadı:** ybt-dev ve gerçek / uzak (HTTPS) sunucu güncellenmedi; kullanıcının kendi bilgisayarında elle eşleştirme; gerçek fareyle elle kullanım.

## T-102 — Revizyon 86: Geçmiş yarışları yeniden oynatma, sürüm 0.14.5 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-202343\rapor.txt`), ilk denemede: 1355 otomatik test (statik 11, birim 507, entegrasyon 47, regresyon 611, veri güvenliği 179), 28 WPF tanılaması 0 hata (yeni `--r86` 22 denetim; `--r83` 23/0), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **Kök neden:** oynatma Revizyon 83'ten beri vardı ama tek bir araç çubuğu düğmesinin arkasındaydı; başlangıç zamanı resmi start değil ilk geçiş aralığıydı, hız / ileri-geri denetimi yoktu.
- **`Revizyon86OynatmaTests`:** aralık = mesafenin resmi startı → son gerçek geçiş + 1 dk; açılışta 00:00:00 bekler; Oynat / Duraklat / Durdur / Baştan Başlat; 1x–50x; tur başına en çok 2 sn × hız; zaman çubuğu ileri / geri; gelecek veri sızmaz (geçiş, FINISH, resmi start); Kadın klasmanı; kaynak taraması — pencere kayıt yazmaz, start vermez, merkeze göndermez.
- **Gerçek arşiv (geçici kopya, `YBT_R35_REAL`):** Istanbul marathon 2025ww 15.5K Erkek / Kadın, Istanbul Marathon 2024 15K ve Maraton Erkek / Kadın baştan sona 61 adımda oynatıldı; ilk üç süreleri en hızlı net dereceler, ham okuma sayısı ve resmi startlar değişmedi.
- **Doğrulanmadı:** gerçek fareyle elle kullanım. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-101 — Revizyon 85: Kontrol noktası dereceleri Gun Time referansına göre, sürüm 0.14.4 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-193826\rapor.txt`), ikinci denemede: 1337 otomatik test (statik 11, birim 507, entegrasyon 47, regresyon 607, veri güvenliği 165), 27 WPF tanılaması 0 hata, YBT Client `--diag` 43/43, Defender taramasında tehdit yok. İlk deneme (`20261214-192711`) 5. aşamada R83 performans testinde durdu: 10.000 sporcuda tur 1051 ms (sınır 1000 ms) — test diğer test sınıflarıyla paralel koşuyordu; tek başına üç koşuda 45–225 ms. Test paralel olmayan koleksiyona alındı ve 7 turun ortancası ölçülüyor (sınır değişmedi); R83 testleri 21/21.
- **Kök neden (gerçek yarış kopyaları incelendi):** okumalar doğru; START herkese 00:00:00 çünkü mesafede "Mat" zaman referansı seçiliydi (yalnızca TEST5K 5K). TEST5K'da resmi start 16:00:09.64, chip'i eşleşen tek start geçişi +23,23 sn → artık 00:00:23.
- **`Revizyon85GunReferansTests`:** 16:00:00 örneği (00:00:01 / 00:00:02 / 00:00:15), milisaniye korunur, geçiş yoksa boş, start halısı olmayan sporcu, mesafeye özgü resmi start, eski Mat ayarı Gun / Mat / sırayı değiştirmez. Racing.Tests 178/178.
- **`Revizyon85GercekYarisTests` (`YBT_R35_REAL`, geçici kopya, 5 klasör):** ekran ara süreleri = resmi ara süreler, START = start geçişi − resmi start, FINISH = Gun Time; START > 00:00:00 olan sporcular: 2024 15K 9286, Maraton 4347; 2025 15.5K 10735, Maraton 4835; TEST5K 1. Ham okuma sayısı değişmedi.
- **Tanılamalar:** `--r15` 11/0 (Mat seçilemez), `--r17` 6/0, `--r57` 33/0.
- **Doğrulanmadı:** kullanıcının TEST5K'yı 0.14.4 ile açıp ekranda kontrolü; gerçek fareyle elle kullanım. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-100 — Revizyon 84: Fiziksel START düğmesi ve Yarışı Sıfırla, sürüm 0.14.3 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-170410\rapor.txt`), ilk denemede: 1316 otomatik test (statik 11, birim 504, entegrasyon 47, regresyon 607, veri güvenliği 147), 27 WPF tanılaması 0 hata (yeni `--r84` 33 denetim; `--r81`, `--r82`, `--r83` geçti), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **Ham veri incelemesi (gerçek reader 172.29.7.10):** düğme basışında veri portu 10000 üzerinden `ab010a2c…` kayıtları geliyor (her basışta ~0,2–0,3 sn arayla iki kayıt). Elite Reader User Manual 2.4 s. 54–55 / Ek A.2 Date-Time kaydıyla birebir; LRC gerçek iki kayıtta ve belgedeki örnekte doğrulandı (b1, 8a, a9). Sondaki 2 bayt (`31 82` / `31 83`) belgede tanımlı değil — yorumlanmadı.
- **`Revizyon84ZamanDamgasiTests` (14):** gerçek iki kayıt + belgedeki örnek; yanlış uzunluk / komut / LRC / onaltılık olmayan / geçersiz tarih / saat / salise dahil 11 geçersiz biçim reddedilir.
- **`Revizyon84FizikselStartTests` (6; yerel TCP dinleyicisinden ham paket):** kabul edilen basışta Gun = reader zaman damgası, aynı basışın ikinci kaydı ve ikinci basış resmi startı değiştirmez, sporcu geçişi oluşmaz; kırmızı ışık / hazır mesafe yok / eski kayıt reddi; START görevi olmayan reader ve dosyadan içe aktarma değerlendirilmez; Yarışı Sıfırla yalnızca seçilen mesafe (parmak izi değişince yazmaz, deneme 2, diğer mesafe / sporcu / chip / ham okuma / reader bağlantısı aynı, yeniden hazırlık, yeni START yalnızca yeni okumalarla); yeniden açılışta kesim kalıcı, kesimden eski zaman damgası reddi, fiziksel yeniden START; merkeze bekleyen sıfırlama deneme numarasıyla. Test düzeltmesi: ortak halıda start + finish için okumalar aralıklı gönderildi ve ortak yardımcıdaki 2 turlu 10K tek tura alındı (ilk koşuda yalnızca testin kurulumu yanlıştı).
- **Sunucu (`Revizyon84Tests`, 2):** yetki (yalnızca yarış bildirimi yetkisi), doğrulama, geçmiş, deneme, eski deneme bildirimi yazılmaz, yeni start, görevde `attempts`, işlem kaydı `yaris-sifirlama`; bütün mesafeler sıfırlanınca yarış Etkin'e döner, yeniden yayımlamada deneme korunur.
- **Docker (`tools\docker-testleri.ps1`, yalnızca `ybt-test`, 0.14.3 imajı `YBT-Guncelle.ps1 -Ortam Test` ile önce yedekli):** 110 geçti / 0 başarısız.
- **`--r84` (gerçek WPF, simülasyon yarışı, sanal Start reader'ına programdan zaman damgası kaydı):** kırmızı düğme YARIŞ START'ın sağında, pasif; hazır mesafe yok / kırmızı ışık / 5 dk eski kayıt reddi; kabul → Gun = reader zaman damgası, kronometre, YARIŞ BAŞLADI; ikinci basış etkisiz; fareyle ikinci mesafe; koyu onay penceresi (mesafe seçimi, Vazgeç varsayılan, ESC); yalnızca bir mesafe sıfırlandı, kronometre sıfır, deneme 2, reader bağlı, yeniden turuncu; fiziksel yeniden START; ikinci sıfırlama + fareyle START (deneme 3).
- **Doğrulanmadı:** **gerçek reader'ın fiziksel START düğmesiyle** uçtan uca (ham kayıtlar gerçek reader'dan alındı, ama kabul akışı yalnızca yerel TCP dinleyicisi ve tanılamayla sınandı; kullanıcının açık uygulaması reader'a bağlı olduğundan paralel bağlanılmadı); gerçek NTP ile yeşil ışık; uçtan uca YBT.exe → sunucu → saha Agent zinciri gerçek saha bilgisayarında; ybt-dev güncellenmedi; gerçek fareyle elle kullanım.

## T-099 — Revizyon 83: Canlı Parkur Takibi, konum tahmini ve rekor simülasyonu, sürüm 0.14.2 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-162524\rapor.txt`), ikinci denemede: 1294 otomatik test (statik 11, birim 488, entegrasyon 47, regresyon 601, veri güvenliği 147), 26 WPF tanılaması 0 hata (yeni `--r83` 23 denetim), YBT Client `--diag` 43/43, Defender taramasında tehdit yok. İlk deneme 6. aşamada YBT Client `--diag` "Adım 2 → 3" denetiminde durdu: önceki reddin uyarı metni kutuda kaldığı için tanılama adım geçişini beklemeden denetliyordu (yalnızca tanılama zamanlaması) — tıklamadan önce metin temizleniyor; tek başına üç koşuda 43/43.
- **`Revizyon83ParkurTakibiTests` (31):** anlık görüntü yalnızca motor sonuçlarından ve gerçek reader geçişlerinden (elle / düzeltilmiş geçiş ve Start rolü dışarıda); ham okuma, resmi start, Gun / Mat, sıralama yazılmaz; GPX yoksa şematik (koordinat uydurulmaz), GPX'te resmi kontrol noktası metreleri esas; WR yalnızca elle ve "güncelliği doğrulanmadı", CR yarış meta'sında, "rekor kırıldı" ilan edilmez; geçmiş analiz yalnızca geçici kopyadan, açık yarış atlanır, aynı içerikli arşiv kopyaları tek sayılır; oynatmada gelecek veri sızmaz; yöntem seçimi geri testte ölçülen en düşük ortalama mutlak hatayla.
- **Kök neden düzeltmesi (`EventDatabase.OpenConnection`):** bağlantı açılışı hata verdiğinde bağlantı nesnesi kapatılmıyordu (geçmiş analizinde bozuk / kilitli kopya) — artık kapatılıyor; Storage.Tests 63/63.
- **Gerçek arşiv (geçici kopya, `YBT_R35_REAL`):** 13 klasör okundu, 3 yarışta gerçek ara geçişli bitiren var (aynı içerikli 1 kopya tek sayıldı), 41.790 bitiren; 4.204 sporcu üzerinde geri testte en düşük hata "Geçmiş yarış profili" (sabit ortalama hız 333,5 sn'ye karşı).
- **Performans:** 5.000–10.000 sporcuda hesap turu 26–73 ms (arka planda).
- **`--r83` (gerçek WPF, simülasyon yarışı):** sol menü, ayrı pencere, mesafe listesi, kronometre, ilk üç + WR + CR işaretçileri, çakışmayan etiketler, kartlar, Erkek / Kadın, GPX, yeniden oynatma, arka plan hesabı.
- **Doğrulanmadı:** gerçek canlı yarışta sahada; gerçek GPX dosyası ile gerçek parkur (sentetik GPX); tahmin doğruluğu yalnızca geçmiş arşivdeki 3 yarışla ölçüldü; gerçek fare / klavye ile elle kullanım. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-098 — Revizyon 82: Mesafe seçimli YARIŞ START, sürüm 0.14.1 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-153729\rapor.txt`), üçüncü denemede: 1273 otomatik test (statik 11, birim 488, entegrasyon 47, regresyon 582, veri güvenliği 145), 25 WPF tanılaması 0 hata (yeni `--r82` 25 denetim), YBT Client `--diag` 43/43, Defender taramasında tehdit yok. İlk deneme (`20261214-150049`) 6. aşamada YBT Client `--diag` "Adım 2 → 3: adres Agent'a kaydedildi" denetiminde durdu: tanılama sihirbazın adım değişimini beklerken Agent durumunun IPC ile yenilenmesini beklemiyordu (yalnızca tanılama zamanlaması) — ikisi birlikte bekleniyor. İkinci deneme (`20261214-151920`) `--r82` "Seçim yarışı başlatmadı, kronometre çalışmıyor" denetiminde durdu: tanılama demo START'ını temizledikten sonra kart kronometresinin saniyelik yenilemesini beklemeden denetliyordu (yük altında) — kartların "--:--:--" göstermesi bekleniyor; tek başına `--r82` 25/25.
- **`Revizyon82MesafeStartTests` (4; yerel TCP reader + sahte referans saat):** seçim yalnızca hazırlık (resmi start yok), seçim kaldırma; YARIŞ START yalnızca seçili mesafeyi başlatır, ikinci tıklama ve başlamış mesafenin yeniden seçimi reddedilir; çoklu mesafe tek Master Clock zamanı, sonra başlayan mesafe öncekini değiştirmez; bir hedef hazır değilse (kırmızı / siyah) hiçbir mesafe başlamaz (kısmi start yok); aynı mesafedeki yarış grupları bağımsız, birden çok mesafede ortak grup kartta listelenmez.
- **Sunucu (`Revizyon82Tests`, Server.Tests 91/91):** `POST /api/v1/races/{uid}/official-starts` mevcut yarış bildirimi yetkisiyle (API anahtarı `races:publish` ya da `races:write`; yetki genişletilmedi), işlem kaydı `yaris-resmi-start`; kayıtlı start değişmez (çakışma 409); yeniden yayımlamada resmi startlar korunur; görevde `officialStarts`.
- **Agent:** `Revizyon82_gorevdeki_resmi_startlar_agent_durumuna_ve_goreve_gelir` (gerçek Agent süreci) geçti.
- **Docker (`tools\docker-testleri.ps1`, yalnızca `ybt-test`, 0.14.1 imajı `YBT-Guncelle.ps1 -Ortam Test` ile önce yedekli):** 110 geçti / 0 başarısız. İlk koşuda 1 başarısızlık: `--r61` tanılaması "hiçbir bilgisayar eşleşmemiş" bekliyordu, ama ybt-test veritabanında 11 Aralık R73 Agent testinden kalan eşleşmiş bir bilgisayar vardı (salt okunur sorguyla doğrulandı) — denetim yalnızca bu koşunun etiketli bilgisayarlarına daraltıldı.
- **`--r82` (gerçek WPF, simülasyon yarışı):** her mesafe kartında seçim kutusu; seçimle turuncu çerçeve + "START VERMEYE HAZIR", yarış başlamaz; "YARIŞ START (n)" turuncu ve etkin; hazır olmayan mesafe varken başlatma yok; START → seçili mesafeler aynı resmi Gun Start, yeşil "YARIŞ BAŞLADI", kronometre çalışır; başka mesafe sonra başlatılınca önceki değişmez.
- **Doğrulanmadı:** gerçek IPICO reader ve gerçek NTP ile sahada; uçtan uca YBT.exe → merkezi sunucu → saha Agent zinciri gerçek saha bilgisayarında (sunucu ve Agent ayrı ayrı test edildi); ybt-dev ortamı güncellenmedi (kullanıcının çalışan uygulaması bağlı); gerçek fareyle elle kullanım.

## T-097 — Revizyon 81: START / FINISH reader'ında manuel start hazırlığı, sürüm 0.14.0 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-141800\rapor.txt`), ikinci denemede: 1266 otomatik test (statik 11, birim 485, entegrasyon 47, regresyon 578, veri güvenliği 145), 24 WPF tanılaması 0 hata (yeni `--r81` 24 denetim), YBT Client `--diag` 43/43, Defender taramasında tehdit yok. İlk deneme (`20261214-140020`) 6. aşamada durdu: `--r50` reader menüsünde tam beş seçenek bekliyordu, START görevli reader'a eklenen "Start Vermeye Hazır" ile altı oldu — tanılama güncellendi (seçenek var ve kırmızıda pasif; mevcut beş seçenek aynen), `--r50` 37/37.
- **`Revizyon81StartHazirlikTests` (4; yerel TCP reader + sahte referans saat):** siyah (bağlı değil) ve kırmızıda (saat doğrulanmadı) hazırlık reddedilir; yeşilde hazırlık resmi start yazmaz, okumalar sürer; START üç mesafeye aynı resmi Gun Start'ı yazar, yeniden hazırlık / START yok; hazırlıkta saat bozulunca kırmızı, bağlantı kesilince siyah ve START reddedilir (hazırlık sürer, ham okuma değişmez), iptal resmi start yazmaz; başlamış 5K atlanır ve üzerine yazılmaz, yalnızca 10K seçilince yalnızca 10K başlar, 21K sonra bağımsız başlar, resmi start referans saatinden (bilgisayar − 2 sn); TP reader'ının START görevi yok, gerçek yarışta ışık geçersiz kılınamaz, yarış grubu hedefi listelenir ve mesafe başlayınca kalkar.
- **`--r81` (gerçek WPF, simülasyon yarışı; demo'da Start noktasına "Reader Ekle" ile sanal reader):** mevcut menü seçenekleri korunuyor; siyah / kırmızıda "Start Vermeye Hazır" pasif ve nedeni ipucunda; yeşilde menüden hazırlık → kart turuncu, "START BEKLENİYOR", büyük START (54 px, 26 pt); yarış ve kronometre başlamadı, reader bağlı kaldı; hazırlıkta siyah / kırmızı kart ve pasif START; iptal; yeniden hazırlık → START resmi Gun Start'ı bastığı anda yazdı, kronometre çalıştı, kart normale döndü; aynı mesafelere yeniden hazırlık pasif.
- **Doğrulanmadı:** gerçek IPICO reader ve gerçek NTP ile sahada (arayüz tanılamasında ışık simülasyonda programdan verildi; birim testleri yerel TCP dinleyicisi ve sahte referans saatle); gerçek fareyle elle kullanım. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-096 — Revizyon 80: Geri Al işlemine onay penceresi, sürüm 0.13.9 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-104020\rapor.txt`), ilk denemede: 1250 otomatik test (statik 11, birim 485, entegrasyon 47, regresyon 574, veri güvenliği 133), 23 WPF tanılaması 0 hata (yeni `--r80` 23 denetim; `--r26`, `--r74`, `--r78` onay penceresini otomatik yanıtlayarak geçti), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **`Revizyon80GeriAlOnayTests` (5):** sporcu değişikliği önizlemesi (göğüs no, ad, alan, şu anki / geri yüklenecek değer, işlem zamanı, sayılar; e-posta / telefon değeri yok), önizleme hiçbir şey yazmaz (Vazgeç); pencere açıkken kayıt değişince geri alma yapılmaz, güncel önizleme döner, yalnızca onaylanan işlem geri alınır; toplu işlemde 3 sporcu / 3 kayıt; Manuel Derece Ekle FINISH değişikliğinde 2 otomatik ara derece ayrıca sayılır, önceki değer gerçek ölçüm, ham okuma sayısı aynı; manuel geçiş işleminde pencere açıkken yeni gerçek okuma gelince yeniden onay istenir, geri alınmış işlem engel.
- **Mimari kural (`Revizyon49MimariKurallarTests`):** arayüz kodu `UndoLast` / `UndoPassOperation`'ı doğrudan çağırmaz (yalnızca `UndoConfirm` akışı).
- **`--r80` (gerçek WPF, simülasyon yarışı, gerçek modal pencere):** Geri Al düğmesi önce onay penceresi açtı; soru, açıklama, işlem zamanı, sayılar, sporcu, şu anki / önceki değer; e-posta gizli; Vazgeç varsayılan ve odaklı, koyu tema; Enter, ESC ve pencereyi kapatmak hiçbir şey geri almadı; Evet geri aldı; pencere açıkken kayıt değişince yeniden soruldu; toplu 5 sporcu; Manuel Derece Ekle'de 8 otomatik ara derece pencerede ayrıca yazıldı, Evet ile chip değerlerine döndü; Manuel Derece Girişi, Toplu Derece, YBT Asistan (düğme ve "geri al" komutu) aynı pencereden geçti; ham okumalar azalmadı.
- **Doğrulanmadı:** gerçek klavyeyle Ctrl+Z (Ctrl tuşu durumu programdan üretilemiyor; Ctrl+Z aynı `UndoLastAction` işleyicisini çağırır) ve gerçek fareyle elle kullanım; Enter / ESC olayları programdan `InputManager` ile üretildi. Gerçek yarış verisinde denenmedi. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-095 — Revizyon 79: Tüm Reader Dashboard, sürüm 0.13.8 (2026-12-14)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261214-094907\rapor.txt`), ilk denemede: 1244 otomatik test (statik 10, birim 485, entegrasyon 47, regresyon 569, veri güvenliği 133), 22 WPF tanılaması 0 hata (yeni `--r79` 28 denetim), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **`Revizyon79TumReaderDashboardTests` (17):** 1 / 5 / 10 / 20 / 25 reader → kart sayısı yarışın reader kayıtlarıyla aynı; dosya kaynağı ve kaldırılmış reader kart değil (dosya kaynağı yalnızca sayılır); uzak saha (Agent) reader'ı merkez durumuna göre siyah → kırmızı → yeşil, sayaçları bilinmiyor (null, "—"), uzaktan eşitleme yok; canlı TCP reader'da okuma sayısı ve son 1 dakika artar, yeni TCP bağlantısı açılmaz, bağlantı kesilince kart siyah; Zamanı Eşitle yalnızca kırmızı + bu bilgisayara bağlı + NTP + IP varken, resmi start verilince gizlenir; son 1 dakika sayacı; yerleşim 1 / 5 / 10 / 20 / 24 / 40 kart; 20 reader anlık görüntüsü < 50 ms.
- **`--r79` (gerçek WPF, simülasyon yarışı, 20 sanal reader):** 20 kart, hepsi kırmızı "Bağlı (sanal)"; üst özet kartlarla tutarlı, aktarım bekleyen "—"; simülasyonda eşitleme düğmesi yok; canlı güncelleme (okuma sayısı arttı); bağlantı kesilince siyah, yeniden bağlanınca kırmızı; çift tıklama tekil reader dashboard'unu açar; Genel Dashboard çalışıyor; 1600×980'de 5×4 kaydırmalı, tam ekranda 5×4 kaydırmasız; yenileme ~2,3 ms, motor çalışmaya devam etti, reader'lar bağlı kaldı.
- **Doğrulanmadı:** gerçek IPICO reader ve gerçek saha Agent'ı ile (yalnızca simülasyon, yerel TCP dinleyicisi ve sentetik merkezi durum); ikinci monitörde tam ekran; gerçek fare / klavye ile elle kullanım. Chip aktarımı olmadığından aktarılan / bekleyen sayılar "—". Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-094 — Revizyon 78: Tüm manuel derecelerin düzenlenebilmesi ve otomatik yeniden hesaplama, sürüm 0.13.7 (2026-12-13)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261213-155419\rapor.txt`), ilk denemede: 1227 otomatik test (statik 10, birim 485, entegrasyon 47, regresyon 552, veri güvenliği 133), 21 WPF tanılaması 0 hata (yeni `--r78` 20 denetim; `--r74` 32, `--r76` 18, `--r34` 18, `--r49` 30), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **`Revizyon78DereceDuzenlemeTests` (8):** bütün satırlar (chip dahil) düzenlenebilir, değişmeyen chip milisaniyesi korunur, aynı tam saniye değişiklik sayılmaz, değişiklik yoksa kayıt reddedilir; FINISH değişince ara dereceler kullanıcının formülüyle (etap oranları korunur); yalnızca START ve START + FINISH birlikte, resmi start değişmez; elle değiştirilen ara nokta sabit referans (FINISH sonradan değişse de), ters sıradaki iki elle değer hata, En Kısa Geçerli Derece denetimi; eski dağılım yokken chip korunur, zamansız noktalar metreyle; kayıt yetkili onayısız reddedilir, onayla tek işlem (3 düzeltme, 2'si otomatik), ham okuma sayısı aynı, Gun / Mat / genel / kategori sırası güncellenir, motor gerçek chip geçişini korur, yeniden açılışta kalıcı, Geri Al hepsini döndürür; kayıtlı manuel sporcuda START değişince tahminler yenilenir, geri almada eski tahminler geri gelir; çok turlu mesafede gerçek satırlar kilitli.
- **`--r78` (gerçek WPF, simülasyon yarışı, 10 noktalı maraton sporcusu):** altı sütun; 10 / 10 satırda Saat / Dakika / Saniye kutuları mevcut dereceyle dolu; en küçük pencere boyutunda (760×480) Kaydet / Vazgeç tamamen görünür; FINISH −00:01:30 → 8 ara derece formülle (turuncu, Tahmini (otomatik)), Fark sütunu; tablodaki kutudan 5K değişti → Manuel, sonraki noktalar 5K ile FINISH arasında; yetkili onayı olmadan red, onayla tek işlem (2 manuel + 7 otomatik), Gun Time güncellendi, gerçek chip geçişi motorda duruyor; yeniden açılışta kaynaklar ayrı; Vazgeç yazmadı; tek Geri Al gerçek chip değerlerine (milisaniyesiyle) döndürdü; ham okuma azalmadı.
- **Doğrulanmadı:** gerçek kullanıcı faresi / klavyesiyle elle kullanım (olaylar programdan üretildi); gerçek yarış verisinde (yalnızca simülasyon ve sentetik test yarışı); farklı ekran çözünürlükleri yalnızca en küçük pencere boyutu ve bu bilgisayarın çalışma alanıyla sınandı. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-093 — Revizyon 77: StartList e-posta / telefon aktarım hatası, sürüm 0.13.6 (2026-12-13)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261213-140338\rapor.txt`), ilk denemede: 1219 otomatik test (statik 10, birim 485, entegrasyon 47, regresyon 544, veri güvenliği 133), 20 WPF tanılaması 0 hata (`--r74` sporcu penceresinde e-posta / telefon düzenleme ve kayıt dahil), YBT Client `--diag`, Defender taramasında tehdit yok.
- **Kök neden:** eski program yarışı dönüştürülürken `Contestants.txt` Email / Phone alanları (8 / 9) okunmuyordu. Yeni StartList aktarım zinciri (öneri → model → veritabanı → pencere → yeniden açılış) testle doğrulandı.
- **`Revizyon77IletisimTamamlamaTests` (39):** istenen bütün sütun adları (Email, E-mail, Mail, E-posta, Phone, Mobile, GSM, Telephone, Telefon, Cep Telefonu; büyük / küçük harf, Türkçe karakter, boşluk); gerçek StartList başlığında Phone bulunur, e-posta yok; e-posta / telefon biçimi; eski dosya alanları; plan yalnızca boş alanı doldurur, elle girileni korur, ad uyuşmazlığı / adsız / tekrarlanan / bulunamayan göğüs no ve biçimsiz değer yazılmaz; telefon metin (+90 / baştaki 0), StartList yeniden yüklemede boş hücre dolu değeri silmez, yeniden açılışta korunur; açılışta bir kez tamamlama, önce güvenlik yedeği, kaynak dosya değişmez, derece / sıralama / sporcu alanları aynı, günlükte telefon yok, ikinci açılışta yeniden çalışmaz; Import'taki StartList kopyasından tamamlama, belirsiz başlıklı dosya kullanılmaz; yeni yarışta çalışmaz.
- **`Revizyon77GercekYarisTests` (gerçek yarışların GEÇİCİ KOPYASI, 10 klasör):** telefonu olan sporcu sayısı — Istanbul marathon 2025ww 0 → 17.547 (kaynakta 17.551; 4 değer telefon biçiminde değil), Istanbul marathon 2025 0 → 17.547, Istanbul Marathon 2024 0 → 15.671 (38 biçimsiz), istanbul marathon 2026 0 → 21.054 (33 biçimsiz), 2026 AVRUPA ETABI 0 → 6.302 (7 biçimsiz), 2026 IK ASYA ETABI 0 → 4.698. Ad uyuşmazlığı / bulunamayan / tekrarlanan göğüs no 0. E-posta: kaynak dosyalarda Email alanında e-posta yok (ülke adı yazılmış) → 0 tamamlandı. YBT ile kurulan test yarışlarında (TEST, sadasd, avrasya, asdsad) kaynakta iletişim bilgisi yok → değişiklik yok. Her yarışta derece, sıralama, chip, kategori, mesafe, grup ve ham okuma sayısı aynı; yeniden açılışta bilgiler korunuyor.
- **Gerçek StartList karşılaştırması** (`Marathon_2025_Startlist.xlsx`, 20.200 satır, telefonlu 17.560, e-posta sütunu YOK): tamamlanan telefonların 17.441'i StartList'teki aynı göğüs numarasıyla birebir aynı; 101'i aynı kişide farklı numara (masaüstündeki StartList yarışın kurulduğu listeden sonra değiştirilmiş — yarışın kendi kaynağı korunur, üzerine yazılmaz), 2'si StartList'te başka kişi, 3'ü StartList'te telefonsuz; 16 sporcunun telefonu yalnızca masaüstündeki StartList'te var.
- **Doğrulanmadı:** kullanıcının açık yarışında programdan elle deneme (yalnızca kopyada); e-posta tamamlaması gerçek veride sınanamadı (kaynakta e-posta yok). Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-092 — Revizyon 76: Standart manuel derece giriş bileşeni, sürüm 0.13.5 (2026-12-13)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261213-034525\rapor.txt`), ilk denemede: 1170 otomatik test (statik 10, birim 485, entegrasyon 47, regresyon 505, veri güvenliği 123), 20 WPF tanılaması 0 hata (yeni `--r76` 18 denetim, `--r75` yerine; `--r74` 32, `--r34` 18, `--r49` 30, `--r42` / `--r41` / `--r43` / `--r50` En Kısa Geçerli Derece kutularıyla), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **`Revizyon76DereceKutulariTests` (15):** Saat / Dakika / Saniye çevirisi (boş = 0, 30 ve 150 saat, 999:59:59); 1000 saat, 60 dakika / saniye, eksi, harf, kesirli değer red; En Kısa Geçerli Derece 99 saat sınırı korunur; "SS:dd:ss" metni, kesirli saniye 0; Manuel Derece Ekle milisaniyeli değer gelse bile tam saniye saklar, gerçek chip okumasının milisaniyesi ve metre oranıyla hesaplanan ara geçişin hassasiyeti değişmez, ham okuma sayısı aynı.
- **`--r76` (gerçek WPF, simülasyon yarışı):** üç kutu + Türkçe etiketler, salise kutusu yok; varsayılan 00:00:00 ve "girilmedi"; harf / eksi / 75 dakika reddi, 45 dakika ve 150 saat kabulü; PreviewTextInput olayıyla harf engeli; TAB Saat → Dakika → Saniye; kutudan çıkınca iki hane; yalnızca yazılan satır kaydedilir (Gun derecesi, tam saniye), Geri Al; Manuel Derece Ekle START / FINISH kutuları ve her düzenlenebilir satırda kutular, 30:05:09 FINISH (24 saati aşar), tablodaki kutuya yazılan değer satırı "Manuel" yapar; Toplu Derece arıza aralığı iki bileşen + onay kutusu, mutlak zaman resmi starttan; ham okuma azalmadı. Ekran görüntüleri koyu antrasit / turuncu temayla.
- **Değişen mevcut testler:** R74 / R75 testlerindeki milisaniyeli manuel derece beklentileri ("00:31:10.500", "00:55:00.500", asistan "01:40:30.5") yeni kurala göre tam saniye; RaceDegree saat sınırı 99 → 999.
- **Doğrulanmadı:** gerçek kullanıcı faresi / klavyesiyle elle kullanım (TAB ve tuş olayları programdan üretildi); Düzelt penceresi (modal) yalnızca derleme ile; gerçek yarış verisinde manuel derece girişi. Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-091 — Revizyon 75: Evrensel manuel derece giriş standardı, sürüm 0.13.4 (2026-12-13)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261213-030413\rapor.txt`), ilk denemede: 1155 otomatik test (statik 10, birim 485, entegrasyon 47, regresyon 490, veri güvenliği 123), 20 WPF tanılaması 0 hata (yeni `--r75` 12 denetim; `--r34` 18, `--r49` 30, `--r74` 32 yeni girişle), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **`Revizyon75DereceGirisTests` (23):** `SS:dd:ss` / `.fff` / virgül / 0–99 saat kabul; boş, iki parçalı ("50:03", "11:50"), negatif, aralık dışı, 4 ondalık red; metin ve mutlak çeviri (gece yarısı, referans yoksa null); Gun derecesi gece yarısını aşar, Gun derecesi olarak saklanır, yeniden açılışta geri alınır, ham okuma değişmez; Mat referansı start matından ayrı; grup startında derece grubun startından; resmi start yoksa hiçbir şey yazılmaz; Manuel Derece Ekle (START 00:00:12 geç start, FINISH milisaniyeli) Gun derecesi metniyle saklanır, resmi start değişmez, tek geri alma; Asistan kesinti aralığı derece, saat biçimi aralık sayılmaz.
- **`--r75` (gerçek WPF, simülasyon yarışı):** Manuel Derece Girişi'nde başlık "Derece (Gun Time)", satır başına tek kutu, "50:03" reddi, "11:50:03" resmi starttan 11 sa 50 dk, geçerli derece kaydı (Gun derecesi), Mat başlığı ayrı, Geri Al; Toplu Derece arıza aralığında "09:40" reddi, "00:10:00–00:25:30.5" resmi starttan mutlak zamana; ham okuma azalmadı.
- **Değişen mevcut testler:** R34 / R26 testlerinde iki parçalı derece metinleri ("28:30", "39:18") ve asistan aralığı ("09:20-09:40") yeni standarda göre yazıldı (iki parçalı giriş artık bilinçli olarak reddediliyor).
- **Doğrulanmadı:** gerçek kullanıcı faresi / klavyesiyle elle kullanım, gerçek yarış verisinde manuel derece girişi; Düzelt penceresi (modal) yalnızca derleme ve servis testleriyle (arayüzden tıklanarak sınanmadı). Toplu derece ve asistan kesinti aralığı mesafenin resmi startını kullanır — grup startı farklı sporcularda aralık mesafe startına göredir (bilinen sınır). Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-090 — Revizyon 74: Sporcu bilgileri, Manuel Derece Ekle, Geri Al, sürüm 0.13.3 (2026-12-13)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261213-023228\rapor.txt`): 1132 otomatik test (yeni `Revizyon74SporcuGeriAlTests` 14), 19 WPF tanılaması 0 hata (`--r74` 29 denetim), YBT Client `--diag` 43/43, Defender taramasında tehdit yok.
- **`Revizyon74SporcuGeriAlTests`:** StartList e-posta / telefon / şehir / ilçe + ek sütunlar, baştaki 0 ve uluslararası kod, sütun adı varyantları, belirsiz sütunda tahmin yok, eksik bilgi boş, sütunu olmayan güncellemede mevcut değer korunur, ülke listesi StartList'ten; şema 15 → 16 veri kaybısız; sporcu düzenleme + geri alma + yeniden açılışta geçmiş; toplu düzenleme tek geri alma, sonradan değişen kayıtta ret; metre oranlı ara derece, gece yarısı, kesirli saniye; Manuel Derece Ekle tek işlem, gerçek chip korunur, Gun / Mat, resmi start değişmez, Vazgeç / neden zorunlu; gerçek chip gelince tahmin geçmişe, canlı veri sonrası geri alma ham okumaya dokunmaz; e-posta / telefon CSV / Excel / sonuç tablosu / Contestants.txt'de yok.
- **`--r74` (gerçek WPF, simülasyon yarışı, canlı okumalar sürerken):** Geri Al düğmesi (pasif / ipucu / tıklama), ülke listesi ve arama süzgeci, yazılabilir kutular değeri gösteriyor, iletişim alanları kaydı, Manuel Derece Ekle (noktalar yapılandırmadan, sütunlar, START / FINISH, 8 tahmini ara geçiş turuncu, elle düzeltme → Manuel, neden zorunlu, Kaydet / Vazgeç), tek Geri Al ile hepsi geri, ham okuma sayısı azalmadı.
- **Kapıda bulunan / düzeltilen:** (1) ortak ComboBox şablonunda yazılabilir metin kutusu yoktu (yazılabilir kutular boş, yazılamıyor — R34 "Kaynak" kutusu dahil) → ayrı şablon; ilk düzeltme denemesi metin kutusunu bütün açılır kutulara koyduğu için r41 tanılamasını bozdu, ayrı şablonla giderildi; (2) ülke arama süzgeci liste kapanınca temizleniyordu; (3) R65 saat testi ağır yükte ret nedenini yanlış yazıyordu (ölçüm yine reddediliyordu) → ret yolunda bekleme en az 100 ms; (4) r47 bir kez (ana pencere Kapat düğmesi isabeti 2) başarısız, tek başına 3/3 ve sonraki kapıda geçti — kök neden bulunamadı, değişiklik yapılmadı.
- **Doğrulanmadı:** gerçek kullanıcı faresi / klavyesiyle elle kullanım (olaylar programdan üretildi; gerçek Ctrl+Z tuşu taklit edilemedi, aynı işleyici çağrıldı); gerçek yarış verisinde Manuel Derece Ekle; StartList içe aktarma geri alınamaz (kapsam dışı). Sunucu kodu değişmediği için Docker testleri çalıştırılmadı.

## T-089 — Revizyon 73: Yarışı Sunucuya Gönder, sürüm 0.13.2 (2026-12-11)

- **Kalite kapısı 9/9:** 1118 otomatik test, 18 WPF tanılaması (`--r73` 19 denetim), Client tanılaması 43/43. Rapor `kalite-kapisi\20261211-142015`.
- **Gerçek Docker (`ybt-test`): 110 geçti, 0 hata.** Gerçek Agent kodu + PostgreSQL: yeni yarış, çok mesafe, ortak nokta, bir bilgisayarda iki reader, doğru bilgisayara doğru görev, alındı onayı, yeniden gönderim (mükerrer yok), güncelleme, kapalı bilgisayarın sonradan görevi alması, kısmi / hatalı gönderim, yetkisiz anahtarlar, çakışan yarış, süren yarışta kilit. Aynı sunucuya karşı gerçek YBT.exe pencereleri.
- **`ybt-dev` 0.13.0 → 0.13.2** (önce yedek): şema 6; 20 bilgisayar, 20 reader, 1 kullanıcı, 2 API anahtarı duruyor.
- **Doğrulanmadı:** fiziksel saha bilgisayarı, gerçek IPICO reader, SPOR-COM1'de kurulum. Web Admin Yarışlar ekranı tarayıcıda yalnızca örnek veriyle görüldü (oturumlu ekran değil; API gerçek). Chip aktarımı yok.

## T-088 — Revizyon 72: Client "Cihazı Eşleştir" düğmesi, sürüm 0.13.1 (2026-12-11)

- Kalite kapısı 9 / 9: 1107 / 1107 otomatik test, 17 arayüz tanılaması 0 hata, Defender taraması temiz, sürüm denetimi geçti.
- YBT Client tanılaması 43 / 43 (gerçek WPF, süreç içi Agent, sahte sunucu): eşleşmemişken düğme görünür, mevcut eşleştirme penceresi açılır, hatalı kodda ayrı hata penceresi, başarıda pencere kapanır ve düğme kaybolur.
- **Doğrulanmadı:** fiziksel saha bilgisayarında (SPOR-COM1) kurulum ve eşleştirme; gerçek Windows kurulum testi (yönetici onayı gerekir) yapılmadı.

## T-087 — Revizyon 71: Client sadeleştirme, merkezi yarış, reader renk standardı, sürüm 0.13.0 (2026-12-11)

- **Kalite kapısı 9/9 GEÇTİ** (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261211-123453\rapor.txt`): otomatik testler 1107/1107, arayüz tanılamaları 17 grup 0 hata, YBT Client `--diag` 39/39, Defender taramasında tehdit yok. İlk deneme paketlemede düştü: kapı Git Bash'ten başlatılınca Windows `tar` yerine GNU `tar` çalışmıştı (PowerShell'den başlatılınca geçti).
- **Gerçek Docker (ybt-test)** `tools\docker-testleri.ps1 -GeriYuklemeTesti`: 93 geçti, 0 hata. `Revizyon71DockerTests`: yalnız okuma anahtarı yarış aktaramaz (403); aktarım görevi değiştirmez; etkinleştirme + atama → Agent görevi alır; etkin yarışa yeniden aktarım 409; reader siyah → kırmızı → eşitle → yeşil (merkezde aynı renk); yarış sürerken eşitleme ve atama kaldırma reddi; kopunca iki tarafta siyah.
- Docker'da bulunan ve düzeltilen hatalar: (1) eski şemalı yedek yeni şemaya geri yüklenemiyordu (yabancı anahtar) → `docker\geri-yukle.sh`, tek işlem; (2) çalışan imaj etiketsiz kalıp silindiyse güncelleme duruyordu → aynı sürümün etiketli imajı; (3) `docker-testleri.ps1` Türkçe çıktı eşleşmesi.
- Client tanılamasında bulunan ve düzeltilen hata: sihirbazda geçersiz sunucu adresi uyarısız geçilebiliyordu.
- Docker güncelleme: ybt-dev 0.12.9 → 0.13.0, önce yedek; kullanıcı 1, bilgisayar 20, reader 20, işlem kaydı 9 korundu; geçiş 5.
- Web Admin Yarışlar ekranı tarayıcıda YALNIZCA örnek (sahte) veriyle çizdirilerek görüldü; gerçek oturumla görsel olarak denenmedi.
- YAPILMADI / DOĞRULANMADI: gerçek IPICO reader; SPOR-COM1; gerçek Windows kurulumu (yönetici + kullanıcı onayı gerekir); Smart App Control açık bilgisayar. Chip aktarımı ve uzaktan saat eşitleme geliştirilmedi.

## T-086 — Revizyon 70: güvenli cihaz eşleştirme ve canlı bağlantı takibi, sürüm 0.12.9 (2026-12-09)

- **Kalite kapısı 9/9 GEÇTİ** (2026-12-10, rapor `%LOCALAPPDATA%\YBT\kalite-kapisi61210-133651
apor.txt`): Client `--diag` 47/47, veri güvenliği 123/123; `dist\YBT-0.12.9.exe`, `dist\YBT-Client-Setup-0.12.9.exe`, teslim `C:\YBT-Client-Deploy`. Önceki üç deneme düştü: 1) kaynakta sabit sürüm metni; 2) ve 3) Revizyon 65 saat testleri (farklı testler, ölçüm ~33 ms aralık dışı ya da "yanıtlar tutarsız"). Düzeltmelerden sonra 3 tekrar + kapı geçti; hatanın kesin nedeni KANITLANMADI, yeniden görülebilir. Kapıdan sonra yalnızca kod yorumları ve belgeler değişti.
- Server.Tests 79/79 (`Revizyon70Tests`: kod biçimi / tek kullanım / süre / bilgisayara özgülük, deneme sınırı 429, anahtar özeti, heartbeat → çevrimiçi / 30 sn → çevrimdışı, IP değişimi, kaldırma → 401, inventory:read anahtarı cihaz kimliği değil, HTTP yalnızca açık geliştirme + özel IP, işlem kaydında gizli değer yok, Docker yerel ağ katmanı dar kapsamlı / YAML ayrıştırılabilir / güvenlik duvarını değiştirmez).
- Agent.Tests R70 + IPC 15/15 (`Revizyon70EslestirmeTests`, sahte merkez): eşleştirme, şifreli anahtar, heartbeat, reader'lar, yeniden başlatma / IP değişiminde kalıcılık, geçersiz kod, iptal → anahtar silinir → yeniden eşleştirme, sunucu değişimi, yönetici işlemi.
- App.Tests `Revizyon70CihazDurumuTests` geçti; `--r61` 0 HATA (yeni sütunlar). YBT Client `--diag` 47/47 (geçersiz / geçerli kod, Bearer heartbeat, Geri / İleri, ana ekran Eşleştirildi / Çevrimiçi / reader doğrulanmadı).
- **Gerçek Docker (ybt-test, 127.0.0.1:8089, gerçek `YBT.Agent.exe` konsol süreci)** `Revizyon70DockerTests` GEÇTİ (42 sn): geçersiz kod reddi, eşleştirme, Web Admin çevrimiçi + gerçek makine adı / Agent sürümü / Agent ID, kullanılmış kodun reddi (mevcut eşleştirme bozulmadı), atanmış reader (bağlı gösterilmedi), dashboard bağlı sayısı, Agent durunca 30 sn sonra çevrimdışı, yeniden başlayınca kodsuz çevrimiçi, kod / anahtar günlükte ve pairing.json'da yok, kaldırma → Agent anahtarı sildi (Revoked), başka kaydın kodu yalnızca o kayda bağladı. Süresi dolmuş kod (`YBT_R70_SURE_DOLUMU=1`, gerçek 10 dk bekleme): GEÇTİ (10 dk 47 sn). `tools\docker-testleri.ps1` betiğinin tamamı bu revizyonda çalıştırılmadı.
- Docker güncelleme: ybt-test ve ybt-dev 0.11.8 → 0.12.9 (önce pg_dump yedeği; ybt-dev'de kullanıcı 1, bilgisayar 20, reader 20, işlem 8 korundu; geçiş 4 uygulandı).
- `YBT-YerelAg.ps1`: durum kipi, genel IP (8.8.8.8) ve bu bilgisayarda olmayan IP reddi denendi; birleşik compose yapılandırması (127.0.0.1 + yalnızca verilen yerel IP) `docker compose config` ile doğrulandı. Bulunan iki hata düzeltildi (profilsiz sanal bağdaştırıcı; YAML'de ters eğik çizgi kaçışı).
- YAPILMADI / DOĞRULANMADI: LAN yayını gerçekten açılmadı, güvenlik duvarı kuralı eklenmedi; SPOR-COM1'den eşleştirme; Web Admin'in giriş arkası ekranı tarayıcıda görsel olarak (JS yüklendi, test parolası okunamadı); üretim HTTPS.

## T-085 — Revizyon 68 + 69: sade Zamanı Eşitle penceresi; Client yükseltme hatası tanılaması, sürüm 0.12.8 (2026-12-09)

- Kalite kapısı 9/9 GEÇTİ (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261209-170245\rapor.txt`): arayüz tanılamaları 18 grup 0 hata (`--r63` 20/20 — yeni sade pencere), YBT Client `--diag` 40/40, veri güvenliği 123/123; `dist\YBT-0.12.8.exe`, `dist\YBT-Client-Setup-0.12.8.exe`; teslim `C:\YBT-Client-Deploy`.
- Revizyon 68: `--r63` — iki büyük kutu (Reader Saati / NTP Saati, 44 pt), kaldırılan 15 alan / onay kutusu / teknik metin yok, yalnızca Eşitle + Kapat; Eşitle ONAY SORULMADAN setdate + yeniden ölçüm (kalan fark −4 ms, sahte reader), "Reader saati başarıyla eşitlendi."; aktif yarışta red ayrı pencerede; ulaşılamayan reader için kısa metin; teknik ayrıntılar günlükte. Gerçek reader ile DENENMEDİ.
- Revizyon 69 — gerçek yükseltme (`tools\client-yukseltme-testi.ps1`, yönetici, `YBTAgentTest`): 0.12.3 → 0.12.6 (dist) BAŞARILI (servis çalıştı, IPC 0.12.6, Agent ID korundu; imza UnknownError = sertifika kurulmamış); 0.12.3 → 0.12.8 (dist) **16 / 16 OK**: yükseltme başarılı; zorlanan başlatma hatasında kurulum BAŞARISIZ (çıkış 1), `kurulum-tanilama-*.txt` → `SINIF: AgentError`, Win32 1066 + servise özgü 3, doğrudan çalıştırma çıkış 0, SCM 7024 / 7031, Agent satırı "İkinci Agent örneği engellendi"; sonuç 2 sn'de (90 sn beklenmedi); eski sürüm geri kondu, engel kalkınca 0.12.3 aynı Agent ID ile çalıştı.
- Gerçek kurulum testi 0.12.8: 82 / 83 — tek hata "C:\YBT yarış klasörü değişmedi": test sırasında kullanıcının açtığı `YBT-0.12.8.exe` (17:28:55) son yarışı ("asdsad") açıp yazdı; kurulum programı C:\YBT'ye yazmaz (0.12.6'da aynı durum, YBT kapalıyken 83 / 83).
- Agent.Tests 70/70 (`Revizyon69BaslatmaTanilamaTests`: sınıflandırma, sertifika güveninin sınıflandırmaya girmemesi, kanıtın geri almadan önce toplanması).
- YAPILMADI / DOĞRULANMADI: SPOR-COM1'de 0.12.8 denemesi (gerçek neden orada henüz kanıtlanmadı); Smart App Control açık bilgisayarda deneme (bu bilgisayarda SAC kapalı; açmak politika değişikliği); sertifikanın bilgi işlem tarafından dağıtımı.

## T-084 — Revizyon 67: kurum içi kod imzalama + Client otomatik açılış (E/H sorusu), sürüm 0.12.6 (2026-12-09)

- Sertifika: `CN=YBT Kurum Ici Kod Imzalama, O=YBT`, RSA 3072, SHA-256, yalnızca Code Signing, CA=false, 3 yıl; özel anahtar yalnızca bu bilgisayarda CurrentUser\My, DIŞA AKTARILAMAZ. Bu bilgisayarın güven deposuna EKLENMEDİ.
- İmzalanan: `YBT.exe`, `YBT.Client.exe`, `YBT.Agent.exe`, `e_sqlite3.dll` (kök + `Agent\`), `YBT-Client-Setup.exe` (iç dosyalardan sonra). Microsoft / .NET DLL imzaları korundu. Durum: imza bütün, özet sha256, zaman damgası yok; bu bilgisayar sertifikaya güvenmiyor (UnknownError / CERT_E_UNTRUSTEDROOT) — beklenen.
- Kalite kapısı 9/9 GEÇTİ (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi61209-161352
apor.txt`): arayüz tanılamaları 18 grup 0 hata, YBT Client `--diag` 40/40, veri güvenliği 123/123; `dist\YBT-0.12.6.exe`, `dist\YBT-Client-Setup-0.12.6.exe`; teslim `C:\YBT-Client-Deploy` (Setup, `YBT-CodeSigning.cer`, `KURULUM.md`, `SHA256SUMS.txt`, `imza-dogrulama-raporu.txt`; PFX / anahtar YOK).
- Gerçek kurulum testi (`tools\client-kurulum-testi.ps1`, yönetici, yalnızca `YBTAgentTest` / `C:\YBT-Client-Test`): **83 / 83 OK**. Yeni denetimler: pencereli kurulum (WinForms, konsol / conhost yok, E/H sorusu ve Enter beklemesi yok, "Kurulum tamamlandı"), kısayoldan (Gezgin, yönetici değil) Client açılışı — kurulum tamamlanmışken sihirbaz açılmadı, Agent'a bağlandı, kayıtlı sunucu denetlendi (Ready); servis durmuşken Client açıldı, başlatmayı denedi ("5: yönetici yetkisi ister"), UAC açmadı.
- İlk çalıştırma 81 / 83: (1) `C:\YBT` değişti — kullanıcının 16:35'te açtığı `YBT-0.12.6.exe` son yarışı açıp yazdı (kurulum değil); ikinci çalıştırmada aynı dosyalar değişmedi, denetim geçti. (2) servis hesabının `%TEMP%\.net\YBT.Agent` klasörü Revizyon 66 öncesi test kurulumlarından kalmıştı (3 dosya); denetim "bu kurulumda yeni dosya" olarak düzeltildi → 0 yeni dosya.
- YAPILMADI / DOĞRULANMADI: SPOR-COM1'de (Smart App Control açık) gerçek kurulum; sertifikanın bilgi işlem tarafından dağıtımı; App Control for Business ilkesiyle deneme. Kendinden imzalı sertifikanın SAC tarafından kabul edilmesi BEKLENMİYOR.

## T-083 — Revizyon 66: YBT Agent Smart App Control engeli, sürüm 0.12.5 (2026-12-09)

- Saha kaydı (kullanıcı, SPOR-COM1): CodeIntegrity 3077 + 3089, `YBT.Agent.exe`, politika VerifiedAndReputableDesktop; kurulum 0.12.0 / 0.12.2.
- İmza durumu (Get-AuthenticodeSignature, bu bilgisayar): YBT.Agent.exe, YBT.Client.exe, YBT-Client-Setup.exe, YBT.exe → NotSigned; e_sqlite3.dll → NotSigned; .NET / WPF çalışma zamanı DLL'leri (172 + 279 yönetilen, 14 + 5 yerel) → Valid (Microsoft / .NET).
- `IncludeNativeLibrariesForSelfExtract=false` ile yayınlanan Agent (`--console`): `e_sqlite3.dll` program klasöründen yüklendi, `%TEMP%\.net` altında yeni klasör yok. Yayınlanan Client `--diag`: 40/40 OK; wpfgfx_cor3 / PresentationNative_cor3 / e_sqlite3 program klasöründen.
- `Revizyon66SmartAppControlTests` 18/18 (yük yolu kuralı, CodeIntegrity 3077 ayrıştırma ve klasör dışı olayın alınmaması, gerçek günlüğün yalnızca okunması, paketleme kuralları, "Agent başlamazsa başarısız + geri alma" sırası, güvenlik ayarı komutu yok); Agent.Tests 56/56.
- Kalite kapısı 9/9 GEÇTİ (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261209-150231\rapor.txt`) → `dist\YBT-0.12.5.exe`, `dist\YBT-Client-Setup-0.12.5.exe` (İMZASIZ), `dist\YBT-Client-imza-raporu.txt`. Defender taraması bütün EXE / DLL'lerde tehdit yok.
- YAPILMADI: Smart App Control açıkken gerçek kurulum / servis testi (bu bilgisayarda SAC kapalı; açmak güvenlik politikası değişikliği); gerçek imzalama (sertifika yok); yönetici yetkili gerçek kurulum testi (`tools\client-kurulum-testi.ps1`, yeni denetimler eklendi) — kullanıcı onayı bekliyor.

## T-082 — Revizyon 65: IPICO hızlı ve yüksek hassasiyetli zaman eşitleme, sürüm 0.12.4 (2026-12-09)

- Gerçek reader 172.29.7.10:9999, yerel arayüz Ethernet 172.29.7.20 (salt okunur: help / getdate). TCP bağlantı süresi ~1–1,6 ms; getdate gidiş-dönüşü ~41–60 ms (reader komut işleme); aynı yazımda iki getdate sırayla işleniyor; reader getdate yanıtını AÇIK BÜTÜN kontrol bağlantılarına yazıyor; yalnızca CRLF / LF sonlandırıcı yanıt alıyor.
- **Salt okunur ölçüm karşılaştırması** (`YBT.exe --ipico-olcum-karsilastir 172.29.7.10 <klasör> 8`; dönüşümlü, her yöntem 8 deneme, BÜTÜN denemeler, başarısız 0):

| Yöntem | Süre ort (en kısa – en uzun) | Sorgu ort | Yarı genişlik ort (en dar – en geniş) |
|---|---|---|---|
| Eski ölçüm (yeni bağlantı + 300 ms + help + ≤6 ince ayar) | 4383 ms (3300 – 6653) | 10,0 | ±51,1 ms (±24,7 – ±109,6) |
| Yeni, ince ayarsız | 1096 ms (821 – 1842) | 5,9 (ilk deneme 18, sonra 4–5) | ±47,0 ms (±46,4 – ±47,6) |
| Yeni, 1 ince ayar | 1951 ms (1798 – 2787) | 6,5 | ±34,4 ms (±33,7 – ±34,9) |
| Yeni, 2 ince ayar | 2865 ms (2817 – 3051) | 6,1 | ±28,6 ms (±27,2 – ±34,1) |

  Eski yöntemin yarı genişliği denemeden denemeye ±25 ile ±110 ms arasında değişiyordu (6 tur sınırı); yeni yöntem öngörülebilir. Bu, eşitlemenin "önce" ve "doğrulama" ölçümlerinin ayrı ölçümüdür; tam eşitleme süresi aşağıda.
- **Gerçek cihazda eşitleme karşılaştırması (setdate): YAPILMADI** — kullanıcı onayı ve aktif yarış olmadığı teyidi bekleniyor (`--ipico-esitle-karsilastir`). Sahte sunucu (getdate ~40 ms işleme gecikmeli) testlerinde: ilk eşitleme < 6 sn ve sonuç < 50 ms; öğrenilmiş gecikmeyle tek setdate; zaten hedefteyse setdate yok, < 3 sn.
- Otomatik testler: `Revizyon65ZamanEsitlemeTests` (zaman çizgisi, hassas NTP, zamanlı geçiş + ince ayar, başka bağlantı yanıtı reddi, gecikme öğrenme, zaten hedefte, paralel iki reader, aktif yarış reddi, kaynakta bip / SystemSounds yok), `Revizyon63ReaderSaatTests`; App.Tests Revizyon 38 / 49 / 54 / 63 / 65 66/66. Arayüz tanılaması `--r63` 18/18 OK (sahte reader).
- Kalite kapısı 9/9 GEÇTİ (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261209-143733\rapor.txt`) → `dist\YBT-0.12.4.exe`, `dist\YBT-Client-Setup-0.12.4.exe` (İMZASIZ). Önceki iki deneme: (1) `r47` başlık isabet testi 1/102 — o anda ekranda başka pencere; tek başına iki kez 102/102; (2) `Farkli_readerlar_paralel_esitlenir` — sahte sunucuda sabit 80 ms sınırı yük altında aşıldı (eşitleme başarılıydı). Üç testte ölçüt "bildirilen fark ± belirsizlik gerçek farkı kapsar" olarak düzeltildi (algoritma değişmedi); 531 revizyon testi art arda 4 kez geçti.

## T-081 — Revizyon 64: YBT Client Windows güvenlik uyumluluğu ve kod imzalama altyapısı, sürüm 0.12.3 (2026-12-09)

- Bu bilgisayar: Smart App Control KAPALI, Defender açık; Defender / CodeIntegrity / AppLocker kayıtlarında YBT olayı yok → engel burada yeniden üretilemedi.
- Defender taraması (MpCmdRun, dışlanmamış klasördeki kopyalar): YBT.exe, YBT.Client.exe, YBT.Agent.exe, YBT-Client-Setup.exe → tehdit yok. Derleme klasöründe tarama 0x80508023 ile atlanıyordu (büyük olasılıkla Defender dışlaması; dışlama listesi yönetici olmadan okunamadı, değiştirilmedi).
- `saha-guvenlik-tanilama.ps1` bu bilgisayarda çalıştırıldı (rapor üretildi, ayar değişmedi; test raporu silindi).
- `Revizyon64ImzaTests` 2/2 (Microsoft imzalı dosya geçerli, imzasız "İMZASIZ", değiştirilmiş dosya geçersiz); Agent.Tests 38/38.
- `client-paketle.ps1`: payload.sha256 üretildi ve Setup'a gömüldü; paket "IMZASIZ" raporlandı.
- Kalite kapısı 9/9 GEÇTİ (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261209-130705\rapor.txt`); Defender taraması 4/4 tehdit yok; paket İMZASIZ raporlandı.
- Gerçek kurulum testi (`tools\client-kurulum-testi.ps1`, YÖNETİCİ, kullanıcı onayıyla; yalıtılmış `YBTAgentTest`, `C:\YBT-Client-Test`; `dist\YBT-Client-Setup-0.12.3.exe`): **63 / 64**. Yeni denetimler geçti: TEMP'e kurulum dosyası açılmadı, program klasöründe `.yeni` kalmadı, yük SHA-256 ile doğrulandı (kurulum günlüğü), `SURUM.txt` imza durumu Windows doğrulamasıyla aynı (NotSigned); servis, kısayollar, Agent ID, yükseltme, kaldırma önceki gibi. **Başarısız 1:** "C:\YBT yarış klasörü değişmedi" — test sırasında kullanıcı `dist\YBT-0.12.3.exe` programını açtı (13:24:16) ve program `C:\YBT\asdsad` yarışını açıp olağan dosyalarını yazdı (YBT.db-wal / -shm, YBT.db.kilit, TXT dışa aktarımları, 13:24:11–13:24:20). Kurulum paketi C:\YBT'ye yazmaz (`CheckSafeLocations`); bu denetim YBT kapalıyken yeniden çalıştırılmadı.
- YAPILAMAYAN: gerçek sertifikayla imzalama (sertifika yok); temiz Windows 11 / Smart App Control açık ortamda kurulum (Sandbox / sanal makine yok); saha bilgisayarı kayıtları (rapor bekleniyor).

## T-080 — Revizyon 63: IPICO reader saatini doğrudan okuma, Zamanı Eşitle ve sesli bildirim, sürüm 0.12.2 (2026-12-09)

- Birim / entegrasyon: `Revizyon63ReaderSaatTests` 14/14 (127.0.0.1 sahte IPICO kontrol sunucusu — GERÇEK CİHAZ DEĞİL): getdate ayrıştırma, komut izin listesi (buzzer / beep komutu yok), saniye geçişi aralık hesabı, yerel arayüz seçimi, +2345 ms ölçümü, ulaşılamayan port, −7,3 sn eşitleme, aktif yarışta red, help'te setdate yoksa red, NTP yoksa yalnızca bilgisayar saati onayıyla, saat dilimi korunur, değişmeyen saat başarılı gösterilmez, sesli bildirim ayarı varsayılan açık ve kalıcı. `Revizyon54ReaderTests` güncellendi (Zamanı Eşitle artık destekleniyor; ulaşılamayan reader'da başarı yok).
- Arayüz tanılaması `--r63`: 16/16 — pencere açılınca getdate (chip beklenmedi), alanlar (reader / bilgisayar / NTP / fark / belirsizlik ±9–14 ms / gecikme / son ölçüm / kontrol bağlantısı / help), Eşitle → setdate + yeniden ölçüm (kalan fark −4 / −12 ms), "Reader saati başarıyla eşitlendi" ve eşitleme sonrası fark, tek sesli bildirim; aktif yarışta red ve ses yok; ikinci reader kendi bildirimi; ayar kapalıyken ses yok; ulaşılamayan reader'da ses yok. Ses tanılamada çağrı sayılarak denetlendi (gerçek hoparlör duyulmadı).
- Gerçek cihaz: `YBT.exe --ipico-saat 172.29.7.7` salt okunur denemesi — Ethernet (172.29.7.20) doğru seçildi; reader erişilemez (ping yok, ARP "Incomplete", 9999 / 10000 / 10200 kapalı) → **getdate ve setdate gerçek cihazda DENENMEDİ**. Reader buzzer'ı: IPICO Elite kılavuzu 2.4 / Developers Guide 2.3.2'de uzaktan komut yok → gönderilmedi, cihazda doğrulanacak bir komut da yok.
- Kalite kapısı 9/9 GEÇTİ (rapor `%LOCALAPPDATA%\YBT\kalite-kapisi\20261209-123455\rapor.txt`); son kopyalama adımında `dist\YBT-0.12.2.exe` açık program tarafından kilitliydi, kapının ürettiği EXE `dist\YBT.exe` ve `dist\YBT-0.12.2-ses.exe` olarak kopyalandı.

## T-079 — Revizyon 62 ek talimat: masaüstü kısayolu ve kurulum sonrası açılış, sürüm 0.12.1 (2026-12-09)

**Kalite kapısı (`derle.ps1`, 11:39–11:54):** 9 / 9 aşama GEÇTİ (statik 10, birim 419, entegrasyon 47, regresyon 410, arayüz 16 + YBT Client `--diag` 40 / 40, veri güvenliği 119, paketleme, sürüm denetimi). `dist\YBT-0.12.1.exe`, `dist\YBT-Client-Setup-0.12.1.exe` (İMZASIZ, SHA-256 `eed44d02…4f14f`), `dist\YBT.Client.exe`, `dist\YBT.Agent.exe`.

**Gerçek kurulum testi (`tools\client-kurulum-testi.ps1`, YÖNETİCİ; yalıtılmış `YBTAgentTest`, `C:\YBT-Client-Test`): 61 / 61 GEÇTİ** (aynı kaynak koddan, kapıdan hemen önce üretilen 0.12.1 paketiyle). Yeni denetimler: masaüstü kısayolu Ortak Masaüstü'nde (bütün kullanıcılar), hedef doğrudan `YBT.Client.exe`; kısayol simgesi EXE'nin simgesi ve bu simge özgün `Assets\YBT.ico` ile piksel piksel aynı; Başlat menüsü kısayolu; oturum açılışı kısayolu; bu Client'a giden tam 3 kısayol; tekrar kurulumda masaüstü kısayolu yeniden yazılmadı (korundu), elle eklenen mükerrer kopya kaldırıldı; kurulum sonunda YBT Client penceresi açıldı, bu kurulumun Agent borusuna bağlı ve YÖNETİCİ OLMADAN (Client günlüğü "yönetici yetkisi: hayır"); Client penceresi kapatılınca Agent servisi çalışmayı sürdürdü (IPC yanıt verdi); Client bildirim alanında AÇIKKEN güncelleme başarılı, kısayol korundu; kaldırmada bütün kısayollar silindi.

**Bulunan hatalar (ilk deneme 55 / 59):** (1) güncellemede açık Client `YBT.Client.exe`'yi kilitli tutuyordu → kurulum geri dönüyordu; kök neden düzeltmesi: kopyalama paylaşım ihlalinde açık Client'ları yeniden kapatıp bekler. (2) testin simge karşılaştırması `Icon(dosya, 32, 32)` ile PNG sıkıştırmalı kareyi bozuk çözüyordu (EXE simgesi doğruydu); test aynı kabuk yolunu (`ExtractAssociatedIcon`) kullanacak şekilde düzeltildi.

**Doğrulanmadı:** temiz Windows, gerçek saha bilgisayarı, başka bir Windows kullanıcı hesabıyla oturum açıp kısayolun görünmesi (Ortak Masaüstü klasörü doğrulandı), yeniden başlatma sonrası oturum açılışı kısayolu, SmartScreen.

## T-078 — Revizyon 62: YBT Client, YBT Agent ve Windows kurulum paketi, sürüm 0.12.0 (2026-12-09)

**Kalite kapısı (`derle.ps1`, 11:09–11:21, git e99b843 + kaydedilmemiş Revizyon 62 değişiklikleri):** 9 / 9 aşama GEÇTİ. `dist\YBT-0.12.0.exe` (61,7 MB), `dist\YBT-Client-Setup-0.12.0.exe` (137,7 MB, İMZASIZ, SHA-256 `37a74b1a…dd923`), `dist\YBT.Client.exe` (73,8 MB), `dist\YBT.Agent.exe` (37,4 MB), `dist\YBT.Server-linux-x64.tar.gz`. İlk deneme 8. aşamada ortam nedeniyle durdu (kapı Git Bash'ten başlatıldı, GNU `tar` Windows yolunu çözemedi; kod değişmeden PowerShell'den yeniden çalıştırıldı).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | 10 / 10 (mimari kurallar yeni projeleri de tarar) |
| 2 Derleme | Release, 0 uyarı |
| 3 Birim | 419 / 419 (yeni `Agent.Tests` 36) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 410 / 410 |
| 6 Arayüz | 16 / 16 YBT.exe tanılaması + YBT Client `--diag` 40 / 40 |
| 7 Veri güvenliği | 119 / 119 |
| 8 Paketleme | YBT.exe + sunucu paketi + Client / Agent / Setup (gömülü yük, sürüm denetimi) |
| 9 Sürüm denetimi | 0.12.0 / Revizyon 62 = YBT.exe = YBT.Server = Client = Agent = Setup = CHANGELOG |

**`Agent.Tests` (36):** kimlik kalıcı ve ad / IP'den bağımsız, farklı kurulumlar farklı kimlik, klon şüphesinde kimlik değişmez, bozuk kimlik dosyasının üzerine yazılmaz; sunucu adresi kuralı (17 durum: HTTPS, HTTP yalnızca yerel ağ + geliştirme izni, kullanıcı bilgisi / sorgu reddi); yapılandırma kalıcı, bozuk dosya korunur, gizli alan yok; sağlık denetimi (hazır / hazır değil / YBT değil / gerçek kapalı port); SQLite deposu; DPAPI cihaz anahtarı dosyada açık değil; ACL kuralları; gerçek named pipe IPC durumu; yükseltilmemiş kullanıcının yönetim isteği reddi (kalite kapısı normal kullanıcıyla çalışır); konsol kipinde sahibin ayarı kalıcı; ikinci örnek (aynı klasör / aynı boru) engeli; bozuk / 64 KB üstü istek reddi; Agent yokken sahte durum yok; gerçek `YBT.Agent.exe`: ikinci örnek çıkış kodu 3, zorla sonlandırma sonrası aynı kimlik, düzgün kapanış, Client bağlantıları kapanınca Agent çalışmayı sürdürür.

**Bulunan hata (geliştirme sırasında):** IPC çağıran kimliği `WindowsIdentity.GetCurrent` ile tanımlama düzeyinde okunamıyordu (0x542 ERROR_BAD_IMPERSONATION_LEVEL) → her `status` isteği hata veriyordu. Kök neden düzeltmesi: `PipeCallerToken` (ImpersonateNamedPipeClient → OpenThreadToken(OpenAsSelf) → RevertToSelf her durumda → TokenUser / TokenElevation / TokenGroups).

**YBT Client WPF `--diag` (40):** gerçek pencereler, süreç içi gerçek Agent (geçici klasör), 127.0.0.1 üzerinde gerçek TCP sağlık sunucusu: ana ekran değerleri Agent'tan; merkezi ad / eşleştirme "Eşleştirilmedi"; aktarım sayıları ve tablolar "Henüz geliştirilmedi", sahte satır yok, "Online" yok; Ayarlar'da internet adresinde HTTP ve izinsiz HTTP reddi, kaydetme (UAC açılmadan), Bağlantıyı Sına; ana ekran Bağlantıyı Sına / Durumu Yenile; sunucu kapalı → "Erişilemiyor"; Log Kayıtları; sihirbaz 4 adım ve Tamamla; Agent durunca "IPC bağlantısı yok" ve "güncel değil" uyarısı; Agent yeniden başlayınca aynı kimlik ve ayar.

**Gerçek kurulum testi (`tools\client-kurulum-testi.ps1`, YÖNETİCİ, kullanıcı onayıyla; yalıtılmış servis `YBTAgentTest`, `C:\YBT-Client-Test`): 46 / 46 GEÇTİ** — servis oluştu / çalışıyor / otomatik / LocalService / komut satırı, yeniden başlatma eylemleri (5 / 30 / 60 sn, 1 gün), servis SID UNRESTRICTED, sınırlı ayrıcalıklar, süreç LOCAL SERVICE; IPC; veri klasörü ve ACL'ler (kullanıcılar yazamaz, servis değiştirir, kalıtım kesik, program klasörü salt okunur); kısayollar; Program Ekle / Kaldır; imzasız gösteriliyor; ikinci örnek engeli; yükseltilmiş yöneticinin ayar kaydı; gerçek Docker sağlık denetimi `ybt-dev` 127.0.0.1:8088 ve `ybt-test` 127.0.0.1:8089 → Ready (YBT.Server 0.11.8); internet adresine HTTP reddi; süreç zorla sonlandırıldı → Windows yeniden başlattı, aynı kimlik ve ayar; servis yeniden başlatma; yükseltme (kimlik / yapılandırma dosyası değişmedi, `.eski` temizlendi); kaldırma (servis, dosyalar, kısayollar, kayıt silindi; veri korundu); yeniden kurulumda aynı kimlik; saha servisi `YBTAgent` ve `C:\YBT` değişmedi. Test servisi ve klasörü sonunda silindi. **Not:** bu test sürüm yükseltmeden önce üretilen paketle (0.11.9 etiketli, kod aynı) yapıldı; dist'teki 0.12.0 paketiyle yeniden çalıştırılmadı.

**Doğrulanmadı:** temiz Windows / sanal makinede kurulum (Windows Sandbox bu bilgisayarda yok); bilgisayar yeniden başlatıldıktan sonra servisin kendiliğinden başlaması (yalnızca otomatik başlangıç ayarı doğrulandı); yükseltilmemiş STANDART kullanıcının kurulu servise yönetim isteği (birim testte aynı kod yolu sınandı); gerçek saha bilgisayarı ve ikinci bilgisayardan LAN testi; SmartScreen davranışı; bildirim alanı simgesinin ve oturum açılışı kısayolunun gerçek oturumda çalışması; Client'ın elle (fareyle) kullanımı.

## T-077 — Revizyon 61: merkezi envanter ekranı ve senkronizasyon düzeltmesi, sürüm 0.11.9 (2026-12-09)

**Kalite kapısı (`derle.ps1`, 10:20–10:35, git 4079da4 + kaydedilmemiş Revizyon 61 değişiklikleri):** 9 / 9 aşama GEÇTİ. `dist\YBT-0.11.9.exe` (61,7 MB), `dist\YBT.Server-linux-x64.tar.gz` (teslim `C:\YBT-Server-Deploy`, SHA-256 `fd8d008e…2dddc`; sunucu kodu değişmedi, yalnızca sürüm).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | 10 / 10 |
| 2 Derleme | Release, 0 uyarı |
| 3 Birim | 383 / 383 |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 410 / 410 (yeni `Revizyon61EnvanterEkraniTests` 4) |
| 6 Arayüz | 16 / 16 WPF tanılaması (yeni `--r61`: 34 / 34 `[OK]`) |
| 7 Veri güvenliği | 119 / 119 (C:\YBT ve Masaüstü yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya EXE + sunucu paketi |
| 9 Sürüm denetimi | csproj 0.11.9 / Revizyon 61 = EXE = YBT.Server = CHANGELOG |

**Kök neden incelemesi:** kullanıcının günlüğü (`tcc-20261208.log`, salt okunur) ve önbellek dosyası: Ayarlar senkronizasyonu kutudaki kaydedilmemiş adresle yapılmış, sihirbaz kayıtlı (boş) adresi kullanmış; önbellekte yeni ad ("SPOR-COM1") vardı → sunucu / ETag / önbellek doğru, sorun iki ayrı veri kaynağı ve açık sihirbazın yenilenmemesi.

**Regresyon (Revizyon 61):** ad değişikliği ETag'i değiştirir ve önbelleğe yazılır, değişmeyen içerikte 304 (bildirim yok); ışık kuralları (gri yapılandırılmadı, kırmızı önbelleksiz erişilemez, yeşil doğrulandı, turuncu önbellekle erişilemez / anahtar iptal / yeni oturum); yenileme sırasında ışık önceki sonuçta kalır; önbelleksiz durumda revizyon / özet boş.

**WPF `--r61` (gerçek pencereler, tanılama içi gerçek HTTP sunucusu):** Envanter düğmesinin yeri / stili / yüksekliği; yarış açık değilken pencere; Ayarlar'da kaydedilmemiş adresle senkronizasyon adresi kaydeder; sütunlar ve Excel tarzı tablo; Envanteri Yenile gerçek istek; PC01 → SPOR-COM1 yeniden başlatmadan; ikinci yenileme 304; aynı anda iki istek tek isteğe birleşir; otomatik senkronizasyon (15 sn) tıklamadan yansıtır; yeni yarış sihirbazında yeni ad; reader adı / bilgisayar değişimi, yeni / devre dışı / silinen kayıtlar açık sihirbaza ve pencereye yansır; yarıştaki reader kayıtları değişmez; sunucu kapalı → turuncu, liste önbellekten, önbellek dosyası değişmez, pencere çevrimdışı yeniden açılır; sunucu açılınca kendiliğinden yeşil; arama, sıralama, sağ tık kimlik göster / kopyala, Web Admin'i Aç; anahtar / parola pencerelerde, günlükte, ayarlarda, önbellekte yok.

**Gerçek Docker (`tools\docker-testleri.ps1`, `ybt-test`, 127.0.0.1:8089): 86 / 86 GEÇTİ** — Revizyon 59 / 60 bölümleri + yeni 5c bölümü: YBT.exe `--r61` gerçek ybt-test API'sine karşı (değişiklikler test yöneticisiyle Web Admin API'si üzerinden; sunucu kapatma = ybt-test Nginx konteynerini durdurma; 34 / 34). Kullanıcının `ybt-dev` ortamına dokunulmadı (sunucu kodu değişmediği için güncelleme gerekmedi).

**Bulunan ek hata:** `tools\docker-testleri.ps1` R60 bölümünün geçici anahtar dosyası, `$env:TEMP` kısa (8.3) yol olduğu için `Remove-Item` ile silinemiyordu (iptal edilmiş test anahtarları). `[IO.File]::Delete` ile düzeltildi, kalan iki dosya silindi. **Düzeltilmiş betik bu revizyonda yeniden çalıştırılmadı.**

**Doğrulanmadı:** kullanıcının kendi `ybt-dev` ortamında elle deneme; Docker Desktop'ın tamamen kapatıldığı durum (yalnızca Nginx durduruldu).

## T-076 — Revizyon 60: merkezi bilgisayar ve reader envanteri senkronizasyonu, sürüm 0.11.8 (2026-12-08)

**Kalite kapısı (`derle.ps1`, 16:55–17:09, git 14183e7 + kaydedilmemiş Revizyon 60 değişiklikleri):** 9 / 9 aşama GEÇTİ. `dist\YBT-0.11.8.exe` (61,6 MB), `dist\YBT.Server-linux-x64.tar.gz` (teslim `C:\YBT-Server-Deploy`, SHA-256 `0aab6789…c261bd5`).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | 10 / 10 |
| 2 Derleme | Release, 0 uyarı |
| 3 Birim | 383 / 383 (`Server.Tests` 72; yeni `Revizyon60Tests`) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 406 / 406 (yeni `Revizyon60MerkeziEnvanterTests` 20) |
| 6 Arayüz | 15 / 15 WPF tanılaması (yeni `--r60`: 20 / 20 `[OK]`) |
| 7 Veri güvenliği | 113 / 113 (C:\YBT ve Masaüstü yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya EXE + sunucu paketi |
| 9 Sürüm denetimi | csproj 0.11.8 / Revizyon 60 = EXE = YBT.Server = CHANGELOG |

**Birim / regresyon kapsamı (Revizyon 60):** DPAPI anahtar deposu (dosyada açık metin yok, sunucu adresine özel, başka adresle okunamaz, boş / denetim karakterli anahtar red); önbellek (sunucu başına ayrı dosya, içindeki adres denetimi, bozuk dosya → `.bozuk-<zaman>` kopyası, atomik yazma); senkronizasyon (200 / 304 / 401 / 403 / 404 / zaman aşımı / bozuk JSON; hata durumunda son sağlam önbellek DEĞİŞMEDİ; aynı anda tek istek; anahtar günlükte yok); birleşik envanter (merkezi kayıtlar salt okunur, kaynak etiketi, ad / IP benzerliğiyle birleştirme yok, aynı IP iki bilgisayarda, bilgisayarsız merkezi reader hiçbir listede değil, birleşik envanter kaydedilemez); sihirbaz ataması (devre dışı cihaz yeni seçimde red, yarışta kullanılan korunur, `central_computer_uids`); sunucu: bilgisayar başına reader sayısı, IP:port çakışması yalnızca aynı bilgisayarda, container'da `timedatectl` çağrılmıyor (Win32Exception yok, NTP "Doğrulanmadı").

**Gerçek Docker entegrasyon testleri (`tools\docker-testleri.ps1`, proje `ybt-test`, 127.0.0.1:8089): 51 / 51 GEÇTİ** (Revizyon 59'un 42 testi + Revizyon 60 bölümü). Revizyon 60 aşamaları YBT.exe senkronizasyon koduyla gerçek sunucuya karşı: `online` (SPOR-COM1 / SPOR-COM2, COM1'de iki reader, iki bilgisayarda aynı IP; ikinci istek 304), `changed` (Web Admin'de ad / adres değişti, reader devre dışı → kimlik aynı, birleşik envanterde devre dışı), `offline` (Nginx durduruldu → Ulaşılamıyor, önbellek bayt bayt aynı), `revoked` (anahtar iptal → 401, önbellek aynı, anahtar günlükte yok). Test sonunda Nginx yeniden başlatıldı. `ybt-test` imajı `YBT-Guncelle.ps1` ile 0.11.8'e güncellendi (önce yedek).

**Gerçek tarayıcı (yerleşik tarayıcı, `http://127.0.0.1:8089`):** Dashboard "YBT.Server 0.11.8 · Revizyon 60", saat kartı "Doğrulanmadı — Docker container…" + UTC saat (hata yok); Bilgisayarlar sayfasında "Bağlı reader'lar" sütunu (sayı + adlar, devre dışı işaretli); Readerlar sayfasında "Bağlı bilgisayar" sütunu, aynı IP iki farklı bilgisayarda. Sonunda çıkış yapıldı.

**Geliştirme ortamı (`ybt-dev`, 127.0.0.1:8088):** `YBT-Guncelle.ps1` ile 0.11.8'e güncellendi (yedek `…-guncelleme-oncesi-0.11.7.dump`), üç servis sağlıklı, şema 3 / 3; kullanıcı, 20 bilgisayar, 20 reader ve işlem kayıtları korundu; çalışır durumda bırakıldı.

**Yapılamayan / doğrulanmamış:**

- Docker Desktop tamamen kapatılarak çevrimdışı deneme (yalnızca Nginx durduruldu ve dinlemeyen port kullanıldı; zamanlama kodu sunucuya başvurmuyor).
- Kullanıcının geliştirme Web Admin'inde kendi API anahtarını oluşturup YBT.exe Ayarlar penceresinden elle senkronize etmesi (pencere `--r60` tanılamasıyla programdan sınandı, elle tıklanmadı).
- Gerçek SPOR-COM bilgisayarları ve reader donanımıyla deneme; Ubuntu sunucusuna dokunulmadı.
- `-GeriYuklemeTesti` bu revizyonda yeniden çalıştırılmadı (T-075'te geçti; yedek / geri yükleme betikleri değişmedi).
- Bilinen zararsız uyarı: konteyner günlüğünde ASP.NET DataProtection anahtar klasörü uyarısı.

## T-075 — Revizyon 59: Docker tabanlı YBT sunucu altyapısı, sürüm 0.11.7 (2026-12-08)

**Kalite kapısı (`derle.ps1`, 15:50–16:05, git bf7a001 + kaydedilmemiş Revizyon 59 değişiklikleri):** 9 / 9 aşama GEÇTİ. `dist\YBT-0.11.7.exe` (61,6 MB), `dist\YBT.Server-linux-x64.tar.gz` (teslim `C:\YBT-Server-Deploy`, SHA-256 `51932b81…29294e`).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | 10 / 10 |
| 2 Derleme | Release, 0 uyarı |
| 3 Birim | 380 / 380 (`Server.Tests` 69; yeni `Revizyon59Tests` 17) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 400 / 400 (yeni `Revizyon59MerkeziSunucuTests` 13) |
| 6 Arayüz | 14 / 14 WPF tanılaması |
| 7 Veri güvenliği | 98 / 98 (C:\YBT ve Masaüstü yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya EXE + sunucu paketi |
| 9 Sürüm denetimi | csproj 0.11.7 / Revizyon 59 = EXE = YBT.Server = CHANGELOG |

**Gerçek Docker entegrasyon testleri (`tools\docker-testleri.ps1 -GeriYuklemeTesti`, Docker Desktop, proje `ybt-test`, 127.0.0.1:8089): 42 / 42 GEÇTİ.** Temiz kurulum (yeni volume); üç konteyner sağlıklı (postgres:18, ybt-server:0.11.7, nginx:1.29-alpine); `/health/ready` 200 (veritabanı + şema); PostgreSQL ve YBT.Server port yayınlamıyor, Nginx yalnızca 127.0.0.1; YBT.Server uid 1654 (root değil); yönetici oluşturma `--parola-stdin` (PowerShell boru hattı — BOM düzeltmesi gerçek ortamda doğrulandı), parola çıktıda yok; hatalı parola 401 + işlem kaydı, doğru parola giriş, `/auth/me`; güvenlik başlığı ve yabancı Origin 403; bilgisayar / reader ekle-düzenle-sil (reader'ı olan bilgisayar silinmedi), adres değişince cihaz kimliği aynı, devre dışı bırakma; API anahtarıyla envanter okuma, anahtar yazamıyor (403), iptal edilen anahtar 401; çıkış; yeniden başlatma ve `--force-recreate` sonrası kullanıcı + envanter korundu; PostgreSQL durdurulunca hazır değil 503 / giriş 503 / sunucu ayakta, veritabanı açılınca kendiliğinden toparlandı; YBT.Server süreci öldürülünce Docker yeniden başlattı; geliştirme veritabanı yedeklenip AYRI test ortamına geri yüklendi (sayılar aynı, geliştirme veritabanı değişmedi).

İlk çalıştırmada betik 35. testten sonra durdu: kök neden test betiğindeki `$ErrorActionPreference = 'Stop'` — PowerShell 5.1 docker'ın stderr ilerleme satırlarını hata saydı. `Invoke-YbtCompose` artık çağıranın ayarından bağımsız; ikinci çalıştırma 42 / 42.

**Gerçek tarayıcı (yerleşik tarayıcı, `http://127.0.0.1:8089`):** yanlış parola → "Kullanıcı adı veya parola hatalı…" iletisi; doğru parola → Dashboard (YBT.Server 0.11.7, PostgreSQL bağlı, şema 3); Bilgisayarlar → "+ Bilgisayar Ekle" ile TARAYICI-PC eklendi, "Sil" onay penceresiyle silindi, işlem kaydında `bilgisayar-eklendi` / `bilgisayar-silindi`; Çıkış → giriş sayfası, `/auth/me` 401. Sunucu günlüğünde istekler var, parola yok.

**Geliştirme ortamı (`ybt-dev`, 127.0.0.1:8088):** `YBT-Guncelle.ps1` ile güncellendi (önce yedek, geri dönüş imajı `ybt-server:onceki-ybt-dev`), `YBT-Durum.ps1`: üç servis sağlıklı, şema 3 / 3; çalışır durumda bırakıldı.

**Yapılamayan / doğrulanmamış:**

- Kullanıcının kendi yöneticisini geliştirme ortamında `YBT-AdminOlustur.ps1` ile etkileşimli oluşturması (parola kullanıcının terminalinde girilir; ben giremem).
- Ubuntu sunucusu ve üretim geçişi (`compose.uretim.yaml` yalnızca `docker compose config` ile sözdizimi denetlendi; plan uygulanmadı).
- YBT.exe "Bağlantıyı Sına" düğmesinin gerçek pencerede tıklanması (servis birim testleriyle sınandı; arayüz tanılaması yok).
- Docker Desktop kapalıyken YBT.exe: zamanlama kodu sunucuya hiç başvurmuyor ve 14 arayüz tanılaması + veri güvenliği testleri Docker'a bağlı değil; ayrıca Docker durdurularak elle denenmedi.
- Bilinen zararsız uyarı: YBT.Server konteyner günlüğünde ASP.NET DataProtection anahtar klasörü uyarısı (YBT oturumları DataProtection kullanmaz).

## T-074 — Revizyon 58: YBT Web Admin ve merkezi cihaz envanteri, sürüm 0.11.6 (2026-12-08)

**Kalite kapısı (`derle.ps1`, 11:06–11:17, git 9507a3d + kaydedilmemiş Revizyon 58 değişiklikleri):** 9 / 9 aşama GEÇTİ. Üretilen dosyalar:

- `dist\YBT-0.11.6.exe` (61,6 MB, ürün sürümü 0.11.6; Windows uygulamasında işlev değişikliği yok);
- `dist\YBT.Server-linux-x64.tar.gz` (0,9 MB, 17 dosya, YBT.Server.dll sürümü 0.11.6);
- teslim `C:\YBT-Server-Deploy`: paket + `.sha256` (SHA-256 `1579f4ad…3dde4f`, yeniden hesaplanıp eşleşti) + `KURULUM.md` (paketteki ile bayt bayt aynı).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | 10 / 10 |
| 2 Derleme | Release, 0 uyarı |
| 3 Birim | 363 / 363 (`Server.Tests` 52; yeni `WebAdminTests` 32) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 387 / 387 |
| 6 Arayüz | 14 / 14 WPF tanılaması |
| 7 Veri güvenliği | 98 / 98 (C:\YBT ve Masaüstü yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya EXE + sunucu paketi (yeni `guncelle.sh`, `geri-al.sh`, `yonetici-olustur.sh` var, LF satır sonu, parola değeri yok) |
| 9 Sürüm denetimi | csproj 0.11.6 / Revizyon 58 = EXE = YBT.Server = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **905, başarısız 0**.

**Web Admin testleri (bellek içi depo, ağ portu açılmadan):** geçişler ve hazır kayıtlar (PC01–PC20, Reader01–Reader20, adresler boş), parola özeti, varsayılan yönetici yokluğu, giriş / çerez / işlem kaydı, istek sahteciliği reddi, kilit ve oturum süreleri, roller ve son yönetici koruması, zorunlu parola değişimi, Dashboard (bağlı cihaz sayısı null), /proc ayrıştırması (örnek metin), bilgisayar / reader ekle-düzenle-pasifleştir, IP / port doğrulaması, envanter görüntüsü + ETag + API anahtarı, veritabanı yokken 503, gömülü sayfalar ve simge (Windows simgesiyle aynı bayt), pasif menü öğeleri, CLI (yönetici oluşturma / parola sıfırlama), dağıtım betikleri (`bash -n`).

**Yerel önizleme (yerleşik tarayıcı, Windows, bellek içi depo, 127.0.0.1):** giriş, Dashboard (Windows'ta CPU / RAM "Ölçülemedi", disk ölçüldü, PostgreSQL "Yapılandırılmadı", bağlı sayılar "—"), Reader01 düzenleme (IP, port, PC03, saha bilgisayarı) kaydedildi ve işlem kaydında göründü, pasif menüler.

**Yapılamayan testler (açıkça):**

- Gerçek PostgreSQL ile geçişler ve depo (`YBT_SERVER_TEST_DB` tanımlı değil; bu bilgisayarda PostgreSQL / Docker / WSL yok).
- Ubuntu'da `guncelle.sh` / `geri-al.sh` / `yonetici-olustur.sh` çalıştırma, `pg_dump` yedeği, otomatik geri dönüş — yalnızca `bash -n` sözdizimi denetimi yapıldı.
- Linux'ta gerçek `/proc` ve `timedatectl` değerleri (ayrıştırıcı örnek metinle sınandı).
- SSH tüneliyle gerçek sunucudaki Web Admin.

## T-073 — Revizyon 57: Noktalar ve geçiş süreleri tablo düzeni, sürüm 0.11.5 (2026-12-07)

**Kalite kapısı (`derle.ps1`, 21:37–21:49, git 605e120 + kaydedilmemiş Revizyon 57 değişiklikleri):** 9 / 9 aşama GEÇTİ. Üretilen dosyalar:

- `dist\YBT-0.11.5.exe` (61,6 MB, ürün sürümü 0.11.5);
- `dist\YBT.Server-linux-x64.tar.gz` (sunucu kodu değişmedi; yalnızca sürüm numarası arttı).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | 10 / 10 (yeni: Revizyon 57 kaynak denetimi) |
| 2 Derleme | Release, 0 uyarı |
| 3 Birim | 331 / 331 |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 387 / 387 (yeni `Revizyon57NoktaSutunTests` 5 test) |
| 6 Arayüz | 14 / 14 WPF tanılaması (yeni `r57` 33 denetim; `r24`, `r27` gruplu görünüme göre güncellendi) |
| 7 Veri güvenliği | 98 / 98 (C:\YBT ve Masaüstü yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya EXE + sunucu paketi |
| 9 Sürüm denetimi | csproj 0.11.5 / Revizyon 57 = EXE = YBT.Server = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **873, başarısız 0**.

**İlk kapı denemesi (21:27) başarısız oldu, EXE üretilmedi.** `r24` ve `r27`, "Tüm Sporcular" görünümünde tek bir genel sıralama bekliyordu. Revizyon 57'de farklı parkurlar mesafe gruplarında gösterildiği için sıralama artık her grubun içinde yapılıyor. Tanılamalar bu kurala göre güncellendi; program davranışı değiştirilmedi, CHANGELOG'a not edildi.

**`--r57` (gerçek WPF penceresi, simülasyon yarışı):**

- Başlık "NOKTALAR VE GEÇİŞ SÜRELERİ".
- Her mesafede (Marathon 10, Half 6, 15.5K 5, 10K 3 nokta) başlık kutucukları parkurdan geliyor; gereksiz boş sütun yok.
- 23 görünür satırda kutucuk konumu, genişliği ve değeri başlıkla aynı (±0,6 px).
- Satır yüksekliği 24 px; sütun gizliyken de 24 px.
- Geçilmemiş nokta soluk `--:--:--`.
- Tüm Sporcular'da 4 grup, mesafe sırasıyla. Grup başlığı, sütun başlığı ve satırlar aynı hizada. İlk denemede WPF'in varsayılan grup kabı 5 px kayma yapıyordu; düzeltildi.
- Aşağı kaydırınca sütun başlığı "10K" noktalarına geçiyor, yukarıda yeniden "Marathon".
- Sanallaştırma: 300 satırdan 44 satır nesnesi oluşturuldu.
- Canlı reader geçişi ve yetkili düzeltme kutucuğa anında yansıdı (mavi).
- 173 bitirmiş sporcuda Gun / Mat / F.Lap değişmedi.

**`--r50`:** ortak Start / Finish üç mesafede iki ayrı kutucuk (Start | Finish).

**Diğer tanılamalar:** `--r15`, `--r17`, `--r26` geçti.

**`--r21` (kalite kapısında yok):** ilk denemede 3 hata verdi; Start / 5K geçişi henüz tabloya yansımadan ölçülmüştü. Yeniden çalıştırınca 14 / 14 geçti; 0.11.4 EXE'siyle de geçiyor. Zamanlamaya bağlı görünüyor; kök neden araştırılmadı.

**Doğrulanmadı:**

- Gerçek yarış dosyasıyla (20.000+ sporcu) gruplu görünümde kaydırma hızı;
- açık tema görünümü (tanılama koyu temada);
- gerçek fare ile sütun başlığı tıklama.

## T-072 — Revizyon 56: YBT merkezi sunucu altyapısı, sürüm 0.11.4 (2026-12-07)

**Kalite kapısı (`derle.ps1`, 13:57–14:13, git 9ae02ad + kaydedilmemiş Revizyon 56 değişiklikleri):** 9 / 9 aşama GEÇTİ. Üretilen dosyalar:

- `dist\YBT-0.11.4.exe` (61,6 MB, ürün sürümü 0.11.4);
- `dist\YBT.Server-linux-x64.tar.gz` (0,6 MB, 14 dosya, YBT.Server 0.11.4).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | uyarı = hata (YBT.Server dahil) · mimari kural testleri 9 / 9 (YBT.Server kaynağı da taranıyor) |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 331 / 331 (yeni `Server.Tests` 20 test dahil) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 382 / 382 |
| 6 Arayüz | 13 / 13 WPF tanılaması (Windows uygulaması değişmedi) |
| 7 Veri güvenliği | 95 / 95 (C:\YBT ve Masaüstü yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya EXE + sunucu paketi (`tools\sunucu-paketle.ps1`: dosyalar, LF satır sonu, parola yokluğu, ASP.NET Core çerçevesi, sürüm) |
| 9 Sürüm denetimi | csproj 0.11.4 / Revizyon 56 = EXE = YBT.Server = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **864, başarısız 0**.

Veri güvenliği aşamasında 110 yerine 95 test çalıştı. Nedeni: aynı saatlerde kullanıcı YBT ile çalışırken C:\YBT'deki deneme yarışlarının sayısı değişti. Testler yarış klasörlerinin yalnızca geçici kopyalarını kullanır; özgün klasörlere yazılmadı.

**Yerel süreç denemesi (bu bilgisayar):**

- YBT.Server `http://127.0.0.1:5089` adresinde başlatıldı; yalnızca 127.0.0.1 üzerinde dinledi.
- `/health/live`, `/api/v1/server/info` (0.11.3 derlemesiyle) ve `/api/v1/time` yanıt verdi.
- Veritabanı yapılandırılmadığı için `/health/ready` 503 döndü.
- `ASPNETCORE_URLS=http://0.0.0.0:5089` verilince güvenlik hatasıyla BAŞLAMADI (port açılmadı).

**Teslim denetimi (14:41):**

- `tools\sunucu-teslim.ps1` → `C:\YBT-Server-Deploy\YBT.Server-linux-x64.tar.gz` (593.186 bayt, 12 dosya, YBT.Server 0.11.4, SHA-256 `c3b5dea5…f178b613`). Kopya kaynakla aynı; `sha256sum -c` geçti.
- Paket açılarak denetlendi:
  - `YBT.Server` dosyası Linux x86-64 ELF;
  - `runtimeconfig` Microsoft.AspNetCore.App 10 istiyor;
  - `kur.sh`, `ybt-server.service` ve `ybt-server.env.example` LF satır sonlu, parolasız;
  - `bash -n kur.sh` sözdizimi hatası yok.
- `derle.ps1`'e eklenen teslim adımı PowerShell sözdizimi denetiminden geçti; tam kalite kapısıyla henüz çalıştırılmadı (betiğin kendisi elle çalıştırılıp doğrulandı).

**Doğrulanmadı:** Ubuntu sunucusunda kurulum (`kur.sh`, systemd); gerçek PostgreSQL bağlantısı (bu bilgisayarda PostgreSQL yok; `YBT_SERVER_TEST_DB` tanımlı değil, gerçek veritabanı testi denetlenmedi); `timedatectl` ile NTP durumu (yalnızca Linux).

## T-071 — Revizyon 55: ortak Start / Finish ve reader gösterim düzeni, sürüm 0.11.3 (2026-12-07)

**Kalite kapısı (`derle.ps1`, 13:03–13:12, git 00fadc7 + kaydedilmemiş Revizyon 55 değişiklikleri):** 9 / 9 aşama GEÇTİ, `dist\YBT-0.11.3.exe` (61,6 MB, ürün sürümü 0.11.3; `YBT.exe` ile aynı boyut).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | uyarı = hata · mimari kural testleri 9 / 9 |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 311 / 311 |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 382 / 382 (yeni `Revizyon55GosterimTests` 5 test dahil) |
| 6 Arayüz | 13 / 13 WPF tanılaması (`--r50` 33 [OK]: sonuç kartlarında yalnızca ana makine reader'ı, saha bilgisayarındaki TP reader'ı kart değil; Reader Yönetimi'nde ortak nokta "Start / Finish", 3 mesafe, Ana Makine; 0 [HATA]) |
| 7 Veri güvenliği | 110 / 110 (C:\YBT yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya, bağımsız x64 |
| 9 Sürüm denetimi | csproj 0.11.3 / Revizyon 55 = EXE = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **859, başarısız 0**.

**Ekran görüntüsüyle kontrol edildi:** Reader Yönetimi (`r55-01-reader-yonetimi.png`): "Start / Finish · 10K, 21K, 5K · Start / Finish · Ana Makine" tek satır; TP reader'ı "PC 03" ile ayrı satır.

**Doğrulanmadı:** gerçek IPICO reader ile ekranlar; gerçek fare tıklaması.

## T-070 — Revizyon 54: doğrudan reader bağlantısı, reader kartları, zaman senkronizasyonu, sürüm 0.11.2 (2026-12-07)

**Kalite kapısı (`derle.ps1`, 12:37–12:50, git d259bbe + kaydedilmemiş Revizyon 54 değişiklikleri):** 9 / 9 aşama GEÇTİ, `dist\YBT-0.11.2.exe` (61,6 MB, ürün sürümü 0.11.2; `YBT.exe` ile aynı boyut).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | uyarı = hata · mimari kural testleri 9 / 9 |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 311 / 311 (yeni `Racing.Tests/Revizyon54Tests` 2 test dahil) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 377 / 377 (yeni `Revizyon54ReaderTests`, güncellenen `Revizyon50OrtakStartFinishTests`) |
| 6 Arayüz | 13 / 13 WPF tanılaması (`--r50` 30 [OK]: sihirbazda ana makine kartı, Reader Ekle iki yerel TCP dinleyiciyle + mükerrer deneme, kartlar, sağ tık menüsü, bağlantı kesme kırmızı, Sil, sol panel Start 0 m; 0 [HATA]) |
| 7 Veri güvenliği | 110 / 110 (Sil ham okumayı korur, Temizle / Zamanı Eşitle komut göndermez ve günlüğe yazar; C:\YBT yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya, bağımsız x64 |
| 9 Sürüm denetimi | csproj 0.11.2 / Revizyon 54 = EXE = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **854, başarısız 0**.

**İlk deneme:** `--r49` bir kez başarısız oldu ("Finished" süzgecinde 280 satır, beklenen 279). Kök neden tanılamada: demo simülasyonu canlıyken süzgeç sırasında bir sporcu daha bitirdi. Denetim artık süzgeçten önceki ve sonraki bitirmiş sayısı arasında olmayı bekliyor; ürün kodu değişmedi.

**Doğrulanmadı:** gerçek IPICO reader bağlantısı ve saat farkı; uygulama içinden gerçek NTP ölçümü (testler sahte kaynakla); reader temizleme / saat ayarlama komutları (doğrulanmış komut yok, gönderilmiyor); gerçek fare tıklaması.

## T-069 — Revizyon 53: ortak Start / Finish'te eksik Start satırı, sürüm 0.11.1 (2026-12-07)

**Kalite kapısı (`derle.ps1`, 02:36–02:45, git 2b7d09c + kaydedilmemiş Revizyon 53 değişiklikleri):** 9 / 9 aşama GEÇTİ, `dist\YBT-0.11.1.exe` (61,6 MB, ürün sürümü 0.11.1; `YBT.exe` ile aynı boyut).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | uyarı = hata · mimari kural testleri 9 / 9 |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 309 / 309 |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 369 / 369 (yeni `Revizyon53OrtakStartSatiriTests` 5 test dahil) |
| 6 Arayüz | 13 / 13 WPF tanılaması (`--r50` 23 [OK]: Mesafe Düzenle'de Start 0 m + Finish ayrı satır, Start silinemez, TP eklenip kaydedilince ayrı Start noktası yok; diğerleri değişmedi; 0 [HATA]) |
| 7 Veri güvenliği | 102 / 102 (`Revizyon52GercekYarisTests` artık satır denetimi ve `AuditSharedCourses` da yapıyor; C:\YBT yarışlarının geçici kopyası) |
| 8 Paketleme | tek dosya, bağımsız x64 |
| 9 Sürüm denetimi | csproj 0.11.1 / Revizyon 53 = EXE = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **836, başarısız 0**.

**Gerçek yarış kopyası:** kullanıcının ortak işaretli yarışının kopyasında üç mesafe Start → (TP) → Finish satırlarıyla geldi; ham okuma / nokta / reader sayısı değişmedi, özgün klasöre yazılmadı.

**Ekran görüntüsüyle kontrol edildi:** Mesafe Düzenle (`r50-01b-mesafe-duzenle.png`): Start "Finish ile aynı yer" 0 m kilitli, Finish "Ana Makine" kilitli.

**Doğrulanmadı:** gerçek fareyle tıklama (olaylar WPF yönlendirmesiyle), gerçek reader ve gerçek ortak halı verisi, yarışın özgün klasöründe yeni EXE ile açılış. Yeni API (`GetCourseRows`) önceki sürümde olmadığından "eski kodda başarısız" denemesi yapılmadı; eski davranış (yalnızca Finish satırı) `--r50` denetimiyle yakalanır.

## T-068 — Revizyon 52: ortak Start / Finish'te mükerrer cihaz ataması hatası, sürüm 0.11.0 (2026-12-07)

**Kök neden (kullanıcı günlüğünden doğrulandı):** "Start / Finish Aynı Yer" işaretlendikten sonra Mesafe Düzenle her mesafeye yeni bir ayrı "Start" noktası ekleyebiliyordu; bu noktalar Reader adımında mesafe başına Start bilgisayar / reader seçimi istiyordu. Düzeltme veri modelinde: `SaveCourse` ortak halılı mesafede ayrı Start'ı reddeder, açılışta `NormalizeSharedStarts` önceki kayıtlarda kalan geçişsiz ayrı Start'ı yalnızca parkurdan çıkarır (nokta, reader, ham okuma silinmez; geçişi olan Start'a dokunulmaz).

**Kalite kapısı (`derle.ps1`, 01:58–02:10, git dd25595 + kaydedilmemiş Revizyon 52 değişiklikleri):** 9 / 9 aşama GEÇTİ, `dist\YBT-0.11.0.exe` (61,5 MB, ürün sürümü 0.11.0; `YBT.exe` ile aynı boyut).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | uyarı = hata · mimari kural testleri 9 / 9 |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 309 / 309 |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 364 / 364 (yeni `Revizyon52OrtakStartTekrarTests` 4 test dahil) |
| 6 Arayüz | 13 / 13 WPF tanılaması (`--r50` 21 [OK]: Start Ekle kapalı, yalnızca ortak alan + TP kartı, 3 kısa bilgi satırı, eksik sayacı yalnızca TP; r49 30, r47 100, r46 25, r43 45, r41 45, r44 23, r37 16, r34 18, r35 19, r33 30, r24 14, r27 14; 0 [HATA]) |
| 7 Veri güvenliği | 102 / 102 (yeni `Revizyon52GercekYarisTests`; C:\YBT ve Masaüstündeki yarışların geçici kopyası — ham okuma, nokta, reader sayıları değişmedi) |
| 8 Paketleme | tek dosya, bağımsız x64 |
| 9 Sürüm denetimi | csproj 0.11.0 / Revizyon 52 = EXE = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **831, başarısız 0**.

**Eski kodda başarısız olduğu gösterilen:** Revizyon 52 kaynakları HEAD (0.10.9) sürümüne alınınca `Revizyon52OrtakStartTekrarTests` testlerinden 3'ü BAŞARISIZ (kullanıcı senaryosu: 5K / 10K / 21K ortak + ayrı Start'lar; servis reddi; eski yarış muafiyeti dışındaki durum); dosyalar geri yüklendi, 4 / 4 geçti.

**Gerçek yarış kopyası:** kullanıcının hatalı kayıtlarını içeren yarışın geçici kopyasında açılış düzeltmesi ayrı Start'ları parkurdan çıkardı; ham okuma / nokta / reader sayısı aynı kaldı (özgün klasöre yazılmadı).

**Doğrulanmadı:** gerçek fareyle tıklama (olaylar WPF yönlendirmesiyle), gerçek reader ve gerçek ortak halı verisi, kullanıcının yarışının özgün klasöründe yeni EXE ile açılış (yalnızca kopyada denendi).

## T-067 — Revizyon 50: ortak Start / Finish ve otomatik cihaz ataması, sürüm 0.10.9 (2026-12-07)

**Kalite kapısı (`derle.ps1`, 01:28–01:40, git 182044f + kaydedilmemiş Revizyon 50 değişiklikleri):** 9 / 9 aşama GEÇTİ, `dist\YBT-0.10.9.exe` (61,5 MB, ürün sürümü 0.10.9; `YBT.exe` ile aynı boyut).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | uyarı = hata · mimari kural testleri 9 / 9 |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 309 / 309 |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 360 / 360 (yeni `Revizyon50OrtakStartFinishTests` 7 test dahil) |
| 6 Arayüz | 13 / 13 WPF tanılaması (yeni `--r50` 15 [OK]; r49 30, r47 100, r46 25, r43 45, r41 45, r44 23, r37 16, r34 18, r35 19, r33 30, r24 14, r27 14; 0 [HATA]) |
| 7 Veri güvenliği | 90 / 90 (C:\YBT ve Masaüstündeki yarışların geçici kopyası) |
| 8 Paketleme | tek dosya, bağımsız x64 |
| 9 Sürüm denetimi | csproj 0.10.9 / Revizyon 50 = EXE = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **815, başarısız 0**.

**Eski kodda başarısız olduğu gösterilen:** `RaceEngine.cs` HEAD (0.10.8) sürümüne alınınca Revizyon 50 testlerinden 3'ü BAŞARISIZ (Start yuvası yok, Gun / Mat ve geçiş düzeni, yeniden açılışta Start yuvası); dosya geri yüklendi, 7 / 7 geçti.

**Ekran görüntüsüyle kontrol edildi:** Mesafeler tablosu (yeni sütun ilk denemede PARKUR sütununu daraltıyordu; sütun genişlikleri düzeltildi) ve tek "Ortak Start / Finish" alanı (`--r50` görüntüleri).

**Doğrulanmadı:** gerçek fareyle tıklama (olaylar WPF yönlendirmesiyle), gerçek reader ve gerçek ortak halı verisi, Spiker ekranında ortak halı geçişi için ayrı test yok (yalnızca mevcut `--r33`).

## T-066 — Revizyon 49: genel denetim, mimari güçlendirme, kalite kapısı, sürüm 0.10.8 (2026-12-06)

**Kalite kapısı (`derle.ps1`, son çalıştırma 22:33–22:52, git d7e3266 + kaydedilmemiş Revizyon 49 değişiklikleri):** 9 / 9 aşama GEÇTİ, `dist\YBT-0.10.8.exe` (61,5 MB, ürün sürümü 0.10.8; `YBT.exe` ile aynı özet).

| Aşama | Sonuç |
|---|---|
| 1 Statik analiz | Derleme uyarı = hata (tek dosya çözümleyicisi dahil) · mimari kural testleri 9 / 9 |
| 2 Derleme | Release, bütün projeler |
| 3 Birim | 309 / 309 (Protocol 58, Racing 173, Storage 63, Reader 15) |
| 4 Entegrasyon | 47 / 47 |
| 5 Regresyon | 353 / 353 |
| 6 Arayüz | 12 / 12 WPF tanılaması (r49 30, r47 100, r46 25, r43 45, r41 45, r44 23, r37 16, r34 18, r35 19, r33 30, r24 14, r27 14 [OK]; 0 [HATA]) |
| 7 Veri güvenliği | 88 / 88 (C:\YBT ve Masaüstündeki 8 yarışın geçici kopyası; özgün klasörlere yazılmadı) |
| 8 Paketleme | tek dosya, bağımsız x64 |
| 9 Sürüm denetimi | csproj 0.10.8 / Revizyon 49 = EXE 0.10.8 = CHANGELOG üst başlığı |

Toplam çalışan otomatik test: **806, başarısız 0**. Liste 478 App testi gösterir; gerçek yarış testleri her yarış klasörü için ayrı durum ürettiği için çalışan sayı daha fazladır.

Kapının ilk üç çalıştırması durdu ve `dist`'e yazmadı (beklenen davranış). Nedenler düzeltildi: R27 gerçek kopya testi WAL dosyasını kopyalamıyordu; `--r34` duvar saatine bağlıydı (gece yarısı); `--r38` `Assembly.Location` (IL3000).

**Eski kodda başarısız olduğu gösterilen regresyonlar** (dosya HEAD sürümüne alınıp test çalıştırıldı, sonra geri yüklendi):

| Düzeltme | Eski kodda |
|---|---|
| Run / Visual (`--r49`) | 36 hata |
| Canlı kayıt | zaman aşımı (okuma kayboldu) |
| ReaderData yazma hatası | (0, 2) — beklenen (2, 0) |
| Grup startı | 45 dk — beklenen 60 dk |
| Turlu düzeltme | kaydedildi — beklenen red |
| Id yeniden kullanımı | yeni mesafe Id 1, yeni nokta Id 2 = silinenlerin Id'si |
| Ondalıklı tur uzunluğu | 0 — beklenen 400,5 |

Yarış kilidi, güvenlik yedeği, Tümünü Bağla ve ayarlar.json testleri yeni davranışı sınar (eski kodda ilgili sınıf / parametre yoktu).

**Performans (bu bilgisayar, Debug):** 5.000 sporcu + 200.000 ham okuma: içe aktarma + ilk hesap 4,1 sn, veritabanından tam yeniden kurma 0,85 sn. Var olan ölçümler: 100.000 sporcu / 10 milyon okuma (T-006), 20 eş zamanlı reader (T-007), 25.000 ve 100.000 sporcuyla Excel / PDF (`Revizyon04Tests`). Canlı kayıt ve hesap `Task.Run` döngülerinde; WPF yalnızca Timing.Desktop'ta.

**Arayüz testinin sınırı (açıkça):** tanılamalar gerçek WPF pencerelerini açar; tıklama, çift tıklama, metin yazma, açılır liste ve süzgeç olayları WPF yönlendirmesiyle programdan üretilir. Gerçek fare imleci, klavye, ekran dokunuşu, sürükle-bırak, dosya seçme penceresi ve Windows ileti kutularıyla etkileşim YAPILMADI.

**Veri güvenliği eşlemesi:**

| İstenen | Kapsayan test | Durum |
|---|---|---|
| Çökme | R13 ayrı süreç zorla kapatma (T-028), yarış kilidi (çökmede kilit kalkar), canlı kayıt yeniden deneme | ✅ benzetim; gerçek elektrik kesintisi denenmedi |
| İnternet / reader kopması | ReaderSession yeniden bağlanma testleri (Reader.Tests), EventRuntime TCP testleri | ✅ yerel simülatörle; gerçek reader / ağ yok |
| Mükerrer ham veri | Revizyon 15-B / 19 / 21 / 23 mükerrer testleri | ✅ |
| Bozuk / eksik dosya | Revizyon 21 kurtarma, ondalıklı kurtarma, bozuk ayarlar.json | ✅ |
| Farklı biçimler | Revizyon 19 FSLS, 23 eski ReaderData biçimleri, gerçek yarış kopyaları | ✅ |
| Eski verinin yeni yarışa sızması | Id yeniden kullanımı, `--r49` Manuel / Toplu Derece yarış değişimi, Revizyon 21 ReaderData yalıtımı | ✅ |
| Klasör taşıma | Revizyon 21 klasör testleri (taşınan / silinen yeniden oluşturulmaz) | ✅ |
| Veritabanı yükseltmesi | Revizyon 13 / 29 / 41 şema geçişleri, gerçek eski yarış kopyaları | ✅ |
| Manuel düzeltmenin korunması | Revizyon 34 testleri, turlu düzeltme reddi | ✅ |
| Tahminin ayrı tutulması | Revizyon 26 / 34 / 35 testleri | ✅ |
| Farklı Start / Finish | Revizyon 15-B / 31 / 32 / 36 testleri | ✅ |
| Büyük yarış | T-006, T-007, performans testi | ✅ |

**Kalan riskler — denetimde bildirilen, bu revizyonda DÜZELTİLMEYEN bulgular:**
- Doğrulandı, karar gerekli: Manuel Derece saat girişi her zaman yarış gününe yerleşir. Gece yarısını geçen yarışta "00:44" girilemez ("starttan önce" diye reddedilir). Bugün çözüm yolu Gun derecesiyle giriş. Ertesi güne kendiliğinden taşımak tarih tahmini olur.
- Doğrulandı, hata değil: tahminler Revizyon 34'ten beri Excel / PDF'te "~" işaretiyle yazılıyor. Revizyon 26'nın "yazılmaz" notu eskimişti; CLAUDE.md düzeltildi.
- Doğrulanmadı (denetim ajanlarının kod okumasıyla bildirdiği; testle kanıtlanmadı):
  - kesinleşmiş sonuçta onaysız geri alma;
  - manuel zamanların göğüs no ile anahtarlanması (göğüs no değişince bağ kopabilir);
  - bekleme süresi içinde manuel / gerçek geçiş birleşmesi;
  - eşit derecelerde sıra tutarsızlığı;
  - FSLS satır sonu ";";
  - yalnızca UTF-8 okuma;
  - geçersiz paket uyarı seli (Revizyon 49'da reader başına sınırlandı);
  - eski yarış dönüşümünün yarıda kesilmesi;
  - şema yükseltmesinden önce yedek alınmaması;
  - kurtarmada simülasyon yarışının gerçek sınıfa geçmesi ihtimali;
  - YBT Kontrol onarımının hata yakalama dışında olması;
  - Yarış Aç listesi yenilenince seçimin kaybolması;
  - yeni yarış oluşturma başarısız olursa kurulum durumu.
- Gerçek donanım gerektirenler: IPICO reader bağlantısı ve ham satır biçimi, gerçek ağ kopması, iki saha bilgisayarının aynı reader'a bağlanması (Tümünü Bağla kuralı), gerçek elektrik kesintisi, çoklu monitör / yüksek DPI, gerçek fareyle kullanım.

## T-065 — Revizyon 47: özel pencere başlığı, sürüm 0.10.7 (2026-12-06)

- Debug derleme: 0 hata; 2 uyarı bu revizyonda değişmeyen dosyalarda. Tüm testler **761 / 761** — Protocol 58, Racing 173, Storage 63, Reader 15, App 452.
- `Revizyon47PencereTests` (8, yeni): içerideki pencere değişmez; görev çubuğuna taşan pencere yukarı kaydırılır; ekrandan büyük pencere çalışma alanına küçülür; en küçük boyut korunur; çoklu monitörde en çok örtüşen alana sığdırılır; bağlı olmayan ekrandaki konum birincil alana alınır; ekranı kaplarken taşma payı; geçersiz girdi.
- Tanılama `--r47` **100 [OK]**, 0 [HATA] — 16 pencere türü (ana pencere, Reader Yönetimi, Reader / genel dashboard, Canlı Geçişler, Spiker, Manuel Derece, Toplu Derece, YBT Asistan, YBT Kontrol, Ayarlar, Sporcu İçe Aktar, Mesafe Düzenle, iletişim kutusu, Saat Senkronizasyonu, ilerleme penceresi): özel başlık + simge + başlık metni, beklenen düğmeler (küçük pencerede yalnızca Kapat), Windows isabet testi (başlık HTCAPTION, düğme tıklanabilir, kenar yalnızca boyutlandırılabilirde HTLEFT), açılışta çalışma alanı içinde, Ekranı Kapla (görünen alan = çalışma alanı, görev çubuğu örtülmüyor) / Önceki Boyut, Küçült / geri, Kapat; iletişim kutusu Windows kapatma komutuyla (Alt+F4 yolu) kapandı; ana pencerede tam ekran başlığı gizliyor ve monitörü kaplıyor, çıkışta geri geliyor; sürüm numarası ana ekranda.
- Etkilenebilecek diğer tanılamalar ([HATA] yok): `--r46` 25, `--r33` 30 (Spiker tam ekran), `--r26` 15, `--r34` 18, `--r35` 19, `--r36` 16, `--r37` 16, `--r38` 14, `--r39` 11, `--r24` 14, `--r27` 14, `--r32` 15, `--r44` 23, `--r43` 45, `--r41` 45, `--r42` 15, `--r12` 6, `--r14` 21, `--r10` 8, `--r15b` 19, `--r16` 14, `--r18` 14, `--r31` 19, `--r29` 10 [OK].
- Sürüm derlemesi (`derle.ps1`, Release; gerçek yarışların Masaüstü'ndeki geçici kopyası): **779 / 779** — Protocol 58, Racing 173, Storage 63, Reader 15, App 470 → `dist\YBT-0.10.7.exe` (61,5 MB).
- Doğrulanmadı: gerçek fareyle sürükleme / çift tık (isabet testiyle yapısal olarak doğrulandı), ikinci monitör (bu bilgisayarda 1 monitör; tanılama ikinci monitör varsa kendisi denetler), farklı DPI ölçeği, açık tema görünümü.

## T-064 — Revizyon 46: filtreli ve basit bilgisayar / reader seçimi, sürüm 0.10.6 (2026-12-06)

- Debug derleme: 0 hata; 2 uyarı bu revizyonda değişmeyen dosyalarda. Tüm testler **753 / 753** — Protocol 58, Racing 173, Storage 63, Reader 15, App 444.
- Yeni metinlere göre güncellenen test: `Revizyon44CihazAtamaTests` ("bilgisayar ve reader seçilmedi", "reader seçilmedi").
- `Revizyon46CihazSecimTests` (13, yeni):
  - envanter süzgeci: seçilen bilgisayarın reader'ları başta, bağsız reader'lar her listede, başka bilgisayara bağlı reader listede yok; bağlar boşsa 20 reader; bilinmeyen bilgisayar kimliği dosya hatası (dosyaya yazılmaz);
  - başka bilgisayara bağlı reader atanamaz; envanter sonradan değişirse ağaçta sorun görünür;
  - tek bilgisayar + tek reader; bir bilgisayar + üç reader; iki mesafede ortak Finish (tek kayıt, çakışan reader reddedilir);
  - uzak Finish (PC 11, ana makine kendiliğinden bağlanmaz, sorun yok); ana makinede Finish; Start ve Finish farklı bilgisayarlarda;
  - bilgisayar değişince eski reader'lar noktadan kaldırılır; ham okumalı reader ve elle eklenmiş reader varken değişiklik reddedilir (ham okuma korunur).
- Tanılamalar (gerçek pencereler, [HATA] yok): `--r46` **25 [OK]** (22 seçenekli Bilgisayar listesi, bilgisayar seçilmeden reader listesi kapalı, PC 04'te süzülmüş 19 reader, CP2 özeti, Start PC 02 / uzak Finish PC 11, Finish Ana Makine'ye taşındı, PC 05 / PC 06 değişiminde liste değişti, kullanılan reader seçilemez, İleri etkin, Online yok, Reader Yönetimi, yeniden açılış), `--r44` 23 (ilk koşuda 2 [HATA]: bağlantı kimliği özette görünmüyordu → özet IP ya da bağlantı kimliğini gösteriyor, yeniden koşuda temiz), `--r43` 45, `--r41` 45, `--r42` 15, `--r12` 6, `--r14` 21, `--r10` 8, `--r15b` 19, `--r16` 14, `--r18` 14, `--r31` 19, `--r29` 10 [OK].
- Sürüm derlemesi (`derle.ps1`, Release): ilk denemede gerçek yarış kopyası testleri (14) "klasör bulunamadı" ile durdu — yarış klasörleri derleme sırasında `C:\YBT`'den Masaüstü'ne taşınmıştı (kod hatası değil; silinmedi). Testler Masaüstü'ndeki aynı 7 yarışın geçici kopyasıyla (`YBT_R29_REAL` / `YBT_R35_REAL`) yeniden çalıştırıldı: **771 / 771** — Protocol 58, Racing 173, Storage 63, Reader 15, App 462 → `dist\YBT-0.10.6.exe` (61,5 MB).
- Doğrulanmadı: açılır listelerin fareyle kullanımı (tanılama kodla seçti); envanterde gerçek reader → bilgisayar bağları ve gerçek IP'ler (dosyada boş).

## T-063 — Revizyon 45: hazır bilgisayar ve reader seçim sistemi, sürüm 0.10.5 (2026-12-06)

- Debug derleme: 0 hata; 2 uyarı bu revizyonda değişmeyen dosyalarda. Tüm testler **740 / 740** — Protocol 58, Racing 173, Storage 63, Reader 15, App 431.
- `Revizyon45CihazEnvanteriTests` (13, yeni):
  - envanter: ilk açılışta 20 + 20, adresler boş; dosyadaki adres ve ek cihazlar korunur, kapasite 25 / 30'a çıkar; bozuk ya da kimliği tekrarlı dosyaya yazılmaz;
  - tek bilgisayar + tek reader (IP'siz kayıt, bağlanılmaz, bağlantı testinde "test edilmedi");
  - envanterdeki IP / port ve bilgisayar adresi kayda geçer;
  - tek bilgisayara üç reader; aynı seçim tekrar kaydedilince mükerrer yok; işaret kaldırılınca çıkar; Reader Yönetimi grupları;
  - aynı reader başka bilgisayara / noktaya atanamaz, nerede kullanıldığı yazar; `SaveReader` de reddeder; kaldırınca başka yerde kullanılır;
  - ortak Start ve Finish (Ana Makine, ikinci ana makine yok); farklı mesafelerde ortak cihaz, aynı bilgisayar başka noktada;
  - yeni yarış boş atamayla başlar, envanter kullanılabilir; doğrudan ağ reader'ı atanamaz; ham okumalı reader işaret kaldırılınca silinmez; yeniden açılışta atamalar ve kurulum özeti notu;
  - regresyon (tanılama bulgusu): ana Finish'teki saha bilgisayarı reader'ı "Ana Makine" gösterilmez.
- Tanılamalar (gerçek pencereler, [HATA] yok): `--r45` **24 [OK]** (envanter ayrı klasörde, 21 bilgisayar kutucuğu, bilgisayar seçilmeden reader bölümü kapalı, PC 04 + Reader 03 / 07 / 12, ortak Start / Finish, kullanılan reader soluk ve konumu yazılı, ortak cihaz, Online yok, "Reader Seç", Reader Yönetimi, önceki yarış ayrı), `--r44` 23, `--r43` 45, `--r41` 45, `--r42` 15, `--r12` 6, `--r14` 21, `--r10` 8, `--r15b` 19, `--r16` 14, `--r18` 14, `--r31` 19, `--r29` 10 [OK].
- Sürüm derlemesi (`derle.ps1`, Release): **770 / 770** — Protocol 58, Racing 173, Storage 63, Reader 15, App 461 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.10.5.exe` (61,5 MB); ürün 0.10.5, dosya 0.10.5.0.
- Doğrulanmadı: seçim penceresinin fareyle kullanımı (tanılama kutucukları kodla seçti); gerçek IP'li envanterle reader bağlantısı; envanter düzenleme ekranı yok (dosya / ileride merkezi sunucu).

## T-062 — Revizyon 44: kurulumda bilgisayar ve reader atamaları, sürüm 0.10.4 (2026-12-06)

- Debug derleme: 0 hata; 2 uyarı bu revizyonda değişmeyen dosyalarda (`MainWindow.Revision06.cs` CS8604, `Revizyon21KlasorTests.cs` xUnit2029). Tüm testler **727 / 727** — Protocol 58, Racing 173, Storage 63, Reader 15, App 418.
- Yeni kurala göre güncellenen testler: `Revizyon43CMetreKurulumTests` (TP reader'ları artık bir saha bilgisayarında, her reader ayrı port — aynı bilgisayarda aynı IP:port reddediliyor).
- `Revizyon44CihazAtamaTests` (16 durum, yeni):
  - ağaç yalnızca aktif yarışın parkurlarından; önceki yarışın bilgisayar / reader'ı yeni yarışa gelmez; parkura eklenen TP ağaçta kendiliğinden;
  - bir bilgisayara 3 ve 5 reader (adlar benzersiz, nokta / bilgisayar kutudan); Reader Yönetimi grupları aynı reader'ları içerir;
  - aynı bilgisayarda aynı IP:port reddi, farklı saha bilgisayarında aynı yerel IP kabul;
  - aynı adrese ikinci bağlantı açılmaz (yerel TCP dinleyicisiyle);
  - ortak cihaz: 10K KM5'in 3 reader'ı 21K'da kullanıldı — reader / bilgisayar sayısı değişmedi, 21K 5200 m, 10K 5000 m; ortak noktayı tek parkurdan çıkarmak cihazları silmedi;
  - üç farklı Finish (ana / B / C): bağımsız bilgisayarlar, ortak Finish adayı ve seçimi;
  - eksik bilgisayar / reader ve bilgisayarsız reader kurulumu engeller; bağlantı kimliği (AnyDesk) saklanır; çevrimdışı kurulum tamamlanır, bağlantı yok;
  - reader'ı olan bilgisayar noktadan kaldırılamaz, sonra kaldırılır, kayıt silinmez; ikinci noktaya bağ yeniden açılışta korunur;
  - adres ayrıştırma (IP / boş / bağlantı kimliği; geçersiz IPv4 reddi); ikinci ana makine reddi.
- Tanılamalar (gerçek pencereler, [HATA] yok): `--r44` **23 [OK]** (önceki yarışın cihazı yok; 2 mesafe kutusu; 6 noktada "Bilgisayar Ekle / Seç"; eksikte İleri kapalı + sorun kutuda; aynı noktada 3 reader; aynı IP:port reddi; "Ortak Cihaz Kullan" ile yeni kayıt yok; farklı Start / Finish; "ortak" etiketi; Online yok; yalnızca Geri / İleri; Reader Yönetimi satırları ve "Atanan yarış"; yeniden açılışta atamalar), `--r43` 45, `--r41` 45 (yeni kutu düzenine uyarlandı), `--r42` 15, `--r12` 6, `--r14` 21, `--r10` 8, `--r15b` 19, `--r16` 14, `--r18` 14, `--r31` 19, `--r29` 10 [OK].
- Ekran görüntüsüyle bulunan ve düzeltilen: koyu temada mesafe adı, nokta başlığı ve bilgisayar adı siyah kalıyordu; Reader Yönetimi "Atanan yarış" her satırda "Tüm mesafeler" yazıyordu.
- Sürüm derlemesi (`derle.ps1`, Release): **754 / 754** — Protocol 58, Racing 173, Storage 63, Reader 15, App 445 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.10.4.exe` (61,5 MB); dosya özellikleri: ürün 0.10.4, dosya 0.10.4.0.
- Doğrulanmadı: "Bilgisayar Ekle / Seç", "Reader Ekle", düzenle / sil ve "Ortak Cihaz Kullan" pencerelerinin fareyle kullanımı (tanılama servisleri doğrudan çağırdı, pencereler açılmadı); gerçek reader ve saha bilgisayarıyla bağlantı testi.

## T-061 — Revizyon 43-C: zorunlu kurulum kontrolü ve metre bazlı mesafe, sürüm 0.10.3 (2026-12-06)

- Debug derleme: 0 hata; 2 uyarı bu revizyonda değişmeyen dosyalarda (`MainWindow.Revision06.cs` CS8604, `Revizyon21KlasorTests.cs` xUnit2029). Tüm testler **711 / 711** — Protocol 58, Racing 173, Storage 63, Reader 15, App 402.
- Yeni kurallara göre güncellenen testler (7): `Revizyon14AppTests.Km_kurallari` (Finish = uzunluk mesajı), `Revizyon41KurulumTests` (StartList / Reader'lar / Ödül zorunlu, tarih eksikse Eksik, çevrimdışı yarış reader kaydı + "ödül yok" ile tamamlanır, kayıt yokken `CompleteSetup` reddedilir).
- `Revizyon43CMetreKurulumTests` (38 durum, yeni):
  - metre girişi: 350, 750, 1500, 5000, 10000, "21097,5", "21097.5", "21 097,5 m", 42195, "42195 m", "42,195" (= 42,195 m); reddedilen: negatif, "abc", "5km", "21.097,5", "10.000", "42.195", 4 ondalık, üst sınır;
  - `CheckRaceLength` (0 zorunlu, 42,195 m → "METRE" uyarısı); `Text` ↔ `TryParse` tr-TR / en-US / de-DE kültürlerinde kayıpsız;
  - parkurlar kaydedilip yeniden açıldı ve kurulum tamamlandı: Çocuk 350 m, Çocuk 750 m, 5K (TP 2500), 10K (TP 5000), yarı maraton 21097,5 (TP 5000 / 10000 / 15000 / 20000), maraton 42195 (TP 5000 / 10000 / 21097,5 / 30000 / 40000) — uzunluk ve TP metreleri aynen;
  - mevcut tam sayı uzunluklar (42195, 10000) yeniden açılışta değişmedi;
  - parkur kuralları: Start 0 m, Finish = uzunluk, TP ≤ uzunluk, sıra, TP metresi zorunlu, negatif;
  - engelleme: StartList yok, chip eşleşmesi olmayan sporcu, uzunluk 0 ya da km ile karıştırılmış (42,195), parkur noktasında reader kaydı yok, ödül seçimi yok; eksiksiz çevrimdışı kurulum (bağlantısız) tamamlanır; önceki adım bozulunca yeniden kilit;
  - oransal tahmin ondalıklı metreyle: 21097,5 m'lik parkurun 10548,75 m'si → tam yarı süre; maratonun 21097,5 m'si → tam yarı süre.
- Testin bulduğu kök neden: `EventDatabase` uzunluk / nokta metresini `GetInt32` ile okuyordu → 21097,5 yeniden açılışta 21097 oluyordu ve uzunluk değişince Finish metresi eşleşmediği için güncellenmiyordu. `GetDouble` ile düzeltildi (şema değişmedi).
- Tanılamalar (gerçek pencereler, [HATA] yok): `--r43` **45 [OK]** (Tag List / StartList yokken Mesafeler'e atlanamaz, İleri pasif + kırmızı neden, sol listede ilerideki adımlar pasif, yalnızca Geri / İleri, hatalı mesafeli StartList ile ilerlenemez, DURUM sütunu, "10.000 m" gösterimi, Düzenle'de "42,195" reddi ve 42195 kaydı, mesafe silinince StartList yeniden kilit, eksikte Özet'e geçilmez, çevrimdışı reader kaydı + "Ödül yok" ile Tamamla etkin), `--r41` **45 [OK]** ("Daha Sonra Yap" yok, StartList yüklenmeden İleri pasif, 21K "Ödül yok" kutusu kaydı, pencere kapanınca adım kaydı), `--r42` 15, `--r12` 6, `--r14` 21, `--r10` 8, `--r15b` 19, `--r16` 14, `--r18` 14, `--r31` 19 [OK].
- Sürüm derlemesi (`derle.ps1`, Release): **738 / 738** — Protocol 58, Racing 173, Storage 63, Reader 15, App 429 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.10.3.exe` (61,5 MB); dosya özellikleri: ürün 0.10.3, dosya 0.10.3.0.
- Doğrulanmadı: fareyle elle deneme (İleri pasifken kırmızı nedenin okunabilirliği, sol listede pasif adımlar); Toplu Derece penceresinde ondalıklı metreli gerçek parkurla deneme (hesap motoru testli, pencere denenmedi); program beklenmedik kapanırken (süreç öldürme) son adımın kaydı ayrı süreçle denenmedi — adım her geçişte yazılıyor.

## T-060 — Revizyon 43-B: StartList'ten otomatik mesafe, sürüm 0.10.2 (2026-12-06)

- Debug derleme: 0 hata; tüm testler **673 / 673** — Protocol 58, Racing 173, Storage 63, Reader 15, App 364.
- `Revizyon43BStartListMesafeTests` (27 durum, yeni):
  - addan kesin uzunluk: "10K", "5 km", "15,5K", "21.1 KM", " 42,195 k " → metre; "Maraton", "Half Marathon", "10M", "10K Elite", "Trail 7,5", "0K", boş → çıkarılmaz;
  - değer sınıflandırma: boş / #N/A / #REF! / "-" / "?" / geçerli ad;
  - StartList yokken Mesafeler adımı NotConfigured (zorunlu, kurulumu engeller);
  - yalnızca geçerli mesafeler oluşur (yalnızca Finish, Finish km = uzunluk); hatalı ve boş satırlar göğüs no ile kaydedilir; uzunluğu doğrulanmamış mesafe → Missing, doğrulanınca kalkar;
  - geçerli mesafesi olmayan liste mesafe oluşturmaz;
  - yeniden yükleme: sayılar güncellenir, sorun bildirimi kalkar; parkur, doğrulanmış uzunluk, resmi start, reader ve ham okuma korunur; listede olmayan mesafe silinmez; önceki yarışın mesafesi gelmez; eski CSV aktarımı da hatalı değerden mesafe oluşturmaz.
- Tanılamalar (gerçek pencereler): `--r43` **34 [OK]** (Mesafe Ekle yok, sütunlarda SİL yok, "— doğrulanmalı", #N/A / boş bildirimi, Düzenle penceresinde Uzunluk / Tur / En Kısa Geçerli Derece, StartList yeniden yükleme), `--r41` **42 [OK]**, `--r42` 15, `--r12` 6, `--r14` 21 [OK]; [HATA] yok.
- Sürüm derlemesi (`derle.ps1`, Release): **700 / 700** — Protocol 58, Racing 173, Storage 63, Reader 15, App 391 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.10.2.exe` (61,5 MB); dosya özellikleri: ürün 0.10.2, dosya 0.10.2.0.
- Doğrulanmadı: gerçek StartList dosyasıyla ve fareyle elle deneme (kalem / çift tık, Düzenle'de uzunluk girme); ana ekrandan StartList yüklendikten sonra sihirbaza dönünce tablonun yenilenmesi yalnızca kod yoluyla (pencere etkinleşmesi tanılamada tetiklenmedi, `Go` ile yeniden kuruldu).
## T-059 — Revizyon 43: bağımsız yeni yarış, sade Mesafeler adımı, sürüm 0.10.1 (2026-12-06)

- Kök neden: yeni yarışta önceki yarışa bağlı sihirbaz penceresi yeniden kullanılıyordu (veri kopyalanmıyordu). Düzeltmeden sonra `--r43` ile doğrulandı: A yarışının sihirbazı açıkken B oluşturulunca eski pencere kapandı, B'nin yeni penceresi B'ye bağlı.
- Debug derleme: tüm testler **646 / 646** — Protocol 58, Racing 173, Storage 63, Reader 15, App 337.
- `Revizyon43BagimsizKurulumTests` (7, yeni):
  - tamamen yapılandırılmış önceki yarıştan sonra yeni yarış: mesafe, grup, sporcu, reader, bilgisayar, ham okuma, Tag List yok; tek nokta Finish;
  - StartList yalnızca 5K / 10K / 21K oluşturur, her biri yalnızca Finish ile, resmi start yok;
  - iki bağımsız yarış yeniden açılınca kendi parkur / reader / bilgisayar / resmi start / yarım kurulum adımını korur, birbirine karışmaz;
  - mesafe silme: uyarı sayıları (6 sporcu, 6 chip, 1 reader, 2 ham okuma); sporcu, chip eşleşmesi, ham okuma ve reader korunur; ilişkisiz mesafe uyarısız silinir;
  - reader paylaşımı: yeni reader kaydı yok, 10K parkuru aynı, 21K km'leri korunur, boş nokta kalkar; reader'lı nokta ve Finish aday olmaz.
- Tanılamalar (gerçek pencereler): `--r43` **24 [OK]**, `--r41` **42 [OK]** (yeni düğmelere güncellendi), `--r42` 15, `--r12` 6, `--r14` 21 [OK]; [HATA] yok.
- Sürüm derlemesi (`derle.ps1`, Release): **667 / 667** — Protocol 58, Racing 173, Storage 63, Reader 15, App 358 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.10.1.exe` (61,5 MB); dosya özellikleri: ürün 0.10.1, dosya 0.10.1.0.
- Doğrulanmadı:
  - kalem / çöp kutusu / satır çift tıklaması fareyle elle denenmedi (tıklama işleyicisi ve onay pencereleri tanılamada açılmadı; silme ve paylaşım servis düzeyinde sınandı);
  - "Başka Mesafede de Kullan" penceresi açılıp elle seçim yapılmadı (düğmenin görünmesi ve servis sınandı);
  - gerçek StartList ve gerçek reader ile denenmedi.

## T-058 — Revizyon 42-B: erken finish okuması uyarısı, sürüm 0.10.0 (2026-12-06)

- Debug derleme: tüm testler **639 / 639** — Protocol 58, Racing 173, Storage 63, Reader 15, App 330.
- `Revizyon42DereceTests` +2 (toplam 25):
  - 15 dk sınırla:
    - resmi starttan 10 dk ÖNCE finish okuması → uyarı yok;
    - 10. dakika okuması → 1 uyarı, Gun Time boş, "Uyarılar" kritik 1;
    - 48. dakika → Gun Time 48:00, genel sıra 1, uyarı kalır, 3 ham okuma;
    - Asistan denetiminde "En Kısa Geçerli Derece altında finish okuması" bulgusu (1 sporcu);
    - 00:00:00 yapılınca uyarı kalkar ve 10. dakika finiş olur (önceki davranış).
  - Ortak halı:
    - start geçişi ve 2. dakikadaki tekrar (ara nokta kanıtı yok) → uyarı yok;
    - 5K geçişinden sonra 12. dakika → 1 uyarı;
    - 48. dakika geçerli finiş; 5 ham okuma.
- Tanılama `--r42` (`--demo`): **15 [OK], 0 [HATA]**. 10K'da değer en hızlı finişerin süresi + 1 dk yapıldı: 3 sporcu işaretlendi, ana tablodaki Gun Time ⚠ satırı 3 (süre metni aynı), ham okuma sayısı azalmadı.
- Sürüm derlemesi (`derle.ps1`, Release): **660 / 660** — Protocol 58, Racing 173, Storage 63, Reader 15, App 351 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.10.0.exe` (61,5 MB); dosya özellikleri: ürün 0.10.0, dosya 0.10.0.0.
- Regresyon tanılamaları: `--r15` 10, `--r24` 14, `--r26` 15, `--r29` 10 [OK]; [HATA] yok.
- Doğrulanmadı:
  - ⚠ ekran görüntüsünde görülmedi (Gun Time sütunu görüntünün dışında kaldı; denetim tablo satır metnini okudu);
  - Sporcu Detayı'ndaki açıklama satırı yalnızca derlendi, pencerede açılıp görülmedi;
  - gerçek reader verisiyle denenmedi.

## T-057 — Revizyon 42: En Kısa Geçerli Derece girişi, sürüm 0.9.9 (2026-12-06)

- Debug derleme: tüm testler **637 / 637** — Protocol 58, Racing 173, Storage 63, Reader 15, App 328. Yeni uyarı yok.
- `Revizyon42DereceTests` (23, yeni):
  - kutucuk → saniye (saat 0 / boş, uzun mesafe, 00:00:00, kenar değerler);
  - hatalı kutucuk (dakika / saniye 60, saat 100, eksi, ondalık, harf) reddedilir ve kutucuk adı söylenir;
  - kayıtlı saniye kutucuklara kayıpsız bölünür ve geri birleşir.
  - Motor davranışı (değişmedi):
    - 15 dk sınırla 10. dakikadaki finish okuması finiş sayılmaz ama ham kaydı saklanır; 48. dakikadaki okuma finiş olur, erken okuma değişmeden durur;
    - 00:00:00 ile aynı okuma finiş sayılır;
    - 10 dakikalık Start → 5K etabı ⚠ işaretlenir, Gun Time değişmez;
    - iki mesafenin değeri bağımsız ve yeniden açılınca korunur.
- Tanılama `--r42` (`--demo`): **13 [OK], 0 [HATA]**.
  - Yeni Parkur Mesafesi penceresinde alan adı, Saat / Dakika / Saniye ve varsayılan 00:00:00.
  - Dakika 60 kaydedilmedi; 5K 0:18:30 → 1110 sn; maraton 2:05:07 → 7507 sn; düzenleme penceresinde kayıpsız; 5K etkilenmedi.
  - Mesafe Düzenle: kutucuklar dolu, saniye 75 kaydedilmedi, 01:50:00 → 6600.
  - Sihirbaz: 7 mesafede kutucuklar, maraton 01:45:30 → 6330 sn, 5K değişmedi.
- Tanılamada bulunup düzeltilen: dar alanlarda (Mesafe Düzenle yarım genişlik, sihirbaz) tema iç boşluğu rakamları gizliyordu. Kutucuk en az 40 px, yatay iç boşluk küçültüldü; Mesafe Düzenle'de alan tam genişlikte kendi satırına alındı (ekran görüntüsüyle denetlendi).
- Sürüm derlemesi (`derle.ps1`, Release): **658 / 658** — Protocol 58, Racing 173, Storage 63, Reader 15, App 349 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.9.9.exe` (61,5 MB); dosya özellikleri: ürün 0.9.9, dosya 0.9.9.0.
- Regresyon tanılamaları: `--r14` 21, `--r15` 10, `--r15b` 19, `--r18` 14, `--r41` 41 [OK]; [HATA] yok.
- Doğrulanmadı: pencereler fareyle / klavyeyle elle kullanılmadı (tanılama kutucuklara programdan yazar); gerçek reader verisiyle denenmedi.

## T-056 — Revizyon 41: adım adım yarış kurulum sihirbazı, sürüm 0.9.8 (2026-12-06)

- Debug derleme: tüm testler **614 / 614** — Protocol 58, Racing 173, Storage 63, Reader 15, App 305.
- Yeni testler (20):
  - `Revizyon41StorageTests` (2): şema 15 okuma / yazma; şema 14 → 15 yükseltmesinde mevcut veri korunur ve `setup_state` yazılmaz.
  - `Revizyon41KurulumTests` (18):
    - yeni yarış; yarım kurulumun sürdürülmesi; kurulum kaydı olmayan eski yarış;
    - çevrimdışı tamamlama; planlanan start (resmi start değişmez);
    - çok mesafe + çok Finish + ortak nokta; çok bilgisayar ve her birinde çok reader; reader'dan türeyen bilgisayar;
    - noktayı parkurdan çıkarma uyarısı; ödül kuralları; zamanlama sorunları; bozuk kurulum kaydı;
    - yerel TcpListener ile bağlantı testi; simülasyon yarışı; boş klasör algılama ve yerinde yarış;
    - yarış bilgisi doğrulama; yeniden tamamlama.
- Tanılama `--r41` (`--demo` OLMADAN, ayrı `--data-root`): **41 [OK], 0 [HATA]**.
  - Gerçek pencerelerle: Yeni Yarış alanları, standart klasör, aynı adlı yarış engeli.
  - 8 adım ve alt düğmeler; Tag List boş → Eksik → onay (60 chip); StartList "daha sonra" ve içe aktarma.
  - 2 mesafe, ortak Start + ortak Köprü, ek Finish B, planlanan start (Gun Time boş).
  - 3 bilgisayar, 6 reader: Online yok; bağlantı testi reader durumunu değiştirmedi.
  - Zamanlama: mesafeye özel pencere. Ödül: 10K tanımlı, 21K Uyarı. Özet.
  - Kaydet ve Daha Sonra → yarış kapat / aç → sihirbaz Ödül adımından kendiliğinden açıldı.
  - Tamamla: resmi start yok, bağlantı yok. Yeniden açılışta sihirbaz açılmadı; menüden özet adımıyla açıldı.
  - Reader'lı nokta çıkarma sorusu ("Hayır" → kayıt yok); kurulum kaydı olmayan yarış; "[Kurulmamış]" boş klasör → 1. adım.
- Tanılama sırasında bulunan ve düzeltilen hatalar:
  - tamamlanmış yarışta menüden açılan sihirbaz özet yerine son adımı gösteriyordu (`--r41` denetimi regresyon testi);
  - özet ve mesafe tablolarında iki satırlık metin kırpılıyordu (sabit 24 px satır);
  - zamanlama sayfasında "Başlangıç" kutusu dar, "Gelişmiş ayarlar" başlığı koyu temada okunmuyordu;
  - ödül sayfasında "Tanımlı (Windows kullanıcı adı)" yazıyordu; ad yalnızca ipucunda.
- Sürüm derlemesi (`derle.ps1`, Release): **632 / 632** — Protocol 58, Racing 173, Storage 63, Reader 15, App 323 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.9.8.exe` (61,5 MB); dosya özellikleri: ürün 0.9.8, dosya 0.9.8.0.
- Regresyon tanılamaları: `--r12` 6, `--r31` 19, `--r36` 16, `--r39` 11, `--r21` 14, `--r13` kalıcılık 18 [OK]; [HATA] yok.
- Doğrulanmadı:
  - gerçek reader ve uzak saha bilgisayarıyla bağlantı testi (yalnızca yerel kapalı port ve yerel TcpListener);
  - sihirbaz fareyle elle kullanılmadı (tanılama düğmeleri programdan tıklar);
  - yeni gerçek yarışta YBT Kontrol penceresiyle aynı anda açılma etkileşimi ayrıca denenmedi.

## T-055 — Revizyon 39: YBT program simgesi, sürüm 0.9.7 (2026-12-06)

- Debug derleme: tüm testler **594 / 594** — Protocol 58, Racing 173, Storage 61, Reader 15, App 287.
- `Revizyon39SimgeTests` (3, yeni):
  - özgün görselin SHA-256 özeti sabit, 256 × 256;
  - ICO 10 boyut (16 – 256), her kare bildirilen boyutta ve 32 bit RGBA PNG;
  - csproj `ApplicationIcon` + `Resource`, açılışta `AppIcon.ApplyToAllWindows()`.
- Bulunan ve düzeltilen hata: kullanıcının ICO'sundaki 256 px kare 24 bit RGB PNG. WPF / WIC simge okuyucusu bu kareyi atladı (ilk `--r39`: "ICO boyutları: 16 … 128" [HATA]). Kare 32 bit RGBA olarak yeniden yazıldı; betik ve `--r39` her pikselin özgünle aynı olduğunu doğruladı. Regresyon testi: kare biçimi denetimi.
- Tanılama `--r39` (`--demo`): **11 [OK], 0 [HATA]**
  - ICO 16 – 256 ve kare biçimli kareler; 256 px kare özgün görselle piksel piksel aynı;
  - EXE kaynağında 1 simge grubu, 16 – 256 px;
  - ana pencere, Hakkında, Spiker Ekranı ve Mesafe Düzenle simgesi = program simgesi;
  - Hakkında'da 64 px simge ve önceki metin.
- `--r38` yeniden: 14 [OK] (sürüm v0.9.7, revizyon 39).
- Sürüm derlemesi (`derle.ps1`, Release): **612 / 612** — Protocol 58, Racing 173, Storage 61, Reader 15, App 305 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.9.7.exe` (61,4 MB); dosya özellikleri: ürün 0.9.7, dosya 0.9.7.0; Windows'un EXE'den çıkardığı simge programın simgesi.
- Doğrulanmadı:
  - masaüstü kısayolu, görev çubuğu ve Başlat menüsü gözle denetlenmedi (EXE kaynağı API ile okundu);
  - pencere başlık çubuğundaki simge ekran görüntüsüyle değil, pencere özelliğiyle denetlendi;
  - kurulum programı yok.

## T-054 — Revizyon 38: Program sürüm numarası, sürüm 0.9.6 (2026-12-06)

- Debug derleme: tüm testler **591 / 591** — Protocol 58, Racing 173, Storage 61, Reader 15, App 284.
- `Revizyon38SurumTests` (6, yeni): "+commit" eki atılır, revizyon / derleme tarihi okunur; eksik / bozuk bilgi uydurulmaz ("?" / boş); gerçek derlemeden okuma; csproj ayarları (`Version`, `YbtRevision`, `IncludeSourceRevisionInInformationalVersion=false`, meta veri); `src` altında hiçbir .cs / .xaml dosyasında güncel sürüm metni yok; CHANGELOG en üst kaydı = csproj sürüm + revizyon ve numaralandırma düzeni (önceki sürümden bir sonraki).
- `Revizyon38LogTests` (2, yeni): HATA satırında "Program: …", bilgi / uyarı satırları ve ekrandaki olay kaydı değişmez; sürüm atanmamışsa satır eskisi gibi.
- Tanılama `--r38` (`--demo`): **14 [OK], 0 [HATA]** — etiket "v0.9.6" = Windows ürün sürümü 0.9.6, dosya sürümü 0.9.6.0; etiket görünür, küçük, gri; Hakkında sürüm / revizyon 38 / derleme tarihi; günlükteki HATA ve açılış satırında sürüm; YBT Kontrol raporunda sürüm. Ekran görüntüsünde başlık düzeni değişmedi.
- Sürüm derlemesi (`derle.ps1`, Release): **609 / 609** — Protocol 58, Racing 173, Storage 61, Reader 15, App 302 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.9.6.exe` (60,9 MB); dosya özellikleri: ürün 0.9.6, dosya 0.9.6.0.
- Doğrulanmadı: Release EXE'nin Windows Özellikler penceresi elle açılmadı (aynı bilgi `FileVersionInfo` ile okundu); beklenmeyen hata penceresi gerçek bir çökme ile denenmedi.

## T-053 — Revizyon 36: Start Geçiş Penceresi (Start Window Time), sürüm 0.9.5 (2026-12-06)

- Debug derleme: tüm testler **583 / 583** — Protocol 58, Racing 173, Storage 59, Reader 15, App 278.
- `Revizyon36StartPenceresiTests` (9, yeni):
  - dakika:saniye doğrulaması ve sınırlar (1 sn – 6 saat);
  - yeni yarışa genel ayar, kapat / aç sonrası kalıcılık (YBT.db meta + `races.start_window_seconds`);
  - değeri olmayan önceki sürüm yarışı 60:00 açılır;
  - yoğun 5K (30:00) / 10K (25:00) / maraton (genel 10:00), yarış öncesi okuma start sayılmaz, pencere dışı okuma silinmez, Mat Time boş kalır;
  - farklı resmi startlı gruplar (pencere her grubun kendi startından);
  - ortak halı: pencere açıkken finish start sayılmaz, ara nokta kanıtıyla geç start kabul, pencere dışı sayacı;
  - yarış sürerken uzatma / kısaltma / geri alma: ham okuma ve elle düzeltme sayısı değişmez, 40. dakikadaki elle start korunur, Mat Time doğru;
  - kesinleşmiş sonuçta onaysız değişiklik reddedilir;
  - manuel start doğrulaması mesafenin penceresini kullanır.
- `Revizyon36GercekYarisTests` (C:\YBT'deki 7 yarışın GEÇİCİ kopyası, `YBT_R35_REAL`): pencere 6 saate uzatılınca start kaybı / değişimi 0, 1 dakikaya kısaltılınca yeni start 0, ham ve manuel kayıt sayıları aynı, eski değere dönünce startlar aynı. Tüm kopyalar 60:00 ile açıldı; ara nokta kanıtıyla kabul edilen geç ortak halı startı 0 (sonuçlar değişmedi).
- `Revizyon34StorageTests`: şema numarası sabit 13 yerine `SchemaVersion` ile karşılaştırılır (şema 14).
- Bulunan ve düzeltilen hata: ortak halıda pencere dışındaki elle finish start sayılıyordu (Revizyon 23 eski yarış testi yakaladı) → elle start istisnası yalnızca ayrı Start noktasında.
- Tanılama `--r36` (`--demo`): Mesafe Düzenle (Genel ayar / Mesafeye özel, kutu etkinliği, bilgi satırı, kaydet → motor) ve Ayarlar (yeni yarış varsayılanı, bu yarışın değeri, yeniden hesap mesajı) — **16 [OK], 0 [HATA]**; ekran görüntüleri r36-01/02/03.
- Gerileme tanılamaları (`--demo`): `--r15b` 19, `--r26` 15, `--r31` 19, `--r32` 15, `--r33` 30, `--r34` 18, `--r35` 19, `--r37` 16 [OK]; hiçbirinde [HATA] yok.
  - Not: toplu çalıştırmada `--r31` ilk denemede rapor yazmadan ~2 sn içinde normal kapandı (günlükte hata yok). Tek başına yeniden çalıştırınca 19 [OK]. Neden bulunamadı, kayıt altında.
- Sürüm derlemesi (`derle.ps1`, Release): **601 / 601** — Protocol 58, Racing 173, Storage 59, Reader 15, App 296 (`C:\YBT` yarışlarının geçici kopyası dahil) → `dist\YBT-0.9.5.exe` (60,9 MB).
- Doğrulanmadı: gerçek reader / gerçek yarış günü denemesi; fareyle elle kullanım (tanılama pencereleri kodla sürer).

## T-052 — Revizyon 37: Dışa Aktar ekranı mesafe ve kategori seçim hatası, sürüm 0.9.4 (2026-12-06)

### Kök neden

- `ExportDialog` Mesafe kutusunu yalnızca kapsam "Mesafe", Kategori kutusunu yalnızca kapsam "Kategori" iken etkinleştiriyordu. Varsayılan "Tüm yarış sonuçları"nda ikisi de kapalıydı; kapsam tek seçimliydi; kategori listesi yarış genelindendi.

### Otomatik testler (`Revizyon37DisaAktarTests`, 5 test, yapay yarış)

- Tüm sonuçlar / yalnızca mesafe / yalnızca kategori / mesafe + kategori: Excel'e yazılan göğüs numaraları seçimle birebir, sayı eşit.
- Kategori listesi mesafeye göre değişir; cinsiyet değeri listede yok; boş kategori listelenmez.
- Finish yapanlar ve filtrelenmiş liste, mesafe + kategori süzgeçleriyle.
- Eski Mesafe / Kategori kapsamları (asistan) aynı sonuç.
- PDF dikey ve yatay: yazılan sporcu sayısı = seçim; tablo göğüs numaraları = seçim (PDF metni kodlu olduğundan dosyadan değil tablodan doğrulandı).

### Tanılama `--r37` (`--demo 300`, simülasyon): 16 [OK], 0 [HATA]

- Varsayılan kapsamda Mesafe ve Kategori kutuları etkin.
- Mesafe + kategori seçimiyle canlı kapsam satırı ve sayı; Excel'e yazılan sayı eşit.
- Mesafe değişince kategori listesi yenilenir; seçim yeni listede yoksa "Tüm kategoriler".
- "Sadece finish yapan" kapsamında kutular etkin; PDF sayfa yönü yalnızca PDF'te görünür; PDF yazılan sayı eşit.

### Sürüm derlemesi

- Debug: 573 / 573 (gerçek yarış kopyası ortam değişkenleri olmadan).
- Sürüm derlemesi (`derle.ps1`, Release): **585 / 585** — Protocol 58, Racing 173, Storage 59, Reader 15, App 280 (`C:\YBT` yarışlarının geçici kopyası dahil; özgün klasörlere yazılmadı). `dist\YBT-0.9.4.exe` (60,9 MB). Derleme uyarısı: önceki sürümlerde de bulunan `MainWindow.Revision06.cs` CS8604 (tanılama kodu, değişmedi).

### Doğrulanmamış

- Dışa Aktar ekranı fareyle elle denenmedi (tanılama pencereyi kodla sürdü).
- Gerçek yarış kopyasında mesafe / kategori dışa aktarma sayıları ayrıca karşılaştırılmadı (motor aynı; yapay yarışla test edildi).

## T-051 — Revizyon 35: Toplu Derece Hesaplama otomatik analiz ve aksiyon hatası, sürüm 0.9.3 (2026-12-06)

### Kök neden

- Ödül kuralı tanımlı değilse (yeni ve eski yarışlarda başlangıçta hep tanımsız) `BatchEstimator.Preview` sporcuları incelemeden boş önizleme döndürüyordu.
- Pencere yalnızca "Önizle" düğmesiyle analiz ediyordu ve engel metni sönük bir satırdaydı.
- Marathon + 10K seçilince bu yüzden tüm sekmeler 0 görünüyordu. Veri ve hesaplama doğruydu; ekrana gelmeyen analizdi.

### Otomatik testler

- Debug (gerçek yarış değişkeni olmadan): **566 / 566 geçti** (Protocol 58, Racing 173, Storage 59, Reader 15, App 261).
- Sürüm derlemesi (`derle.ps1`, Release): **580 / 580** — Protocol 58, Racing 173, Storage 59, Reader 15, App 275. App, `C:\YBT` eski yarışlarının (`YBT_R29_REAL`) ve YBT.db içeren 7 yarışın (`YBT_R35_REAL`) geçici kopyası üzerindeki testleri de içerir; özgün klasörlere yazılmadı. `dist\YBT-0.9.3.exe` (60,9 MB).

**Yeni testler**
- `Revizyon35TopluAnalizTests` (11, sentetik; Revizyon 34 kurgusu: 10K'da CP2 reader'ı çalışmadı):
  - kural tanımsızken analiz dolu (21 sporcu: 1 mevcut, 19 eksik, hepsi hesaplanabilir, 1 değerlendirilemeyen); uygulama "ödül kuralları tanımlanmamış" ile reddedilir, hiçbir şey yazılmaz;
  - neden boşken analiz var, uygulama "Hesaplama nedeni zorunludur." ile reddedilir;
  - boş göğüs no aralığı = mesafedeki tüm kayıtlı sporcular; yalnızca başlangıç / yalnızca bitiş; eşleşmeyen aralık ve başka mesafenin numaraları → "Göğüs numarası aralığında…";
  - eksik geçiş yok → "Seçilen kontrol noktasında eksik geçiş bulunamadı.";
  - hesaplanabilir satırda önceki / sonraki nokta adı ve gerçek geçiş; CP1'i olmayan sporcuda önceki = start matı; tahmin her zaman ikisinin arasında; sayaçlar tekil;
  - CP metresi 0 → tümü hesaplanamayan, neden "metre bilgileri eksik";
  - hiç okuma yok → "Yarış verileri henüz işlenmemiş";
  - yalnızca Finish okuması olan sporcular → "Önceki gerçek geçiş yok…";
  - geçersiz seçim (Finish, başka mesafenin noktası, yarım arıza aralığı, olmayan mesafe / nokta) → analiz hatası, boş ekran nedeni;
  - analizden sonra gelen gerçek okuma onayda tahminin önüne geçer; tahmin ham okuma olmaz; yeniden analizde "tahmini mevcut"; geri alma;
  - ödül adayları hesaplanacaklardan ayrı sayılır, tahmin almaz.
- `Revizyon35GercekYarisTests` (`YBT_R35_REAL`; yalnızca `YBT.db*` geçici klasöre kopyalanır, özgün klasöre yazılmaz):
  - C:\YBT'deki 7 yarış kopyasının her mesafesinin her ara noktası analiz edildi (2 + 33 + 33 + 33 + 32 + 0 + 4 = 137 mesafe / nokta, nokta başına 4–200 ms).
  - Analiz hatası yok, sayaçlar tekil, toplam = mesafenin kayıtlı sporcusu, tahminler önceki ile sonraki gerçek geçişin arasında, kural tanımsızsa uygulama engeli var, eksik yoksa boş ekran nedeni var.
  - Hesaplanabilir eksiği olan her noktada sırasıyla denendi: kural tanımsız → engellendi; neden boş → engellendi; eşleşmeyen aralık → neden yazıldı; uygulandı → resmi Gun Time ve ham okuma değişmedi, ödül adaylarına yazılmadı → geri alındı. Toplam 13 + 12 + 12 + 12 = 49 mesafe / nokta.
  - Ayrıca küçük bir mesafede kural tanımlanınca eksiği olan 5 sporcunun tümü ödül adayı oldu. Uygulama doğru olarak "Uygulanacak tahmin yok." dedi (2 kopyada).
  - **istanbul marathon 2026, Marathon / 10K** (bildirilen seçim):
    - 7.439 sporcu: geçişi mevcut 6.613, eksik 85 (hesaplanabilir 32, hesaplanamayan 53), henüz değerlendirilemeyen 741.
    - Hesaplanamayan 53 sporcunun hepsinde start matı ve 5K okuması yok, yani önceki gerçek geçiş yok. Resmi start sporcunun ölçümü sayılmaz; bu kural değişmedi.
    - Kopyada uygulama: 32 tahmin yazıldı, sonra geri alındı.
- Gerileme: Revizyon 34 / 26 testleri değişmeden geçti (`Blocker` = analiz hatası ∪ uygulama engeli).
- **Geliştirmede bulunan sorunlar:**
  - İlk gerçek kopya testi küçük mesafede "kural tanımlanınca hepsi ödül adayı" durumunu hata saydı. Yazılım doğru davranıyordu; test bu durumu ayrıca denetleyecek şekilde düzeltildi.
  - Sürüm derlemesinde `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli` iki kez aralıklı başarısız oldu ("18 finiş satırı, 16 farklı sporcu"); tek başına ve bir tam turda geçiyordu.
  - Kök neden deterministik bir testle doğrulandı: sırasız gelen erken Finish okuması aynı geçişle birleşip finiş zamanını öne çekince `LivePassTracker` aynı sporcu için ikinci geçerli finiş satırı üretiyordu (Canlı Geçişler'de mükerrer satır; sonuçlar etkilenmiyordu).
  - Düzeltildi: yeni satır eskisinin yerine geçer.
  - Regresyon testleri `LivePassTrackerTests` (+2): sırasız erken okuma, ardışık düzeltmeler, aynı güncellemede geç + erken okuma, açılışta yüklenen satırın yerine geçme.
  - Simülasyon testi düzeltmeden sonra art arda 15 / 15 geçti.
  - `derle.ps1` artık başarısız testin iletisini yazar ve trx kaydı tutar.

### Tanılama (EXE içinde, simülasyon, `--demo 300 --seconds 25 --speed 400`)

- `--r35`: **19 / 19 [OK]**.
  - Marathon 40K reader'ları kesildi; kural tanımsız, neden boş, aralık boş.
  - Mesafe / nokta seçilince düğmeye basılmadan analiz edildi: 111 sporcu, 9 eksik, 9 hesaplanabilir.
  - Satır: önceki 35K → tahmini geçiş / Gun / Mat → sonraki Finish.
  - Uyarı şeridi görünür, Onayla ve Uygula kapalı. 7 sayaç kutusu. Analiz hiçbir şey yazmadı.
  - Kural tanımlanınca: 5 ödül adayı ayrı sekmede, 4 hesaplanacak, uygulama yalnızca nedeni bekledi; neden yazılınca açıldı.
  - Eşleşmeyen göğüs no aralığı nedeni yazıldı; aralık boşaltılınca 111 sporcuya dönüldü.
  - Nokta 5K seçilince analiz yenilendi ("eksik geçiş bulunamadı").
  - Uygulama: 4 tahmin, ödül adaylarına yazılmadı, ham okuma değişmedi; yeniden analizde "tahmini mevcut 4"; geri alındı.
  - Ekran görüntüleri: kural tanımsız / aralık boş / diğer nokta / uygulanmaya hazır.
- Gerileme:
  - `--r34` 18 / 18, `--r26` 15 / 15, `--r31` 19 / 19, `--r32` 15 / 15 [OK].
  - `--r33` 30 [OK], 0 [HATA] ve 1 [--] (tek monitör).
  - `--r33` satır sayısı Revizyon 34'te 34'tü. O tanılamanın bazı denetimleri simülasyon anındaki duruma bağlı koşullu satırlardır; spiker koduna bu revizyonda dokunulmadı.

### Doğrulanmayanlar

- Pencere fareyle elle kullanılmadı: uyarı şeridindeki "Ödül Kurallarını tanımla…" düğmesi, Ödül Kuralları penceresi kapanınca yenileme, alanlara klavyeyle yazma. Tanılama pencere yöntemlerini doğrudan çağırdı.
- Teknik hata yolu ("Analiz sırasında teknik hata oluştu") yalnızca kod incelemesiyle; hata oluşturan bir test kurgusu yok.
- Gerçek reader ile kullanılmadı. Gerçek yarış denetimi yalnızca geçici kopyada yapıldı; kullanıcının C:\YBT yarışlarına tahmin yazılmadı.

## T-050 — Revizyon 34: Manuel Derece Girişi, Toplu Derece Hesaplama, ödül koruması, sürüm 0.9.2 (2026-12-04)

### Otomatik testler

- Debug (gerçek yarış değişkeni olmadan): **554 / 554 geçti** (Protocol 58, Racing 173, Storage 59, Reader 15, App 249).
- Sürüm derlemesi (`derle.ps1`, Release): **560 / 560** — Protocol 58, Racing 173, Storage 59, Reader 15, App 255 (App içinde `C:\YBT` eski yarış klasörlerinin geçici kopyası üzerinde gerçek yarış testleri; özgün klasörlere yazılmadı). `dist\YBT-0.9.2.exe` (60,9 MB).

**Yeni testler** (sentetik: 10K = Start · CP1 3 km · CP2 6 km · ana Finish; 5K = Start · CP1 2,5 km · CP2 4 km · ayrı "Finish B"; 10K'da CP2 reader'ı çalışmadı)
- `Revizyon34ManuelDereceTests` (10):
  - tek sporcuda iki eksik satır (saat + Gun derecesi) tek işlemde; sonuç, `CourseManual`, Gun Time ve ham okuma sayısı; kayıtlı manuel satır kilitli; yeniden açılışta korunur;
  - Mat derecesi referansı; önceki / sonraki sıra, geçersiz saat, negatif derece, parkur dışı nokta hataları; olağan dışı etap uyarısı ayrı onaysız kaydedilmez; neden zorunlu;
  - gerçek ölçüm kilidi; düzeltme onaylayan olmadan reddedilir, onayla sonuca girer; ham okuma ve ham geçiş değişmez; geri alınınca ham ölçüm geçerli, kayıt iptal görünür;
  - toplu önizleme sayaçları (19 eksik), önizleme yazmaz, göğüs no / arıza aralığı, Start / Finish ve başka mesafenin noktası engellenir; uygulama tek işlem; Gun / Mat / sayaç / ham okuma değişmez; tekrar istek üzerine yazmaz; grup geri alma geçmişi korur; kural kaldırılınca engellenir;
  - ödül koruması: genel ilk 3 + ilk 3'te parkuru eksik 2 sporcu → 2, 3, 4, 5 korunur, 15 hesaplanır; koşan sporcu, kadın, yaş kategorisi, erkek sırası; koruma yetkili onayı olmadan kapanmaz;
  - farklı mesafe / ayrı Finish noktası: satırlar mesafenin kendi parkuru, ana Finish'e giriş reddedilir, manuel Finish B girişi sporcuyu bitirmiş yapar;
  - geç gelen gerçek veri tahmini geçmişe alır; tahmini satıra manuel giriş; farklı zamanlı gerçek okuma çakışma bildirir (bir kez); manuel işlemin geri alınması gerçek okumayı silmez;
  - kesinleşmiş sonuçta onaylayan zorunlu, toplu tahmin uygulanmaz;
  - asistan örnek komutu ("…ödül alabilecek sporculara dokunma"): kural yokken uygulanmaz; kural tanımlıyken ödül adayları hariç 15 tahmin; yalnızca 10K'nın CP2'si; geri alma;
  - dışa aktarma tablosunda " (M)" ve "~" işaretleri ve 2 açıklama satırı.
- `Revizyon34StorageTests` (3): tek işlem yazımı ve bilgiler; `manual_times` / `manual_time_info` silinemez, bilgi değiştirilemez; geri alma iptal eder; ödül kuralları ekle / güncelle / kaldır, negatif reddedilir; şema 12 → 13 (eski manuel zaman korunur).
- `Revizyon34ValidatorTests` (4): doğrulayıcı hata / uyarı kodları, metre yoksa uyarı yok, giriş metni ayrıştırma (saat, Gun / Mat derecesi, geçersiz değerler).
- Güncellenen: `Revizyon26AssistantTests` kurgusu ve `--r26` tanılaması ödül kuralı 0 tanımlar (tanımsız kuralda toplu tahmin artık bilerek engelleniyor); `Revizyon26StorageTests` şema sürümünü sabit "12" yerine "≥ 12" denetler.
- **Geliştirmede bulunan sorunlar:**
  - Ödül riskindeki "üst sıralarda parkuru eksik sporcu" sayacı tüm sıralamaya yayılıyordu; reader arızasında herkes korunuyordu. Artık yalnızca ödül sınırı içindeki eksikler sayılıyor (test: 15 hesaplanabilir).
  - Toplu Derece penceresinde ödül kuralı etiketi başka yoldan tanımlanan kuralı göstermiyordu ("TANIMLANMAMIŞ" kalıyordu); her önizlemede yenileniyor.

### Tanılama (EXE içinde, simülasyon, `--demo 300 --seconds 25 --speed 400`)

- `--r34`: **18 / 18 [OK]**.
  - Marathon 40K reader'ları kesildi.
  - Manuel Derece Girişi penceresi: 10 parkur satırı, gerçek satırlar kilitli; erken değer reddedildi ve satırda açıklandı; Gun derecesiyle kayıt; Geçiş Süreleri'nde mavi hücre ve ipucu.
  - Toplu Derece Hesaplama: yalnızca ara noktalar listelendi; kural tanımsızken engellendi; önizleme (8 eksik: 3 hesaplanabilir, 5 ödül adayı); uygulama ödül adaylarına yazmadı; grup geri alma.
  - Manuel işlemin geri alınması. Ham okumalar tüm adımlarda değişmedi.
  - Ekran görüntüleri: yüklendi / kaydedildi / önizleme / uygulandı.
- Gerileme: `--r26` 15 / 15, `--r31` 19 / 19, `--r32` 15 / 15, `--r33` 34 / 34 [OK].

### Doğrulanmayanlar

- Pencereler fareyle elle kullanılmadı: Manuel Zaman bağlam menüsünün açılması, "Düzelt…" penceresi, Ödül Kuralları penceresi, onay kutuları. Tanılama, pencere yöntemlerini doğrudan çağırdı.
- Oluşturulan Excel / PDF dosyası gözle incelenmedi (işaretler tablo düzeyinde testli).
- Gerçek reader ve gerçek yarışta kullanılmadı.
- "Yetkili onayı" parola / rol doğrulaması değildir: onaylayanın adı, neden ve onay kutusu kaydedilir.

## T-049 — Revizyon 33: Canlı Spiker Ekranı, sürüm 0.9.1 (2026-12-04)

### Otomatik testler

- Debug (gerçek yarış değişkeni olmadan): **537 / 537 geçti** (Protocol 58, Racing 169, Storage 56, Reader 15, App 239).
- Sürüm derlemesi (`derle.ps1`, Release): **543 / 543** — Protocol 58, Racing 169, Storage 56, Reader 15, App 245 (App içinde `C:\YBT` eski program yarış klasörlerinin geçici kopyası üzerinde gerçek yarış testleri; özgün klasörlere yazılmadı). `dist\YBT-0.9.1.exe` (60,8 MB).

**Yeni testler** (`Revizyon33SpikerTests`, 14; sentetik veri: 10K = Start, 5 KM, Finish 10K; 21K = Start, 5 KM, 15 KM, Finish 10K (ara nokta), Finish 21K)
- Akış kurulmadan önce var olan 15 finiş canlı akışta yok, geçmiş incelemede 15 (en yeni önce).
- Pencere açıkken içe aktarılan (akışa bildirilmeyen) 10 finiş canlı akışa düşmez; aynı anda gelen 1 canlı finiş düşer.
- Aynı geçişin 8 tekrar okuması ve 5 dk sonra aynı halıdan yeniden geçiş: tek finiş kaydı, süre ilk geçişten.
- Okumaların geliş sırası ≠ geçiş sırası; Mat Time sırası farklı: sıra gerçek geçiş zamanına göre.
- Yoğun finiş: 400 sporcu × 5 okuma karışık sırayla, arada rastgele hesap. Sonuç:
  - 400 tekil kayıt;
  - geçiş zamanına göre sıralı;
  - son 10 doğru;
  - kuyruk boş;
  - işleme < 2 sn.
- İki Finish noktası (Revizyon 31):
  - Finish 10K süzgecinde yalnızca 10K, Finish 21K süzgecinde yalnızca 21K finişleri görünür.
  - "Finish 10K" kontrol noktası olarak seçilince yalnızca 21K geçişleri görünür.
  - 15 KM halısında okunan 10K sporcusu gösterilmez (parkurunda yok).
  - Kontrol noktası kutucuğu o noktanın süresini, Finish kutucuğu resmi sonucu gösterir.
- Durdurma: 7 yeni geçiş sayılır, ekran sabit; devamda son 10 doğru.
- Sonuç henüz hesaplanmadan gösterilmez. Resmi start yokken finiş gösterilmez; start sonradan verilince finiş gelir ve süre doğrudur.
- Start matı yoksa Mat Time boş; sonradan DSQ olan finişte süre yerine durum.
- Yalnızca okuma: akış işlemlerinden sonra motor yeniden hesap istemez, sonuçlar ve işlenen okuma sayısı aynı.
- Göğüs no arama: geçmiş dahil; bitirmemiş sporcuda kayıt yok; bilinmeyen numara null.
- **Regresyon (geliştirmede bulundu):** aynı geçişin okumaları karışık sırayla gelince kayıt ilk işlenen okumanın zamanında kalıyordu. Artık ilk görülme zamanına taşınıyor.
- **Uçtan uca (gerçek TCP reader simülatörü + Çevrimdışı Dosya):**
  - pencere açılmadan önceki finiş canlı değil;
  - açıkken gelen canlı finiş (tekrar okumasıyla) tek kayıt;
  - aynı anda USB dosyasından içe aktarılan finiş canlı akışta yok, sonuçta var (3 finişer), geçmişte 3.

**Aralıklı test düzeltmesi:** `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli`.
- 0.7.7'den beri "yüke bağlı aralıklı" olarak kayıtlıydı; bu turda tek başına 5 denemede 2 kez başarısız oldu (beklenen 17 / 18, gerçek 16).
- Kök neden testteydi. `ResultsChanged` arka plandaki hesap döngüsünden çağrılıyor. Döngü değişiklikleri motordan alıp dinleyiciye henüz iletmemişken test `RecalculateNow()` çağırıp hemen anlık görüntü alıyordu.
- Ürün kodunda karşılığı yok: Canlı Geçişler kuyrukla çalışır ve bir sonraki turda tamamlanır.
- Düzeltme: uçuştaki bildirim koşulla beklenir. Finiş gerçekten kaybolursa test yine başarısız olur.
- Düzeltmeden sonra tek başına 8 / 8 geçti.

### Tanılama `--r33` (EXE içinde, `--demo 300 --seconds 25 --speed 400`)

34 [OK], 0 [HATA] (bu bilgisayarda iki monitör var):
- **Pencere:** bağımsız (sahipsiz, görev çubuğunda, boyutlandırılabilir); ana pencere kullanılabilir; varsayılan süzgeç Tüm mesafeler + Tüm Finish.
- **Açılış:** açılışta var olan 174 finiş canlı akışta gösterilmedi.
- **Canlı finişler:**
  - en çok 10 kutucuk;
  - mükerrer yok;
  - geçiş zamanına göre sıralı;
  - hepsi pencere açıldıktan sonra bitiren ve motorda geçerli finiş;
  - yalnızca en yeni turuncu;
  - göğüs no / ad ve büyük süre motorla aynı.
- **İkinci pencere:** en çok canlı geçişi olan kontrol noktası ("25K") süzgeci. Birinci pencere etkilenmedi; yalnızca 25K geçişleri (5); kutucuk o noktanın süresini gösteriyor.
- **Güncelleme süresi:** iki pencerenin güncelleme turu canlı akış sırasında ortalama 1,02 ms, en çok 1,60 ms.
- **Durdur / devam:** durdurulmuşken ekran sabit, 14 yeni geçiş sayıldı; devamda son 10.
- **Diğer kontroller:**
  - geçmiş inceleme (turuncu "yeni" yok);
  - Son 10 (canlı);
  - göğüs no arama;
  - Gun Time büyük;
  - yazı ×1,2;
  - tam ekran ve geri dönüş.
- **İkinci monitör (Windows API ile denetlendi):** spiker penceresi ana pencerenin bulunmadığı monitöre taşındı (spiker DISPLAY1, ana pencere DISPLAY2); ana pencere kendi monitöründe kaldı ve kullanılabilir; ikinci monitörde tam ekran monitörü tam kaplıyor (1920 × 1080); tam ekrandan çıkınca pencere o monitörde kaldı.
- **Yalnızca görüntüleme:** spiker işlemleri ham kayıt sayısını ve sonuçları değiştirmedi.
- **Çevrimdışı dosya:** 5 Finish okuması içe aktarıldı, 5 sporcu sonuçta bitirdi, canlı akışa düşmedi.
- **Kapanış:** pencereler kapatıldı, abonelikler kaldırıldı.

Ekran görüntüleri (geçici klasörde, depoya konmadı): canlı, durdurulmuş, tam ekran, ikinci monitörde tam ekran (1920 × 1080) ve kontrol noktası penceresi. Görsel denetim:
- koyu zemin;
- turuncu göğüs no;
- beyaz ad;
- yeşil büyük süre;
- en yeni kutucuk turuncu çerçeveli;
- ince kenarlıklar.

### Regresyon tanılamaları (Debug EXE)

- `--ops`: 14 [OK], 0 [HATA]
- `--r31`: 19 [OK], 0 [HATA]
- `--r32`: 15 [OK], 0 [HATA]
- `--r17`: 6 [OK], 0 [HATA]

### Doğrulanmadı

- Gerçek IPICO reader ile sahada canlı spiker ekranı.
- Fareyle elle kullanım (düğmeler ve pencere taşıma tanılamada kodla tetiklendi).
- Uzun yarış boyunca (saatlerce) bellek kullanımı. Akış en çok 20.000 canlı kayıt tutar, eskileri atar; ham kayıtlar etkilenmez.
- **Kullanıcı kararı bekliyor:** elle zaman girişi ve yarış sırasında ReaderData klasörüne gelen dosyalar canlı spiker akışına girmiyor.

## T-048 — Revizyon 32: mesafeye özel geçiş süreleri, sürüm 0.9.0 (2026-12-04)

### Otomatik testler

- Debug (gerçek yarış değişkeni olmadan): **523 / 523** — Protocol 58, Racing 169, Storage 56, Reader 15, App 225.
- Sürüm derlemesi (`derle.ps1`, Release): **529 / 529** — Protocol 58, Racing 169, Storage 56, Reader 15, App 231 (App içinde `C:\YBT` eski program yarış klasörlerinin geçici kopyası üzerinde gerçek yarış testleri; özgün klasörlere yazılmadı). `dist\YBT-0.9.0.exe` (60,8 MB).

**Yeni testler** (`Revizyon32ParkurTests`, sentetik veri; 5K = 3 nokta, 10K = 4 nokta, 50K = 12 nokta)
- Tek tabloda (Tüm Sporcular) her satır kendi parkur uzunluğunda (`CoursePasses`, `CourseSplits`, `CourseReached`); 5K sporcusunun başka mesafenin CP2'sindeki gerçek okuması hiçbir alana girmez, ham kaydı saklanır.
- Tanımlı ama geçilmemiş nokta: değer boş, sıra kaymaz, "Eksik Kontrol Noktaları" 1, kritik uyarı 1. Tanımsız nokta: eksik değil, uyarı yok, YBT Asistan'da yok, tahmin önerilmez. Kontrol denetiminin "Eksik kontrol noktası" bulgusunda yalnızca gerçekten eksik olanlar.
- Bir mesafeye TP eklemek (Mesafe Düzenle) ve Reader Yönetimi'nden yeni nokta eklemek / km değiştirmek diğer mesafeleri değiştirmez (parkuru kaydedilmemiş mesafe dahil — kök neden 2).
- Excel (mesafe başına sayfa; tek mesafede tek sayfa), PDF (bölüm sütunları), CSV (mesafe başına başlık) ve seçili sporcu dışa aktarma yalnızca kendi noktaları.
- Eski yarış: her mesafe kendi EventData tanımıyla; kaydı silinmiş (varsayılan) parkur Kontrol'de güvenli düzeltme olarak görünür ve yeniden işlemede özgün tanıma göre kaydedilir; kullanıcının düzenlediği parkur korunur; ham kayıt sayısı değişmez.
- Gerçek kopya denetimlerine eklendi: `YBT_R27_REAL` (`CourseSplits` uzunluğu), `YBT_R29_REAL` (her sporcunun ara süre dizileri parkur uzunluğunda; kaydedilmemiş eski parkur kalmadı).

**Uyarlanan testler** (yeni kurala göre; gizlenmedi)
- `Revizyon03RuntimeTests.Excel_ciktisi_gercek_xlsx_ve_istenen_sutunlarla_olusur`: "5 km" noktası `SavePoint` ile eklenip mesafenin parkurunda olmadığı halde Excel'de sütun bekleniyordu (bildirilen hatanın ta kendisi). Nokta artık parkura Mesafe Düzenle yoluyla eklenir, sonra sütun beklenir.
- `Revizyon31FinishTests.Parkuru_kaydedilmemis_mesafe_ek_Finish_noktasini_kendiliginden_almaz`: yeni Finish eklenince parkur önce sabitlenir (yeni kural); Revizyon 31'in "varsayılan parkur yalnızca ana Finish" kuralı parkur kaydı ek Finish'ten sonra silinerek ayrıca denetlenir.

### Masaüstü tanılamaları (simülasyon, 300 sporcu)
- `--r32`: **15 / 15 [OK]** — her mesafeden bir sporcunun Sporcu Detayı ARA SÜRELER alanı kendi parkuru (10K: Start, 5K, Finish; önceden organizasyonun 8 ara noktasının hepsi), değerler Geçiş Süreleri ile aynı; Excel 4 mesafe = 4 sayfa, her sayfa kendi TP'leri; PDF.
- `--r31` 19 / 19, `--r27` 14 / 14, `--r26` 15 / 15, `--r24` 14 / 14, `--r03` 15 / 15, `--r15` 10 / 10 [OK]. `--r16` 14 / 14, `--r17` 6 / 6 [OK].
- `--r15b`: ilk çalıştırmada 1 [HATA] ("Aynı Start dosyası ikinci kez"), aynı derlemeyle ikinci denemede geçti, üçüncüde yine hata → zamanlamaya bağlı. Neden: simülasyon reader'ları denetim sırasında okuma yazmaya devam ediyor, ham kayıt sayısı iki içe aktarma arasında değişiyordu (program davranışı değil; `--r31`'de de aynısı bulunmuştu). Tanılama düzeltildi: ölçümden önce simülasyon akışı durdurulur ve ölçülen değerler satıra yazılır; düzeltmeden sonra 2 / 2 çalıştırmada **19 / 19 [OK]** (ham kayıt 8.274 → 8.274, dosya satırı +4).

### Doğrulanmayanlar
- Sporcu Detayı ve dışa aktarma pencereleri fareyle elle denenmedi (tanılama aynı kodu programdan çağırdı); Excel dosyası Microsoft Excel'de açılmadı (yapı XML olarak denetlendi), PDF görsel olarak incelenmedi.
- Gerçek eski yarışlarda düzeltilecek parkur yoktu: güvenli düzeltme yalnızca sentetik testte uygulandı.

### Gerçek yarış kopyası (yalnızca geçici kopyada; ad / göğüs no yazılmadı)
- `YBT_R27_REAL`: 2026 IK Asya Etabı — 10K Start, CP1, CP2, Finish (4.000 sporcu, uyumsuz 0); 5K Start, CP1, CP3, Finish (1.350 sporcu, uyumsuz 0; CP2 yok). 2026 Avrupa Etabı — 10K Start, 10K TP, Finish; 5K Start, 5K TP, Finish (uyumsuz 0).
- Bulgu (hata değil): Asya 5K'nın özgün EventData tanımında CP1 vardır, ama 5K'da yalnızca 68 sporcu CP1'de okunmuş (CP3 816, Finish 775). Bu sporcuların çoğunda CP1 `--:--:--` görünmesi doğrudur: nokta parkurda tanımlı, geçiş yok.


## T-047 — Revizyon 31: çoklu Finish noktası, sürüm 0.8.9 (2026-12-04)

### Otomatik testler

- Debug (gerçek yarış değişkeni olmadan): **518 / 518** — Protocol 58, Racing 169, Storage 56, Reader 15, App 220.
- Sürüm derlemesi (`derle.ps1`, Release): **522 / 522** — `C:\YBT` altındaki 5 eski program yarış klasörü (Avrupa Etabı, Asya Etabı, maraton 2025, maraton 2026, test) geçici kopyada denetlendi. `dist\YBT-0.8.9.exe` (60,8 MB).

**Yeni testler** (`Revizyon31FinishTests`, sentetik veri)
- Tüm mesafeler ortak Finish: önceki davranış değişmez, tek Finish satırı, yanlış Finish uyarısı yok.
- 15K / 21K farklı Finish: geçerli finish yalnızca kendi noktasından; yanlış Finish'teki okuma silinmez, sonuca girmez, `WrongFinishReads` ve YBT Kontrol uyarısı; sayaçlar mesafe bazlı; ayrı Finish reader'ı ana makine değil.
- Üç fiziksel Finish: Reader Yönetimi'nde 3 Finish satırı (4 mesafe), aynı noktanın 2 reader'ı tek satır; silme ve tür kuralları.
- Finish başka mesafede TP: Geçiş Süreleri ve sayaçta görünür, finish sayılmaz, resmi Splits değişmez; parkurun ortasında yeni / tekrar Finish reddedilir.
- Çevrimdışı ReaderData: satırdaki Finish adıyla tanıma (dosya adı nokta söylemiyor), yanlış Finish fiziksel noktasında saklanır, aynı dosyanın kopyası mükerrer değil, tanımsız ad atanmaz ve nokta oluşturmaz.
- Parkuru kaydedilmemiş mesafe ek Finish noktasını almaz (--r31'de bulunan hata).
- Yeniden açılışta Finish atamaları korunur.
- Eski yarış: farklı adlı Finish istasyonları ayrı Finish noktası; tek Finish'li yarış değişmez; tanınmayan TagMap aktarımı durdurmaz (NRE düzeltmesi).
- `Revizyon15BSabitFinishTests` yeni kurala uyarlandı: "ikinci Finish eklenemez" yerine "aynı adda Finish eklenemez" ve "parkurun ortasında yeni Finish oluşturulamaz".

### Masaüstü tanılamaları (simülasyon, 300 sporcu)
- `--r31`: **20 / 20 [OK]** (Finish seçimi, Finish'i TP ekleme, kayıt, Reader Yönetimi satırları, silme kuralları). İlk çalıştırmada 2 [HATA]: varsayılan parkur hatası (düzeltildi) ve simülasyon akışı sürerken sayaç karşılaştırması (tanılama düzeltildi: önce bağlantılar kesilir).
- `--r15b` 19 / 19, `--r18` 14 / 14, `--r14` 21 / 21 [OK].

### Doğrulanmayanlar
- Gerçek donanımla iki ayrı Finish bilgisayarı / reader denenmedi.
- Mesafe Düzenle'deki Finish seçimi ve "+ TP Ekle" menüsü fareyle elle denenmedi (tanılama aynı yöntemleri programdan çağırdı).
- C:\YBT'deki gerçek yarışların hepsi tek Finish'li; gerçek çoklu Finish verisi yok.

## T-046 — Revizyon 29: kalıcı veri işleme motoru, sürüm 0.8.8 (2026-12-04)

### Otomatik testler

- Debug (gerçek yarış değişkeni olmadan): **508 / 508** — Protocol 58, Racing 169, Storage 56, Reader 15, App 210.
- Sürüm derlemesi (`derle.ps1`, Release): **511 / 511** — `C:\YBT` altındaki 4 eski program yarış klasörü (Avrupa Etabı, Asya Etabı, maraton, test) geçici kopyada denetlendi. `dist\YBT-0.8.8.exe` (60,8 MB).

**Yeni testler**
- `Protocol.Tests/Revizyon29ProtocolTests` (7): `;` `:` `,` sekme ayırıcılar; yalnızca ham satır; boşluk ayırıcı değil; mesafe listesi (`:` `|`, virgül ondalık); elle kayıt + nokta adı geçiş olarak çözülmez.
- `Storage.Tests/Revizyon29StorageTests` (1): aynı saniyede ikinci / üçüncü yedek `_2` / `_3` ekiyle; var olan yedek değişmez; seyreltme en yenisini tutar.
- `App.Tests/Revizyon29IslemeMotoruTests` (21, sentetik veri):
  - Başlıksız TagMap yalnızca eski yarış okuyucusunda tanınır; etkileşimli Tag List ekranı tahmin etmez (Revizyon 08 testi de geçiyor).
  - Çelişkili TagMap kısmi bağlanır (çakışan numaraya chip yok); mesafe listesi ve `:` ayırıcı okunur; 3 / 3 Gun ve Mat Time; atanamayan 0; "Tag List kısmi" bulgusu; KRİTİK yok.
  - Önceki sürüm veritabanı (Tag List bağlanmamış, "mesafe yok" atanamayanı, sürüm 0): açılışta yedek → 4 chip, 4 Gun Time, atanamayan 0, ham kayıt azalmadı; ikinci açılışta yeniden işleme ve bildirim yok.
  - Kesinleşmiş sonuç: açılışta hiçbir şey değişmez ("onay bekliyor"); onayla uygulanır, kesinleştirme işareti kalır.
  - Adsız yerel reader dosyaları içerikle ortak halı doğrulanır (start / finish ayrılır); ara nokta kopyası olan adsız kaynak doğrulanmaz, okuma atanamayan kalır.
  - Elle kayıt biçimi + nokta adı geçiş üretmez, "anlamı doğrulanmadı" nedeniyle saklanır.
  - QuickExport karşılaştırması: Gun farkı, durum farkı, sıra, ara geçiş farkı raporlanır; YBT değeri eşitlenmez.
  - 9 yeni asistan komutu + 3 eski komut doğru sınıflanır; "neden gelmedi" yanıtı gerçek nedeni söyler; önizleme veri değiştirmez, onay uygular, ham kayıt değişmez.
  - Denetim yalnızca okur; 18 aşama, 12 sayaç; sorunsuz yarışta `NeedsAttention` yok.
- `App.Tests/Revizyon29GercekYarisTests` (gerçek klasör başına): kopyada açılış (kurtarma) + özgün dosyalardan sıfırdan aktarım; ham kayıt azalmaz, yedek var, KRİTİK bulgu yok, satır dengesi tutar.
- Uyarlanan eski testler: `Revizyon20Tests` (QuickExport kaydı Pl / ara geçiş alanları taşıdığı için alan alan karşılaştırma). `Revizyon23EskiYarisTests` yeni yarışa sürüm yazılınca değişmeden geçti.

### Gerçek yarış kopyaları (yalnızca geçici kopya; özgünlere yazılmadı)

| | Maraton — eski DB kurtarma | Maraton — sıfırdan | Avrupa — kurtarma | Avrupa — sıfırdan |
|---|---|---|---|---|
| Açılış / aktarım | 5,2 sn | 9,3 sn | 7,1 sn | 6,2 sn |
| Bağlanan chip | 0 → 20.215 | 20.215 | 0 → 7.500 | 7.500 |
| Gun Time | 0 → 15.164 | 15.164 | 0 → 5.265 | 5.265 |
| Mat Time | 15.091 | 15.091 | 5.227 | 5.227 |
| Atanamayan | 5.108 | 5.148 | 55 | 77 |
| Çözülemeyen hata | 0 | 0 | 0 | 0 |

- Asya Etabı (kopya): açılış 0,5 sn, çözülemeyen hata 0; 5.350 chip, Gun Time 3.541, Mat Time 3.519. Atanamayan 27.741 — bunun 27.703'ü `ttyS0` / `ttyS1` seri port kayıtları (satırda nokta yok; içerik ortak halıyı doğrulamadı: 0 / 484 sporcu; Revizyon 23 kararı gereği dosya adından nokta atanmaz), 26 ManualTags, 12 parkurda olmayan CP. Sıfırdan aktarım satır dengesi tutarlı (142.571 = 27.573 + 87.257 + 27.741). Bu okumaların anlamı doğrulanmadı; sonuca alınmadı.
- Maraton: 2 çelişkili göğüs numarasına chip bağlanmadı (raporlanıyor). Atanamayanların çoğu NotManualTags (elle kayıt biçimi + "35KM") ve ManualTags — anlamı doğrulanmadığı için sonuca alınmadı.
- Eski programla karşılaştırma (maraton): finişer eski 13.391 / YBT 15.164; Gun Time 13.285 aynı / 99 farklı; Mat Time 106 aynı / 13.244 farklı (yaklaşık 2 sn sistematik — FS / LS seçimi doğrulanmadı, yalnızca raporlanır); sıra 27 / 14.919 aynı (neden belirlenmedi); ara geçiş 53.449 / 68.051 aynı. Avrupa QuickExport'unda süre yok.

### Masaüstü tanılaması `--r29` (simülasyon, 300 sporcu): 10 / 10 [OK]
- Açılışta simülasyon yarışında pencere açılmadı; Veri menüsünde YBT Kontrol; 12 sayaç (Gun Time motorla aynı 174 / 174), 18 aşama, Detaylar; rapor metni; denetim sonrası ham / atanamayan / sonuç değişmedi.

### Doğrulanmadı
- Gerçek yarış açılınca YBT Kontrol penceresinin kendiliğinden açılması ekranda denenmedi (karar mantığı `NeedsAttention` testli).
- Pencere fareyle kullanılmadı; "Güvenli Düzeltmeleri Uygula" yalnızca motor ve asistan testleriyle sınandı.

## T-045 — Revizyon 26: YBT Asistan ve eksik geçiş tahmini, sürüm 0.8.7 (2026-12-04)

### Otomatik testler: 477 / 477 geçti

Debug derleme, tüm projeler birlikte: Protocol 51, Racing 169, Storage 55, Reader 15, App 187. Yeni: 22 test.

**`Racing.Tests/Revizyon26InterpolationTests` (10).**
- Kullanıcının örneği: CP1 5000 m 00:25:00, CP3 15000 m 01:20:00 → CP2 10000 m **00:52:30**.
- Eşit olmayan mesafeler (3 km → 4 km → 10 km) metre oranıyla; aynı girdi aynı sonuç.
- Önceki TP de eksikse en yakın gerçek geçiş (Start) kullanılır.
- Hesaplanamadı:
  - sonraki / önceki gerçek geçiş yok;
  - metre eksik;
  - Start / Finish;
  - metre ya da zaman sırası hatalı;
  - güvenilmez saatli nokta;
  - kesinti aralığı dışı;
  - gerçek geçiş zaten var.
- Motor: `CourseTimes` yalnızca gerçek geçişleri parkur sırasıyla taşıyor; eksik TP null.

**`Storage.Tests/Revizyon26StorageTests` (2).**
- Şema 11 → 12 yükseltmesi; mevcut veri korunuyor.
- Tahmin tek işlemde eklenir; aynı sporcu + nokta için ikinci etkin tahmin atlanır; gerçek veriyle değiştirme ve geri alma durum alanıyla.
- İkinci geri alma reddedilir.
- Ham SQL ile silme ve değer değiştirme tetikleyicilerle engelleniyor.
- Geçmiş yeniden açılışta duruyor.

**`App.Tests/Revizyon26AssistantTests` (10).** Ayrı test yarışı: 10K (Start · CP1 3 km · CP2 6 km · Finish) ve 5K (Start · CP1 2,5 km · CP2 4 km · Finish); aynı adlı ayrı noktalar; 10K'da CP2 reader'ı çalışmadı.
- 11 örnek komutun hepsi doğru isteğe çözümleniyor; "bugün hava nasıl olacak" → "anlayamadım", işlem yok.
- CP2 tahmini:
  - 19 sporcu, önizleme hiçbir şey yazmıyor;
  - onaydan sonra 19 kayıt; 2 numara 30:02 (15:02 + 35:00 × 3/7);
  - ham okuma, Gun / Mat, geçiş dizileri ve okuma sayısı değişmedi;
  - tekrar komut mükerrer üretmedi;
  - sporcu sorgusunda "~09:30:02 (TAHMİNİ".
- Aynı adlı TP: "5K yarışındaki CP1" yalnızca 5K'nın CP1'ine, kendi metresiyle; 10K'nın CP1'i etkilenmedi. Finish tahmini reddedildi.
- Gerçek veri önceliği ve geri alma:
  - Tahminden sonra gelen 2 gerçek CP2 okuması → 2 tahmin "gerçek veriyle değiştirildi", bildirim, ekranda gerçek değer.
  - Geri al → kalan 17 "geri alındı"; gerçek veri korunuyor; ikinci geri alma "işlem yok".
- İptal hiçbir şey yazmıyor; kesinleştirilmiş sonuçta tahmin uygulanmıyor.
- Kapat → başka klasöre kopyala → yeniden aç: 19 tahmin, işlem, sohbet geçmişi korunuyor; yeniden açılışta geri alınabiliyor.
- Onay sırasında başka iş parçacığından canlı okumalar yazıldı: hepsi kaydedildi, 399 tahmin eklendi.
- **Performans (4.000 sporcu):**
  - Test bütünü yaklaşık 0,6 sn: önizleme, uygulama, denetim, gerçek veri kontrolü dahil.
  - Ayrı sınırlar: her biri < 20 sn, gerçek veri kontrolü < 10 sn.
  - Denetim CP2'yi "Eksik geçiş yoğunluğu" olarak buldu.
- Sorgular ve denetim yalnızca okuyor:
  - Start'sız finişer (77) bulundu;
  - CP2 eksik 20;
  - mükerrer ham satır sayıldı;
  - "elektrik kesintisi oldu" ifadesi yok;
  - ham okuma ve Gun Time değişmedi;
  - işlem kaydı oluşmadı.
- Excel: önizleme dosya yazmıyor; onayla Export klasörüne bir `.xlsx`.

### EXE içi tanılama

`--r26` (demo 300): 15 [OK], 0 [HATA].
- Demo süresinin sonunda en uzak TP'nin (40K) 2 sanal reader'ı kesildi → 6 sporcu 40K'da okunmadan Finish yaptı.
- Sağ altta turuncu düğme. Panel bağımsız pencere (sahipsiz, görev çubuğunda, boyutlandırılabilir); ana pencere etkin.
- Tanımsız komut işlem yapmadı. Eksik geçiş sorgusu 6 sporcu. Denetim raporu `r26-denetim.txt`.
- Önizleme: 6 tahmin, 0 hesaplanamayan, hiçbir şey yazılmadı. Onay → 6 kayıt.
- Geçiş Süreleri hücresi `~02:52:56`:
  - turuncu, ipucunda TAHMİNİ GEÇİŞ ve onaylayan;
  - değer mesafenin Cumulative hesabıyla;
  - diğer hücreler gerçek, sıra kaymadı.
- Gun / Mat, okuma sayısı, 8.676 ham okuma değişmedi; motorda yer boş kaldı.
- Geri al → "~" kalktı, 6 kayıt "geri alındı". Sohbet geçmişi 11 mesaj.

Görüntüler `r26-onizleme.png`, `r26-asistan.png`, `r26-sonuclar.png` alındı. Sonuçlar görüntüsünde Geçiş Süreleri sütunu açık, ancak maraton satırında 40K değeri sütun genişliğinin dışında kaldı. "~" değeri görüntüde değil, hücre içeriği denetimiyle doğrulandı.

Önceki tanılamalar: `--r27` 14/14, `--r24` 14/14, `--r17` 6/6, `--r03` 15/15, `--ops` 14/14 — 0 [HATA].

### Sürüm derlemesi
`derle.ps1`: Release testleri 477 / 477 geçti → `dist\YBT-0.8.7.exe` (60,7 MB).

### Doğrulanmayanlar
- Fareyle elle kullanım: paneli açma / küçültme / boyutlandırma, Enter ile gönderme, Onayla / İptal / Geri Al düğmeleri. Tanılama aynı yolları kod içinden çalıştırdı.
- Gerçek yarış verisinde asistan ve tahmin denenmedi (gerçek kesinti verisi yok).
- Tahminlerin dışa aktarmada işaretli sütunu: yapılmadı (kullanıcı kararı bekleniyor).
- Serbest yazımın kapsamı: yalnızca tanımlı anahtar sözcük kurallarıyla; farklı ifadeler "anlayamadım" yanıtı alabilir.

## T-044 — Revizyon 27: mesafe bazlı Geçiş Süreleri ve Sıra sütunu, sürüm 0.8.6 (2026-12-04)

### Otomatik testler: 455 / 455 geçti

Debug derleme, tüm projeler birlikte: Protocol 51, Racing 159, Storage 53, Reader 15, App 177.

**`Racing.Tests/Revizyon27Tests` (6).** Senaryo: 5K, 10K ve Marathon aynı yarışta; 10K'nın kendi "5K" noktası, Marathon'un 5K … 40K + HM noktaları.
- 5K sporcusu yalnızca Start, Finish. Başka mesafelerin 5K noktalarındaki okumalar diziyi uzatmadı.
- 10K sporcusu yalnızca Start, 5K, Finish. Marathon'un 10K / 15K okumaları eklenmedi; Gun Time aynı.
- Marathon: 11 nokta. Eksik 15K ve HM kendi yerinde boş, sonrakiler kaymadı. Koşan sporcunun dizisi parkur uzunluğunda. Start'ı olmayan 10K sporcusunda ilk yer boş.
- Parkuru kaydedilmemiş mesafe km kuralıyla kendi noktalarını kullanıyor; 15K okuması 10K sporcusuna ara süre üretmedi; uzunluk değişince parkur yenilendi.
- Km kuralı: bilinmeyen km / uzunlukta nokta dahil; mesafe sonundaki TP dahil değil.
- Mat Time sıralamasında süzgeçli listede sıra numarası en iyi süreden başlıyor; Mat Time'ı olmayanlar altta.

**`App.Tests/Revizyon27AppTests` (3).**
- Simülasyon mesafelerinde kart / Mesafe Düzenle görünümü ile Geçiş Süreleri düzeni aynı: 10K Start, 5K, Finish; Marathon 10 nokta.
- Başka mesafeye nokta eklenince sabitlenen parkur aynı kalıyor (HM 10K'ya eklenmedi).
- Gerçek yarış KOPYASI (`YBT_R27_REAL`, geçici klasörde):
  - 10K: Start, CP1, CP2, Finish — 4.000 sporcu.
  - 5K: Start, CP1, CP3, Finish — 1.350 sporcu.
  - Uyumsuz dizi 0. Değişken yoksa test denetimsiz geçer.

### EXE içi tanılama

`--r27` (demo 300): 14 [OK], 0 [HATA].
- Seçim kutusu sütunu yok; en solda "Sıra" (46 px, sıralanamaz).
- Mesafe başına Geçiş Süreleri: Marathon 10, Half Marathon 6, 15.5K 5, 10K 3 nokta.
- Mat Time ve Gun Time sıralamasında Sıra 1 en iyi süre, numaralar 1…300 kesintisiz, süresizler altta.
- 10K + FINISHED süzgecinde Sıra 1…67, kadınlar süzgecinde yeniden 1'den.
- Gun / Mat Time motorla aynı.

Ekran görüntüsü alındı. İlk denemede görüntü, süzgeç sıfırlandıktan hemen sonra alındığı için tablo boş çıktı; tanılama tablo çizilene kadar bekleyecek şekilde düzeltildi.

Önceki tanılamalar: `--r24` 14/14, `--r17` 6/6, `--r03` 15/15, `--ops` 14/14 — 0 [HATA].

### Doğrulanmayanlar
- Fareyle elle kullanım: Sıra sütunu, Ctrl / Shift ile seçip sağ tık toplu işlemleri.
- Simülasyonda ara noktası eksik sporcu oluşmadı. Eksik yerin korunması motor testleriyle (Racing.Tests) doğrulandı, EXE içinde değil.


## T-043 — Revizyon 25: Reader Yönetimi mükerrer kayıtlar, sürüm 0.8.5 (2026-12-04)

### Otomatik testler: 446 / 446 geçti

Debug derleme, tüm projeler birlikte: Protocol 51, Racing 153, Storage 53, Reader 15, App 174.

Yeni testler (5) — `App.Tests/Revizyon25ReaderTests`:
- **Kaynak türü, ad, IP, port:** canlı reader / ReaderData dosyası / eski program dosyası ayrımı; "(dosya)" gösterilmez; dosya kaynağında IP ve port boş (0.0.0.0 ve 10000 gösterilmez).
- **Eski adlandırmalı yarışın düzeltilmesi.** Senaryo: Finish'te R01 + R02 + "Finish (dosya)", TP'de "5K (dosya)", ham kaydı olmayan "Start (dosya)".
  - Açılışta önce yedek alındı (Backup'ta 1 dosya).
  - Adlar düzeldi; boş yapay kayıt kaldırıldı.
  - Ham okuma sayısı, fiziksel reader IP / port ve Gun Time sonuçları aynı.
  - Finish tek satır (R01, R02, dosya); dosya kaynağı fiziksel sayılmadı; her kayıt tam bir satırda; toplam 3 satır.
  - Finish sayaçları: ham 4, mükerrersiz 3 (R01 ile dosyadaki aynı okuma bir kez), benzersiz chip 2.
  - Son chip zamanı reader zamanı (yarış günü), içe aktarma zamanı değil.
  - İkinci açılışta yeni yedek ve değişiklik yok.
- **Ham kaydı olan kayıt silinmez:** `RemoveEmptyFileReaders` ham kayıtlı dosya kaynaklarına dokunmaz.
- **Eski program klasörü (Revizyon 23 örneği):**
  - Finish tek satır; START-FINISH R01 ve R02 kaynakları bu satırda.
  - Hiçbir dosya kaynağı fiziksel reader sayılmadı; IP / port gösterilmedi; CP1 tek satır.
  - Satırların ham satır toplamı veritabanındaki ham kayıt sayısına eşit.
  - Finish'in son chip zamanı 10:26:08 (yarış günü).
- **Simülasyon:** Finish tek satır; satır özetleri veritabanı sorgusuyla birebir aynı.

`Revizyon23EskiYarisTests` (6) değişmeden geçti.

### EXE içi tanılama

`--ops` (demo 300): 15 [OK], 0 [HATA].
- Reader Yönetimi: 17 satır (20 kayıt).
- Finish tek satır.
- Bağlı olmayan reader ve doğrulanmamış bilgisayar Online gösterilmedi.
- Toplamlar veritabanıyla aynı.
- Sayaçlar ham kayıtlarla aynı (8.717).
- Finish Nokta Dashboard'u açıldı (4 kaynak, ham 1.843, mükerrersiz 1.789).

İlk `--ops` denemesi 8 sn'de kapandı ve rapor yazmadı; günlükte hata yok. Aynı komut sonraki iki denemede sorunsuz tamamlandı, neden belirlenemedi.

Diğer tanılamalar:
- `--r20`: 9 [OK], 0 [HATA].
- `--r21`: 14 [OK], 0 [HATA].
- Ana pencere ekran görüntüsü: sağ panel reader listesi nokta satırlarıyla.

### Doğrulanmayanlar
- Kullanıcının gerçek yarışında (eski program dönüşümü, R01 / R02 Finish) Reader Yönetimi açılıp bakılmadı.
- Gerçek reader bağlantısı yok.
- Pencerelerde fareyle tıklama (dashboard düğmesi, çift tıklama) elle denenmedi.


## T-042 — Revizyon 24: sonuçlar ekranı sıralama seçenekleri, sürüm 0.8.4 (2026-12-04)

### Otomatik testler: 441 / 441 geçti

Debug derleme, tüm projeler birlikte: Protocol 51, Racing 153, Storage 53, Reader 15, App 169.
- Toplu çalıştırmada bilinen aralıklı `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli` bir kez başarısız oldu.
- Bu test tek başına (3 kez) ve App.Tests tek başına (169 / 169) geçti.

Yeni testler (13):
- `Racing.Tests/Revizyon24Tests` (11). Senaryo: sonuç motoru, parkur Start–CP1–CP2–Finish, Max Lap Time 1 saat, 7 sporcu + 5K'da 2 sporcu.
  - **Göğüs No:** sayısal sıra (2, 3, 5, 7, 8, 10, 100); sayısal olmayan ve boş sonda.
  - **Gun Time:** FINISHED süreye göre; elle DSQ (süreli, derecesiz) sonra; Gun Time'sızlar en altta.
  - **Mat Time:** start halısı okuması olmayan finişer Gun Time'ı olsa da altta.
  - **Uyarılar:**
    - iki kritik (⚠ etap + ⚠ F.Lap) olan önce, bir kritik + bir uyarı olan sonra;
    - koşan sporcunun gelmediği noktalar uyarı sayılmaz;
    - parkurda Start yoksa start halısı eksikliği uyarı değildir.
  - **Eksik Kontrol Noktaları:** eksik sayısı çok olan önce, eşitlikte göğüs no; hiç geçişi olmayan en altta; `CourseReached` doğru.
  - **En Hızlı Etap:** F.Lap'a göre; ⚠ F.Lap geçersiz; çok turlu yarışta en kısa tur, Max Lap Time dışı tur sayılmaz.
  - **Süzgeç:** önce mesafe süzgeci, sonra sıralama.
  - **Sonuçlar değişmez:** aynı sonuç nesneleri; Gun / Mat / F.Lap aynı.
  - İç adlar ve Türkçe etiketler.
- `Storage.Tests/Revizyon24SettingsTests` (2):
  - yarış başına seçim kaydedilir ve yeniden açılışta okunur (yol büyük / küçük harf duyarsız);
  - kaldırılınca sütun sıralamasına döner;
  - eski ayar dosyası alan olmadan açılır.

### Uygulama içi tanılama `--r24` (Debug EXE, simülasyon, 300 sporcu): 14 / 14 [OK]

- Açılır kutuda 6 Türkçe seçenek.
- Her seçenekte 300 satırın görünen sırası beklenen sırayla aynı.
- Gun Time: 173 süreli sporcu üstte, 127 süresiz altta.
- Mesafe + FINISHED süzgeci önce uygulandı, sonra sıralandı.
- Seçim `ayarlar.json`'a yazıldı; yarış yeniden açılınca "Uyarılar" geri geldi.
- Sütun başlığı tıklanınca seçim ve kayıt kaldırıldı.
- Sonuç değerleri değişmedi.

Motor değiştiği için tekrar: r03 15 / 15, r15b 19 / 19, r17 6 / 6, r19 8 / 8 [OK].

Ekran görüntüsü (`--screenshot`): ilk yerleşimde kutu üst satırda "Dışa Aktar" / "Sütunlar" düğmelerini dar pencerede ekran dışına itiyordu. Kutu durum düğmeleri satırına taşındı; ikinci görüntüde tüm düğmeler görünüyor.

### Sınanmadı / doğrulanmadı

- Açılır kutu fareyle elle denenmedi (tanılama kutuyu programdan seçti).
- Gerçek yarış verisiyle sıralama denenmedi.
- "Uyarılar" ve "En Hızlı Etap" tanımları eski programın aynı adlı seçenekleriyle karşılaştırılamadı (eski programın tam davranışı belgelenmiş değil).
- Canlı akışta sıralama, önceki sütun sıralaması gibi yalnızca süzgeç / seçim değiştiğinde yenilenir; satır güncellendikçe sürekli yeniden sıralanmaz.

## T-041 — Revizyon 22 / 23: eski yarışların listelenmesi, farklı ReaderData biçimleri, yeniden işleme, reader geçmişi, sürüm 0.8.3 (2026-12-04)

### Otomatik testler: 428 / 428 geçti

Debug derleme, tüm projeler birlikte: Protocol 51, Racing 142, Storage 51, Reader 15, App 169.

Yeni testler (6):
- `App.Tests/Revizyon23EskiYarisTests` (5), sentetik veri; gerçek yarışın yapısına benzer (ad / göğüs no / chip gerçek değil):
  - **ManualTags biçimi:** chip, zaman ve yüzde saniye doğru çözülür; IPICO satırı ManualTags sayılmaz.
  - **Farklı ReaderData biçimleri.** 17 satır = 12 eklenen + 2 ham kopya + 3 atanamayan (ManualTags, 10K sporcusunun CP3'ü, karşılıksız ttyS0); satır denetimi tutarlı.
    - "Unused" mesafe değil; sporcusu mesafesiz ve kayıp yok.
    - İki mesafe ortak halı olarak doğrulandı.
    - Gun / Mat doğru: starttan önceki okuma sayılmadı, finish ara noktadan sonra; yalnızca start okuması olana derece yok.
    - Kaynak dosya + IPICO reader başına tek reader: kapalı, bağlantısız, bağlanma isteği reddedildi, kayıtlı okuma sayısı görünüyor.
    - YBT dosyaları "tanınmayan" değil; kök özgün dosyalar aktarımda ve klasör servisleri çalışırken değişmedi; açılış taraması mükerrer eklemedi.
  - **Ortak halı içerikle doğrulanmazsa:** mesafe "ayrı lokasyon" kalır, okumalar atanamayan olarak saklanır.
  - **0.8.2 ile dönüştürülmüş yarış açılınca:**
    - yedek alındı; atanamayan 5 → 2 (4 START-FINISH okuması atandı);
    - özgün EventData geri kondu; Unused kaldırıldı, sporcu silinmedi;
    - elle girilen finish korundu ve sonucu kullanıyor;
    - ikinci açılışta yeniden işleme ve yeni yedek yok.
  - **FSLS:** nokta adı satırda olan dosyalar eskisi gibi işlenir; ayrı lokasyon değişmez.
- `App.Tests/Revizyon23GercekKlasorTests` (1): `YBT_R23_REAL` bir klasörü göstermiyorsa denetimsiz geçer. Gerçek veri depoda değil.

### Gerçek eski yarış klasörü (2026 IK ASYA ETABI) — yalnızca geçici KOPYA üzerinde

Özgün klasör testten önce ve sonra 19 dosya, 34.741.891 bayt; değişmedi.

**Sıfırdan aktarım** (özgün metin dosyaları + ReaderData), 3 sn:
- 2 mesafe ("Unused" oluşturulmadı; grupta 0 sporcu), 5 nokta, 5.350 sporcu, 5.350 chip.
- 142.571 satır = 27.573 eklenen + 87.257 mükerrer + 27.741 atanamayan + 0 okunmayan (tutarlı).
- Mükerrerlerin 86.324'ü ttyS0 / ttyS1'de, RemoteStations CP okumalarının ham kopyası.
- Bilinmeyen chip okuması 58. Tanınmayan dosya yok.
- Ortak halı içerikle doğrulandı: 10K'da 2.753 / 2.879, 5K'da 765 / 800 sporcu.
- Sonuçlar:

  | Mesafe | Sporcu | Gun Time | Mat Time | Gun en kısa | ortanca | en uzun |
  |---|---|---|---|---|---|---|
  | 10K | 4.000 | 2.766 | 2.754 | 0:23:04 | 1:06:41 | 1:45:05 |
  | 5K | 1.350 | 775 | 765 | 0:16:38 | 0:38:31 | 2:29:49 |

- Finish'i olanlarda ara noktalar:
  - 10K: tüm ara noktalar 2.716, hiç yok 3, kısmen 47.
  - 5K: tüm ara noktalar 50, hiç yok 7, kısmen 718.
  - 5K'daki eksikliğin kaynağı veride: RemoteStations'ta CP1 okumalarının yalnızca 132'si 08:00–09:00 arasında.
- Atanamayan 27.741:
  - ttyS0: 14.192 (160'ı 01.05, 410'u 02.05);
  - ttyS1: 13.511;
  - ManualTags: 26;
  - RemoteStations: 12.
- Reader kayıtları: CP1 / CP2 / CP3 × R01 / R02 (RemoteStations) ve Finish × R01 / R02 (START-FINISH).

**0.8.2 ile dönüştürülmüş klasörün kopyası açılınca**, 1,7 sn:
- Yedek alındı.
- Özgün 4 kök dosya geri kondu.
- ManualTags yeniden okundu.
- Atanamayan 126.183 → 27.741. 14.452 okuma noktasına atandı, 84.016'sı ham kopya çıktı.
- Ham kayıt 13.121 → 27.573. Sonuçlar sıfırdan aktarımla aynı.

### Uygulama içi tanılamalar (Debug EXE)

r20 9 / 9, r21 14 / 14, r15b 19 / 19, r19 8 / 8, r03 15 / 15, r13 18 / 18 [OK]. `[HATA]` yok.

### Sınanmadı / doğrulanmadı

- **Eski programın sonuçlarıyla karşılaştırma yapılamadı.** Bu yarışta özgün QuickExport.csv yok; bulunan sonuçlar eski programla karşılaştırılmadı.
- **Uç değerler sonuçta duruyor, motor kuralı değiştirilmedi.** Kaynakta Min / Max süre olmadığı için kural uydurulmadı. Kontrol önerilir:
  - 10K'da en kısa süre 0:23:04 (ara nokta geçişi eksik);
  - 5K'da 2 sporcu ortancanın iki katından uzun (en uzun 2:29:49).
- **ttyS0 / ttyS1:** satırların hangi fiziksel reader / anten olduğu yalnızca IPICO reader numarasıyla (01 / 02) ve RemoteStations ile zaman eşleşmesiyle belirlendi. Eşleşmeyen 27.703 kaydın noktası doğrulanmadı.
- **ManualTags:** satırda nokta yok; eski programdaki anlamı (hangi noktaya elle girildiği) doğrulanmadı.
- **Arayüz:** kısa özet penceresi ve Reader Yönetimi'ndeki yeni satırlar ekranda açılıp görülmedi. Derlendi, arkasındaki sayılar testlerle doğrulandı.
- Gerçek reader / canlı bağlantı.
- Kullanıcının kendi `C:\YBT` klasöründe yeniden işleme: yalnızca kopyasında yapıldı. Gerçek klasör, yarış 0.8.3 ile açılınca bir kez işlenecek (önce yedek).

## T-040 — Revizyon 21: yarış klasörü mimarisi, otomatik ReaderData ve yarış yönetimi, sürüm 0.8.2 (2026-12-04)

### Otomatik testler: 422 / 422 geçti

Debug derleme, tüm projeler birlikte: Protocol 51, Racing 142, Storage 51, Reader 15, App 163.

Yeni testler (25), tümü sentetik veriyle, geçici klasörlerde:
- `App.Tests/Revizyon21Tests` (12):
  - yeni yarış klasörü (alt klasörler, metin dosyaları, benzersiz ad ve kimlik, simülasyon ayrı kökte);
  - satır içeriğine göre yönlendirme (bağımsız Start'lar, belirsiz satır saklanır, `ab` paketi geçiş sayılmaz);
  - mükerrer (yeniden kopya, başka ad, sona ekleme, sıra bağımsız);
  - canlı Finish + USB aynı satır;
  - atanamayan okuma sporcu eklenince çözülür;
  - kesinleştirilmiş yarışta onay;
  - grup startı, test okuması start sayılmaz;
  - program kapalıyken eklenen dosya ve taşınmış klasör, açıkken izleme;
  - 3 bağımsız yarış (aynı chip ve numaralar);
  - bozuk veritabanı kurtarma (yedekten ve metin dosyalarından);
  - eski klasör aktarımı;
  - gerçek FSLS dosyaları (isteğe bağlı, kopya üzerinde).
- `App.Tests/Revizyon21KlasorTests` (10):
  - arşiv yokken oluşur, içinde yalnızca yarış klasörü;
  - `NewFolder` benzersiz;
  - liste fiziksel klasörlerden: dışarı taşınan kaybolur, geri gelen görünür, yeniden adlandırma hayalet bırakmaz, silinen test yarışı yeniden oluşturulmaz;
  - arşivdeki eski klasör yerinde dönüştürülür (özgünler `Import\Eski program`, ham dosya aynen, ikinci dönüştürme reddedilir);
  - başarısız dönüştürme yarım veritabanını kenara alır;
  - arşiv dışındaki eski klasör kopyalanıp dönüştürülür, kaynak SHA-256 aynı;
  - önceki sürüm `.tcc` kopyalanarak geçirilir, özgün değişmez, listede tek kez;
  - geri yüklenen yedek yeni kimlik alır;
  - Tag List kaynağı `Import`'a kopyalanır, üzerine yazılmaz;
  - açık yarışın ReaderData'sı kaybolunca uyarı, yeniden oluşturma yok, geçici kayıt arşiv dışında, güvenli kopya ve onarım.
- `Storage.Tests/Revizyon21StorageTests` (3): şema 10 → 11 yükseltmesi, `reader_files` / `unassigned_reads` silinemez, grup startı; `RaceFolder` yardımcıları.
- `Storage.Tests/Revizyon19StorageTests` yeni düzene göre yeniden yazıldı (4): `C:\YBT` yarış arşivi ve ayrı uygulama klasörü, ayar kopyalama, yazılamayan klasörde geri dönüş.

### Uygulama içi tanılamalar (Debug EXE)

**`--r21`** (yeni; ayrı `--data-root`): 14 / 14 [OK].
- Yeni yarış klasörü tam; arşivde yalnızca yarış klasörü; benzersiz kimlik.
- ReaderData alt klasörüne konan USB dosyası elle yenilemeden işlendi; ana tablo güncellendi:
  - Gun = Finish − resmi start, Mat = Finish − start halısı;
  - Geçiş Süreleri tek hücrede, eksik TP `--:--:--`;
  - genel ve kategori sırası.
- `ab` paketi geçiş sayılmadı; başka adla kopya mükerrer üretmedi.
- Yarış Aç listesi: dışarı taşınan klasör kayboldu, geri gelince göründü.
- ReaderData kaybolunca uyarı verildi, klasör kendiliğinden oluşturulmadı, geçici kayıt arşiv dışında; onarım; kenara alınan dosyalar yerinde.

**`--r20`** (yerinde dönüştürmeye uyarlandı): 10 / 10 [OK].
- Örnek eski klasör yerinde dönüştürüldü: 2 mesafe, 40 sporcu, 101 geçiş, Gun 38 / Mat 38 / F.Lap 39.
- Yeniden açılışta aynı `YBT.db` açıldı, mükerrer yok; özgün dosyalar değişmedi.
- Sonradan eklenen dosya kendiliğinden işlendi (1 yeni, 1 mükerrer atlandı).
- `--r20-real` ile gerçek İstanbul Maratonu 2026 eski klasörü:
  - test klasörüne kopyalanarak açıldı (16 sn): 23.711 sporcu, 388.023 geçiş;
  - QuickExport Gun Time 2.400 / 2.409 aynı;
  - kaynak klasörün tüm dosyalarının SHA-256'sı önce ve sonra aynı.

**Regresyon:** R13 kalıcılık 18 / 18 (yeni düzen: ayarlar ve kayıtlar uygulama kökünde, `YBT` içinde yalnızca yarış klasörü), R03 15 / 15, R15B 19 / 19, R19 8 / 8, iletişim pencereleri 17 pencere açıldı / kapandı.

### Sınanmadı

- Gerçek reader ve canlı TCP bağlantısıyla ReaderData canlı kaydı. Simülasyon ve test kodunda sınandı.
- FS / LS paketlerinin IPICO protokolündeki anlamı.
- Gerçek USB bellekten kopyalama. Testlerde dosyalar ReaderData'ya yazıldı / kopyalandı.
- Açık yarışın tüm klasörünün Explorer'dan silinmesi / taşınması: Windows açık `YBT.db` dosyasını kilitler; yalnızca ReaderData'nın taşınması sınandı.
- Kullanıcının kendi `C:\YBT` klasörü. Testler geçici klasörlerde çalıştı.
- 0.8.1'den yükseltmede gerçek ayar dosyasının kopyalanması. Birim testiyle sınandı.
- Başka bilgisayara taşıma, elektrik kesintisi.
- Arayüzün fareyle elle kullanımı: Yarış Aç, "Klasörü Onar", "Güvenli Kopya Kaydet…", Sonuçları Kesinleştir.

## T-039 — Revizyon 20-B: Yarış Aç ve eski yarış klasörünün otomatik okunması, sürüm 0.8.1 (2026-12-04)

Otomatik testler: **397 / 397 geçti** (Debug; Protocol 51, Racing 142, Storage 48, Reader 15, App 141 — tüm projeler birlikte çalışırken bilinen aralıklı `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli` bir kez başarısız oldu, App.Tests tek başına 141/141). Yeni `App.Tests/Revizyon20Tests` (4):
- EventData / Contestants / QuickExport çözümleyicileri (yorum satırları, `Ad^metre` noktaları, metresiz Finish, ExtraInfo `Gender#…`, DNS / DNF / DQ, süre biçimleri).
- Örnek eski klasör uçtan uca: mesafeler, StartTimeInTicks resmi başlangıç, Start / TP / Finish ve km, Tag List, sporcular, kategoriler, durumlar; ReaderData alt klasörü okundu, Export okunmadı; DNF / DNS sporcuya sonuç uydurulmadı; dosyaların SHA-256'sı değişmedi; sonradan eklenen dosya algılandı, mükerrer eklenmedi.
- Manuel düzeltme (durum, ad) kapatılıp yeniden açılınca korunuyor; yeni dosya işlenince de korunuyor.
- **Gerçek eski yarış klasörü** (İstanbul Maratonu 2026, yerinde yalnızca okundu; `YBT_LEGACY_DIR` ya da Masaüstü yolu yoksa denetimsiz geçer): 5 mesafe, 12 nokta, 23.711 sporcu ve chip, 2.935 durum (613 DNF dahil); ReaderData + `Archief` 27 dosya, 811.813 okuma, 388.809 eklendi, 423.004 mükerrer atlandı, 389 bilinmeyen chip; aktarım 20–38 sn. QuickExport karşılaştırması (2.506 satır, kısmi dosya): Gun Time 2.400 / 2.409 aynı (9 satırda 2–3 sn fark); **Mat Time yalnızca 9 satırda aynı, 2.396 satırda YBT ≈ 2 sn kısa** — YBT start matında son okumayı kullanıyor, eski program büyük olasılıkla ilkini (kural değiştirilmedi, kullanıcı kararı bekliyor); YBT'de eksik 0, QuickExport'ta olmayan 3.930. Eski dosyaların SHA-256'sı değişmedi.

Uygulama içi tanılama (`--r20`, `--demo` yok, ayrı `--data-root`): **9/9 [OK]** — Yarış Aç listesinde "[Eski program]" satırı, biçim sorulmuyor; tek işlemle aktarım ve açılış (2 mesafe, 40 sporcu, 101 geçiş); ReaderData alt klasörü okundu, Export işlenmedi; Gun 38 / Mat 38 / F.Lap 39, DNF #7 ve DNS #8 sonuçsuz; mesafe kartları ve sıralamalar ana ekranda; aktarılmış klasör listede YBT yarışı olarak; yeniden açılışta yeni dosya oluşmadı; eski dosyalar değişmedi; sonradan eklenen dosya 1 eklendi / 1 mükerrer, tekrar sorulmuyor. Sonuç: `docs/r20-tanilama-sonucu.txt`, özet: `docs/r20-ozet.txt`; ekran: `docs/ekran-eski-yaris-acildi.png` (örnek veri). Gerçek klasörle `--r20-real` de çalıştırıldı, ana ekran doğru doldu (gerçek ad ve göğüs numaraları içerdiği için ekran görüntüsü depoya konmadı).

Regresyon (Debug EXE): R19 8/8, R15B 19/19, R03 15/15, iletişim pencereleri 17 pencere açıldı / kapandı, R13 6/6 + 18/18; aynı oturumda önceki derlemede R18 14/14, R17 6/6, R16 14/14, R15 10/10, R14 21/21, R12 6/6, R10 8/8, R06 25/25, R05 25/25, senaryolar 12/12.

Sınanmadı: Yarış Aç penceresi ve "Başka Klasör Seç…" fareyle elle kullanılmadı (tanılama aynı kodu doğrudan çağırdı); kullanıcının kendi `C:\YBT\Yarislar` klasörü (testler geçici klasörde); açılışta yeni dosya onay sorusu elle yanıtlanmadı; UTF-8 dışı kodlamalı eski dosyalar; gerçek reader.

## T-038 — Revizyon 19-C: genel FSLS dosya okuma sistemi, program adı YBT, sürüm 0.8.0 (2026-12-04)

Otomatik testler: **393 / 393 geçti** (Debug; Protocol 51, Racing 142, Storage 48, Reader 15, App 137). Yeni:
- `Protocol.Tests/FslsParserTests` (16): nokta adı `;` sonrasından, sabit kod yok (25K, Start, FINISH, HM, "Köprü TP 7,5"), özgün satır korunur; üçüncü alan mesafe adı (`Finish;15.5K`); geçersiz satırlar okunmaz; birden fazla nokta adı ve tekrarlar; **gerçek dosyalar** — 25K 12.614 okuma / 6.306 chip / 3 birebir tekrar, 30K 12.578 / 6.288 / 10, 35K 12.632 / 6.315 / 9 (kullanıcı analiziyle aynı), tüm LRC doğru, dosya boyu ve tarihi değişmedi; gerçek klasördeki 18 dosyanın tamamı ortak okuyucuyla okundu.
- `App.Tests/Revizyon19Tests` (4): örnek klasör — HM parkurda yok → oluşturulmadı, bildirildi; olmayan mesafe ("99K") bildirildi; FSLS olmayan dosya listelendi; aynı noktanın iki dosyası; dosya içi tekrar mükerrer; Gun / Mat / F.Lap / Geçiş Süreleri ve TP sayacı; Finish'i olmayan sporcuda geçiş uydurulmadı; dosya SHA-256 değişmedi. İkinci aktarım 0 ekledi; dosyalar iki klasöre bölünüp ters sırayla yüklendiğinde sonuçlar ve ham kayıt sayısı aynı. Ana makinedeki Finish kaydı korundu (aynı satır yeniden eklenmedi, dosyada olmayan Finish kaydı duruyor); reader'ı atanmamış nokta bildirildi. **Gerçek İstanbul Maratonu 2026 klasörü** (18 dosya, kopya değil yerinde yalnızca okundu; Marathon parkuru EventData.txt'ten, Tag List TagMap.txt'ten 23.711 kayıt, Gun Time EventData'daki ticks): 10,6 sn'de 384.808 okuma, 371.106 eklendi, 1.062 mükerrer, 351 bilinmeyen chip; 25K 12.611 eklendi + 3 mükerrer, 30K 12.568 + 10, 35K 12.623 + 9; `Finish;15.5K` dosyaları (24.254 / 24.418 okuma) 15.5K mesafesinin Finish'ine; "TP" (TP-FSLS ve Single-misses içindeki 2 satır) parkurda olmadığı için aktarılmadı ve bildirildi; 18.452 sporcu finish, 15.054 Mat Time; Mat ≤ Gun; geçiş yalnızca okuması olan noktada; ikinci aktarım 0 ekledi; ters sıralı yükleme aynı sonuç.
- `Storage.Tests/Revizyon19StorageTests` (4): varsayılan `C:\YBT` ve `Offline`; eski `ayarlar.json` kopyalanır, üzerine yazılmaz, eskisi yerinde; yazılamayan klasörde eski köke dönülür; eski klasördeki yarışlar listede.

Uygulama içi tanılama (simülasyon): `--r19` **8/8 [OK]** — pencere başlığı "YBT"; Veri menüsünde "Çevrimdışı Klasör İçe Aktar"; varsayılan Offline klasörü; simülasyon parkurunun her noktası için örnek FSLS dosyası aktarıldı (ilerleme penceresiyle); "YOK-TP" oluşturulmadı, bildirildi; FSLS olmayan dosya okunmadı; ikinci aktarım 0 ekledi; dosyalar değişmedi. Sonuç: `docs/r19-tanilama-sonucu.txt`, özet: `docs/r19-ozet.txt`; ekran: `docs/ekran-fsls-klasor-aktarim.png` (başlık YBT, durum çubuğunda aktarım özeti, Sistem Uyarıları'nda eşleşmeyen nokta).

Regresyon (Debug EXE, YBT.exe): R18 14/14, R17 6/6, R16 14/14, R15 10/10, R15B 18/19 ilk çalıştırmada (bilinen aralıklı "aynı Start dosyası ikinci kez" satırı; tekrarında 19/19), R14 21/21, R12 6/6, R10 8/8, R06 25/25, R05 25/25, R03 15/15, senaryolar 12/12, R13 6/6 + 18/18. 0.8.0 için ayrı sürüm EXE'si üretilmedi (Revizyon 20-B aynı oturumda geldi; ikisi birlikte 0.8.1'de).

Sınanmadı: menüdeki klasör seçme penceresi ve sonuç penceresi fareyle elle kullanılmadı (tanılama aktarımı doğrudan çağırdı); gerçek reader; gerçek dosyalar arayüzden (yalnızca otomatik testte) aktarıldı; `C:\YBT` ilk açılış taşıması kullanıcının bilgisayarında (testler geçici klasörde).

## T-037 — Revizyon 18: Mesafe Düzenle penceresi sadeleştirildi, sürüm 0.7.9 (2026-12-04)

Otomatik testler: **369 / 369 geçti** (Debug; Protocol 35, Racing 142, Storage 44, Reader 15, App 133). Bu revizyon yalnızca arayüz penceresini değiştirdi; çalışma katmanı ve motor testleri değişmedi, pencere uygulama içi tanılamayla (`--r18`) sınandı. Release paketleme betiği: ilk iki çalıştırmada `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli` başarısız oldu (tüm test projeleri birlikte çalışırken); test tek başına ve App.Tests tek başına Release'te geçti; üçüncü çalıştırmada 369/369 ve EXE üretildi. 0.7.7 ve 0.7.8'de de görülen, yüke bağlı aralıklı test — ayrıca incelenmesi önerilir.

Uygulama içi tanılama (simülasyon): `--r18` **14/14 [OK]** (Debug EXE ve Release EXE 0.7.9; günlükte "Uygulama başladı (v0.7.9)") — yeni "R18 10K" yalnızca Finish ile; görünen düğmeler yalnızca Gelişmiş Ayarlar açıcı, + Start Ekle, + TP Ekle, Kaydet, Vazgeç (Ortak TP / Saat Senkronizasyonu / Geri Al / Kapat yok); lokasyon seçimi ve liste yok; Gelişmiş Ayarlar kapalı; Finish en altta, silinemez, km 10; Start + "7,5K" + km'si sonradan yazılan "2,5K" → km sıralaması Start → 2,5K → 7,5K → Finish; pencere 700 × 373 px; kayıt kalıcı, Geçiş Süreleri sırası ve mesafe kartı kendiliğinden güncellendi, Marathon parkuru değişmedi; kaydetmeden kapatılan değişiklikler (Start silme, yeni TP, ad) uygulanmadı; hatalı Max Lap Time Gelişmiş Ayarlar'ı açtı; Start silinip kaydedildi. Sonuç: `docs/r18-tanilama-sonucu.txt`; ekran: `docs/ekran-mesafe-duzenle-sade.png`, `docs/ekran-mesafe-duzenle-gelismis.png`.

Regresyon (Debug EXE): R17 6/6, R16 14/14, R15B 19/19 (ilk çalıştırmada "aynı Start dosyası ikinci kez" satırı HATA — canlı simülasyon ham kayıt sayısını artırırken anlık karşılaştırma; iki tekrarında 19/19), R15 10/10, R14 21/21 (Release de), R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12, R13 6/6 + 18/18. Uyarlanan tanılamalar: `--r14` (taşıma yerine km sıralaması ve okunamayan km), `--r15b` (lokasyon seçimi yerine çalışma katmanının Min Lap Time kuralı ve pencere kaydında kayıtlı lokasyonun korunması; saat satırı simülasyonda boş).

Sınanmadı: pencere fareyle elle kullanılmadı (Kaydet / Vazgeç düğmelerine tıklama, km kutusundan çıkınca sıralama, ipuçları); gerçek reader ile saat uyarısı satırı.

## T-036 — Revizyon 17: ana ekran canlı geçiş süreleri, sürüm 0.7.8 (2026-12-04)

Otomatik testler: **369 / 369 geçti** (Debug ve Release; Protocol 35, Racing 142, Storage 44, Reader 15, App 133). Yeni: `Racing.Tests/Revizyon17Tests` (3: resmi start yokken dizi parkur uzunluğunda ve boş; Cumulative'de Start'sız parkurda eksik TP kendi yerinde; Lap Time'da önceki noktadan, Start değeri resmi starttan, F.Lap değişmez), `App.Tests/Revizyon17Tests` (4: 21K örneği — Start, 4 TP, Finish sırası ve değerleri; eksik TP `--:--:--` ile yerinde, çevrimdışı dosya boşluğu doldurur, diğer değerler değişmez, ikinci yükleme mükerrer; Lap Time ve Mat başlangıcı; mesafe bazlı dizi uzunlukları ve yeniden açılışta aynı değerler). Not: paketleme betiğinin ilk çalıştırmasında `EventRuntimeTests.Reader_sayaci_olay_kaydi_ve_canli_gecisler_simulasyonda_tutarli` bir kez başarısız oldu, ikinci çalıştırmada 369/369 geçti — simülasyon zamanlamasına bağlı aralıklı test (0.7.7'de de görülen durum).

Uygulama içi tanılama (simülasyon): `--r17` **6/6 [OK]** (Debug EXE ve Release EXE 0.7.8; günlükte "Uygulama başladı (v0.7.8)") — "GEÇİŞ SÜRELERİ" F.Lap'tan hemen sonra (sıra 12), 380 → 500 px genişletildi, Split sütunu yok; 300 sporcunun dizisi kendi parkur uzunluğunda, biçim ss:dd:sn / --:--:--, Finish en sonda; ipuçları nokta adıyla başlıyor; elle girilen "35K" geçişi yenilemesiz işlendi, önceki değerler aynı; "30K-1" reader'ına çevrimdışı dosya No 2'nin "30K" boşluğunu doldurdu, ikinci yükleme mükerrer. Sonuç: `docs/r17-tanilama-sonucu.txt`; ekran: `docs/ekran-gecis-sureleri.png`.

Regresyon (Debug EXE): R16 14/14 (Release de), R15B 19/19, R15 10/10 (tanılama tek sütuna uyarlandıktan sonra), R14 21/21 (Release de), R12 6/6, R10 8/8, R03 15/15, R05 24 [OK] + 1 [BİLGİ] (yüke bağlı performans satırı), R06 25/25, R13 kalıcılık 6/6 + 18/18. Senaryolar: 3 çalıştırmada 11, 11, 12 GEÇTİ; kalan satır "Gun / Mat Time" bağımsız denetiminde 1–4 sporcu (canlı simülasyon sürerken anlık görüntü farkı). Aynı senaryo 0.7.7 Release EXE'siyle 3 kez çalıştırıldı: 11, 12, 12 — önceden var olan aralıklı durum, Revizyon 17'den kaynaklanmıyor.

Sınanmadı: ipuçları fareyle elle gezilmedi; sütun fareyle elle genişletilmedi (tanılama genişliği kodla değiştirdi); gerçek reader ve gerçek yarış dosyası.

## T-035 — Revizyon 16: mesafe bazlı bağımsız kontrol noktaları, sürüm 0.7.7 (2026-12-04)

Otomatik testler: **362 / 362 geçti** (Debug ve Release; Protocol 35, Racing 139, Storage 44, Reader 15, App 129). Yeni: `Revizyon16Tests` (4: 5K'ya eklenen Start ve "2,5K" TP 10K ve 21K parkurlarına yansımaz, yeniden açılışta korunur; 5K'da ad / km değişikliği ve Start çıkarma 10K / 21K'yı etkilemez, 10K'dan TP çıkarmak 21K'yı etkilemez; elle ortak TP (10K'nın "5K" noktası 21K'da) — geçiş süreleri yalnızca kendi parkurundan, başka mesafenin halısı geçiş süresi yazmaz, sayaçlar mesafeye özel, 5K'da Start halısıyla Mat / F.Lap, Start reader'ı olmayan 10K'da Mat / F.Lap boş, ortak noktanın adı tek mesafeden değişmez, km mesafeye özel; parkuru kaydedilmemiş eski mesafe yeni noktayı almaz, eski noktalar silinmez). Güncellenen: `Revizyon10AppTests` (aynı ad artık ortak nokta yapmaz; ortak kullanım PointId ile; ortak Finish'in adı tek mesafeden değiştirilemez). Not: paketleme betiğinin ilk çalıştırmasında Release testlerinden biri bir kez başarısız oldu (hangi test olduğu kaydedilmedi); ikinci çalıştırmada 362/362 geçti — zamanlamaya bağlı aralıklı bir test olabilir.

Uygulama içi tanılama (simülasyon): `--r16` **14/14 [OK]** (Debug EXE ve Release EXE 0.7.7) — Mesafe Düzenle penceresiyle R16 5K / 10K / 21K; 21K'ya 10K'nın "5K" noktası "Ortak TP" ile eklendi; 5K'ya Start + "2,5K" eklendi, 10K / 21K ve eski 4 mesafe değişmedi; ana tabloda 5K seçiliyken yalnızca "2,5K", 10K'da "5K", 21K'da iki TP sütunu, Tüm Sporcular'da 11 sütun; 5K'da ad / km / Start çıkarma diğerlerini etkilemedi; ortak "5K" 21K'dan yeniden adlandırılamadı. Sonuç: `docs/r16-tanilama-sonucu.txt`; ekran: `docs/ekran-r16-5k-bagimsiz-tp.png`.

Regresyon (Debug EXE, sırayla): R15B 19/19, R15 10/10, R14 21/21, R12 6/6, R10 8/8, R03 15/15, R05 25/25 (ilk çalıştırmada bir performans satırı yük nedeniyle [BİLGİ], tekrarında [OK]), R06 25/25, senaryolar 12/12 GEÇTİ, R13 kalıcılık 6/6 + 18/18 (tanılama yeni kurala uyarlandıktan sonra).

Sınanmadı: "Ortak TP" menüsü ve düğmeler fareyle elle tıklanmadı (tanılama aynı yöntemleri çağırır); gerçek reader; gerçek 5K / 10K / 21K yarış verisi.

## T-034 — Revizyon 15-B düzeltmesi: Start ve Finish noktaları, sürüm 0.7.6 (2026-12-03)

Otomatik testler: **358 / 358 geçti** (Debug; Protocol 35, Racing 139, Storage 44, Reader 15, App 125). Yeni: `Revizyon15BStartDuzeltmeTests` (5: yeni yarışta yalnızca Finish, yeni mesafenin parkuru yalnızca Finish ve km = uzunluk, uzunluk değişince Finish km'si; başlangıç listesinden oluşan mesafe yalnızca Finish; Start yokken Gun 50:00, Mat ve F.Lap boş — Manuel Start ve başka mesafenin Start halısı okuması start sayılmadı —, Start eklenince Mat 49:30 ve F.Lap 23:30; Start ve TP ekleme / Start çıkarma yeniden açılışta korunur, nokta ve "Saha PC 1" reader ataması kalır; eski dosyanın noktaları ve parkuru değişmez). Eski testler, Start'ı kendiliğinden oluşmuş varsayan yerlerde Start'ı açıkça ekleyecek biçimde uyarlandı (`TestEvents`).

Uygulama içi tanılama (simülasyon): `--r15b` **19/19 [OK]** (Debug EXE ve Release EXE 0.7.6) — yeni: "R15B 8K" mesafesi yalnızca Finish (Ana Makine) ile açıldı, Start / TP oluşmadı, "Start Ekle" etkin; Start Ekle + TP Ekle ("R15B 4K", 4 km) kaydedildi, sıra Start → TP → Finish, "Start Ekle" pasif; Start çıkarıldı ve kaydedildi, nokta yarışta kaldı. `--r14` 21/21 (Start çıkarma ve "Start Ekle" ile geri ekleme denetimi eklendi). Sonuç: `docs/r15b-tanilama-sonucu.txt`; ekran: `docs/ekran-yeni-mesafe-yalniz-finish.png`, `docs/ekran-start-tp-ekle.png`.

Regresyon (Debug EXE, sırayla): R15 10/10, R14 21/21, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12 GEÇTİ, R13 kalıcılık 6/6 + 18/18.

Sınanmadı: düğmeler fareyle elle tıklanmadı (tanılama aynı yöntemleri çağırır); Reader ayarları iletişim penceresi; gerçek reader.

## T-033 — Revizyon 15-B güncellemesi: sabit Finish yapılandırması, sürüm 0.7.5 (2026-12-03)

Otomatik testler: **353 / 353 geçti** (Debug; Protocol 35, Racing 139, Storage 44, Reader 15, App 120). Yeni: `Revizyon15BSabitFinishTests` (6: yeni yarışta ana Finish var, silinemez, türü değişmez, ad değişebilir; başka nokta / yeni nokta / parkur satırı Finish yapılamaz ve reddedilen parkur hiçbir nokta yazmaz; Finish'i olmayan eski dosya açılınca Finish en sona eklenir, salt okunurda eklenmez, ikinci açılışta tekrar eklenmez, ham okuma ve reader değişmez; Finish reader'ı ana makine reader'ıdır, IP / port değişebilir; tek Finish reader'ında 5K / 10K / 21K farklı resmi startlarla doğru Gun ve Mat Time; ortak halıda iki mesafe aynı Finish reader'ında doğru start / finish).

Uygulama içi tanılama (simülasyon): `--r15b` **16/16 [OK]** (Debug EXE ve Release EXE 0.7.5) — önceki 11 denetime ek: Finish satırı sabit, en sonda, ana Finish, reader'lar "Ana Makine"; Finish silme / tür değiştirme / TP'yi Finish yapma / ikinci Finish ekleme reddedildi, nokta sayısı değişmedi; Finish reader'ının bilgisayarı "Ana Makine", Start-Saha'nınki "Saha PC 1"; içe aktarma listesinde Finish reader'ı yok (17 reader); tüm mesafeler aynı ana Finish ile bitiyor. Sonuç: `docs/r15b-tanilama-sonucu.txt`; ekran: `docs/ekran-finish-ana-makine.png`.

Regresyon (Debug EXE, sırayla): R15 10/10, R14 20/20, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12 GEÇTİ, R13 kalıcılık 6/6 + 18/18.

Sınanmadı: Reader ayarları iletişim penceresinde Finish seçilince bilgisayar alanlarının gizlenmesi (kod derlendi; pencere fareyle / tanılamayla açılmadı). Gerçek reader ve ana bilgisayar Ethernet bağlantısı.

## T-032 — Revizyon 15-B: farklı Start ve Finish lokasyonları, sürüm 0.7.4 (2026-12-03)

Otomatik testler: **347 / 347 geçti** (Release; Protocol 35, Racing 139, Storage 44, Reader 15, App 114). Yeni: `Revizyon15BTests` (12: farklı cihazlardan Gun / Mat / F.Lap, mesafeye özel start noktası, Start'ın sonradan gelmesi, 20 karışık geliş sırasında aynı sonuç, ortak halıda start / finish ayrımı, tekrar okumanın finish sayılmaması, ara noktadan önceki halı geçişinin finish olmaması, start okuması yokken Mat'ın boş kalması, turlu ortak halı, nokta sayaçları, yerleşim değişince yeniden hesap), `Revizyon15BStorageTests` (4: kayıt / yeniden okuma, şema 9 → 10, saat kaydının değiştirilemezliği, reader ham satırları), `Revizyon15BAppTests` (7: Finish önce / Start sonra içe aktarma, mükerrer dosya, özgün satır ve zaman, yeniden açılış, CSV biçimi ve tanınmayan satırlar, noktasız reader reddi, ortak halıda Min Lap zorunluluğu ve kalıcılık, saat takibi durumları, elle doğrulama kaydı).

Uygulama içi tanılama (Release EXE 0.7.4, simülasyon): `--r15b` **11/11 [OK]** — pencerede varsayılan farklı lokasyon ve uç nokta reader / bilgisayar bilgisi; saat satırı; aynı lokasyon + Min Lap yok → kaydedilmedi; aynı lokasyon kaydı ve geri alma; Finish + TP dosyası önce (Gun var, Mat ve F.Lap boş), Start dosyası sonra (Mat 0:49:15, F.Lap 0:23:15); aynı Start dosyası ikinci kez → 1 mükerrer, ham kayıt sayısı değişmedi; Saat Senkronizasyonu penceresi 21/21 reader; elle doğrulama kaydı. Sonuç: `docs/r15b-tanilama-sonucu.txt`; ekran: `docs/ekran-start-finish-lokasyon.png`, `docs/ekran-saat-senkronizasyonu.png`.

Regresyon (Debug EXE, sırayla): R15 10/10, R14 20/20, R12 6/6, R10 8/8, R03 15/15, R05 25/25 (ilk çalıştırmada bir performans satırı yük nedeniyle [BİLGİ] oldu, tekrarında [OK]), R06 25/25, senaryolar 12/12 GEÇTİ, R13 kalıcılık 6/6 + 18/18.

Denenmeyenler: gerçek reader ve gerçek reader hafıza dosyası; gerçek ağda saat farkı ölçümü (yalnızca birim testi); pencerelerde fareyle elle kullanım; ayrı saha bilgisayarında çalışma.

## T-031 —Revizyon 15: Lap Type, Cumulative ve F.Lap, sürüm 0.7.3 (2026-12-03)

Otomatik testler: **324 / 324 geçti** (Release; Protocol 35, Racing 127, Storage 40, Reader 15, App 107). Yeni: `Revizyon15Tests` (13: Cumulative Gun / Mat, Lap Time örneği 25:00 / 23:00 / 24:00, eksik geçişte boş etap, F.Lap, Min / Max ⚠, tur sınırı, resmi değerlerin değişmemesi), `Revizyon15StorageTests` (kayıt / yeniden okuma, şema 8 → 9 yükseltmesi), `Revizyon15AppTests` (mesafe başına bağımsızlık ve kapatıp açınca korunma, parkur kaydının F.Lap'ı güncellemesi, ham okuma sayısının değişmemesi).

Uygulama içi tanılama (Release EXE 0.7.3, simülasyon): `--r15` **10/10 [OK]** — sütun sırası GUN TIME | MAT TIME | F.LAP | 5K | 10K; varsayılan Cumulative önceki değerlerle aynı; F.Lap = start matı → 5K; pencere varsayılanları; hatalı değerler (geçersiz biçim, Max ≤ Min) kaydedilmez; Lap Time + Mat başlangıcı + Max + 1000 m kaydı; 10K etabı Max'ı aşınca ⚠; resmi Gun / Mat / durum değişmedi; diğer mesafe etkilenmedi; Cumulative'e dönüş. Sonuç: `docs/r15-tanilama-sonucu.txt`; ekran: `docs/ekran-lap-type.png`, `docs/ekran-flap.png`.

Regresyon (Debug EXE, sırayla): R14 20/20, R12 6/6, R10 8/8, R03 15/15, R05 25/25, R06 25/25, senaryolar 12/12 GEÇTİ, R13 kalıcılık 6/6 + 18/18.

Denenmeyenler: pencerede fareyle elle giriş; gerçek reader / offline TP verisiyle hesap (yalnızca simülasyon ve birim testleri); Lap Distance hesabı (henüz yok).

## T-030 —Revizyon 14 güncellemesi: mesafe kartı üzerinden tek tek düzenleme, sürüm 0.7.2 (2026-12-03)

Otomatik testler: **307 / 307 geçti** (Release). Uygulama içi tanılama (Release EXE 0.7.2, simülasyon): `--r14` **20/20 [OK]** — yeni denetimler: panelde genel Düzenle düğmesi yok, Mesafe Yönetimi ikonu var; 5 mesafe kartının her birinde düzenleme ikonu, Tüm Sporcular'da yok; kart penceresi yalnızca o mesafe ("Mesafe Düzenle — Marathon", 860 px, mesafe listesi yok). T-029'daki nokta kuralları ve kayıt sonrası güncellemeler bu küçük pencereyle yeniden geçti. Ekran: `docs/ekran-mesafe-duzenle.png`, `docs/ekran-mesafe-karti-ikon.png`.
Önceki revizyonlar (Debug, sırayla): `--r12` 6/6 (Mesafe Yönetimi penceresi), `--r10` 8/8 (küçük pencereyle), `--r03` 15/15, `--r05` 25/25, `--r06` 25/25, `--scenarios` 12/12, `--r13-create` 6/6 + `--r13-verify` 18/18.
Doğrulanmamış: kart ikonuna fareyle tıklama (tanılama pencereyi aynı yöntemle açar, tıklamayı taklit etmez), elle kullanım.

## T-029 — Revizyon 14: Mesafe Düzenle penceresi, sürüm 0.7.1 (2026-12-03)

Otomatik testler: **307 / 307 geçti** (Protocol 35, Racing 114, Storage 38, Reader 15, App 105; Release). Yeni: `Revizyon14AppTests` (App, 4 durum: geçerli parkur kabul edilir ve sırasıyla kaydedilir; Start ile başlamayan / Finish ile bitmeyen / Finish'i sonda olmayan / iki Finish'li parkur reddedilir; km kuralları — negatif, TP > Finish, km'siz TP, ters sıra, Start ≠ 0, Finish ≠ uzunluk reddedilir; uzunluk yoksa Finish km serbest, TP = Finish kabul; aynı ad (büyük/küçük harf duyarsız) reddedilir ve hatalı parkur kaydedilmez).

Uygulama içi tanılama (Release EXE 0.7.1, simülasyon, Marathon): `--r14` **19/19 [OK]** (`docs/r14-tanilama-sonucu.txt`; ekran görüntüleri `docs/ekran-mesafe-duzenle.png`, `docs/ekran-mesafe-duzenle-hata.png`):

| Denetim | Sonuç |
|---|---|
| Pencere: solda 8 kayıtlık liste + bilgiler, sağda 10 nokta (Start 0 → 5K…40K → Finish 42,195) | [OK] |
| Start / Finish silinemez, taşınamaz; ara nokta Start'ın üstüne taşınamaz | [OK] |
| Aynı ad, negatif km, TP > Finish, km'siz TP, ters sıra → açıklamalı hata, parkur değişmedi | [OK] |
| Ekle (km sırasına göre Finish'in önüne), ad ve km değiştir, Kaydet | [OK] |
| Kayıttan sonra sol kart, ana tablo sütunları (R14 KÖPRÜ, R14 A), Canlı Geçişler Koşu Listesi yeniden kuruldu | [OK] |
| Ham okumalar silinmedi; parkurdan çıkarılan nokta yarışta duruyor | [OK] |

Önceki revizyonlar (Debug, sırayla): `--r12` 6/6, `--r10` 8/8 (artık yeni pencereyle), `--r03` 15/15, `--r05` 25/25, `--r06` 25/25, `--scenarios` 12/12 GEÇTİ, `--r13-create` 6/6 + `--r13-verify` 18/18.
Bulunan ve düzeltilen: TP km'si Finish'i geçtiğinde genel "önceki noktadan küçük" mesajı çıkıyordu; artık "… Finish'ten büyük olamaz" denir.
Doğrulanmamış: fareyle elle kullanım (sürükleme yok, ▲▼ düğmeleri), ortak noktanın yeniden adlandırma onayı (yalnızca kod incelemesi), uzunluğu olmayan mesafede Finish km'si, gerçek reader'lı yarışta canlı kullanım. Varsayılan parkuru tüm noktaları içeren kısa mesafelerde (ör. simülasyondaki 10K) Finish'ten uzak TP'ler kayıtta hata verir; kullanıcı o noktaları silmelidir (kural gereği).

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
