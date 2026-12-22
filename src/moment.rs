//! Time from the clock of the PC. The rules need that clock and not a counter: they must also see the time that the PC slept.

use std::ops::{Add, Sub};
use std::time::{SystemTime, UNIX_EPOCH};

/// A moment in UTC, in steps of 100 ns.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub struct Moment(i64);

/// A length of time, in the same steps.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub struct Span(i64);

impl Moment {
    /// Before each moment that the program sees. For "this did not happen yet".
    pub const NEVER: Moment = Moment(0);

    pub fn now() -> Moment {
        Moment(
            SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .map_or(0, |t| (t.as_nanos() / 100) as i64),
        )
    }
}

impl Span {
    pub fn seconds(seconds: f64) -> Span {
        Span((seconds * 10_000_000.0) as i64)
    }

    pub fn as_seconds(self) -> f64 {
        self.0 as f64 / 10_000_000.0
    }
}

impl Add<Span> for Moment {
    type Output = Moment;
    fn add(self, span: Span) -> Moment {
        Moment(self.0.saturating_add(span.0))
    }
}

impl Sub for Moment {
    type Output = Span;
    fn sub(self, earlier: Moment) -> Span {
        Span(self.0.saturating_sub(earlier.0))
    }
}
