# History

## The first design (tag `first-design`, 2026-12-03)

A SYSTEM helper (scheduled task `AvrcpTakeoverBroker`) stopped the Windows service `BthAvctpSvc`. Then it
opened Microsoft's AVRCP transport driver with the identity of the service. An agent (scheduled task
`AvrcpTakeoverAgent`) spoke AVRCP itself. The name of the project comes from this design.

What worked in the one real run: the copied token opened the driver, and the control channel connected.
What is not known: whether the amplifier talks to the agent (no packet arrived in 2 s).

Why it failed: Windows removes the playback device of the amplifier when `BthAvctpSvc` stops (see
[windows-internals.md](windows-internals.md)). The program saw "device gone", started the service, and
repeated that each 19 s.

The driver facts (control codes, security descriptor, handle counting) are in `CLAUDE.md` of the commit with
the tag `first-design`.

An idea that was not tested: keep a driver handle open while the service stops, so the AVRCP channel does not
disconnect. It helps only if the disconnect removes the playback device, and not the stop of the service.

A note of 2026-11-26 says that a manual stop of the service "fixes the mute". The audio log of that day has
one gap of 78 s near that test. It is not known whether the stop caused the gap, or what ended it.

### Removing the first design

It was never released. If you installed it from the tag, remove it in a PowerShell opened with
"Run as administrator":

```
powershell -ExecutionPolicy Bypass -File uninstall.ps1 -OldVersion
```

This removes the two scheduled tasks and `C:\Program Files\avrcp-takeover`, and starts `BthAvctpSvc`.
The first design reads `%LOCALAPPDATA%\avrcp-takeover\config.json`. The second design reads
`settings.json` for this reason.

## The second design (2026-12-03)

The program keeps its own media session that says "playing". See [how-it-works.md](how-it-works.md).

## The first design on Kuba's PC

2026-12-05, 13:22: the first design looks removed. `C:\Program Files\avrcp-takeover` does not exist, and no
scheduled task `AvrcpTakeoverAgent` or `AvrcpTakeoverBroker` is visible. This was checked without admin
rights, and it is not recorded who removed them. Until 2026-12-05 the notes said that both were still installed.
A query without admin rights can miss a task that an admin made. If the tasks still exist, remove them in an
elevated PowerShell: `uninstall.ps1 -OldVersion`.
