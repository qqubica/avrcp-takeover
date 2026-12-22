# Builds, runs the self-test, and puts the program in dist\. No admin rights needed.
$ErrorActionPreference = 'Stop'
# Needs Rust (https://rustup.rs) and the Visual Studio Build Tools with "Desktop development with C++".
$cargo = (Get-Command cargo -ErrorAction SilentlyContinue).Source
if (-not $cargo) { $cargo = Join-Path $env:USERPROFILE '.cargo\bin\cargo.exe' }
if (-not (Test-Path $cargo)) { throw 'cargo is missing. Install Rust from https://rustup.rs' }
$dist = Join-Path $PSScriptRoot 'dist'
# cargo must run in this folder: only then it reads .cargo\config.toml.
Push-Location $PSScriptRoot
try { & $cargo build --release --locked --quiet } finally { Pop-Location }
if ($LASTEXITCODE -ne 0) { throw 'build failed' }
# dist\ has only the output of this script. Files of an older build must not go into the install folder.
Remove-Item $dist -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $dist | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'target\release\avrcp-takeover.exe') $dist
& "$dist\avrcp-takeover.exe" selftest | Write-Output
if ($LASTEXITCODE -ne 0) { throw 'self-test failed' }
"Built: $dist"
