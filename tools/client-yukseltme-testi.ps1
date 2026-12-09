# Revizyon 69: GERCEK surumler arasi yukseltme testi (YONETICI). Saha kurulumundaki gibi once ESKI paket kurulur, sonra YENI paketle yukseltilir.
# Yalnizca test servisi YBTAgentTest / C:\YBT-Client-Test kullanilir; saha servisi (YBTAgent), C:\Program Files\YBT Client,
# C:\ProgramData\YBT\Agent ve C:\YBT yaris klasorune DOKUNMAZ. Windows guvenlik ayari / politika / guven deposu DEGISTIRMEZ.
# Basarisiz yukseltmede Windows kayitlarini (servis cikis kodlari, Service Control Manager, .NET Runtime, Application Error,
# Code Integrity) YALNIZCA OKUR ve <Out> klasorune yazar.
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\client-yukseltme-testi.ps1 -OldSetup <eski.exe> -NewSetup <yeni.exe> -Out <klasor>
param(
    [Parameter(Mandatory = $true)][string]$OldSetup,
    [Parameter(Mandatory = $true)][string]$NewSetup,
    [Parameter(Mandatory = $true)][string]$Out
)

$ErrorActionPreference = 'Stop'
$svc = 'YBTAgentTest'
$pipe = 'YBT.Agent.kurulum-testi'
$base = 'C:\YBT-Client-Test'
$inst = Join-Path $base 'Program'
$data = Join-Path $base 'Veri'
$common = @('--quiet', '--no-launch', '--install-dir', $inst, '--data-root', $data, '--service-name', $svc, '--pipe', $pipe)
New-Item -ItemType Directory -Force $Out | Out-Null
$sonuc = Join-Path $Out 'sonuc.txt'
$script:ok = 0; $script:fail = 0; $script:lines = @()

function Write-Sonuc([bool]$cond, [string]$what) {
    if ($cond) { $script:ok++; $l = "[OK]   $what" } else { $script:fail++; $l = "[HATA] $what" }
    $script:lines += $l
    Write-Host $l
}
function Write-Bilgi([string]$what) { $script:lines += "       $what"; Write-Host "       $what" }

function Invoke-Setup([string]$exe, [string[]]$extra, [string]$name) {
    $log = Join-Path $Out ("setup-$name.txt")
    $argv = ($common + $extra + @('--log', $log)) | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $p = Start-Process -FilePath $exe -ArgumentList $argv -Wait -PassThru -WindowStyle Hidden
    return $p.ExitCode
}

function Send-Agent([string]$json) {
    $c = New-Object System.IO.Pipes.NamedPipeClientStream('.', $pipe, [System.IO.Pipes.PipeDirection]::InOut, [System.IO.Pipes.PipeOptions]::None, [System.Security.Principal.TokenImpersonationLevel]::Identification)
    try {
        $c.Connect(3000)
        $b = [Text.Encoding]::UTF8.GetBytes($json + "`n")
        $c.Write($b, 0, $b.Length); $c.Flush()
        $r = New-Object IO.StreamReader($c, [Text.Encoding]::UTF8)
        return ($r.ReadLine() | ConvertFrom-Json)
    } finally { $c.Dispose() }
}

function Get-AgentStatus {
    for ($i = 0; $i -lt 40; $i++) {
        try { $r = Send-Agent '{"op":"status"}'; if ($r.ok) { return $r.data } } catch { Start-Sleep -Milliseconds 500; continue }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

function Save-WindowsEvidence([datetime]$since, [string]$file) {
    # YALNIZCA OKUR.
    $o = New-Object System.Collections.Generic.List[string]
    $o.Add("== sc queryex $svc"); (& sc.exe queryex $svc) | ForEach-Object { $o.Add($_) }
    $o.Add("== sc qc $svc"); (& sc.exe qc $svc) | ForEach-Object { $o.Add($_) }
    $ms = [int64]((Get-Date) - $since).TotalMilliseconds + 5000
    $sets = @(
        @{ L = 'System'; Q = "*[System[Provider[@Name='Service Control Manager'] and TimeCreated[timediff(@SystemTime) <= $ms]]]" },
        @{ L = 'Application'; Q = "*[System[(Provider[@Name='.NET Runtime'] or Provider[@Name='Application Error'] or Provider[@Name='Windows Error Reporting']) and TimeCreated[timediff(@SystemTime) <= $ms]]]" },
        @{ L = 'Microsoft-Windows-CodeIntegrity/Operational'; Q = "*[System[TimeCreated[timediff(@SystemTime) <= $ms]]]" },
        @{ L = 'Microsoft-Windows-AppLocker/EXE and DLL'; Q = "*[System[TimeCreated[timediff(@SystemTime) <= $ms]]]" }
    )
    foreach ($s in $sets) {
        $o.Add("== " + $s.L)
        try {
            Get-WinEvent -LogName $s.L -FilterXPath $s.Q -ErrorAction Stop | ForEach-Object {
                $msg = ($_.Message -replace "`r?`n", ' ')
                if ($msg.Length -gt 900) { $msg = $msg.Substring(0, 900) }
                $o.Add(('{0:HH:mm:ss} id {1} {2}: {3}' -f $_.TimeCreated, $_.Id, $_.ProviderName, $msg))
            }
        } catch { $o.Add('  (kayit yok / okunamadi: ' + $_.Exception.Message + ')') }
    }
    $logs = Join-Path $data 'Logs'
    $o.Add("== Agent kayitlari ($logs)")
    Get-ChildItem $logs -File -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 2 | ForEach-Object {
        $o.Add('-- ' + $_.Name); Get-Content $_.FullName -Encoding UTF8 -Tail 60 | ForEach-Object { $o.Add($_) }
    }
    $o | Set-Content -Path $file -Encoding UTF8
}

try {
    $id = [Security.Principal.WindowsIdentity]::GetCurrent()
    if (-not (New-Object Security.Principal.WindowsPrincipal($id)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw 'Bu test yonetici olarak calistirilmalidir.' }
    foreach ($f in @($OldSetup, $NewSetup)) { if (-not (Test-Path $f)) { throw "Kurulum paketi yok: $f" } }
    $fieldBefore = Get-Service YBTAgent -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Status

    # 0) Onceki test kurulumu varsa kaldir (veri klasoru korunur).
    if (Get-Service $svc -ErrorAction SilentlyContinue) {
        $u = Invoke-Setup $NewSetup @('--uninstall') 'onceki-kaldirma'
        Write-Bilgi "onceki test kurulumu kaldirildi (cikis $u)"
    }

    # 1) ESKI surum kurulur.
    $e1 = Invoke-Setup $OldSetup @() 'eski-kurulum'
    Write-Sonuc ($e1 -eq 0) "eski surum kuruldu: $(Split-Path $OldSetup -Leaf) (cikis $e1)"
    $st1 = Get-AgentStatus
    Write-Sonuc ($null -ne $st1) "eski Agent calisiyor, IPC yanit verdi (surum $($st1.agentVersion), Agent ID $($st1.agentId))"
    $sig1 = Get-AuthenticodeSignature (Join-Path $inst 'Agent\YBT.Agent.exe')
    Write-Bilgi "eski Agent imza durumu: $($sig1.Status)"

    # 2) YENI surumle yukseltme.
    $mark = Get-Date
    $e2 = Invoke-Setup $NewSetup @() 'yukseltme'
    Save-WindowsEvidence $mark (Join-Path $Out 'windows-kayitlari.txt')
    $setupLog = Get-Content (Join-Path $Out 'setup-yukseltme.txt') -Encoding UTF8 -ErrorAction SilentlyContinue
    Write-Sonuc ($e2 -eq 0) "yukseltme cikis kodu 0 (gercek: $e2)"
    if ($e2 -ne 0) { $setupLog | Select-Object -Last 8 | ForEach-Object { Write-Bilgi ('kurulum: ' + $_) } }
    $st2 = Get-AgentStatus
    Write-Sonuc ($null -ne $st2 -and $st2.agentVersion -ne $st1.agentVersion) "yukseltme sonrasi Agent yeni surumde yanit verdi (surum $($st2.agentVersion))"
    Write-Sonuc ($null -ne $st2 -and $st2.agentId -eq $st1.agentId) 'Agent ID korundu'
    $sig2 = Get-AuthenticodeSignature (Join-Path $inst 'Agent\YBT.Agent.exe')
    Write-Bilgi "yeni Agent imza durumu: $($sig2.Status) ($($sig2.SignerCertificate.Subject))"
    $svcInfo = Get-CimInstance Win32_Service -Filter "Name='$svc'"
    Write-Bilgi "servis: $($svcInfo.State), ExitCode $($svcInfo.ExitCode), ServiceSpecificExitCode $($svcInfo.ServiceSpecificExitCode)"

    # 3) BASARISIZ yukseltme ve geri alma (sahadaki belirtinin guvenlik ayarina dokunmadan yeniden uretilmesi):
    #    eski surum yeniden kurulur; servis durdurulur; ayni veri klasorunu tutan bir konsol Agent ornegi calistirilir (eski surumun kopyasi,
    #    C:\YBT-Client-Test\engel). Yeni paketin Agent'i "ikinci ornek" (cikis 3) ile baslayamaz -> kurulum BASARISIZ, tanilama dosyasi
    #    nedeni "Agent'in kendi hatasi" olarak yazmali, eski surum geri konmali. Engel kaldirilinca eski surum ayni kimlikle calismali.
    $e3 = Invoke-Setup $OldSetup @() 'eski-yeniden'
    Write-Sonuc ($e3 -eq 0) "eski surum yeniden kuruldu (cikis $e3)"
    $st3 = Get-AgentStatus
    Stop-Service $svc
    $blockDir = Join-Path $base 'engel'
    New-Item -ItemType Directory -Force $blockDir | Out-Null
    Copy-Item (Join-Path $inst 'Agent\*') $blockDir -Force
    $blocker = Start-Process (Join-Path $blockDir 'YBT.Agent.exe') -ArgumentList '--console', '--root', $data, '--pipe', ($pipe + '.engel') -PassThru -WindowStyle Hidden
    Start-Sleep -Seconds 3
    $mark2 = Get-Date
    $e4 = Invoke-Setup $NewSetup @() 'basarisiz-yukseltme'
    $failLog = Get-Content (Join-Path $Out 'setup-basarisiz-yukseltme.txt') -Encoding UTF8 -ErrorAction SilentlyContinue
    Write-Sonuc ($e4 -ne 0) "Agent baslayamayinca yukseltme BASARISIZ gosterildi (cikis $e4)"
    $diagFile = Get-ChildItem (Join-Path $data 'Logs') -Filter 'kurulum-tanilama-*.txt' -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $mark2 } | Select-Object -Last 1
    Write-Sonuc ($null -ne $diagFile) "kalici tanilama dosyasi yazildi: $(if ($diagFile) { $diagFile.FullName })"
    if ($diagFile) {
        Copy-Item $diagFile.FullName $Out
        $diag = Get-Content $diagFile.FullName -Encoding UTF8 -Raw
        Write-Sonuc ($diag -match 'SINIF: AgentError') ('sinif: Agent kendi hatasi (sertifika guveni ayri satir): ' + (($diag -split "`n")[0]).Trim())
        Write-Sonuc ($diag -match 'servise .zg. .*k.k kodu 3' -or $diag -match 'servise .zg. kod 3') 'servisin gercek Windows / Agent cikis kodu (3) kaydedildi'
        Write-Sonuc ($diag -match 'Do.rudan .al..t.rma .*s.re. OLU.TU') 'dogrudan calistirma: Windows programin calismasina izin verdi (Uygulama Denetimi engeli degil)'
        Write-Sonuc ($diag -match 'Service Control Manager' -or $diag -match 'Windows kayd.: System') 'Windows kayitlari (SCM / .NET / Code Integrity) tanilamaya yazildi'
    }
    Write-Sonuc (($failLog -join ' ') -match 'Geri alma: .nceki program dosyalar. geri kondu') 'geri alma: onceki program dosyalari geri kondu'
    Stop-Process -Id $blocker.Id -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 1
    Remove-Item $blockDir -Recurse -Force -ErrorAction SilentlyContinue
    Start-Service $svc
    $st5 = Get-AgentStatus
    Write-Sonuc ($null -ne $st5 -and $st5.agentVersion -eq $st1.agentVersion -and $st5.agentId -eq $st1.agentId) "engel kalkinca ESKI surum ($($st5.agentVersion)) ayni Agent ID ile calisiyor"

    # 4) Temizlik: test kurulumu kaldirilir (veri klasoru korunur).
    $u2 = Invoke-Setup $NewSetup @('--uninstall') 'kaldirma'
    Write-Sonuc ($u2 -eq 0 -or -not (Get-Service $svc -ErrorAction SilentlyContinue)) "test kurulumu kaldirildi (cikis $u2)"
    $fieldAfter = Get-Service YBTAgent -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Status
    Write-Sonuc ("$fieldBefore" -eq "$fieldAfter") "saha servisi (YBTAgent) etkilenmedi ($fieldAfter)"
} catch {
    Write-Sonuc $false ('beklenmeyen hata: ' + $_.Exception.Message)
}
$script:lines += "SONUC: OK $($script:ok)  HATA $($script:fail)"
$script:lines | Set-Content -Path $sonuc -Encoding UTF8
if ($script:fail -gt 0) { exit 1 } else { exit 0 }
