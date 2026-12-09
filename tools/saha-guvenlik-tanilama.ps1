# YBT saha bilgisayari - kurulum engeli tanilamasi (Revizyon 64). YALNIZCA OKUR.
# Defender / SmartScreen / Smart App Control / AppLocker / WDAC ayarlarina DOKUNMAZ, istisna EKLEMEZ, dosya calistirmaz / silmez.
#
# Kullanim (engelin goruldugu saha bilgisayarinda; yonetici PowerShell onerilir - bazi kayitlar yalnizca yoneticiye acik):
#   powershell -ExecutionPolicy Bypass -File .\saha-guvenlik-tanilama.ps1 [-Paket <YBT-Client-Setup.exe yolu>] [-Gun 7]
# Cikti: Masaustu\ybt-guvenlik-tanilama-<zaman>.txt (rapor; bilgi islem / Microsoft'a gonderilebilir. Parola / anahtar icermez.)
param([string]$Paket = '', [int]$Gun = 7)

$ErrorActionPreference = 'Continue'
$since = (Get-Date).AddDays(-$Gun)
$out = New-Object System.Collections.Generic.List[string]
function L([string]$s) { $out.Add($s); Write-Host $s }
function Section([string]$s) { L ''; L ('==== ' + $s + ' ====') }
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

L ('YBT kurulum engeli tanilamasi - ' + (Get-Date -Format 'dd.MM.yyyy HH:mm:ss') + ' - bilgisayar ' + $env:COMPUTERNAME)
$os = Get-CimInstance Win32_OperatingSystem
L ('Windows: ' + $os.Caption + ' surum ' + $os.Version + ' derleme ' + $os.BuildNumber + ' - yonetici: ' + $admin)
if (-not $admin) { L 'NOT: yonetici olmadan bazi kayitlar (Defender gecmisi, CodeIntegrity, AppLocker) okunamayabilir.' }

Section 'Smart App Control'
$ci = Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy' -ErrorAction SilentlyContinue
$sac = $ci.VerifiedAndReputablePolicyState
$sacText = switch ($sac) { 0 { 'KAPALI' } 1 { 'ACIK (zorlamali) - imzasiz / itibarsiz uygulamalar ENGELLENIR' } 2 { 'DEGERLENDIRME' } default { 'bilinmiyor / desteklenmiyor' } }
L ("Durum: $sac = $sacText")

Section 'Microsoft Defender'
try {
    $mp = Get-MpComputerStatus -ErrorAction Stop
    L ("Antivirus: $($mp.AntivirusEnabled), gercek zamanli koruma: $($mp.RealTimeProtectionEnabled), davranis izleme: $($mp.BehaviorMonitorEnabled), imza surumu: $($mp.AntivirusSignatureVersion)")
} catch { L ('Defender durumu okunamadi: ' + $_.Exception.Message) }
try {
    $det = @(Get-MpThreatDetection -ErrorAction Stop | Where-Object { $_.InitialDetectionTime -ge $since })
    $ids = @{}
    foreach ($t in (Get-MpThreat -ErrorAction SilentlyContinue)) { $ids[$t.ThreatID] = $t.ThreatName }
    if ($det.Count -eq 0) { L "Son $Gun gunde Defender tespiti yok." }
    foreach ($d in $det) {
        L ("TESPIT: {0} - {1} (ThreatID {2}) - islem: {3} - dosya: {4}" -f $d.InitialDetectionTime, $ids[$d.ThreatID], $d.ThreatID, $d.ActionSuccess, ($d.Resources -join '; '))
    }
} catch { L ('Defender tespit gecmisi okunamadi: ' + $_.Exception.Message) }

function Show-Log([string]$log, [int[]]$ids, [string]$title, [string[]]$providers = @(), [string]$match = 'YBT|ybt') {
    Section $title
    try {
        $filter = @{ LogName = $log; Id = $ids; StartTime = $since }
        if ($providers.Count -gt 0) { $filter.ProviderName = $providers }
        $ev = @(Get-WinEvent -FilterHashtable $filter -ErrorAction Stop)
        $ybt = @($ev | Where-Object { $_.Message -match $match })
        L ("$log : son $Gun gunde $($ev.Count) olay ($($ids -join ', ')), YBT ile ilgili $($ybt.Count).")
        foreach ($e in ($ybt | Select-Object -First 15)) {
            $m = ($e.Message -replace '\s+', ' ')
            L ("  {0} olay {1}: {2}" -f $e.TimeCreated.ToString('dd.MM.yyyy HH:mm:ss'), $e.Id, $m.Substring(0, [Math]::Min(700, $m.Length)))
        }
    } catch {
        if ($_.Exception.Message -match 'No events were found') { L "$log : son $Gun gunde ilgili olay yok." }
        else { L "$log : okunamadi - $($_.Exception.Message)" }
    }
}
# Defender: 1116/1117 tespit / islem, 1006/1007 eski tespit, 1015 davranis.
Show-Log 'Microsoft-Windows-Windows Defender/Operational' @(1006, 1007, 1015, 1116, 1117, 1118, 1119) 'Defender olaylari'
# Smart App Control / WDAC (Code Integrity): 3033 / 3034 imza seviyesi, 3076 / 3077 politika (denetim / engel), 3089 imza ayrintisi, 3118 SAC.
Show-Log 'Microsoft-Windows-CodeIntegrity/Operational' @(3033, 3034, 3063, 3064, 3076, 3077, 3089, 3118) 'Code Integrity (Smart App Control / WDAC)'
# AppLocker: 8003 / 8004 EXE-DLL, 8006 / 8007 MSI-betik, 8021 / 8022 / 8025 paketli uygulama.
Show-Log 'Microsoft-Windows-AppLocker/EXE and DLL' @(8003, 8004) 'AppLocker EXE / DLL'
Show-Log 'Microsoft-Windows-AppLocker/MSI and Script' @(8006, 8007) 'AppLocker MSI / betik'
Show-Log 'Microsoft-Windows-SmartScreen/Debug' @(1000, 1001, 1002) 'SmartScreen (Debug kaydi; varsayilan kapali olabilir)'
Show-Log 'Application' @(1000, 1026) 'Uygulama hatalari (.NET / cokme)' @('Application Error', '.NET Runtime') 'YBT\.Client|YBT\.Agent|YBT-Client-Setup'

Section 'Uygulama denetimi politikalari'
$citool = Join-Path $env:windir 'System32\CiTool.exe'
if (Test-Path $citool) {
    $pol = & $citool -lp -json 2>$null | Out-String
    try {
        $j = $pol | ConvertFrom-Json
        foreach ($p in $j.Policies) { if ($p.IsEnforced) { L ("WDAC politikasi: {0} (zorlamali: {1}, sistem: {2})" -f $p.FriendlyName, $p.IsEnforced, $p.IsSystemPolicy) } }
    } catch { L 'CiTool ciktisi okunamadi (yonetici gerekebilir).' }
} else { L 'CiTool yok (eski Windows).' }
$al = Get-AppLockerPolicy -Effective -ErrorAction SilentlyContinue
if ($al) { foreach ($c in $al.RuleCollections) { L ("AppLocker {0}: {1} kural, zorlama {2}" -f $c.RuleCollectionType, $c.Count, $c.EnforcementMode) } } else { L 'AppLocker etkin politikasi yok ya da okunamadi.' }
$ss = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer' -ErrorAction SilentlyContinue).SmartScreenEnabled
$ssPol = (Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\System' -ErrorAction SilentlyContinue).EnableSmartScreen
L ("SmartScreen (uygulama ve dosyalar): $ss; grup ilkesi EnableSmartScreen: $ssPol")

Section 'YBT dosyalari'
$cands = @()
if ($Paket) { $cands += $Paket }
$cands += Get-ChildItem "$env:USERPROFILE\Desktop", "$env:USERPROFILE\Downloads", "$env:PUBLIC\Desktop" -Filter 'YBT*.exe' -ErrorAction SilentlyContinue | ForEach-Object { $_.FullName }
$cands += "$env:ProgramFiles\YBT Client\YBT.Client.exe", "$env:ProgramFiles\YBT Client\Agent\YBT.Agent.exe", "$env:ProgramFiles\YBT Client\YBT-Client-Setup.exe"
foreach ($f in ($cands | Where-Object { $_ -and (Test-Path $_) } | Select-Object -Unique)) {
    $i = Get-Item $f
    $sig = Get-AuthenticodeSignature $f
    $zone = (Get-Content $f -Stream Zone.Identifier -ErrorAction SilentlyContinue) -join ' '
    $hash = (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant()
    L ("{0}`n  surum {1}, boyut {2:N0} bayt, SHA-256 {3}`n  dijital imza: {4} {5}`n  internetten indirildi isareti (Zone.Identifier): {6}" -f $f, ($i.VersionInfo.ProductVersion), $i.Length, $hash, $sig.Status,
        $(if ($sig.SignerCertificate) { '(' + $sig.SignerCertificate.Subject + ')' } else { '' }), $(if ($zone) { $zone } else { 'yok' }))
    $sumFile = $f + '.sha256'
    if (Test-Path $sumFile) {
        $exp = ((Get-Content $sumFile -Raw).Trim() -split '\s+')[0].ToLowerInvariant()
        L ('  .sha256 dosyasiyla karsilastirma: ' + $(if ($exp -eq $hash) { 'AYNI (paket bozulmamis)' } else { "FARKLI (beklenen $exp) - paket kopyalanirken bozulmus olabilir" }))
    }
}

Section 'Ozet'
if ($sac -eq 1) { L 'Smart App Control ACIK: imzasiz ve itibari olmayan EXE dosyalari engellenir. Kalici cozum: guvenilir bir kurulustan alinmis kod imzalama sertifikasiyla imzali paket (docs\GUVENLIK_UYUMLULUGU.md). Smart App Control KAPATILMAMALIDIR.' }
L 'Bu rapor yalnizca okunarak uretildi; bilgisayarda hicbir ayar degistirilmedi.'
$file = Join-Path ([Environment]::GetFolderPath('Desktop')) ('ybt-guvenlik-tanilama-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.txt')
[IO.File]::WriteAllLines($file, $out, (New-Object System.Text.UTF8Encoding($true)))
Write-Host ''
Write-Host "Rapor: $file"
