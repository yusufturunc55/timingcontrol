# YBT kod imzalama altyapisi (Revizyon 64; Revizyon 67 kurum ici sertifika). Dot-source ile kullanilir:  . .\tools\imza.ps1
#
# Iki kip:
#  1) KURUM ICI (Revizyon 67, varsayilan): depodaki sertifika\YBT-CodeSigning.cer (YALNIZCA genel anahtar) ile ayni parmak izine sahip,
#     ozel anahtari bu gelistirme bilgisayarinin CurrentUser\My deposunda DISA AKTARILAMAZ (NonExportable) olarak duran kendinden imzali
#     "YBT Kurum Ici Kod Imzalama" sertifikasi. Bu kipte imza ZORUNLUDUR: ozel anahtar yoksa / imza dogrulanamazsa kalite kapisi DURUR.
#     Kendinden imzali sertifika HER YENI SURUMDE AYNIDIR (yeniden uretilmez). Windows bu sertifikaya kendiliginden GUVENMEZ: saha
#     bilgisayarinda guven, bilgi islem biriminin YBT-CodeSigning.cer dosyasini yetkili olarak dagitmasiyla kurulur
#     (docs\CLIENT_KURULUM.md). Smart App Control bu sertifikayi KABUL ETMEZ (yalnizca guvenilir saglayicilarin sertifikalari).
#     "Gecerli imza" (dosya degismemis, imzalayan YBT) ile "guvenilir yayinci" (Windows'un sertifikaya guvenmesi) AYRI raporlanir.
#  2) TICARI: YBT_SIGN_THUMBPRINT tanimliysa (Microsoft Guvenilir Kok Programi'ndaki bir kurulustan alinmis sertifika). Kendinden
#     imzali sertifika bu kipte kabul edilmez; zincir Windows'un guvenilen koklerine baglanmali; RFC 3161 zaman damgasi zorunlu.
#
# Ortam degiskenleri (parola YAZILMAZ; PFX dosyasi KULLANILMAZ):
#   YBT_SIGN_THUMBPRINT     ticari sertifikanin parmak izi (tanimliysa kurum ici kipin yerine gecer)
#   YBT_SIGN_TIMESTAMP_URL  RFC 3161 zaman damgasi sunucusu (ticari kipte zorunlu; kurum ici kipte istege bagli - dosya ozeti disari gider)
#   YBT_SIGNTOOL            (istege bagli) signtool.exe yolu (yoksa PowerShell Set-AuthenticodeSignature kullanilir)
#   YBT_SIGN_REQUIRED       1 ise ticari kipte de imzasiz dosya kalite kapisini durdurur
#
# Imza: SHA-256 ozet; imzalayan sertifika imzaya gomulur. Ozet algoritmasi imzadan (PKCS#7) okunarak dogrulanir.

$script:YbtInternalCer = Join-Path (Split-Path $PSScriptRoot -Parent) 'sertifika\YBT-CodeSigning.cer'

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

# Depodaki genel sertifikanin parmak izi (yoksa $null).
function Get-YbtInternalThumbprint {
    if (-not (Test-Path $script:YbtInternalCer)) { return $null }
    $c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList $script:YbtInternalCer
    return $c.Thumbprint.ToUpperInvariant()
}

function Get-YbtSigningConfig {
    $c = [ordered]@{ Enabled = $false; Required = ($env:YBT_SIGN_REQUIRED -eq '1'); Mode = 'Yok'; Thumbprint = $null; InternalThumbprint = (Get-YbtInternalThumbprint)
        Timestamp = $env:YBT_SIGN_TIMESTAMP_URL; SignTool = $null; Subject = $null; Certificate = $null; Problems = @() }
    if ($env:YBT_SIGN_THUMBPRINT) { $c.Mode = 'Ticari'; $c.Thumbprint = ($env:YBT_SIGN_THUMBPRINT -replace '[^0-9A-Fa-f]', '').ToUpperInvariant() }
    elseif ($c.InternalThumbprint) { $c.Mode = 'KurumIci'; $c.Thumbprint = $c.InternalThumbprint; $c.Required = $true }
    else {
        $c.Problems += 'kod imzalama sertifikasi tanimli degil (sertifika\YBT-CodeSigning.cer ya da YBT_SIGN_THUMBPRINT)'
        return [pscustomobject]$c
    }
    $cert = @(Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $c.Thumbprint })[0]
    if (-not $cert) { $c.Problems += "parmak izi $($c.Thumbprint) olan sertifika CurrentUser\My / LocalMachine\My deposunda yok (ozel anahtar bu bilgisayarda degil)" }
    else {
        $c.Subject = $cert.Subject
        $c.Certificate = $cert
        $eku = @($cert.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId })
        if ($eku -notcontains '1.3.6.1.5.5.7.3.3') { $c.Problems += 'sertifika kod imzalama (Code Signing) amacli degil' }
        if (-not $cert.HasPrivateKey) { $c.Problems += 'sertifikanin ozel anahtarina erisilemiyor (donanim anahtari takili mi?)' }
        if ($cert.NotAfter -lt (Get-Date)) { $c.Problems += "sertifikanin suresi dolmus ($($cert.NotAfter))" }
        if ($c.Mode -eq 'Ticari') {
            if ($cert.Subject -eq $cert.Issuer) { $c.Problems += 'ticari kipte kendinden imzali sertifika kabul edilmez (kurum ici kip: sertifika\YBT-CodeSigning.cer)' }
            $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
            $chain.ChainPolicy.RevocationMode = 'NoCheck'
            if (-not $chain.Build($cert)) { $c.Problems += 'sertifika zinciri Windows guvenilen koklerine baglanmiyor: ' + (($chain.ChainStatus | ForEach-Object { $_.StatusInformation.Trim() }) -join '; ') }
            if (-not $c.Timestamp -or $c.Timestamp -notmatch '^https?://') { $c.Problems += 'zaman damgasi sunucusu tanimli degil (YBT_SIGN_TIMESTAMP_URL, RFC 3161)' }
        }
        else {
            if ($cert.Subject -ne $cert.Issuer) { $c.Problems += 'kurum ici sertifika kendinden imzali olmali (depodaki YBT-CodeSigning.cer ile ayni)' }
            if ($cert.PublicKey.Key.KeySize -lt 3072) { $c.Problems += "kurum ici sertifika anahtari $($cert.PublicKey.Key.KeySize) bit (en az 3072)" }
            if ($c.Timestamp -and $c.Timestamp -notmatch '^https?://') { $c.Problems += 'YBT_SIGN_TIMESTAMP_URL gecersiz' }
        }
    }
    $c.SignTool = Find-YbtSignTool
    $c.Enabled = ($c.Problems.Count -eq 0)
    return [pscustomobject]$c
}

# PE dosyasinin Authenticode imzasindaki (PKCS#7) ozet algoritmasi: 'sha256', 'sha1', ... ya da 'bilinmiyor'.
function Get-YbtSignatureDigest([string]$File) {
    try {
        $b = [IO.File]::ReadAllBytes($File)
        $pe = [BitConverter]::ToInt32($b, 0x3C)
        $opt = $pe + 24
        $magic = [BitConverter]::ToUInt16($b, $opt)
        $dd = if ($magic -eq 0x20B) { $opt + 112 } else { $opt + 96 }
        $secOff = [BitConverter]::ToInt32($b, $dd + 4 * 8)
        $secLen = [BitConverter]::ToInt32($b, $dd + 4 * 8 + 4)
        if ($secOff -le 0 -or $secLen -le 8) { return 'bilinmiyor' }
        $len = [BitConverter]::ToInt32($b, $secOff)
        $blob = New-Object byte[] ($len - 8)
        [Array]::Copy($b, $secOff + 8, $blob, 0, $len - 8)
        Add-Type -AssemblyName System.Security
        $cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
        $cms.Decode($blob)
        switch ($cms.SignerInfos[0].DigestAlgorithm.Value) {
            '2.16.840.1.101.3.4.2.1' { return 'sha256' }
            '2.16.840.1.101.3.4.2.2' { return 'sha384' }
            '2.16.840.1.101.3.4.2.3' { return 'sha512' }
            '1.3.14.3.2.26' { return 'sha1' }
            default { return $cms.SignerInfos[0].DigestAlgorithm.Value }
        }
    } catch { return 'bilinmiyor' }
}

# Dosyalari imzalar ve dogrular. Basarisizsa $false. Imzalama kapali ve zorunlu degilse hicbir sey yapmaz, $true doner.
function Invoke-YbtSign([object]$Config, [string[]]$Files) {
    if (-not $Config.Enabled) {
        if ($Config.Required) { Write-Host ('HATA: kod imzalama zorunlu ama kullanilamiyor: ' + ($Config.Problems -join '; ')); return $false }
        return $true
    }
    if ($Config.Mode -eq 'Ticari' -and $Config.SignTool) {
        & $Config.SignTool sign /sha1 $Config.Thumbprint /fd SHA256 /tr $Config.Timestamp /td SHA256 /d 'YBT' @Files | ForEach-Object { Write-Host "     signtool: $_" }
        if ($LASTEXITCODE -ne 0) { Write-Host 'HATA: signtool imzalama basarisiz.'; return $false }
    }
    else {
        foreach ($f in $Files) {
            $p = @{ FilePath = $f; Certificate = $Config.Certificate; HashAlgorithm = 'SHA256'; IncludeChain = 'Signer' }
            if ($Config.Timestamp) { $p.TimestampServer = $Config.Timestamp }
            $r = Set-AuthenticodeSignature @p
            if ("$($r.Status)" -in 'NotSigned', 'HashMismatch', 'NotSupportedFileFormat') { Write-Host "HATA: imzalanamadi: $f - $($r.Status) $($r.StatusMessage)"; return $false }
        }
    }
    foreach ($f in $Files) {
        $s = Test-YbtSignature $f $Config
        if (-not $s.Ok) { Write-Host "HATA: imza dogrulanamadi: $f - $($s.Text)"; return $false }
    }
    return $true
}

# Bir dosyanin imza durumu. Alanlar: Status (Windows dogrulamasi), Signer, SignerThumbprint, Timestamped, Digest,
# Intact (imza var ve dosya imzadan sonra degismemis), TrustedHere (bu bilgisayar imzalayana guveniyor), Internal (YBT kurum ici
# sertifikasi), Ok (kalite kapisi kabul ediyor), Text.
function Test-YbtSignature([string]$File, [object]$Config) {
    $sig = Get-AuthenticodeSignature -FilePath $File
    $internal = if ($Config -and $Config.InternalThumbprint) { $Config.InternalThumbprint } else { Get-YbtInternalThumbprint }
    $r = [ordered]@{ File = (Split-Path $File -Leaf); Status = "$($sig.Status)"; Signer = $null; SignerThumbprint = $null; Timestamped = $false
        Digest = 'bilinmiyor'; Intact = $false; TrustedHere = $false; Internal = $false; Ok = $false; Text = '' }
    if ($sig.SignerCertificate) {
        $r.Signer = $sig.SignerCertificate.GetNameInfo('SimpleName', $false)
        $r.SignerThumbprint = $sig.SignerCertificate.Thumbprint.ToUpperInvariant()
        $r.Internal = ($internal -and $r.SignerThumbprint -eq $internal)
    }
    $r.Timestamped = [bool]$sig.TimeStamperCertificate
    if ($sig.Status -ne 'NotSigned') { $r.Digest = Get-YbtSignatureDigest $File }
    $ts = if ($r.Timestamped) { 'var' } else { 'yok' }
    switch ("$($sig.Status)") {
        'NotSigned' { $r.Text = 'IMZASIZ' }
        'HashMismatch' { $r.Text = 'IMZA BOZUK: dosya imzalandiktan sonra degistirilmis (HashMismatch)' }
        'Valid' {
            $r.Intact = $true; $r.TrustedHere = $true
            # Kurum ici sertifika zaman damgasiz olabilir; diger (Microsoft / ticari) imzalar zaman damgali olmali.
            $r.Ok = ($r.Digest -eq 'sha256') -and ($r.Internal -or $r.Timestamped)
            $r.Text = "imzali, gecerli ve bu bilgisayarda guvenilir ($($r.Signer)); ozet: $($r.Digest); zaman damgasi: $ts"
        }
        default {
            # Kendinden imzali YBT sertifikasi: Windows zinciri "guvenilmeyen kok" ile bitirir (UnknownError). Ozet dogru (HashMismatch degil)
            # ve imzalayan depodaki YBT-CodeSigning.cer ise imza GECERLI, ancak bu bilgisayar yayinciya GUVENMIYOR - ayri raporlanir.
            if ($r.Internal -and "$($sig.Status)" -in 'UnknownError', 'NotTrusted') {
                $r.Intact = $true
                $r.Ok = ($r.Digest -eq 'sha256')
                $r.Text = "YBT kurum ici sertifikasiyla imzali, imza butun (ozet: $($r.Digest); zaman damgasi: $ts); bu bilgisayar sertifikaya GUVENMIYOR (YBT-CodeSigning.cer yetkili olarak kurulmamis)"
            }
            else { $r.Text = "imza DOGRULANAMADI: $($sig.Status) - $($sig.StatusMessage)" }
        }
    }
    return [pscustomobject]$r
}
