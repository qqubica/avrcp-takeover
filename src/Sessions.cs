using System.Runtime.InteropServices;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace AvrcpTakeover;

/// <summary>A media session of another program.</summary>
public sealed record OtherSession(string Id, PlayStatus Status, GlobalSystemMediaTransportControlsSession Handle);

/// <summary>What Windows knows now. The session that played last is first in Others.</summary>
public sealed record SessionSnapshot(IReadOnlyList<OtherSession> Others, string CurrentId, PlayStatus CurrentStatus)
{
    public static readonly SessionSnapshot Empty = new(Array.Empty<OtherSession>(), "", PlayStatus.Stopped);
    public bool AnyPlaying => Others.Any(o => o.Status == PlayStatus.Playing);
    public string Describe() => Others.Count == 0 ? "none" : string.Join(", ", Others.Select(o => $"{o.Id}={o.Status}"));
}

public sealed record Metadata(string Title, string Artist, string Album, IRandomAccessStreamReference? Thumbnail)
{
    public static readonly Metadata Empty = new("", "", "", null);
    public bool SameText(Metadata o) => Title == o.Title && Artist == o.Artist && Album == o.Album;
}

/// <summary>Reads the media sessions of Windows (the list behind the media keys and the media panel).</summary>
public sealed class SessionWatcher
{
    readonly string _ownId;
    readonly HashSet<string> _ignore;
    readonly Dictionary<string, DateTime> _lastPlayed = new(StringComparer.OrdinalIgnoreCase);
    GlobalSystemMediaTransportControlsSessionManager? _manager;

    public SessionWatcher(string ownId, IEnumerable<string>? ignore = null)
    {
        _ownId = ownId;
        _ignore = new HashSet<string>(ignore ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
    }

    public bool IsOwn(string id) => string.Equals(id, _ownId, StringComparison.OrdinalIgnoreCase);

    static PlayStatus Map(GlobalSystemMediaTransportControlsSessionPlaybackStatus? s) => s switch
    {
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlayStatus.Playing,
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlayStatus.Paused,
        _ => PlayStatus.Stopped,
    };

    public SessionSnapshot Poll(DateTime now)
    {
        try
        {
            _manager ??= GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().GetAwaiter().GetResult();
            var others = new List<OtherSession>();
            foreach (var s in _manager.GetSessions())
            {
                string id = s.SourceAppUserModelId ?? "";
                if (IsOwn(id) || _ignore.Contains(id)) continue;
                var status = Map(s.GetPlaybackInfo()?.PlaybackStatus);
                if (status == PlayStatus.Playing) _lastPlayed[id] = now;
                others.Add(new OtherSession(id, status, s));
            }
            // OrderByDescending is stable, so sessions that never played keep the order of Windows.
            var ordered = others.OrderByDescending(o => _lastPlayed.TryGetValue(o.Id, out var t) ? t : DateTime.MinValue).ToList();
            // The state comes from the current session itself: one program can have two sessions with the same name (Chrome does).
            var current = _manager.GetCurrentSession();
            return new SessionSnapshot(ordered, current?.SourceAppUserModelId ?? "", Map(current?.GetPlaybackInfo()?.PlaybackStatus));
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            _manager = null;
            return SessionSnapshot.Empty;
        }
    }

    /// <summary>Title and picture of one session. Returns null when Windows does not answer.</summary>
    public static Metadata? Read(OtherSession session)
    {
        try
        {
            var p = session.Handle.TryGetMediaPropertiesAsync().AsTask().GetAwaiter().GetResult();
            return p == null ? null : new Metadata(p.Title ?? "", p.Artist ?? "", p.AlbumTitle ?? "", p.Thumbnail);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or TaskCanceledException)
        {
            return null;
        }
    }

    public static bool Send(OtherSession session, ButtonAction action)
    {
        try
        {
            var s = session.Handle;
            return action switch
            {
                ButtonAction.Play => s.TryPlayAsync().AsTask().GetAwaiter().GetResult(),
                ButtonAction.Pause => s.TryPauseAsync().AsTask().GetAwaiter().GetResult(),
                ButtonAction.Toggle => s.TryTogglePlayPauseAsync().AsTask().GetAwaiter().GetResult(),
                ButtonAction.Stop => s.TryStopAsync().AsTask().GetAwaiter().GetResult(),
                ButtonAction.Next => s.TrySkipNextAsync().AsTask().GetAwaiter().GetResult(),
                ButtonAction.Previous => s.TrySkipPreviousAsync().AsTask().GetAwaiter().GetResult(),
                _ => false,
            };
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or TaskCanceledException)
        {
            return false;
        }
    }
}
