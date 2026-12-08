# Web Admin'i varsayilan tarayicida acar (Revizyon 59) - YALNIZCA servisler gercekten hazirsa.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-WebAdmin-Ac.ps1 [-Ortam Gelistirme|Test]
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme')
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
$o = Get-YbtOrtam $Ortam
if (-not (Test-YbtHazir $o)) {
    Write-YbtHata "Web Admin hazir degil (http://127.0.0.1:$($o.Port)/health/ready basarisiz). Once YBT-Baslat.ps1, ayrinti icin YBT-Durum.ps1."
    exit 1
}
$url = "http://127.0.0.1:$($o.Port)/"
Write-YbtBilgi "Aciliyor: $url"
Start-Process $url
exit 0
