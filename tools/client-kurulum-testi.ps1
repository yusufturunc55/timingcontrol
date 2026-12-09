# YBT Client / Agent GERCEK kurulum testi (Revizyon 62). YONETICI olarak calistirilir (Windows izni).
# Yalitilmis: servis adi YBTAgentTest, boru YBT.Agent.kurulum-testi, program C:\YBT-Client-Test\Program, veri C:\YBT-Client-Test\Veri.
# Saha kurulumuna (YBTAgent, C:\Program Files\YBT Client, C:\ProgramData\YBT\Agent) ve C:\YBT yaris klasorune DOKUNMAZ.
# Kullanim:  powershell -ExecutionPolicy Bypass -File .\tools\client-kurulum-testi.ps1 -Setup <YBT-Client-Setup.exe> -Out <klasor>
# Sonuc:     <Out>\sonuc.txt ([OK] / [HATA] satirlari, SONUC satiri). Basarisizsa cikis kodu 1.
param(
    [Parameter(Mandatory = $true)][string]$Setup,
    [Parameter(Mandatory = $true)][string]$Out,
    [string]$DockerDev = 'http://127.0.0.1:8088',
    [string]$DockerTest = 'http://127.0.0.1:8089'
)

$ErrorActionPreference = 'Stop'
$svc = 'YBTAgentTest'
$pipe = 'YBT.Agent.kurulum-testi'
$base = 'C:\YBT-Client-Test'
$inst = Join-Path $base 'Program'
$data = Join-Path $base 'Veri'
$common = @('--quiet', '--install-dir', $inst, '--data-root', $data, '--service-name', $svc, '--pipe', $pipe)
New-Item -ItemType Directory -Force $Out | Out-Null
$sonuc = Join-Path $Out 'sonuc.txt'
$script:ok = 0; $script:fail = 0; $script:lines = @()

function Write-Sonuc([bool]$cond, [string]$what) {
    if ($cond) { $script:ok++; $l = "[OK]   $what" } else { $script:fail++; $l = "[HATA] $what" }
    $script:lines += $l
    Write-Host $l
}

function Invoke-Setup([string[]]$extra, [switch]$Launch, [string]$exe = $Setup) {
    $log = Join-Path $Out ('setup-' + (Get-Date -Format 'HHmmssfff') + '.txt')
    if (-not $Launch) { $extra = @($extra) + @('--no-launch') }
    $p = Start-Process -FilePath $exe -ArgumentList (($common + $extra + @('--log', $log)) | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }) -Wait -PassThru -WindowStyle Hidden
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

$shell = New-Object -ComObject WScript.Shell
function Get-Lnk([string]$p) { if (Test-Path $p) { $shell.CreateShortcut($p) } else { $null } }

# Ortak masaustu / Baslat menusu (+ eski YBT alt klasoru) / oturum acilisi klasorlerinde hedefi bu Client olan kisayollar.
function Get-ClientLinks([string]$exe) {
    $dirs = @([Environment]::GetFolderPath('CommonDesktopDirectory'), [Environment]::GetFolderPath('CommonPrograms'),
        (Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'YBT'), [Environment]::GetFolderPath('CommonStartup'))
    $dirs | Where-Object { Test-Path $_ } | ForEach-Object { Get-ChildItem $_ -Filter '*.lnk' -File } | Where-Object { $shell.CreateShortcut($_.FullName).TargetPath -eq $exe }
}

# EXE'nin simgesi (32x32) ile ozgun YBT.ico 32x32 karesi piksel piksel ayni mi?
function Test-SameIcon([string]$exe) {
    Add-Type -AssemblyName System.Drawing
    $ico = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Timing.Desktop\Assets\YBT.ico'
    $a = [System.Drawing.Icon]::ExtractAssociatedIcon($exe).ToBitmap()
    # Ayni Windows kabuk yoluyla (ExtractAssociatedIcon) okunur; Icon(dosya, 32, 32) PNG sikistirmali kareyi bozuk cozer.
    $b = [System.Drawing.Icon]::ExtractAssociatedIcon($ico).ToBitmap()
    if ($a.Width -ne $b.Width -or $a.Height -ne $b.Height) { return $false }
    for ($x = 0; $x -lt $a.Width; $x++) { for ($y = 0; $y -lt $a.Height; $y++) { if ($a.GetPixel($x, $y) -ne $b.GetPixel($x, $y)) { return $false } } }
    return $true
}

function Get-ServicePid { (Get-CimInstance Win32_Service -Filter "Name='$svc'").ProcessId }

function Test-NoBroadWrite([string]$path) {
    $broad = @('S-1-5-32-545', 'S-1-1-0', 'S-1-5-11', 'S-1-5-4')
    $bad = (Get-Acl $path).Access | Where-Object {
        $_.AccessControlType -eq 'Allow' -and ($broad -contains $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value) -and
        (($_.FileSystemRights -band ([Security.AccessControl.FileSystemRights]'WriteData,AppendData,Delete,ChangePermissions,TakeOwnership')) -ne 0)
    }
    return (@($bad).Count -eq 0)
}

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { Write-Host 'Bu test yonetici olarak calistirilmalidir.'; exit 5 }
if (-not (Test-Path $Setup)) { Write-Host "Setup yok: $Setup"; exit 1 }
$fieldBefore = (Get-Service YBTAgent -ErrorAction SilentlyContinue)
# Revizyon 67: eski (Revizyon 66 oncesi) test kurulumlarindan kalan cikarilmis DLL'ler olabilir; yalnizca BU test sirasinda yazilan dosya hata sayilir.
$svcTemp = Join-Path $env:windir 'ServiceProfiles\LocalService\AppData\Local\Temp\.net\YBT.Agent'
$svcTempMark = Get-Date
$svcTempOld = @(Get-ChildItem $svcTemp -Recurse -File -ErrorAction SilentlyContinue).Count
$racesBefore = if (Test-Path 'C:\YBT') { (Get-ChildItem 'C:\YBT' -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum) } else { $null }

try {
    # Onceki yarim test kaldiysa temizle (yalnizca test servisi / test klasoru)
    if (Get-Service $svc -ErrorAction SilentlyContinue) { Invoke-Setup @('--uninstall') | Out-Null }
    if (Test-Path $base) { [IO.Directory]::Delete($base, $true) }

    # ---- 1. Kurulum
    $tempBefore = @(Get-ChildItem $env:TEMP -Directory -Filter 'ybt-setup-*' -ErrorAction SilentlyContinue).Count
    $code = Invoke-Setup @()
    Write-Sonuc ($code -eq 0) "kurulum cikis kodu 0 (gercek: $code)"
    # Revizyon 64: %TEMP% icine dosya acilmaz / oradan program calistirilmaz; ara ".yeni" dosyasi kalmaz.
    Write-Sonuc (@(Get-ChildItem $env:TEMP -Directory -Filter 'ybt-setup-*' -ErrorAction SilentlyContinue).Count -eq $tempBefore) 'gecici klasore (TEMP) kurulum dosyasi acilmadi'
    Write-Sonuc (@(Get-ChildItem $inst -Recurse -Filter '*.yeni' -ErrorAction SilentlyContinue).Count -eq 0) 'program klasorunde ara .yeni dosyasi kalmadi'
    $kurLog = (Get-ChildItem (Join-Path $data 'Logs') -Filter '*kurulum*' -ErrorAction SilentlyContinue | Get-Content -Raw -Encoding UTF8) -join ''
    Write-Sonuc ($kurLog -match 'Kurulum y.k. do.ruland. \(SHA-256\)') 'kurulum yuku SHA-256 ile dogrulandi (kurulum gunlugu)'

    $s = Get-CimInstance Win32_Service -Filter "Name='$svc'"
    Write-Sonuc ($null -ne $s) 'Windows servisi olustu'
    Write-Sonuc ($s.State -eq 'Running') "servis calisiyor ($($s.State))"
    Write-Sonuc ($s.StartMode -eq 'Auto') "otomatik baslangic ($($s.StartMode))"
    Write-Sonuc ($s.StartName -eq 'NT AUTHORITY\LocalService') "en dusuk yetkili hesap ($($s.StartName))"
    Write-Sonuc ($s.PathName -like "*$inst\Agent\YBT.Agent.exe*--service*") "servis komutu: $($s.PathName)"
    $sc = (& sc.exe qfailure $svc | Out-String)
    Write-Sonuc ($sc -match 'RESET_PERIOD.*86400' -and $sc -match '5000' -and $sc -match '30000' -and $sc -match '60000') 'hata sonrasi yeniden baslatma 5 sn / 30 sn / 60 sn, sayac 1 gun'
    $sidtype = (& sc.exe qsidtype $svc | Out-String)
    Write-Sonuc ($sidtype -match 'UNRESTRICTED') 'servis SID turu UNRESTRICTED'
    $priv = (& sc.exe qprivs $svc | Out-String)
    Write-Sonuc ($priv -match 'SeChangeNotifyPrivilege' -and $priv -match 'SeImpersonatePrivilege' -and $priv -notmatch 'SeDebug|SeBackup|SeTakeOwnership') 'gereken ayricaliklar sinirli'
    $owner = (Invoke-CimMethod -InputObject (Get-CimInstance Win32_Process -Filter "ProcessId=$($s.ProcessId)") -MethodName GetOwner)
    Write-Sonuc ($owner.User -eq 'LOCAL SERVICE') "Agent sureci LOCAL SERVICE hesabinda ($($owner.Domain)\$($owner.User))"
    # Revizyon 66 (Smart App Control): yerel DLL'ler program klasorunden yuklenir; servis hesabinin %TEMP%\.net klasorune cikarilmaz.
    $sqliteMod = @((Get-Process -Id $s.ProcessId).Modules | Where-Object { $_.ModuleName -match '^e_sqlite3' } | ForEach-Object { $_.FileName })
    Write-Sonuc ($sqliteMod.Count -gt 0 -and $sqliteMod[0] -like "$inst\Agent\*") "Agent SQLite DLL'ini program klasorunden yukledi: $($sqliteMod -join ', ')"
    $svcTempNew = @(Get-ChildItem $svcTemp -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.CreationTime -ge $svcTempMark -or $_.LastWriteTime -ge $svcTempMark })
    Write-Sonuc ($svcTempNew.Count -eq 0) "servis hesabinin gecici klasorune bu kurulumda DLL cikarilmadi ($svcTemp; yeni dosya $($svcTempNew.Count), onceki surumlerden kalan $svcTempOld)"
    Write-Sonuc ((Test-Path (Join-Path $inst 'wpfgfx_cor3.dll')) -and (Test-Path (Join-Path $inst 'Agent\e_sqlite3.dll')) -and (Test-Path (Join-Path $inst 'kurulu-dosyalar.txt'))) 'program klasorunde Client / Agent DLL lerine ve kurulu dosya listesine sahip'
    $surum = Get-Content (Join-Path $inst 'SURUM.txt') -Raw -Encoding UTF8
    Write-Sonuc ($surum -match 'Agent\\e_sqlite3\.dll' -and $surum -match 'wpfgfx_cor3\.dll') 'SURUM.txt butun program dosyalarinin imza durumunu yaziyor'
    $st = Get-AgentStatus
    Write-Sonuc ($null -ne $st -and -not $st.consoleMode) 'IPC: Agent servis kipinde yanit verdi'
    $id1 = $st.agentId
    Write-Sonuc ([guid]::TryParse($id1, [ref][guid]::Empty)) "Agent ID: $id1"
    Write-Sonuc ($st.windowsComputerName -eq $env:COMPUTERNAME) "bilgisayar adi: $($st.windowsComputerName)"
    Write-Sonuc ($st.store.ready) "yerel veritabani: $($st.store.message)"
    Write-Sonuc ((Test-Path (Join-Path $data 'Config\agent-id.json')) -and (Test-Path (Join-Path $data 'Data\agent.db'))) 'veri klasoru: Config, Data, Logs, Backups'
    foreach ($d in $data, (Join-Path $data 'Config'), (Join-Path $data 'Data'), (Join-Path $data 'Logs')) { Write-Sonuc (Test-NoBroadWrite $d) "ACL: kullanicilar yazamaz - $d" }
    $svcAce = (Get-Acl $data).Access | Where-Object { $_.IdentityReference.Value -eq "NT SERVICE\$svc" }
    Write-Sonuc ($null -ne $svcAce -and ($svcAce.FileSystemRights -band [Security.AccessControl.FileSystemRights]::Modify) -eq [Security.AccessControl.FileSystemRights]::Modify) "ACL: NT SERVICE\$svc degistirebilir"
    Write-Sonuc ((Get-Acl $data).AreAccessRulesProtected) 'ACL: veri klasorunde kalitim kesik'
    Write-Sonuc ((Test-NoBroadWrite $inst) -and (Test-NoBroadWrite (Join-Path $inst 'Agent'))) 'ACL: program klasorunu kullanicilar degistiremez'
    $lnk = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) "YBT Client ($svc).lnk"
    $startMenu = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) "YBT Client ($svc).lnk"
    $startup = Join-Path ([Environment]::GetFolderPath('CommonStartup')) "YBT Client ($svc).lnk"
    $cExe = Join-Path $inst 'YBT.Client.exe'
    $clientArgs = "--pipe `"$pipe`" --service-name `"$svc`""
    $d = Get-Lnk $lnk
    Write-Sonuc ($null -ne $d -and $d.TargetPath -eq $cExe -and $d.Arguments -eq $clientArgs) "masaustu kisayolu (butun kullanicilar, Ortak Masaustu) dogrudan YBT.Client.exe: $lnk"
    Write-Sonuc ($null -ne $d -and $d.IconLocation -eq "$cExe,0") "kisayol simgesi: $($d.IconLocation)"
    Write-Sonuc (Test-SameIcon $cExe) 'YBT.Client.exe simgesi ozgun YBT logosu (Assets\YBT.ico ile piksel piksel ayni)'
    $m = Get-Lnk $startMenu
    Write-Sonuc ($null -ne $m -and $m.TargetPath -eq $cExe -and $m.Arguments -eq $clientArgs) "Baslat menusu kisayolu: $startMenu"
    $u = Get-Lnk $startup
    Write-Sonuc ($null -ne $u -and $u.TargetPath -eq $cExe -and $u.Arguments -eq "--tray $clientArgs") 'oturum acilisi kisayolu (bildirim alani)'
    Write-Sonuc (@(Get-ClientLinks $cExe).Count -eq 3) "bu Client'a giden tam 3 kisayol, mukerrer yok ($(@(Get-ClientLinks $cExe).Count))"
    $reg = Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\YBTClient.$svc" -ErrorAction SilentlyContinue
    Write-Sonuc ($null -ne $reg -and $reg.UninstallString -like '*--uninstall*') 'Program Ekle / Kaldir kaydi'
    $sig = (Get-AuthenticodeSignature (Join-Path $inst 'YBT-Client-Setup.exe')).Status
    $surum = Get-Content (Join-Path $inst 'SURUM.txt') -Raw -Encoding UTF8
    # Revizyon 67: kurum ici (kendinden imzali) sertifika bu bilgisayarda guvenilir degilse 'imzali ..., ancak ... GUVENMIYOR' yazilir.
    $beklenen = if ($sig -eq 'Valid') { 'Setup imzal. ve do.ruland.' } elseif ($sig -eq 'NotSigned') { 'Setup .MZASIZ' } elseif ($sig -eq 'UnknownError') { 'Setup imzal. \(YBT Kurum Ici Kod Imzalama\), ancak bu bilgisayar' } else { 'Setup imza DO.RULANAMADI' }
    Write-Sonuc ($surum -match $beklenen) "SURUM.txt imza durumu Windows dogrulamasiyla ayni (Authenticode: $sig)"

    # ---- 2. Ikinci ornek engellenir
    $p2 = Start-Process (Join-Path $inst 'Agent\YBT.Agent.exe') -ArgumentList '--console', '--root', $data, '--pipe', $pipe -Wait -PassThru -WindowStyle Hidden
    Write-Sonuc ($p2.ExitCode -eq 3) "ikinci Agent ornegi engellendi (cikis $($p2.ExitCode))"
    Write-Sonuc ((Get-Service $svc).Status -eq 'Running') 'ilk ornek (servis) etkilenmedi'

    # ---- 3. Yonetim islemi (yukseltilmis yonetici) + sunucu sagligi
    $r = Send-Agent ('{"op":"set-server","args":{"url":"' + $DockerDev + '","allowDevelopmentHttp":true}}')
    Write-Sonuc ($r.ok) "yukseltilmis yonetici sunucu adresini kaydetti ($DockerDev)"
    $h = Send-Agent '{"op":"test-server"}'
    Write-Host "     ybt-dev sagligi: $($h.data.state) - $($h.data.message)"
    $script:lines += "       ybt-dev ($DockerDev) sagligi: $($h.data.state) - $($h.data.message)"
    $h2 = Send-Agent ('{"op":"test-server","args":{"url":"' + $DockerTest + '","allowDevelopmentHttp":true}}')
    $script:lines += "       ybt-test ($DockerTest) sagligi: $($h2.data.state) - $($h2.data.message)"
    $h3 = Send-Agent '{"op":"test-server","args":{"url":"http://ybt.ornek.com:8088","allowDevelopmentHttp":true}}'
    Write-Sonuc ($h3.data.state -eq 'InvalidAddress') 'internet adresine HTTP reddedildi'

    # ---- 4. Cokme -> Windows servisi yeniden baslatir, ayni kimlik
    $pid1 = Get-ServicePid
    Stop-Process -Id $pid1 -Force
    $pid2 = 0
    for ($i = 0; $i -lt 60; $i++) { Start-Sleep -Milliseconds 500; $pid2 = Get-ServicePid; if ($pid2 -and $pid2 -ne $pid1 -and (Get-Service $svc).Status -eq 'Running') { break } }
    Write-Sonuc ($pid2 -and $pid2 -ne $pid1) "surec sonlandirildi ($pid1) -> Windows servisi yeniden baslatti ($pid2)"
    $st = Get-AgentStatus
    Write-Sonuc ($st.agentId -eq $id1 -and $st.serverUrl -eq $DockerDev) 'cokme sonrasi ayni Agent ID ve ayar'

    # ---- 5. Duzenli yeniden baslatma
    Restart-Service $svc
    $st = Get-AgentStatus
    Write-Sonuc ($st.agentId -eq $id1) 'servis yeniden baslatildi: ayni Agent ID'

    # ---- 5b. Tekrar kurulum / guncelleme: kisayol korunur, mukerrer temizlenir, Client arayuzu acilir (yonetici olarak DEGIL)
    $dupe = Join-Path ([Environment]::GetFolderPath('CommonDesktopDirectory')) "YBT Client ($svc) - Kopya.lnk"
    Copy-Item $lnk $dupe
    $desktopTime = (Get-Item $lnk).LastWriteTimeUtc
    $launchMark = Get-Date
    $code = Invoke-Setup @() -Launch
    Write-Sonuc ($code -eq 0) "tekrar kurulum (Client acilarak) cikis kodu 0 (gercek: $code)"
    Write-Sonuc ((Test-Path $lnk) -and (Get-Item $lnk).LastWriteTimeUtc -eq $desktopTime) 'masaustu kisayolu tekrar kurulumda korundu (yeniden yazilmadi)'
    Write-Sonuc (-not (Test-Path $dupe)) 'mukerrer masaustu kisayolu kaldirildi'
    Write-Sonuc (@(Get-ClientLinks $cExe).Count -eq 3) 'tekrar kurulumdan sonra yine tam 3 kisayol'
    $cp = $null
    for ($i = 0; $i -lt 60 -and -not $cp; $i++) {
        Start-Sleep -Milliseconds 500
        $cp = Get-Process YBT.Client -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $cExe -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
    }
    Write-Sonuc ($null -ne $cp) "kurulum sonunda YBT Client arayuzu acildi (pencere: $($cp.MainWindowTitle))"
    $cmd = if ($cp) { (Get-CimInstance Win32_Process -Filter "ProcessId=$($cp.Id)").CommandLine } else { '' }
    Write-Sonuc ($cmd -like "*--pipe*$pipe*") 'acilan Client bu kurulumun Agent borusuna bagli (kisayol bagimsiz degiskenleri)'
    $clog = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'YBT\Client\kayitlar') -Filter 'client-*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
    $started = if ($clog) { @(Get-Content $clog.FullName -Encoding UTF8 | Where-Object { $_ -match [regex]::Escape("boru $pipe,") -and ([datetime]::ParseExact($_.Substring(0, 19), 'yyyy-MM-dd HH:mm:ss', $null) -ge $launchMark.AddSeconds(-2)) }) | Select-Object -Last 1 } else { $null }
    Write-Sonuc ($started -match 'yetkisi: hay') "Client oturum kullanicisi olarak, YONETICI OLMADAN acildi ($started)"
    # Pencere kapatilir (Client bildirim alaninda kalir); surec bilerek ACIK birakilir: yukseltme acik Client'i kendisi kapatmalidir.
    if ($cp) { $cp.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 2 }
    Write-Sonuc ((Get-Service $svc).Status -eq 'Running' -and $null -ne (Get-AgentStatus)) 'Client kapatildiktan sonra Agent calismaya devam ediyor (IPC yanit veriyor)'

    # ---- 5c. Revizyon 67: pencereli kurulum (cift tiklama gibi, --quiet YOK): konsol penceresi ve E/H sorusu yok, ilerleme penceresi
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    Get-Process YBT.Client -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $cExe } | Stop-Process -Force
    $guiLog = Join-Path $Out 'setup-pencereli.txt'
    $guiArgs = @('--install-dir', $inst, '--data-root', $data, '--service-name', $svc, '--pipe', $pipe, '--no-launch', '--log', $guiLog) | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $gp = Start-Process -FilePath $Setup -ArgumentList $guiArgs -PassThru
    $win = $null; $doneText = ''
    for ($i = 0; $i -lt 240; $i++) {
        Start-Sleep -Milliseconds 500
        $gp.Refresh()
        if ($gp.HasExited) { break }
        if ($gp.MainWindowHandle -ne 0) {
            $win = [Windows.Automation.AutomationElement]::FromHandle($gp.MainWindowHandle)
            $texts = @($win.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name })
            $doneText = ($texts | Where-Object { $_ -match 'Kurulum tamamland|BA.ARISIZ' } | Select-Object -First 1)
            if ($doneText) { break }
        }
    }
    $cls = if ($win) { $win.Current.ClassName } else { '' }
    Write-Sonuc ($null -ne $win -and $cls -notmatch 'ConsoleWindowClass') "kurulum pencereli acildi, konsol / CMD penceresi yok (pencere sinifi: $cls, baslik: $(if ($win) { $win.Current.Name }))"
    Write-Sonuc (@(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($gp.Id) AND Name='conhost.exe'").Count -eq 0) 'kurulum surecine bagli konsol (conhost) yok'
    Write-Sonuc ($doneText -match 'Kurulum tamamland') "kurulum soru sormadan tamamlandi: '$doneText'"
    $guiText = if (Test-Path $guiLog) { Get-Content $guiLog -Raw -Encoding UTF8 } else { '' }
    Write-Sonuc ($guiText -notmatch '\(E/H\)' -and $guiText -notmatch 'Enter.a bas') 'kurulumda E/H sorusu ve Enter beklemesi yok'
    if (-not $gp.HasExited) { $gp.CloseMainWindow() | Out-Null; $gp.WaitForExit(15000) | Out-Null }
    Write-Sonuc ($gp.HasExited -and $gp.ExitCode -eq 0) "pencereli kurulum cikis kodu 0 (gercek: $(if ($gp.HasExited) { $gp.ExitCode } else { 'kapanmadi' }))"

    # ---- 5d. Revizyon 67: masaustu kisayoluna cift tiklama (Windows Gezgini, oturum kullanicisi, yonetici DEGIL)
    function Start-ViaShortcut {
        Get-Process YBT.Client -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $cExe } | Stop-Process -Force
        Start-Sleep -Milliseconds 500
        $mark = Get-Date
        Start-Process (Join-Path $env:windir 'explorer.exe') -ArgumentList ('"' + $lnk + '"')
        $c = $null
        for ($i = 0; $i -lt 60 -and -not $c; $i++) {
            Start-Sleep -Milliseconds 500
            $c = Get-Process YBT.Client -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $cExe -and $_.MainWindowHandle -ne 0 } | Select-Object -First 1
        }
        Start-Sleep -Seconds 4
        $titles = @()
        if ($c) {
            $root = [Windows.Automation.AutomationElement]::RootElement
            $cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $c.Id)
            $titles = @($root.FindAll([Windows.Automation.TreeScope]::Children, $cond) | ForEach-Object { $_.Current.Name })
        }
        $logLines = @()
        $cl = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'YBT\Client\kayitlar') -Filter 'client-*.log' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime | Select-Object -Last 1
        if ($cl) { $logLines = @(Get-Content $cl.FullName -Encoding UTF8 | Where-Object { $_.Length -ge 19 -and ([datetime]::ParseExact($_.Substring(0, 19), 'yyyy-MM-dd HH:mm:ss', $null) -ge $mark.AddSeconds(-1)) }) }
        $conhost = if ($c) { @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($c.Id) AND Name='conhost.exe'").Count } else { -1 }
        [pscustomobject]@{ Process = $c; Titles = $titles; Log = ($logLines -join "`n"); Conhost = $conhost }
    }
    # Ilk kurulum tamamlanmis Agent: sihirbaz tekrar acilmaz.
    $r = Send-Agent '{"op":"complete-setup"}'
    Write-Sonuc ($r.ok) 'Agent ilk kurulumu tamamlandi olarak isaretlendi (yonetici)'
    $v = Start-ViaShortcut
    Write-Sonuc ($null -ne $v.Process -and $v.Conhost -eq 0) "kisayol: Client gorsel arayuzle acildi, konsol penceresi yok (pencereler: $($v.Titles -join ' | '))"
    Write-Sonuc (($v.Titles -contains 'YBT Client') -and -not ($v.Titles -match 'lk Kurulum')) 'kurulum tamamlanmisken ilk kurulum sihirbazi / soru acilmadi'
    Write-Sonuc ($v.Log -match 'yetkisi: hay') 'Client yonetici izni istemeden, oturum kullanicisi olarak acildi'
    $st = Get-AgentStatus
    Write-Sonuc ($null -ne $st -and $st.lastHealth -ne $null) "Client acilisinda Agent'a baglandi ve kayitli sunucu denetlendi (son durum: $($st.lastHealth.state))"
    # Agent servisi durmusken: Client yine acilir, servisi kendi yetkisiyle baslatmayi dener (UAC acmaz), durumu gosterir.
    Stop-Service $svc
    $v = Start-ViaShortcut
    $svcNow = (Get-Service $svc).Status
    Write-Sonuc ($null -ne $v.Process -and ($v.Titles -contains 'YBT Client')) "Agent servisi durmusken Client yine acildi (servis simdi: $svcNow)"
    Write-Sonuc (($v.Log -match 'Client taraf.ndan ba.lat.ld.') -or ($v.Log -match 'Client ba.latamad.')) ('Client servisi baslatmayi denedi: ' + (($v.Log -split "`n" | Where-Object { $_ -match 'Agent servisi' }) -join ' / '))
    Write-Sonuc (@(Get-Process consent -ErrorAction SilentlyContinue).Count -eq 0) 'Client yonetici izni (UAC) penceresi acmadi'
    if ((Get-Service $svc).Status -ne 'Running') { Start-Service $svc }
    Write-Sonuc ($null -ne (Get-AgentStatus)) 'servis yeniden calisiyor'
    if ($v.Process) { $v.Process.CloseMainWindow() | Out-Null; Start-Sleep -Seconds 2 }

    # ---- 6. Yukseltme (ayni paketle onarim/yukseltme): veri, kimlik, ayar korunur
    $openClient = @(Get-Process YBT.Client -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $cExe }).Count
    $cfgBefore = Get-Content (Join-Path $data 'Config\agent.json') -Raw
    $idBefore = Get-Content (Join-Path $data 'Config\agent-id.json') -Raw
    $code = Invoke-Setup @()
    Write-Sonuc ($code -eq 0) "yukseltme cikis kodu 0 (gercek: $code)"
    $st = Get-AgentStatus
    Write-Sonuc ($st.agentId -eq $id1 -and $st.serverUrl -eq $DockerDev) 'yukseltme sonrasi ayni Agent ID ve sunucu adresi'
    Write-Sonuc (((Get-Content (Join-Path $data 'Config\agent-id.json') -Raw) -eq $idBefore) -and ((Get-Content (Join-Path $data 'Config\agent.json') -Raw) -eq $cfgBefore)) 'kimlik ve yapilandirma dosyalari degismedi'
    Write-Sonuc (@(Get-ChildItem $inst -Recurse -Filter '*.eski').Count -eq 0) 'yukseltmeden sonra .eski yedekleri temizlendi'
    Write-Sonuc ($openClient -ge 1) "yukseltme sirasinda Client acikti (bildirim alaninda, $openClient surec) - acik Client ile guncelleme sinandi"
    Write-Sonuc ((Test-Path $lnk) -and (Get-Item $lnk).LastWriteTimeUtc -eq $desktopTime -and @(Get-ClientLinks $cExe).Count -eq 3) 'guncellemede masaustu kisayolu korundu, mukerrer yok'

    # ---- 7. Kaldirma: program gider, veri kalir
    $code = Invoke-Setup @('--uninstall')
    Write-Sonuc ($code -eq 0) "kaldirma cikis kodu 0 (gercek: $code)"
    Write-Sonuc ($null -eq (Get-Service $svc -ErrorAction SilentlyContinue)) 'servis silindi'
    Write-Sonuc (-not (Test-Path (Join-Path $inst 'YBT.Client.exe')) -and -not (Test-Path (Join-Path $inst 'Agent\YBT.Agent.exe'))) 'program dosyalari silindi'
    Write-Sonuc (@(Get-ChildItem $inst -Recurse -Filter '*.dll' -ErrorAction SilentlyContinue).Count -eq 0 -and -not (Test-Path (Join-Path $inst 'kurulu-dosyalar.txt'))) 'Revizyon 66: kurulan DLL lerin hepsi silindi'
    Write-Sonuc (-not (Test-Path $lnk) -and -not (Test-Path $startMenu) -and -not (Test-Path $startup) -and @(Get-ClientLinks $cExe).Count -eq 0) 'butun kisayollar silindi (masaustu, Baslat, oturum acilisi)'
    Write-Sonuc ($null -eq (Get-ItemProperty "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\YBTClient.$svc" -ErrorAction SilentlyContinue)) 'Program Ekle / Kaldir kaydi silindi'
    Write-Sonuc ((Get-Content (Join-Path $data 'Config\agent-id.json') -Raw) -eq $idBefore -and (Test-Path (Join-Path $data 'Data\agent.db'))) 'veriler korundu (Agent ID, veritabani)'

    # ---- 8. Yeniden kurulum: ayni kimlik
    $code = Invoke-Setup @()
    $st = Get-AgentStatus
    Write-Sonuc ($code -eq 0 -and $st.agentId -eq $id1) 'kaldirip yeniden kurunca ayni Agent ID'
    $code = Invoke-Setup @('--uninstall')
    Write-Sonuc ($code -eq 0 -and $null -eq (Get-Service $svc -ErrorAction SilentlyContinue)) 'son kaldirma'
}
catch {
    Write-Sonuc $false ('test hatasi: ' + $_.Exception.Message)
    try { if (Get-Service $svc -ErrorAction SilentlyContinue) { Invoke-Setup @('--uninstall') | Out-Null } } catch { Write-Host 'temizlik: test servisi kaldirilamadi' }
}
finally {
    # Saha kurulumu ve yaris klasoru etkilenmedi mi?
    $fieldAfter = (Get-Service YBTAgent -ErrorAction SilentlyContinue)
    Write-Sonuc ((($null -eq $fieldBefore) -and ($null -eq $fieldAfter)) -or (($null -ne $fieldBefore) -and ($null -ne $fieldAfter) -and $fieldBefore.Status -eq $fieldAfter.Status)) 'saha servisi (YBTAgent) etkilenmedi'
    if ($null -ne $racesBefore) {
        $racesAfter = (Get-ChildItem 'C:\YBT' -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum)
        Write-Sonuc ($racesAfter.Count -eq $racesBefore.Count -and $racesAfter.Sum -eq $racesBefore.Sum) 'C:\YBT yaris klasoru degismedi'
    }
    if (Test-Path (Join-Path $data 'Logs')) { Copy-Item (Join-Path $data 'Logs\*') $Out -Force }
    if (-not (Get-Service $svc -ErrorAction SilentlyContinue) -and (Test-Path $base)) { [IO.Directory]::Delete($base, $true) }
    $script:lines += "SONUC: OK $($script:ok)  HATA $($script:fail)"
    [IO.File]::WriteAllLines($sonuc, $script:lines)
}
if ($script:fail -gt 0) { exit 1 } else { exit 0 }
