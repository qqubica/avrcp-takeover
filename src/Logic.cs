namespace AvrcpTakeover;

public enum PlayStatus : byte { Stopped = 0, Playing = 1, Paused = 2 }

/// <summary>
/// The rule that removes the mute fault. The play state for the amplifier follows the sound,
/// not the state of one media session: while the PC sends sound, the state is "playing".
/// </summary>
public sealed class MediaLogic
{
    readonly TimeSpan _hold;
    DateTime _lastAudible = DateTime.MinValue;

    public MediaLogic(double holdSeconds = 5) => _hold = TimeSpan.FromSeconds(holdSeconds);

    public PlayStatus Decide(DateTime now, bool audible, bool anySessionPlaying, bool haveSession)
    {
        if (audible) _lastAudible = now;
        if (now - _lastAudible < _hold || anySessionPlaying) return PlayStatus.Playing;
        return haveSession ? PlayStatus.Paused : PlayStatus.Stopped;
    }
}

/// <summary>
/// Decides when the program makes a new session to become the "current" session of Windows again.
/// Windows keeps a playing session as "current" until that session stops, so the program must ask
/// while the other session still plays. After 3 tries without success the tries become rare.
/// </summary>
public sealed class RetakePolicy
{
    readonly TimeSpan _wait, _gap, _slowGap;
    DateTime? _notCurrentSince;
    DateTime _lastTry = DateTime.MinValue;

    public int TriesWithoutSuccess { get; private set; }

    public RetakePolicy(double waitSeconds = 1.2, double gapSeconds = 2.5, double slowGapSeconds = 30)
    {
        _wait = TimeSpan.FromSeconds(waitSeconds);
        _gap = TimeSpan.FromSeconds(gapSeconds);
        _slowGap = TimeSpan.FromSeconds(slowGapSeconds);
    }

    /// <summary>Call this at each poll. Returns true when the program must make a new session now.</summary>
    public bool Due(DateTime now, bool ownPlays, bool ownIsCurrent)
    {
        if (ownIsCurrent) TriesWithoutSuccess = 0;
        if (!ownPlays || ownIsCurrent) { _notCurrentSince = null; return false; }
        _notCurrentSince ??= now;
        if (now - _notCurrentSince.Value < _wait) return false;
        if (now - _lastTry < (TriesWithoutSuccess >= 3 ? _slowGap : _gap)) return false;
        _lastTry = now;
        TriesWithoutSuccess++;
        return true;
    }
}

public enum RemoteButton { Play, Pause, Stop, Next, Previous, Other }
public enum ButtonAction { None, Play, Pause, Toggle, Stop, Next, Previous }

/// <summary>
/// Chooses the session of another program that gets a button press, and what it gets.
/// Windows sends "pause" to the program's session while the program reports "playing", also when the
/// session that the user means is paused (one of two videos). Then the press becomes a toggle,
/// which is what the key does without this program.
/// </summary>
public static class ButtonRouter
{
    /// <param name="sessions">The other sessions. The session that played last is first.</param>
    public static (int Index, ButtonAction Action) Route(RemoteButton button, IReadOnlyList<PlayStatus> sessions)
    {
        if (sessions.Count == 0) return (-1, ButtonAction.None);
        int playing = -1;
        for (int i = 0; i < sessions.Count && playing < 0; i++)
            if (sessions[i] == PlayStatus.Playing) playing = i;
        int target = playing >= 0 ? playing : 0;
        return button switch
        {
            RemoteButton.Pause => playing >= 0 ? (playing, ButtonAction.Pause) : (0, ButtonAction.Toggle),
            RemoteButton.Play => sessions[0] == PlayStatus.Playing ? (0, ButtonAction.None) : (0, ButtonAction.Play),
            RemoteButton.Stop => (target, ButtonAction.Stop),
            RemoteButton.Next => (target, ButtonAction.Next),
            RemoteButton.Previous => (target, ButtonAction.Previous),
            _ => (-1, ButtonAction.None),
        };
    }
}
