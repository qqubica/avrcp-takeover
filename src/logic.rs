//! The rules of the program, without Windows calls. `selftest` checks them.

use crate::moment::{Moment, Span};

#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum PlayStatus {
    #[default]
    Stopped,
    Playing,
    Paused,
}

/// The names of sessions and programs are the same in upper and lower case.
pub fn same_name(a: &str, b: &str) -> bool {
    a.chars()
        .flat_map(char::to_lowercase)
        .eq(b.chars().flat_map(char::to_lowercase))
}

/// The rule that removes the mute fault. The play state for the amplifier follows the sound,
/// not the state of one media session: while the PC sends sound, the state is "playing".
pub struct MediaLogic {
    hold: Span,
    last_audible: Moment,
}

impl MediaLogic {
    pub fn new(hold_seconds: f64) -> Self {
        MediaLogic {
            hold: Span::seconds(hold_seconds),
            last_audible: Moment::NEVER,
        }
    }

    pub fn decide(
        &mut self,
        now: Moment,
        audible: bool,
        any_session_playing: bool,
        have_session: bool,
    ) -> PlayStatus {
        if audible {
            self.last_audible = now;
        }
        if now - self.last_audible < self.hold || any_session_playing {
            PlayStatus::Playing
        } else if have_session {
            PlayStatus::Paused
        } else {
            PlayStatus::Stopped
        }
    }

    /// Sound from before this moment does not count any more: the hold ends now.
    pub fn forget(&mut self) {
        self.last_audible = Moment::NEVER;
    }
}

/// Decides when the program makes a new session to become the "current" session of Windows again.
/// Windows keeps a playing session as "current" until that session stops, so the program must ask
/// while the other session still plays. After some tries without success (8, about 20 s) the tries become rare.
pub struct RetakePolicy {
    wait: Span,
    gap: Span,
    slow_gap: Span,
    fast_tries: u32,
    not_current_since: Option<Moment>,
    last_try: Moment,
    tries_without_success: u32,
}

impl Default for RetakePolicy {
    fn default() -> Self {
        RetakePolicy::new(1.2, 2.5, 30.0, 8)
    }
}

impl RetakePolicy {
    pub fn new(
        wait_seconds: f64,
        gap_seconds: f64,
        slow_gap_seconds: f64,
        fast_tries: u32,
    ) -> Self {
        RetakePolicy {
            wait: Span::seconds(wait_seconds),
            gap: Span::seconds(gap_seconds),
            slow_gap: Span::seconds(slow_gap_seconds),
            fast_tries,
            not_current_since: None,
            last_try: Moment::NEVER,
            tries_without_success: 0,
        }
    }

    pub fn tries_without_success(&self) -> u32 {
        self.tries_without_success
    }

    /// Call this when the own session is removed. The next own session starts with a full wait and fast tries.
    pub fn reset(&mut self) {
        self.not_current_since = None;
        self.last_try = Moment::NEVER;
        self.tries_without_success = 0;
    }

    /// Call this at each poll. Returns true when the program must make a new session now.
    pub fn due(&mut self, now: Moment, own_plays: bool, own_is_current: bool) -> bool {
        if own_is_current {
            self.tries_without_success = 0;
        }
        if !own_plays || own_is_current {
            self.not_current_since = None;
            return false;
        }
        let since = *self.not_current_since.get_or_insert(now);
        if now - since < self.wait {
            return false;
        }
        let gap = if self.tries_without_success >= self.fast_tries {
            self.slow_gap
        } else {
            self.gap
        };
        if now - self.last_try < gap {
            return false;
        }
        self.last_try = now;
        self.tries_without_success += 1;
        true
    }
}

/// An amplifier can send "stop" by itself a few seconds after it connects (Denon PMA-150H: about 10 s after,
/// in 4 of 6 connections in which the own session was current). This rule says which press counts as that "stop".
/// The program gives that press a special answer (`StopAnswer`).
///
/// `seconds_since_connect`: time since the playback device of the amplifier became active.
/// `guard_seconds`: length of the guard. 0 = no guard.
pub fn connect_guard_covers(
    button: RemoteButton,
    seconds_since_connect: f64,
    guard_seconds: f64,
) -> bool {
    button == RemoteButton::Stop
        && seconds_since_connect >= 0.0
        && seconds_since_connect < guard_seconds
}

#[derive(Debug, PartialEq, Eq)]
pub enum AnswerPhase {
    /// No answer runs.
    Idle,
    /// The pause runs: the own session must say "paused".
    Hold,
    /// The pause ended now. The sessions with these names get "play".
    Resume(Vec<String>),
    /// This session, which the program paused, plays again before the pause ended. The program sends nothing.
    PlaysAgain(String),
    /// The program saw the end of the pause too late (the PC slept). The program sends nothing.
    TooLate,
}

/// The answer to the "stop" that the amplifier sends after it connects. The program does what a phone does:
/// it pauses the sessions that play, it says "paused", and after a short time it starts the same sessions again.
/// Two other answers failed with the Denon PMA-150H. When the program passed the "stop" on, the video stayed
/// stopped (2026-12-03, 2026-12-04). When the program dropped the "stop" and the sound went on, the amplifier
/// stayed silent (2026-12-05).
/// Each connection gets one answer. A second "stop" in the same connection is a normal press.
pub struct StopAnswer {
    pause: Span,
    used: bool,
    since: Option<Moment>,
    ids: Vec<String>,
    seen_not_playing: Vec<String>,
}

impl StopAnswer {
    pub fn new(pause_seconds: f64) -> Self {
        StopAnswer {
            pause: Span::seconds(pause_seconds.max(0.0)),
            used: false,
            since: None,
            ids: Vec::new(),
            seen_not_playing: Vec::new(),
        }
    }

    /// Call this when the amplifier connects or disconnects. The next "stop" gets an answer again.
    pub fn reset(&mut self) {
        self.used = false;
        self.since = None;
        self.ids.clear();
        self.seen_not_playing.clear();
    }

    /// Call this for the "stop" press, with the names of the sessions that play now. The caller sends "pause" to them.
    /// Returns false when this connection had its answer already. The press is then a normal press.
    pub fn begin<'a>(&mut self, now: Moment, playing: impl IntoIterator<Item = &'a str>) -> bool {
        if self.used {
            return false;
        }
        self.used = true;
        self.since = Some(now);
        self.ids.clear();
        for id in playing {
            add_name(&mut self.ids, id);
        }
        self.seen_not_playing.clear();
        true
    }

    /// Call this at each poll, with the sessions of other programs.
    pub fn step(&mut self, now: Moment, sessions: &[(&str, PlayStatus)]) -> AnswerPhase {
        const LATE_SECONDS: f64 = 2.0;
        let Some(since) = self.since else {
            return AnswerPhase::Idle;
        };
        let has = |id: &str, status: PlayStatus| {
            sessions
                .iter()
                .any(|(name, s)| *s == status && same_name(name, id))
        };

        let end = since + self.pause;
        if now < end {
            for id in &self.ids {
                // The "pause" needs a moment to show. Only a session that was seen paused can "play again".
                if !has(id, PlayStatus::Playing) {
                    add_name(&mut self.seen_not_playing, id);
                } else if self.seen_not_playing.iter().any(|seen| same_name(seen, id)) {
                    self.since = None;
                    return AnswerPhase::PlaysAgain(id.clone());
                }
            }
            return AnswerPhase::Hold;
        }
        self.since = None;
        if now - end > Span::seconds(LATE_SECONDS) {
            return AnswerPhase::TooLate;
        }
        // Only a session that is still paused gets "play". A session that plays, stopped or went away gets nothing.
        let paused = self
            .ids
            .iter()
            .filter(|id| !has(id, PlayStatus::Playing) && has(id, PlayStatus::Paused));
        AnswerPhase::Resume(paused.cloned().collect())
    }
}

fn add_name(names: &mut Vec<String>, name: &str) {
    if !names.iter().any(|n| same_name(n, name)) {
        names.push(name.to_string());
    }
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum RemoteButton {
    Play,
    Pause,
    Stop,
    Next,
    Previous,
    Other,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ButtonAction {
    Play,
    Pause,
    Toggle,
    Stop,
    Next,
    Previous,
}

/// Chooses the session of another program that gets a button press, and what it gets. None = nothing to do.
/// Windows sends "pause" to the program's session while the program reports "playing", also when the
/// session that the user means is paused (one of two videos). Then the press becomes a toggle,
/// which is what the key does without this program.
///
/// `sessions`: the other sessions. The session that played last is first.
pub fn route_button(
    button: RemoteButton,
    sessions: &[PlayStatus],
) -> Option<(usize, ButtonAction)> {
    let first = *sessions.first()?;
    let playing = sessions.iter().position(|s| *s == PlayStatus::Playing);
    let target = playing.unwrap_or(0);
    match button {
        RemoteButton::Pause => {
            Some(playing.map_or((0, ButtonAction::Toggle), |i| (i, ButtonAction::Pause)))
        }
        RemoteButton::Play if first == PlayStatus::Playing => None,
        RemoteButton::Play => Some((0, ButtonAction::Play)),
        RemoteButton::Stop => Some((target, ButtonAction::Stop)),
        RemoteButton::Next => Some((target, ButtonAction::Next)),
        RemoteButton::Previous => Some((target, ButtonAction::Previous)),
        RemoteButton::Other => None,
    }
}
