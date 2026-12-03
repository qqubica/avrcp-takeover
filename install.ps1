# Installs avrcp-takeover. Run in a PowerShell that was opened with "Run as administrator",
# from the account that uses the amplifier:
#   powershell -ExecutionPolicy Bypass -File install.ps1
param([string]$BtAddress = '0005CDB05FC9')  # Bluetooth address of the Denon PMA-150H
$ErrorActionPreference = 'Stop'
$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin) { throw 'Open PowerShell with "Run as administrator" first.' }

$dist = Join-Path $PSScriptRoot 'dist'
if (-not (Test-Path "$dist\avrcp-takeover.exe")) { throw 'dist\avrcp-takeover.exe is missing. Run build.ps1 first.' }
$target = Join-Path $env:ProgramFiles 'avrcp-takeover'
$exe = Join-Path $target 'avrcp-takeover.exe'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()

# Stop an older installation.
foreach ($name in 'AvrcpTakeoverAgent', 'AvrcpTakeoverBroker', 'DenonBtMuteFix') {
  Stop-ScheduledTask -TaskName $name -ErrorAction SilentlyContinue
  Unregister-ScheduledTask -TaskName $name -Confirm:$false -ErrorAction SilentlyContinue
}
Get-Process avrcp-takeover -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

# The program goes to Program Files, where only an administrator can change it. The helper runs as SYSTEM.
New-Item -ItemType Directory -Force $target | Out-Null
Copy-Item "$dist\*" $target -Recurse -Force

# Settings of the agent (kept when they exist).
$configFolder = Join-Path $env:LOCALAPPDATA 'avrcp-takeover'
$config = Join-Path $configFolder 'config.json'
if (-not (Test-Path $config)) {
  New-Item -ItemType Directory -Force $configFolder | Out-Null
  @{ devices = @($BtAddress); delaySeconds = 15; takeOverAvrcp = $true; logPackets = $true } | ConvertTo-Json | Set-Content $config -Encoding utf8
}

$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew

# The helper: SYSTEM, from the start of Windows.
Register-ScheduledTask -TaskName 'AvrcpTakeoverBroker' -Force -Settings $settings `
  -Action (New-ScheduledTaskAction -Execute $exe -Argument "broker --user-sid $($identity.User.Value)") `
  -Trigger (New-ScheduledTaskTrigger -AtStartup) `
  -Principal (New-ScheduledTaskPrincipal -UserId 'SYSTEM' -LogonType ServiceAccount -RunLevel Highest) | Out-Null

# The agent: this user, without admin rights, from the logon.
Register-ScheduledTask -TaskName 'AvrcpTakeoverAgent' -Force -Settings $settings `
  -Action (New-ScheduledTaskAction -Execute $exe -Argument 'agent') `
  -Trigger (New-ScheduledTaskTrigger -AtLogOn -User $identity.Name) `
  -Principal (New-ScheduledTaskPrincipal -UserId $identity.Name -LogonType Interactive -RunLevel Limited) | Out-Null

Start-ScheduledTask -TaskName 'AvrcpTakeoverBroker'
Start-Sleep -Seconds 2
Start-ScheduledTask -TaskName 'AvrcpTakeoverAgent'
"Installed in $target and started."
"Agent log:  $configFolder\agent.log"
"Helper log: $env:ProgramData\avrcp-takeover\broker.log"
