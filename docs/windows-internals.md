# Windows facts that the program depends on

Found on 2026-12-03, Windows 11 build 26300.9974. **Microsoft does not document any of this.** Check the facts
again after a large Windows update.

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

## Seen with a real amplifier (Denon PMA-150H, log of 2026-12-03 to 2026-12-05)

- **The amplifier can send "stop" about 10 s after it connects.** The own session was current in 4
  connections made while a video or a song played. In 3 of them, one `Stop` button press came 9.9, 10.4 and
  10.7 s after the line "the amplifier is connected" of the program. Measured from audio event 65 (state 1),
  two of these came after 10.8 and 10.9 s. No other button press is in the log of these days. The audio log
  shows no device change at the moments of the "stop". It is not known why the amplifier sends it. Since
  2026-12-05 the program does not pass this press on.
- The fourth connection (2026-12-05, 09:25) got no "stop". It was different in the audio log: the playback
  device of the amplifier went to state 8 and then to state 1 in 1.2 s, just after the PC started. The other
  connections show only state 1. This is seen, and it is not known to be the cause.
- One more connection (2026-12-05, 10:34, Bluetooth of the PC turned off and on) got no "stop" either, and
  the audio log shows only state 1 for it. So "stop" came in 3 of 5 connections. What decides it is not known.
- In a fifth connection (2026-12-05, 10:08) the own session did not become current, so the program saw no press. The Chrome
  session went from "playing" to absent 13.1 s after the playback device became active. A "stop" that went to
  Chrome directly fits this, but it is not proven.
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
