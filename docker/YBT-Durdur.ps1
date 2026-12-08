# YBT Docker servislerini durdurur (Revizyon 59). Container'lar ve kalici birimler (veritabani, kayitlar) SILINMEZ.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-Durdur.ps1 [-Ortam Gelistirme|Test]
# Durdurulan servisler Docker Desktop yeniden baslasa da kendiliginden baslamaz; tekrar acmak icin YBT-Baslat.ps1.
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme')
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
Write-YbtBilgi "Durduruluyor: $($o.Proje) (veriler korunur)..."
if ((Invoke-YbtCompose $o @('stop')) -ne 0) { Write-YbtHata 'docker compose stop basarisiz.'; exit 1 }
Write-YbtBilgi 'Durduruldu. Veritabani birimi korunuyor; tekrar baslatmak icin YBT-Baslat.ps1.'
exit 0
