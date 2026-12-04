# Builds, runs the self-test, and puts the program in dist\. No admin rights needed.
$ErrorActionPreference = 'Stop'
# Needs the .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0).
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }
if (-not (Test-Path $dotnet)) { throw 'dotnet is missing. Install the .NET 8 SDK.' }
$src = Join-Path $PSScriptRoot 'src'
$dist = Join-Path $PSScriptRoot 'dist'
& $dotnet publish $src -c Release -r win-x64 --self-contained false -o $dist -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
& "$dist\avrcp-takeover.exe" selftest | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'self-test failed' }
"Built: $dist"
