# Removes avrcp-takeover and gives the remote control back to Windows.
# Run in a PowerShell that was opened with "Run as administrator".
# The logs and the settings stay, because they show what happened. -Purge deletes them too.
param([switch]$Purge)
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Open PowerShell with "Run as administrator" first.' }
foreach ($name in 'AvrcpTakeoverAgent', 'AvrcpTakeoverBroker') {
  Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
  Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
}
Get-Process avrcp-takeover -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500
Start-Service BthAvctpSvc -ErrorAction SilentlyContinue
Remove-Item (Join-Path $env:ProgramFiles 'avrcp-takeover') -Recurse -Force -ErrorAction SilentlyContinue
if ($Purge) {
  Remove-Item (Join-Path $env:ProgramData 'avrcp-takeover') -Recurse -Force -ErrorAction SilentlyContinue
  Remove-Item (Join-Path $env:LOCALAPPDATA 'avrcp-takeover') -Recurse -Force -ErrorAction SilentlyContinue
}
"Removed. Windows service BthAvctpSvc: $((Get-Service BthAvctpSvc).Status)"
if (-not $Purge) { "Logs kept: $env:LOCALAPPDATA\avrcp-takeover\agent.log and $env:ProgramData\avrcp-takeover\broker.log" }
