//! avrcp-takeover run [--settings <file>] [--log <file>]   the program (no window); one instance for each user
//!     --connected-now     for tests: the device that is there at the start counts as connected at the start
//!     --instance <name>   for tests: runs beside the installed copy
//! avrcp-takeover selftest                                 checks the rules, no Bluetooth
//! avrcp-takeover status                                   shows what the program sees now
#![windows_subsystem = "windows"]

mod config;
mod log;
mod logic;
mod moment;
mod own_session;
mod proxy;
mod selftest;
mod sessions;
mod sound;

use std::path::PathBuf;
use std::process::ExitCode;
use std::time::Duration;

use windows::core::{w, HSTRING, PCWSTR};
use windows::Win32::Foundation::{CloseHandle, GetLastError, ERROR_ALREADY_EXISTS};
use windows::Win32::System::Console::{AttachConsole, ATTACH_PARENT_PROCESS};
use windows::Win32::System::Threading::{CreateMutexW, OpenMutexW, SYNCHRONIZATION_SYNCHRONIZE};

use config::Config;
use moment::Moment;
use proxy::Proxy;

const MUTEX: PCWSTR = w!("Local\\avrcp-takeover");

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args_os()
        .skip(1)
        .map(|a| a.to_string_lossy().into_owned())
        .collect();
    let mode = args.first().map_or("", String::as_str);
    if matches!(mode, "selftest" | "status" | "") {
        // A program without a window has no console. The text goes to the console of the caller.
        let _ = unsafe { AttachConsole(ATTACH_PARENT_PROCESS) };
    }
    ExitCode::from(match mode {
        "run" => run(&args),
        "selftest" => selftest::run(),
        "status" => status(&args).unwrap_or_else(|e| {
            eprintln!("{e}");
            3
        }),
        _ => {
            eprintln!(
                "usage: avrcp-takeover run [--settings <file>] [--log <file>] | selftest | status"
            );
            2
        }
    })
}

fn option<'a>(args: &'a [String], name: &str) -> Option<&'a str> {
    let at = args.iter().position(|a| a == name)?;
    args.get(at + 1).map(String::as_str)
}

fn load_config(args: &[String]) -> Result<Config, String> {
    Config::load(&option(args, "--settings").map_or_else(Config::default_path, PathBuf::from))
}

fn run(args: &[String]) -> u8 {
    let first = match option(args, "--instance") {
        None => is_first(MUTEX),
        Some(name) => is_first(PCWSTR(
            HSTRING::from(format!("Local\\avrcp-takeover-{name}")).as_ptr(),
        )),
    };
    log::init(
        option(args, "--log").map_or_else(|| Config::folder().join("proxy.log"), PathBuf::from),
    );
    if !first {
        log::write("a second start: the program runs already, exit");
        return 0;
    }
    // A program without a window has no place for the message of a panic. The log gets it.
    std::panic::set_hook(Box::new(|panic| {
        log::write(format!("crashed: {panic}"));
        std::process::exit(3);
    }));
    let connected_now = args.iter().any(|a| a == "--connected-now");
    match load_config(args).and_then(|config| Proxy::new(config, connected_now).run()) {
        Ok(never) => match never {},
        Err(e) => {
            log::write(format!("crashed: {e}"));
            3
        }
    }
}

/// The handle of the mutex stays open until the program ends. The next start finds the mutex.
fn is_first(name: PCWSTR) -> bool {
    unsafe { CreateMutexW(None, true, name).is_ok() && GetLastError() != ERROR_ALREADY_EXISTS }
}

fn status(args: &[String]) -> Result<u8, String> {
    let config = load_config(args)?;
    println!("devices in the settings: {}", config.describe_devices());
    let mutex = unsafe { OpenMutexW(SYNCHRONIZATION_SYNCHRONIZE, false, MUTEX) };
    println!(
        "program: {}",
        if mutex.is_ok() {
            "runs"
        } else {
            "does not run"
        }
    );
    if let Ok(mutex) = mutex {
        let _ = unsafe { CloseHandle(mutex) };
    }

    proxy::prepare_com()?;
    let show_device = |name: &str, id: Option<String>| {
        println!(
            "playback device of {name}: {}",
            id.as_deref().unwrap_or("not connected")
        );
        let Some(id) = id else { return };
        let mut meter = sound::SoundMeter::default();
        let mut peak = 0f32;
        for _ in 0..15 {
            peak = peak.max(meter.peak(&id, Moment::now()));
            std::thread::sleep(Duration::from_millis(100));
        }
        println!(
            "sound level in 1.5 s: {peak:.4}{}",
            if meter.is_ready() { "" } else { " (no meter)" }
        );
    };
    if config.devices.is_empty() {
        show_device("any Bluetooth device", sound::find_bluetooth_device());
    }
    for device in &config.devices {
        show_device(device, sound::find_device(device));
    }

    let mut watcher = sessions::SessionWatcher::new(proxy::OWN_ID, &config.ignore);
    let snapshot = watcher.poll(Moment::now());
    println!("sessions of other programs: {}", snapshot.describe());
    let current = &snapshot.current_id;
    println!(
        "current session: {}",
        if watcher.is_own(current) {
            "own"
        } else if current.is_empty() {
            "none"
        } else {
            current
        }
    );
    Ok(0)
}
