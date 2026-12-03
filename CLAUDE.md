# avrcp-takeover

A Windows program that takes the Bluetooth remote-control conversation (AVRCP) with one device away
from Windows. It exists for the Denon PMA-150H amplifier (Bluetooth address `0005CDB05FC9`).

**The fault it removes:** two videos play in Chrome, the user pauses one, and the amplifier goes silent.
Chrome reports "Paused" for its one media session. The Windows service `BthAvctpSvc` sends that state to
the amplifier over AVRCP, and the amplifier mutes its Bluetooth input (confirmed 2026-11-26).
This program reports "playing" while the PC sends sound to the amplifier (rule in `MediaLogic`).

**Status (2026-12-03): built and self-tested; NOT run against the amplifier.** Every step that needs
SYSTEM rights is untested, because the session that wrote it had no admin rights. The first installed
run is the test. Read `%LOCALAPPDATA%\avrcp-takeover\agent.log` after it. Not reviewed by Kuba.

## Parts (one exe, C#, .NET 8, no packages)

- `broker` (SYSTEM, scheduled task `AvrcpTakeoverBroker`): stops or starts `BthAvctpSvc`, opens the
  driver with the identity of that service, and gives the handle to the agent. Named pipe
  `avrcp-takeover-broker`, open to SYSTEM and to one user SID. It accepts only AVRCP transport paths.
- `agent` (the user, scheduled task `AvrcpTakeoverAgent`, no admin): the AVRCP target. It answers the
  amplifier, reads the sound level and the Windows media sessions, and does what the remote buttons ask.
- `selftest`: 35 checks of the protocol code and of the play-state rule, without Bluetooth.
- `status`, `send <command>`: diagnosis, no admin.

"Connected" means: the driver interface is present AND Windows shows an active playback device for the
Bluetooth address. The interface alone stays present when the amplifier is off (seen 2026-12-03), so it
must not be used alone.

Sequence for one connection: the device connects → wait `delaySeconds` (Windows needs its service to finish
the connection) → `PREPARE` (open the driver while the service still runs; this proves the identity and
changes nothing) → `TAKEOVER` (stop the service, open the driver) → AVRCP session. Each 2 s the agent
checks that the service did not start again. When the device goes away or the agent exits, the agent
starts the service again, so each connection begins in the normal state of Windows.
After 3 failures in a row the agent stops trying until it restarts (log line `GAVE UP`), because each
try stops the Windows service and drops the remote-control channel.

## Facts about Windows that this depends on (found 2026-12-03, driver 10.0.26100.9818)

They come from the public symbols and the code of `Microsoft.Bluetooth.AvrcpTransport.sys` and
`BthAvctpSvc.dll` (`cdbX64 -z <file> -y srv*<cache>*https://msdl.microsoft.com/download/symbols`).
Nothing here is documented by Microsoft. **Check them again after a large Windows update.**

- The driver does L2CAP only. AVCTP and AVRCP are done in user mode by `BthAvctpSvc`.
- Device interface class `{bc03ba80-efb5-4149-9cdd-0d1074a940e1}`, one instance for each connected
  AVRCP device (on the `BTHENUM\{0000110e-...}` node of the Denon).
- Control codes (buffered): `0x414004` read-queue config (in: u16 depth; the service uses 10),
  `0x414008` read channel state (in: u32 channel; out: u32 channel, u16, u16 = the two MTUs, u8 connected),
  `0x41400C` read channel event (out: 17 bytes, layout not decoded; the agent polls the state instead),
  `0x414010` read channel data (in: u32 channel; stays pending), `0x414014` write channel data
  (in: u32 channel, u32 length, data), `0x414404` connect and `0x414408` disconnect (in: u32 channel).
  Channel 1 = control, 2 = browsing.
- The driver opens only for a token that holds the SID of the service `BthAvctpSvc`
  (`S-1-5-80-1264790548-4164306546-4160824920-750804445-3452039388`; function `IsCallingProcess`,
  hard-coded security descriptor). A normal user gets error 5 (tested). The broker copies the token of
  the running service; the second way is `LogonUserExExW` with the SID as an extra group.
- First handle opens → the driver connects the channel. Last handle closes → the driver disconnects it.
  A close that is not the last one does nothing (`EvtFileClose` counts the handles), so `PREPARE` is safe.
- `BthAvctpSvc` also publishes the A2DP and AVRCP SDP records and hosts WinRT classes
  (`Microsoft.Bluetooth.Audio.Interface.Internal.*`). So Windows can start it again at any time.
  **Never disable it and never change its binary or its registry key** (with the service disabled the
  amplifier could not connect, 2026-11-26).
- Windows 11 here writes no event 7036 for this service, so an event trigger cannot see it start.

## Open points for the first real run

- Does the copied token open the driver (`prepare: OK` in the log)?
- Does the amplifier talk to the agent after the takeover (`rx` lines)? The SDP record of the stopped
  service may be gone; if the amplifier needs it, the agent must publish its own record.
- Does one read return exactly one L2CAP packet? The `rx` lines show it.
- Does the amplifier stay connected for hours with the service stopped?

## Rules

- AVRCP byte layouts come from a reference (Google Bumble: `avctp.py`, `avc.py`, `avrcp.py`), not from
  memory. Add a self-test vector for each new message.
- Not done on purpose: volume sync (Windows volume → amplifier volume). With the service stopped, the
  Windows volume is a software volume. Do not add `SetAbsoluteVolume` without a plan against double
  attenuation.
- Do not create the fault for a test while Kuba listens. Reading the log is enough.
- Build: `build.ps1` (no admin). Install and uninstall need an elevated PowerShell. Uninstall keeps the
  logs and the settings (`-Purge` deletes them).
- Tested without admin (2026-12-03): self-test; `status`; the helper's path filter; the agent's
  "change nothing" path when the helper cannot get the identity or does not run.
- Analytics: not a website; none.
