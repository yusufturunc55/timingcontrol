# YBT sunucu altyapisini (PostgreSQL 18 + YBT.Server + Nginx) Docker Desktop'ta baslatir (Revizyon 59).
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-Baslat.ps1 [-Ortam Gelistirme|Test] [-Port 8088]
# Ilk calistirmada: rastgele veritabani parolalari olusturulur, YBT.Server imaji derlenir, bos veritabani kurulur.
# Sonraki calistirmalarda var olan veritabani (kalici Docker birimi) aynen kullanilir. Hazir olmadan adres "hazir" gosterilmez.
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme', [int]$Port = 0, [int]$BeklemeSaniye = 240)
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')

if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
if (-not (Resolve-YbtPort $o $Port)) { exit 1 }
Initialize-YbtParolalar $o
if (-not $o.Surum) { $o.Surum = Get-YbtKaynakSurum }
Save-YbtAyar $o

$etiket = "ybt-server:$($o.Surum)"
if (-not (Test-YbtImaj $etiket)) {
    Write-YbtBilgi "$etiket imaji yok; derleniyor (ilk seferde birkac dakika surebilir)..."
    if ((Invoke-YbtCompose $o @('build', 'ybt-server')) -ne 0) { Write-YbtHata 'Imaj derlenemedi.'; exit 1 }
}
Write-YbtBilgi "Servisler baslatiliyor ($($o.Proje), surum $($o.Surum))..."
if ((Invoke-YbtCompose $o @('up', '-d', '--no-build')) -ne 0) { Write-YbtHata 'docker compose up basarisiz.'; Show-YbtSorunlar $o; exit 1 }
Write-YbtBilgi 'Saglik denetimleri bekleniyor (PostgreSQL -> YBT.Server + sema -> Nginx -> uctan uca)...'
if (-not (Wait-YbtHazir $o $BeklemeSaniye)) {
    Write-YbtHata "Servisler $BeklemeSaniye sn icinde hazir olmadi. Web Admin KULLANILAMAZ."
    Show-YbtSorunlar $o
    exit 1
}
Write-YbtBilgi "HAZIR. Web Admin: http://127.0.0.1:$($o.Port)  (yalnizca bu bilgisayardan)"
$durum = Invoke-YbtHttp ("http://127.0.0.1:{0}/api/v1/auth/status" -f $o.Port)
if ($durum.Kod -eq 200 -and ($durum.Govde | ConvertFrom-Json).usersExist -eq $false) {
    Write-YbtUyari 'Henuz yonetici hesabi yok. Olusturmak icin: powershell -ExecutionPolicy Bypass -File .\docker\YBT-AdminOlustur.ps1 -Kullanici <ad>'
}
exit 0
