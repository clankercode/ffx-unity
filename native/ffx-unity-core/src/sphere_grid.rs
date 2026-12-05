// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B32, sphere-grid).

//! What the sphere grid screen shows beyond the state API's snapshot, for
//! FFXU to draw it (`docs/formats/pc-ui.md`, "Sphere grid helpers",
//! "panels"): the zoom level (`g_Abmap + 0x115cc`), the open list panel of
//! `g_AbmapPad` (its index, rows, cursor, first shown, count and the locked
//! rows) or the shown help page's panel when no list is open, the current
//! character's node, and the help line of the node under the cursor
//! (`AbmapSetHelpMessage`).
//!
//! The game reads the pad, moves the cursor, opens its panels and spends the
//! spheres itself; FFXU only draws. So this is a plain read of the game's own
//! records at each update's boundary on the game's main thread (a snapshot
//! observer), nothing written. Every read goes through the arena's
//! mapped-page check, so a bad pointer or address reads as 0.
//!
//! Addresses are `FFX.exe`'s (ffx-rust's `symbols/ffx.sym`; the functions are
//! ported in `ffx-field/src/abmap.rs` and `ffx-pcui/src/panel.rs`).

use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// `g_Abmap`: the sphere grid's data address (set once by `InitLpamng`).
const G_ABMAP: u32 = 0x0230_5834;
/// `g_AbmapRunning`: 1 while the screen runs.
const G_ABMAP_RUNNING: u32 = 0x01a8_5f70;
/// `g_AbmapPad`: the list panels' array (0x340 bytes each).
const G_ABMAP_PAD: u32 = 0x01a8_6108;
/// The open panel's index (`i16`, negative for none) and handler.
const PAD_OPEN: u32 = 0x2700;
const PAD_HANDLER: u32 = 0x2704;
/// A panel: its list geometry, state and entries (12 bytes from +0x40).
const PANEL_SIZE: u32 = 0x340;
const PANEL_ROWS: u32 = 0x16;
const PANEL_CURSOR: u32 = 0x18;
const PANEL_FIRST: u32 = 0x1a;
const PANEL_COUNT: u32 = 0x1e;
const PANEL_COLUMNS: u32 = 0x22;
const PANEL_SHOWN: u32 = 0x23;
const PANEL_FLAGS: u32 = 0x24;
const PANEL_SCROLL: u32 = 0x26;
const PANEL_ENTRIES: u32 = 0x40;
const PANEL_ENTRY: u32 = 12;
/// The game's panels: Move/Use, the sphere (item) list, the confirmation
/// and the command (ability) lists. Panel indices, `open_menu_pad`.
pub const PANEL_COMMAND: i16 = 7;
pub const PANEL_CONFIRM: i16 = 0xb;
/// The panels whose rows are named by menu text 9 (Move/Use, the quit and
/// use confirmations, the help/status pages): `MsMenuGetText(9, id)`. The
/// item list (8) names rows by item id `B`, the ability lists (2..=5) by
/// command id `A`.
pub const MENU_TEXT_PANELS: [i16; 5] = [6, PANEL_COMMAND, 9, 10, PANEL_CONFIRM];

#[must_use]
pub fn menu_text_panel(panel: i16) -> bool {
    MENU_TEXT_PANELS.contains(&panel)
}

/// The help page's panel (`g_Abmap + 0x115c8`, `AbmapState_Help`): page 0
/// shows panel 6, page 1 panel 1, pages 2..=5 panels 3, 2, 4, 5.
#[must_use]
pub fn help_panel(page: u8) -> i16 {
    match page {
        0 => 6,
        1 => 1,
        2 => 3,
        3 => 2,
        4 => 4,
        5 => 5,
        _ => -1,
    }
}
/// `g_Abmap + ...`: the zoom level, current character, each character's
/// node (`+0x110cc + 0x50 * chr`, as `AbmapInitChoosingMoveTarget` reads),
/// and the help page (`+0x115c8`, 0..=5) whose shown panel is 6, 1, 3, 2,
/// 4 or 5 when no panel is open.
const ABMAP_ZOOM: u32 = 0x115cc;
const ABMAP_CURRENT: u32 = 0x115bc;
const ABMAP_CHR_NODE: u32 = 0x110cc;
const ABMAP_HELP_PAGE: u32 = 0x115c8;
/// The node under the cursor and the node records.
const ABMAP_CURSOR: u32 = 0x112fc;
const ABMAP_NODES: u32 = 0x808;
const ABMAP_NODE: u32 = 0x28;
/// `g_BtlMenuText` and `g_SaveMenu`: `MsMenuGetText`'s rows (12 bytes: `+0`
/// busy, `+8` the table) and bit 3 of the save's menu config (kana names).
const MENU_TEXT: u32 = 0x0113_33f0;
const MENU_TEXT_ROW: u32 = 12;
const SAVE_MENU: u32 = 0x0113_079c;
/// The node excel table (`AbmapSetHelpMessage`'s `[0x01a860e0]`).
const NODE_EXCEL_TABLE: u32 = 0x01a8_60e0;
/// `FFX.exe`'s image base: handler pointers are stored rebased.
const IMAGE_BASE: u32 = 0x0040_0000;

/// At most this many panel entries (`addMenuPrim`'s limit is 0x40).
pub const MAX_ENTRIES: usize = 64;
/// Bytes of a menu name kept per entry; names longer are cut.
pub const NAME_BYTES: usize = 22;
/// Bytes of the help line kept.
pub const HELP_BYTES: usize = 128;
/// The encoding's first four bytes, its version and its size.
pub const MAGIC: [u8; 4] = *b"FXSG";
pub const VERSION: u16 = 1;
pub const BYTES: usize = 4096;
/// Where the entries start (after the header, the help line and padding).
pub const ENTRIES_AT: usize = 176;

/// One list row: the game's two words (`+0` and `+8`), the locked byte
/// (`+4`) and, on the menu-text panels (6, 7, 9, 10, 11), its name as the
/// game stores it. The item panel (8) names its rows by `b`, the ability
/// lists (2..=5) by `a`.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Entry {
    pub a: u32,
    pub b: u32,
    pub locked: u8,
    pub name_len: u8,
    pub name: [u8; NAME_BYTES],
}

/// One update's sphere grid panel state.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Window {
    pub update: u32,
    /// The screen runs (`g_AbmapRunning`).
    pub open: bool,
    /// The zoom level (`g_Abmap + 0x115cc`, 0..3; `AbmapZoomScale`).
    pub zoom: u8,
    /// The panel drawn: the open panel's index, or the shown help page's
    /// panel (6, 1, 3, 2, 4, 5) when no list is open; -1 for none.
    pub panel: i16,
    /// Its handler's address without the image base (0 for a shown help page).
    pub handler: u32,
    pub shown: u8,
    pub flags: u8,
    pub columns: u8,
    /// Rows per page, the cursor, the first shown row and the count.
    pub rows: i16,
    pub cursor: i16,
    pub first: i16,
    pub count: i16,
    pub scroll: u16,
    /// The entries read (at most `min(count, MAX_ENTRIES)`).
    pub entry_count: u16,
    pub entries: [Entry; MAX_ENTRIES],
    /// The current character's node (`+0x110cc + 0x50 * chr`).
    pub chr_node: u16,
    /// The node under the cursor's help (`AbmapSetHelpMessage`), game text.
    pub help_len: u16,
    pub help: [u8; HELP_BYTES],
}

impl Default for Window {
    fn default() -> Self {
        Self {
            update: 0,
            open: false,
            zoom: 0,
            panel: -1,
            handler: 0,
            shown: 0,
            flags: 0,
            columns: 0,
            rows: 0,
            cursor: 0,
            first: 0,
            count: 0,
            scroll: 0,
            entry_count: 0,
            entries: [Entry::default(); MAX_ENTRIES],
            chr_node: 0,
            help_len: 0,
            help: [0; HELP_BYTES],
        }
    }
}

/// A NUL-terminated game string, at most `max` bytes (unmapped reads are 0).
fn text<S: Source>(mem: &Overlay<'_, S>, at: u32, max: usize) -> Vec<u8> {
    let mut out = Vec::new();
    for i in 0..max {
        let Ok(i) = u32::try_from(i) else { break };
        let b: u8 = mem.read(at.wrapping_add(i));
        if b == 0 {
            break;
        }
        out.push(b);
    }
    out
}

/// `MsMenuGetText(group, id, kana)` as ffx-state reads it (PC: the English
/// rows are never used): the name's bytes, empty while the row is busy, has
/// no table or lies past row 0x10.
fn menu_text<S: Source>(mem: &Overlay<'_, S>, group: u32, id: u32) -> Vec<u8> {
    if group > 0x10 {
        return Vec::new();
    }
    let row = MENU_TEXT.wrapping_add(group.wrapping_mul(MENU_TEXT_ROW));
    let table = mem.read::<u32>(row.wrapping_add(8));
    if table == 0 || mem.read::<u8>(row) != 0 {
        return Vec::new();
    }
    let kana = (mem.read::<u32>(SAVE_MENU) >> 3) & 1;
    let Ok(id) = i32::try_from(id & 0xfff) else {
        return Vec::new();
    };
    let (record, strings) = ffx_kernel::bridge::excel_data(mem, id, table);
    let offset = u32::from(mem.read::<u16>(record.wrapping_add(kana * 4)));
    text(mem, strings.wrapping_add(offset), NAME_BYTES)
}

/// `AbmapSetHelpMessage`'s line: the cursor node's kind record in the node
/// excel table, its `+8`/`+0xc` offset into the table's strings.
fn help_text<S: Source>(mem: &Overlay<'_, S>, g: u32) -> Vec<u8> {
    let node = u32::from(mem.read::<u16>(g.wrapping_add(ABMAP_CURSOR)));
    let kind = mem.read::<u16>(
        g.wrapping_add(ABMAP_NODES)
            .wrapping_add(node.wrapping_mul(ABMAP_NODE))
            .wrapping_add(6),
    );
    if kind == 0xffff {
        return Vec::new();
    }
    let table = mem.read::<u32>(NODE_EXCEL_TABLE);
    if table == 0 {
        return Vec::new();
    }
    let kana = (mem.read::<u32>(SAVE_MENU) >> 3) & 1;
    let (record, strings) = ffx_kernel::bridge::excel_data(mem, i32::from(kind), table);
    let offset = u32::from(mem.read::<u16>(record.wrapping_add(8 + kana * 4)));
    text(mem, strings.wrapping_add(offset), HELP_BYTES)
}

/// Reads the panel state of `update` from the game's memory (nothing
/// written).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> Window {
    let mem = Overlay::new(source);
    let mut w = Window {
        update,
        ..Window::default()
    };
    let g = mem.read::<u32>(G_ABMAP);
    if g == 0 || mem.read::<u32>(G_ABMAP_RUNNING) == 0 {
        return w;
    }
    w.open = true;
    w.zoom = mem.read::<u8>(g.wrapping_add(ABMAP_ZOOM));
    let chr = u32::from(mem.read::<u8>(g.wrapping_add(ABMAP_CURRENT)));
    w.chr_node = mem.read::<u16>(g.wrapping_add(ABMAP_CHR_NODE).wrapping_add(chr * 0x50));
    let help = help_text(&mem, g);
    w.help_len = u16::try_from(help.len()).unwrap_or(u16::MAX);
    w.help[..help.len()].copy_from_slice(&help);

    let pad = mem.read::<u32>(G_ABMAP_PAD);
    if pad == 0 {
        return w;
    }
    let open = mem.read::<i16>(pad.wrapping_add(PAD_OPEN));
    let mut panel = open;
    let mut handler = 0;
    if (0..12).contains(&open) {
        let h = mem.read::<u32>(pad.wrapping_add(PAD_HANDLER));
        handler = if h == 0 { 0 } else { h.wrapping_sub(IMAGE_BASE) };
    } else {
        // The help pages are shown panels, not the interactive open panel:
        // their index stays -1. Report the page's panel once it is shown.
        let candidate = help_panel(mem.read::<u8>(g.wrapping_add(ABMAP_HELP_PAGE)));
        if (0..12).contains(&candidate)
            && mem.read::<u8>(
                pad.wrapping_add(u32::try_from(candidate).unwrap_or(0).wrapping_mul(PANEL_SIZE))
                    .wrapping_add(PANEL_SHOWN),
            ) != 0
        {
            panel = candidate;
        } else {
            panel = -1;
        }
    }
    w.panel = panel;
    w.handler = handler;
    if !(0..12).contains(&panel) {
        return w;
    }
    let p = pad.wrapping_add(u32::try_from(panel).unwrap_or(0).wrapping_mul(PANEL_SIZE));
    w.shown = mem.read::<u8>(p.wrapping_add(PANEL_SHOWN));
    w.flags = mem.read::<u8>(p.wrapping_add(PANEL_FLAGS));
    w.columns = mem.read::<u8>(p.wrapping_add(PANEL_COLUMNS));
    w.rows = mem.read::<i16>(p.wrapping_add(PANEL_ROWS));
    w.cursor = mem.read::<i16>(p.wrapping_add(PANEL_CURSOR));
    w.first = mem.read::<i16>(p.wrapping_add(PANEL_FIRST));
    w.count = mem.read::<i16>(p.wrapping_add(PANEL_COUNT));
    w.scroll = mem.read::<u16>(p.wrapping_add(PANEL_SCROLL));
    let count = usize::try_from(w.count.clamp(0, MAX_ENTRIES as i16)).unwrap_or(0);
    w.entry_count = u16::try_from(count).unwrap_or(0);
    let named = menu_text_panel(panel);
    for (k, entry) in w.entries.iter_mut().enumerate().take(count) {
        let Ok(k) = u32::try_from(k) else { break };
        let at = p.wrapping_add(PANEL_ENTRIES).wrapping_add(k.wrapping_mul(PANEL_ENTRY));
        entry.a = mem.read::<u32>(at);
        entry.locked = mem.read::<u8>(at.wrapping_add(4));
        entry.b = mem.read::<u32>(at.wrapping_add(8));
        if named {
            let name = menu_text(&mem, 9, entry.b);
            entry.name_len = u8::try_from(name.len()).unwrap_or(u8::MAX);
            entry.name[..name.len()].copy_from_slice(&name);
        }
    }
    w
}

/// The window as bytes (little-endian; `native/include/ffx_unity_sphere_grid.h`).
#[must_use]
pub fn encode(w: &Window) -> [u8; BYTES] {
    let mut b = Vec::with_capacity(BYTES);
    b.extend(MAGIC);
    b.extend(VERSION.to_le_bytes());
    b.extend(u16::try_from(BYTES).unwrap_or(0).to_le_bytes());
    b.extend(w.update.to_le_bytes());
    b.extend([u8::from(w.open), w.zoom]);
    b.extend(w.panel.to_le_bytes());
    b.extend(w.handler.to_le_bytes());
    b.extend([w.shown, w.flags, w.columns, 0]);
    b.extend(w.rows.to_le_bytes());
    b.extend(w.cursor.to_le_bytes());
    b.extend(w.first.to_le_bytes());
    b.extend(w.count.to_le_bytes());
    b.extend(w.scroll.to_le_bytes());
    b.extend(w.entry_count.to_le_bytes());
    b.extend(w.help_len.to_le_bytes());
    b.extend(w.chr_node.to_le_bytes());
    b.extend(w.help);
    debug_assert_eq!(b.len(), 168);
    b.resize(ENTRIES_AT, 0);
    for e in w.entries.iter().take(usize::from(w.entry_count)) {
        b.extend(e.a.to_le_bytes());
        b.extend(e.b.to_le_bytes());
        b.extend([e.locked, e.name_len]);
        b.extend(e.name);
    }
    b.resize(BYTES, 0);
    let mut out = [0u8; BYTES];
    out.copy_from_slice(&b);
    out
}

fn newest() -> &'static Mutex<Window> {
    static W: OnceLock<Mutex<Window>> = OnceLock::new();
    W.get_or_init(Mutex::default)
}

/// The newest update's window.
#[must_use]
pub fn window() -> Window {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

/// Registers the observer that reads each update's panel state.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let w = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or(Window {
                update: snap.update,
                ..Window::default()
            });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = w;
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    /// The encoded entry size (native/include/ffx_unity_sphere_grid.h).
    const ENTRY: usize = 32;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, o) in (0u32..).zip(out.iter_mut()) {
                *o = m.get(&(addr + i)).copied().unwrap_or(0);
            }
            true
        }
    }

    const G: u32 = 0x016a_d8b0;
    const PAD: u32 = 0x0200_0000;
    const TABLE: u32 = 0x0300_0000;

    /// The grid open on the command panel (Move, Use) at zoom 1, with the
    /// second row locked and the character on node 5.
    fn grid() -> Fake {
        let f = Fake::default();
        f.put(G_ABMAP, &G.to_le_bytes());
        f.put(G_ABMAP_RUNNING, &1u32.to_le_bytes());
        f.put(G + ABMAP_ZOOM, &[1]);
        f.put(G + ABMAP_CURRENT, &[0]);
        f.put(G + ABMAP_CHR_NODE, &5u16.to_le_bytes());
        f.put(G_ABMAP_PAD, &PAD.to_le_bytes());
        f.put(PAD + PAD_OPEN, &7i16.to_le_bytes());
        f.put(PAD + PAD_HANDLER, &(IMAGE_BASE + 0x00a5_6330).to_le_bytes());
        let p = PAD + PANEL_SIZE * 7;
        f.put(p + PANEL_ROWS, &2i16.to_le_bytes());
        f.put(p + PANEL_CURSOR, &1i16.to_le_bytes());
        f.put(p + PANEL_FIRST, &0i16.to_le_bytes());
        f.put(p + PANEL_COUNT, &2i16.to_le_bytes());
        f.put(p + PANEL_COLUMNS, &[1]);
        f.put(p + PANEL_SHOWN, &[1]);
        f.put(p + PANEL_FLAGS, &[3]);
        for (k, (a, b, locked)) in [(0x11u32, 0x1fu32, 0u8), (0x22, 0x1e, 1)].into_iter().enumerate() {
            let at = p + PANEL_ENTRIES + PANEL_ENTRY * u32::try_from(k).unwrap();
            f.put(at, &a.to_le_bytes());
            f.put(at + 4, &[locked]);
            f.put(at + 8, &b.to_le_bytes());
        }
        // Node 3's kind 0: a node excel table with one record, strings "Hi".
        f.put(G + 0x2, &4i16.to_le_bytes());
        f.put(G + ABMAP_CURSOR, &3u16.to_le_bytes());
        f.put(G + ABMAP_NODES + 3 * ABMAP_NODE + 6, &0u16.to_le_bytes());
        f.put(NODE_EXCEL_TABLE, &TABLE.to_le_bytes());
        f.put(TABLE, &1i16.to_le_bytes());
        // segment: first 0, last 1, stride 0x10, strings offset 0x20, data 0x40
        f.put(TABLE + 8, &0u16.to_le_bytes());
        f.put(TABLE + 10, &1u16.to_le_bytes());
        f.put(TABLE + 12, &0x10u16.to_le_bytes());
        f.put(TABLE + 14, &0x20u16.to_le_bytes());
        f.put(TABLE + 16, &0x40u32.to_le_bytes());
        // record 0 at table+0x40: name offsets 0, help offset 0
        f.put(TABLE + 0x40 + 8, &0u16.to_le_bytes());
        f.put(TABLE + 0x40 + 12, &0u16.to_le_bytes());
        f.put(TABLE + 0x40 + 0x20, b"Node help\0");
        f
    }

    #[test]
    fn the_zoom_open_panel_and_help_are_read_as_the_game_keeps_them() {
        let w = read(&grid(), 77);
        assert_eq!(w.update, 77);
        assert!(w.open);
        assert_eq!(w.zoom, 1);
        assert_eq!((w.panel, w.handler), (PANEL_COMMAND, 0x00a5_6330));
        assert_eq!((w.rows, w.cursor, w.first, w.count, w.columns), (2, 1, 0, 2, 1));
        assert_eq!((w.shown, w.flags), (1, 3));
        assert_eq!(w.chr_node, 5);
        assert_eq!(w.entry_count, 2);
        assert_eq!((w.entries[0].a, w.entries[0].b, w.entries[0].locked), (0x11, 0x1f, 0));
        assert_eq!((w.entries[1].a, w.entries[1].b, w.entries[1].locked), (0x22, 0x1e, 1));
        assert_eq!(&w.help[..usize::from(w.help_len)], b"Node help");
    }

    #[test]
    fn no_panel_outside_the_screen_or_with_no_pad_array() {
        let f = grid();
        f.put(G_ABMAP_RUNNING, &0u32.to_le_bytes());
        let w = read(&f, 1);
        assert!(!w.open);
        assert_eq!(w.panel, -1);
        assert_eq!(w.help_len, 0);
        let f = grid();
        f.put(G_ABMAP_PAD, &0u32.to_le_bytes());
        let w = read(&f, 2);
        assert!(w.open);
        assert_eq!(w.panel, -1);
        assert_eq!(w.entry_count, 0);
        let f = grid();
        f.put(G_ABMAP, &0u32.to_le_bytes());
        assert!(!read(&f, 3).open, "no grid data");
    }

    #[test]
    fn a_closed_panel_and_garbage_counts_read_safely() {
        let f = grid();
        f.put(PAD + PAD_OPEN, &(-1i16).to_le_bytes());
        let w = read(&f, 4);
        assert_eq!((w.panel, w.entry_count), (-1, 0));
        let f = grid();
        f.put(PAD + PANEL_SIZE * 7 + PANEL_COUNT, &100i16.to_le_bytes());
        let w = read(&f, 5);
        assert_eq!(w.entry_count, MAX_ENTRIES as u16, "at most 64 rows");
        let f = grid();
        f.put(PAD + PANEL_SIZE * 7 + PANEL_COUNT, &(-5i16).to_le_bytes());
        assert_eq!(read(&f, 6).entry_count, 0, "a negative count is none");
    }

    /// A panel's geometry and two rows at its own `g_AbmapPad` slot.
    fn fill_panel(f: &Fake, panel: i16) {
        let p = PAD + PANEL_SIZE * u32::try_from(panel).unwrap();
        f.put(p + PANEL_ROWS, &2i16.to_le_bytes());
        f.put(p + PANEL_COUNT, &2i16.to_le_bytes());
        f.put(p + PANEL_COLUMNS, &[1]);
        f.put(p + PANEL_SHOWN, &[1]);
        for (k, (a, b)) in [(0x11u32, 0x1fu32), (0x22, 0x1e)].into_iter().enumerate() {
            let at = p + PANEL_ENTRIES + PANEL_ENTRY * u32::try_from(k).unwrap();
            f.put(at, &a.to_le_bytes());
            f.put(at + 8, &b.to_le_bytes());
        }
    }

    #[test]
    fn menu_names_come_from_the_games_menu_text_on_panels_6_7_9_10_11() {
        let f = grid();
        // menu text row 9's table: one record with names "Move" / "Use".
        f.put(MENU_TEXT + 9 * MENU_TEXT_ROW, &[0]);
        f.put(MENU_TEXT + 9 * MENU_TEXT_ROW + 8, &TABLE.to_le_bytes());
        f.put(TABLE, &1i16.to_le_bytes());
        f.put(TABLE + 8, &0u16.to_le_bytes());
        f.put(TABLE + 10, &1u16.to_le_bytes());
        f.put(TABLE + 12, &0x10u16.to_le_bytes());
        f.put(TABLE + 14, &0x20u16.to_le_bytes());
        f.put(TABLE + 16, &0x40u32.to_le_bytes());
        f.put(TABLE + 0x40, &0u16.to_le_bytes());
        f.put(TABLE + 0x40 + 0x20, b"Move\0Use\0");
        for panel in MENU_TEXT_PANELS {
            f.put(PAD + PAD_OPEN, &panel.to_le_bytes());
            fill_panel(&f, panel);
            let w = read(&f, 7);
            assert_eq!(w.entries[0].name_len, 4, "panel {panel}");
            assert_eq!(&w.entries[0].name[..4], b"Move", "panel {panel}");
            // the second entry's id is 0x1e: record 0's second name
            // (offset 0 in this fake), so both read the same string
            assert_eq!(&w.entries[1].name[..4], b"Move", "panel {panel}");
        }
        // The item list's rows are item id B, the ability lists' command
        // id A: neither is named from menu text.
        for panel in [2i16, 3, 4, 5, 8] {
            f.put(PAD + PAD_OPEN, &panel.to_le_bytes());
            fill_panel(&f, panel);
            let w = read(&f, 8);
            assert_eq!(w.entry_count, 2);
            assert_eq!(w.entries[0].name_len, 0, "panel {panel}");
            assert_eq!(w.entries[1].name_len, 0, "panel {panel}");
        }
    }

    #[test]
    fn the_menu_text_panels_are_six_seven_nine_ten_and_eleven() {
        assert_eq!(MENU_TEXT_PANELS, [6, 7, 9, 10, 11]);
        for panel in 0..12 {
            assert_eq!(menu_text_panel(panel), MENU_TEXT_PANELS.contains(&panel), "panel {panel}");
        }
    }

    #[test]
    fn shown_help_pages_are_read_when_no_panel_is_open() {
        for (page, panel) in [(0u8, 6i16), (1, 1), (2, 3), (3, 2), (4, 4), (5, 5)] {
            let f = grid();
            f.put(PAD + PAD_OPEN, &(-1i16).to_le_bytes());
            f.put(G + ABMAP_HELP_PAGE, &[page]);
            fill_panel(&f, panel);
            let w = read(&f, 9);
            assert_eq!(w.panel, panel, "page {page}");
            assert_eq!(w.handler, 0, "a shown help page is not interactive");
            assert_eq!(w.entry_count, 2);
        }
        // a page whose panel is not shown is no panel at all
        let f = grid();
        f.put(PAD + PAD_OPEN, &(-1i16).to_le_bytes());
        f.put(G + ABMAP_HELP_PAGE, &[2u8]);
        let w = read(&f, 10);
        assert_eq!((w.panel, w.entry_count), (-1, 0));
    }

    #[test]
    fn the_encoding_is_fixed_and_carries_the_rows() {
        let w = read(&grid(), 0x0102_0304);
        let b = encode(&w);
        assert_eq!(&b[0..4], b"FXSG");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(usize::from(u16::from_le_bytes([b[6], b[7]])), BYTES);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 0x0102_0304);
        assert_eq!((b[12], b[13], i16::from_le_bytes([b[14], b[15]])), (1, 1, 7));
        assert_eq!(u32::from_le_bytes([b[16], b[17], b[18], b[19]]), 0x00a5_6330);
        assert_eq!(u16::from_le_bytes([b[34], b[35]]), 2);
        assert_eq!(&b[40..49], b"Node help");
        assert_eq!(u32::from_le_bytes([b[ENTRIES_AT], b[ENTRIES_AT + 1], b[ENTRIES_AT + 2], b[ENTRIES_AT + 3]]), 0x11);
        assert_eq!(u32::from_le_bytes([b[ENTRIES_AT + 4], b[ENTRIES_AT + 5], b[ENTRIES_AT + 6], b[ENTRIES_AT + 7]]), 0x1f);
        assert_eq!((b[ENTRIES_AT + 8], b[ENTRIES_AT + 9]), (0, 0));
        let second = ENTRIES_AT + ENTRY;
        assert_eq!((b[second + 8], b[second + 9]), (1, 0));
        assert!(b[second + ENTRY..].iter().all(|&x| x == 0), "unused rows are zero");
    }
}