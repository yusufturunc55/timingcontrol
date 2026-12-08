# YBT.Server paketini teslim klasorune yazar ve dogrular (Revizyon 56).
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\sunucu-teslim.ps1 -Package <YBT.Server-linux-x64.tar.gz> [-Target C:\YBT-Server-Deploy]
# Yazilanlar (Target): YBT.Server-linux-x64.tar.gz, YBT.Server-linux-x64.tar.gz.sha256 (sunucuda: sha256sum -c), KURULUM.md (paketteki talimatin kopyasi).
# Dogrulama: kopya = kaynak (SHA-256); paket acilir; YBT.Server.dll, runtimeconfig (ASP.NET Core), kurulum dosyalari var, LF satir sonu, parola yok;
# dll surumu = Timing.Desktop.csproj surumu. Basarisizsa cikis kodu 1. Mevcut baska dosyalara dokunulmaz.
param(
    [Parameter(Mandatory = $true)][string]$Package,
    [string]$Target = 'C:\YBT-Server-Deploy'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$name = 'YBT.Server-linux-x64.tar.gz'
if (-not (Test-Path $Package)) { Write-Host "HATA: paket yok: $Package"; exit 1 }

New-Item -ItemType Directory -Force $Target | Out-Null
$dest = Join-Path $Target $name
Copy-Item $Package $dest -Force
$srcHash = (Get-FileHash $Package -Algorithm SHA256).Hash.ToLowerInvariant()
$dstHash = (Get-FileHash $dest -Algorithm SHA256).Hash.ToLowerInvariant()
if ($srcHash -ne $dstHash) { Write-Host 'HATA: kopya kaynakla ayni degil (SHA-256).'; exit 1 }
# sha256sum -c bicimi: "<ozet>  <dosya>" (LF)
[IO.File]::WriteAllText((Join-Path $Target ($name + '.sha256')), "$dstHash  $name`n", (New-Object Text.UTF8Encoding $false))

# Paketi gecici klasore acip icerigi denetle.
$tmp = Join-Path ([IO.Path]::GetTempPath()) ('ybt-teslim-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $tmp | Out-Null
try {
    & tar.exe -xzf $dest -C $tmp
    if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: paket acilamadi.'; exit 1 }
    $app = Join-Path $tmp 'YBT.Server'
    $problems = @()
    foreach ($f in 'YBT.Server.dll', 'YBT.Server.runtimeconfig.json', 'appsettings.json', 'Npgsql.dll', 'deploy\kur.sh', 'deploy\guncelle.sh', 'deploy\geri-al.sh', 'deploy\yonetici-olustur.sh', 'deploy\ybt-server.service', 'deploy\ybt-server.env.example', 'deploy\KURULUM.md') {
        if (-not (Test-Path (Join-Path $app $f))) { $problems += "eksik: $f" }
    }
    foreach ($f in 'deploy\kur.sh', 'deploy\guncelle.sh', 'deploy\geri-al.sh', 'deploy\yonetici-olustur.sh', 'deploy\ybt-server.service', 'deploy\ybt-server.env.example') {
        $p = Join-Path $app $f
        if ((Test-Path $p) -and ([IO.File]::ReadAllText($p)).Contains("`r`n")) { $problems += "CRLF: $f" }
    }
    Get-ChildItem $app -Recurse -File -Include *.json, *.env*, *.service, *.sh, *.md | ForEach-Object {
        if ([IO.File]::ReadAllText($_.FullName) -match '(?i)(password|pwd)=[^;"\s{<]') { $problems += "parola degeri: $($_.Name)" }
    }
    if ((Get-Content (Join-Path $app 'YBT.Server.runtimeconfig.json') -Raw) -notmatch 'Microsoft.AspNetCore.App') { $problems += 'runtimeconfig ASP.NET Core istemiyor' }
    [xml]$proj = [IO.File]::ReadAllText((Join-Path $root 'src\Timing.Desktop\Timing.Desktop.csproj'))
    $version = @($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
    $dllVersion = (Get-Item (Join-Path $app 'YBT.Server.dll')).VersionInfo.ProductVersion
    if (-not $dllVersion -or -not $dllVersion.StartsWith($version)) { $problems += "surum: dll $dllVersion, csproj $version" }
    if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "HATA: $_" }; exit 1 }
    Copy-Item (Join-Path $app 'deploy\KURULUM.md') (Join-Path $Target 'KURULUM.md') -Force
    $count = @(Get-ChildItem $app -Recurse -File).Count
    Write-Host ("Teslim: {0} ({1:N0} bayt, {2} dosya, YBT.Server {3}, SHA-256 {4})" -f $dest, (Get-Item $dest).Length, $count, $dllVersion, $dstHash)
}
finally {
    [IO.Directory]::Delete($tmp, $true)
}
exit 0
