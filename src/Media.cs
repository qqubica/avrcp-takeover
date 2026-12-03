using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Media.Control;

namespace AvrcpTakeover;

/// <summary>
/// The rule that removes the mute fault. The play state for the amplifier follows the sound,
/// not the state of one media session: while the PC sends sound, the state is "playing".
/// </summary>
public sealed class MediaLogic
{
    readonly TimeSpan _hold;
    DateTime _lastAudible = DateTime.MinValue;

    public MediaLogic(double holdSeconds = 3) => _hold = TimeSpan.FromSeconds(holdSeconds);

    public PlayStatus Decide(DateTime now, bool audible, bool anySessionPlaying, bool haveSession)
    {
        if (audible) _lastAudible = now;
        if (now - _lastAudible < _hold || anySessionPlaying) return PlayStatus.Playing;
        return haveSession ? PlayStatus.Paused : PlayStatus.Stopped;
    }
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
internal class MMDeviceEnumeratorClass { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
}

[ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float peak);
}

/// <summary>Reads the sound level of the amplifier's output and the media sessions of Windows.</summary>
public sealed class MediaWatcher
{
    readonly string _btAddress;
    readonly MediaLogic _logic = new();
    IAudioMeterInformation? _meter;
    string? _meterEndpoint;
    DateTime _nextMeterSearch = DateTime.MinValue, _nextSessionPoll = DateTime.MinValue;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    GlobalSystemMediaTransportControlsSession? _session;
    bool _anyPlaying;
    string _title = "", _artist = "", _album = "";
    uint? _duration, _position;

    /// <summary>The last sound level, 0 to 1. For diagnosis.</summary>
    public float LastPeak { get; private set; }
    public bool MeterReady => _meter != null;

    public MediaWatcher(string btAddress) => _btAddress = btAddress;

    /// <summary>Finds the active playback device of this Bluetooth address. Returns the endpoint ID, or null.</summary>
    public static string? FindEndpoint(string btAddress)
    {
        using var render = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
        if (render == null) return null;
        foreach (string name in render.GetSubKeyNames())
        {
            using var key = render.OpenSubKey(name);
            if (key?.GetValue("DeviceState") is not int state || state != 1) continue;
            using var props = key.OpenSubKey("Properties");
            if (props == null) continue;
            foreach (string value in props.GetValueNames())
                if (props.GetValue(value) is string text && text.Contains(btAddress, StringComparison.OrdinalIgnoreCase))
                    return "{0.0.0.00000000}." + name;
        }
        return null;
    }

    float Peak(DateTime now)
    {
        if (_meter == null && now >= _nextMeterSearch)
        {
            _nextMeterSearch = now.AddSeconds(2);
            try
            {
                string? id = FindEndpoint(_btAddress);
                if (id != null)
                {
                    var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorClass();
                    if (enumerator.GetDevice(id, out var device) == 0)
                    {
                        var iid = typeof(IAudioMeterInformation).GUID;
                        if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out object meter) == 0)
                        {
                            _meter = (IAudioMeterInformation)meter;
                            _meterEndpoint = id;
                            Log.Write("sound meter on " + id);
                        }
                    }
                }
            }
            catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write("sound meter: " + e.Message); }
        }
        if (_meter == null) return 0;
        if (_meter.GetPeakValue(out float peak) != 0)
        {
            Log.Write("sound meter lost");
            _meter = null;
            return 0;
        }
        return peak;
    }

    void PollSessions()
    {
        try
        {
            _manager ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();
            var sessions = _manager.GetSessions();
            GlobalSystemMediaTransportControlsSession? playing = null;
            foreach (var s in sessions)
                if (s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) { playing = s; break; }
            var current = _manager.GetCurrentSession();
            bool currentPlays = current?.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            _anyPlaying = playing != null;
            _session = currentPlays ? current : playing ?? current;
            if (_session == null) { _title = _artist = _album = ""; _duration = _position = null; return; }
            var p = _session.TryGetMediaPropertiesAsync().AsTask().GetAwaiter().GetResult();
            _title = p?.Title ?? ""; _artist = p?.Artist ?? ""; _album = p?.AlbumTitle ?? "";
            var t = _session.GetTimelineProperties();
            double end = t?.EndTime.TotalMilliseconds ?? 0, pos = t?.Position.TotalMilliseconds ?? 0;
            _duration = end > 0 && end < uint.MaxValue ? (uint)end : null;
            _position = _duration != null && pos >= 0 && pos < uint.MaxValue ? (uint)pos : null;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            _manager = null; _session = null; _anyPlaying = false;
        }
    }

    /// <summary>Call this about ten times each second.</summary>
    public MediaSnapshot Poll()
    {
        var now = DateTime.UtcNow;
        LastPeak = Peak(now);
        bool audible = LastPeak > 0.0002f;
        if (now >= _nextSessionPoll)
        {
            _nextSessionPoll = now.AddSeconds(1);
            PollSessions();
        }
        var status = _logic.Decide(now, audible, _anyPlaying, _session != null);
        return new MediaSnapshot(status, _title, _artist, _album, _duration, _position);
    }

    /// <summary>Does what a button of the amplifier asks.</summary>
    public void Press(RemoteKey key)
    {
        Log.Write("remote key " + key);
        try
        {
            var s = _session;
            bool done = false;
            if (s != null)
                done = key switch
                {
                    RemoteKey.Play => s.TryPlayAsync().AsTask().GetAwaiter().GetResult(),
                    RemoteKey.Pause => s.TryPauseAsync().AsTask().GetAwaiter().GetResult(),
                    RemoteKey.Stop => s.TryStopAsync().AsTask().GetAwaiter().GetResult(),
                    RemoteKey.Next => s.TrySkipNextAsync().AsTask().GetAwaiter().GetResult(),
                    RemoteKey.Previous => s.TrySkipPreviousAsync().AsTask().GetAwaiter().GetResult(),
                    _ => false,
                };
            if (done) return;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
        byte vk = key switch
        {
            RemoteKey.Play or RemoteKey.Pause => 0xB3, RemoteKey.Stop => 0xB2, RemoteKey.Next => 0xB0, RemoteKey.Previous => 0xB1,
            RemoteKey.VolumeUp => 0xAF, RemoteKey.VolumeDown => 0xAE, _ => 0xAD,
        };
        Native.keybd_event(vk, 0, 0, UIntPtr.Zero);
        Native.keybd_event(vk, 0, 2, UIntPtr.Zero);
    }
}
