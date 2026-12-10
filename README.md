# YBT (eski adı Timing Control Center)

IPICO Sports Elite RFID timing reader'ları için şirket içi geliştirilen bağımsız yarış zamanlama yazılımı.

**Durum (2026-12-09): Sürüm 0.12.9 — Revizyon 70: YBT Client güvenli cihaz eşleştirme — Web Admin bilgisayar başına tek kullanımlık 10 dk kod üretir, Client bu kodla eşleşir, Agent 10 sn'de bir heartbeat gönderir; Web Admin ve YBT.exe Envanter Çevrimiçi / Çevrimdışı / Henüz eşleştirilmemiş gösterir. Gerçek Docker testinde doğrulandı; SPOR-COM1'den yerel ağ denemesi bekliyor (`docker\YBT-YerelAg.ps1`). Önceki: 0.12.8 — Revizyon 69: YBT Client kurulumu Agent başlamazsa nedeni kanıtla kaydeder (`C:\ProgramData\YBT\Agent\Logs\kurulum-tanilama-*.txt`); 0.12.3 → yeni sürüm yükseltmesi bu bilgisayarda gerçek testle başarılı, SPOR-COM1 denemesi bekliyor. Önceki: 0.12.7 — Revizyon 68: Zamanı Eşitle penceresi sadeleşti — yalnızca Reader Saati ve NTP Saati büyük kutuları, Eşitle ek onay sormaz, hata ayrı pencerede, teknik ayrıntılar günlükte. Önceki: 0.12.6 — Revizyon 67: YBT dosyaları ve Client kurulum paketi kurum içi (kendinden imzalı) YBT sertifikasıyla otomatik imzalanır; teslim `C:\YBT-Client-Deploy` (`docs/CLIENT_KURULUM.md`). Windows güveni bilgi işlem biriminin sertifika dağıtımına bağlı; Smart App Control açık bilgisayarda engel beklenir (SPOR-COM1'de doğrulanmadı). Önceki: 0.12.5 — Revizyon 66: YBT Agent'ın Smart App Control engelinin nedeni belirlendi (paket imzasız; imzasız SQLite DLL'i geçici klasöre çıkarılıyordu). DLL'ler artık program klasöründe, Agent başlamazsa kurulum başarısız görünür ve engel gösterilir. Kod imzalama sertifikası YOK — SAC açık bilgisayarda engel sürer (`docs/GUVENLIK_UYUMLULUGU.md` 3a–3c). Önceki: 0.12.4 — Revizyon 65: IPICO Zamanı Eşitle hızlandırıldı ve hassaslaştırıldı (açık kontrol bağlantısı, ölçülen setdate gecikmesi, zaten hedefteyse saat değiştirilmez); bilgisayar sesli bildirimi kaldırıldı. Gerçek reader eşitleme karşılaştırması onay bekliyor. Önceki: 0.12.3 — Revizyon 64: YBT Client kurulum paketi Windows güvenliğiyle uyumlu hale getirildi (geçici klasörden program çalıştırma kaldırıldı, yük SHA-256 doğrulaması, dosya bilgileri, saha tanılama betiği, kod imzalama altyapısı + Defender taraması kalite kapısında). Kod imzalama sertifikası olmadığından paket İMZASIZ (`docs/GUVENLIK_UYUMLULUGU.md`). Önceki: 0.12.2 — Revizyon 63: Zamanı Eşitle artık reader saatini IPICO 9999 kontrol portundan doğrudan okur (getdate) ve belgelenmiş setdate komutuyla eşitleyip yeniden ölçerek doğrular; aktif yarışta reddedilir. Gerçek reader ile deneme bekliyor. Önceki: 0.12.1 — Revizyon 62: Saha bilgisayarları için yeni YBT Client (durum ekranı) ve arka planda çalışan YBT Agent Windows servisi; tek dosyalık kurulum paketi `dist\YBT-Client-Setup.exe` (yönetici ister, imzasız); kurulum masaüstüne ve Başlat menüsüne bütün kullanıcılar için **YBT Client** kısayolunu koyar ve bitince Client'ı açar. Reader bağlantısı, chip toplama, veri aktarımı ve cihaz eşleştirme henüz YOK — ekranda "Henüz geliştirilmedi". Saha kurulumu: `docs/SAHA_BILGISAYARI_KURULUMU.md`. Ana YBT.exe'nin zamanlama işlevleri değişmedi.**

![Ana ekran](docs/ekran-sonuclar.png)

## Programı çalıştırma

1. `dist` klasöründeki **YBT-0.12.3.exe** (en yeni sürüm; `YBT.exe` ile aynı dosya) dosyasına çift tıklayın. Kurulum ve internet gerekmez. Aynı klasördeki `YBT-0.12.2.exe`, `YBT-0.12.1.exe`, `YBT-0.12.0.exe`, `YBT-0.11.9.exe`, `YBT-0.11.8.exe`, `YBT-0.11.7.exe`, `YBT-0.11.6.exe`, `YBT-0.11.5.exe`, `YBT-0.11.4.exe`, `YBT-0.11.3.exe`, `YBT-0.11.2.exe`, `YBT-0.11.1.exe`, `YBT-0.11.0.exe`, `YBT-0.10.9.exe`, `YBT-0.10.8.exe`, `YBT-0.10.7.exe`, `YBT-0.10.6.exe`, `YBT-0.10.5.exe`, `YBT-0.10.4.exe`, `YBT-0.10.3.exe`, `YBT-0.10.2.exe`, `YBT-0.10.1.exe`, `YBT-0.10.0.exe`, `YBT-0.9.9.exe`, `YBT-0.9.8.exe`, `YBT-0.9.7.exe`, `YBT-0.9.6.exe`, `YBT-0.9.5.exe`, `YBT-0.9.4.exe`, `YBT-0.9.3.exe`, `YBT-0.9.2.exe`, `YBT-0.9.1.exe`, `YBT-0.9.0.exe`, `YBT-0.8.9.exe`, `YBT-0.8.8.exe`, `YBT-0.8.7.exe`, `YBT-0.8.6.exe`, `YBT-0.8.5.exe`, `YBT-0.8.4.exe`, `YBT-0.8.3.exe`, `YBT-0.8.2.exe`, `YBT-0.8.1.exe`, `TimingControlCenter.exe` ve `TimingControlCenter-0.7.9`, `-0.7.8`, `-0.7.7`, `-0.7.6`, `-0.7.5`, `-0.7.4`, `-0.7.3`, `-0.7.2`, `-0.7.1`, `-0.7.0`, `-0.6.9`, `-0.6.8`, `-0.6.7`, `-0.6.6`, `-0.6.5`, `-0.6.4`, `-0.6.3`, `-0.6.2`, `-0.6.1`, `-0.6.0`, `-0.5.1`, `-0.5.0`, `-0.4.1` ve `-0.3.0` dosyaları önceki sürümlerdir; silebilirsiniz.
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
