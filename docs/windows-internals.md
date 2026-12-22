# Windows facts that the program depends on

Found on 2026-12-03, Windows 11 build 26300.9974 (facts of another day have their date). **Microsoft does not document any of
this.** Check the facts again after a large Windows update.

## Sources

- Tests with `tools/session-lab` (15 runs).
- The public symbols of `BthAvctpSvc.dll` and `npsm.dll` from the Microsoft symbol server:
  `cdbX64 -z <file> -y srv*<cache>*https://msdl.microsoft.com/download/symbols`

## Where the Bluetooth service gets the play state

- `BthAvctpSvc` reads the media state from the Now Playing Session Manager (class `NpsmMediaController`,
  interfaces `INowPlayingSessionManager`, `INowPlayingSession`). That is the same list as the public API
  `GlobalSystemMediaTransportControlsSessionManager`.
- The Bluetooth part gets the **current** session and no other.
  `npsm!CNowPlayingSessionManager::_NotifyBluetoothMediaStack` acts on two events only:
  - Event 1: the current session changed (fired by `_EvaluateCurrentSession`). It gives the data source of the
    new current session to `AvrcpMediaBridgeClient::RegisterDataSource`.
  - Event 2 with no session left: it gives an empty data source.
  A session that is added or removed and is not the current one does not reach Bluetooth. This is read from
  the code and not proven with an amplifier. The fault fits it.

## How Windows chooses the current session

`npsm!CNowPlayingSessionManager::_EvaluateCurrentSession` runs on each state change:

1. A session "in interaction" wins.
2. Else a playing session wins. Among playing sessions, the one that became current last wins (time in whole
   seconds).
3. Else the same rule among the other sessions.

## Seen in tests

- The current session pauses and another session plays: "current" moves to the playing session in less than
  16 ms. This happened each time.
- A session that starts to play takes "current" from a playing session in some runs and not in others.
- These did **not** take "current" back: pause then play, "Changing" then play, play again, a Play command to
  the own session. A **new** session that plays took it each time in the tests with fake sessions (9 of 9).
  In real use it does not take it each time. See the next section.
- A command to another session through the public API (`TryPauseAsync`) does not change the current session.
- A new session of the same program replaces the old one in the list. For about 15 ms the list has neither.
- Chrome can have two sessions with the same name `Chrome` (seen once).
- **The list object of a program can miss a change.** After a program replaced its session with a new one,
  `GetCurrentSession` of a `GlobalSystemMediaTransportControlsSessionManager` can answer "none" until the next change, although
  Windows has a current session. A second watcher saw the right one at the same time. A new list object knew the current session each
  time (16 of 16), so the program asks a new one then. It is a fault of Windows, and it is rare. In a stress test a wrong answer
  stayed in 1 of 55 replacements with the C# version, and in 2 of 454 with the Rust version (2026-12-22).
- **Each `MediaPlayer` that was closed leaves something behind** until the process ends: 2 handles and 17 KB, and about 30 KB when
  it had a media session (60 of 60, 2026-12-22). So each new own session costs that much. A session that belongs to a hidden window
  (`ISystemMediaTransportControlsInterop::GetForWindow`) leaves about 12 KB and no handle, and needs 0.6 MB less. It is not used:
  the facts about the current session on this page were found with a `MediaPlayer`.
- Two sessions pause in the same second, and the own session was the current one: the other, paused session
  became current 0.24 s later (seen once, 2026-12-05, in the test of the "stop" answer). When the own session
  pauses 5 s after the other one, it stays current at that moment (each time in the log of real use).

## Seen with a real amplifier (Denon PMA-150H, log of 2026-12-03 to 2026-12-05)

- **The amplifier can send "stop" about 10 s after it connects.** The own session was current in 6
  connections made while a video or a song played. In 4 of them, one `Stop` button press came 9.9, 10.2, 10.4
  and 10.7 s after the line "the amplifier is connected" of the program. Measured from audio event 65
  (state 1), two of these came after 10.8 and 10.9 s. No other button press is in the log of these days. The
  audio log shows no device change at the moments of the "stop". It is not known why the amplifier sends it.
- **The connections with "stop" and those without differ in one more thing.** With "stop", the own session
  was current 0.2 to 0.3 s after the connection (4 of 4). Without "stop", the session of Chrome was current
  first, and the own session became current 2.4 and 2.9 s after the connection (2 of 2). It is not known
  whether one causes the other.
- The first connection without "stop" (2026-12-05, 09:25) was different in the audio log: the playback
  device of the amplifier went to state 8 and then to state 1 in 1.2 s, just after the PC started. The other
  connections show only state 1. This is seen, and it is not known to be the cause.
- The second connection without "stop" (2026-12-05, 10:34) came after the Bluetooth of the PC was turned off
  and on. The audio log shows only state 1 for it.
- In one more connection (2026-12-05, 10:08) the own session did not become current, so the program saw no
  press. The Chrome session went from "playing" to absent 13.1 s after the playback device became active. A
  "stop" that went to Chrome directly fits this, but it is not proven.

### What the amplifier does after its "stop"

The result depends on the answer of the PC. Three answers were made:

1. **The program passed the "stop" on** (3 connections, 2026-12-03 and 2026-12-04). The video or the song
   stopped, and the user had to start it again. On 2026-12-04 the video played again 2.6 s after the "stop"
   and then played for 72 s. The own session was current and said "playing" all that time, so the amplifier
   got no new play state. No silence was reported for these connections.
2. **The program dropped the "stop"** (1 connection, 2026-12-05, 12:57). The video played on, and **the
   amplifier was silent**. The user paused the video for 2.0 s and for 4.1 s and played it again. The amplifier
   stayed silent. The own session said "playing" all that time, because of the hold of 5 s. The sound came back
   later. Two moments fit, and the log cannot tell which one it was:
   - 27 s after the "stop", the own session went from "paused" to "playing" while it was current. A short
     sound played, and the video was paused.
   - 41 s after the "stop", the video played again after a pause of 23 s. Chrome became the current session.
3. **The program obeys the "stop" for a short time** (`StopAnswer`, in the code since 2026-12-05). It
   pauses the sessions that play, the own session says "paused", and after 3 s the program starts the same
   sessions again. Not confirmed with the amplifier.

What follows from 1 and 2: the play state "playing" alone is not enough after the "stop". The sound came back
after a real stop of the sound (1, and possibly 2) or after the state went to "paused" and back (possibly 2).
It is not known which of the two the amplifier needs. Answer 3 gives both.

A change of the own state alone, while the video plays on, is not tried and not expected to work: a session
that plays takes "current" from an own session that does not play in less than 16 ms. It is not known whether
the amplifier gets "paused" in that moment.

### The current session just after the connection

- **A new session does not always take "current" just after the amplifier connects.** On 2026-12-05 three
  new sessions in a row (1.2, 3.8 and 6.3 s after the connection) did not become current. In another
  connection of that day the new session became current 1.2 s after it was made, not after 0.1 s. The cause
  is not known. On 2026-12-03 and 2026-12-04 the first own session became current by itself 0.1 to 0.2 s
  after the connection.
- A new session that is made in the same second in which another session became current did not take
  "current" (seen once, 20 ms after a Chrome session appeared). This fits the "whole seconds" rule above.
- In normal use a new session took "current" in 0.1 s (each time in the log, away from the two cases above).

## Do not stop or disable BthAvctpSvc

- **Stopping `BthAvctpSvc` removes the playback device of the amplifier.** Audio event 65 showed state 8
  about 30 ms after the stop (4 of 4). The device came back (state 1) 0.85, 1.09 and 0.85 s after the service
  started. After the fourth start the device did not come back, for a cause that is not known.
- With the service **disabled**, the amplifier could not connect at all (2026-11-26).
- This is why the first design of this program failed. See [history.md](history.md).
