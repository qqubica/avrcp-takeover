# avrcp-takeover

Stops the Denon PMA-150H from going silent when one of two playing videos is paused.
It replaces the Bluetooth remote-control part (AVRCP) of Windows while the amplifier is connected.
How it works and what is not yet tested: see `CLAUDE.md`.

## Use

1. Build (no admin): `powershell -ExecutionPolicy Bypass -File build.ps1`
2. Install (PowerShell opened with "Run as administrator"): `powershell -ExecutionPolicy Bypass -File install.ps1`
3. Read the log: `%LOCALAPPDATA%\avrcp-takeover\agent.log`
4. Remove (elevated): `powershell -ExecutionPolicy Bypass -File uninstall.ps1`

Settings: `%LOCALAPPDATA%\avrcp-takeover\config.json`

- `devices`: Bluetooth addresses to take over.
- `delaySeconds`: wait after the device connects (default 15).
- `takeOverAvrcp`: `false` = only stop the Windows service (no remote control at all).
- `logPackets`: write each packet to the log.

Without admin: `avrcp-takeover.exe status` shows the connected device, its playback device, the helper and the media state.
