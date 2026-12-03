# Timing Control Center - test et ve bagimsiz x64 EXE uret.
# Kullanim (bu klasorde, PowerShell'de):
#   powershell -ExecutionPolicy Bypass -File .\derle.ps1
# Cikti: dist\TimingControlCenter.exe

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

Write-Host '1/2  Otomatik testler calistiriliyor...' -ForegroundColor Cyan
dotnet test TimingControlCenter.slnx -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Testler basarisiz. EXE uretilmedi.' }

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
$target = 'dist\TimingControlCenter.exe'
try {
    Copy-Item (Join-Path $pub 'TimingControlCenter.exe') $target -Force -ErrorAction Stop
} catch {
    # Program acikken EXE kilitlidir; yeni surum ayri adla yazilir.
    $target = 'dist\TimingControlCenter-yeni.exe'
    Copy-Item (Join-Path $pub 'TimingControlCenter.exe') $target -Force
    Write-Host 'UYARI: Program acik oldugu icin dist\TimingControlCenter.exe degistirilemedi. Yeni surum dist\TimingControlCenter-yeni.exe olarak yazildi.' -ForegroundColor Yellow
}
$exe = Get-Item $target
Write-Host ("Tamam: {0}  ({1:N1} MB)" -f $exe.FullName, ($exe.Length / 1MB)) -ForegroundColor Green
