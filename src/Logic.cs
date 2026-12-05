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

    /// <summary>Sound from before this moment does not count any more: the hold ends now.</summary>
    public void Forget() => _lastAudible = DateTime.MinValue;
}

/// <summary>
/// Decides when the program makes a new session to become the "current" session of Windows again.
/// Windows keeps a playing session as "current" until that session stops, so the program must ask
/// while the other session still plays. After some tries without success (8, about 20 s) the tries become rare.
/// </summary>
public sealed class RetakePolicy
{
    readonly TimeSpan _wait, _gap, _slowGap;
    readonly int _fastTries;
    DateTime? _notCurrentSince;
    DateTime _lastTry = DateTime.MinValue;

    public int TriesWithoutSuccess { get; private set; }

    public RetakePolicy(double waitSeconds = 1.2, double gapSeconds = 2.5, double slowGapSeconds = 30, int fastTries = 8)
    {
        _wait = TimeSpan.FromSeconds(waitSeconds);
        _gap = TimeSpan.FromSeconds(gapSeconds);
        _slowGap = TimeSpan.FromSeconds(slowGapSeconds);
        _fastTries = fastTries;
    }

    /// <summary>Call this when the own session is removed. The next own session starts with a full wait and fast tries.</summary>
    public void Reset()
    {
        _notCurrentSince = null;
        _lastTry = DateTime.MinValue;
        TriesWithoutSuccess = 0;
    }

    /// <summary>Call this at each poll. Returns true when the program must make a new session now.</summary>
    public bool Due(DateTime now, bool ownPlays, bool ownIsCurrent)
    {
        if (ownIsCurrent) TriesWithoutSuccess = 0;
        if (!ownPlays || ownIsCurrent) { _notCurrentSince = null; return false; }
        _notCurrentSince ??= now;
        if (now - _notCurrentSince.Value < _wait) return false;
        if (now - _lastTry < (TriesWithoutSuccess >= _fastTries ? _slowGap : _gap)) return false;
        _lastTry = now;
        TriesWithoutSuccess++;
        return true;
    }
}

/// <summary>
/// An amplifier can send "stop" by itself a few seconds after it connects (Denon PMA-150H: about 10 s after,
/// in 4 of 6 connections in which the own session was current). This rule says which press counts as that "stop".
/// The program gives that press a special answer (<see cref="StopAnswer"/>).
/// </summary>
public static class ConnectGuard
{
    /// <param name="secondsSinceConnect">Time since the playback device of the amplifier became active.</param>
    /// <param name="guardSeconds">Length of the guard. 0 = no guard.</param>
    public static bool Covers(RemoteButton button, double secondsSinceConnect, double guardSeconds) =>
        button == RemoteButton.Stop && secondsSinceConnect >= 0 && secondsSinceConnect < guardSeconds;
}

public enum AnswerPhase
{
    /// <summary>No answer runs.</summary>
    Idle,
    /// <summary>The pause runs: the own session must say "paused".</summary>
    Hold,
    /// <summary>The pause ended now. The sessions in the list get "play".</summary>
    Resume,
    /// <summary>A session that the program paused plays again before the pause ended. The program sends nothing.</summary>
    PlaysAgain,
    /// <summary>The program saw the end of the pause too late (the PC slept). The program sends nothing.</summary>
    TooLate,
}

/// <summary>
/// The answer to the "stop" that the amplifier sends after it connects. The program does what a phone does:
/// it pauses the sessions that play, it says "paused", and after a short time it starts the same sessions again.
/// Two other answers failed with the Denon PMA-150H. When the program passed the "stop" on, the video stayed
/// stopped (2026-12-03, 2026-12-04). When the program dropped the "stop" and the sound went on, the amplifier
/// stayed silent (2026-12-05).
/// Each connection gets one answer. A second "stop" in the same connection is a normal press.
/// </summary>
public sealed class StopAnswer
{
    static readonly TimeSpan Late = TimeSpan.FromSeconds(2);
    static readonly IReadOnlyList<string> None = Array.Empty<string>();

    readonly object _gate = new();
    readonly TimeSpan _pause;
    readonly HashSet<string> _seenNotPlaying = new(StringComparer.OrdinalIgnoreCase);
    bool _used;
    DateTime? _since;
    string[] _ids = Array.Empty<string>();

    public StopAnswer(double pauseSeconds = 3) => _pause = TimeSpan.FromSeconds(Math.Max(0, pauseSeconds));

    /// <summary>Call this when the amplifier connects or disconnects. The next "stop" gets an answer again.</summary>
    public void Reset()
    {
        lock (_gate) { _used = false; _since = null; _ids = Array.Empty<string>(); _seenNotPlaying.Clear(); }
    }

    /// <summary>
    /// Call this for the "stop" press. The caller sends "pause" to the sessions that play.
    /// Returns false when this connection had its answer already. The press is then a normal press.
    /// </summary>
    /// <param name="playing">The names of the sessions that play now.</param>
    public bool Begin(DateTime now, IEnumerable<string> playing)
    {
        lock (_gate)
        {
            if (_used) return false;
            _used = true;
            _since = now;
            _ids = playing.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            _seenNotPlaying.Clear();
            return true;
        }
    }

    /// <summary>Call this at each poll, with the sessions of other programs.</summary>
    /// <returns>The phase, and the names of the sessions that the phase is about.</returns>
    public (AnswerPhase Phase, IReadOnlyList<string> Ids) Step(DateTime now, IReadOnlyList<(string Id, PlayStatus Status)> sessions)
    {
        lock (_gate)
        {
            if (_since == null) return (AnswerPhase.Idle, None);
            bool Has(string id, PlayStatus status) =>
                sessions.Any(s => s.Status == status && string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

            DateTime end = _since.Value + _pause;
            if (now < end)
            {
                foreach (string id in _ids)
                {
                    // The "pause" needs a moment to show. Only a session that was seen paused can "play again".
                    if (!Has(id, PlayStatus.Playing)) _seenNotPlaying.Add(id);
                    else if (_seenNotPlaying.Contains(id)) { _since = null; return (AnswerPhase.PlaysAgain, new[] { id }); }
                }
                return (AnswerPhase.Hold, None);
            }
            _since = null;
            if (now - end > Late) return (AnswerPhase.TooLate, None);
            // Only a session that is still paused gets "play". A session that plays, stopped or went away gets nothing.
            return (AnswerPhase.Resume, _ids.Where(id => !Has(id, PlayStatus.Playing) && Has(id, PlayStatus.Paused)).ToArray());
        }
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
