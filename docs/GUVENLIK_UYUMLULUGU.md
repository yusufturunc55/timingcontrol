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
Sahte sertifika üretilmez. Revizyon 67 (kullanıcı kararı): YALNIZCA şirket içi dağıtım için kendinden imzalı **kurum içi** sertifika (`sertifika\YBT-CodeSigning.cer`, bölüm 3d); ticari kipte kendinden imzalı sertifika hâlâ reddedilir ve kurum içi imza hiçbir yerde "güvenilir yayıncı" olarak gösterilmez.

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

İmzalanan dosyalar ve sıra (kalite kapısı 8. aşama; Revizyon 66):
1. `YBT.exe` (yayından hemen sonra)
2. Kurulum yükündeki BÜTÜN `.exe` / `.dll` dosyaları — yüke GİRMEDEN önce: `YBT.Client.exe`, `Agent\YBT.Agent.exe` ve imzasız üçüncü taraf
   `e_sqlite3.dll` (Client ve Agent klasöründe). **Geçerli imzalı Microsoft / üçüncü taraf dosyalarına DOKUNULMAZ** (WPF DLL'leri:
   `D3DCompiler_47_cor3.dll`, `PenImc_cor3.dll`, `PresentationNative_cor3.dll`, `vcruntime140_cor3.dll`, `wpfgfx_cor3.dll`). İmzası bozuk /
   güvenilmeyen dosya paketi DURDURUR.
3. `YBT-Client-Setup.exe` (yük ve SHA-256 listesi gömüldükten sonra)
Rapor: `dist\YBT-Client-imza-raporu.txt` (dosya, Windows doğrulaması, imzalayan, yapılan işlem); kurulumda `SURUM.txt` bütün dosyalar.

Komut: `signtool sign /sha1 <parmak izi> /fd SHA256 /tr <url> /td SHA256 /d "YBT" <dosyalar>` → ardından her dosya doğrulanır
(geçerli imza + zaman damgası + SHA-256 özet).

Kalite kapısı `tools\guvenlik-denetimi.ps1`: dosya bilgileri, simge, imza durumu ve Microsoft Defender taraması (tespit = kapı başarısız).

## 3a. Smart App Control engeli — SPOR-COM1 (Revizyon 66)

Saha kaydı (kullanıcı): CodeIntegrity olay **3077** (engel) + **3089** (imza bilgisi), engellenen dosya `YBT.Agent.exe`, kurulum 0.12.0 ve
0.12.2, politika `VerifiedAndReputableDesktop` (Smart App Control, Policy ID 0283ac0f-fff1-49ae-ada1-8a933130cad6) — hem kurulum
sırasında geçici klasörden çalıştırılırken hem Windows servisi başlatılırken.

**Kesin neden (bu bilgisayarda Windows doğrulamasıyla, 2026-12-09):**

| Dosya | Durum |
|---|---|
| `YBT.Agent.exe`, `YBT.Client.exe`, `YBT-Client-Setup.exe`, `YBT.exe` | **İMZASIZ** (NotSigned) — hiç imza yok |
| `e_sqlite3.dll` (SQLitePCLRaw, üçüncü taraf) | **İMZASIZ** |
| .NET / WPF çalışma zamanı DLL'leri (coreclr, wpfgfx_cor3, PresentationNative_cor3, D3DCompiler_47_cor3, vcruntime140_cor3, …) | Geçerli (Microsoft / .NET imzalı) |

Smart App Control, Microsoft'un bulut itibarı (ISG) olmayan dosyalarda **güvenilir bir sağlayıcının kod imzalama sertifikasıyla geçerli
imza** ister; imzasız, itibarsız `YBT.Agent.exe` bu yüzden engellenir. Ayrıca 0.12.0 – 0.12.4'te tek dosya EXE'ler (Setup dahil)
imzasız `e_sqlite3.dll`'yi çalışma anında `%TEMP%\.net\…` klasörüne çıkarıp oradan yüklüyordu (.NET `IncludeNativeLibrariesForSelfExtract`);
SAC yüklenen her DLL'i de denetler → EXE imzalansa bile bu DLL engellenirdi. **0.12.3'teki "kurulum %TEMP%'e dosya açmaz" ifadesi bu yüzden
eksikti** (kurulum kodu açmıyordu, .NET çalışma zamanı açıyordu).

**Revizyon 66 düzeltmeleri (sertifikasız yapılabilenler):**
- Yerel DLL'ler artık hiçbir yerde geçici klasöre çıkarılmaz: Client ve Agent program klasörüne açık dosya olarak kurulur (`kurulu-dosyalar.txt`),
  Setup tek dosyadır ve SQLite yüklemez. Gerçek denemede Agent `e_sqlite3.dll`'yi `Program Files\YBT Client\Agent\` içinden yükledi.
- Paketleme yükteki bütün EXE / DLL'leri denetler ve (sertifika varsa) imzasızları imzalar; geçerli imzaları korur.
- Agent başlatılamazsa / IPC doğrulanamazsa kurulum **BAŞARISIZ** biter (çıkış kodu ≠ 0, Client açılmaz, kısayol / kaldırma kaydı yazılmaz),
  CodeIntegrity günlüğü (3077 / 3033) YALNIZCA OKUNUR ve engellenen dosya, politika, dosyanın imza durumu gösterilir; önceki program dosyaları
  geri konur, yeni kurulumda servis kaydı silinir. Veri klasörü (Agent ID, ayarlar, yerel veri) değişmez.

**Bunlar engeli TEK BAŞINA KALDIRMAZ.** Engelin kalıcı çözümü: dosyaların güvenilir bir kod imzalama sertifikasıyla imzalanmasıdır (bkz. 3b).
Yeni EXE'ler hâlâ İMZASIZDIR.

## 3b. Hangi sertifika / imzalama hizmeti (araştırma, 2026-12-09)

Kaynaklar: Microsoft Learn "Code signing options for Windows app developers" (2026-11-10), "Code signing for Smart App Control"
(2026-09-28), "Test your app with Smart App Control" (2026-09-21); Microsoft Q&A başlıkları.

- **Azure Artifact Signing (eski adı Trusted Signing):** Microsoft'un önerdiği hizmet (aylık yaklaşık 9,99 ABD doları, Azure ücretli abonelik
  gerekir; ücretsiz / deneme aboneliği desteklenmez). Microsoft'un belgesine göre **kuruluşlar için yalnızca ABD, Kanada, Avrupa Birliği ve
  Birleşik Krallık**; bireysel geliştirici yalnızca ABD ve Kanada. Bazı güncel kaynaklar listeye Avustralya, Yeni Zelanda, Japonya, Güney Kore,
  Singapur, İsviçre, Norveç, İsrail'i ekliyor — **Türkiye hiçbir listede yok.** Türkiye'de kayıtlı bir şirket için şu an UYGUN DEĞİL
  (yalnızca listelenen ülkelerde tescilli bir tüzel kişiliğiniz varsa o kişilik adına başvurulabilir). Başvurudan önce Azure portalındaki
  güncel uygunluk ekranı kontrol edilmelidir.
- **Önerilen: OV (Organization Validation) Code Signing sertifikası** — Microsoft Güvenilir Kök Programı'ndaki bir sertifika kuruluşundan
  (ör. DigiCert, Sectigo, GlobalSign, SSL.com, Certum), şirketin gerçek tüzel bilgileriyle (ticaret sicili, vergi no, adres, telefon
  doğrulaması). Yaklaşık yıllık 150–300 ABD doları (Microsoft belgesindeki aralık). Özel anahtar 2023'ten beri **USB donanım anahtarında ya
  da kuruluşun bulut HSM imza hizmetinde** verilir (PFX dosyası verilmez). Microsoft belgesine göre OV, SmartScreen açısından Artifact Signing
  ile işlevsel olarak eşdeğerdir; Microsoft'un sayfalarında Smart App Control için EV ŞARTI YOKTUR ("güvenilir sağlayıcılardan" sertifika).
  SAC hem RSA hem ECC imzayı destekler.
- **EV sertifika:** daha pahalı (400+ ABD doları), 2024'ten beri SmartScreen'de anında itibar VERMEZ — gerekmiyor.
- **Kendinden imzalı sertifika:** yalnızca kurum içi dağıtım (Revizyon 67, bölüm 3d); SAC'ı geçmesi BEKLENMEZ.

Sertifika gelince yapılacaklar: signtool (Windows SDK) kurulu bilgisayarda token takılı / bulut imza istemcisi açıkken `YBT_SIGN_THUMBPRINT`,
`YBT_SIGN_TIMESTAMP_URL` (sertifika kuruluşunun RFC 3161 adresi) ve `YBT_SIGN_REQUIRED=1` tanımlanıp kalite kapısı çalıştırılır.

## 3c. Smart App Control açıkken test

- **Bu geliştirme bilgisayarında SAC KAPALI.** Microsoft'un belgesine göre kapalı / açık durumu Ayarlar'dan tek yönlüdür; test için
  açmanın tek yolu BitLocker korumasını askıya alma, Defender dinamik imzalarını silme ve Gelişmiş Başlangıç'ta kayıt değeri değiştirmektir —
  bu bir **Windows güvenlik politikası değişikliğidir**, kullanıcı kuralı gereği YAPILMADI. App Control denetim (audit) politikası
  (`SmartAppControlAuditNoISG`, citool) da politika değişikliğidir — YAPILMADI.
- **SAC açık gerçek test yalnızca SPOR-COM1 (SAC zaten açık) üzerinde yapılabilir:**
  1. İmzasız 0.12.5 ile (sertifika gelmeden): kurulum BAŞARISIZ bitmeli, ekranda / günlükte "WINDOWS UYGULAMA DENETİMİ ENGELLEDİ … YBT.Agent.exe
     … İMZASIZ" görünmeli, program klasörü geri alınmış, Client açılmamış olmalı. (Engel BEKLENEN sonuçtur.)
  2. İmzalı paketle (sertifika gelince): kurulum başarılı, `Get-Service YBTAgent` Running, Client açılıyor; CodeIntegrity günlüğünde
     3077 YOK; `dist\YBT-Client-imza-raporu.txt` bütün YBT dosyaları "imzalandı".
  3. Her iki denemeden sonra `saha-guvenlik-tanilama.ps1` raporu.
- **Durum (2026-12-09): SAC açık test YAPILMADI** (bu bilgisayarda kapalı; sertifika yok).

## 3d. Kurum içi (kendinden imzalı) kod imzalama — Revizyon 67

Kullanıcı kararı (2026-12-09): ücretli sertifika alınmadan, yalnızca şirketin kendi saha bilgisayarlarında kullanım için ücretsiz kendinden imzalı sertifika.

- Sertifika `CN=YBT Kurum Ici Kod Imzalama, O=YBT`, RSA 3072, SHA-256, yalnızca Code Signing, CA=false, 3 yıl (2029-12-09'a kadar); parmak izi
  `CBC9330DC09BE35C1AB10F7797107826F997A818`. Oluşturma / yenileme yalnızca `tools\sertifika-olustur.ps1` (elle; kalite kapısı sertifika ÜRETMEZ).
- Özel anahtar: geliştirme bilgisayarında CurrentUser\My, Microsoft Software Key Storage Provider, **dışa aktarılamaz** (PFX yok, parola yok).
  Bilgisayar kaybolursa / yeniden kurulursa anahtar da kaybolur → yeni sertifika + yeniden dağıtım (bilinçli seçim: anahtar kopyalanamaz).
- Genel anahtar `sertifika\YBT-CodeSigning.cer` depoda; `tools\imza.ps1` bu dosyayı görünce imzayı ZORUNLU yapar (kurum içi kip).
- İmzalanan: `YBT.exe`, yükteki `YBT.Client.exe`, `Agent\YBT.Agent.exe`, iki `e_sqlite3.dll` (Microsoft imzalı WPF DLL'leri korunur), sonra
  `YBT-Client-Setup.exe`. PowerShell `Set-AuthenticodeSignature` (SHA-256, imzalayan sertifika gömülü); zaman damgası yok (dosya özeti dışarı
  gönderilmez; `YBT_SIGN_TIMESTAMP_URL` ile açılabilir) → sertifika bitince imzalar geçersiz sayılabilir, yenileme 90 gün önce.
- Doğrulama (kalite kapısı 8. aşama, `Test-YbtSignature`): imza bütün (HashMismatch değil), imzalayan = depodaki sertifika, özet SHA-256 (imzadaki
  PKCS#7'den okunur); bu bilgisayarda güven ayrı alan (`TrustedHere`). Bu geliştirme bilgisayarına sertifika güvenilen olarak KURULMADI
  (güven deposu değişikliği) → raporlarda "bu bilgisayar sertifikaya GÜVENMİYOR" yazar; bu beklenen durumdur.
- Teslim `C:\YBT-Client-Deploy` (`tools\client-teslim.ps1`): Setup, `YBT-CodeSigning.cer`, `SHA256SUMS.txt`, `imza-dogrulama-raporu.txt`, `KURULUM.md`
  (`docs\CLIENT_KURULUM.md`); özel anahtar dosyası varsa / .cer özel anahtar içeriyorsa başarısız.
- Dağıtım, yetkilendirme, SAC / App Control for Business değerlendirmesi: `docs\CLIENT_KURULUM.md` bölüm 2–5. Özet: SAC yalnızca güvenilir
  sağlayıcıların sertifikalarını dikkate alır → kendinden imzalı sertifikayla SAC açık bilgisayarda engel BEKLENİR (SPOR-COM1'de doğrulanmadı).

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
