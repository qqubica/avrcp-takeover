using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace AvrcpTakeover;

public sealed class Config
{
    /// <summary>Bluetooth addresses (12 hex digits) of the devices to take over.</summary>
    public string[] Devices { get; set; } = Array.Empty<string>();
    /// <summary>Wait this long after the device connects. The Windows service must finish the connection first.</summary>
    public int DelaySeconds { get; set; } = 15;
    /// <summary>false = only stop the Windows service (no remote control at all).</summary>
    public bool TakeOverAvrcp { get; set; } = true;
    public bool LogPackets { get; set; } = true;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "avrcp-takeover");

    public static Config Load()
    {
        string path = Path.Combine(Folder, "config.json");
        if (!File.Exists(path)) return new Config();
        return JsonSerializer.Deserialize<Config>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new Config();
    }
}

/// <summary>Runs in the session of the user. It owns the AVRCP conversation with the amplifier.</summary>
public sealed class Agent
{
    readonly Config _config;
    volatile bool _stop;
    volatile bool _serviceStoppedByUs;
    DriverTransport? _transport;

    public Agent(Config config) => _config = config;

    /// <summary>
    /// "Connected" means two things together: the driver interface of the device is present, and Windows
    /// shows an active playback device for it. The interface alone is not enough: Windows can keep it
    /// for a paired device that is switched off.
    /// </summary>
    static bool Connected(string path, string address) =>
        MediaWatcher.FindEndpoint(address) != null && DriverTransport.PresentInterfaces().Contains(path, StringComparer.OrdinalIgnoreCase);

    string? FindDevice(out string address)
    {
        address = "";
        foreach (string path in DriverTransport.PresentInterfaces())
            foreach (string a in _config.Devices)
                if (path.Contains(a, StringComparison.OrdinalIgnoreCase) && MediaWatcher.FindEndpoint(a) != null) { address = a; return path; }
        return null;
    }

    public int Run()
    {
        Log.Write($"agent start, devices: {string.Join(",", _config.Devices)}, delay {_config.DelaySeconds} s, AVRCP {_config.TakeOverAvrcp}");
        if (_config.Devices.Length == 0) { Log.Write("no device in config.json, nothing to do"); return 1; }
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Shutdown();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; _stop = true; };
        DateTime? seenSince = null;
        DateTime retryAfter = DateTime.MinValue;
        int failures = 0;
        bool givenUp = false;
        while (!_stop)
        {
            string? path = FindDevice(out string address);
            if (path == null) { seenSince = null; Thread.Sleep(1000); continue; }
            seenSince ??= DateTime.UtcNow;
            if (givenUp || (DateTime.UtcNow - seenSince.Value).TotalSeconds < _config.DelaySeconds || DateTime.UtcNow < retryAfter) { Thread.Sleep(500); continue; }
            var started = DateTime.UtcNow;
            bool good = false;
            var handle = Acquire(path);
            if (handle != null)
            {
                bool deviceGone = handle.IsInvalid ? WaitWhilePresentAndGuard(path, address) : Session(path, address, handle);
                // Start the Windows service again, so the next connection starts in the normal state of Windows.
                if (!_stop) RestoreService(deviceGone ? "device gone" : "session broke");
                good = deviceGone || DateTime.UtcNow - started > TimeSpan.FromMinutes(10);
            }
            if (_stop) break;
            if (good) failures = 0;
            else if (++failures >= 3)
            {
                // Each try stops the Windows service and drops the remote-control channel. Do not repeat that without end.
                givenUp = true;
                Log.Write("GAVE UP after 3 failures. The Windows service runs as normal. Restart the agent to try again.");
            }
            else retryAfter = DateTime.UtcNow.AddMinutes(2);
            seenSince = null;
        }
        Shutdown();
        return 0;
    }

    /// <summary>Returns the driver handle, an invalid handle for "service stopped, no AVRCP", or null for "nothing changed".</summary>
    SafeFileHandle? Acquire(string path)
    {
        string status = BrokerClient.Send("STATUS");
        Log.Write("device present, broker: " + status);
        if (!status.StartsWith("OK")) return null;
        bool running = !status.Contains("svc=Stopped");
        if (!_config.TakeOverAvrcp)
        {
            string r = BrokerClient.Send("STOPSVC");
            Log.Write("stop the Windows service only: " + r);
            if (!r.StartsWith("OK")) return null;
            _serviceStoppedByUs = true;
            return new SafeFileHandle(IntPtr.Zero, false);
        }
        string reply;
        if (running)
        {
            // First prove that the identity opens the driver. This changes nothing.
            reply = BrokerClient.Send("PREPARE " + path);
            Log.Write("prepare: " + reply);
            if (!reply.StartsWith("OK")) return null;
            reply = BrokerClient.Send("TAKEOVER " + path);
        }
        else reply = BrokerClient.Send("OPEN " + path);
        Log.Write("open: " + reply);
        _serviceStoppedByUs = true;
        if (reply.StartsWith("OK ") && long.TryParse(reply[3..], out long value))
            return new SafeFileHandle(new IntPtr(value), true);
        // The open failed. Start the Windows service again, so the state is the same as before.
        RestoreService("open failed");
        return null;
    }

    /// <summary>Returns true when the device went away.</summary>
    bool WaitWhilePresentAndGuard(string path, string address)
    {
        int missing = 0;
        while (!_stop && missing < 3)
        {
            missing = Connected(path, address) ? 0 : missing + 1;
            Guard();
            Thread.Sleep(1000);
        }
        return true;
    }

    void RestoreService(string reason)
    {
        if (!_serviceStoppedByUs) return;
        _serviceStoppedByUs = false;
        Log.Write($"{reason}, start the Windows service: {BrokerClient.Send("STARTSVC")}");
    }

    /// <summary>Windows starts its service again when a program asks for it. Stop it again.</summary>
    static void Guard()
    {
        string status = BrokerClient.Send("STATUS");
        if (status.Contains("svc=Running") || status.Contains("svc=StartPending"))
            Log.Write("the Windows service runs again, stop: " + BrokerClient.Send("STOPSVC"));
    }

    /// <summary>Returns true when the session ended because the device went away, false when it broke.</summary>
    bool Session(string path, string address, SafeFileHandle handle)
    {
        using var transport = new DriverTransport(handle);
        _transport = transport;
        var target = new AvrcpTarget { Log = Log.Write };
        var media = new MediaWatcher(address);
        var gate = new object();
        int mtu = 0;
        bool connected = false, ended = false;
        var keys = new System.Collections.Concurrent.BlockingCollection<RemoteKey>();
        target.KeyPressed = k => keys.Add(k);

        void Send(Outgoing o)
        {
            foreach (var packet in AvctpCodec.Build(o.Label, false, o.Pid, o.Payload, mtu, o.InvalidPid))
            {
                int error = transport.Write(packet);
                if (_config.LogPackets || error != 0) Log.Write($"tx {Log.Hex(packet)}{(error != 0 ? " error " + error : "")}");
            }
        }

        var reader = new Thread(() =>
        {
            var codec = new AvctpCodec();
            int lastError = 0;
            while (!_stop && !ended)
            {
                var packet = transport.Read(out int error);
                if (packet == null)
                {
                    if (error == Native.ErrorOperationAborted || error == 6) break;
                    if (error != lastError) { Log.Write("read error " + error); lastError = error; }
                    Thread.Sleep(500);
                    continue;
                }
                lastError = 0;
                if (_config.LogPackets) Log.Write("rx " + Log.Hex(packet));
                var message = codec.Feed(packet);
                if (message == null) continue;
                lock (gate)
                    foreach (var o in target.Handle(message)) Send(o);
            }
        }) { IsBackground = true, Name = "avrcp-reader" };
        var keyThread = new Thread(() =>
        {
            foreach (var k in keys.GetConsumingEnumerable()) media.Press(k);
        }) { IsBackground = true, Name = "avrcp-keys" };
        Log.Write("session start on " + path);
        var first = transport.ReadState(out int firstError);
        if (first != null)
        {
            connected = first.Value.Connected; mtu = first.Value.Mtu;
            Log.Write($"control channel {(connected ? "connected" : "not connected yet")}, MTU {mtu}, raw {first.Value.Raw}");
        }
        else Log.Write("first channel state error " + firstError);
        reader.Start();
        keyThread.Start();
        int tick = 0, stateErrors = 0, missing = 0;
        bool deviceGone = false;
        PlayStatus logged = (PlayStatus)255;
        while (!_stop)
        {
            if (tick % 10 == 0)
            {
                missing = Connected(path, address) ? 0 : missing + 1;
                if (missing >= 3) { deviceGone = true; Log.Write("device gone"); break; }
                var state = transport.ReadState(out int error);
                if (state == null)
                {
                    if (++stateErrors == 1) Log.Write("channel state error " + error);
                    if (stateErrors >= 5 && missing == 0) { Log.Write("the driver does not answer"); break; }
                }
                else
                {
                    stateErrors = 0;
                    if (state.Value.Connected != connected)
                    {
                        connected = state.Value.Connected;
                        mtu = state.Value.Mtu;
                        Log.Write($"control channel {(connected ? "connected" : "disconnected")}, MTU {mtu}, raw {state.Value.Raw}");
                        lock (gate) target.Reset();
                    }
                }
            }
            // The driver connects when the first handle opens. When that did not work in 5 s, ask one time.
            if (tick == 50 && !connected) Log.Write("still not connected, connect request: error " + transport.RequestConnect());
            if (tick % 20 == 10) Guard();
            var snapshot = media.Poll();
            lock (gate)
            {
                var due = target.UpdateMedia(snapshot);
                if (connected) foreach (var o in due) Send(o);
            }
            if (snapshot.Status != logged) { logged = snapshot.Status; Log.Write($"play state {logged}, \"{snapshot.Title}\""); }
            tick++;
            Thread.Sleep(100);
        }
        ended = true;
        keys.CompleteAdding();
        transport.CancelPending();
        reader.Join(2000);
        _transport = null;
        Log.Write("session end");
        return deviceGone || _stop;
    }

    void Shutdown()
    {
        _stop = true;
        var t = _transport;
        _transport = null;
        t?.Dispose();
        // Give the remote control back to Windows.
        RestoreService("agent exit");
    }
}
