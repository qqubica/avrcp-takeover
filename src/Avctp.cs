namespace AvrcpTakeover;

/// <summary>One complete AVCTP message (after reassembly).</summary>
public sealed record AvctpMessage(int Label, bool IsCommand, bool InvalidPid, ushort Pid, byte[] Payload);

/// <summary>
/// AVCTP framing (Bluetooth AVCTP 1.4). Layout checked against Google Bumble (bumble/avctp.py).
/// Byte 0: label (4 bits) | packet type (2 bits) | C/R (1 bit, 0 = command) | IPID (1 bit).
/// Single: [b0][pid:2][payload]. Start: [b0][count][pid:2][payload]. Continue and end: [b0][payload].
/// </summary>
public sealed class AvctpCodec
{
    public const ushort AvrcpPid = 0x110E;
    const int Single = 0, Start = 1, Continue = 2, End = 3;

    int _label; bool _isCommand; ushort _pid; List<byte>? _partial;

    /// <summary>Feeds one L2CAP packet. Returns a message when one is complete.</summary>
    public AvctpMessage? Feed(ReadOnlySpan<byte> pdu)
    {
        if (pdu.Length < 1) return null;
        int label = pdu[0] >> 4, type = (pdu[0] >> 2) & 3;
        bool isCommand = ((pdu[0] >> 1) & 1) == 0, ipid = (pdu[0] & 1) != 0;
        switch (type)
        {
            case Single:
                _partial = null;
                if (pdu.Length < 3) return null;
                return new AvctpMessage(label, isCommand, ipid, (ushort)((pdu[1] << 8) | pdu[2]), pdu[3..].ToArray());
            case Start:
                if (pdu.Length < 4) { _partial = null; return null; }
                _label = label; _isCommand = isCommand; _pid = (ushort)((pdu[2] << 8) | pdu[3]);
                _partial = new List<byte>(pdu[4..].ToArray());
                return null;
            default:
                if (_partial == null || label != _label) { _partial = null; return null; }
                _partial.AddRange(pdu[1..].ToArray());
                if (type == Continue) return null;
                var msg = new AvctpMessage(_label, _isCommand, false, _pid, _partial.ToArray());
                _partial = null;
                return msg;
        }
    }

    /// <summary>Builds the L2CAP packets for one message. It splits the message when it is longer than the MTU.</summary>
    public static List<byte[]> Build(int label, bool isCommand, ushort pid, ReadOnlySpan<byte> payload, int mtu, bool invalidPid = false)
    {
        byte Head(int type) => (byte)((label << 4) | (type << 2) | (isCommand ? 0 : 2) | (invalidPid ? 1 : 0));
        var result = new List<byte[]>();
        if (mtu < 8) mtu = 48;
        if (payload.Length + 3 <= mtu)
        {
            var p = new byte[payload.Length + 3];
            p[0] = Head(Single); p[1] = (byte)(pid >> 8); p[2] = (byte)pid;
            payload.CopyTo(p.AsSpan(3));
            result.Add(p);
            return result;
        }
        int first = mtu - 4, rest = mtu - 1;
        int count = 1 + (payload.Length - first + rest - 1) / rest;
        var s = new byte[mtu];
        s[0] = Head(Start); s[1] = (byte)count; s[2] = (byte)(pid >> 8); s[3] = (byte)pid;
        payload[..first].CopyTo(s.AsSpan(4));
        result.Add(s);
        for (int off = first; off < payload.Length; off += rest)
        {
            int n = Math.Min(rest, payload.Length - off);
            var c = new byte[n + 1];
            c[0] = Head(off + n >= payload.Length ? End : Continue);
            payload.Slice(off, n).CopyTo(c.AsSpan(1));
            result.Add(c);
        }
        return result;
    }
}
