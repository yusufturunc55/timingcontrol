# YBT Client — saha bilgisayarı kurulumu ve kurum içi sertifika dağıtımı

Bu dosya `C:\YBT-Client-Deploy\KURULUM.md` olarak teslim klasörüne kopyalanır (Revizyon 67).

## 0. Önce okuyun — durum özeti

| Konu | Durum |
|---|---|
| YBT dosyaları dijital imzalı mı? | **Evet.** `YBT.exe`, `YBT.Client.exe`, `YBT.Agent.exe`, imzasız üçüncü taraf `e_sqlite3.dll` ve `YBT-Client-Setup.exe` YBT'nin **kurum içi (kendinden imzalı)** sertifikasıyla imzalanır (RSA 3072, SHA-256). Microsoft imzalı .NET / WPF dosyalarının kendi imzası korunur. |
| İmza geçerli mi? | Dosya imzalandıktan sonra değişmediyse **evet** (`imza-dogrulama-raporu.txt`). |
| Windows YBT'ye güveniyor mu? | **Hayır, kendiliğinden güvenmez.** Kendinden imzalı sertifikayı bir sertifika kuruluşu doğrulamamıştır. Güven, ancak **bilgi işlem biriminin** `YBT-CodeSigning.cer` dosyasını yetkili olarak dağıtmasıyla kurulur (bölüm 3). **Geçerli imza ≠ güvenilir yayıncı.** |
| Smart App Control açık bilgisayarda çalışır mı? | **Beklenen: HAYIR.** Microsoft'a göre Smart App Control yalnızca "güvenilir sağlayıcıların" verdiği sertifikaları dikkate alır; kendinden imzalı sertifika — bilgisayara kurulmuş olsa bile — bu tanıma girmez. **SPOR-COM1 üzerinde gerçek kurulumla doğrulanmadı.** Bkz. bölüm 5. |
| Özel anahtar | Yalnızca YBT geliştirme / imzalama bilgisayarında, Windows sertifika deposunda, **dışa aktarılamaz** olarak. Bu klasörde ve kurulum paketinde **özel anahtar, PFX, parola YOKTUR.** |

Teslim klasörü (`C:\YBT-Client-Deploy`):

| Dosya | Ne işe yarar |
|---|---|
| `YBT-Client-Setup.exe` | İmzalı kurulum paketi (Client + Agent servisi). Yönetici yetkisi ister. |
| `YBT-CodeSigning.cer` | YBT kurum içi imzalama sertifikasının **genel** anahtarı (gizli değildir). Bilgi işlem birimi dağıtır. |
| `SHA256SUMS.txt` | `YBT-Client-Setup.exe` ve `YBT-CodeSigning.cer` SHA-256 özetleri. |
| `imza-dogrulama-raporu.txt` | Her dosyanın imza durumu, imzalayan, sertifika parmak izi. |
| `KURULUM.md` | Bu belge. |

## 1. Sertifika bilgileri (karşılaştırma için)

- Konu: `CN=YBT Kurum Ici Kod Imzalama, O=YBT`
- Anahtar: RSA 3072 bit; imza algoritması sha256RSA; kullanım yalnızca **Kod İmzalama** (EKU 1.3.6.1.5.5.7.3.3); **CA=false** (başka sertifika veremez)
- Geçerlilik: 3 yıl (bitiş tarihi `imza-dogrulama-raporu.txt` içinde). Bitmeden en az 90 gün önce yenilenir (bölüm 6).
- **Parmak izi (SHA-1):** `imza-dogrulama-raporu.txt` → "Parmak izi" satırı.

> **Önemli:** `SHA256SUMS.txt` ve rapor `.cer` dosyasıyla AYNI klasörde olduğu için tek başına güven kanıtı değildir (klasörü değiştiren
> biri hepsini birlikte değiştirebilir). Bilgi işlem birimi parmak izini **ayrı bir kanaldan** (telefon, imzalı e-posta, yüz yüze)
> YBT yazılım sorumlusuyla teyit etmelidir.

## 2. Kurumsal yetkilendirme (dağıtımdan ÖNCE)

Kendinden imzalı bir sertifikayı "güvenilen kök" deposuna eklemek, o sertifikanın özel anahtarına sahip olan herkese o bilgisayarlarda
kod çalıştırma güveni vermek demektir. Bu bir **güvenlik politikası kararıdır**; YBT yazılımı ya da kurulum paketi bunu kendiliğinden
YAPMAZ. Önerilen yetkilendirme adımları:

1. **Talep ve risk kaydı:** YBT sorumlusu bilgi işlem / bilgi güvenliği birimine yazılı talep açar (bu belge + rapor eklenir).
2. **Onay:** bilgi güvenliği sorumlusu (ya da yetkilendirdiği kişi) yazılı onay verir; onay kaydında sertifika parmak izi, geçerlilik
   tarihi, hangi bilgisayar grubuna dağıtılacağı ve geri alma yöntemi yazılır.
3. **Parmak izi teyidi:** bölüm 1'deki gibi ayrı kanaldan.
4. **Pilot:** önce tek bilgisayarda (ör. SPOR-COM1) bölüm 4 ve 5'teki denemeler; sonuçlar kayda geçer.
5. **Yaygınlaştırma:** yalnızca YBT saha bilgisayarları grubuna (bütün şirkete DEĞİL).
6. **Gözden geçirme:** sertifika yenilemesinde ve yılda bir kez; anahtar ele geçirildiğinden şüphelenilirse derhal geri alma (bölüm 3.4).

## 3. Sertifika dağıtımı (bilgi işlem birimi)

İmzanın Windows'ta "geçerli ve güvenilir" görünmesi için sertifika bilgisayar düzeyinde iki depoya eklenir:

- **Güvenilen Kök Sertifika Yetkilileri** (`LocalMachine\Root`) — zincir güvenilir köke bağlanır;
- **Güvenilen Yayımcılar** (`LocalMachine\TrustedPublisher`) — yayıncı açıkça onaylanır.

### 3.1 Etki alanı (Active Directory) — önerilen

Grup İlkesi Yönetimi → YBT saha bilgisayarları OU'suna bağlı yeni GPO → *Bilgisayar Yapılandırması → İlkeler → Windows Ayarları →
Güvenlik Ayarları → Ortak Anahtar İlkeleri*:
- *Güvenilen Kök Sertifika Yetkilileri* → İçeri Aktar → `YBT-CodeSigning.cer`
- *Güvenilen Yayımcılar* → İçeri Aktar → `YBT-CodeSigning.cer`

Bilgisayarlarda `gpupdate /force` (ya da yeniden başlatma). GPO kapsamı yalnızca YBT saha bilgisayarları olmalı.

### 3.2 Microsoft Intune

*Cihazlar → Yapılandırma → Profil oluştur → Windows 10 ve üzeri → Şablonlar → Güvenilen sertifika*: `YBT-CodeSigning.cer`, hedef depo
**Bilgisayar sertifika deposu - Kök**. Güvenilen Yayımcılar için ikinci bir profil gerekirse bilgi işlem biriminin standart yöntemi
kullanılır. Atama yalnızca YBT saha bilgisayarları grubuna.

### 3.3 Etki alanı olmayan tek bilgisayar (yetkili personel, yönetici PowerShell)

```powershell
$cer = 'C:\YBT-Client-Deploy\YBT-CodeSigning.cer'
(Get-PfxCertificate $cer).Thumbprint   # ayrı kanaldan teyit edilen parmak iziyle AYNI olmalı
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\Root
Import-Certificate -FilePath $cer -CertStoreLocation Cert:\LocalMachine\TrustedPublisher
```

Doğrulama:

```powershell
Get-AuthenticodeSignature 'C:\YBT-Client-Deploy\YBT-Client-Setup.exe' | Format-List Status, StatusMessage, SignerCertificate
```

Beklenen `Status : Valid`. Sertifika kurulmadan önce `UnknownError` ("güvenilmeyen bir kök sertifikasında sona erdi") görünür — bu
beklenen durumdur; imza bozuk demek DEĞİLDİR. `HashMismatch` görünürse dosya değiştirilmiştir: KURMAYIN.

### 3.4 Geri alma / anahtar ele geçirilirse

Kendinden imzalı sertifika iptal (revocation) listesiyle geri çağrılamaz; tek yol sertifikayı bütün bilgisayarlardan kaldırmaktır:
GPO / Intune profilini kaldırın ya da yönetici PowerShell'de

```powershell
Get-ChildItem Cert:\LocalMachine\Root, Cert:\LocalMachine\TrustedPublisher | Where-Object Thumbprint -eq '<PARMAK IZI>' | Remove-Item
```

Ardından YBT sorumlusu yeni sertifika üretir (`tools\sertifika-olustur.ps1 -Yenile`), yeni sürümü imzalar ve yeni `.cer` yeniden
yetkilendirilerek dağıtılır.

### 3.5 Dağıtım sonrası denetim listesi (her bilgisayarda, salt okunur)

```powershell
$tp = '<AYRI KANALDAN TEYIT EDILEN PARMAK IZI>'
Get-ChildItem Cert:\LocalMachine\Root, Cert:\LocalMachine\TrustedPublisher | Where-Object Thumbprint -eq $tp | Select-Object PSParentPath, Subject, NotAfter
Get-AuthenticodeSignature 'C:\YBT-Client-Deploy\YBT-Client-Setup.exe' | Select-Object Status, StatusMessage
```

- İki satır (Root ve TrustedPublisher) görünmeli; `Status` = `Valid`.
- `Valid` yalnızca **imzanın bu bilgisayarda güvenilir** olduğunu gösterir. **Smart App Control'ün dosyaya izin vereceğini GÖSTERMEZ**
  (SAC kurum içi köklere bakmaz — bölüm 5). SAC açık bilgisayarda ayrıca App Control kararı gerekir.
- Sertifikayı yalnızca YBT saha bilgisayarlarına dağıtın; başka bilgisayarda bulunursa 3.4'e göre kaldırın.

### 3.6 SPOR-COM1 pilot sırası (Revizyon 69)

1. Mevcut çalışan sürüm (0.12.3) yerinde kalır; ona dokunulmaz. Başarısız yükseltme onu kendiliğinden geri koyar ve yeniden başlatır.
2. Bilgi işlem birimi 3.1 / 3.2 / 3.3'ten biriyle sertifikayı dağıtır ve 3.5 denetimini yapar.
3. Yeni `YBT-Client-Setup.exe` çift tıklanır (Windows izin penceresinde Evet). Güvenlik özellikleri KAPATILMAZ.
4. Kurulum başarısız olursa pencerede "Neden: …" satırı ve tanılama dosyasının yolu görünür:
   `C:\ProgramData\YBT\Agent\Logs\kurulum-tanilama-<tarih-saat>.txt` (ve `kurulum-<tarih>.log`). Bu iki dosyayı YBT sorumlusuna iletin.

## 3a. Kurulum / yükseltme başarısız olursa — tanılama dosyası nasıl okunur (Revizyon 69)

Setup, Agent servisi başlamazsa geri almadan ÖNCE kanıt toplar (yalnızca okur): servisin Windows çıkış kodları, Agent'ın servis dışında
`--version` ile doğrudan çalıştırılması, Code Integrity / Service Control Manager / .NET Runtime kayıtları, dosyaların imza durumu ve
Agent'ın kendi kaydı. İlk satır sınıftır:

| `SINIF:` | Anlamı | Ne yapılır |
|---|---|---|
| `ApplicationControl` | Windows Uygulama Denetimi (Smart App Control / App Control for Business) programı ya da DLL'ini engelledi (Windows hata 4551 / 577, Code Integrity 3077 / 3033 / 3004). | Sertifika dağıtımı SAC için yetmez. Bilgi işlem kararı: App Control for Business ilkesinde YBT yayıncı / özet kuralı ya da güvenilen bir sağlayıcıdan sertifika (bölüm 5). SAC / Defender KAPATILMAZ. |
| `AgentError` | Windows programın çalışmasına izin verdi; Agent servis olarak başlarken kendi hatasını verdi (servise özgü kod + Agent kaydındaki hata satırı). | Agent kaydındaki hata YBT sorumlusuna iletilir; yazılım hatasıdır. |
| `Timeout` | Servis 90 sn içinde "çalışıyor" durumuna geçmedi. | Kayıtlar incelenir (ilk çalıştırmada Windows dosya denetimi gecikmesi olabilir). |
| `Ipc` | Servis çalışıyor ama Client / Setup ile iletişim kurulamadı. | Kayıtlar incelenir. |
| `Unknown` | Kanıt yetersiz. | Dosyanın tamamı iletilir. |

`… GÜVENMİYOR (0x800B0109 …)` satırları yalnızca **imza güveni bilgisidir**. Tek başına başlatma hatası DEĞİLDİR: aynı imzalı 0.12.6 /
0.12.8 Agent, sertifikası kurulmamış ve Smart App Control'ü kapalı bir bilgisayarda 0.12.3'ten yükseltilerek servis olarak çalıştı
(Revizyon 69 gerçek yükseltme testi).

## 4. YBT Client kurulumu

1. YBT (ana program) ve açık YBT Client pencereleri kapatılır.
2. `SHA256SUMS.txt` ile özet denetlenir:
   ```powershell
   Get-FileHash C:\YBT-Client-Deploy\YBT-Client-Setup.exe -Algorithm SHA256
   ```
3. `YBT-Client-Setup.exe` çift tıklanır → yönetici onayı (UAC) → kurulum penceresi soru sormadan ilerler (CMD penceresi, E/H sorusu yok). Sertifika bölüm 3'e göre dağıtıldıysa UAC penceresinde yayıncı
   **"YBT Kurum Ici Kod Imzalama"** görünür; dağıtılmadıysa "Bilinmeyen yayımcı" görünür.
4. Kurulum: program klasörü `C:\Program Files\YBT Client`, Windows servisi `YBTAgent` (otomatik başlar), masaüstü + Başlat menüsü
   "YBT Client" kısayolu, oturum açılışında tepside Client. Önceki kurulumun **Agent kimliği, ayarları ve yerel verisi**
   (`C:\ProgramData\YBT\Agent`) korunur.
5. **Agent başlatılamazsa kurulum BAŞARISIZ biter**: ekranda ve günlükte neden (ör. "WINDOWS UYGULAMA DENETİMİ ENGELLEDİ … YBT.Agent.exe")
   yazar, önceki program dosyaları geri konur, Client açılmaz. Günlük: `C:\ProgramData\YBT\Agent\Logs`.
6. Engel tanılaması (salt okunur): YBT sorumlusunun verdiği `saha-guvenlik-tanilama.ps1`.

**Yapılmaması gerekenler:** Windows Defender, SmartScreen, Smart App Control, güvenlik duvarı KAPATILMAZ; antivirüs istisnası EKLENMEZ;
dosyaların "engelini kaldır" işaretiyle oynanmaz. Engel varsa bilgi işlem birimine bildirilir.

### 4.1 Merkezi sunucuya eşleştirme (Revizyon 70)

Kurulumdan sonra Client sihirbazında sunucu adresi girilir, ardından Web Admin'de o bilgisayar için **Eşleştir** ile alınan tek kullanımlık
kod (10 dk) "Güvenli cihaz eşleştirme" adımına yazılır. Ayrıntı: `docs/SAHA_BILGISAYARI_KURULUMU.md` bölüm 8. Eşleştirme imza / sertifika
güvenini değiştirmez; Smart App Control engeli varsa önce o çözülmelidir (Agent çalışmıyorsa eşleştirme yapılamaz).

 ve App Control for Business uyumluluğu

**Araştırma sonucu (Microsoft Learn, Aralık 2026):**

- *Code signing for Smart App Control*: "Code can be signed with any certificate, but Smart App Control only considers certificates
  issued by trusted providers." → Kendinden imzalı YBT sertifikası SAC için **imzasız ile aynı** değerlendirilir (beklenen). Bilgisayarın
  kök deposuna eklemek bunu değiştirmez (belge yerel kök deposundan söz etmiyor; SAC'ın kabul ettiği "güvenilir sağlayıcılar" Microsoft
  Güvenilir Kök Programı'ndaki kuruluşlardır). **SPOR-COM1'de gerçek denemeyle doğrulanmalıdır.**
- *App Control for Business*: SAC, App Control for Business üzerine kuruludur. Microsoft'a göre kurum yönetimindeki cihazlarda SAC
  değerlendirme kipinde başlar ve kullanıcı açmadıysa 48 saat içinde kendiliğinden kapanır. Kurumlar SAC ile aynı güvenliği sağlayan
  ve kendi iş uygulamalarına da güvenen bir App Control politikası oluşturabilir (örnek politika
  `%windir%\schemas\CodeIntegrity\ExamplePolicies\SmartAppControl.xml`); YBT için **yayıncı (sertifika) kuralı** ya da **dosya özeti
  kuralı** eklenebilir. Kendinden imzalı sertifikayla yayıncı kuralının çalıştığı Microsoft belgesinde açıkça yazmıyor — **pilotta
  doğrulanmalı**; özet kuralı her yeni sürümde politika güncellemesi gerektirir.
- SAC'ı kapatmak ya da App Control politikası dağıtmak **bilgi işlem biriminin yetkisindedir**; YBT yazılımı, kurulum paketi ve YBT
  geliştirme süreci bunları YAPMAZ. Microsoft'a göre SAC Ayarlar'dan kapatıldıktan sonra yeniden açmak kolay değildir — karar önceden
  değerlendirilmelidir.

**Seçenekler (karar bilgi işlem biriminin):**

| Seçenek | SAC açık bilgisayar | Maliyet / not |
|---|---|---|
| A. Kurum içi sertifika (bu paket) + bölüm 3 dağıtımı | **Büyük olasılıkla ENGELLENİR** (doğrulanmadı) | Ücretsiz; SAC kapalı / App Control politikası olan bilgisayarlarda imza güvenilir görünür |
| B. A + bilgi işlem biriminin YBT'ye izin veren App Control for Business politikası (SAC yerine) | Politika devreye girince çalışması beklenir — pilotta doğrulanmalı | Ücretsiz; politika yönetimi bilgi işlemde |
| C. Microsoft Güvenilir Kök Programı'ndaki bir kuruluştan şirket adına OV kod imzalama sertifikası | SAC'ın kabul etmesi beklenir (Microsoft'un belgelediği yol) | Yıllık ~150–300 USD; Azure Artifact Signing Türkiye'deki kuruluşlara açık değil |

**SPOR-COM1 pilot denemesi (SAC açık):**
1. Sertifika dağıtılmadan kurulum → beklenen: BAŞARISIZ + "WINDOWS UYGULAMA DENETİMİ ENGELLEDİ" (CodeIntegrity 3077).
2. Bilgi işlem onayıyla `YBT-CodeSigning.cer` Root + TrustedPublisher'a eklendikten sonra kurulum → sonucu (başarılı / 3077) kayda geçirin.
3. Her denemeden sonra `saha-guvenlik-tanilama.ps1` raporu ve `Get-WinEvent -LogName 'Microsoft-Windows-CodeIntegrity/Operational' -MaxEvents 20`.

Bu deneme yapılıp sonucu kaydedilmeden **SAC engeli çözülmüş sayılmaz.**

## 6. Sertifika yenileme

Sertifika 3 yıl geçerlidir ve imzalar zaman damgasızdır: sertifikanın süresi dolunca **önceden imzalanmış kurulu dosyaların imzası da
geçersiz sayılabilir.** Bitişten en az 90 gün önce: `tools\sertifika-olustur.ps1 -Yenile` → yeni `.cer` bölüm 2–3'e göre yeniden
yetkilendirilip dağıtılır → yeni sürüm kurulur → eski sertifika kaldırılır.
