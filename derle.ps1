# YBT (eski adi Timing Control Center) - test et ve bagimsiz x64 EXE uret.
# Kullanim (bu klasorde, PowerShell'de):
#   powershell -ExecutionPolicy Bypass -File .\derle.ps1
# Cikti: dist\YBT.exe

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# .NET SDK'yi bul: once PATH, sonra kullanici klasorundeki kurulum. PATH'teki dotnet yalnizca calisma zamani
# (SDK'siz) olabilir; bu yuzden SDK listesine bakilir.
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

# Proje klasorunun yolu uzunsa derleme ara dosyalarini kisa bir yola al (Windows 260 karakter siniri).
if ($PSScriptRoot.Length -gt 100 -and -not $env:TCC_ARTIFACTS) {
    $env:TCC_ARTIFACTS = Join-Path $env:LOCALAPPDATA 'tcc-b'
}

# Revizyon 29: kalici regresyon testleri gercek eski program yarislarinin GECICI KOPYASI uzerinde de calisir (ozgun klasorlere yazilmaz).
# YBT_R29_REAL tanimli degilse C:\YBT altindaki eski program yarislari (kokte ya da Import\Eski program altinda EventData.txt) kullanilir.
if (-not $env:YBT_R29_REAL) {
    $ybtRoot = 'C:\YBT'
    $legacy = @()
    if (Test-Path $ybtRoot) {
        $legacy = Get-ChildItem $ybtRoot -Directory -ErrorAction SilentlyContinue | Where-Object {
            (Test-Path (Join-Path $_.FullName 'EventData.txt')) -or (Test-Path (Join-Path $_.FullName 'Import\Eski program\EventData.txt'))
        } | ForEach-Object { $_.FullName }
    }
    if ($legacy.Count -gt 0) {
        $env:YBT_R29_REAL = ($legacy -join ';')
        Write-Host ("Gercek yaris regresyon testi (gecici kopya): " + ($legacy -join ', ')) -ForegroundColor Cyan
    } else {
        Write-Host 'UYARI: C:\YBT altinda eski program yarisi bulunamadi; gercek yaris kopyasi regresyon testi DENETLENMEDI.' -ForegroundColor Yellow
    }
}

# Revizyon 35: Toplu Derece Hesaplama analizi C:\YBT altindaki YBT.db iceren yarislarin GECICI KOPYASI uzerinde de denetlenir.
if (-not $env:YBT_R35_REAL) {
    $ybtRoot = 'C:\YBT'
    $races = @()
    if (Test-Path $ybtRoot) {
        $races = Get-ChildItem $ybtRoot -Directory -ErrorAction SilentlyContinue | Where-Object {
            Test-Path (Join-Path $_.FullName 'YBT.db')
        } | ForEach-Object { $_.FullName }
    }
    if ($races.Count -gt 0) {
        $env:YBT_R35_REAL = ($races -join ';')
        Write-Host ("Toplu derece analizi gercek yaris testi (gecici kopya): " + ($races -join ', ')) -ForegroundColor Cyan
    } else {
        Write-Host 'UYARI: C:\YBT altinda YBT.db iceren yaris bulunamadi; toplu derece gercek yaris testi DENETLENMEDI.' -ForegroundColor Yellow
    }
}

Write-Host '1/2  Otomatik testler calistiriliyor...' -ForegroundColor Cyan
# Revizyon 35: test sonuclari ayrintili (trx) kaydedilir; basarisiz testin iletisi ve yigin izi asagida yazilir (aralikli hatalar kaybolmasin).
$testResults = Join-Path $env:LOCALAPPDATA 'YBT\test-sonuclari'
Remove-Item -Recurse -Force $testResults -ErrorAction SilentlyContinue
dotnet test TimingControlCenter.slnx -c Release --nologo -v q --logger 'trx' --results-directory $testResults
if ($LASTEXITCODE -ne 0) {
    Get-ChildItem $testResults -Filter '*.trx' -ErrorAction SilentlyContinue | ForEach-Object {
        [xml]$trx = [System.IO.File]::ReadAllText($_.FullName)
        $trx.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Failed' } | ForEach-Object {
            Write-Host ("BASARISIZ TEST: " + $_.testName) -ForegroundColor Red
            Write-Host $_.Output.ErrorInfo.Message
            Write-Host $_.Output.ErrorInfo.StackTrace
        }
    }
    throw "Testler basarisiz. EXE uretilmedi. Ayrintili sonuclar: $testResults"
}

Write-Host '2/2  Bagimsiz x64 EXE uretiliyor...' -ForegroundColor Cyan
# Her derleme ayri bir gecici klasore yazilir (eski klasordeki EXE acik/kilitli olsa bile derleme durmaz).
Get-ChildItem $env:LOCALAPPDATA -Directory -Filter 'tcc-publish*' -ErrorAction SilentlyContinue | ForEach-Object {
    try { [IO.Directory]::Delete($_.FullName, $true) } catch { Write-Host ("Not: eski gecici klasor silinemedi (kullanimda): " + $_.Exception.Message) }
}
$pub = Join-Path $env:LOCALAPPDATA ('tcc-publish-' + (Get-Date -Format 'yyyyMMddHHmmss'))
dotnet publish src\Timing.Desktop\Timing.Desktop.csproj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $pub --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'EXE uretimi basarisiz.' }

New-Item -ItemType Directory -Force dist | Out-Null
$target = 'dist\YBT.exe'
try {
    Copy-Item (Join-Path $pub 'YBT.exe') $target -Force -ErrorAction Stop
} catch {
    # Program acikken EXE kilitlidir; yeni surum ayri adla yazilir.
    $target = 'dist\YBT-yeni.exe'
    Copy-Item (Join-Path $pub 'YBT.exe') $target -Force
    Write-Host 'UYARI: Program acik oldugu icin dist\YBT.exe degistirilemedi. Yeni surum dist\YBT-yeni.exe olarak yazildi.' -ForegroundColor Yellow
}
$exe = Get-Item $target
Write-Host ("Tamam: {0}  ({1:N1} MB)" -f $exe.FullName, ($exe.Length / 1MB)) -ForegroundColor Green
