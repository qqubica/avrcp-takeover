//! The main loop.

use std::sync::{Arc, Mutex};

use windows::core::HSTRING;
use windows::Win32::System::Threading::Sleep;
use windows::Win32::System::WinRT::{RoInitialize, RO_INIT_MULTITHREADED};
use windows::Win32::UI::Shell::SetCurrentProcessExplicitAppUserModelID;

use crate::config::Config;
use crate::log;
use crate::logic::{
    connect_guard_covers, route_button, same_name, AnswerPhase, ButtonAction, MediaLogic,
    PlayStatus, RemoteButton, RetakePolicy, StopAnswer,
};
use crate::moment::{Moment, Span};
use crate::own_session::OwnSession;
use crate::sessions::{SessionWatcher, Snapshot};
use crate::sound::{find_bluetooth_device, find_device, SoundMeter};

/// Windows shows this name as the owner of the session, and the program finds its own session by it.
pub const OWN_ID: &str = "avrcp-takeover";
const AUDIBLE_LEVEL: f32 = 0.0002;
/// So long after the amplifier went away, a new process takes over the wait.
const AWAY_SECONDS: f64 = 10.0;

/// Runs in the session of the user, without admin rights. While the amplifier is connected and another
/// program has a media session, it keeps its own session, which says "playing" while sound goes to the amplifier.
/// It changes nothing in Windows: no service, no driver, no setting.
pub struct Proxy {
    config: Config,
    /// For tests: the device that is there at the first check counts as connected at that moment.
    connected_now: bool,
    watcher: SessionWatcher,
    meter: SoundMeter,
    logic: MediaLogic,
    retake: RetakePolicy,
    own: Option<OwnSession>,
    media_ready: bool,
    shared: Arc<Shared>,
}

/// What a button press needs. Windows reports a press on a thread of its own.
struct Shared {
    snapshot: Mutex<Arc<Snapshot>>,
    answer: Mutex<StopAnswer>,
    /// The moment at which the amplifier connected. None = not known (it was connected before the program started).
    connected_at: Mutex<Option<Moment>>,
    connect_stop_seconds: f64,
    /// 0.5 or more. Shorter than this, the "pause" does not show in the list of sessions before the "play" is due.
    resume_after: f64,
}

impl Proxy {
    pub fn new(config: Config, connected_now: bool) -> Proxy {
        let resume_after = config.resume_after_seconds.max(0.5);
        Proxy {
            connected_now,
            watcher: SessionWatcher::new(OWN_ID, &config.ignore),
            meter: SoundMeter::default(),
            logic: MediaLogic::new(config.hold_seconds),
            retake: RetakePolicy::default(),
            own: None,
            media_ready: false,
            shared: Arc::new(Shared {
                snapshot: Mutex::default(),
                answer: Mutex::new(StopAnswer::new(resume_after)),
                connected_at: Mutex::new(None),
                connect_stop_seconds: config.connect_stop_seconds,
                resume_after,
            }),
            config,
        }
    }

    /// Ok: the amplifier was connected and went away. The caller gives the wait to a new process, or calls this again.
    /// Err: Windows refuses something that the program needs.
    ///
    /// `goes_on`: the program waited for the amplifier already, so the first lines are in the log.
    pub fn run(&mut self, goes_on: bool) -> Result<(), String> {
        if !goes_on {
            log::write(format!(
                "start, devices: {}, hold {} s, take current {}, answer stop {} s after connect, play again after {} s",
                self.config.describe_devices(),
                self.config.hold_seconds,
                if self.config.take_current { "True" } else { "False" },
                self.config.connect_stop_seconds,
                self.shared.resume_after
            ));
        }

        let mut endpoint: Option<String> = None;
        let mut endpoint_known = goes_on;
        let mut away_since: Option<Moment> = None;
        let (mut next_endpoint_check, mut next_poll, mut next_metadata) =
            (Moment::NEVER, Moment::NEVER, Moment::NEVER);
        let mut fault_since: Option<Moment> = None;
        let (mut logged_current, mut logged_sessions) = (String::new(), String::new());
        let mut previous: Option<Arc<Snapshot>> = None;
        let (mut other_played, mut own_was_current) = (false, false);
        loop {
            let now = Moment::now();
            if now >= next_endpoint_check {
                next_endpoint_check = now + Span::seconds(1.0);
                let found = self.find_endpoint();
                if found != endpoint || !endpoint_known {
                    match &found {
                        Some(id) => {
                            log::write(format!("the amplifier is connected, playback device {id}"))
                        }
                        None => log::write("the amplifier is not connected"),
                    }
                }
                if found != endpoint {
                    if found.is_some() {
                        // A device that is there at the first check was connected before the program started: no guard then.
                        *self.shared.connected_at.lock().unwrap() =
                            (endpoint_known || self.connected_now).then_some(now);
                    }
                    away_since = found.is_none().then_some(now);
                    self.shared.answer.lock().unwrap().reset();
                }
                endpoint = found;
                endpoint_known = true;
            }
            let Some(device) = &endpoint else {
                self.remove_own("the amplifier is not connected");
                (fault_since, previous) = (None, None);
                logged_current.clear();
                logged_sessions.clear();
                (other_played, own_was_current) = (false, false);
                if away_since.is_some_and(|since| now - since > Span::seconds(AWAY_SECONDS)) {
                    return Ok(());
                }
                sleep(500);
                continue;
            };
            self.prepare_media()?;

            let audible = self.meter.peak(device, now) > AUDIBLE_LEVEL;
            if now >= next_poll {
                next_poll = now + Span::seconds(0.2);
                *self.shared.snapshot.lock().unwrap() = Arc::new(self.watcher.poll(now));
            }
            let snapshot = Arc::clone(&self.shared.snapshot.lock().unwrap());
            let any_playing = snapshot.any_playing();
            let sessions = snapshot.describe();
            if sessions != logged_sessions {
                log::write(format!("sessions of other programs: {sessions}"));
                logged_sessions = sessions;
            }

            // A "stop" from the amplifier goes to the current session. When that is not the own session, the program
            // cannot see the press and cannot drop it. This line shows the moments at which that can have happened.
            let own_is_current = self.watcher.is_own(&snapshot.current_id);
            let since_connect = self.shared.seconds_since_connect(now);
            if other_played
                && !any_playing
                && !own_was_current
                && since_connect < self.config.connect_stop_seconds
            {
                log::write(format!(
                    "UNGUARDED a session stopped {since_connect:.1} s after the amplifier connected, and the own session was not \
                     the current one; a \"stop\" from the amplifier can be the cause"
                ));
            }
            other_played = any_playing;
            own_was_current = own_is_current;

            // The answer to the "stop" of the amplifier: the own session says "paused" for a short time, then the
            // sessions that the program paused get "play". The pause itself is sent in `on_button`, without a wait.
            let states: Vec<_> = snapshot
                .others
                .iter()
                .map(|o| (o.id.as_str(), o.status))
                .collect();
            let phase = self.shared.answer.lock().unwrap().step(now, &states);
            let answering = phase == AnswerPhase::Hold;
            match phase {
                AnswerPhase::Idle | AnswerPhase::Hold => {}
                AnswerPhase::Resume(ids) => {
                    for id in &ids {
                        let paused = snapshot
                            .others
                            .iter()
                            .find(|o| o.status == PlayStatus::Paused && same_name(&o.id, id));
                        if let Some(target) = paused {
                            let accepted = accepted(target.send(ButtonAction::Play));
                            log::write(format!(
                                "play again to {} after the \"stop\" of the amplifier{accepted}",
                                target.id
                            ));
                        }
                    }
                    if ids.is_empty() {
                        log::write("the pause after the \"stop\" of the amplifier ended; no paused session to play again");
                    }
                    next_poll = now; // see the new state at the next pass
                }
                AnswerPhase::PlaysAgain(id) => {
                    log::write(format!(
                        "{id} plays again before the pause ended; the program sends no \"play\""
                    ));
                }
                AnswerPhase::TooLate => {
                    log::write("the pause after the \"stop\" of the amplifier ended too long ago; the program sends no \"play\"");
                }
            }

            // Without a session of another program, Windows has no "paused" to send. Then the program stays out.
            if snapshot.others.is_empty() {
                self.remove_own("no other program has a media session");
                (fault_since, previous) = (None, None);
                logged_current.clear();
                sleep(100);
                continue;
            }

            // During the answer the state is "paused", also when sound still plays. The sound from before does not count after it.
            let status = if answering {
                self.logic.forget();
                PlayStatus::Paused
            } else {
                self.logic.decide(now, audible, any_playing, true)
            };
            let own = match &mut self.own {
                Some(own) => {
                    if own.status() != status {
                        own.set_status(status).map_err(own_session_error)?;
                        log::write(if answering {
                            "state Paused (answer to the \"stop\" of the amplifier)".to_string()
                        } else {
                            format!(
                                "state {status:?} (sound {})",
                                if audible { "yes" } else { "no" }
                            )
                        });
                    }
                    own
                }
                empty => {
                    let mut own = new_session(&self.shared)?;
                    own.set_status(status).map_err(own_session_error)?;
                    next_metadata = Moment::NEVER;
                    log::write(format!("own session made, state {status:?}"));
                    empty.insert(own)
                }
            };

            if now >= next_metadata {
                next_metadata = now + Span::seconds(1.0);
                if let Some(m) = snapshot.others[0]
                    .metadata()
                    .filter(|m| !m.same_text(own.metadata()))
                {
                    own.set_metadata(m).map_err(own_session_error)?;
                }
            }

            // The poll is slower than Windows: a paused session stays "current" for less than 16 ms when the own
            // session plays, so the WARNING below cannot see it. This line counts each time that it can have happened.
            if !previous.as_ref().is_some_and(|p| Arc::ptr_eq(p, &snapshot)) {
                if let Some(p) = previous.replace(Arc::clone(&snapshot)) {
                    let plays = |o: &crate::sessions::OtherSession| {
                        o.id == p.current_id && o.status == PlayStatus::Playing
                    };
                    if status == PlayStatus::Playing
                        && !p.current_id.is_empty()
                        && !self.watcher.is_own(&p.current_id)
                        && p.current_status == PlayStatus::Playing
                        && !(snapshot.current_id == p.current_id
                            && snapshot.current_status == PlayStatus::Playing)
                        && !snapshot.others.iter().any(plays)
                    {
                        log::write(format!(
                            "EXPOSED the current session ({}) stopped playing; the amplifier can have got \"paused\" for a moment",
                            p.current_id
                        ));
                    }
                }
            }
            if snapshot.current_id != logged_current {
                logged_current.clone_from(&snapshot.current_id);
                log::write(format!(
                    "current session: {}",
                    if own_is_current {
                        "own"
                    } else if logged_current.is_empty() {
                        "none"
                    } else {
                        &logged_current
                    }
                ));
            }

            // The state that makes the amplifier go silent: sound plays, and the current session is a paused one.
            let fault = audible
                && !own_is_current
                && !snapshot.current_id.is_empty()
                && snapshot.current_status != PlayStatus::Playing;
            match fault_since {
                None if fault => {
                    fault_since = Some(now);
                    log::write(format!(
                        "WARNING sound plays and the current session ({}) does not play",
                        snapshot.current_id
                    ));
                }
                Some(since) if !fault => {
                    fault_since = None;
                    log::write(format!(
                        "the warning state ended after {:.0} ms",
                        (now - since).as_seconds() * 1000.0
                    ));
                }
                _ => {}
            }

            if self.config.take_current
                && self
                    .retake
                    .due(now, status == PlayStatus::Playing, own_is_current)
            {
                // Only a new session gets "current" from a session that still plays (found by test, 2026-12-03).
                let mut fresh = new_session(&self.shared)?;
                fresh
                    .set_metadata(own.metadata().clone())
                    .map_err(own_session_error)?;
                fresh
                    .set_status(PlayStatus::Playing)
                    .map_err(own_session_error)?;
                *own = fresh; // the old session ends here
                next_poll = now + Span::seconds(0.1);
                log::write(format!(
                    "new own session to become current (try {})",
                    self.retake.tries_without_success()
                ));
            }
            sleep(100);
        }
    }

    fn find_endpoint(&self) -> Option<String> {
        if self.config.devices.is_empty() {
            return find_bluetooth_device();
        }
        self.config
            .devices
            .iter()
            .find_map(|device| find_device(device))
    }

    /// COM and the name of the program, before the first use of media sessions. Not at the start: the DLLs behind these calls
    /// stay out of the memory until the amplifier connects for the first time (see build.rs).
    fn prepare_media(&mut self) -> Result<(), String> {
        if !self.media_ready {
            prepare_com()?;
            unsafe { SetCurrentProcessExplicitAppUserModelID(&HSTRING::from(OWN_ID)) }
                .map_err(|e| format!("the name of the program: {e}"))?;
            self.media_ready = true;
        }
        Ok(())
    }

    fn remove_own(&mut self, reason: &str) {
        self.retake.reset();
        if self.own.take().is_some() {
            log::write(format!("own session removed: {reason}"));
        }
    }
}

/// The program has no window, so its threads are in the multithreaded apartment.
pub fn prepare_com() -> Result<(), String> {
    unsafe { RoInitialize(RO_INIT_MULTITHREADED) }.map_err(|e| format!("COM: {e}"))
}

fn new_session(shared: &Arc<Shared>) -> Result<OwnSession, String> {
    let shared = Arc::clone(shared);
    OwnSession::new(move |button| shared.on_button(button)).map_err(own_session_error)
}

fn own_session_error(e: windows::core::Error) -> String {
    format!("the own session: {e}")
}

fn sleep(milliseconds: u32) {
    // The Sleep of Windows, not the one of Rust: that one makes a timer with a high resolution, and this loop needs none.
    unsafe { Sleep(milliseconds) }
}

/// The end of a log line about a press that the program sent.
fn accepted(yes: bool) -> &'static str {
    if yes {
        ""
    } else {
        " (not accepted)"
    }
}

impl Shared {
    /// Seconds since the amplifier connected. A very large number when the moment is not known.
    fn seconds_since_connect(&self, now: Moment) -> f64 {
        self.connected_at
            .lock()
            .unwrap()
            .map_or(f64::MAX, |at| (now - at).as_seconds())
    }

    /// A media key, the media panel of Windows or a button of the amplifier. The press goes to the program that plays.
    fn on_button(&self, button: RemoteButton) {
        let now = Moment::now();
        let since_connect = self.seconds_since_connect(now);
        let snapshot = Arc::clone(&self.snapshot.lock().unwrap());
        if connect_guard_covers(button, since_connect, self.connect_stop_seconds) {
            // The amplifier sent this "stop" by itself. The program obeys it for a short time (see StopAnswer).
            // "Pause" and not "stop": "play" after "pause" is the pair that the media keys use. It is not known
            // that each program starts a stopped session again.
            let playing: Vec<_> = snapshot
                .others
                .iter()
                .filter(|o| o.status == PlayStatus::Playing)
                .collect();
            let first = self
                .answer
                .lock()
                .unwrap()
                .begin(now, playing.iter().map(|o| o.id.as_str()));
            if first {
                let sent: Vec<_> = playing
                    .iter()
                    .map(|o| format!("{}{}", o.id, accepted(o.send(ButtonAction::Pause))))
                    .collect();
                let pause = short(self.resume_after);
                let result = if sent.is_empty() {
                    format!("no session plays, state Paused for {pause} s")
                } else {
                    format!("pause to {}, play again in {pause} s", sent.join(", "))
                };
                log::write(format!("button {button:?}: {since_connect:.1} s after the amplifier connected; {result}"));
                return;
            }
            // This connection had its answer already: a normal press.
        }
        let states: Vec<_> = snapshot.others.iter().map(|o| o.status).collect();
        let Some((index, action)) = route_button(button, &states) else {
            log::write(format!("button {button:?}: nothing to do"));
            return;
        };
        let target = &snapshot.others[index];
        let accepted = accepted(target.send(action));
        log::write(format!(
            "button {button:?}: {action:?} to {}{accepted}",
            target.id
        ));
    }
}

/// One digit after the point at most: 3, 2.5.
fn short(seconds: f64) -> String {
    let text = format!("{seconds:.1}");
    text.strip_suffix(".0").map_or(text.clone(), String::from)
}
