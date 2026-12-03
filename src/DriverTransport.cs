using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace AvrcpTakeover;

/// <summary>
/// The user-mode interface of Microsoft.Bluetooth.AvrcpTransport.sys (Windows 11, driver 10.0.26100.9818).
/// It is not documented. The facts below come from the driver's public symbols and its code:
///   interface class {bc03ba80-efb5-4149-9cdd-0d1074a940e1}, one instance for each connected AVRCP device
///   0x414008 read channel state   in: u32 channel            out: u32 channel, u16 mtu, u16 mtu, u8 connected
///   0x414010 read channel data    in: u32 channel            out: one L2CAP packet (the call stays pending until data comes)
///   0x414014 write channel data   in: u32 channel, u32 length, data
///   0x414404 connect the channel  in: u32 channel            (the driver calls it a test request)
///   channel 1 = control (PSM 0x17), channel 2 = browsing (PSM 0x1B)
/// The driver handles L2CAP only. AVCTP and AVRCP are the work of the caller.
/// The driver lets a caller open it only when the caller's token holds the SID of the service BthAvctpSvc.
/// When the last handle closes, the driver disconnects the channel. When the first handle opens, it connects.
/// </summary>
public sealed unsafe class DriverTransport : IDisposable
{
    public static readonly Guid InterfaceClass = new("bc03ba80-efb5-4149-9cdd-0d1074a940e1");
    const uint IoctlReadState = 0x414008, IoctlReadData = 0x414010, IoctlWriteData = 0x414014, IoctlConnect = 0x414404;
    public const uint ControlChannel = 1;

    readonly SafeFileHandle _handle;
    readonly object _writeGate = new();

    public DriverTransport(SafeFileHandle handle) => _handle = handle;

    public readonly record struct ChannelState(bool Connected, int Mtu, string Raw);

    /// <summary>The device interface paths of the AVRCP devices that are connected now.</summary>
    public static List<string> PresentInterfaces()
    {
        var guid = InterfaceClass;
        var result = new List<string>();
        if (Native.CM_Get_Device_Interface_List_SizeW(out int length, ref guid, null, 0) != 0 || length <= 1) return result;
        var buffer = new char[length];
        if (Native.CM_Get_Device_Interface_ListW(ref guid, null, buffer, length, 0) != 0) return result;
        result.AddRange(new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries));
        return result;
    }

    public static SafeFileHandle Open(string path) =>
        Native.CreateFileW(path, Native.GenericRead | Native.GenericWrite, 3, IntPtr.Zero, Native.OpenExisting, Native.FlagOverlapped | Native.AttributeNormal, IntPtr.Zero);

    /// <summary>Returns the Win32 error code, 0 for success.</summary>
    int Ioctl(uint code, ReadOnlySpan<byte> input, Span<byte> output, out int returned, int timeoutMs)
    {
        returned = 0;
        IntPtr ev = Native.CreateEventW(IntPtr.Zero, true, false, IntPtr.Zero);
        var ov = (NativeOverlapped*)NativeMemory.AllocZeroed((nuint)sizeof(NativeOverlapped));
        try
        {
            ov->EventHandle = ev;
            fixed (byte* pin = input)
            fixed (byte* pout = output)
            {
                int got = 0;
                try
                {
                    if (Native.DeviceIoControl(_handle, code, pin, input.Length, pout, output.Length, &got, ov)) { returned = got; return 0; }
                    int error = Marshal.GetLastWin32Error();
                    if (error != Native.ErrorIoPending) return error;
                    if (Native.WaitForSingleObject(ev, timeoutMs) != 0) Native.CancelIoEx(_handle, ov);
                    if (Native.GetOverlappedResult(_handle, ov, &got, true)) { returned = got; return 0; }
                    return Marshal.GetLastWin32Error();
                }
                catch (ObjectDisposedException) { return 6; }
            }
        }
        finally
        {
            NativeMemory.Free(ov);
            Native.CloseHandle(ev);
        }
    }

    public ChannelState? ReadState(out int error)
    {
        Span<byte> input = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(input, ControlChannel);
        Span<byte> output = stackalloc byte[16];
        error = Ioctl(IoctlReadState, input, output, out int n, 3000);
        if (error != 0 || n < 9) return null;
        int a = BinaryPrimitives.ReadUInt16LittleEndian(output[4..]), b = BinaryPrimitives.ReadUInt16LittleEndian(output[6..]);
        int mtu = a > 0 && b > 0 ? Math.Min(a, b) : Math.Max(a, b);
        return new ChannelState(output[8] != 0, mtu, Log.Hex(output[..n]));
    }

    /// <summary>Waits for one packet from the amplifier. Returns null on error.</summary>
    public byte[]? Read(out int error)
    {
        Span<byte> input = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(input, ControlChannel);
        var output = new byte[4096];
        error = Ioctl(IoctlReadData, input, output, out int n, Timeout.Infinite);
        return error == 0 ? output[..n] : null;
    }

    public int Write(ReadOnlySpan<byte> packet)
    {
        var input = new byte[8 + packet.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(input, ControlChannel);
        BinaryPrimitives.WriteUInt32LittleEndian(input.AsSpan(4), (uint)packet.Length);
        packet.CopyTo(input.AsSpan(8));
        lock (_writeGate) return Ioctl(IoctlWriteData, input, Span<byte>.Empty, out _, 5000);
    }

    /// <summary>Asks the driver to connect the control channel. Returns the Win32 error code, 0 for success.</summary>
    public int RequestConnect()
    {
        Span<byte> input = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(input, ControlChannel);
        return Ioctl(IoctlConnect, input, Span<byte>.Empty, out _, 5000);
    }

    /// <summary>Ends a waiting Read from another thread.</summary>
    public void CancelPending()
    {
        try { if (!_handle.IsClosed) Native.CancelIoEx(_handle, null); } catch (ObjectDisposedException) { }
    }

    public void Dispose()
    {
        CancelPending();
        _handle.Dispose();
    }
}
