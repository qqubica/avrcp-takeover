# avrcp-takeover

Stops the Denon PMA-150H from going silent when one of two playing videos is paused.

Windows sends the play state of one media session (the "current" one) to the amplifier over Bluetooth.
When that session pauses, the amplifier mutes, also when other sound still plays. This program adds its own
media session, which says "playing" while sound goes to the amplifier, and keeps it the "current" one.
It changes nothing in Windows (no service, no driver, no admin rights). Details: `CLAUDE.md`.

## Use

1. Build: `powershell -ExecutionPolicy Bypass -File build.ps1`
2. Install and start (no admin): `powershell -ExecutionPolicy Bypass -File install.ps1`
3. Read the log: `%LOCALAPPDATA%\avrcp-takeover\proxy.log`
4. Remove: `powershell -ExecutionPolicy Bypass -File uninstall.ps1`

The program starts with Windows (registry key `Run` of the user). It has no window.
`avrcp-takeover.exe status` shows what it sees now.

Settings: `%LOCALAPPDATA%\avrcp-takeover\settings.json`

- `devices`: Bluetooth addresses of the amplifiers (a part of a playback device name works too).
- `holdSeconds`: the state stays "playing" for this long after the last sound (default 5).
- `takeCurrent`: `false` = do not make a new session to become the "current" one again.
- `ignore`: programs whose media sessions the program does not look at, for example `"Spotify.exe"`.

## What you see

- The media panel of Windows shows one more entry (the copy of the title that plays).
- Media keys and the buttons of the amplifier go to this program, and it passes them to the program that plays.

## The first version

The version of 2026-12-03 (a SYSTEM helper that stopped the Windows service `BthAvctpSvc`) did not work:
Windows removes the playback device of the amplifier when that service stops. If it is still installed, remove it
in a PowerShell opened with "Run as administrator":
`powershell -ExecutionPolicy Bypass -File uninstall.ps1 -OldVersion`
