# YBT Docker sunucusunu YEREL AGDAKI saha bilgisayarina (ornek SPOR-COM1) acar / kapatir (Revizyon 70) - yalnizca gelistirme / test.
#   Durum : powershell -ExecutionPolicy Bypass -File .\docker\YBT-YerelAg.ps1 [-Ortam Gelistirme|Test]
#   Ac    : ... -Ac -Ip <bu bilgisayarin yerel IPv4 adresi> [-YerelPort 8088] [-SahaIp <saha bilgisayarinin IP'si>]
#   Kapat : ... -Kapat
# Kurallar:
#  - 127.0.0.1 yayini AYNEN kalir; YBT.exe ve Web Admin yerel adresle calismaya devam eder.
#  - Yayin yalnizca bu bilgisayarda gercekten tanimli TEK bir ozel (10/8, 172.16/12, 192.168/16) IPv4 adresine yapilir. Tum arayuzler,
#    genel (internet) adresi, dongu adresi KABUL EDILMEZ.
#  - Windows guvenlik duvari, modem / port yonlendirme, VPN DEGISTIRILMEZ. Betik yalnizca dar kapsamli bir guvenlik duvari kurali ONERIR;
#    kurali kullanici kendisi (yonetici PowerShell'de) ekler / kaldirir.
#  - Veritabani, birimler ve parolalar korunur: yalnizca nginx ve ybt-server yeniden olusturulur (veri birimi ayni).
param(
    [ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme',
    [switch]$Ac,
    [switch]$Kapat,
    [string]$Ip = '',
    [int]$YerelPort = 0,
    [string]$SahaIp = '',
    [int]$BeklemeSaniye = 180
)
. (Join-Path $PSScriptRoot 'YBT-Docker-Ortak.ps1')

function Test-OzelIpv4([string]$a) {
    $ip = $null
    if (-not [System.Net.IPAddress]::TryParse($a, [ref]$ip)) { return $false }
    if ($ip.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) { return $false }
    $b = $ip.GetAddressBytes()
    return ($b[0] -eq 10) -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or ($b[0] -eq 192 -and $b[1] -eq 168)
}

function Get-YerelAdresler {
    return @(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue | Where-Object { Test-OzelIpv4 $_.IPAddress } |
        ForEach-Object {
            # Sanal bagdastiricilarin (WSL / Hyper-V) ag profili yoktur: 'yok' yazilir.
            $cp = @(Get-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -ErrorAction SilentlyContinue)
            $profil = if ($cp.Count -gt 0) { [string]$cp[0].NetworkCategory } else { 'yok' }
            [pscustomobject]@{ Ip = $_.IPAddress; Arayuz = $_.InterfaceAlias; Profil = $profil }
        })
}

function Show-YerelAgDurumu($o) {
    Write-YbtBilgi "Ortam: $($o.Ortam) ($($o.Proje)); yerel adres: http://127.0.0.1:$($o.Port) (her zaman acik)"
    if ($o.YerelAgIp) {
        Write-YbtBilgi "Yerel ag erisimi ACIK: http://$($o.YerelAgIp):$($o.YerelAgPort)"
        $kural = @(Get-NetFirewallRule -DisplayName ("YBT Docker yerel ag " + $o.Proje + "*") -ErrorAction SilentlyContinue)
        if ($kural.Count -eq 0) { Write-YbtUyari 'Bu porta ait YBT guvenlik duvari kurali bulunamadi; saha bilgisayari baglanamayabilir (asagidaki oneriye bakin).' }
        else { Write-YbtBilgi ("Guvenlik duvari kurali: " + (($kural | ForEach-Object { $_.DisplayName + ' (' + $_.Enabled + ')' }) -join ', ')) }
    }
    else { Write-YbtBilgi 'Yerel ag erisimi KAPALI (yalnizca bu bilgisayar).' }
    $liste = Get-YerelAdresler
    if ($liste.Count -gt 0) {
        Write-YbtBilgi 'Bu bilgisayarin ozel IPv4 adresleri:'
        foreach ($a in $liste) { Write-Host ("    {0,-16} {1}  (ag profili: {2})" -f $a.Ip, $a.Arayuz, $a.Profil) }
    }
}

function Show-GuvenlikDuvariOnerisi($o, [string]$saha) {
    $uzak = if ($saha) { $saha } else { '<saha-bilgisayari-IP>' }
    Write-Host ''
    Write-YbtBilgi 'GUVENLIK DUVARI (otomatik EKLENMEDI). Saha bilgisayarinin baglanabilmesi icin YONETICI PowerShell''de kendiniz ekleyin;'
    Write-YbtBilgi 'kural yalnizca saha bilgisayarinin IP adresine, yalnizca bu porta ve yalnizca Ozel ag profiline izin verir:'
    Write-Host ("    New-NetFirewallRule -DisplayName ""YBT Docker yerel ag {0} {1}"" -Direction Inbound -Action Allow -Protocol TCP -LocalPort {1} -RemoteAddress {2} -Profile Private" -f $o.Proje, $o.YerelAgPort, $uzak)
    Write-YbtBilgi 'Kaldirmak icin:'
    Write-Host ("    Remove-NetFirewallRule -DisplayName ""YBT Docker yerel ag {0} {1}""" -f $o.Proje, $o.YerelAgPort)
    Write-YbtBilgi 'Modemde / guvenlik duvarinda port YONLENDIRMEYIN (internete acmayin). Uretimde HTTPS zorunludur.'
}

function Restart-YbtYayin($o) {
    Save-YbtAyar $o
    Write-YbtBilgi 'Nginx ve YBT.Server yeni yayin ayariyla yeniden olusturuluyor (veritabani ve birimler korunur)...'
    if ((Invoke-YbtCompose $o @('up', '-d', '--no-build', 'ybt-server', 'nginx')) -ne 0) { Write-YbtHata 'docker compose up basarisiz.'; Show-YbtSorunlar $o; return $false }
    if (-not (Wait-YbtHazir $o $BeklemeSaniye)) { Write-YbtHata "Servisler $BeklemeSaniye sn icinde hazir olmadi."; Show-YbtSorunlar $o; return $false }
    return $true
}

if (-not (Test-YbtDocker)) { exit 1 }
$o = Get-YbtOrtam $Ortam
if (-not $o.Surum) { $o.Surum = Get-YbtKaynakSurum }
if (-not (Get-YbtKonteyner $o.Nginx).Var) { Write-YbtHata "$($o.Proje) calismiyor. Once: docker\YBT-Baslat.ps1 -Ortam $Ortam"; exit 1 }

if ($Ac -and $Kapat) { Write-YbtHata '-Ac ve -Kapat birlikte verilemez.'; exit 1 }

if ($Kapat) {
    if (-not $o.YerelAgIp) { Write-YbtBilgi 'Yerel ag erisimi zaten kapali.'; exit 0 }
    $eskiPort = $o.YerelAgPort
    $o.YerelAgIp = $null
    $o.YerelAgPort = 0
    if (-not (Restart-YbtYayin $o)) { exit 1 }
    Write-YbtBilgi "Yerel ag erisimi KAPATILDI. Yalnizca http://127.0.0.1:$($o.Port)"
    Write-YbtBilgi ("Eklediyseniz guvenlik duvari kuralini kaldirin: Remove-NetFirewallRule -DisplayName ""YBT Docker yerel ag {0} {1}""" -f $o.Proje, $eskiPort)
    exit 0
}

if (-not $Ac) {
    Show-YerelAgDurumu $o
    exit 0
}

# ---- Ac
$Ip = $Ip.Trim()
if (-not $Ip) { Write-YbtHata '-Ip verilmedi. Bu bilgisayarin yerel ag adresini verin (durum icin betigi parametresiz calistirin).'; Show-YerelAgDurumu $o; exit 1 }
if (-not (Test-OzelIpv4 $Ip)) { Write-YbtHata "$Ip ozel (yerel ag) IPv4 adresi degil. Internete / tum arayuzlere yayin yapilmaz."; exit 1 }
$tanimli = @(Get-YerelAdresler | Where-Object { $_.Ip -eq $Ip })
if ($tanimli.Count -eq 0) { Write-YbtHata "$Ip bu bilgisayarda tanimli degil."; Show-YerelAgDurumu $o; exit 1 }
if ($tanimli[0].Profil -eq 'Public') {
    Write-YbtUyari "$Ip arayuzunun ag profili 'Genel' (Public). Guvenlik duvari kurali Ozel profile verildigi icin baglanti engellenir; ag profilini Windows Ayarlari'ndan kendiniz 'Ozel' yapmaniz gerekir (betik degistirmez)."
}
if ($SahaIp -and -not (Test-OzelIpv4 $SahaIp.Trim())) { Write-YbtHata "-SahaIp ($SahaIp) ozel IPv4 adresi degil."; exit 1 }
$port = if ($YerelPort -gt 0) { $YerelPort } else { $o.Port }
if ($port -lt 1024 -or $port -gt 65535) { Write-YbtHata "Gecersiz port: $port"; exit 1 }
$kullanan = @(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue | Where-Object { $_.LocalAddress -in @($Ip, '0.0.0.0', '::') })
if ($kullanan.Count -gt 0 -and -not ($o.YerelAgIp -eq $Ip -and $o.YerelAgPort -eq $port)) {
    $p = Get-Process -Id $kullanan[0].OwningProcess -ErrorAction SilentlyContinue
    if (-not $p -or $p.ProcessName -notmatch 'docker|wslrelay|com\.docker') { Write-YbtHata "$($Ip):$port kullanimda ($(if ($p) { $p.ProcessName } else { 'PID ' + $kullanan[0].OwningProcess })). -YerelPort ile baska port verin."; exit 1 }
}
$o.YerelAgIp = $Ip
$o.YerelAgPort = $port
if (-not (Restart-YbtYayin $o)) { exit 1 }
$yerel = Invoke-YbtHttp ("http://127.0.0.1:{0}/health/ready" -f $o.Port)
$lan = Invoke-YbtHttp ("http://{0}:{1}/health/ready" -f $Ip, $port)
if ($yerel.Kod -ne 200) { Write-YbtHata "Yerel adres yanit vermiyor (HTTP $($yerel.Kod))."; exit 1 }
Write-YbtBilgi "Yerel adres calisiyor: http://127.0.0.1:$($o.Port)"
if ($lan.Kod -eq 200) { Write-YbtBilgi "Yerel ag adresi bu bilgisayardan dogrulandi: http://$($Ip):$port (saha bilgisayarindan erisim guvenlik duvari kuralina baglidir)." }
else { Write-YbtUyari "Yerel ag adresi bu bilgisayardan yanit vermedi (HTTP $($lan.Kod)); Docker Desktop yayinini denetleyin." }
Write-YbtBilgi "Saha bilgisayarinda YBT Client -> Merkezi sunucu: http://$($Ip):$port  ve 'Yerel gelistirme ortami (HTTP)' isaretli."
Show-GuvenlikDuvariOnerisi $o $SahaIp.Trim()
exit 0
