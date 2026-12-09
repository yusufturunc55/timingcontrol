# YBT kurum ici kod imzalama sertifikasi (Revizyon 67). YALNIZCA ilk kurulumda ya da sertifika yenilemesinde, gelistirme / imzalama
# bilgisayarinda, kullanici istegiyle elle calistirilir. Kalite kapisi bu betigi CALISTIRMAZ (sertifika her surumde AYNI kalir).
#
#   powershell -ExecutionPolicy Bypass -File .\tools\sertifika-olustur.ps1            # sertifika yoksa olusturur
#   powershell -ExecutionPolicy Bypass -File .\tools\sertifika-olustur.ps1 -Yenile    # suresi 90 gunden az kaldiysa yenisini olusturur
#
# Sertifika: RSA 3072 bit, SHA-256, yalnizca Code Signing (EKU 1.3.6.1.5.5.7.3.3), CA=false (baska sertifika veremez), 3 yil.
# Ozel anahtar: CurrentUser\My, Microsoft Software Key Storage Provider, DISA AKTARILAMAZ (NonExportable) - PFX uretilmez, parola yok.
# Genel anahtar: sertifika\YBT-CodeSigning.cer (depoya girer; saha bilgisayarlarina dagitilan dosya).
# Windows guvenlik ayarlarina / guvenilen kok deposuna DOKUNMAZ (guven dagitimi bilgi islem biriminin isi: docs\CLIENT_KURULUM.md).
param([switch]$Yenile)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$cerPath = Join-Path $root 'sertifika\YBT-CodeSigning.cer'
$subject = 'CN=YBT Kurum Ici Kod Imzalama, O=YBT'

if (Test-Path $cerPath) {
    $old = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 -ArgumentList $cerPath
    $mine = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Thumbprint -eq $old.Thumbprint -and $_.HasPrivateKey }
    $left = ($old.NotAfter - (Get-Date)).TotalDays
    if ($mine -and (-not $Yenile -or $left -gt 90)) {
        Write-Host "Mevcut sertifika kullanilir (yeniden uretilmez): $($old.Thumbprint), bitis $($old.NotAfter.ToString('yyyy-MM-dd'))."
        exit 0
    }
    if (-not $mine -and -not $Yenile) {
        Write-Host "HATA: depodaki sertifikanin ($($old.Thumbprint)) ozel anahtari bu bilgisayarda yok. Imzalama bilgisayarinda calistirin;"
        Write-Host '      anahtar kaybolduysa -Yenile ile yeni sertifika uretin ve saha bilgisayarlarina YENIDEN dagitin (eskisini kaldirin).'
        exit 1
    }
}

$c = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -KeyExportPolicy NonExportable -KeyUsage DigitalSignature -Provider 'Microsoft Software Key Storage Provider' `
    -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(3) -TextExtension @('2.5.29.19={critical}{text}ca=false')
New-Item -ItemType Directory -Force (Split-Path $cerPath) | Out-Null
[IO.File]::WriteAllBytes($cerPath, $c.Export('Cert'))
Write-Host "Yeni sertifika: $($c.Subject) - parmak izi $($c.Thumbprint) - bitis $($c.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "Genel anahtar: $cerPath (saha bilgisayarlarina bilgi islem birimi dagitir)."
exit 0
