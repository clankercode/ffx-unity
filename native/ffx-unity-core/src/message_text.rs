// SPDX-License-Identifier: MIT OR Apache-2.0

//! Read the raw Atel window at its snapshot boundary. Use the upstream TO
//! macro port over a private overlay: formatting digits, folding a variable
//! and computing treasure spoils never write to the running game.

use std::cell::RefCell;
use std::collections::BTreeMap;
use std::sync::Arc;

use ffx_battle::{actor, getmem, menu, minor, reward, save, stat};
use ffx_bridge::{IMAGE_BASE, Mem};
use ffx_kernel::bridge as kernel;
use ffx_state::{Reader, Snapshot};
use ffx_system::{msg, tolib::bridge as to};

const MSG_BANK: u32 = 0x0132_6b82;
const MSG_WINDOWS: u32 = 0x0132_6d70;
const MSG_NONE: u32 = 0x0132_5b74;
const MSG_VARS: u32 = 0x0186_9ab0;
/// `g_MsgTable` (`0x0186_8a90`): per-window selection / number-entry records
/// (`+1` armed state 1, `+2` i8 cursor column, `+5` i8 digit count, `+0xc` value;
/// `TODrawSelectCursor` / `TOFuncPadMessageInputValue`).
const MSG_TABLE: u32 = 0x0186_8a90;
/// Synthetic 2-byte `0x10` markers emitted around the selected digit of an
/// active number-entry window (`{10:5e}D{10:5f}`), rendered by `MessageView`.
const DIGIT_CURSOR_BEGIN: [u8; 2] = [0x10, 0x5e];
const DIGIT_CURSOR_END: [u8; 2] = [0x10, 0x5f];
// These two words are never read through the actual guest arena.
const SCRATCH: u32 = 0xffff_ff00;
const MAX_SOURCE: u32 = 2048;
const MAX_OUTPUT: usize = 4096;
const MAX_DEPTH: u8 = 8;
const MAX_MACROS: u16 = 256;

type ReadDependencies = BTreeMap<(u32, usize), Option<Vec<u8>>>;

struct Overlay<'a> {
    reader: &'a dyn Reader,
    writes: BTreeMap<u32, u8>,
    language: u8,
    /// The text being resolved is an Al Bhed window's (lane B29): its glyphs
    /// are translated as the game draws them before the macros are expanded.
    albhed: bool,
    reads: RefCell<ReadDependencies>,
    tracking: bool,
}

impl Overlay<'_> {
    fn read_overlay(&self, addr: u32, out: &mut [u8]) -> bool {
        let len = out.len() as u32;
        let addresses = || (0..len).map(|i| addr.wrapping_add(i));
        // Fully shadowed bytes (notably the TO digit buffer) are not live inputs.
        let shadowed = !self.writes.is_empty() && addresses().all(|a| self.writes.contains_key(&a));
        let mapped = !shadowed && addr < SCRATCH && self.reader.read_bytes(addr, out);
        if !mapped {
            out.fill(0);
        }
        if self.tracking && !shadowed && addr < SCRATCH {
            self.reads
                .borrow_mut()
                .entry((addr, out.len()))
                .or_insert_with(|| mapped.then(|| out.to_vec()));
        }
        for (i, b) in out.iter_mut().enumerate() {
            if let Some(value) = self.writes.get(&addr.wrapping_add(i as u32)) {
                *b = *value;
            }
        }
        mapped || shadowed
    }
}

impl Mem for Overlay<'_> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        self.read_overlay(addr, out);
    }

    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        self.writes.extend(
            data.iter()
                .enumerate()
                .map(|(i, &b)| (addr.wrapping_add(i as u32), b)),
        );
    }

    fn image_base(&self) -> u32 {
        IMAGE_BASE
    }
}

/// The TO dispatcher calls these original game functions. Use their ports
/// directly rather than entering the guest during a read-only observation.
fn call(mem: &mut Overlay<'_>, address: u32, args: &[u32]) -> u32 {
    match (address, args) {
        (0x008b_6660, &[window, code]) => {
            // The dispatcher only calls back for a folded variable. Do not
            // permit it to re-enter the variable dispatcher from that fold.
            if mem.read::<u8>(code) == 0x12 {
                code
            } else {
                to::to_get_change_macro_address(mem, window, code, SCRATCH, call)
            }
        }
        (0x008b_6210, &[entry]) => to::func_macro_cmd_value(mem, entry),
        (0x008b_8290, &[value, out, digits, mode]) => {
            to::to_int_to_mes(mem, value, out, digits, mode, call)
        }
        (0x008a_c850, &[id]) => to::to_get_save_chr_name(mem, id, call),
        (0x0078_4fb0, &[id]) => menu::bridge::ms_get_save_chr_name(mem, id),
        (0x0079_af10, &[id]) => actor::bridge::ms_get_ram_chr_name(mem, id),
        (0x008a_c2f0, []) => u32::from(mem.language),
        (0x0090_66f0, &[id]) => {
            ffx_system::msg::bridge::shift_listed_id(&*mem, id.cast_signed()).cast_unsigned()
        }
        (0x0078_51d0, []) => getmem::bridge::ms_get_save_config_english(),
        (0x00a4_4650, &[p]) => ffx_system::stub::ptr32(p),
        (0x0079_09f0, &[id, strings]) => kernel::rom(mem, kernel::ITEM, id, strings),
        (0x008b_8db0, &[id]) => to::std_get_item_name(mem, id, SCRATCH, call),
        (0x008b_8dd0, &[id]) => save::bridge::ms_get_save_weapon_name(mem, id),
        (0x008b_8d70, &[id]) => to::table_name(mem, id, 0, SCRATCH, stat::bridge::ms_get_com_data),
        (0x008b_8d90, &[id]) => to::table_name(mem, id, 0, SCRATCH, |m, id, s| {
            kernel::rom(m, kernel::A_ABILITY, id, s)
        }),
        (0x0079_0860, &[id]) => minor::bridge::ms_important_name(mem, id),
        (0x0079_8ff0, &[id]) if reward::bridge::FIELD_ITEMS.get(mem) != 0 => {
            minor::bridge::ms_field_item_get_mes(mem, &mut call, id)
        }
        _ => 0,
    }
}

// First copy a source, because nested calls can overwrite the port's scratch
// buffers. The terminator applies at a code boundary, not to argument bytes.
fn read_game_text(mem: &Overlay<'_>, at: u32, limit: u32) -> Option<Vec<u8>> {
    let mut out = Vec::new();
    let mut offset = 0;
    while offset < limit {
        let byte = |i| {
            let mut value = [0];
            mem.read_overlay(at.checked_add(offset + i)?, &mut value)
                .then_some(value[0])
        };
        let len = msg::skip_code(|i| {
            if offset + i < limit {
                byte(i).unwrap_or(0)
            } else {
                0
            }
        });
        if len == 0 {
            byte(0)?;
            break;
        }
        if len > limit - offset {
            break;
        }
        for i in 0..len {
            out.push(byte(i)?);
        }
        offset += len;
    }
    Some(out)
}

/// Lane B274: put at the end of a window's first line when that line names who speaks (see [`speaker_line`]), so
/// the subtitle can show the name as a name. Code `08` draws nothing (`TOSetDrawInfo` ignores it, MessageView
/// skips it) and no shipped message table uses it, so the mark never meets the game's own text.
pub(crate) const SPEAKER_MARK: [u8; 2] = [0x08, 0x53];
/// `g_MacroDic` (`0x01869eb0`): the macro dictionary's section table (`MacroDic_Section`: `table - 0x4c + code * 4`).
const MACRO_DIC: u32 = 0x0186_9eb0;
/// The dictionaries of people's names, by the macro code that names them: `19` (`macrodic.dcp` section 6, the
/// story's speakers) and `1a` (section 7, the blitzball players and crowd). `MacroDic_Section(n)` and
/// `TOGetChangeMacroAddress` read the section of code `n` at `table - 0x4c + n * 4`, so code `0x13 + k` is file
/// section `k` (review of lane B274: the lane read `table - 0x4c + 6 * 4`, before the table, and no plain name
/// ever matched in the game).
const NAME_CODES: [u32; 2] = [0x19, 0x1a];
/// `g_SaveChrNames` (`0x01132ddc`): the party's and aeons' names, 0x14 bytes each.
const SAVE_CHR_NAMES: u32 = 0x0113_2ddc;
/// The longest first line looked up as a plain name.
const MAX_NAME: usize = 48;

/// Codes that draw nothing and move no pen (timers, colours, icon mode, the unused group-4 bytes).
fn draws_nothing(c: u8) -> bool {
    matches!(c, 0x02 | 0x05 | 0x06 | 0x08 | 0x09 | 0x0a | 0x0c | 0x0d | 0x0e | 0x0f | 0x11 | 0x24..=0x2b)
}

/// Lane B274: whether the first line of `raw` (a message's own bytes) is who speaks it. The game writes a speaker
/// as a line of its own above the words, and names it by a macro: `13` a party member's name (`TOGetSaveChrName`),
/// `19`/`1a` an entry of the name dictionaries (sections 6 and 7 of `g_MacroDic`). A line of name macros only is
/// a speaker; two joined by a short separator are two speakers at once (`{13:34} & {13:30}`). A few speakers are
/// plain text in the tables; such a line is a speaker when it equals an entry of those dictionaries or a party
/// member's name, so every language matches against its own loaded names. Anything else (a line of words, a title,
/// a choice row, a pen move, a location's name) is not, and a line with nothing after it is not either.
fn speaker_line(mem: &Overlay<'_>, raw: &[u8]) -> bool {
    let mut i = 0;
    let mut names = 0;
    let mut pending = 0usize; // characters since the last name macro
    let mut plain: Vec<u8> = Vec::new();
    let mut line_end = None;
    while i < raw.len() {
        let n = msg::skip_code(|j| raw.get(i + j as usize).copied().unwrap_or(0)) as usize;
        if n == 0 || i + n > raw.len() {
            return false;
        }
        let c = raw[i];
        match c {
            3 => {
                line_end = Some(i + n);
                break;
            }
            0 | 1 => return false,
            0x13 | 0x19 | 0x1a if n == 2 && raw[i + 1] >= 0x30 => {
                if !plain.is_empty() && names == 0 || pending > 3 {
                    return false;
                }
                names += 1;
                pending = 0;
                plain.clear();
            }
            4 | 0x2c..=0xff => {
                if names > 0 {
                    pending += 1;
                } else if plain.len() + n <= MAX_NAME {
                    plain.extend_from_slice(&raw[i..i + n]);
                } else {
                    return false;
                }
            }
            _ if draws_nothing(c) => {}
            _ => return false,
        }
        i += n;
    }
    let Some(rest) = line_end else { return false };
    if !draws_after(&raw[rest..]) {
        return false;
    }
    if names > 0 {
        // characters after the last name are words ("{13:30}!"), not a separator
        return pending == 0;
    }
    !plain.is_empty() && plain_name(mem, &plain)
}

/// `g_MessageWindowMode` (`0x0186_59bc`, `TOGetMessageWindowMode`): when `1` (movie playback),
/// `TODrawMessage` / `TOInitMessageCallBack` dispatch unconditionally to
/// `TODrawMovieMessageWaitNamesp`, where line 0 is always the speaker line.
const MESSAGE_WINDOW_MODE: u32 = 0x0186_59bc;

/// Lane B337: the TO message window's kind (`g_MsgWindows[window] + 8`, set by `TOSetMessageType`
/// from `type & 0xf`) when the window's TO record is active (`+0 != 0`). Kinds `2` and `3` run
/// `TODrawMessageWaitNamesp` / `TODrawMovieMessageWaitNamesp`, where line 0 (before the first
/// `0x03` line break) is the speaker name; kinds `0` and `1` run `TODrawMessageText`, where every
/// line is body text. Returns `None` when the TO record is absent, inactive, or unmapped.
fn msg_window_kind(mem: &Overlay<'_>, window: u32) -> Option<u32> {
    if window >= 8 {
        return None;
    }
    let mut ptr_bytes = [0u8; 4];
    if !mem.read_overlay(TO_MSG_WINDOWS + window * 4, &mut ptr_bytes) {
        return None;
    }
    let to = u32::from_le_bytes(ptr_bytes);
    let kind_addr = to.checked_add(8)?;
    let mut active = [0u8; 2];
    if to == 0 || !mem.read_overlay(to, &mut active) || u16::from_le_bytes(active) == 0 {
        return None;
    }
    let mut kind = [0u8; 4];
    mem.read_overlay(kind_addr, &mut kind)
        .then(|| u32::from_le_bytes(kind))
}

/// Lane B337: whether the first line of `raw` in a Namesp (`kind` 2 or 3) window names who speaks.
/// Mirrors `TkMenuMessageLayout2_008de5d0` / `TODrawMessageWaitNamesp`: the first line (before the
/// first `0x03` line break) is the speaker whenever it draws at least one non-space glyph or macro,
/// contains no pen move (`0x07`) or choice marker (`0x10`), and something is drawn after the break.
/// An empty first line (`\n...` or control codes only, as narration, map labels and speakerless
/// movie subtitles use) or a single-line message has no speaker.
fn namesp_speaker_line(raw: &[u8]) -> bool {
    let mut i = 0;
    let mut has_speaker = false;
    let mut line_end = None;
    while i < raw.len() {
        let n = msg::skip_code(|j| raw.get(i + j as usize).copied().unwrap_or(0)) as usize;
        if n == 0 || i + n > raw.len() {
            return false;
        }
        let c = raw[i];
        match c {
            3 => {
                line_end = Some(i + n);
                break;
            }
            0 | 1 | 0x07 | 0x10 => return false,
            0x3a | 0xfe | 0x14 | 0x15 | 0x18 => {}
            4 | 0x2c..=0xff | 0x0b | 0x12..=0x13 | 0x16..=0x17 | 0x19..=0x23 => has_speaker = true,
            _ if draws_nothing(c) => {}
            _ => return false,
        }
        i += n;
    }
    let Some(rest) = line_end else { return false };
    has_speaker && draws_after(&raw[rest..])
}

/// Lane B337: whether `raw` in `window` starts with a speaker line. Uses the game's own window
/// kind (`g_MsgWindows[window] + 8`) when the TO record is active (`2 | 3`, or movie mode
/// `g_MessageWindowMode == 1`, -> [`namesp_speaker_line`]; `0 | 1` -> `false`); falls back to
/// B274's text-only [`speaker_line`] when the TO record is absent.
fn speaker_line_for_window(mem: &Overlay<'_>, window: u32, raw: &[u8]) -> bool {
    match msg_window_kind(mem, window) {
        Some(2 | 3) => namesp_speaker_line(raw),
        Some(_) if mem.read::<u32>(MESSAGE_WINDOW_MODE) == 1 => namesp_speaker_line(raw),
        Some(_) => false,
        None => speaker_line(mem, raw),
    }
}

/// Whether `bytes` draw a non-space character or a macro before their end.
fn draws_after(bytes: &[u8]) -> bool {
    let mut i = 0;
    while i < bytes.len() {
        let n = msg::skip_code(|j| bytes.get(i + j as usize).copied().unwrap_or(0)) as usize;
        if n == 0 {
            return false;
        }
        match bytes[i] {
            0x3a | 0xfe | 0x14 | 0x15 | 0x18 => {}
            4 | 0x2c..=0xff | 0x0b | 0x12..=0x13 | 0x16..=0x17 | 0x19..=0x23 => return true,
            _ => {}
        }
        i += n;
    }
    false
}

/// Whether `name` (game-encoded characters) is an entry of the name dictionaries or a party member's name.
///
/// Review of lane B274: the dictionaries' entries (two sections, about 200 names) are read past the overlay's
/// dependency tracking: tracked, every short plain first line kept some 400 reads that the text cache compared again
/// on every frame. The dictionary is loaded once (`MacroDic_Load`, a text language needs a restart) and its table
/// pointer is still tracked, so a reload still expands the text again. The party's names stay tracked (a rename).
fn plain_name(mem: &Overlay<'_>, name: &[u8]) -> bool {
    let table: u32 = mem.read(MACRO_DIC);
    if table != 0 {
        let untracked = |at: u32, out: &mut [u8]| {
            if !mem.reader.read_bytes(at, out) {
                out.fill(0);
            }
        };
        let u16_at = |at: u32| {
            let mut b = [0u8; 4];
            untracked(at, &mut b);
            (u32::from_le_bytes(b), u32::from(u16::from_le_bytes([b[0], b[1]])))
        };
        for code in NAME_CODES {
            let (at, _) = u16_at(table.wrapping_sub(0x4c).wrapping_add(code * 4));
            if at == 0 {
                continue;
            }
            let count = u16_at(at).1 / 4;
            for e in 0..count.min(0x400) {
                let text = at.wrapping_add(u16_at(at.wrapping_add(e * 4)).1);
                if game_string_is(&untracked, text, name) {
                    return true;
                }
            }
        }
    }
    (0..18).any(|id| game_string_is(&|at, out: &mut [u8]| mem.read_bytes(at, out), SAVE_CHR_NAMES + id * 0x14, name))
}

/// Whether the NUL-ended game string at `at` is `want`, byte for byte.
fn game_string_is(read: &dyn Fn(u32, &mut [u8]), at: u32, want: &[u8]) -> bool {
    let mut got = [0u8; MAX_NAME + 1];
    let len = want.len() + 1;
    read(at, &mut got[..len]);
    got[..want.len()] == *want && got[want.len()] == 0
}

/// Puts [`SPEAKER_MARK`] at the end of `out`'s first line (before its first line break).
fn mark_speaker(out: &mut Vec<u8>) {
    let mut i = 0;
    while i < out.len() {
        let n = msg::skip_code(|j| out.get(i + j as usize).copied().unwrap_or(0)) as usize;
        if n == 0 {
            return;
        }
        if out[i] == 3 {
            out.splice(i..i, SPEAKER_MARK);
            return;
        }
        i += n;
    }
}

/// Where [`albhed_text`] has `TOConvAlbhedWord` write a character.
const ALBHED_OUT: u32 = SCRATCH + 0x40;
/// Where it hands the port the character to translate.
const ALBHED_IN: u32 = SCRATCH + 0x60;

/// Game colour codes matching `TODrawMessageText_008dea40` (`ffx-menu/src/m5m_k.rs`),
/// `TODrawMessageWaitNamesp` (`ffx-glue-other/src/h4b_h.rs`) and
/// `TODrawMovieMessageWaitNamesp` (`ffx-system/src/m5b_menu.rs`) for Al Bhed
/// windows (`+0x10 == 0x4000`): `pen + 0x1b = 0x60` (colour 0, the plain face)
/// for untranslated/Al Bhed glyphs (`TOConvAlbhedWord` 0 or 1), and `0x56`
/// (colour 6) for known letters (result 2) and macros. `TOSetDrawInfo` turns
/// `{0a:a1}` into 0x60 and `{0a:97}` into 0x56 (low nibble minus 1, high
/// nibble minus 4); the colour is the font sheet's column the low nibble
/// picks (`TOGetTextureName`), the same colour 6 the game's own text uses
/// around each Al Bhed Primer letter.
const ALBHED_COLOR_UNTRANSLATED: [u8; 2] = [0x0a, 0xa1];
const ALBHED_COLOR_KNOWN: [u8; 2] = [0x0a, 0x97];

/// Optional self-check override (`--albhed-test-mask=HEX`, only active alongside
/// `--selftest-albhed`): shadows `ALBHED_KNOWN` inside the read-only overlay so
/// a live check can capture partial-primer colour runs without writing to guest memory.
fn parse_albhed_test_override<I, S>(args: I) -> Option<(Option<u32>, Option<i32>)>
where
    I: IntoIterator<Item = S>,
    S: AsRef<std::ffi::OsStr>,
{
    let mut selftest = false;
    let mut mask = None;
    let mut switch = None;
    for arg in args {
        let Some(arg) = arg.as_ref().to_str() else {
            continue;
        };
        if arg == "--selftest-albhed" {
            selftest = true;
        } else if let Some(val) = arg.strip_prefix("--albhed-test-mask=") {
            let hex = val
                .strip_prefix("0x")
                .or_else(|| val.strip_prefix("0X"))
                .unwrap_or(val);
            mask = u32::from_str_radix(hex, 16).ok().map(|m| m & ALL_LETTERS);
        } else if let Some(val) = arg.strip_prefix("--albhed-test-switch=") {
            switch = val.parse::<i32>().ok();
        }
    }
    if selftest && (mask.is_some() || switch.is_some()) {
        Some((mask, switch))
    } else {
        None
    }
}

fn albhed_test_override() -> Option<(Option<u32>, Option<i32>)> {
    static OVERRIDE: std::sync::OnceLock<Option<(Option<u32>, Option<i32>)>> =
        std::sync::OnceLock::new();
    *OVERRIDE.get_or_init(|| parse_albhed_test_override(std::env::args_os()))
}

/// An Al Bhed window's text as the game draws it (lane B29/B47): each character
/// (a group-4 code: one byte, or the two- and three-byte `4` and kana forms)
/// through `TOConvAlbhedWord` (ffx-rust's `tolib::to_conv_albhed_word`, the
/// game's tables and the known letters read live), as `TOGetMessageWH`, the
/// choice layout and `TODrawMessageText` do for a window whose `+0x10` is
/// 0x4000. Control codes stay as they are; expanding macros (names, numbers)
/// are not translated and use the game's known-letter colour (`0x56`). Known
/// letters (`TOConvAlbhedWord` == 2) are marked with `{0a:97}` (`pen + 0x1b = 0x56`)
/// and untranslated/Al Bhed glyphs (0 or 1) return to `{0a:a1}` (`0x60`).
fn albhed_text(mem: &mut Overlay<'_>, bytes: &[u8], skip_first_line: bool) -> Vec<u8> {
    if let Some((mask, switch)) = albhed_test_override() {
        if let Some(m) = mask {
            mem.write_bytes(ALBHED_KNOWN, &m.to_le_bytes());
            if switch.is_none() {
                mem.write_bytes(ALBHED_SWITCH, &0i32.to_le_bytes());
            }
        }
        if let Some(s) = switch {
            mem.write_bytes(ALBHED_SWITCH, &s.to_le_bytes());
        }
    }
    let mut out = Vec::with_capacity(bytes.len() + 16);
    // The colour the markup is in: Some(true) the known colour, Some(false) the plain one, None after a colour code
    // of the text's own (the game sets the pen again at every letter of an Al Bhed window, so such a code never
    // colours a letter: the next letter states its colour whatever it is).
    let mut known_color = Some(false);
    // Lane B337: `TODrawMessageWaitNamesp` / `TODrawMovieMessageWaitNamesp` never pass line 0
    // (the speaker name) through `TOConvAlbhedWord`; Al Bhed translation starts after the first break.
    let mut on_speaker_line = skip_first_line;
    let mut i = 0;
    while i < bytes.len() {
        let n = msg::skip_code(|j| bytes.get(i + j as usize).copied().unwrap_or(0)) as usize;
        if n == 0 || i + n > bytes.len() {
            break;
        }
        let code = &bytes[i..i + n];
        i += n;
        if on_speaker_line {
            if code[0] == 3 {
                on_speaker_line = false;
            } else if code[0] == 0x0a && code.len() == 2 {
                known_color = None;
            }
            out.extend_from_slice(code);
            continue;
        }
        let grp = msg::group(u32::from(code[0]));
        // (a run of 0x47, the dash, is one code to TOSkipCode but no letter in any language: kept whole, not
        // shortened to the one character the conversion writes)
        if grp != 4 || matches!(code[0], 5 | 6 | 0x0c | 0x0f | 0x11 | 0x24..=0x2b | 0x47) {
            if code[0] == 0x0a && code.len() == 2 {
                known_color = None;
            } else if grp == 3 && !matches!(code[0], 0x14 | 0x15 | 0x18) {
                // Macros (character names, numbers) draw in colour 0x56 in Al Bhed windows.
                if known_color != Some(true) {
                    out.extend_from_slice(&ALBHED_COLOR_KNOWN);
                    known_color = Some(true);
                }
            }
            out.extend_from_slice(code);
            continue;
        }
        // the port reads past the character (a kana's second byte), so a terminator follows it
        let mut input = [0u8; 4];
        input[..n.min(3)].copy_from_slice(&code[..n.min(3)]);
        mem.write_bytes(ALBHED_IN, &input);
        mem.write_bytes(ALBHED_OUT, &[0; 4]);
        let status = to::to_conv_albhed_word(mem, ALBHED_IN, ALBHED_OUT, call);
        let mut converted = [0u8; 4];
        mem.read_overlay(ALBHED_OUT, &mut converted);
        let len = converted.iter().position(|&b| b == 0).unwrap_or(4);
        // Spaces (0x3a) carry no ink; keeping the current colour run avoids splitting tags between known words.
        if code != [0x3a] {
            let want_known = status == 2;
            if known_color != Some(want_known) {
                out.extend_from_slice(if want_known {
                    &ALBHED_COLOR_KNOWN
                } else {
                    &ALBHED_COLOR_UNTRANSLATED
                });
                known_color = Some(want_known);
            }
        }
        if len == 0 {
            out.extend_from_slice(code);
        } else {
            out.extend_from_slice(&converted[..len]);
        }
    }
    out
}

/// Selected digit column (0-based from the left) of an active number-entry
/// message window (`TODrawSelectCursor`, `ffx-glue-other/src/h4b_c.rs`):
/// `g_MsgWindows[window] +0x1c == 2` and `g_MsgTable[window] +1 == 1`.
/// Reading through `Overlay` records cache dependencies so moving the cursor
/// with Left/Right or confirming invalidates `TextCache`.
fn number_entry_cursor(mem: &Overlay<'_>, window: u32) -> Option<usize> {
    let msg_win: u32 = mem.read(TO_MSG_WINDOWS + window * 4);
    if msg_win == 0 || mem.read::<u16>(msg_win + 0x1c) != 2 {
        return None;
    }
    let sel: u32 = mem.read(MSG_TABLE + window * 4);
    if sel == 0 || mem.read::<u8>(sel + 1) != 1 {
        return None;
    }
    let col: i8 = mem.read(sel + 2);
    usize::try_from(col).ok()
}

fn expand(
    mem: &mut Overlay<'_>,
    window: u32,
    bytes: &[u8],
    depth: u8,
    budget: &mut u16,
    out: &mut Vec<u8>,
) {
    let mut i = 0;
    while i < bytes.len() {
        let n = msg::skip_code(|j| bytes.get(i + j as usize).copied().unwrap_or(0)) as usize;
        if n == 0 || i + n > bytes.len() || out.len() + n > MAX_OUTPUT {
            break;
        }
        let code = &bytes[i..i + n];
        i += n;
        if let &[c, arg] = code
            && (msg::group(u32::from(c)) == 3 || c == 0x10 && (0x50..=0x57).contains(&arg))
            && !matches!(c, 0x14 | 0x15 | 0x18)
            && (arg >= 0x30 || (0x19..=0x22).contains(&c))
            && depth < MAX_DEPTH
            && *budget > 0
        {
            *budget -= 1;
            let input = SCRATCH + 8;
            mem.write_bytes(input, &[c, arg, 0]);
            let at = if c == 0x12
                && arg < 0x50
                && mem.read::<u32>(MSG_VARS + (window * 32 + u32::from(arg - 0x30)) * 4) == 0
            {
                0
            } else {
                to::to_get_change_macro_address(mem, window, input, SCRATCH, call)
            };
            if at != 0
                && at != input
                && let Some(replacement) = read_game_text(mem, at, MAX_SOURCE)
                && replacement != code
            {
                if c == 0x10
                    && (0x50..=0x57).contains(&arg)
                    && depth == 0
                    && let Some(col) = number_entry_cursor(mem, window)
                    && col < replacement.len()
                    && out.len() + replacement.len() + 4 <= MAX_OUTPUT
                {
                    out.extend_from_slice(&replacement[..col]);
                    out.extend_from_slice(&DIGIT_CURSOR_BEGIN);
                    out.push(replacement[col]);
                    out.extend_from_slice(&DIGIT_CURSOR_END);
                    out.extend_from_slice(&replacement[col + 1..]);
                    continue;
                }
                expand(mem, window, &replacement, depth + 1, budget, out);
                continue;
            }
        }
        out.extend_from_slice(code);
    }
}

#[derive(Default)]
pub(crate) struct TextCache {
    // Both Atel banks, a slot for battle help and one for the battle status
    // line (lane B21).
    windows: [Option<Cached>; 18],
    // Per slot, the text whose expansion panicked (its address, language and
    // raw bytes: battle help always reads one address): it is not expanded
    // again (its window shows the raw text, battle help shows nothing) until
    // the slot shows other text, so one bad line neither panics every frame
    // nor stops the other lines from expanding.
    failed: [Option<Failed>; 18],
    // Set once a panic escaped the expansion itself (reading the game's
    // memory): expansion stays off for the session.
    disabled: bool,
    // The status lines' words last logged (shown, table, text of lines 0 and 1).
    status_seen: [u32; 6],
}

struct Cached {
    language: u8,
    albhed: bool,
    at: u32,
    reads: Vec<Dependency>,
    expanded: Arc<[u8]>,
}

struct Dependency {
    addr: u32,
    len: usize,
    bytes: Option<Vec<u8>>,
}

struct Failed {
    at: u32,
    language: u8,
    raw: Option<Vec<u8>>,
}

impl TextCache {
    /// [`Self::resolve`], with a panic in the expansion kept to its own text
    /// (see `failed`): `None` while that text is skipped.
    fn resolve_guarded(
        &mut self,
        mem: &mut Overlay<'_>,
        slot: usize,
        window: u32,
        at: u32,
        limit: u32,
    ) -> Option<Arc<[u8]>> {
        let expanded = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            // Only while a slot holds a failed line: the raw bytes tell whether it is still showing.
            if let Some(failed) = &self.failed[slot] {
                if failed.at == at
                    && failed.language == mem.language
                    && failed.raw == read_game_text(mem, at, limit)
                {
                    return None;
                }
                self.failed[slot] = None;
            }
            Some(self.resolve(mem, slot, window, at, limit))
        }));
        expanded
            .inspect_err(|_| {
                eprintln!(
                    "FFXU text: expanding the text at {at:#x} (slot {slot}) panicked; it shows raw until it changes"
                );
                mem.writes.clear();
                mem.tracking = false;
                mem.reads.take();
                self.windows[slot] = None;
                // A reader that panics here too escapes to `capture`, which turns expansion off.
                let raw = read_game_text(mem, at, limit);
                self.failed[slot] = Some(Failed {
                    at,
                    language: mem.language,
                    raw,
                });
            })
            .ok()
            .flatten()
    }

    fn resolve(
        &mut self,
        mem: &mut Overlay<'_>,
        slot: usize,
        window: u32,
        at: u32,
        limit: u32,
    ) -> Arc<[u8]> {
        let entry = &mut self.windows[slot];
        let mut scratch = [0u8; 64];
        if let Some(old) = entry.as_ref()
            && old.at == at
            && old.language == mem.language
            && old.albhed == mem.albhed
            && old.reads.iter().all(|dep| {
                let actual = &mut scratch[..dep.len];
                let mapped = mem.reader.read_bytes(dep.addr, actual);
                match &dep.bytes {
                    Some(bytes) => mapped && actual == bytes,
                    None => !mapped,
                }
            })
        {
            return Arc::clone(&old.expanded);
        }
        mem.writes.clear();
        mem.tracking = true;
        let mut out = Vec::new();
        if let Some(mut raw) = read_game_text(mem, at, limit) {
            // Lane B274/B337: decide on the game's own bytes and TO window kind, before Al Bhed or macros run.
            let speaker = slot < 16 && speaker_line_for_window(mem, window, &raw);
            if mem.albhed {
                raw = albhed_text(mem, &raw, speaker);
            }
            out.reserve(raw.len() + SPEAKER_MARK.len());
            let mut budget = MAX_MACROS;
            expand(mem, window, &raw, 0, &mut budget, &mut out);
            if speaker {
                mark_speaker(&mut out);
            }
        }
        mem.tracking = false;
        // Coalesce adjacent mapped reads, but keep failed lookups separate:
        // an unmapped address becoming mapped must invalidate the cache.
        let mut reads: Vec<Dependency> = Vec::new();
        for ((addr, len), bytes) in mem.reads.take() {
            if let Some(last) = reads.last_mut()
                && last.addr.checked_add(last.len as u32) == Some(addr)
                && last.len + len <= scratch.len()
                && let (Some(dst), Some(src)) = (&mut last.bytes, &bytes)
            {
                dst.extend(src);
                last.len += len;
            } else {
                reads.push(Dependency { addr, len, bytes });
            }
        }
        let expanded: Arc<[u8]> = out.into();
        *entry = Some(Cached {
            language: mem.language,
            albhed: mem.albhed,
            at,
            reads,
            expanded: Arc::clone(&expanded),
        });
        expanded
    }
}

/// The text a message window shows (B29, the owner's stale line in the Klikk
/// fight): the game draws from its TO message record, whose `+0x5c` is the
/// start of the line it lays out. In the field that is the script record's
/// text (`+8`); a battle line the game puts up itself (Rikku's "Gimme a
/// break!!!") is only there, while the script record still holds the
/// field's last line. So the TO record's line when it is in use, else the
/// script's.
fn shown_text(mem: &Overlay<'_>, window: u32, script: u32) -> u32 {
    let to: u32 = mem.read(TO_MSG_WINDOWS + window * 4);
    let mut head = [0u8; 0x60];
    if to == 0
        || !mem.reader.read_bytes(to, &mut head)
        || u16::from_le_bytes([head[0], head[1]]) == 0
    {
        return script;
    }
    let line = u32::from_le_bytes([head[0x5c], head[0x5d], head[0x5e], head[0x5f]]);
    let mut first = [0u8];
    if line == 0 || line == script || !mem.reader.read_bytes(line, &mut first) {
        return script;
    }
    line
}

/// The page of message window `window` that the game shows now (lane B248; the owner, 2026-12-11: the Thunder Plains
/// Agency's record "runs together", all four pages on one screen). A message's pages are split by its break code
/// (`01`), and the game draws one page at a time from its TO message record (`g_MsgWindows[window]`): `+0x94` is the
/// page's first byte and `+0x98` where the page ends, at its break or at the `00` that ends the message
/// (`0x008b7f40` skips to the first code of 2 or less; `0x008b89a0` sets both when a text is shown, `0x008de5d0`
/// starts the next page one byte past the break). FFXU used to expand the whole message from its first byte.
/// So: the page's bytes (`at`, `limit`), with its break kept at the end while another page follows (the window then
/// says that more is coming); `None` when the record does not describe a page of the text at `head` (not in use, a
/// line of another kind, a record left over from an earlier text): then the whole text, as before.
fn shown_page(mem: &Overlay<'_>, window: u32, head: u32) -> Option<(u32, u32)> {
    let to: u32 = mem.read(TO_MSG_WINDOWS + window * 4);
    // a record not in use (as `shown_text` reads it): its page is a leftover
    if to == 0 || u16::from_le_bytes([mem.read::<u8>(to), mem.read::<u8>(to + 1)]) == 0 {
        return None;
    }
    let start: u32 = mem.read(to + 0x94);
    let end: u32 = mem.read(to + 0x98);
    let stop: u8 = mem.read(end);
    if start < head
        || start - head > MAX_SOURCE
        || end < start
        || end - start > MAX_SOURCE
        || stop > 2
        || !page_is_whole(mem, start, end)
    {
        return None;
    }
    let more = stop != 0 && mem.read::<u8>(end + 1) != 0;
    Some((start, end - start + u32::from(more)))
}

/// Whether the text runs from `start` to `end` at code boundaries with no end-of-text before it: the two are a
/// page of one text, not a record left over from an earlier line in the same buffer.
fn page_is_whole(mem: &Overlay<'_>, start: u32, end: u32) -> bool {
    let mut at = start;
    while at < end {
        let len = msg::skip_code(|i| mem.read::<u8>(at + i));
        if len == 0 {
            return false;
        }
        at += len as u32;
    }
    at == end
}

/// `TOGetWindowStructAdrs`' table (`0x01876da8`, ffx-rust's
/// `ffx-system/src/window.rs`): one pointer per TO window; message window `i`
/// is TO window `i` (`AtelUpdateWindowStatus` copies `TOGetWindowStatus(i)`
/// into the script's window).
const TO_WINDOWS: u32 = 0x0187_6da8;
/// `g_MsgWindows` (`0x018676f0`): the message windows' records; `+0x10` is
/// 0x4000 for an Al Bhed window (`TOSetMessageType`, from type bit 0x4000).
const TO_MSG_WINDOWS: u32 = 0x0186_76f0;
/// The Al Bhed letters the player knows (26 bits, set by the primers) and the
/// switch that forces none (-1) or all (1) (`TOConvAlbhedWord`, system.md).
const ALBHED_KNOWN: u32 = 0x0113_07a0;
const ALBHED_SWITCH: u32 = 0x0187_63e0;
const ALL_LETTERS: u32 = 0x03ff_ffff;

/// A message window's frame as the game animates it, read at the update's
/// boundary from its TO window (ffx-rust's `ffx-field/src/yi.rs`, the
/// `yiWindow*` handlers; `docs/formats/field.md`, "Window handlers"): `+0`
/// active, `+4` kind (0 grows from the left edge 0x2aa/4096 a frame, so six
/// frames; 1 and 2 pop; 3..=9 slide over six frames), `+8` state (1
/// opening, 2 open, 3 closing, 4 closed), `+0x28..=+0x34` the rectangle and
/// `+0x48..=+0x54` the rectangle drawn this frame.
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub(crate) struct WindowFrame {
    /// The window has a TO record that is in use.
    pub(crate) known: bool,
    pub(crate) kind: i16,
    pub(crate) state: u16,
    /// Anchor from `g_MsgWindows[i] +0x18` (0 top-left, 1 bottom-left,
    /// 2 top-right, 3 bottom-right, 4 centre; `TOSetMessageWindowPosition`).
    pub(crate) anchor: u16,
    /// How much of the window the game draws: the drawn rectangle's area
    /// over the rectangle's (0..=1).
    pub(crate) openness: f32,
    /// An Al Bhed window (`g_MsgWindows[i] +0x10` is 0x4000).
    pub(crate) albhed: bool,
    /// Requested position from `g_MsgWindows[i] +0x14/+0x16`.
    pub(crate) pos_x: i16,
    pub(crate) pos_y: i16,
    /// The TO window's full rectangle `(x0, y0, x1, y1)` in PS2 512x416
    /// screen coordinates (`g_Windows[i] +0x28..=+0x34`).
    pub(crate) rect: [f32; 4],
}

/// The Al Bhed letters in effect: bit `n` the `n`th letter of the alphabet
/// known, as `TOConvAlbhedWord` decides (the switch first, then the bits).
#[must_use]
pub(crate) fn albhed_letters(switch: i32, known: u32) -> u32 {
    match switch {
        -1 => 0,
        1 => ALL_LETTERS,
        _ => known & ALL_LETTERS,
    }
}

/// How much of the rectangle `(x0, y0, x1, y1)` the drawn one covers.
fn drawn_share(rect: [f32; 4], drawn: [f32; 4]) -> Option<f32> {
    if !rect.iter().chain(&drawn).all(|v| v.is_finite()) {
        return None;
    }
    let area = |r: [f32; 4]| (r[2] - r[0]).max(0.0) * (r[3] - r[1]).max(0.0);
    let full = area(rect);
    if full <= 0.0 {
        return None;
    }
    let share = area(drawn) / full;
    share.is_finite().then(|| share.clamp(0.0, 1.0))
}

fn window_frame(mem: &Overlay<'_>, window: u32) -> WindowFrame {
    let mapped = |at: u32, len: usize| {
        let mut b = [0u8; 0x58];
        mem.reader.read_bytes(at, &mut b[..len])
    };
    let mut frame = WindowFrame::default();
    let message: u32 = mem.read(TO_MSG_WINDOWS + window * 4);
    if message != 0 && mapped(message, 0x12) {
        frame.albhed = mem.read::<u16>(message + 0x10) == 0x4000;
        if mapped(message, 0x1a) {
            frame.pos_x = mem.read(message + 0x14);
            frame.pos_y = mem.read(message + 0x16);
            frame.anchor = mem.read(message + 0x18);
        }
    }
    let w: u32 = mem.read(TO_WINDOWS + window * 4);
    if w == 0 || !mapped(w, 0x58) || mem.read::<u16>(w) == 0 {
        return frame;
    }
    frame.kind = mem.read(w + 4);
    frame.state = mem.read(w + 8);
    let rect: [f32; 4] = mem.read(w + 0x28);
    let drawn: [f32; 4] = mem.read(w + 0x48);
    let Some(share) = drawn_share(rect, drawn) else {
        return frame;
    };
    frame.known = true;
    frame.rect = rect;
    frame.openness = match frame.state {
        2 => 1.0,
        1 | 3 => share,
        _ => 0.0,
    };
    frame
}

#[derive(Debug, Clone, Default)]
pub(crate) struct FrameText {
    /// The message windows' frames (lane B29: fades by the game's own
    /// opening and closing, Al Bhed windows).
    pub(crate) frames: [WindowFrame; 8],
    /// [`albhed_letters`] at this update, and whether the switch forced them.
    pub(crate) albhed_letters: u32,
    pub(crate) albhed_forced: bool,
    pub(crate) windows: [Option<Arc<[u8]>>; 8],
    pub(crate) battle_help: Option<Arc<[u8]>>,
    /// The battle's one-line status window ("Stole Grenade!", items used,
    /// abilities learned, escapes): `g_BtlSimpleHelpMes` line 0 while the game
    /// shows it (lane B21).
    pub(crate) battle_status: Option<Arc<[u8]>>,
}

/// `g_BtlSimpleHelpMes` (`TOBtlOpenSimpleHelpMes`, ffx-rust's `tolib`): 16-byte
/// lines, `+0` shown (the game's sequence clears it when the line's time is up),
/// `+4` its macro table (7), `+8` the text.
const SIMPLE_HELP: u32 = 0x0133_f510;
/// The status line's text: at most this many bytes of source.
const STATUS_SOURCE: u32 = 0x100;

pub(crate) fn capture(
    reader: &dyn Reader,
    snapshot: &Snapshot,
    cache: &mut TextCache,
) -> FrameText {
    if cache.disabled {
        return FrameText::default();
    }
    // Catch inside the caller's cache guard, so a port panic cannot poison it
    // or unwind through the host's game-thread observer.
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        capture_inner(reader, snapshot, cache)
    }))
    .unwrap_or_else(|_| {
        eprintln!(
            "FFXU text: reading the game's text panicked; windows show their raw text from now on"
        );
        *cache = TextCache {
            disabled: true,
            ..TextCache::default()
        };
        FrameText::default()
    })
}

/// Expands a game-encoded string at guest address `at` using window 0's macro
/// table (`TkMn2SetMacroParam`, e.g. shop help lines and weapon-shop sell
/// confirm prompts) over a read-only overlay.
pub(crate) fn expand_game_text(reader: &dyn Reader, language: u8, at: u32, limit: u32) -> Vec<u8> {
    if at == 0 || limit == 0 {
        return Vec::new();
    }
    std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        let mut mem = Overlay {
            reader,
            writes: BTreeMap::new(),
            language,
            albhed: false,
            reads: RefCell::default(),
            tracking: false,
        };
        let Some(raw) = read_game_text(&mem, at, limit) else {
            return Vec::new();
        };
        let mut out = Vec::with_capacity(raw.len());
        let mut budget = MAX_MACROS;
        expand(&mut mem, 0, &raw, 0, &mut budget, &mut out);
        out
    }))
    .unwrap_or_default()
}

fn capture_inner(reader: &dyn Reader, snapshot: &Snapshot, cache: &mut TextCache) -> FrameText {
    let mut mem = Overlay {
        reader,
        writes: BTreeMap::new(),
        language: snapshot.world.language,
        albhed: false,
        reads: RefCell::default(),
        tracking: false,
    };
    let mut text = FrameText::default();
    for m in &snapshot.messages {
        if let Some(frame) = text.frames.get_mut(usize::from(m.window)) {
            *frame = window_frame(&mem, u32::from(m.window));
        }
    }
    let (switch, known) = match albhed_test_override() {
        Some((mask, sw)) => (
            sw.unwrap_or_else(|| if mask.is_some() { 0 } else { mem.read(ALBHED_SWITCH) }),
            mask.unwrap_or_else(|| mem.read(ALBHED_KNOWN)),
        ),
        None => (mem.read(ALBHED_SWITCH), mem.read(ALBHED_KNOWN)),
    };
    text.albhed_letters = albhed_letters(switch, known);
    text.albhed_forced = matches!(switch, -1 | 1);
    if !snapshot.messages.is_empty() {
        let bank = u32::from(mem.read::<i8>(MSG_BANK).clamp(0, 1) as u8);
        for m in &snapshot.messages {
            let window = u32::from(m.window);
            let slot = text.windows.get_mut(window as usize);
            if let Some(slot) = slot {
                let script = mem.read::<u32>(MSG_WINDOWS + (bank * 8 + window) * 0x2c + 8);
                let at = shown_text(&mem, window, script);
                if at != 0 && at != MSG_NONE {
                    // Lane B248: the page the game is on, when its record says where that page is.
                    let (at, limit) = shown_page(&mem, window, at).unwrap_or((at, MAX_SOURCE));
                    mem.albhed = text.frames[window as usize].albhed;
                    *slot = cache.resolve_guarded(
                        &mut mem,
                        (bank * 8 + window) as usize,
                        window,
                        at,
                        limit,
                    );
                }
            }
        }
    }
    mem.albhed = false;
    mem.writes.clear();
    if snapshot.world.battle
        && mem.read::<u8>(0x0133_c93c) == 1
        && to::LIBRA_AUTO.get(&mem) != 1
        && save::bridge::MENU.get(&mem) & 0x400 != 0
    {
        text.battle_help = cache.resolve_guarded(&mut mem, 16, 0, 0x0133_f538, 0x80);
    }
    mem.writes.clear();
    // Line 0 is the cue's line ("Stole Grenade!", first strike, gil); line 1 the sign window, the name of the
    // command being used (`TOBtlOpenSignWindow`, a Potion, an ability). The game draws both in the same place and
    // closes the sign before it cues a line, so line 0 wins when both are shown.
    if snapshot.world.battle {
        let words: [u32; 6] = core::array::from_fn(|k| {
            let k = k as u32;
            mem.read::<u32>(SIMPLE_HELP + ((k / 3) << 4) + [0, 4, 8][(k % 3) as usize])
        });
        if words != cache.status_seen {
            cache.status_seen = words;
            // the lines' trace, for the battle UI's self-check and the profile only
            if status_trace() {
                eprintln!(
                    "FFXU text: battle status lines: 0 shown {} table {} at {:#x}; 1 shown {} table {} at {:#x}",
                    words[0], words[1], words[2], words[3], words[4], words[5]
                );
            }
        }
        for line in 0..2u32 {
            let entry = SIMPLE_HELP + (line << 4);
            if mem.read::<u32>(entry) == 0 {
                continue;
            }
            let at = mem.read::<u32>(entry + 8);
            let table = mem.read::<u32>(entry + 4);
            if at != 0 && table < 8 {
                text.battle_status = cache.resolve_guarded(&mut mem, 17, table, at, STATUS_SOURCE);
                break;
            }
        }
    }
    text
}

/// The Western charset's straight double quote (character 0x0c), which the
/// table holds as U+201D: the game's text uses it for both ends of a quotation.
const STRAIGHT_QUOTE: i32 = 0x0c;

/// Whether a straight double quote after `ch` opens a quotation: at the
/// start of a word (after whitespace, an opening bracket or quote, or
/// Spanish `¿`/`¡`).
fn opens_after(ch: char) -> bool {
    ch.is_whitespace()
        || matches!(
            ch,
            '(' | '[' | '{' | '<' | '«' | '‘' | '“' | '„' | '¿' | '¡'
        )
}

/// Whether a straight double quote after the control code `c` (with `arg`)
/// opens a quotation: line and page breaks, choice rows and the pen's line
/// restarts, tabs and spaces start one; codes that draw nothing (colour,
/// waits, the other pen codes) keep what came before (`None`); a name,
/// number or icon is text, so a quote after it closes.
fn opens_after_code(c: u8, arg: u8) -> Option<bool> {
    match c {
        1..=3 | 0x10 => Some(true),
        7 if matches!(arg, 0x31 | 0x32 | 0x38 | 0x40..=0xbf | 0xe1..=0xef) => Some(true),
        5..=0x0f | 0x11 | 0x14 | 0x15 | 0x18 => None,
        _ => Some(false),
    }
}

/// Display form of TO text, keeping its control tokens and escaping literal
/// braces. Use the same TO stepping as expansion (including zero arguments).
///
/// The Western table draws its straight double quote as U+201D wherever it
/// stands (Auron's `We called it ”Sin.”`, `znkd0801`), so here it opens
/// (U+201C) by context ([`opens_after`]) and closes otherwise. The table's
/// own curly quotes and its apostrophe (U+2019, also every word-initial
/// elision such as `’em`) are kept as they are.
pub(crate) fn display(mut bytes: &[u8], language: ffx_text::Language, table: &[char]) -> String {
    use ffx_text::Language::{Japanese, Korean};
    use std::fmt::Write as _;
    let mut out = String::new();
    let turn_quotes = table.get(STRAIGHT_QUOTE as usize) == Some(&'\u{201d}');
    let mut opens = true;
    while let Some(&c) = bytes.first() {
        let len = msg::skip_code(|i| bytes.get(i as usize).copied().unwrap_or(0)) as usize;
        if len == 0 {
            break;
        }
        if len > bytes.len() {
            let _ = write!(out, "{{raw:{c:02x}}}");
            break;
        }
        let token = &bytes[..len];
        if !matches!(c, 4 | 0x2c..=0xff)
            && let Some(next) = opens_after_code(c, token.get(1).copied().unwrap_or(0))
        {
            opens = next;
        }
        match c {
            3 => out.push('\n'),
            4 | 0x2c..=0xff => {
                let (glyph, bank) = if c == 4 {
                    (&token[1..], 0x410)
                } else {
                    (token, 0)
                };
                for glyph in if c == b'G' {
                    token.chunks(1)
                } else {
                    glyph.chunks(glyph.len())
                } {
                    let index =
                        ffx_text::gamecode::code(|i| glyph.get(i as usize).copied().unwrap_or(0))
                            + bank;
                    let index = if language == Japanese && (0x2c..=0x2e).contains(&index) {
                        10
                    } else {
                        index
                    };
                    let ch = if language == Korean && index == 10 {
                        Some(' ')
                    } else if turn_quotes && index == STRAIGHT_QUOTE && opens {
                        Some('\u{201c}')
                    } else {
                        usize::try_from(index)
                            .ok()
                            .and_then(|i| table.get(i).copied())
                    };
                    if let Some(ch) = ch {
                        out.push(ch);
                        if ch == '{' || ch == '}' {
                            out.push(ch);
                        }
                        opens = opens_after(ch);
                    } else if c != 0xfe {
                        // An escaped glyph is text; 0xfe draws nothing and keeps the context.
                        let _ = write!(out, "{{c:{index:x}}}");
                        opens = false;
                    }
                }
            }
            _ if len == 2 => {
                let _ = write!(out, "{{{c:02x}:{:02x}}}", token[1]);
            }
            _ => {
                let _ = write!(out, "{{{c:02x}}}");
            }
        }
        bytes = &bytes[len..];
    }
    out
}

/// Whether the battle status lines are traced to stderr: under the battle
/// UI's self-check or `FFXU_BATTLE_PROFILE`, never in normal play.
fn status_trace() -> bool {
    static ON: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *ON.get_or_init(|| {
        crate::battle::self_check_running(std::env::args_os())
            || std::env::var_os("FFXU_BATTLE_PROFILE").is_some()
    })
}

#[cfg(test)]
pub(crate) mod tests; // lane B219: its counting allocator is the crate's one #[global_allocator]
