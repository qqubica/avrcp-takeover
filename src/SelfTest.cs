namespace AvrcpTakeover;

/// <summary>Checks the protocol code without Bluetooth. Run: avrcp-takeover selftest</summary>
public static class SelfTest
{
    static int _failed, _passed;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _passed++; else { _failed++; Console.WriteLine($"FAIL {name} {detail}"); }
    }

    static byte[] H(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
    static void Same(string name, byte[] actual, string expectedHex) =>
        Check(name, actual.AsSpan().SequenceEqual(H(expectedHex)), $"got {Convert.ToHexString(actual)} want {expectedHex.Replace(" ", "")}");

    static AvctpMessage Cmd(int label, string hex) => new(label, true, false, AvctpCodec.AvrcpPid, H(hex));

    public static int Run()
    {
        // AVCTP: single packet. Label 5, command, PID 110E.
        var codec = new AvctpCodec();
        var m = codec.Feed(H("50 110E 01 48 00"));
        Check("avctp single", m is { Label: 5, IsCommand: true, InvalidPid: false, Pid: 0x110E } && m.Payload.Length == 3);
        Same("avctp build response", AvctpCodec.Build(5, false, 0x110E, H("0C4800"), 672)[0], "52 110E 0C4800");
        Same("avctp build ipid", AvctpCodec.Build(3, false, 0x1234, Array.Empty<byte>(), 672, invalidPid: true)[0], "33 1234");

        // AVCTP: a message longer than the MTU goes out in pieces and comes back whole.
        var big = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        var pieces = AvctpCodec.Build(9, true, 0x110E, big, 48);
        Check("avctp fragment sizes", pieces.All(p => p.Length <= 48) && pieces.Count == pieces[0][1], $"count {pieces.Count}");
        AvctpMessage? whole = null;
        foreach (var p in pieces) whole = codec.Feed(p);
        Check("avctp reassembly", whole != null && whole.Label == 9 && whole.IsCommand && whole.Payload.AsSpan().SequenceEqual(big));

        var target = new AvrcpTarget();
        var keys = new List<RemoteKey>();
        target.KeyPressed = keys.Add;

        Same("unit info", target.Handle(Cmd(1, "01 FF 30 FF FF FF FF FF"))[0].Payload, "0C FF 30 07 48 00 19 58");
        Same("subunit info", target.Handle(Cmd(1, "01 FF 31 07 FF FF FF FF"))[0].Payload, "0C FF 31 07 48 FF FF FF");
        Same("capabilities company", target.Handle(Cmd(2, "01 48 00 001958 10 00 0001 02"))[0].Payload, "0C 48 00 001958 10 00 0005 02 01 001958");
        Same("capabilities events", target.Handle(Cmd(2, "01 48 00 001958 10 00 0001 03"))[0].Payload, "0C 48 00 001958 10 00 0004 03 02 01 02");

        // Play status with no media: unknown length and position, stopped.
        Same("play status empty", target.Handle(Cmd(3, "01 48 00 001958 30 00 0000"))[0].Payload, "0C 48 00 001958 30 00 0009 FFFFFFFF FFFFFFFF 00");

        // The amplifier registers for the play state. It gets the present state at once (INTERIM).
        target.UpdateMedia(new MediaSnapshot(PlayStatus.Playing, "Song", "Band", "Album", 200000, 1000));
        var interim = target.Handle(Cmd(7, "03 48 00 001958 31 00 0005 01 00000000"));
        Same("notify interim", interim[0].Payload, "0F 48 00 001958 31 00 0002 01 01");
        // The state changes. One CHANGED with the label of the registration, then nothing until a new registration.
        var changed = target.UpdateMedia(new MediaSnapshot(PlayStatus.Paused, "Song", "Band", "Album", 200000, 2000));
        Check("notify changed", changed.Count == 1 && changed[0].Label == 7);
        if (changed.Count == 1) Same("notify changed bytes", changed[0].Payload, "0D 48 00 001958 31 00 0002 01 02");
        Check("notify once", target.UpdateMedia(new MediaSnapshot(PlayStatus.Playing, "Song", "Band", "Album", 200000, 3000)).Count == 0);

        // Track change notification.
        Same("track interim", target.Handle(Cmd(8, "03 48 00 001958 31 00 0005 02 00000000"))[0].Payload, "0F 48 00 001958 31 00 0009 02 0000000000000000");
        var track = target.UpdateMedia(new MediaSnapshot(PlayStatus.Playing, "Next", "Band", "Album", 100000, 0));
        Check("track changed", track.Count == 1 && track[0].Label == 8 && track[0].Payload[0] == 0x0D);
        Same("unsupported event", target.Handle(Cmd(8, "03 48 00 001958 31 00 0005 0D 00000000"))[0].Payload, "0A 48 00 001958 31 00 0001 01");

        Same("play status", target.Handle(Cmd(3, "01 48 00 001958 30 00 0000"))[0].Payload, "0C 48 00 001958 30 00 0009 000186A0 00000000 01");

        // Element attributes: title only.
        Same("attributes title", target.Handle(Cmd(4, "01 48 00 001958 20 00 000D 0000000000000000 01 00000001"))[0].Payload,
            "0C 48 00 001958 20 00 000D 01 00000001 006A 0004 4E657874");
        // A very long title must not make the frame longer than 512 bytes.
        target.UpdateMedia(new MediaSnapshot(PlayStatus.Playing, new string('ż', 900), new string('a', 900), new string('b', 900), 1, 0));
        var attrs = target.Handle(Cmd(4, "01 48 00 001958 20 00 0009 0000000000000000 00"))[0].Payload;
        Check("attributes size", attrs.Length <= 512 && attrs[10] == 4, $"length {attrs.Length}");
        Check("attributes length field", ((attrs[8] << 8) | attrs[9]) == attrs.Length - 10);

        // Buttons: pressed gives one key, released gives none; both get ACCEPTED.
        Same("pass through play", target.Handle(Cmd(5, "00 48 7C 44 00"))[0].Payload, "09 48 7C 44 00");
        Same("pass through release", target.Handle(Cmd(5, "00 48 7C C4 00"))[0].Payload, "09 48 7C C4 00");
        target.Handle(Cmd(5, "00 48 7C 4B 00"));
        Check("keys", keys.SequenceEqual(new[] { RemoteKey.Play, RemoteKey.Next }), string.Join(",", keys));
        Same("pass through unknown", target.Handle(Cmd(5, "00 48 7C 20 00"))[0].Payload, "08 48 7C 20 00");

        Same("unknown pdu", target.Handle(Cmd(6, "00 48 00 001958 74 00 0000"))[0].Payload, "0A 48 00 001958 74 00 0001 00");
        var wrongPid = target.Handle(new AvctpMessage(6, true, false, 0x1234, H("00")));
        Check("wrong pid", wrongPid.Count == 1 && wrongPid[0].InvalidPid && wrongPid[0].Pid == 0x1234);
        Check("responses ignored", target.Handle(new AvctpMessage(6, false, false, 0x110E, H("0C4800"))).Count == 0);

        // Reset forgets registrations.
        target.Handle(Cmd(7, "03 48 00 001958 31 00 0005 01 00000000"));
        target.Reset();
        Check("reset", target.UpdateMedia(MediaSnapshot.Empty).Count == 0);

        // The rule against the mute fault: sound decides, not the media session.
        var logic = new MediaLogic(3);
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        Check("two videos, one paused, sound plays", logic.Decide(t0, audible: true, anySessionPlaying: false, haveSession: true) == PlayStatus.Playing);
        Check("short silence keeps playing", logic.Decide(t0.AddSeconds(2), false, false, true) == PlayStatus.Playing);
        Check("long silence is paused", logic.Decide(t0.AddSeconds(4), false, false, true) == PlayStatus.Paused);
        Check("silent but a session plays", logic.Decide(t0.AddSeconds(5), false, true, true) == PlayStatus.Playing);
        Check("no session is stopped", logic.Decide(t0.AddSeconds(9), false, false, false) == PlayStatus.Stopped);
        Check("sound returns at once", logic.Decide(t0.AddSeconds(10), true, false, true) == PlayStatus.Playing);

        Console.WriteLine($"selftest: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
