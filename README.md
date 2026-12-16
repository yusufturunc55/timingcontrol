# YBT (eski adı Timing Control Center)

IPICO Sports Elite RFID timing reader'ları için şirket içi geliştirilen bağımsız yarış zamanlama yazılımı.

**Durum (2026-12-16): Sürüm 0.16.6 — Revizyon 107: saat eşitlemesinde IPICO Dashboard yöntemi (tek IP-X Set-Date, getdate ile doğrulama), 10 dakikalık "Reader saati okunamadı" uyarısının kök nedeni giderildi.** Önceki: Sürüm 0.16.5 — Revizyon 106: reader kontrol portunda başka program (iPicoWiz, IPICO Dashboard, başka YBT) bağlıysa ayrı uyarı.** Önceki: Sürüm 0.16.4 — Revizyon 105: Client durum yenilemesi süre sınırlı (askıda kalan adım eski bağlantıyı süresiz göstermez), zamanlamaya bağlı test düzeltildi.** Önceki: Sürüm 0.16.3 — Revizyon 104: IPICO seri protokol belgesiyle karşılaştırma ve reader veri portu komut kanalı deneme aracı (tek salt okunur komut; kullanıcı çalıştırır). Gerçek donanım testleri bekliyor.** Önceki: Sürüm 0.16.2 — Revizyon 103: her mesafe kendi startından hesaplanır (birden çok mesafeli grup START ile başlatılmaz); saha Client'ında GEÇEN SPORCU yerel chip okumalarından sayılır; reader saat uyarısı NTP'ye göre doğrulanır, paket gecikmesi saat farkı sayılmaz; 60 dakikalık reader bağlantı / zaman tanılaması. Gerçek donanım testleri bekliyor. Sürüm 0.16.1 — Revizyon 102: bütün reader'lar için ortak kalıcı veri bağlantısı standardı — chip gelmemesi bağlantıyı kesmez, yalnızca gerçek kopmada (yaklaşık 1 dk tam ağ sessizliği ya da reader kapatması) yeniden bağlanılır; merkeze bağlı yarışta saha reader'ına ana bilgisayardan ikinci bağlantı açılmaz. Uzun süreli gerçek donanım testleri bekliyor. Sürüm 0.16.0 — Revizyon 101: reader yeniden başlarken gelen geçici "perl server down" yanıtı artık kalıcı firmware sorunu sayılmıyor — kontrol bağlantısı yeniden kurulup en çok 3 kez denenir, yalnızca doğrulanmış komut desteği hatırlanır; aynı reader'a saat komutları tek sırada gider. Reader'ın bip sesi ve gerçek reader davranışı henüz doğrulanmadı. Sürüm 0.15.9 — Revizyon 100: reader saati IPICO Dashboard'un yöntemiyle (IP-X, saniyenin yüzde biri) ölçülür ve eşitlenir — reader destekliyorsa ve eski yöntemle tutarlıysa; kendiliğinden kırmızı / yeşil değişiminin nedenleri (ölçüm belirsizliği, saat tabanlarının karışması) giderildi; salt okunur saat izleme aracı ve gerçek reader test adımları. Gerçek reader'da henüz doğrulanmadı. Sürüm 0.15.8 — Revizyon 99: YBT Client'ta turuncu ZAMANI EŞİTLE yalnızca gerektiğinde (yarışta pasif + neden); saat kararı yanıp sönmez, "eşit değil" ile "doğrulanamadı" ayrı, saatler onda bir saniyeyle aynı andan; dördüncü mavi sayaç GEÇEN SPORCU (ana YBT'nin resmi geçişlerinden, sunucu kesilince son değer "güncel değil"); dört sayaç tek satırda her ekrana sığar; yeni kurulum eski Agent sürecini durdurur. Sürüm 0.15.7 — Revizyon 98: reader veri portu (10000, chip okumaları) ve kontrol portu (9999, saat / komutlar) Web Admin'de ayrı alanlar; Agent ve YBT.exe ikisini merkezden kendiliğinden alır. Sürüm 0.15.6 — Revizyon 97: Web Admin "Uzaktan Yönetim" etkin — saha bilgisayarları ve reader'lar tek ekranda (durum, sürümler, işlemci / bellek / disk, sayaçlar, turuncu START hazır); yalnızca tanımlı YBT işlemleri (reader bağlan / kes / test / saat oku / eşitle, Agent / Client durum, güvenli yeniden başlatma, görev yenileme, günlük) mevcut güvenli bağlantıyla, süreli, mükerrersiz, onaylı ve kayıtlı; yarış sürerken saat eşitleme reddedilir. Revizyon 96 (0.15.5): Web Admin "Canlı Veriler" etkin — saha bilgisayarlarından merkeze gelen chip okumaları, aktarım sayaçları ve YBT'nin resmi geçişleri gerçek verilerle (sayaçlar, ham okuma / geçerli geçiş tabloları, süzgeçler, dakikalık yoğunluk, reader arızası / sessiz nokta uyarıları, ekran durdurma, CSV / Excel); çevrimdışı bilgisayarın sayaçları "son bilinen" olarak ayrı; Uzaktan Yönetim henüz yok. Revizyon 95 (0.15.4): Manuel Derece Girişi'nde START, ara noktalar ve FINISH (gerçek ölçümler dahil) doğrudan düzenlenir, ara dereceler otomatik yeniden hesaplanır; ortak START / FINISH satırları START 0 m / FINISH toplam metre; kalıcı özellik envanteri (`YBT_FEATURES.md`) ve regresyon senaryoları kalite kapısına bağlandı; EXE kaynak commit'ini taşır. Revizyon 94 (0.15.3): YBT Client reader kartında port yapılandırma hatası, bağlantı reddi, reader'a ulaşılamama ve veri gelmemesi ayrı mesajlarla gösterilir; Web Admin'de veri portu yerine kontrol portu (9999) girilmiş reader'lar kırmızı uyarılı; port düzeltilince Agent kendiliğinden güncellenir. Revizyon 93 (0.15.2): ortak START / FINISH kullanan mesafelerde Toplu Derece, Bireysel Manuel Derece ve YBT Asistan START'ı artık 0 m sayar ("Metre sırası hatalı" hatası giderildi). Revizyon 92 (0.15.1): saha bilgisayarlarındaki (YBT Client / Agent) chip okumaları önce yerelde saklanır, sonra merkezi sunucuya kendiliğinden aktarılır (sunucu kapalıyken bekler, gelince gönderir, mükerrer yok); Client'ta okunan / aktarılan / bekleyen sayaçları, sunucu durumu ve son aktarım zamanı gerçek; ana YBT.exe bu okumaları kendiliğinden alıp ara kontrol noktası derecelerini resmi Gun Start'a göre hesaplar; IPICO kontrol portu (9999) veri portu olarak kabul edilmez. Revizyon 91 (0.15.0): üst menüde "Web Servisleri" — merkezi sunucudaki yarışların listesi, sayısal web yarış ID'si (1001'den, değişmez), herkese açık salt okunur sonuç sayfası `<adres>/<ID>` (geçici / kesin yayın, yayından kaldırma kayıt silmez), bağlantı kopyalama, QR kodu, sonuç güncelleme; StartList ve geçerli sonuçlar derece kaynağıyla (chip / manuel / tahmini) merkezi PostgreSQL'e gider, telefon / e-posta / doğum tarihi / chip gitmez, il / ilçe yayınlanmaz; geçmiş yarış gönderimi saha görevlerini değiştirmez; StartList'te Sıra No ve İkinci Ad. Canlı otomatik güncelleme henüz yok. Revizyon 90 (0.14.9): DQ / DNS / DNF sporcular Parkur Takibi'nden (canlı, geçmiş yarış oynatma, tam ekran) anında çıkar, Normal'e alınınca geri gelir; yarış ortasında Finish halısında okunup yarışa devam eden sporcunun okuması artık finiş sayılmaz; kronolojiye ters ya da olanaksız hızlı geçişler YBT Kontrol'de inceleme listesine girer ve tahminde kullanılmaz (otomatik DQ yok). Revizyon 89 (0.14.8): Parkur Takibi tam ekranı (F11) yayın ekranı — menü ve paneller gizli; üstte WR · büyük kronometre · CR, ortada en büyük parkur, altta yan yana ilk üç kartı; 1366×768'den 4K'ya kaydırmasız sığar, imleç ve oynatma denetimleri fare hareketsizken gizlenir; ESC çıkar. Revizyon 88 (0.14.7): Parkur Takibi'nde (canlı ve geçmiş yarış oynatma) sporcular kontrol noktası okuması eksik olsa da parkurda kesintisiz ilerler, FINISH'e atlamaz; gerçek FINISH kaydı gelmeden bitirmiş gösterilmez. Revizyon 87 (0.14.6): merkezi sunucu için API anahtarı gerekmez — ana YBT.exe sunucuyla bir kez Web Admin yönetici bilgisiyle eşleşir (kuruluma özel kimlik, Windows DPAPI); Envanteri Güncelle ve Yarışı Sunucuya Gönder anahtar sormaz. Revizyon 86 (0.14.5): Parkur Takibi'nde üstte "Canlı Yarış" / "Geçmiş Yarış" modları — geçmiş (arşiv ya da açık) yarış seçilen mesafenin resmi START'ından 00:00:00 ile baştan oynatılır: Oynat, Duraklat, Durdur, Baştan Başlat, zaman çubuğu, 1x–50x; tahmin henüz gerçekleşmemiş geçişleri bilmez, kayıtlar değişmez. Revizyon 85 (0.14.4): sonuç ekranındaki START, ara noktalar ve FINISH dereceleri her zaman resmi yarış başlangıcından (Gun Time referansı); START artık herkese 00:00:00 göstermez. Revizyon 84 (0.14.3): reader'ın fiziksel START düğmesi (doğrulanmış IPICO zaman damgası kaydı) seçili ve hazır mesafeleri reader zaman damgasıyla başlatır; araç çubuğunda kırmızı "Yarışı Sıfırla" — seçilen mesafeyi ham okumaları silmeden başlamamış duruma döndürür (yeni deneme). Revizyon 83 (0.14.2): sol menüde "Parkur Takibi" — ilk üç sporcu, WR ve CR sanal koşucusu parkur üzerinde saniyelik tahmini konumla (GPX ya da şematik), geçmiş YBT yarışlarından öğrenen ve geri testle ölçülen tahmin, geçmiş yarış simülasyonu; yalnızca analiz, resmi sonuçlara dokunmaz. Revizyon 82 (0.14.1): Mesafeler panelinde START seçim kutuları ve üst araç çubuğunda "YARIŞ START (n)" — yalnızca seçili ve koşulu sağlanmış mesafeler tek resmi Gun Start ile başlar (kısmi start yok); resmi startlar merkezi sunucuya ve saha görevine gider. Revizyon 81 (0.14.0): START görevi olan reader kartında "Start Vermeye Hazır" (turuncu kart, büyük START düğmesi; yalnızca bağlı ve saati doğrulanmış reader'da) — START basıldığı anda resmi Gun Start'ı referans saatle kaydeder. Revizyon 80 (0.13.9): Geri Al önce koyu temalı onay penceresi açar (işlem, sporcu, şu anki / önceki değer, sayılar; Vazgeç varsayılan) — bütün geri alma yollarında. Revizyon 79 (0.13.8): Reader Yönetimi'nde "Tüm Reader Dashboard" — yarıştaki bütün reader'lar tek pencerede canlı kartlar (renk standardı, saatler, okuma sayıları, üst özet, tam ekran). Revizyon 78 (0.13.7): Manuel Derece Ekle'de bütün dereceler (START, ara noktalar, FINISH; chip dahil) düzenlenebilir; START / FINISH değişince ara dereceler etap oranları korunarak yeniden hesaplanır, tek kayıt / tek Geri Al. Revizyon 77 (0.13.6): StartList e-posta / telefon bilgileri mevcut yarışlarda da (yeniden yükleme gerekmeden) tamamlanır. Revizyon 76 (0.13.5): bütün manuel derece girişleri ortak Saat / Dakika / Saniye kutularıyla (salise yok). Revizyon 75 (0.13.4): manuel derece girişi her yerde günün saati yerine yarış başlangıcından geçen süre (SS:dd:ss[.fff], varsayılan Gun Time). Revizyon 74 (0.13.3): sporcu bilgileri (ülke listesi, e-posta / telefon / şehir / ilçe, ek bilgiler), Manuel Derece Ekle (metre oranlı tahmini ara geçişler) ve kalıcı Geri Al (Ctrl+Z). Revizyon 73 (0.13.2): "Yarışı Sunucuya Gönder" ve otomatik saha görevi dağıtımı. Revizyon 72 (0.13.1): YBT Client "Cihazı Eşleştir" düğmesi. Revizyon 71 (0.13.0): reader renk standardı (siyah / kırmızı / yeşil) bütün ekranlarda; YBT Client tek saha ekranı; Web Admin → Yarışlar ile merkezi yarış etkinleştirme ve bilgisayar ataması. Reader okumalarının merkeze aktarımı henüz yok.**

![Ana ekran](docs/ekran-sonuclar.png)

## Programı çalıştırma

1. `dist` klasöründeki **YBT-0.13.2.exe** (en yeni sürüm; `YBT.exe` ile aynı dosya) dosyasına çift tıklayın. Kurulum ve internet gerekmez. Aynı klasördeki `YBT-0.12.2.exe`, `YBT-0.12.1.exe`, `YBT-0.12.0.exe`, `YBT-0.11.9.exe`, `YBT-0.11.8.exe`, `YBT-0.11.7.exe`, `YBT-0.11.6.exe`, `YBT-0.11.5.exe`, `YBT-0.11.4.exe`, `YBT-0.11.3.exe`, `YBT-0.11.2.exe`, `YBT-0.11.1.exe`, `YBT-0.11.0.exe`, `YBT-0.10.9.exe`, `YBT-0.10.8.exe`, `YBT-0.10.7.exe`, `YBT-0.10.6.exe`, `YBT-0.10.5.exe`, `YBT-0.10.4.exe`, `YBT-0.10.3.exe`, `YBT-0.10.2.exe`, `YBT-0.10.1.exe`, `YBT-0.10.0.exe`, `YBT-0.9.9.exe`, `YBT-0.9.8.exe`, `YBT-0.9.7.exe`, `YBT-0.9.6.exe`, `YBT-0.9.5.exe`, `YBT-0.9.4.exe`, `YBT-0.9.3.exe`, `YBT-0.9.2.exe`, `YBT-0.9.1.exe`, `YBT-0.9.0.exe`, `YBT-0.8.9.exe`, `YBT-0.8.8.exe`, `YBT-0.8.7.exe`, `YBT-0.8.6.exe`, `YBT-0.8.5.exe`, `YBT-0.8.4.exe`, `YBT-0.8.3.exe`, `YBT-0.8.2.exe`, `YBT-0.8.1.exe`, `TimingControlCenter.exe` ve `TimingControlCenter-0.7.9`, `-0.7.8`, `-0.7.7`, `-0.7.6`, `-0.7.5`, `-0.7.4`, `-0.7.3`, `-0.7.2`, `-0.7.1`, `-0.7.0`, `-0.6.9`, `-0.6.8`, `-0.6.7`, `-0.6.6`, `-0.6.5`, `-0.6.4`, `-0.6.3`, `-0.6.2`, `-0.6.1`, `-0.6.0`, `-0.5.1`, `-0.5.0`, `-0.4.1` ve `-0.3.0` dosyaları önceki sürümlerdir; silebilirsiniz.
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
