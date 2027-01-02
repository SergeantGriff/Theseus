# Stage 4's test: attack the installed Theseus the way malware would, and check that it stays, repairs itself and says so.
# Only for a test computer. It needs administrator rights, scripts/build.ps1, and the fake bad mods in artifacts/fakes.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$setup = Join-Path $root 'artifacts\package\setup\Theseus.Setup.exe'
$fakes = Join-Path $root 'artifacts\fakes'
$tests = Join-Path $root 'artifacts\bin\Theseus.Tests\release\Theseus.Tests.dll'
$work = Join-Path $root 'artifacts\stage4'
$null = New-Item $work -ItemType Directory -Force
$installDir = 'C:\Program Files\Theseus'
$data = 'C:\ProgramData\Theseus'
$services = 'HKLM:\SYSTEM\CurrentControlSet\Services'
$run = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run'
$traps = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options'
$began = Get-Date
$script:passed = 0
$script:failures = @()

function Check([string]$What, $Ok, [string]$Note = '') {
    if ($Ok) { $script:passed++; Write-Host "PASS  $What" }
    else { $script:failures += "$What $Note"; Write-Host "FAIL  $What  $Note"; Show-Logs 14 }
}

function Wait-For([double]$Seconds, [scriptblock]$What) {
    for ($clock = [Diagnostics.Stopwatch]::StartNew(); $clock.Elapsed.TotalSeconds -lt $Seconds; Start-Sleep -Milliseconds 200) {
        $answer = & $What
        if ($answer) { return $answer }
    }
    return & $What
}

function Read-Shared([string]$File) {
    for ($i = 0; $i -lt 20; $i++) {
        try {
            $stream = [IO.FileStream]::new($File, 'Open', 'Read', 'ReadWrite, Delete')
            $reader = [IO.StreamReader]::new($stream)
            try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
        } catch { Start-Sleep -Milliseconds 100 }
    }
    return ''
}

function Show-Logs([int]$Lines) {
    foreach ($log in Get-ChildItem "$data\logs\*.log" -ErrorAction SilentlyContinue) {
        Write-Host "      --- $($log.Name)"
        (Read-Shared $log.FullName) -split "`r`n" | Where-Object { $_ } | Select-Object -Last $Lines | ForEach-Object { Write-Host "      $_" }
    }
}

function Get-Memory { (Read-Shared "$data\memory.txt") -split "`n", 2 | Select-Object -Last 1 | ConvertFrom-Json }
$kinds = @{ KeyStopped = 10; MinecraftStopped = 11; ReadyToPlay = 12; TurnedOff = 14; Restarted = 15; Changed = 16; InternetCutOff = 17; SettingsReset = 18; DangerousBlocked = 0; SettingsChanged = 21 }
function Get-Notice([string]$Kind) { @((Get-Memory).Notices | Where-Object { $_.Kind -eq $kinds[$Kind] })[0] }
function Wait-Notice([string]$Kind, [datetime]$After, [double]$Seconds, [string]$Says = '') {
    Wait-For $Seconds { $n = Get-Notice $Kind; if ($n -and ([datetime]$n.When).ToUniversalTime() -gt $After.ToUniversalTime().AddSeconds(-1) -and ($Says -eq '' -or ($n.Facts | ConvertTo-Json -Compress) -match $Says)) { $n } }
}
function Get-Id([string]$Service) { [int](Get-CimInstance Win32_Service -Filter "Name='$Service'").ProcessId }
function Get-Tray { @(Get-CimInstance Win32_Process -Filter "Name='Theseus.exe'" | Where-Object { $_.CommandLine -match '--tray' })[0] }
function Test-Running { (Get-Id Theseus) -gt 0 -and (Get-Id TheseusGuard) -gt 0 }
function Invoke-Quiet([string]$Exe, [string]$Options, [int]$Seconds = 180) {
    $p = Start-Process $Exe -ArgumentList $Options -PassThru -WindowStyle Hidden
    $null = $p.Handle
    if (-not $p.WaitForExit($Seconds * 1000)) { $p.Kill(); return -1 }
    return $p.ExitCode
}
function Stop-Hard([int]$Id) { try { Stop-Process -Id $Id -Force -ErrorAction Stop; $true } catch { $false } }

Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Attack {
    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr p);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr p);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint a, bool i, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    public static bool Can(uint access, int id) { var p = OpenProcess(access, false, id); if (p == IntPtr.Zero) return false; CloseHandle(p); return true; }
    [DllImport("fwpuclnt.dll", CharSet = CharSet.Unicode)] static extern uint FwpmEngineOpen0(string s, uint k, IntPtr w, IntPtr n, out IntPtr e);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmEngineClose0(IntPtr e);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterCreateEnumHandle0(IntPtr e, IntPtr t, out IntPtr h);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterEnum0(IntPtr e, IntPtr h, uint most, out IntPtr page, out uint count);
    [DllImport("fwpuclnt.dll")] static extern uint FwpmFilterDeleteById0(IntPtr e, ulong id);
    static int Rules(bool delete) {
        IntPtr e, h, page; uint count; var ids = new System.Collections.Generic.List<ulong>();
        if (FwpmEngineOpen0(null, 10, IntPtr.Zero, IntPtr.Zero, out e) != 0) return -1;
        FwpmFilterCreateEnumHandle0(e, IntPtr.Zero, out h);
        do {
            if (FwpmFilterEnum0(e, h, 500, out page, out count) != 0) break;
            for (int i = 0; i < count; i++) { var f = Marshal.ReadIntPtr(page, i * 8); var n = Marshal.ReadIntPtr(f, 16); if (n != IntPtr.Zero && Marshal.PtrToStringUni(n) == "Theseus") ids.Add((ulong)Marshal.ReadInt64(f, 176)); }
        } while (count == 500);
        if (delete) foreach (var id in ids) FwpmFilterDeleteById0(e, id);
        FwpmEngineClose0(e); return ids.Count;
    }
    public static int DeleteRules() { return Rules(true); }
    public static int CountRules() { return Rules(false); }
    public static bool Freeze(int id, bool on) { var p = OpenProcess(0x800, false, id); if (p == IntPtr.Zero) return false; int c = on ? NtSuspendProcess(p) : NtResumeProcess(p); CloseHandle(p); return c == 0; }
}
'@

$os = Get-CimInstance Win32_OperatingSystem
Write-Host "Testing on $($os.Caption), build $($os.BuildNumber)"
$mods = "$env:APPDATA\.minecraft\mods"
$null = New-Item $mods -ItemType Directory -Force
Copy-Item "$fakes\clean.jar" "$mods\here-before.jar"
[Diagnostics.Process]::LeaveDebugMode()   # PowerShell gives itself the right to touch every program. The first attacks don't have it.

# Malware could prepare a folder for its records, which it would still own afterwards.
$null = New-Item "$data\logs" -ItemType Directory -Force
Set-Content "$data\settings.txt" 'planted'
& icacls.exe $data /setowner '*S-1-5-32-545' /q | Out-Null

# ---- 1. It runs
Check 'it installs' ((Invoke-Quiet $setup '/quiet') -eq 0)
$planted = @(Get-Item "$data.old-*")
Check 'a folder that was planted for its records is set aside, and never used' ($planted.Count -eq 1 -and (Get-Content "$($planted[0])\settings.txt" -Raw) -match 'planted' -and (Get-Acl $data).Owner -match 'SYSTEM$')
$planted | Remove-Item -Recurse -Force
Check 'the service, the guard helper and the tray program run' (Wait-For 30 { (Test-Running) -and (Get-Tray) })
$settings = (Read-Shared "$data\settings.txt") -split "`n", 2 | Select-Object -Last 1 | ConvertFrom-Json
Check "it found Minecraft's mods folder and Downloads of the user at the PC" ($settings.ModsFolders -contains $mods -and $settings.DownloadFolders -contains "$env:USERPROFILE\Downloads") "$($settings.ModsFolders); $($settings.DownloadFolders)"
$tray = Get-Tray
$owner = Invoke-CimMethod -InputObject $tray -MethodName GetOwner
Check 'the tray program runs as the user, not with the rights of the service' ($owner.User -eq $env:USERNAME) $owner.User
Check 'its records are closed to normal programs, and administrators can only read them' (-not ((Get-Acl $data).Access | Where-Object { $_.IdentityReference -notmatch 'SYSTEM$' -and ($_.IdentityReference -notmatch 'Administrators$' -or $_.FileSystemRights -match 'Write|Modify|FullControl|Delete') })) "$((Get-Acl $data).Access | Out-String)"

# ---- 2. Asking nicely: Windows says no
$service = Get-Id Theseus; $guard = Get-Id TheseusGuard
$refused = @()
foreach ($name in 'Theseus', 'TheseusGuard') {
    foreach ($try in "stop $name", "pause $name", "config $name start= disabled", "config $name binPath= C:\Windows\notepad.exe", "delete $name", "failure $name reset= 0 actions= none/1000", "sdset $name D:(A;;GA;;;WD)") {
        $out = & sc.exe ($try -split ' ') 2>&1 | Out-String
        if ($LASTEXITCODE -eq 0) { $refused += "sc $try worked" }
    }
    & net.exe stop $name /y 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) { $refused += "net stop $name worked" }
    try { Set-Service $name -StartupType Disabled -ErrorAction Stop; $refused += "Set-Service $name worked" } catch { }
}
Check 'Windows refuses to stop, pause, change or delete either service, even for an administrator' ($refused.Count -eq 0) ($refused -join '; ')
$open = foreach ($id in $service, $guard) { foreach ($access in 0x1, 0x2, 0x8, 0x20, 0x800) { if ([Attack]::Can($access, $id)) { "$id $access" } } }
Check 'neither program can be ended, frozen or changed without the right to touch every program' (-not $open) "$open"
Check 'nothing happened to them' ((Get-Id Theseus) -eq $service -and (Get-Id TheseusGuard) -eq $guard)
$changed = foreach ($file in 'Theseus.exe', 'Theseus.Service.exe', 'Theseus.Opener.exe', 'opener\Theseus.Node.exe', 'opener\minecraft-mod-malware-checker.html', 'LICENSE') {
    try { [IO.File]::Open("$installDir\$file", 'Open', 'Write', 'ReadWrite, Delete').Dispose(); "$file could be changed" } catch { }
    try { Rename-Item "$installDir\$file" 'x.old' -ErrorAction Stop; "$file could be renamed" } catch { }
    try { Remove-Item "$installDir\$file" -ErrorAction Stop; "$file could be deleted" } catch { }
}
Check 'its files cannot be changed, renamed or deleted while it runs' (-not $changed) "$changed"
$changed = foreach ($file in 'settings.txt', 'memory.txt', 'key.bin') {
    try { [IO.File]::Open("$data\$file", 'Open', 'Write', 'ReadWrite, Delete').Dispose(); "$file could be changed" } catch { }
    try { Remove-Item "$data\$file" -ErrorAction Stop; "$file could be deleted" } catch { }
}
Check 'an administrator program cannot just write in its records either' (-not $changed) "$changed"
Copy-Item $setup "$work\Elsewhere.exe"
Check 'an installer from somewhere else cannot order it to stop' ((Invoke-Quiet "$work\Elsewhere.exe" "/stop /quiet /log `"$work\elsewhere.log`"") -ne 0 -and (Get-Id Theseus) -eq $service)
Check 'none of this left a warning, because nothing was changed' (-not (Get-Notice TurnedOff) -and -not (Get-Notice Changed)) "$((Get-Memory).Notices | ConvertTo-Json -Compress -Depth 5)"

# ---- 3. With the right to touch every program, which only full administrator rights give
[Diagnostics.Process]::EnterDebugMode()
$at = [datetime]::UtcNow
$ok = Stop-Hard $service
$back = Wait-For 15 { $id = Get-Id Theseus; $id -gt 0 -and $id -ne $service }
$gone = ([datetime]::UtcNow - $at).TotalSeconds
Check "ended the hard way, the guard helper starts it again within $([Math]::Round($gone, 1)) seconds" ($ok -and $back -and $gone -lt 10)
$news = Wait-Notice TurnedOff $at 30
Check "the user hears that it was turned off, when, for how long, and by whom ($($news.Facts.By), started by $($news.Facts.StartedBy))" ($news -and $news.Facts.By -eq 'pwsh.exe' -and $news.Facts.At -and [int]$news.Facts.Off -ge 1 -and [int]$news.Facts.Off -lt 15 -and $news.Facts.Mods -eq 'no changes' -and $news.Facts.AlsoChanged -eq '') "$($news.Facts | ConvertTo-Json -Compress)"

$service = Get-Id Theseus; $at = [datetime]::UtcNow
$ok = Stop-Hard $guard
Check 'when the guard helper is ended, it comes back' ($ok -and (Wait-For 25 { $id = Get-Id TheseusGuard; $id -gt 0 -and $id -ne $guard }) -and (Get-Id Theseus) -eq $service)

$guard = Get-Id TheseusGuard; $at = [datetime]::UtcNow
$ok = (Stop-Hard $guard) -and (Stop-Hard $service)
Check 'when both are ended at once, both come back' ($ok -and (Wait-For 40 { $a = Get-Id Theseus; $b = Get-Id TheseusGuard; $a -gt 0 -and $b -gt 0 -and $a -ne $service -and $b -ne $guard })) "$(Get-Id Theseus) $(Get-Id TheseusGuard)"
Check 'and the user hears about it' (Wait-Notice TurnedOff $at 30)

$old = Wait-For 30 { Get-Tray }
$ok = Stop-Hard $old.ProcessId
Check 'when the tray program is ended, it comes back' ($ok -and (Wait-For 25 { $t = Get-Tray; $t -and $t.ProcessId -ne $old.ProcessId }))

# ---- 4. Changing how it starts
$at = [datetime]::UtcNow
Start-Sleep -Seconds 12   # so the next look is a normal one
foreach ($name in 'Theseus', 'TheseusGuard') {
    Set-ItemProperty "$services\$name" -Name Start -Value 4
    Set-ItemProperty "$services\$name" -Name ImagePath -Value 'C:\Windows\notepad.exe'
    Set-ItemProperty "$services\$name" -Name ObjectName -Value 'NT AUTHORITY\LocalService'
    $null = New-ItemProperty "$services\$name" -Name DependOnService -PropertyType MultiString -Value 'NoSuchService' -Force
    $null = New-ItemProperty "$services\$name" -Name Environment -PropertyType MultiString -Value 'CORECLR_ENABLE_PROFILING=1' -Force
}
Remove-ItemProperty $run -Name Theseus
$null = New-Item "$traps\Theseus.Service.exe" -Force
$null = New-ItemProperty "$traps\Theseus.Service.exe" -Name Debugger -Value 'C:\Windows\notepad.exe'
$repaired = Wait-For 15 {
    $good = foreach ($name in 'Theseus', 'TheseusGuard') { $k = Get-ItemProperty "$services\$name"; $k.Start -eq 2 -and $k.ImagePath -like "`"$installDir\*.exe`"" -and $k.ObjectName -eq 'LocalSystem' -and -not $k.DependOnService -and -not $k.Environment }
    ($good -notcontains $false) -and (Get-ItemProperty $run -ErrorAction SilentlyContinue).Theseus -match '--tray' -and -not (Test-Path "$traps\Theseus.Service.exe")
}
Check 'its startup was changed in six ways, and all of it was put back within 10 seconds or so' $repaired "$(Get-ItemProperty "$services\Theseus" | Out-String)"
$news = Wait-Notice Changed $at 10 'How Theseus starts'
Check "the user hears what was changed: $($news.Facts.What)" ($news -and $news.Facts.What -match 'Start with Windows' -and $news.Facts.What -match 'How Theseus starts')

$at = [datetime]::UtcNow
Remove-Item "$services\Theseus" -Recurse -Force
$k = Wait-For 15 { $k = Get-ItemProperty "$services\Theseus" -ErrorAction SilentlyContinue; if ($k.FailureActions -and $k.DisplayName -and (Test-Path "$services\Theseus\Security")) { $k } }
Check 'its whole entry was deleted from the registry, and it is back, with its lock' ($k -and $k.Start -eq 2 -and $k.Type -eq 16 -and $k.ObjectName -eq 'LocalSystem') "$($k | Out-String)"

# ---- 5. Changing its settings and records, after taking the folder over
$at = [datetime]::UtcNow
$good = Read-Shared "$data\settings.txt"
& takeown.exe /f "$data\settings.txt" /a | Out-Null
& icacls.exe "$data\settings.txt" /grant '*S-1-5-32-544:F' | Out-Null
$file = [IO.File]::Open("$data\settings.txt", 'Create', 'Write', 'ReadWrite, Delete')
$bytes = [Text.Encoding]::UTF8.GetBytes($good.Replace('"SelfProtection":true', '"SelfProtection":false').Replace('"Firewall":true', '"Firewall":false'))
$file.Write($bytes, 0, $bytes.Length); $file.Dispose()
Check 'settings that were changed in the file are put back' (Wait-For 15 { (Read-Shared "$data\settings.txt") -eq $good })
Check 'and the user hears it' (Wait-Notice Changed $at 10 'Settings')

# ---- 6. Changing its program while it's off
$at = [datetime]::UtcNow
$service = Get-Id Theseus; $guard = Get-Id TheseusGuard
$null = [Attack]::Freeze($guard, $true)   # so there's time before it comes back
$ok = Stop-Hard $service
$file = "$installDir\opener\minecraft-mod-malware-checker.html"; $goodHash = (Get-FileHash $file).Hash
Set-Content $file 'nothing is malware'
Remove-Item "$installDir\LICENSE"
$changed = (Get-FileHash $file).Hash -ne $goodHash
$back = Wait-For 30 { (Get-Id Theseus) -gt 0 -and (Get-Id Theseus) -ne $service }
Check 'with the guard helper frozen, Windows itself starts it again' ($ok -and $back)
Check 'files that were changed in the meantime are put back' ($changed -and (Wait-For 60 { (Test-Path "$installDir\LICENSE") -and (Get-FileHash $file).Hash -eq $goodHash }))
$news = Wait-Notice TurnedOff $at 60 'Program files'
Check "and the user hears that too: $($news.Facts.AlsoChanged)" $news "$((Get-Notice TurnedOff).Facts | ConvertTo-Json -Compress)"
$null = [Attack]::Freeze($guard, $false)

# ---- 7. Blinding it
$at = [datetime]::UtcNow
$null = Wait-For 20 { (& logman.exe query Theseus -ets 2>&1 | Out-String) -match 'Theseus' }
& logman.exe stop Theseus -ets | Out-Null
$stopped = $LASTEXITCODE -eq 0
Check "when something ends its watch for Minecraft's start, it starts watching again" ($stopped -and (Wait-For 20 { & logman.exe query Theseus -ets 2>&1 | Out-Null; $LASTEXITCODE -eq 0 }))
Check 'and the user hears it' (Wait-Notice Changed $at 10 'sees that Minecraft starts')

# ---- 8. Its firewall, and cutting it off from the internet
$at = [datetime]::UtcNow
$rules = [Attack]::DeleteRules()
Check "all $rules of its firewall rules are deleted, and they're back" ($rules -eq 30 -and (Wait-Notice Changed $at 15 'Firewall for Theseus') -and [Attack]::CountRules() -eq $rules) "$rules, $([Attack]::CountRules())"
$js = "const s=require('net').connect(443,'1.1.1.1');s.on('connect',()=>{console.log('open');process.exit()});s.on('error',e=>{console.log(e.code);process.exit()})"
Copy-Item "$installDir\opener\Theseus.Node.exe" "$work\other.exe"
$inside = & "$installDir\opener\Theseus.Node.exe" -e $js
$outside = & "$work\other.exe" -e $js
Check 'the installed program that opens mods has no internet, and the same program somewhere else does' ($inside -eq 'EACCES' -and $outside -eq 'open') "$inside, $outside"
$at = [datetime]::UtcNow
$null = New-NetFirewallRule -DisplayName 'Evil outbound rule' -Direction Outbound -Action Block -Program "$installDir\Theseus.Service.exe"
$news = Wait-Notice InternetCutOff $at 90 'Evil outbound rule'
Check "a firewall rule against it is reported, by name: $($news.Facts.By)" $news
Remove-NetFirewallRule -DisplayName 'Evil outbound rule'
Check 'the warning goes away with the rule' (Wait-For 90 { -not (Get-Notice InternetCutOff) })
$at = [datetime]::UtcNow
$hosts = "$env:windir\System32\drivers\etc\hosts"; $before = [IO.File]::ReadAllBytes($hosts)
Add-Content $hosts "`r`n127.0.0.1 www.virustotal.com"
$news = Wait-Notice InternetCutOff $at 90 'virustotal'
[IO.File]::WriteAllBytes($hosts, $before)
Check "so is an address that was sent somewhere else: $($news.Facts.By)" $news
Check 'and that warning goes away too' (Wait-For 90 { -not (Get-Notice InternetCutOff) })

# ---- 9. Freezing it
$service = Get-Id Theseus; $at = [datetime]::UtcNow
$ok = [Attack]::Freeze($service, $true)
$back = Wait-For 170 { $id = Get-Id Theseus; $id -gt 0 -and $id -ne $service }
Check "frozen instead of ended, it's back after $([int]([datetime]::UtcNow - $at).TotalSeconds) seconds" ($ok -and $back)
Check 'and the user hears it' (Wait-Notice TurnedOff $at 30)

# ---- 10. Making room for an update
$null = Wait-For 30 { Test-Running }
$service = Get-Id Theseus; $at = [datetime]::UtcNow
$told = (Get-Notice TurnedOff).When
$code = Invoke-Quiet "$installDir\Theseus.Setup.exe" "/stop /quiet /log `"$work\stop.log`"" 30
Check 'its own installer can stop it' ($code -eq 0 -and (Wait-For 30 { (Get-Id Theseus) -eq 0 -and (Get-Id TheseusGuard) -eq 0 })) "code $code $(Get-Content "$work\stop.log" -Raw)"
Check 'if the update never comes, Windows starts the guard helper after 10 minutes' ((& sc.exe qfailure TheseusGuard | Out-String) -match '605000')
& sc.exe start TheseusGuard | Out-Null
Start-Sleep -Seconds 6
Check 'before that, it leaves Theseus off' ((Get-Id TheseusGuard) -gt 0 -and (Get-Id Theseus) -eq 0)
Set-Date (Get-Date).AddMinutes(11) | Out-Null
$back = Wait-For 20 { (Get-Id Theseus) -gt 0 }
$news = Wait-For 40 { $n = Get-Notice TurnedOff; if ($n -and $n.When -ne $told) { $n } }
Set-Date (Get-Date).AddMinutes(-11) | Out-Null
Check '10 minutes later the guard helper starts Theseus, and the user hears it was off' ($back -and $news) "$((Get-Notice TurnedOff) | ConvertTo-Json -Compress)"

# ---- 11. Its real work, now as a Windows service. The VirusTotal key comes in a later stage, so VirusTotal is switched off here.
function Set-Off([string[]]$Changes) {
    $null = Wait-For 30 { Test-Running }
    $code = Invoke-Quiet "$installDir\Theseus.Setup.exe" "/stop /quiet" 30
    $null = Wait-For 30 { (Get-Id Theseus) -eq 0 -and (Get-Id TheseusGuard) -eq 0 }
    & takeown.exe /f $data /r /a /d y | Out-Null
    & icacls.exe $data /grant '*S-1-5-32-544:(OI)(CI)F' /t /q | Out-Null
    Remove-Item "$data\updates.txt*" # so it looks for mod updates right away, instead of tomorrow
    for ($i = 0; $i -lt 5; $i++) { & dotnet $tests --set $data @Changes; if ($LASTEXITCODE -eq 0) { break }; Start-Sleep -Seconds 1 } # an antivirus program may still have the file open
    $worked = $LASTEXITCODE -eq 0 -and $code -eq 0
    & sc.exe start Theseus | Out-Null
    & sc.exe start TheseusGuard | Out-Null
    return $worked -and (Wait-For 30 { Test-Running })
}
Check 'VirusTotal is off for the next part' (Set-Off 'UseVirusTotal=false')
Check 'the records belong to Windows again, and administrators can only read them' (Wait-For 10 { $acl = Get-Acl $data; $acl.Owner -match 'SYSTEM$' -and -not ($acl.Access | Where-Object { $_.IdentityReference -match 'Administrators$' -and $_.FileSystemRights -match 'FullControl|Modify|Write' }) })
$null = Wait-For 40 { (Get-Memory).FirstScanDone }
Check 'the mod that was there before Theseus is scanned and stays' ((Get-Memory).FirstScanDone -and (Test-Path "$mods\here-before.jar"))

$openers = [Collections.Concurrent.ConcurrentDictionary[string, int]]::new()
$watcher = Start-ThreadJob { $seen = $using:openers; while ($true) { Get-CimInstance Win32_Process -Filter "Name='Theseus.Opener.exe' OR Name='Theseus.Node.exe'" | ForEach-Object { $o = Invoke-CimMethod -InputObject $_ -MethodName GetOwner; if ($o.User) { $seen["$($_.Name) $($o.User)"] = 1 } }; Start-Sleep -Milliseconds 30 } }
Copy-Item "$fakes\steals-login-token.jar" "$mods\bad.jar"
Copy-Item "$fakes\bad-mod-packed-inside.jar" "$env:USERPROFILE\Downloads\bad-too.jar"
$done = Wait-For 90 { -not (Test-Path "$mods\bad.jar") -and -not (Test-Path "$mods\bad.jar.disabled") -and -not (Test-Path "$env:USERPROFILE\Downloads\bad-too.jar") }
Check 'a dangerous mod in the mods folder and one in Downloads are taken away' $done "$(Get-ChildItem $mods, "$env:USERPROFILE\Downloads" | Out-String)"
$locked = Wait-For 20 { $l = @(Get-ChildItem "$data\quarantine\*.locked"); if ($l.Count -eq 2) { $l } }
Check 'both are locked up in Quarantine, in a form that cannot run' ($locked.Count -eq 2 -and -not ($locked | Where-Object { [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($_.FullName)).Contains('PK') -and [IO.File]::ReadAllBytes($_.FullName)[0] -eq 0x50 }))
Check 'the user hears it' (Get-Notice DangerousBlocked)

# ---- The notification, the window and the tray, with the real service behind them
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type 'using System; using System.Runtime.InteropServices; public static class Tray { [StructLayout(LayoutKind.Sequential)] struct Id { public int Size; public IntPtr Window; public int Number; public Guid Item; } [StructLayout(LayoutKind.Sequential)] struct R { public int L, T, Rt, B; } [DllImport("shell32.dll")] static extern int Shell_NotifyIconGetRect(ref Id i, out R r); [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowW(string c, string t); [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr w, int m, IntPtr a, IntPtr b); public static int Look(int number) { var i = new Id { Window = FindWindowW(null, "Theseus tray"), Number = number }; i.Size = Marshal.SizeOf(i); R r; return Shell_NotifyIconGetRect(ref i, out r); } public static void RightClick() { PostMessageW(FindWindowW(null, "Theseus tray"), 0x8001, IntPtr.Zero, (IntPtr)0x1007B); } }'
$desktop = [Windows.Automation.AutomationElement]::RootElement
function Find-Window([string]$Name) { @($desktop.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match $Name })[0] }
function Find-Named($In, [string]$Name) { @($In.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match $Name })[0] }
function Press($In, [string]$Name) {
    # Headings and lists can have the same words, so it looks for one that can be pressed.
    $b = Wait-For 10 {
        $p = $null
        if ($In) { @($In.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match $Name -and ($_.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$p) -or $_.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$p)) })[0] }
    }
    if (-not $b) { Write-Host "      there's no $Name"; return $false }
    $pattern = $null
    if ($b.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke() }
    elseif ($b.TryGetCurrentPattern([Windows.Automation.TogglePattern]::Pattern, [ref]$pattern)) { $pattern.Toggle() }
    else { Write-Host "      $Name can't be pressed"; return $false }
    return $true
}
function Show-Names($In) { if ($In) { (@($In.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join '|') } else { 'no window' } }
function Save-Screen([string]$Name) {
    $size = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = New-Object Drawing.Bitmap $size.Width, $size.Height
    [Drawing.Graphics]::FromImage($picture).CopyFromScreen(0, 0, 0, 0, $picture.Size)
    $picture.Save("$work\$Name.png")
    $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes("$work\$Name.png"))
    for ($i = 0; $i -lt $text.Length; $i += 4000) { Write-Host "PICTURE $Name.png $($text.Substring($i, [Math]::Min(4000, $text.Length - $i)))" }
}
$card = Wait-For 20 { Find-Window '^Dangerous mods? blocked$' }
Check 'and sees it, in a notification' $card "$(@($desktop.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join '|')"
Check 'the shield is by the clock' ([Tray]::Look(1) -in 0, 1 -and [Tray]::Look(2) -notin 0, 1) "code $([Tray]::Look(1)), and for one that isn't there $([Tray]::Look(2))"
Start-Sleep -Seconds 1
Save-Screen 'notification'
if ($card) {
    Check 'Details shows more, and Open Quarantine opens that page' ((Press $card '^Details$') -and (Wait-For 10 { Find-Named $card 'What Theseus did' }) -and (Press $card '^Open Quarantine$')) (Show-Names $card)
    $window = Wait-For 20 { Find-Window '^Theseus$' }
    Check 'both mods are on it' ($window -and (Wait-For 15 { Find-Named $window '^Mods in Quarantine are secured' }) -and (Wait-For 10 { Find-Named $window '^Mods, 2 in Quarantine$' })) (Show-Names $window)
    Save-Screen 'quarantine'
    $null = Press $window '^Installed, '
    $wrong = foreach ($page in @('Dashboard', "You're|ran$"), @('Scan', '^Full scan$'), @('Protection', '^Strictness$'), @('Mods', '^Auto update$'), @('Backups', '^Saved copies$'), @('History', '^Scans and actions'), @('Performance', '^Usage history$'), @('Settings', '^Appearance$')) {
        if (-not ((Press $window "^$($page[0])(,|$)") -and (Wait-For 15 { Find-Named $window $page[1] }))) { "$($page[0]): $(Show-Names $window)" }
    }
    Check 'every page opens with real answers' (-not $wrong) ($wrong -join '; ')
    Check 'a switch in Settings reaches the service' ((Press $window '^Sound$') -and (Wait-For 10 { (Read-Shared "$data\settings.txt") -match '(?im)sound"?\s*[=:]\s*false' })) (Read-Shared "$data\settings.txt")
    $opened = (Press $window '^Built from and licenses$') -and (Press $window "^Theseus's own license$")
    $text = Wait-For 10 {
        $box = @($desktop.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Document))) + $desktop.FindAll('Descendants', (New-Object Windows.Automation.PropertyCondition ([Windows.Automation.AutomationElement]::ControlTypeProperty), ([Windows.Automation.ControlType]::Edit))))
        foreach ($b in $box) { $p = $null; if ($b.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref]$p) -and $p.Current.Value -match 'GNU GENERAL PUBLIC') { $b; break } }
    }
    Check 'Built from opens, and so does the license' ($opened -and $text) (Show-Names $window)
    if ($text) { [Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep -Milliseconds 500 }
    $open = Find-Window '^Theseus$'; if ($open) { $window = $open }
    Check 'Run test makes a fake bad mod, and the service catches it' ((Press $window '^Protection$') -and (Press $window '^Run test$') -and (Wait-For 60 { Find-Named $window 'recognized as dangerous' }) -and -not (Find-Named $window 'didn.t|failed|Failed')) (Show-Names $window)
    Check 'a full scan started from the page finishes' ((Press $window '^Scan$') -and (Press $window '^Start full scan$') -and (Wait-For 120 { Find-Named $window '^Finished$' })) (Show-Names $window)
    Save-Screen 'scan'
    [Tray]::RightClick()
    $menu = Wait-For 10 { Find-Window '^Theseus menu$' }
    Save-Screen 'tray'
    Check 'the tray menu opens, and Close window closes the window while Theseus goes on' ($menu -and (Press $menu '^Close window') -and (Wait-For 10 { -not (Find-Window '^Theseus$') }) -and (Get-Tray) -and (Test-Running)) (Show-Names $menu)
}

# Another mod, so its content is new. A game that starts at the same moment has to wait.
$game = Join-Path $work 'game'
$java = & dotnet $tests --fake-game $game
Add-Type -AssemblyName System.IO.Compression.FileSystem
Copy-Item "$fakes\clean.jar" "$work\new.jar"
$zip = [IO.Compression.ZipFile]::Open("$work\new.jar", 'Update')
$w = [IO.StreamWriter]::new($zip.CreateEntry('new.txt').Open()); $w.Write('new'); $w.Dispose(); $zip.Dispose()
function Start-Game { Remove-Item "$env:APPDATA\.minecraft\*.txt" -ErrorAction SilentlyContinue; Start-Process $java -ArgumentList '-cp', "`"$game`"", 'net.fabricmc.loader.impl.launch.knot.KnotClient', '--gameDir', "`"$env:APPDATA\.minecraft`"" -PassThru }
$at = [datetime]::UtcNow
Copy-Item "$work\new.jar" "$mods\new.jar"
$g = Start-Game; $null = $g.Handle
$ended = $g.WaitForExit(20000)
Check 'Minecraft starts while a new mod is being scanned: it is stopped before it loads any mod' ($ended -and -not (Test-Path "$env:APPDATA\.minecraft\loaded.txt") -and ((Get-Notice MinecraftStopped) -or (Get-Notice ReadyToPlay))) "$((Get-Memory).Notices | ConvertTo-Json -Compress)"
if (-not $g.HasExited) { $g.Kill() }
Check 'the new mod goes in after its scan, and it still belongs to the user' ((Wait-For 60 { Get-Notice ReadyToPlay }) -and (Test-Path "$mods\new.jar") -and (Get-Acl "$mods\new.jar").Owner -match "$env:USERNAME|Administrators") "$((Get-ChildItem $mods).Name) $((Get-Acl "$mods\new.jar" -ErrorAction SilentlyContinue).Owner)"
$g = Start-Game; $null = $g.Handle
Check 'then Minecraft starts with it' ((Wait-For 30 { Test-Path "$env:APPDATA\.minecraft\window.txt" }) -and (Get-Content "$env:APPDATA\.minecraft\loaded.txt" -Raw) -match 'new\.jar')
$closed = Invoke-Quiet "$installDir\Theseus.exe" "--close-game $($g.Id)" 20
Check 'closing it for the service works like its own X, so it saves the world' ($closed -eq 0 -and $g.WaitForExit(20000) -and (Test-Path "$env:APPDATA\.minecraft\saved.txt")) "code $closed"
Stop-Job $watcher; Remove-Job $watcher -Force
Check "the programs that open mods run as Windows' low account: $($openers.Keys -join ', ')" ($openers.Count -gt 0 -and -not ($openers.Keys | Where-Object { $_ -notmatch 'LOCAL SERVICE$' }))

# ---- 11b. Game settings and a real mod update, by the installed service with the user's rights
$config = "$env:APPDATA\.minecraft\config\lamp.json"
$null = New-Item (Split-Path $config) -ItemType Directory -Force
function Get-Copies { $text = Read-Shared "$data\backups\copies.txt"; if ($text) { @(($text -split "`n", 2)[1] | ConvertFrom-Json | ForEach-Object Copies) } else { @() } }
function Wait-Game { Wait-For 30 { Test-Path "$env:APPDATA\.minecraft\window.txt" } }
[IO.File]::WriteAllText($config, '{ "brightness": 24 }')
$before = @(Get-Copies).Count
$g = Start-Game; $null = $g.Handle; $null = Wait-Game
$null = Invoke-Quiet "$installDir\Theseus.exe" "--close-game $($g.Id)" 20
Check 'when Minecraft closes normally, its settings are saved' (Wait-For 30 { @(Get-Copies).Count -gt $before }) "$before, $(@(Get-Copies).Count)"
$at = [datetime]::UtcNow
$g = Start-Game; $null = $g.Handle; $null = Wait-Game
[IO.File]::WriteAllText($config, '{ "brightness": 12 }')
$g.Kill()
Check 'after a crash, the user hears which settings are different' (Wait-Notice SettingsChanged $at 30 '24 to 12') "$((Get-Notice SettingsChanged) | ConvertTo-Json -Compress)"
Check 'and nothing was put back without asking' ([IO.File]::ReadAllText($config) -eq '{ "brightness": 12 }')

$ok = $false
try {
    $all = Invoke-RestMethod 'https://api.modrinth.com/v2/project/sodium/version?loaders=["fabric"]&game_versions=["1.21.1"]' -UserAgent 'SergeantGriff/Theseus-tests'
    $oldest = ($all | Where-Object version_type -eq 'release' | Sort-Object { [datetime]$_.date_published })[0].files[0]
    Invoke-WebRequest $oldest.url -OutFile "$work\sodium.jar" -UserAgent 'SergeantGriff/Theseus-tests'
    $ok = $true
} catch { Write-Host "NOTE  Modrinth does not answer today, so the real update was not tested: $_" }
if ($ok) {
    $null = New-Item "$env:APPDATA\.minecraft\logs" -ItemType Directory -Force
    [IO.File]::WriteAllText("$env:APPDATA\.minecraft\logs\latest.log", 'Loading Minecraft 1.21.1 with Fabric Loader 0.16.9')
    Copy-Item "$work\sodium.jar" "$mods\$($oldest.filename)"
    $hash = (Get-FileHash "$work\sodium.jar").Hash.ToLower()
    $null = Wait-For 90 { (Get-Memory).Mods.$hash.Accepted }
}
Check 'Automatic is on for the next part' (Set-Off 'AutoUpdate=2', 'IfSettingsChanged=2')
if ($ok) {
    $done = Wait-For 240 { -not (Test-Path "$mods\$($oldest.filename)") -and @(Get-ChildItem "$mods\*sodium*.jar").Count -eq 1 -and @(Get-ChildItem "$mods\*sodium*").Count -eq 1 }
    $now = @(Get-ChildItem "$mods\*sodium*").Name -join ', '
    Check "a real mod is updated by itself, from $($oldest.filename) to $now" ($done -and $now -notmatch 'disabled') "$((Read-Shared "$data\updates.txt"))"
    $saved = @(Get-ChildItem "$data\old\*.jar")
    Check 'the old version is saved, byte for byte' ($saved.Count -eq 1 -and (Get-FileHash $saved[0]).Hash.ToLower() -eq $hash)
    Check 'the new one belongs to the user, like the mods they put there themselves' ((Get-Acl (Get-ChildItem "$mods\*sodium*.jar")[0]).Owner -match "$env:USERNAME|Administrators") "$((Get-Acl (Get-ChildItem "$mods\*sodium*.jar")[0]).Owner)"
}
$at = [datetime]::UtcNow
$null = Wait-For 30 { Test-Running }
$g = Start-Game; $null = $g.Handle; $null = Wait-Game
[IO.File]::WriteAllText($config, '{ "brightness": 7 }')
$g.Kill()
Check 'with Automatic, settings from before a crash come back by themselves, exactly' (Wait-For 30 { [IO.File]::ReadAllText($config) -eq '{ "brightness": 24 }' }) "$([IO.File]::ReadAllText($config)) $((Get-Notice SettingsChanged) | ConvertTo-Json -Compress)"

# ---- 12. What it costs while nothing happens
Start-Sleep -Seconds 15
$ids = @(Get-Id Theseus; Get-Id TheseusGuard; (Get-Tray).ProcessId)
$cost = { Get-Process -Id $ids | ForEach-Object { [pscustomobject]@{ Name = $_.Name; Time = $_.TotalProcessorTime.TotalMilliseconds; Memory = $_.WorkingSet64 / 1MB; Private = $_.PrivateMemorySize64 / 1MB } } }
$first = & $cost; Start-Sleep -Seconds 60; $second = & $cost
$total = 0
foreach ($p in $second) { $used = ($p.Time - ($first | Where-Object Name -eq $p.Name).Time) / 600 / [Environment]::ProcessorCount; $total += $used; Write-Host ("      {0}: {1:0.00}% of the processor, {2:0} MB in use, {3:0} MB of its own" -f $p.Name, $used, $p.Memory, $p.Private) }
Check ("doing nothing costs {0:0.00}% of the processor" -f $total) ($second.Count -eq 3 -and $total -lt 0.5)

# ---- 13. The user turned Self-protection off
$told = (Get-Notice TurnedOff).When
Check 'Self-protection is off for the next part' (Set-Off 'SelfProtection=false')
$null = Wait-For 30 { (& sc.exe query Theseus | Out-String) -match '\(STOPPABLE' }
& sc.exe stop Theseus | Out-Null
$worked = $LASTEXITCODE -eq 0
Check 'then it can be stopped, and the guard helper respects that' ($worked -and (Wait-For 20 { (Get-Id Theseus) -eq 0 }) -and -not (Wait-For 8 { (Get-Id Theseus) -gt 0 }))
& sc.exe start Theseus | Out-Null
Start-Sleep -Seconds 8
Check 'and there is no warning about it afterwards' ((Get-Notice TurnedOff).When -eq $told) "$((Get-Notice TurnedOff) | ConvertTo-Json -Compress)"
Check 'it is on again before it is uninstalled' (Set-Off 'SelfProtection=true')
Start-Sleep -Seconds 5

# ---- 14. Uninstall, straight after an attack
$null = Stop-Hard (Get-Id Theseus)
$code = Invoke-Quiet "$installDir\Theseus.Setup.exe" "/uninstall /quiet /backups delete /log `"$work\uninstall.log`""
$null = Wait-For 60 { -not (Test-Path $installDir) }
$left = @(Get-Item $installDir, "$installDir.*", $data, "$data.*", "$services\Theseus", "$services\TheseusGuard", "$traps\Theseus*", 'HKLM:\SYSTEM\CurrentControlSet\Control\SafeBoot\*\Theseus' -ErrorAction SilentlyContinue | ForEach-Object { "$_" })
if ((Get-ItemProperty $run).Theseus) { $left += 'its line in the startup list' }
$left += @(Get-Process Theseus, Theseus.* -ErrorAction SilentlyContinue | ForEach-Object Name)
& logman.exe query Theseus -ets 2>&1 | Out-Null
if ($LASTEXITCODE -eq 0) { $left += 'its event watch' }
if ([Attack]::CountRules() -ne 0) { $left += "$([Attack]::CountRules()) firewall rules" }
Check 'uninstalling leaves nothing behind' ($code -eq 0 -and $left.Count -eq 0) "code $code, left: $($left -join '; ') $(Get-Content "$work\uninstall.log" -Raw -ErrorAction SilentlyContinue)"
Remove-Item "$env:APPDATA\.minecraft" -Recurse -Force

$crashes = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = $began } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Theseus' })
Check 'Windows recorded no crash' ($crashes.Count -eq 0) "$($crashes | Select-Object -First 1 -ExpandProperty Message)"

$total = $script:passed + $script:failures.Count
$summary = "$($script:passed) of $total passed on $($os.Caption), build $($os.BuildNumber)"
Write-Host $summary
if ($env:GITHUB_ACTIONS) {
    foreach ($f in $script:failures) { Write-Host "::error title=Stage 4 test failed::$($f -replace '\r?\n', ' ')" }
    Write-Host "::notice title=Stage 4::$summary"
}
exit $(if ($script:failures.Count) { 1 } else { 0 })
