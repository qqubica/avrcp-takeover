# Changelog

## Unreleased

- MIT license, docs for contributors, CI build with the self-test.
- With no device in the settings, the program acts for any connected Bluetooth playback device (A2DP).
  Before, it did nothing. The installer no longer writes a fixed Bluetooth address.
- `tools/session-lab` stops when any Bluetooth playback device is connected (before: one fixed address).
- `build.ps1` finds `dotnet` in `PATH`.
- A "stop" press in the first 20 s after the amplifier connects gets a special answer: the program pauses
  what plays, its own session says "paused", and after 3 s the program starts the paused sessions again (new
  settings `connectStopSeconds` and `resumeAfterSeconds`). The Denon PMA-150H can send "stop" about 10 s after
  it connects. When the program passed that "stop" on, the video stayed stopped. A build that dropped the
  "stop" (setting `ignoreStopSeconds`, never released) left the amplifier silent while the video played. That
  setting is gone. New log line `UNGUARDED` for a stop that the program could not see.
- The program and `tools/session-lab` have an icon (Task Manager, Explorer).
- Less memory: a limit of 64 MB for the .NET heap. .NET derives the size of its garbage from the cache of the CPU. On a CPU with
  128 MB of L3 cache, the program had 30 to 59 MB of private memory while it only waited. With the limit it has about 13 MB.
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
