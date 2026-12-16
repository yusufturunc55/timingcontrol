# Reader saat eşitleme — gerçek donanım karşılaştırma testi (Revizyon 100)

Bu test YBT 0.15.9'un IP-X (IPICO Dashboard yöntemi) saat ölçümü ve eşitlemesinin gerçek reader'da eski
YBT yönteminden (metin `getdate` / `setdate`) ve IPICO Dashboard'dan daha iyi olup olmadığını ölçer.
Otomatik testler yalnızca sahte reader sunucusuyla yapıldı; **bu adımlar yapılmadan iyileşme kanıtlanmış sayılmaz.**

## Önce bilinmesi gerekenler

- Reader kontrol portu (9999) yanıtlarını O AN AÇIK BÜTÜN bağlantılara yazar. Test sırasında reader'ın 9999
  portuna **yalnızca bir program** bağlı olmalı: YBT.exe, IPICO Dashboard ve o reader'ı kullanan saha
  bilgisayarındaki YBT Client / Agent aynı anda açık OLMAMALI (Agent için: Web Admin → Uzaktan Yönetim →
  reader bağlantısını kes, ya da saha bilgisayarında YBT Agent servisini durdur).
- Aktif yarış olmamalı (resmi start verilmiş yarışta YBT saat değiştirmez).
- Bilgisayar internete (NTP) erişebilmeli; Windows saati DEĞİŞTİRİLMEZ (YBT NTP'yi yalnızca ölçer).
- Ölçüm aracı (`--ipico-izle`) reader saatini DEĞİŞTİRMEZ; yalnızca `help`, `getdate` ve `ab00000222`
  (IP-X saat okuma) gönderir. Bip sesini ölçemez — bip kulakla dinlenip forma yazılır.
- Örneklerde reader adresi `172.29.7.10`; kendi reader'ınızın adresini yazın.

## Adım 1 — Başlangıç ölçümü (eşitlemeden önce, 15 dk)

YBT.exe, Dashboard, Client / Agent kapalıyken PowerShell'de:

```powershell
Start-Process -Wait "dist\YBT-0.15.9.exe" -ArgumentList '--ipico-izle','172.29.7.10','C:\YBT-Saat-Testi\1-once','15'
```

Sonuç: `C:\YBT-Saat-Testi\1-once\saat-izleme-ozet.txt` ve `saat-izleme.csv`.
Özette iki yöntem ayrı bölümdür: `[IP-X (Dashboard)]` ve `[getdate]`. Bakılacaklar: belirsizlik (±ms),
ardışık ölçüm farkı, başarısız sorgu sayısı. Eğer `[IP-X (Dashboard)]` bölümünde bütün ölçümler başarısızsa
bu reader IP-X saat okumasını desteklemiyor demektir; YBT kendiliğinden eski yönteme döner (Adım 4'te yine sınayın).

## Adım 2 — IPICO Dashboard ile eşitleme + 60 dk izleme

1. Dashboard'u açın, reader'a bağlanın, saati eşitleyin. **Bip sesi geldi mi, kaç kez?** forma yazın.
2. Dashboard'u TAMAMEN kapatın.
3. İzleme (60 dk):

```powershell
Start-Process -Wait "dist\YBT-0.15.9.exe" -ArgumentList '--ipico-izle','172.29.7.10','C:\YBT-Saat-Testi\2-dashboard','60'
```

## Adım 3 — Reader saatini bilerek bozma (isteğe bağlı)

Karşılaştırmanın anlamlı olması için Adım 4'ten önce reader saati birkaç saniye kaymış olmalı. Bunu YBT
yapmaz; gerekiyorsa Dashboard'da reader saatini elle birkaç saniye ileri ayarlayıp Dashboard'u kapatın.
Yapılmazsa Adım 4 yine yapılır ("fark zaten küçük, saat değiştirilmedi" sonucu da geçerli bir sonuçtur).

## Adım 4 — YBT 0.15.9 ile eşitleme + 60 dk izleme

1. `dist\YBT-0.15.9.exe`'yi açın (aktif yarış yokken), reader'a bağlanın, Reader Saati → **Eşitle**.
   **Bip sesi geldi mi, kaç kez?** forma yazın. Sonuç kutusundaki fark değerini yazın.
2. Günlükte (`%LOCALAPPDATA%\YBT\kayitlar\tcc-YYYYMMDD.log`) eşitleme satırında `yöntem IP-X Get-Date / Set-Date
   (IPICO Dashboard yöntemi)` mi yoksa `getdate / setdate` mi yazdığını not edin; ayrıca
   "IP-X saat okuması … metin getdate ile tutarlı" satırını arayın.
3. YBT.exe'yi KAPATIN, sonra izleme (60 dk):

```powershell
Start-Process -Wait "dist\YBT-0.15.9.exe" -ArgumentList '--ipico-izle','172.29.7.10','C:\YBT-Saat-Testi\4-ybt','60'
```

## Adım 5 — Saha (SPOR-COM1) Client / Agent

1. SPOR-COM1'e yeni `YBT-Client-Setup-0.15.9.exe`'yi kurun (YBT.exe ve Dashboard bu reader'a bağlı değilken).
2. Reader kartı **ZAMAN EŞİT DEĞİL** ise turuncu **ZAMANI EŞİTLE**'ye basın. Bip sesi? Kart yeşil **ZAMAN EŞİT**
   oldu mu? 30 dk boyunca kart kendiliğinden kırmızıya döndü mü (kaç kez)?

## Adım 6 — Revizyon 101: geçici hata ve iki kısa bip (YBT 0.16.0)

1. Aktif / süren yarış YOKKEN, YBT.exe'de reader bağlıyken reader'ı yeniden başlatın. Veri bağlantısı geri gelir gelmez
   (yaklaşık 10–20 sn içinde) "Zamanı Eşitle"ye basın. Beklenen: "help setdate'i listelemiyor" hatası ÇIKMAZ; gerekirse
   birkaç saniye içinde kendiliğinden yeniden dener ve eşitler ya da "kalıcı bir firmware uyumsuzluğu DEĞİLDİR" der —
   o zaman 10 sn sonra yeniden basın. Günlükte "Revizyon 101: … yeniden denenecek" satırlarını not edin.
2. Reader saatini Adım 3'teki gibi ≥ 1 sn bozun, "Zamanı Eşitle"ye basın ve reader'ı DİNLEYİN:
   iki kısa bip duyuldu mu? Günlükte yöntem (IP-X / getdate) satırını not edin.
3. Fark zaten ±50 ms içindeyken "Zamanı Eşitle"ye basın: YBT saati değiştirmez (çerçeve göndermez) — bip beklenmez.
4. Aynı denemeyi YBT Client "Zamanı Eşitle" ve Web Admin → Uzaktan Yönetim saat eşitleme komutuyla tekrarlayın (bip?).
5. Reader kırmızıdan yeşile döndüğünde ve otomatik saat denetimi sırasında bip OLMAMALI.

| Deneme | Sonuç (bip var / yok, ileti) |
|---|---|
| Yeniden başlarken Eşitle (YBT.exe) | |
| Bozulmuş saat — YBT.exe | |
| ±50 ms içindeyken Eşitle | |
| YBT Client | |
| Web Admin uzaktan | |

## Adım 7 — Revizyon 102: kalıcı veri bağlantısı (YBT 0.16.1)

Her denemede günlükte (`%LOCALAPPDATA%\YBT\kayitlar\tcc-YYYYMMDD.log`) "Reader bağlantı sorunu" satırlarını sayın.

1. Reader bağlı, hiç chip okutmadan bekleyin: 5., 15., 30., 60. dakikalarda kopma sayısını yazın (beklenen 0). Sonra bir chip okutun: tabloda görünmeli.
2. Reader'ın Ethernet kablosunu çekin: yaklaşık 1 dk içinde reader SİYAH olmalı, günlükte "ağ düzeyinde … hiçbir TCP yanıtı alınamadı". Kabloyu takın: kendiliğinden bağlanmalı.
3. Chip okutulurken "Zamanı Eşitle" / otomatik saat ölçümü: veri bağlantısı kopmamalı.
4. Birden çok reader varsa birinin kablosunu çekin: diğerleri bağlı ve chip almaya devam etmeli.
5. Saha bilgisayarında (YBT Client / Agent) aynı 1–4 adımları; yarış merkeze bağlıyken ana YBT.exe'de "Tümünü Bağla" saha reader'ına ikinci bağlantı açmamalı (reader olaylarında neden yazar).

| Deneme | 0.16.1 sonucu |
|---|---|
| 5 / 15 / 30 / 60 dk chip'siz kopma sayısı | |
| Uzun bekleme sonrası ilk chip | |
| Ethernet çekildi → SİYAH süresi / yeniden bağlanma | |
| Chip okunurken saat eşitleme | |
| Bir reader koparken diğerleri | |
| Saha bilgisayarı / Agent | |

## Adım 8 — Revizyon 103: 60 dakikalık bağlantı + zaman kararlılığı tanılaması (YBT 0.16.2)

Önce YBT'de bu reader'ın bağlantısını kesin (ya da YBT'yi kapatın): kontrol portunun yanıtları bütün bağlantılara yazıldığından iki program aynı anda saat sorarsa ölçümler reddedilir. Tanılama reader'a veri yazmaz, saati DEĞİŞTİRMEZ.

```powershell
& "dist\YBT-0.16.2.exe" --reader-kararlilik <reader IP> "$env:USERPROFILE\Desktop\kararlilik" 60
```

Bittiğinde `kararlilik-ozet.txt`: veri bağlantısı kopma sayısı ve türü, en uzun chip'siz süre, reader − NTP (0 / 5 / 15 / 30 / 60. dk), karar değişimleri, Windows − NTP (ayrı), bu bilgisayarın ağ kartı olayları.

Ağ önerileri (Windows ayarı YBT tarafından değiştirilmez; bilgi işlem / kullanıcı karar verir): kopma zamanları ağ kartının "Network link is disconnected" olaylarıyla örtüşüyorsa reader–bilgisayar arasındaki kabloyu ve switch portunu değiştirip deneyin; bağlantı hızı 10 / 100 Mbps'e düşüyorsa kablo kategorisini kontrol edin; ağ kartı gelişmiş ayarlarında "Energy Efficient Ethernet" ve "Reduce Speed On Power Down" seçeneklerinin kapatılması değerlendirilebilir.

| Deneme | 0.16.2 sonucu |
|---|---|
| 60 dk kopma sayısı / türü | |
| Reader − NTP aralığı, karar değişimi | |
| Windows − NTP | |
| Ağ kartı olayları ile örtüşme | |

## Adım 11 — Revizyon 107: 60 dakikalık periyodik saat denetimi (YBT 0.16.6)

Bu adım reader'a YBT'nin her zamanki saat sorgularından (help / getdate; program başına bir kez `ab00000222`) başka bir şey göndermez, saati DEĞİŞTİRMEZ.

1. Eski YBT pencerelerini kapatın (aynı reader'a iki YBT bağlı olmasın). iPicoWiz ve IPICO Dashboard KAPALI olsun.
2. `dist\YBT-0.16.6.exe` ile yarışı açın, reader bağlansın; YBT saati 30 sn'de bir kendiliğinden ölçer.
3. En az 60 dakika açık bırakın (chip okutmak serbesttir). Saati elle eşitlemeyin.
4. Beklenen günlük (`%LOCALAPPDATA%\YBT\kayitlar\tcc-YYYYMMDD.log`):
   - "Revizyon 107: … IP-X Get-Date (ab00000222) çerçevesini yanıtlamadı; aynı bağlantıda metin getdate yanıtlandı … kalıcı kaydedildi" satırı YALNIZCA ilk açılışta, bir kez (bilgi, uyarı değil); 10 dakikada bir tekrar ETMEZ.
   - YBT'yi kapatıp yeniden açın: bu kez çerçeve hiç gönderilmez, yalnızca "IP-X Get-Date desteklenmiyor (kalıcı kayıt …)" bilgi satırı görülür. Kayıt `%LOCALAPPDATA%\YBT\reader-yetenekleri.json`.
   - Seyrek "Revizyon 107: … saat sorgusu başarısız [SORGU YANITSIZ] … Yanıt GEÇ geldi: … ms" bilgi satırı görülebilir — kaç ms sonra geldiğini not edin (yanıt bekleme süresi bu ölçümlerle değerlendirilecek).
   - "Reader saati okunamadı … [TÜR; saat farkı DEĞİL]" uyarısı YALNIZCA iki deneme üst üste başarısız olursa.
5. Bitince günlük dosyasını iletin; ben ölçüm sayısı, hata türleri ve gecikme dağılımını çıkarırım.

## Adım 12 — Revizyon 107: Zamanı Eşitle sonrası iki kısa bip (YBT 0.16.6)

Ön koşullar: aktif / süren yarış YOK (resmi start verilmemiş ya da kesinleşmiş yarış), NTP doğrulanmış, iPicoWiz / Dashboard kapalı. YBT reader'a yalnızca saat çerçevesi gönderir; ses / IO komutu GÖNDERMEZ.

1. Reader saatini ≥ 1 sn bozun (Adım 3'teki gibi) — fark ±50 ms içindeyse YBT saati değiştirmez ve bip beklenmez.
2. YBT.exe'de reader menüsünden "Zamanı Eşitle"ye basın ve reader'ı DİNLEYİN.
3. Günlükte şu satırlardan hangisinin yazıldığını not edin:
   - "Revizyon 107: … saati IPICO Dashboard Elite yöntemiyle ayarlandı (tek IP-X Set-Date, reader onayı alındı / GELMEDİ …)" → bip duyuldu mu?
   - "Revizyon 107: … IP-X Set-Date … çerçeve etkisiz; … metin setdate kullanıldı" → reader bu çerçeveyi uygulamadı (bip beklenmez).
4. Karşılaştırma için IPICO Dashboard'un Set Time düğmesiyle aynı reader'da bip duyulduğunu bir kez daha doğrulayın (YBT KAPALIYKEN).
5. Aynı denemeyi YBT Client "Zamanı Eşitle" (Agent'ın reader'ı) ile tekrarlayın.

| Deneme | Günlükteki yöntem satırı | Bip (var / yok) |
|---|---|---|
| YBT.exe Zamanı Eşitle | | |
| IPICO Dashboard Set Time (karşılaştırma) | | |
| YBT Client Zamanı Eşitle | | |

## Adım 10 — Revizyon 106: başka program uyarısı (YBT 0.16.5)

Bu adım reader'a YBT'nin her zamanki saat sorgularından (help / getdate) başka bir şey göndermez. Yarış yokken yapın.

1. YBT'de reader bağlıyken reader saatinin ölçüldüğünü görün (kartta reader saati dolu).
2. iPicoWiz'i ya da IPICO Dashboard'u açıp aynı reader'a bağlayın ve saat sorgusu yaptırın (ör. Dashboard'da saati görüntüleyin). Reader saatini AYARLAMAYIN, hafıza temizleme yapmayın.
3. Beklenen: en çok bir saat denetimi turu içinde kart metninde "başka program bağlı olabilir" (Client'ta turuncu satır), günlükte "Revizyon 106: BAŞKA PROGRAM". Işık rengi bu yüzden DEĞİŞMEZ.
4. Diğer programı kapatın; uyarı en geç 10 dk sonra kalkar.
5. Sonucu (ekran görüntüsü + `%LOCALAPPDATA%\YBT\kayitlar\tcc-YYYYMMDD.log` içindeki ilgili satırlar) iletin.

## Adım 9 — Revizyon 104: veri portu komut kanalı denemesi (YBT 0.16.3)

Bu adım reader'a TEK bir salt okunur komut YAZAR (`ab00000222`, IPICO seri protokol §7.2 Get Date). Yalnızca: aktif / yaklaşan yarış yokken; YBT'de bu reader'ın bağlantısı kesikken (ya da YBT kapalıyken); IPICO Dashboard kapalıyken.

```powershell
& "dist\YBT-0.16.3.exe" --ipico-veri-portu-dene <reader IP> "$env:USERPROFILE\Desktop\veri-portu-deneme"
```

Yaklaşık 30–45 sn sürer. Bu sırada bir chip okutun. `veri-portu-deneme.txt` dosyasındaki SONUÇ satırını ve satır listesini YBT ekibine iletin.

| Sonuç | Anlamı |
|---|---|
| Geçerli Get Date yanıtı | Denetleyici komut kanalı veri portu (IP-X ölçümü için ayrı onay ve uzun test gerekir) |
| Hata çerçevesi (kod) | Kanal veri portu, komut desteklenmiyor |
| Yanıt yok | Veri portu komut işlemiyor |
| Bağlantı koptu | Reader veri portuna yazılmasına bağlantıyı keserek tepki veriyor (yeniden bağlantı sonucu ayrıca yazılır) |

## Doldurulacak form

| Ölçüt | Dashboard (Adım 2) | YBT 0.15.9 (Adım 4) |
|---|---|---|
| Eşitleme sonrası bip (var / yok, kaç kez) | | |
| 5. dk fark (özet `5. dk`) | | |
| 15. dk fark | | |
| 30. dk fark | | |
| 60. dk fark | | |
| Sapma eğimi (ms/saat) | | |
| Ortalama belirsizlik (IP-X / getdate) | | |
| EŞİT'ten kendiliğinden çıkış sayısı | | |
| Başarısız sorgu sayısı | | |
| Günlükteki yöntem (IP-X / getdate) | — | |

Doldurulan form ile `C:\YBT-Saat-Testi` klasöründeki `saat-izleme-ozet.txt` dosyalarını geri gönderin.
Yorum: Adım 2 ile Adım 4'ün 5–60. dk farkları reader'ın kendi saat kaymasını da içerir (eğim iki adımda
benzer olmalı); karşılaştırılacak olan eşitleme ANINDAKİ fark (0.–5. dk) ve ölçüm belirsizliğidir.
