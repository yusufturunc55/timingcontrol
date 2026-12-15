# YBT — Regresyon Test Senaryoları

Bu dosya her sürümde çalıştırılan regresyon senaryolarının kalıcı kaydıdır. Özelliklerin listesi ve her özelliğin testleri: `YBT_FEATURES.md`.
Kalite kapısı (`derle.ps1`) ve `Revizyon95OzellikEnvanteriTests` bu dosyada geçerli sürümün başlığını (`## <sürüm> — Revizyon <n>`) arar;
yoksa sürüm üretilmez.

## Her revizyonda zorunlu süreç

**Geliştirmeden ÖNCE**

1. `CLAUDE.md`, `YBT_FEATURES.md`, `REGRESSION_TESTS.md` okunur.
2. `git status` ve `git log` incelenir; kaydedilmemiş değişiklik varsa kimin / hangi revizyonun olduğu belirlenir (silinmez).
3. Değişiklikten etkilenecek özellikler envanterden seçilir (ekran, bileşen ve hesaplama kuralı alanları).
4. Bu özelliklerin regresyon testleri ÇALIŞTIRILIR (başlangıç ölçümü); başarısız olan varsa önce o raporlanır.

**Geliştirmeden SONRA**

1. Yeni testler + etkilenen özelliklerin testleri + ilgili arayüz tanılamaları çalıştırılır.
2. Eski özellikler kontrol edilir: aynı işi yapan BAŞKA ekran var mı (ör. Manuel Derece Girişi ↔ Manuel Derece Ekle)? Davranışları aynı mı?
3. `YBT_FEATURES.md` (durum, son doğrulama, yeni özellik), `docs/OZELLIK_DENETIM_RAPORU.md`, bu dosya (yeni sürüm bölümü), CHANGELOG,
   TEST_REPORT güncellenir.
4. Revizyon dosyaları commit edilir, kalite kapısı KAYDEDİLMEMİŞ DEĞİŞİKLİK OLMADAN çalıştırılır (EXE'ye commit kimliği gömülür; kirli ağaçta
   kimlik "-degisiklikli" ekini taşır ve değişen dosyalar rapora yazılır).
5. Kapı "Tamam:" ile bitmezse sürüm teslim edilmez; `v<sürüm>` etiketi yalnızca geçen kapıdan sonra.
6. Teslim raporu: sürüm, git commit, derleme tarihi, EXE konumu, geçen / başarısız test sayıları, donanım testi bekleyen özellikler, Client /
   Agent / Docker uyumluluğu (`dist\YBT-<sürüm>.kaynak.txt`).

## Otomatik regresyon paketi (kalite kapısı, her sürümde)

| Aşama | İçerik |
|---|---|
| 1 Statik analiz | `[Trait("Kategori","StatikAnaliz")]`: mimari kurallar (`Revizyon49MimariKurallarTests`), özellik envanteri (`Revizyon95OzellikEnvanteriTests`), imza / SAC kuralları |
| 2 Derleme | Release, uyarı = hata |
| 3 Birim | Racing / Protocol / Reader / Storage / Agent / Server testleri |
| 4 Entegrasyon | App.Tests (Revizyon olmayanlar) |
| 5 Regresyon | App.Tests `Revizyon*` (gerçek yarış kopyaları `YBT_R23/R27/R29/R35_REAL` dahil) |
| 6 Arayüz | `tools\arayuz-testleri.ps1` — bütün `--rNN` tanılamaları + Client tanılaması |
| 7 Veri güvenliği | `[Trait("Kategori","VeriGuvenligi")]` |
| 8 Paketleme | YBT.exe, sunucu paketi, Client / Agent / Setup, imza, Defender taraması |
| 9 Sürüm denetimi | csproj = EXE = CHANGELOG = Server = Client / Agent / Setup; EXE kaynak commit'i |

Docker sunucu değişikliğinde ek: `tools\docker-testleri.ps1` (YALNIZCA ybt-test).

## 0.15.4 — Revizyon 95

Kapsam: Manuel Derece Girişi doğrudan düzenleme, ortak START / FINISH adları ve metreleri, özellik koruma sistemi, EXE kaynak izlenebilirliği.

Etkilenen özellikler: F-008, F-027, F-028, F-029, F-033, F-054.

Otomatik:

| Senaryo | Test |
|---|---|
| Ortak START / FINISH 5K / 10K / 21K / 42K: satırlar "START" 0 m ve "FINISH" toplam metre, fiziksel ad ayrı, kilit yok | `Revizyon95ManuelDereceGirisiTests` |
| FINISH +60 sn: START korunur, ara dereceler yeniden hesaplanır, tahmin sonuca girmez, ham chip sayısı aynı, Geri Al, yeniden kaydet, yarışı kapatıp açınca kalıcı | `Revizyon95ManuelDereceGirisiTests` |
| Ortak halıda START doğrudan değişir, FINISH korunur | `Revizyon95ManuelDereceGirisiTests` |
| Değişmeyen gerçek ölçüm milisaniyesini korur; aynı tam saniye değişiklik sayılmaz | `Revizyon95ManuelDereceGirisiTests` |
| Pencerede: göğüs no ile bulma, bütün satırlar Saat / Dakika / Saniye kutularında dolu, "Düzelt…" yok, FINISH değişince ara dereceler turuncu, yetkili onayı olmadan kayıt yok, tek işlem, Gun Time güncel, ham chip aynı, Geri Al, ortak halı START 0 m / FINISH 10.000 m | `--r95` |
| Önceki Manuel Derece Girişi / Ekle / Toplu Derece / Geri Al davranışları | `--r34`, `--r76`, `--r78`, `--r80`, `--r49`, `Revizyon34ManuelDereceTests`, `Revizyon78DereceDuzenlemeTests`, `Revizyon93OrtakStartFinishDereceTests`, `Revizyon80GeriAlOnayTests` |
| Envanter / regresyon dosyası / kural tutarlılığı | `Revizyon95OzellikEnvanteriTests` |

Kullanıcının uygulayacağı elle sınama (gerçek yarış KOPYASINDA):

1. Manuel Zaman → Manuel Derece Girişi; göğüs no yaz, Enter.
2. Bütün satırların (START, ara noktalar, FINISH) Saat / Dakika / Saniye kutularında mevcut dereceyle dolu olduğunu gör.
3. FINISH'in saniyesini değiştir: ara dereceler turuncu ve "Otomatik yeniden hesaplandı" yazmalı; START değişmemeli.
4. Bir ara noktayı elle değiştir, sonra FINISH'i yeniden değiştir: elle değiştirdiğin ara derece korunmalı.
5. Neden + onaylayan yetkili adını yaz, Kaydet: ana tabloda Gun / Mat ve sıra güncellenmeli.
6. Geri Al (onay penceresi → "Evet, Geri Al"): bütün dereceler eski değerlerine (milisaniyesiyle) dönmeli.
7. Ortak START / FINISH mesafesinde bir sporcu aç: ilk satır "START · 0 m", son satır "FINISH · <toplam metre>".

Gerçek donanım gerektiren: yok (bu revizyon reader / saha bilgisayarı davranışını değiştirmedi).

## 0.15.3 — Revizyon 94

Kapsam: Client "Veri portu hatalı" uyarısı — port yapılandırma hatası, bağlantı reddi, ulaşılamama ve veri gelmemesi ayrı.

| Senaryo | Test |
|---|---|
| Port 0 / 9999 → yapılandırma hatası; kapalı port → reddedildi; envanter değişince Agent yeni portu alır ve chip okur | `Revizyon92AktarimTests` |
| Docker: kapalı portla reader, Web Admin'den port düzeltme, kendiliğinden bağlanma | `Revizyon92DockerTests` |

Gerçek donanım gerektiren: SPOR-COM1'de Reader01 / Reader02 veri portu 10000 yapıldıktan sonra chip okuması (kullanıcı).

## 0.15.2 — Revizyon 93

| Senaryo | Test |
|---|---|
| Ortak START / FINISH'te Toplu Derece "Metre sırası hatalı" hatası yok (5K / 10K / 21K / 42K + gerçek kopya) | `Revizyon93OrtakStartFinishDereceTests` |

## 0.15.1 — Revizyon 92

| Senaryo | Test |
|---|---|
| Saha chip okumasının merkeze ve ana YBT'ye aktarımı, mükerrer ayrımı, kesinti | `Revizyon92AktarimTests`, `Revizyon92DockerTests`, `Revizyon92SahaOkumaTests` |

Gerçek donanım gerektiren: gerçek reader + SPOR-COM1 ile uçtan uca aktarım (`docs/SAHA_CHIP_AKTARIM_TESTI.md`).

## Önceki sürümler

0.15.0 ve öncesi için senaryolar `TEST_REPORT.md` (T-nnn kayıtları) ve `YBT_FEATURES.md` regresyon alanlarındadır; her sürümde kalite kapısı
hepsini yeniden çalıştırır.
