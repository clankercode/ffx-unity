//! Lane B574 launcher tests: package format, extract-once cache, prune, refusals, and the real launcher
//! program passing arguments and exit codes through.

use std::fs;
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU32, Ordering};

use ffxu_launcher::*;

static N: AtomicU32 = AtomicU32::new(0);

/// A fresh folder under the system temp folder, removed when dropped.
struct Tmp(PathBuf);

impl Tmp {
    fn new(tag: &str) -> Tmp {
        let p = std::env::temp_dir().join(format!(
            "ffxu-launcher-test-{}-{}-{tag}",
            std::process::id(),
            N.fetch_add(1, Ordering::SeqCst)
        ));
        let _ = fs::remove_dir_all(&p);
        fs::create_dir_all(&p).unwrap();
        Tmp(p)
    }
}

impl Drop for Tmp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

fn write(p: &Path, data: &[u8]) {
    fs::create_dir_all(p.parent().unwrap()).unwrap();
    fs::File::create(p).unwrap().write_all(data).unwrap();
}

#[cfg(unix)]
fn chmod(p: &Path, mode: u32) {
    use std::os::unix::fs::PermissionsExt;
    fs::set_permissions(p, fs::Permissions::from_mode(mode)).unwrap();
}

#[cfg(unix)]
fn mode(p: &Path) -> u32 {
    use std::os::unix::fs::PermissionsExt;
    fs::metadata(p).unwrap().permissions().mode() & 0o777
}

/// A small player folder: a program script, data files (one empty, one 300 KiB so the stored frame has
/// several blocks), and nested and empty folders.
fn player(root: &Path) {
    write(&root.join("Game.x86_64"), b"#!/bin/sh\nprintf '%s\\n' \"$@\"\necho \"launcher=$FFXU_LAUNCHER\"\nexit 7\n");
    #[cfg(unix)]
    chmod(&root.join("Game.x86_64"), 0o755);
    write(&root.join("Game_Data/empty.bin"), b"");
    let big: Vec<u8> = (0..300 * 1024u32).map(|i| (i.wrapping_mul(2654435761) >> 13) as u8).collect();
    write(&root.join("Game_Data/sub/big.bin"), &big);
    write(&root.join("Game_Data/sub/ünïcode name.txt"), "hello".as_bytes());
    fs::create_dir_all(root.join("Game_Data/emptydir")).unwrap();
}

fn fake_launcher(dir: &Path) -> PathBuf {
    let p = dir.join("launcher.bin");
    write(&p, b"\x7fELF not really a launcher, just bytes before the payload");
    p
}

fn same_tree(a: &Path, b: &Path) {
    let ea = scan_dir(a).unwrap();
    let eb: Vec<_> = scan_dir(b).unwrap().into_iter().filter(|e| e.rel != MARKER).collect();
    assert_eq!(ea.iter().map(|e| (&e.rel, e.dir, e.size)).collect::<Vec<_>>(), eb.iter().map(|e| (&e.rel, e.dir, e.size)).collect::<Vec<_>>());
    for (x, y) in ea.iter().zip(&eb) {
        if !x.dir {
            assert_eq!(fs::read(&x.src).unwrap(), fs::read(&y.src).unwrap(), "{}", x.rel);
        }
    }
}

fn no_progress() -> impl FnMut(u64, u64) {
    |_, _| {}
}

#[test]
fn stored_round_trip_find_and_extract() {
    let t = Tmp::new("rt");
    player(&t.0.join("p"));
    let launcher = fake_launcher(&t.0);
    let out = t.0.join("pkg");
    let s = pack(&launcher, &t.0.join("p"), "Game.x86_64", "0.1.0 linux", &out, &Compressor::Store).unwrap();
    assert_eq!((s.files, s.dirs), (4, 3));
    // The launcher bytes are untouched at the front.
    let bytes = fs::read(&out).unwrap();
    assert!(bytes.starts_with(&fs::read(&launcher).unwrap()));
    let p = find_payload(&mut fs::File::open(&out).unwrap()).unwrap();
    assert_eq!(p, s.payload);
    assert_eq!(p.exe, "Game.x86_64");
    assert_eq!(p.build_id(), format!("0.1.0_linux-{}", &p.hash_hex()[..12]));

    let cache = t.0.join("cache");
    let mut last = (0, 0);
    let mut prog = |d, total| last = (d, total);
    let (exe, _, o) = ensure_extracted(&out, &cache, 2, &mut prog).unwrap();
    assert_eq!(o, Outcome::Extracted(4, s.raw_bytes));
    assert_eq!(last, (s.raw_bytes, s.raw_bytes));
    assert_eq!(exe, cache.join(p.build_id()).join("Game.x86_64"));
    same_tree(&t.0.join("p"), &cache.join(p.build_id()));
    assert_eq!(fs::read_to_string(cache.join(p.build_id()).join(MARKER)).unwrap().trim(), p.hash_hex());
    #[cfg(unix)]
    assert_eq!(mode(&exe), 0o755);
}

#[test]
fn zstd_cli_round_trip() {
    if std::process::Command::new("zstd").arg("--version").output().is_err() {
        eprintln!("zstd not installed: skipped");
        return;
    }
    let t = Tmp::new("zstd");
    player(&t.0.join("p"));
    let out = t.0.join("pkg");
    let s = pack(&fake_launcher(&t.0), &t.0.join("p"), "Game.x86_64", "z", &out, &Compressor::ZstdCli { level: 3, threads: 0 }).unwrap();
    assert!(s.payload.len < s.raw_bytes, "compressed {} vs {}", s.payload.len, s.raw_bytes);
    let cache = t.0.join("cache");
    let (_, p, o) = ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
    assert!(matches!(o, Outcome::Extracted(4, _)));
    same_tree(&t.0.join("p"), &cache.join(p.build_id()));
}

#[test]
fn second_run_reuses_and_bad_marker_extracts_again() {
    let t = Tmp::new("marker");
    player(&t.0.join("p"));
    let out = t.0.join("pkg");
    pack(&fake_launcher(&t.0), &t.0.join("p"), "Game.x86_64", "m", &out, &Compressor::Store).unwrap();
    let cache = t.0.join("cache");
    let (_, p, o) = ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
    assert!(matches!(o, Outcome::Extracted(..)));
    let (_, _, o) = ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
    assert_eq!(o, Outcome::Reused);
    // A marker from another payload (or an edited folder) is not trusted.
    let dir = cache.join(p.build_id());
    fs::write(dir.join(MARKER), "0".repeat(64)).unwrap();
    fs::write(dir.join("stray.txt"), "x").unwrap();
    let (_, _, o) = ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
    assert!(matches!(o, Outcome::Extracted(..)));
    assert!(!dir.join("stray.txt").exists());
    // A missing program with a good marker also extracts again.
    fs::remove_file(dir.join("Game.x86_64")).unwrap();
    let (exe, _, o) = ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
    assert!(matches!(o, Outcome::Extracted(..)));
    assert!(exe.is_file());
}

#[test]
fn leftovers_of_a_killed_extract_are_removed() {
    let t = Tmp::new("killed");
    player(&t.0.join("p"));
    let out = t.0.join("pkg");
    pack(&fake_launcher(&t.0), &t.0.join("p"), "Game.x86_64", "k", &out, &Compressor::Store).unwrap();
    let p = find_payload(&mut fs::File::open(&out).unwrap()).unwrap();
    let cache = t.0.join("cache");
    // What a kill leaves: a half-written temp folder, and (older layouts, or a hand copy) a final folder
    // without a marker.
    write(&cache.join(format!(".tmp-{}-999", p.build_id())).join("Game_Data/half.bin"), b"half");
    write(&cache.join(p.build_id()).join("Game_Data/partial.bin"), b"partial");
    let (_, _, o) = ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
    assert!(matches!(o, Outcome::Extracted(..)));
    let names: Vec<String> = fs::read_dir(&cache).unwrap().map(|e| e.unwrap().file_name().into_string().unwrap()).collect();
    assert!(!names.iter().any(|n| n.starts_with(".tmp-")), "{names:?}");
    assert!(!cache.join(p.build_id()).join("Game_Data/partial.bin").exists());
    same_tree(&t.0.join("p"), &cache.join(p.build_id()));
}

#[test]
fn prune_keeps_the_newest_two() {
    let t = Tmp::new("prune");
    let cache = t.0.join("cache");
    let mut outs = Vec::new();
    for i in 0..4 {
        let d = t.0.join(format!("p{i}"));
        player(&d);
        write(&d.join("version.txt"), format!("{i}").as_bytes()); // a different payload each time
        let out = t.0.join(format!("pkg{i}"));
        pack(&fake_launcher(&t.0), &d, "Game.x86_64", &format!("v{i}"), &out, &Compressor::Store).unwrap();
        outs.push(out);
    }
    // Something in the cache that is not ours (no marker) is never deleted.
    fs::create_dir_all(cache.join("not-ours")).unwrap();
    let mut ids = Vec::new();
    for out in &outs {
        let (_, p, _) = ensure_extracted(out, &cache, 2, &mut no_progress()).unwrap();
        ids.push(p.build_id());
        std::thread::sleep(std::time::Duration::from_millis(20)); // distinct marker times
    }
    let mut left: Vec<String> = fs::read_dir(&cache)
        .unwrap()
        .map(|e| e.unwrap().file_name().into_string().unwrap())
        .filter(|n| !n.starts_with('.'))
        .collect();
    left.sort();
    let mut want = vec![ids[2].clone(), ids[3].clone(), "not-ours".to_string()];
    want.sort();
    assert_eq!(left, want);
    // Running an older package again brings it back and drops the oldest of the others.
    ensure_extracted(&outs[1], &cache, 2, &mut no_progress()).unwrap();
    assert!(cache.join(&ids[1]).is_dir());
    assert!(cache.join(&ids[3]).is_dir());
    assert!(!cache.join(&ids[2]).exists());
}

fn refused(out: &Path, cache: &Path) -> String {
    match ensure_extracted(out, cache, 2, &mut no_progress()) {
        Ok(_) => panic!("{} was accepted", out.display()),
        Err(e) => e.0,
    }
}

#[test]
fn corrupt_truncated_and_bare_packages_are_refused() {
    let t = Tmp::new("bad");
    player(&t.0.join("p"));
    let launcher = fake_launcher(&t.0);
    let out = t.0.join("pkg");
    let s = pack(&launcher, &t.0.join("p"), "Game.x86_64", "b", &out, &Compressor::Store).unwrap();
    let good = fs::read(&out).unwrap();
    let cache = t.0.join("cache");

    // One flipped byte in the middle of the payload: the hash check fails and nothing is left behind.
    let mut bad = good.clone();
    let mid = (s.payload.offset + s.payload.len / 2) as usize;
    bad[mid] ^= 0x55;
    let corrupt = t.0.join("corrupt");
    fs::write(&corrupt, &bad).unwrap();
    let msg = refused(&corrupt, &cache);
    assert!(msg.contains("damaged") && msg.contains("Download it again"), "{msg}");
    assert!(!cache.join(s.payload.build_id()).exists());
    assert_eq!(fs::read_dir(&cache).unwrap().filter(|e| !e.as_ref().unwrap().file_name().to_string_lossy().starts_with(".lock")).count(), 0);

    // Cut short (an interrupted download): no trailer.
    let cut = t.0.join("cut");
    fs::write(&cut, &good[..good.len() / 2]).unwrap();
    assert!(refused(&cut, &cache).contains("no package trailer"));

    // Cut by a few bytes: the trailer magic is gone.
    fs::write(&cut, &good[..good.len() - 3]).unwrap();
    assert!(refused(&cut, &cache).contains("damaged"));

    // A trailer whose sizes do not add up (payload shortened in the middle, trailer intact).
    let mut short = good[..mid].to_vec();
    short.extend_from_slice(&good[mid + 100..]);
    fs::write(&cut, &short).unwrap();
    assert!(refused(&cut, &cache).contains("sizes in the trailer"));

    // The bare launcher, with nothing packed onto it.
    assert!(refused(&launcher, &cache).contains("no package trailer"));

    // A newer format version is named, not mistaken for damage.
    let mut newer = good.clone();
    let v = newer.len() - TRAILER_LEN as usize + 8;
    newer[v] = 9;
    fs::write(&cut, &newer).unwrap();
    assert!(refused(&cut, &cache).contains("format 9"));

    // And the good one still works afterwards.
    ensure_extracted(&out, &cache, 2, &mut no_progress()).unwrap();
}

#[test]
fn unsafe_paths_are_refused() {
    for bad in ["", "/etc/passwd", "../x", "a/../../x", "a//b", "a/./b", "C:x", "a\\b", "a/"] {
        assert!(safe_rel(bad).is_err(), "{bad:?}");
    }
    assert!(safe_rel("FFXUnity_Data/Managed/a.dll").is_ok());
    // A hand-made archive naming ../escape is refused while unpacking, before anything is written outside.
    let t = Tmp::new("escape");
    let mut a = Vec::new();
    a.extend_from_slice(ARCHIVE_MAGIC);
    a.extend_from_slice(&1u64.to_le_bytes());
    a.extend_from_slice(&1u64.to_le_bytes());
    a.push(2);
    a.extend_from_slice(&0o644u32.to_le_bytes());
    let p = b"../escape";
    a.extend_from_slice(&(p.len() as u16).to_le_bytes());
    a.extend_from_slice(p);
    a.extend_from_slice(&1u64.to_le_bytes());
    a.push(b'x');
    a.push(0);
    let dest = t.0.join("d");
    fs::create_dir(&dest).unwrap();
    let e = extract_archive(&mut &a[..], &dest, &mut no_progress()).unwrap_err();
    assert!(e.0.contains("unsafe path"), "{}", e.0);
    assert!(!t.0.join("escape").exists());
}

#[cfg(unix)]
#[test]
fn symlinks_in_the_player_folder_are_refused() {
    let t = Tmp::new("link");
    player(&t.0.join("p"));
    std::os::unix::fs::symlink("/etc/hostname", t.0.join("p/link")).unwrap();
    let e = pack(&fake_launcher(&t.0), &t.0.join("p"), "Game.x86_64", "l", &t.0.join("pkg"), &Compressor::Store).unwrap_err();
    assert!(e.0.contains("symbolic link"), "{}", e.0);
}

// ---------------------------------------------------------------- the real launcher program

#[cfg(unix)]
fn real_package(t: &Tmp, files: usize) -> PathBuf {
    let launcher = PathBuf::from(env!("CARGO_BIN_EXE_ffxu-launcher"));
    let d = t.0.join("p");
    player(&d);
    for i in 0..files {
        let data: Vec<u8> = (0..32 * 1024u32).map(|j| (j ^ i as u32).wrapping_mul(2246822519) as u8).collect();
        write(&d.join(format!("Game_Data/many/{i:05}.bin")), &data);
    }
    let out = t.0.join("FFXUnity-test-linux-x64");
    pack(&launcher, &d, "Game.x86_64", "test", &out, &Compressor::Store).unwrap();
    out
}

#[cfg(unix)]
#[test]
fn launcher_passes_arguments_exit_code_and_env() {
    let t = Tmp::new("run");
    let pkg = real_package(&t, 0);
    let cache = t.0.join("cache");
    let run = |args: &[&str]| {
        std::process::Command::new(&pkg).args(args).env("FFXU_LAUNCHER_NO_GUI", "1").env("FFXU_LAUNCHER_CACHE", &cache).output().unwrap()
    };
    let o = run(&["--no-game", "two words", "-batchmode", "", "ü"]);
    assert_eq!(o.status.code(), Some(7), "stderr: {}", String::from_utf8_lossy(&o.stderr));
    let stdout = String::from_utf8(o.stdout).unwrap();
    assert_eq!(stdout, format!("--no-game\ntwo words\n-batchmode\n\nü\nlauncher={}\n", pkg.display()));
    // Second run: reused, same result.
    let o = run(&["x"]);
    assert_eq!(o.status.code(), Some(7));
    assert!(String::from_utf8_lossy(&o.stdout).starts_with("x\n"));
    let info = std::process::Command::new(&pkg)
        .env("FFXU_LAUNCHER_NO_GUI", "1").env("FFXU_LAUNCHER_CACHE", &cache)
        .env("FFXU_LAUNCHER_INFO", "1")
        .output()
        .unwrap();
    assert!(String::from_utf8_lossy(&info.stdout).contains("\nreused\n") || String::from_utf8_lossy(&info.stdout).ends_with("reused\n"));
}

#[cfg(unix)]
#[test]
fn launcher_shows_a_clear_error_for_a_damaged_package() {
    let t = Tmp::new("rundamaged");
    let pkg = real_package(&t, 0);
    let mut bytes = fs::read(&pkg).unwrap();
    let n = bytes.len();
    bytes.truncate(n - 1000);
    let cut = t.0.join("cut");
    fs::write(&cut, &bytes).unwrap();
    chmod(&cut, 0o755);
    let o = std::process::Command::new(&cut).env("FFXU_LAUNCHER_NO_GUI", "1").env("FFXU_LAUNCHER_CACHE", t.0.join("cache")).output().unwrap();
    assert_eq!(o.status.code(), Some(120));
    let err = String::from_utf8_lossy(&o.stderr);
    assert!(err.contains("damaged or incomplete") && err.contains("Download it again"), "{err}");
}

#[cfg(unix)]
#[test]
fn launcher_recovers_from_a_killed_first_extract() {
    let t = Tmp::new("kill");
    // ~64 MiB in 2000 files, each synced to disk: long enough to kill the first unpack part way.
    let pkg = real_package(&t, 2000);
    let cache = t.0.join("cache");
    let mut child = std::process::Command::new(&pkg)
        .env("FFXU_LAUNCHER_NO_GUI", "1").env("FFXU_LAUNCHER_CACHE", &cache)
        .env("FFXU_LAUNCHER_INFO", "1")
        .stdout(std::process::Stdio::null())
        .stderr(std::process::Stdio::null())
        .spawn()
        .unwrap();
    let deadline = std::time::Instant::now() + std::time::Duration::from_secs(30);
    let mut killed_mid_way = false;
    while std::time::Instant::now() < deadline {
        let tmp = fs::read_dir(&cache).ok().and_then(|rd| {
            rd.flatten().find(|e| e.file_name().to_string_lossy().starts_with(".tmp-")).map(|e| e.path())
        });
        if let Some(tmp) = tmp {
            if fs::read_dir(tmp.join("Game_Data/many")).map(|rd| rd.count() > 20).unwrap_or(false) {
                child.kill().unwrap(); // SIGKILL: no clean-up runs
                killed_mid_way = true;
                break;
            }
        }
        if child.try_wait().unwrap().is_some() {
            break;
        }
        std::thread::sleep(std::time::Duration::from_millis(5));
    }
    let _ = child.wait();
    assert!(killed_mid_way, "the first unpack finished before it could be killed");
    let leftovers: Vec<_> = fs::read_dir(&cache).unwrap().flatten().map(|e| e.file_name().into_string().unwrap()).collect();
    assert!(leftovers.iter().any(|n| n.starts_with(".tmp-")), "{leftovers:?}");
    assert!(!leftovers.iter().any(|n| n.starts_with("test-")), "no finished folder after a kill: {leftovers:?}");

    let o = std::process::Command::new(&pkg).arg("after-kill").env("FFXU_LAUNCHER_NO_GUI", "1").env("FFXU_LAUNCHER_CACHE", &cache).output().unwrap();
    assert_eq!(o.status.code(), Some(7), "stderr: {}", String::from_utf8_lossy(&o.stderr));
    assert!(String::from_utf8_lossy(&o.stdout).starts_with("after-kill\n"));
    let after: Vec<_> = fs::read_dir(&cache).unwrap().flatten().map(|e| e.file_name().into_string().unwrap()).collect();
    assert!(!after.iter().any(|n| n.starts_with(".tmp-")), "{after:?}");
    let id = after.iter().find(|n| n.starts_with("test-")).unwrap();
    assert_eq!(fs::read_dir(cache.join(id).join("Game_Data/many")).unwrap().count(), 2000);
}
