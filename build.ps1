# Builds, runs the self-test, and puts the program in dist\. No admin rights needed.
$ErrorActionPreference = 'Stop'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$src = Join-Path $PSScriptRoot 'src'
$dist = Join-Path $PSScriptRoot 'dist'
& $dotnet publish $src -c Release -r win-x64 --self-contained false -o $dist -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
& "$dist\avrcp-takeover.exe" selftest | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'self-test failed' }
"Built: $dist"
