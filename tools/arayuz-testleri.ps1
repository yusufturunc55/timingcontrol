# YBT - WPF arayuz tanilamalarini calistirir (Revizyon 49 kalite kapisi, 6. asama).
# Her tanilama gercek WPF pencerelerini acar, dugme / acilir liste / tablo olaylarini programdan tetikler ve sonuc.txt'ye [OK] / [HATA] yazar.
# Gercek fare / ekran dokunusu YOKTUR (olaylar WPF yonlendirmesiyle uretilir); bu sinir raporda ayrica belirtilir.
# Kullanim:
#   powershell -ExecutionPolicy Bypass -File tools\arayuz-testleri.ps1 -Exe <YBT.exe> [-Out <klasor>] [-Tam]
# Cikis kodu: 0 = butun tanilamalar [OK]; 1 = en az bir [HATA], zaman asimi, cokme ya da sonuc dosyasi yok.
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [string]$Out = (Join-Path $env:TEMP ('ybt-arayuz-' + (Get-Date -Format 'yyyyMMddHHmmss'))),
    [switch]$Tam,
    [int]$ZamanAsimiSn = 300
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path $Exe)) { Write-Host "EXE bulunamadi: $Exe" -ForegroundColor Red; exit 1 }

# demo = simulasyon yarisi ile (--demo); demo olmayanlar kendi gercek-tur test yarisini ayri --data-root icinde olusturur.
$hizli = @(
    @{ n = 'r49'; demo = $true;  d = 'butun pencereler: tiklama / cift tiklama taramasi, Manuel / Toplu Derece yaris degisimi' },
    @{ n = 'r47'; demo = $true;  d = 'pencere basliklari, Kucult / Ekrani Kapla / Kapat' },
    @{ n = 'r50'; demo = $false; d = 'Start / Finish Ayni Yer onay kutusu, tek Ortak Start / Finish cihaz alani' },
    @{ n = 'r60'; demo = $false; d = 'merkezi envanter: Ayarlar Merkezi Sunucu, sihirbazda merkezi bilgisayar / reader secimi, sunucu kapali' },
    @{ n = 'r63'; demo = $false; d = 'Zamani Esitle: sahte IPICO kontrol portu, getdate olcumu, setdate + yeniden olcum, aktif yarista red' },
    @{ n = 'r61'; demo = $false; d = 'Envanter penceresi: gercek HTTP yenileme, ad degisikligi sihirbaza / pencereye yansir, sunucu kapali / toparlanma' },
    @{ n = 'r73'; demo = $false; d = 'Yarisi Sunucuya Gonder: dugme, on kontrol, gonderme, alindi onayi, gosterge, Yaris Hazirligi, sunucu kapali' },
    @{ n = 'r87'; demo = $false; d = 'Merkezi sunucu tek seferlik eslestirme: eski anahtar gecisi, hatali parola, Envanteri Guncelle, yaris gonderme, yeniden acilis' },
    @{ n = 'r91'; demo = $false; d = 'Web Servisleri: sayisal yaris ID 1001, sonuc gonderimi (kisisel bilgi yok), kesin / gecici yayin, yayindan kaldirma, baglanti kopyala / QR / cift tiklama, arama, ayni ID ile yeniden gonderim, erisilemeyen adres, sunucu kapali' },
    @{ n = 'r46'; demo = $false; d = 'kurulum sihirbazi Reader adimi: bilgisayar acilir listesi, reader coklu secim' },
    @{ n = 'r43'; demo = $false; d = 'yeni yaris + kurulum sihirbazi adimlari, mesafe duzenleme' },
    @{ n = 'r41'; demo = $false; d = 'kurulum sihirbazi 8 adim, yaris olusturma / acma' },
    @{ n = 'r44'; demo = $false; d = 'cihaz agaci, reader atamalari' },
    @{ n = 'r37'; demo = $true;  d = 'Disa Aktar penceresi: mesafe / kategori suzgecleri, Excel / PDF / CSV dosya uretimi' },
    @{ n = 'r34'; demo = $true;  d = 'Manuel Derece / Toplu Derece pencereleri' },
    @{ n = 'r35'; demo = $true;  d = 'Toplu Derece otomatik analiz' },
    @{ n = 'r33'; demo = $true;  d = 'Canli Spiker ekrani' },
    @{ n = 'r24'; demo = $true;  d = 'sonuc siralama acilir kutusu' },
    @{ n = 'r27'; demo = $true;  d = 'sonuc tablosu Sira sutunu, sporcu arama / suzgec' },
    @{ n = 'r57'; demo = $true;  d = 'NOKTALAR VE GECIS SURELERI: nokta basliklari, hizali kutucuklar, mesafe gruplari, sabit baslik' },
    @{ n = 'r74'; demo = $true;  d = 'Sporcu duzenleme: ulke listesi, e-posta / telefon / sehir / ilce, Manuel Derece Ekle, Geri Al / Ctrl+Z' }
    @{ n = 'r76'; demo = $true;  d = 'Ortak derece bileseni: Saat / Dakika / Saniye kutulari, TAB, harf / eksi engeli; Manuel Derece Girisi / Ekle, toplu derece ariza araligi' }
    @{ n = 'r78'; demo = $true;  d = 'Manuel Derece Ekle: butun dereceler duzenlenebilir, FINISH / ara nokta degisince oranla yeniden hesaplama, tek kayit, Vazgec, Geri Al' }
    @{ n = 'r79'; demo = $true;  d = 'Tum Reader Dashboard: kartlar, renk standardi, ust ozet, canli guncelleme, baglanti kesintisi, cift tiklama, tam ekran, performans' }
    @{ n = 'r80'; demo = $true;  d = 'Geri Al onay penceresi: Vazgec varsayilan, ESC / kapatma, Evet Geri Al, toplu islem, otomatik ara dereceler, kayit degisince yeniden sorma, butun geri alma yollari' }
    @{ n = 'r81'; demo = $true;  d = 'Start hazirligi: START gorevli reader kartinda Start Vermeye Hazir, turuncu kart, START butonu, siyah / kirmizi pasif, iptal, resmi Gun Start, kronometre' }
    @{ n = 'r82'; demo = $true;  d = 'Mesafe secimli YARIS START: Mesafeler paneli secim kutulari, turuncu / yesil cerceve, YARIS START (n), kismi start yok, farkli zamanlarda start' }
    @{ n = 'r95'; demo = $true;  d = 'Manuel Derece Girisi: bib ile bulma, START / ara / FINISH dogrudan duzenleme (Duzelt yok), otomatik yeniden hesaplama turuncu, yetkili onayi, Kaydet, ham chip korunur, Geri Al, ortak START / FINISH adlari ve metreleri' }
    @{ n = 'r90'; demo = $true;  d = 'DQ / DNS / DNF sporcu Parkur Takibinden aninda cikar: lider DQ, ilk uc guncellenir, gecmis yaris oynatmada ileri / geri, tam ekran kartlari, Normale donus' }
    @{ n = 'r89'; demo = $true;  d = 'Parkur Takibi tam ekran yayin gorunumu: F11 / ESC, gizli menu ve paneller, WR / kronometre / CR, 3 kart, 1366x768-4K sigma, imlec ve oynatma denetimi gizleme' }
    @{ n = 'r86'; demo = $true;  d = 'Parkur Takibi gecmis yaris oynatma: Canli / Gecmis mod, 00:00:00 bekleme, Oynat / Duraklat / Durdur / Bastan, zaman cubugu ileri / geri, 1x-50x' }
    @{ n = 'r84'; demo = $true;  d = 'Fiziksel START (reader zaman damgasi) ve Yarisi Sifirla: kirmizi dugme, koyu onay penceresi, secili mesafe, eski paket reddi, yeniden START' }
    @{ n = 'r83'; demo = $true;  d = 'Parkur Takibi: sol menu, ayri pencere, mesafe listesi, kronometre, ilk uc + WR + CR isaretcileri, cakismayan etiketler, kartlar, Erkek / Kadin, GPX, yeniden oynatma, arka plan hesabi' }
)
$ek = @(
    @{ n = 'r26'; demo = $true }, @{ n = 'r32'; demo = $true }, @{ n = 'r36'; demo = $true }, @{ n = 'r38'; demo = $true }, @{ n = 'r39'; demo = $true },
    @{ n = 'r42'; demo = $true }, @{ n = 'r12'; demo = $true }, @{ n = 'r14'; demo = $true }, @{ n = 'r10'; demo = $true }, @{ n = 'r15b'; demo = $true },
    @{ n = 'r16'; demo = $true }, @{ n = 'r18'; demo = $true }, @{ n = 'r31'; demo = $true }, @{ n = 'r29'; demo = $true }
)
$runs = if ($Tam) { $hizli + $ek } else { $hizli }

New-Item -ItemType Directory -Force $Out | Out-Null
$basarisiz = 0
$ozet = New-Object System.Collections.Generic.List[string]
foreach ($r in $runs) {
    $data = Join-Path $Out "$($r.n)-veri"; $res = Join-Path $Out $r.n
    New-Item -ItemType Directory -Force $data | Out-Null
    $a = if ($r.demo) { "--demo 300 --seconds 25 --speed 400 --data-root `"$data`" --$($r.n) `"$res`"" } else { "--data-root `"$data`" --$($r.n) `"$res`"" }
    $p = Start-Process $Exe -ArgumentList $a -PassThru
    $timeout = -not $p.WaitForExit($ZamanAsimiSn * 1000)
    if ($timeout) { try { $p.Kill() } catch { Write-Host "Not: surec sonlandirilamadi: $($_.Exception.Message)" } }
    $lines = @(Get-Content (Join-Path $res 'sonuc.txt') -ErrorAction SilentlyContinue)
    $ok = @($lines | Where-Object { $_.StartsWith('[OK]') }).Count
    $bad = @($lines | Where-Object { $_.StartsWith('[HATA]') })
    $durum = if ($timeout) { 'ZAMAN ASIMI' } elseif ($lines.Count -eq 0) { 'SONUC YOK' } elseif ($bad.Count -gt 0) { 'HATA' } elseif ($ok -eq 0) { 'OK YOK' } else { 'GECTI' }
    if ($durum -ne 'GECTI') { $basarisiz++ }
    $satir = "{0,-5} {1,-11} OK {2,4}  HATA {3,3}  {4}" -f $r.n, $durum, $ok, $bad.Count, $r.d
    $ozet.Add($satir)
    Write-Host $satir -ForegroundColor $(if ($durum -eq 'GECTI') { 'Green' } else { 'Red' })
    $bad | Select-Object -First 10 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red }
    $hata = Join-Path $res 'hata.txt'
    if (Test-Path $hata) { Get-Content $hata | Select-Object -First 15 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red } }
}
$ozet | Set-Content -Encoding UTF8 (Join-Path $Out 'ozet.txt')
Write-Host ("Arayuz tanilamalari: {0} calisti, {1} basarisiz. Sonuclar: {2}" -f $runs.Count, $basarisiz, $Out)
if ($basarisiz -gt 0) { exit 1 }
exit 0
