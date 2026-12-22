//! The media sessions of Windows (the list behind the media keys and the media panel).

use windows::core::{Result, HSTRING};
use windows::Media::Control::{
    GlobalSystemMediaTransportControlsSession as Session,
    GlobalSystemMediaTransportControlsSessionManager as SessionManager,
    GlobalSystemMediaTransportControlsSessionPlaybackStatus as SessionStatus,
};
use windows::Storage::Streams::IRandomAccessStreamReference;

use crate::logic::{same_name, ButtonAction, PlayStatus};
use crate::moment::Moment;

/// A media session of another program.
pub struct OtherSession {
    pub id: String,
    pub status: PlayStatus,
    handle: Session,
}

/// What Windows knows now. The session that played last is first in `others`.
#[derive(Default)]
pub struct Snapshot {
    pub others: Vec<OtherSession>,
    pub current_id: String,
    pub current_status: PlayStatus,
}

impl Snapshot {
    pub fn any_playing(&self) -> bool {
        self.others.iter().any(|o| o.status == PlayStatus::Playing)
    }

    pub fn describe(&self) -> String {
        if self.others.is_empty() {
            return "none".into();
        }
        self.others
            .iter()
            .map(|o| format!("{}={:?}", o.id, o.status))
            .collect::<Vec<_>>()
            .join(", ")
    }
}

#[derive(Clone, Default)]
pub struct Metadata {
    pub title: HSTRING,
    pub artist: HSTRING,
    pub album: HSTRING,
    pub thumbnail: Option<IRandomAccessStreamReference>,
}

impl Metadata {
    pub fn same_text(&self, other: &Metadata) -> bool {
        self.title == other.title && self.artist == other.artist && self.album == other.album
    }
}

/// Windows can answer "there is none" with success and no object. The `windows` crate makes an error with the code S_OK of that.
fn optional<T>(answer: Result<T>) -> Result<Option<T>> {
    match answer {
        Ok(object) => Ok(Some(object)),
        Err(e) if e.code().is_ok() => Ok(None),
        Err(e) => Err(e),
    }
}

fn status_of(session: &Session) -> Result<PlayStatus> {
    let Some(info) = optional(session.GetPlaybackInfo())? else {
        return Ok(PlayStatus::Stopped);
    };
    Ok(match info.PlaybackStatus()? {
        SessionStatus::Playing => PlayStatus::Playing,
        SessionStatus::Paused => PlayStatus::Paused,
        _ => PlayStatus::Stopped,
    })
}

/// Reads the list of sessions.
pub struct SessionWatcher {
    own_id: &'static str,
    ignore: Vec<String>,
    last_played: Vec<(String, Moment)>,
    manager: Option<SessionManager>,
}

impl SessionWatcher {
    pub fn new(own_id: &'static str, ignore: &[String]) -> Self {
        SessionWatcher {
            own_id,
            ignore: ignore.to_vec(),
            last_played: Vec::new(),
            manager: None,
        }
    }

    pub fn is_own(&self, id: &str) -> bool {
        same_name(id, self.own_id)
    }

    /// An empty snapshot when Windows does not answer.
    pub fn poll(&mut self, now: Moment) -> Snapshot {
        self.try_poll(now).unwrap_or_else(|_| {
            self.manager = None;
            Snapshot::default()
        })
    }

    fn manager(&mut self) -> Result<SessionManager> {
        if self.manager.is_none() {
            self.manager = Some(SessionManager::RequestAsync()?.join()?);
        }
        Ok(self.manager.clone().unwrap())
    }

    fn try_poll(&mut self, now: Moment) -> Result<Snapshot> {
        let sessions = self.manager()?.GetSessions()?;
        let count = sessions.Size()?;
        let mut others = Vec::new();
        for i in 0..count {
            let handle = sessions.GetAt(i)?;
            let id = handle.SourceAppUserModelId()?.to_string_lossy();
            if self.is_own(&id) || self.ignore.iter().any(|name| same_name(name, &id)) {
                continue;
            }
            let status = status_of(&handle)?;
            if status == PlayStatus::Playing {
                self.played(&id, now);
            }
            others.push(OtherSession { id, status, handle });
        }
        // The sort is stable, so sessions that never played keep the order of Windows.
        others.sort_by_key(|o| std::cmp::Reverse(self.last_played(&o.id)));
        let mut current = optional(self.manager()?.GetCurrentSession())?;
        if current.is_none() && count > 0 {
            // After a program replaces its session with a new one, this object can say "no current session" until the next change,
            // although Windows has one (3 of about 500 times). A new object knows it.
            self.manager = None;
            current = optional(self.manager()?.GetCurrentSession())?;
        }
        // The state comes from the current session itself: one program can have two sessions with the same name (Chrome does).
        let (current_id, current_status) = match current {
            Some(current) => (
                current.SourceAppUserModelId()?.to_string_lossy(),
                status_of(&current)?,
            ),
            None => Default::default(),
        };
        Ok(Snapshot {
            others,
            current_id,
            current_status,
        })
    }

    fn played(&mut self, id: &str, now: Moment) {
        match self
            .last_played
            .iter_mut()
            .find(|(name, _)| same_name(name, id))
        {
            Some((_, at)) => *at = now,
            None => self.last_played.push((id.to_string(), now)),
        }
    }

    fn last_played(&self, id: &str) -> Moment {
        self.last_played
            .iter()
            .find(|(name, _)| same_name(name, id))
            .map_or(Moment::NEVER, |(_, at)| *at)
    }
}

impl OtherSession {
    /// Title and picture. None when Windows does not answer.
    pub fn metadata(&self) -> Option<Metadata> {
        let read = || -> Result<Metadata> {
            let p = self.handle.TryGetMediaPropertiesAsync()?.join()?;
            Ok(Metadata {
                title: p.Title()?,
                artist: p.Artist()?,
                album: p.AlbumTitle()?,
                thumbnail: optional(p.Thumbnail())?,
            })
        };
        read().ok()
    }

    /// Returns false when the other program does not accept the press.
    pub fn send(&self, action: ButtonAction) -> bool {
        let session = &self.handle;
        let sent = match action {
            ButtonAction::Play => session.TryPlayAsync(),
            ButtonAction::Pause => session.TryPauseAsync(),
            ButtonAction::Toggle => session.TryTogglePlayPauseAsync(),
            ButtonAction::Stop => session.TryStopAsync(),
            ButtonAction::Next => session.TrySkipNextAsync(),
            ButtonAction::Previous => session.TrySkipPreviousAsync(),
        };
        sent.and_then(|answer| answer.join()).unwrap_or(false)
    }
}
