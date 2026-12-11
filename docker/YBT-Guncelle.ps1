# YBT Docker guncellemesi (Revizyon 59): kaynak koddaki yeni surumun YBT.Server imaji derlenir ve yalnizca YBT.Server degistirilir.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-Guncelle.ps1 [-Ortam Gelistirme|Test]
# Sirasiyla: veritabani yedegi (alinamazsa guncelleme YAPILMAZ) -> calisan imaj "onceki" olarak etiketlenir -> yeni imaj derlenir ->
# YBT.Server yeni imajla yeniden olusturulur (PostgreSQL ve birimi DOKUNULMAZ) -> uctan uca saglik -> basarisizsa OTOMATIK GERI DONUS.
# Veritabani geri yuklenmez: yeni surum yalnizca eksik tablolari ekler (surum numarali gecisler), onceki surum onlari kullanmaz.
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme', [int]$BeklemeSaniye = 240)
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
if (-not (Test-YbtHazir $o)) { Write-YbtHata "$($o.Proje) su anda hazir degil; once YBT-Baslat.ps1 / YBT-Durum.ps1."; exit 1 }
$eski = $o.Surum
$yeni = Get-YbtKaynakSurum
Write-YbtBilgi "Calisan surum: $eski  ->  kaynak surum: $yeni"

& (Join-Path $PSScriptRoot 'YBT-Yedekle.ps1') -Ortam $Ortam -Etiket "guncelleme-oncesi-$eski" | Out-Null
if ($LASTEXITCODE -ne 0) { Write-YbtHata 'Veritabani yedegi alinamadi; guncelleme YAPILMADI.'; exit 1 }

$calisanImaj = (& docker inspect --format '{{.Image}}' $o.Server).Trim()
$geriEtiket = "onceki-$($o.Proje)"
& docker image inspect $calisanImaj 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) {
    # Ayni surum diger ortam icin yeniden derlendiyse calisan imaj etiketsiz kalip silinmis olabilir: ayni surumun etiketli imaji kullanilir.
    $calisanImaj = (& docker inspect --format '{{.Config.Image}}' $o.Server).Trim()
    Write-YbtUyari "Calisan konteynerin imaji depoda yok; geri donus icin $calisanImaj kullanilacak."
}
& docker tag $calisanImaj "ybt-server:$geriEtiket"
if ($LASTEXITCODE -ne 0) { Write-YbtHata 'Calisan imaj etiketlenemedi; guncelleme YAPILMADI.'; exit 1 }

$o.Surum = $yeni
Write-YbtBilgi "ybt-server:$yeni derleniyor..."
if ((Invoke-YbtCompose $o @('build', 'ybt-server')) -ne 0) {
    $o.Surum = $eski
    Write-YbtHata 'Yeni imaj derlenemedi; calisan surum degismedi.'; exit 1
}
Write-YbtBilgi 'YBT.Server yeni imajla yeniden olusturuluyor (PostgreSQL dokunulmaz)...'
$kod = Invoke-YbtCompose $o @('up', '-d', '--no-build', '--no-deps', 'ybt-server')
if ($kod -eq 0) { $kod = Invoke-YbtCompose $o @('up', '-d', '--no-build', 'nginx') }
if ($kod -eq 0 -and (Wait-YbtHazir $o $BeklemeSaniye)) {
    Save-YbtAyar $o
    Write-YbtBilgi "GUNCELLENDI: $eski -> $yeni. Web Admin: http://127.0.0.1:$($o.Port)  (geri donus imaji: ybt-server:$geriEtiket)"
    exit 0
}
Write-YbtHata 'Yeni surum hazir olmadi. OTOMATIK GERI DONUS yapiliyor...'
Show-YbtSorunlar $o
$o.Surum = $geriEtiket
Invoke-YbtCompose $o @('up', '-d', '--no-build', '--no-deps', 'ybt-server') | Out-Null
if (Wait-YbtHazir $o $BeklemeSaniye) {
    # Ayni surum numarasiyla derlendiyse ybt-server:<eski> etiketi yeni imaji gosteriyor olabilir: onceki imaja geri baglanir.
    & docker tag "ybt-server:$geriEtiket" "ybt-server:$eski"
    $o.Surum = $eski
    Save-YbtAyar $o
    Write-YbtUyari "Onceki surum ($eski) yeniden calisiyor. Veritabani yedegi: $($o.Yedekler)"
} else {
    Write-YbtHata 'Geri donus de hazir olmadi. YBT-Durum.ps1 ile denetleyin.'
}
exit 1
