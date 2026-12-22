//! Two things for the linker.
//!
//! 1. The DLLs of COM, WinRT and the shell load at their first call, not at the start. The program waits for the amplifier most of
//!    the time, and it needs none of them for that.
//! 2. The icon, the name and the version for Task Manager and Explorer. The linker takes a compiled resource file, so this
//!    script writes one. That needs no resource compiler and no crate.

use std::{env, fs, path::PathBuf};

/// The DLLs that the program needs only while the amplifier is connected. A name without an import gives the linker warning LNK4199.
const LATE: [&str; 5] = [
    "api-ms-win-core-winrt-l1-1-0",
    "combase",
    "ole32",
    "oleaut32",
    "shell32",
];

const ICON: u16 = 3;
const GROUP_ICON: u16 = 14;
const VERSION: u16 = 16;

fn main() {
    println!("cargo:rerun-if-changed=build.rs");
    println!("cargo:rerun-if-changed=src/icon.ico");
    // Only the linker of MSVC knows these arguments.
    if env::var("CARGO_CFG_TARGET_ENV").as_deref() != Ok("msvc") {
        return;
    }
    for dll in LATE {
        println!("cargo:rustc-link-arg-bins=/DELAYLOAD:{dll}.dll");
    }
    println!("cargo:rustc-link-arg-bins=delayimp.lib");

    let mut resources = resource(0, 0, &[]); // each .res file starts with an empty resource
    resources.extend(icon(&fs::read("src/icon.ico").unwrap()));
    resources.extend(resource(VERSION, 1, &version()));
    let out = PathBuf::from(env::var("OUT_DIR").unwrap()).join("program.res");
    fs::write(&out, resources).unwrap();
    println!("cargo:rustc-link-arg-bins={}", out.display());
}

/// One resource: a header of 32 bytes, then the data.
fn resource(kind: u16, name: u16, data: &[u8]) -> Vec<u8> {
    let language = if kind == 0 { 0 } else { 0x0409 };
    let mut r = Vec::new();
    r.extend((data.len() as u32).to_le_bytes());
    r.extend(32u32.to_le_bytes());
    for half in [0xffff, kind, 0xffff, name, 0, 0, 0, language, 0, 0, 0, 0] {
        r.extend(half.to_le_bytes());
    }
    r.extend(data);
    fill(r)
}

/// Zeros up to a multiple of 4 bytes.
fn fill(mut bytes: Vec<u8>) -> Vec<u8> {
    bytes.resize(bytes.len().next_multiple_of(4), 0);
    bytes
}

/// Each picture of an .ico file is a resource of its own, and one more resource lists them.
fn icon(ico: &[u8]) -> Vec<u8> {
    let number = |at: usize| u32::from_le_bytes(ico[at..at + 4].try_into().unwrap()) as usize;
    let count = u16::from_le_bytes([ico[4], ico[5]]);
    let mut resources = Vec::new();
    let mut list = ico[..6].to_vec();
    for i in 0..count {
        // 16 bytes for each picture. The last 4 are its place in the file. The list of the resource has the number of the picture there.
        let at = 6 + 16 * i as usize;
        let (size, place) = (number(at + 8), number(at + 12));
        list.extend(&ico[at..at + 12]);
        list.extend((i + 1).to_le_bytes());
        resources.extend(resource(ICON, i + 1, &ico[place..place + size]));
    }
    resources.extend(resource(GROUP_ICON, 1, &list));
    resources
}

/// The name and the version, as the structure VS_VERSIONINFO.
fn version() -> Vec<u8> {
    let package = |field: &str| env::var(format!("CARGO_PKG_{field}")).unwrap();
    let number = |field: &str| package(field).parse::<u32>().unwrap();
    let (high, low) = (
        number("VERSION_MAJOR") << 16 | number("VERSION_MINOR"),
        number("VERSION_PATCH") << 16,
    );
    // VS_FIXEDFILEINFO: mark, version of the structure, file version, product version, flags, Windows NT, a program, no date.
    let fixed = [
        0xfeef_04bd,
        0x0001_0000,
        high,
        low,
        high,
        low,
        0x3f,
        0,
        0x0004_0004,
        1,
        0,
        0,
        0,
    ]
    .map(u32::to_le_bytes)
    .concat();
    let texts = [
        ("FileDescription", package("NAME")),
        ("FileVersion", package("VERSION")),
        ("ProductName", package("NAME")),
        ("ProductVersion", package("VERSION")),
    ];
    let texts = texts
        .map(|(name, value)| block(name, 1, &wide(&value), &[]))
        .concat();
    let english_unicode = [0x09, 0x04, 0xb0, 0x04];
    let children = [
        block("StringFileInfo", 1, &[], &block("040904B0", 1, &[], &texts)),
        block(
            "VarFileInfo",
            1,
            &[],
            &block("Translation", 0, &english_unicode, &[]),
        ),
    ];
    block("VS_VERSION_INFO", 0, &fixed, &children.concat())
}

/// A part of the version structure: its length, the length of the value, the kind (1 = text), the name, the value, more parts.
fn block(name: &str, kind: u16, value: &[u8], parts: &[u8]) -> Vec<u8> {
    let value_length = if kind == 1 {
        value.len() / 2
    } else {
        value.len()
    } as u16;
    let head = fill(
        [
            &[0, 0],
            &value_length.to_le_bytes()[..],
            &kind.to_le_bytes(),
            &wide(name),
        ]
        .concat(),
    );
    let mut b = [fill([&head, value].concat()), parts.to_vec()].concat();
    let length = b.len() as u16;
    b[..2].copy_from_slice(&length.to_le_bytes());
    b
}

fn wide(text: &str) -> Vec<u8> {
    text.encode_utf16()
        .chain([0])
        .flat_map(u16::to_le_bytes)
        .collect()
}
