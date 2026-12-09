# YBT Client + YBT Agent Windows kurulum paketi (Revizyon 62).
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\client-paketle.ps1 -Out <klasor>
# Cikti:     <klasor>\YBT.Client.exe, <klasor>\YBT.Agent.exe (tek dosya, self-contained win-x64)
#            <klasor>\YBT-Client-Setup.exe (yonetici ister; icinde payload.zip = YBT.Client.exe + Agent\YBT.Agent.exe)
#            <klasor>\YBT-Client-Setup.exe.sha256
# Denetimler: uc EXE var; Agent --version = Setup --version = csproj surumu; payload icerigi; pakette parola / anahtar dosyasi yok.
# Revizyon 64: kod imzalama sertifikasi tanimliysa (tools\imza.ps1) Client / Agent yuke girmeden, Setup derlendikten sonra SHA-256 +
# RFC 3161 zaman damgasiyla imzalanir; tanimli degilse paket IMZASIZ kalir ve oyle raporlanir. Yukun SHA-256 ozet listesi
# (payload.sha256) Setup'a gomulur. Basarisizsa cikis kodu 1.
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'imza.ps1')
$signing = Get-YbtSigningConfig
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $Out 'client-yayin'
if (Test-Path $work) { [IO.Directory]::Delete($work, $true) }
New-Item -ItemType Directory -Force $work | Out-Null

$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none', '--nologo', '-v', 'q')

& dotnet publish (Join-Path $root 'src\YBT.Agent\YBT.Agent.csproj') @common -o (Join-Path $work 'agent')
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: YBT.Agent yayinlanamadi.'; exit 1 }
& dotnet publish (Join-Path $root 'src\YBT.Client\YBT.Client.csproj') @common -o (Join-Path $work 'client')
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: YBT.Client yayinlanamadi.'; exit 1 }

# Revizyon 64: imza yuke girmeden (Setup icindeki dosyalar da imzali olsun).
if (-not (Invoke-YbtSign $signing @((Join-Path $work 'agent\YBT.Agent.exe'), (Join-Path $work 'client\YBT.Client.exe')))) { exit 1 }

$payloadDir = Join-Path $work 'payload'
New-Item -ItemType Directory -Force (Join-Path $payloadDir 'Agent') | Out-Null
Copy-Item (Join-Path $work 'client\YBT.Client.exe') (Join-Path $payloadDir 'YBT.Client.exe')
Copy-Item (Join-Path $work 'agent\YBT.Agent.exe') (Join-Path $payloadDir 'Agent\YBT.Agent.exe')
$problems = @()
Get-ChildItem $payloadDir -Recurse -File | Where-Object { $_.Extension -ne '.exe' } | ForEach-Object { $problems += "beklenmeyen dosya yukte: $($_.Name)" }
$zip = Join-Path $work 'payload.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($payloadDir, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
# Yuk ozet listesi (kurulum yazmadan once dogrular).
$manifest = Join-Path $work 'payload.sha256'
$lines = foreach ($rel in 'YBT.Client.exe', 'Agent/YBT.Agent.exe') {
    '{0}  {1}' -f (Get-FileHash (Join-Path $payloadDir ($rel.Replace('/', [IO.Path]::DirectorySeparatorChar))) -Algorithm SHA256).Hash.ToLowerInvariant(), $rel
}
[IO.File]::WriteAllText($manifest, (($lines -join "`n") + "`n"))

& dotnet publish (Join-Path $root 'src\YBT.Client.Setup\YBT.Client.Setup.csproj') @common "-p:PayloadZip=$zip" "-p:PayloadManifest=$manifest" -o (Join-Path $work 'setup')
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: YBT-Client-Setup yayinlanamadi.'; exit 1 }

if (-not (Invoke-YbtSign $signing @((Join-Path $work 'setup\YBT-Client-Setup.exe')))) { exit 1 }

$csproj = [xml](Get-Content (Join-Path $root 'src\Timing.Desktop\Timing.Desktop.csproj') -Raw)
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$agentExe = Join-Path $work 'agent\YBT.Agent.exe'
$setupExe = Join-Path $work 'setup\YBT-Client-Setup.exe'
$clientExe = Join-Path $work 'client\YBT.Client.exe'
$agentVersion = (& $agentExe --version | Out-String).Trim()
# Setup yonetici ister (requireAdministrator): surum dosya bilgisinden okunur.
$setupVersion = (Get-Item $setupExe).VersionInfo.ProductVersion -replace '\+.*$', ''
$clientVersion = (Get-Item $clientExe).VersionInfo.ProductVersion -replace '\+.*$', ''
if ($agentVersion -ne $version) { $problems += "Agent surumu $agentVersion, beklenen $version" }
if ($setupVersion -ne $version) { $problems += "Setup surumu $setupVersion, beklenen $version" }
if ($clientVersion -ne $version) { $problems += "Client surumu $clientVersion, beklenen $version" }

# Yuk Setup'a gomulu mu? (gomulu degilse Setup kurulum yapmaz)
$setupBytes = (Get-Item $setupExe).Length
if ($setupBytes -lt ((Get-Item $zip).Length)) { $problems += "Setup boyutu ($setupBytes) yukten kucuk: payload.zip gomulmemis" }

if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "HATA: $_" }; exit 1 }

New-Item -ItemType Directory -Force $Out | Out-Null
Copy-Item $clientExe (Join-Path $Out 'YBT.Client.exe') -Force
Copy-Item $agentExe (Join-Path $Out 'YBT.Agent.exe') -Force
Copy-Item $setupExe (Join-Path $Out 'YBT-Client-Setup.exe') -Force
$hash = (Get-FileHash (Join-Path $Out 'YBT-Client-Setup.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $Out 'YBT-Client-Setup.exe.sha256'), "$hash  YBT-Client-Setup.exe`n")
$sig = (Test-YbtSignature (Join-Path $Out 'YBT-Client-Setup.exe') $signing).Text
foreach ($f in 'YBT.Client.exe', 'YBT.Agent.exe', 'YBT-Client-Setup.exe') {
    $mb = [Math]::Round((Get-Item (Join-Path $Out $f)).Length / 1MB, 1)
    Write-Host ("Client paketi: {0} ({1} MB, surum {2})" -f (Join-Path $Out $f), $mb, $version)
}
Write-Host ("Setup SHA-256: {0} - dijital imza: {1}" -f $hash, $sig)
exit 0
