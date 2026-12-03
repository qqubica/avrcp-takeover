# avrcp-takeover

A small Windows program that stops a Bluetooth amplifier from going silent when you pause one of two
playing videos.

## The problem

1. A Windows PC sends its sound to a Bluetooth amplifier or speaker.
2. Two videos play at the same time, for example in two Chrome windows.
3. You pause one of them. The other video still plays, and Windows still sends its sound.
4. The amplifier goes silent.

The cause: Windows tells the Bluetooth device the play state of one media session only, the "current" one.
The Windows service `BthAvctpSvc` sends that state over AVRCP (the Bluetooth remote-control profile). When the
current session is the video that you paused, the amplifier gets "paused". Some amplifiers then mute their
Bluetooth input, although sound still arrives. Windows has no setting for this.

It was found on a Denon PMA-150H. Users report the same fault with Sonos and WiiM devices and with
Bluetooth headphones.

## What the program does

- It adds its own media session to Windows. That session says "playing" while sound goes to the amplifier,
  or while another media session plays. Else it says "paused".
- It keeps its session the "current" one, which is the session that Windows reports to the amplifier.
- Media keys, the Windows media panel and the remote of the amplifier still work. The program passes each
  press to the program that plays.
- It changes nothing in Windows: no service, no driver, no admin rights. It runs only while the amplifier
  is connected and another program has a media session.

## Status

- Tested with fake media sessions only. **Not yet confirmed with the amplifier.**
- Windows 11 (build 26300). It depends on Windows behavior that Microsoft does not document. The facts
  and how they were found are in `CLAUDE.md`.

## Alternative without this program

Start Chrome with `--disable-features=HardwareMediaKeyHandling` (add it to the Target field of the shortcut).
Chrome then has no media session in Windows, so Windows has no "paused" from Chrome to send. You lose control
of Chrome videos with media keys, the media panel and the amplifier remote. Firefox has the same setting:
`media.hardwaremediakeys.enabled = false` in `about:config`.

## Use

1. Build: `powershell -ExecutionPolicy Bypass -File build.ps1`
2. Install and start (no admin): `powershell -ExecutionPolicy Bypass -File install.ps1`
   (another amplifier: add `-BtAddress <Bluetooth address>`)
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
