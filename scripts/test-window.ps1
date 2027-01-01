# The test of stages 7 and 8: draws every page, notification and small window with the examples from the drawings, and clicks everything in them.
# With -Print the pictures also go in the log as text (scripts/pictures_from_log.py turns them back into files).
param([string]$Pictures = 'artifacts/pictures/window', [switch]$Print)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path -Parent $PSScriptRoot)
dotnet artifacts/bin/Theseus.Pictures/release/Theseus.Pictures.dll $Pictures
$code = $LASTEXITCODE
& artifacts/bin/Theseus.SetupPictures/release/Theseus.SetupPictures.exe "$Pictures/setup" | Out-Host
if ($LASTEXITCODE) { $code = $LASTEXITCODE }
if ($Print) {
    foreach ($file in Get-ChildItem $Pictures -Filter *.png -Recurse) {
        $text = [Convert]::ToBase64String([IO.File]::ReadAllBytes($file.FullName))
        for ($i = 0; $i -lt $text.Length; $i += 4000) { Write-Host "PICTURE $($file.Name) $($text.Substring($i, [Math]::Min(4000, $text.Length - $i)))" }
    }
}
exit $code
