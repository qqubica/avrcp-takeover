//! The program's own media session.

use windows::core::{Result, HSTRING};
use windows::Foundation::TypedEventHandler;
use windows::Media::Playback::MediaPlayer;
use windows::Media::{
    MediaPlaybackStatus, MediaPlaybackType, SystemMediaTransportControls,
    SystemMediaTransportControlsButton as Button,
    SystemMediaTransportControlsButtonPressedEventArgs as ButtonPressed,
};
use windows::Storage::Streams::{
    IRandomAccessStreamReference, InMemoryRandomAccessStream, RandomAccessStream,
    RandomAccessStreamReference,
};

use crate::logic::{PlayStatus, RemoteButton};
use crate::sessions::Metadata;

/// Windows sends the play state of its "current" session to the amplifier (service BthAvctpSvc, class
/// NpsmMediaController). This session says "playing" while sound plays. It plays no sound itself.
/// When this value goes away, the session leaves the list of Windows.
pub struct OwnSession {
    player: MediaPlayer,
    controls: SystemMediaTransportControls,
    status: PlayStatus,
    metadata: Metadata,
}

impl OwnSession {
    /// `pressed` runs on a thread of Windows.
    pub fn new(pressed: impl Fn(RemoteButton) + Send + Sync + 'static) -> Result<OwnSession> {
        let player = MediaPlayer::new()?;
        player.CommandManager()?.SetIsEnabled(false)?; // the program sets the state itself
        let controls = player.SystemMediaTransportControls()?;
        controls.SetIsEnabled(true)?;
        controls.SetIsStopEnabled(true)?;
        controls.SetIsPauseEnabled(true)?;
        controls.SetIsPlayEnabled(true)?;
        controls.SetIsPreviousEnabled(true)?;
        controls.SetIsNextEnabled(true)?;
        controls.ButtonPressed(&TypedEventHandler::<
            SystemMediaTransportControls,
            ButtonPressed,
        >::new(move |_, press| {
            pressed(match press.ok()?.Button()? {
                Button::Play => RemoteButton::Play,
                Button::Pause => RemoteButton::Pause,
                Button::Stop => RemoteButton::Stop,
                Button::Next => RemoteButton::Next,
                Button::Previous => RemoteButton::Previous,
                _ => RemoteButton::Other,
            });
            Ok(())
        }))?;
        controls
            .DisplayUpdater()?
            .SetType(MediaPlaybackType::Music)?;
        let mut session = OwnSession {
            player,
            controls,
            status: PlayStatus::Stopped,
            metadata: Metadata::default(),
        };
        session.set_metadata(Metadata::default())?;
        Ok(session)
    }

    pub fn status(&self) -> PlayStatus {
        self.status
    }

    pub fn metadata(&self) -> &Metadata {
        &self.metadata
    }

    pub fn set_status(&mut self, status: PlayStatus) -> Result<()> {
        self.status = status;
        self.controls.SetPlaybackStatus(match status {
            PlayStatus::Playing => MediaPlaybackStatus::Playing,
            PlayStatus::Paused => MediaPlaybackStatus::Paused,
            PlayStatus::Stopped => MediaPlaybackStatus::Stopped,
        })
    }

    pub fn set_metadata(&mut self, m: Metadata) -> Result<()> {
        let display = self.controls.DisplayUpdater()?;
        let music = display.MusicProperties()?;
        music.SetTitle(&if m.title.is_empty() {
            HSTRING::from("Sound to the amplifier")
        } else {
            m.title.clone()
        })?;
        music.SetArtist(&m.artist)?;
        music.SetAlbumTitle(&m.album)?;
        display.SetThumbnail(
            m.thumbnail
                .as_ref()
                .and_then(|picture| copy(picture).ok())
                .as_ref(),
        )?;
        self.metadata = m;
        display.Update()
    }
}

/// The picture belongs to the other program, so the session gets a copy.
fn copy(picture: &IRandomAccessStreamReference) -> Result<RandomAccessStreamReference> {
    let from = picture.OpenReadAsync()?.join()?;
    let memory = InMemoryRandomAccessStream::new()?;
    RandomAccessStream::CopyAsync(&from, &memory)?.join()?;
    from.Close()?;
    memory.Seek(0)?;
    RandomAccessStreamReference::CreateFromStream(&memory)
}

impl Drop for OwnSession {
    fn drop(&mut self) {
        let close = || -> Result<()> {
            self.controls
                .SetPlaybackStatus(MediaPlaybackStatus::Closed)?;
            self.controls.SetIsEnabled(false)?;
            self.player.Close()
        };
        let _ = close();
    }
}
