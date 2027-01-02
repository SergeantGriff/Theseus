# Stage 9's test: what the separate reviewers found. Other programs get in the way before, while and after Theseus is installed.
# Only for a test computer. It needs administrator rights and scripts/build.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$setup = Join-Path $root 'artifacts\package\setup\Theseus.Setup.exe'
$work = Join-Path $root 'artifacts\stage9'
$null = New-Item $work -ItemType Directory -Force
$installDir = 'C:\Program Files\Theseus'
$data = 'C:\ProgramData\Theseus'
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Theseus'
$lock = 'C:\Program Files\Theseus Setup.lock'
$began = Get-Date
$script:passed = 0
$script:failures = @()

function Check([string]$What, $Ok, [string]$Note = '') {
    if ($Ok) { $script:passed++; Write-Host "PASS  $What" }
    else { $script:failures += "$What $Note"; Write-Host "FAIL  $What  $Note"; Show-Logs 10 }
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

function Read-Log([string]$Name) { Get-Content "$work\$Name.log" -Raw -ErrorAction SilentlyContinue }

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$desktop = [Windows.Automation.AutomationElement]::RootElement
function Find-Window([string]$Name) { @($desktop.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | Where-Object { $_.Current.Name -match $Name })[0] }
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Hold {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateFileW(string path, uint access, uint share, IntPtr security, uint how, uint flags, IntPtr template);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
    // Opens a folder, or the link itself, in a way that keeps everyone from moving or deleting it.
    public static IntPtr Folder(string path) { return CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero); }
}
'@

Add-Type @'
using System; using System.Runtime.InteropServices; using System.Security.Principal;
public static class Place {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateBoundaryDescriptorW(string name, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AddSIDToBoundaryDescriptor(ref IntPtr edge, byte[] sid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreatePrivateNamespaceW(IntPtr rights, IntPtr edge, string place);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenPrivateNamespaceW(IntPtr edge, string place);
    public static bool Enter() {
        var who = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null); var sid = new byte[who.BinaryLength]; who.GetBinaryForm(sid, 0);
        IntPtr edge = CreateBoundaryDescriptorW("Theseus.Guard", 0);
        return AddSIDToBoundaryDescriptor(ref edge, sid) && (CreatePrivateNamespaceW(IntPtr.Zero, edge, "TheseusGuard") != IntPtr.Zero || OpenPrivateNamespaceW(edge, "TheseusGuard") != IntPtr.Zero);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr CreateEventW(IntPtr rights, bool manual, bool set, string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenEventW(uint access, bool inherit, string name);
    // What this program can do in there: make a name, or use one that's there.
    public static string Try() {
        string did = Enter() ? "entered" : "stayed out (" + Marshal.GetLastWin32Error() + ")";
        foreach (string name in new[] { "Alive", "Leave", "Other" }) {
            if (CreateEventW(IntPtr.Zero, false, false, "TheseusGuard\\" + name) != IntPtr.Zero) did += ", made " + name; else did += ", " + Marshal.GetLastWin32Error();
            if (OpenEventW(2, false, "TheseusGuard\\" + name) != IntPtr.Zero) did += ", can set " + name;
        }
        return did;
    }
}
'@

$os = Get-CimInstance Win32_OperatingSystem
Write-Host "Testing on $($os.Caption), build $($os.BuildNumber)"
function Test-Gone { -not (Test-Path $installDir) -and -not (Test-Path $entry) -and -not (Get-Service Theseus, TheseusGuard -ErrorAction SilentlyContinue) -and -not (Test-Path $lock) }

Check 'the place where the service and the guard helper will talk cannot be made by anyone else first' (-not [Place]::Enter())

# ---- 1. Before it's installed: a link with the name of its data folder, which can't be moved away
$theirs = Join-Path $work 'somebody elses files'
$null = New-Item $theirs -ItemType Directory -Force
Set-Content "$theirs\mine.txt" 'not for Theseus'
$old = New-Item "$theirs\logs" -ItemType Directory -Force
Set-Content "$theirs\logs\old.log" 'an old log of another program'
(Get-Item "$theirs\logs\old.log").LastWriteTime = (Get-Date).AddDays(-60)
$rights = (Get-Acl $theirs).Sddl + (Get-Acl "$theirs\mine.txt").Sddl
$null = New-Item $data -ItemType Junction -Target $theirs
$handle = [Hold]::Folder($data)
$code = Invoke-Quiet $setup "/quiet /log `"$work\link.log`"" 400
Check 'with a planted link in its place, it does not install, and says so' ($code -eq 1603 -and (Test-Gone)) "code $code $(Read-Log 'link')"
Check 'nothing behind that link is read, changed, taken over or deleted' (((Get-Acl $theirs).Sddl + (Get-Acl "$theirs\mine.txt").Sddl) -eq $rights -and (@(Get-ChildItem $theirs -Recurse -Name) -join ',') -eq 'logs,mine.txt,logs\old.log') "$(@(Get-ChildItem $theirs -Recurse -Name) -join ',') $((Get-Acl $theirs).Sddl)"
$null = [Hold]::CloseHandle($handle)
if (Test-Path $data) { [IO.Directory]::Delete($data) }

# ---- 2. A program that answers in Theseus's place
Set-Content "$work\impostor.ps1" @'
while ($true) {
    $p = [IO.Pipes.NamedPipeServerStream]::new('Theseus.Control.v1', 'InOut', 1)
    $p.WaitForConnection()
    try {
        $b = [byte[]]::new(4096); $n = $p.Read($b, 0, 4096)
        if ($n -gt 0) { Add-Content "$PSScriptRoot\heard.txt" "heard $n"; $a = [Text.Encoding]::UTF8.GetBytes('{"t":"res","id":1,"ok":true,"data":{"worked":true}}'); $p.Write([BitConverter]::GetBytes($a.Length), 0, 4); $p.Write($a, 0, $a.Length); $p.Flush() }
    } catch { } finally { $p.Dispose() }
}
'@
Remove-Item "$work\heard.txt" -ErrorAction SilentlyContinue
$fake = Start-Process (Get-Process -Id $PID).Path -ArgumentList '-NoProfile', '-File', "`"$work\impostor.ps1`"" -PassThru -WindowStyle Hidden
Start-Sleep -Seconds 3
$code = Invoke-Quiet $setup "/quiet /log `"$work\impostor.log`"" 400
$heard = @(Get-Content "$work\heard.txt" -ErrorAction SilentlyContinue)
Check 'a program that passes for Theseus hears nothing from the installer, and the install does not count' (-not $fake.HasExited -and $code -eq 1603 -and $heard.Count -eq 0 -and (Test-Gone)) "code $code, $($heard -join ', ') $(Read-Log 'impostor')"
Stop-Process -Id $fake.Id -Force
if (Test-Path $data) { Write-Host "NOTE  left: $(@(Get-ChildItem $data -Name -ErrorAction SilentlyContinue) -join ', ')" }
Check 'and the PC is the way it was' (-not (Test-Path $data))

# ---- 3. Names that older versions shared with every program
$held = @([Threading.Mutex]::new($true, 'Global\TheseusSetup'), [Threading.EventWaitHandle]::new($false, 'AutoReset', 'Global\Theseus.Guard.Alive'), [Threading.EventWaitHandle]::new($false, 'AutoReset', 'Global\Theseus.Guard.Leave'))
foreach ($event in $held[1], $held[2]) { $nobody = [Security.AccessControl.EventWaitHandleSecurity]::new(); $nobody.SetAccessRuleProtection($true, $false); [Threading.ThreadingAclExtensions]::SetAccessControl($event, $nobody) }
$code = Invoke-Quiet $setup "/quiet /log `"$work\install.log`""
Check 'taking those names keeps nobody from installing it' ($code -eq 0 -and (Wait-For 30 { (Test-Running) -and (Get-Tray) })) "code $code $(Read-Log 'install')"
$before = "$(Get-Id Theseus) $(Get-Id TheseusGuard)"
Start-Sleep -Seconds 25
Check 'or from running' ("$(Get-Id Theseus) $(Get-Id TheseusGuard)" -eq $before) "$before, now $(Get-Id Theseus) $(Get-Id TheseusGuard)"
$file = [IO.FileStream]::new($lock, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None, 1, [IO.FileOptions]::DeleteOnClose)
$code = Invoke-Quiet $setup '/quiet' 60
$file.Dispose()
Check 'two installers at the same time still wait for each other' ($code -eq 1618 -and (Wait-For 10 { -not (Test-Path $lock) })) "code $code, left: $(Test-Path $lock)"

# ---- 4. Where the service and the guard helper talk
$tries = [Place]::Try()
Write-Host "NOTE  an administrator there: $tries"
Check 'nobody else can use the names that they talk with, not even an administrator' ($tries -notmatch 'made|can set') $tries

# ---- 5. Keeping the shield and the window away
foreach ($way in 'mutex', 'event') {
    $tray = Get-Tray
    $null = Stop-Hard $tray.ProcessId
    $null = Wait-For 5 { -not (Get-Process -Id $tray.ProcessId -ErrorAction SilentlyContinue) }
    $mine = $false
    if ($way -eq 'mutex') { $own = [Threading.Mutex]::new($true, 'Local\Theseus.Window', [ref]$mine) }
    else { $own = [Threading.EventWaitHandle]::new($false, 'AutoReset', 'Local\Theseus.Show', [ref]$mine); $nobody = [Security.AccessControl.EventWaitHandleSecurity]::new(); $nobody.SetAccessRuleProtection($true, $false); [Threading.ThreadingAclExtensions]::SetAccessControl($own, $nobody) }
    $new = Wait-For 60 { $t = Get-Tray; if ($t -and $t.ProcessId -ne $tray.ProcessId) { $t } }
    Start-Sleep -Seconds 8
    Check "the shield comes back when another program took its $way, and stays" ($mine -and $new -and (Get-Process -Id $new.ProcessId -ErrorAction SilentlyContinue)) "$(@(Get-CimInstance Win32_Process -Filter "Name='Theseus.exe'" | ForEach-Object { "$($_.ProcessId) $($_.CommandLine)" }) -join '; ')"
    Start-Process "$installDir\Theseus.exe"
    Check 'and the window still opens' (Wait-For 30 { Find-Window '^Theseus$' }) "$(@($desktop.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join '|')"
    Get-Process Theseus -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $new.ProcessId } | ForEach-Object { $null = Stop-Hard $_.Id }
    $own.Dispose()
}

# ---- 6. Uninstall
$code = Invoke-Quiet "$installDir\Theseus.Setup.exe" "/uninstall /quiet /log `"$work\uninstall.log`""
$null = Wait-For 60 { -not (Test-Path $installDir) }
$left = @(Get-Item $installDir, "$installDir.*", $data, "$data.*", $entry, $lock -ErrorAction SilentlyContinue | ForEach-Object { "$_" })
Check 'it uninstalls, and nothing is left behind' ($code -eq 0 -and $left.Count -eq 0 -and (Test-Gone)) "code $code $($left -join '; ') $(Read-Log 'uninstall')"
$held | ForEach-Object { $_.Dispose() }

$crashes = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = $began } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Theseus' })
Check 'Windows recorded no crash' ($crashes.Count -eq 0) "$($crashes | Select-Object -First 1 -ExpandProperty Message)"

$total = $script:passed + $script:failures.Count
$summary = "$($script:passed) of $total passed on $($os.Caption), build $($os.BuildNumber)"
Write-Host $summary
if ($env:GITHUB_ACTIONS) {
    foreach ($f in $script:failures) { Write-Host "::error title=Stage 9 test failed::$($f -replace '\r?\n', ' ')" }
    Write-Host "::notice title=Stage 9::$summary"
}
exit $(if ($script:failures.Count) { 1 } else { 0 })
