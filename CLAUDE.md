# CLAUDE.md — TIMING CONTROL CENTER

IPICO Elite RFID yarış zamanlama yazılımı (C# / .NET 10, WPF). Ayrıntılı bağlam: `PROJECT_CONTEXT.md`, mimari: `ARCHITECTURE.md`, görev durumu: `TASKS.md`, test geçmişi: `TEST_REPORT.md`, sürüm notları: `CHANGELOG.md`.

## İletişim
- Her zaman **Türkçe**, adım adım yanıt ver. Kullanıcı ileri düzey yazılımcı olmayabilir.
- Raporda **tamamlanan** ile **doğrulanmamış** işleri ayrı listele. Derlenmemiş / sınanmamış kodu test edilmiş gibi sunma.
- Güncellemeden sonra programı açmayı teklif etme, kendiliğinden başlatma. Yalnızca en yeni EXE'nin adını söyle (`dist\TimingControlCenter-<sürüm>.exe`). Kullanıcı kendisi açar.
- Kullanıcı "değişen bir şey yok" derse önce hangi sürümü açtığını kontrol et: `%LOCALAPPDATA%\TimingControlCenter\kayitlar\tcc-YYYYMMDD.log` içindeki "Uygulama başladı (vX)" satırı. Eski test derlemeleri (`%LOCALAPPDATA%\tcc-b`, `tcc-b6`) silinmez ama kullanıcıyı her zaman `dist` klasörüne yönlendir.

## Kesin kurallar (kullanıcı tarafından konuldu)
- Reader tarafından üretilen orijinal zaman bilgilerini koru.
- Ham chip okumalarını silme veya değiştirme.
- Gerçek yarış verilerini silme.
- Simülasyon verileriyle gerçek verileri kesin olarak ayır.
- Doğrulanmamış donanım komutları gönderme. Reader firmware ayarlarını değiştirme.
- RDP veya reader portlarını doğrudan internete açma.
- Parolalar ve API anahtarları açık metin olarak saklanmamalı.
- Doğrulanmamış bağlantıları Online olarak gösterme. Tamamlanmamış fonksiyonları çalışıyormuş gibi gösterme.
- Henüz sunucu kurma; VPS satın alınmasını isteme; Web Admin geliştirmesine başlama.
- Kullanıcı onay vermeden bir sonraki kritik geliştirme fazına geçme.
- Hataları ayrıntılı şekilde kaydet. Modüler mimari kullan. Her modül için otomatik testler oluştur.
- **Kullanıcının talep etmediği yeni özellikleri kendiliğinden geliştirme.**

## Geliştirme sırası
Geliştirme gerçek yarış organizasyonunun sırasıyla ilerler: 1 Tag List, 2 yeni yarış, 3 başlangıç listesi/eşleştirme, 4 mesafe/kategori, 5 parkur/kontrol noktaları, 6 reader/bilgisayar, 7 donanım testi, 8 yarış başlangıcı, 9 canlı geçişler, 10 finish/sonuç, 11 sonuç düzeltme, 12 Excel/PDF, 13 merkezi sunucu. Sonraki aşamaları kullanıcı anlatır; aşama kullanıcı onayıyla kapanmadan sonrakine geçme.

Her revizyonda: iş akışını ve modüller arası etkiyi kontrol et, çalışan fonksiyonları bozma, kod tekrarından kaçın, veri bütünlüğünü koru, testleri çalıştır, yeni EXE üret, belgeleri güncelle (CHANGELOG, TASKS, TEST_REPORT, README, PROJECT_CONTEXT).

## Komutlar (PowerShell)
.NET SDK kullanıcı klasöründe; önce ortamı ayarla:
```powershell
$env:DOTNET_ROOT="$env:LOCALAPPDATA\Microsoft\dotnet"; $env:PATH="$env:DOTNET_ROOT;$env:PATH"; $env:TCC_ARTIFACTS="$env:LOCALAPPDATA\tcc-vs"
```
- Derle: `dotnet build TimingControlCenter.slnx -c Debug -v q`
- Test: `dotnet test TimingControlCenter.slnx -c Debug`
- Sürüm EXE: `powershell -ExecutionPolicy Bypass -File .\derle.ps1` → çıktıda "Tamam:" varsa `dist\TimingControlCenter.exe` dosyasını `dist\TimingControlCenter-<sürüm>.exe` olarak kopyala.
- Sürüm numarası: `src\Timing.Desktop\Timing.Desktop.csproj` içindeki `<Version>` (UTF-8, BOM'suz yaz).
- Debug EXE: `%LOCALAPPDATA%\tcc-vs\bin\Timing.Desktop\debug_win-x64\TimingControlCenter.exe`
- Tanılama (yalnızca simülasyon): `--demo 300 --seconds 25 --speed 400 --data-root <klasör>` ile birlikte `--r03 / --r05 / --r06 / --r10 / --r12 <klasör>` (sonuc.txt'de `[OK]` / `[HATA]` satırları), `--scenarios <dosya.txt>` (`GEÇTİ` satırları). Kalıcılık (Revizyon 13, `--demo` OLMADAN, ayrı `--data-root` zorunlu): `--r13-create <klasör>` (gerçek yarış oluşturur, `beklenen.txt` yazar, normal kapanır; `--r13-keep-open` ile açık bekler → dış betik zorla kapatır) ve yeni süreçte `--r13-verify <klasör>` (`dogrulama.txt`). `--ops <klasör>`, `--tabs <klasör>`, `--screenshot <png>`. `--scenarios` ile `--ops` birlikte çalıştırılmaz.

## Git
- Uzak depo: https://github.com/yusufturunc55/timingcontrol (dal `main`).
- `dist/`, yarış dosyaları (`*.tcc`), `ayarlar.json` ve günlükler depoya gitmez (`.gitignore`).
- Commit / push yalnızca kullanıcı isteyince.

## Teknik notlar
- Örtük DataGridColumnHeader / DataGridCell stilleri `DataGrid.ColumnHeaderStyle` / `CellStyle`'ı bastırır; stil sütun düzeyinde verilir (`GridLook.Apply`).
- Veri: yarış dosyaları `%LOCALAPPDATA%\TimingControlCenter\yarislar\gercek|simulasyon\*.tcc` (SQLite, WAL); açılışta `ayarlar.json` → `LastEventPath` otomatik açılır (Revizyon 13). Araç kabuğunda LOCALAPPDATA sanallaştırılmış olabilir; kullanıcının gerçek verisi için tam yolu kullan. Kullanıcı yarış dosyalarını yalnızca KOPYA üzerinde incele.
- Parkur (Revizyon 10, şema 8 `course_points`): mesafe başına nokta sırası ve km; nokta adı/türü fiziksel noktada (ortak). Sonuç motoru parkuru henüz kullanmaz (nokta türleri tüm mesafelere uygulanır).
