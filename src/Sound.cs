using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace AvrcpTakeover;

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

public static class Endpoint
{
    /// <summary>
    /// Finds the active playback device whose properties contain the text (the Bluetooth address of the
    /// amplifier, or a part of a device name). Returns the endpoint ID, or null. "Active" means that the
    /// device is connected: Windows sets another state when the amplifier is off.
    /// </summary>
    public static string? Find(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return Search((_, props) => props.GetValueNames().Any(v => props.GetValue(v) is string s && s.Contains(text, StringComparison.OrdinalIgnoreCase)));
    }

    // PKEY_Device_EnumeratorName: "BTHENUM" for a classic Bluetooth audio device (A2DP).
    const string EnumeratorName = "{a45c254e-df1c-4efd-8020-67d146a850e0},24";

    /// <summary>
    /// Finds the active playback device of a Bluetooth amplifier, speaker or headphones (A2DP). Used when the
    /// settings name no device. Returns the endpoint ID, or null.
    /// </summary>
    public static string? FindBluetooth() =>
        Search((_, props) => props.GetValue(EnumeratorName) is string e && e.Equals("BTHENUM", StringComparison.OrdinalIgnoreCase));

    static string? Search(Func<string, RegistryKey, bool> match)
    {
        using var render = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
        if (render == null) return null;
        foreach (string name in render.GetSubKeyNames())
        {
            using var key = render.OpenSubKey(name);
            if (key?.GetValue("DeviceState") is not int state || state != 1) continue;
            using var props = key.OpenSubKey("Properties");
            if (props == null) continue;
            if (match(name, props)) return "{0.0.0.00000000}." + name;
        }
        return null;
    }
}

/// <summary>Reads the sound level that Windows sends to one playback device.</summary>
public sealed class SoundMeter
{
    IAudioMeterInformation? _meter;
    string? _endpoint;
    DateTime _nextOpen = DateTime.MinValue;

    public bool Ready => _meter != null;

    /// <summary>The level now, 0 to 1. Returns 0 when the meter is not available.</summary>
    public float Peak(string endpointId, DateTime now)
    {
        if (_endpoint != endpointId) { _meter = null; _endpoint = endpointId; _nextOpen = DateTime.MinValue; }
        if (_meter == null && now >= _nextOpen)
        {
            _nextOpen = now.AddSeconds(2);
            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorClass();
                if (enumerator.GetDevice(endpointId, out var device) == 0)
                {
                    var iid = typeof(IAudioMeterInformation).GUID;
                    if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out object meter) == 0)
                    {
                        _meter = (IAudioMeterInformation)meter;
                        Log.Write("sound meter on " + endpointId);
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
}
