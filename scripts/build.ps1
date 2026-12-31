# Builds every Theseus program and one installer, on Windows.
#   pwsh scripts/build.ps1
# The result is in artifacts/package. It's for testing only: nothing is offered as a download before stage 9 passes.
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$package = Join-Path $root 'artifacts\package'
$files = Join-Path $package 'files'
if (Test-Path $package) { Remove-Item $package -Recurse -Force }
$null = New-Item $files -ItemType Directory -Force

dotnet build Theseus.slnx -c Release

# The program, with its own copy of .NET so nothing else has to be installed.
dotnet publish src/Theseus.UI/Theseus.UI.csproj -c Release -r win-x64 --self-contained true -o $files

# The part that opens mods: Theseus's own rules, the mod checker exactly as its author made it, and a private copy of Node.
# It shares the window's copy of .NET, the way Rempart's programs do.
dotnet publish src/Theseus.Opener/Theseus.Opener.csproj -c Release -r win-x64 --self-contained true -o $files
$opener = Join-Path $files 'opener'
Copy-Item borrowed/mod-checker/minecraft-mod-malware-checker.html $opener
& (Join-Path $PSScriptRoot 'get-node.ps1') (Join-Path $root 'artifacts\node')
Copy-Item artifacts/node/node.exe (Join-Path $opener 'Theseus.Node.exe') # so its rules can never touch another program's Node

# The background service and the guard helper.
dotnet publish src/Theseus.Service/Theseus.Service.csproj -c Release -r win-x64 --self-contained true -o $files
dotnet publish src/Theseus.Guard/Theseus.Guard.csproj -c Release -r win-x64 --self-contained true -o $files

# The small copy of the installer that uninstalls Theseus.
Copy-Item artifacts/bin/Theseus.Setup/release/Theseus.Setup.exe $files

# Every license travels with the program.
Copy-Item LICENSE, CREDITS.md $files
Copy-Item licenses (Join-Path $files 'licenses') -Recurse
$dotnet = Split-Path -Parent (Get-Command dotnet).Source
Copy-Item artifacts/node/LICENSE (Join-Path $files 'licenses\node.txt')
Copy-Item (Join-Path $dotnet 'LICENSE.txt') (Join-Path $files 'licenses\dotnet.txt')
Copy-Item (Join-Path $dotnet 'ThirdPartyNotices.txt') (Join-Path $files 'licenses\dotnet-third-party.txt')

$zip = Join-Path $package 'files.zip'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($files, $zip)
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()

dotnet build src/Theseus.Setup/Theseus.Setup.csproj -c Release --no-incremental -o (Join-Path $package 'setup') "-p:TheseusPayload=$zip" "-p:TheseusPayloadSha256=$sha"
$setup = Join-Path $package 'setup\Theseus.Setup.exe'
"Built {0} files into an installer of {1:n0} MB." -f (Get-ChildItem $files -Recurse -File).Count, ((Get-Item $setup).Length / 1MB)
