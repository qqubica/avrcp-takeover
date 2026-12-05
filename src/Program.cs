using AvrcpTakeover;

// avrcp-takeover run [--settings <file>] [--log <file>]   the program (no window); one instance for each user
//     --connected-now   for tests: the device that is there at the start counts as connected at the start
// avrcp-takeover selftest                                 checks the rules, no Bluetooth
// avrcp-takeover status                                   shows what the program sees now
string mode = args.Length > 0 ? args[0] : "";
string Option(string name, string fallback)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
}
if (mode is "selftest" or "status" or "") Native.AttachConsole(-1);
switch (mode)
{
    case "run":
    {
        using var single = new Mutex(true, @"Local\avrcp-takeover", out bool first);
        Log.Init(Option("--log", Path.Combine(Config.Folder, "proxy.log")));
        if (!first) { Log.Write("a second start: the program runs already, exit"); return 0; }
        // Windows shows this name as the owner of the session, and the program finds its own session by it.
        Native.SetCurrentProcessExplicitAppUserModelID(Proxy.OwnId);
        try { return new Proxy(Config.Load(Option("--settings", Config.DefaultPath)), args.Contains("--connected-now")).Run(); }
        catch (Exception e) { Log.Write("crashed: " + e); return 3; }
    }
    case "selftest":
        return SelfTest.Run();
    case "status":
    {
        var config = Config.Load(Option("--settings", Config.DefaultPath));
        Console.WriteLine("devices in the settings: " + Config.Describe(config.Devices));
        bool runs = Mutex.TryOpenExisting(@"Local\avrcp-takeover", out var m);
        m?.Dispose();
        Console.WriteLine("program: " + (runs ? "runs" : "does not run"));
        var meter = new SoundMeter();
        foreach (string d in config.Devices.Length > 0 ? config.Devices : new[] { "" })
        {
            string? id = d.Length > 0 ? Endpoint.Find(d) : Endpoint.FindBluetooth();
            Console.WriteLine($"playback device of {(d.Length > 0 ? d : "any Bluetooth device")}: {id ?? "not connected"}");
            if (id == null) continue;
            float peak = 0;
            for (int n = 0; n < 15; n++) { peak = Math.Max(peak, meter.Peak(id, DateTime.UtcNow)); Thread.Sleep(100); }
            Console.WriteLine($"sound level in 1.5 s: {peak:0.0000}{(meter.Ready ? "" : " (no meter)")}");
        }
        var watcher = new SessionWatcher(Proxy.OwnId, config.Ignore);
        var s = watcher.Poll(DateTime.UtcNow);
        Console.WriteLine("sessions of other programs: " + s.Describe());
        Console.WriteLine("current session: " + (watcher.IsOwn(s.CurrentId) ? "own" : s.CurrentId.Length > 0 ? s.CurrentId : "none"));
        return 0;
    }
    default:
        Console.Error.WriteLine("usage: avrcp-takeover run [--settings <file>] [--log <file>] | selftest | status");
        return 2;
}
