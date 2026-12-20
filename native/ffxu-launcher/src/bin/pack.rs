//! Packaging tool (never shipped): `ffxu-pack <launcher> <player dir> <program> <label> <out> [--store]
//! [--level N] [--threads N]`, `ffxu-pack --info <package>` and `ffxu-pack --extract <package> <new dir>`.

use std::path::PathBuf;
use std::process::ExitCode;

use ffxu_launcher::{Compressor, extract_payload, find_payload, pack};

fn main() -> ExitCode {
    match run() {
        Ok(()) => ExitCode::SUCCESS,
        Err(e) => {
            eprintln!("ffxu-pack: {e}");
            ExitCode::from(1)
        }
    }
}

fn run() -> Result<(), String> {
    let mut args: Vec<String> = std::env::args().skip(1).collect();
    if args.first().map(String::as_str) == Some("--info") && args.len() == 2 {
        let mut f = std::fs::File::open(&args[1]).map_err(|e| format!("{}: {e}", args[1]))?;
        let p = find_payload(&mut f).map_err(|e| e.0)?;
        println!(
            "label {}\nprogram {}\nbuild-id {}\npayload-offset {}\npayload-bytes {}\npayload-sha256 {}",
            p.label,
            p.exe,
            p.build_id(),
            p.offset,
            p.len,
            p.hash_hex()
        );
        return Ok(());
    }
    // The census reads what a player gets: the payload unpacked (hash checked) into a new folder.
    if args.first().map(String::as_str) == Some("--extract") && args.len() == 3 {
        let mut f = std::fs::File::open(&args[1]).map_err(|e| format!("{}: {e}", args[1]))?;
        let p = find_payload(&mut f).map_err(|e| e.0)?;
        let dest = PathBuf::from(&args[2]);
        std::fs::create_dir(&dest).map_err(|e| format!("{}: {e} (give a new folder)", dest.display()))?;
        let (files, bytes) = extract_payload(&f, &p, &dest, &mut |_, _| {}).map_err(|e| e.0)?;
        println!("{}: {files} files, {bytes} bytes, sha256 {} (checked)", dest.display(), p.hash_hex());
        return Ok(());
    }
    let mut store = false;
    let mut level = 19u32;
    let mut threads = 0u32;
    let mut pos = Vec::new();
    let mut i = 0;
    while i < args.len() {
        match args[i].as_str() {
            "--store" => store = true,
            "--level" | "--threads" => {
                let v: u32 = args.get(i + 1).and_then(|v| v.parse().ok()).ok_or(format!("{} needs a number", args[i]))?;
                if args[i] == "--level" { level = v } else { threads = v }
                i += 1;
            }
            _ => pos.push(std::mem::take(&mut args[i])),
        }
        i += 1;
    }
    let [launcher, dir, exe, label, out] = <[String; 5]>::try_from(pos).map_err(|_| {
        "usage: ffxu-pack <launcher> <player dir> <program> <label> <out> [--store] [--level N] [--threads N]\n       \
         ffxu-pack --info <package>\n       ffxu-pack --extract <package> <new dir>"
            .to_string()
    })?;
    let comp = if store { Compressor::Store } else { Compressor::ZstdCli { level, threads } };
    let s = pack(&PathBuf::from(launcher), &PathBuf::from(dir), &exe, &label, &PathBuf::from(&out), &comp).map_err(|e| e.0)?;
    println!(
        "{out}: {} files, {} folders, {} bytes in, payload {} bytes, package {} bytes, build-id {}, sha256 {}",
        s.files,
        s.dirs,
        s.raw_bytes,
        s.payload.len,
        s.package_len,
        s.payload.build_id(),
        s.payload.hash_hex()
    );
    Ok(())
}
