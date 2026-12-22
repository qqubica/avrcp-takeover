//! Finds the playback device of the amplifier and reads its sound level.

use windows::core::{Result, HSTRING};
use windows::Win32::Media::Audio::Endpoints::IAudioMeterInformation;
use windows::Win32::Media::Audio::{IMMDeviceEnumerator, MMDeviceEnumerator};
use windows::Win32::System::Com::{CoCreateInstance, CLSCTX_ALL};
use windows_registry::{Key, LOCAL_MACHINE};

use crate::log;
use crate::moment::{Moment, Span};

/// PKEY_Device_EnumeratorName: "BTHENUM" for a classic Bluetooth audio device (A2DP).
const ENUMERATOR_NAME: &str = "{a45c254e-df1c-4efd-8020-67d146a850e0},24";

/// Finds the active playback device whose properties contain the text (the Bluetooth address of the
/// amplifier, or a part of a device name). Returns the endpoint ID. "Active" means that the
/// device is connected: Windows sets another state when the amplifier is off.
pub fn find_device(text: &str) -> Option<String> {
    let wanted = text.to_lowercase();
    if wanted.trim().is_empty() {
        return None;
    }
    let contains =
        |value| String::try_from(value).is_ok_and(|s| s.to_lowercase().contains(&wanted));
    find(|properties| {
        properties
            .values()
            .is_ok_and(|mut all| all.any(|(_, value)| contains(value)))
    })
}

/// Finds the active playback device of a Bluetooth amplifier, speaker or headphones (A2DP). Used when the
/// settings name no device. Returns the endpoint ID.
pub fn find_bluetooth_device() -> Option<String> {
    find(|properties| {
        properties
            .get_string(ENUMERATOR_NAME)
            .is_ok_and(|name| name.eq_ignore_ascii_case("BTHENUM"))
    })
}

fn find(matches: impl Fn(&Key) -> bool) -> Option<String> {
    let devices = LOCAL_MACHINE
        .open(r"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render")
        .ok()?;
    let found = devices.keys().ok()?.find(|name| {
        let Ok(device) = devices.open(name) else {
            return false;
        };
        device.get_u32("DeviceState").is_ok_and(|state| state == 1)
            && device.open("Properties").is_ok_and(|p| matches(&p))
    })?;
    Some(format!("{{0.0.0.00000000}}.{found}"))
}

/// Reads the sound level that Windows sends to one playback device.
#[derive(Default)]
pub struct SoundMeter {
    meter: Option<IAudioMeterInformation>,
    device: String,
    next_open: Option<Moment>,
}

impl SoundMeter {
    pub fn is_ready(&self) -> bool {
        self.meter.is_some()
    }

    /// The level now, 0 to 1. Returns 0 when the meter is not available.
    pub fn peak(&mut self, device: &str, now: Moment) -> f32 {
        if self.device != device {
            *self = SoundMeter {
                device: device.to_string(),
                ..Default::default()
            };
        }
        if self.meter.is_none() && self.next_open.is_none_or(|at| now >= at) {
            self.next_open = Some(now + Span::seconds(2.0));
            match unsafe {
                CoCreateInstance::<_, IMMDeviceEnumerator>(&MMDeviceEnumerator, None, CLSCTX_ALL)
            } {
                Ok(devices) => self.meter = open(&devices, device).ok(),
                Err(e) => log::write(format!("sound meter: {e}")),
            }
            if self.meter.is_some() {
                log::write(format!("sound meter on {device}"));
            }
        }
        let Some(meter) = &self.meter else { return 0.0 };
        unsafe { meter.GetPeakValue() }.unwrap_or_else(|_| {
            log::write("sound meter lost");
            self.meter = None;
            0.0
        })
    }
}

fn open(devices: &IMMDeviceEnumerator, id: &str) -> Result<IAudioMeterInformation> {
    unsafe {
        devices
            .GetDevice(&HSTRING::from(id))?
            .Activate(CLSCTX_ALL, None)
    }
}
