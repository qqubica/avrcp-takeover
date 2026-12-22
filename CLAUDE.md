# avrcp-takeover

Own git repository: `qqubica/avrcp-takeover`, **public on GitHub, MIT license** (open-sourced 2026-12-04).
Commit in this folder; the workspace root is not a git repository. The commits from before 2026-12-03 were copied from the
workspace history with new hashes. Everything here is public. Rule: put no new personal data in files or
commits. (The public history already has Kuba's commit email and the Bluetooth address of his amplifier;
a rewrite of history is Kuba's decision.)

A Windows program (Rust) that stops a Bluetooth amplifier from muting when one of two playing videos pauses. Made
for Kuba's Denon PMA-150H.

**The fault:** Chrome reports "Paused" for its media session. The Windows service `BthAvctpSvc` sends the
state of the "current" media session to the amplifier over AVRCP, and the amplifier mutes its Bluetooth
input (confirmed 2026-11-26).

**How:** the program keeps its own media session that says "playing" while sound goes to the amplifier, and
keeps it the current session. It changes nothing in Windows. The project name comes from the first design.

## Where things are

- User docs: `README.md`. Contributor docs: `CONTRIBUTING.md`, `CHANGELOG.md`.
- `docs/how-it-works.md`: the parts, the source files, one pass of the loop, the log lines, the memory.
- `docs/windows-internals.md`: the undocumented Windows facts (npsm.dll, choice of the current session,
  test results) and how they were found. **Check them again after a large Windows update.**
- `docs/open-points.md`: the state, what is confirmed with the amplifier and what is not, how to read the log after the
  next connection, ready-made alternatives. **Read it before you look for a fault, change the answer to a "stop", or
  say that something works.** Overwrite it after your work.
- `docs/testing.md`: self-test, `tools/session-lab` recipe (that tool is C#). `docs/history.md`: the first design, the move from
  C# to Rust.
- CI: `.github/workflows/ci.yml` (build + self-test on `windows-latest`). `release.yml` makes a
  pre-release zip when a `v*` tag is pushed. **No tag yet, on purpose:** do not release before the program
  is confirmed with a real amplifier.

## Rules

- **Never disable `BthAvctpSvc` and never change its binary or its registry key** (with the service disabled
  the amplifier could not connect, 2026-11-26). Stopping it removes the playback device of the amplifier.
- Tests with fake sessions run only while no Bluetooth playback device is connected (`session-lab` checks
  this and exits with code 9). Recipe in `docs/testing.md`. For button tests add
  `ignore: ["Chrome", "Spotify.exe"]`, or the press goes to Kuba's real video. `--instance test` lets a test copy run beside the
  installed copy, so the installed copy never has to stop for a test.
- Do not create the fault for a test while Kuba listens. Reading the log is enough. Do not restart the
  installed copy while the amplifier is in use: removing the own session can make the amplifier go silent.
- If the amplifier is silent after a connection: pause the video, wait about 30 s, play it.
- Not done on purpose: play position, and anything that sends AVRCP.
- **Keep the waiting state small** (0.8 MB of private memory): no call to COM, WinRT or the shell before `prepare_media`. Measure it
  after a change (`docs/how-it-works.md`, "Memory"). The process that runs has another PID after each connection of the amplifier.
- Run `cargo` only in this folder: `.cargo/config.toml` links the C runtime into the exe.
- Build: `build.ps1`. Install: `install.ps1`, only while the amplifier is off (no admin; it stops and starts only the copy in the install folder).
- Keep `docs/` in the same plain style (short sentences, one idea each, the same word for the same thing).
- In a bash command, `$_` inside double quotes is expanded by bash. Put PowerShell code that uses `$_` in a `.ps1` file.
- Commits carry no Co-Authored-By trailers (workspace rule).
- Analytics: not a website; none.
- **Do not make `%LOCALAPPDATA%\avrcp-takeover\config.json` with a device.** The agent of the first design reads that file, and it is
  not certain that the first design is gone from this PC (`docs/history.md`). The new program reads `settings.json` for this reason.
