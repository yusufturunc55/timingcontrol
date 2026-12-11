# YBT Docker veritabani geri yukleme (Revizyon 59). VARSAYILAN HEDEF AYRI TEST ORTAMIDIR (ybt-test); gelistirme veritabani
# yalnizca -GelistirmeVerisiniDegistir ile ve once guvenlik yedegi alinarak degistirilir.
#   powershell -ExecutionPolicy Bypass -File .\docker\YBT-GeriYukle.ps1 -Dosya <yedek.dump> [-Ortam Test|Gelistirme]
# Adimlar: SHA-256 denetimi (.sha256 varsa) -> (gelistirmede guvenlik yedegi) -> YBT.Server durdurulur -> pg_restore tek islemde
# (docker\geri-yukle.sh: hedefteki YBT tablolari yedektekilerle degistirilir; eski semali yedek de yuklenir) -> YBT.Server baslatilir -> saglik + kayit sayilari.
param(
    [Parameter(Mandatory = $true)][string]$Dosya,
    [ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Test',
    [switch]$GelistirmeVerisiniDegistir,
    [int]$BeklemeSaniye = 240)
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')
if (-not (Test-YbtDocker)) { exit 1 }
if (-not (Test-Path $Dosya)) { Write-YbtHata "Yedek dosyasi yok: $Dosya"; exit 1 }
$Dosya = (Resolve-Path $Dosya).Path
$o = Get-YbtOrtam $Ortam
if ($Ortam -eq 'Gelistirme' -and -not $GelistirmeVerisiniDegistir) {
    Write-YbtHata 'Gelistirme veritabani degisecek. Bilerek yapiyorsaniz -GelistirmeVerisiniDegistir ekleyin (once guvenlik yedegi alinir).'
    exit 1
}
if (Test-Path "$Dosya.sha256") {
    $beklenen = ((Get-Content "$Dosya.sha256" -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
    $gercek = (Get-FileHash $Dosya -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($beklenen -ne $gercek) { Write-YbtHata 'SHA-256 uyusmuyor; yedek bozuk olabilir. Geri yukleme yapilmadi.'; exit 1 }
    Write-YbtBilgi 'SHA-256 dogrulandi.'
}
if (-not (Test-YbtHazir $o)) { Write-YbtHata "$($o.Proje) hazir degil. Once: YBT-Baslat.ps1 -Ortam $Ortam"; exit 1 }
if ($Ortam -eq 'Gelistirme') {
    Write-YbtBilgi 'Guvenlik yedegi aliniyor...'
    & (Join-Path $PSScriptRoot 'YBT-Yedekle.ps1') -Ortam $Ortam -Etiket 'geri-yukleme-oncesi' | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-YbtHata 'Guvenlik yedegi alinamadi; geri yukleme yapilmadi.'; exit 1 }
}
$ic = '/tmp/ybt-geri-yukle.dump'
& docker cp $Dosya "$($o.Postgres):$ic" | Out-Null
if ($LASTEXITCODE -ne 0) { Write-YbtHata 'Yedek container''a kopyalanamadi.'; exit 1 }
& docker cp (Join-Path $PSScriptRoot 'geri-yukle.sh') "$($o.Postgres):/tmp/ybt-geri-yukle.sh" | Out-Null
if ($LASTEXITCODE -ne 0) { Write-YbtHata 'Geri yukleme betigi container''a kopyalanamadi.'; exit 1 }
Write-YbtBilgi "YBT.Server durduruluyor ($($o.Server))..."
Invoke-YbtCompose $o @('stop', 'ybt-server') | Out-Null
& docker exec $o.Postgres sh /tmp/ybt-geri-yukle.sh $ic
$kod = $LASTEXITCODE
& docker exec $o.Postgres rm -f $ic "$ic.sql" /tmp/ybt-geri-yukle.sh | Out-Null
Write-YbtBilgi 'YBT.Server baslatiliyor...'
Invoke-YbtCompose $o @('start', 'ybt-server') | Out-Null
if ($kod -ne 0) { Write-YbtHata "pg_restore basarisiz (kod $kod); islem geri alindi (tek islem), veritabani degismedi." }
if (-not (Wait-YbtHazir $o $BeklemeSaniye)) { Write-YbtHata 'Servisler hazir olmadi.'; Show-YbtSorunlar $o; exit 1 }
if ($kod -ne 0) { exit 1 }
$sorgu = 'select (select count(*) from ybt_users) as kullanici, (select count(*) from ybt_computers) as bilgisayar, (select count(*) from ybt_readers) as reader, (select count(*) from ybt_audit_log) as islem_kaydi, (select max(version) from ybt_schema_migrations) as sema;'
& docker exec $o.Postgres psql -U postgres -d ybt -c $sorgu
Write-YbtBilgi "Geri yukleme tamam: $($o.Proje) <- $Dosya"
exit 0
