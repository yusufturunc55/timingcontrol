# YBT — Özellik Denetim Raporu (eksik, bekleyen ve bozuk özellikler)

Son güncelleme: 2026-12-16 — Sürüm 0.16.6 (Revizyon 107)

Bu rapor `YBT_FEATURES.md` envanterinde durumu "Tamamlandı ve doğrulandı" OLMAYAN her özelliği listeler
(`Revizyon95OzellikEnvanteriTests` denetler: listede olmayan eksik / bekleyen özellik kalite kapısını durdurur).

## 1. Regresyon nedeniyle bozuk özellikler

Şu an envanterde "Regresyon nedeniyle bozuldu" durumunda özellik YOK.

Revizyon 95'te bulunan ve düzeltilen hatalar (silinmiş / kaldırılmış özellik değil — aşağıdaki kök neden bölümüne bakın):

| Hata | Ne zamandan beri | Düzeltme |
|---|---|---|
| Ortak START / FINISH mesafesinde Manuel Derece Girişi ve Manuel Derece Ekle'de iki satırın da "Finish" görünmesi | Revizyon 50 (ortak halı eklendiğinden beri; satır adı fiziksel noktanın adından alınıyordu) | Satır adı parkurdaki ROLDEN: "START" / "FINISH"; fiziksel nokta adı ayrı ("nokta Finish") |
| START satırında metre "—" (0 m yerine) | Revizyon 74 / 78 (Manuel Derece Ekle), Revizyon 95 öncesi Manuel Derece Girişi | START her zaman "0 m"; FINISH mesafenin toplam metresi |
| Ortak halıda START / FINISH satırlarının kilitli olması ("ortak halının ölçümü düzeltilemez") | Revizyon 78 | Motor düzeltmesi yuvaya özgü (`RaceEngine.SetSlotOverride`): FINISH düzeltmesi START geçişini silmez, START düzeltmesi FINISH'i silmez |
| Manuel Derece Girişi'nde gerçek ölçümlerin yalnızca ayrı "Düzelt…" penceresiyle değişebilmesi, START / FINISH değişince ara derecelerin yeniden hesaplanmaması | Revizyon 34'ten beri bu pencerede hiç yoktu (Revizyon 78 yalnızca Manuel Derece Ekle'ye uygulandı) | Bütün satırlar doğrudan düzenlenir, ortak planlayıcı ile otomatik yeniden hesaplama, turuncu vurgu, tek işlem |

## 2. Kök neden analizi — "Manuel Derece Girişi" sorunu (Revizyon 95, kanıtlarla)

Sorular kullanıcının istediği sırayla; her yanıt git geçmişi, kaynak kod, test ve kalite kapısı raporlarından:

1. **Önceki özellikler tamamlanmış mıydı?** Gerçek ölçümlerin doğrudan düzenlenmesi ve oranla yeniden hesaplama Revizyon 78'de (commit
   `7b7358e`, 2026-12-13) YALNIZCA "Manuel Derece Ekle" penceresine (`ManualDegreeWindow`) uygulandı. O revizyonun talebi açıkça
   "Mevcut Manuel Derece Ekle penceresinde…" diyordu; commit'in dosya listesinde `ManualEntryWindow.cs` (Manuel Derece Girişi) YOK.
   Manuel Derece Girişi Revizyon 34'ten beri gerçek ölçümleri kilitli tutuyor, değişiklik ayrı "Düzelt…" penceresiyle yapılıyordu.
   Yani Manuel Derece Girişi için bu özellik hiç tamamlanmamıştı.
2. **Silinmiş ya da kaldırılmış mı?** Hayır. `git log -- src/Timing.Desktop/ManualEntryWindow.cs`: 75, 76, 80, 93. revizyonlar yalnızca giriş
   kutularını, geri alma onayını ve metre okumasını değiştirdi; düzenleme davranışını kaldıran commit yok.
3. **EXE eski kaynaktan mı derlendi?** Kullanıcının günlüğü (`%LOCALAPPDATA%\YBT\kayitlar\tcc-20261215.log`) son açılan sürümün
   0.15.2 (Revizyon 93, derleme 12:23) olduğunu gösteriyor — o anki en yeni sürüm. Eski EXE sorunu kanıtı yok. ANCAK süreç zayıflığı bulundu:
   son 25 kalite kapısı çalıştırmasının hepsi kaydedilmemiş değişikliklerle yapılmış (raporlarda "kaydedilmemis degisiklik 13–43"),
   commit kapıdan SONRA atılmış; EXE'nin tam olarak hangi kaynaktan üretildiği kayıtlı değildi. Revizyon 95: commit kimliği EXE'ye gömülür,
   `dist\YBT-<sürüm>.kaynak.txt` yazılır, kapı 9. aşamada doğrulanır.
4. **Farklı ekranlarda bağımsız hesaplama var mıydı?** Evet. Manuel Derece Girişi `SaveManualPasses` / `CorrectPass` yolunu, Manuel Derece Ekle
   `ManualDegreePlanner` + `SaveManualDegree` yolunu kullanıyordu — aynı iş için iki farklı davranış. Revizyon 95: Gun Time referansında
   Manuel Derece Girişi de aynı planlayıcı ve kayıt servisini kullanır (ikinci hesap yok). Mat Time referansı (eksik nokta girişi) önceki
   yolda kaldı.
5. **Testler yetersiz miydi?** Evet. Revizyon 78 testleri yalnızca Manuel Derece Ekle'yi sınıyordu; Manuel Derece Girişi'nde gerçek ölçümün
   düzenlenebilmesini ve ortak halıda satır adlarını / metrelerini sınayan test yoktu. `--r34` tanılaması tersine "gerçek ölçümler kilitli"
   diye denetliyordu (Revizyon 95'te güncellendi). Yeni: `Revizyon95ManuelDereceGirisiTests` (5K / 10K / 21K / 42K) ve `--r95`.
6. **Revizyon 49 kalite kapısı eksiksiz uygulanmış mıydı?** Kapı her sürümde çalıştı ve geçti; ancak yalnızca VAR OLAN testleri çalıştırır.
   Özellik envanteri olmadığından "aynı özellik başka ekranda da olmalı" gereksinimi hiçbir yerde kayıtlı değildi. Revizyon 95: envanter +
   statik test + regresyon senaryoları kapıya bağlandı.
7. **Kaynak ve EXE aynı sürüm mü?** Sürüm numaraları (csproj = EXE = CHANGELOG = Server = Client) 9. aşamada zaten denetleniyordu; commit
   kimliği denetlenmiyordu (madde 3).

## 3. Gerçek donanım / saha testi bekleyen özellikler

| Kimlik | Özellik | Bekleyen doğrulama |
|---|---|---|
| F-013 | NTP referans saati ve reader saat ölçümü / eşitleme | Bu sürümle gerçek IPICO reader'da ölçüm ve eşitleme |
| F-017 | Fiziksel START (reader zaman damgası) | Gerçek reader düğmesiyle START; zaman damgası paketinin sondaki 2 baytı belgesiz |
| F-045 | YBT Client | SPOR-COM1'de kurulum (Smart App Control engeli çözülmedi) |
| F-046 | YBT Agent ve yerel chip kaydı | Gerçek reader'dan chip okuması, SPOR-COM1 |
| F-047 | Güvenli cihaz eşleştirme | SPOR-COM1'den eşleştirme |
| F-048 | Merkezi chip aktarımı ve internet kesintisi | Gerçek reader + saha bilgisayarı + gerçek ağ kesintisi |
| F-049 | Reader veri portu hata ayrımı | Reader01 / Reader02 veri portu Web Admin'de 9999 → 10000 düzeltilmeli (kullanıcı); canlı ybt-dev 0.13.2 olduğundan 9999'u hâlâ kabul ediyor |
| F-062 | Web Admin "Canlı Veriler" | Gerçek reader + SPOR-COM1 Agent'ının gerçek yarışta canlı akışı; canlı ybt-dev 0.13.2'de (güncelleme kullanıcı onayı + yedekle) |
| F-063 | Merkezden uzaktan reader saat eşitleme | Gerçek IPICO reader'da Web Admin'den saat okuma / eşitleme (yarış yokken) |
| F-065 | Web Admin "Uzaktan Yönetim" | SPOR-COM1'de servis olarak Agent yeniden başlatma, Client aç / yeniden başlat (gerçek kullanıcı oturumu), gerçek reader'da bağlantı kesme / bağlanma; canlı ybt-dev 0.13.2'de |
| F-067 | Reader çift port standardı | Gerçek IPICO reader'da özel kontrol portuyla saat okuma / eşitleme (SPOR-COM1 Agent'ı ve YBT.exe); canlı ybt-dev 0.13.2'de (güncelleme kullanıcı onayı + yedekle) |
| F-075 | Reader veri portu komut kanalı denemesi | Gerçek reader'da kullanıcı çalıştırır (yarış yokken, YBT bağlı değilken) |
| F-076 | Reader kontrol portunda başka program uyarısı | Gerçek reader'da iPicoWiz / Dashboard açıkken YBT saat ölçümüyle denenmeli (Adım 10) |
| F-077 | Saat eşitlemesinde Dashboard yöntemi, saat sorgusu hatalarının ayrılması | Gerçek reader'da iki kısa bip (Adım 12) ve 60 dk periyodik denetim (Adım 11) yapılmadı |
| F-074 | Saha bilgisayarında yerel GEÇEN SPORCU sayımı | SPOR-COM1'de gerçek reader ile; gerçek PostgreSQL'de geçiş 12 (Docker ybt-test); yarışın yeniden gönderilmesi |
| F-073 | Reader bağlantı ve zaman kararlılığı tanılaması (60 dk) | Gerçek reader'da 60 dk (kullanıcı çalıştırır, YBT bağlı değilken) |
| F-072 | Reader saat doğrulamasında saat bileşenlerinin ayrılması | Gerçek reader'da canlı chip + NTP ile uyarının kaybolduğunun gözlenmesi |
| F-071 | Evrensel reader veri bağlantısı standardı (kalıcı TCP bağlantısı) | 0.16.1 ile chip'siz 5 / 15 / 30 / 60 dk, gerçek Ethernet kesintisi, çoklu gerçek reader ve saha bilgisayarı / Agent, 20 bilgisayar + 20 reader saha denemesi (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 7) |
| F-070 | Kontrol portu geçici hata yönetimi ve eşitleme sonrası reader bip sesi | Gerçek reader'da yeniden başlarken Zamanı Eşitle, başarılı eşitlemede iki kısa bip (IP-X / metin setdate; YBT.exe, Client, Web Admin uzaktan), SPOR-COM1 (`docs/READER_SAAT_DONANIM_TESTI.md` Adım 6) |
| F-069 | IPICO Dashboard yöntemiyle reader saat ölçümü ve eşitleme | Gerçek reader'da IP-X desteği ve hassasiyet, eşitleme sonrası bip, Dashboard ile 5 / 15 / 30 / 60 dk karşılaştırması, SPOR-COM1 Client / Agent (`docs/READER_SAAT_DONANIM_TESTI.md`) |
| F-068 | YBT Client zaman eşitleme, GEÇEN SPORCU, ekran boyutlandırma | Gerçek Reader01'de (SPOR-COM1) saat kararı ve ZAMANI EŞİTLE, gerçek yarışta GEÇEN SPORCU, gerçek 4K / %150 ekran; canlı ybt-dev 0.15.7 (güncelleme kullanıcı onayı + yedek) |
| F-055 | Kod imzalama ve Windows güvenlik uyumluluğu | Geçerli ticari (OV) sertifika yok; SAC açık bilgisayarda engel sürer |

## 4. Eksik geliştirilen özellikler

| Kimlik | Özellik | Eksik |
|---|---|---|
| F-059 | Lap Distance | Yalnızca saklanır, hesapta kullanılmaz |
| F-064 | Çok turlu mesafede yetkili derece düzeltmesi | Tur seçimi yok; düzeltme reddedilir (satır kilitli, neden yazılır) |

## 5. Henüz geliştirilmeyen özellikler

| Kimlik | Özellik | Not |
|---|---|---|
| F-058 | Test modülüne menüden erişim | Kullanıcı tercihine bağlı (şu an Ctrl+Shift+T) |
| F-060 | Reader hafızasını temizleme | Doğrulanmış IPICO komutu yok — geliştirilmez |
| F-061 | Web sonuçlarının canlı otomatik güncellenmesi / çevrimdışı kuyruk | Kullanıcı onayı gerekir |
| F-066 | Web Admin toplu yönetim / Yarışa Hazırlık / imzalı uzaktan güncelleme | Revizyon 96 talebinin 3. aşaması; kullanıcı onayı bekleniyor |

## 6. Bilinen riskler (özellik değil)

- Canlı geliştirme sunucusu (ybt-dev) 0.13.2'de; 0.13.3 sonrası sunucu değişiklikleri (yarış gönderme, resmi start, sıfırlama, web servisleri,
  saha chip aktarımı, 9999 port reddi, Canlı Veriler, Uzaktan Yönetim) yalnızca ybt-test'te doğrulandı. ybt-dev güncellemesi kullanıcı onayı ve önce yedekle yapılır.
- Ana `YBT.exe` hâlâ tek dosya (self-extract) — Smart App Control açık bilgisayarlarda risk (Client / Agent'ta giderildi).
