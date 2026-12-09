# YBT kod imzalama altyapisi (Revizyon 64). Bu dosya dot-source ile kullanilir:  . .\tools\imza.ps1
#
# Imza YALNIZCA gercek, guvenilir bir kod imzalama sertifikasi tanimlandiginda atilir. Sertifika yoksa hicbir dosya imzalanmaz ve
# paket "IMZASIZ" olarak raporlanir. Kendinden imzali / test sertifikasi KABUL EDILMEZ (dosyalari guvenilir gosterir gibi olur).
#
# Yapilandirma (ortam degiskenleri; parola YAZILMAZ - ozel anahtar Windows sertifika deposunda ya da donanim anahtarinda kalir):
#   YBT_SIGN_THUMBPRINT     imzalama sertifikasinin parmak izi (CurrentUser\My ya da LocalMachine\My). Tanimsiz = imzalama kapali.
#   YBT_SIGN_TIMESTAMP_URL  RFC 3161 zaman damgasi sunucusu (sertifikayi veren kurulusun adresi; ornek http://timestamp.digicert.com).
#   YBT_SIGNTOOL            (istege bagli) signtool.exe yolu; yoksa Windows SDK klasorunde aranir.
#   YBT_SIGN_REQUIRED       1 ise imzasiz ya da dogrulanamayan dosya kalite kapisini DURDURUR (sertifika alindiktan sonra kullanin).
#
# Imza: signtool sign /sha1 <parmak izi> /fd SHA256 /tr <url> /td SHA256 /d "YBT"  (SHA-256 ozet + SHA-256 RFC 3161 zaman damgasi).

function Find-YbtSignTool {
    if ($env:YBT_SIGNTOOL -and (Test-Path $env:YBT_SIGNTOOL)) { return (Resolve-Path $env:YBT_SIGNTOOL).Path }
    $roots = @("${env:ProgramFiles(x86)}\Windows Kits\10\bin", "$env:ProgramFiles\Windows Kits\10\bin")
    foreach ($r in $roots) {
        if (-not (Test-Path $r)) { continue }
        $hit = Get-ChildItem $r -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } | Sort-Object FullName -Descending | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    return $null
}

function Get-YbtSigningConfig {
    $c = [ordered]@{ Enabled = $false; Required = ($env:YBT_SIGN_REQUIRED -eq '1'); Thumbprint = $null; Timestamp = $env:YBT_SIGN_TIMESTAMP_URL;
        SignTool = $null; Subject = $null; Problems = @() }
    if (-not $env:YBT_SIGN_THUMBPRINT) {
        $c.Problems += 'kod imzalama sertifikasi tanimli degil (YBT_SIGN_THUMBPRINT)'
        return [pscustomobject]$c
    }
    $thumb = ($env:YBT_SIGN_THUMBPRINT -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
    $c.Thumbprint = $thumb
    $cert = @(Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $thumb })[0]
    if (-not $cert) { $c.Problems += "parmak izi $thumb olan sertifika CurrentUser\My / LocalMachine\My deposunda yok" }
    else {
        $c.Subject = $cert.Subject
        $eku = @($cert.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId })
        if ($eku -notcontains '1.3.6.1.5.5.7.3.3') { $c.Problems += 'sertifika kod imzalama (Code Signing) amacli degil' }
        if (-not $cert.HasPrivateKey) { $c.Problems += 'sertifikanin ozel anahtarina erisilemiyor (donanim anahtari takili mi?)' }
        if ($cert.NotAfter -lt (Get-Date)) { $c.Problems += "sertifikanin suresi dolmus ($($cert.NotAfter))" }
        if ($cert.Subject -eq $cert.Issuer) { $c.Problems += 'kendinden imzali sertifika KABUL EDILMEZ (Windows guvenmez; dosyalari guvenilir gosterir gibi olur)' }
        $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
        $chain.ChainPolicy.RevocationMode = 'NoCheck'
        if (-not $chain.Build($cert)) { $c.Problems += 'sertifika zinciri Windows guvenilen koklerine baglanmiyor: ' + (($chain.ChainStatus | ForEach-Object { $_.StatusInformation.Trim() }) -join '; ') }
    }
    if (-not $c.Timestamp -or $c.Timestamp -notmatch '^https?://') { $c.Problems += 'zaman damgasi sunucusu tanimli degil (YBT_SIGN_TIMESTAMP_URL, RFC 3161)' }
    $c.SignTool = Find-YbtSignTool
    if (-not $c.SignTool) { $c.Problems += 'signtool.exe bulunamadi (Windows SDK - Signing Tools; ya da YBT_SIGNTOOL)' }
    $c.Enabled = ($c.Problems.Count -eq 0)
    return [pscustomobject]$c
}

# Dosyalari imzalar ve dogrular. Basarisizsa $false. Imzalama kapaliysa hicbir sey yapmaz, $true doner (durum ayrica raporlanir).
function Invoke-YbtSign([object]$Config, [string[]]$Files) {
    if (-not $Config.Enabled) { return $true }
    & $Config.SignTool sign /sha1 $Config.Thumbprint /fd SHA256 /tr $Config.Timestamp /td SHA256 /d 'YBT' @Files | ForEach-Object { Write-Host "     signtool: $_" }
    if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: signtool imzalama basarisiz.'; return $false }
    foreach ($f in $Files) {
        $s = Test-YbtSignature $f $Config
        if (-not $s.Ok) { Write-Host "HATA: imza dogrulanamadi: $f - $($s.Text)"; return $false }
    }
    return $true
}

# Bir dosyanin imza durumu: Windows dogrulamasi (Get-AuthenticodeSignature), zaman damgasi, signtool varsa SHA-256 ozet.
function Test-YbtSignature([string]$File, [object]$Config) {
    $sig = Get-AuthenticodeSignature -FilePath $File
    $r = [ordered]@{ File = (Split-Path $File -Leaf); Status = "$($sig.Status)"; Signer = $null; Timestamped = $false; Digest = 'bilinmiyor'; Ok = $false; Text = '' }
    if ($sig.SignerCertificate) { $r.Signer = $sig.SignerCertificate.GetNameInfo('SimpleName', $false) }
    $r.Timestamped = [bool]$sig.TimeStamperCertificate
    $tool = if ($Config -and $Config.SignTool) { $Config.SignTool } else { Find-YbtSignTool }
    if ($tool -and $sig.Status -ne 'NotSigned') {
        $v = & $tool verify /pa /v $File 2>&1 | Out-String
        if ($v -match 'Hash of file \((\w+)\)') { $r.Digest = $Matches[1].ToLowerInvariant() }
    }
    switch ($sig.Status) {
        'NotSigned' { $r.Text = 'IMZASIZ' }
        'Valid' {
            $r.Ok = $r.Timestamped -and ($r.Digest -eq 'sha256' -or $r.Digest -eq 'bilinmiyor')
            $r.Text = "imzali ve dogrulandi ($($r.Signer)); zaman damgasi: $(if ($r.Timestamped) { 'var' } else { 'YOK' }); ozet: $($r.Digest)"
        }
        default { $r.Text = "imza DOGRULANAMADI: $($sig.Status) - $($sig.StatusMessage)" }
    }
    return [pscustomobject]$r
}
