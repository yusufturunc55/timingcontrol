# YBT Docker veritabani yedegi (Revizyon 59): pg_dump (ozel bicim, salt okunur) -> %LOCALAPPDATA%\YBT\docker\<proje>\yedekler.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-Yedekle.ps1 [-Ortam Gelistirme|Test]
# Yedek dosyasi pg_restore -l ile dogrulanir ve SHA-256 ozeti (.sha256) yazilir. Calisan servisler durdurulmaz.
# Windows yaris klasorleri (C:\YBT) ve SQLite veritabanlari bu yedege GIRMEZ ve DEGISMEZ.
param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme', [string]$Etiket = 'elle')
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
$k = Get-YbtKonteyner $o.Postgres
if ($k.Durum -ne 'running') { Write-YbtHata "$($o.Postgres) calismiyor; yedek alinamadi."; exit 1 }
New-Item -ItemType Directory -Force $o.Yedekler | Out-Null
$zaman = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$ad = "ybt-$($o.Proje)-$zaman-$Etiket.dump"
$ic = "/tmp/$ad"
$hedef = Join-Path $o.Yedekler $ad
& docker exec $o.Postgres pg_dump -U postgres -d ybt -Fc -f $ic
if ($LASTEXITCODE -ne 0) { Write-YbtHata 'pg_dump basarisiz; yedek alinamadi.'; exit 1 }
$liste = & docker exec $o.Postgres pg_restore -l $ic
if ($LASTEXITCODE -ne 0 -or -not ($liste -match 'TABLE')) {
    & docker exec $o.Postgres rm -f $ic | Out-Null
    Write-YbtHata 'Yedek dogrulanamadi (pg_restore -l).'; exit 1
}
& docker cp "$($o.Postgres):$ic" $hedef | Out-Null
$cpKod = $LASTEXITCODE
& docker exec $o.Postgres rm -f $ic | Out-Null
if ($cpKod -ne 0 -or -not (Test-Path $hedef)) { Write-YbtHata 'Yedek dosyasi kopyalanamadi.'; exit 1 }
$ozet = (Get-FileHash $hedef -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$hedef.sha256", "$ozet  $ad`n", (New-Object Text.ASCIIEncoding))
$tablo = @($liste | Where-Object { $_ -match ' TABLE ' -and $_ -notmatch 'TABLE DATA' }).Count
Write-YbtBilgi ("Yedek alindi: {0} ({1:N1} KB, {2} tablo, SHA-256 {3})" -f $hedef, ((Get-Item $hedef).Length / 1KB), $tablo, $ozet.Substring(0, 12))
Write-Output $hedef
exit 0
