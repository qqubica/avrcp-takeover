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
  the own session. A **new** session that plays took it each time (9 of 9).
- A command to another session through the public API (`TryPauseAsync`) does not change the current session.
- A new session of the same program replaces the old one in the list. For about 15 ms the list has neither.
- Chrome can have two sessions with the same name `Chrome` (seen once).

## Do not stop or disable BthAvctpSvc

- **Stopping `BthAvctpSvc` removes the playback device of the amplifier.** Audio event 65 showed state 8
  about 30 ms after the stop (4 of 4). The device came back (state 1) 0.85, 1.09 and 0.85 s after the service
  started. After the fourth start the device did not come back, for a cause that is not known.
- With the service **disabled**, the amplifier could not connect at all (2026-11-26).
- This is why the first design of this program failed. See [history.md](history.md).
