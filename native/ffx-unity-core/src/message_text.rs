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

struct Overlay<'a> {
    reader: &'a dyn Reader,
    writes: BTreeMap<u32, u8>,
    language: u8,
    reads: RefCell<BTreeMap<(u32, usize), Vec<u8>>>,
    tracking: bool,
}

impl Mem for Overlay<'_> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        if addr >= SCRATCH || !self.reader.read_bytes(addr, out) {
            out.fill(0);
        }
        if self.tracking && addr < SCRATCH {
            self.reads
                .borrow_mut()
                .entry((addr, out.len()))
                .or_insert_with(|| out.to_vec());
        }
        for (i, b) in out.iter_mut().enumerate() {
            if let Some(value) = self.writes.get(&addr.wrapping_add(i as u32)) {
                *b = *value;
            }
        }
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
            to::to_get_change_macro_address(mem, window, code, SCRATCH, call)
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
fn read_game_text(mem: &Overlay<'_>, at: u32, limit: u32) -> Vec<u8> {
    let mut out = Vec::new();
    let mut offset = 0;
    while offset < limit {
        let byte = |i| mem.read::<u8>(at.wrapping_add(offset + i));
        let len = msg::skip_code(|i| if offset + i < limit { byte(i) } else { 0 });
        if len == 0 || len > limit - offset {
            break;
        }
        out.extend((0..len).map(byte));
        offset += len;
    }
    out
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
            && (arg >= 0x30)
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
            if at != 0 && at != input {
                let replacement = read_game_text(mem, at, MAX_SOURCE);
                if replacement != code {
                    expand(mem, window, &replacement, depth + 1, budget, out);
                    continue;
                }
            }
        }
        out.extend_from_slice(code);
    }
}

#[derive(Default)]
pub(crate) struct TextCache {
    // Both Atel banks and a separate slot for battle help.
    windows: [Option<Cached>; 17],
}

struct Cached {
    language: u8,
    at: u32,
    reads: Vec<(u32, Vec<u8>)>,
    expanded: Arc<[u8]>,
}

impl TextCache {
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
            && old.reads.iter().all(|(addr, expected)| {
                let actual = &mut scratch[..expected.len()];
                if !mem.reader.read_bytes(*addr, actual) {
                    actual.fill(0);
                }
                actual == expected
            })
        {
            return Arc::clone(&old.expanded);
        }
        mem.writes.clear();
        mem.tracking = true;
        let raw = read_game_text(mem, at, limit);
        let mut out = Vec::with_capacity(raw.len());
        let mut budget = MAX_MACROS;
        expand(mem, window, &raw, 0, &mut budget, &mut out);
        mem.tracking = false;
        // Group adjacent byte reads so that a repeated line is checked in a
        // few arena copies rather than one mapped read per glyph.
        let mut reads: Vec<(u32, Vec<u8>)> = Vec::new();
        for ((addr, _), bytes) in mem.reads.take() {
            if let Some((start, last)) = reads.last_mut()
                && start.checked_add(last.len() as u32) == Some(addr)
                && last.len() + bytes.len() <= scratch.len()
            {
                last.extend(bytes);
            } else {
                reads.push((addr, bytes));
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

pub(crate) fn capture(
    reader: &dyn Reader,
    snapshot: &mut Arc<Snapshot>,
    cache: &mut TextCache,
) -> Arc<[u8]> {
    let mut mem = Overlay {
        reader,
        writes: BTreeMap::new(),
        language: snapshot.world.language,
        reads: RefCell::default(),
        tracking: false,
    };
    let bank = u32::from(mem.read::<i8>(MSG_BANK).clamp(0, 1) as u8);
    let mut replacements = Vec::new();
    for (i, m) in snapshot.messages.iter().enumerate() {
        let window = u32::from(m.window);
        let at = mem.read::<u32>(MSG_WINDOWS + (bank * 8 + window) * 0x2c + 8);
        if at == 0 || at == MSG_NONE {
            continue;
        }
        let out = cache.resolve(
            &mut mem,
            (bank * 8 + window) as usize,
            window,
            at,
            MAX_SOURCE,
        );
        if m.text != *out {
            replacements.push((i, out));
        }
    }
    if !replacements.is_empty() {
        let snapshot = Arc::make_mut(snapshot);
        for (i, out) in replacements {
            snapshot.messages[i].text = out.to_vec();
        }
    }
    mem.writes.clear();
    if !snapshot.world.battle
        || mem.read::<u8>(0x0133_c93c) != 1
        || to::LIBRA_AUTO.get(&mem) == 1
        || save::bridge::MENU.get(&mem) & 0x400 == 0
    {
        return crate::snapshots::empty_help();
    }
    cache.resolve(&mut mem, 16, 0, 0x0133_f538, 0x80)
}

/// Display form of TO text, keeping its control tokens and escaping literal
/// braces. Use the same TO stepping as expansion (including zero arguments).
pub(crate) fn display(mut bytes: &[u8], language: ffx_text::Language, table: &[char]) -> String {
    use ffx_text::Language::{Japanese, Korean};
    use std::fmt::Write as _;
    let mut out = String::new();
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
                    } else if c != 0xfe {
                        let _ = write!(out, "{{c:{index:x}}}");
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

#[cfg(test)]
mod tests;
