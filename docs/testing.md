# Testing

## Self-test

`build.ps1` runs `avrcp-takeover.exe selftest` after each build. It checks the rules in `src/logic.rs` and the settings
file. It needs no Bluetooth device and no media session. CI runs the same build on each push.

## Tests with fake sessions (tools/session-lab)

`SessionLab` makes fake media sessions, prints the current session at each change, and plays a tone that
nobody hears. The usage is in the comment at the top of `tools/session-lab/Program.cs`.

**Rule: run these tests only while no Bluetooth playback device is connected.** A fake session that pauses
while it is current makes a Bluetooth amplifier go silent. `SessionLab` stops with exit code 9 when any
Bluetooth playback device is active.

Build (needs the .NET 8 SDK): `dotnet publish tools/session-lab -c Release -o tools/session-lab/out`

The program has one instance for each user. With the option `--instance <name>` a test copy runs beside the installed copy, so
the installed copy can stay. The two do not disturb each other: the installed copy only waits while no Bluetooth playback device
is connected.

Recipe (a wired output takes the place of the amplifier):

1. Write a settings file with `"devices": ["<part of the name of a wired output>"]`. Use an output that has
   nothing connected to it. The tone is at -60 dBFS.
2. `SessionLab tone "<same part of the name>" 20`
3. `avrcp-takeover.exe run --settings <file> --log <file> --instance test`
4. `SessionLab watch 20`
5. `SessionLab session exp.chrome "FAKE REACT" "2,P,4,S,3"`

For button tests, add `"ignore": ["Chrome", "Spotify.exe"]` to the settings. Else the press goes to a real
video or song.

### The answer to the "stop" of the amplifier

The program answers a "stop" only in the first 20 s after the device connects. A wired output does not
connect, so the test uses the option `--connected-now`: the device that is there at the start counts as
connected at the start.

1. Write a settings file as above, with `"ignore": ["Chrome", "Spotify.exe"]`. No tone is necessary.
2. `avrcp-takeover.exe run --settings <file> --log <file> --instance test --connected-now`
3. In the next 10 s: `SessionLab session exp.chrome "FAKE REACT" "P,3,JT:avrcp-takeover,7"`
   (`JT` sends "stop" to the own session, as the amplifier does).
4. `SessionLab` must print `button Pause` and, 3 s later, `button Play`. The log must show
   `button Stop: ... pause to exp.chrome, play again in 3 s`, then
   `state Paused (answer to the "stop" of the amplifier)`, then `play again to exp.chrome ...`.
5. Stop the test copy (by its PID: the installed copy has the same name).

## Tests with a real amplifier

Use the program normally and read `%LOCALAPPDATA%\avrcp-takeover\proxy.log` after it. Compare the
`WARNING` and `EXPOSED` lines with the moments at which you heard a gap. Do not make the fault on purpose
while someone listens.
