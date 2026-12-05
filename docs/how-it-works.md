# How the program works

The program has its own media session in Windows. That session says "playing" while the PC sends sound to
the Bluetooth device, and the program keeps it the "current" session. Windows reports the state of the
current session to the Bluetooth device. The reasons are in [windows-internals.md](windows-internals.md).

## The parts

One exe (C#, .NET 8, no packages, no admin rights):

- `run`: the program. One instance for each user (mutex). It starts from the `Run` registry key of the user.
  The installer puts it in `%LOCALAPPDATA%\Programs\avrcp-takeover`.
- `selftest`: 63 checks of the rules (`MediaLogic`, `RetakePolicy`, `ConnectGuard`, `StopAnswer`,
  `ButtonRouter`), without Windows media.
- `status`: what the program sees now.

Source files in `src/`:

| File | Content |
| --- | --- |
| `Program.cs` | The three commands. |
| `Proxy.cs` | The settings (`Config`) and the main loop (`Proxy.Run`). |
| `Logic.cs` | The rules, without Windows calls: `MediaLogic`, `RetakePolicy`, `ConnectGuard`, `StopAnswer`, `ButtonRouter`. |
| `OwnSession.cs` | The own media session (`SystemMediaTransportControls` of a `MediaPlayer`). |
| `Sessions.cs` | The sessions of other programs (`GlobalSystemMediaTransportControlsSessionManager`). |
| `Sound.cs` | Finds the playback device of the amplifier and reads its peak meter. |
| `SelfTest.cs` | The checks of `selftest`. |
| `Log.cs`, `Native.cs` | The log file and the few Win32 calls. |

`tools/session-lab` is a test tool: fake sessions, a watcher of the current session, a silent tone. It is not
installed. See [testing.md](testing.md).

## One pass of the loop

The loop runs each 100 ms (`Proxy.Run`).

1. The amplifier counts as connected when Windows shows an **active** playback device that matches the
   settings: a Bluetooth address or a part of the device name. With no device in the settings, any active
   classic Bluetooth playback device (A2DP, enumerator `BTHENUM`) matches. If no device matches: no own
   session, nothing else.
2. No session of another program: no own session. Windows has no "paused" to send then.
3. The state of the own session is "playing" when sound goes to the amplifier (peak meter, hold 5 s) or
   another session plays. Else it is "paused".
4. The own session is not the current one for 1.2 s while it plays: the program makes a **new** own session.
   Only a new session takes "current" from a session that still plays. If the new session does not become
   current, the program tries again each 2.5 s. After 8 tries it tries each 30 s. The count starts again when
   the own session is removed.
5. A button press on the own session (media key, media panel, amplifier remote) goes to another session
   (`ButtonRouter`). If a session plays, it gets "pause". If no session plays, the session that played last
   gets "play" or "pause".
6. A "stop" press in the first 20 s after the amplifier connects gets a special answer (`ConnectGuard`,
   `StopAnswer`, settings `connectStopSeconds` and `resumeAfterSeconds`). The Denon PMA-150H can send "stop"
   by itself about 10 s after it connects (4 of 6 connections). The program then does what a phone does:
   - It sends "pause" to each session that plays.
   - The own session says "paused" at once, without the hold of 5 s.
   - After 3 s it sends "play" to each session that it paused and that is still paused.
   - If one of these sessions plays again before the 3 s end, the program sends nothing.

   You hear a pause of about 3 s, about 10 s after the amplifier connects. Each connection gets one answer:
   a second "stop" in the same connection is a normal press. The 20 s start when the playback device of the
   amplifier becomes active. There is no answer for a device that was connected before the program started.

   Two simpler answers failed. When the program passed the "stop" on, the video stayed stopped. When the
   program dropped the "stop", the video played on and the amplifier was silent. The facts are in
   [windows-internals.md](windows-internals.md), section "What the amplifier does after its stop".

## The log

The log is `%LOCALAPPDATA%\avrcp-takeover\proxy.log`. Two kinds of lines show the danger:

- `WARNING sound plays and the current session (...) does not play`: the state in which the amplifier can go
  silent lasted longer than one poll (200 ms). The next line gives how long.
- `EXPOSED the current session (...) stopped playing`: a session of another program paused while it was the
  current one and the own session played. Windows then moves "current" to the own session in less than
  16 ms, which the poll cannot see. It is not known whether the amplifier gets "paused" in that moment.

A log without these lines does not prove that the amplifier got no "paused".

These lines belong to the "stop" that the amplifier sends after it connects:

- `button Stop: 10.2 s after the amplifier connected; pause to Chrome, play again in 3 s`: the answer started.
- `state Paused (answer to the "stop" of the amplifier)`: the own session says "paused" for the 3 s.
- `play again to Chrome after the "stop" of the amplifier`: the answer ended, and the video plays again.
- `Chrome plays again before the pause ended; the program sends no "play"`: you or the web page started the
  video in the 3 s.
- `the pause after the "stop" of the amplifier ended; no paused session to play again`: no session played at
  the "stop", or the paused session went away.
- `UNGUARDED a session stopped ... after the amplifier connected`: a session of another program stopped in
  the first 20 s, and the own session was not the current one. The program cannot see a press that goes to
  another session, so it cannot answer it. The line also appears when you pause the video yourself in that time.

## Not done on purpose

- The play position.
- Anything that sends AVRCP. The Windows volume still sets the volume of the amplifier, because the Windows
  service does that.
