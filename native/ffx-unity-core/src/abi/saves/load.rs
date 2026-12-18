// Copyright (c) 2026 the ffx-rust contributors
// SPDX-License-Identifier: MIT OR Apache-2.0
//! Adapts the ffx-host harness load sequence for the production boundary.
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::{JUMP_REQUEST, SIZE, TITLE, call, eligibility, load_eligibility};

const OPENING: u32 = 0x15c;
const INIT_SCENE: u32 = 0x0088_e070;
const DEFAULT_FOLDER: u32 = 0x006f_0330;
const FOLDER: u32 = 0x00ce_6ee0;
const FOLDER_SET: u32 = 0x00ce_72e0;
const MANAGER: u32 = 0x00ce_81f4;
const CHECK_CRC: u32 = 0x0064_7d70;
/// `g_AtelCurrentCtrl`: the running event's ctrl work (0 before the first event).
pub(super) const SCRIPT_CONTEXT: u32 = 0x0132_6b28;
const CONTEXT: u32 = SCRIPT_CONTEXT;
pub(super) const CTRL_WORKS: u32 = 0x0132_5ba0;
const ANYWHERE_FOLDER: &str = "C:\\FFXDocuments\\";

static CLASSIC: OnceLock<PathBuf> = OnceLock::new();
static ANYWHERE: AtomicBool = AtomicBool::new(false);
static CLASSIC_FOLDER: Mutex<Option<Vec<u8>>> = Mutex::new(None);

pub(super) fn active() -> bool {
    ANYWHERE.load(Ordering::Acquire)
}

pub(crate) fn register(table: &mut Table, classic: &Path) {
    let _ = CLASSIC.set(classic.to_owned());
    assert!(table.chain(INIT_SCENE, Link::Rust(enter_scene)));
}

fn enter_scene(exec: &mut Exec, args: &Args, next: Next) -> Ret {
    // The stock title load and New Game both start in the classic book.
    // A direct Anywhere load from the title switches again before its map.
    if args.arg(Conv::Cdecl, 0) == TITLE && active() {
        restore_classic(exec);
    }
    next.call(exec, args)
}

fn private_anywhere(classic: &Path) -> Result<PathBuf, String> {
    // ffxu_start also supports custom documents paths; do not assume an
    // arbitrary sibling belongs to callers that didn't use our layout.
    if classic.file_name().and_then(|n| n.to_str()) != Some("documents") {
        return Err("Anywhere requires a private data folder with a documents subfolder.".into());
    }
    let dir = classic.with_file_name("anywhere");
    match std::fs::symlink_metadata(&dir) {
        Ok(m) if m.file_type().is_dir() => (),
        Ok(_) => return Err("Anywhere book is not a private directory.".into()),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => {
            std::fs::create_dir(&dir).map_err(|e| format!("Anywhere book: {e}"))?;
        }
        Err(e) => return Err(format!("Anywhere book: {e}")),
    }
    if dir.canonicalize().map_err(|e| e.to_string())? != dir {
        return Err("Anywhere book must not redirect outside the private data folder.".into());
    }
    // The game opens stock files by path (not exclusive/no-follow), including
    // on autosave. Refuse explicit file aliases before handing it the book.
    for entry in std::fs::read_dir(&dir).map_err(|e| e.to_string())? {
        let entry = entry.map_err(|e| e.to_string())?;
        let name = entry.file_name().to_string_lossy().to_ascii_lowercase();
        if name.starts_with("ffx_") {
            let meta = std::fs::symlink_metadata(entry.path()).map_err(|e| e.to_string())?;
            if !meta.file_type().is_file() {
                return Err("Anywhere contains an unsafe stock save path.".into());
            }
            #[cfg(unix)]
            {
                use std::os::unix::fs::MetadataExt;
                if meta.nlink() != 1 {
                    return Err("Anywhere contains a hard-linked stock save.".into());
                }
            }
        }
    }
    Ok(dir)
}

pub(super) fn validate_bytes(bytes: &[u8]) -> Result<(), String> {
    if bytes.len() != SIZE as usize {
        return Err("Expected a PC save.".into());
    }
    if [0, TITLE as u16, OPENING as u16].contains(&u16::from_le_bytes([bytes[0xfa], bytes[0xfb]])) {
        return Err("This save does not return to a playable map.".into());
    }
    let stored = u16::from_le_bytes([bytes[0x1a], bytes[0x1b]]);
    let word_at = ffx_system::save::CRC_WORD as usize;
    let data_at = ffx_system::save::CRC_DATA as usize;
    let data_len = ffx_system::save::CRC_LEN as usize;
    let word = u32::from_le_bytes([
        bytes[word_at],
        bytes[word_at + 1],
        bytes[word_at + 2],
        bytes[word_at + 3],
    ]);
    if u32::from(stored) != word {
        return Err("Save CRC does not match.".into());
    }
    let mut copy = bytes[data_at..data_at + data_len].to_vec();
    let rel = word_at - data_at;
    copy[rel..rel + 4].fill(0);
    if ffx_menu::tk::crc(&copy) != stored {
        return Err("Save CRC does not match.".into());
    }
    Ok(())
}

pub(super) fn validate_load(bytes: &[u8], elsewhere: bool) -> Result<PathBuf, String> {
    validate_bytes(bytes)?;
    prepare_target(elsewhere)
}

pub(super) fn prepare_target(elsewhere: bool) -> Result<PathBuf, String> {
    let classic = CLASSIC
        .get()
        .ok_or("No private classic book is configured.")?;
    if elsewhere {
        private_anywhere(classic)
    } else {
        Ok(classic.clone())
    }
}

fn restore_classic(exec: &mut Exec) {
    if let Some(classic) = CLASSIC.get() {
        exec.files().documents = Some(classic.clone());
        if let Some(folder) = CLASSIC_FOLDER
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .take()
        {
            exec.mem().write_bytes(FOLDER, &folder);
        }
        ANYWHERE.store(false, Ordering::Release);
    }
}

fn set_anywhere(exec: &mut Exec, directory: PathBuf) {
    if !active() {
        let mut folder = vec![0; (FOLDER_SET - FOLDER) as usize];
        exec.mem().read_bytes(FOLDER, &mut folder);
        *CLASSIC_FOLDER
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner) = Some(folder);
    }
    exec.files().documents = Some(directory);
    let mut mem = exec.mem();
    for (i, c) in (0u32..).zip(ANYWHERE_FOLDER.encode_utf16().chain([0])) {
        mem.write(FOLDER + i * 2, c);
    }
    mem.write(FOLDER_SET, 1u32);
    ANYWHERE.store(true, Ordering::Release);
}

fn native(exec: &mut Exec, address: u32, args: &[i32]) -> Result<u32, String> {
    let stack = exec.alloc(0x80);
    if stack == 0 {
        return Err("Cannot allocate a script argument stack.".into());
    }
    let mut mem = exec.mem();
    mem.write_bytes(stack, &[0; 0x80]);
    mem.write(stack, args.len() as u32);
    for (i, &arg) in (0u32..).zip(args) {
        mem.write(stack + 4 + 4 * i, arg);
        mem.write(stack + 0x54 + i, 1u8);
    }
    let result = call(exec, address, &[0, 0, stack]);
    exec.release(stack);
    result
}

pub(super) fn load(
    exec: &mut Exec,
    bytes: &[u8],
    elsewhere: bool,
    directory: PathBuf,
) -> Result<String, String> {
    // The game's own state, never what `g_SaveData` holds: a title reached
    // again after play keeps that game's maps there (the owner's "Load
    // requires the title screen", shown on the title, 2026-12-04).
    let field = eligibility(exec)?;
    let place = load_eligibility(exec, field);
    match place {
        1 | 7 => (),
        3 => return Err("Not in battle: leave the battle first.".into()),
        5 => return Err("Not while the map is changing.".into()),
        6 => return Err("The title screen is not ready yet.".into()),
        8 => return Err("Close the save screen first.".into()),
        9 => return Err("Not during name entry.".into()),
        10 => return Err("Not during a blitzball match.".into()),
        11 => return Err("Not during game over.".into()),
        _ => return Err("The game has not started yet.".into()),
    }
    if [0, TITLE as u16, OPENING as u16].contains(&u16::from_le_bytes([bytes[0xfa], bytes[0xfb]])) {
        return Err("This save does not return to a playable map.".into());
    }
    let mem = exec.mem();
    let manager = mem.read::<u32>(MANAGER);
    if manager == 0 || !exec.arena().is_mapped(manager, 0x358) {
        return Err("The save manager is not ready.".into());
    }
    let buffer = mem.read::<u32>(manager + 0x350);
    if mem.read::<u32>(manager + 0x354) != SIZE
        || buffer == 0
        || !exec.arena().is_mapped(buffer, SIZE as usize)
    {
        return Err("No PC save buffer is ready.".into());
    }
    let mut prior = vec![0; SIZE as usize];
    mem.read_bytes(buffer, &mut prior);
    exec.mem().write_bytes(buffer, bytes);
    let valid = call(exec, CHECK_CRC, &[]);
    if !matches!(valid, Ok(1)) {
        exec.mem().write_bytes(buffer, &prior);
        valid?;
        return Err("Save CRC does not match.".into());
    }
    if !active() {
        call(exec, DEFAULT_FOLDER, &[])?;
        if exec.mem().read::<u32>(FOLDER_SET) == 0 {
            exec.mem().write_bytes(buffer, &prior);
            return Err("The game's private save folder is not ready.".into());
        }
    }
    // Finish the stock load and prepare the map jump. No map update can
    // run until this boundary job ends, so the book follows the loaded state.
    let mut mem = exec.mem();
    mem.write(manager + 0xc, u32::MAX);
    mem.write(manager + 8, 3u32);
    call(exec, 0x0064_8540, &[3])?; // SaveDataSaveLoadSucceed
    call(exec, 0x0064_8620, &[0])?; // SaveDataSetDialogState
    if call(exec, 0x0064_8020, &[])? == u32::MAX {
        call(exec, 0x0064_7e40, &[])?;
    }
    call(exec, 0x0064_8530, &[])?; // SaveDataResetToIdle
    call(exec, 0x0086_38b0, &[])?; // AtelClearForcePlaceId
    call(exec, 0x008b_4ec0, &[])?; // TkMenuJumpToLoadedScene
    call(exec, 0x0064_86e0, &[0])?; // SaveDataSetScreenState
    let old = exec.mem().read::<u32>(CONTEXT);
    let flags = exec.mem().read::<u8>(CTRL_WORKS);
    let jump = (|| {
        exec.mem().write(CONTEXT, CTRL_WORKS);
        call(exec, 0x0086_f3d0, &[1])?;
        call(exec, 0x0087_3e40, &[2])?;
        native(exec, 0x0085_e290, &[60])?;
        native(exec, 0x00a7_7da0, &[1])?;
        native(exec, 0x0085_a570, &[])?;
        native(exec, 0x0085_96b0, &[0])?;
        native(exec, 0x0085_9590, &[0])?;
        exec.mem().write(CTRL_WORKS, flags | 0x80);
        native(exec, 0x0085_8460, &[-1, 0])
    })();
    exec.mem().write(CONTEXT, old);
    if jump.is_err() || exec.mem().read::<u32>(JUMP_REQUEST) == 0 {
        exec.mem().write(CTRL_WORKS, flags);
        jump?;
        return Err("The game did not queue the saved map.".into());
    }
    if elsewhere {
        set_anywhere(exec, directory);
    } else if active() {
        restore_classic(exec);
    }
    Ok(if elsewhere {
        "Loaded Anywhere save at the map entrance."
    } else {
        "Loaded Classic save."
    }
    .into())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn valid_pack(map: u16) -> Vec<u8> {
        let mut bytes = vec![0u8; SIZE as usize];
        bytes[0xfa..0xfc].copy_from_slice(&map.to_le_bytes());
        let data_at = ffx_system::save::CRC_DATA as usize;
        let data_len = ffx_system::save::CRC_LEN as usize;
        let word_at = ffx_system::save::CRC_WORD as usize;
        let crc = ffx_menu::tk::crc(&bytes[data_at..data_at + data_len]);
        bytes[0x1a..0x1c].copy_from_slice(&crc.to_le_bytes());
        bytes[word_at..word_at + 4].copy_from_slice(&u32::from(crc).to_le_bytes());
        bytes
    }

    #[test]
    fn validate_bytes_checks_size_playable_map_and_crc() {
        let ok = valid_pack(70);
        assert!(validate_bytes(&ok).is_ok());
        assert!(validate_bytes(&ok[..100]).is_err(), "short save");
        for bad_map in [0u16, TITLE as u16, OPENING as u16] {
            let err = validate_bytes(&valid_pack(bad_map)).unwrap_err();
            assert!(err.contains("playable map"), "map {bad_map}: {err}");
        }
        let mut flipped = ok.clone();
        flipped[0x100] ^= 1;
        assert!(validate_bytes(&flipped).unwrap_err().contains("CRC"));
        let mut bad_word = ok;
        bad_word[ffx_system::save::CRC_WORD as usize] ^= 1;
        assert!(validate_bytes(&bad_word).unwrap_err().contains("CRC"));
    }
}
