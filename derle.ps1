# YBT (eski adi Timing Control Center) - KALITE KAPISI ve bagimsiz x64 EXE (Revizyon 49).
# Kullanim (bu klasorde, PowerShell'de):
#   powershell -ExecutionPolicy Bypass -File .\derle.ps1
# Asamalar (sirayla; biri basarisiz olursa sonrakiler calismaz, dist klasorune HICBIR SEY yazilmaz):
#   1 Statik analiz (derleyici + .NET cozumleyicileri, her uyari hata; mimari kural testleri)
#   2 Derleme (Release, butun projeler)
#   3 Birim testleri (Protocol / Racing / Storage / Reader / Server / Agent)
#   4 Entegrasyon testleri (App.Tests, revizyon disi)
#   5 Regresyon testleri (App.Tests Revizyon*, veri guvenligi haric)
#   6 Arayuz testleri (gercek WPF pencereleri, tools\arayuz-testleri.ps1; Revizyon 62: YBT Client --diag)
#   7 Veri guvenligi testleri (gercek yarislarin GECICI KOPYALARI; ozgun klasorlere yazilmaz)
#   8 Paketleme (tek dosya EXE + Revizyon 56 YBT.Server Linux x64 paketi + Revizyon 62 YBT Client / Agent / Setup, gecici klasore)
#   9 Surum denetimi (EXE surumu = csproj Version; CHANGELOG ust basligi = Version + YbtRevision)
# Yalnizca 9 asamanin hepsi gecerse dist\YBT.exe, dist\YBT-<surum>.exe, dist\YBT.Server-linux-x64.tar.gz (+ C:\YBT-Server-Deploy) ve
# dist\YBT-Client-Dosyalar\ (Revizyon 66), dist\YBT-Client-imza-raporu.txt, dist\YBT-Client-Setup.exe (+ surumlu kopya, .sha256) yazilir; cikti "Tamam:" satiriyla biter.
# Rapor: %LOCALAPPDATA%\YBT\kalite-kapisi\<zaman>\rapor.txt

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# .NET SDK'yi bul: once PATH, sonra kullanici klasorundeki kurulum.
$hasSdk = $false
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    $hasSdk = [bool](& dotnet --list-sdks 2>$null | Select-String '^10\.')
}
if (-not $hasSdk) {
    $userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
    if (Test-Path (Join-Path $userDotnet 'dotnet.exe')) {
        $env:DOTNET_ROOT = $userDotnet
        $env:PATH = "$userDotnet;$env:PATH"
    } else {
        throw '.NET 10 SDK bulunamadi. https://dotnet.microsoft.com/download/dotnet/10.0 adresinden kurun.'
    }
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
if ($PSScriptRoot.Length -gt 100 -and -not $env:TCC_ARTIFACTS) { $env:TCC_ARTIFACTS = Join-Path $env:LOCALAPPDATA 'tcc-b' }
$artifacts = if ($env:TCC_ARTIFACTS) { $env:TCC_ARTIFACTS } else { Join-Path $PSScriptRoot 'artifacts' }

$runDir = Join-Path $env:LOCALAPPDATA ('YBT\kalite-kapisi\' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force $runDir | Out-Null
$report = Join-Path $runDir 'rapor.txt'
function Write-Rapor([string]$text, [string]$color = 'Gray') {
    Write-Host $text -ForegroundColor $color
    Add-Content -Path $report -Value $text -Encoding UTF8
}

# Yeni calismadan once depo durumu kaydedilir (geri donus noktasi; kaydedilmemis degisiklikler SILINMEZ).
$head = (& git rev-parse --short HEAD 2>$null)
$dirty = @(& git status --porcelain 2>$null).Count
Write-Rapor ("Kalite kapisi basladi {0:dd.MM.yyyy HH:mm:ss} - git {1} - kaydedilmemis degisiklik {2}" -f (Get-Date), $head, $dirty) 'Cyan'
# Revizyon 95: EXE'nin kaynagi izlenebilir olsun - commit kimligi EXE'ye gomulur (AssemblyMetadata YbtSourceCommit) ve dist\YBT-<surum>.kaynak.txt
# dosyasina yazilir. Kaydedilmemis degisiklikle uretilen EXE "-degisiklikli" ekini tasir ve degisen dosyalar rapora yazilir (gizlenmez).
$script:sourceCommit = (& git rev-parse --short=10 HEAD 2>$null) + $(if ($dirty -gt 0) { '-degisiklikli' } else { '' })
if ($dirty -gt 0) { @(& git status --porcelain 2>$null) | Select-Object -First 40 | ForEach-Object { Write-Rapor ("     degisen: " + $_) } }

# Gercek yaris kopyasi testleri: C:\YBT ve Masaustu ust klasorlerindeki yarislar (yalnizca OKUNUR, testler gecici kopya kullanir).
$roots = @('C:\YBT', [Environment]::GetFolderPath('Desktop')) | Where-Object { $_ -and (Test-Path $_) }
$candidates = @($roots | ForEach-Object { Get-ChildItem $_ -Directory -ErrorAction SilentlyContinue })
$legacy = @($candidates | Where-Object {
    # Eski program yarisi: ozgun dosyalarin kopyasi Import\Eski program altinda ya da kokte EventData.txt var ama YBT.db yok (YBT'nin kendi yarisi EventData.txt'yi kendisi yazar; eski program testine girmez).
    (Test-Path (Join-Path $_.FullName 'Import\Eski program\EventData.txt')) -or ((Test-Path (Join-Path $_.FullName 'EventData.txt')) -and -not (Test-Path (Join-Path $_.FullName 'YBT.db'))) } | ForEach-Object { $_.FullName })
$ybtRaces = @($candidates | Where-Object { Test-Path (Join-Path $_.FullName 'YBT.db') } | ForEach-Object { $_.FullName })
if (-not $env:YBT_R29_REAL -and $legacy.Count -gt 0) { $env:YBT_R29_REAL = ($legacy -join ';') }
if (-not $env:YBT_R35_REAL -and $ybtRaces.Count -gt 0) { $env:YBT_R35_REAL = ($ybtRaces -join ';') }
if (-not $env:YBT_R23_REAL -and $legacy.Count -gt 0) { $env:YBT_R23_REAL = $legacy[0] }
if (-not $env:YBT_R27_REAL -and $ybtRaces.Count -gt 0) { $env:YBT_R27_REAL = (Join-Path $ybtRaces[0] 'YBT.db') }
$notChecked = @()
foreach ($v in 'YBT_R29_REAL', 'YBT_R35_REAL', 'YBT_R23_REAL', 'YBT_R27_REAL') {
    $val = [Environment]::GetEnvironmentVariable($v)
    if ($val) { Write-Rapor "  $v = $val" } else { $notChecked += $v; Write-Rapor "  UYARI: $v bulunamadi - bu gercek yaris kopyasi testi DENETLENMEDI." 'Yellow' }
}

$testResults = Join-Path $runDir 'test-sonuclari'
function Invoke-Asama([string]$no, [string]$ad, [scriptblock]$body) {
    Write-Rapor "$no  $ad ..." 'Cyan'
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $body
    if ($LASTEXITCODE -ne 0) {
        Write-Rapor "$no  $ad BASARISIZ (cikis kodu $LASTEXITCODE). EXE URETILMEDI; dist klasorundeki mevcut EXE degistirilmedi. Rapor: $report" 'Red'
        throw "Kalite kapisi: $ad basarisiz."
    }
    Write-Rapor ("$no  $ad GECTI ({0:N0} sn)" -f $sw.Elapsed.TotalSeconds) 'Green'
}
function Invoke-Test([string]$name, [string[]]$projects, [string]$filter) {
    foreach ($p in $projects) {
        $a = @('test', $p, '-c', 'Release', '--no-build', '--nologo', '-v', 'q', '--logger', "trx;LogFilePrefix=$name", '--results-directory', $testResults)
        if ($filter) { $a += @('--filter', $filter) }
        & dotnet @a
        if ($LASTEXITCODE -ne 0) {
            Get-ChildItem $testResults -Filter "$name*.trx" -ErrorAction SilentlyContinue | ForEach-Object {
                [xml]$trx = [System.IO.File]::ReadAllText($_.FullName)
                $trx.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' } | ForEach-Object {
                    Write-Rapor ("BASARISIZ TEST: " + $_.testName) 'Red'
                    Write-Rapor ([string]$_.Output.ErrorInfo.Message)
                    Write-Rapor ([string]$_.Output.ErrorInfo.StackTrace)
                }
            }
            return
        }
    }
    Get-ChildItem $testResults -Filter "$name*.trx" -ErrorAction SilentlyContinue | ForEach-Object {
        [xml]$trx = [System.IO.File]::ReadAllText($_.FullName)
        $c = $trx.TestRun.ResultSummary.Counters
        Write-Rapor ("     {0}: toplam {1}, gecen {2}, basarisiz {3}, calismayan {4}" -f $_.BaseName, $c.total, $c.passed, $c.failed, $c.notExecuted)
    }
}
$unit = @('tests\Protocol.Tests', 'tests\Racing.Tests', 'tests\Storage.Tests', 'tests\Reader.Tests', 'tests\Server.Tests', 'tests\Agent.Tests')
$app = @('tests\App.Tests')

Invoke-Asama '1/9' 'Statik analiz' {
    # Tek dosya (PublishSingleFile) cozumleyicisi de acik: paketlemede cikacak uyari (or. IL3000) burada yakalanir.
    dotnet build TimingControlCenter.slnx -c Release --nologo -v q --no-incremental -p:EnableSingleFileAnalyzer=true
    if ($LASTEXITCODE -eq 0) { Invoke-Test 'statik' $app 'Kategori=StatikAnaliz' }
}
Invoke-Asama '2/9' 'Derleme' {
    $script:desktopExe = Join-Path $artifacts 'bin\Timing.Desktop\release_win-x64\YBT.exe'
    if (-not (Test-Path $script:desktopExe)) { Write-Rapor "Derleme ciktisi bulunamadi: $script:desktopExe" 'Red'; $global:LASTEXITCODE = 1 } else { $global:LASTEXITCODE = 0 }
}
Invoke-Asama '3/9' 'Birim testleri' { Invoke-Test 'birim' $unit $null }
Invoke-Asama '4/9' 'Entegrasyon testleri' { Invoke-Test 'entegrasyon' $app 'Kategori!=VeriGuvenligi&Kategori!=StatikAnaliz&FullyQualifiedName!~App.Tests.Revizyon' }
Invoke-Asama '5/9' 'Regresyon testleri' { Invoke-Test 'regresyon' $app 'FullyQualifiedName~App.Tests.Revizyon&Kategori!=VeriGuvenligi&Kategori!=StatikAnaliz' }
Invoke-Asama '6/9' 'Arayuz testleri' {
    & powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tools\arayuz-testleri.ps1') -Exe $script:desktopExe -Out (Join-Path $runDir 'arayuz')
    Get-Content (Join-Path $runDir 'arayuz\ozet.txt') -ErrorAction SilentlyContinue | ForEach-Object { Add-Content -Path $report -Value "     $_" -Encoding UTF8 }
    # Revizyon 62: YBT Client WPF tanilamasi (surec ici gercek Agent konsol kipi, gecici klasor; kurulu servise / ProgramData'ya dokunmaz).
    if ($LASTEXITCODE -eq 0) {
        $clientExe = Join-Path $artifacts 'bin\YBT.Client\release_win-x64\YBT.Client.exe'
        $clientOut = Join-Path $runDir 'arayuz\client'
        $cp = Start-Process $clientExe -ArgumentList '--diag', "`"$clientOut`"", '--pipe', ('YBT.Agent.diag.' + [guid]::NewGuid().ToString('N')) -Wait -PassThru
        $lines = @(Get-Content (Join-Path $clientOut 'sonuc.txt') -Encoding UTF8 -ErrorAction SilentlyContinue)
        $last = $lines | Select-Object -Last 1
        Write-Rapor "     YBT Client --diag: $last"
        $lines | Where-Object { $_.StartsWith('[HATA]') } | ForEach-Object { Write-Rapor "     $_" 'Red' }
        $global:LASTEXITCODE = if ($cp.ExitCode -eq 0 -and $last -match 'HATA 0$') { 0 } else { 1 }
    }
}
Invoke-Asama '7/9' 'Veri guvenligi testleri' { Invoke-Test 'veri-guvenligi' $app 'Kategori=VeriGuvenligi' }

Invoke-Asama '8/9' 'Paketleme' {
    Get-ChildItem $env:LOCALAPPDATA -Directory -Filter 'tcc-publish*' -ErrorAction SilentlyContinue | ForEach-Object {
        try { [IO.Directory]::Delete($_.FullName, $true) } catch { Write-Host ("Not: eski gecici klasor silinemedi (kullanimda): " + $_.Exception.Message) }
    }
    $script:pub = Join-Path $env:LOCALAPPDATA ('tcc-publish-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    dotnet publish src\Timing.Desktop\Timing.Desktop.csproj -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none "-p:YbtSourceCommit=$script:sourceCommit" -o $script:pub --nologo -v q
    # Revizyon 64 / 67: kod imzalama (tools\imza.ps1). Depoda sertifika\YBT-CodeSigning.cer varken imza ZORUNLU (kurum ici sertifika,
    # ozel anahtar bu bilgisayarda); imzalanamazsa asama BASARISIZ.
    if ($LASTEXITCODE -eq 0) {
        . (Join-Path $PSScriptRoot 'tools\imza.ps1')
        if (-not (Invoke-YbtSign (Get-YbtSigningConfig) @((Join-Path $script:pub 'YBT.exe')))) { $global:LASTEXITCODE = 1 }
    }
    # Revizyon 56: merkezi sunucu paketi (framework-dependent linux-x64; icerik, LF satir sonu, parola yoklugu ve surum denetlenir).
    if ($LASTEXITCODE -eq 0) {
        & powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tools\sunucu-paketle.ps1') -Out $script:pub
        if ($LASTEXITCODE -eq 0) { Write-Rapor ("     sunucu paketi: " + (Join-Path $script:pub 'YBT.Server-linux-x64.tar.gz')) }
    }
    # Revizyon 62: YBT Client + YBT Agent + YBT-Client-Setup.exe (gomulu yuk; surum ve icerik denetlenir; Revizyon 67: imzali).
    if ($LASTEXITCODE -eq 0) {
        & powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tools\client-paketle.ps1') -Out $script:pub | ForEach-Object { Write-Rapor "     $_" }
    }
    # Revizyon 64: dosya bilgisi, dijital imza durumu ve Microsoft Defender taramasi (yalnizca okur; guvenlik ayari degistirmez).
    if ($LASTEXITCODE -eq 0) {
        & powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tools\guvenlik-denetimi.ps1') -Dir $script:pub | ForEach-Object { Write-Rapor "     $_" }
    }
}

Invoke-Asama '9/9' 'Surum denetimi' {
    [xml]$proj = [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\Timing.Desktop\Timing.Desktop.csproj'))
    $script:version = @($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
    $revision = @($proj.Project.PropertyGroup | ForEach-Object { $_.YbtRevision } | Where-Object { $_ })[0]
    $exeVersion = (Get-Item (Join-Path $script:pub 'YBT.exe')).VersionInfo.ProductVersion
    $top = Get-Content (Join-Path $PSScriptRoot 'CHANGELOG.md') -Encoding UTF8 | Where-Object { $_ -like '## *' } | Select-Object -First 1
    $okExe = $exeVersion -and $exeVersion.StartsWith($script:version)
    $okLog = $top -like "* ${script:version}: Revizyon $revision *"
    $serverDll = Join-Path $script:pub 'sunucu-yayin\YBT.Server\YBT.Server.dll'
    $serverVersion = if (Test-Path $serverDll) { (Get-Item $serverDll).VersionInfo.ProductVersion } else { '' }
    $okServer = $serverVersion -and $serverVersion.StartsWith($script:version) -and (Test-Path (Join-Path $script:pub 'YBT.Server-linux-x64.tar.gz'))
    $clientVersions = @('YBT-Client-Dosyalar\YBT.Client.exe', 'YBT-Client-Dosyalar\Agent\YBT.Agent.exe', 'YBT-Client-Setup.exe') | ForEach-Object {
        $f = Join-Path $script:pub $_
        if (Test-Path $f) { (Get-Item $f).VersionInfo.ProductVersion -replace '\+.*$', '' } else { 'yok' }
    }
    $okClient = @($clientVersions | Where-Object { $_ -ne $script:version }).Count -eq 0
    # Revizyon 95: yayinlanan YBT.exe bu kaynaktan mi derlendi - publish'in urettigi AssemblyInfo dosyasindaki commit kimligi.
    $info = Get-ChildItem $artifacts -Recurse -Filter 'Timing.Desktop.AssemblyInfo.cs' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match 'release_win-x64' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $okSource = $info -and ((Get-Content $info.FullName -Raw) -match ('YbtSourceCommit", "' + [regex]::Escape($script:sourceCommit) + '"'))
    Write-Rapor ("     kaynak commit: {0} ({1})" -f $script:sourceCommit, $(if ($okSource) { 'EXE ile ayni' } else { 'EXE commit kimligi DOGRULANAMADI' }))
    Write-Rapor "     csproj $script:version / Revizyon $revision - EXE $exeVersion - YBT.Server $serverVersion - Client/Agent/Setup $($clientVersions -join ' / ') - CHANGELOG: $top"
    $global:LASTEXITCODE = if ($okExe -and $okLog -and $okServer -and $okClient -and $okSource) { 0 } else { 1 }
}

# Butun asamalar gecti: EXE dist klasorune yazilir (once surumlu kopya; acik program dist\YBT.exe'yi kilitliyorsa YBT-yeni.exe).
New-Item -ItemType Directory -Force dist | Out-Null
$built = Join-Path $script:pub 'YBT.exe'
try { Copy-Item $built ("dist\YBT-{0}.exe" -f $script:version) -Force -ErrorAction Stop }
catch { Copy-Item $built ("dist\YBT-{0}-yeni.exe" -f $script:version) -Force; Write-Rapor ("UYARI: dist\YBT-{0}.exe acik oldugu icin dist\YBT-{0}-yeni.exe olarak yazildi." -f $script:version) 'Yellow' }
Copy-Item (Join-Path $script:pub 'YBT.Server-linux-x64.tar.gz') 'dist\YBT.Server-linux-x64.tar.gz' -Force
Write-Rapor ("Sunucu paketi: {0}" -f (Resolve-Path 'dist\YBT.Server-linux-x64.tar.gz')) 'Green'
# Revizyon 56 (kullanici istegi): sunucu paketi ayrica C:\YBT-Server-Deploy klasorune yazilir ve acilarak dogrulanir (+ .sha256, KURULUM.md).
& powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tools\sunucu-teslim.ps1') -Package (Resolve-Path 'dist\YBT.Server-linux-x64.tar.gz') -Target 'C:\YBT-Server-Deploy' | ForEach-Object { Write-Rapor "     $_" }
if ($LASTEXITCODE -ne 0) { Write-Rapor 'UYARI: sunucu paketi C:\YBT-Server-Deploy klasorune yazilamadi / dogrulanamadi (dist kopyasi gecerli).' 'Yellow' }
$target = 'dist\YBT.exe'
try {
    Copy-Item $built $target -Force -ErrorAction Stop
} catch {
    $target = 'dist\YBT-yeni.exe'
    Copy-Item $built $target -Force
    Write-Rapor 'UYARI: Program acik oldugu icin dist\YBT.exe degistirilemedi. Yeni surum dist\YBT-yeni.exe olarak yazildi.' 'Yellow'
}
# Revizyon 62: YBT Client paketi (acik Client / kurulum dosyayi kilitliyorsa -yeni adiyla).
# Revizyon 66: Client / Agent artik tek basina calismaz (DLL'leri yaninda) - dist'e program klasoru agaci + imza raporu yazilir.
$treeDst = 'dist\YBT-Client-Dosyalar'
try {
    if (Test-Path $treeDst) { [IO.Directory]::Delete((Resolve-Path $treeDst).Path, $true) }
    Copy-Item (Join-Path $script:pub 'YBT-Client-Dosyalar') $treeDst -Recurse -ErrorAction Stop
} catch { Write-Rapor "UYARI: dist\YBT-Client-Dosyalar yazilamadi (dosya kullanimda olabilir): $($_.Exception.Message)" 'Yellow' }
Copy-Item (Join-Path $script:pub 'imza-raporu.txt') 'dist\YBT-Client-imza-raporu.txt' -Force
foreach ($f in 'YBT-Client-Setup.exe', 'YBT-Client-Setup.exe.sha256') {
    $dst = Join-Path 'dist' $f
    try { Copy-Item (Join-Path $script:pub $f) $dst -Force -ErrorAction Stop }
    catch {
        $dst = Join-Path 'dist' ($f -replace '\.exe', '-yeni.exe')
        Copy-Item (Join-Path $script:pub $f) $dst -Force
        Write-Rapor "UYARI: $f kullanimda oldugu icin $dst olarak yazildi." 'Yellow'
    }
}
Copy-Item (Join-Path $script:pub 'YBT-Client-Setup.exe') ("dist\YBT-Client-Setup-{0}.exe" -f $script:version) -Force
# Revizyon 64: saha bilgisayari kurulum engeli tanilamasi (salt okunur) paketle birlikte.
Copy-Item (Join-Path $PSScriptRoot 'tools\saha-guvenlik-tanilama.ps1') 'dist\saha-guvenlik-tanilama.ps1' -Force
. (Join-Path $PSScriptRoot 'tools\imza.ps1')
$setupSig = (Test-YbtSignature ("dist\YBT-Client-Setup-{0}.exe" -f $script:version) (Get-YbtSigningConfig)).Text
Write-Rapor ("YBT Client paketi: {0} (dijital imza: {2}; SHA-256 {1})" -f (Resolve-Path ("dist\YBT-Client-Setup-{0}.exe" -f $script:version)), ((Get-Content 'dist\YBT-Client-Setup.exe.sha256' -Raw).Split(' ')[0]), $setupSig) 'Green'
# Revizyon 67 (kullanici istegi): imzali Client paketi + YBT-CodeSigning.cer + KURULUM.md + SHA256SUMS + imza raporu C:\YBT-Client-Deploy klasorune.
& powershell -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'tools\client-teslim.ps1') -Pub $script:pub -Target 'C:\YBT-Client-Deploy' | ForEach-Object { Write-Rapor "     $_" }
if ($LASTEXITCODE -ne 0) { Write-Rapor 'UYARI: Client paketi C:\YBT-Client-Deploy klasorune yazilamadi / dogrulanamadi (dist kopyasi gecerli).' 'Yellow' }
if ($notChecked.Count -gt 0) { Write-Rapor ("UYARI: denetlenmeyen gercek yaris testleri: " + ($notChecked -join ', ')) 'Yellow' }
# Revizyon 95: teslim bilgisi - surum, commit, derleme tarihi, EXE konumu, test sayilari (rapordaki trx ozetlerinden), donanim testi bekleyenler.
$tests = @(Get-Content $report -Encoding UTF8 | Where-Object { $_ -match 'toplam (\d+), gecen (\d+), basarisiz (\d+), calismayan (\d+)' } | ForEach-Object { [pscustomobject]@{ T = [int]$Matches[1]; P = [int]$Matches[2]; F = [int]$Matches[3]; N = [int]$Matches[4] } })
$ui = @(Get-Content $report -Encoding UTF8 | Where-Object { $_ -match 'Arayuz tanilamalari: (\d+) calisti, (\d+) basarisiz' } | ForEach-Object { "$($Matches[1]) calisti, $($Matches[2]) basarisiz" }) | Select-Object -Last 1
$kaynak = @(
    "YBT surum: $script:version (Revizyon $(([xml][IO.File]::ReadAllText((Join-Path $PSScriptRoot 'src\Timing.Desktop\Timing.Desktop.csproj'))).Project.PropertyGroup.YbtRevision | Where-Object { $_ } | Select-Object -First 1))",
    "Git commit: $script:sourceCommit",
    ("Derleme tarihi: {0:yyyy-MM-dd HH:mm:ss}" -f (Get-Date)),
    ("EXE: {0}" -f (Resolve-Path ("dist\YBT-{0}.exe" -f $script:version) -ErrorAction SilentlyContinue)),
    ("Otomatik testler: {0} toplam, {1} gecen, {2} basarisiz, {3} calismayan" -f ($tests | Measure-Object T -Sum).Sum, ($tests | Measure-Object P -Sum).Sum, ($tests | Measure-Object F -Sum).Sum, ($tests | Measure-Object N -Sum).Sum),
    "Arayuz tanilamalari: $ui",
    "Gercek donanim testi bekleyen ozellikler: YBT_FEATURES.md (durum 'Gercek donanim testi bekliyor').",
    "Kalite kapisi raporu: $report")
[IO.File]::WriteAllLines((Join-Path $PSScriptRoot ("dist\YBT-{0}.kaynak.txt" -f $script:version)), [string[]]$kaynak, (New-Object Text.UTF8Encoding($false)))
$kaynak | ForEach-Object { Write-Rapor ("     " + $_) }
$exe = Get-Item $target
Write-Rapor ("Tamam: {0}  ({1:N1} MB) - surum {2} - rapor {3}" -f $exe.FullName, ($exe.Length / 1MB), $script:version, $report) 'Green'
