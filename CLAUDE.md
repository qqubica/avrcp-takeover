# avrcp-takeover

Own git repository since 2026-12-03: `qqubica/avrcp-takeover` (private). Commit in this folder; the
workspace root ignores it. The commits from before were copied from the workspace history with new hashes.

A Windows program for the Denon PMA-150H amplifier (Bluetooth address `0005CDB05FC9`).

**The fault it removes:** two videos play in Chrome, the user pauses one, and the amplifier goes silent.
Chrome reports "Paused" for its media session. The Windows service `BthAvctpSvc` sends that state to
the amplifier over AVRCP, and the amplifier mutes its Bluetooth input (confirmed 2026-11-26).

**How (second design, 2026-12-03):** the program has its own media session in Windows. That session says
"playing" while the PC sends sound to the amplifier (rule in `MediaLogic`), and the program keeps it the
"current" session, which is the one that Windows reports to the amplifier. It changes nothing in Windows.
The name of the project is from the first design; the program does not take AVRCP over any more.

**Status (2026-12-03): installed for Kuba's user and running. Tested with fake sessions only. NOT confirmed
with the amplifier** (it was not connected during the work). Not reviewed by Kuba.
The first real use is the test. Read `%LOCALAPPDATA%\avrcp-takeover\proxy.log` after it.

## Parts (one exe, C#, .NET 8, no packages, no admin)

- `run`: the program. One instance for each user (mutex). Starts from the `Run` registry key of the user.
  Installed in `%LOCALAPPDATA%\Programs\avrcp-takeover`. Settings in `settings.json` (see `README.md`).
- `selftest`: 27 checks of the rules (`MediaLogic`, `RetakePolicy`, `ButtonRouter`), without Windows media.
- `status`: what the program sees now.
- `tools/session-lab`: test tool (fake sessions, watcher of the "current" session, silent tone). Not installed.

One pass of the loop (each 100 ms, `Proxy.Run`):

1. The amplifier counts as connected when Windows shows an **active** playback device with the Bluetooth
   address. If not: no own session, nothing else.
2. No session of another program: no own session. Windows has no "paused" to send then.
3. Own session state = "playing" when sound goes to the amplifier (peak meter, hold 5 s) or another session
   plays; else "paused".
4. Own session is not the current one for 1.2 s while it plays: make a **new** own session (see the facts).
5. A button press on the own session (media key, media panel, amplifier remote) goes to another session
   (`ButtonRouter`): pause the one that plays; if none plays, toggle the one that played last.
6. Two log lines show the danger. `WARNING sound plays and the current session (...) does not play`: the
   state in which the amplifier can go silent lasted longer than one poll (200 ms); the next line gives how long.
   `EXPOSED the current session (...) stopped playing`: a session of another program paused while it was the
   current one and the own session played. Windows moves "current" to the own session in less than 16 ms then,
   which the poll cannot see. Whether the amplifier gets "paused" in that moment is not known.

## Facts about Windows that this depends on (found 2026-12-03, build 26300.9974)

From tests and from the public symbols of `BthAvctpSvc.dll` and `npsm.dll`
(`cdbX64 -z <file> -y srv*<cache>*https://msdl.microsoft.com/download/symbols`).
Nothing here is documented by Microsoft. **Check them again after a large Windows update.**

- `BthAvctpSvc` reads the media state from the Now Playing Session Manager (class `NpsmMediaController`,
  interfaces `INowPlayingSessionManager`, `INowPlayingSession`). That is the same list as the public API
  `GlobalSystemMediaTransportControlsSessionManager`.
- The Bluetooth part gets the **current** session and no other: `npsm!CNowPlayingSessionManager::_NotifyBluetoothMediaStack`
  acts on two events only. Event 1 (the current session changed, fired by `_EvaluateCurrentSession`) gives the
  data source of the new current session to `AvrcpMediaBridgeClient::RegisterDataSource`. Event 2 with no
  session left gives it an empty one. A session that is added or removed and is not the current one does not
  reach Bluetooth. Read from the code, not proven with the amplifier. The fault fits it.
- The current session is chosen in `npsm!CNowPlayingSessionManager::_EvaluateCurrentSession`, called on each
  state change: (1) a session "in interaction" wins; (2) else a playing session wins, and among playing
  sessions the one that became current last (time in whole seconds); (3) else the same among the others.
- Seen in tests (`tools/session-lab`, 15 runs):
  - The current session pauses and another session plays: the current session moves to the playing one in
    less than 16 ms. This happened each time.
  - A session that starts to play takes "current" from a playing session in some runs and not in others.
  - Pause then play, "Changing" then play, play again, and a Play command to the own session did **not**
    take "current" back. A **new** session that plays took it each time (9 of 9).
  - A command to another session through the public API (`TryPauseAsync`) does not change the current session.
  - A new session of the same program replaces the old one in the list; for about 15 ms the list has neither.
- Chrome can have two sessions with the same name `Chrome` (seen once).
- **Stopping `BthAvctpSvc` removes the playback device of the amplifier** (audio event 65: state 8 about
  30 ms after the stop, 4 of 4; state 1 again 0.85, 1.09 and 0.85 s after the service started; after the
  fourth start the device did not come back, and the amplifier was still not connected at 16:02, cause
  not known). This is why the first design failed: it stopped the service, saw "device gone", started the
  service, and repeated that each 19 s.
  The note of 2026-11-26 says that a manual stop "fixes the mute". The audio log of that day has one gap of
  78 s (14:30:47 to 14:32:05) near that test. It is not known whether the stop caused the gap, or what ended it.
- **Never disable `BthAvctpSvc` and never change its binary or its registry key** (with the service disabled
  the amplifier could not connect, 2026-11-26).

## The first design (tag `first-design`)

A SYSTEM helper (scheduled task `AvrcpTakeoverBroker`) stopped `BthAvctpSvc` and opened Microsoft's AVRCP
transport driver with the identity of the service; an agent (task `AvrcpTakeoverAgent`) spoke AVRCP.
What worked in the one real run: the copied token opened the driver, the control channel connected.
What is not known: whether the amplifier talks to the agent (no packet arrived in 2 s).
The driver facts (control codes, security descriptor, handle counting) are in `CLAUDE.md` of that commit.
An idea that was not tested: keep a driver handle open while the service stops, so the AVRCP channel does not
disconnect. It helps only if the disconnect removes the playback device, and not the stop of the service itself.

**Its two scheduled tasks and its files in `C:\Program Files\avrcp-takeover` are still installed**
(2026-12-03; removal needs admin: `uninstall.ps1 -OldVersion`). The old agent is harmless while
`%LOCALAPPDATA%\avrcp-takeover\config.json` has an empty `devices` list. **Do not put a device back in
`config.json`.** The new program reads `settings.json` for this reason.

## Open points for the first real use

- Does the amplifier stay on when one of two videos pauses?
- Compare the `EXPOSED` and `WARNING` lines of the log with the moments at which Kuba heard a gap. A log
  without these lines does not prove that the amplifier got no "paused". If the amplifier mutes at
  `EXPOSED` moments, shorten the wait in `RetakePolicy` (1.2 s) or find the "in interaction" call.
- Does the amplifier react when the own session becomes current (a new title, a short gap)?
- Kuba also reported a delay between play and sound from the amplifier (2026-12-03, with the first version
  running). Not explained. Ask whether it is still there with the first version stopped.
- If the amplifier mutes while the own session is current and plays: the assumption about the current
  session is wrong. Then look at what `NpsmMediaController::UpdateDataSource` reads.

## Ready-made alternatives (searched 2026-12-03)

- No ready program was found that keeps a media session "playing" for a Bluetooth amplifier.
- Chrome switch `--disable-features=HardwareMediaKeyHandling` (on the shortcut): Chrome then makes no
  media session in Windows, so no "Paused" from Chrome reaches the amplifier. Reported to fix this fault
  for a Sonos speaker. The feature is still in Chromium `media/base/media_switches.cc` (main, 2026-12-03;
  installed Chrome 158). Cost: media keys, the media panel and the amplifier remote do not control Chrome.
  A paused session of another program (Spotify) can then be the current one. Not tested here.
- Firefox: `media.hardwaremediakeys.enabled = false` in `about:config` (same effect, Mozilla support thread).
- "Remote Control" service off in the device properties of the amplifier: reported to stop the mute, but the
  speaker's own play button then muted it for good (Factorio forum). Not recommended.

## Rules

- Tests with fake sessions run only while the amplifier is **not** connected (`session-lab` checks this).
  Recipe: settings file with `devices: ["Realtek Digital Output"]` (assumed: nothing is connected to that output; the tone is at -60 dBFS),
  `SessionLab tone "Realtek Digital" 20`, the program with `run --settings <file> --log <file>` (stop the
  installed copy first: one instance only), `SessionLab watch 20`, `SessionLab session exp.chrome "FAKE REACT" "2,P,4,S,3"`.
  For button tests add `ignore: ["Chrome", "Spotify.exe"]`, or the press goes to Kuba's real video.
- Do not create the fault for a test while Kuba listens. Reading the log is enough.
- Not done on purpose: play position, and anything that sends AVRCP. The volume of Windows still sets the
  volume of the amplifier, because the Windows service does that.
- Build: `build.ps1`. Install: `install.ps1` (no admin; it stops and starts only the copy in the install folder).
- In a bash command, `$_` inside double quotes is expanded by bash. Put PowerShell code that uses `$_` in a `.ps1` file.
- Analytics: not a website; none.
