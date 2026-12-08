//! Tests for lane B157 (`anim-snapshot`): verifies that the carried patch
//! `docs/upstream/ffx-state-motion-blend.patch` applies cleanly to a clean
//! export of the pinned `upstream/ffx-rust` revision, and that `ffx-state`
//! decodes and encodes the actor motion blend, clip range, and loop fields.

use std::collections::HashMap;
use std::path::PathBuf;
use std::process::{Command, Stdio};
use std::sync::atomic::{AtomicU64, Ordering};

const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_SIZE: u32 = 0x880;
const CHR_ID: u32 = 0x000;
const CHR_ACTIVE: u32 = 0x002;
const CHR_MOTION_START: u32 = 0x718;
const CHR_MOTION_END: u32 = 0x71c;
const CHR_MOTION_LENGTH: u32 = 0x720;
const CHR_MOTION_LOOPS_LEFT: u32 = 0x724;
const CHR_MOTION_LOOP: u32 = 0x726;
const CHR_MOTION_ID: u32 = 0x72c;
const CHR_HOKAN: u32 = 0x73a;
const CHR_NEXT_HOKAN: u32 = 0x73c;
const CHR_MOTION_FRAME: u32 = 0x740;
const CHR_MOTION_SPEED: u32 = 0x750;
const CHR_HOKAN_LEFT: u32 = 0x752;

struct SparseMem(HashMap<u32, u8>);

impl SparseMem {
    fn put(&mut self, at: u32, bytes: &[u8]) {
        for (i, &b) in bytes.iter().enumerate() {
            self.0.insert(at.wrapping_add(i as u32), b);
        }
    }
}

impl ffx_state::Reader for SparseMem {
    fn read_bytes(&self, at: u32, out: &mut [u8]) -> bool {
        for (i, dst) in out.iter_mut().enumerate() {
            let Some(&b) = self.0.get(&at.wrapping_add(i as u32)) else {
                return false;
            };
            *dst = b;
        }
        true
    }
}

fn repo_root() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../..")
        .canonicalize()
        .expect("repo root")
}

#[test]
fn motion_blend_patch_applies_to_clean_pinned_export() {
    static NEXT: AtomicU64 = AtomicU64::new(0);
    let root = repo_root();
    let upstream = root.join("upstream/ffx-rust");
    let patch = root.join("docs/upstream/ffx-state-motion-blend.patch");
    assert!(patch.is_file(), "missing patch {}", patch.display());

    let stamp = NEXT.fetch_add(1, Ordering::Relaxed);
    let tmp = std::env::temp_dir().join(format!(
        "ffxu-motion-blend-patch-test-{}-{stamp}",
        std::process::id()
    ));
    let _ = std::fs::remove_dir_all(&tmp);
    std::fs::create_dir_all(&tmp).expect("create temp dir");

    let result = (|| -> Result<(), String> {
        let mut archive = Command::new("git")
            .args(["-C", upstream.to_str().unwrap(), "archive", "HEAD"])
            .stdout(Stdio::piped())
            .spawn()
            .map_err(|e| format!("spawn git archive: {e}"))?;
        let tar_status = Command::new("tar")
            .args(["-x", "-C", tmp.to_str().unwrap()])
            .stdin(archive.stdout.take().unwrap())
            .status()
            .map_err(|e| format!("tar extract: {e}"))?;
        let archive_status = archive.wait().map_err(|e| format!("wait git archive: {e}"))?;
        if !archive_status.success() || !tar_status.success() {
            return Err("git archive | tar failed".into());
        }

        let init = Command::new("git")
            .args(["-C", tmp.to_str().unwrap(), "init", "-q"])
            .status()
            .map_err(|e| format!("git init: {e}"))?;
        if !init.success() {
            return Err("git init failed".into());
        }

        let check = Command::new("git")
            .args([
                "-C",
                tmp.to_str().unwrap(),
                "apply",
                "--check",
                patch.to_str().unwrap(),
            ])
            .output()
            .map_err(|e| format!("git apply --check: {e}"))?;
        if !check.status.success() {
            return Err(format!(
                "git apply --check failed: {}",
                String::from_utf8_lossy(&check.stderr)
            ));
        }
        Ok(())
    })();

    let _ = std::fs::remove_dir_all(&tmp);
    result.expect("patch must apply cleanly to pinned upstream/ffx-rust export");
}

#[test]
fn actor_motion_blend_fields_decode_and_encode() {
    assert_eq!(ffx_state::API_VERSION, 14);

    let mut mem = SparseMem(HashMap::new());
    let base: u32 = 0x0400_0000;
    mem.put(CHR_ARRAY, &base.to_le_bytes());
    mem.put(CHR_COUNT, &2i32.to_le_bytes());
    mem.put(base, &vec![0u8; (2 * CHR_SIZE) as usize]);

    let a0 = base;
    mem.put(a0 + CHR_ACTIVE, &[1]);
    mem.put(a0 + CHR_ID, &0x0001u16.to_le_bytes());
    mem.put(a0 + CHR_MOTION_ID, &0x0001_1040u32.to_le_bytes());
    mem.put(a0 + CHR_MOTION_FRAME, &(5 * 256 + 128u32).to_le_bytes());
    mem.put(a0 + CHR_MOTION_SPEED, &256i16.to_le_bytes());
    mem.put(a0 + CHR_HOKAN, &6u16.to_le_bytes());
    mem.put(a0 + CHR_NEXT_HOKAN, &4u16.to_le_bytes());
    mem.put(a0 + CHR_HOKAN_LEFT, &5u16.to_le_bytes());
    mem.put(a0 + CHR_MOTION_START, &(3 * 256i32).to_le_bytes());
    mem.put(a0 + CHR_MOTION_END, &(45 * 256i32 - 1).to_le_bytes());
    mem.put(a0 + CHR_MOTION_LENGTH, &(42 * 256i32).to_le_bytes());
    mem.put(a0 + CHR_MOTION_LOOPS_LEFT, &1i16.to_le_bytes());
    mem.put(a0 + CHR_MOTION_LOOP, &0xffffu16.to_le_bytes());

    let a1 = base + CHR_SIZE;
    mem.put(a1 + CHR_ACTIVE, &[1]);
    mem.put(a1 + CHR_ID, &0x2010u16.to_le_bytes());
    mem.put(a1 + CHR_MOTION_END, &(-1i32).to_le_bytes());
    mem.put(a1 + CHR_MOTION_LOOPS_LEFT, &0i16.to_le_bytes());
    mem.put(a1 + CHR_MOTION_LOOP, &2u16.to_le_bytes());

    let snap = ffx_state::read(&mem, 42, 1.4);
    assert_eq!(snap.actors.len(), 2);

    let first = &snap.actors[0];
    assert_eq!(first.motion, 0x0001_1040);
    assert!((first.motion_frame - 5.5).abs() < 1e-6);
    assert!((first.motion_speed - 1.0).abs() < 1e-6);
    assert_eq!(first.motion_hokan, 6);
    assert_eq!(first.motion_next_hokan, 4);
    assert_eq!(first.motion_hokan_left, 5);
    assert!((first.motion_start - 3.0).abs() < 1e-6);
    assert!((first.motion_end - (45.0 - 1.0 / 256.0)).abs() < 1e-6);
    assert!((first.motion_length - 42.0).abs() < 1e-6);
    assert_eq!(first.motion_loops_left, 1);
    assert_eq!(first.motion_loop, 0xffff);

    let second = &snap.actors[1];
    assert!((second.motion_end - (-1.0 / 256.0)).abs() < 1e-6);
    assert_eq!(second.motion_loops_left, 0);
    assert_eq!(second.motion_loop, 2);

    let bytes = snap.encode();
    assert_eq!(&bytes[0..4], b"FFXS");
    assert_eq!(u32::from_le_bytes(bytes[4..8].try_into().unwrap()), 14);
}
