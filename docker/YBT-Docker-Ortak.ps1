# YBT Docker ortak islevleri (Revizyon 59). YBT-*.ps1 betikleri bu dosyayi yukler; dogrudan calistirilmaz.
# Kurallar:
#  - Yalnizca YBT projelerine (ybt-dev = Gelistirme, ybt-test = Otomatik test) dokunulur; baska Docker projelerine / container'larina dokunulmaz.
#  - "docker compose down -v", volume silme, "docker system prune" gibi temizleme komutlari HICBIR betikte yoktur (veritabani korunur).
#  - Parolalar %LOCALAPPDATA%\YBT\docker\<proje>\secrets altinda, yalnizca bu Windows kullanicisinin okuyabildigi dosyalarda; ekrana / depoya yazilmaz.
#  - Servisler gercekten hazir olmadan (PostgreSQL + sema + YBT.Server + Nginx) Web Admin adresi "hazir" gosterilmez.

Set-StrictMode -Version 2

$script:YbtDockerDir = $PSScriptRoot
$script:YbtRepo = Split-Path $PSScriptRoot -Parent
$script:YbtCompose = Join-Path $PSScriptRoot 'compose.yaml'
# Revizyon 70: istege bagli yerel ag (LAN) katmani; yalnizca yapilandirma.json'da YerelAgIp kayitliysa eklenir (YBT-YerelAg.ps1).
$script:YbtComposeYerelAg = Join-Path $PSScriptRoot 'compose.yerel-ag.yaml'

function Get-YbtOrtam {
    param([ValidateSet('Gelistirme', 'Test')][string]$Ortam = 'Gelistirme')
    if ($Ortam -eq 'Test') { $proje = 'ybt-test'; $port = 8089; $ag = '172.29.60.0/24'; $aday = 8189..8199 }
    else { $proje = 'ybt-dev'; $port = 8088; $ag = '172.29.59.0/24'; $aday = 8090..8099 }
    $kok = Join-Path $env:LOCALAPPDATA ("YBT\docker\" + $proje)
    $o = [pscustomobject]@{
        Ortam = $Ortam; Proje = $proje; VarsayilanPort = $port; AdayPortlar = $aday; IcAg = $ag
        Kok = $kok; Secrets = (Join-Path $kok 'secrets'); Yedekler = (Join-Path $kok 'yedekler')
        AyarDosyasi = (Join-Path $kok 'yapilandirma.json')
        Postgres = "$proje-postgres"; Server = "$proje-server"; Nginx = "$proje-nginx"
        Port = $port; Surum = $null; YerelAgIp = $null; YerelAgPort = 0
    }
    if (Test-Path $o.AyarDosyasi) {
        $ayar = Get-Content $o.AyarDosyasi -Raw | ConvertFrom-Json
        if ($ayar.PSObject.Properties['Port'] -and $ayar.Port) { $o.Port = [int]$ayar.Port }
        if ($ayar.PSObject.Properties['Surum'] -and $ayar.Surum) { $o.Surum = [string]$ayar.Surum }
        if ($ayar.PSObject.Properties['YerelAgIp'] -and $ayar.YerelAgIp) { $o.YerelAgIp = [string]$ayar.YerelAgIp }
        if ($ayar.PSObject.Properties['YerelAgPort'] -and $ayar.YerelAgPort) { $o.YerelAgPort = [int]$ayar.YerelAgPort }
    }
    return $o
}

function Save-YbtAyar {
    param($o)
    New-Item -ItemType Directory -Force $o.Kok | Out-Null
    $json = [pscustomobject]@{ Proje = $o.Proje; Port = $o.Port; Surum = $o.Surum; YerelAgIp = $o.YerelAgIp; YerelAgPort = $o.YerelAgPort; Guncelleme = (Get-Date).ToString('s') } | ConvertTo-Json
    [IO.File]::WriteAllText($o.AyarDosyasi, $json, (New-Object Text.UTF8Encoding $false))
}

function Get-YbtKaynakSurum {
    [xml]$proj = [IO.File]::ReadAllText((Join-Path $script:YbtRepo 'src\Timing.Desktop\Timing.Desktop.csproj'))
    return @($proj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
}

function Write-YbtBilgi([string]$m) { Write-Host "[YBT] $m" }
function Write-YbtHata([string]$m) { Write-Host "[YBT] HATA: $m" -ForegroundColor Red }
function Write-YbtUyari([string]$m) { Write-Host "[YBT] UYARI: $m" -ForegroundColor Yellow }

function Test-YbtDocker {
    $os = & docker version --format '{{.Server.Os}}' 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $os) {
        Write-YbtHata 'Docker Desktop calismiyor ya da erisilemiyor. Docker Desktop''i acin ve tekrar deneyin.'
        return $false
    }
    if ($os.Trim() -ne 'linux') {
        Write-YbtHata "Docker Linux container modunda degil (sunucu: $os). Docker Desktop: Switch to Linux containers."
        return $false
    }
    & docker compose version --short 2>$null | Out-Null
    if ($LASTEXITCODE -ne 0) { Write-YbtHata 'Docker Compose bulunamadi.'; return $false }
    return $true
}

function Set-YbtComposeOrtami {
    param($o)
    if (-not $o.Surum) { $o.Surum = Get-YbtKaynakSurum }
    $env:YBT_PROJE = $o.Proje
    $env:YBT_SURUM = $o.Surum
    $env:YBT_WEB_PORT = [string]$o.Port
    $env:YBT_IC_AG = $o.IcAg
    $env:YBT_SECRETS = $o.Secrets
    if ($o.YerelAgIp) {
        $env:YBT_LAN_IP = $o.YerelAgIp
        $env:YBT_LAN_PORT = [string]$o.YerelAgPort
    }
    else {
        Remove-Item Env:YBT_LAN_IP -ErrorAction SilentlyContinue
        Remove-Item Env:YBT_LAN_PORT -ErrorAction SilentlyContinue
    }
}

function Get-YbtComposeDosyalari {
    param($o)
    $f = @('-f', $script:YbtCompose)
    if ($o.YerelAgIp) { $f += @('-f', $script:YbtComposeYerelAg) }
    return ,$f
}

function Invoke-YbtCompose {
    # Bagimsiz degiskenler DIZI olarak verilir: Invoke-YbtCompose $o @('up', '-d') (PowerShell '-d' gibi degerleri parametre adi sanmasin).
    param($o, [string[]]$Arguments)
    # PowerShell 5.1: cagiran betikte ErrorActionPreference=Stop ise stderr'e yazilan docker ilerleme satirlari (2>&1) sonlandirici hata olur
    # (Revizyon 59 test betigi kok nedeni). Bu islevde yalnizca cikis kodu belirleyicidir.
    $ErrorActionPreference = 'Continue'
    Set-YbtComposeOrtami $o
    $dosyalar = Get-YbtComposeDosyalari $o
    & docker compose @dosyalar -p $o.Proje @Arguments 2>&1 | ForEach-Object {
        # docker ilerleme cikisini stderr'e yazar; PowerShell bunu ErrorRecord'a sarar: yalnizca metni goster, bos satirlari atla.
        $satir = if ($_ -is [System.Management.Automation.ErrorRecord]) { $_.Exception.Message } else { [string]$_ }
        if ($satir -and $satir.Trim() -and $satir -ne 'System.Management.Automation.RemoteException') { Write-Host "  $satir" }
    }
    return $LASTEXITCODE
}

function Get-YbtPortSahibi([int]$port) {
    $c = @(Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue)
    if ($c.Count -eq 0) { return $null }
    $p = Get-Process -Id $c[0].OwningProcess -ErrorAction SilentlyContinue
    if ($p) { return "$($p.ProcessName) (PID $($p.Id))" } else { return "PID $($c[0].OwningProcess)" }
}

function Test-YbtKonteynerPortu {
    param($o)
    # Port bizim Nginx container'imiza mi ait (Docker Desktop yayini)?
    $yayin = & docker port $o.Nginx 80 2>$null
    return ($LASTEXITCODE -eq 0 -and ($yayin -match (":" + $o.Port + "$")))
}

function Resolve-YbtPort {
    param($o, [int]$Istenen = 0)
    if ($Istenen -gt 0) { $o.Port = $Istenen }
    if (Test-YbtKonteynerPortu $o) { return $true }
    $sahip = Get-YbtPortSahibi $o.Port
    if (-not $sahip) { return $true }
    if ($Istenen -gt 0) { Write-YbtHata "127.0.0.1:$($o.Port) kullanimda ($sahip). Baska port verin."; return $false }
    foreach ($p in $o.AdayPortlar) {
        if (-not (Get-YbtPortSahibi $p)) {
            Write-YbtUyari "127.0.0.1:$($o.Port) kullanimda ($sahip). Alternatif adres kullanilacak: http://127.0.0.1:$p"
            $o.Port = $p
            return $true
        }
    }
    Write-YbtHata "127.0.0.1:$($o.Port) ve alternatif portlar kullanimda. -Port ile bos bir port verin."
    return $false
}

function New-YbtParolaDosyasi([string]$yol) {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    $deger = [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
    [IO.File]::WriteAllText($yol, $deger, (New-Object Text.ASCIIEncoding))
    # Yalnizca bu Windows kullanicisi: devralinan izinler kaldirilir.
    & icacls.exe $yol /inheritance:r /grant:r ("{0}:(R,W)" -f $env:USERNAME) | Out-Null
}

function Initialize-YbtParolalar {
    param($o)
    New-Item -ItemType Directory -Force $o.Secrets | Out-Null
    foreach ($ad in 'postgres_password', 'ybt_app_db_password') {
        $f = Join-Path $o.Secrets "$ad.txt"
        if (-not (Test-Path $f)) {
            New-YbtParolaDosyasi $f
            Write-YbtBilgi "Rastgele parola olusturuldu: $f (yalnizca bu kullanici okuyabilir; deger gosterilmez)"
        }
    }
}

function Get-YbtKonteyner {
    param([string]$ad)
    $t = & docker inspect --format '{{.State.Status}}|{{if .State.Health}}{{.State.Health.Status}}{{else}}yok{{end}}|{{.RestartCount}}|{{.Config.Image}}|{{.State.StartedAt}}' $ad 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $t) { return [pscustomobject]@{ Ad = $ad; Var = $false; Durum = 'yok'; Saglik = 'yok'; Yeniden = 0; Imaj = ''; Basladi = '' } }
    $p = $t.Split('|')
    return [pscustomobject]@{ Ad = $ad; Var = $true; Durum = $p[0]; Saglik = $p[1]; Yeniden = [int]$p[2]; Imaj = $p[3]; Basladi = $p[4] }
}

function Get-YbtSaglikNedeni {
    param([string]$ad)
    $t = & docker inspect --format '{{if .State.Health}}{{range .State.Health.Log}}{{.ExitCode}}: {{.Output}}{{end}}{{end}}' $ad 2>$null
    if ($t) { return (($t | Select-Object -Last 3) -join ' ').Trim() } else { return '' }
}

function Invoke-YbtHttp {
    param([string]$Url, [int]$Zaman = 5)
    try {
        $r = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec $Zaman
        return [pscustomobject]@{ Kod = [int]$r.StatusCode; Govde = $r.Content }
    } catch [System.Net.WebException] {
        $resp = $_.Exception.Response
        if ($resp) {
            $sr = New-Object IO.StreamReader($resp.GetResponseStream())
            return [pscustomobject]@{ Kod = [int]$resp.StatusCode; Govde = $sr.ReadToEnd() }
        }
        return [pscustomobject]@{ Kod = 0; Govde = $_.Exception.Message }
    }
}

function Test-YbtHazir {
    param($o)
    # Uctan uca: tarayicinin kullandigi adres (Nginx) -> YBT.Server -> PostgreSQL + sema.
    $r = Invoke-YbtHttp ("http://127.0.0.1:{0}/health/ready" -f $o.Port)
    return ($r.Kod -eq 200)
}

function Wait-YbtHazir {
    param($o, [int]$Saniye = 180)
    $son = (Get-Date).AddSeconds($Saniye)
    while ((Get-Date) -lt $son) {
        $k = @($o.Postgres, $o.Server, $o.Nginx | ForEach-Object { Get-YbtKonteyner $_ })
        $saglikli = @($k | Where-Object { $_.Saglik -eq 'healthy' }).Count -eq 3
        if ($saglikli -and (Test-YbtHazir $o)) { return $true }
        Start-Sleep -Seconds 3
    }
    return $false
}

function Show-YbtSorunlar {
    param($o)
    foreach ($ad in $o.Postgres, $o.Server, $o.Nginx) {
        $k = Get-YbtKonteyner $ad
        if (-not $k.Var) { Write-YbtHata "$ad yok (olusturulmadi)."; continue }
        if ($k.Durum -ne 'running' -or $k.Saglik -ne 'healthy') {
            Write-YbtHata ("{0}: durum {1}, saglik {2}, yeniden baslama {3}" -f $ad, $k.Durum, $k.Saglik, $k.Yeniden)
            $neden = Get-YbtSaglikNedeni $ad
            if ($neden) { Write-Host "       saglik denetimi: $neden" }
            Write-Host "       son kayitlar:"
            & docker logs --tail 15 $ad 2>&1 | ForEach-Object { Write-Host "         $_" }
        }
    }
}

function Test-YbtImaj([string]$etiket) {
    & docker image inspect $etiket 2>$null | Out-Null
    return ($LASTEXITCODE -eq 0)
}
