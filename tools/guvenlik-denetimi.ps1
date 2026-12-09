# YBT paket guvenlik denetimi (Revizyon 64; kalite kapisi 8. asama sonunda). YALNIZCA OKUR / TARAR - Windows guvenlik ayarlarina,
# Defender'a, SmartScreen'e, Smart App Control'e dokunmaz; istisna EKLEMEZ.
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\guvenlik-denetimi.ps1 -Dir <yayin klasoru>
# Denetimler (YBT.exe, YBT.Client.exe, YBT.Agent.exe, YBT-Client-Setup.exe; Revizyon 66: + Client / Agent DLL'leri):
#   1) Windows dosya bilgisi: urun adi, aciklama, surum, simge (bos olmamali).
#   2) Dijital imza (Authenticode): imzalama tanimliysa gecerli + SHA-256 + zaman damgasi olmali; tanimsizsa "IMZASIZ" olarak raporlanir.
#      YBT_SIGN_REQUIRED=1 ya da kurum ici sertifika (Revizyon 67, sertifika\YBT-CodeSigning.cer) varken imzasiz / gecersiz dosya = BASARISIZ.
#      'Gecerli imza' (dosya degismemis, imzalayan YBT) ile 'bu bilgisayarda guvenilir yayinci' ayri yazilir.
#   3) Microsoft Defender ile dosya taramasi (MpCmdRun -Scan -ScanType 3 -DisableRemediation). Tespit = BASARISIZ (tespit adi raporlanir).
# Cikis kodu 0 = gecti, 1 = basarisiz.
param([Parameter(Mandatory = $true)][string]$Dir)

. (Join-Path $PSScriptRoot 'imza.ps1')
# Revizyon 66: Client / Agent program klasoru agaci olarak (YBT-Client-Dosyalar); agactaki BUTUN DLL'lerin imzasi da raporlanir.
$files = 'YBT.exe', 'YBT-Client-Dosyalar\YBT.Client.exe', 'YBT-Client-Dosyalar\Agent\YBT.Agent.exe', 'YBT-Client-Setup.exe'
$tree = Join-Path $Dir 'YBT-Client-Dosyalar'
$dlls = @()
if (Test-Path $tree) {
    # Yol agactan kurulur (kisa 8.3 / uzun yol farki yolu bozmasin).
    $dlls = @(Get-ChildItem $tree -Recurse -File -Filter *.dll | ForEach-Object {
        if ($_.Directory.Name -eq 'Agent') { 'YBT-Client-Dosyalar\Agent\' + $_.Name } else { 'YBT-Client-Dosyalar\' + $_.Name } })
}
$fail = @()
$config = Get-YbtSigningConfig
if ($config.Enabled) { Write-Host "Kod imzalama: ACIK - kip $($config.Mode), $($config.Subject), parmak izi $($config.Thumbprint); zaman damgasi $(if ($config.Timestamp) { $config.Timestamp } else { 'yok' })" }
elseif ($config.Required) { $fail += 'kod imzalama zorunlu ama kullanilamiyor: ' + ($config.Problems -join '; ') }
else { Write-Host ("Kod imzalama: KAPALI - " + ($config.Problems -join '; ') + '. Paket IMZASIZ olarak teslim edilir (imzali gosterilmez).') }

foreach ($n in $files) {
    $f = Join-Path $Dir $n
    if (-not (Test-Path $f)) { $fail += "$n yok"; continue }
    $v = (Get-Item $f).VersionInfo
    $ver = $v.ProductVersion -replace '\+.*$', ''
    if (-not $v.ProductName -or -not $v.FileDescription -or -not $ver) { $fail += "$n dosya bilgisi eksik (urun / aciklama / surum)" }
    $icon = $null
    try { Add-Type -AssemblyName System.Drawing; $icon = [System.Drawing.Icon]::ExtractAssociatedIcon($f) } catch { $icon = $null }
    $s = Test-YbtSignature $f $config
    Write-Host ("{0}: urun '{1}', aciklama '{2}', surum {3}, sirket '{4}', simge {5}; imza: {6}" -f $n, $v.ProductName, $v.FileDescription, $ver, $v.CompanyName, $(if ($icon) { 'var' } else { 'YOK' }), $s.Text)
    if (-not $icon) { $fail += "$n simgesi okunamadi" }
    if ($config.Enabled -and -not $s.Ok) { $fail += "$n imza dogrulanamadi: $($s.Text)" }
    if ($config.Required -and -not $s.Ok) { $fail += "$n imzasiz / gecersiz (imza zorunlu)" }
    # Revizyon 67: YBT dosyalari YBT sertifikasiyla imzali olmali (baska imzalayan kabul edilmez).
    if ($config.Enabled -and $s.Ok -and $s.SignerThumbprint -ne $config.Thumbprint) { $fail += "$n beklenmeyen imzalayan: $($s.Signer) ($($s.SignerThumbprint))" }
}

foreach ($n in $dlls) {
    $s = Test-YbtSignature (Join-Path $Dir $n) $config
    Write-Host ("{0}: imza: {1}" -f $n, $s.Text)
    if ($s.Status -ne 'NotSigned' -and -not $s.Ok) { $fail += "$n imzasi gecersiz / dogrulanamadi: $($s.Text)" }
    if ($config.Required -and -not $s.Ok) { $fail += "$n imzasiz / gecersiz (imza zorunlu)" }
}

$mp = Join-Path $env:ProgramFiles 'Windows Defender\MpCmdRun.exe'
if (-not (Test-Path $mp)) { Write-Host 'Defender taramasi: MpCmdRun.exe yok - TARANMADI.' }
else {
    # Gelistirme bilgisayarinda derleme klasoru Defender dislamasinda olabilir (MpCmdRun 0x80508023 = taranmadi). Saha bilgisayarindaki
    # gibi taransin diye dosyalar dislanmamis ortak klasore KOPYALANIP orada taranir; kopyalar sonra silinir. Dislama EKLENMEZ / DEGISTIRILMEZ.
    $scanDir = Join-Path $env:PUBLIC ('ybt-defender-taramasi-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
    New-Item -ItemType Directory -Force $scanDir | Out-Null
    foreach ($n in ($files + $dlls)) {
        $src = Join-Path $Dir $n
        if (-not (Test-Path $src)) { continue }
        $f = Join-Path $scanDir ($n -replace '[\\/]', '_')
        Copy-Item $src $f -Force
        $out = & $mp -Scan -ScanType 3 -File $f -DisableRemediation 2>&1 | Out-String
        $code = $LASTEXITCODE
        if ($code -eq 0) { Write-Host "Defender taramasi: $n - tehdit bulunmadi." }
        elseif ($code -eq 2 -and $out -match 'Threat|threats? found|found \d+ threat') {
            $name = ([regex]::Matches($out, 'Threat\s*:\s*(.+)') | ForEach-Object { $_.Groups[1].Value.Trim() }) -join ', '
            $fail += "Defender $n dosyasinda tehdit bildirdi: $name (yanlis pozitifse docs\GUVENLIK_UYUMLULUGU.md - Microsoft'a gonderim)"
        }
        else { Write-Host "Defender taramasi: $n - tarama tamamlanamadi (kod $code): $($out.Trim())"; $fail += "Defender taramasi $n icin tamamlanamadi (kod $code)" }
    }
    try { [IO.Directory]::Delete($scanDir, $true) } catch { Write-Host "Not: tarama kopyalari silinemedi: $scanDir" }
}

if ($fail.Count -gt 0) { $fail | ForEach-Object { Write-Host "HATA: $_" }; exit 1 }
Write-Host 'Guvenlik denetimi GECTI.'
exit 0
