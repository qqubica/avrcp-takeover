# State and open points (2026-12-22)

What is confirmed, what is not, and what to look at when the amplifier is used next. The short state is in `../CLAUDE.md`.

## State

- **The Rust version is installed and running since 2026-12-22, about 16:05** (installed while the amplifier was off). **Confirmed with the
  amplifier the same day** (Kuba: "looks like its working"): two connections, 16:06 and 16:08. In both the own session stayed current and said
  "playing" while Chrome paused, six times in all. The "stop" of the amplifier came once (9.3 s after the first connection) and got its answer; the
  one `WARNING` (2.3 s) is that pause. The program started itself again between the two connections. To go back: end the program, copy the folder
  `~\.claude\backups\avrcp-takeover-csharp-2026-12-22` over the install folder, start it. It does the same steps as the C# version: with the same fake sessions both gave
  the same log lines (a new own session, the answer to the "stop", the buttons, two sessions, title and picture, two connections in a
  row). See [history.md](history.md), "From C# to Rust". The other lines of this list are about the C# version.
- With the Rust version, look at two more things in the log. About 11 s after a disconnect a new process takes over
  (another PID, no line in the log). The line `the program could not start again to free its memory` means that this did not work, and
  the line before it says why. A line that starts with `crashed:` and no line after it means that the program does not run any more.
- The C# version (commit `efec69a`) ran from 13:22 on 2026-12-05 until 2026-12-22. Reinstall with `install.ps1` only while the amplifier
  is off.
- That build answers the "stop" of the amplifier in a new way (`StopAnswer`): it pauses what plays, the own
  session says "paused", and after 3 s the program starts the paused sessions again. Selftest (63 checks) and
  one run with a fake session (the recipe in `docs/testing.md`; "pause", then "play" 3.0 s later).
  Seen with the amplifier on 2026-12-22 at 15:52: "stop" 11.9 s after the connection, then the sound came back.
- Why: the build before it (`b636bcc`, 10:34 to 13:22) **dropped** the "stop". At 12:57 the video played on
  and the amplifier was silent. Pauses of 2 s and 4 s did not help; the sound came back after a pause of 23 s.
  The amplifier sends "stop" in 4 of 6 connections.
- On 2026-12-22 the same program was installed again with an icon in the exe (amplifier off). Nothing else changed.
- If the amplifier is silent after a connection: pause the video, wait about 30 s, play it.
- **The mute fault itself (one of two videos pauses) is confirmed as fixed with the amplifier** (Kuba, 2026-12-22: "Amp test is
  good"). In the log of that test the own session stayed current and said "playing" through five pauses in Chrome, with no
  `WARNING`, `EXPOSED` or `UNGUARDED` line. It was one connection of about a minute.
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
- Compare the `EXPOSED` and `WARNING` lines with the moments at which Kuba heard a gap. If the amplifier
  mutes at `EXPOSED` moments, shorten the wait in `RetakePolicy` (1.2 s) or find the "in interaction" call.
- Does the amplifier react when the own session becomes current (a new title, a short gap)?
- Kuba also reported a delay between play and sound from the amplifier (2026-12-03, with the first version
  running). Not explained. Ask whether it is still there with the first version stopped.
- If the amplifier mutes while the own session is current and plays: the assumption about the current
  session is wrong. Then look at what `NpsmMediaController::UpdateDataSource` reads.

## Ready-made alternatives (searched 2026-12-03)

- No ready program was found that keeps a media session "playing" for a Bluetooth amplifier.
- Chrome switch `--disable-features=HardwareMediaKeyHandling` (in the README). The feature is still in
  Chromium `media/base/media_switches.cc` (main, 2026-12-03; installed Chrome 158). Reported to fix this fault
  for a Sonos speaker. Not tested here. A paused session of another program (Spotify) can then be current.
- Firefox: `media.hardwaremediakeys.enabled = false` (Mozilla support thread).
- "Remote Control" service off in the device properties of the amplifier: reported to stop the mute, but the
  speaker's own play button then muted it for good (Factorio forum). Not recommended.
