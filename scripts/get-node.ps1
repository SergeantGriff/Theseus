# Gets Theseus's own private copy of Node.js from nodejs.org, and refuses it unless it's exactly the one written down here.
#   pwsh scripts/get-node.ps1 FOLDER
# To move to a newer Node: change the version, run this once to see the new fingerprint, check it against nodejs.org, and
# write it down here. The mod checker's own tests have to pass with it.
param([Parameter(Mandatory)][string]$Folder)
$ErrorActionPreference = 'Stop'
$version = 'v26.15.1'
$known = 'b1ace379282a421fdd144e7b4b6870bec23daba268f8919e3405b307d7c5500e'
$site = "https://nodejs.org/dist/$version"
$null = New-Item $Folder -ItemType Directory -Force
$exe = Join-Path $Folder 'node.exe'

$list = (Invoke-WebRequest "$site/SHASUMS256.txt" -MaximumRetryCount 3 -RetryIntervalSec 5).Content
if ($list -is [byte[]]) { $list = [Text.Encoding]::UTF8.GetString($list) }
$published = ($list -split "`n" | Where-Object { $_ -match '^[0-9a-f]{64}\s+win-x64/node\.exe\s*$' }) -replace '\s.*$', ''
if ($published -notmatch '^[0-9a-f]{64}$') { throw 'nodejs.org has no fingerprint for this version.' }
if (-not (Test-Path $exe) -or (Get-FileHash $exe).Hash -ne $published) {
    Invoke-WebRequest "$site/win-x64/node.exe" -OutFile $exe -MaximumRetryCount 3 -RetryIntervalSec 5
}
$got = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLowerInvariant()
if ($got -ne $published) { Remove-Item $exe; throw "Node's file doesn't match the fingerprint that nodejs.org publishes." }
if ($known -and $got -ne $known) { Remove-Item $exe; throw "Node's file isn't the one written down in this script. nodejs.org now says $published." }
Invoke-WebRequest "https://raw.githubusercontent.com/nodejs/node/$version/LICENSE" -OutFile (Join-Path $Folder 'LICENSE') -MaximumRetryCount 3 -RetryIntervalSec 5
$signed = Get-AuthenticodeSignature $exe
Write-Host "Node $version, $got, signed by $($signed.SignerCertificate.Subject): $($signed.Status)"
if ($env:GITHUB_ACTIONS -and -not $known) { Write-Host "::notice title=Node fingerprint::$version win-x64/node.exe $got, signature $($signed.Status)" }
