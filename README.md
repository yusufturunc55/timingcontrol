# YBT (eski adı Timing Control Center)

IPICO Sports Elite RFID timing reader'ları için şirket içi geliştirilen bağımsız yarış zamanlama yazılımı.

**Durum (2026-12-09): Sürüm 0.11.9 — Revizyon 61: Üst menüde yeni "Envanter" düğmesi: Web Admin'deki bilgisayar ve reader listesi salt okunur bir pencerede (sunucu bağlantısı, sayılar, son senkronizasyon, envanter revizyonu; arama, sıralama, sağ tıkla cihaz kimliği). "Envanteri Yenile" sunucudan hemen çeker, "Web Admin'i Aç" paneli tarayıcıda açar. Web Admin'de değiştirilen adlar artık programı yeniden başlatmadan Envanter penceresine ve açık yarış kurulum sihirbazına yansıyor (Ayarlar'da girilen sunucu adresi artık hemen kaydediliyor; önceden sihirbaz kaydedilmemiş adres yüzünden yalnızca yerel listeyi gösteriyordu). Işık: yeşil = sunucudan doğrulandı, turuncu = sunucuya ulaşılamıyor, son sağlam liste, kırmızı = liste yok. Mevcut yarışların atanmış cihazları değişmez. Önceki sürüm 0.11.8 — Revizyon 60: Web Admin'deki bilgisayar ve reader envanteri YBT.exe'ye çekilebiliyor. Ayarlar → Merkezi Sunucu'da sunucu adresi ve Web Admin → Ayarlar → API Anahtarları'nda oluşturulan salt okunur "inventory:read" anahtarı girilir (anahtar Windows veri korumasıyla şifreli saklanır), "Envanteri Senkronize Et" ya da otomatik senkronizasyon (açılışta, yeni yarış öncesinde, 60 sn'de bir). Yeni yarış kurulumunda bilgisayar listesinde "· merkezi" kayıtlar görünür; önce bilgisayar, sonra yalnızca o bilgisayarın etkin reader'ları seçilir. Sunucuya ulaşılamazsa son sağlam envanter kullanılır; sunucu kapalıyken yarış zamanlaması aynen çalışır. Web Admin'de devre dışı bırakılan cihaz yeni yarışta seçilemez; geçmiş ve açık yarışların atamaları değişmez. Farklı bilgisayarlardaki reader'lar aynı yerel IP'yi kullanabilir. Docker'daki Web Admin saat kartı artık container'da NTP doğrulanamadığını doğru yazar. Önceki sürüm 0.11.7 — Revizyon 59: YBT sunucusu artık bu bilgisayarda Docker Desktop ile çalışıyor: PostgreSQL 18 + YBT.Server + Nginx, Web Admin `http://127.0.0.1:8088` (yalnızca bu bilgisayardan). Başlatma / durdurma / durum / güncelleme / yedek / geri yükleme / yönetici oluşturma için `docker\YBT-*.ps1` betikleri var; ilk yönetici `docker\YBT-AdminOlustur.ps1 -Kullanici <ad>` ile oluşturulur (parola sizin terminalinizde gizli girilir). Web Admin'de bağlanmamış bilgisayar / reader silinebilir. Ayarlar → Merkezi Sunucu'da sunucu adresi girilip "Bağlantıyı Sına" ile denetlenebilir; yarış zamanlaması sunucudan bağımsız. Önceki sürüm 0.11.6 — Revizyon 58: YBT merkezi sunucusunda Web Admin paneli var (`dist\YBT.Server-linux-x64.tar.gz`, teslim klasörü `C:\YBT-Server-Deploy`). Kullanıcı adı + parola ile giriş (varsayılan parola yok; ilk yönetici sunucu terminalinde oluşturulur), Dashboard (sunucu, CPU / RAM / disk, PostgreSQL, saat, cihaz sayıları — yalnızca gerçek değerler), Bilgisayarlar (PC01–PC20) ve Reader'lar (Reader01–Reader20; IP / port, bilgisayar, bağlantı yöntemi) envanteri, Kullanıcılar, Log Kayıtları, Ayarlar. Yarışlar, Canlı Veriler ve Uzaktan Yönetim henüz pasif. Panel Windows'tan SSH tüneliyle `http://localhost:5080` adresinde açılır; güncelleme `guncelle.sh` ile yedekli ve otomatik geri dönüşlü. Windows YBT.exe'nin işlevleri değişmedi. Önceki sürüm 0.11.5 — Revizyon 57: Sonuç tablosundaki geçiş süreleri sütununun adı artık "NOKTALAR VE GEÇİŞ SÜRELERİ". Başlığın altında mesafenin kontrol noktaları (Start, ara noktalar, Finish) açık mavi kutucuklarla bir kez yazıyor. Dereceler başlıkla aynı hizadaki küçük, köşeli kutucuklarda; satır yüksekliği değişmedi. Sol panelden seçilen mesafenin gerçek parkuru gösterilir. Tüm Sporcular'da farklı parkurlar mesafeye göre gruplanır ve her grup kendi noktalarını gösterir. Ortak Start / Finish iki ayrı kutucuk. Başlık kaydırmada sabit kalır. Hesaplar ve dışa aktarma değişmedi. Önceki sürüm 0.11.4 — Revizyon 56: YBT merkezi sunucusunun ilk altyapısı hazır: `dist\YBT.Server-linux-x64.tar.gz` (Ubuntu / Linux x64, ASP.NET Core 10). Sunucu yalnızca kendi makinesinde (127.0.0.1:5080) çalışır; sağlık, PostgreSQL bağlantı denetimi, sürüm, çalışma süresi ve UTC saat bilgisi verir. Kurulum talimatı paketin içinde (`deploy/KURULUM.md`). Windows YBT.exe'nin işlevleri değişmedi; yarış zamanlaması sunucudan bağımsız. Önceki sürüm 0.11.3 — Revizyon 55: Reader Yönetimi'nde ortak Start / Finish noktası "Start / Finish" adıyla, bütün mesafeleri ve gerçek bilgisayarıyla tek satırda görünüyor. Sonuç tablosunun üstündeki kartlarda yalnızca ana makineye doğrudan bağlı reader'lar var; saha bilgisayarlarındaki reader'lar Reader Yönetimi'nde izleniyor. Sol paneldeki nokta simgeleri ve mesafe göstergesi aynı renk kuralını kullanıyor (yeşil / turuncu / kırmızı). Önceki sürüm 0.11.2 — Revizyon 54: Sonuç tablosunun üstünde "+ Reader Ekle" düğmesi ve reader kartları var (ad, nokta, renkli ışık, ham okuma sayısı, IP). Ortak Start / Finish ana makinede; kurulum bu nokta için cihaz sormaz, reader ana ekrandan bağlanır. Kartta sağ tık: Bağlan / Bağlantıyı Kes, Ayarlar, Reader'ı Temizle, Zamanı Eşitle, Sil. Reader saati Türk referans saatiyle (TÜBİTAK UME NTP) karşılaştırılır: yeşil = bağlı ve saat tolerans içinde, turuncu = bağlı ama saat doğrulanmamış / farklı, kırmızı = bağlantı yok. Reader temizleme ve saat ayarlama komutları IPICO için doğrulanmadığından reader'a gönderilmez. Önceki sürüm 0.11.1 — Revizyon 53: "Start / Finish Aynı Yer" işaretli mesafelerin Mesafe Düzenle ekranında artık Start (0 m, Finish ile aynı yer) en üstte, Finish en altta ayrı satırlarda; ara kontrol noktaları aralarına eklenir. Start ayrı bir nokta değildir, cihazlar ortak alanda bir kez seçilir. Önceki sürüm 0.11.0 — Revizyon 52: "Start / Finish Aynı Yer" işaretli mesafelerde artık ayrı Start cihazı istenmiyor; bilgisayar ve reader'lar yalnızca üstteki "Ortak Start / Finish" alanında bir kez seçiliyor, mesafe kutularında yalnızca ara kontrol noktaları kalıyor. Bu mesafelere ayrı Start eklenemiyor; önceki sürümde yanlışlıkla eklenmiş Start'lar yarış açılınca parkurdan çıkarılıyor (noktalar ve okumalar silinmez). Önceki sürüm 0.10.9 — Revizyon 50: Kurulumun Mesafeler adımında her mesafe için "Start / Finish Aynı Yer" onay kutusu var. İşaretli mesafeler aynı ölçüm noktasını kullanır; "Bilgisayarlar ve Reader'lar" adımında bu nokta için tek "Ortak Start / Finish" alanında bilgisayar (varsayılan Ana Makine) ve reader'lar bir kez seçilir, bütün ilgili mesafelere uygulanır. Start ve Finish aynı halıda olsa da Geçiş Süreleri'nde ayrı görünür; Gun Time ve Mat Time hesaplanır (ortak halıda En Kısa Geçerli Derece zorunlu). Önceki sürüm 0.10.8 — Revizyon 49: Yeni özellik yok; genel yazılım denetimi yapıldı. Bulunan hatalar düzeltildi (ör. tıklamada "Visual veya Visual3D değil" hatasının kök nedeni, aynı yarışın iki pencerede açılması, yazılamayan canlı okumanın kaybolması, silinen mesafenin ödül kuralını yeni mesafeye devretmesi, işlem öncesi yedeklerin silinmesi). Her EXE artık 9 aşamalı kalite kapısından geçmeden üretilmez (statik analiz, derleme, birim, entegrasyon, regresyon, arayüz, gerçek yarış kopyalarıyla veri güvenliği, paketleme, sürüm denetimi). Önceki sürüm 0.10.7 — Revizyon 47: Bütün YBT pencerelerinde Windows'un beyaz başlık çubuğu yerine temaya uygun ortak başlık çubuğu var (solda simge ve başlık; sağda Küçült, Ekranı Kapla / Önceki Boyut, Kapat; küçük sabit pencerelerde yalnızca Kapat). Sürükleme, çift tık, kenardan boyutlandırma, Alt+F4 ve tam ekran aynı çalışıyor; ekranı kaplayan pencere görev çubuğunu örtmüyor, açılan pencere ekran dışına taşmıyor. Önceki sürüm 0.10.6 — Revizyon 46: Kurulumun "Bilgisayarlar ve Reader'lar" adımında her noktanın kartında önce Bilgisayar (Ana Makine ya da PC 01–PC 20) açılır listeden seçilir, ardından Reader listesi yalnızca o bilgisayarın reader'larını gösterir (çoklu seçim). Başka noktada kullanılan reader seçilemez; Finish artık ana makineye zorunlu değil (uzak Finish). Kırmızı kutular, ek düğmeler ve kutucuk penceresi kaldırıldı. Önceki sürüm 0.10.5 — Revizyon 45: Kurulumda bilgisayar ve reader artık yazılarak girilmiyor, kutucuklarla seçiliyor. Yarışlardan bağımsız cihaz envanteri (`%LOCALAPPDATA%\YBT\cihaz-envanteri.json`: PC 01–PC 20, Reader 01–Reader 20; gerçek adresler tanımlanana kadar boş) var. "Bilgisayar Ekle / Seç" penceresinde bilgisayar kutucuğu seçilince reader kutucukları açılır; işaretlenen reader'lar pencerenin açıldığı noktaya atanır. Aynı reader iki yerde kullanılamaz (nerede kullanıldığı yazar); IP'si tanımlanmamış reader'a bağlanılmaz. Önceki sürüm 0.10.4 — Revizyon 44: Kurulum sihirbazının "Bilgisayarlar ve Reader'lar" adımı Mesafe → Kontrol noktası → Bilgisayar → Reader düzeninde. Her mesafe ayrı açılır kutu ve yalnızca kendi parkurunun Start / TP / Finish noktalarını gösterir; her noktada "Bilgisayar Ekle / Seç" (ad + IP ya da bağlantı kimliği), her bilgisayarın altında sınırsız "Reader Ekle" (ad, IP, port) ile düzenle / sil simgeleri. Başka mesafedeki aynı türden noktanın cihazları "Ortak Cihaz Kullan" ile yeni kayıt açmadan kullanılır (metre her mesafede ayrı). Aynı bilgisayarda aynı IP:port ikinci kez eklenmez; aynı adrese ikinci bağlantı açılmaz. Eksik atamada İleri kapalı, sorun ilgili kutuda kırmızı. Reader Yönetimi aynı kayıtları gösterir. Önceki sürüm (0.10.3, Revizyon 43-C): zorunlu kurulum kontrolü ve metre bazlı mesafe girişi. Tüm sürümlerin ayrıntısı: [CHANGELOG.md](CHANGELOG.md).**

![Ana ekran](docs/ekran-sonuclar.png)

## Programı çalıştırma

1. `dist` klasöründeki **YBT-0.11.9.exe** (en yeni sürüm; `YBT.exe` ile aynı dosya) dosyasına çift tıklayın. Kurulum ve internet gerekmez. Aynı klasördeki `YBT-0.11.8.exe`, `YBT-0.11.7.exe`, `YBT-0.11.6.exe`, `YBT-0.11.5.exe`, `YBT-0.11.4.exe`, `YBT-0.11.3.exe`, `YBT-0.11.2.exe`, `YBT-0.11.1.exe`, `YBT-0.11.0.exe`, `YBT-0.10.9.exe`, `YBT-0.10.8.exe`, `YBT-0.10.7.exe`, `YBT-0.10.6.exe`, `YBT-0.10.5.exe`, `YBT-0.10.4.exe`, `YBT-0.10.3.exe`, `YBT-0.10.2.exe`, `YBT-0.10.1.exe`, `YBT-0.10.0.exe`, `YBT-0.9.9.exe`, `YBT-0.9.8.exe`, `YBT-0.9.7.exe`, `YBT-0.9.6.exe`, `YBT-0.9.5.exe`, `YBT-0.9.4.exe`, `YBT-0.9.3.exe`, `YBT-0.9.2.exe`, `YBT-0.9.1.exe`, `YBT-0.9.0.exe`, `YBT-0.8.9.exe`, `YBT-0.8.8.exe`, `YBT-0.8.7.exe`, `YBT-0.8.6.exe`, `YBT-0.8.5.exe`, `YBT-0.8.4.exe`, `YBT-0.8.3.exe`, `YBT-0.8.2.exe`, `YBT-0.8.1.exe`, `TimingControlCenter.exe` ve `TimingControlCenter-0.7.9`, `-0.7.8`, `-0.7.7`, `-0.7.6`, `-0.7.5`, `-0.7.4`, `-0.7.3`, `-0.7.2`, `-0.7.1`, `-0.7.0`, `-0.6.9`, `-0.6.8`, `-0.6.7`, `-0.6.6`, `-0.6.5`, `-0.6.4`, `-0.6.3`, `-0.6.2`, `-0.6.1`, `-0.6.0`, `-0.5.1`, `-0.5.0`, `-0.4.1` ve `-0.3.0` dosyaları önceki sürümlerdir; silebilirsiniz.
2. Windows "bilinmeyen yayımcı" uyarısı gösterirse: **Ek bilgi → Yine de çalıştır** (dosya imzalı değil).

### Simülasyonla deneme (cihaz gerekmez)

1. **Ctrl+Shift+T** (Test Modülü) → ad yazın → örnek sporcu sayısını seçin → **Simülasyon Oluştur**.
   Marathon, Half Marathon, 15.5K, 10K, Elites, Wheelchair ve Unused mesafeleri, örnek sporcular ve 5 sahte reader hazır gelir.
2. Sağ panelde **Tümünü Bağla** (20 sanal reader).
3. Üst menüden **Manuel Start** → "Start verilmemiş tüm mesafeler" → **Tamam** → onay.
   Senaryolar: sağ panelde bir reader'a tıklayın → **Bağlantı kesintisi simüle et** ya da **5 bilinmeyen chip üret**.
4. Sporcular start, 5K ve finish noktalarından geçmeye başlar. Simülasyon saati 60 kat hızlıdır (1 saniye = 1 dakika).
5. Sıralama o anki duruma göre yapılır; yeni sonuçlar geldikçe sırayı güncellemek için **Yenile**'ye basın.

### Gerçek yarış

1. **Yeni Yarış** → yarış adı → **Tag List** dosyasını (.txt / .csv / .xlsx) seçin → **Yarış Oluştur**. **Tag List — Veri Kontrolü** açılır: TagMap.txt (Num / Tag) otomatik tanınır; toplam chip okuma kaydı, benzersiz chip ve tekrar okunan chip gösterilir. Liste temizse **Onayla ve Koşu Listesini Oluştur**; tekrar okuma ya da veri hatası varsa onay kapalıdır — dosyayı düzeltip **Düzeltilmiş Dosyayı Yükle…** ile yeniden yükleyin. Özgün dosya değişmez; birebir kopyası yarış dosyasında saklanır.
2. **Veri → İçe Aktar** ile sporcu kayıt listesini (Excel .xlsx ya da CSV) yükleyin: sütunları eşleştirin → **Tag List ile Eşleştir** → sorunlu satırları düzeltip **Yeniden Kontrol Et** → **Onayla ve Kaydet**. Eşleştirme göğüs numarasıyla yapılır; satır sırası kullanılmaz.
   ![Tag List veri kontrolü](docs/ekran-taglist-kontrol.png)
3. Sonuçlar için **Veri → Dışa Aktar**: Excel ya da PDF → kapsam (tümü, mesafe, kategori, finisherlar, ekrandaki filtreli liste) → dosya adı ve klasör. PDF'e şirket logosu için **Ayarlar → Genel → Şirket logosu**.
3. **Reader Ekle**: ad, IP adresi (varsayılan `172.29.7.7`), port (`10000`) ve zaman noktası (Start / Finish / ara nokta).
4. Sağ panelde reader'ın **Bağlan** düğmesi. Program yalnızca dinler; **reader'a hiçbir komut göndermez**.
5. Start anında **Manuel Start** ile start saatini girin.

## Ana ekran (sürüm 0.4)

| Bölüm | Ne yapar |
|---|---|
| Sol navigasyon | Ana Ekran, Reader Yönetimi, Canlı Geçişler, Veri Yönetimi, Raporlar, Ayarlar, Hakkında. ☰ ile daralır. **Reader Yönetimi** ve **Canlı Geçişler** ayrı pencerelerde açılır (ikinci monitöre taşınabilir) |
| Yarış paneli | Mesafe kartları; karta tıklayınca tablo o mesafeye süzülür; altta genel istatistik |
| Sekmeler | **Canlı Geçişler**, **Sonuçlar** (sporcu tablosu), **Sporcu Detayı** (seçili sporcu: süreler, ara süreler, geçişler, ham okumalar), **Ham Chip Verileri** (son 2.000 kayıt ya da tek chip), **Log Kayıtları** |
| Sporcu tablosu | Seçim kutusu, arama (Ctrl+F), kategori/cinsiyet/ülke/durum süzgeci, sıralama, sütun genişliği/sırası/gizleme (kalıcı), sağ tık menüsü, Excel/CSV dışa aktarma |
| Sağ panel | Sistem Durumu, Reader Yönetimi (tıklayınca cihaz detayı), Son Chip Geçişleri, Sistem Uyarıları |

Tasarım kuralları ve renkler: [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md).

## Ayarlar

Üst menüden **Ayarlar**. Solda kategoriler, sağda seçilen kategorinin ayarları; altta **Kaydet**, **Uygula**, **İptal**, **Varsayılana Dön**.

![Ayarlar](docs/ekran-ayarlar-genel.png)

| Kategori | Çalışan başlıca ayarlar |
|---|---|
| Genel Ayarlar | Ana veri klasörü, dil, canlı liste kayıt sayısı, tag cooldown, iş parçacığı, salt okunur mod, katı yükleme, otomatik temizleme, cinsiyet sütunu, şirket logosu |
| Zaman Biçimi | 12/24 saat, tarih biçimi, saniye kesri, gun/chip/tur-ara süre biçimleri, saat dilimi |
| Görüntü Ayarları | Tema, ölçek, satır yüksekliği, sütunlar, panel genişlikleri, durum renkleri, tam ekran (F11), pencere konumu |
| Reader Ayarları | Yeni reader varsayılanları; reader başına düzenleme ve bağlantı testi |
| Lisans | Şirket adı, sürüm, build numarası, kurulum kimliği |
| Mesaj Şablonları | Finish, ara geçiş ve sonuç şablonları; canlı önizleme |
| Veritabanı ve Yedekleme | Disk durumu, otomatik yedekleme, şimdi yedekle, ham veri arşivi, yedekten geri yükleme |
| Dijital Ekran, SMS Gateway, Merkezi Sunucu, E-posta | **Pasif** — "geliştirme aşamasında" olarak gösterilir, hiçbir şey yapmaz |

Bilinmesi gerekenler:

- Her bölümün başında ayarın nereye ait olduğu yazar: **GENEL** (bu bilgisayar), **BU YARIŞ** (yarış dosyası), **READER'A ÖZEL**.
- **Tag cooldown** ham chip kayıtlarını silmez; yalnızca okumaların geçişlere nasıl gruplandığını belirler. Değişince sonuçlar ham okumalardan yeniden hesaplanır. Öncelik: kontrol noktası → mesafe → yarış varsayılanı.
- **Zaman biçimi** yalnızca ekrandaki gösterimi değiştirir; kayıtlı reader zamanları ve dışa aktarılan dosyalar tam çözünürlükte kalır.
- Reader bağlıyken tag cooldown, salt okunur mod ve geri yükleme değiştirilemez; önce **Tümünü Kes**.
- **Tema** ve **ana veri klasörü** değişikliği program yeniden başlatılınca geçerli olur. Klasör değişince mevcut yarış dosyaları taşınmaz.
- Geri yükleme var olan yarışın üzerine yazmaz; yedeği yeni bir yarış olarak açar.
- Bu sürümde hiçbir parola ya da API anahtarı saklanmaz (ilgili modüller pasif).

## Ekran düzeni

| Bölüm | İçerik |
|---|---|
| Üst menü | Reader Ekle, Yeni Yarış, Yarış Aç, Yenile, Ayarlar, Veri, Manuel Zaman, Manuel Start, Web Servisleri, Bilinmeyen Chip, Sağ Panel |
| Sol panel | Mesafeler/kategoriler: kayıtlı, start alan, finish yapan, start saati, durum, canlı yarış süresi. Tıklayınca tablo o mesafeye süzülür. Ekle / Düzenle / Sil |
| Orta | Sporcu tablosu: arama, durum süzgeçleri, sütun başlığına tıklayarak sıralama, sütun genişliği, **Sütunlar** ile göster/gizle. Çift tık → sporcu ayrıntısı |
| Sağ panel | Reader'lar ve durumları, canlı chip okumaları, son geçiş, bilinmeyen chip, sistem uyarıları. **Sağ Panel** düğmesiyle gizlenir |
| Alt çubuk | Sporcu, eşleşmiş chip, ham kayıt, işlenen, sonuç, bağlı reader, son kayıt, veritabanı durumu, saat |

Paneller arasındaki çizgiler sürüklenerek yeniden boyutlandırılır.

## Bu sürümde ne var, ne yok

| Özellik | Durum |
|---|---|
| Yarış oluşturma/açma (her yarış tek dosya, değişiklikler anında kaydedilir) | Var |
| Mesafe/kategori ekleme, düzenleme, silme | Var |
| Sporcu tablosu: 16 sütun + ara nokta sütunları; arama, sıralama, süzme, sütun gizleme | Var |
| Sonuç hesabı: Gun Time, Mat Time (0.6.7 öncesi adı chip time), ara süreler, tur süreleri, genel ve kategori sıralaması, DNS/DNF/DSQ/FINISHED | Var |
| Çoklu reader (20 eş zamanlı bağlantı test edildi), otomatik yeniden bağlanma | Var |
| Manuel Start, Manuel Zaman (ham veriden ayrı saklanır, kayıt altına alınır) | Var |
| Bilinmeyen chip listesi ve sonradan sporcuya atama | Var |
| Sporcu CSV içe aktarma; sonuç ve ham okuma CSV dışa aktarma | Var |
| Simülasyon: örnek sporcular, sahte reader'lar, chip geçişleri | Var |
| Türkçe / İngilizce arayüz (Ayarlar → Dil) | Var |
| Ayarlar modülü (11 kategori; 7'si çalışır, 4'ü pasif) | Var |
| Otomatik ve elle yedekleme, yedekten geri yükleme | Var |
| Koyu / açık tema, tam ekran, arayüz ölçeği | Var |
| Web servisleri, merkezi sunucu, Web Admin, SMS, e-posta | **Yok** — menüde ve Ayarlar'da "geliştirme aşamasında" olarak belirtilir |
| Display / skor ekranları | **Yok** — sağ panelde "henüz geliştirilmedi" |
| Reader kontrolü (saat okuma/ayarlama, başlat/durdur, buzzer) | **Yok** — sahada doğrulanmadan eklenmeyecek; arayüzde gösterilmez |
| Excel (.xlsx) dışa aktarma | Var (ekrandaki görünüm, seçilenler, tüm sonuçlar) |
| Tablonun canlı yeniden sıralanması | **Yok** — değerler canlı güncellenir; sıra **Yenile** ile tazelenir |
| Start ve finish'in aynı halıda olduğu parkur | **Yok** — start ve finish ayrı zaman noktaları olmalı |

## Gerçek ve simülasyon verisinin ayrılması

- Yarışın türü oluşturulurken seçilir ve **sonradan değiştirilemez**.
- Gerçek yarış yalnızca TCP reader'a bağlanır; simülasyon yarışı yalnızca sahte reader kullanır.
- Örnek (sahte) sporcular gerçek yarışa yüklenemez.
- Dosyalar ayrı klasörlerdedir; simülasyon yarışında ekranın üstünde sürekli turuncu bant durur ve dışa aktarılan her satırda `SIMULASYON` yazar.

## Veriler nerede?

0.8.2'den itibaren (Revizyon 21) her yarış kendi klasöründedir. **Veri → Veri klasörünü aç** açık yarışın klasörünü açar.

`C:\YBT` (Ayarlar → "Yarış klasörü" ile değiştirilebilir) içinde yalnızca yarış klasörleri bulunur:

| Yol (`C:\YBT\<yarış adı>\`) | İçerik |
|---|---|
| `YBT.db` | Yarışın asıl veritabanı (SQLite) |
| `Contestants.txt`, `EventData.txt`, `EventSettings.txt`, `TagMap.txt` | Veritabanıyla eşitlenen metin dosyaları |
| `QuickExport.csv` | Hızlı sonuç dosyası (aralıklarla ve kapanışta yazılır) |
| `ReaderData\` | Ham reader dosyaları. Canlı kayıtlar buraya eklenir; USB'den kopyalanan dosyalar kendiliğinden işlenir |
| `Import\` | Yüklenen Tag List / başlangıç listesinin özgün kopyası; eski programdan dönüştürülen yarışta `Import\Eski program` |
| `Export\` | Sonuç dışa aktarmaları |
| `Backup\` | Bu yarışın otomatik ve elle alınan yedekleri |

Eski program yarışında (0.8.3+) kökteki `EventData.txt`, `Contestants.txt`, `TagMap.txt`, `EventSettings.txt` (ve varsa `QuickExport.csv`) eski programın özgün dosyalarıdır. YBT bunların üzerine yazmaz; asıl kaynak `YBT.db`'dir.

Program dosyaları `%LOCALAPPDATA%\YBT` klasöründedir:

| Yol | İçerik |
|---|---|
| `ayarlar.json` | Dil, son yarış, gizli sütunlar, varsayılan reader adresi |
| `kayitlar\tcc-YYYYAAGG.log` | Olay ve hata kayıtları |
| `Simulasyon\` | Simülasyon yarışları (gerçek yarışlardan ayrı) |
| `Gecici\` | Yarış klasörüne erişilemediğinde canlı ham kayıtların geçici yeri |

Önceki sürümlerin dosyaları silinmez ve taşınmaz:
- 0.8.0 / 0.8.1: `C:\YBT\yarislar`, `C:\YBT\kayitlar`, `C:\YBT\ayarlar.json`;
- 0.7.9 ve öncesi: `%LOCALAPPDATA%\TimingControlCenter`.

Bu sürümlerin yarışları Yarış Aç'ta "[Önceki sürüm]" olarak görünür ve açılınca yeni yarış klasörüne kopyalanır.

Ham chip okumaları veritabanında yalnızca eklenir; değiştirilemez ve silinemez. Yarış klasörü (program kapalıyken) başka bir bilgisayarın `C:\YBT` klasörüne kopyalanıp Yarış Aç ile açılabilir.

## Sporcu CSV biçimi

İlk satır başlık olmalıdır; ayırıcı noktalı virgül, virgül ya da sekme olabilir:

```
gogus;chip;ad;soyad;mesafe;ulke;kulup;cinsiyet;kategori
101;058001a2b3c4;Ayşe;Yılmaz;10K;TUR;Koşu Kulübü;K;30-34
```

Yalnızca `gogus` zorunludur. Aynı göğüs numarası yeniden içe aktarılırsa sporcu güncellenir. Listede olmayan mesafe adı kendiliğinden oluşturulur.

## Kaynak koddan derleme

Gereken: .NET 10 SDK (bu bilgisayarda `%LOCALAPPDATA%\Microsoft\dotnet` altında kurulu). Proje klasöründe:

```powershell
powershell -ExecutionPolicy Bypass -File .\derle.ps1
```

Önce 160 otomatik testi çalıştırır; hepsi geçerse EXE'yi `dist` klasörüne yazar. Program açıksa EXE kilitli olur; betik yeni sürümü `YBT-yeni.exe` adıyla yazar.

Yük testi (yaklaşık 2 dakika, geçici olarak ~1,2 GB disk kullanır):

```powershell
& "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" run --project tests\LoadTests -c Release
```

## Klasör yapısı

| Yol | İçerik |
|---|---|
| `src/Timing.Protocol` | IPICO satır çözümleme, LRC |
| `src/Timing.Reader` | Salt okuyan TCP bağlantı, otomatik yeniden bağlanma |
| `src/Timing.Racing` | Yarış modeli, sonuç motoru, örnek veri, CSV |
| `src/Timing.Simulator` | Sahte reader'lar ve yarış senaryosu |
| `src/Timing.Storage` | Yarış veritabanı (SQLite), olay kaydı, ayarlar |
| `src/Timing.App` | Arayüzden bağımsız çalışma katmanı: veri hattı, reader yönetimi |
| `src/Timing.Desktop` | Windows arayüzü (WPF) |
| `tests/` | Otomatik testler ve yük testi |
| `docs/` | Ekran görüntüleri, yük testi çıktısı |
| `dist/` | Üretilen EXE |

## Proje belgeleri

[PROJECT_CONTEXT.md](PROJECT_CONTEXT.md) · [ARCHITECTURE.md](ARCHITECTURE.md) · [DESIGN_SYSTEM.md](DESIGN_SYSTEM.md) · [HARDWARE_PROTOCOL.md](HARDWARE_PROTOCOL.md) · [TASKS.md](TASKS.md) · [TEST_REPORT.md](TEST_REPORT.md) · [CHANGELOG.md](CHANGELOG.md)

## Önemli güvenlik notu

Reader'ın 9999 numaralı kontrol portundaki `clear_history` komutu cihazdaki tüm kayıt geçmişini geri alınamaz biçimde siler. Reader'a Telnet ile elle bağlanırken bu komutu **yazmayın**. Bu program o komutu içermez.
