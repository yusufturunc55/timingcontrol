# YBT.Server Linux x64 kurulum paketi (Revizyon 56). Framework-dependent: sunucuda ASP.NET Core Runtime 10 gerekir.
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\sunucu-paketle.ps1 -Out <klasor>
# Cikti:     <klasor>\YBT.Server-linux-x64.tar.gz  (icinde YBT.Server\ : uygulama + deploy\kur.sh, ybt-server.service, ybt-server.env.example, KURULUM.md)
# Denetimler: YBT.Server.dll ve kurulum dosyalari var; kurulum dosyalari LF; pakette parola / gelistirme ayari yok; surum = csproj.
# Paket PAROLA ICERMEZ. Basarisizsa cikis kodu 1.
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $Out 'sunucu-yayin'
$app = Join-Path $work 'YBT.Server'
if (Test-Path $work) { [IO.Directory]::Delete($work, $true) }
New-Item -ItemType Directory -Force $app | Out-Null

& dotnet publish (Join-Path $root 'src\YBT.Server\YBT.Server.csproj') -c Release -r linux-x64 --self-contained false -o $app --nologo -v q
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: dotnet publish basarisiz.'; exit 1 }

$problems = @()
foreach ($f in 'YBT.Server.dll', 'YBT.Server.runtimeconfig.json', 'appsettings.json', 'deploy\kur.sh', 'deploy\guncelle.sh', 'deploy\geri-al.sh', 'deploy\yonetici-olustur.sh', 'deploy\ybt-server.service', 'deploy\ybt-server.env.example', 'deploy\KURULUM.md') {
    if (-not (Test-Path (Join-Path $app $f))) { $problems += "eksik dosya: $f" }
}
foreach ($f in 'deploy\kur.sh', 'deploy\guncelle.sh', 'deploy\geri-al.sh', 'deploy\yonetici-olustur.sh', 'deploy\ybt-server.service', 'deploy\ybt-server.env.example') {
    $p = Join-Path $app $f
    if ((Test-Path $p) -and ([IO.File]::ReadAllText($p)).Contains("`r`n")) { $problems += "CRLF satir sonu: $f" }
}
Get-ChildItem $app -Recurse -File | Where-Object { $_.Name -like 'appsettings.Development*.json' } | ForEach-Object { $problems += "gelistirme ayari pakette: $($_.Name)" }
Get-ChildItem $app -Recurse -File -Include *.json, *.env*, *.service, *.sh, *.md | ForEach-Object {
    if ([IO.File]::ReadAllText($_.FullName) -match '(?i)(password|pwd)=[^;"\s{<]') { $problems += "parola degeri: $($_.Name)" }
}
$runtime = Get-Content (Join-Path $app 'YBT.Server.runtimeconfig.json') -Raw
if ($runtime -notmatch 'Microsoft.AspNetCore.App') { $problems += 'runtimeconfig ASP.NET Core cercevesi istemiyor' }
[xml]$proj = [IO.File]::ReadAllText((Join-Path $root 'src\Timing.Desktop\Timing.Desktop.csproj'))
$version = @($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
$dllVersion = (Get-Item (Join-Path $app 'YBT.Server.dll')).VersionInfo.ProductVersion
if (-not $dllVersion -or -not $dllVersion.StartsWith($version)) { $problems += "surum uyusmuyor: dll $dllVersion, csproj $version" }
if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "HATA: $_" }; exit 1 }

$tar = Join-Path $Out 'YBT.Server-linux-x64.tar.gz'
if (Test-Path $tar) { Remove-Item $tar -Force }
& tar.exe -czf $tar -C $work 'YBT.Server'
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: tar basarisiz.'; exit 1 }
$list = @(& tar.exe -tzf $tar)
if (-not ($list -contains 'YBT.Server/YBT.Server.dll') -or -not ($list -contains 'YBT.Server/deploy/kur.sh')) { Write-Host 'HATA: paket icerigi eksik.'; exit 1 }
$size = (Get-Item $tar).Length / 1MB
Write-Host ("Sunucu paketi: {0} ({1:N1} MB, {2} dosya, surum {3})" -f $tar, $size, $list.Count, $dllVersion)
exit 0
