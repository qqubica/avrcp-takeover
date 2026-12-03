using System.Runtime.InteropServices;
using Windows.Media;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace AvrcpTakeover;

/// <summary>
/// The program's own media session. Windows sends the play state of its "current" session to the
/// amplifier (service BthAvctpSvc, class NpsmMediaController). This session says "playing" while sound plays.
/// It plays no sound itself.
/// </summary>
public sealed class OwnSession : IDisposable
{
    readonly MediaPlayer _player;
    readonly SystemMediaTransportControls _controls;
    PlayStatus _status = PlayStatus.Stopped;
    Metadata _metadata = Metadata.Empty;

    public PlayStatus Status => _status;
    public Metadata Metadata => _metadata;

    public OwnSession(Action<RemoteButton> pressed)
    {
        _player = new MediaPlayer();
        _player.CommandManager.IsEnabled = false; // the program sets the state itself
        _controls = _player.SystemMediaTransportControls;
        _controls.IsEnabled = true;
        _controls.IsPlayEnabled = _controls.IsPauseEnabled = _controls.IsStopEnabled = true;
        _controls.IsNextEnabled = _controls.IsPreviousEnabled = true;
        _controls.ButtonPressed += (_, e) => pressed(e.Button switch
        {
            SystemMediaTransportControlsButton.Play => RemoteButton.Play,
            SystemMediaTransportControlsButton.Pause => RemoteButton.Pause,
            SystemMediaTransportControlsButton.Stop => RemoteButton.Stop,
            SystemMediaTransportControlsButton.Next => RemoteButton.Next,
            SystemMediaTransportControlsButton.Previous => RemoteButton.Previous,
            _ => RemoteButton.Other,
        });
        _controls.DisplayUpdater.Type = MediaPlaybackType.Music;
        SetMetadata(Metadata.Empty);
    }

    public void SetStatus(PlayStatus status)
    {
        _status = status;
        _controls.PlaybackStatus = status switch
        {
            PlayStatus.Playing => MediaPlaybackStatus.Playing,
            PlayStatus.Paused => MediaPlaybackStatus.Paused,
            _ => MediaPlaybackStatus.Stopped,
        };
    }

    public void SetMetadata(Metadata m)
    {
        _metadata = m;
        var music = _controls.DisplayUpdater.MusicProperties;
        music.Title = m.Title.Length > 0 ? m.Title : "Sound to the amplifier";
        music.Artist = m.Artist;
        music.AlbumTitle = m.Album;
        _controls.DisplayUpdater.Thumbnail = CopyPicture(m.Thumbnail);
        _controls.DisplayUpdater.Update();
    }

    /// <summary>The picture belongs to the other program, so the session gets a copy. Returns null when the copy fails.</summary>
    static RandomAccessStreamReference? CopyPicture(IRandomAccessStreamReference? source)
    {
        if (source == null) return null;
        try
        {
            using var input = source.OpenReadAsync().AsTask().GetAwaiter().GetResult();
            var memory = new InMemoryRandomAccessStream();
            RandomAccessStream.CopyAsync(input, memory).AsTask().GetAwaiter().GetResult();
            memory.Seek(0);
            return RandomAccessStreamReference.CreateFromStream(memory);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or TaskCanceledException or IOException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            _controls.PlaybackStatus = MediaPlaybackStatus.Closed;
            _controls.IsEnabled = false;
            _player.Dispose();
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or ObjectDisposedException) { }
    }
}
