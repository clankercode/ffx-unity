// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane N3 (`host-cost`): the proof that skipping the game's world draw
//! (`crate::world_skip`) changes nothing the game or FFXU reads. A test seam
//! only: nothing runs unless the process starts with `FFXU_AUDIT=<file>`
//! (the `#[ignore]`d `tests/world_skip_audit.rs` sets it; the player never
//! does).
//!
//! With it the game runs on ffx-host's virtual clock (`real_clock: false`:
//! every update steps game time by exactly one frame, whatever the host's
//! speed) with a fixed random seed (`FFX_HARNESS_SEED`), and the scene
//! (`FFXU_AUDIT_SCENE`) is driven from the update count alone: its developer
//! save, battle and key holds are asked for at fixed updates, so two runs
//! see the same inputs at the same updates. With `FFX_HARNESS=<port>` it
//! also starts ffx-rust's harness, which the test puts in lockstep: its
//! seeded character jobs and cloth order make the job threads' work repeat.
//! From update `FFXU_AUDIT_FROM`
//! (`FFXU_AUDIT_UPDATES` of them) each update's boundary writes one line:
//! the CRC-32 of everything FFXU publishes for that update (the snapshot's
//! encoding, the effect capture, the cloth capture, the texture animations,
//! the hidden parts, the flashback filter, the battle shatter, the effect
//! owners and the battle view), then of every mapped arena region but the
//! threads' stacks, 1 MB at a time. Two runs' files diffed name the first
//! update and the region (and the megabyte) where they part.
//!
//! `FFXU_AUDIT_DUMP=<dir>` writes the hashed regions at the last update, and
//! `FFXU_AUDIT_SHOW=U,U...` writes there the snapshot (as text) and the cloth
//! capture of those updates, to name what differs.
//!
//! `FFXU_AUDIT_SKIP_FROM=N` keeps the game's world draw until update `N`
//! and skips it from there (`world_skip::set_skipping`), so a run can hold
//! the same heap layout as a run that never skips until the window starts.
//! `FFXU_AUDIT_VFX_FROM=N` does the same for the effects' mesh draws
//! (`FFXU_SKIP_VFX_DRAW=1`, `world_skip::set_vfx_skipping`).

use std::fmt::Write as _;
use std::io::Write as _;
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, Weak};

use ffx_host::exec::Shared;
use ffx_host::requests::Request;

/// Whether the audit runs: the environment's `FFXU_AUDIT`, not empty.
#[must_use]
pub fn enabled() -> bool {
    path().is_some()
}

fn path() -> Option<std::ffi::OsString> {
    std::env::var_os("FFXU_AUDIT").filter(|p| !p.is_empty())
}

/// What happens at an update: the scene's script.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Step {
    /// Ask for a developer save.
    DevSave(i32),
    /// Ask for a battle (field, group, formation).
    Battle(u16, u8, u8),
    /// A key (DirectInput scan code) down or up.
    Key(u8, bool),
}

/// A scene: the updates its steps run at.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Scene {
    /// (update, step), in update order.
    pub steps: Vec<(u32, Step)>,
}

/// F4 (the auto-battle booster) and Enter.
const F4: u8 = 0x3e;
const ENTER: u8 = 0x1c;
/// The arrow up (DirectInput's extended scan code, as `ffxu_scan_input`).
const UP: u8 = 0xc8;

/// The scene named `name`, from `save` at update `at`:
/// - `save:N`: developer save N, then nothing (the scene plays itself);
/// - `walk:N`: save N, then the leader walks forward (up held), with Enter
///   tapped every 45 updates (talk, confirm);
/// - `battle:N[:F,G,N]`: save N, then battle 3,0,0 (or F,G,N) at
///   `at + 200`, auto-battle on (F4) and Enter tapped every 20 updates.
#[must_use]
pub fn scene(name: &str, at: u32) -> Option<Scene> {
    let (kind, rest) = name.split_once(':')?;
    let (save, battle) = match rest.split_once(':') {
        Some((save, b)) => {
            let mut p = b.split(',').map(str::parse::<u16>);
            let (Some(Ok(f)), Some(Ok(g)), Some(Ok(n)), None) =
                (p.next(), p.next(), p.next(), p.next())
            else {
                return None;
            };
            (save, (f, u8::try_from(g).ok()?, u8::try_from(n).ok()?))
        }
        None => (rest, (3, 0, 0)),
    };
    let save: i32 = save.parse().ok().filter(|n| (1..=110).contains(n))?;
    let mut steps = vec![(at, Step::DevSave(save))];
    let tap = |steps: &mut Vec<(u32, Step)>, u: u32, key: u8| {
        steps.push((u, Step::Key(key, true)));
        steps.push((u + 3, Step::Key(key, false)));
    };
    match kind {
        "save" => {}
        "walk" => {
            steps.push((at + 200, Step::Key(UP, true)));
            for k in 0..60 {
                tap(&mut steps, at + 230 + 45 * k, ENTER);
            }
        }
        "battle" => {
            steps.push((at + 200, Step::Battle(battle.0, battle.1, battle.2)));
            for k in 0..8 {
                tap(&mut steps, at + 260 + 40 * k, F4);
            }
            for k in 0..120 {
                tap(&mut steps, at + 280 + 20 * k, ENTER);
            }
        }
        _ => return None,
    }
    steps.sort_by_key(|s| s.0);
    Some(Scene { steps })
}

/// A region the audit hashes: not a thread's stack (each thread's frames
/// hold whatever its last calls left, including this run's host pointers).
#[must_use]
pub fn hashed(name: &str) -> bool {
    !name.starts_with("stack ")
}

/// The CRC-32 of `bytes`.
#[must_use]
pub fn crc(bytes: &[u8]) -> u32 {
    let mut c = flate2::Crc::new();
    c.update(bytes);
    c.sum()
}

/// One megabyte: the unit a region is hashed in.
const CHUNK: u32 = 0x10_0000;

/// The audit's line for update `update`: `u <update> pub <name>=<crc> ...
/// arena <start>:<name>=<crc>,<crc>,...` (one CRC a megabyte).
/// The battle effect's magic ID (`0x00c64ca0`, ffx-rust docs/harness.md,
/// "battle-overdrive"): which spell or attack effect is loaded, for the
/// audit's log.
fn magic(shared: &Shared) -> u16 {
    shared
        .arena()
        .slice(0x00c6_4ca0, 2)
        .map_or(0, |b| u16::from_le_bytes([b[0], b[1]]))
}

/// The encounter field index of the map the player is on (the field table
/// `*0x0112a9c8`, 14 bytes a field, `i16` map number first; the map at
/// `0x0112ca94`): what a `Request::Battle` takes to fight there.
fn field_index(shared: &Shared) -> Option<u32> {
    let arena = shared.arena();
    let word = |addr: u32, len: u32| arena.slice(addr, len);
    let fields = word(0x0112_a9c8, 4).map(|b| u32::from_le_bytes([b[0], b[1], b[2], b[3]]))?;
    let count = word(0x0112_a9d0, 2).map(|b| u32::from(u16::from_le_bytes([b[0], b[1]])))?;
    let map = word(0x0112_ca94, 2).map(|b| [b[0], b[1]])?;
    (0..count.min(0x400)).find(|i| word(fields + i * 14, 2) == Some(&map[..]))
}

/// Writes update `update`'s snapshot (its `Debug` text) and cloth capture
/// under `dir`.
fn show(shared: &Shared, snap: &ffx_state::Snapshot, dir: &std::path::Path, update: u32) {
    let _ = std::fs::create_dir_all(dir);
    let _ = std::fs::write(
        dir.join(format!("snapshot-{update}.txt")),
        format!("{snap:#?}"),
    );
    let cloth = shared
        .cloth
        .frame(update)
        .map(|f| f.encode())
        .unwrap_or_default();
    let _ = std::fs::write(dir.join(format!("cloth-{update}.bin")), cloth);
}

fn line(shared: &Shared, snap: &ffx_state::Snapshot, update: u32) -> String {
    let mut out = format!("u {update} tick {} pub", crate::media::updates());
    let mut put = |name: &str, bytes: &[u8]| {
        let _ = write!(out, " {name}={:08x}/{}", crc(bytes), bytes.len());
    };
    put("snapshot", &snap.encode());
    put(
        "vfx",
        &shared
            .vfx
            .frame(update)
            .map(|f| f.encode())
            .unwrap_or_default(),
    );
    put(
        "cloth",
        &shared
            .cloth
            .frame(update)
            .map(|f| f.encode())
            .unwrap_or_default(),
    );
    let mut buf = Vec::new();
    crate::texanim::copy_into(Some(update), Some(shared), update, &mut buf);
    put("texanim", &buf);
    crate::parts::copy_into(Some(update), &mut buf);
    put("parts", &buf);
    crate::dream::copy_into(Some(update), &mut buf);
    put("dream", &buf);
    crate::shatter::copy_into(Some(update), &mut buf);
    put("shatter", &buf);
    put(
        "owners",
        &crate::fxevents::owners(update)
            .map(|o| crate::fxevents::encode_owners(&o))
            .unwrap_or_default(),
    );
    put("battle", &crate::battle::encode(&crate::battle::view()));
    out.push_str(" arena");
    let arena = shared.arena();
    for r in arena.regions() {
        if !hashed(&r.name) {
            continue;
        }
        let _ = write!(out, " {:08x}:{}=", r.start, r.name.replace(' ', "_"));
        let mut at = r.start;
        let end = r.end();
        while u64::from(at) < end {
            let len = u32::try_from((end - u64::from(at)).min(u64::from(CHUNK))).unwrap_or(CHUNK);
            let crc = arena.slice(at, len).map_or(0, crc);
            let _ = write!(out, "{crc:08x},");
            at = at.saturating_add(len);
            if at == 0 {
                break;
            }
        }
    }
    out
}

/// Writes every hashed region at the window's last update to `dir`, one
/// file per region (`<start>.bin`), for a byte-level diff of two runs.
fn dump(shared: &Shared, dir: &std::path::Path) {
    let _ = std::fs::create_dir_all(dir);
    let arena = shared.arena();
    for r in arena.regions() {
        if !hashed(&r.name) {
            continue;
        }
        if let Some(bytes) = arena.slice(r.start, r.size) {
            let _ = std::fs::write(dir.join(format!("{:08x}.bin", r.start)), bytes);
        }
    }
    eprintln!("ffx audit: regions written to {}", dir.display());
}

/// Starts the audit on the game `shared` (the boot's, before its entry
/// runs): the scene's steps at their updates and the lines from
/// `FFXU_AUDIT_FROM`. Runs on the main thread at each update's boundary,
/// after FFXU's other observers (registered last).
pub fn observe(shared: &Arc<Shared>, bridge: Arc<crate::platform::Bridge>) {
    let Some(path) = path() else {
        return;
    };
    let num = |key: &str, default: u32| -> u32 {
        std::env::var(key)
            .ok()
            .and_then(|s| s.parse().ok())
            .unwrap_or(default)
    };
    let at = num("FFXU_AUDIT_AT", 60);
    let from = num("FFXU_AUDIT_FROM", 600);
    let count = num("FFXU_AUDIT_UPDATES", 300);
    let skip_from = std::env::var("FFXU_AUDIT_SKIP_FROM")
        .ok()
        .and_then(|s| s.parse::<u32>().ok());
    let vfx_from = std::env::var("FFXU_AUDIT_VFX_FROM")
        .ok()
        .and_then(|s| s.parse::<u32>().ok());
    let shows: Vec<u32> = std::env::var("FFXU_AUDIT_SHOW")
        .unwrap_or_default()
        .split(',')
        .filter_map(|s| s.parse().ok())
        .collect();
    let name = std::env::var("FFXU_AUDIT_SCENE").unwrap_or_else(|_| "save:1".into());
    let Some(scene) = scene(&name, at) else {
        eprintln!("ffx audit: unknown scene {name:?}");
        shared.stop_all(ffx_host::exec::Stop::Milestone(format!(
            "audit: unknown scene {name}"
        )));
        return;
    };
    let file = match std::fs::File::create(&path) {
        Ok(f) => Mutex::new(std::io::BufWriter::new(f)),
        Err(e) => {
            shared.stop_all(ffx_host::exec::Stop::Milestone(format!("audit: {e}")));
            return;
        }
    };
    // ffx-rust's deterministic mode: its harness on (`FFX_HARNESS=<port>`; the test puts it in lockstep), which seeds
    // the character jobs' `rand` and orders the cloth submits after the render thread's stage (ffx-rust
    // docs/host.md, "The cloth race"); without it two identical runs differ in the cloth and the job threads' data
    if std::env::var_os("FFX_HARNESS").is_some()
        && let Err(e) = ffx_host::harness::start(shared)
    {
        eprintln!("ffx audit: the harness did not start: {e}");
    }
    if let Some(n) = skip_from {
        crate::world_skip::set_skipping(false);
        eprintln!("ffx audit: the world draw kept until update {n}");
    }
    if let Some(n) = vfx_from {
        crate::world_skip::set_vfx_skipping(false);
        eprintln!("ffx audit: the effects' mesh draws kept until update {n}");
    }
    eprintln!(
        "ffx audit: scene {name} at {at}, {count} updates from {from}, world draw skipped: {}",
        crate::world_skip::skipping()
    );
    let next = AtomicU32::new(0);
    let weak: Weak<Shared> = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else { return };
        let update = snap.update;
        if skip_from == Some(update) {
            crate::world_skip::set_skipping(true);
        }
        if vfx_from == Some(update) {
            crate::world_skip::set_vfx_skipping(true);
        }
        let mut k = next.load(Ordering::Relaxed) as usize;
        while let Some((u, step)) = scene.steps.get(k).filter(|(u, _)| *u <= update) {
            eprintln!("ffx audit: update {update} (asked {u}): {step:?}");
            match step {
                Step::DevSave(n) => shared.requests.push(
                    Request::DevSave(*n),
                    Box::new(|r| eprintln!("ffx audit: devsave: {r:?}")),
                ),
                Step::Battle(f, g, n) => shared.requests.push(
                    Request::Battle {
                        field: *f,
                        group: *g,
                        formation: *n,
                    },
                    Box::new(|r| eprintln!("ffx audit: battle: {r:?}")),
                ),
                Step::Key(key, down) => bridge.key(*key, *down),
            }
            k += 1;
        }
        next.store(u32::try_from(k).unwrap_or(u32::MAX), Ordering::Relaxed);
        if update == at + 150 {
            eprintln!(
                "ffx audit: map {} encounters {:?} field index {:?}",
                snap.world.level,
                crate::encounters::current(&shared),
                field_index(&shared)
            );
        }
        if update >= from && update < from + count {
            let l = line(&shared, snap, update);
            if shows.contains(&update)
                && let Some(dir) = std::env::var_os("FFXU_AUDIT_DUMP")
            {
                show(&shared, snap, std::path::Path::new(&dir), update);
            }
            let mut f = file
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            let _ = writeln!(
                f,
                "{l} world {} vfx_draws_skipped {} magic {:04x} map {} battle {} messages {} event {} frame {}",
                crate::world_skip::skipped(),
                crate::world_skip::vfx_skipped(),
                magic(&shared),
                snap.world.level,
                snap.world.battle,
                snap.messages.len(),
                snap.world.event,
                snap.world.event_frame
            );
            if update + 1 == from + count {
                let _ = f.flush();
                if let Some(dir) = std::env::var_os("FFXU_AUDIT_DUMP") {
                    dump(&shared, std::path::Path::new(&dir));
                }
                eprintln!("ffx audit: done at update {update}");
                shared.stop_all(ffx_host::exec::Stop::Milestone("audit done".into()));
            }
        }
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn stacks_are_left_out_and_every_other_region_is_hashed() {
        assert!(!hashed("stack 0x1a4"));
        for name in [
            "FFX.exe",
            "heap",
            "thread 0x1a4",
            "global",
            "import stubs",
            "chrs",
        ] {
            assert!(hashed(name), "{name}");
        }
    }

    #[test]
    fn a_scene_asks_its_save_first_then_runs_its_steps_in_update_order() {
        let s = scene("battle:7", 60).expect("a scene");
        assert_eq!(s.steps[0], (60, Step::DevSave(7)));
        assert!(s.steps.contains(&(260, Step::Battle(3, 0, 0))));
        assert!(s.steps.windows(2).all(|w| w[0].0 <= w[1].0));
        let w = scene("walk:15", 60).expect("a scene");
        assert!(w.steps.contains(&(260, Step::Key(UP, true))));
        assert_eq!(
            scene("save:24", 10).expect("a scene").steps,
            vec![(10, Step::DevSave(24))]
        );
        let k = scene("battle:15:9,1,2", 60).expect("a scene");
        assert!(k.steps.contains(&(260, Step::Battle(9, 1, 2))));
        assert!(scene("battle:15:9,1", 0).is_none() && scene("battle:15:9,1,2,3", 0).is_none());
        assert!(
            scene("save:0", 0).is_none()
                && scene("fly:3", 0).is_none()
                && scene("save", 0).is_none()
        );
    }

    #[test]
    fn the_crc_is_crc32() {
        assert_eq!(crc(b"123456789"), 0xcbf4_3926);
    }
}
