using System.Text.Json;

namespace AvrcpTakeover;

public sealed class Config
{
    /// <summary>
    /// Bluetooth addresses (12 hex digits) of the amplifiers. A part of a playback device name works too.
    /// Empty = any connected Bluetooth playback device (A2DP).
    /// </summary>
    public string[] Devices { get; set; } = Array.Empty<string>();
    /// <summary>The state stays "playing" for this long after the last sound.</summary>
    public double HoldSeconds { get; set; } = 5;
    /// <summary>true = make a new session when another playing session is the "current" one for longer than a moment.</summary>
    public bool TakeCurrent { get; set; } = true;
    /// <summary>
    /// A "stop" press in this many seconds after the amplifier connects counts as a "stop" that the amplifier sent by itself.
    /// The program answers it with a short pause. 0 = pass each press on.
    /// </summary>
    public double ConnectStopSeconds { get; set; } = 20;
    /// <summary>The length of that pause (0.5 or more). After it, the program starts the paused sessions again.</summary>
    public double ResumeAfterSeconds { get; set; } = 3;
    /// <summary>Programs whose media sessions the program does not look at (the name that the log shows, for example "Spotify.exe").</summary>
    public string[] Ignore { get; set; } = Array.Empty<string>();

    public static string Describe(string[] devices) => devices.Length > 0 ? string.Join(",", devices) : "any Bluetooth playback device";

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "avrcp-takeover");
    // Not config.json: the first version of the program reads that file, and its scheduled task can still exist.
    public static string DefaultPath => Path.Combine(Folder, "settings.json");

    public static Config Load(string path)
    {
        if (!File.Exists(path)) return new Config();
        return JsonSerializer.Deserialize<Config>(File.ReadAllText(path), new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new Config();
    }
}

/// <summary>
/// Runs in the session of the user, without admin rights. While the amplifier is connected and another
/// program has a media session, it keeps its own session, which says "playing" while sound goes to the amplifier.
/// It changes nothing in Windows: no service, no driver, no setting.
/// </summary>
public sealed class Proxy
{
    public const string OwnId = "avrcp-takeover";
    const float AudibleLevel = 0.0002f;

    readonly Config _config;
    readonly SessionWatcher _watcher;
    readonly SoundMeter _meter = new();
    readonly MediaLogic _logic;
    readonly RetakePolicy _retake = new();
    readonly StopAnswer _answer;
    // Shorter than this, the "pause" does not show in the list of sessions before the "play" is due.
    readonly double _resumeAfter;
    // For tests: the device that is there at the first check counts as connected at that moment.
    readonly bool _connectedNow;
    volatile SessionSnapshot _snapshot = SessionSnapshot.Empty;
    volatile bool _stop;
    // UTC ticks of the moment at which the amplifier connected. 0 = not known (it was connected before the program started).
    long _connectedTicks;
    OwnSession? _own;

    public Proxy(Config config, bool connectedNow = false)
    {
        _config = config;
        _connectedNow = connectedNow;
        _logic = new MediaLogic(config.HoldSeconds);
        _resumeAfter = Math.Max(0.5, config.ResumeAfterSeconds);
        _answer = new StopAnswer(_resumeAfter);
        _watcher = new SessionWatcher(OwnId, config.Ignore);
    }

    string? FindEndpoint()
    {
        if (_config.Devices.Length == 0) return Endpoint.FindBluetooth();
        foreach (string d in _config.Devices)
            if (Endpoint.Find(d) is string id) return id;
        return null;
    }

    /// <summary>Seconds since the amplifier connected. A very large number when the moment is not known.</summary>
    double SecondsSinceConnect(DateTime now)
    {
        long ticks = Volatile.Read(ref _connectedTicks);
        return ticks == 0 ? double.MaxValue : (now - new DateTime(ticks, DateTimeKind.Utc)).TotalSeconds;
    }

    public int Run()
    {
        Log.Write($"start, devices: {Config.Describe(_config.Devices)}, hold {_config.HoldSeconds} s, take current {_config.TakeCurrent}, answer stop {_config.ConnectStopSeconds} s after connect, play again after {_resumeAfter} s");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => { _stop = true; _own?.Dispose(); };

        string? endpoint = null;
        bool endpointKnown = false;
        DateTime nextEndpointCheck = DateTime.MinValue, nextPoll = DateTime.MinValue, nextMetadata = DateTime.MinValue;
        DateTime? faultSince = null;
        string loggedCurrent = "", loggedSessions = "";
        SessionSnapshot? previous = null;
        bool otherPlayed = false, ownWasCurrent = false;
        while (!_stop)
        {
            var now = DateTime.UtcNow;
            if (now >= nextEndpointCheck)
            {
                nextEndpointCheck = now.AddSeconds(1);
                string? found = FindEndpoint();
                if (found != endpoint || !endpointKnown) Log.Write(found != null ? "the amplifier is connected, playback device " + found : "the amplifier is not connected");
                // A device that is there at the first check was connected before the program started: no guard then.
                if (found != null && found != endpoint) Volatile.Write(ref _connectedTicks, endpointKnown || _connectedNow ? now.Ticks : 0);
                if (found != endpoint) _answer.Reset();
                endpoint = found;
                endpointKnown = true;
            }
            if (endpoint == null)
            {
                Drop("the amplifier is not connected");
                _retake.Reset();
                faultSince = null; loggedCurrent = ""; loggedSessions = ""; previous = null; otherPlayed = false; ownWasCurrent = false;
                Thread.Sleep(500);
                continue;
            }

            bool audible = _meter.Peak(endpoint, now) > AudibleLevel;
            if (now >= nextPoll)
            {
                nextPoll = now.AddMilliseconds(200);
                _snapshot = _watcher.Poll(now);
            }
            var snapshot = _snapshot;
            string sessions = snapshot.Describe();
            if (sessions != loggedSessions) { loggedSessions = sessions; Log.Write("sessions of other programs: " + sessions); }

            // A "stop" from the amplifier goes to the current session. When that is not the own session, the program
            // cannot see the press and cannot drop it. This line shows the moments at which that can have happened.
            bool ownIsCurrent = _watcher.IsOwn(snapshot.CurrentId);
            double sinceConnect = SecondsSinceConnect(now);
            if (otherPlayed && !snapshot.AnyPlaying && !ownWasCurrent && sinceConnect < _config.ConnectStopSeconds)
                Log.Write($"UNGUARDED a session stopped {sinceConnect:0.0} s after the amplifier connected, and the own session was not the current one; a \"stop\" from the amplifier can be the cause");
            otherPlayed = snapshot.AnyPlaying;
            ownWasCurrent = ownIsCurrent;

            // The answer to the "stop" of the amplifier: the own session says "paused" for a short time, then the
            // sessions that the program paused get "play". The pause itself is sent in OnButton, without a wait.
            var (phase, answerIds) = _answer.Step(now, snapshot.Others.Select(o => (o.Id, o.Status)).ToList());
            switch (phase)
            {
                case AnswerPhase.Resume:
                    foreach (string id in answerIds)
                    {
                        var target = snapshot.Others.First(o => o.Status == PlayStatus.Paused && string.Equals(o.Id, id, StringComparison.OrdinalIgnoreCase));
                        bool ok = SessionWatcher.Send(target, ButtonAction.Play);
                        Log.Write($"play again to {target.Id} after the \"stop\" of the amplifier{(ok ? "" : " (not accepted)")}");
                    }
                    if (answerIds.Count == 0) Log.Write("the pause after the \"stop\" of the amplifier ended; no paused session to play again");
                    nextPoll = now; // see the new state at the next pass
                    break;
                case AnswerPhase.PlaysAgain:
                    Log.Write($"{answerIds[0]} plays again before the pause ended; the program sends no \"play\"");
                    break;
                case AnswerPhase.TooLate:
                    Log.Write("the pause after the \"stop\" of the amplifier ended too long ago; the program sends no \"play\"");
                    break;
            }
            bool answering = phase == AnswerPhase.Hold;

            // Without a session of another program, Windows has no "paused" to send. Then the program stays out.
            if (snapshot.Others.Count == 0)
            {
                Drop("no other program has a media session");
                _retake.Reset();
                faultSince = null; loggedCurrent = ""; previous = null;
                Thread.Sleep(100);
                continue;
            }

            // During the answer the state is "paused", also when sound still plays. The sound from before does not count after it.
            if (answering) _logic.Forget();
            var status = answering ? PlayStatus.Paused : _logic.Decide(now, audible, snapshot.AnyPlaying, haveSession: true);
            if (_own == null)
            {
                _own = new OwnSession(OnButton);
                _own.SetStatus(status);
                nextMetadata = DateTime.MinValue;
                Log.Write($"own session made, state {status}");
            }
            else if (_own.Status != status)
            {
                _own.SetStatus(status);
                Log.Write(answering ? "state Paused (answer to the \"stop\" of the amplifier)" : $"state {status} (sound {(audible ? "yes" : "no")})");
            }

            if (now >= nextMetadata)
            {
                nextMetadata = now.AddSeconds(1);
                var m = SessionWatcher.Read(snapshot.Others[0]);
                if (m != null && !m.SameText(_own.Metadata)) _own.SetMetadata(m);
            }

            // The poll is slower than Windows: a paused session stays "current" for less than 16 ms when the own
            // session plays, so the WARNING below cannot see it. This line counts each time that it can have happened.
            if (!ReferenceEquals(snapshot, previous))
            {
                if (previous != null && status == PlayStatus.Playing && previous.CurrentId.Length > 0 && !_watcher.IsOwn(previous.CurrentId)
                    && previous.CurrentStatus == PlayStatus.Playing
                    && !(snapshot.CurrentId == previous.CurrentId && snapshot.CurrentStatus == PlayStatus.Playing)
                    && !snapshot.Others.Any(o => o.Id == previous.CurrentId && o.Status == PlayStatus.Playing))
                    Log.Write($"EXPOSED the current session ({previous.CurrentId}) stopped playing; the amplifier can have got \"paused\" for a moment");
                previous = snapshot;
            }
            if (snapshot.CurrentId != loggedCurrent)
            {
                loggedCurrent = snapshot.CurrentId;
                Log.Write("current session: " + (ownIsCurrent ? "own" : snapshot.CurrentId.Length > 0 ? snapshot.CurrentId : "none"));
            }

            // The state that makes the amplifier go silent: sound plays, and the current session is a paused one.
            bool fault = audible && !ownIsCurrent && snapshot.CurrentId.Length > 0 && snapshot.CurrentStatus != PlayStatus.Playing;
            if (fault && faultSince == null) { faultSince = now; Log.Write($"WARNING sound plays and the current session ({snapshot.CurrentId}) does not play"); }
            else if (!fault && faultSince != null) { Log.Write($"the warning state ended after {(now - faultSince.Value).TotalMilliseconds:0} ms"); faultSince = null; }

            if (_config.TakeCurrent && _retake.Due(now, status == PlayStatus.Playing, ownIsCurrent))
            {
                // Only a new session gets "current" from a session that still plays (found by test, 2026-12-03).
                var old = _own;
                var fresh = new OwnSession(OnButton);
                fresh.SetMetadata(old.Metadata);
                fresh.SetStatus(PlayStatus.Playing);
                _own = fresh;
                old.Dispose();
                nextPoll = now.AddMilliseconds(100);
                Log.Write($"new own session to become current (try {_retake.TriesWithoutSuccess})");
            }
            Thread.Sleep(100);
        }
        _own?.Dispose();
        return 0;
    }

    void Drop(string reason)
    {
        if (_own == null) return;
        _own.Dispose();
        _own = null;
        Log.Write("own session removed: " + reason);
    }

    /// <summary>A media key, the media panel of Windows or a button of the amplifier. The press goes to the program that plays.</summary>
    void OnButton(RemoteButton button)
    {
        var now = DateTime.UtcNow;
        double sinceConnect = SecondsSinceConnect(now);
        var snapshot = _snapshot;
        if (ConnectGuard.Covers(button, sinceConnect, _config.ConnectStopSeconds))
        {
            // The amplifier sent this "stop" by itself. The program obeys it for a short time (see StopAnswer).
            // "Pause" and not "stop": "play" after "pause" is the pair that the media keys use. It is not known
            // that each program starts a stopped session again.
            var playing = snapshot.Others.Where(o => o.Status == PlayStatus.Playing).ToList();
            if (_answer.Begin(now, playing.Select(o => o.Id)))
            {
                var sent = playing.Select(o => o.Id + (SessionWatcher.Send(o, ButtonAction.Pause) ? "" : " (not accepted)")).ToList();
                Log.Write(sent.Count > 0
                    ? $"button {button}: {sinceConnect:0.0} s after the amplifier connected; pause to {string.Join(", ", sent)}, play again in {_resumeAfter:0.#} s"
                    : $"button {button}: {sinceConnect:0.0} s after the amplifier connected; no session plays, state Paused for {_resumeAfter:0.#} s");
                return;
            }
            // This connection had its answer already: a normal press.
        }
        var (index, action) = ButtonRouter.Route(button, snapshot.Others.Select(o => o.Status).ToList());
        if (index < 0 || action == ButtonAction.None) { Log.Write($"button {button}: nothing to do"); return; }
        var target = snapshot.Others[index];
        bool ok = SessionWatcher.Send(target, action);
        Log.Write($"button {button}: {action} to {target.Id}{(ok ? "" : " (not accepted)")}");
    }
}
