# ARCHITECTURE.md — Timing Control Center Mimarisi

Son güncelleme: 2026-12-03 · Uygulama sürümü 0.6.0 (hedef mimari: sürüm 2 — Timing Cloud Web Admin)

Sürüm 2 değişikliği: Merkezi yönetim artık Windows uygulaması (Timing Manager.exe) değil, tarayıcıdan erişilen **Timing Web Admin**. Sunucu Linux VPS üzerinde çalışabilecek biçimde tasarlandı. Yarış yönetimi Web Admin'in içinde.

## 0. Şu anki durum: sürüm 0.5 — sunucusuz yarış yönetim uygulaması

Kullanıcı kararıyla (2026-12-02) sunucu ve Web Admin ertelendi. Var olan program, yarışı tek başına yöneten bağımsız Windows uygulamasıdır. Aşağıdaki hedef mimari (§1 ve sonrası) geçerliliğini korur; v0.2 onun saha tarafındaki çekirdeği ve yarış yönetiminin ilk halidir.

### Katmanlar

```
Timing.Desktop (WPF)  ── yalnızca gösterim: ana pencere, tablo, paneller, iletişim pencereleri, TR/EN metinler
      │
Timing.App            ── EventRuntime: açık yarışın çalışma katmanı (arayüzden bağımsız)
      │                    • reader bağlantılarını yönetir (20+)
      │                    • veri hattı: kuyruk → çözümle → DİSKE YAZ → sonuç motoruna uygula
      │                    • arka planda sonuç hesabı (300 ms'de bir, yalnız değişenler)
      │                    • manuel start / manuel zaman / içe-dışa aktarma
      ├── Timing.Racing     RaceEngine: geçişler, gun/chip time, ara süreler, turlar, sıralama, bilinmeyen chip (saf mantık)
      ├── Timing.Storage    EventDatabase: yarış başına tek SQLite dosyası (.tcc); olay kaydı; ayarlar
      ├── Timing.Reader     ILineTransport (yalnız okur) + ReaderSession (otomatik yeniden bağlanma)
      │       ├── TcpLineTransport      → gerçek IPICO reader
      │       └── ScenarioTransport     → Timing.Simulator (sahte reader)
      └── Timing.Protocol   IPICO satır çözümleme, LRC  ← cihaza özgü tek modül
```

IPICO'ya özgü bilgi yalnızca `Timing.Protocol` içindedir (satır biçimi) ve `TcpLineTransport`'ta (TCP). Başka marka reader ya da IPICO komut desteği, diğer katmanlara dokunmadan eklenir.

### Veri akışı ve dayanıklılık

1. Reader'lardan gelen her satır belleğe alınır ve tek bir işleyiciye sıralanır.
2. İşleyici satırları gruplar halinde çözümler ve **tek işlemde diske yazar** (SQLite WAL, tam eşitleme).
3. Yalnızca diske yazılmış okumalar sonuç motoruna uygulanır. Yazma başarısız olursa ham satırlar hata kaydına dökülür, durum çubuğu "HATA" gösterir, sonuçlara yansıtılmaz.
4. "Kaydet" düğmesi yoktur; her değişiklik anında kalıcıdır.
5. Program çökerse ya da kapanırsa: yarış yeniden açıldığında motor, veritabanındaki ham okumalardan **baştan kurulur**. Sonuçlar ayrıca saklanmadığı için tutarsız kalma olasılığı yoktur.
6. Sonuç motoru okuma sırasından bağımsızdır: aynı okumalar hangi sırayla gelirse gelsin aynı sonucu verir (geç gelen, yeniden oynatılan ya da dosyadan içe aktarılan okumalar için ön koşul).

### Gerçek / simülasyon ayrımı

| Katman | Kural |
|---|---|
| Dosya | Veri sınıfı `.tcc` dosyasının içinde yazılıdır; değiştirme girişimi reddedilir |
| Klasör | `yarislar\gercek\` ve `yarislar\simulasyon\` |
| Taşıyıcı | `EventRuntime.CreateTransport`: GERÇEK → yalnız `TcpLineTransport`; SİMÜLASYON → yalnız `ScenarioTransport`. Başka yol yok |
| Örnek veri | Sahte sporcu/reader seti yalnız simülasyon yarışına yüklenebilir |
| Arayüz | Simülasyonda kalıcı turuncu bant; başlıkta sınıf etiketi |
| Dışa aktarma | Her satırda `GERCEK` / `SIMULASYON` sütunu |

### Arayüz katmanı (sürüm 0.4)

| Dosya | Sorumluluk |
|---|---|
| `App.xaml.cs` | Kompozisyon kökü (DI kapsayıcısı: `DataPaths`, `AppLog`, `Dispatcher`, `MainViewModel`, `MainWindow`), tema yükleme, hata yakalama, tanılama seçenekleri |
| `MainViewModel.cs` | Ana ekranın durumu (MVVM): satırlar, kartlar, reader listesi, canlı geçişler, uyarılar, süzgeçler, durum çubuğu. Arka plandan gelen bildirimler kuyruklanır, 250 ms'de bir toplu uygulanır |
| `MainWindow.xaml` | Yerleşim: başlık, operasyon menüsü, sol navigasyon, yarış paneli, beş sekme, sağ panel, durum çubuğu |
| `MainWindow.xaml.cs` | Tablo kurma (dinamik sütunlar, sıralama, tercihlerin saklanması), navigasyon, sekmeler, sağ tık menüsü |
| `MainWindow.Dialogs.cs` | İletişim pencereleri (yarış, reader, sporcu, veri, raporlar, hakkında) |
| `MainWindow.Diagnostics.cs` | Yalnız komut satırı tanılaması (ekran görüntüsü, pencere ve senaryo sınamaları) |
| `Rows.cs` | Satır modelleri ve sütun tanımları (yansımasız hızlı sıralama) |
| `Theme.cs`, `Styles.xaml` | Tasarım sistemi (DESIGN_SYSTEM.md) |
| `SettingsWindow.cs` | Ayarlar |
| `Loc.cs` | Türkçe / İngilizce metinler |
| `OpsWindows.cs` | (0.5) Bağımsız operasyon pencerelerinin yöneticisi ve ortak iskeleti: sahipsiz, görev çubuğunda, tek kopya, oturum içinde son konumu hatırlar; ana pencereyle kapanır. Reader / bilgisayar durum kuralları (`OpsStatus`) |
| `ReaderManagerWindow.cs` | (0.5) Reader Yönetimi tablosu ve kontrol noktası düzenleyicisi |
| `ReaderDashboardWindow.cs` | (0.5) Reader başına dashboard ve Genel Dashboard |
| `LivePassesWindow.cs` | (0.5) Canlı Geçişler; `Timing.App.LivePassTracker` ile çalışır. (0.6) Sekmeler: Koşu Listesi, Canlı Geçişler, Bilinmeyen Chipler |
| `ImportWindows.cs`, `ExportDialog.cs` | (0.6) Tag List veri kontrolü, sporcu içe aktarma/eşleştirme, sonuç dışa aktarma |

Canlı Geçişler: `EventRuntime.ResultsChanged` → değişen sporcu kimlikleri kuyruğa → `LivePassTracker.Update` (sporcu + nokta başına geçiş sayısı artarsa yeni satır). Geçiş = tag cooldown ile birleştirilmiş okumalar; tekrar eden ham okumalar satır üretmez, ham kayıtlar değişmez. Finish satırı yalnızca motorun `FinishTime` ile kabul ettiği geçiş için "geçerli"dir. Start okuması yoksa onaylı kural: chip time = gun time, `ChipStartMissing` ile işaretli (ekranda "*").

Bilgisayar durumu: Timing Agent olmadığı için uzak saha bilgisayarı **doğrulanamaz** ve Online gösterilmez; yalnızca adı/IP'si bu bilgisayarla eşleşen kayıt Online olur.

### Tag List, sporcu eşleştirme ve dışa aktarma (sürüm 0.6, Revizyon 03)

| Katman | Dosya | Sorumluluk |
|---|---|---|
| Racing | `Tabular.cs` | `TabularReader`: metin (kodlama + ayırıcı algılama, kullanıcı değiştirebilir) ve bağımlılıksız `.xlsx` okuyucu (ilk sayfa; paylaşılan/satır içi metin, sayı, tarih biçimi; sayı olarak saklanan hücre işaretlenir). Eski `.xls` açık mesajla reddedilir |
| Racing | `TagListAnalysis.cs` | `ChipIds` (geçerli chip = 12 hex; karşılaştırma anahtarı büyük harf, metin korunur), `TagListAnalyzer`: kullanıcının sütun eşleştirmesiyle sayım, tekrar, çakışma, geçersiz/boş; tekil liste |
| Racing | `AthleteImport.cs` | `AthleteSheet` (sütun önerisi yalnızca bilinen başlık adlarından, satır denetimi), `AthleteMatcher` (göğüs numarasıyla plan; satır sırası kullanılmaz; çakışma/tekrar/geçersiz satırlar plana girmez; ek eşleştirme listesi) |
| Racing | `TrueTypeFont.cs`, `PdfWriter.cs` | Bağımlılıksız PDF: Windows yazı tipinden (Arial; yoksa Segoe UI / Tahoma) alt küme gömme, Identity-H + ToUnicode (Türkçe karakterler aranabilir/kopyalanabilir), resim (logo) |
| Storage | `EventDatabase.cs` | Şema 5: `athletes.birth`; `tag_list_approvals` ve `tag_list_entries` (UPDATE/DELETE tetikleyicilerle engelli). Onay ve yeni kayıtlar tek işlemde |
| App | `EventRuntime.cs` | `ApproveTagList` (analiz saklanan özgün baytlardan yeniden yapılır; zaten kayıtlı chip/göğüs no değiştirilmez), `PlanAthleteMatch`, `ApplyAthleteMatch`; ikisi de sonunda `Rebuild()` → tüm ham okumalar yeniden değerlendirilir |
| App | `ResultExport.cs` | Kapsam seçimi, sonuç tablosu, `.xlsx` ve PDF yazımı |
| Desktop | `ImportWindows.cs` | Tag List Veri Kontrolü, İçe Aktar (sütun eşleştirme → eşleştirme sonucu, düzenlenebilir satırlar), ek eşleştirme listesi |
| Desktop | `ExportDialog.cs` | Biçim → kapsam → sayı önizlemesi → dosya adı/klasör |

Koşu listesi ayrı bir tablo değildir: `athletes` tablosunun kendisidir. Tag List onayı, sporcu bilgisi boş "yalnız chip" kayıtları (`Athlete.IsChipOnly`) oluşturur; sporcu listesi eşleşince aynı kayıt güncellenir (göğüs numarasız kayıt açık chip ile eşleşirse sporcuya birleştirilir). Böylece aynı chip listede iki kez bulunamaz.

Pencereler iş kuralı içermez; tüm değişiklikler `EventRuntime` üzerinden yapılır (salt okunur mod, veri sınıfı ayrımı, kayıt ve olay günlüğü orada uygulanır). Simülasyon senaryoları (`SimulateDisconnect`, `InjectUnknownChips`) yalnızca SİMÜLASYON yarışında çalışır; gerçek yarışta reddedilir.

### Ayarların kapsamı ve saklandığı yer

| Kapsam | Nerede saklanır | Örnek | Kod |
|---|---|---|---|
| Genel (bilgisayar) | `%LOCALAPPDATA%\TimingControlCenter\ayarlar.json` | Dil, zaman biçimi, tema, yedekleme, varsayılanlar | `AppSettings` |
| Yarışa özel | Yarış dosyası (`meta`, `races`, `points` tabloları) | Tag cooldown (yarış / mesafe / kontrol noktası), start saatleri | `EventDatabase`, `EventRuntime.SetCooldown` |
| Reader'a özel | Yarış dosyası (`readers` tablosu) | IP, port, cihaz kimliği, akış türü, otomatik bağlantı, zaman aşımı | `ReaderConfig` |

Ayarlar penceresi (`SettingsWindow`) genel ayarların bir **taslağı** üzerinde çalışır: Uygula tüm alanları doğrular, etkin yarışta riskli değişiklikleri reddeder, yarışa özel değerleri çalışma katmanı üzerinden yazar, ardından taslağı kaydedip çalışan uygulamaya uygular (`MainViewModel.ApplySettings`). İptal hiçbir şeyi değiştirmez. Gösterim ayarları (`TimeFormat.Display`) yalnızca ekran metinlerini etkiler; dışa aktarma ve kayıtlar sabit, tam çözünürlüklü biçimi kullanır.

Tema: renk fırçaları açılışta seçilen temaya göre üretilir (`Theme.cs`), stiller (`Styles.xaml`) onların üzerine yüklenir. Yarış dosyası şeması sürümlüdür (`schema_version`); eski dosyalar açılırken yalnızca sütun eklenerek yükseltilir, daha yeni şemalı dosya açılmaz.

Yedekleme: SQLite çevrimiçi yedekleme ile kayıt sürerken tutarlı kopya (`EventDatabase.BackupTo`); zaman damgalı dosyalar, yarış başına en yeni N yedek saklanır; geri yükleme her zaman yeni bir yarış dosyası oluşturur (`BackupManager`).

### Performans tasarımı

| Konu | Çözüm | Ölçüm (TEST_REPORT) |
|---|---|---|
| 10 milyon ham okuma | Tam sayı zaman damgaları, tek dizin (chip), gruplu yazma | 154.000 satır/sn; 1,1 GB |
| 100.000 sporcu | Bellekte sporcu başına küçük durum; yalnız değişenler yeniden hesaplanır | Tam hesap 290 ms; artımlı 0,2 ms |
| Büyük tablo | Satır ve sütun sanallaştırma; metinler istendiğinde üretilir; yansımasız hızlı sıralama | 100.000 satırda sıralama 0,1–0,3 sn |
| Arayüzün donmaması | Veri hattı ve hesap arka planda; arayüz 250 ms'de bir toplu güncellenir; canlı yeniden sıralama yok | Akış sırasında bekleyen satır 0 |
| 20 reader | Reader başına bağımsız oturum, ortak tek yazıcı | 1.000.000 satır kayıpsız |

### İleriye dönük genişleme noktaları

| Gelecek ihtiyaç | Bugünkü karşılığı |
|---|---|
| Timing Agent (Windows Service) | `EventRuntime` arayüzsüz çalışır; servis onu doğrudan barındırır |
| Sunucuya onaylı aktarım | Her ham kaydın kesintisiz `local_seq` numarası ve oturum kimliği var; "teslim edildi" bilgisi ayrı tabloda tutulacak |
| Web Admin | Sonuç kuralları `Timing.Racing`'de; web tarafında yeniden yazılmayacak |
| Reader komutları (saat, replay) | Ayrı bir komut arayüzü olarak eklenecek; `ILineTransport` salt okunur kalacak |
| Kaçan veriyi reader dosyalarından kurtarma | Motor sıra bağımsız; içe aktarılan okumalar aynı hattan geçer |
| Web servisleri, display/skor ekranları | `EventRuntime.ResultsChanged` olayı yayın noktasıdır |

Gerçekleşen kod yapısının ilk plandan farkları: `Timing.Storage.Local` → `Timing.Storage`; `Timing.Reader.Simulator` → `Timing.Simulator`; `Timing.Race` → `Timing.Racing`; ayrı "IPICO Reader Test.exe" yerine tek `Timing.Desktop`; yeni `Timing.App` katmanı.

### Merkezi sunucu — ilk aşama (Revizyon 56, sürüm 0.11.4)

`src/YBT.Server` (ASP.NET Core 10, Linux x64, PostgreSQL). Windows uygulamasından bağımsızdır: Timing.* projelerine başvurmaz. Yarış zamanlaması yerel SQLite ve ana makinedeki reader'larla sunucusuz çalışır.

- Şimdilik yalnızca sağlık, veritabanı denetimi, sürüm, çalışma süresi, UTC saat ve kayıtlar var.
- Sunucu yalnızca `127.0.0.1:5080` adresinde dinler; PostgreSQL'e yalnızca localhost'tan bağlanır.
- Parola systemd `LoadCredential` ile verilir.
- Genişleme noktaları (henüz yok): `/api/v1` altında Web Admin, cihaz envanteri ve yönetimi, Agent bağlantıları, canlı chip aktarımı, çevrimdışı senkronizasyon, uzaktan yönetim, SIM router'lı reader'lar.
- Dış erişim; kimlik doğrulama, HTTPS ve Nginx ters vekil ile ayrı bir revizyonda, kullanıcı onayıyla eklenir.

### Kurum içi kod imzalama (Revizyon 67, sürüm 0.12.6)

```
 sertifika\YBT-CodeSigning.cer (genel) ──parmak izi──► CurrentUser\My (özel anahtar, dışa aktarılamaz)
 derle.ps1 8/9: YBT.exe imza ─► client-paketle: yük EXE/DLL (NotSigned → imza, Valid → koru) ─► Setup imza
   ─► guvenlik-denetimi: Test-YbtSignature (bütün? imzalayan? SHA-256? | güven ayrı) ─► client-teslim ─► C:\YBT-Client-Deploy
```

### Client paketi ve Smart App Control (Revizyon 66, sürüm 0.12.5)

```
 client-paketle.ps1: publish (tek dosya, IncludeNativeLibrariesForSelfExtract=false) ─► yük ağacı = program klasörü
     kök: YBT.Client.exe + WPF DLL'leri (Microsoft imzalı) + e_sqlite3.dll · Agent\: YBT.Agent.exe + e_sqlite3.dll
   ─► her .exe/.dll: Valid → koru · NotSigned → imzala (sertifika varsa) · diğer → DURDUR ─► payload.zip + payload.sha256 ─► Setup ─► imza
 Setup: yol kuralı (yalnızca kök / Agent\, .exe/.dll) ─► .yeni ─► .eski yedek ─► kopya ─► servis başlat + IPC
     başarısız → CodeIntegrity 3077/3033 oku (yalnızca okur) ─► geri al (yeni kurulumda servis sil) ─► KURULUM BAŞARISIZ
```

### Hızlı / hassas reader saat eşitleme (Revizyon 65, sürüm 0.12.4)

```
 EventRuntime.SyncReaderClockAsync ─► reader IP kilidi (+ en çok 4 paralel) ─► ControlSession (açık bağlantı, 60 sn boşta kapanır; help önbelleği)
   ├─ paralel: ReferenceClock.RefreshPreciseAsync(4) ─► ReferenceTimeline (NTP → Stopwatch zaman çizgisi, yaş belirsizliği)
   └─ ReaderClockSynchronizer: önce ölçüm (pencere ölçümü ≤60 sn ya da zamanlı saniye geçişi) ─► gerekirse ince ayar
        ─► |fark|+yarı genişlik ≤ 50 ms → DEĞİŞTİRME ─► değilse setdate @ (saniye sınırı − öğrenilen gecikme) ─► doğrulama ─► en çok 1 düzeltme
 Her komuttan önce bekleyen veri atılır (reader yanıtları bütün bağlantılara yazar); istenmeyen yanıt → ölçüm reddi.
```

### Paket güvenliği ve kod imzalama (Revizyon 64, sürüm 0.12.3)

```
 derle.ps1 8. aşama: YBT.exe yayın ─► imza (tools\imza.ps1; yalnızca gerçek sertifika) ─► client-paketle.ps1:
     Client / Agent yayın ─► imza ─► payload.zip + payload.sha256 ─► Setup (gömülü) ─► imza
 ─► guvenlik-denetimi.ps1: dosya bilgisi, simge, Authenticode, Defender taraması (salt okunur)
 YBT-Client-Setup.exe (yönetici): yük SHA-256 (bellekte) ─► Program Files\YBT Client\*.yeni ─► servis durdur ─► değiştir ─► SCM servis ─► IPC doğrulama
     (%TEMP% yok, geçici klasörden çalıştırma yok; SURUM.txt imza durumu = WinVerifyTrust)
```

### Reader saati: IPICO 9999 kontrol portu (Revizyon 63, sürüm 0.12.2)

```
 YBT.exe ── veri bağlantısı (10000 / 10200, yalnızca okur) ───────────────► IPICO Elite
    │        (Revizyon 63: reader alt ağındaki yerel adresten — Ethernet)        ▲
    └─ Zamanı Eşitle ─► IpicoControlClient ── ayrı TCP 9999 ── help / getdate / setdate (yalnızca bunlar)
            │  ReaderClockProbe: getdate saniye geçişi → kesin aralık (belirsizlik ≈ gidiş-dönüş)
            │  ReferenceClock (NTP) ya da onaylı bilgisayar saati
            └─ SyncReaderClockAsync: aktif yarış engeli → help denetimi → ölç → setdate (saniye sınırında, saat dilimi korunur) → yeniden ölç
               → günlük + YBT.db meta reader_clock_operations_r63 (ham okuma / sonuç değişmez)
```

### Saha bilgisayarı: YBT Client ↔ YBT Agent (Revizyon 62, sürüm 0.12.0)

```
 YBT-Client-Setup.exe (yönetici, gömülü payload.zip) ──► C:\Program Files\YBT Client\{YBT.Client.exe, Agent\YBT.Agent.exe}  (kullanıcıya salt okunur)
        │ servis kaydı (SCM)                         └─► kısayollar, Program Ekle / Kaldır, kurulum.json
        ▼
 YBTAgent Windows servisi (LocalService + NT SERVICE\YBTAgent SID, otomatik, 5/30/60 sn yeniden başlatma)
   AgentRuntime ── agent.lock (tek örnek) ── AgentIdentityStore (Config\agent-id.json; GUID + MachineGuid özeti)
        │          ── AgentConfigStore (Config\agent.json; sunucu adresi, gizli bilgi yok) ── LocalStore (Data\agent.db, boş)
        │          ── ServerHealth (/health/ready, /health/live; HTTPS, HTTP yalnızca yerel geliştirme)
        │  C:\ProgramData\YBT\Agent (ACL: SYSTEM / Yöneticiler / servis)
        ▼
 named pipe YBT.Agent.v1 (ACL; ağ reddedilir; yönetim işlemi = yükseltilmiş yönetici, kimlik Win32 belirtecinden)
        ▲
 YBT.Client.exe (WPF, kullanıcı oturumu, bildirim alanı) ── yetki reddinde kendi kopyası UAC ile --set-server / --complete-setup
 Gelecek (R63+): eşleştirme kodu → cihaz anahtarı (DeviceKeyStore, DPAPI) → heartbeat / reader / chip aktarımı Agent'ta
```

### Envanter ekranı ve değişiklik bildirimi (Revizyon 61, sürüm 0.11.9)

```
 CentralInventorySync.StateChanged ──► MainViewModel.WatchCentralSync (adres | önbellek | içerik özeti | revizyon değişti mi?)
                                            │ evet → günlük + CentralInventoryUpdated (Dispatcher)
                                            ├──► InventoryWindow.ReloadData (Bilgisayarlar / Reader'lar, sayılar)
                                            └──► SetupWizardWindow (Reader adımındaysa Reload; yarış kayıtları değişmez)
 Ayarlar / Envanter penceresi / sihirbaz: aynı servis + Settings.CentralServerUrl (Ayarlar senkronizasyonu adresi önce kaydeder)
```

### Merkezi envanter senkronizasyonu (Revizyon 60, sürüm 0.11.8)

```
 Web Admin (YBT.Server) ──GET /api/v1/inventory/snapshot (Bearer inventory:read, ETag)──► CentralInventorySync (Timing.App, arka plan, tek istek)
                                                                                              │ yalnızca tam + doğrulanmış yanıt
                                                                                              ▼
                       %LOCALAPPDATA%\YBT\merkezi-envanter\<adres özeti>.json (atomik; hata → eski sağlam önbellek kalır)
                                                                                              │
 cihaz-envanteri.json (yerel) ──► DeviceInventory.WithCentral(önbellek) ──► kurulum sihirbazı seçimi ──► YBT.db (reader DeviceId merkezi:<GUID>, meta central_computer_uids)
```

- Anahtar: `CentralSecretStore` (DPAPI CurrentUser + ek entropi, sunucu adresinin SHA-256 özetiyle ayrı kayıt). Ayar dosyasında / günlükte / önbellekte yok.
- Senkronizasyon yarış veritabanlarına, reader oturumlarına, ham okumalara dokunmaz; yarış seçildiği andaki ad / IP / port'u saklar.
- Merkezi kayıtlar salt okunur; yerel kayıtlarla ad / IP benzerliğinden birleştirilmez. Devre dışı merkezi cihaz yeni seçimde reddedilir (`AssignInventoryDevices`).

### Docker sunucu altyapısı (Revizyon 59, sürüm 0.11.7)

```
 Tarayıcı / YBT.exe ──http──► 127.0.0.1:8088 (Nginx, "web" ağı)
                                   │  "ic" ağı (internal, internet yok)
                                   ▼
                              ybt-server:5080 (YBT.Server, uid 1654) ──► postgres:5432 (ybt_app; volume pgdata)
```

- Yalnızca Nginx port yayınlar (127.0.0.1). YBT.Server container modunu yalnızca yapılandırma + gerçek container koşulu birlikteyken açar; Windows / systemd kurulumunun yerel adres kuralları değişmedi.
- Parolalar Docker secret dosyası (`/run/secrets/...`); YBT.Server `Ybt:Database:PasswordFile` ile okur.
- Geliştirme ve test ayrı Compose projeleri (ayrı volume, ağ, port, parola). Üretim farkları `compose.uretim.yaml` (imaj taşınır, sunucuda derlenmez).
- YBT.exe → sunucu: yalnızca yapılandırılabilir adres ve salt okunur sağlık denetimi; veri akışı yok (Agent / senkronizasyon sonraki onaylı aşamalar).

### Web Admin ve merkezi cihaz envanteri (Revizyon 58, sürüm 0.11.6)

- `YBT.Server` içinde gömülü Web Admin (aynı süreç, aynı `127.0.0.1:5080`). Katmanlar: `wwwroot` (statik sayfa) → `/api/v1` uç noktaları (`AdminEndpoints`, `ApiGuard`) → servisler (`AuthService`, `InventoryService`, `ApiKeyService`) → `IAdminStore` (`PostgresAdminStore`; testte bellek içi).
- PostgreSQL şeması sürüm numaralı geçişlerle (`Database/Migrations.cs`, `ybt_schema_migrations`), yalnızca ekleme.
- Envanter dışa açılan tek okuma noktası `GET /api/v1/inventory/snapshot` (oturum ya da `inventory:read` API anahtarı). Windows YBT ile eşitleme ve Agent bağlantıları sonraki revizyonlarda, kullanıcı onayıyla.

## 1. Genel bakış (hedef mimari)

```
 SAHA (lokasyon başına 1 set, toplam 20)              MERKEZ (önce yerel, sonra Linux VPS)        KULLANICILAR
┌─────────────────────────────────────────┐
│ IPICO Elite Reader                      │
│   10000 ham akış ─┐                     │        ┌──────────────────────────────────┐
│   10200 FS/LS ────┤ yerel Ethernet      │        │ Ters vekil (HTTPS/TLS, 443)      │      Bilgisayar
│   9999 kontrol ───┤ (internete KAPALI)  │        ├──────────────────────────────────┤      Tablet
│   FTP kayıt dosyaları                   │        │ Timing Server (ASP.NET Core)     │      Telefon
│                   ▼                     │  TLS   │  • Agent API (veri kabul + onay) │  TLS   │
│ Windows PC — Timing Agent.exe           │───────▶│  • Canlı kanal (SignalR)         │◀───────┘
│   Reader bağlantı katmanı               │  443   │  • Komut yönetimi + denetim kaydı│  tarayıcı
│   Ayrıştırıcı + LRC denetimi            │◀───────│  • Kimlik doğrulama / yetki      │
│   Yerel SQLite (kalıcı)                 │ komut  │  • Timing Web Admin (web arayüz) │
│   Gönderim kuyruğu + onay takibi        │        ├──────────────────────────────────┤
│   Komut yürütücü (izin listeli)         │        │ PostgreSQL  +  Yedekleme         │
└─────────────────────────────────────────┘        └──────────────────────────────────┘
```

Temel ilkeler:

1. **Bağlantıyı her zaman saha başlatır.** Agent sunucuya dışarı yönlü (443/TLS) bağlanır. Sahada internete açık port yoktur; reader portları yalnızca yerel kabloda kalır.
2. **Önce diske, sonra ağa.** Her okuma önce yerel SQLite'a yazılır, sonra gönderilir. İnternet ya da sunucu olmasa da ölçüm sürer.
3. **Ham veri değişmez.** Reader'dan gelen satır karakteri karakterine saklanır.
4. **Reader'a yazan her şey izin listesinden geçer.** Bilinmeyen komut gönderilemez; yıkıcı komutlar kodda yoktur.
5. **Sunucu taşınabilir.** Aynı paket yerelde de VPS'te de çalışır; fark yalnızca ayar dosyasındadır.

## 2. Bileşenler

| # | Bileşen | Tür | Görev |
|---|---|---|---|
| 1 | IPICO Reader Test.exe | Windows masaüstü (WPF) | Tek reader'a bağlanma, ham akışı izleme, LRC doğrulama, salt okunur sorgular |
| 2 | Timing Agent.exe | Windows Service + küçük durum penceresi | Reader ile sürekli haberleşme, yerel kayıt, sunucuya aktarım, komut yürütme |
| 3 | Timing Server | ASP.NET Core, Linux'ta çalışabilir | Cihaz kimliği, veri kabulü, komut yönlendirme, veritabanı, yedekleme |
| 4 | Timing Web Admin | Web uygulaması (Timing Server tarafından sunulur) | Canlı panel, cihaz kontrolü, yarış yönetimi, sonuçlar, kullanıcılar, ayarlar |

Agent'ın Windows Service olmasının nedeni: kullanıcı oturumu kapansa da, pencere kapatılsa da okuma sürer; Windows açılınca kendiliğinden başlar.

## 3. Kod yapısı (modüler)

```
src/
  Timing.Protocol/          IPICO kayıt ayrıştırma, LRC, komut çerçevesi (donanımsız test edilir)
  Timing.Reader/            TCP bağlantı, yeniden bağlanma, akış okuma, komut izin listesi
  Timing.Reader.Simulator/  Sahte reader (test ve eğitim; gerçek veriden kesin ayrılır)
  Timing.Storage.Local/     Agent SQLite şeması, gönderim kuyruğu
  Timing.Contracts/         Agent ↔ Server ↔ Web mesaj tanımları (sürümlü)
  Timing.Agent/             Windows Service
  Timing.Server/            ASP.NET Core: API, canlı kanal, kimlik, komut, yedekleme
  Timing.Server.Data/       PostgreSQL şeması ve geçişleri (migrations)
  Timing.Race/              Yarış, nokta, sporcu-chip, geçiş, sonuç hesabı (saf mantık)
  Timing.WebAdmin/          Web arayüzü
  Timing.ReaderTest/        WPF test uygulaması
tests/                      Her modül için ayrı test projesi
deploy/                     Docker Compose, ters vekil ayarı, yedekleme betikleri
```

## 4. Teknoloji değerlendirmesi

| Konu | Öneri | Gerekçe |
|---|---|---|
| Dil / çatı | C# / **.NET 10 (LTS)** | Kasım 2028'e kadar destekli; Windows ve Linux'ta aynı kod |
| Reader Test, Agent | WPF + Windows Service | Windows x64 tek dosya EXE |
| Sunucu | ASP.NET Core | Linux VPS'te sorunsuz çalışır |
| Canlı haberleşme | SignalR | Tarayıcı ve agent için çift yönlü; kopunca otomatik yeniden bağlanır |
| Veri aktarımı | HTTPS üzerinden onaylı toplu gönderim | Veri bütünlüğü canlı kanala emanet edilmez (bkz. §6) |
| Saha veritabanı | SQLite | Kurulumsuz, elektrik kesintisine dayanıklı |
| Merkez veritabanı | PostgreSQL | Benzersizlik kısıtları, yedekleme araçları olgun |
| Web Admin arayüzü | **Blazor** (öneri; Faz 7 başında kesinleşecek) | Arayüz de C# olur, tek dil; duyarlı (responsive) koyu tema. Alternatif: React |
| Ters vekil + TLS | Caddy (öneri) | Sertifikayı kendisi alır ve yeniler |
| Paketleme | Docker Compose | Yerelde ve VPS'te aynı tarif |
| Excel dışa aktarma | Sunucuda .xlsx üretimi | Tarayıcıdan indirilir |

Web Admin telefon ve tablette de kullanılacağı için: tek sütuna inen düzen, büyük dokunma hedefleri, kritik komutlarda yanlış dokunmaya karşı ikinci onay.

## 5. Yerelden VPS'e taşınabilirlik

| Aşama | Sunucu nerede | Adres | TLS |
|---|---|---|---|
| A — Geliştirme | Geliştirme bilgisayarında (`localhost`) | `https://localhost:…` | Geliştirme sertifikası |
| B — Ofis içi deneme | Ofisteki bir bilgisayarda, yerel ağda | `https://<yerel-ad>` | Kendi imzaladığımız sertifika |
| C — Üretim | Linux VPS (Ubuntu LTS) | `https://<alan-adı>` | Otomatik genel sertifika |

Taşınabilirliği sağlayan kurallar:

- Tüm ortam farkları (veritabanı adresi, alan adı, gizli anahtarlar, yedek klasörü) **ayar/ortam değişkeni**dir; kodda sabit adres yoktur.
- Agent'ta sunucu adresi tek bir ayardır; yerelden VPS'e geçiş agent'ta tek satır değişikliktir.
- Sunucu Windows'a özgü hiçbir şey kullanmaz (dosya yolu, servis, kayıt defteri).
- Veritabanı şeması geçiş betikleriyle (migrations) kurulur; boş bir PostgreSQL'e aynı komutla uygulanır.
- Veri taşıma: PostgreSQL yedeği al → VPS'te geri yükle. Bu adım yedekleme sisteminin kendisidir, ayrıca denenmiş olur.
- VPS ve alan adı ancak Aşama C'de gerekir. **O zamana kadar satın alma gerekmez.**

## 6. Veri modeli — zamanların ayrılması

Her okuma için saklanan alanlar:

| Alan | Kaynak | Açıklama |
|---|---|---|
| `raw_line` | Reader | Gelen satırın tamamı, değiştirilmeden |
| `stream` | Agent | `raw` (10000), `fsls` (10200), `replay`, `ftp_import` |
| `reader_time` | Reader | Ham satırdan çözülen geçiş zamanı (reader saati) |
| `pc_received_utc` | PC | Satırın PC'ye ulaştığı an (UTC) |
| `pc_monotonic_ticks` | PC | Saat ayarından etkilenmeyen sayaç |
| `server_received_utc` | Sunucu | Sunucuya ulaştığı an |
| `lrc_ok` | Agent | Hatalı satır **silinmez**, işaretlenir |
| `agent_id`, `reader_key`, `session_id`, `local_seq` | Agent | Kaynak kimliği ve kesintisiz sıra numarası |
| `data_class` | Agent | `REAL` veya `SIM` — sonradan değiştirilemez |

Reader zamanı hiçbir zaman PC ya da sunucu zamanıyla "düzeltilmez". Saat farkı ayrı ölçüm olarak tutulur; düzeltme gerekiyorsa sonuç hesabı katmanında, kayıt altına alınarak yapılır.

Yarış verileri (yarış, nokta, sporcu, chip eşleme, sonuç) ham okumalara **başvurur**, onları kopyalamaz ya da değiştirmez. Bir okumanın sonuca dahil edilmemesi "geçersiz sayıldı" işaretiyle ve gerekçesiyle yapılır; satır silinmez.

## 7. Veri teslimi ve tekrar kayıt önleme

- Agent her kaydı `(agent_id, local_seq)` ile numaralar.
- Kayıtlar gruplar halinde gönderilir. Sunucu grubu PostgreSQL'e **kalıcı yazdıktan sonra** "şu numaraya kadar aldım" onayı döner.
- Agent yalnızca onay gelenleri "teslim edildi" işaretler; onay gelmezse aynı grubu yeniden yollar.
- Sunucuda `(agent_id, local_seq)` benzersizdir; yeniden gelen grup ikinci kez eklenmez.
- **Tekrar önleme chip numarasına ya da zamana bakmaz.** Aynı chip'in iki geçişi iki ayrı kayıttır.
- Agent'taki kayıtlar teslimden sonra da silinmez.

Üç katmanlı güvence: (1) canlı akış → SQLite, (2) reader içi `replay_start`, (3) reader FTP kayıt dosyaları.

## 8. Durum izleme: Agent ve Reader ayrı

Web Admin her cihaz için iki ayrı durum gösterir:

| Gösterge | Kaynağı | Değerler |
|---|---|---|
| Agent durumu | Agent ↔ sunucu bağlantısı ve kalp atışı | Çevrimiçi / Çevrimdışı (son görülme zamanı) |
| Reader durumu | Agent'ın reader bağlantısı | Bağlı ve veri geliyor / Bağlı ama sessiz / Bağlı değil / Bilinmiyor (agent çevrimdışı) |
| Aktarım durumu | Agent kuyruğu | Bekleyen kayıt sayısı, son onaylanan sıra numarası |
| Saat durumu | Agent ölçümü | Reader–PC farkı, PC–sunucu farkı, son ölçüm zamanı |
| Adresler | Agent | Reader IP, PC yerel IP, sunucunun gördüğü genel IP |

Agent çevrimdışıyken reader durumu "Bilinmiyor" gösterilir; son bilinen değer "bağlı" diye gösterilmez.

## 9. Güvenlik

| Konu | Tasarım |
|---|---|
| Reader ağı | Yalnızca saha PC'sine/yerel switch'e bağlı; port yönlendirme yok |
| Şifreleme | Tüm bağlantılar HTTPS/TLS 1.2+; düz HTTP kapalı |
| Agent kimliği | Her agent için benzersiz cihaz kimliği + cihazda üretilen anahtar çifti. İlk kayıt tek kullanımlık kodla ve yönetici onayıyla. Anahtar Windows'ta korumalı saklanır. Çalınan/kaybolan cihazın kimliği Web Admin'den iptal edilir |
| Kullanıcı girişi | Kullanıcı adı + parola (güçlü özetleme), iki adımlı doğrulama, hatalı giriş sınırı, oturum süresi |
| Roller | İzleyici (yalnız görür) · Operatör (yarış, cihaz komutu) · Yönetici (kullanıcı, ayar, yedek) |
| Komutlar | Sunucu → agent komutu imzalı, süreli, tek kullanımlık. Agent izin listesinde olmayanı reddeder. Toplu komutta ikinci onay |
| Denetim kaydı | Kim, ne zaman, hangi cihaza, hangi komutu gönderdi, sonuç ne oldu — arayüzden silinemez |
| Yıkıcı işlemler | `clear_history`, fabrika ayarı, bootloader, bellek yazma: kodda yok |
| Sunucu | Yalnız 443 açık; veritabanı dışarıya kapalı; yönetim erişimi anahtarla; güncellemeler düzenli |

Web paneli internete açık olacağı için saldırı yüzeyi masaüstü uygulamaya göre büyüktür; iki adımlı doğrulama ve giriş sınırlaması bu yüzden zorunlu tutulmuştur.

## 10. Yedekleme

- Günlük tam PostgreSQL yedeği + yarış günlerinde sık aralıklı yedek.
- Yedekler şifrelenir ve sunucudan **farklı bir yere** de kopyalanır.
- Web Admin'de: son yedek zamanı, elle "şimdi yedekle", yedek indirme (yalnız Yönetici).
- Geri yükleme düzenli olarak denenir; denenmemiş yedek, yedek sayılmaz.
- Saha tarafındaki SQLite dosyaları ikinci bağımsız kopyadır.

## 11. Simülasyon ile gerçek verinin ayrılması

- Simülatör yalnızca `SIM` sınıfı kayıt üretir; sınıf bağlantı türünden otomatik belirlenir.
- `SIM` kayıtlar ayrı depoda tutulur; gerçek yarışa `SIM` kaynak bağlanamaz.
- Arayüzde kalıcı "SİMÜLASYON" bandı. Silme yalnızca `SIM` veriler için vardır.

## 12. Agent dayanıklılığı

- Reader bağlantısı: otomatik yeniden bağlanma, "sessiz bağlantı" algılama.
- Sunucu bağlantısı: kopunca artan aralıkla yeniden dener; kuyruk diskte bekler.
- Yeniden bağlanınca boşluk analizi; replay/FTP ile tamamlama önerisi.
- PC: uyku kapalı, yarış sırasında güncelleme yeniden başlatması engelli.
- Disk dolma, saat sıçraması, yazma hatası → yerel ve merkezi alarm.

## 13. Henüz verilmemiş kararlar

| Karar | Ne zaman |
|---|---|
| Web Admin arayüz teknolojisi (Blazor / React) | Faz 7 başı |
| VPS sağlayıcısı, boyutu, alan adı | Aşama C öncesi |
| 10000 ve 10200'ün birlikte dinlenmesi, FS/LS'nin kimde hesaplanacağı | Faz 3 saha verisi |
| Saat senkronizasyon yöntemi ve hedef doğruluk | Faz 4 |
| Başlat/durdur ve buzzer desteği | Cihazda kanıtlanınca |
