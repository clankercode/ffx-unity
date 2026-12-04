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
        if let Some(raw) = read_game_text(mem, at, limit) {
            out.reserve(raw.len());
            let mut budget = MAX_MACROS;
            expand(mem, window, &raw, 0, &mut budget, &mut out);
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
            at,
            reads,
            expanded: Arc::clone(&expanded),
        });
        expanded
    }
}

#[derive(Debug, Clone, Default)]
pub(crate) struct FrameText {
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

fn capture_inner(reader: &dyn Reader, snapshot: &Snapshot, cache: &mut TextCache) -> FrameText {
    let mut mem = Overlay {
        reader,
        writes: BTreeMap::new(),
        language: snapshot.world.language,
        reads: RefCell::default(),
        tracking: false,
    };
    let mut text = FrameText::default();
    if !snapshot.messages.is_empty() {
        let bank = u32::from(mem.read::<i8>(MSG_BANK).clamp(0, 1) as u8);
        for m in &snapshot.messages {
            let window = u32::from(m.window);
            let slot = text.windows.get_mut(window as usize);
            if let Some(slot) = slot {
                let at = mem.read::<u32>(MSG_WINDOWS + (bank * 8 + window) * 0x2c + 8);
                if at != 0 && at != MSG_NONE {
                    *slot = cache.resolve_guarded(
                        &mut mem,
                        (bank * 8 + window) as usize,
                        window,
                        at,
                        MAX_SOURCE,
                    );
                }
            }
        }
    }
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
mod tests;
