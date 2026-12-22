# avrcp-takeover

A small Windows program that stops a Bluetooth amplifier from going silent when you pause one of two
playing videos.

[![CI](https://github.com/qqubica/avrcp-takeover/actions/workflows/ci.yml/badge.svg)](https://github.com/qqubica/avrcp-takeover/actions/workflows/ci.yml)
License: [MIT](LICENSE)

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
- It changes nothing in Windows: no service, no driver, no admin rights. It acts only while the amplifier
  is connected and another program has a media session.

Details: [docs/how-it-works.md](docs/how-it-works.md). The undocumented Windows behavior that it depends on:
[docs/windows-internals.md](docs/windows-internals.md).

## Status

- **Early.** The C# version before this one was confirmed to stop the mute on one real amplifier (Denon PMA-150H, 2026-12-22). Other
  devices are not tested.
- Windows 11 (build 26300). It depends on Windows behavior that Microsoft does not document, so a Windows
  update can break it.
- Please report your result, good or bad, with the
  [device report form](https://github.com/qqubica/avrcp-takeover/issues/new?template=device-report.yml).

## Alternative without this program

Start Chrome with `--disable-features=HardwareMediaKeyHandling` (add it to the Target field of the shortcut).
Chrome then has no media session in Windows, so Windows has no "paused" from Chrome to send. You lose control
of Chrome videos with media keys, the media panel and the amplifier remote. Firefox has the same setting:
`media.hardwaremediakeys.enabled = false` in `about:config`.

## Install

You need Windows 11, x64 (Windows 10 is not tested). The program is one exe and needs no runtime. To build it, you need
[Rust](https://rustup.rs) and the Visual Studio Build Tools with "Desktop development with C++".

1. Build: `powershell -ExecutionPolicy Bypass -File build.ps1` (it also runs the self-test)
2. Install and start (no admin): `powershell -ExecutionPolicy Bypass -File install.ps1`
   - Without options, the program acts for any connected Bluetooth playback device.
   - To limit it to one device: `install.ps1 -BtAddress <Bluetooth address, 12 hex digits>`
3. Read the log: `%LOCALAPPDATA%\avrcp-takeover\proxy.log`
4. Remove: `powershell -ExecutionPolicy Bypass -File uninstall.ps1` (`-Purge` also deletes the log and
   the settings)

The program starts with Windows (registry key `Run` of the user). It has no window.
`avrcp-takeover.exe status` shows what it sees now.

## Settings

File: `%LOCALAPPDATA%\avrcp-takeover\settings.json`. Restart the program after a change. It also reads the file again 10 s after the
amplifier disconnects.

| Setting | Meaning | Default |
| --- | --- | --- |
| `devices` | Bluetooth addresses of the amplifiers. A part of a playback device name works too. Empty = any connected Bluetooth playback device. | `[]` |
| `holdSeconds` | The state stays "playing" for this long after the last sound. | `5` |
| `takeCurrent` | `false` = do not make a new session to become the "current" one again. | `true` |
| `connectStopSeconds` | A "stop" press in this many seconds after the amplifier connects gets a special answer: the program pauses what plays and starts it again by itself. Some amplifiers send "stop" by themselves after they connect, and the video would stay stopped. `0` = pass each press on. | `20` |
| `resumeAfterSeconds` | The length of that pause (0.5 or more). | `3` |
| `ignore` | Programs whose media sessions the program does not look at, for example `"Spotify.exe"`. | `[]` |

## What you see

- The media panel of Windows shows one more entry (a copy of the title that plays).
- Media keys and the buttons of the amplifier go to this program, and it passes them to the program that plays.
- One exception: a "stop" in the first 20 s after the amplifier connects. Some amplifiers send it by
  themselves. The program then pauses what plays and starts it again after 3 s (settings `connectStopSeconds`
  and `resumeAfterSeconds`). So the sound can pause for about 3 s, about 10 s after the amplifier connects.

## Contributing

Reports from other amplifiers, speakers and headphones help most. See [CONTRIBUTING.md](CONTRIBUTING.md).
