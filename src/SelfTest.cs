namespace AvrcpTakeover;

/// <summary>Checks the rules without Bluetooth and without Windows media sessions. Run: avrcp-takeover selftest</summary>
public static class SelfTest
{
    static int _failed, _passed;

    static void Check(string name, bool ok, string detail = "")
    {
        if (ok) _passed++; else { _failed++; Console.WriteLine($"FAIL {name} {detail}"); }
    }

    public static int Run()
    {
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        const PlayStatus Playing = PlayStatus.Playing, Paused = PlayStatus.Paused, Stopped = PlayStatus.Stopped;

        // The rule against the mute fault: sound decides, not the media session.
        var logic = new MediaLogic(3);
        Check("two videos, one paused, sound plays", logic.Decide(t0, audible: true, anySessionPlaying: false, haveSession: true) == Playing);
        Check("short silence keeps playing", logic.Decide(t0.AddSeconds(2), false, false, true) == Playing);
        Check("long silence is paused", logic.Decide(t0.AddSeconds(4), false, false, true) == Paused);
        Check("silent but a session plays", logic.Decide(t0.AddSeconds(5), false, true, true) == Playing);
        Check("no session is stopped", logic.Decide(t0.AddSeconds(9), false, false, false) == Stopped);
        Check("sound returns at once", logic.Decide(t0.AddSeconds(10), true, false, true) == Playing);
        logic.Forget();
        Check("forget ends the hold", logic.Decide(t0.AddSeconds(10.1), false, false, true) == Paused);
        Check("sound after forget plays", logic.Decide(t0.AddSeconds(10.2), true, false, true) == Playing);

        // When to make a new session to become "current" again.
        var retake = new RetakePolicy(waitSeconds: 1.2, gapSeconds: 2.5, slowGapSeconds: 30, fastTries: 3);
        Check("retake: own is current", !retake.Due(t0, ownPlays: true, ownIsCurrent: true));
        Check("retake: not at once", !retake.Due(t0.AddSeconds(1), true, false));
        Check("retake: not before the wait ends", !retake.Due(t0.AddSeconds(2), true, false));
        Check("retake: after the wait", retake.Due(t0.AddSeconds(2.3), true, false));
        Check("retake: not again in the gap", !retake.Due(t0.AddSeconds(3), true, false));
        Check("retake: again after the gap", retake.Due(t0.AddSeconds(4.9), true, false));
        Check("retake: third try", retake.Due(t0.AddSeconds(7.5), true, false) && retake.TriesWithoutSuccess == 3);
        Check("retake: rare after 3 tries", !retake.Due(t0.AddSeconds(20), true, false));
        Check("retake: rare try", retake.Due(t0.AddSeconds(38), true, false));
        Check("retake: success resets", !retake.Due(t0.AddSeconds(39), true, true) && retake.TriesWithoutSuccess == 0);
        Check("retake: not while own is paused", !retake.Due(t0.AddSeconds(60), ownPlays: false, ownIsCurrent: false));
        Check("retake: wait starts when own plays", !retake.Due(t0.AddSeconds(61), true, false) && retake.Due(t0.AddSeconds(62.3), true, false));
        // The own session is removed and made again (the amplifier connects again, or a video starts again).
        var again = new RetakePolicy(1.2, 2.5, 30, fastTries: 3);
        for (double s = 0; s < 10; s += 0.1) again.Due(t0.AddSeconds(s), true, false);
        Check("retake: 3 tries in 10 s", again.TriesWithoutSuccess == 3);
        again.Reset();
        Check("retake: reset clears the tries", again.TriesWithoutSuccess == 0);
        Check("retake: full wait after a reset", !again.Due(t0.AddSeconds(70), true, false) && !again.Due(t0.AddSeconds(71), true, false));
        Check("retake: fast try after a reset", again.Due(t0.AddSeconds(71.3), true, false) && again.TriesWithoutSuccess == 1);
        var standard = new RetakePolicy();
        for (double s = 0; s < 21; s += 0.1) standard.Due(t0.AddSeconds(s), true, false);
        Check("retake: 8 fast tries in 21 s", standard.TriesWithoutSuccess == 8);
        for (double s = 21; s < 45; s += 0.1) standard.Due(t0.AddSeconds(s), true, false);
        Check("retake: rare after 8 tries", standard.TriesWithoutSuccess == 8);

        // The "stop" that the amplifier sends by itself after it connects.
        Check("connect guard: stop 10 s after the connection", ConnectGuard.Covers(RemoteButton.Stop, 10.1, 20));
        Check("connect guard: stop at the connection", ConnectGuard.Covers(RemoteButton.Stop, 0, 20));
        Check("connect guard: stop after the guard is a normal press", !ConnectGuard.Covers(RemoteButton.Stop, 20, 20));
        Check("connect guard: pause is a normal press", !ConnectGuard.Covers(RemoteButton.Pause, 10, 20));
        Check("connect guard: play is a normal press", !ConnectGuard.Covers(RemoteButton.Play, 10, 20));
        Check("connect guard: 0 turns the guard off", !ConnectGuard.Covers(RemoteButton.Stop, 0, 0));
        Check("connect guard: connection time not known", !ConnectGuard.Covers(RemoteButton.Stop, double.MaxValue, 20));

        // The answer to that "stop": pause what plays, say "paused", play again after 3 s.
        static (string, PlayStatus)[] One(PlayStatus chrome) => new[] { ("Chrome", chrome) };
        static bool Is((AnswerPhase Phase, IReadOnlyList<string> Ids) step, AnswerPhase phase, params string[] ids) =>
            step.Phase == phase && step.Ids.SequenceEqual(ids);
        var answer = new StopAnswer(3);
        Check("answer: nothing before a stop", Is(answer.Step(t0, One(Playing)), AnswerPhase.Idle));
        Check("answer: the first stop gets an answer", answer.Begin(t0, new[] { "Chrome" }));
        Check("answer: hold while the pause does not show yet", Is(answer.Step(t0.AddSeconds(0.1), One(Playing)), AnswerPhase.Hold));
        Check("answer: hold while paused", Is(answer.Step(t0.AddSeconds(0.3), One(Paused)), AnswerPhase.Hold));
        Check("answer: hold until the end", Is(answer.Step(t0.AddSeconds(2.9), One(Paused)), AnswerPhase.Hold));
        Check("answer: play again after 3 s", Is(answer.Step(t0.AddSeconds(3), One(Paused)), AnswerPhase.Resume, "Chrome"));
        Check("answer: one time only", Is(answer.Step(t0.AddSeconds(3.1), One(Paused)), AnswerPhase.Idle));
        Check("answer: a second stop in the same connection is a normal press", !answer.Begin(t0.AddSeconds(5), new[] { "Chrome" }));
        answer.Reset();
        Check("answer: a new connection gets an answer again", answer.Begin(t0.AddSeconds(60), new[] { "Chrome" }));
        answer.Step(t0.AddSeconds(60.2), One(Paused));
        Check("answer: the user plays it again", Is(answer.Step(t0.AddSeconds(61), One(Playing)), AnswerPhase.PlaysAgain, "Chrome"));
        Check("answer: ended after that", Is(answer.Step(t0.AddSeconds(63.1), One(Paused)), AnswerPhase.Idle));
        var refused = new StopAnswer(3);
        refused.Begin(t0, new[] { "Chrome" });
        Check("answer: pause not accepted, hold", Is(refused.Step(t0.AddSeconds(1), One(Playing)), AnswerPhase.Hold));
        Check("answer: pause not accepted, no play", Is(refused.Step(t0.AddSeconds(3), One(Playing)), AnswerPhase.Resume));
        var gone = new StopAnswer(3);
        gone.Begin(t0, new[] { "Chrome" });
        Check("answer: session went away, no play", Is(gone.Step(t0.AddSeconds(3), Array.Empty<(string, PlayStatus)>()), AnswerPhase.Resume));
        var stopped = new StopAnswer(3);
        stopped.Begin(t0, new[] { "Chrome" });
        Check("answer: session stopped, no play", Is(stopped.Step(t0.AddSeconds(3), One(Stopped)), AnswerPhase.Resume));
        var silent = new StopAnswer(3);
        Check("answer: stop while no session plays", silent.Begin(t0, Array.Empty<string>()));
        Check("answer: then hold", Is(silent.Step(t0.AddSeconds(1), One(Paused)), AnswerPhase.Hold));
        Check("answer: then no play to a session that the program did not pause", Is(silent.Step(t0.AddSeconds(3), One(Paused)), AnswerPhase.Resume));
        var late = new StopAnswer(3);
        late.Begin(t0, new[] { "Chrome" });
        Check("answer: too late after a sleep", Is(late.Step(t0.AddSeconds(5.1), One(Paused)), AnswerPhase.TooLate));
        Check("answer: ended after too late", Is(late.Step(t0.AddSeconds(5.2), One(Paused)), AnswerPhase.Idle));
        var two = new StopAnswer(3);
        two.Begin(t0, new[] { "Chrome", "Spotify.exe" });
        Check("answer: two sessions, the paused ones get play",
            Is(two.Step(t0.AddSeconds(3), new[] { ("Spotify.exe", Paused), ("Chrome", Paused), ("Other", Paused) }), AnswerPhase.Resume, "Chrome", "Spotify.exe"));

        // Where a button press goes.
        Check("button: no session", ButtonRouter.Route(RemoteButton.Pause, Array.Empty<PlayStatus>()) == (-1, ButtonAction.None));
        Check("button: pause the playing one", ButtonRouter.Route(RemoteButton.Pause, new[] { Paused, Playing }) == (1, ButtonAction.Pause));
        Check("button: pause with one of two videos paused is a toggle", ButtonRouter.Route(RemoteButton.Pause, new[] { Paused, Stopped }) == (0, ButtonAction.Toggle));
        Check("button: play the last one", ButtonRouter.Route(RemoteButton.Play, new[] { Paused, Paused }) == (0, ButtonAction.Play));
        Check("button: play while it plays", ButtonRouter.Route(RemoteButton.Play, new[] { Playing }) == (0, ButtonAction.None));
        Check("button: next to the playing one", ButtonRouter.Route(RemoteButton.Next, new[] { Paused, Playing }) == (1, ButtonAction.Next));
        Check("button: previous to the last one", ButtonRouter.Route(RemoteButton.Previous, new[] { Paused, Paused }) == (0, ButtonAction.Previous));
        Check("button: stop", ButtonRouter.Route(RemoteButton.Stop, new[] { Playing }) == (0, ButtonAction.Stop));
        Check("button: unknown", ButtonRouter.Route(RemoteButton.Other, new[] { Playing }) == (-1, ButtonAction.None));

        Console.WriteLine($"selftest: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }
}
