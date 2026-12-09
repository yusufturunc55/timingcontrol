# YBT Client kurulum paketini teslim klasorune yazar ve dogrular (Revizyon 67).
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\client-teslim.ps1 -Pub <yayin klasoru> [-Target C:\YBT-Client-Deploy]
# Yazilanlar (Target): YBT-Client-Setup.exe, YBT-CodeSigning.cer (YALNIZCA genel anahtar), SHA256SUMS.txt, imza-dogrulama-raporu.txt,
# KURULUM.md (docs\CLIENT_KURULUM.md kopyasi). Ozel anahtar / PFX / parola ASLA yazilmaz: hedefte .pfx / .p12 / .pvk / .key varsa
# ya da .cer dosyasi ozel anahtar iceriyorsa BASARISIZ. Hedefteki baska dosyalara dokunulmaz. Cikis kodu 0 = gecti.
param(
    [Parameter(Mandatory = $true)][string]$Pub,
    [string]$Target = 'C:\YBT-Client-Deploy'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'imza.ps1')
$fail = @()
$setupSrc = Join-Path $Pub 'YBT-Client-Setup.exe'
$cerSrc = Join-Path $root 'sertifika\YBT-CodeSigning.cer'
$guide = Join-Path $root 'docs\CLIENT_KURULUM.md'
foreach ($f in $setupSrc, $cerSrc, $guide) { if (-not (Test-Path $f)) { Write-Host "HATA: yok: $f"; exit 1 } }

$config = Get-YbtSigningConfig
New-Item -ItemType Directory -Force $Target | Out-Null
Copy-Item $setupSrc (Join-Path $Target 'YBT-Client-Setup.exe') -Force
Copy-Item $cerSrc (Join-Path $Target 'YBT-CodeSigning.cer') -Force
Copy-Item $guide (Join-Path $Target 'KURULUM.md') -Force

# Ozel anahtar asla teslim klasorunde olmamali.
$secret = @(Get-ChildItem $Target -File | Where-Object { $_.Extension -in '.pfx', '.p12', '.pvk', '.key', '.snk' })
if ($secret.Count -gt 0) { $fail += 'teslim klasorunde ozel anahtar dosyasi var: ' + (($secret | ForEach-Object { $_.Name }) -join ', ') }
$cer = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList (Join-Path $Target 'YBT-CodeSigning.cer')
if ($cer.HasPrivateKey) { $fail += 'YBT-CodeSigning.cer ozel anahtar iceriyor' }
if ($cer.Thumbprint -ne (Get-YbtInternalThumbprint)) { $fail += 'YBT-CodeSigning.cer depodaki sertifikayla ayni degil' }

$setup = Join-Path $Target 'YBT-Client-Setup.exe'
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
if ($hash -ne (Get-FileHash $setupSrc -Algorithm SHA256).Hash.ToLowerInvariant()) { $fail += 'Setup kopyasi kaynakla ayni degil (SHA-256)' }
$cerHash = (Get-FileHash (Join-Path $Target 'YBT-CodeSigning.cer') -Algorithm SHA256).Hash.ToLowerInvariant()
# Windows'ta:  Get-FileHash .\YBT-Client-Setup.exe -Algorithm SHA256
[IO.File]::WriteAllText((Join-Path $Target 'SHA256SUMS.txt'), "$hash  YBT-Client-Setup.exe`r`n$cerHash  YBT-CodeSigning.cer`r`n", (New-Object Text.UTF8Encoding $false))

$s = Test-YbtSignature $setup $config
if (-not $s.Ok) { $fail += "Setup imzasi dogrulanamadi: $($s.Text)" }
if ($s.SignerThumbprint -ne $cer.Thumbprint) { $fail += 'Setup YBT-CodeSigning.cer ile imzalanmamis' }
$version = (Get-Item $setup).VersionInfo.ProductVersion -replace '\+.*$', ''
$lines = @(
    "YBT Client $version - imza dogrulama raporu ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))",
    '',
    "Imzalama sertifikasi : $($cer.Subject)",
    "Parmak izi (SHA-1)   : $($cer.Thumbprint)",
    "Gecerlilik           : $($cer.NotBefore.ToString('yyyy-MM-dd')) - $($cer.NotAfter.ToString('yyyy-MM-dd'))",
    "Anahtar              : RSA $($cer.PublicKey.Key.KeySize) bit, imza algoritmasi $($cer.SignatureAlgorithm.FriendlyName)",
    'Tur                  : KENDINDEN IMZALI (kurum ici). Windows bu sertifikaya kendiliginden GUVENMEZ.',
    '',
    "YBT-Client-Setup.exe : $($s.Text)",
    "SHA-256              : $hash",
    '',
    'Yukteki dosyalar (program klasorune kurulanlar):'
)
$payloadReport = Join-Path $Pub 'imza-raporu.txt'
if (Test-Path $payloadReport) { $lines += @(Get-Content $payloadReport -Encoding UTF8 | Select-Object -Skip 3) }
$lines += @('',
    'ONEMLI:',
    '- "Gecerli imza" = dosya imzalandiktan sonra degismemis ve imzalayan YBT sertifikasi. Bu, Windows''un yayinciya GUVENDIGI anlamina gelmez.',
    '- Guven yalnizca bilgi islem birimi YBT-CodeSigning.cer dosyasini yetkili olarak dagittiginda kurulur (KURULUM.md).',
    '- Smart App Control (Akilli Uygulama Denetimi) kendinden imzali sertifikalari KABUL ETMEZ. SAC acik bilgisayarda kurulum engellenebilir;',
    '  bu durum SPOR-COM1 uzerinde gercek kurulumla dogrulanmadan cozulmus sayilmaz.')
[IO.File]::WriteAllText((Join-Path $Target 'imza-dogrulama-raporu.txt'), (($lines -join "`r`n") + "`r`n"), [Text.Encoding]::UTF8)

if ($fail.Count -gt 0) { $fail | ForEach-Object { Write-Host "HATA: $_" }; exit 1 }
Write-Host "Client teslim klasoru: $Target (Setup $version, SHA-256 $hash; imza: $($s.Text))"
exit 0
