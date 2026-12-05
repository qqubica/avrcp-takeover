# avrcp-takeover

Own git repository: `qqubica/avrcp-takeover`, **public on GitHub, MIT license** (open-sourced 2026-12-04).
Commit in this folder; the workspace root ignores it. The commits from before 2026-12-03 were copied from the
workspace history with new hashes. Everything here is public. Rule: put no new personal data in files or
commits. (The public history already has Kuba's commit email and the Bluetooth address of his amplifier;
a rewrite of history is Kuba's decision.)

A Windows program that stops a Bluetooth amplifier from muting when one of two playing videos pauses. Made
for Kuba's Denon PMA-150H.

**The fault:** Chrome reports "Paused" for its media session. The Windows service `BthAvctpSvc` sends the
state of the "current" media session to the amplifier over AVRCP, and the amplifier mutes its Bluetooth
input (confirmed 2026-11-26).

**How:** the program keeps its own media session that says "playing" while sound goes to the amplifier, and
keeps it the current session. It changes nothing in Windows. The project name comes from the first design.

## Where things are

- User docs: `README.md`. Contributor docs: `CONTRIBUTING.md`, `CHANGELOG.md`.
- `docs/how-it-works.md`: the parts, the source files, one pass of the loop, the log lines.
- `docs/windows-internals.md`: the undocumented Windows facts (npsm.dll, choice of the current session,
  test results) and how they were found. **Check them again after a large Windows update.**
- `docs/testing.md`: self-test, `tools/session-lab` recipe. `docs/history.md`: the first design.
- CI: `.github/workflows/ci.yml` (build + self-test on `windows-latest`). `release.yml` makes a
  pre-release zip when a `v*` tag is pushed. **No tag yet, on purpose:** do not release before the program
  is confirmed with a real amplifier.

## Status (2026-12-05)

- Installed for Kuba's user and running. Kuba installed the build of commit `b636bcc` (the "stop" guard) at
  10:34 on 2026-12-05. Reinstall with `install.ps1` only while the amplifier is off.
- Tested with fake sessions only. **NOT confirmed with the amplifier.** Not reviewed by Kuba.
- 2026-12-04: `status` showed the own session as current while Chrome played to the amplifier.
- 2026-12-05: Kuba reported that a video stops less than 1 s after its sound starts when the amplifier
  connects. The log shows a `Stop` button press about 10 s after 3 of 4 connections, and the program passed it
  on. Fix in the code (`ConnectGuard`, selftest only): the program drops a "stop" in the first 20 s after the
  connection. Facts in `docs/windows-internals.md`, section "Seen with a real amplifier".
- 2026-12-05, 10:34: first connection with the guard installed, with a video playing. Kuba: the video did not
  stop. The log shows **no** `Stop` press in that connection, so the guard did not act and is still not
  confirmed. The amplifier sent "stop" in 3 of 5 connections in which the own session was current.

## Open points for the first real use

- The guard is confirmed when the log shows `button Stop: not passed on` and the video kept playing. Look for
  that line after each connection. An `UNGUARDED` line means that the own session was not current and the
  "stop" can have gone to Chrome directly. Then the guard cannot help, and the tries to become current must get better.
- Not known: does the amplifier send "stop" without this program too? One connection with the program stopped
  and a video playing answers this. If it does, the fault is not made by the program.
- Not known: why new sessions did not become current just after the connection on 2026-12-05 (3 tries).
- Does the amplifier stay on when one of two videos pauses? Read `%LOCALAPPDATA%\avrcp-takeover\proxy.log`.
- Compare the `EXPOSED` and `WARNING` lines with the moments at which Kuba heard a gap. If the amplifier
  mutes at `EXPOSED` moments, shorten the wait in `RetakePolicy` (1.2 s) or find the "in interaction" call.
- Does the amplifier react when the own session becomes current (a new title, a short gap)?
- Kuba also reported a delay between play and sound from the amplifier (2026-12-03, with the first version
  running). Not explained. Ask whether it is still there with the first version stopped.
- If the amplifier mutes while the own session is current and plays: the assumption about the current
  session is wrong. Then look at what `NpsmMediaController::UpdateDataSource` reads.

## The first design on Kuba's PC

**Its two scheduled tasks and its files in `C:\Program Files\avrcp-takeover` are still installed**
(removal needs admin: `uninstall.ps1 -OldVersion`). The old agent is harmless while
`%LOCALAPPDATA%\avrcp-takeover\config.json` has an empty `devices` list. **Do not put a device back in
`config.json`.** The new program reads `settings.json` for this reason.

## Ready-made alternatives (searched 2026-12-03)

- No ready program was found that keeps a media session "playing" for a Bluetooth amplifier.
- Chrome switch `--disable-features=HardwareMediaKeyHandling` (in the README). The feature is still in
  Chromium `media/base/media_switches.cc` (main, 2026-12-03; installed Chrome 158). Reported to fix this fault
  for a Sonos speaker. Not tested here. A paused session of another program (Spotify) can then be current.
- Firefox: `media.hardwaremediakeys.enabled = false` (Mozilla support thread).
- "Remote Control" service off in the device properties of the amplifier: reported to stop the mute, but the
  speaker's own play button then muted it for good (Factorio forum). Not recommended.

## Rules

- **Never disable `BthAvctpSvc` and never change its binary or its registry key** (with the service disabled
  the amplifier could not connect, 2026-11-26). Stopping it removes the playback device of the amplifier.
- Tests with fake sessions run only while no Bluetooth playback device is connected (`session-lab` checks
  this and exits with code 9). Recipe in `docs/testing.md`. For button tests add
  `ignore: ["Chrome", "Spotify.exe"]`, or the press goes to Kuba's real video.
- Do not create the fault for a test while Kuba listens. Reading the log is enough. Do not restart the
  installed copy while the amplifier is in use: removing the own session can make the amplifier go silent.
- Not done on purpose: play position, and anything that sends AVRCP.
- Build: `build.ps1`. Install: `install.ps1` (no admin; it stops and starts only the copy in the install folder).
- Keep `docs/` in the same plain style (short sentences, one idea each, the same word for the same thing).
- In a bash command, `$_` inside double quotes is expanded by bash. Put PowerShell code that uses `$_` in a `.ps1` file.
- Commits carry no Co-Authored-By trailers (workspace rule).
- Analytics: not a website; none.
