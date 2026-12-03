using AvrcpTakeover;

// avrcp-takeover broker --user-sid <SID>   the SYSTEM helper (started by a scheduled task)
// avrcp-takeover agent                     the AVRCP program in the session of the user
// avrcp-takeover selftest                  checks the protocol code, no Bluetooth
// avrcp-takeover status                    shows what the agent would see
string mode = args.Length > 0 ? args[0] : "";
if (mode is "selftest" or "status" or "") Native.AttachConsole(-1);
switch (mode)
{
    case "broker":
    {
        int i = Array.IndexOf(args, "--user-sid");
        if (i < 0 || i + 1 >= args.Length) { Console.Error.WriteLine("broker needs --user-sid <SID>"); return 2; }
        int l = Array.IndexOf(args, "--log");
        Log.Init(l >= 0 && l + 1 < args.Length ? args[l + 1]
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "avrcp-takeover", "broker.log"));
        return Broker.Run(args[i + 1]);
    }
    case "agent":
        Log.Init(Path.Combine(Config.Folder, "agent.log"));
        try { return new Agent(Config.Load()).Run(); }
        catch (Exception e) { Log.Write("agent crashed: " + e); return 3; }
    case "selftest":
        return SelfTest.Run();
    case "status":
    {
        var config = Config.Load();
        Console.WriteLine("config devices: " + string.Join(",", config.Devices));
        foreach (string path in DriverTransport.PresentInterfaces()) Console.WriteLine("connected AVRCP device: " + path);
        foreach (string a in config.Devices) Console.WriteLine($"playback device of {a}: {MediaWatcher.FindEndpoint(a) ?? "not found"}");
        Console.WriteLine("broker: " + BrokerClient.Send("STATUS"));
        var media = new MediaWatcher(config.Devices.FirstOrDefault() ?? "");
        MediaSnapshot s = MediaSnapshot.Empty;
        float peak = 0;
        for (int n = 0; n < 15; n++) { s = media.Poll(); peak = Math.Max(peak, media.LastPeak); Thread.Sleep(100); }
        Console.WriteLine($"sound meter: {(media.MeterReady ? "ready" : "not found")}");
        Console.WriteLine($"media: {s.Status}, sound level {peak:0.000}, \"{s.Title}\" by \"{s.Artist}\", {s.PositionMs}/{s.DurationMs} ms");
        return 0;
    }
    case "send":
        // For diagnosis: sends one command to the broker, for example "send STATUS".
        Native.AttachConsole(-1);
        Console.WriteLine(BrokerClient.Send(string.Join(' ', args.Skip(1))));
        return 0;
    default:
        Console.Error.WriteLine("usage: avrcp-takeover broker --user-sid <SID> | agent | selftest | status | send <command>");
        return 2;
}
