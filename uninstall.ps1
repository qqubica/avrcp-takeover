# Removes avrcp-takeover. No admin rights needed.
#   powershell -ExecutionPolicy Bypass -File uninstall.ps1
# The log and the settings stay. -Purge deletes them too.
# -OldVersion removes the first version (2026-12-03: scheduled tasks AvrcpTakeoverAgent and AvrcpTakeoverBroker,
# files in Program Files). That part needs a PowerShell opened with "Run as administrator".
param([switch]$Purge, [switch]$OldVersion)
$data = Join-Path $env:LOCALAPPDATA 'avrcp-takeover'
$oldTarget = Join-Path $env:ProgramFiles 'avrcp-takeover'

if ($OldVersion) {
  $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
  if (-not $admin) { throw 'Open PowerShell with "Run as administrator" first.' }
  foreach ($name in 'AvrcpTakeoverAgent', 'AvrcpTakeoverBroker') {
    Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
  }
  Get-Process avrcp-takeover -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$oldTarget\*" -or -not $_.Path } | Stop-Process -Force
  Start-Sleep -Milliseconds 500
  Start-Service BthAvctpSvc -ErrorAction SilentlyContinue
  Remove-Item $oldTarget -Recurse -Force -ErrorAction SilentlyContinue
  Remove-Item (Join-Path $data 'config.json') -Force -ErrorAction SilentlyContinue
  if ($Purge) {
    Remove-Item (Join-Path $env:ProgramData 'avrcp-takeover') -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item (Join-Path $data 'agent.log') -Force -ErrorAction SilentlyContinue
  }
  "Removed the first version. Windows service BthAvctpSvc: $((Get-Service BthAvctpSvc).Status)"
  return
}

$target = Join-Path $env:LOCALAPPDATA 'Programs\avrcp-takeover'
Get-Process avrcp-takeover -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$target\*" } | Stop-Process -Force
Start-Sleep -Milliseconds 500
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'avrcp-takeover' -ErrorAction SilentlyContinue
Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
if ($Purge) { Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue }
'Removed.'
if (-not $Purge) { "Log and settings kept: $data" }
if (Test-Path $oldTarget) { 'The first version is still installed. Remove it with -OldVersion in an elevated PowerShell.' }
