# DESIGN_SYSTEM.md — Timing Control Center Tasarım Sistemi

Son güncelleme: 2026-12-02 · Uygulama sürümü 0.4.0

Bu belge, kullanıcının onayladığı ana arayüz tasarımını (renk paleti, yerleşim, bileşenler) kayıt altına alır. Bundan sonraki tüm ekranlar bu kurallara uyar.

> **Not:** Kullanıcının "onaylanmış ana arayüz tasarımı" olarak gönderdiği referans görsel bu oturuma ulaşmadı (yalnızca metin geldi). Aşağıdaki sistem, kullanıcının yazılı tarifine (renk kodları, bölümler, sütunlar, durum renkleri) birebir dayanır. Görsel gelince oranlar ona göre ayarlanacak (TASKS.md, F2d-01).

## 1. Kimlik

| Öğe | Değer |
|---|---|
| Program adı | Timing Control Center |
| Alt başlık | Yarış Zamanlama ve Sonuç Yönetimi |
| Karakter | Profesyonel Windows masaüstü; endüstriyel, operasyon odaklı; yüksek veri yoğunluğu |
| Yazı tipi | Segoe UI Variable Text → Segoe UI (yedek). Sayılar, zamanlar, chip numaraları: Consolas |
| İkonlar | Segoe MDL2 Assets (Windows'la gelen çizgisel ikonlar; ek dosya gerekmez) |
| Köşe yarıçapı | 4 px (kartlar, düğmeler, giriş alanları); süzgeç "hap"ları 11 px |
| Kenarlık | 1 px `#363D46` |
| Animasyon | Yok (yalnız üzerine gelme/basılma renk değişimi) |

## 2. Renk paleti

Kaynak: kullanıcı tarafından verilen başlangıç paleti. Kodda tek yer: `src/Timing.Desktop/Theme.cs`.

| Anahtar (XAML kaynağı) | Koyu tema | Açık tema | Kullanım |
|---|---|---|---|
| `BgBrush` | `#12161C` | `#ECEEF2` | Ana arka plan |
| `PanelBrush` | `#1C2128` | `#FFFFFF` | Paneller, başlık, menü, durum çubuğu |
| `Panel2Brush` | `#252B33` | `#E4E7EC` | İkincil panel, kartlar, tablo başlığı |
| `RowAltBrush` | `#20262D` | `#F5F6F8` | Tablo almaşık satır |
| `BorderBrush` | `#363D46` | `#C5CAD3` | Kenarlıklar, ayırıcılar |
| `TextBrush` | `#F1F3F5` | `#1B1D21` | Ana metin |
| `MutedBrush` | `#9CA3AF` | `#5B6370` | İkincil metin, etiketler, WAITING |
| `AccentBrush` | `#FF9800` | `#D9730D` | Ana vurgu: başlık, aktif menü, birincil düğme, finish sayıları, DSQ |
| `SelectedBrush` | `#E88A00` | `#C76A00` | Seçili kart kenarlığı |
| `AccentDimBrush` | `#3D2C0E` | `#FBE0C2` | Vurgu zemini (aktif menü, basılı düğme) |
| `SelectionBrush` | `#3D2C0E` | `#FBE0C2` | Tablo seçili satır |
| `GreenBrush` | `#22C55E` | `#1A7F37` | Aktif / ONLINE, FINISHED, veritabanı TAMAM |
| `RedBrush` | `#EF4444` | `#CF222E` | Hata / OFFLINE hata, DNF, bilinmeyen chip rozeti |
| `InfoBrush` | `#3B82F6` | `#1D5FD1` | Bilgilendirme, DNS, yeniden bağlanma uyarısı |
| `AmberBrush` | `#F59E0B` | `#B7791F` | Uyarı, RUNNING, simülasyon bandı |
| `InputBrush` | `#0E1116` | `#FFFFFF` | Giriş alanları, liste zeminleri |

Renk körlüğüne uygun seçenek (Ayarlar → Görüntü): ONLINE mavi (`InfoBrush`), hata turuncu (`AccentBrush`).

### Durum etiketleri (sporcu tablosu)

| Etiket | Renk | Anlamı |
|---|---|---|
| FINISHED | Yeşil | Tur sayısı kadar finish geçişi var |
| RUNNING | Sarı (uyarı rengi) | Start ya da ara nokta geçişi var, finish yok |
| WAITING | Gri | Henüz geçiş yok |
| DNS | Mavi | Elle: start almadı |
| DNF | Kırmızı | Elle: yarışı bırakmadı |
| DSQ | Turuncu | Elle: diskalifiye |

Etiketler iki dilde de aynı kısa kodlardır. Hücrede ince renkli çerçeve + aynı renkte metin olarak gösterilir (dolgu yok; yoğun tabloda göz yormaz).

## 3. Yerleşim

```
┌───────────────────────────────────────────────────────────────────────────────────────┐
│ BAŞLIK: [logo] TIMING CONTROL CENTER / alt başlık │ yarış adı / GERÇEK|SİMÜLASYON │ saat │
├───────────────────────────────────────────────────────────────────────────────────────┤
│ ÜST OPERASYON MENÜSÜ: Reader Ekle · Yeni Yarış · Yarış Aç · Yenile │ Veri · Manuel Zaman │
│ · Manuel Start │ Web Servisleri · Bilinmeyen Chip (rozet) · Ayarlar           Sağ Panel │
├───────────────────────────────────────────────────────────────────────────────────────┤
│ (yalnız simülasyonda) SİMÜLASYON bandı — turuncu                                         │
├────┬────────────┬──────────────────────────────────────────────┬──────────────────────┤
│NAV │ YARIŞ      │ SEKMELER: Canlı Geçişler · Sonuçlar · Sporcu │ SİSTEM DURUMU        │
│ ▣  │ PANELİ     │ Detayı · Ham Chip Verileri · Log Kayıtları   │ READER YÖNETİMİ      │
│ ▣  │ (kartlar)  │                                              │ SON CHIP GEÇİŞLERİ   │
│ …  │            │ Sporcu tablosu (en geniş alan)               │ SİSTEM UYARILARI     │
│    │ genel ist. │                                              │ (gizlenebilir)       │
├────┴────────────┴──────────────────────────────────────────────┴──────────────────────┤
│ DURUM ÇUBUĞU: mod · veritabanı · sporcu · eşleşmiş chip · ham · işlenen · sonuç · reader │
│ · son kayıt · tarih/saat                                                               │
└───────────────────────────────────────────────────────────────────────────────────────┘
```

| Bölge | Varsayılan genişlik | Davranış |
|---|---|---|
| Sol navigasyon | 176 px (geniş) / 52 px (dar) | ☰ ile daraltılır; tercih saklanır |
| Yarış paneli | 262 px | Sürüklenerek 170–600 px; saklanır |
| Merkez | kalan alan (en az 320 px) | — |
| Sağ panel | 400 px | Sürüklenerek 220–800 px; "Sağ Panel" ile gizlenir; saklanır |
| Tablo satırı | 24 px | Ayarlar'dan 18–40 px |
| Arayüz ölçeği | %100 | Ayarlar'dan %80–150 |

## 4. Bileşenler (stiller: `src/Timing.Desktop/Styles.xaml`)

| Bileşen | Stil anahtarı | Kural |
|---|---|---|
| Üst menü düğmesi | `ToolButton` | Turuncu çizgisel ikon üstte, metin altta; üzerine gelince ikincil panel zemini |
| Birincil düğme | `PrimaryButton` | Turuncu dolgu, koyu metin (Kaydet, Tamam) |
| Normal / küçük düğme | (varsayılan) / `MiniButton` | İkincil panel zemini, ince kenarlık; üzerine gelince turuncu kenarlık |
| Navigasyon öğesi | `NavItem` | Seçili: soldaki 3 px turuncu çubuk + vurgu zemini + turuncu metin |
| Kart (yarış, reader) | `CardItem` | İkincil panel zemini; seçili: `SelectedBrush` kenarlık |
| Süzgeç hapı | `ChipItem` | Yuvarlak; seçili: turuncu dolgu |
| Sekme | `TabItem` | Seçili: 2 px turuncu alt çizgi |
| Tablo | `DataGrid` | Kompakt; satır ve sütun sanallaştırma açık; almaşık satır; sütun sıralama ok işareti turuncu |
| Sağ tık menüsü | `ContextMenu` / `MenuItem` | Koyu; işaretli öğede turuncu ✓ |
| Bölüm başlığı | `SectionTitle` | 10.5 pt, kalın, ikincil metin, BÜYÜK HARF |
| Form penceresi | `FormDialog` (kod) | Panel zemini; Kaydet/Tamam turuncu; hata metni kırmızı |

## 5. İçerik kuralları

- **Geliştirilmemiş işlev çalışıyormuş gibi gösterilmez.** Ya pasif ve "geliştirme aşamasında" etiketli gösterilir (Ayarlar), ya da tıklanınca açıkça "henüz geliştirilmedi" denir (Web Servisleri, Raporlar içindeki PDF), ya da hiç gösterilmez (reader komutları).
- **Simülasyon her zaman belli olur:** turuncu bant, başlıkta "SİMÜLASYON", durum çubuğunda "SİMÜLASYON MODU", reader'larda "sanal".
- **Kritik işlemler onay ister:** start verme/kaldırma, start üzerine yazma, reader bağlantısını kesme (gerçek yarış), tümünü kesme, toplu durum değiştirme, silme.
- **Zamanlar** ekran için Ayarlar → Zaman Biçimi'ne göre yazılır; dışa aktarmada her zaman tam çözünürlük.
- **Renk tek başına anlam taşımaz:** durumlar renkle birlikte metinle de yazılır (ONLINE/OFFLINE, FINISHED/DNF…).

## 6. Yeni ekran eklerken

1. Renk için yalnızca yukarıdaki anahtarları kullan (`{StaticResource ...}` ya da `Theme.Brush("...")`); sabit renk kodu yazma.
2. Metinleri `Loc.cs`'e iki dilli ekle (`{l:T Anahtar}`).
3. Büyük listelerde `DataGrid` ya da sanallaştırılmış `ListBox` kullan.
4. İş kuralını pencereye yazma: `Timing.App` / `Timing.Racing` katmanına ekle, pencere yalnızca çağırsın.
