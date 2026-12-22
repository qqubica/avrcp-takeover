# Contributing

Thank you for your help. All contributions are under the [MIT license](LICENSE).

## Reports from your device

The program is confirmed on fake sessions only. The most useful contribution is a report from a real
Bluetooth amplifier, speaker or headphones. Use the
[device report form](https://github.com/qqubica/avrcp-takeover/issues/new?template=device-report.yml).
Add the part of `%LOCALAPPDATA%\avrcp-takeover\proxy.log` around the moment of the test. The log contains
the titles of the media that played; remove them if you do not want to show them.

## Code

- Build and self-test: `powershell -ExecutionPolicy Bypass -File build.ps1`. It needs [Rust](https://rustup.rs) and the Visual
  Studio Build Tools with "Desktop development with C++". Only the test tool `tools/session-lab` needs the .NET 8 SDK.
- Read [docs/how-it-works.md](docs/how-it-works.md) and [docs/windows-internals.md](docs/windows-internals.md)
  first.
- Put new rules in `src/logic.rs` without Windows calls, and add a check to `src/selftest.rs`.
- Tests with fake sessions: [docs/testing.md](docs/testing.md). Run them only while no Bluetooth playback
  device is connected.
- Three crates: `windows` and `windows-registry` (from Microsoft), and `serde_json`. Do not add one without a good reason.
- The program must stay small while it waits. Do not call COM, WinRT or the shell before the amplifier connects
  ([docs/how-it-works.md](docs/how-it-works.md), "Memory").
- No admin rights. No change to Windows services, drivers or their settings.
- Never disable `BthAvctpSvc` and never change its binary or its registry key.

## Style of the docs

Short sentences, one idea in each sentence, active voice (close to ASD-STE100 Simplified Technical English).
Use the same word for the same thing, for example "current session", "own session", "amplifier".
