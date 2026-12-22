//! The log file: one line for each event.

use std::fmt::Display;
use std::fs::{self, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::Mutex;

use windows::Win32::System::SystemInformation::GetLocalTime;

/// A file above this size becomes `<name>.old`, and a new one starts.
const MAX_BYTES: u64 = 4_000_000;

static PATH: Mutex<Option<PathBuf>> = Mutex::new(None);

pub fn init(path: PathBuf) {
    if let Some(folder) = path.parent() {
        let _ = fs::create_dir_all(folder);
    }
    *PATH.lock().unwrap() = Some(path);
}

/// The program goes on when the file cannot be written.
pub fn write(message: impl Display) {
    let t = unsafe { GetLocalTime() };
    let line = format!(
        "{:04}-{:02}-{:02} {:02}:{:02}:{:02}.{:03}  {message}\r\n",
        t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds
    );
    let path = PATH.lock().unwrap();
    let Some(path) = path.as_ref() else { return };
    if fs::metadata(path).is_ok_and(|file| file.len() > MAX_BYTES) {
        let mut old = path.clone().into_os_string();
        old.push(".old");
        let _ = fs::rename(path, old);
    }
    if let Ok(mut file) = OpenOptions::new().append(true).create(true).open(path) {
        let _ = file.write_all(line.as_bytes());
    }
}
