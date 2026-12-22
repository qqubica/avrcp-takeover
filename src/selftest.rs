//! Checks the rules without Bluetooth and without Windows media sessions. Run: avrcp-takeover selftest

use crate::config::Config;
use crate::logic::{
    connect_guard_covers, route_button, AnswerPhase, ButtonAction, MediaLogic,
    PlayStatus::{self, Paused, Playing, Stopped},
    RemoteButton, RetakePolicy, StopAnswer,
};
use crate::moment::{Moment, Span};

#[derive(Default)]
struct Results {
    passed: u32,
    failed: u32,
}

impl Results {
    fn check(&mut self, name: &str, ok: bool) {
        if ok {
            self.passed += 1;
        } else {
            self.failed += 1;
            println!("FAIL {name}");
        }
    }
}

/// A moment of the test, in seconds after its start.
fn at(seconds: f64) -> Moment {
    let start = Moment::NEVER + Span::seconds(1_767_225_600.0); // 2026-01-01
    start + Span::seconds(seconds)
}

pub fn run() -> u8 {
    let mut results = Results::default();
    let r = &mut results;
    mute_rule(r);
    retake_rule(r);
    connect_guard(r);
    stop_answer(r);
    buttons(r);
    settings(r);
    println!(
        "selftest: {} passed, {} failed",
        results.passed, results.failed
    );
    u8::from(results.failed > 0)
}

/// The rule against the mute fault: sound decides, not the media session.
fn mute_rule(r: &mut Results) {
    let mut logic = MediaLogic::new(3.0);
    r.check(
        "two videos, one paused, sound plays",
        logic.decide(at(0.0), true, false, true) == Playing,
    );
    r.check(
        "short silence keeps playing",
        logic.decide(at(2.0), false, false, true) == Playing,
    );
    r.check(
        "long silence is paused",
        logic.decide(at(4.0), false, false, true) == Paused,
    );
    r.check(
        "silent but a session plays",
        logic.decide(at(5.0), false, true, true) == Playing,
    );
    r.check(
        "no session is stopped",
        logic.decide(at(9.0), false, false, false) == Stopped,
    );
    r.check(
        "sound returns at once",
        logic.decide(at(10.0), true, false, true) == Playing,
    );
    logic.forget();
    r.check(
        "forget ends the hold",
        logic.decide(at(10.1), false, false, true) == Paused,
    );
    r.check(
        "sound after forget plays",
        logic.decide(at(10.2), true, false, true) == Playing,
    );
}

/// When to make a new session to become "current" again.
fn retake_rule(r: &mut Results) {
    let mut retake = RetakePolicy::new(1.2, 2.5, 30.0, 3);
    r.check("retake: own is current", !retake.due(at(0.0), true, true));
    r.check("retake: not at once", !retake.due(at(1.0), true, false));
    r.check(
        "retake: not before the wait ends",
        !retake.due(at(2.0), true, false),
    );
    r.check("retake: after the wait", retake.due(at(2.3), true, false));
    r.check(
        "retake: not again in the gap",
        !retake.due(at(3.0), true, false),
    );
    r.check(
        "retake: again after the gap",
        retake.due(at(4.9), true, false),
    );
    r.check(
        "retake: third try",
        retake.due(at(7.5), true, false) && retake.tries_without_success() == 3,
    );
    r.check(
        "retake: rare after 3 tries",
        !retake.due(at(20.0), true, false),
    );
    r.check("retake: rare try", retake.due(at(38.0), true, false));
    r.check(
        "retake: success resets",
        !retake.due(at(39.0), true, true) && retake.tries_without_success() == 0,
    );
    r.check(
        "retake: not while own is paused",
        !retake.due(at(60.0), false, false),
    );
    r.check(
        "retake: wait starts when own plays",
        !retake.due(at(61.0), true, false) && retake.due(at(62.3), true, false),
    );

    // The own session does not become current in this time, with a poll each 0.1 s.
    let try_for = |policy: &mut RetakePolicy, from: f64, to: f64| {
        let mut s = from;
        while s < to {
            policy.due(at(s), true, false);
            s += 0.1;
        }
    };
    // The own session is removed and made again (the amplifier connects again, or a video starts again).
    let mut again = RetakePolicy::new(1.2, 2.5, 30.0, 3);
    try_for(&mut again, 0.0, 10.0);
    r.check(
        "retake: 3 tries in 10 s",
        again.tries_without_success() == 3,
    );
    again.reset();
    r.check(
        "retake: reset clears the tries",
        again.tries_without_success() == 0,
    );
    r.check(
        "retake: full wait after a reset",
        !again.due(at(70.0), true, false) && !again.due(at(71.0), true, false),
    );
    r.check(
        "retake: fast try after a reset",
        again.due(at(71.3), true, false) && again.tries_without_success() == 1,
    );
    let mut standard = RetakePolicy::default();
    try_for(&mut standard, 0.0, 21.0);
    r.check(
        "retake: 8 fast tries in 21 s",
        standard.tries_without_success() == 8,
    );
    try_for(&mut standard, 21.0, 45.0);
    r.check(
        "retake: rare after 8 tries",
        standard.tries_without_success() == 8,
    );
}

/// The "stop" that the amplifier sends by itself after it connects.
fn connect_guard(r: &mut Results) {
    use RemoteButton::{Pause, Play, Stop};
    r.check(
        "connect guard: stop 10 s after the connection",
        connect_guard_covers(Stop, 10.1, 20.0),
    );
    r.check(
        "connect guard: stop at the connection",
        connect_guard_covers(Stop, 0.0, 20.0),
    );
    r.check(
        "connect guard: stop after the guard is a normal press",
        !connect_guard_covers(Stop, 20.0, 20.0),
    );
    r.check(
        "connect guard: pause is a normal press",
        !connect_guard_covers(Pause, 10.0, 20.0),
    );
    r.check(
        "connect guard: play is a normal press",
        !connect_guard_covers(Play, 10.0, 20.0),
    );
    r.check(
        "connect guard: 0 turns the guard off",
        !connect_guard_covers(Stop, 0.0, 0.0),
    );
    r.check(
        "connect guard: connection time not known",
        !connect_guard_covers(Stop, f64::MAX, 20.0),
    );
}

/// The answer to that "stop": pause what plays, say "paused", play again after 3 s.
fn stop_answer(r: &mut Results) {
    let one = |chrome: PlayStatus| [("Chrome", chrome)];
    let resume = |ids: &[&str]| AnswerPhase::Resume(ids.iter().map(|id| id.to_string()).collect());

    let mut answer = StopAnswer::new(3.0);
    r.check(
        "answer: nothing before a stop",
        answer.step(at(0.0), &one(Playing)) == AnswerPhase::Idle,
    );
    r.check(
        "answer: the first stop gets an answer",
        answer.begin(at(0.0), ["Chrome"]),
    );
    r.check(
        "answer: hold while the pause does not show yet",
        answer.step(at(0.1), &one(Playing)) == AnswerPhase::Hold,
    );
    r.check(
        "answer: hold while paused",
        answer.step(at(0.3), &one(Paused)) == AnswerPhase::Hold,
    );
    r.check(
        "answer: hold until the end",
        answer.step(at(2.9), &one(Paused)) == AnswerPhase::Hold,
    );
    r.check(
        "answer: play again after 3 s",
        answer.step(at(3.0), &one(Paused)) == resume(&["Chrome"]),
    );
    r.check(
        "answer: one time only",
        answer.step(at(3.1), &one(Paused)) == AnswerPhase::Idle,
    );
    r.check(
        "answer: a second stop in the same connection is a normal press",
        !answer.begin(at(5.0), ["Chrome"]),
    );
    answer.reset();
    r.check(
        "answer: a new connection gets an answer again",
        answer.begin(at(60.0), ["Chrome"]),
    );
    answer.step(at(60.2), &one(Paused));
    r.check(
        "answer: the user plays it again",
        answer.step(at(61.0), &one(Playing)) == AnswerPhase::PlaysAgain("Chrome".into()),
    );
    r.check(
        "answer: ended after that",
        answer.step(at(63.1), &one(Paused)) == AnswerPhase::Idle,
    );

    let started = |ids: &[&str]| {
        let mut answer = StopAnswer::new(3.0);
        let accepted = answer.begin(at(0.0), ids.iter().copied());
        (answer, accepted)
    };
    let (mut refused, _) = started(&["Chrome"]);
    r.check(
        "answer: pause not accepted, hold",
        refused.step(at(1.0), &one(Playing)) == AnswerPhase::Hold,
    );
    r.check(
        "answer: pause not accepted, no play",
        refused.step(at(3.0), &one(Playing)) == resume(&[]),
    );
    let (mut gone, _) = started(&["Chrome"]);
    r.check(
        "answer: session went away, no play",
        gone.step(at(3.0), &[]) == resume(&[]),
    );
    let (mut stopped, _) = started(&["Chrome"]);
    r.check(
        "answer: session stopped, no play",
        stopped.step(at(3.0), &one(Stopped)) == resume(&[]),
    );
    let (mut silent, accepted) = started(&[]);
    r.check("answer: stop while no session plays", accepted);
    r.check(
        "answer: then hold",
        silent.step(at(1.0), &one(Paused)) == AnswerPhase::Hold,
    );
    r.check(
        "answer: then no play to a session that the program did not pause",
        silent.step(at(3.0), &one(Paused)) == resume(&[]),
    );
    let (mut late, _) = started(&["Chrome"]);
    r.check(
        "answer: too late after a sleep",
        late.step(at(5.1), &one(Paused)) == AnswerPhase::TooLate,
    );
    r.check(
        "answer: ended after too late",
        late.step(at(5.2), &one(Paused)) == AnswerPhase::Idle,
    );
    let (mut two, _) = started(&["Chrome", "Spotify.exe"]);
    r.check(
        "answer: two sessions, the paused ones get play",
        two.step(
            at(3.0),
            &[
                ("Spotify.exe", Paused),
                ("Chrome", Paused),
                ("Other", Paused),
            ],
        ) == resume(&["Chrome", "Spotify.exe"]),
    );
}

/// Where a button press goes.
fn buttons(r: &mut Results) {
    use RemoteButton::{Next, Other, Pause, Play, Previous, Stop};
    r.check("button: no session", route_button(Pause, &[]).is_none());
    r.check(
        "button: pause the playing one",
        route_button(Pause, &[Paused, Playing]) == Some((1, ButtonAction::Pause)),
    );
    r.check(
        "button: pause with one of two videos paused is a toggle",
        route_button(Pause, &[Paused, Stopped]) == Some((0, ButtonAction::Toggle)),
    );
    r.check(
        "button: play the last one",
        route_button(Play, &[Paused, Paused]) == Some((0, ButtonAction::Play)),
    );
    r.check(
        "button: play while it plays",
        route_button(Play, &[Playing]).is_none(),
    );
    r.check(
        "button: next to the playing one",
        route_button(Next, &[Paused, Playing]) == Some((1, ButtonAction::Next)),
    );
    r.check(
        "button: previous to the last one",
        route_button(Previous, &[Paused, Paused]) == Some((0, ButtonAction::Previous)),
    );
    r.check(
        "button: stop",
        route_button(Stop, &[Playing]) == Some((0, ButtonAction::Stop)),
    );
    r.check("button: unknown", route_button(Other, &[Playing]).is_none());
}

/// The settings file.
fn settings(r: &mut Results) {
    let parse = |text: &str| Config::parse(text.as_bytes());
    let holds = |hold_seconds: f64| {
        Ok(Config {
            hold_seconds,
            ..Config::default()
        })
    };
    r.check(
        "settings: {} is the default",
        parse("{}") == Ok(Config::default()),
    );
    let all = r#"{ "devices": ["0005CDFFFFFF"], "holdSeconds": 4, "takeCurrent": false, "connectStopSeconds": 0, "resumeAfterSeconds": 2.5, "ignore": ["Spotify.exe"] }"#;
    let expected = Config {
        devices: vec!["0005CDFFFFFF".into()],
        hold_seconds: 4.0,
        take_current: false,
        connect_stop_seconds: 0.0,
        resume_after_seconds: 2.5,
        ignore: vec!["Spotify.exe".into()],
    };
    r.check("settings: all of them", parse(all) == Ok(expected));
    r.check(
        "settings: upper and lower case in a name are the same",
        parse(r#"{ "HOLDseconds": 7 }"#) == holds(7.0),
    );
    r.check(
        "settings: an unknown name does nothing",
        parse(r#"{ "ignoreStopSeconds": 1, "holdSeconds": 7 }"#) == holds(7.0),
    );
    // PowerShell 5.1 writes UTF-8 with a mark at the start, and "Unicode" (UTF-16) with another one.
    r.check(
        "settings: UTF-8 with a mark",
        parse("\u{feff}{ \"holdSeconds\": 7 }") == holds(7.0),
    );
    let wide: Vec<u8> = "\u{feff}{ \"holdSeconds\": 7 }"
        .encode_utf16()
        .flat_map(u16::to_le_bytes)
        .collect();
    r.check("settings: UTF-16", Config::parse(&wide) == holds(7.0));
    r.check(
        "settings: a wrong kind of value is an error",
        parse(r#"{ "devices": "0005CDFFFFFF" }"#).is_err(),
    );
    r.check(
        "settings: broken text is an error",
        parse("{ \"holdSeconds\": ").is_err(),
    );
}
