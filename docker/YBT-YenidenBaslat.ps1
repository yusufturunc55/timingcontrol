# YBT Docker servislerini yeniden baslatir (Revizyon 59). Veriler korunur; hazir olana kadar bekler.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-YenidenBaslat.ps1 [-Ortam Gelistirme|Test]
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme', [int]$BeklemeSaniye = 240)
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
Write-YbtBilgi "Yeniden baslatiliyor: $($o.Proje)..."
if ((Invoke-YbtCompose $o @('restart')) -ne 0) { Write-YbtHata 'docker compose restart basarisiz.'; Show-YbtSorunlar $o; exit 1 }
if (-not (Wait-YbtHazir $o $BeklemeSaniye)) { Write-YbtHata 'Servisler hazir olmadi.'; Show-YbtSorunlar $o; exit 1 }
Write-YbtBilgi "HAZIR. Web Admin: http://127.0.0.1:$($o.Port)"
exit 0
