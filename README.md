# Timing Control Center

IPICO Sports Elite RFID timing reader'ları için şirket içi geliştirilen bağımsız yarış zamanlama yazılımı.

**Durum (2026-12-03): Sürüm 0.7.0 — Revizyon 13: program açılışında son açık yarış otomatik yüklenir (Tag List, StartList, mesafeler, parkur ve tüm yarış verileri her işlemde yarış dosyasına kaydedilir; ayrıca Kaydet gerekmez). Yarış dosyaları: `%LOCALAPPDATA%\TimingControlCenter\yarislar\`. 0.6.9 — Revizyon 12: sade Mesafeler paneli (yalnızca Tüm Sporcular ve mesafe kartları; üstte yalnızca Düzenle, mesafe ekleme / silme / atama Düzenle penceresinde); kartta bağlantı göstergesi (gerçek reader durumu; simülasyonda gri), geçen süre (başlamadıysa --:--:--), açılır TP satırları ve alt satırda kayıtlı / start / finish; TP sayaçları yalnızca geçerli geçişleri sayar. 0.6.8 — Revizyon 10: sol paneldeki mesafe kartları açılıp kapanır (Start / TP / Finish listesi: nokta, reader ataması, km, geçiş sayısı); kalem düğmesiyle her mesafenin parkuru düzenlenir (nokta ekle / sil / yeniden adlandır, km, sıra, tür); parkurdan çıkarılan nokta, reader ataması ve ham okumalar silinmez; sonuç hesabı değişmedi; yarış dosyası şema 8. 0.6.7 — Revizyon 09: Gun Time (finish − resmi start) ve Mat Time (finish − sporcunun start matı; eski adı Chip Time) yan yana, ardından ara geçişler; start matı okuması yoksa Mat Time boş (eski "chip = gun, *" kuralı kaldırıldı), resmi start yoksa Gun Time boş; Excel/PDF/CSV ve Canlı Geçişler'de "Mat Time"; ana tablo ve Canlı Geçişler Excel benzeri ızgara görünümünde. 0.6.6 — Revizyon 08: Tag List Veri Kontrolü TagMap.txt biçimine göre otomatik (Num = göğüs no, Tag = Chip ID); üç gösterge; tekrar okunan chip ya da veri hatası varsa onay kesinlikle verilmez, dosya düzeltilip yeniden yüklenir. 0.6.4 — veri modeli: her sporcuda parkur mesafesi (Course Distance), yarış grubu (Race Group: Genel, Elite, Wheelchair… kullanıcı tanımlı) ve yaş kategorisi ayrı alanlar; başlangıç listesinde ayrı sütunlardan eşleştirilir, eksikler tahmin edilmez; yarış dosyası şema 7. Revizyon 06 (0.6.3): mesafeler başlangıç listesindeki mesafe / yarış grubu sütunundan oluşur (mükerrer yok, mesafe kendiliğinden atanmaz); sol panelde Tüm Sporcular, mesafeler, Kayıtsız ve Mesafesi Atanmamış kartları, sayılar ve süzme; mesafe ekle/düzenle (km, parkur mesafesi / yarış grubu), toplu mesafe atama, silmede sporcu ve chip korunur. Revizyon 05: koşu listesi Tag List göğüs numaralarından ("Kayıtsız" satırlar, küçükten büyüğe), Chip ID ana tablolarda gizli, başlangıç listesi göğüs numarasıyla mevcut satırları günceller (Tag List dışı numaralar eklenmez, raporlanır), Canlı Geçişler otomatik güncellenir. Revizyon 04: Veri → İçe Aktar / Dışa Aktar donma hatası giderildi (işler arka planda, % ilerleme ve İptal ile). Revizyon 03: Tag List veri kontrolü ve koşu listesi, sporcu Excel'inin içe aktarılıp göğüs numarasıyla eşleştirilmesi, Excel/PDF sonuç dışa aktarma; bağımsız Reader Yönetimi ve Canlı Geçişler pencereleri (0.5). Yalnızca otomatik testler ve simülasyonla doğrulandı; gerçek reader, gerçek Tag List ve gerçek sporcu listesiyle henüz denenmedi.**

![Ana ekran](docs/ekran-sonuclar.png)

## Programı çalıştırma

1. `dist` klasöründeki **TimingControlCenter-0.7.0.exe** (en yeni sürüm; `TimingControlCenter.exe` ile aynı dosya) dosyasına çift tıklayın. Kurulum ve internet gerekmez. Aynı klasördeki `-0.6.9`, `-0.6.8`, `-0.6.7`, `-0.6.6`, `-0.6.5`, `-0.6.4`, `-0.6.3`, `-0.6.2`, `-0.6.1`, `-0.6.0`, `-0.5.1`, `-0.5.0`, `-0.4.1` ve `-0.3.0` dosyaları önceki sürümlerdir; silebilirsiniz.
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

**Veri → Veri klasörünü aç** (`%LOCALAPPDATA%\TimingControlCenter`):

| Yol | İçerik |
|---|---|
| `yarislar\gercek\*.tcc` | Gerçek yarış dosyaları |
| `yarislar\simulasyon\*.tcc` | Simülasyon yarış dosyaları |
| `kayitlar\tcc-YYYYAAGG.log` | Olay ve hata kayıtları (start, manuel zaman, bağlantı sorunları) |
| `disa-aktarim\` | CSV dosyaları için varsayılan klasör |
| `yedekler\` | Yarış yedekleri ve ham veri arşivleri (Ayarlar'dan değiştirilebilir) |
| `ayarlar.json` | Dil, son yarış, gizli sütunlar, varsayılan reader adresi |

Ham chip okumaları veritabanında yalnızca eklenir; değiştirilemez ve silinemez. Yarış dosyasını yedeklemek için `.tcc` dosyasını kopyalamak yeterlidir (program kapalıyken).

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

Önce 160 otomatik testi çalıştırır; hepsi geçerse EXE'yi `dist` klasörüne yazar. Program açıksa EXE kilitli olur; betik yeni sürümü `TimingControlCenter-yeni.exe` adıyla yazar.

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
