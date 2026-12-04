//! Keeps each save slot's last good copy before the game's own writers run.
//!
//! The game writes a save by opening it with `_wfopen(L"wb")`, which empties
//! the file, and then writing its 0x6900 bytes (ffx-host `files.rs`:
//! disposition 2 truncates). A stop between the two leaves an empty slot.
//! ffx-rust is read-only here (`docs/upstream/ffx-host-atomic-save-write.md`
//! proposes the fix there), so:
//!
//! - before either writer runs, its slot's file is copied to `<slot>.bak`
//!   when it holds a good save (the size and the game's CRC), through a
//!   temporary file and a rename;
//! - after the writer returns, a slot it left empty or short gets that copy
//!   back, and the front end is told ([`take`]).
//!
//! A slot left empty by a stop is restored by the front end when it next
//! starts or lists the saves (`SaveLibrary.Repair`).
use std::path::{Path, PathBuf};
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use serde_json::json;

use super::{SIZE, call, load};

/// `SaveDataManager_debugSave_Internal(size, buf)`: the autosave, `ffx_000`.
const AUTOSAVE_WRITER: u32 = 0x006f_0510;
/// `SaveDataMachine_WriteFile(row)`: the save menu's slot.
const MENU_WRITER: u32 = 0x006f_0860;
const DEFAULT_FOLDER: u32 = 0x006f_0330;
const FOLDER: u32 = 0x00ce_6ee0;
const FOLDER_SET: u32 = 0x00ce_72e0;
/// The pointer to the file name's prefix (`L"ffx_"`).
const PREFIX: u32 = 0x00c3_577c;
/// The save machine's list: whether it is full, its rows (three words each,
/// the slot number first) and which slots exist (negative: free).
const LIST_FULL: u32 = 0x00ce_72fc;
const LIST_ROWS: u32 = 0x00ce_7318;
const SLOT_EXISTS: u32 = 0x00ce_7c78;
/// The play time in the live save data (`g_SaveData +0xbc`), what a save's
/// header takes.
const PLAY_TIME: u32 = 0x0112_ca90 + 0xbc;
/// The import the test hook stops the game at: after the writer's `_wfopen`
/// emptied the file, before its `fwrite`.
const WRITE_IMPORT: &str = "MSVCR110.dll!fwrite";

static EVENTS: Mutex<Vec<serde_json::Value>> = Mutex::new(Vec::new());
static STOP_AT_WRITE: AtomicBool = AtomicBool::new(false);
static FAIL_NEXT_WRITE: AtomicBool = AtomicBool::new(false);

pub(super) fn register(table: &mut Table) {
    assert!(table.chain(AUTOSAVE_WRITER, Link::Rust(autosave)));
    assert!(table.chain(MENU_WRITER, Link::Rust(menu_save)));
}

/// Self-checks: the next save the game writes stops the game between its
/// open (the file is emptied) and its write.
pub(super) fn stop_at_next_write() {
    STOP_AT_WRITE.store(true, Ordering::Release);
}

/// Self-checks: the next save the game writes fails the way an open that
/// emptied the file and gave no `FILE` does (ffx-host `crt_stdio::open`
/// truncates first and allocates the `FILE` after, so a full heap does
/// this): the slot is left empty and nothing is written.
pub(super) fn fail_next_write() {
    FAIL_NEXT_WRITE.store(true, Ordering::Release);
}

/// The writers' outcomes since the last call, as a JSON array (`book` 0
/// Classic or 1 Anywhere, `slot`, `kind`: `saved`, `kept` when a failed write
/// got the previous copy back, `failed` when there was none; `playSeconds`).
pub(super) fn take() -> String {
    let events = std::mem::take(
        &mut *EVENTS
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner),
    );
    serde_json::Value::Array(events).to_string()
}

/// Puts events back that the caller's buffer could not take.
pub(super) fn put_back(text: &str) {
    if let Ok(serde_json::Value::Array(mut events)) = serde_json::from_str(text) {
        let mut held = EVENTS
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        events.append(&mut held);
        *held = events;
    }
}

fn autosave(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    guarded(exec, args, next, 0)
}

fn menu_save(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    // The slot as the writer picks it: the row's (one further down when the
    // list is full), or for "New Save Data" the first free of 1..199.
    let mem = exec.mem();
    let mut row = args.arg(Conv::Cdecl, 0);
    if mem.read::<u32>(LIST_FULL) == 1 {
        row = row.wrapping_add(1);
    }
    let slot = if row == 0 {
        (1..200u32)
            .find(|&i| mem.read::<u32>(SLOT_EXISTS + 4 * i).cast_signed() < 0)
            .unwrap_or(0)
    } else if row < 200 {
        mem.read::<u32>(LIST_ROWS + 12 * row)
    } else {
        return next.call(exec, args);
    };
    guarded(exec, args, next, slot)
}

fn guarded(exec: &mut Exec, args: &Args, next: Next, slot: u32) -> Ret {
    let path = slot_path(exec, slot);
    if let Some(path) = &path
        && let Err(e) = keep_backup(path)
    {
        ffx_host::log::note(&format!("ffx-unity: saves: no backup of slot {slot}: {e}"));
    }
    if STOP_AT_WRITE.swap(false, Ordering::AcqRel) {
        exec.stop_at(WRITE_IMPORT);
    }
    let ret = match &path {
        Some(path) if FAIL_NEXT_WRITE.swap(false, Ordering::AcqRel) => {
            let _ = std::fs::write(path, []);
            Ret::eax(0)
        }
        _ => next.call(exec, args),
    };
    // A stopping run is not repaired here: a real stop would not get this far.
    if exec.stopped().is_some() || exec.shared().stopped().is_some() || exec.shared().sync.stopping() {
        return ret;
    }
    if let Some(path) = &path {
        let kind = if has_save_size(path) {
            "saved"
        } else if restore(path).is_ok() {
            "kept"
        } else {
            "failed"
        };
        let play: u32 = exec.mem().read(PLAY_TIME);
        EVENTS
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .push(json!({
                "book": i32::from(load::active()), "slot": slot, "kind": kind, "playSeconds": play,
            }));
        if kind != "saved" {
            ffx_host::log::note(&format!(
                "ffx-unity: saves: the game did not write slot {slot} ({kind})"
            ));
        }
    }
    ret
}

/// The host file of slot `number` in the folder the game saves to now, as its
/// writers name it (`"%s%s%03d"`: the folder, the prefix, the number).
fn slot_path(exec: &mut Exec, number: u32) -> Option<PathBuf> {
    if exec.mem().read::<u32>(FOLDER_SET) == 0 {
        call(exec, DEFAULT_FOLDER, &[]).ok()?;
    }
    let mem = exec.mem();
    if mem.read::<u32>(FOLDER_SET) == 0 {
        return None;
    }
    let wide = |at: u32| -> Option<String> {
        if at == 0 {
            return None;
        }
        let mut units = Vec::new();
        for i in 0..512 {
            match mem.read::<u16>(at + 2 * i) {
                0 => return Some(String::from_utf16_lossy(&units)),
                unit => units.push(unit),
            }
        }
        None
    };
    let name = format!("{}{}{number:03}", wide(FOLDER)?, wide(mem.read(PREFIX))?);
    match exec.files().resolve(&name) {
        Some((path, true)) => Some(path),
        _ => None,
    }
}

fn backup_of(path: &Path) -> PathBuf {
    let mut name = path.file_name().unwrap_or_default().to_os_string();
    name.push(".bak");
    path.with_file_name(name)
}

/// The bytes of a plain file (never through a link).
fn plain(path: &Path) -> Option<Vec<u8>> {
    let meta = std::fs::symlink_metadata(path).ok()?;
    if !meta.file_type().is_file() || meta.len() != u64::from(SIZE) {
        return None;
    }
    std::fs::read(path).ok().filter(|b| b.len() == SIZE as usize)
}

fn has_save_size(path: &Path) -> bool {
    std::fs::symlink_metadata(path).is_ok_and(|m| m.file_type().is_file() && m.len() == u64::from(SIZE))
}

/// Whether `bytes` are a save the game would load: its size, and the CRC of
/// `SaveDataCheckCrc` (the stored word at `+0x1a` equals the one at
/// `+0x64f4` and `TkCRC` of the 0x64b8 bytes from `+0x40` with that word
/// cleared).
pub(super) fn is_good(bytes: &[u8]) -> bool {
    use ffx_system::save::{CRC_DATA, CRC_LEN, CRC_WORD};
    if bytes.len() != SIZE as usize {
        return false;
    }
    let (data, word, len) = (CRC_DATA as usize, CRC_WORD as usize, CRC_LEN.cast_unsigned() as usize);
    let stored = u16::from_le_bytes([bytes[0x1a], bytes[0x1b]]);
    if u32::from_le_bytes([bytes[word], bytes[word + 1], bytes[word + 2], bytes[word + 3]])
        != u32::from(stored)
    {
        return false;
    }
    let mut checked = bytes[data..data + len].to_vec();
    checked[word - data..word - data + 4].fill(0);
    ffx_menu::tk::crc(&checked) == stored
}

/// Writes `bytes` to a new file beside `target`, flushes it to the disk and
/// renames it into place: a stop leaves the old file or the new one. The
/// temporary file is always created fresh (`create_new` never follows a link
/// someone left at its name); a leftover from an earlier stop is removed
/// first, and only when it is a plain file.
fn write_through_temporary(target: &Path, bytes: &[u8]) -> std::io::Result<()> {
    use std::io::Write as _;
    let mut name = target.file_name().unwrap_or_default().to_os_string();
    name.push(".tmp");
    let temporary = target.with_file_name(name);
    if std::fs::symlink_metadata(&temporary).is_ok_and(|m| m.file_type().is_file() || m.file_type().is_symlink()) {
        std::fs::remove_file(&temporary)?;
    }
    let written = std::fs::OpenOptions::new()
        .write(true)
        .create_new(true)
        .open(&temporary)
        .and_then(|mut file| {
            file.write_all(bytes)?;
            file.sync_all()
        })
        .and_then(|()| std::fs::rename(&temporary, target));
    if written.is_err() {
        let _ = std::fs::remove_file(&temporary);
    }
    written
}

/// Copies the slot to its `.bak` when it holds a good save. A slot that is
/// empty, short or fails its CRC leaves the earlier backup alone. A slot
/// that does not exist is new: a backup left under its number by a save
/// since deleted is removed, so it can never be "restored" into the new one.
pub(super) fn keep_backup(path: &Path) -> Result<bool, String> {
    let backup = backup_of(path);
    if matches!(std::fs::symlink_metadata(path), Err(ref e) if e.kind() == std::io::ErrorKind::NotFound) {
        if std::fs::symlink_metadata(&backup).is_ok_and(|m| m.file_type().is_file()) {
            std::fs::remove_file(&backup).map_err(|e| e.to_string())?;
        }
        return Ok(false);
    }
    let Some(bytes) = plain(path).filter(|b| is_good(b)) else {
        return Ok(false);
    };
    if std::fs::symlink_metadata(&backup).is_ok_and(|m| !m.file_type().is_file()) {
        return Err("the backup's name is taken by something that is not a file".into());
    }
    write_through_temporary(&backup, &bytes).map_err(|e| e.to_string())?;
    Ok(true)
}

/// Puts the slot's backup back in its place (the backup stays).
pub(super) fn restore(path: &Path) -> Result<(), String> {
    let bytes = plain(&backup_of(path))
        .filter(|b| is_good(b))
        .ok_or("no good backup")?;
    if std::fs::symlink_metadata(path).is_ok_and(|m| !m.file_type().is_file()) {
        return Err("the slot is not a plain file".into());
    }
    write_through_temporary(path, &bytes).map_err(|e| e.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn save(seed: u8) -> Vec<u8> {
        use ffx_system::save::{CRC_DATA, CRC_LEN, CRC_WORD};
        let mut bytes: Vec<u8> = (0..SIZE).map(|i| (i as u8).wrapping_mul(31) ^ seed).collect();
        let (data, word) = (CRC_DATA as usize, CRC_WORD as usize);
        bytes[word..word + 4].fill(0);
        let crc = ffx_menu::tk::crc(&bytes[data..data + CRC_LEN.cast_unsigned() as usize]);
        bytes[0x1a..0x1c].copy_from_slice(&crc.to_le_bytes());
        bytes[word..word + 4].copy_from_slice(&u32::from(crc).to_le_bytes());
        bytes
    }

    fn folder(name: &str) -> PathBuf {
        let dir = std::env::temp_dir().join(format!("ffxu-guard-{name}-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn a_good_save_is_its_size_and_its_crc() {
        let good = save(1);
        assert!(is_good(&good));
        let mut flipped = good.clone();
        flipped[0x200] ^= 1;
        assert!(!is_good(&flipped));
        assert!(!is_good(&good[..0x68ff]));
        assert!(!is_good(&[]));
        assert!(!is_good(&vec![0; SIZE as usize + 1]));
    }

    #[test]
    fn the_backup_is_the_last_good_copy_and_comes_back() {
        let dir = folder("backup");
        let slot = dir.join("ffx_000");
        let backup = dir.join("ffx_000.bak");
        // nothing to keep yet; a backup left under a new slot's number goes
        std::fs::write(&backup, save(9)).unwrap();
        assert_eq!(keep_backup(&slot), Ok(false));
        assert!(!backup.exists());
        assert!(restore(&slot).is_err());
        std::fs::write(&slot, save(1)).unwrap();
        assert_eq!(keep_backup(&slot), Ok(true));
        assert_eq!(std::fs::read(&backup).unwrap(), save(1));
        // the writer's open empties the slot: the backup stays, and a later
        // writer finding the slot empty, short or corrupt does not replace it
        for broken in [Vec::new(), save(2)[..100].to_vec(), {
            let mut b = save(2);
            b[0x300] ^= 0x40;
            b
        }] {
            std::fs::write(&slot, &broken).unwrap();
            assert_eq!(keep_backup(&slot), Ok(false));
            assert_eq!(std::fs::read(&backup).unwrap(), save(1));
        }
        std::fs::write(&slot, []).unwrap();
        assert!(!has_save_size(&slot));
        restore(&slot).unwrap();
        assert_eq!(std::fs::read(&slot).unwrap(), save(1));
        assert_eq!(std::fs::read(&backup).unwrap(), save(1));
        // the next good save replaces the backup
        std::fs::write(&slot, save(3)).unwrap();
        assert_eq!(keep_backup(&slot), Ok(true));
        assert_eq!(std::fs::read(&backup).unwrap(), save(3));
        let names: Vec<_> = std::fs::read_dir(&dir)
            .unwrap()
            .map(|e| e.unwrap().file_name().into_string().unwrap())
            .collect();
        assert_eq!(names.len(), 2, "temporary files left: {names:?}");
        std::fs::remove_dir_all(dir).unwrap();
    }

    #[cfg(unix)]
    #[test]
    fn links_are_never_followed() {
        let dir = folder("links");
        let outside = dir.join("outside");
        std::fs::write(&outside, save(4)).unwrap();
        let slot = dir.join("ffx_001");
        std::os::unix::fs::symlink(&outside, &slot).unwrap();
        assert_eq!(keep_backup(&slot), Ok(false));
        assert!(!dir.join("ffx_001.bak").exists());
        std::fs::remove_file(&slot).unwrap();
        std::fs::write(&slot, []).unwrap();
        std::os::unix::fs::symlink(&outside, dir.join("ffx_001.bak")).unwrap();
        assert!(restore(&slot).is_err());
        assert_eq!(std::fs::read(&slot).unwrap(), Vec::<u8>::new());
        std::fs::remove_dir_all(dir).unwrap();
    }

    #[cfg(unix)]
    #[test]
    fn a_link_left_at_the_temporary_name_is_never_written_through() {
        let dir = folder("temporary-link");
        let outside = dir.join("outside");
        std::fs::write(&outside, b"not a save").unwrap();
        let slot = dir.join("ffx_001");
        std::fs::write(&slot, save(5)).unwrap();
        std::os::unix::fs::symlink(&outside, dir.join("ffx_001.bak.tmp")).unwrap();
        assert_eq!(keep_backup(&slot), Ok(true));
        assert_eq!(std::fs::read(&outside).unwrap(), b"not a save", "the link's target is untouched");
        let backup = dir.join("ffx_001.bak");
        assert!(std::fs::symlink_metadata(&backup).unwrap().file_type().is_file(), "the backup is a file, not the link");
        assert_eq!(std::fs::read(&backup).unwrap(), save(5));
        assert!(std::fs::symlink_metadata(dir.join("ffx_001.bak.tmp")).is_err(), "no temporary name is left");
        std::fs::remove_dir_all(dir).unwrap();
    }

    #[test]
    fn events_are_taken_once_and_put_back_whole() {
        // (the only test that touches the queue)
        EVENTS.lock().unwrap().push(json!({"slot": 0, "kind": "saved"}));
        let text = take();
        assert_eq!(text, r#"[{"kind":"saved","slot":0}]"#);
        assert_eq!(take(), "[]");
        EVENTS.lock().unwrap().push(json!({"slot": 1, "kind": "kept"}));
        put_back(&text);
        assert_eq!(take(), r#"[{"kind":"saved","slot":0},{"kind":"kept","slot":1}]"#);
    }
}
