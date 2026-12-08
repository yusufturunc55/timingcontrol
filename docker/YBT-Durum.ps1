# YBT Docker servislerinin gercek durumu (Revizyon 59): container durumu, saglik denetimi, yeniden baslama sayisi, imaj,
# uctan uca Web Admin / API / PostgreSQL / sema denetimi ve kalici birimler. Yalnizca okur.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-Durum.ps1 [-Ortam Gelistirme|Test]
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme')
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
$sorun = 0
Write-Host "YBT Docker durumu - proje $($o.Proje), kayitli surum $($o.Surum), adres http://127.0.0.1:$($o.Port)"
Write-Host ''
foreach ($ad in $o.Postgres, $o.Server, $o.Nginx) {
    $k = Get-YbtKonteyner $ad
    $ok = $k.Var -and $k.Durum -eq 'running' -and $k.Saglik -eq 'healthy'
    if (-not $ok) { $sorun++ }
    Write-Host ("  {0,-22} {1,-9} saglik={2,-10} yeniden={3,-3} imaj={4}" -f $ad, $k.Durum, $k.Saglik, $k.Yeniden, $k.Imaj)
    if ($k.Var -and $k.Saglik -ne 'healthy') { Write-Host ("      neden: " + (Get-YbtSaglikNedeni $ad)) }
}
Write-Host ''
$h = Invoke-YbtHttp ("http://127.0.0.1:{0}/health" -f $o.Port)
if ($h.Kod -eq 0) { Write-Host "  Web Admin / Nginx : ERISILEMIYOR ($($h.Govde))"; $sorun++ }
else {
    try { $j = $h.Govde | ConvertFrom-Json } catch { $j = $null }
    if ($j -and $j.PSObject.Properties['database']) {
        Write-Host ("  Web Admin / Nginx : HTTP {0}" -f $h.Kod)
        Write-Host ("  YBT.Server        : surum {0}, calisma {1}" -f $j.version, $j.uptime)
        Write-Host ("  PostgreSQL        : {0} - {1}" -f $j.database.state, $j.database.message)
        Write-Host ("  Veritabani semasi : {0} (uygulanan {1} / son {2})" -f $j.schema.state, $j.schema.appliedVersion, $j.schema.latestVersion)
        if ($h.Kod -ne 200) { $sorun++ }
    } else { Write-Host "  Web Admin / Nginx : HTTP $($h.Kod) - $($h.Govde)"; $sorun++ }
}
Write-Host ''
Write-Host '  Kalici birimler (silinmez):'
& docker volume ls --filter "label=com.docker.compose.project=$($o.Proje)" --format '    {{.Name}}  ({{.Driver}})'
Write-Host ''
if ($sorun -eq 0) { Write-Host 'SONUC: tum servisler saglikli, Web Admin hazir.'; exit 0 }
Write-Host "SONUC: $sorun sorun var. Ayrinti: docker logs <container>  ya da Docker Desktop > Containers > $($o.Proje)"
exit 1
