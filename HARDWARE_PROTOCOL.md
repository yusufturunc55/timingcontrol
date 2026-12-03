# HARDWARE_PROTOCOL.md — IPICO Reader Protokol Bilgisi

Son güncelleme: 2026-12-02 · Faz 1 (analiz) · Henüz gerçek cihazla hiçbir bağlantı kurulmadı.

## Güven düzeyi etiketleri

| Etiket | Anlamı |
|---|---|
| **[RESMİ]** | IPICO'nun resmi dokümanında yazıyor (aşağıdaki kaynaklar). Bizim cihazlarda henüz denenmedi. |
| **[HESAPLA DOĞRULANDI]** | Dokümandaki örnek üzerinde yeniden hesap yapılarak tutarlılığı doğrulandı (bkz. TEST_REPORT.md, T-001). |
| **[SAHADA DOĞRULANDI]** | Kendi reader cihazımızda gözlemlendi. (Şu an bu etikete sahip hiçbir madde yok.) |
| **[BİLİNMİYOR]** | Dokümanda yok ya da bizim cihaz için belirsiz. Uydurulmayacak; test edilerek öğrenilecek. |

> Kural: **[SAHADA DOĞRULANDI]** etiketi almamış hiçbir bilgi üretim kodunda "kesin" kabul edilmez.
> Aşağıdaki dokümanlar 2007–2008 tarihlidir; bizim cihazların firmware'i farklı davranabilir.

## Kaynaklar (resmi)

1. **IPICO Reader Serial Protocol v1.00** (21 Kasım 2007, 121 sayfa)
   http://supportfileshare.active.com/Support/IPICO/IPICO-Reader-Serial-Protocol-100-20071120.pdf
   Bağlantının bulunduğu sayfa: https://support.activenetwork.com/ipico/articles/en_US/Article/IPX-Serial-Protocol-Documentation-for-Developers
2. **Developer's Guide for IPICO Readers** (Elite User Manual 2.3'ten alıntı, 8 Aralık 2008, s. 39–53)
   http://supportfileshare.active.com/Support/IPICO/Developers-Guide-Manual--2-3-2.pdf
   Bağlantının bulunduğu sayfa: https://support.activenetwork.com/ipico/articles/en_US/Article/Developer-Guide-for-IPICO-Readers

Bu iki PDF'i indirip proje klasöründe `docs/vendor/` altında saklamanız önerilir (TASKS.md, görev F1-02).

## 1. Elite Reader TCP portları [RESMİ — Developer's Guide §6.3.2]

| Port | Adı | İşlevi | Yön |
|---|---|---|---|
| 9999 | Control | Metin tabanlı ayar/komut portu (Telnet ile erişilir) | PC ↔ reader |
| 10000 | Raw Streaming | Başarılı her chip okuması için bir kayıt | reader → PC |
| 10200 | FS/LS | Yalnızca First-Seen ve Last-Seen kayıtları | reader → PC |
| 10201 | XML | FS/LS verisinin XML biçimi | reader → PC |
| 21 (FTP) | Dosya erişimi | Reader içindeki kayıt dosyaları | PC ← reader |
| Webmin | Web yönetim arayüzü | Ayarlar (ör. FS/LS zaman aşımı), dosya indirme | port **[BİLİNMİYOR]** |

- Dokümandaki örnek reader IP'si `10.19.1.101`. Bizim test cihazımız `172.29.7.7`; bunun fabrika ayarı mı sonradan mı verildiği **[BİLİNMİYOR]**.
- Bu portların bizim firmware'de açık olup olmadığı **[BİLİNMİYOR]** — Faz 1 saha adımında kontrol edilecek.

## 2. Chip (tag) kaydı — "aa" kaydı [RESMİ + HESAPLA DOĞRULANDI]

Küçük harf ASCII hex, satır sonu `CR LF`. 36 karakter + CRLF = 38 bayt.

| Karakter konumu | Uzunluk | Alan | Açıklama |
|---|---|---|---|
| 0–1 | 2 | Başlık | Sabit `aa` |
| 2–3 | 2 | Reader ID | 0–255, hex |
| 4–15 | 12 | Tag ID | En anlamlı basamak önce. Sportag'lerde `058` ile başlar |
| 16–19 | 4 | I ve Q kanal sayaçları | İkişer hex karakter (bkz. aşağıdaki açık nokta) |
| 20–33 | 14 | Tarih/saat | `yymmddHHMMSS` + 2 hex karakter (saniyenin yüzde biri) |
| 34–35 | 2 | LRC | 2–33 arasındaki karakterlerin ASCII kodlarının toplamı mod 256, hex |

Örnek 1 (Serial Protocol §1.1.1): `aa400000000123450a2a01123018455927a7`
→ Reader 0x40, tag `000000012345`, I=0x0a, Q=0x2a, 2001-12-30 18:45:59.39, LRC `a7`.

Örnek 2 (Developer's Guide, Elite): `aa000580017164f0000108092711290240` + LRC `84`
→ Reader 00, tag `0580017164f0`, 2008-09-27 11:29:02.64 (son iki karakter `40` hex = 64).
LRC yeniden hesaplandı: toplam 0x684 → `84` ✔ **[HESAPLA DOĞRULANDI]**

Dikkat edilecek noktalar:

- **Yüzde bir alanı hex'tir**, ondalık değil (`27` → 39, `40` → 64, `62` → 98). Yanlış okunursa 0.3 saniyeye varan hata oluşur.
- **Yüzyıl ve saat dilimi bilgisi yoktur.** Kayıt yalnızca reader'ın kendi saatini taşır.
- **Açık nokta (16–19. karakterler):** Serial Protocol bunları "I/Q kanal sayaçları" olarak tanımlar; Elite kılavuzu aynı bölgeyi "Receiver / IRQ ID" (`01` = soldaki receiver) olarak anlatır. Hangi karakterin hangi receiver/halıyı gösterdiği **[BİLİNMİYOR]** — Faz 3'te iki halı ile test edilerek netleştirilecek.
- İkili (binary) kayıt biçimi de mevcuttur (0xaa başlıklı, 20 bayt). Elite'in TCP portlarında ASCII beklenir; ikili biçim şimdilik kapsam dışı.
- `ae` başlıklı TTO veri sayfası ve `ad` başlıklı RW sayfa kayıtları tanımlıdır; spor chip'lerinde görülmesi beklenmez ama ayrıştırıcı bilinmeyen başlıkları **silmeden ham olarak saklamalıdır**.

## 3. FS/LS kaydı (port 10200) [RESMİ]

- Aynı 36 karakterlik kayıt + sonuna `FS` (First-Seen) veya `LS` (Last-Seen) → 38 karakter.
- Bir chip için "son görülme" kararı varsayılan 5 saniyelik zaman aşımıyla verilir; Webmin'den değiştirilebilir.
- IPICO önerisi: start çizgisinde **LS**, finish ve ara noktalarda **FS** zamanı kullanılır.
- LRC'nin `FS/LS` ekini kapsayıp kapsamadığı **[BİLİNMİYOR]** (büyük olasılıkla kapsamaz; test edilecek).

## 4. Saat kaydı — "ab" kaydı [RESMİ + HESAPLA DOĞRULANDI]

Örnek: `ab010a2c0811180212153062f102a9`

Serial Protocol'deki yanıt çerçevesi yapısına göre çözüm:

| Parça | Değer | Anlamı |
|---|---|---|
| `ab` | başlık | Reader yanıt/rapor çerçevesi |
| `01` | Reader ID | |
| `0a` | Uzunluk | 10 veri baytı |
| `2c` | Komut kodu | Saat raporu. Not: 0x2c, 2007 tarihli komut tablosunda **yok** → anlamı Elite kılavuzundan |
| `081118` `02` `121530` `62` | Tarih/saat | 2008-11-18, haftanın günü 2 (Salı), 12:15:30.98 |
| `f102` | 2 bayt | Anlamı **[BİLİNMİYOR]** (Elite kılavuzu bunu LRC'nin parçası sayıyor; çerçeve yapısına göre veri) |
| `a9` | LRC | Yeniden hesaplandı: toplam 0x5a9 → `a9` ✔ |

Bu kayıtların akışta ne sıklıkla geldiği **[BİLİNMİYOR]**. Düzenli geliyorsa "bağlantı canlı mı" denetimi için kullanılabilir.

## 5. Control portu (9999) komutları [RESMİ — Developer's Guide §6.3.2.A]

| Komut | Yanıt | Sınıf | Yazılımımızdaki durumu |
|---|---|---|---|
| `help` | Komut menüsü | Salt okunur | İzinli (onayla) |
| `getdate` | `date.Wed Nov 12 16:00:00 [TZ] 2008` | Salt okunur | İzinli (onayla) |
| `setdate.yymmddHH:MM:SS` | `date.…` | **Ayar değiştirir** | Yalnızca Faz 4'te, açık kullanıcı onayıyla |
| `insert_marker.<metin>` | `marker_inserted` | Kayıt dosyalarına yazar | Faz 4'te değerlendirilecek |
| `replay_usage` | Replay söz dizimi yardımı | Salt okunur | İzinli (onayla) |
| `replay_start file.ttys0 port.13000 datetime.yymmddHHMMSS` | Seçilen porttan kayıtları yeniden akıtır | Veri değiştirmez | Faz 5'te kayıp veri kurtarma için aday |
| IPX Set-Date / IPX Get-Date | IP-X çerçevesiyle saat | — | Söz dizimi Elite kılavuzunda yok → §6'ya bakınız |
| `clear_history` | `history_cleared` | **GERİ ALINAMAZ — reader içindeki tüm kayıt geçmişini siler** | **YASAK.** Yazılımın hiçbir sürümünde gönderilmeyecek; kod düzeyinde engellenecek |

- `setdate` çözünürlüğü 1 saniyedir → bu komutla saniye altı senkronizasyon garanti edilemez (Faz 4 riski).
- Komut satır sonu karakteri (CR, LF, CRLF) **[BİLİNMİYOR]**.
- Reader'ı "okumaya başlat / durdur" şeklinde Elite düzeyinde belgelenmiş bir komut **bulunamadı [BİLİNMİYOR]**.

## 6. IP-X komut çerçevesi (alt seviye) [RESMİ — Serial Protocol §1.2, §7]

Çerçeve: `ab` + ReaderID(2) + Uzunluk(2) + Komut(2) + Veri + LRC(2) + CRLF. Reader ID `00` = yayın (broadcast).
`ac` başlığıyla gönderilirse LRC denetlenmez (terminal modu). Onay (ACK) = aynı komut kodu, sıfır veri.

Doğrulanmış örnekler (dokümandan):

- Get Date: gönder `ab00000222` → yanıt `ab000902` + `yymmdd` + `dw` + `hhmmss` + yüzde bir + config + LRC
- Set Date: `ab000701` + `yymmdd` + `dw` + `hhmmss` + LRC → ACK `ab00000121`
- Get Statistics: gönder `ab00000a51` → firmware sürümü, reader ID, konfigürasyon sözcükleri, sayaçlar

Hata kodları: `f0` hatalı uzunluk · `f1` hatalı LRC · `f2` bilinmeyen komut · `f4` desteklenmeyen komut · `f5` desteklenmeyen alt komut.

Projemiz açısından önemli komut kodları (tam liste dokümanın Tablo 8'inde, 0x01–0x81):

| Kod | İşlev | Sınıf |
|---|---|---|
| 0x02 | Get Date/Time | Salt okunur |
| 0x0a | Get Statistics (firmware sürümü, donanım kodu) | Okur, ancak **bazı sayaçları okununca sıfırlar** |
| 0x1a / 0x1b | Get IO / Get IO settings | Salt okunur |
| 0x37 | Açılış bandını (firmware sürüm metni) yazdır | Salt okunur |
| 0x01 | Set Date/Time | Ayar değiştirir |
| 0x06 | RF TX aç/kapat | Ayar değiştirir (EEPROM'a kalıcı yazılır) |
| 0x0e | Beep/Aux1 darbe seçenekleri | Ayar değiştirir |
| 0x19 / 0x1c | IO pin yapılandırması / Output 1 | Ayar değiştirir |
| 0x03, 0x04, 0x09, 0x11, 0x12, 0x18, 0x0c, 0x10, 0x40–0x43 | Konfigürasyon, reader ID, mesaj biçimi, fabrika ayarı, bootloader, bellek yazma | **YASAK** (cihazı kullanılamaz hale getirebilir) |

**Kritik belirsizlik:** Bu alt seviye çerçevelerin Elite reader'da hangi TCP portundan gönderileceği, Elite'in içindeki iki decoder'dan hangisine ulaşacağı ve Elite işletim sisteminin bunları geçirip geçirmediği **[BİLİNMİYOR]**. Bu nedenle 0x06 (RF aç/kapat) ve 0x0e (buzzer) şu an "Elite'de çalışır" olarak kabul **edilmiyor**.

## 7. Reader içindeki kayıt dosyaları [RESMİ]

Elite reader 512 MB CompactFlash kart içerir. FTP ile okunabilen dosyalar:

| Dosya | İçerik |
|---|---|
| `ttys0.log` | Receiver 1 (en soldaki) ham kayıtları |
| `ttys1.log` | Receiver 2 (en sağdaki) ham kayıtları |
| `FS_LS.log` | 10200 portunun tüm çıktısı |

Bu dosyalar, PC–reader bağlantısı koptuğunda kaçan okumaların geri kazanılması için ikinci güvenlik katmanıdır. FTP kullanıcı adı/parolası **[BİLİNMİYOR]**.

## 8. Fonksiyon → protokol karşılığı özeti

| Hedeflenen fonksiyon | Durum |
|---|---|
| Canlı chip okuması | Port 10000 [RESMİ] |
| First Seen / Last Seen | Port 10200 [RESMİ] |
| Chip ID çözümleme, LRC denetimi | Biçim belli [HESAPLA DOĞRULANDI] |
| Reader tarih/saat okuma | `getdate` [RESMİ] |
| Saat ayarlama | `setdate` [RESMİ], 1 sn çözünürlük |
| Kaçan veriyi geri alma | `replay_start` ve FTP dosyaları [RESMİ] |
| Firmware sürümü okuma | Webmin veya 0x0a/0x37; Elite'deki yolu [BİLİNMİYOR] |
| Okumayı başlat/durdur | [BİLİNMİYOR] |
| Buzzer kontrolü | [BİLİNMİYOR] (alt seviyede 0x0e var; Elite'de erişim belirsiz) |
| Halı/receiver ayrımı | Kayıtta ipucu var, eşleme [BİLİNMİYOR] |
| Reader konfigürasyonu | Webmin üzerinden; programatik yol [BİLİNMİYOR] |
| Transmitter modülü durumu | [BİLİNMİYOR] |

## 8b. Yazılımdaki karşılığı (sürüm 0.4.0, 2026-12-02)

| Konu | Yazılımda |
|---|---|
| Ham akış (10000) ve FS/LS (10200) | Okunur, çözümlenir, LRC denetlenir; akış türü reader başına seçilir |
| Reader'a komut | **Gönderilmez.** Bağlantı testi yalnız TCP bağlantısı kurup kapatır (0 bayt; testle doğrulanıyor) |
| Saat farkı | Cihaz detay ekranında "doğrulanmadı" olarak gösterilir; değer uydurulmaz |
| Başlat/durdur, buzzer, saat ayarı | Arayüzde yok / pasif |
| İlk fiziksel cihaz | Yeni gerçek yarışta isteğe bağlı: "IPICO Elite #1", 172.29.7.7:10000, Finish noktası, açıklama "2 timing halısı · harici buzzer" (kullanıcı beyanı; yazılım halı/buzzer'ı denetlemez) |
| Diğer 19 cihaz | Adresleri bilinmiyor; uydurulmadı. Kullanıcı "Reader Ekle" ile girer |
| Halı ayrımı (receiver) | Satırdaki alan saklanıyor (ham satır); eşlemesi sahada doğrulanınca gösterilecek |

## 9. Sahada doğrulanacaklar listesi

Faz 1 saha adımı (salt dinleme/okuma, her adım kullanıcı onayıyla):

1. `172.29.7.7` adresine ping ve port erişilebilirliği (9999, 10000, 10200, 10201, 21, Webmin).
2. Webmin'den firmware/işletim sistemi sürümü ve seri numarası (elle, tarayıcıdan).
3. Port 10000'e bağlanıp **hiçbir şey göndermeden** dinleme; test chip'i geçirip ham satırları kaydetme.
4. Aynısı port 10200 için (FS/LS eki ve 5 sn gecikme).
5. `ab` saat kayıtlarının gelme sıklığı.
6. İki halıdan ayrı ayrı chip geçirip 2–3 ve 16–19. karakterlerin değişimini gözleme.
