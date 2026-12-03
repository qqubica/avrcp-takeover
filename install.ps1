# Installs avrcp-takeover for this user and starts it. No admin rights needed.
#   powershell -ExecutionPolicy Bypass -File install.ps1
param([string]$BtAddress = '0005CDB05FC9')  # Bluetooth address of the Denon PMA-150H
$ErrorActionPreference = 'Stop'

$dist = Join-Path $PSScriptRoot 'dist'
if (-not (Test-Path "$dist\avrcp-takeover.exe")) { throw 'dist\avrcp-takeover.exe is missing. Run build.ps1 first.' }
$target = Join-Path $env:LOCALAPPDATA 'Programs\avrcp-takeover'
$exe = Join-Path $target 'avrcp-takeover.exe'

# Stop the copy that runs from the install folder. Other copies (the first version in Program Files) stay.
Get-Process avrcp-takeover -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 500
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$dist\*" $target -Recurse -Force

# Settings (kept when they exist). Not config.json: the first version reads that file.
$folder = Join-Path $env:LOCALAPPDATA 'avrcp-takeover'
$settings = Join-Path $folder 'settings.json'
if (-not (Test-Path $settings)) {
  New-Item -ItemType Directory -Force $folder | Out-Null
  [ordered]@{ devices = @($BtAddress); holdSeconds = 5; takeCurrent = $true; ignore = @() } | ConvertTo-Json | Set-Content $settings -Encoding utf8
}

# Start with Windows (for this user) and start now.
Set-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'avrcp-takeover' -Value "`"$exe`" run"
Start-Process $exe -ArgumentList 'run'
"Installed in $target and started."
"Log:      $folder\proxy.log"
"Settings: $settings"

$old = @(Get-ScheduledTask -TaskName 'AvrcpTakeoverAgent', 'AvrcpTakeoverBroker' -ErrorAction SilentlyContinue)
if ($old.Count -gt 0 -or (Test-Path (Join-Path $env:ProgramFiles 'avrcp-takeover'))) {
  ''
  'The first version is still installed (scheduled tasks and Program Files). It does nothing while its config.json has no device.'
  'Remove it in a PowerShell opened with "Run as administrator":'
  "  powershell -ExecutionPolicy Bypass -File `"$PSScriptRoot\uninstall.ps1`" -OldVersion"
}
