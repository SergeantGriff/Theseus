# Stage 1's test: install Theseus on this Windows computer, open its test window, break the install on purpose, and remove it.
# Since stage 4 it also looks after the two Windows services.
# Only for a test computer. It needs administrator rights and scripts/build.ps1 to have run first.
param([string]$Pictures = 'artifacts/pictures')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$package = Join-Path $root 'artifacts\package'
$setup = Join-Path $package 'setup\Theseus.Setup.exe'
$files = Join-Path $package 'files'
$work = Join-Path $root 'artifacts\stage1'
$dataDir = 'C:\ProgramData\Theseus'
$traps = 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options'
$null = New-Item $work, $Pictures -ItemType Directory -Force
$installDir = 'C:\Program Files\Theseus'
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Theseus'
$shortcut = 'C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Theseus.lnk'
$started = Get-Date
$script:passed = 0
$script:failures = @()

function Check([string]$What, [bool]$Ok, [string]$Note = '') {
    if ($Ok) { $script:passed++; Write-Host "PASS  $What" }
    else { $script:failures += "$What $Note"; Write-Host "FAIL  $What  $Note" }
}

function Invoke-Setup([string]$Exe, [string]$Options, [string]$Log) {
    $p = Start-Process $Exe -ArgumentList "$Options /quiet /log `"$work\$Log.log`"" -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit(180000)) { $p.Kill(); return -1 }
    return $p.ExitCode
}

function Show-Log([string]$Log) { if (Test-Path "$work\$Log.log") { Get-Content "$work\$Log.log" | ForEach-Object { Write-Host "      $_" } } }

# Everything an installer could leave behind.
function Get-Pc {
    $list = @()
    foreach ($d in $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData, $env:LOCALAPPDATA, $env:APPDATA, "$env:PUBLIC\Desktop", "$env:USERPROFILE\Desktop") {
        $list += Get-ChildItem $d -Force -ErrorAction SilentlyContinue | ForEach-Object { "file  $($_.FullName)" }
    }
    foreach ($d in "$env:ProgramData\Microsoft\Windows\Start Menu", "$env:APPDATA\Microsoft\Windows\Start Menu") {
        $list += Get-ChildItem $d -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object { "file  $($_.FullName)" }
    }
    $list += Get-ChildItem $env:TEMP, "$env:windir\Temp" -Force -Filter '*Theseus*' -ErrorAction SilentlyContinue | ForEach-Object { "file  $($_.FullName)" }
    foreach ($k in 'HKLM:\SOFTWARE', 'HKCU:\SOFTWARE', 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall') {
        $list += Get-ChildItem $k -ErrorAction SilentlyContinue | ForEach-Object { "registry  $($_.Name)" }
    }
    foreach ($k in 'Minimal', 'Network') {
        $list += Get-ChildItem "HKLM:\SYSTEM\CurrentControlSet\Control\SafeBoot\$k" -ErrorAction SilentlyContinue | ForEach-Object { "registry  $($_.Name)" }
    }
    foreach ($k in 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run', 'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Run') {
        $item = Get-Item $k -ErrorAction SilentlyContinue
        if ($item) { $list += $item.GetValueNames() | ForEach-Object { "startup  $_" } }
    }
    $list += Get-Service | ForEach-Object { "service  $($_.Name)" }
    $list += Get-ScheduledTask | ForEach-Object { "task  $($_.TaskPath)$($_.TaskName)" }
    $list += Get-NetFirewallRule -DisplayName '*Theseus*' -ErrorAction SilentlyContinue | ForEach-Object { "firewall  $($_.DisplayName)" }
    return $list | Sort-Object -Unique
}

function Get-Changes($Before, $After) {
    Compare-Object $Before $After | ForEach-Object { "$(if ($_.SideIndicator -eq '=>') { 'new' } else { 'gone' })  $($_.InputObject)" }
}

function Get-Theseus { Get-Process Theseus -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq "$installDir\Theseus.exe" } }

function Open-Window {
    Start-Process $shortcut   # the way a person opens it
    for ($i = 0; $i -lt 120; $i++) {
        $p = Get-Theseus | Where-Object { $_.MainWindowHandle -ne 0 } | Select-Object -First 1
        if ($p) { $null = $p.Handle; return $p }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

function Test-InstalledFiles {
    $want = Get-ChildItem $files -Recurse -File | ForEach-Object { "$($_.FullName.Substring($files.Length)) $((Get-FileHash $_.FullName).Hash)" } | Sort-Object
    $have = Get-ChildItem $installDir -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName.Substring($installDir.Length)) $((Get-FileHash $_.FullName).Hash)" } | Sort-Object
    return ($want.Count -gt 0) -and (@($have).Count -eq $want.Count) -and -not (Compare-Object $want $have)
}

function Test-Services {
    $all = @(Get-CimInstance Win32_Service -Filter "Name='Theseus' OR Name='TheseusGuard'")
    return ($all.Count -eq 2) -and -not ($all | Where-Object { $_.State -ne 'Running' -or $_.StartMode -ne 'Auto' -or $_.StartName -ne 'LocalSystem' -or $_.PathName -notlike "`"$installDir\*.exe`"" })
}

function Test-Clean {
    return -not (Test-Path $installDir) -and -not (Test-Path $entry) -and -not (Test-Path $shortcut) -and -not (Test-Path "$installDir.backup") -and
        -not (Test-Path $dataDir) -and -not (Get-Service Theseus, TheseusGuard -ErrorAction SilentlyContinue)
}

$os = Get-CimInstance Win32_OperatingSystem
Write-Host "Testing on $($os.Caption), build $($os.BuildNumber)"
Check 'this computer has no Theseus on it yet' (-not (Test-Path $installDir) -and -not (Test-Path $entry))
$before = Get-Pc

# ---- 1. A damaged installer must change nothing
$bytes = [IO.File]::ReadAllBytes($setup)
$bytes[[int]($bytes.Length * 0.6)] = $bytes[[int]($bytes.Length * 0.6)] -bxor 1
$damaged = Join-Path $work 'Damaged.exe'
[IO.File]::WriteAllBytes($damaged, $bytes)
$code = Invoke-Setup $damaged '' 'damaged'
Check 'an installer with one changed bit refuses to install' ($code -eq 1603 -and (Get-Content "$work\damaged.log" -Raw) -match 'This installer is damaged') "code $code"
Check 'and it changed nothing' (-not (Test-Path $installDir) -and -not (Test-Path $entry) -and -not (Test-Path $shortcut))

# ---- 2. An install that fails halfway puts everything back
$null = New-Item $shortcut -ItemType Directory   # a folder is in the way of the shortcut
$code = Invoke-Setup $setup '' 'halfway'
Remove-Item $shortcut
Check 'an install that fails halfway says so' ($code -eq 1603) "code $code"
Check 'and it puts the computer back' (Test-Clean)

# Something keeps the service from starting. Malware can do that by asking Windows to start another program in its place.
$null = New-Item "$traps\Theseus.Service.exe" -Force
$null = New-ItemProperty "$traps\Theseus.Service.exe" -Name Debugger -Value 'C:\there-is-no-such-program.exe'
$code = Invoke-Setup $setup '' 'no-start'
Remove-Item "$traps\Theseus.Service.exe" -Recurse
Check 'when the service cannot start, the install says so' ($code -eq 1603 -and (Get-Content "$work\no-start.log" -Raw) -match "didn't start") "code $code"
Check 'and it puts the computer back too' (Test-Clean) "$(Get-Content "$work\no-start.log" -Raw)"

# ---- 3. Install
$code = Invoke-Setup $setup '' 'install'
Check 'it installs' ($code -eq 0) "code $code"
if ($code -ne 0) { Show-Log 'install' }
Check 'every installed file is exactly the one that was built' (Test-InstalledFiles)
Check 'it is in Windows Settings, with a version and an Uninstall button' ((Test-Path $entry) -and (Get-ItemProperty $entry).DisplayName -eq 'Theseus' -and (Get-ItemProperty $entry).DisplayVersion -match '^\d+\.\d+\.\d+$' -and (Get-ItemProperty $entry).UninstallString -match 'Theseus\.Setup\.exe')
Check 'it is in the Start menu' (Test-Path $shortcut)
Check 'its two services run, start with Windows, and use only its own programs' (Test-Services)
$acl = (Get-Acl $installDir).Access | Where-Object { $_.AccessControlType -eq 'Allow' -and $_.IdentityReference -match 'Users|Everyone|Authenticated' -and ($_.FileSystemRights.ToString() -match 'Write|Modify|FullControl|Delete') }
Check 'normal programs cannot change its folder' (-not $acl) "$($acl | Out-String)"

# ---- 4. Open it
$p = Open-Window
Check 'the window opens from the Start menu' ($null -ne $p)
if ($p) {
    Start-Sleep -Seconds 5
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
    Add-Type 'using System; using System.Runtime.InteropServices; public static class W { [StructLayout(LayoutKind.Sequential)] public struct R { public int L, T, Rt, B; } [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h); [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int w, int t, uint f); }'
    $p.Refresh()
    $handle = $p.MainWindowHandle
    $window = [Windows.Automation.AutomationElement]::FromHandle($handle)
    $texts = $window.FindAll('Descendants', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }
    Check 'its title is Theseus' ($window.Current.Name -eq 'Theseus') "it is '$($window.Current.Name)'"
    Check 'it says that it is a test window' (($texts -join '|') -match "This is a test window\. The pages come later\.") ($texts -join '|')
    Check 'it hears from the service' (($texts -join '|') -match "You're protected\. 0 in Quarantine, 0 held\.") ($texts -join '|')
    Check 'it shows its version' (($texts -join '|') -match 'Version \d+\.\d+\.\d+, unfinished') ($texts -join '|')
    $null = [W]::SetWindowPos($handle, [IntPtr](-1), 0, 0, 0, 0, 0x43)
    $null = [W]::SetForegroundWindow($handle)
    Start-Sleep -Seconds 1
    $r = New-Object W+R
    $null = [W]::GetWindowRect($handle, [ref]$r)
    $picture = New-Object Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T)
    $g = [Drawing.Graphics]::FromImage($picture)
    $g.CopyFromScreen($r.L, $r.T, 0, 0, $picture.Size)
    $file = Join-Path (Resolve-Path $Pictures) 'test-window.png'
    $picture.Save($file)
    if ($env:GITHUB_ACTIONS) {
        # The picture goes in the log as text, so whoever checks the build can look at it (scripts/pictures_from_log.py).
        Write-Host '::group::Picture of the window'
        $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($file))
        for ($i = 0; $i -lt $text.Length; $i += 160) { Write-Host "PICTURE test-window.png $($text.Substring($i, [Math]::Min(160, $text.Length - $i)))" }
        Write-Host '::endgroup::'
    }
    $seen = @{}
    for ($x = 0; $x -lt $picture.Width; $x += 3) { for ($y = 0; $y -lt $picture.Height; $y += 3) { $seen[$picture.GetPixel($x, $y).ToArgb() -band 0xFFFFFF]++ } }
    $all = ($seen.Values | Measure-Object -Sum).Sum
    Check 'the window is really drawn on the screen, in the right color' ($seen[0x1B1D24] -gt $all * 0.5 -and $seen.Count -gt 20) "background $([int](100 * $seen[0x1B1D24] / $all))%, $($seen.Count) colors"
    $p.Refresh()
    Check 'it keeps running and answering' (-not $p.HasExited -and $p.Responding)
    $null = $p.CloseMainWindow()
    for ($i = 0; $i -lt 30; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh(); if ($p.MainWindowHandle -eq 0) { break } }
    Check 'it closes, and Theseus goes on without it' ($p.MainWindowHandle -eq 0 -and -not $p.HasExited -and (Test-Services))
    $again = Open-Window
    Check 'opening it again shows the same one, not a second one' ($again -and $again.Id -eq $p.Id -and @(Get-Theseus).Count -eq 1)
}

# ---- 5. Install again over itself while it's open, and once more with a failure halfway
$p = Open-Window
$code = Invoke-Setup $setup '' 'again'
Check 'installing again over an open window works' ($null -ne $p -and $code -eq 0 -and $p.HasExited -and (Test-InstalledFiles) -and (Test-Services)) "code $code"
if ($code -ne 0) { Show-Log 'again' }
Remove-Item $shortcut
$null = New-Item $shortcut -ItemType Directory
$code = Invoke-Setup $setup '' 'again-halfway'
Remove-Item $shortcut
Check 'if installing again fails halfway, the old copy comes back whole and runs' ($code -eq 1603 -and (Test-InstalledFiles) -and (Test-Path $entry) -and (Test-Services)) "code $code"
if (-not (Test-Services)) { Show-Log 'again-halfway' }
$code = Invoke-Setup $setup '/desktop' 'repair'
Check 'one more install repairs it, and the desktop shortcut can be chosen' ($code -eq 0 -and (Test-Path $shortcut) -and (Test-Path 'C:\Users\Public\Desktop\Theseus.lnk') -and -not (Test-Path "$installDir.old") -and (Test-Services)) "code $code"
$news = if (Test-Path "$dataDir\memory.txt") { (Get-Content "$dataDir\memory.txt" | Select-Object -Skip 1 | ConvertFrom-Json).Notices }   # there's no file while there's nothing to remember
Check 'none of that looked like an attack to it' (@($news).Count -eq 0) "$($news | ConvertTo-Json -Compress -Depth 5)"

# ---- 6. Uninstall with the exact command Windows Settings uses, while the window is open
$p = Open-Window
$null = (Get-ItemProperty $entry).QuietUninstallString -match '^"([^"]+)" (.+)$'
$u = Start-Process $Matches[1] -ArgumentList $Matches[2] -PassThru
$null = $u.Handle
$ended = $u.WaitForExit(120000)
Check 'it uninstalls while the window is open' ($ended -and $u.ExitCode -eq 0) "code $($u.ExitCode)"
for ($i = 0; $i -lt 60 -and (Test-Path $installDir); $i++) { Start-Sleep -Seconds 1 }
Check 'its folder is gone, without a restart' (-not (Test-Path $installDir)) "$(Get-ChildItem $installDir -Recurse -ErrorAction SilentlyContinue | Select-Object -First 5 -ExpandProperty FullName)"
Check 'nothing of it is still running' (-not (Get-Process Theseus, Theseus.* -ErrorAction SilentlyContinue))
Check 'Quarantine, records and logs are gone too' (-not (Test-Path $dataDir)) "$(Get-ChildItem $dataDir -Recurse -ErrorAction SilentlyContinue | Select-Object -First 5 -ExpandProperty FullName)"
$pending = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager').PendingFileRenameOperations
Check 'nothing is waiting for a restart' (-not ($pending -match 'Theseus'))

$changes = @(Get-Changes $before (Get-Pc))
$ours = @($changes | Where-Object { $_ -match 'Theseus' })
Check 'folders, shortcuts, registry, startup, services, tasks and firewall are the way they were' ($ours.Count -eq 0) ($ours -join '; ')
if ($changes.Count -gt $ours.Count) { Write-Host 'NOTE  changed by something else on this computer meanwhile:'; $changes | Where-Object { $_ -notmatch 'Theseus' } | ForEach-Object { Write-Host "      $_" } }
Check 'uninstalling twice does no harm' ((Invoke-Setup $setup '/uninstall' 'twice') -eq 0)

$crashes = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = $started } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Theseus' })
Check 'Windows recorded no crash' ($crashes.Count -eq 0) "$($crashes | Select-Object -First 1 -ExpandProperty Message)"

$total = $script:passed + $script:failures.Count
$summary = "$($script:passed) of $total passed on $($os.Caption), build $($os.BuildNumber)"
Write-Host $summary
if ($env:GITHUB_ACTIONS) {
    foreach ($f in $script:failures) { Write-Host "::error title=Stage 1 test failed::$($f -replace '\r?\n', ' ')" }
    Write-Host "::notice title=Stage 1::$summary"
}
exit $(if ($script:failures.Count) { 1 } else { 0 })
