# YBT Docker gercek entegrasyon testleri (Revizyon 59). YALNIZCA "ybt-test" projesinde (Test ortami, 127.0.0.1:8089) calisir;
# gelistirme ortamina (ybt-dev) yalnizca -GeriYuklemeTesti ile YEDEK ALMAK icin dokunulur (salt okunur pg_dump).
# Volume silinmez, "down" calistirilmaz, baska Docker projelerine dokunulmaz. Gercek yaris verisi (C:\YBT) kullanilmaz.
# Test yoneticisi parolasi rastgele uretilir, EKRANA YAZILMAZ; yalnizca bu kullanicinin okuyabildigi dosyada saklanir:
#   %LOCALAPPDATA%\YBT\docker\ybt-test\secrets\test-yonetici.txt
# Kullanim:
#   powershell -ExecutionPolicy Bypass -File .\tools\docker-testleri.ps1 [-GeriYuklemeTesti] [-Rapor <dosya>] [-Exe <YBT.exe>]
param([switch]$GeriYuklemeTesti, [string]$Rapor = '', [string]$Exe = '', [switch]$SureDolumuTesti)

# 'Continue': docker komutlari ilerleme bilgisini stderr'e yazar; basari / hata cikis kodu ve HTTP sonuclariyla olculur.
$ErrorActionPreference = 'Continue'
$repo = Split-Path $PSScriptRoot -Parent
. (Join-Path $repo 'docker\YBT-Docker-Ortak.ps1')
Add-Type -AssemblyName System.Net.Http

$o = Get-YbtOrtam -Ortam Test
$script:sonuclar = New-Object System.Collections.Generic.List[string]
$script:hata = 0

function Write-Sonuc([bool]$ok, [string]$ad, [string]$ayrinti = '') {
    $satir = ('[{0}] {1}{2}' -f $(if ($ok) { 'GECTI' } else { 'HATA ' }), $ad, $(if ($ayrinti) { ' - ' + $ayrinti } else { '' }))
    if (-not $ok) { $script:hata++ }
    $script:sonuclar.Add($satir)
    Write-Host $satir -ForegroundColor $(if ($ok) { 'Green' } else { 'Red' })
}

function New-Istemci {
    $h = New-Object System.Net.Http.HttpClientHandler
    $h.CookieContainer = New-Object System.Net.CookieContainer
    $h.UseCookies = $true
    $c = New-Object System.Net.Http.HttpClient($h)
    $c.Timeout = [TimeSpan]::FromSeconds(20)
    $c.BaseAddress = [Uri]("http://127.0.0.1:{0}" -f $o.Port)
    return $c
}

function Invoke-Api {
    param($Istemci, [string]$Yontem, [string]$Yol, $Govde = $null, [bool]$Csrf = $true, [string]$Bearer = '', [string]$Origin = '')
    $req = New-Object System.Net.Http.HttpRequestMessage((New-Object System.Net.Http.HttpMethod($Yontem)), $Yol)
    if ($null -ne $Govde) {
        $json = $Govde | ConvertTo-Json -Depth 5 -Compress
        $req.Content = New-Object System.Net.Http.StringContent($json, [Text.Encoding]::UTF8, 'application/json')
    }
    if ($Csrf) { $req.Headers.Add('X-YBT-Istek', '1') }
    if ($Bearer) { $req.Headers.Authorization = New-Object System.Net.Http.Headers.AuthenticationHeaderValue('Bearer', $Bearer) }
    if ($Origin) { $req.Headers.Add('Origin', $Origin) }
    try {
        $res = $Istemci.SendAsync($req).GetAwaiter().GetResult()
        $metin = $res.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $veri = $null
        if ($metin) { try { $veri = $metin | ConvertFrom-Json } catch { $veri = $null } }
        return [pscustomobject]@{ Kod = [int]$res.StatusCode; Metin = $metin; Veri = $veri }
    } catch {
        return [pscustomobject]@{ Kod = 0; Metin = $_.Exception.Message; Veri = $null }
    }
}

function Get-Parola {
    $b = New-Object byte[] 18
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($b) } finally { $rng.Dispose() }
    return 'T' + [Convert]::ToBase64String($b).Replace('+', 'x').Replace('/', 'y').TrimEnd('=') + '-9a'
}

function Wait-Kosul([scriptblock]$Kosul, [int]$Saniye = 120) {
    $son = (Get-Date).AddSeconds($Saniye)
    while ((Get-Date) -lt $son) { if (& $Kosul) { return $true }; Start-Sleep -Seconds 2 }
    return $false
}

function Get-Ready { return (Invoke-YbtHttp ("http://127.0.0.1:{0}/health/ready" -f $o.Port)) }

Write-YbtBilgi "Docker gercek testleri - proje $($o.Proje), adres http://127.0.0.1:$($o.Port)"
if (-not (Test-YbtDocker)) { exit 1 }

# ---- 1) Temiz kurulum / baslatma (volume yoksa sifirdan olusur; varsa korunur)
$ilkKurulum = -not (@(& docker volume ls -q --filter "name=^$($o.Proje)_pgdata$") -contains "$($o.Proje)_pgdata")
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'docker\YBT-Baslat.ps1') -Ortam Test | Out-Host
$o = Get-YbtOrtam -Ortam Test
Write-Sonuc ($LASTEXITCODE -eq 0 -and (Test-YbtHazir $o)) 'Baslatma: PostgreSQL + YBT.Server + Nginx saglikli, /health/ready 200' $(if ($ilkKurulum) { 'temiz kurulum (yeni volume)' } else { 'mevcut test volume' })
foreach ($ad in $o.Postgres, $o.Server, $o.Nginx) { $k = Get-YbtKonteyner $ad; Write-Sonuc ($k.Saglik -eq 'healthy') "Konteyner saglikli: $ad" $k.Imaj }

$ready = Get-Ready
Write-Sonuc ($ready.Kod -eq 200 -and $ready.Govde -match '"status":"ready"') 'Veritabani baglantisi ve sema (migration) hazir' ($ready.Govde.Substring(0, [Math]::Min(160, $ready.Govde.Length)))

# Ag guvenligi: PostgreSQL ve YBT.Server port yayinlamaz; Nginx yalnizca 127.0.0.1.
$pgPort = (& docker port $o.Postgres 2>$null); $svPort = (& docker port $o.Server 2>$null); $ngPort = (& docker port $o.Nginx 2>$null)
Write-Sonuc (-not $pgPort -and -not $svPort) 'PostgreSQL ve YBT.Server disariya port yayinlamiyor'
Write-Sonuc (@($ngPort | Where-Object { $_ -and $_ -notmatch '^80/tcp -> 127\.0\.0\.1:' }).Count -eq 0) 'Nginx yalnizca 127.0.0.1 adresine yayinliyor' (($ngPort) -join ', ')
$kullanici = (& docker exec $o.Server sh -c 'id -u' 2>$null)
Write-Sonuc ($kullanici -and $kullanici.Trim() -ne '0') 'YBT.Server root olmayan kullaniciyla calisiyor' "uid $kullanici"

# ---- 2) Test yoneticisi (rastgele parola, ekrana yazilmaz; PowerShell boru hattinin BOM'u sunucuda atilir)
$adminAd = 'testyonetici'
$parolaDosyasi = Join-Path $o.Secrets 'test-yonetici.txt'
$c0 = New-Istemci
$var = $false
if (Test-Path $parolaDosyasi) {
    $parola = (Get-Content $parolaDosyasi -Raw).Trim()
    $var = ((Invoke-Api $c0 'POST' '/api/v1/auth/login' @{ userName = $adminAd; password = $parola }).Kod -eq 200)
}
if (-not $var) {
    $parola = Get-Parola
    $cikti = $parola | & docker exec -i $o.Server dotnet YBT.Server.dll --yonetici-olustur $adminAd --parola-stdin 2>&1
    if ($LASTEXITCODE -ne 0 -and ($cikti -join ' ') -match 'zaten') {
        $cikti = $parola | & docker exec -i $o.Server dotnet YBT.Server.dll --parola-sifirla $adminAd --parola-stdin 2>&1
    }
    Write-Sonuc ($LASTEXITCODE -eq 0) 'Yonetici olusturma (konsol komutu, parola standart girdiden)' (($cikti | Select-Object -Last 1) -join '')
    Write-Sonuc (-not (($cikti -join ' ').Contains($parola))) 'Parola komut ciktisina yazilmadi'
    [IO.File]::WriteAllText($parolaDosyasi, $parola, (New-Object Text.ASCIIEncoding))
    & icacls.exe $parolaDosyasi /inheritance:r /grant:r ("{0}:(R,W)" -f $env:USERNAME) | Out-Null
} else { Write-Sonuc $true 'Yonetici zaten var (onceki calistirma), parola dosyasi gecerli' }

# ---- 3) Giris / hatali parola / oturum / cikis
$c = New-Istemci
$yanlis = Invoke-Api $c 'POST' '/api/v1/auth/login' @{ userName = $adminAd; password = 'Yanlis-Parola-12345' }
Write-Sonuc ($yanlis.Kod -eq 401) 'Hatali parola reddedildi (401, genel ileti)' $yanlis.Metin
$giris = Invoke-Api $c 'POST' '/api/v1/auth/login' @{ userName = $adminAd; password = $parola }
Write-Sonuc ($giris.Kod -eq 200) 'Dogru parola ile giris (Nginx uzerinden)' ''
$me = Invoke-Api $c 'GET' '/api/v1/auth/me'
Write-Sonuc ($me.Kod -eq 200 -and $me.Metin -match $adminAd) 'Oturum gecerli (/auth/me)'
$csrf = Invoke-Api $c 'POST' '/api/v1/computers' @{ name = 'CSRF-DENEME' } $false
Write-Sonuc ($csrf.Kod -eq 403) 'Guvenlik ust bilgisi olmayan degisiklik reddedildi (403)'
$origin = Invoke-Api $c 'POST' '/api/v1/computers' @{ name = 'ORIGIN-DENEME' } $true '' 'http://kotu.ornek'
Write-Sonuc ($origin.Kod -eq 403) 'Baska kaynaktan (Origin) degisiklik reddedildi (403)'
$audit = Invoke-Api $c 'GET' '/api/v1/audit'
Write-Sonuc ($audit.Kod -eq 200 -and $audit.Metin -match 'giris-basarisiz|basarisiz') 'Hatali giris islem kaydinda'

# ---- 4) Bilgisayar ve reader: ekle / duzenle / devre disi / sil
$ek = '-' + (Get-Date -Format 'HHmmss')
$pc = Invoke-Api $c 'POST' '/api/v1/computers' @{ name = "TEST-PC$ek"; address = ''; description = 'docker testi' }
Write-Sonuc ($pc.Kod -eq 200 -and $pc.Veri.deviceUid -match '^[0-9a-f-]{36}$' -and $pc.Veri.state -eq 'unknown') 'Bilgisayar eklendi (adres bos, kimlik IP den bagimsiz, durum Bilinmiyor)' $pc.Veri.deviceUid
$pcId = $pc.Veri.id
$pcDuz = Invoke-Api $c 'PUT' "/api/v1/computers/$pcId" @{ name = "TEST-PC$ek"; address = '10.99.0.5'; description = 'duzenlendi'; rowVersion = $pc.Veri.rowVersion }
Write-Sonuc ($pcDuz.Kod -eq 200) 'Bilgisayar duzenlendi (adres degisti)'
$liste = (Invoke-Api $c 'GET' '/api/v1/computers').Veri | Where-Object { $_.id -eq $pcId }
Write-Sonuc ($liste.deviceUid -eq $pc.Veri.deviceUid -and $liste.address -eq '10.99.0.5') 'Adres degisince cihaz kimligi ayni kaldi'
$rd = Invoke-Api $c 'POST' '/api/v1/readers' @{ name = "TEST-RD$ek"; ip = '10.99.0.6'; tcpPort = 10000; computerId = $pcId; connectionMethod = 'field_computer' }
Write-Sonuc ($rd.Kod -eq 200) 'Reader eklendi ve bilgisayara atandi'
$rdDuz = Invoke-Api $c 'PUT' "/api/v1/readers/$($rd.Veri.id)" @{ name = "TEST-RD$ek"; ip = '10.99.0.7'; tcpPort = 10000; computerId = $pcId; connectionMethod = 'field_computer'; description = ''; rowVersion = $rd.Veri.rowVersion }
Write-Sonuc ($rdDuz.Kod -eq 200) 'Reader duzenlendi'
$pcSilEngel = Invoke-Api $c 'DELETE' "/api/v1/computers/${pcId}?rowVersion=$($pcDuz.Veri.rowVersion)"
Write-Sonuc ($pcSilEngel.Kod -eq 400) 'Reader i olan bilgisayar silinmedi (400)' $pcSilEngel.Metin
$rdSil = Invoke-Api $c 'DELETE' "/api/v1/readers/$($rd.Veri.id)?rowVersion=$($rdDuz.Veri.rowVersion)"
Write-Sonuc ($rdSil.Kod -eq 200) 'Reader silindi'
$pcSil = Invoke-Api $c 'DELETE' "/api/v1/computers/${pcId}?rowVersion=$($pcDuz.Veri.rowVersion)"
Write-Sonuc ($pcSil.Kod -eq 200) 'Bilgisayar silindi'
$kayit = (Invoke-Api $c 'GET' '/api/v1/audit').Metin
Write-Sonuc ($kayit -match 'reader-silindi' -and $kayit -match 'bilgisayar-silindi') 'Silmeler islem kaydinda'
# Kalici kayit (yeniden baslatma testleri icin)
$kalici = Invoke-Api $c 'POST' '/api/v1/computers' @{ name = "KALICI-PC$ek"; address = ''; description = 'yeniden baslatma testi' }
Write-Sonuc ($kalici.Kod -eq 200) 'Kalicilik icin bilgisayar eklendi'
$pasif = Invoke-Api $c 'POST' "/api/v1/computers/$($kalici.Veri.id)/enabled" @{ enabled = $false; rowVersion = $kalici.Veri.rowVersion }
Write-Sonuc ($pasif.Kod -eq 200 -and $pasif.Veri.enabled -eq $false) 'Bilgisayar devre disi birakildi (silinmeden)'

# ---- 5) API anahtari (YBT entegrasyonu hazirligi)
$key = Invoke-Api $c 'POST' '/api/v1/api-keys' @{ name = "test-anahtar$ek" }
Write-Sonuc ($key.Kod -eq 200 -and $key.Veri.secret) 'Entegrasyon anahtari olusturuldu'
$anon = New-Istemci
$snap = Invoke-Api $anon 'GET' '/api/v1/inventory/snapshot' $null $false $key.Veri.secret
Write-Sonuc ($snap.Kod -eq 200 -and $snap.Metin -match "KALICI-PC$ek") 'Anahtarla envanter anlik goruntusu okundu'
$yazma = Invoke-Api $anon 'POST' '/api/v1/computers' @{ name = 'ANAHTAR-YAZAMAZ' } $true $key.Veri.secret
Write-Sonuc ($yazma.Kod -in 401, 403) 'Anahtar yazma islemi yapamaz' "HTTP $($yazma.Kod)"
$iptal = Invoke-Api $c 'POST' "/api/v1/api-keys/$($key.Veri.key.id)/revoke" @{}
$snap2 = Invoke-Api $anon 'GET' '/api/v1/inventory/snapshot' $null $false $key.Veri.secret
Write-Sonuc ($iptal.Kod -eq 200 -and $snap2.Kod -eq 401) 'Iptal edilen anahtar reddedildi' "HTTP $($snap2.Kod)"
$yetkisiz = Invoke-Api $anon 'GET' '/api/v1/computers'
Write-Sonuc ($yetkisiz.Kod -eq 401) 'Oturumsuz istek reddedildi (401)'

# ---- 5b) Revizyon 60: merkezi envanter senkronizasyonu (SPOR-COM1 / SPOR-COM2, ayni yerel IP, kimlik korunur, devre disi, YBT.exe kodu)
$r60 = '-' + (Get-Date -Format 'HHmmss')
$com1 = Invoke-Api $c 'POST' '/api/v1/computers' @{ name = "SPOR-COM1$r60"; address = '10.5.0.10'; description = 'R60 docker testi' }
$com2 = Invoke-Api $c 'POST' '/api/v1/computers' @{ name = "SPOR-COM2$r60"; address = ''; description = 'R60 docker testi' }
Write-Sonuc ($com1.Kod -eq 200 -and $com2.Kod -eq 200) 'R60: SPOR-COM1 ve SPOR-COM2 eklendi' ''
$r1 = Invoke-Api $c 'POST' '/api/v1/readers' @{ name = "COM1-RD1$r60"; ip = '192.168.1.100'; tcpPort = 10000; computerId = $com1.Veri.id; connectionMethod = 'field_computer' }
$r2 = Invoke-Api $c 'POST' '/api/v1/readers' @{ name = "COM1-RD2$r60"; ip = '192.168.1.101'; tcpPort = 10000; computerId = $com1.Veri.id; connectionMethod = 'field_computer' }
$r3 = Invoke-Api $c 'POST' '/api/v1/readers' @{ name = "COM2-RD1$r60"; ip = '192.168.1.100'; tcpPort = 10000; computerId = $com2.Veri.id; connectionMethod = 'field_computer' }
Write-Sonuc ($r1.Kod -eq 200 -and $r2.Kod -eq 200) 'R60: bir bilgisayara iki reader' ''
Write-Sonuc ($r3.Kod -eq 200) 'R60: ayni yerel IP:port farkli bilgisayarda kabul edildi' "HTTP $($r3.Kod)"
$r4 = Invoke-Api $c 'POST' '/api/v1/readers' @{ name = "COM1-RD3$r60"; ip = '192.168.1.100'; tcpPort = 10000; computerId = $com1.Veri.id; connectionMethod = 'field_computer' }
Write-Sonuc ($r4.Kod -eq 400) 'R60: ayni bilgisayarda ayni IP:port reddedildi (400)' $r4.Metin
$pcs = (Invoke-Api $c 'GET' '/api/v1/computers').Veri | Where-Object { $_.id -eq $com1.Veri.id }
Write-Sonuc (@($pcs.readers).Count -eq 2) 'R60: Web Admin bilgisayar listesinde reader sayisi 2' ''
$key60 = Invoke-Api $c 'POST' '/api/v1/api-keys' @{ name = "ybt-exe$r60" }
Write-Sonuc ($key60.Kod -eq 200 -and $key60.Veri.secret) 'R60: YBT.exe icin envanter anahtari olusturuldu (inventory:read)' ''
$r60Dir = Join-Path $env:TEMP ('ybt-r60-docker-' + (Get-Date -Format 'yyyyMMddHHmmss'))
New-Item -ItemType Directory -Force $r60Dir | Out-Null
$r60Key = Join-Path $r60Dir 'anahtar.tmp'
[IO.File]::WriteAllText($r60Key, [string]$key60.Veri.secret, (New-Object Text.ASCIIEncoding))
& icacls.exe $r60Key /inheritance:r /grant:r ("{0}:(R,W)" -f $env:USERNAME) | Out-Null
$dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
function Invoke-R60Asama([string]$asama) {
    if (-not (Test-Path $dotnet)) { return $null }
    $env:YBT_R60_PHASE = $asama; $env:YBT_R60_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R60_KEY_FILE = $r60Key; $env:YBT_R60_DIR = $r60Dir; $env:YBT_R60_TAG = $r60
    $env:DOTNET_ROOT = Split-Path $dotnet -Parent
    $cikti = & $dotnet test (Join-Path $repo 'tests\App.Tests\App.Tests.csproj') -c Debug --filter 'FullyQualifiedName~Revizyon60DockerTests' 2>&1
    $ok = ($LASTEXITCODE -eq 0) -and (($cikti -join ' ') -match 'Ba\S{1,3}ar\S{1,3}l\S{1,3}!|Passed!')
    Remove-Item Env:YBT_R60_PHASE, Env:YBT_R60_URL, Env:YBT_R60_KEY_FILE, Env:YBT_R60_DIR, Env:YBT_R60_TAG -ErrorAction SilentlyContinue
    if (-not $ok) { $cikti | Select-Object -Last 15 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red } }
    return $ok
}
$a1 = Invoke-R60Asama 'online'
if ($null -eq $a1) { Write-Sonuc $false 'R60: YBT.exe senkronizasyon kodu denenemedi (.NET SDK yok)' $dotnet }
else {
    Write-Sonuc $a1 'R60: YBT.exe senkronizasyonu gercek sunucudan envanteri aldi (iliski, ayni IP, iki reader), ikinci istek HTTP 304' ''
    $com1Simdi = (Invoke-Api $c 'GET' '/api/v1/computers').Veri | Where-Object { $_.id -eq $com1.Veri.id }
    $ad = Invoke-Api $c 'PUT' "/api/v1/computers/$($com1.Veri.id)" @{ name = "SPOR-COM1$r60-YENI"; address = '10.77.0.10'; description = ''; rowVersion = $com1Simdi.rowVersion }
    $r2Simdi = (Invoke-Api $c 'GET' '/api/v1/readers').Veri | Where-Object { $_.id -eq $r2.Veri.id }
    $kapa = Invoke-Api $c 'POST' "/api/v1/readers/$($r2.Veri.id)/enabled" @{ enabled = $false; rowVersion = $r2Simdi.rowVersion }
    Write-Sonuc ($ad.Kod -eq 200 -and $kapa.Kod -eq 200) 'R60: Web Admin de ad / adres degisti, COM1-RD2 devre disi' ''
    Write-Sonuc (Invoke-R60Asama 'changed') 'R60: degisiklik senkronize edildi; bilgisayar kimligi (GUID) ayni, devre disi reader isaretli' ''
    & docker stop $o.Nginx | Out-Null
    Write-Sonuc (Invoke-R60Asama 'offline') 'R60: sunucuya ulasilamiyor (Nginx durduruldu) - son saglam onbellek degismedi' ''
    & docker start $o.Nginx | Out-Null
    Write-Sonuc (Wait-YbtHazir $o 120) 'R60: Nginx yeniden baslatildi, servis hazir' ''
    $iptal60 = Invoke-Api $c 'POST' "/api/v1/api-keys/$($key60.Veri.key.id)/revoke" @{}
    Write-Sonuc ($iptal60.Kod -eq 200 -and (Invoke-R60Asama 'revoked')) 'R60: iptal edilen anahtar 401 - onbellek korundu, anahtar gunlukte yok' ''
}
# Revizyon 61: $env:TEMP kisa (8.3) yol olabilir; Remove-Item bu yolu cozemiyor (anahtar dosyasi kaliyordu) -> .NET ile silinir.
try { [IO.File]::Delete($r60Key) } catch { Write-Sonuc $false ('R60: gecici anahtar dosyasi silinemedi: ' + $_.Exception.Message) '' }
Write-Sonuc (-not (Test-Path -LiteralPath $r60Key)) 'R60: gecici anahtar dosyasi silindi' ''

# ---- 5c) Revizyon 61: GERCEK WPF (YBT.exe --r61) + GERCEK ybt-test API. Degisiklikler test yoneticisiyle Web Admin API'si uzerinden yapilir,
#          sunucu kapatma = ybt-test Nginx konteynerini durdurma (tanilama yeniden baslatir). Parola yalnizca dosya yoluyla verilir.
$r61Exe = $Exe
if (-not $r61Exe) {
    $r61Exe = @((Join-Path $env:LOCALAPPDATA 'tcc-vs\bin\Timing.Desktop\debug_win-x64\YBT.exe'), (Join-Path $repo 'dist\YBT.exe')) |
        Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $r61Exe) { Write-Sonuc $false 'R61: YBT.exe bulunamadi (-Exe ile verin)' '' }
else {
    $r61Dir = Join-Path $env:TEMP ('ybt-r61-docker-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    New-Item -ItemType Directory -Force $r61Dir | Out-Null
    $env:YBT_R61_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R61_ADMIN_USER = $adminAd; $env:YBT_R61_ADMIN_PASS_FILE = $parolaDosyasi; $env:YBT_R61_NGINX = $o.Nginx
    $p61 = Start-Process -FilePath $r61Exe -ArgumentList @('--r61', (Join-Path $r61Dir 'out'), '--data-root', (Join-Path $r61Dir 'data')) -PassThru
    $bitti = $p61.WaitForExit(420000)
    if (-not $bitti) { $p61.Kill() }
    Remove-Item Env:YBT_R61_URL, Env:YBT_R61_ADMIN_USER, Env:YBT_R61_ADMIN_PASS_FILE, Env:YBT_R61_NGINX -ErrorAction SilentlyContinue
    & docker start $o.Nginx | Out-Null   # tanilama yarida kalsa bile Nginx acik birakilir
    $sonuc61 = Join-Path $r61Dir 'out\sonuc.txt'
    if (-not $bitti -or -not (Test-Path $sonuc61)) { Write-Sonuc $false 'R61: YBT.exe tanilamasi tamamlanmadi (zaman asimi / sonuc yok)' $r61Exe }
    else {
        foreach ($satir in Get-Content $sonuc61 -Encoding UTF8) {
            if ($satir.StartsWith('[OK] ')) { Write-Sonuc $true ('R61 WPF: ' + $satir.Substring(5)) '' }
            elseif ($satir.StartsWith('[HATA] ')) { Write-Sonuc $false ('R61 WPF: ' + $satir.Substring(7)) '' }
        }
        Write-Host "      R61 sonuclari ve ekran goruntuleri: $r61Dir\out" -ForegroundColor Gray
    }
    Write-Sonuc (Wait-YbtHazir $o 120) 'R61: Nginx acik, servis hazir' ''
}

# ---- 5d) Revizyon 70: GERCEK YBT.Agent.exe (konsol kipi, gecici klasor) <-> ybt-test: gecersiz kod, eslestirme, heartbeat (cevrimici,
#          makine adi / IP / surum), kullanilmis kod, atanmis reader, baglanti kopmasi (30 sn -> cevrimdisi), yeniden baglanma, kaldirma,
#          baska kayit icin kod. -SureDolumuTesti: suresi dolmus kod (10 dk bekler). Parola yalnizca dosya yoluyla verilir.
if (-not (Test-Path $dotnet)) { Write-Sonuc $false 'R70: Agent Docker testi denenemedi (.NET SDK yok)' $dotnet }
else {
    $env:YBT_R70_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R70_ADMIN_USER = $adminAd; $env:YBT_R70_ADMIN_PASS_FILE = $parolaDosyasi
    if ($SureDolumuTesti) { $env:YBT_R70_SURE_DOLUMU = '1' }
    $env:DOTNET_ROOT = Split-Path $dotnet -Parent
    $cikti70 = & $dotnet test (Join-Path $repo 'tests\Agent.Tests\Agent.Tests.csproj') -c Debug --filter 'FullyQualifiedName~Revizyon70DockerTests' 2>&1
    $ok70 = ($LASTEXITCODE -eq 0) -and (($cikti70 -join ' ') -match 'Ba\S{1,3}ar\S{1,3}l\S{1,3}!|Passed!')
    Remove-Item Env:YBT_R70_URL, Env:YBT_R70_ADMIN_USER, Env:YBT_R70_ADMIN_PASS_FILE, Env:YBT_R70_SURE_DOLUMU -ErrorAction SilentlyContinue
    if (-not $ok70) { $cikti70 | Select-Object -Last 25 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red } }
    $kapsam = 'gecersiz kod, eslestirme, heartbeat cevrimici, kullanilmis kod, atanmis reader, kopma 30 sn -> cevrimdisi, yeniden baglanma, kaldirma, baska kayit kodu'
    if ($SureDolumuTesti) { $kapsam += ', suresi dolmus kod' }
    Write-Sonuc $ok70 'R70: gercek Agent <-> Docker cihaz eslestirme ve heartbeat' $kapsam
}

# ---- 5e) Revizyon 71: yaris aktarma -> etkinlestirme -> atama -> Agent gorevi, reader rengi (sahte reader, 127.0.0.1), yaris guvenligi.
if (-not (Test-Path $dotnet)) { Write-Sonuc $false 'R71: yaris / reader Docker testi denenemedi (.NET SDK yok)' $dotnet }
else {
    $env:YBT_R71_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R71_ADMIN_USER = $adminAd; $env:YBT_R71_ADMIN_PASS_FILE = $parolaDosyasi
    $cikti71 = & $dotnet test (Join-Path $repo 'tests\Agent.Tests\Agent.Tests.csproj') -c Debug --filter 'FullyQualifiedName~Revizyon71DockerTests' 2>&1
    $ok71 = ($LASTEXITCODE -eq 0) -and (($cikti71 -join ' ') -match 'Ba\S{1,3}ar\S{1,3}l\S{1,3}!|Passed!')
    Remove-Item Env:YBT_R71_URL, Env:YBT_R71_ADMIN_USER, Env:YBT_R71_ADMIN_PASS_FILE -ErrorAction SilentlyContinue
    if (-not $ok71) { $cikti71 | Select-Object -Last 25 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red } }
    Write-Sonuc $ok71 'R71: yaris aktarma, etkinlestirme, atama, Agent gorevi, reader rengi, yaris guvenligi' 'gercek Docker; reader SAHTE (gercek donanim degil)'
}

# ---- 5f) Revizyon 73: YARISI SUNUCUYA GONDER (races:publish) -> gorev dagitimi -> Agent alindi onayi; yinelenen gonderim, guncelleme, kapali
#          bilgisayar, cakisma, yetkisiz erisim, suren yaris. Ardindan GERCEK YBT.exe WPF penceresi (--r73) ayni sunucuya karsi.
if (-not (Test-Path $dotnet)) { Write-Sonuc $false 'R73: yaris gonderme Docker testi denenemedi (.NET SDK yok)' $dotnet }
else {
    $env:YBT_R73_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R73_ADMIN_USER = $adminAd; $env:YBT_R73_ADMIN_PASS_FILE = $parolaDosyasi
    $cikti73 = & $dotnet test (Join-Path $repo 'tests\Agent.Tests\Agent.Tests.csproj') -c Debug --filter 'FullyQualifiedName~Revizyon73DockerTests' 2>&1
    $ok73 = ($LASTEXITCODE -eq 0) -and (($cikti73 -join ' ') -match 'Ba\S{1,3}ar\S{1,3}l\S{1,3}!|Passed!')
    Remove-Item Env:YBT_R73_URL, Env:YBT_R73_ADMIN_USER, Env:YBT_R73_ADMIN_PASS_FILE -ErrorAction SilentlyContinue
    if (-not $ok73) { $cikti73 | Select-Object -Last 25 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red } }
    Write-Sonuc $ok73 'R73: yarisi gonder -> gorev dagitimi -> Agent alindi onayi' 'yetkisiz, kismi, yinelenen, guncelleme, kapali bilgisayar, cakisma, suren yaris'
}
if ($r61Exe -and (Test-Path $r61Exe)) {
    $r73Dir = Join-Path $env:LOCALAPPDATA ('YBT\docker-test-r73-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    New-Item -ItemType Directory -Force (Join-Path $r73Dir 'out') | Out-Null
    $env:YBT_R61_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R61_ADMIN_USER = $adminAd; $env:YBT_R61_ADMIN_PASS_FILE = $parolaDosyasi; $env:YBT_R61_NGINX = $o.Nginx
    $p73 = Start-Process -FilePath $r61Exe -ArgumentList @('--r73', (Join-Path $r73Dir 'out'), '--data-root', (Join-Path $r73Dir 'data')) -PassThru
    $bitti = $p73.WaitForExit(420000)
    if (-not $bitti) { $p73.Kill() }
    Remove-Item Env:YBT_R61_URL, Env:YBT_R61_ADMIN_USER, Env:YBT_R61_ADMIN_PASS_FILE, Env:YBT_R61_NGINX -ErrorAction SilentlyContinue
    & docker start $o.Nginx | Out-Null
    $sonuc73 = Join-Path $r73Dir 'out\sonuc.txt'
    if (-not $bitti -or -not (Test-Path $sonuc73)) { Write-Sonuc $false 'R73: YBT.exe tanilamasi tamamlanmadi' $r61Exe }
    else {
        foreach ($satir in Get-Content $sonuc73 -Encoding UTF8) {
            if ($satir.StartsWith('[OK] ')) { Write-Sonuc $true ('R73 WPF: ' + $satir.Substring(5)) '' }
            elseif ($satir.StartsWith('[HATA] ')) { Write-Sonuc $false ('R73 WPF: ' + $satir.Substring(7)) '' }
        }
        Write-Host "      R73 sonuclari ve ekran goruntuleri: $r73Dir\out" -ForegroundColor Gray
    }
    Write-Sonuc (Wait-YbtHazir $o 120) 'R73: Nginx acik, servis hazir' ''
}

# ---- 5i) Revizyon 92: SAHA CHIP OKUMALARI -> gercek PostgreSQL. Gercek Agent kodu + SAHTE reader veri portu; gercek sunucu kesintisi (Nginx durdurulur),
#          bekleyenlerin kendiliginden aktarimi, mukerrer yok, 9999 kontrol portu veri portu olarak reddedilir, YBT.exe yaris anahtariyla okur.
if (-not (Test-Path $dotnet)) { Write-Sonuc $false 'R92: saha okumalari Docker testi denenemedi (.NET SDK yok)' $dotnet }
else {
    $env:YBT_R92_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R92_ADMIN_USER = $adminAd; $env:YBT_R92_ADMIN_PASS_FILE = $parolaDosyasi; $env:YBT_R92_NGINX = $o.Nginx
    $cikti92 = & $dotnet test (Join-Path $repo 'tests\Agent.Tests\Agent.Tests.csproj') -c Debug --filter 'FullyQualifiedName~Revizyon92DockerTests' 2>&1
    $ok92 = ($LASTEXITCODE -eq 0) -and (($cikti92 -join ' ') -match 'Ba\S{1,3}ar\S{1,3}l\S{1,3}!|Passed!')
    Remove-Item Env:YBT_R92_URL, Env:YBT_R92_ADMIN_USER, Env:YBT_R92_ADMIN_PASS_FILE, Env:YBT_R92_NGINX -ErrorAction SilentlyContinue
    & docker start $o.Nginx | Out-Null
    if (-not $ok92) { $cikti92 | Select-Object -Last 25 | ForEach-Object { Write-Host "      $_" -ForegroundColor Red } }
    Write-Sonuc $ok92 'R92: saha okumasi -> Agent yerel kayit -> PostgreSQL -> YBT.exe okumasi; kesintide bekleme ve otomatik aktarim' 'reader SAHTE (gercek donanim degil)'
    Write-Sonuc (Wait-YbtHazir $o 120) 'R92: Nginx acik, servis hazir' ''
}

# ---- 5g) Revizyon 87: ana YBT.exe TEK SEFERLIK yonetim eslestirmesi (Web Admin'de anahtar olusturmadan) -> envanter guncelleme -> yaris gonderme.
#          GERCEK YBT.exe WPF penceresi (--r87); eski anahtardan gecis, hatali parola (eski yetki korunur), yeniden eslestirme (eski kimlik iptal).
if ($r61Exe -and (Test-Path $r61Exe)) {
    $r87Dir = Join-Path $env:LOCALAPPDATA ('YBT\docker-test-r87-' + (Get-Date -Format 'yyyyMMddHHmmss'))
    New-Item -ItemType Directory -Force (Join-Path $r87Dir 'out') | Out-Null
    $env:YBT_R61_URL = "http://127.0.0.1:$($o.Port)"; $env:YBT_R61_ADMIN_USER = $adminAd; $env:YBT_R61_ADMIN_PASS_FILE = $parolaDosyasi; $env:YBT_R61_NGINX = $o.Nginx
    $p87 = Start-Process -FilePath $r61Exe -ArgumentList @('--r87', (Join-Path $r87Dir 'out'), '--data-root', (Join-Path $r87Dir 'data')) -PassThru
    $bitti87 = $p87.WaitForExit(420000)
    if (-not $bitti87) { $p87.Kill() }
    Remove-Item Env:YBT_R61_URL, Env:YBT_R61_ADMIN_USER, Env:YBT_R61_ADMIN_PASS_FILE, Env:YBT_R61_NGINX -ErrorAction SilentlyContinue
    $sonuc87 = Join-Path $r87Dir 'out\sonuc.txt'
    if (-not $bitti87 -or -not (Test-Path $sonuc87)) { Write-Sonuc $false 'R87: YBT.exe tanilamasi tamamlanmadi' $r61Exe }
    else {
        foreach ($satir in Get-Content $sonuc87 -Encoding UTF8) {
            if ($satir.StartsWith('[OK] ')) { Write-Sonuc $true ('R87 WPF: ' + $satir.Substring(5)) '' }
            elseif ($satir.StartsWith('[HATA] ')) { Write-Sonuc $false ('R87 WPF: ' + $satir.Substring(7)) '' }
        }
        Write-Host "      R87 sonuclari ve ekran goruntuleri: $r87Dir\out" -ForegroundColor Gray
    }
}

# ---- 5h) Revizyon 91: SAYISAL WEB YARIS ID ve MERKEZI SONUC VERITABANI (gercek PostgreSQL). Dizi 1001'den; ayni yaris = ayni ID;
#          eski revizyon yeni sonucun uzerine yazmaz; herkese acik uc yalnizca yayindaki yarista; ozel bilgi (il / ilce, anahtar) yayinlanmaz.
$w91 = Invoke-Api $c 'POST' '/api/v1/api-keys' @{ name = "r91-yazma$ek"; allowRaces = $true }
$p91 = Invoke-Api $c 'POST' '/api/v1/api-keys' @{ name = "r91-yayin$ek"; publishOnly = $true }
$wk = $w91.Veri.secret; $pk = $p91.Veri.secret
Write-Sonuc ($w91.Kod -eq 200 -and $p91.Kod -eq 200 -and $wk -and $pk) 'R91: sonuc yazma (races:write) ve yayin (races:publish) anahtarlari olusturuldu'
$seqMin = (& docker exec $o.Postgres psql -U postgres -d ybt -tA -c "SELECT min_value FROM pg_sequences WHERE sequencename='ybt_web_race_id_seq'" 2>$null)
Write-Sonuc ("$seqMin".Trim() -eq '1001') 'R91: web yaris kimligi dizisi 1001 den baslar (geri sarilmaz, tekrar kullanilmaz)' "min_value $seqMin"
function New-R91Tanim([string]$uid, [string]$ad) {
    return @{ name = $ad; date = '2026-11-01'; organization = 'Test'; distances = @(@{ uid = "$uid/d1"; name = '10K'; meters = 10000.0
        points = @(@{ uid = "$uid/p1"; name = 'Start'; role = 'start'; meters = 0.0 }, @{ uid = "$uid/p2"; name = 'Finish'; role = 'finish'; meters = 10000.0 }) }) }
}
function New-R91Sonuc([string]$uid, [long]$rev, [string]$ad = '') {
    $sp = @(@{ pointUid = "$uid/p1"; gunMs = 1000; source = 'chip' }, @{ pointUid = "$uid/p2"; gunMs = 2400000; source = 'chip' })
    $a1 = @{ key = '1'; seqNo = '7'; bib = '101'; firstName = 'Test'; middleName = ''; lastName = 'Bir'; gender = 'E'; distanceUid = "$uid/d1"; club = ''; category = 'E30'
        country = 'TUR'; city = 'GIZLIIL91'; town = 'GIZLIILCE91'; status = 'finished'; gunMs = 2400000; matMs = 2399000; finishSource = 'chip'
        rankOverall = 1; rankGender = 1; rankCategory = 1; verification = 'ok'; splits = $sp }
    $a2 = @{ key = '2'; seqNo = '8'; bib = '102'; firstName = 'Test'; middleName = ''; lastName = 'Iki'; gender = 'K'; distanceUid = "$uid/d1"; club = ''; category = 'K30'
        country = 'TUR'; city = ''; town = ''; status = 'dns'; gunMs = $null; matMs = $null; finishSource = ''; rankOverall = $null; rankGender = $null; rankCategory = $null
        verification = ''; splits = @(@{ pointUid = "$uid/p1"; gunMs = $null; source = '' }, @{ pointUid = "$uid/p2"; gunMs = $null; source = '' }) }
    $g = @{ revision = $rev; distances = @(@{ uid = "$uid/d1"; name = '10K'; meters = 10000.0; officialStart = '2026-11-01T09:00:00.000'
        points = @(@{ uid = "$uid/p1"; name = 'Start'; role = 'start'; meters = 0.0 }, @{ uid = "$uid/p2"; name = 'Finish'; role = 'finish'; meters = 10000.0 }) }); athletes = @($a1, $a2) }
    if ($ad) { $g.name = $ad; $g.date = '2026-11-01'; $g.organization = 'Test' }
    return $g
}
$an91 = New-Istemci
$u1 = [guid]::NewGuid().ToString(); $u2 = [guid]::NewGuid().ToString()
$yok = Invoke-Api $an91 'PUT' "/api/v1/races/$u1/results" (New-R91Sonuc $u1 1) $true $wk
Write-Sonuc ($yok.Kod -eq 404) 'R91: yaris tanimi olmadan sonuc kaydi acilmaz' "HTTP $($yok.Kod)"
$t1 = Invoke-Api $an91 'PUT' "/api/v1/races/$u1" (New-R91Tanim $u1 "R91 YARIS$ek") $true $wk
$t2 = Invoke-Api $an91 'PUT' "/api/v1/races/$u2" (New-R91Tanim $u2 "R91 IKINCI$ek") $true $wk
$s1 = Invoke-Api $an91 'PUT' "/api/v1/races/$u1/results" (New-R91Sonuc $u1 10) $true $wk
$s2 = Invoke-Api $an91 'PUT' "/api/v1/races/$u2/results" (New-R91Sonuc $u2 10) $true $wk
$id1 = $s1.Veri.webId; $id2 = $s2.Veri.webId
Write-Sonuc ($t1.Kod -eq 200 -and $t2.Kod -eq 200 -and $s1.Kod -eq 200 -and $s2.Kod -eq 200 -and $id1 -ge 1001 -and $id2 -gt $id1 -and $s1.Veri.created) 'R91: her yarisa benzersiz sayisal ID' "ID $id1 / $id2"
$eski = Invoke-Api $an91 'PUT' "/api/v1/races/$u1/results" (New-R91Sonuc $u1 9) $true $wk
$yeni = Invoke-Api $an91 'PUT' "/api/v1/races/$u1/results" (New-R91Sonuc $u1 11 "R91 YENI AD$ek") $true $wk
$liste = Invoke-Api $c 'GET' '/api/v1/web/races'
$satir = @($liste.Veri | Where-Object { $_.raceUid -eq $u1 })
Write-Sonuc ($eski.Kod -eq 200 -and $eski.Veri.accepted -eq $false -and $yeni.Veri.webId -eq $id1 -and $satir.Count -eq 1 -and $satir[0].name -eq "R91 YENI AD$ek" -and $satir[0].athletes -eq 2 -and $satir[0].finished -eq 1 -and $satir[0].started -eq 1) `
    'R91: eski revizyon yok sayildi; yeniden gonderim ayni ID, ad guncellendi, mukerrer kayit yok' "ID $($yeni.Veri.webId), $($satir.Count) satir"
$pub0 = Invoke-Api $an91 'GET' "/api/v1/public/races/$id1" $null $false
$sayfa = Invoke-Api $an91 'GET' "/$id1" $null $false
Write-Sonuc ($pub0.Kod -eq 404 -and $sayfa.Kod -eq 200 -and $sayfa.Metin -match 'sonuc\.js' -and $sayfa.Metin -notmatch '<script>') 'R91: yayinda olmayan yarisin sonuclari herkese acik degil; sayfa kabugu satir ici betiksiz' "API $($pub0.Kod), sayfa $($sayfa.Kod)"
$yYetkisiz = Invoke-Api $an91 'POST' "/api/v1/web/races/$id1/publication" @{ publication = 'final' } $true $wk
$yKesin = Invoke-Api $an91 'POST' "/api/v1/web/races/$id1/publication" @{ publication = 'final' } $true $pk
$pub1 = Invoke-Api $an91 'GET' "/api/v1/public/races/$id1" $null $false
Write-Sonuc ($yYetkisiz.Kod -eq 403 -and $yKesin.Kod -eq 200 -and $pub1.Kod -eq 200 -and $pub1.Metin -notmatch 'GIZLIIL' -and $pub1.Metin -notmatch [regex]::Escape($u1) -and $pub1.Metin -match '"bib":"101"') `
    'R91: yayin icin races:publish gerekir; kesin sonuc herkese acik, il / ilce ve ic kimlik yok' "yetkisiz HTTP $($yYetkisiz.Kod)"
$yazma91 = Invoke-Api $an91 'POST' "/api/v1/public/races/$id1" @{} $false
$gizle = Invoke-Api $an91 'POST' "/api/v1/web/races/$id1/publication" @{ publication = 'hidden' } $true $pk
$pub2 = Invoke-Api $an91 'GET' "/api/v1/public/races/$id1" $null $false
$kayit = (& docker exec $o.Postgres psql -U postgres -d ybt -tA -c "SELECT count(*) FROM ybt_web_athletes a JOIN ybt_web_races w ON w.race_id = a.race_id WHERE w.web_id = $id1" 2>$null)
Write-Sonuc ($yazma91.Kod -ge 400 -and $gizle.Kod -eq 200 -and $pub2.Kod -eq 404 -and "$kayit".Trim() -eq '2') 'R91: herkese acik uc salt okunur; yayindan kaldirma kayit silmez' "sporcu kaydi $kayit"
foreach ($k in @($w91, $p91)) { $null = Invoke-Api $c 'POST' "/api/v1/api-keys/$($k.Veri.key.id)/revoke" @{} }

# ---- 6) Cikis
$cikis = Invoke-Api $c 'POST' '/api/v1/auth/logout' @{}
$me2 = Invoke-Api $c 'GET' '/api/v1/auth/me'
Write-Sonuc ($cikis.Kod -eq 200 -and $me2.Kod -eq 401) 'Cikis: oturum kapandi'

# ---- 7) Yeniden baslatma ve yeniden olusturma kaliciligi
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'docker\YBT-YenidenBaslat.ps1') -Ortam Test | Out-Host
function Test-Kalici([string]$neden) {
    $k = New-Istemci
    $g = Invoke-Api $k 'POST' '/api/v1/auth/login' @{ userName = $adminAd; password = $parola }
    $l = Invoke-Api $k 'GET' '/api/v1/computers'
    Write-Sonuc ($g.Kod -eq 200 -and $l.Metin -match "KALICI-PC$ek") "Kalicilik ($neden): kullanici ve envanter korundu"
}
Test-Kalici 'yeniden baslatma'
Write-YbtBilgi 'Konteynerler yeniden olusturuluyor (--force-recreate; volume korunur)...'
Invoke-YbtCompose $o @('up', '-d', '--no-build', '--force-recreate') | Out-Null
Write-Sonuc (Wait-YbtHazir $o 240) 'Yeniden olusturma sonrasi tum servisler hazir'
Test-Kalici 'konteynerler yeniden olusturuldu'

# ---- 8) Veritabani kapali
& docker stop $o.Postgres | Out-Null
$kapali = Wait-Kosul { (Get-Ready).Kod -eq 503 } 60
$gk = Invoke-Api (New-Istemci) 'POST' '/api/v1/auth/login' @{ userName = $adminAd; password = $parola }
$live = Invoke-YbtHttp ("http://127.0.0.1:{0}/health/live" -f $o.Port)
Write-Sonuc ($kapali -and $gk.Kod -eq 503 -and $live.Kod -eq 200) 'Veritabani kapaliyken: hazir degil 503, giris 503, sunucu ayakta (live 200)' "giris HTTP $($gk.Kod)"
& docker start $o.Postgres | Out-Null
Write-Sonuc (Wait-YbtHazir $o 180) 'Veritabani yeniden acilinca kendiliginden toparlandi'
Test-Kalici 'veritabani yeniden baslatildi'

# ---- 9) YBT.Server cokmesi ve yeniden baslama politikasi
$once = (Get-YbtKonteyner $o.Server).Yeniden
& docker exec $o.Server sh -c 'kill 1' 2>$null | Out-Null
$geri = Wait-Kosul { (Get-YbtKonteyner $o.Server).Yeniden -gt $once } 60
Write-Sonuc ($geri -and (Wait-YbtHazir $o 180)) 'YBT.Server cokunce Docker yeniden baslatti (restart: unless-stopped)' ("yeniden baslama sayisi {0} -> {1}" -f $once, (Get-YbtKonteyner $o.Server).Yeniden)

# ---- 10) Yedek ve ayri test ortamina geri yukleme (istege bagli)
if ($GeriYuklemeTesti) {
    $dev = Get-YbtOrtam -Ortam Gelistirme
    $devSay = $null
    $devSay = (& docker exec $dev.Postgres psql -U postgres -d ybt -tA -c 'SELECT (SELECT count(*) FROM ybt_users)||'',''||(SELECT count(*) FROM ybt_computers)||'',''||(SELECT count(*) FROM ybt_readers)||'',''||(SELECT count(*) FROM ybt_audit_log)' 2>$null)
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'docker\YBT-Yedekle.ps1') -Ortam Gelistirme -Etiket 'test-geri-yukleme' | Out-Host
    $dump = Get-ChildItem $dev.Yedekler -Filter '*test-geri-yukleme.dump' | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    Write-Sonuc ($null -ne $dump -and (Test-Path ($dump.FullName + '.sha256'))) 'Gelistirme veritabani yedeklendi (pg_dump + SHA-256)' $(if ($dump) { $dump.Name } else { '' })
    if ($dump) {
        & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'docker\YBT-GeriYukle.ps1') -Dosya $dump.FullName -Ortam Test | Out-Host
        $testSay = (& docker exec $o.Postgres psql -U postgres -d ybt -tA -c 'SELECT (SELECT count(*) FROM ybt_users)||'',''||(SELECT count(*) FROM ybt_computers)||'',''||(SELECT count(*) FROM ybt_readers)||'',''||(SELECT count(*) FROM ybt_audit_log)' 2>$null)
        Write-Sonuc ($LASTEXITCODE -eq 0 -and $devSay -and $testSay -eq $devSay -and (Test-YbtHazir $o)) 'Yedek ayri test ortamina geri yuklendi, kayit sayilari ayni' "gelistirme $devSay / test $testSay (kullanici,bilgisayar,reader,islem)"
        $devSonra = (& docker exec $dev.Postgres psql -U postgres -d ybt -tA -c 'SELECT (SELECT count(*) FROM ybt_users)||'',''||(SELECT count(*) FROM ybt_computers)||'',''||(SELECT count(*) FROM ybt_readers)||'',''||(SELECT count(*) FROM ybt_audit_log)' 2>$null)
        Write-Sonuc ($devSonra -eq $devSay) 'Gelistirme veritabani degismedi' $devSonra
        # Geri yukleme test yoneticisini sildi (gelistirme verisi yuklendi): parola dosyasi artik gecersiz.
        Remove-Item $parolaDosyasi -Force -ErrorAction SilentlyContinue
    }
}

Write-Host ''
Write-Host ("SONUC: {0} gecti, {1} hata" -f ($script:sonuclar.Count - $script:hata), $script:hata)
if ($Rapor) { [IO.File]::WriteAllLines($Rapor, $script:sonuclar, (New-Object Text.UTF8Encoding $false)) }
if ($script:hata -gt 0) { exit 1 } else { exit 0 }
