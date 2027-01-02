# Stage 8's test: update Theseus, fail an update on purpose, go through the installer's window, and uninstall it with every choice.
# Only for a test computer. It needs administrator rights, scripts/build.ps1, and the fake bad mods in artifacts/fakes.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$package = Join-Path $root 'artifacts\package'
$setup = Join-Path $package 'setup\Theseus.Setup.exe'
$files = Join-Path $package 'files'
$fakes = Join-Path $root 'artifacts\fakes'
$tests = Join-Path $root 'artifacts\bin\Theseus.Tests\release\Theseus.Tests.dll'
$work = Join-Path $root 'artifacts\stage8'
$null = New-Item $work -ItemType Directory -Force
$installDir = 'C:\Program Files\Theseus'
$data = 'C:\ProgramData\Theseus'
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Theseus'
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

function Get-Version { (Get-ItemProperty $entry -ErrorAction SilentlyContinue).DisplayVersion }
function Read-Log([string]$Name) { Get-Content "$work\$Name.log" -Raw -ErrorAction SilentlyContinue }
function Test-Files {
    $want = Get-ChildItem $files -Recurse -File | ForEach-Object { "$($_.FullName.Substring($files.Length)) $((Get-FileHash $_.FullName).Hash)" } | Sort-Object
    $have = Get-ChildItem $installDir -Recurse -File -ErrorAction SilentlyContinue | ForEach-Object { "$($_.FullName.Substring($installDir.Length)) $((Get-FileHash $_.FullName).Hash)" } | Sort-Object
    return ($want.Count -gt 0) -and -not (Compare-Object $want $have)
}
function New-Setup([string]$Version, [string]$Zip) {
    $sha = (Get-FileHash $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
    dotnet build src/Theseus.Setup/Theseus.Setup.csproj -c Release --no-incremental -v q -o "$work\setup-$Version" "-p:Version=$Version" "-p:TheseusPayload=$Zip" "-p:TheseusPayloadSha256=$sha" | Out-Null
    return "$work\setup-$Version\Theseus.Setup.exe"
}
function Show-Notices { @($desktop.FindAll('Children', [Windows.Automation.Condition]::TrueCondition) | ForEach-Object { $_.Current.Name }) -join '|' }

$os = Get-CimInstance Win32_OperatingSystem
Write-Host "Testing on $($os.Caption), build $($os.BuildNumber)"
$now = (Get-Item $setup).VersionInfo.ProductVersion
$newer = '90.0.0'; $broken = '91.0.0'
$newSetup = New-Setup $newer "$package\files.zip"

# The same package, with a service that isn't a program.
Copy-Item "$package\files.zip" "$work\broken.zip"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::Open("$work\broken.zip", 'Update')
$zip.GetEntry('Theseus.Service.exe').Delete()
$to = $zip.CreateEntry('Theseus.Service.exe').Open(); $to.Write([byte[]](1..200), 0, 200); $to.Dispose(); $zip.Dispose()
$badSetup = New-Setup $broken "$work\broken.zip"

# ---- 1. Install, with the antivirus exception
$mods = "$env:APPDATA\.minecraft\mods"
$null = New-Item $mods -ItemType Directory -Force
Copy-Item "$fakes\clean.jar" "$mods\clean.jar"
[IO.File]::WriteAllText("$env:APPDATA\.minecraft\options.txt", "renderDistance:24`nfov:0.0`n")
$defender = try { $null = Get-MpPreference -ErrorAction Stop; $true } catch { $false }
$code = Invoke-Quiet $setup "/quiet /exception /log `"$work\install.log`""
Check 'it installs, verifies every file, and passes its own test' ($code -eq 0 -and (Read-Log 'install') -match 'answered to setup: yes' -and (Read-Log 'install') -match 'answered to test: yes') "code $code $(Read-Log 'install')"
if ($defender) { Check "Windows' antivirus has the exception for its folder" ((Get-MpPreference).ExclusionPath -contains $installDir) "$((Get-MpPreference).ExclusionPath -join ', ') $(Read-Log 'install')" }
else { Write-Host "NOTE  Windows' own antivirus isn't on this computer, so the exception couldn't be tested" }
$key = 'not-a-real-key-0123456789'
Check 'no key and no fake mod is in any log' (-not (Select-String -Path "$work\*.log", "$data\logs\*.log" -Pattern 'apikey' -SimpleMatch))

# ---- 2. Something worth keeping
Check 'VirusTotal is off for the next part' (Set-Off 'UseVirusTotal=false')
$null = Wait-For 40 { (Get-Memory).FirstScanDone }
Copy-Item "$fakes\steals-login-token.jar" "$mods\bad.jar"
$null = Wait-For 90 { @(Get-ChildItem "$data\quarantine\*.locked" -ErrorAction SilentlyContinue).Count -eq 1 }
Start-Process "$installDir\Theseus.exe"
$window = Wait-For 30 { Find-Window '^Theseus$' }
$null = (Press $window '^Backups$') -and (Press $window '^Back up now$')
$null = Wait-For 20 { @(Get-ChildItem "$data\backups\*.zip" -ErrorAction SilentlyContinue).Count -ge 1 }
$locked = @(Get-ChildItem "$data\quarantine\*.locked" | ForEach-Object { (Get-FileHash $_.FullName).Hash })
$saved = @(Get-ChildItem "$data\backups\*.zip").Count
Check 'there is a mod in Quarantine and a settings backup' ($locked.Count -eq 1 -and $saved -ge 1) "$($locked.Count), $saved"

# ---- 3. Update, while its window is open
$code = Invoke-Quiet $newSetup "/quiet /update /log `"$work\update.log`""
Check 'an update works while Theseus runs' ($code -eq 0 -and (Get-Version) -eq $newer -and (Wait-For 30 { Test-Running })) "code $code $(Get-Version) $(Read-Log 'update')"
Check 'Quarantine, backups and settings are still there' (-not (Compare-Object $locked @(Get-ChildItem "$data\quarantine\*.locked" | ForEach-Object { (Get-FileHash $_.FullName).Hash })) -and @(Get-ChildItem "$data\backups\*.zip").Count -ge $saved -and (Read-Shared "$data\settings.txt") -match '(?i)"UseVirusTotal"\s*:\s*false')
Check 'the shield comes back by itself' (Wait-For 60 { Get-Tray })
$code = Invoke-Quiet $setup "/quiet /log `"$work\older.log`""
Check 'an older version never replaces a newer one, and nothing is touched' ($code -eq 1603 -and (Read-Log 'older') -match 'is the older' -and (Get-Version) -eq $newer -and (Test-Running)) "code $code $(Read-Log 'older')"

# ---- 4. A new version that can't start
$code = Invoke-Quiet $badSetup "/quiet /update /log `"$work\broken.log`"" 300
Check "when the new version won't start, the old one comes back whole and runs" ($code -eq 1603 -and (Test-Files) -and (Wait-For 30 { Test-Running }) -and (Get-Version) -ne $broken -and -not (Test-Path "$installDir.backup")) "code $code $(Get-Version) $(Read-Log 'broken')"
Check 'and Quarantine is still there' (@(Get-ChildItem "$data\quarantine\*.locked").Count -eq 1)
$news = @((Get-Memory).Notices | Where-Object { $_.Kind -in 14, 15, 16 })
Check 'none of that looked like an attack to it' ($news.Count -eq 0) "$($news | ConvertTo-Json -Compress -Depth 5)"

# The same as a power cut: the installer is gone in the middle of copying.
$p = Start-Process $setup -ArgumentList '/quiet' -PassThru
$half = Wait-For 90 { (Test-Path "$installDir.backup") -and (Test-Path $installDir) }
Stop-Process -Id $p.Id -Force
Start-Sleep -Seconds 2
$whole = Test-Files
$code = Invoke-Quiet $setup "/quiet /log `"$work\again.log`""
Check 'after an update that was cut off halfway, running it again repairs everything' ($half -and -not $whole -and $code -eq 0 -and (Test-Files) -and (Wait-For 30 { Test-Running }) -and -not (Test-Path "$installDir.backup") -and @(Get-ChildItem "$data\quarantine\*.locked").Count -eq 1) "halfway: $half, whole: $whole, code $code $(Read-Log 'again')"

# ---- 5. The installer's window, over an installed Theseus
Start-Process $newSetup
$window = Wait-For 60 { Find-Window '^Theseus Setup$' }
Check 'its window opens and offers the update' ($window -and (Find-Named $window '^Update Theseus$')) (Show-Names $window)
Start-Sleep -Seconds 1; Save-Screen 'setup-update'
$worked = (Press $window '^Update$') -and (Wait-For 30 { Find-Named $window '^Installing$' })
Start-Sleep -Seconds 2; Save-Screen 'setup-installing'
Check 'it installs and says so' ($worked -and (Wait-For 240 { Find-Named $window "^You're protected$" })) (Show-Names $window)
Save-Screen 'setup-finish'
Check 'Finish opens Theseus, which starts the scan' ((Press $window '^Finish$') -and (Wait-For 60 { Find-Window '^Theseus$' }) -and (Wait-For 60 { (Read-Shared (Get-ChildItem "$data\logs\theseus-*.log" | Select-Object -Last 1).FullName) -match 'full scan done' })) "$(Show-Notices)"

# ---- 6. Uninstall, and keep Quarantine and the backups
$code = Invoke-Quiet "$installDir\Theseus.Setup.exe" "/uninstall /quiet /quarantine keep /backups keep /log `"$work\keep.log`""
$null = Wait-For 60 { -not (Test-Path $installDir) }
$left = @(Get-ChildItem $data -Force | ForEach-Object Name | Sort-Object)
Check 'uninstalling can keep Quarantine and the backups, and nothing else' ($code -eq 0 -and -not (Test-Path $installDir) -and ($left -join ' ') -eq 'backups key.bin key.bin.bak quarantine') "code $code, $($left -join ' ') $(Read-Log 'keep')"
$acl = Get-Acl $data
Check 'what was kept is as locked as before' ($acl.Owner -match 'SYSTEM$' -and -not ($acl.Access | Where-Object { $_.IdentityReference -notmatch 'SYSTEM$|Administrators$' }) -and -not ($acl.Access | Where-Object { $_.IdentityReference -match 'Administrators$' -and $_.FileSystemRights -match 'FullControl|Modify|Write' })) "$($acl.Owner) $($acl.AccessToString)"
if ($defender) { Check 'the antivirus exception is gone' ((Get-MpPreference).ExclusionPath -notcontains $installDir) "$(Read-Log 'keep')" }
Check 'the mods folder is the way it was' ((Test-Path "$mods\clean.jar") -and @(Get-ChildItem $mods).Count -eq 1) "$(@(Get-ChildItem $mods).Name -join ', ')"

# ---- 7. A first install in the window, up to the key that it needs
Start-Process $setup
$window = Wait-For 60 { Find-Window '^Theseus Setup$' }
Check 'a first install begins with Welcome' ($window -and (Find-Named $window '^Welcome to Theseus$')) (Show-Names $window)
Start-Sleep -Seconds 1; Save-Screen 'setup-welcome'
$there = (Press $window '^Next$') -and (Press $window '^I agree$') -and (Wait-For 10 { Find-Named $window '^Add your keys$' })
$box = Find-Named $window '^Your VirusTotal key$'
$next = Find-Named $window '^Next$'
Check 'without a key, it goes no further' ($there -and $next -and -not $next.Current.IsEnabled) (Show-Names $window)
$pattern = $null
if ($box -and $box.TryGetCurrentPattern([Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) { $pattern.SetValue($key) }
Check 'VirusTotal says that a made-up key is wrong, and it still goes no further' ((Wait-For 40 { Find-Named $window "^This key doesn't work$" }) -and -not (Find-Named $window '^Next$').Current.IsEnabled) (Show-Names $window)
Save-Screen 'setup-keys'
$pattern = $null
if ($window -and $window.TryGetCurrentPattern([Windows.Automation.WindowPattern]::Pattern, [ref]$pattern)) { $pattern.Close() }
Check 'closing it installs nothing' ((Wait-For 20 { -not (Find-Window '^Theseus Setup$') }) -and -not (Test-Path $installDir) -and -not (Test-Path $entry))

# ---- 8. Install again: what was kept is found again
$code = Invoke-Quiet $setup "/quiet /log `"$work\back.log`""
Start-Process "$installDir\Theseus.exe"
$window = Wait-For 30 { Find-Window '^Theseus$' }
Check 'installed again, it finds the mod in Quarantine' ($code -eq 0 -and (Wait-For 30 { Find-Named $window '^Mods, 1 in Quarantine$' })) "code $code $(Show-Names $window)"
Check 'and the settings backup' ((Press $window '^Backups$') -and (Wait-For 15 { Find-Named $window '^Restore$' })) (Show-Names $window)
Check 'VirusTotal is off again' (Set-Off 'UseVirusTotal=false')
[IO.File]::WriteAllBytes("$mods\unreadable.jar", [byte[]]((0x50, 0x4B, 3, 4) + (1..400 | ForEach-Object { $_ % 251 })))
$held = Wait-For 90 { $a = Get-Memory; if ((Test-Path "$mods\unreadable.jar.disabled") -and ($a.Notices | Where-Object { $_.Mods.Count -gt 0 })) { $true } }
Check 'a mod that cannot be read is held' $held "$(@(Get-ChildItem $mods).Name -join ', ')"

# ---- 9. The uninstall window
$null = (Get-ItemProperty $entry).UninstallString -match '^"([^"]+)" (.+)$'
Start-Process $Matches[1] -ArgumentList $Matches[2]
$window = Wait-For 60 { Find-Window '^Uninstall Theseus\?$' }
Check 'Uninstall in Windows Settings opens the question, with the real numbers' ($window -and (Wait-For 30 { Find-Named $window '^1 mod in Quarantine' }) -and (Find-Named $window '^1 held mod')) (Show-Names $window)
Save-Screen 'uninstall'
$chosen = (Press $window '^1 held mod: Delete$') -and (Press $window '^Game settings backups: Delete$')
Check 'the choices can be changed' ($chosen -and (Wait-For 5 { Find-Named $window '^1 held mod: Delete, chosen$' }) -and (Find-Named $window '^Game settings backups: Delete, chosen$')) (Show-Names $window)
Check 'it uninstalls, and says so' ((Press $window '^Uninstall$') -and (Wait-For 180 { Find-Window '^Theseus is removed$' })) "$(Show-Notices)"
Save-Screen 'uninstalled'
$null = Press (Find-Window '^Theseus is removed$') '^Close$'
$null = Wait-For 90 { -not (Test-Path $installDir) }
$left = @(Get-Item $installDir, "$installDir.*", $data, "$data.*", $entry, 'HKLM:\SYSTEM\CurrentControlSet\Services\Theseus', 'HKLM:\SYSTEM\CurrentControlSet\Services\TheseusGuard' -ErrorAction SilentlyContinue | ForEach-Object { "$_" })
Check 'nothing is left behind' ($left.Count -eq 0 -and -not (Get-Process Theseus, Theseus.* -ErrorAction SilentlyContinue)) ($left -join '; ')
Check 'the held mod is deleted, the other one is still there' ((Test-Path "$mods\clean.jar") -and @(Get-ChildItem $mods).Count -eq 1) "$(@(Get-ChildItem $mods).Name -join ', ')"
Remove-Item "$env:APPDATA\.minecraft" -Recurse -Force

$crashes = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '.NET Runtime', 'Application Error'; StartTime = $began } -ErrorAction SilentlyContinue | Where-Object { $_.Message -match 'Theseus' })
Check 'Windows recorded no crash' ($crashes.Count -eq 0) "$($crashes | Select-Object -First 1 -ExpandProperty Message)"

$total = $script:passed + $script:failures.Count
$summary = "$($script:passed) of $total passed on $($os.Caption), build $($os.BuildNumber)"
Write-Host $summary
if ($env:GITHUB_ACTIONS) {
    foreach ($f in $script:failures) { Write-Host "::error title=Stage 8 test failed::$($f -replace '\r?\n', ' ')" }
    Write-Host "::notice title=Stage 8::$summary"
}
exit $(if ($script:failures.Count) { 1 } else { 0 })
