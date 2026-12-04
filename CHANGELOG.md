# Changelog

## Unreleased

- MIT license, docs for contributors, CI build with the self-test.
- With no device in the settings, the program acts for any connected Bluetooth playback device (A2DP).
  Before, it did nothing. The installer no longer writes a fixed Bluetooth address.
- `tools/session-lab` stops when any Bluetooth playback device is connected (before: one fixed address).
- `build.ps1` finds `dotnet` in `PATH`.

## Second design (2026-12-03)

- Own media session that says "playing" while sound goes to the amplifier. No service stop, no admin rights.
- Log lines `WARNING` and `EXPOSED`.

## First design (tag `first-design`, 2026-12-03)

- Stopped `BthAvctpSvc` and spoke AVRCP through the Microsoft transport driver. Did not work. See
  [docs/history.md](docs/history.md).
