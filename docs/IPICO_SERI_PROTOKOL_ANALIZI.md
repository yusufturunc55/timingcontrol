# IPICO Reader Serial Protocol v1.00 — YBT karşılaştırması

Kaynak: *IPICO Reader Serial Protocol, Version 1.00, 21 November 2007* (121 sayfa). Belge telif haklıdır ("All rights reserved");
yerel kopya `docs\referans\IPICO-Reader-Serial-Protocol-100-20071120.pdf` (depoya girmez, `.gitignore`). Bu dosya YBT ekibinin
özeti ve kod karşılaştırmasıdır; belge metni çoğaltılmadı.

**Önemli sınır:** belge reader DENETLEYİCİSİNİN (PIC / ARM) **seri port** protokolüdür (9600 baud, 8N1). Elite reader'ın Ethernet
portlarında (10000 ham veri, 9999 kontrol) hangi komutların geçtiği belgede YOKTUR ve yalnızca gerçek cihazda doğrulanabilir.
Belge Elite reader'dan (2008 sonrası) eskidir; Elite'e özgü kayıtlar (ör. Revizyon 84 fiziksel START `ab..0a2c`) Elite Reader User
Manual 2.4'tedir.

## 1. Belgeden doğrulanan bilgiler

| Konu | Belge | YBT kodu | Sonuç |
|---|---|---|---|
| Çip kaydı (§1.1.1) | `aa` + reader ID (2) + tag ID (12) + I/Q (4) + tarih-saat yymmddhhmmss (12) + 10 ms sayacı hex (2) + LRC (2) + CR LF = 38 bayt; LRC = başlık hariç bayt 2–33'ün ASCII toplamının düşük 8 biti | `IpicoLineParser`: 36 karakter (CR LF atılmış), LRC bayt 2–33, yüzde bir saniye HEX (`HexByte(body, 32)`), `AddMilliseconds(hundredths * 10)` | Uyumlu. Belgedeki örnek satır testle doğrulanabilir; 10 ms hassasiyet korunur. |
| İsteğe bağlı TTO alanı (§1.1.1, §7.15) | LRC'den önce 3 bayt (6 hex): index, sayfa, tamper. 2005'ten beri tamper baytında bit 7 = ilk görülme, bit 6 = son görülme | Ayrıştırıcı yalnızca 36 karakter ya da sonunda `FS` / `LS` eki olan 38 karakteri tanır; TTO'lu 42 karakterlik satır "Unknown" (ham satır saklanır, sonuca girmez) | **Eksik:** TTO biçimi belgeli ve LRC ile doğrulanabilir; reader TTO'ya ayarlıysa okumalar sonuca girmez. Revizyon 104 adayı. |
| Ayırıcı bayt, başlık / sonlandırıcı değişikliği (§7.15) | Reader'ın mesaj biçimi kullanıcı tarafından değiştirilebilir (ayırıcı, başlık, CR LF yerine başka sonlandırıcı) | Standart biçim varsayılır | Ayarı DEĞİŞTİRİLMİŞ reader'da okumalar tanınmaz (ham satır korunur). Biçim sorgusu (§7.15, uzunluk `ff`) salt okunurdur ama kontrol kanalının doğrulanmasını gerektirir. |
| İkili (binary) kayıt (§1.1.2) | `0xaa` + ikili alanlar, 20 bayt; içinde 0x0a baytı geçebilir | Desteklenmez (satır bölücü LF'de böler) | Varsayılan ASCII (§1.2.2). İkili kipe alınmış reader'ı desteklemek doğrulanmamış ayrıştırıcı olur → yapılmadı. |
| TCP parçalı / birleşik paketler | (seri protokol; TCP'den söz etmez) | `LineSplitter`: durumlu tampon, LF'de böler, sondaki CR'yi atar, 512 karakter sınırı; `LineSplitterTests` | Uyumlu. |
| Komut çerçevesi (§1.2.3) | `ab` + reader ID (2) + uzunluk (2) + komut (2) + veri + LRC (2) + CR LF; LRC başlık hariç ASCII toplamı; `ac` = LRC denetimsiz terminal kipi | `IpicoControlProtocol` + `Lrc.Compute`; `IpicoControlClient.WriteAsync` her komuta `\r\n` ekler; `ac` kullanılmaz | Uyumlu. `ab00000222`: `0`+`0`+`0`+`0`+`0`+`2` = 0x122 → LRC `22` ✔; Set-Date onayı `ab00000121` ✔. |
| Hata yanıtları (§1.2.4, Tablo 9) | `ab00 00 f0…f5 LRC`: f1 LRC hatası, f2 bilinmeyen komut, f4 / f5 desteklenmeyen | Yalnızca beklenen yanıt tanınır | Hata kodu yanıtı gelirse "desteklenmiyor" olarak ayrıca raporlanabilir (adayı). |
| Get Date (§7.2) | `ab00000222` → `ab 00 09 02 yymmdd gg hhmmss + saniyenin yüzde biri + config + LRC` | `IpxGetDateFrame`, `TryParseIpxDate` (LRC, uzunluk, gün tutarlılığı) | Çerçeve belgeyle bayt bayt aynı. |
| Set Date (§7.1) | `ab0007 01 yymmdd gg hhmmss LRC`, gün Pazartesi = 1; çözünürlük 1 sn; onay `ab00000121` | `IpxSetDateFrame` (Pazar 00), `IsIpxSetDateAck` | Uyumlu; 1 sn çözünürlük nedeniyle saniye sınırına zamanlama (Revizyon 65 / 100) gerekli. |
| Get Statistics (§7.10) | `ab0000 0a 51`; yanıt FW sürümü, reader ID, yapılandırma, donanım kodu… **CRC / açılış / etkinlik sayaçları OKUNUNCA SIFIRLANIR** | Gönderilmez | Salt okunur DEĞİL (sayaç sıfırlar). Firmware tespiti için yararlı ama kullanıcı onayı gerekir. |
| Aux çıkışı (§7.7, 0x07) | Çıkışı aç / kapat; **ayar kalıcı belleğe yazılır** | Gönderilmez | Kalıcı ayar değiştirir → YASAK (kullanıcı kuralı). |
| Aux 1 darbe seçenekleri (§7.13, 0x0e) | Çip görülünce / gönderilince darbe; yapılandırma kelimesi 2'ye yazılır (2006 sonrası darbe genişliği de kalıcı) | Gönderilmez | Kalıcı + çip okumasına bağlı; komutla "iki kısa bip" YOK. |
| Set Output 1 (§7.26, 0x1c) | Output 1 düzeyini ayarlar; kalıcılık belirtilmemiş; varsayılan Output 1 = RF taşıyıcı durumu (host denetimi için IO yapılandırması değişmeli) | Gönderilmez | Elite'te bip çıkışı olduğu doğrulanmadı; IO yapılandırması değiştirmeden çalışmaz → kullanılmaz. |
| Get IO (§7.24, 0x1a) / Get IO settings (§7.25, 0x1b) | Bit 0 = Input 1; IO yapılandırmasında P1 bit 4 / 5 açıksa Input 1 değişiminde reader KENDİLİĞİNDEN aynı biçimde mesaj gönderir | Revizyon 84 fiziksel START = Elite Date-Time kaydı `ab..0a2c` (Elite manual 2.4) | İki ayrı mekanizma. `0x1a` kendiliğinden mesajı ancak IO yapılandırması (0x19, kalıcı) ayarlıysa gelir → ayar değiştirilmez; yalnızca gelirse TANINMASI (salt okunur) Revizyon 104 adayı. |
| Çevrimdışı bellek (§1.2.7) | "Standart reader'da çevrimdışı durum için ek bellek yok" | Kopmada kurtarma iddiası yok (Revizyon 102) | Uyumlu: geçmiş okumaların reader'dan kurtarılacağı GARANTİ EDİLMEZ (Elite'in kendi kayıt dosyaları ayrı konu, doğrulanmadı). |

## 2. `ab00000222` neden yanıt almıyor? (gerçek kayıtlar)

- **Çerçeve doğru:** başlık `ab`, reader ID `00` (yayın — her reader kabul eder, §1.2.1), uzunluk `00`, komut `02`, LRC `22`, sonlandırıcı CR LF (`IpicoControlClient.WriteAsync`). Belgeye göre biçim hatası yok; hata olsaydı reader `f1` / `f2` hata çerçevesi dönerdi.
- **Gerçek günlük (`tcc-20261215.log`, `tcc-20261216.log`):** Finish R01 (9999) bu çerçeveye 23+ denemenin HİÇBİRİNDE 1 sn içinde yanıt vermedi; hata çerçevesi de gelmedi. Aynı bağlantıda metin `getdate` her seferinde yanıtlandı (15.12'de 1329 başarılı ölçüm).
- **Sonuç (kanıtla):** bu reader'ın 9999 portu, seri protokolün `ab` çerçevelerini işleyen denetleyici kanalı DEĞİL, metin komut sunucusudur (`help`, `getdate`, `setdate.…`; "Sorry, perl server down" yanıtı bu sunucuya aittir). Seri protokolün 9999'da çalıştığı varsayılamaz.
- **Doğrulanmamış olasılık:** Revizyon 100 incelemesine göre IPICO Dashboard IP-X çerçevelerini reader tipine göre ya 9999'a ya da VERİ portuna gönderiyor; çip kayıtlarının (`aa…`, denetleyicinin seri çıktısı) 10000'den gelmesi, denetleyici komut kanalının da 10000 olabileceğini düşündürüyor. Bu DOĞRULANMADI. Doğrulamak, reader'ın veri portuna bayt yazmayı gerektirir; Revizyon 102 standardı bunu yasaklar → yalnızca kullanıcı onayıyla, yarış yokken, YBT reader'a bağlı değilken, tek salt okunur komutla (`ab00000222`) yapılabilir.
- **Revizyon 103:** yanıtsız IP-X artık üst üste 2 denemeden sonra o reader'a gönderilmez (`ReaderClockService.IpxMaxUnanswered`); metin `getdate` / `setdate` sürer.

## 3. Reader'dan iki kısa bip

Belgede komutla tetiklenen, kalıcı ayar değiştirmeyen bir bip / buzzer komutu YOK: Aux çıkışı (0x07) ve darbe seçenekleri (0x0e) kalıcı yapılandırmaya yazar, darbe çip okumasına bağlıdır; Output 1 (0x1c) IO yapılandırması değiştirilmeden host denetiminde değildir. Revizyon 100 / 101 bulgusu değişmedi: Dashboard ayrı ses komutu göndermez; bip, reader'ın saat ayarına kendi tepkisi olabilir — **gerçek reader'da doğrulanmadı.** YBT ses komutu göndermez, bilgisayardan ses çalmaz.

## 4. Fiziksel START düğmesi

- Elite: Revizyon 84 — reader düğmeye basılınca `ab..0a2c` zaman damgası kaydı gönderir (Elite manual 2.4); tek yol `StartTargets`, aynı basış 3 sn içinde tek, yalnızca hazır (seçili) mesafeler, her mesafenin Gun Start'ı bağımsız (Revizyon 103 çok mesafeli grup düzeltmesi dahil).
- Seri protokol: Input 1 değişiminde kendiliğinden `Get IO` (0x1a) mesajı yalnızca IO yapılandırması bunu açmışsa gelir; yapılandırma kalıcıdır, YBT değiştirmez. Gerçek reader'da hangi mesajın geldiği doğrulanmadı.

## 5. Gerçek cihazda doğrulama planı (kullanıcı onayıyla)

1. 60 dk / 4 saat salt okunur kararlılık: `YBT.exe --reader-kararlilik <ip> <klasör> 240` (Revizyon 103; veri portuna yazmaz, kontrol portunda yalnızca help / getdate).
2. Denetleyici komut kanalının tespiti (YAZMA İÇERİR, kullanıcı onayladı — Revizyon 104): `YBT.exe --ipico-veri-portu-dene <ip> <klasör>`; yarış yokken, YBT / Dashboard bağlı değilken veri portuna tek `ab00000222` + CR LF; yanıt (`ab0009 02…`) / hata çerçevesi / sessizlik / kopma ve chip akışı kaydedilir (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 9).
3. Fiziksel START düğmesine basılırken veri ve kontrol portlarının salt dinlenmesi; gelen kaydın (`ab..0a2c` ya da `ab..011a`) ham hâli kaydedilir.
