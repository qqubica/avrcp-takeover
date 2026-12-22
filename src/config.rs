//! The settings file.

use std::path::{Path, PathBuf};

use serde_json::Value;

use crate::logic::same_name;

#[derive(Debug, PartialEq)]
pub struct Config {
    /// Bluetooth addresses (12 hex digits) of the amplifiers. A part of a playback device name works too.
    /// Empty = any connected Bluetooth playback device (A2DP).
    pub devices: Vec<String>,
    /// The state stays "playing" for this long after the last sound.
    pub hold_seconds: f64,
    /// true = make a new session when another playing session is the "current" one for longer than a moment.
    pub take_current: bool,
    /// A "stop" press in this many seconds after the amplifier connects counts as a "stop" that the amplifier sent by itself.
    /// The program answers it with a short pause. 0 = pass each press on.
    pub connect_stop_seconds: f64,
    /// The length of that pause (0.5 or more). After it, the program starts the paused sessions again.
    pub resume_after_seconds: f64,
    /// Programs whose media sessions the program does not look at (the name that the log shows, for example "Spotify.exe").
    pub ignore: Vec<String>,
}

impl Default for Config {
    fn default() -> Self {
        Config {
            devices: Vec::new(),
            hold_seconds: 5.0,
            take_current: true,
            connect_stop_seconds: 20.0,
            resume_after_seconds: 3.0,
            ignore: Vec::new(),
        }
    }
}

impl Config {
    /// The folder of the log and the settings.
    pub fn folder() -> PathBuf {
        PathBuf::from(std::env::var_os("LOCALAPPDATA").unwrap_or_default()).join("avrcp-takeover")
    }

    /// Not config.json: the first version of the program reads that file, and its scheduled task can still exist.
    pub fn default_path() -> PathBuf {
        Config::folder().join("settings.json")
    }

    /// No file = the default settings.
    pub fn load(path: &Path) -> Result<Config, String> {
        if !path.is_file() {
            return Ok(Config::default());
        }
        let bytes =
            std::fs::read(path).map_err(|e| format!("cannot read {}: {e}", path.display()))?;
        Config::parse(&bytes).map_err(|e| format!("cannot use {}: {e}", path.display()))
    }

    /// Upper and lower case in the names of the settings are the same. A setting that is not in the file keeps its default.
    pub fn parse(bytes: &[u8]) -> Result<Config, String> {
        let mut config = Config::default();
        let settings = match serde_json::from_str(&text(bytes)).map_err(|e| e.to_string())? {
            Value::Object(settings) => settings,
            Value::Null => return Ok(config),
            _ => return Err("the file must contain { ... }".into()),
        };
        for (name, value) in &settings {
            let wrong = |what: &str| format!("\"{name}\" must be {what}");
            let list = || {
                let texts = value
                    .as_array()
                    .and_then(|a| a.iter().map(|v| v.as_str().map(String::from)).collect());
                texts.ok_or_else(|| wrong("a list of texts"))
            };
            let number = || value.as_f64().ok_or_else(|| wrong("a number"));
            match name {
                n if same_name(n, "devices") => config.devices = list()?,
                n if same_name(n, "holdSeconds") => config.hold_seconds = number()?,
                n if same_name(n, "takeCurrent") => {
                    config.take_current = value.as_bool().ok_or_else(|| wrong("true or false"))?
                }
                n if same_name(n, "connectStopSeconds") => config.connect_stop_seconds = number()?,
                n if same_name(n, "resumeAfterSeconds") => config.resume_after_seconds = number()?,
                n if same_name(n, "ignore") => config.ignore = list()?,
                _ => {}
            }
        }
        Ok(config)
    }

    pub fn describe_devices(&self) -> String {
        if self.devices.is_empty() {
            "any Bluetooth playback device".into()
        } else {
            self.devices.join(",")
        }
    }
}

/// The text of the file. PowerShell 5.1 (install.ps1) and Notepad write a mark at the start that names the encoding.
fn text(bytes: &[u8]) -> String {
    let wide = |rest: &[u8], unit: fn([u8; 2]) -> u16| {
        String::from_utf16_lossy(
            &rest
                .chunks_exact(2)
                .map(|pair| unit([pair[0], pair[1]]))
                .collect::<Vec<_>>(),
        )
    };
    match bytes {
        [0xef, 0xbb, 0xbf, rest @ ..] => String::from_utf8_lossy(rest).into_owned(),
        [0xff, 0xfe, rest @ ..] => wide(rest, u16::from_le_bytes),
        [0xfe, 0xff, rest @ ..] => wide(rest, u16::from_be_bytes),
        _ => String::from_utf8_lossy(bytes).into_owned(),
    }
}
