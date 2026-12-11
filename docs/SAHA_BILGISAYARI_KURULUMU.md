# Saha Bilgisayarı Kurulumu — YBT Client ve YBT Agent (Revizyon 62, 0.12.0)

Bu belge YBT Client ve YBT Agent servisinin bir saha (yarış noktası) bilgisayarına nasıl kurulacağını, servisin nasıl yönetileceğini ve
geliştirme ortamında yerel ağ testinin nasıl yapılacağını anlatır.

> **Revizyon 71 (0.13.0):** Client tek ekrandır; menü ve Ayarlar kaldırıldı ("Cihazı Eşleştir" yalnızca eşleştirilmemiş bilgisayarda görünür — Revizyon 72). Saha personelinin tek işlemi, gerektiğinde
> görünen **ZAMANI EŞİTLE** düğmesidir. Yarış, kontrol noktası, bilgisayar ve reader ataması Web Admin'den yapılır ve Client'a kendiliğinden
> gelir. Aşağıda "Ayarlar → …" geçen eski adımlar artık geçerli değildir (bkz. bölüm 8b).

## 1. Teslim dosyaları

| Dosya | Ne işe yarar |
|---|---|
| `dist\YBT-Client-Setup.exe` (ve `dist\YBT-Client-Setup-<sürüm>.exe`) | Kurulum / yükseltme / kaldırma paketi. Tek dosya; içinde Client ve Agent var. USB bellekten çalıştırılabilir. |
| `dist\YBT-Client-Setup.exe.sha256` | Paketin SHA-256 özeti (kopyalamada bozulmadığını doğrulamak için). |
| `dist\YBT.Client.exe`, `dist\YBT.Agent.exe` | Kurulumun içindekiyle aynı programlar (inceleme / test için; saha kurulumunda yalnızca Setup kullanılır). |
| `dist\saha-guvenlik-tanilama.ps1` | (Revizyon 64) Kurulum Windows güvenliği tarafından engellenirse saha bilgisayarında SALT OKUNUR çalıştırılır; engelleyen bileşeni ve nedeni Windows kayıtlarından rapora yazar. Ayrıntı: `docs\GUVENLIK_UYUMLULUGU.md`. |

Paket **dijital olarak imzalanmamıştır** (kod imzalama sertifikası yok). Windows SmartScreen "Windows bilgisayarınızı korudu / bilinmeyen
yayımcı" uyarısı verebilir: "Ek bilgi → Yine de çalıştır" yalnızca dosya YBT ekibinden geldiyse, özeti teslim notuyla aynıysa ve bilgi işlem
politikası izin veriyorsa seçilir. **Smart App Control** açık bilgisayarda imzasız paket engellenir ve bu engel geçilemez; Smart App Control,
Defender, SmartScreen KAPATILMAZ, istisna eklenmez — kalıcı çözüm güvenilir sertifikayla imzalı paket (`docs\GUVENLIK_UYUMLULUGU.md`):

```powershell
Get-FileHash .\YBT-Client-Setup.exe -Algorithm SHA256
```

Saha bilgisayarına .NET kurulmasına gerek yoktur (paket kendi çalışma zamanını içerir; Windows 10 / 11 x64).

## 2. Kurulum (ilk kez)

1. `YBT-Client-Setup.exe` dosyasını bilgisayara (ya da USB belleğe) kopyalayın, çift tıklayın.
2. Windows izin penceresinde **Evet** deyin (kurulum yönetici yetkisi ister).
3. Kurulum penceresi açılır ve soru sormadan ilerler (Revizyon 67: CMD / konsol penceresi ve E/H sorusu yok; yetki onayı yalnızca
   Windows izin penceresidir). Bitince "Kurulum tamamlandı" yazar — **Kapat**. Hata olursa neden pencerede kalır. Kurulum:
   - programı `C:\Program Files\YBT Client` klasörüne kopyalar (kullanıcılar bu klasörü değiştiremez),
   - **YBTAgent** Windows servisini kurar ("YBT Agent - Yarış Veri Aktarım Servisi"; otomatik başlar, oturum açmadan çalışır,
     en düşük yetkili `NT AUTHORITY\LocalService` hesabı, hata ile kapanırsa Windows 5 sn / 30 sn / 60 sn sonra yeniden başlatır),
   - veri klasörünü `C:\ProgramData\YBT\Agent` (Config, Data, Logs, Backups) oluşturur ve izinlerini ayarlar (yalnızca SYSTEM,
     Yöneticiler ve YBTAgent servisi yazabilir),
   - servisi başlatır ve Agent'ın yanıt verdiğini (sürüm) doğrular,
   - **bütün Windows kullanıcıları** için kısayollar oluşturur: masaüstünde ve Başlat menüsünde **YBT Client** (özgün YBT logosuyla;
     çift tıklayınca doğrudan YBT Client arayüzü açılır) ve oturum açılışında bildirim alanı. Güncellemede / tekrar kurulumda var olan
     kısayol korunur, mükerrer kısayol oluşmaz (aynı programa giden kopyalar temizlenir); kaldırmada hepsi silinir,
   - "Uygulamalar ve özellikler" listesine **YBT Client** kaydını ekler,
   - kurulum bitince **YBT Client arayüzünü kendiliğinden açar** (yönetici olarak değil, oturumdaki kullanıcı olarak); ilk kurulumda
     **ilk kurulum sihirbazı** da açılır. Client penceresi kapatılsa bile YBT Agent servisi arka planda çalışmaya devam eder.
   - Saha personeli programı her zaman masaüstündeki **YBT Client** simgesine çift tıklayarak açar; kurulum klasörüne girmek,
     PowerShell kullanmak ya da Windows servislerini yönetmek gerekmez. Client açılışta soru sormaz: Agent'a kendiliğinden bağlanır,
     Agent servisi durmuşsa kendi yetkisiyle başlatmayı dener (izin penceresi açmaz; başlatamazsa durumu gösterir, Ayarlar → Başlat
     yönetici izni ister), kayıtlı merkezi sunucuyu hemen denetler; bağlantı olmasa da açılır ve durumu gösterir. İlk kurulum
     sihirbazı yalnızca Agent'ta kurulum tamamlanmamışsa açılır (Revizyon 67).
4. Sihirbaz (4 adım):
   1. **Bilgisayar bilgileri** — Windows adı ve IP adresleri otomatik gösterilir. YBT bilgisayar adını DEĞİŞTİRMEZ, sabit IP istemez.
   2. **Merkezi sunucu** — sunucu adresini girin, **Bağlantıyı Sına** ile gerçek sağlık denetimi yapın (`/health/ready`).
      Üretimde `https://` zorunludur. Yerel geliştirme sunucusu için "Yerel geliştirme ortamı (HTTP)" kutusunu işaretleyin
      (yalnızca yerel ağ adresleri: 127.0.0.1, 10.x, 172.16–31.x, 192.168.x, noktasız bilgisayar adı). Adres olmadan da devam edilebilir.
   3. **Cihaz eşleştirme** — kod alanı yalnızca hazırlıktır; bu sürümde eşleştirme YAPILMAZ, bilgisayar "Eşleştirilmedi" görünür.
   4. **Kurulum özeti** — Agent'tan okunan gerçek durum. **Kurulumu Tamamla**.

Kurulum günlüğü: `C:\ProgramData\YBT\Agent\Logs\kurulum-YYYYMMDD.log`.

## 3. Yükseltme

Yeni `YBT-Client-Setup.exe` aynı şekilde çalıştırılır ("Kurulu sürüm X → Y yükseltilecek"). Servis durdurulur, açık YBT Client
kapatılır, eski program dosyaları geçici olarak `.eski` adıyla saklanır (kopyalama başarısız olursa geri konur), servis yeniden başlatılıp
doğrulanır. **Agent ID, ayarlar (sunucu adresi), yerel veritabanı ve günlükler korunur.**

## 4. Kaldırma

"Ayarlar → Uygulamalar → YBT Client → Kaldır" ya da `YBT-Client-Setup.exe --uninstall`. Servis durdurulup silinir, program dosyaları,
kısayollar ve kayıt silinir. **Veriler varsayılan olarak KORUNUR** (`C:\ProgramData\YBT\Agent`): yeniden kurulumda aynı Agent ID kullanılır.
Verileri de silmek gerekiyorsa (yalnızca bilgisayar yarış dışına çıkarılırken) yönetici olarak bu klasörü elle silin.

## 5. Servis yönetimi

| İşlem | Yol |
|---|---|
| Durum | `Get-Service YBTAgent` |
| Başlat / Durdur / Yeniden Başlat | Yönetici PowerShell'de aşağıdaki komut |
| Günlük | `C:\ProgramData\YBT\Agent\Logs\agent-YYYYMMDD.log` |

```powershell
Restart-Service YBTAgent
```

- YBT Client'ı kapatmak (bildirim alanı → Çıkış) Agent'ı DURDURMAZ. Pencereyi kapatmak Client'ı bildirim alanına küçültür.
- Agent bilgisayar başına tek örnektir (ikinci örnek başlamaz).
- Sunucu adresi değiştirmek yönetici yetkisi ister: Client Windows izni sorar (yönetici parolası Client'ta saklanmaz / sorulmaz).

## 6. Agent ID

- Kurulumda değil, servis İLK çalıştığında rastgele üretilir (`Config\agent-id.json`); IP adresinden, bilgisayar adından ve MAC
  adresinden bağımsızdır; yeniden başlatma, yükseltme, kaldırıp yeniden kurma sonrasında değişmez.
- Kurulum paketi kimlik taşımaz: aynı paketle kurulan iki bilgisayarın kimliği farklıdır.
- Kimlik dosyasında bilgisayarın Windows kimliğinin (MachineGuid) yalnızca özeti tutulur; dosya başka bilgisayara (disk kopyası /
  klon) taşınırsa Client'ta kırmızı "Klonlanmış bilgisayar şüphesi" uyarısı çıkar; kimlik kendiliğinden değiştirilmez (ileride sunucu
  tarafında çözülecek).
- YBT.exe Ayarlar'daki "YBT.exe kurulum kimliği" ayrı bir değerdir (YBT.exe ayarlarına ait); cihazın Agent ID'si DEĞİLDİR.

## 7. Güvenlik özeti

- Gelen bağlantı portu AÇILMAZ, güvenlik duvarı ayarı DEĞİŞTİRİLMEZ. Agent yalnızca dışarıya (sunucuya) bağlanır.
- Client ↔ Agent iletişimi yalnızca yerel named pipe (`\\.\pipe\YBT.Agent.v1`); ağdan erişim reddedilir; ayar değiştirme yalnızca
  yükseltilmiş yönetici (UAC) ile.
- Parola, API anahtarı ya da cihaz anahtarı kaynakta, EXE'de, ayar dosyasında, günlükte yok. Cihaz anahtarı altyapısı (R63 için)
  makineye özel DPAPI ile şifreli `Config\secrets\device-key.bin` (Revizyon 70 eşleştirmesiyle oluşur; sunucuda yalnızca özeti).
- HTTP yalnızca açıkça işaretlenen yerel geliştirme ortamında; internet adresinde reddedilir.

## 8. Cihaz eşleştirme (Revizyon 70)

1. **Web Admin → Bilgisayarlar** → ilgili bilgisayar satırında **Eşleştir** → ekrandaki `XXXX-XXXX` kodu kopyalanır.
   Kod tek kullanımlıktır, 10 dakika geçerlidir ve YALNIZCA o bilgisayar kaydı için geçerlidir.
2. Saha bilgisayarında **YBT Client** → ilk kurulum sihirbazında "Güvenli cihaz eşleştirme" adımı (sonradan: ana ekrandaki turuncu **Cihazı Eşleştir** düğmesi)
   → kod girilir → **Eşleştir** → Windows yönetici onayı (UAC).
3. Başarıda Client "Eşleştirildi" ve merkezi bilgisayar adını gösterir; Web Admin'de satır yeşil **Çevrimiçi** olur (heartbeat 10 sn).
   Saha bilgisayarı kapanırsa / ağ koparsa 30 sn sonra kırmızı **Çevrimdışı**; geri gelince kod istemeden yeniden Çevrimiçi.
4. Bilgisayarın IP'si değişse de eşleştirme bozulmaz (kimlik IP'ye bağlı değil). Yeniden başlatma ve Client güncellemesi kod istemez.
5. **Eşleştirmeyi Kaldır** (Web Admin) cihaz anahtarını iptal eder; Client "Eşleştirme kaldırıldı" gösterir, yeniden eşleştirmek için yeni kod gerekir.
6. Merkezden atanan reader'lar Client'ta kart olarak görünür; Agent kendiliğinden bağlanır ve saatlerini denetler (Revizyon 71). Reader ekleme / atama yalnızca Web Admin'de.
7. Hatalı kod denemeleri sınırlıdır (çok sayıda hatalı denemeden sonra 15 dk beklenir). Kod ve cihaz anahtarı günlüğe yazılmaz.

## 8b. Saha ekranı ve merkezi yarış (Revizyon 71)

1. Ana makinede YBT.exe → **Envanter** → **Yarışı Merkezi Sunucuya Aktar**. Bunun için Web Admin → Ayarlar'da "Okuma + yarış aktarma" yetkili
   bir anahtar oluşturulup YBT.exe → Ayarlar → Merkezi Sunucu'ya girilir. Aktarım tek başına hiçbir saha bilgisayarını etkilemez.
2. **Web Admin → Yarışlar:** kontrol noktalarına bilgisayar atanır, yarış **etkinleştirilir**. Client birkaç saniyede yarış adını, mesafeleri ve
   kontrol noktasını gösterir. Yarış sürerken görev / atama değiştirilemez.
3. Reader renkleri (bütün YBT ekranlarında aynı): **SİYAH** bağlı değil · **KIRMIZI** bağlı ama saati eşit değil / doğrulanmadı · **YEŞİL** bağlı ve
   saati doğrulanmış. Kırmızıda **ZAMANI EŞİTLE** görünür; yarış sürerken ya da yarış durumu bilinmiyorken görünmez.
4. Sunucu kesilirse Client son doğrulanmış görevle çalışmayı, okumaları bu bilgisayara kaydetmeyi sürdürür.
5. AKTARILAN / BEKLEYEN kutularında "—" yazar: okumaların sunucuya aktarımı henüz geliştirilmedi.

## 8a. Geliştirme: Docker sunucusuyla yerel ağ testi (internete açmadan)

Docker sunucusu (`ybt-dev` 127.0.0.1:8088, `ybt-test` 127.0.0.1:8089) varsayılan olarak yalnızca geliştirme bilgisayarından erişilebilir.
Ayrı bir saha bilgisayarından (ör. SPOR-COM1) test için — **kullanıcı kararıyla**:

```powershell
powershell -ExecutionPolicy Bypass -File .\docker\YBT-YerelAg.ps1 -Ortam Gelistirme
```
(durum + bu bilgisayarın özel IPv4 adresleri ve ağ profilleri)

```powershell
powershell -ExecutionPolicy Bypass -File .\docker\YBT-YerelAg.ps1 -Ortam Gelistirme -Ac -Ip <bu-bilgisayarin-yerel-IP> -SahaIp <saha-bilgisayari-IP>
```

- 127.0.0.1 yayını korunur; YALNIZCA verilen yerel IP eklenir (0.0.0.0 ve genel IP reddedilir). PostgreSQL / YBT.Server yayın yapmaz.
- Betik güvenlik duvarını DEĞİŞTİRMEZ; yalnızca önerilen kuralı yazdırır (yalnızca saha IP'si, yalnızca Özel profil). Kuralı ekleyip eklememek kullanıcının kararıdır.
  Ağ profili "Public" ise önce ağın Özel olarak işaretlenmesi gerekir (Windows ayarı — kullanıcı).
- Saha bilgisayarında sunucu adresi `http://<yerel-IP>:8088` + "Yerel geliştirme ortamı (HTTP)". HTTP yalnızca özel ağ istemcilerinden kabul edilir.
- Test bitince: `... YBT-YerelAg.ps1 -Ortam Gelistirme -Kapat` ve eklediyseniz güvenlik duvarı kuralını kaldırın. İnternete (modem port yönlendirmesi, tünel) AÇMAYIN.
- Üretimde merkezi sunucu HTTPS ile kullanılır (Ubuntu geçişi ayrı onaylı plan: `docs/DOCKER_UBUNTU_GECIS_PLANI.md`).

## 9. Test komutları (geliştirici)

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\client-paketle.ps1 -Out $env:LOCALAPPDATA\tcc-r62-paket
```

Gerçek kurulum testi (yönetici; yalıtılmış `YBTAgentTest` servisi, `C:\YBT-Client-Test`; saha kurulumuna dokunmaz):

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\client-kurulum-testi.ps1 -Setup .\dist\YBT-Client-Setup.exe -Out $env:LOCALAPPDATA\tcc-r62-kurulum-testi
```

Agent'ı servis olmadan çalıştırma (geliştirme): `YBT.Agent.exe --console --root <klasör> --pipe <ad>`; Client: `YBT.Client.exe --pipe <ad>`.
