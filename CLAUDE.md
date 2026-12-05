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

- Installed for Kuba's user and running: the build of commit `efec69a`, since 13:22 on 2026-12-05 (installed
  by Claude while the amplifier was off). Reinstall with `install.ps1` only while the amplifier is off.
- That build answers the "stop" of the amplifier in a new way (`StopAnswer`): it pauses what plays, the own
  session says "paused", and after 3 s the program starts the paused sessions again. Selftest (63 checks) and
  one run with a fake session (the recipe in `docs/testing.md`; "pause", then "play" 3.0 s later).
  **NOT confirmed with the amplifier.** Not reviewed by Kuba.
- Why: the build before it (`b636bcc`, 10:34 to 13:22) **dropped** the "stop". At 12:57 the video played on
  and the amplifier was silent. Pauses of 2 s and 4 s did not help; the sound came back after a pause of 23 s.
  The amplifier sends "stop" in 4 of 6 connections.
- If the amplifier is silent after a connection: pause the video, wait about 30 s, play it.
- The other parts: tested with fake sessions only. The mute fault itself (one of two videos pauses) is NOT
  confirmed as fixed with the amplifier.
- 2026-12-04: `status` showed the own session as current while Chrome played to the amplifier.
- The facts about the "stop" (6 connections, 3 answers of the PC): `docs/windows-internals.md`, section
  "Seen with a real amplifier".

## Open points for the first real use

- After the next connection with a "stop", the log must show `button Stop: ... pause to Chrome, play again in
  3 s` and `play again to Chrome ...`. Ask Kuba: did the sound come back after the pause of 3 s? If the
  amplifier stays silent, make `resumeAfterSeconds` longer (a pause of 23 s worked on 2026-12-05).
- Not known: what the amplifier needs after its "stop" (a real stop of the sound, a "paused" state, or both).
  Ask Kuba at which moment the sound came back on 2026-12-05: at about 12:58:33 (a short sound, video paused)
  or at 12:58:47 (he played the video).
- During the pause of 3 s the paused session of the other program can become the current one (seen in the
  test). So the own session is not current from the "stop" until the next retake, about 4.5 s in all. A second
  "stop" of the amplifier in that time goes to Chrome, and the program does not see it. These lines after a
  connection mean that case, and not a fault in the answer: `no paused session to play again`, and
  `UNGUARDED` after a `button Stop` line.
- An `UNGUARDED` line without a `button Stop` line before it means that the own session was not current and
  the "stop" can have gone to Chrome directly. Then the program cannot answer it, and the tries to become
  current must get better.
- Idea, not tried: the "stop" came when the own session was current 0.2 s after the connection (4 of 4), and
  not when it became current after 2.4 and 2.9 s (2 of 2). If the cause is on the PC side, a late own session
  can prevent the "stop". Risk: without the own session, a "stop" goes to Chrome directly.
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

2026-12-05, 13:22: the first design looks removed. `C:\Program Files\avrcp-takeover` does not exist, and no
scheduled task `AvrcpTakeoverAgent` or `AvrcpTakeoverBroker` is visible. This was checked without admin
rights, and it is not recorded who removed them. Until 2026-12-05 the notes said that both were still installed.
A query without admin rights can miss a task that an admin made. If the tasks still exist, remove them in an
elevated PowerShell: `uninstall.ps1 -OldVersion`.

The rule stays: **do not make `%LOCALAPPDATA%\avrcp-takeover\config.json` with a device.** The agent of the
first design reads that file. The new program reads `settings.json` for this reason.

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
