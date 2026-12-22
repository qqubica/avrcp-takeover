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

## From C# to Rust (2026-12-22)

The second design was a C# program (.NET 8) until 2026-12-22. It used much more memory than its work needs. The cause had two parts:

1. **Garbage.** The search for the amplifier in the registry makes about 80 KB of garbage each second. .NET derives the size at
   which it collects garbage from the L3 cache of the CPU. The test PC has 128 MB of L3 cache, and 20 to 50 MB of garbage stayed in the
   memory while the program only waited. A limit for the heap (`System.GC.HeapHardLimit` in the project file) repairs this part. It is
   in the commit before the Rust version.
2. **The runtime.** Without the garbage, about 8 MB of private memory and 10 MB of compiled code were left. No setting removes that.

Measured on the test PC (128 MB of L3 cache, Windows 11 build 26300) on 2026-12-22. Average, and the smallest and the largest value in
brackets, in MB:

| | C# | C# with the limit | Rust |
| --- | --- | --- | --- |
| Waiting, 75 min side by side: private bytes | 42 (9 to 56) | 12 (8 to 13) | 0.8 (0.7 to 0.8) |
| Waiting, the same run: working set | 65 (up to 79) | 35 (up to 36) | 5 |
| Connected, a session plays, 13 min: private bytes | 36 (22 to 46) | not measured | 4.2 (3.9 to 4.5) |
| Connected, the same run: working set | 84 (up to 97) | not measured | 25 |
| Waiting again after a connection, 15 min: private bytes | 21 (21 to 22), see below | not measured | 0.7 |

- The installed C# copy waited without a connection: 30 to 59 MB of private bytes in 3 hours, 47 MB on average. The value goes up and
  down with the collections. The column "Memory" of the Task Manager shows only the part in RAM: 21 to 51 MB in the same 3 hours.
- Longer connected runs of the Rust version had up to 6 MB: 4.7 to 5.1 MB with a new title and picture each 3 s (after the first five
  minutes, 23 min in all), and 6.0 MB after 27 min in which other test programs opened and closed media sessions. It is no leak of the
  program: after 60 titles and pictures the number of blocks in use was the same. The rest is free space inside the Windows heap, and
  the hand-over after the disconnect gives it back.
- The C# number of "waiting again" is too low. That run had a list with one fake device, and the test PC has 32 devices in its real list. The
  garbage comes from reading that list.
- The working set also has the pages of Windows DLLs that all processes share. Private bytes are what the program itself costs.

The Rust version does the same steps. Both versions ran with the same fake sessions (`tools/session-lab`), and their logs had
the same lines in the same order, except where Windows itself chooses the current session differently from run to run. The own session
is still made with a `MediaPlayer`, because the facts in [windows-internals.md](windows-internals.md) were found with it.

Not tried: C# with Native AOT. It also removes the runtime. It needs a compiler package from NuGet and other code for the COM
interfaces and the settings.

## The first design on Kuba's PC

2026-12-05, 13:22: the first design looks removed. `C:\Program Files\avrcp-takeover` does not exist, and no
scheduled task `AvrcpTakeoverAgent` or `AvrcpTakeoverBroker` is visible. This was checked without admin
rights, and it is not recorded who removed them. Until 2026-12-05 the notes said that both were still installed.
A query without admin rights can miss a task that an admin made. If the tasks still exist, remove them in an
elevated PowerShell: `uninstall.ps1 -OldVersion`.
