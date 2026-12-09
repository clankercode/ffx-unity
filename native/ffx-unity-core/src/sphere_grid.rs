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

/// `g_PlySave`: 18 character save records, stride `0x94` (`+0x3b` S.Lv avail,
/// `+0x3c` S.Lv spent).
const G_PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_STRIDE: u32 = 0x94;
const PLY_SAVE_SLV_AVAIL: u32 = 0x3b;
const PLY_SAVE_SLV_SPENT: u32 = 0x3c;
/// Save inventory item IDs (`0x70` `u16`) and counts (`0x70` `u8`).
const G_SAVE_ITEM_IDS: u32 = 0x0113_095c;
const G_SAVE_ITEM_COUNTS: u32 = 0x0113_0b5c;
const SAVE_ITEM_SLOTS: u32 = 0x70;
const ITEM_ID_BASE: u16 = 0x2000;
/// `g_KernelItem` (`item.bin`) and `g_AbmapItemExcel` (`sphere.bin`).
const G_KERNEL_ITEM: u32 = 0x0112_a940;
const G_ABMAP_ITEM_EXCEL: u32 = 0x01a8_60e4;
/// Non-zero `u16` while warp / activation VFX is active (`CHANGING_HOLD`).
const G_ABMAP_VFX_ACTIVE: u32 = 0x01a8_607e;

/// Additional `g_Abmap` offsets for the extended board snapshot ("FXSB" v1).
const ABMAP_CLUSTERS: u32 = 0x8;
const ABMAP_CLUSTER_SIZE: u32 = 0x10;
const ABMAP_LINKS: u32 = 0xa808;
const ABMAP_LINK_SIZE: u32 = 0x14;
const ABMAP_CHR_BASE: u32 = 0x11088;
const ABMAP_CHR_RADIUS: u32 = 0x110c4;
const ABMAP_CHR_STRIDE: u32 = 0x50;
const ABMAP_CAM_X: u32 = 0x112b8;
const ABMAP_CAM_Y: u32 = 0x112bc;
const ABMAP_STATE: u32 = 0x115a8;
const ABMAP_SAVED_STATE: u32 = 0x115b0;
const ABMAP_FADE_FRAME: u32 = 0x115b8;
const ABMAP_TARGET_PULSE: u32 = 0x115c3;
const ABMAP_JOINED_MASK: u32 = 0x115c9;
const ABMAP_TILT: u32 = 0x115cb;
const ABMAP_FREE_MOVING: u32 = 0x115cd;
const ABMAP_PENDING_SLV: u32 = 0x1161c;
const ABMAP_MOVE_START: u32 = 0x11630;
const ABMAP_MOVE_TARGET: u32 = 0x11634;
const ABMAP_TEX_SET: u32 = 0x116a4;

/// Additional `g_AbmapPad` offsets for busy flags and panel queries.
const PAD_ITEM_TWEEN: u32 = 0x1a34; // panel 8 (`8 * 0x340`) + `0x34`
const PAD_MOVE_CONFIRM_SHOWN: u32 = 0x1d63; // panel 9 (`9 * 0x340`) + `0x23`
const PAD_QUIT_CONFIRM_SHOWN: u32 = 0x20a3; // panel 10 (`10 * 0x340`) + `0x23`
const PANEL_ITEM: u32 = 8;

/// Frozen binary contract constants for the extended board snapshot ("FXSB" v1).
pub const BOARD_MAGIC: [u8; 4] = *b"FXSB";
pub const BOARD_VERSION: u16 = 1;
pub const BOARD_BYTES: usize = 24576;
pub const MAX_CLUSTERS: usize = 128;
pub const MAX_NODES: usize = 1024;
pub const MAX_LINKS: usize = 1024;
pub const MAX_KINDS: usize = 130;
pub const MAX_SPHERES: usize = 32;
pub const MAX_CHARACTERS: usize = 7;

const BOARD_CHARACTERS_AT: usize = 80;
const BOARD_CLUSTERS_AT: usize = 192;
const BOARD_NODES_AT: usize = 1216;
const BOARD_LINKS_AT: usize = 13504;
const BOARD_KINDS_AT: usize = 21696;
const BOARD_SPHERES_AT: usize = 22736;
const BOARD_END_AT: usize = 23120;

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

/// One character's board state (16 bytes on the wire).
#[derive(Debug, Clone, Copy, PartialEq, Default)]
pub struct BoardCharacter {
    pub node: u16,
    pub slv_avail: u8,
    pub slv_spent: u8,
    pub world_x: f32,
    pub world_y: f32,
    pub radius: f32,
}

/// One cluster on the sphere grid (8 bytes on the wire).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct BoardCluster {
    pub x: i16,
    pub y: i16,
    pub maho_kind: u16,
}

/// One node on the sphere grid (12 bytes on the wire).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct BoardNode {
    pub x: i16,
    pub y: i16,
    pub kind: u16,
    pub cluster: u16,
    pub act_mask: u8,
    pub flags: u8,
    pub move_cost: u16,
}

/// One link between two nodes on the sphere grid (8 bytes on the wire).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct BoardLink {
    pub a: u16,
    pub b: u16,
    pub anchor: u16,
    pub travelled: u8,
    pub flags: u8,
}

/// One node kind record from `panel.bin` (8 bytes on the wire).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct BoardKind {
    pub bits: u16,
    pub command: u16,
    pub amount: u8,
    pub glyph: u8,
}

/// One sphere item record from `item.bin`, `sphere.bin`, and save inventory
/// (12 bytes on the wire).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct BoardSphere {
    pub item_id: u16,
    pub sphere_id: u8,
    pub count: u8,
    pub behaviour: u16,
    pub activates: u16,
    pub range: u8,
    pub special: u8,
}

/// One update's extended sphere grid board snapshot ("FXSB" v1).
/// Always stored on the heap (`Box<Board>`) so it never blows the stack.
#[derive(Debug, Clone, PartialEq)]
pub struct Board {
    pub update: u32,
    pub open: bool,
    pub grid_kind: u8,
    pub tex_set: u8,
    pub current_chr: u8,
    pub joined_mask: u8,
    pub zoom: u8,
    pub tilt: u8,
    pub fade_frame: u8,
    pub busy_flags: u8,
    pub cmd_panel_locked: u8,
    pub state_rva: u32,
    pub saved_state_rva: u32,
    pub cursor_node: u16,
    pub move_start: u16,
    pub move_target: u16,
    pub selected_sphere_item: u16,
    pub pending_slv: i32,
    pub cam_x: f32,
    pub cam_y: f32,
    pub cluster_count: u16,
    pub node_count: u16,
    pub link_count: u16,
    pub kind_count: u16,
    pub sphere_count: u16,
    pub characters: [BoardCharacter; MAX_CHARACTERS],
    pub clusters: [BoardCluster; MAX_CLUSTERS],
    pub nodes: [BoardNode; MAX_NODES],
    pub links: [BoardLink; MAX_LINKS],
    pub kinds: [BoardKind; MAX_KINDS],
    pub spheres: [BoardSphere; MAX_SPHERES],
}

impl Default for Board {
    fn default() -> Self {
        Self {
            update: 0,
            open: false,
            grid_kind: 0,
            tex_set: 0,
            current_chr: 0,
            joined_mask: 0,
            zoom: 0,
            tilt: 0,
            fade_frame: 0,
            busy_flags: 0,
            cmd_panel_locked: 0,
            state_rva: 0,
            saved_state_rva: 0,
            cursor_node: 0,
            move_start: 0,
            move_target: 0,
            selected_sphere_item: 0,
            pending_slv: 0,
            cam_x: 0.0,
            cam_y: 0.0,
            cluster_count: 0,
            node_count: 0,
            link_count: 0,
            kind_count: 0,
            sphere_count: 0,
            characters: [BoardCharacter::default(); MAX_CHARACTERS],
            clusters: [BoardCluster::default(); MAX_CLUSTERS],
            nodes: [BoardNode::default(); MAX_NODES],
            links: [BoardLink::default(); MAX_LINKS],
            kinds: [BoardKind::default(); MAX_KINDS],
            spheres: [BoardSphere::default(); MAX_SPHERES],
        }
    }
}

impl Board {
    /// Clears `self` into an empty closed board with `update`, doing O(1)
    /// work when already closed and empty.
    pub fn reset_closed(&mut self, update: u32) {
        let prev_clusters = usize::from(self.cluster_count).min(MAX_CLUSTERS);
        let prev_nodes = usize::from(self.node_count).min(MAX_NODES);
        let prev_links = usize::from(self.link_count).min(MAX_LINKS);
        let prev_kinds = usize::from(self.kind_count).min(MAX_KINDS);
        let prev_spheres = usize::from(self.sphere_count).min(MAX_SPHERES);
        self.update = update;
        if !self.open
            && prev_clusters == 0
            && prev_nodes == 0
            && prev_links == 0
            && prev_kinds == 0
            && prev_spheres == 0
        {
            return;
        }
        self.open = false;
        self.grid_kind = 0;
        self.tex_set = 0;
        self.current_chr = 0;
        self.joined_mask = 0;
        self.zoom = 0;
        self.tilt = 0;
        self.fade_frame = 0;
        self.busy_flags = 0;
        self.cmd_panel_locked = 0;
        self.state_rva = 0;
        self.saved_state_rva = 0;
        self.cursor_node = 0;
        self.move_start = 0;
        self.move_target = 0;
        self.selected_sphere_item = 0;
        self.pending_slv = 0;
        self.cam_x = 0.0;
        self.cam_y = 0.0;
        self.cluster_count = 0;
        self.node_count = 0;
        self.link_count = 0;
        self.kind_count = 0;
        self.sphere_count = 0;
        self.characters.fill(BoardCharacter::default());
        self.clusters[..prev_clusters].fill(BoardCluster::default());
        self.nodes[..prev_nodes].fill(BoardNode::default());
        self.links[..prev_links].fill(BoardLink::default());
        self.kinds[..prev_kinds].fill(BoardKind::default());
        self.spheres[..prev_spheres].fill(BoardSphere::default());
    }
}

struct ExcelSegment {
    first: u16,
    last: u16,
    stride: u16,
    data_len: u16,
    data_off: u32,
}

fn read_excel_segment<S: Source>(mem: &Overlay<'_, S>, table: u32) -> Option<ExcelSegment> {
    if table == 0 {
        return None;
    }
    let segs = mem.read::<i16>(table);
    if segs < 1 {
        return None;
    }
    let first = mem.read::<u16>(table.wrapping_add(8));
    let last = mem.read::<u16>(table.wrapping_add(10));
    let stride = mem.read::<u16>(table.wrapping_add(12));
    let data_len = mem.read::<u16>(table.wrapping_add(14));
    let data_off = mem.read::<u32>(table.wrapping_add(16));
    if stride == 0 || last < first {
        return None;
    }
    Some(ExcelSegment {
        first,
        last,
        stride,
        data_len,
        data_off,
    })
}

fn rebase_rva(ptr: u32) -> u32 {
    ptr.saturating_sub(IMAGE_BASE)
}

/// Reads the extended sphere grid board state of `update` from guest memory
/// into `b` (read-only via `Overlay`; zero work while the screen is closed).
pub fn read_board_into<S: Source>(source: &S, update: u32, b: &mut Board) {
    let mem = Overlay::new(source);
    let g = mem.read::<u32>(G_ABMAP);
    if g == 0 || mem.read::<u32>(G_ABMAP_RUNNING) == 0 {
        b.reset_closed(update);
        return;
    }

    let prev_clusters = usize::from(b.cluster_count).min(MAX_CLUSTERS);
    let prev_nodes = usize::from(b.node_count).min(MAX_NODES);
    let prev_links = usize::from(b.link_count).min(MAX_LINKS);
    let prev_kinds = usize::from(b.kind_count).min(MAX_KINDS);
    let prev_spheres = usize::from(b.sphere_count).min(MAX_SPHERES);

    b.update = update;
    b.open = true;

    let raw_kind = ((mem.read::<u32>(SAVE_MENU) >> 14) & 3) as u8;
    b.grid_kind = if raw_kind == 3 { 2 } else { raw_kind };
    b.tex_set = mem.read::<u32>(g.wrapping_add(ABMAP_TEX_SET)) as u8;
    b.current_chr = mem.read::<u8>(g.wrapping_add(ABMAP_CURRENT));
    b.joined_mask = mem.read::<u8>(g.wrapping_add(ABMAP_JOINED_MASK));
    b.zoom = mem.read::<u8>(g.wrapping_add(ABMAP_ZOOM));
    b.tilt = mem.read::<u8>(g.wrapping_add(ABMAP_TILT));
    b.fade_frame = mem.read::<u8>(g.wrapping_add(ABMAP_FADE_FRAME));

    let pad = mem.read::<u32>(G_ABMAP_PAD);
    b.state_rva = rebase_rva(mem.read::<u32>(g.wrapping_add(ABMAP_STATE)));
    b.saved_state_rva = rebase_rva(mem.read::<u32>(g.wrapping_add(ABMAP_SAVED_STATE)));

    let mut busy = 0u8;
    if b.saved_state_rva != 0 {
        busy |= 0x01;
    }
    if mem.read::<u8>(g.wrapping_add(ABMAP_FREE_MOVING)) != 0 {
        busy |= 0x02;
    }
    if pad != 0 && mem.read::<u32>(pad.wrapping_add(PAD_ITEM_TWEEN)) != 0 {
        busy |= 0x04;
    }
    if mem.read::<u16>(G_ABMAP_VFX_ACTIVE) != 0 {
        busy |= 0x08;
    }
    if mem.read::<u8>(g.wrapping_add(ABMAP_TARGET_PULSE)) == 1 {
        busy |= 0x10;
    }
    if pad != 0 && mem.read::<u8>(pad.wrapping_add(PAD_MOVE_CONFIRM_SHOWN)) != 0 {
        busy |= 0x20;
    }
    if pad != 0 && mem.read::<u8>(pad.wrapping_add(PAD_QUIT_CONFIRM_SHOWN)) != 0 {
        busy |= 0x40;
    }
    b.busy_flags = busy;

    b.cmd_panel_locked = if pad != 0 {
        let p7 = pad.wrapping_add(u32::try_from(PANEL_COMMAND).unwrap_or(0).wrapping_mul(PANEL_SIZE));
        let mut locked = 0u8;
        if mem.read::<u8>(p7.wrapping_add(PANEL_ENTRIES + 4)) != 0 {
            locked |= 0x01;
        }
        if mem.read::<u8>(p7.wrapping_add(PANEL_ENTRIES + PANEL_ENTRY + 4)) != 0 {
            locked |= 0x02;
        }
        locked
    } else {
        0
    };

    b.cursor_node = mem.read::<u16>(g.wrapping_add(ABMAP_CURSOR));
    b.move_start = mem.read::<u16>(g.wrapping_add(ABMAP_MOVE_START));
    b.move_target = mem.read::<u16>(g.wrapping_add(ABMAP_MOVE_TARGET));

    b.selected_sphere_item = if pad != 0 {
        let p8 = pad.wrapping_add(PANEL_ITEM.wrapping_mul(PANEL_SIZE));
        let cursor = mem.read::<i16>(p8.wrapping_add(PANEL_CURSOR));
        let count = mem.read::<i16>(p8.wrapping_add(PANEL_COUNT));
        if 0 <= cursor && cursor < count.min(MAX_ENTRIES as i16) {
            let idx = u32::try_from(cursor).unwrap_or(0);
            mem.read::<u16>(
                p8.wrapping_add(PANEL_ENTRIES)
                    .wrapping_add(idx.wrapping_mul(PANEL_ENTRY))
                    .wrapping_add(8),
            )
        } else {
            0
        }
    } else {
        0
    };

    b.pending_slv = mem.read::<i32>(g.wrapping_add(ABMAP_PENDING_SLV));
    b.cam_x = f32::from_bits(mem.read::<u32>(g.wrapping_add(ABMAP_CAM_X)));
    b.cam_y = f32::from_bits(mem.read::<u32>(g.wrapping_add(ABMAP_CAM_Y)));

    for (chr, out) in b.characters.iter_mut().enumerate() {
        let c = u32::try_from(chr).unwrap_or(0);
        let ab = c.wrapping_mul(ABMAP_CHR_STRIDE);
        let ply = G_PLY_SAVE.wrapping_add(c.wrapping_mul(PLY_SAVE_STRIDE));
        out.node = mem.read::<u16>(g.wrapping_add(ABMAP_CHR_NODE).wrapping_add(ab));
        out.slv_avail = mem.read::<u8>(ply.wrapping_add(PLY_SAVE_SLV_AVAIL));
        out.slv_spent = mem.read::<u8>(ply.wrapping_add(PLY_SAVE_SLV_SPENT));
        out.world_x = f32::from_bits(mem.read::<u32>(g.wrapping_add(ABMAP_CHR_BASE).wrapping_add(ab)));
        out.world_y = f32::from_bits(
            mem.read::<u32>(g.wrapping_add(ABMAP_CHR_BASE + 4).wrapping_add(ab)),
        );
        out.radius = f32::from_bits(mem.read::<u32>(g.wrapping_add(ABMAP_CHR_RADIUS).wrapping_add(ab)));
    }

    let cluster_count = usize::try_from(mem.read::<i16>(g).clamp(0, MAX_CLUSTERS as i16)).unwrap_or(0);
    b.cluster_count = u16::try_from(cluster_count).unwrap_or(0);
    for (i, cl) in b.clusters.iter_mut().enumerate().take(cluster_count) {
        let src = g
            .wrapping_add(ABMAP_CLUSTERS)
            .wrapping_add(u32::try_from(i).unwrap_or(0).wrapping_mul(ABMAP_CLUSTER_SIZE));
        cl.x = mem.read::<i16>(src);
        cl.y = mem.read::<i16>(src.wrapping_add(2));
        cl.maho_kind = mem.read::<u16>(src.wrapping_add(6));
    }
    if cluster_count < prev_clusters {
        b.clusters[cluster_count..prev_clusters].fill(BoardCluster::default());
    }

    let node_count =
        usize::try_from(mem.read::<i16>(g.wrapping_add(2)).clamp(0, MAX_NODES as i16)).unwrap_or(0);
    b.node_count = u16::try_from(node_count).unwrap_or(0);
    for (i, nd) in b.nodes.iter_mut().enumerate().take(node_count) {
        let src = g
            .wrapping_add(ABMAP_NODES)
            .wrapping_add(u32::try_from(i).unwrap_or(0).wrapping_mul(ABMAP_NODE));
        nd.x = mem.read::<i16>(src);
        nd.y = mem.read::<i16>(src.wrapping_add(2));
        nd.kind = mem.read::<u16>(src.wrapping_add(6));
        nd.cluster = mem.read::<u16>(src.wrapping_add(8));
        nd.act_mask = mem.read::<u8>(src.wrapping_add(0x21));
        nd.flags = mem.read::<u8>(src.wrapping_add(0x22));
        nd.move_cost = mem.read::<u16>(src.wrapping_add(0x24));
    }
    if node_count < prev_nodes {
        b.nodes[node_count..prev_nodes].fill(BoardNode::default());
    }

    let link_count =
        usize::try_from(mem.read::<i16>(g.wrapping_add(4)).clamp(0, MAX_LINKS as i16)).unwrap_or(0);
    b.link_count = u16::try_from(link_count).unwrap_or(0);
    for (j, lk) in b.links.iter_mut().enumerate().take(link_count) {
        let src = g
            .wrapping_add(ABMAP_LINKS)
            .wrapping_add(u32::try_from(j).unwrap_or(0).wrapping_mul(ABMAP_LINK_SIZE));
        lk.a = mem.read::<u16>(src);
        lk.b = mem.read::<u16>(src.wrapping_add(2));
        lk.anchor = mem.read::<u16>(src.wrapping_add(4));
        lk.travelled = mem.read::<u8>(src.wrapping_add(0xc));
        lk.flags = mem.read::<u8>(src.wrapping_add(0xe));
    }
    if link_count < prev_links {
        b.links[link_count..prev_links].fill(BoardLink::default());
    }

    let mut kind_count = 0usize;
    let panel_table = mem.read::<u32>(NODE_EXCEL_TABLE);
    if let Some(pseg) = read_excel_segment(&mem, panel_table)
        && pseg.first == 0
        && pseg.stride >= 0x18
        && usize::from(pseg.last) < MAX_KINDS
    {
        kind_count = (usize::from(pseg.last) + 1).min(MAX_KINDS);
        let stride = u32::from(pseg.stride);
        let base = panel_table.wrapping_add(pseg.data_off);
        for (k, kd) in b.kinds.iter_mut().enumerate().take(kind_count) {
            let rec = base.wrapping_add(u32::try_from(k).unwrap_or(0).wrapping_mul(stride));
            kd.bits = mem.read::<u16>(rec.wrapping_add(0x10));
            kd.command = mem.read::<u16>(rec.wrapping_add(0x12));
            kd.amount = mem.read::<u8>(rec.wrapping_add(0x14));
            kd.glyph = mem.read::<u8>(rec.wrapping_add(0x16));
        }
    }
    b.kind_count = u16::try_from(kind_count).unwrap_or(0);
    if kind_count < prev_kinds {
        b.kinds[kind_count..prev_kinds].fill(BoardKind::default());
    }

    let mut held = [0u8; SAVE_ITEM_SLOTS as usize];
    for slot in 0..SAVE_ITEM_SLOTS {
        let id = mem.read::<u16>(G_SAVE_ITEM_IDS.wrapping_add(slot.wrapping_mul(2)));
        if (ITEM_ID_BASE..=ITEM_ID_BASE + (SAVE_ITEM_SLOTS as u16) - 1).contains(&id) {
            let cnt = mem.read::<u8>(G_SAVE_ITEM_COUNTS.wrapping_add(slot));
            let idx = usize::from(id - ITEM_ID_BASE);
            held[idx] = held[idx].saturating_add(cnt);
        }
    }

    let mut sphere_count = 0usize;
    let item_table = mem.read::<u32>(G_KERNEL_ITEM);
    let sphere_table = mem.read::<u32>(G_ABMAP_ITEM_EXCEL);
    if let (Some(iseg), Some(sseg)) = (
        read_excel_segment(&mem, item_table),
        read_excel_segment(&mem, sphere_table),
    ) && iseg.stride == 0x60
        && sseg.stride >= 0x10
    {
        let item_data_recs = usize::from(iseg.data_len) / usize::from(iseg.stride);
        let item_range_recs = usize::from(iseg.last - iseg.first) + 1;
        let item_recs = item_data_recs.min(item_range_recs);
        let sphere_data_recs = usize::from(sseg.data_len) / usize::from(sseg.stride);
        let sphere_range_recs = usize::from(sseg.last - sseg.first) + 1;
        let sphere_recs = sphere_data_recs.min(sphere_range_recs);
        let item_base = item_table.wrapping_add(iseg.data_off);
        let sphere_base = sphere_table.wrapping_add(sseg.data_off);
        let item_stride = u32::from(iseg.stride);
        let sphere_stride = u32::from(sseg.stride);
        for (idx, &held_count) in held.iter().enumerate() {
            if sphere_count >= MAX_SPHERES {
                break;
            }
            if idx < usize::from(iseg.first) {
                continue;
            }
            let irel = idx - usize::from(iseg.first);
            if irel >= item_recs {
                break;
            }
            let irec = item_base.wrapping_add(u32::try_from(irel).unwrap_or(0).wrapping_mul(item_stride));
            let sphere_id = mem.read::<u8>(irec.wrapping_add(0x5d));
            if sphere_id == 0xff {
                continue;
            }
            let sid = u16::from(sphere_id);
            if sid < sseg.first {
                continue;
            }
            let srel = usize::from(sid - sseg.first);
            if srel >= sphere_recs {
                continue;
            }
            let srec =
                sphere_base.wrapping_add(u32::try_from(srel).unwrap_or(0).wrapping_mul(sphere_stride));
            b.spheres[sphere_count] = BoardSphere {
                item_id: ITEM_ID_BASE + u16::try_from(idx).unwrap_or(0),
                sphere_id,
                count: held_count,
                behaviour: mem.read::<u16>(srec.wrapping_add(0x8)),
                activates: mem.read::<u16>(srec.wrapping_add(0xa)),
                range: mem.read::<u8>(srec.wrapping_add(0xc)),
                special: mem.read::<u8>(srec.wrapping_add(0xd)),
            };
            sphere_count += 1;
        }
    }
    b.sphere_count = u16::try_from(sphere_count).unwrap_or(0);
    if sphere_count < prev_spheres {
        b.spheres[sphere_count..prev_spheres].fill(BoardSphere::default());
    }
}

/// Reads the extended sphere grid board state of `update` into a newly
/// heap-allocated [`Board`].
#[allow(dead_code)]
#[must_use]
pub fn read_board<S: Source>(source: &S, update: u32) -> Box<Board> {
    let mut b = Box::new(Board::default());
    read_board_into(source, update, &mut b);
    b
}

#[inline]
fn put_u16(out: &mut [u8], at: usize, v: u16) {
    out[at..at + 2].copy_from_slice(&v.to_le_bytes());
}

#[inline]
fn put_i16(out: &mut [u8], at: usize, v: i16) {
    out[at..at + 2].copy_from_slice(&v.to_le_bytes());
}

#[inline]
fn put_u32(out: &mut [u8], at: usize, v: u32) {
    out[at..at + 4].copy_from_slice(&v.to_le_bytes());
}

#[inline]
fn put_i32(out: &mut [u8], at: usize, v: i32) {
    out[at..at + 4].copy_from_slice(&v.to_le_bytes());
}

#[inline]
fn put_f32(out: &mut [u8], at: usize, v: f32) {
    out[at..at + 4].copy_from_slice(&v.to_bits().to_le_bytes());
}

/// Encodes `b` into `out` as the frozen `"FXSB"` v1 record (`BOARD_BYTES`
/// bytes, little-endian; `native/include/ffx_unity_sphere_grid.h`).
pub fn encode_board_into(b: &Board, out: &mut [u8; BOARD_BYTES]) {
    out.fill(0);

    let cluster_count = usize::from(b.cluster_count).min(MAX_CLUSTERS);
    let node_count = usize::from(b.node_count).min(MAX_NODES);
    let link_count = usize::from(b.link_count).min(MAX_LINKS);
    let kind_count = usize::from(b.kind_count).min(MAX_KINDS);
    let sphere_count = usize::from(b.sphere_count).min(MAX_SPHERES);

    // Header (0..80)
    out[0..4].copy_from_slice(&BOARD_MAGIC);
    put_u16(out, 4, BOARD_VERSION);
    put_u32(out, 6, u32::try_from(BOARD_BYTES).unwrap_or(0));
    put_u32(out, 10, b.update);
    out[14] = u8::from(b.open);
    out[15] = b.grid_kind;
    out[16] = b.tex_set;
    out[17] = b.current_chr;
    out[18] = b.joined_mask;
    out[19] = b.zoom;
    out[20] = b.tilt;
    out[21] = b.fade_frame;
    out[22] = b.busy_flags;
    out[23] = b.cmd_panel_locked;
    put_u32(out, 24, b.state_rva);
    put_u32(out, 28, b.saved_state_rva);
    put_u16(out, 32, b.cursor_node);
    put_u16(out, 34, b.move_start);
    put_u16(out, 36, b.move_target);
    put_u16(out, 38, b.selected_sphere_item);
    put_i32(out, 40, b.pending_slv);
    put_f32(out, 44, b.cam_x);
    put_f32(out, 48, b.cam_y);
    put_u16(out, 52, u16::try_from(cluster_count).unwrap_or(0));
    put_u16(out, 54, u16::try_from(node_count).unwrap_or(0));
    put_u16(out, 56, u16::try_from(link_count).unwrap_or(0));
    put_u16(out, 58, u16::try_from(kind_count).unwrap_or(0));
    put_u16(out, 60, u16::try_from(sphere_count).unwrap_or(0));

    // Characters (80..192: 7 x 16)
    for (chr, c) in b.characters.iter().enumerate() {
        let base = BOARD_CHARACTERS_AT + chr * 16;
        put_u16(out, base, c.node);
        out[base + 2] = c.slv_avail;
        out[base + 3] = c.slv_spent;
        put_f32(out, base + 4, c.world_x);
        put_f32(out, base + 8, c.world_y);
        put_f32(out, base + 12, c.radius);
    }

    // Clusters (192..1216: 128 x 8)
    for (i, cl) in b.clusters.iter().take(cluster_count).enumerate() {
        let base = BOARD_CLUSTERS_AT + i * 8;
        put_i16(out, base, cl.x);
        put_i16(out, base + 2, cl.y);
        put_u16(out, base + 4, cl.maho_kind);
    }

    // Nodes (1216..13504: 1024 x 12)
    for (i, nd) in b.nodes.iter().take(node_count).enumerate() {
        let base = BOARD_NODES_AT + i * 12;
        put_i16(out, base, nd.x);
        put_i16(out, base + 2, nd.y);
        put_u16(out, base + 4, nd.kind);
        put_u16(out, base + 6, nd.cluster);
        out[base + 8] = nd.act_mask;
        out[base + 9] = nd.flags;
        put_u16(out, base + 10, nd.move_cost);
    }

    // Links (13504..21696: 1024 x 8)
    for (j, lk) in b.links.iter().take(link_count).enumerate() {
        let base = BOARD_LINKS_AT + j * 8;
        put_u16(out, base, lk.a);
        put_u16(out, base + 2, lk.b);
        put_u16(out, base + 4, lk.anchor);
        out[base + 6] = lk.travelled;
        out[base + 7] = lk.flags;
    }

    // Node Kinds (21696..22736: 130 x 8)
    for (k, kd) in b.kinds.iter().take(kind_count).enumerate() {
        let base = BOARD_KINDS_AT + k * 8;
        put_u16(out, base, kd.bits);
        put_u16(out, base + 2, kd.command);
        out[base + 4] = kd.amount;
        out[base + 5] = kd.glyph;
    }

    // Spheres (22736..23120: 32 x 12)
    for (s, sp) in b.spheres.iter().take(sphere_count).enumerate() {
        let base = BOARD_SPHERES_AT + s * 12;
        put_u16(out, base, sp.item_id);
        out[base + 2] = sp.sphere_id;
        out[base + 3] = sp.count;
        put_u16(out, base + 4, sp.behaviour);
        put_u16(out, base + 6, sp.activates);
        out[base + 8] = sp.range;
        out[base + 9] = sp.special;
    }

    debug_assert_eq!(BOARD_CHARACTERS_AT + MAX_CHARACTERS * 16, BOARD_CLUSTERS_AT);
    debug_assert_eq!(BOARD_CLUSTERS_AT + MAX_CLUSTERS * 8, BOARD_NODES_AT);
    debug_assert_eq!(BOARD_NODES_AT + MAX_NODES * 12, BOARD_LINKS_AT);
    debug_assert_eq!(BOARD_LINKS_AT + MAX_LINKS * 8, BOARD_KINDS_AT);
    debug_assert_eq!(BOARD_KINDS_AT + MAX_KINDS * 8, BOARD_SPHERES_AT);
    debug_assert_eq!(BOARD_SPHERES_AT + MAX_SPHERES * 12, BOARD_END_AT);
}

/// Encodes `b` into a newly heap-allocated `BOARD_BYTES`-byte buffer.
#[allow(dead_code)]
#[must_use]
pub fn encode_board(b: &Board) -> Vec<u8> {
    let mut out = vec![0u8; BOARD_BYTES];
    let arr: &mut [u8; BOARD_BYTES] = out.as_mut_slice().try_into().expect("BOARD_BYTES length");
    encode_board_into(b, arr);
    out
}

fn newest() -> &'static Mutex<Window> {
    static W: OnceLock<Mutex<Window>> = OnceLock::new();
    W.get_or_init(Mutex::default)
}

fn newest_board() -> &'static Mutex<Box<Board>> {
    static B: OnceLock<Mutex<Box<Board>>> = OnceLock::new();
    B.get_or_init(|| Mutex::new(Box::new(Board::default())))
}

fn encode_scratch() -> &'static Mutex<Box<[u8; BOARD_BYTES]>> {
    static ENC: OnceLock<Mutex<Box<[u8; BOARD_BYTES]>>> = OnceLock::new();
    ENC.get_or_init(|| {
        let boxed: Box<[u8; BOARD_BYTES]> = vec![0u8; BOARD_BYTES]
            .into_boxed_slice()
            .try_into()
            .expect("BOARD_BYTES length");
        Mutex::new(boxed)
    })
}

/// The newest update's window.
#[must_use]
pub fn window() -> Window {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

/// Encodes the newest update's board into a reusable heap buffer and passes it
/// to `f` (zero per-call heap allocation, zero large stack array).
pub fn with_newest_board_encoded(f: impl FnOnce(&[u8; BOARD_BYTES])) {
    let mut enc = encode_scratch().lock().unwrap_or_else(PoisonError::into_inner);
    {
        let guard = newest_board().lock().unwrap_or_else(PoisonError::into_inner);
        encode_board_into(&guard, &mut enc);
    }
    f(&enc);
}

/// Registers the observer that reads each update's panel and board state.
pub fn observe(shared: &Arc<Shared>) {
    newest_board()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .reset_closed(0);
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    let scratch = Mutex::new(Box::new(Board::default()));
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mem = Overlay::new(&arena);
        let running = mem.read::<u32>(G_ABMAP) != 0 && mem.read::<u32>(G_ABMAP_RUNNING) != 0;
        if !running {
            *newest().lock().unwrap_or_else(PoisonError::into_inner) = Window {
                update: snap.update,
                ..Window::default()
            };
            newest_board()
                .lock()
                .unwrap_or_else(PoisonError::into_inner)
                .reset_closed(snap.update);
            return;
        }
        let w = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
            .unwrap_or(Window {
                update: snap.update,
                ..Window::default()
            });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = w;

        let mut sb = scratch.lock().unwrap_or_else(PoisonError::into_inner);
        let ok = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read_board_into(&arena, snap.update, &mut sb);
        }));
        if ok.is_err() {
            sb.reset_closed(snap.update);
        }
        let mut guard = newest_board().lock().unwrap_or_else(PoisonError::into_inner);
        std::mem::swap(&mut *guard, &mut *sb);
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

    const ITEM_TABLE: u32 = 0x0400_0000;
    const SPHERE_TABLE: u32 = 0x0500_0000;

    fn board_fixture() -> Fake {
        let f = Fake::default();
        f.put(G_ABMAP, &G.to_le_bytes());
        f.put(G_ABMAP_RUNNING, &1u32.to_le_bytes());
        f.put(G_ABMAP_PAD, &PAD.to_le_bytes());
        // grid_kind raw = 2 (Expert) in bits 14..15
        f.put(SAVE_MENU, &(2u32 << 14).to_le_bytes());
        f.put(G + ABMAP_TEX_SET, &2u32.to_le_bytes());
        f.put(G + ABMAP_CURRENT, &[3]);
        f.put(G + ABMAP_JOINED_MASK, &[0x7f]);
        f.put(G + ABMAP_ZOOM, &[2]);
        f.put(G + ABMAP_TILT, &[1]);
        f.put(G + ABMAP_FADE_FRAME, &[15]);

        // State RVAs and all 7 busy flags
        f.put(G + ABMAP_STATE, &(IMAGE_BASE + 0x0065_9990).to_le_bytes());
        f.put(G + ABMAP_SAVED_STATE, &(IMAGE_BASE + 0x0065_9e80).to_le_bytes());
        f.put(G + ABMAP_FREE_MOVING, &[1]);
        f.put(PAD + PAD_ITEM_TWEEN, &1u32.to_le_bytes());
        f.put(G_ABMAP_VFX_ACTIVE, &3u16.to_le_bytes());
        f.put(G + ABMAP_TARGET_PULSE, &[1]);
        f.put(PAD + PAD_MOVE_CONFIRM_SHOWN, &[1]);
        f.put(PAD + PAD_QUIT_CONFIRM_SHOWN, &[1]);

        // Panel 7 closed (PAD_OPEN = -1), but Move unlocked (0) and Use locked (1)
        f.put(PAD + PAD_OPEN, &(-1i16).to_le_bytes());
        let p7 = PAD + PANEL_SIZE * 7;
        f.put(p7 + PANEL_ENTRIES + 4, &[0]);
        f.put(p7 + PANEL_ENTRIES + PANEL_ENTRY + 4, &[1]);

        // Panel 8 (item list): count = 4, cursor = 2 -> item_id 0x2047
        let p8 = PAD + PANEL_SIZE * PANEL_ITEM;
        f.put(p8 + PANEL_CURSOR, &2i16.to_le_bytes());
        f.put(p8 + PANEL_COUNT, &4i16.to_le_bytes());
        f.put(p8 + PANEL_ENTRIES + 2 * PANEL_ENTRY + 8, &0x2047u16.to_le_bytes());

        f.put(G + ABMAP_CURSOR, &42u16.to_le_bytes());
        f.put(G + ABMAP_MOVE_START, &10u16.to_le_bytes());
        f.put(G + ABMAP_MOVE_TARGET, &42u16.to_le_bytes());
        f.put(G + ABMAP_PENDING_SLV, &(-3i32).to_le_bytes());
        f.put(G + ABMAP_CAM_X, &(-123.5f32).to_bits().to_le_bytes());
        f.put(G + ABMAP_CAM_Y, &456.25f32.to_bits().to_le_bytes());

        // Characters 0..7
        for chr in 0..7u32 {
            let ab = chr * ABMAP_CHR_STRIDE;
            f.put(G + ABMAP_CHR_NODE + ab, &(100 + chr as u16).to_le_bytes());
            f.put(G + ABMAP_CHR_BASE + ab, &(10.5f32 + chr as f32).to_bits().to_le_bytes());
            f.put(G + ABMAP_CHR_BASE + 4 + ab, &(-20.25f32 - chr as f32).to_bits().to_le_bytes());
            f.put(G + ABMAP_CHR_RADIUS + ab, &(14.0f32 + chr as f32).to_bits().to_le_bytes());
            let ply = G_PLY_SAVE + chr * PLY_SAVE_STRIDE;
            f.put(ply + PLY_SAVE_SLV_AVAIL, &[5 + chr as u8]);
            f.put(ply + PLY_SAVE_SLV_SPENT, &[20 + chr as u8]);
        }

        // 2 clusters
        f.put(G, &2i16.to_le_bytes());
        let cl0 = G + ABMAP_CLUSTERS;
        f.put(cl0, &(-300i16).to_le_bytes());
        f.put(cl0 + 2, &150i16.to_le_bytes());
        f.put(cl0 + 6, &4u16.to_le_bytes());
        let cl1 = G + ABMAP_CLUSTERS + ABMAP_CLUSTER_SIZE;
        f.put(cl1, &600i16.to_le_bytes());
        f.put(cl1 + 2, &(-450i16).to_le_bytes());
        f.put(cl1 + 6, &9u16.to_le_bytes());

        // 3 nodes
        f.put(G + 2, &3i16.to_le_bytes());
        let nd0 = G + ABMAP_NODES;
        f.put(nd0, &(-12i16).to_le_bytes());
        f.put(nd0 + 2, &34i16.to_le_bytes());
        f.put(nd0 + 6, &1u16.to_le_bytes());
        f.put(nd0 + 8, &0u16.to_le_bytes());
        f.put(nd0 + 0x21, &[0x05]);
        f.put(nd0 + 0x22, &[0x82]);
        f.put(nd0 + 0x24, &3u16.to_le_bytes());

        let nd2 = G + ABMAP_NODES + 2 * ABMAP_NODE;
        f.put(nd2, &789i16.to_le_bytes());
        f.put(nd2 + 2, &(-987i16).to_le_bytes());
        f.put(nd2 + 6, &2u16.to_le_bytes());
        f.put(nd2 + 8, &1u16.to_le_bytes());
        f.put(nd2 + 0x21, &[0x7f]);
        f.put(nd2 + 0x22, &[0x04]);
        f.put(nd2 + 0x24, &0xffffu16.to_le_bytes());

        // 2 links (with anchor, travelled, flags)
        f.put(G + 4, &2i16.to_le_bytes());
        let lk0 = G + ABMAP_LINKS;
        f.put(lk0, &0u16.to_le_bytes());
        f.put(lk0 + 2, &1u16.to_le_bytes());
        f.put(lk0 + 4, &0xffffu16.to_le_bytes());
        f.put(lk0 + 0xc, &[0x03]);
        f.put(lk0 + 0xe, &[0x11]);

        let lk1 = G + ABMAP_LINKS + ABMAP_LINK_SIZE;
        f.put(lk1, &1u16.to_le_bytes());
        f.put(lk1 + 2, &2u16.to_le_bytes());
        f.put(lk1 + 4, &0u16.to_le_bytes());
        f.put(lk1 + 0xc, &[0x40]);
        f.put(lk1 + 0xe, &[0x02]);

        // panel.bin: 3 kinds (first 0, last 2, stride 0x18, data_off 0x40)
        f.put(NODE_EXCEL_TABLE, &TABLE.to_le_bytes());
        f.put(TABLE, &1i16.to_le_bytes());
        f.put(TABLE + 8, &0u16.to_le_bytes());
        f.put(TABLE + 10, &2u16.to_le_bytes());
        f.put(TABLE + 12, &0x18u16.to_le_bytes());
        f.put(TABLE + 14, &(3u16 * 0x18).to_le_bytes());
        f.put(TABLE + 16, &0x40u32.to_le_bytes());
        // kind 1: Strength +4
        let k1 = TABLE + 0x40 + 0x18;
        f.put(k1 + 0x10, &0x0001u16.to_le_bytes());
        f.put(k1 + 0x12, &0x3012u16.to_le_bytes());
        f.put(k1 + 0x14, &[4]);
        f.put(k1 + 0x16, &[7]);
        // kind 2: Ability node
        let k2 = TABLE + 0x40 + 2 * 0x18;
        f.put(k2 + 0x10, &0x0010u16.to_le_bytes());
        f.put(k2 + 0x12, &0x3055u16.to_le_bytes());
        f.put(k2 + 0x14, &[0]);
        f.put(k2 + 0x16, &[12]);

        // item.bin: 5 items (first 0, last 4, stride 0x60, data_len 5*0x60, data_off 0x40)
        f.put(G_KERNEL_ITEM, &ITEM_TABLE.to_le_bytes());
        f.put(ITEM_TABLE, &1i16.to_le_bytes());
        f.put(ITEM_TABLE + 8, &0u16.to_le_bytes());
        f.put(ITEM_TABLE + 10, &4u16.to_le_bytes());
        f.put(ITEM_TABLE + 12, &0x60u16.to_le_bytes());
        f.put(ITEM_TABLE + 14, &(5u16 * 0x60).to_le_bytes());
        f.put(ITEM_TABLE + 16, &0x40u32.to_le_bytes());
        // Default all 5 items to non-sphere (0xff)
        for idx in 0..5u32 {
            f.put(ITEM_TABLE + 0x40 + idx * 0x60 + 0x5d, &[0xff]);
        }
        // Item 0x2001 -> sphere_id 0 (held in two slots summing to 255 saturated)
        f.put(ITEM_TABLE + 0x40 + 0x60 + 0x5d, &[0]);
        // Item 0x2003 -> sphere_id 1 (not held, count = 0)
        f.put(ITEM_TABLE + 0x40 + 3 * 0x60 + 0x5d, &[1]);
        // Item 0x2004 -> sphere_id 9 (out of bounds of sphere.bin, must be skipped)
        f.put(ITEM_TABLE + 0x40 + 4 * 0x60 + 0x5d, &[9]);

        // sphere.bin: 2 spheres (first 0, last 1, stride 0x10, data_len 2*0x10, data_off 0x40)
        f.put(G_ABMAP_ITEM_EXCEL, &SPHERE_TABLE.to_le_bytes());
        f.put(SPHERE_TABLE, &1i16.to_le_bytes());
        f.put(SPHERE_TABLE + 8, &0u16.to_le_bytes());
        f.put(SPHERE_TABLE + 10, &1u16.to_le_bytes());
        f.put(SPHERE_TABLE + 12, &0x10u16.to_le_bytes());
        f.put(SPHERE_TABLE + 14, &(2u16 * 0x10).to_le_bytes());
        f.put(SPHERE_TABLE + 16, &0x40u32.to_le_bytes());
        // sphere 0: Power Sphere-like
        let s0 = SPHERE_TABLE + 0x40;
        f.put(s0 + 0x8, &0x0001u16.to_le_bytes());
        f.put(s0 + 0xa, &0x000fu16.to_le_bytes());
        f.put(s0 + 0xc, &[0x00]);
        f.put(s0 + 0xd, &[0x00]);
        // sphere 1: Warp Sphere-like
        let s1 = SPHERE_TABLE + 0x40 + 0x10;
        f.put(s1 + 0x8, &0x0004u16.to_le_bytes());
        f.put(s1 + 0xa, &0x0000u16.to_le_bytes());
        f.put(s1 + 0xc, &[0x20]);
        f.put(s1 + 0xd, &[0x05]);

        // Save inventory: duplicate slots for 0x2001 (200 + 80 -> saturates to 255),
        // plus an ignored out-of-range item id 0x3000.
        f.put(G_SAVE_ITEM_IDS, &0x2001u16.to_le_bytes());
        f.put(G_SAVE_ITEM_COUNTS, &[200]);
        f.put(G_SAVE_ITEM_IDS + 2, &0x3000u16.to_le_bytes());
        f.put(G_SAVE_ITEM_COUNTS + 1, &[99]);
        f.put(G_SAVE_ITEM_IDS + 4, &0x2001u16.to_le_bytes());
        f.put(G_SAVE_ITEM_COUNTS + 2, &[80]);

        f
    }

    #[test]
    fn board_reads_header_characters_clusters_nodes_links_kinds_and_spheres() {
        let f = board_fixture();
        let b = read_board(&f, 999);
        assert_eq!(b.update, 999);
        assert!(b.open);
        assert_eq!(b.grid_kind, 2);
        assert_eq!(b.tex_set, 2);
        assert_eq!(b.current_chr, 3);
        assert_eq!(b.joined_mask, 0x7f);
        assert_eq!(b.zoom, 2);
        assert_eq!(b.tilt, 1);
        assert_eq!(b.fade_frame, 15);
        assert_eq!(b.busy_flags, 0x7f, "all 7 busy flags set");
        assert_eq!(b.cmd_panel_locked, 0x02, "Use locked, Move unlocked even with panel 7 closed");
        assert_eq!(b.state_rva, 0x0065_9990);
        assert_eq!(b.saved_state_rva, 0x0065_9e80);
        assert_eq!(b.cursor_node, 42);
        assert_eq!(b.move_start, 10);
        assert_eq!(b.move_target, 42);
        assert_eq!(b.selected_sphere_item, 0x2047);
        assert_eq!(b.pending_slv, -3);
        assert_eq!(b.cam_x.to_bits(), (-123.5f32).to_bits());
        assert_eq!(b.cam_y.to_bits(), 456.25f32.to_bits());

        for (chr, &c) in b.characters.iter().enumerate() {
            assert_eq!(c.node, 100 + chr as u16);
            assert_eq!(c.slv_avail, 5 + chr as u8);
            assert_eq!(c.slv_spent, 20 + chr as u8);
            assert_eq!(c.world_x.to_bits(), (10.5f32 + chr as f32).to_bits());
            assert_eq!(c.world_y.to_bits(), (-20.25f32 - chr as f32).to_bits());
            assert_eq!(c.radius.to_bits(), (14.0f32 + chr as f32).to_bits());
        }

        assert_eq!(b.cluster_count, 2);
        assert_eq!(b.clusters[0], BoardCluster { x: -300, y: 150, maho_kind: 4 });
        assert_eq!(b.clusters[1], BoardCluster { x: 600, y: -450, maho_kind: 9 });

        assert_eq!(b.node_count, 3);
        assert_eq!(
            b.nodes[0],
            BoardNode { x: -12, y: 34, kind: 1, cluster: 0, act_mask: 0x05, flags: 0x82, move_cost: 3 }
        );
        assert_eq!(
            b.nodes[2],
            BoardNode { x: 789, y: -987, kind: 2, cluster: 1, act_mask: 0x7f, flags: 0x04, move_cost: 0xffff }
        );

        assert_eq!(b.link_count, 2);
        assert_eq!(
            b.links[0],
            BoardLink { a: 0, b: 1, anchor: 0xffff, travelled: 0x03, flags: 0x11 }
        );
        assert_eq!(
            b.links[1],
            BoardLink { a: 1, b: 2, anchor: 0, travelled: 0x40, flags: 0x02 }
        );

        assert_eq!(b.kind_count, 3);
        assert_eq!(b.kinds[1], BoardKind { bits: 0x0001, command: 0x3012, amount: 4, glyph: 7 });
        assert_eq!(b.kinds[2], BoardKind { bits: 0x0010, command: 0x3055, amount: 0, glyph: 12 });

        assert_eq!(b.sphere_count, 2);
        assert_eq!(
            b.spheres[0],
            BoardSphere {
                item_id: 0x2001,
                sphere_id: 0,
                count: 255,
                behaviour: 0x0001,
                activates: 0x000f,
                range: 0x00,
                special: 0x00,
            }
        );
        assert_eq!(
            b.spheres[1],
            BoardSphere {
                item_id: 0x2003,
                sphere_id: 1,
                count: 0,
                behaviour: 0x0004,
                activates: 0x0000,
                range: 0x20,
                special: 0x05,
            }
        );

        // Verify grid_kind == 3 clamps to 2, target_pulse == 2 clears bit 4,
        // and state pointer < IMAGE_BASE becomes 0 (clearing busy bit 0).
        f.put(SAVE_MENU, &(3u32 << 14).to_le_bytes());
        f.put(G + ABMAP_TARGET_PULSE, &[2]);
        f.put(G + ABMAP_SAVED_STATE, &0x0012_3456u32.to_le_bytes());
        f.put(PAD + PANEL_SIZE * 7 + PANEL_ENTRIES + 4, &[1]);
        let b2 = read_board(&f, 1000);
        assert_eq!(b2.grid_kind, 2, "raw grid_kind 3 maps to 2");
        assert_eq!(b2.saved_state_rva, 0);
        assert_eq!(b2.busy_flags, 0x7f & !0x01 & !0x10, "saved_state=0 and pulse!=1 clear bits 0 and 4");
        assert_eq!(b2.cmd_panel_locked, 0x03, "both Move and Use locked");
    }

    #[test]
    fn board_closed_when_not_running_or_null_abmap_and_reused_board_clears() {
        let f = board_fixture();
        let mut reused = read_board(&f, 10);
        assert!(reused.open);
        assert_eq!(reused.node_count, 3);

        // g_AbmapRunning == 0 -> empty closed board, update preserved
        f.put(G_ABMAP_RUNNING, &0u32.to_le_bytes());
        read_board_into(&f, 11, &mut reused);
        assert_eq!(reused.update, 11);
        assert!(!reused.open);
        assert_eq!(reused.cluster_count, 0);
        assert_eq!(reused.node_count, 0);
        assert_eq!(reused.link_count, 0);
        assert_eq!(reused.kind_count, 0);
        assert_eq!(reused.sphere_count, 0);
        assert_eq!(reused.nodes[0], BoardNode::default());
        assert_eq!(reused.characters[0], BoardCharacter::default());

        // g_Abmap == 0 -> empty closed board
        let f2 = board_fixture();
        f2.put(G_ABMAP, &0u32.to_le_bytes());
        let closed = read_board(&f2, 12);
        assert_eq!(closed.update, 12);
        assert!(!closed.open);
        assert_eq!(closed.node_count, 0);
        assert_eq!(closed.busy_flags, 0);
    }

    #[test]
    fn board_handles_null_tables_garbage_counts_and_panel8_bounds() {
        let f = board_fixture();
        // Null pad and null excel tables
        f.put(G_ABMAP_PAD, &0u32.to_le_bytes());
        f.put(NODE_EXCEL_TABLE, &0u32.to_le_bytes());
        f.put(G_KERNEL_ITEM, &0u32.to_le_bytes());
        f.put(G_ABMAP_ITEM_EXCEL, &0u32.to_le_bytes());
        // Oversized counts clamp to MAX_*
        f.put(G, &500i16.to_le_bytes());
        f.put(G + 2, &5000i16.to_le_bytes());
        f.put(G + 4, &5000i16.to_le_bytes());
        let b = read_board(&f, 20);
        assert!(b.open);
        assert_eq!(b.cluster_count, MAX_CLUSTERS as u16);
        assert_eq!(b.node_count, MAX_NODES as u16);
        assert_eq!(b.link_count, MAX_LINKS as u16);
        assert_eq!(b.kind_count, 0);
        assert_eq!(b.sphere_count, 0);
        assert_eq!(b.cmd_panel_locked, 0);
        assert_eq!(b.selected_sphere_item, 0);
        assert_eq!(b.busy_flags & (0x04 | 0x20 | 0x40), 0, "pad-based busy bits cleared when pad == 0");

        // Negative counts clamp to 0
        f.put(G, &(-5i16).to_le_bytes());
        f.put(G + 2, &(-1i16).to_le_bytes());
        f.put(G + 4, &(-100i16).to_le_bytes());
        let b2 = read_board(&f, 21);
        assert_eq!((b2.cluster_count, b2.node_count, b2.link_count), (0, 0, 0));

        // Panel 8 out-of-range cursor / negative cursor / >= 64
        let f3 = board_fixture();
        let p8 = PAD + PANEL_SIZE * PANEL_ITEM;
        f3.put(p8 + PANEL_CURSOR, &(-1i16).to_le_bytes());
        assert_eq!(read_board(&f3, 22).selected_sphere_item, 0);
        f3.put(p8 + PANEL_CURSOR, &4i16.to_le_bytes());
        assert_eq!(read_board(&f3, 23).selected_sphere_item, 0);
        f3.put(p8 + PANEL_COUNT, &100i16.to_le_bytes());
        f3.put(p8 + PANEL_CURSOR, &64i16.to_le_bytes());
        assert_eq!(read_board(&f3, 24).selected_sphere_item, 0);

        // Corrupt strides produce 0 kinds / 0 spheres cleanly
        f3.put(TABLE + 12, &0x10u16.to_le_bytes()); // panel stride < 0x18
        f3.put(ITEM_TABLE + 12, &0x50u16.to_le_bytes()); // item stride != 0x60
        let b3 = read_board(&f3, 25);
        assert_eq!(b3.kind_count, 0);
        assert_eq!(b3.sphere_count, 0);

        // More than MAX_SPHERES (32) sphere items cap cleanly at 32, and shrinking a reused
        // Board zeroes tail elements.
        let f4 = board_fixture();
        f4.put(ITEM_TABLE + 10, &39u16.to_le_bytes());
        f4.put(ITEM_TABLE + 14, &(40u16 * 0x60).to_le_bytes());
        for idx in 0..40u32 {
            f4.put(ITEM_TABLE + 0x40 + idx * 0x60 + 0x5d, &[0]);
        }
        let mut reused = read_board(&f4, 26);
        assert_eq!(reused.sphere_count, MAX_SPHERES as u16);
        assert_eq!(reused.spheres[31].item_id, 0x2000 + 31);
        read_board_into(&board_fixture(), 27, &mut reused);
        assert_eq!(reused.sphere_count, 2);
        assert_eq!(reused.spheres[2], BoardSphere::default());
        assert_eq!(reused.spheres[31], BoardSphere::default());
    }

    #[test]
    fn board_encoding_matches_exact_frozen_fxsb_v1_contract() {
        let b = read_board(&board_fixture(), 0x1122_3344);
        let raw = encode_board(&b);
        assert_eq!(raw.len(), BOARD_BYTES);
        assert_eq!(BOARD_BYTES, 24576);

        let u16_at = |o: usize| u16::from_le_bytes([raw[o], raw[o + 1]]);
        let i16_at = |o: usize| i16::from_le_bytes([raw[o], raw[o + 1]]);
        let u32_at = |o: usize| u32::from_le_bytes([raw[o], raw[o + 1], raw[o + 2], raw[o + 3]]);
        let i32_at = |o: usize| i32::from_le_bytes([raw[o], raw[o + 1], raw[o + 2], raw[o + 3]]);
        let f32_bits_at = |o: usize| u32_at(o);

        // Header (0..80)
        assert_eq!(&raw[0..4], b"FXSB");
        assert_eq!(u16_at(4), 1);
        assert_eq!(u32_at(6), 24576);
        assert_eq!(u32_at(10), 0x1122_3344);
        assert_eq!(raw[14], 1); // open
        assert_eq!(raw[15], 2); // grid_kind
        assert_eq!(raw[16], 2); // tex_set
        assert_eq!(raw[17], 3); // current_chr
        assert_eq!(raw[18], 0x7f); // joined_mask
        assert_eq!(raw[19], 2); // zoom
        assert_eq!(raw[20], 1); // tilt
        assert_eq!(raw[21], 15); // fade_frame
        assert_eq!(raw[22], 0x7f); // busy_flags
        assert_eq!(raw[23], 0x02); // cmd_panel_locked
        assert_eq!(u32_at(24), 0x0065_9990); // state_rva
        assert_eq!(u32_at(28), 0x0065_9e80); // saved_state_rva
        assert_eq!(u16_at(32), 42); // cursor_node
        assert_eq!(u16_at(34), 10); // move_start
        assert_eq!(u16_at(36), 42); // move_target
        assert_eq!(u16_at(38), 0x2047); // selected_sphere_item
        assert_eq!(i32_at(40), -3); // pending_slv
        assert_eq!(f32_bits_at(44), (-123.5f32).to_bits()); // cam_x
        assert_eq!(f32_bits_at(48), 456.25f32.to_bits()); // cam_y
        assert_eq!(u16_at(52), 2); // cluster_count
        assert_eq!(u16_at(54), 3); // node_count
        assert_eq!(u16_at(56), 2); // link_count
        assert_eq!(u16_at(58), 3); // kind_count
        assert_eq!(u16_at(60), 2); // sphere_count
        assert!(raw[62..80].iter().all(|&x| x == 0), "header padding 62..80 must be zero");

        // Characters at 80..192 (check chr 0 at 80 and chr 6 at 80 + 6*16 = 176)
        assert_eq!(u16_at(80), 100);
        assert_eq!((raw[82], raw[83]), (5, 20));
        assert_eq!(f32_bits_at(84), 10.5f32.to_bits());
        assert_eq!(f32_bits_at(88), (-20.25f32).to_bits());
        assert_eq!(f32_bits_at(92), 14.0f32.to_bits());
        assert_eq!(u16_at(176), 106);
        assert_eq!((raw[178], raw[179]), (11, 26));
        assert_eq!(f32_bits_at(188), 20.0f32.to_bits());

        // Clusters at 192..1216
        assert_eq!((i16_at(192), i16_at(194), u16_at(196), u16_at(198)), (-300, 150, 4, 0));
        assert_eq!((i16_at(200), i16_at(202), u16_at(204), u16_at(206)), (600, -450, 9, 0));
        assert!(raw[208..1216].iter().all(|&x| x == 0), "unused clusters 208..1216 zero");

        // Nodes at 1216..13504
        assert_eq!(
            (i16_at(1216), i16_at(1218), u16_at(1220), u16_at(1222), raw[1224], raw[1225], u16_at(1226)),
            (-12, 34, 1, 0, 0x05, 0x82, 3)
        );
        let nd2 = 1216 + 2 * 12;
        assert_eq!(
            (i16_at(nd2), i16_at(nd2 + 2), u16_at(nd2 + 4), u16_at(nd2 + 6), raw[nd2 + 8], raw[nd2 + 9], u16_at(nd2 + 10)),
            (789, -987, 2, 1, 0x7f, 0x04, 0xffff)
        );
        assert!(raw[1216 + 3 * 12..13504].iter().all(|&x| x == 0), "unused nodes zero");

        // Links at 13504..21696
        assert_eq!(
            (u16_at(13504), u16_at(13506), u16_at(13508), raw[13510], raw[13511]),
            (0, 1, 0xffff, 0x03, 0x11)
        );
        assert_eq!(
            (u16_at(13512), u16_at(13514), u16_at(13516), raw[13518], raw[13519]),
            (1, 2, 0, 0x40, 0x02)
        );
        assert!(raw[13504 + 2 * 8..21696].iter().all(|&x| x == 0), "unused links zero");

        // Node Kinds at 21696..22736
        let k1 = 21696 + 8;
        assert_eq!((u16_at(k1), u16_at(k1 + 2), raw[k1 + 4], raw[k1 + 5], u16_at(k1 + 6)), (0x0001, 0x3012, 4, 7, 0));
        let k2 = 21696 + 16;
        assert_eq!((u16_at(k2), u16_at(k2 + 2), raw[k2 + 4], raw[k2 + 5], u16_at(k2 + 6)), (0x0010, 0x3055, 0, 12, 0));
        assert!(raw[21696 + 3 * 8..22736].iter().all(|&x| x == 0), "unused kinds zero");

        // Spheres at 22736..23120
        assert_eq!(
            (u16_at(22736), raw[22738], raw[22739], u16_at(22740), u16_at(22742), raw[22744], raw[22745], u16_at(22746)),
            (0x2001, 0, 255, 0x0001, 0x000f, 0x00, 0x00, 0)
        );
        let s1 = 22736 + 12;
        assert_eq!(
            (u16_at(s1), raw[s1 + 2], raw[s1 + 3], u16_at(s1 + 4), u16_at(s1 + 6), raw[s1 + 8], raw[s1 + 9], u16_at(s1 + 10)),
            (0x2003, 1, 0, 0x0004, 0x0000, 0x20, 0x05, 0)
        );
        assert!(raw[22736 + 2 * 12..23120].iter().all(|&x| x == 0), "unused spheres zero");

        // Tail padding 23120..24576
        assert!(raw[23120..24576].iter().all(|&x| x == 0), "tail padding 23120..24576 must be zero");
    }
}