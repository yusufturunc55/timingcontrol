# Web Admin yonetici hesabi olusturur ya da parolasini sifirlar (Revizyon 59). Varsayilan / sabit parola YOKTUR:
# parola BU TERMINALDE, ekranda gorunmeden iki kez sorulur ve yalnizca ozeti (PBKDF2-SHA256) veritabanina yazilir.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-AdminOlustur.ps1 -Kullanici ybtadmin
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-AdminOlustur.ps1 -Kullanici ybtadmin -ParolaSifirla
# Parola sifirlama: hesap etkinlestirilir, giris kilidi kaldirilir, acik oturumlar kapatilir.
# Not: parolayi elle yazin. Gorunmeyen karakter (kopyalanan metindeki BOM vb.) iceren parola reddedilir.
param(
    [Parameter(Mandatory = $true)][string]$Kullanici,
    [switch]$ParolaSifirla,
    [ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme')
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
$k = Get-YbtKonteyner $o.Server
if (-not ($k.Durum -eq 'running' -and $k.Saglik -eq 'healthy')) {
    Write-YbtHata "$($o.Server) calismiyor ya da saglikli degil (durum $($k.Durum), saglik $($k.Saglik)). Once YBT-Baslat.ps1."
    exit 1
}
if ([Console]::IsInputRedirected) {
    Write-YbtHata 'Bu betik etkilesimli terminal ister (parola ekranda gorunmeden yazilir). PowerShell penceresinde calistirin.'
    exit 1
}
$komut = '--yonetici-olustur'
if ($ParolaSifirla) { $komut = '--parola-sifirla' }
Write-YbtBilgi "Veritabani: $($o.Proje) (Docker). Ubuntu sunucusundaki hesaplar bundan ETKILENMEZ."
& docker exec -it $o.Server dotnet YBT.Server.dll $komut $Kullanici
$kod = $LASTEXITCODE
if ($kod -eq 0) { Write-YbtBilgi "Giris adresi: http://127.0.0.1:$($o.Port)" } else { Write-YbtHata "Islem tamamlanmadi (cikis kodu $kod)." }
exit $kod
