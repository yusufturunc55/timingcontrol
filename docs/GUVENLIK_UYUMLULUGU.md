# YBT — Windows güvenlik uyumluluğu, kod imzalama ve kurulum engeli (Revizyon 64)

Bu belge YBT Client kurulum paketinin (YBT-Client-Setup.exe, YBT.Client.exe, YBT.Agent.exe) ve YBT.exe'nin Windows güvenlik
özellikleriyle (Microsoft Defender, SmartScreen, Smart App Control, AppLocker / WDAC) uyumunu anlatır.

**Değişmeyen kural:** Defender, SmartScreen, Smart App Control ve güvenlik duvarı KAPATILMAZ; antivirüs istisnası EKLENMEZ;
Windows güvenlik politikası DEĞİŞTİRİLMEZ; dosyalar "engeli kaldır" ile güvenilir gösterilmez. Kalıcı çözüm güvenilir kod imzasıdır.

## 1. Engelin nedeni nasıl belirlenir

Engel saha bilgisayarında oluştuğu için gerçek neden O bilgisayarın Windows kayıtlarındadır. Paketle birlikte gelen salt okunur betik
kayıtları toplar (hiçbir ayarı değiştirmez):

```powershell
powershell -ExecutionPolicy Bypass -File .\saha-guvenlik-tanilama.ps1 -Paket .\YBT-Client-Setup-<sürüm>.exe
```

Yönetici PowerShell'de çalıştırın (bazı kayıtlar yalnızca yöneticiye açık). Rapor Masaüstüne `ybt-guvenlik-tanilama-<zaman>.txt` olarak
yazılır. Raporun okuduğu kaynaklar:

| Kaynak | Ne gösterir |
|---|---|
| `HKLM\SYSTEM\CurrentControlSet\Control\CI\Policy` → `VerifiedAndReputablePolicyState` | Smart App Control: 0 kapalı, 1 açık (zorlamalı), 2 değerlendirme |
| Microsoft-Windows-CodeIntegrity/Operational (3033, 3034, 3076, 3077, 3089, 3118) | Smart App Control / WDAC engeli, engellenen dosya ve imza düzeyi |
| Microsoft-Windows-Windows Defender/Operational (1006, 1015, 1116, 1117…) + `Get-MpThreatDetection` | Defender tespiti, **tespit adı**, dosya yolu, yapılan işlem |
| Microsoft-Windows-AppLocker/* (8003, 8004, 8006, 8007) | Kurumsal AppLocker engeli |
| `CiTool -lp` | Etkin WDAC politikaları (kurumsal) |
| Microsoft-Windows-SmartScreen/Debug | SmartScreen (kayıt çoğu bilgisayarda kapalıdır; açılmaz) |
| Dosya: dijital imza, SHA-256, `.sha256` karşılaştırması, `Zone.Identifier` | İmza durumu, paket bozulmuş mu, "internetten indirildi" işareti |

### Belirtiye göre olası nedenler

| Ekrandaki mesaj | Olası neden | Kalıcı çözüm |
|---|---|---|
| "Akıllı Uygulama Denetimi, güvenli olmayabilecek bir uygulamayı engelledi" (Windows Güvenliği) | **Smart App Control** açık: imzasız ve itibarı olmayan EXE çalıştırılmaz. Temiz kurulmuş Windows 11'de varsayılan olarak açık / değerlendirme kipinde olabilir. Kullanıcı bu engeli tek tek geçemez. | Güvenilir sertifikayla imzalı paket (bkz. 3). SAC kapatılmaz. |
| "Windows kişisel bilgisayarınızı korudu" (mavi pencere) | **SmartScreen**: dosyada "internetten indirildi" işareti var ve dosya imzasız / itibarsız. | İmzalı paket; itibar zamanla oluşur. |
| "Virüs veya olası istenmeyen yazılım içerdiğinden işlem başarıyla tamamlanamadı" / dosya karantinada | **Microsoft Defender** tespiti (yanlış pozitif olabilir). Rapor tespit adını verir. | Microsoft'a yanlış pozitif bildirimi (bkz. 5). İstisna eklenmez. |
| "Bu uygulama sistem yöneticiniz tarafından engellendi" | **AppLocker / WDAC** kurumsal politika | Bilgi işlem onay süreci (bkz. 6). |

## 2. Paketin incelenmesi ve Revizyon 64 düzeltmeleri

Bu geliştirme bilgisayarında yapılan inceleme (2026-12-09):

- Smart App Control **kapalı**; Defender açık; CodeIntegrity / Defender / AppLocker kayıtlarında YBT ile ilgili olay **yok**. Engel burada
  yeniden üretilemedi — gerçek neden saha bilgisayarının raporuyla belirlenecek.
- Dört dosya (YBT.exe, YBT.Client.exe, YBT.Agent.exe, YBT-Client-Setup.exe) Microsoft Defender ile tarandı: **tehdit yok**. Not: derleme
  klasörü bu bilgisayarda Defender taramasının dışında görünüyor (`MpCmdRun` 0x80508023); bu yüzden denetim dosyaları dışlanmamış bir
  klasöre kopyalayıp orada tarar. Dışlama listesi değiştirilmedi.
- Dosyaların **hiçbiri dijital olarak imzalı değil** (sertifika yok). Smart App Control ve SmartScreen'in imzasız, yeni (itibarı olmayan)
  dosyaları engellemesinin temel nedeni budur.
- Kurulum programı imzasız EXE'leri `%TEMP%` klasörüne açıyor ve birini oradan çalıştırıyordu (`YBT.Agent.exe --version`). Bu,
  güvenlik yazılımlarının "zararlı yükleyici" sezgisine uyan bir kalıptır → **kaldırıldı**:
  - Yük bellekte gömülü SHA-256 listesiyle (`payload.sha256`) doğrulanır; eksik / fazla / değişmiş dosyada kurulum hiçbir şey yazmadan durur.
  - Dosyalar doğrudan korumalı program klasörüne (`C:\Program Files\YBT Client`, yalnızca Yöneticiler / SYSTEM yazar) `.yeni` adıyla açılır,
    özetleri yeniden denetlenir; sürüm dosya çalıştırılmadan Windows sürüm bilgisinden okunur.
  - Kurulum sırasında geçici klasörden program çalıştırılmaz.
- PowerShell kurulumda kullanılmaz. Servis kaydı Windows Servis Denetim Yöneticisi API'siyle (CreateService / ChangeServiceConfig2),
  kısayollar Windows Kabuk API'siyle yapılır. Yönetici yetkisi yalnızca kurulum paketinde (servis kaydı ve Program Files için zorunlu);
  YBT Client ve YBT Agent `asInvoker`, Agent servisi en düşük yetkili `NT AUTHORITY\LocalService` hesabıyla çalışır.
- Dosya bilgileri: ürün adı (YBT / YBT Client), açıklama (YBT yarış zamanlama, YBT Client, YBT Agent servisi, YBT Client Kurulum),
  sürüm ve orijinal YBT simgesi. Şirket alanı mevcut "YBT" marka adıdır; **tüzel şirket adı ve telif metni uydurulmadı** — sertifika
  alınırken gerçek bilgilerle doldurulmalıdır.
- `SURUM.txt` ve kurulum günlüğü dosyaların imza durumunu Windows'un kendi doğrulamasıyla (WinVerifyTrust) yazar: imzasızsa "İMZASIZ".

## 3. Kod imzalama sertifikası gereksinimleri

**Şu an geçerli bir kod imzalama sertifikamız YOK.** Bu yüzden paket İMZASIZ teslim edilir ve kalite kapısı bunu açıkça raporlar.
Sahte / kendinden imzalı sertifika üretilmez; imzalama betiği kendinden imzalı sertifikayı reddeder.

Gerekenler:

1. Microsoft Güvenilir Kök Programı'ndaki bir sertifika kuruluşundan **Code Signing** sertifikası (OV ya da EV). Sertifika gerçek tüzel kişi /
   kişi adına doğrulanarak verilir (ticaret sicili, adres, telefon). 2023 Haziran'dan beri CA/B Forum kuralıyla özel anahtar **donanım
   anahtarında (USB token) ya da HSM'de** tutulur; PFX dosyası olarak verilmez.
   - Alternatif: Microsoft'un bulut imzalama hizmeti (Azure Artifact Signing / eski adı Trusted Signing). Uygunluk koşulları (kuruluş /
     ülke / geçmiş) Microsoft'un güncel belgelerinden kontrol edilmelidir.
2. Windows SDK "Signing Tools" (signtool.exe; ücretsiz).
3. RFC 3161 zaman damgası sunucusu (sertifikayı veren kuruluşunki). Zaman damgası, sertifikanın süresi bittikten sonra da imzanın geçerli
   kalmasını sağlar.

Notlar: İmza, Smart App Control'ün imzalı uygulamaları değerlendirmesini sağlar; SmartScreen itibarı imzalı dosyalarda da zamanla
(indirme sayısıyla) oluşur. EV sertifika artık SmartScreen'de anında itibar vermez (Microsoft 2024'te değiştirdi). Bu değerlendirmeler
Microsoft'un bulut hizmetlerindedir; hiçbir paket "kesin engellenmez" diye gösterilmez.

### Altyapı (hazır, sertifika bekliyor)

`tools\imza.ps1` (kalite kapısı ve `tools\client-paketle.ps1` kullanır). Ortam değişkenleri — parola YAZILMAZ, anahtar token'da kalır:

| Değişken | Anlamı |
|---|---|
| `YBT_SIGN_THUMBPRINT` | Sertifikanın parmak izi (CurrentUser\My / LocalMachine\My). Tanımsız = imzalama kapalı. |
| `YBT_SIGN_TIMESTAMP_URL` | RFC 3161 zaman damgası adresi |
| `YBT_SIGNTOOL` | (isteğe bağlı) signtool.exe yolu |
| `YBT_SIGN_REQUIRED` | `1` → imzasız / geçersiz dosya kalite kapısını durdurur (sertifika alındıktan sonra açın) |

Sertifika denetimi: Code Signing amacı (EKU 1.3.6.1.5.5.7.3.3), özel anahtara erişim, süresi, kendinden imzalı olmaması, Windows
güvenilen köklerine zincir. Biri tutmazsa imzalama yapılmaz.

İmzalanan dosyalar ve sıra (kalite kapısı 8. aşama):
1. `YBT.exe` (yayından hemen sonra)
2. `YBT.Client.exe`, `YBT.Agent.exe` — kurulum yüküne GİRMEDEN önce (kurulan dosyalar da imzalı olur)
3. `YBT-Client-Setup.exe` (yük gömüldükten sonra)

Komut: `signtool sign /sha1 <parmak izi> /fd SHA256 /tr <url> /td SHA256 /d "YBT" <dosyalar>` → ardından her dosya doğrulanır
(geçerli imza + zaman damgası + SHA-256 özet).

Kalite kapısı `tools\guvenlik-denetimi.ps1`: dosya bilgileri, simge, imza durumu ve Microsoft Defender taraması (tespit = kapı başarısız).

## 4. Saha kurulumu (20 bilgisayar)

1. Paketi `.sha256` dosyasıyla birlikte kopyalayın; tanılama betiği özetleri karşılaştırır.
2. Kurulumu çalıştırın. Engel görülürse ekran mesajının fotoğrafını alın ve `saha-guvenlik-tanilama.ps1` raporunu toplayın.
3. Engeli aşmak için Smart App Control / SmartScreen / Defender ayarı DEĞİŞTİRMEYİN; "Yine de çalıştır" ile geçilebilen tek durum
   SmartScreen'dir ve bu karar bilgi işlem politikasına aittir.
4. Kalıcı çözüm: imzalı paket (bkz. 3).

## 5. Yanlış pozitif (Defender tespiti) — Microsoft'a gönderim

Defender bir YBT dosyasında tespit bildirirse raporda **tespit adı**, dosya yolu ve SHA-256 vardır. Gönderim adresi:
https://www.microsoft.com/wdsi/filesubmission — "Software developer" seçilir; gerekenler:

- Dosyanın kendisi (paketteki özgün dosya) ve SHA-256 özeti
- Tespit adı (ör. raporun "TESPİT:" satırı) ve Defender imza sürümü (raporda)
- Ürün: YBT (yarış zamanlama yazılımı), sürüm, dosyanın görevi (Client arayüzü / Agent Windows servisi / kurulum paketi)
- Yayıncı iletişim bilgisi (gerçek bilgiler; uydurulmaz)

Gönderimi yayıncı (kullanıcı) yapar; YBT otomatik gönderim yapmaz.

## 6. Kurumsal politika (AppLocker / WDAC) — bilgi işlem onay süreci

Bilgi işlem birimine sunulacak bilgiler:

1. Ürün ve amaç: YBT Client (saha bilgisayarı arayüzü) + YBT Agent (Windows servisi, `NT AUTHORITY\LocalService`, otomatik başlangıç),
   kurulum klasörü `C:\Program Files\YBT Client`, veri klasörü `C:\ProgramData\YBT\Agent`.
2. Dosya listesi ve SHA-256 özetleri (`YBT-Client-Setup.exe.sha256`; kurulu dosyalar için `saha-guvenlik-tanilama.ps1` raporu).
3. Ağ: Agent yalnızca yapılandırılan merkezi sunucuya giden HTTPS / HTTP bağlantısı açar; dinleyen ağ portu yoktur (yerel IPC adlandırılmış boru).
4. Önerilen kural: imzalı sürümde **yayıncı (publisher) kuralı** (sürüm güncellemelerinde değişmez); imzasız sürümde yalnızca **dosya özeti
   (hash) kuralı** (her sürümde yenilenir). Klasör yolu kuralı önerilmez.
5. Kural bilgi işlem tarafından eklenir; YBT kurulumu politika değiştirmez.

## 7. Test durumu (Revizyon 64)

| Test | Durum |
|---|---|
| Defender taraması (4 dosya, bu bilgisayar) | ✅ tehdit yok |
| İmza durumu raporu (imzasız → "İMZASIZ") | ✅ |
| Authenticode doğrulaması (Microsoft imzalı / imzasız / değiştirilmiş dosya) | ✅ birim testi |
| Gerçek sertifikayla imzalama | ⛔ yapılamadı — sertifika yok |
| Temiz Windows 11 (Smart App Control açık) ortamında kurulum | ⛔ yapılamadı — bu bilgisayarda Windows Sandbox / sanal makine yok |
| Engelin görüldüğü saha bilgisayarının kayıtları | ⏳ `saha-guvenlik-tanilama.ps1` raporu bekleniyor |
