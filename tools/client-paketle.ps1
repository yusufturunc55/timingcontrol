# YBT Client + YBT Agent Windows kurulum paketi (Revizyon 62).
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\client-paketle.ps1 -Out <klasor>
# Cikti:     <klasor>\YBT-Client-Dosyalar\ (program klasoru agaci: YBT.Client.exe + DLL'ler, Agent\YBT.Agent.exe + DLL'ler)
#            <klasor>\YBT-Client-Setup.exe (yonetici ister; icinde payload.zip = yukaridaki agac)
#            <klasor>\YBT-Client-Setup.exe.sha256, <klasor>\imza-raporu.txt
# Denetimler: Agent --version = Setup = Client = csproj surumu; payload icerigi; pakette parola / anahtar dosyasi yok.
# Revizyon 64: kod imzalama sertifikasi tanimliysa (tools\imza.ps1) yuk dosyalari yuke girmeden, Setup derlendikten sonra SHA-256 +
# RFC 3161 zaman damgasiyla imzalanir; tanimli degilse paket IMZASIZ kalir ve oyle raporlanir. Yukun SHA-256 ozet listesi
# (payload.sha256) Setup'a gomulur. Basarisizsa cikis kodu 1.
# Revizyon 66 (Smart App Control): tek dosya EXE'ler yerel DLL'leri ARTIK gecici klasore (%TEMP%\.net) cikarip oradan YUKLEMEZ
# (IncludeNativeLibrariesForSelfExtract=false; 0.12.0 - 0.12.4'te imzasiz e_sqlite3.dll oraya cikariliyordu). Yerel DLL'ler program
# klasorune acik dosya olarak kurulur. Yukteki BUTUN .exe / .dll dosyalarinin imzasi denetlenir: gecerli imzali (Microsoft / ucuncu
# taraf) dosyaya DOKUNULMAZ, imzasiz dosya (YBT dosyalari, e_sqlite3.dll) sertifika varsa imzalanir, baska durum (bozuk / guvenilmeyen
# imza) paketi DURDURUR.
param([Parameter(Mandatory = $true)][string]$Out)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'imza.ps1')
$signing = Get-YbtSigningConfig
$root = Split-Path $PSScriptRoot -Parent
$work = Join-Path $Out 'client-yayin'
if (Test-Path $work) { [IO.Directory]::Delete($work, $true) }
New-Item -ItemType Directory -Force $work | Out-Null

$common = @('-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=false',
    '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none', '--nologo', '-v', 'q')

& dotnet publish (Join-Path $root 'src\YBT.Agent\YBT.Agent.csproj') @common -o (Join-Path $work 'agent')
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: YBT.Agent yayinlanamadi.'; exit 1 }
& dotnet publish (Join-Path $root 'src\YBT.Client\YBT.Client.csproj') @common -o (Join-Path $work 'client')
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: YBT.Client yayinlanamadi.'; exit 1 }

# Yuk agaci = program klasoru: kok = Client yayini, Agent\ = Agent yayini.
$payloadDir = Join-Path $work 'payload'
New-Item -ItemType Directory -Force (Join-Path $payloadDir 'Agent') | Out-Null
$problems = @()
foreach ($pair in @(@('client', $payloadDir), @('agent', (Join-Path $payloadDir 'Agent')))) {
    Get-ChildItem (Join-Path $work $pair[0]) -File | ForEach-Object {
        if ($_.Extension -notin '.exe', '.dll') { $problems += "beklenmeyen dosya yayinda ($($pair[0])): $($_.Name)" }
        else { Copy-Item $_.FullName (Join-Path $pair[1] $_.Name) }
    }
}
foreach ($must in 'YBT.Client.exe', 'Agent\YBT.Agent.exe') { if (-not (Test-Path (Join-Path $payloadDir $must))) { $problems += "yukte $must yok" } }

# Imza yuke girmeden. Gecerli imzali dosya korunur; imzasizlar imzalanir (sertifika varsa); diger durumlar paketi durdurur.
# Yuk ici yol agactan kurulur (kok ya da Agent\); kisa (8.3) / uzun yol farki yolu bozmasin.
function Get-YbtPayloadRel($file) { if ($file.Directory.Name -eq 'Agent') { 'Agent\' + $file.Name } else { $file.Name } }
$payloadFiles = @(Get-ChildItem $payloadDir -Recurse -File | Sort-Object FullName)
$toSign = @()
foreach ($f in $payloadFiles) {
    $st = "$((Get-AuthenticodeSignature $f.FullName).Status)"
    if ($st -eq 'NotSigned') { $toSign += $f.FullName }
    elseif ($st -ne 'Valid') { $problems += "yukteki dosyanin imzasi gecersiz / guvenilmiyor ($st): $($f.Name)" }
}
if ($problems.Count -gt 0) { $problems | ForEach-Object { Write-Host "HATA: $_" }; exit 1 }
if ($toSign.Count -gt 0 -and -not (Invoke-YbtSign $signing $toSign)) { exit 1 }
$report = foreach ($f in $payloadFiles) {
    $rel = (Get-YbtPayloadRel $f)
    $sg = Get-AuthenticodeSignature $f.FullName
    $who = if ($sg.SignerCertificate) { $sg.SignerCertificate.GetNameInfo('SimpleName', $false) } else { '-' }
    $what = if ($toSign -contains $f.FullName) { if ($signing.Enabled) { 'YBT sertifikasiyla imzalandi' } else { 'IMZASIZ (sertifika yok)' } } else { 'onceden imzali, korundu' }
    '{0,-36} {1,-10} {2,-24} {3}' -f $rel, $sg.Status, $who, $what
}

$zip = Join-Path $work 'payload.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($payloadDir, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
# Yuk ozet listesi (kurulum yazmadan once dogrular): yukteki BUTUN dosyalar.
$manifest = Join-Path $work 'payload.sha256'
$lines = foreach ($f in $payloadFiles) {
    '{0}  {1}' -f (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), (Get-YbtPayloadRel $f).Replace('\', '/')
}
[IO.File]::WriteAllText($manifest, (($lines -join "`n") + "`n"))

& dotnet publish (Join-Path $root 'src\YBT.Client.Setup\YBT.Client.Setup.csproj') @common "-p:PayloadZip=$zip" "-p:PayloadManifest=$manifest" -o (Join-Path $work 'setup')
if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: YBT-Client-Setup yayinlanamadi.'; exit 1 }
# Setup tek dosya olarak dagitilir: yaninda baska dosya OLMAMALI. e_sqlite3.dll ortak cekirdekten gelir; Setup SQLite kullanmaz ve
# yuklemez (Revizyon66 testi kaynakta denetler) - dagitilmaz.
Get-ChildItem (Join-Path $work 'setup') -File | Where-Object { $_.Name -notin 'YBT-Client-Setup.exe', 'e_sqlite3.dll' } | ForEach-Object { $problems += "Setup yayininda beklenmeyen dosya: $($_.Name)" }
if (-not (Invoke-YbtSign $signing @((Join-Path $work 'setup\YBT-Client-Setup.exe')))) { exit 1 }

$csproj = [xml](Get-Content (Join-Path $root 'src\Timing.Desktop\Timing.Desktop.csproj') -Raw)
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
$agentExe = Join-Path $payloadDir 'Agent\YBT.Agent.exe'
$setupExe = Join-Path $work 'setup\YBT-Client-Setup.exe'
$clientExe = Join-Path $payloadDir 'YBT.Client.exe'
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
$tree = Join-Path $Out 'YBT-Client-Dosyalar'
if (Test-Path $tree) { [IO.Directory]::Delete($tree, $true) }
Copy-Item $payloadDir $tree -Recurse
Copy-Item $setupExe (Join-Path $Out 'YBT-Client-Setup.exe') -Force
$hash = (Get-FileHash (Join-Path $Out 'YBT-Client-Setup.exe') -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $Out 'YBT-Client-Setup.exe.sha256'), "$hash  YBT-Client-Setup.exe`n")
$sig = (Test-YbtSignature (Join-Path $Out 'YBT-Client-Setup.exe') $signing).Text
$header = @("YBT Client $version - dijital imza durumu (Windows dogrulamasi).",
    'Kod imzalama: ' + $(if ($signing.Enabled) { "ACIK ($($signing.Subject))" } else { 'KAPALI - ' + ($signing.Problems -join '; ') }), '')
$all = $header + $report + @('{0,-36} {1}' -f 'YBT-Client-Setup.exe (paket)', $sig)
[IO.File]::WriteAllText((Join-Path $Out 'imza-raporu.txt'), (($all -join "`r`n") + "`r`n"), [Text.Encoding]::UTF8)
$report | ForEach-Object { Write-Host "imza: $_" }
foreach ($f in 'YBT-Client-Dosyalar\YBT.Client.exe', 'YBT-Client-Dosyalar\Agent\YBT.Agent.exe', 'YBT-Client-Setup.exe') {
    $mb = [Math]::Round((Get-Item (Join-Path $Out $f)).Length / 1MB, 1)
    Write-Host ("Client paketi: {0} ({1} MB, surum {2})" -f (Join-Path $Out $f), $mb, $version)
}
Write-Host ("Setup SHA-256: {0} - dijital imza: {1}" -f $hash, $sig)
exit 0
