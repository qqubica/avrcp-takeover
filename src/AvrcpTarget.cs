using System.Buffers.Binary;
using System.Text;

namespace AvrcpTakeover;

public enum PlayStatus : byte { Stopped = 0, Playing = 1, Paused = 2 }

/// <summary>What the PC plays now. Times are in milliseconds; null means "not known".</summary>
public sealed record MediaSnapshot(PlayStatus Status, string Title, string Artist, string Album, uint? DurationMs, uint? PositionMs)
{
    public static readonly MediaSnapshot Empty = new(PlayStatus.Stopped, "", "", "", null, null);
    public bool SameTrack(MediaSnapshot o) => Title == o.Title && Artist == o.Artist && Album == o.Album;
}

public enum RemoteKey { Play, Pause, Stop, Next, Previous, VolumeUp, VolumeDown, Mute }

/// <summary>One answer of the target. Label and C/R go into the AVCTP header.</summary>
public sealed record Outgoing(int Label, byte[] Payload, bool InvalidPid = false, ushort Pid = AvctpCodec.AvrcpPid);

/// <summary>
/// AVRCP target (the "player" side) for the control channel. The amplifier is the controller.
/// Constants and layouts checked against Google Bumble (bumble/avc.py, bumble/avrcp.py).
/// The class has no I/O, so the self-test can drive it.
/// </summary>
public sealed class AvrcpTarget
{
    // AV/C command types and response codes.
    const byte CtControl = 0x0, CtStatus = 0x1, CtNotify = 0x3;
    const byte RspNotImplemented = 0x8, RspAccepted = 0x9, RspRejected = 0xA, RspStable = 0xC, RspChanged = 0xD, RspInterim = 0xF;
    // AV/C opcodes.
    const byte OpVendorDependent = 0x00, OpUnitInfo = 0x30, OpSubunitInfo = 0x31, OpPassThrough = 0x7C;
    const byte PanelSubunit = 0x48; // subunit type 0x09 (panel) << 3 | id 0
    static readonly byte[] BluetoothSigCompany = { 0x00, 0x19, 0x58 };
    // AVRCP PDU identifiers.
    const byte PduGetCapabilities = 0x10, PduListAppSettingAttributes = 0x11, PduInformCharset = 0x17, PduInformBattery = 0x18,
        PduGetElementAttributes = 0x20, PduGetPlayStatus = 0x30, PduRegisterNotification = 0x31;
    // Notification events.
    public const byte EvPlaybackStatus = 0x01, EvTrackChanged = 0x02;
    static readonly byte[] SupportedEvents = { EvPlaybackStatus, EvTrackChanged };
    // Error codes.
    const byte ErrInvalidCommand = 0x00, ErrInvalidParameter = 0x01;
    const int MaxParamBytes = 500; // one AV/C frame holds at most 512 bytes; we never fragment at AVRCP level

    readonly Dictionary<byte, int> _registered = new(); // event -> AVCTP label of the NOTIFY command
    MediaSnapshot _media = MediaSnapshot.Empty;

    /// <summary>Called for a remote button of the amplifier (pressed, not released).</summary>
    public Action<RemoteKey>? KeyPressed;
    public Action<string>? Log;

    public MediaSnapshot Media => _media;

    /// <summary>Forget the notifications of the old connection.</summary>
    public void Reset() => _registered.Clear();

    /// <summary>Takes the new media state. Returns the CHANGED notifications that are due.</summary>
    public List<Outgoing> UpdateMedia(MediaSnapshot now)
    {
        var old = _media; _media = now;
        var result = new List<Outgoing>();
        if (old.Status != now.Status && _registered.Remove(EvPlaybackStatus, out int l1))
            result.Add(new Outgoing(l1, Vendor(RspChanged, PduRegisterNotification, new[] { EvPlaybackStatus, (byte)now.Status })));
        if (!old.SameTrack(now) && _registered.Remove(EvTrackChanged, out int l2))
            result.Add(new Outgoing(l2, Vendor(RspChanged, PduRegisterNotification, TrackChangedParams())));
        return result;
    }

    /// <summary>Handles one AVCTP message from the amplifier. Returns the answers.</summary>
    public List<Outgoing> Handle(AvctpMessage m)
    {
        var result = new List<Outgoing>();
        if (!m.IsCommand) return result; // an answer to a command; we send no commands
        if (m.Pid != AvctpCodec.AvrcpPid) { result.Add(new Outgoing(m.Label, Array.Empty<byte>(), InvalidPid: true, Pid: m.Pid)); return result; }
        var f = m.Payload;
        if (f.Length < 3) return result;
        byte ctype = (byte)(f[0] & 0x0F), opcode = f[2];
        byte[]? answer = opcode switch
        {
            OpUnitInfo => new byte[] { RspStable, 0xFF, OpUnitInfo, 0x07, PanelSubunit, 0x00, 0x19, 0x58 },
            OpSubunitInfo => new byte[] { RspStable, 0xFF, OpSubunitInfo, 0x07, PanelSubunit, 0xFF, 0xFF, 0xFF },
            OpPassThrough => PassThrough(f),
            OpVendorDependent => VendorDependent(m.Label, ctype, f),
            _ => Echo(f, RspNotImplemented),
        };
        if (answer != null) result.Add(new Outgoing(m.Label, answer));
        return result;
    }

    static byte[] Echo(byte[] frame, byte response)
    {
        var a = (byte[])frame.Clone();
        a[0] = response;
        return a;
    }

    byte[] PassThrough(byte[] f)
    {
        if (f.Length < 5) return Echo(f, RspRejected);
        bool pressed = (f[3] & 0x80) == 0;
        RemoteKey? key = (f[3] & 0x7F) switch
        {
            0x44 => RemoteKey.Play, 0x46 => RemoteKey.Pause, 0x45 => RemoteKey.Stop,
            0x4B => RemoteKey.Next, 0x4C => RemoteKey.Previous,
            0x41 => RemoteKey.VolumeUp, 0x42 => RemoteKey.VolumeDown, 0x43 => RemoteKey.Mute,
            _ => null,
        };
        if (key == null) return Echo(f, RspNotImplemented);
        if (pressed) KeyPressed?.Invoke(key.Value);
        return Echo(f, RspAccepted);
    }

    byte[]? VendorDependent(int label, byte ctype, byte[] f)
    {
        // [ctype][subunit][opcode][company:3][pdu][packet type][length:2][parameters]
        if (f.Length < 10 || !f.AsSpan(3, 3).SequenceEqual(BluetoothSigCompany)) return Echo(f, RspNotImplemented);
        byte pdu = f[6];
        int len = (f[8] << 8) | f[9];
        if (f.Length < 10 + len) return Reject(pdu, ErrInvalidParameter);
        var p = f.AsSpan(10, len);
        switch (pdu)
        {
            case PduGetCapabilities when p.Length >= 1 && p[0] == 0x02:
                return Vendor(RspStable, pdu, new byte[] { 0x02, 0x01, 0x00, 0x19, 0x58 });
            case PduGetCapabilities when p.Length >= 1 && p[0] == 0x03:
                return Vendor(RspStable, pdu, new byte[] { 0x03, (byte)SupportedEvents.Length }.Concat(SupportedEvents).ToArray());
            case PduGetCapabilities:
                return Reject(pdu, ErrInvalidParameter);
            case PduGetPlayStatus:
            {
                var a = new byte[9];
                BinaryPrimitives.WriteUInt32BigEndian(a, _media.DurationMs ?? 0xFFFFFFFF);
                BinaryPrimitives.WriteUInt32BigEndian(a.AsSpan(4), _media.PositionMs ?? 0xFFFFFFFF);
                a[8] = (byte)_media.Status;
                return Vendor(RspStable, pdu, a);
            }
            case PduGetElementAttributes:
                return Vendor(RspStable, pdu, ElementAttributes(p));
            case PduRegisterNotification when ctype == CtNotify && p.Length >= 1:
                switch (p[0])
                {
                    case EvPlaybackStatus:
                        _registered[EvPlaybackStatus] = label;
                        return Vendor(RspInterim, pdu, new[] { EvPlaybackStatus, (byte)_media.Status });
                    case EvTrackChanged:
                        _registered[EvTrackChanged] = label;
                        return Vendor(RspInterim, pdu, TrackChangedParams());
                    default:
                        return Reject(pdu, ErrInvalidParameter);
                }
            case PduListAppSettingAttributes:
                return Vendor(RspStable, pdu, new byte[] { 0x00 });
            case PduInformCharset:
            case PduInformBattery:
                return Vendor(ctype == CtControl ? RspAccepted : RspStable, pdu, Array.Empty<byte>());
            default:
                Log?.Invoke($"rejected PDU 0x{pdu:X2}");
                return Reject(pdu, ErrInvalidCommand);
        }
    }

    // Track identifier: 0 = "a track is selected", all FF = "no track" (AVRCP 1.6, 6.7.2).
    byte[] TrackChangedParams()
    {
        var a = new byte[9];
        a[0] = EvTrackChanged;
        if (_media.Title.Length == 0) a.AsSpan(1).Fill(0xFF);
        return a;
    }

    byte[] ElementAttributes(ReadOnlySpan<byte> p)
    {
        // Request: [identifier:8][count][attribute ids:4 each]. Count 0 = all.
        var wanted = new List<uint>();
        if (p.Length >= 9)
            for (int i = 0; i < p[8] && 9 + i * 4 + 4 <= p.Length; i++)
                wanted.Add(BinaryPrimitives.ReadUInt32BigEndian(p.Slice(9 + i * 4, 4)));
        if (wanted.Count == 0) wanted.AddRange(new uint[] { 1, 2, 3, 7 });
        var parts = new List<byte[]>();
        int budget = MaxParamBytes - 1;
        foreach (uint id in wanted)
        {
            string text = id switch
            {
                1 => _media.Title, 2 => _media.Artist, 3 => _media.Album,
                7 => _media.DurationMs?.ToString() ?? "",
                _ => "",
            };
            int room = Math.Min(budget - 8, id == 1 ? 200 : 100);
            if (room < 0) break;
            var value = Utf8Limited(text, room);
            var e = new byte[8 + value.Length];
            BinaryPrimitives.WriteUInt32BigEndian(e, id);
            BinaryPrimitives.WriteUInt16BigEndian(e.AsSpan(4), 0x006A); // UTF-8
            BinaryPrimitives.WriteUInt16BigEndian(e.AsSpan(6), (ushort)value.Length);
            value.CopyTo(e.AsSpan(8));
            parts.Add(e);
            budget -= e.Length;
        }
        var all = new byte[1 + parts.Sum(x => x.Length)];
        all[0] = (byte)parts.Count;
        int off = 1;
        foreach (var e in parts) { e.CopyTo(all.AsSpan(off)); off += e.Length; }
        return all;
    }

    static byte[] Utf8Limited(string s, int maxBytes)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        if (bytes.Length <= maxBytes) return bytes;
        int n = maxBytes;
        while (n > 0 && (bytes[n] & 0xC0) == 0x80) n--; // do not cut inside a character
        return bytes[..n];
    }

    static byte[] Vendor(byte response, byte pdu, byte[] parameters)
    {
        var a = new byte[10 + parameters.Length];
        a[0] = response; a[1] = PanelSubunit; a[2] = OpVendorDependent;
        BluetoothSigCompany.CopyTo(a, 3);
        a[6] = pdu; a[7] = 0;
        a[8] = (byte)(parameters.Length >> 8); a[9] = (byte)parameters.Length;
        parameters.CopyTo(a, 10);
        return a;
    }

    static byte[] Reject(byte pdu, byte error) => Vendor(RspRejected, pdu, new[] { error });
}
