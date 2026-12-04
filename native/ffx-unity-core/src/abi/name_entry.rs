// SPDX-License-Identifier: MIT OR Apache-2.0
// Name-entry bridge: reads MenuNameEntry's active state, allowed key tables
// and length rules, and commits the chosen name through MenuNameEntry_Commit.
//
// Header block: native/include/ffx_unity_name_entry.h.

use std::collections::{HashMap, HashSet};
use std::ffi::c_char;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};

use ffx_bridge::Mem;
use ffx_host::exec::Exec;
use serde_json::json;

use super::{Buf, string, with_game, write_error};
use crate::classic::classic;
use crate::game::Game;

/// `g_TkMenuMainMask`: bit `0x4000` is slot `0xe` (name entry).
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const NAME_ENTRY_MASK: u32 = 0x4000;

/// Active `MenuNameEntry` window pointer (`TkMenuOpenNameEntryWindow`).
const NAME_ENTRY_WINDOW: u32 = 0x0186_a278;
/// Window state field (`+0x28`): `4` = waiting for input, `5` = commit.
const WINDOW_STATE_OFF: u32 = 0x28;
const WINDOW_STATE_INPUT: u32 = 4;
const WINDOW_STATE_COMMIT: u32 = 5;

/// `g_TkMenuItemTarget`: `0..=0x11` character/aeon, `< 0` airship password.
const MENU_ITEM_TARGET: u32 = 0x0186_a258;
/// Prompt / help text pointer (`MENU_NAME_ENTRY_HELP`).
const MENU_NAME_ENTRY_HELP: u32 = 0x0186_a274;
/// `g_TkMenuItemKeyUse`: 32 entries of 4 bytes, 0-terminated.
const ITEM_KEYS: u32 = 0x0186_a280;
const ITEM_KEYS_SLOTS: usize = 32;
/// Maximum usable key slots (leave the final slot 0-terminated).
const MAX_KEYS: usize = ITEM_KEYS_SLOTS - 1;
/// Save character name slot holds 18 bytes before `+0x12` (lang) and `+0x13`
/// (default-match), leaving 17 bytes before the terminating `0`.
const MAX_CHAR_NAME_BYTES: usize = 17;
/// Save password buffer (`+0xec`) fits up to 31 bytes + NUL.
const MAX_PASSWORD_BYTES: usize = 31;

/// Game functions called at frame boundaries.
const TO_GET_FFX_LANG_JMP: u32 = 0x008a_c2f0;
const MS_GET_SAVE_CONFIG_ENGLISH: u32 = 0x0078_51d0;
const MENU_ITEM_CELL_TABLE: u32 = 0x008c_4f80;
const TO_MENU_GET_NAME_MES: u32 = 0x008b_edd0;
const PASSWORD_GET_TOTAL_INDEX: u32 = 0x0079_02d0;
const PASSWORD_TEXT_GET_ENTRY: u32 = 0x0079_02a0;
const TK_MENU_PLAY_SOUND: u32 = 0x0088_6e80;
const SOUND_CONFIRM: u32 = 0x8000_0001;

/// Default-name and key-grid ROM tables (from `ffx-menu/src/tk.rs`).
const DEFAULT_TABLE_JP: u32 = 0x00c5_a0d8;
const DEFAULT_TABLE_OTHER: u32 = 0x00c5_a120;
const KEY_TABLE_JP_PAGES: u32 = 0x00c5_a2f0;
const KEY_TABLE_EN: u32 = 0x00c5_a2c8;
const KEY_TABLE_EU: u32 = 0x00c5_a288;
const KEY_TABLE_CJK: u32 = 0x00c5_a260;

/// Maximum game-encoded bytes read from a single ROM/prompt string.
const MAX_RAW_TEXT: usize = 256;
/// Safety cap on row count read from a key table.
const MAX_KEY_ROWS: usize = 64;

/// Lock-free active session sequence (0 when no name-entry window is in input state 4).
static ACTIVE_SEQ: AtomicU32 = AtomicU32::new(0);
/// Lock-free flag set whenever `STATE` holds either `active` or `submitted` state,
/// so `observe` stays completely lock-free on the closed fast path.
static HAS_STATE: AtomicBool = AtomicBool::new(false);
static STATE: Mutex<State> = Mutex::new(State::new());

/// One 4-byte `g_TkMenuItemKeyUse` token entry (bytes followed by trailing 0s).
type KeyEntry = [u8; 4];

#[derive(Debug, Clone)]
struct KeyPage {
    label: String,
    chars: Vec<String>,
}

#[derive(Debug, Clone)]
struct Session {
    seq: u32,
    window: u32,
    target: i32,
    max_chars: usize,
    max_bytes: usize,
    language: String,
    default_name: String,
    default_tokens: Vec<KeyEntry>,
    /// Allowed single glyphs -> exact game-code bytes.
    allowed: HashMap<String, Vec<u8>>,
    /// Pre-serialized JSON payload for `ffxu_name_entry_info`.
    info_json: String,
}

#[derive(Debug)]
struct State {
    next_seq: u32,
    active: Option<Session>,
    /// `(window, target)` that has already had a submit queued and is waiting
    /// for the game thread to advance past state 4.
    submitted: Option<(u32, i32)>,
}

impl State {
    const fn new() -> Self {
        Self {
            next_seq: 1,
            active: None,
            submitted: None,
        }
    }

    fn clear_active(&mut self) {
        self.active = None;
        self.submitted = None;
        ACTIVE_SEQ.store(0, Ordering::Release);
        HAS_STATE.store(false, Ordering::Release);
    }

    fn alloc_seq(&mut self) -> u32 {
        let seq = self.next_seq;
        self.next_seq = self.next_seq.wrapping_add(1);
        if self.next_seq == 0 {
            self.next_seq = 1;
        }
        seq
    }
}

fn lock() -> std::sync::MutexGuard<'static, State> {
    STATE
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

fn lang_code(lang: u32) -> &'static str {
    match lang {
        0 => "jp",
        2 => "fr",
        3 => "sp",
        4 => "de",
        5 => "it",
        9 => "kr",
        10 | 11 => "ch",
        _ => "us",
    }
}

/// Tokenizes raw FFX game-code bytes into 4-byte `g_TkMenuItemKeyUse` entries,
/// matching `Menu_ParseItemKeys` (`0x008c5280`).
pub(crate) fn tokenize_game_bytes(bytes: &[u8]) -> Vec<KeyEntry> {
    let mut out = Vec::new();
    let mut i = 0;
    while i < bytes.len() && out.len() < MAX_KEYS {
        let b = bytes[i];
        if b == 0 {
            break;
        }
        i += 1;
        if b == 4 {
            let k = bytes.get(i).copied().unwrap_or(0);
            i += usize::from(i < bytes.len());
            if k.wrapping_sub(6) <= 0x29 {
                let a = bytes.get(i).copied().unwrap_or(0);
                i += usize::from(i < bytes.len());
                out.push([b, k, a, 0]);
            } else {
                out.push([b, k, 0, 0]);
            }
        } else if b.wrapping_sub(6) <= 0x29 {
            let a = bytes.get(i).copied().unwrap_or(0);
            i += usize::from(i < bytes.len());
            out.push([b, a, 0, 0]);
        } else {
            out.push([b, 0, 0, 0]);
        }
    }
    out
}

/// Converts a single game-code token (1..=3 bytes) into its 4-byte `ITEM_KEYS`
/// entry, matching `MenuItem_TypeKey` (`0x008c4c90`).
fn token_to_entry(bytes: &[u8]) -> Option<KeyEntry> {
    match bytes {
        [b] if *b != 0 => Some([*b, 0, 0, 0]),
        [b, a] if *b != 0 => Some([*b, *a, 0, 0]),
        [b, k, a] if *b != 0 => Some([*b, *k, *a, 0]),
        _ => None,
    }
}

/// Encoded byte length `MenuNameEntry_Commit` writes for a single `ITEM_KEYS` entry.
pub(crate) fn entry_byte_len(entry: KeyEntry) -> usize {
    let code = entry[0];
    if code == 0 {
        0
    } else if code.wrapping_sub(6) <= 0x29 {
        2
    } else if code == 4 {
        if entry[1].wrapping_sub(6) <= 0x29 { 3 } else { 2 }
    } else {
        1
    }
}

/// Reconstructs raw game-code bytes from a slice of `ITEM_KEYS` entries.
pub(crate) fn flatten_entries(entries: &[KeyEntry]) -> Vec<u8> {
    let mut out = Vec::new();
    for &e in entries {
        let n = entry_byte_len(e);
        if n == 0 {
            break;
        }
        out.extend_from_slice(&e[..n]);
    }
    out
}

/// Reads NUL-terminated game bytes from guest memory safely.
fn read_raw_text(exec: &Exec, addr: u32) -> Vec<u8> {
    if addr == 0 {
        return Vec::new();
    }
    let arena = exec.arena();
    let mem = exec.mem();
    let mut out = Vec::new();
    for i in 0..MAX_RAW_TEXT {
        let p = addr.wrapping_add(i as u32);
        if !arena.is_mapped(p, 1) {
            break;
        }
        let b: u8 = mem.read(p);
        if b == 0 {
            break;
        }
        out.push(b);
    }
    out
}

/// Reads current `g_TkMenuItemKeyUse` entries from guest memory.
fn read_item_keys(exec: &Exec) -> Vec<KeyEntry> {
    let mem = exec.mem();
    let base = mem.rebase(ITEM_KEYS);
    let mut out = Vec::new();
    for i in 0..MAX_KEYS {
        let entry: KeyEntry = mem.read(base.wrapping_add((i * 4) as u32));
        if entry[0] == 0 {
            break;
        }
        out.push(entry);
    }
    out
}

fn decode_text(lang: &str, bytes: &[u8]) -> String {
    if bytes.is_empty() {
        return String::new();
    }
    classic()
        .decode_display(lang, bytes)
        .or_else(|| classic().decode(lang, bytes))
        .unwrap_or_default()
}

/// Adds common ASCII punctuation and fullwidth-to-ASCII aliases when the exact
/// ASCII key isn't already present but its typographic/fullwidth counterpart is
/// in the game's allowed table (e.g. Japanese's fullwidth `Ａ..Ｚ`, `ａ..ｚ`, `０..９`).
fn add_keyboard_aliases(allowed: &mut HashMap<String, Vec<u8>>) {
    const PAIRS: &[(&str, &[&str])] = &[
        (" ", &["\u{3000}"]),
        ("'", &["\u{2019}", "\u{2018}", "\u{FF07}"]),
        ("\"", &["\u{201C}", "\u{201D}", "\u{FF02}"]),
        ("-", &["\u{2212}", "\u{2013}", "\u{2014}", "\u{FF0D}"]),
        ("~", &["\u{301C}", "\u{FF5E}"]),
        ("!", &["\u{FF01}"]),
        ("?", &["\u{FF1F}"]),
    ];
    for &(ascii, counterparts) in PAIRS {
        if allowed.contains_key(ascii) {
            continue;
        }
        for &alt in counterparts {
            if let Some(bytes) = allowed.get(alt).cloned() {
                allowed.insert(ascii.to_string(), bytes);
                break;
            }
        }
    }
    for code in b'!'..=b'~' {
        let ascii = (code as char).to_string();
        if allowed.contains_key(&ascii) {
            continue;
        }
        if let Some(fw) = char::from_u32(u32::from(code) + 0xFEE0) {
            let mut buf = [0u8; 4];
            if let Some(bytes) = allowed.get(fw.encode_utf8(&mut buf)).cloned() {
                allowed.insert(ascii, bytes);
            }
        }
    }
}

/// Encodes and validates a submitted UTF-8 string against a session's rules.
/// For a character target, a blank name or the decoded default name itself
/// gives the default's exact tokens (so a default whose decoded text does not
/// round-trip glyph by glyph still commits, and `MenuItem_KeysMatch` sets `+0x13`).
fn validate_and_encode(
    input: &str,
    target: i32,
    max_chars: usize,
    max_bytes: usize,
    default_name: &str,
    default_tokens: &[KeyEntry],
    allowed: &HashMap<String, Vec<u8>>,
) -> Result<Vec<KeyEntry>, String> {
    if target >= 0 && !default_tokens.is_empty() && !default_name.is_empty() && input == default_name {
        return Ok(default_tokens.to_vec());
    }
    if input.is_empty() || (target >= 0 && input.trim().is_empty()) {
        if target >= 0 {
            if default_tokens.is_empty() {
                return Err("name cannot be empty".into());
            }
            return Ok(default_tokens.to_vec());
        }
        // Password screens allow an empty submission (matches state 4 finish).
        return Ok(Vec::new());
    }

    let mut entries = Vec::new();
    let mut total_bytes = 0usize;
    let mut buf = [0u8; 4];
    for ch in input.chars() {
        if ch == '\n' || ch == '\r' || ch == '\t' || ch.is_control() {
            return Err("control characters are not allowed".into());
        }
        let key = ch.encode_utf8(&mut buf);
        let Some(raw) = allowed.get(key) else {
            return Err(format!("character '{ch}' is not allowed"));
        };
        let Some(entry) = token_to_entry(raw) else {
            return Err(format!("character '{ch}' cannot be encoded"));
        };
        entries.push(entry);
        if entries.len() > max_chars {
            return Err(format!("name is too long (maximum {max_chars} characters)"));
        }
        total_bytes += entry_byte_len(entry);
        if total_bytes > max_bytes {
            return Err(format!("name is too long (maximum {max_chars} characters)"));
        }
    }
    Ok(entries)
}

/// Reads one `u16`-id-terminated key table into ordered display characters and
/// inserts each glyph -> exact game bytes into `allowed`.
fn read_key_table(
    exec: &mut Exec,
    table_addr: u32,
    lang: &str,
    allowed: &mut HashMap<String, Vec<u8>>,
) -> Vec<String> {
    let mut chars = Vec::new();
    let mut seen = HashSet::new();
    let mut cursor = table_addr;
    for _ in 0..MAX_KEY_ROWS {
        if !exec.arena().is_mapped(cursor, 2) {
            break;
        }
        let id: u16 = exec.mem().read(cursor);
        cursor = cursor.wrapping_add(2);
        if id == 0 {
            break;
        }
        let Ok(text_ptr) = exec.call_cdecl(TO_MENU_GET_NAME_MES, &[u32::from(id)]) else {
            break;
        };
        let raw = read_raw_text(exec, text_ptr);
        add_row_glyphs(lang, &raw, allowed, &mut chars, &mut seen);
    }
    chars
}

/// Registers each glyph of one key row (game-code bytes) as its own key, as
/// `MenuItem_TypeKey` types one token per column of a row.
fn add_row_glyphs(
    lang: &str,
    raw: &[u8],
    allowed: &mut HashMap<String, Vec<u8>>,
    chars: &mut Vec<String>,
    seen: &mut HashSet<String>,
) {
    for entry in tokenize_game_bytes(raw) {
        let n = entry_byte_len(entry);
        if n == 0 {
            continue;
        }
        let slice = &entry[..n];
        let display = decode_text(lang, slice);
        if display.is_empty() {
            continue;
        }
        allowed
            .entry(display.clone())
            .or_insert_with(|| slice.to_vec());
        // Also register the lossless charset glyph if it differs (e.g. quotes).
        if let Some(lossless) = classic().decode(lang, slice)
            && !lossless.is_empty()
            && !lossless.starts_with('{')
        {
            allowed.entry(lossless).or_insert_with(|| slice.to_vec());
        }
        if seen.insert(display.clone()) {
            chars.push(display);
        }
    }
}

/// Builds a `Session` on the game thread when name entry enters input state 4.
fn build_session(exec: &mut Exec, seq: u32, window: u32, target: i32) -> Result<Session, String> {
    let lang_id = exec
        .call_cdecl(TO_GET_FFX_LANG_JMP, &[])
        .map_err(|e| e.to_string())?;
    let english = if lang_id == 0 {
        exec.call_cdecl(MS_GET_SAVE_CONFIG_ENGLISH, &[])
            .map_err(|e| e.to_string())?
            != 0
    } else {
        false
    };
    let cell_table = exec
        .call_cdecl(MENU_ITEM_CELL_TABLE, &[])
        .map_err(|e| e.to_string())?;
    let max_chars = if cell_table != 0 && exec.arena().is_mapped(cell_table.wrapping_add(2), 2) {
        usize::from(exec.mem().read::<u16>(cell_table.wrapping_add(2))).clamp(1, MAX_KEYS)
    } else {
        8
    };
    let max_bytes = if target >= 0 {
        MAX_CHAR_NAME_BYTES
    } else {
        MAX_PASSWORD_BYTES
    };
    let lang = lang_code(lang_id);

    let prompt_ptr = {
        let mem = exec.mem();
        mem.read::<u32>(mem.rebase(MENU_NAME_ENTRY_HELP))
    };
    let prompt_raw = read_raw_text(exec, prompt_ptr);
    let prompt = decode_text(lang, &prompt_raw).trim().to_string();

    let default_raw = if target >= 0 {
        let table = exec
            .mem()
            .rebase(if lang_id == 0 { DEFAULT_TABLE_JP } else { DEFAULT_TABLE_OTHER });
        let id_addr = table.wrapping_add(target.cast_unsigned().wrapping_mul(4));
        if exec.arena().is_mapped(id_addr, 2) {
            let id: u16 = exec.mem().read(id_addr);
            exec.call_cdecl(TO_MENU_GET_NAME_MES, &[u32::from(id)])
                .map(|p| read_raw_text(exec, p))
                .unwrap_or_default()
        } else {
            Vec::new()
        }
    } else {
        Vec::new()
    };
    let default_tokens = tokenize_game_bytes(&default_raw);
    let default_name = decode_text(lang, &default_raw);

    let current_entries = read_item_keys(exec);
    let current_raw = flatten_entries(&current_entries);
    let current_name = decode_text(lang, &current_raw);

    let mut allowed: HashMap<String, Vec<u8>> = HashMap::new();
    let mut pages = Vec::new();
    let cjk_password = matches!(lang_id, 9..=11) && target < 0;

    if lang_id == 0 && !english {
        let base = exec.mem().rebase(KEY_TABLE_JP_PAGES);
        let labels = ["カナ", "かな", "ABC"];
        for (page_idx, label) in labels.iter().enumerate() {
            let ptr_addr = base.wrapping_add((page_idx * 4) as u32);
            if exec.arena().is_mapped(ptr_addr, 4) {
                let table: u32 = exec.mem().read(ptr_addr);
                if table != 0 {
                    let chars = read_key_table(exec, table, lang, &mut allowed);
                    if !chars.is_empty() {
                        pages.push(KeyPage {
                            label: (*label).into(),
                            chars,
                        });
                    }
                }
            }
        }
    } else if cjk_password {
        let total = exec
            .call_cdecl(PASSWORD_GET_TOTAL_INDEX, &[])
            .unwrap_or(0)
            .min(MAX_KEY_ROWS as u32);
        let mut chars = Vec::new();
        let mut seen = HashSet::new();
        // Each password entry is a key row: `MenuItem_TypeKey` types the
        // token at the cursor's column (`cell % 5`) of `PasswordText_GetEntry(cell / 5)`,
        // one glyph per key, exactly like the other languages' rows.
        for i in 0..total {
            if let Ok(ptr) = exec.call_cdecl(PASSWORD_TEXT_GET_ENTRY, &[i]) {
                let raw = read_raw_text(exec, ptr);
                add_row_glyphs(lang, &raw, &mut allowed, &mut chars, &mut seen);
            }
        }
        if !chars.is_empty() {
            pages.push(KeyPage {
                label: "List".into(),
                chars,
            });
        }
    } else {
        let table = if matches!(lang_id, 9..=11) {
            exec.mem().rebase(KEY_TABLE_CJK)
        } else if lang_id == 0 || lang_id == 1 {
            exec.mem().rebase(KEY_TABLE_EN)
        } else {
            exec.mem().rebase(KEY_TABLE_EU)
        };
        let chars = read_key_table(exec, table, lang, &mut allowed);
        if !chars.is_empty() {
            pages.push(KeyPage {
                label: "ABC".into(),
                chars,
            });
        }
    }

    // Ensure every glyph in the default or current name is accepted even if it
    // does not appear in the on-screen grid.
    for &entry in default_tokens.iter().chain(current_entries.iter()) {
        let n = entry_byte_len(entry);
        if n > 0 {
            let slice = &entry[..n];
            let display = decode_text(lang, slice);
            if !display.is_empty() {
                allowed.entry(display).or_insert_with(|| slice.to_vec());
            }
        }
    }

    add_keyboard_aliases(&mut allowed);

    let json_pages: Vec<_> = pages
        .iter()
        .map(|p| json!({ "label": p.label, "chars": p.chars }))
        .collect();
    let info_json = json!({
        "seq": seq,
        "target": target,
        "max_chars": max_chars,
        "max_bytes": max_bytes,
        "language": lang,
        "prompt": prompt,
        "default_name": default_name,
        "current_name": current_name,
        "pages": json_pages,
    })
    .to_string();

    Ok(Session {
        seq,
        window,
        target,
        max_chars,
        max_bytes,
        language: lang.into(),
        default_name,
        default_tokens,
        allowed,
        info_json,
    })
}

/// Resets process-global session state when a `Game` instance stops.
pub(crate) fn reset() {
    if HAS_STATE.load(Ordering::Acquire) || ACTIVE_SEQ.load(Ordering::Acquire) != 0 {
        lock().clear_active();
    }
}

/// Called from `run_frame_jobs` on the game thread at every frame boundary.
/// Fast path when closed is a single memory read (`MENU_MAIN_MASK`) + relaxed atomic check.
pub(crate) fn observe(exec: &mut Exec) {
    let (mask, window, state, target) = {
        let mem = exec.mem();
        let mask = mem.read::<u32>(mem.rebase(MENU_MAIN_MASK));
        if mask & NAME_ENTRY_MASK == 0 {
            if HAS_STATE.load(Ordering::Relaxed) || ACTIVE_SEQ.load(Ordering::Relaxed) != 0 {
                lock().clear_active();
            }
            return;
        }
        let window = mem.read::<u32>(mem.rebase(NAME_ENTRY_WINDOW));
        if window == 0 || !exec.arena().is_mapped(window, 0x68) {
            if HAS_STATE.load(Ordering::Relaxed) || ACTIVE_SEQ.load(Ordering::Relaxed) != 0 {
                lock().clear_active();
            }
            return;
        }
        let state = mem.read::<u32>(window.wrapping_add(WINDOW_STATE_OFF));
        let target = mem.read::<i32>(mem.rebase(MENU_ITEM_TARGET));
        (mask, window, state, target)
    };
    let _ = mask;
    if state != WINDOW_STATE_INPUT {
        if HAS_STATE.load(Ordering::Relaxed) || ACTIVE_SEQ.load(Ordering::Relaxed) != 0 {
            lock().clear_active();
        }
        return;
    }

    {
        let s = lock();
        if s.submitted == Some((window, target)) {
            return;
        }
        if let Some(active) = &s.active
            && active.window == window
            && active.target == target
            && ACTIVE_SEQ.load(Ordering::Relaxed) == active.seq
        {
            return;
        }
    }

    let seq = lock().alloc_seq();
    match build_session(exec, seq, window, target) {
        Ok(session) => {
            eprintln!(
                "ffxu name-entry: open seq {} target {} max {} lang {} default {:?}",
                session.seq, session.target, session.max_chars, session.language, session.default_name
            );
            let mut s = lock();
            s.submitted = None;
            s.active = Some(session);
            HAS_STATE.store(true, Ordering::Release);
            ACTIVE_SEQ.store(seq, Ordering::Release);
        }
        Err(e) => {
            eprintln!("ffxu name-entry: failed to read session: {e}");
            lock().clear_active();
        }
    }
}

/// Game-thread boundary job that writes `entries` into `g_TkMenuItemKeyUse`
/// and transitions the name-entry window to state 5 (`MenuNameEntry_Commit`).
fn commit_on_game_thread(
    exec: &mut Exec,
    expected_window: u32,
    expected_target: i32,
    entries: &[KeyEntry],
) -> Result<String, String> {
    let mem = exec.mem();
    let mask = mem.read::<u32>(mem.rebase(MENU_MAIN_MASK));
    if mask & NAME_ENTRY_MASK == 0 {
        return Err("name entry closed before commit".into());
    }
    let window = mem.read::<u32>(mem.rebase(NAME_ENTRY_WINDOW));
    if window != expected_window || window == 0 || !exec.arena().is_mapped(window, 0x68) {
        return Err("name entry window changed before commit".into());
    }
    let state = mem.read::<u32>(window.wrapping_add(WINDOW_STATE_OFF));
    let target = mem.read::<i32>(mem.rebase(MENU_ITEM_TARGET));
    if state != WINDOW_STATE_INPUT || target != expected_target {
        return Err(format!(
            "name entry no longer waiting for input (state {state}, target {target})"
        ));
    }

    {
        let mut mem = exec.mem();
        let base = mem.rebase(ITEM_KEYS);
        let count = entries.len().min(MAX_KEYS);
        for (i, &entry) in entries.iter().take(count).enumerate() {
            mem.write(base.wrapping_add((i * 4) as u32), entry);
        }
        for i in count..ITEM_KEYS_SLOTS {
            mem.write(base.wrapping_add((i * 4) as u32), [0u8; 4]);
        }
        mem.write(window.wrapping_add(WINDOW_STATE_OFF), WINDOW_STATE_COMMIT);
    }

    let _ = exec.call_cdecl(TK_MENU_PLAY_SOUND, &[SOUND_CONFIRM]);
    let line = format!(
        "name entry committed target {expected_target} ({} keys)",
        entries.len()
    );
    eprintln!("ffxu name-entry: {line}");
    Ok(line)
}

/// The active session for a submit made for session `seq`: a submit for an
/// earlier naming (the Magus Sisters' next sister, a later screen) is refused.
fn session_for_submit(state: &State, seq: u32) -> Result<Session, &'static str> {
    match &state.active {
        None => Err("name entry is not active"),
        Some(a) if seq == 0 || a.seq != seq => Err("name entry session changed; submit again"),
        Some(a) => Ok(a.clone()),
    }
}

#[unsafe(no_mangle)]
pub extern "C" fn ffxu_name_entry_seq(_: *mut Game) -> u32 {
    ACTIVE_SEQ.load(Ordering::Acquire)
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_name_entry_info(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller passes a writable ffxu_buf or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            let json = {
                let s = lock();
                s.active.as_ref().map(|a| a.info_json.clone())
            };
            let Some(json) = json else {
                return 0;
            };
            g.held = json.into_bytes();
            *out = Buf::from_slice(&g.held);
            i32::from(!out.ptr.is_null())
        })
    }
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_name_entry_submit(
    g: *mut Game,
    seq: u32,
    name_utf8: *const c_char,
    err: *mut c_char,
    err_cap: u32,
) -> i32 {
    let text = match unsafe { string(name_utf8) } {
        Ok(s) => s,
        Err(e) => return unsafe { write_error(err, err_cap, e) },
    };
    unsafe {
        with_game(g, |g| {
            // One guard from the seq check to marking the session submitted, so
            // `observe` cannot open a new session in between that this submit
            // would then clear. (The game thread never holds the boundary lock
            // while taking this one, so enqueueing under it cannot deadlock.)
            let mut s = lock();
            let session = match session_for_submit(&s, seq) {
                Ok(s) => s,
                Err(msg) => return write_error(err, err_cap, msg),
            };
            let entries = match validate_and_encode(
                text,
                session.target,
                session.max_chars,
                session.max_bytes,
                &session.default_name,
                &session.default_tokens,
                &session.allowed,
            ) {
                Ok(e) => e,
                Err(msg) => return write_error(err, err_cap, &msg),
            };

            let window = session.window;
            let target = session.target;
            if !g.enqueue_boundary_job(move |exec| {
                commit_on_game_thread(exec, window, target, &entries)
            }) {
                let msg = g.last_error();
                return write_error(err, err_cap, &msg);
            }

            s.submitted = Some((window, target));
            s.active = None;
            HAS_STATE.store(true, Ordering::Release);
            ACTIVE_SEQ.store(0, Ordering::Release);
            1
        })
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn ascii_allowed() -> HashMap<String, Vec<u8>> {
        let mut map = HashMap::new();
        for (i, ch) in "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 !?'-"
            .chars()
            .enumerate()
        {
            map.insert(ch.to_string(), vec![0x50 + i as u8]);
        }
        map
    }

    #[test]
    fn tokenize_handles_1_2_and_3_byte_sequences() {
        // 1-byte (0x64), 2-byte (0x2c, 0x35), 2-byte bank 4 (0x04, 0x41),
        // 3-byte bank 4 + extended (0x04, 0x2c, 0x30), terminator 0x00.
        let raw = [0x64, 0x2c, 0x35, 0x04, 0x41, 0x04, 0x2c, 0x30, 0x00, 0x99];
        let entries = tokenize_game_bytes(&raw);
        assert_eq!(
            entries,
            vec![
                [0x64, 0, 0, 0],
                [0x2c, 0x35, 0, 0],
                [0x04, 0x41, 0, 0],
                [0x04, 0x2c, 0x30, 0],
            ]
        );
        assert_eq!(flatten_entries(&entries), &raw[..8]);
    }

    #[test]
    fn empty_or_blank_falls_back_to_default_for_characters_and_empty_for_password() {
        let allowed = ascii_allowed();
        let default = vec![[0x63, 0, 0, 0], [0x64, 0, 0, 0]];
        assert_eq!(
            validate_and_encode("", 0, 8, 17, "", &default, &allowed).unwrap(),
            default
        );
        assert_eq!(
            validate_and_encode("   ", 8, 8, 17, "", &default, &allowed).unwrap(),
            default
        );
        assert_eq!(
            validate_and_encode("", -1, 10, 31, "", &[], &allowed).unwrap(),
            Vec::<KeyEntry>::new()
        );
    }

    #[test]
    fn enforces_max_chars_max_bytes_and_allowed_characters() {
        let mut allowed = ascii_allowed();
        // Multi-byte glyph (3 bytes) to test byte cap separately from char cap.
        allowed.insert("★".into(), vec![0x04, 0x2c, 0x30]);
        let default = vec![[0x50, 0, 0, 0]];

        // Valid 8-char name.
        let ok = validate_and_encode("StarPlay", 0, 8, 17, "", &default, &allowed).unwrap();
        assert_eq!(ok.len(), 8);

        // 9 chars exceeds max_chars 8.
        let err = validate_and_encode("StarPlay1", 0, 8, 17, "", &default, &allowed).unwrap_err();
        assert!(err.contains("8"), "unexpected error: {err}");

        // 6 × 3-byte chars = 18 bytes > max_bytes 17 even though 6 <= max_chars 8.
        let err = validate_and_encode("★★★★★★", 0, 8, 17, "", &default, &allowed).unwrap_err();
        assert!(err.contains("too long"), "unexpected error: {err}");

        // Disallowed character rejected.
        let err = validate_and_encode("Tidus@", 0, 8, 17, "", &default, &allowed).unwrap_err();
        assert!(err.contains("@"), "unexpected error: {err}");

        // Control character rejected.
        let err = validate_and_encode("Ti\ndus", 0, 8, 17, "", &default, &allowed).unwrap_err();
        assert!(err.contains("control"), "unexpected error: {err}");
    }

    #[test]
    fn keyboard_aliases_map_typographic_counterparts() {
        let mut allowed = HashMap::new();
        allowed.insert("\u{3000}".into(), vec![0x3a]);
        allowed.insert("\u{2019}".into(), vec![0x4b]);
        allowed.insert("\u{FF22}".into(), vec![0x51]); // fullwidth 'B'
        allowed.insert("\u{FF4C}".into(), vec![0x6b]); // fullwidth 'l'
        add_keyboard_aliases(&mut allowed);
        assert_eq!(allowed.get(" ").map(Vec::as_slice), Some(&[0x3a][..]));
        assert_eq!(allowed.get("'").map(Vec::as_slice), Some(&[0x4b][..]));
        assert_eq!(allowed.get("B").map(Vec::as_slice), Some(&[0x51][..]));
        assert_eq!(allowed.get("l").map(Vec::as_slice), Some(&[0x6b][..]));
    }

    #[test]
    fn password_is_typed_glyph_by_glyph() {
        let allowed = ascii_allowed();
        let g = allowed["G"][0];
        let entries = validate_and_encode("GG", -1, 10, 31, "", &[], &allowed).unwrap();
        assert_eq!(entries, vec![[g, 0, 0, 0], [g, 0, 0, 0]]);
        // A password row's whole text is not one key.
        let mut rows = HashMap::new();
        rows.insert("GODHAND".to_string(), vec![0x50, 0x51, 0x52]);
        assert!(validate_and_encode("GODHAND", -1, 10, 31, "", &[], &rows).is_err());
    }

    #[test]
    fn default_text_commits_the_default_tokens() {
        // A default whose glyphs are not all in the grid (a 3-byte token).
        let default = vec![[0x04, 0x2c, 0x30, 0], [0x50, 0, 0, 0]];
        let allowed = ascii_allowed();
        assert_eq!(
            validate_and_encode("★A", 0, 8, 17, "★A", &default, &allowed).unwrap(),
            default
        );
        // The password has no default.
        assert!(validate_and_encode("★A", -1, 8, 31, "★A", &default, &allowed).is_err());
    }

    #[test]
    fn encoded_entries_never_exceed_the_key_table() {
        let allowed = ascii_allowed();
        let long = "A".repeat(64);
        assert!(validate_and_encode(&long, -1, MAX_KEYS, 255, "", &[], &allowed).is_err());
        let ok = validate_and_encode(&"A".repeat(MAX_KEYS), -1, MAX_KEYS, 255, "", &[], &allowed)
            .unwrap();
        assert_eq!(ok.len(), MAX_KEYS);
        assert!(ok.len() < ITEM_KEYS_SLOTS, "the last slot stays the terminator");
        // Tokenizing the game's own bytes stops at the same cap.
        assert_eq!(tokenize_game_bytes(&[0x50; 64]).len(), MAX_KEYS);
    }

    fn session(seq: u32) -> Session {
        Session {
            seq,
            window: 0x1000,
            target: 0,
            max_chars: 8,
            max_bytes: MAX_CHAR_NAME_BYTES,
            language: "us".into(),
            default_name: String::new(),
            default_tokens: Vec::new(),
            allowed: HashMap::new(),
            info_json: String::new(),
        }
    }

    #[test]
    fn a_submit_for_another_session_is_refused() {
        let mut state = State::new();
        assert!(session_for_submit(&state, 1).is_err());
        state.active = Some(session(2));
        assert!(session_for_submit(&state, 1).is_err(), "stale seq");
        assert!(session_for_submit(&state, 0).is_err(), "no seq");
        assert_eq!(session_for_submit(&state, 2).unwrap().seq, 2);
    }
}
