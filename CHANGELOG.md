# Changelog

## Unreleased

- MIT license, docs for contributors, CI build with the self-test.
- With no device in the settings, the program acts for any connected Bluetooth playback device (A2DP).
  Before, it did nothing. The installer no longer writes a fixed Bluetooth address.
- `tools/session-lab` stops when any Bluetooth playback device is connected (before: one fixed address).
- A "stop" press in the first 20 s after the amplifier connects gets a special answer: the program pauses
  what plays, its own session says "paused", and after 3 s the program starts the paused sessions again (new
  settings `connectStopSeconds` and `resumeAfterSeconds`). The Denon PMA-150H can send "stop" about 10 s after
  it connects. When the program passed that "stop" on, the video stayed stopped. A build that dropped the
  "stop" (setting `ignoreStopSeconds`, never released) left the amplifier silent while the video played. That
  setting is gone. New log line `UNGUARDED` for a stop that the program could not see.
- The program and `tools/session-lab` have an icon (Task Manager, Explorer).
- **The program is written in Rust now** (before: C#). It does the same, with the same settings, the same log lines and the same
  commands. It needs no .NET Runtime, and it is one file of 0.5 MB (before: 7 files, 25.7 MB). It needs much less memory: 0.8 MB of
  private memory while it waits for the amplifier (before: 30 to 59 MB on a CPU with 128 MB of L3 cache), and 4 to 6 MB while the
  amplifier is connected (before: 22 to 46 MB). The numbers: [docs/history.md](docs/history.md).
- 10 s after the amplifier disconnects, the program starts itself again. Only that frees the memory of the media parts of Windows.
- To build the program you need Rust, not the .NET 8 SDK. `install.ps1` deletes the files of the C# version.
- When the Windows session list wrongly says "no current session" after a new own session, the program asks again. Before, it made one
  more own session.
- Test tools: option `--instance <name>` of `run`, for a test copy beside the installed copy.
- Test tools: option `--connected-now` of `run`, step `JT:<id>` (send "stop") of `tools/session-lab`.
- The tries to become the "current" session start again when the own session is removed. Before, the first
  try for a new own session could come at once and fail, and the next try came 30 s later. Fast tries: 8
  (before: 3).

## Second design (2026-12-03)

- Own media session that says "playing" while sound goes to the amplifier. No service stop, no admin rights.
- Log lines `WARNING` and `EXPOSED`.

## First design (tag `first-design`, 2026-12-03)

- Stopped `BthAvctpSvc` and spoke AVRCP through the Microsoft transport driver. Did not work. See
  [docs/history.md](docs/history.md).
