# How the program works

The program has its own media session in Windows. That session says "playing" while the PC sends sound to
the Bluetooth device, and the program keeps it the "current" session. Windows reports the state of the
current session to the Bluetooth device. The reasons are in [windows-internals.md](windows-internals.md).

## The parts

One exe (Rust, no runtime to install, no admin rights):

- `run`: the program. One instance for each user (mutex). It starts from the `Run` registry key of the user.
  The installer puts it in `%LOCALAPPDATA%\Programs\avrcp-takeover`.
- `selftest`: 71 checks of the rules and of the settings file, without Windows media.
- `status`: what the program sees now.

Source files in `src/`:

| File | Content |
| --- | --- |
| `main.rs` | The three commands. |
| `proxy.rs` | The main loop (`Proxy::run`) and what happens with a button press (`on_button`). |
| `logic.rs` | The rules, without Windows calls: `MediaLogic`, `RetakePolicy`, `connect_guard_covers`, `StopAnswer`, `route_button`. |
| `own_session.rs` | The own media session (`SystemMediaTransportControls` of a `MediaPlayer`). |
| `sessions.rs` | The sessions of other programs (`GlobalSystemMediaTransportControlsSessionManager`). |
| `sound.rs` | Finds the playback device of the amplifier and reads its peak meter. |
| `config.rs` | The settings file. |
| `selftest.rs` | The checks of `selftest`. |
| `moment.rs`, `log.rs` | The clock and the log file. |

`build.rs` gives the linker the icon, the version and the list of DLLs that load late (see "Memory").

`tools/session-lab` is a test tool: fake sessions, a watcher of the current session, a silent tone. It is not
installed. See [testing.md](testing.md).

## One pass of the loop

The loop runs each 100 ms (`Proxy::run`).

1. The amplifier counts as connected when Windows shows an **active** playback device that matches the
   settings: a Bluetooth address or a part of the device name. With no device in the settings, any active
   classic Bluetooth playback device (A2DP, enumerator `BTHENUM`) matches. If no device matches: no own
   session, nothing else. 10 s after a disconnect the program starts itself again (see "Memory").
2. No session of another program: no own session. Windows has no "paused" to send then.
3. The state of the own session is "playing" when sound goes to the amplifier (peak meter, hold 5 s) or
   another session plays. Else it is "paused".
4. The own session is not the current one for 1.2 s while it plays: the program makes a **new** own session.
   Only a new session takes "current" from a session that still plays. If the new session does not become
   current, the program tries again each 2.5 s. After 8 tries it tries each 30 s. The count starts again when
   the own session is removed.
5. A button press on the own session (media key, media panel, amplifier remote) goes to another session
   (`route_button`). If a session plays, it gets "pause". If no session plays, the session that played last
   gets "play" or "pause".
6. A "stop" press in the first 20 s after the amplifier connects gets a special answer (`connect_guard_covers`,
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

## Memory

The program runs all day and waits most of it, so it must be small while it waits.

- **Waiting for the amplifier:** the program reads the list of playback devices in the registry each second, and nothing else. It has
  0.7 MB of private memory. The DLLs of COM, WinRT and the shell are not in the process: `build.rs` tells the linker to load
  them at their first call (`/DELAYLOAD`), and the first call is in `prepare_media`, after the amplifier connects.
- **Connected:** about 4 MB. Nearly all of it belongs to Windows: the list of sessions, the sound meter, and the
  `MediaPlayer` that carries the own session.
- **Waiting again:** the program cannot give these 4 MB back. Windows keeps its media DLLs in the process, and each closed
  `MediaPlayer` leaves something behind ([windows-internals.md](windows-internals.md)). Only the end of the process frees it. So 10 s
  after the amplifier disconnects, the program starts itself again with the option `--goes-on`, and the old process ends
  (`hand_over` in `main.rs`). The new process does not write the first lines of the log again. An amplifier that connects in this
  moment counts as connected at that moment, as always. The new process also reads the settings file again.
  When the new process cannot start (for example, the settings file is broken), the old one goes on and writes
  `the program could not start again to free its memory` to the log. It tries again after the next connection.

Before a change, measure both states. "Private bytes" (`PrivateMemorySize64` in PowerShell) is the number that the program
costs. The working set also counts the pages of the Windows DLLs, which all processes share. The numbers of the C# version, and why it
used so much more, are in [history.md](history.md).

## Not done on purpose

- The play position.
- Anything that sends AVRCP. The Windows volume still sets the volume of the amplifier, because the Windows
  service does that.
