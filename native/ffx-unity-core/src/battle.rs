// SPDX-License-Identifier: MIT OR Apache-2.0

//! What FFXU's battle UI needs beyond the game-state API's snapshot (lane
//! B10): the turn order as the game's own CTB window computes it, who is
//! acting on whom, the battlers' names, what the results screen counts
//! toward, and the gear its exchange lists.
//!
//! The snapshot's schema is ffx-rust's, so this is read beside it: an
//! observer runs on the game's main thread at each update's boundary, reads
//! the game's memory and keeps the newest [`View`]; Unity's main thread
//! copies its encoding ([`encode`]).
//!
//! The turn order is `MsGetCTBlist` (`0x0079a200`, ffx-rust's
//! `ffx_battle::turn`): the game's CTB window (`TOBtlCtrlCtbWindow`) asks it
//! for the next turns each frame its command window runs. The port is run
//! here against a copy-on-write [`Overlay`] of the game's memory, so nothing
//! it writes (its list at `0x0112aa00`, the order work, the actors' preview
//! fields) reaches the game. It is run twice while a menu command is set
//! (`MsSetMenuCommand`): once without the command (the order as it stands)
//! and once with it (the game's preview: the chooser's next turn after this
//! action, and its targets' delay, haste and slow).
//!
//! Addresses are `FFX.exe`'s (ffx-rust's `symbols/ffx.sym`,
//! docs/formats/battle.md "The battle actor").

use std::collections::HashMap;
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::misc::bridge::{MENU_COMMAND, MENU_COMMAND_SET};
use ffx_battle::state::bridge::{COMMAND_CUE, COMMAND_CUE_COUNT, CUE_SIZE, STATUS};
use ffx_battle::turn::bridge::{CTB_FRAME, ms_get_ctb_list};
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

/// Battle actors (`MsGetChr`'s first table) and the first monster.
pub const ACTORS: u32 = 0x1f;
pub const FIRST_MONSTER: u32 = 0x14;
/// Turns `MsGetCTBlist` gives.
pub const TURNS: usize = 0x20;
/// Characters with AP (`g_TkBtlEndResults`).
pub const CHARACTERS: u32 = 18;
/// The most bytes of a name kept (`MsSetRamChr` copies 0x28 for a monster).
pub const NAME_BYTES: usize = 40;

/// `g_KernelCtbBase` (`MsGetRomCTBbase`): 0 before the kernel tables load.
const CTB_BASE: u32 = 0x0112_a94c;
/// The field characters (`g_ChrArray`, 0x880 bytes each) and their count.
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_SIZE: u32 = 0x880;
/// The CTB window: hidden (`0x0133d6e0` is 1) and its highlighted actors
/// (`TOBtlCtrlCtbWindow`'s mask).
const CTB_HIDDEN: u32 = 0x0133_d6e0;
const CTB_WINDOW_MASK: u32 = 0x0134_0470;
/// The game's own CTB window (`TOBtlCtrlCtbWindow`): pointers to its 16 shown
/// rows (0x18 bytes: `+0` in use, `+1` the actor, `i32 +8` the ticks it
/// settles on). What the game itself lists, for checking the bar against.
const CTB_WINDOW_SLOTS: u32 = 0x0134_0478;
pub const WINDOW_ROWS: usize = 16;
/// `g_PlySave` (0x94 bytes a character): `+0x18` AP toward the next sphere
/// level, `+0x3b` levels available, `+0x3c` levels spent.
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
/// The results screen (`TkBtlEndInit`, docs/formats/menu.md "Battle end"):
/// it runs while the main mask has its bit; when the spoils don't fit
/// (`0x0186a184`) it lists the gear held for an exchange, `u16` IDs
/// (`MsGetSaveWeaponList`) at the pointer in `0x025cc580`, `0x0186a188` of
/// them.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const MENU_BATTLE_END: u32 = 0x2_0000;
const END_GEAR_FULL: u32 = 0x0186_a184;
const END_GEAR_COUNT: u32 = 0x0186_a188;
const END_GEAR_LIST: u32 = 0x025c_c580;
/// The most rows kept: every equipment slot.
pub const GEAR_ROWS: u32 = 200;
/// The save's menu flags: bit 3 names in kana (`MsGetSaveConfigHiragana`).
const SAVE_MENU: u32 = 0x0113_079c;
/// Where the port's locals go: never mapped by the game (the kernel's
/// half), like ffx-rust's own frames (`ffx_battle::command::COST_FRAME`).
const FRAME_AT: u32 = 0xfe00_0000;
const PAGE: usize = 0x1000;

/// Game memory to read: `false` when any byte of the range is not mapped.
pub trait Source {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool;
}

impl Source for Arc<Arena> {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool {
        if !self.is_mapped(addr, out.len()) {
            return false;
        }
        self.read_bytes(addr, out);
        true
    }
}

/// The game's memory with writes kept aside: pages are copied on their
/// first write, unmapped bytes read as 0.
pub struct Overlay<'a, S: Source> {
    source: &'a S,
    pages: HashMap<u32, Box<[u8; PAGE]>>,
}

impl<'a, S: Source> Overlay<'a, S> {
    pub fn new(source: &'a S) -> Self {
        Self {
            source,
            pages: HashMap::new(),
        }
    }

    fn page(&mut self, n: u32) -> &mut [u8; PAGE] {
        let source = self.source;
        self.pages.entry(n).or_insert_with(|| {
            let mut p = Box::new([0u8; PAGE]);
            let at = n << 12;
            if !source.read(at, &mut p[..]) {
                // partly mapped: byte by byte
                for (i, b) in p.iter_mut().enumerate() {
                    let mut one = [0u8];
                    #[allow(clippy::cast_possible_truncation)] // below 0x1000
                    if source.read(at.wrapping_add(i as u32), &mut one) {
                        *b = one[0];
                    }
                }
            }
            p
        })
    }
}

impl<S: Source> Mem for Overlay<'_, S> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        if self.pages.is_empty() {
            if !self.source.read(addr, out) {
                out.fill(0);
            }
            return;
        }
        let mut done = 0;
        while done < out.len() {
            #[allow(clippy::cast_possible_truncation)] // a read is a few bytes
            let at = addr.wrapping_add(done as u32);
            let offset = (at as usize) & (PAGE - 1);
            let n = (PAGE - offset).min(out.len() - done);
            let chunk = &mut out[done..done + n];
            match self.pages.get(&(at >> 12)) {
                Some(p) => chunk.copy_from_slice(&p[offset..offset + n]),
                None => {
                    if !self.source.read(at, chunk) {
                        chunk.fill(0);
                    }
                }
            }
            done += n;
        }
    }

    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        let mut done = 0;
        while done < data.len() {
            #[allow(clippy::cast_possible_truncation)] // a write is a few bytes
            let at = addr.wrapping_add(done as u32);
            let offset = (at as usize) & (PAGE - 1);
            let n = (PAGE - offset).min(data.len() - done);
            self.page(at >> 12)[offset..offset + n].copy_from_slice(&data[done..done + n]);
            done += n;
        }
    }

    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

/// One turn of the order: the actor and its CTB then (the time to it).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Turn {
    pub actor: u8,
    pub ticks: u16,
}

impl Turn {
    const NONE: Self = Self {
        actor: 0xff,
        ticks: 0,
    };
}

/// A battle actor taking part (`+0xdc8`).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Battler {
    pub index: u8,
    /// Bit 0 in the turn order, 1 KO'd, 2 hasted, 3 slowed, 4 shown,
    /// 5 petrified.
    pub flags: u8,
    /// The CTB icon's kind and number (`+0x5c2`, `+0x5c3`,
    /// `TODrawBtlCtbParts`): kinds 0x14 and 0x16 are numbered per kind in
    /// the order the monsters appear, which is how the game tells two of a
    /// kind apart.
    pub icon_type: u8,
    pub icon_number: u8,
    /// Its ID (`+0xe`: `0x1000 +` the monster's number).
    pub id: u16,
    /// Its field character's slot (the snapshot's `Actor.slot`), -1 none.
    pub slot: i16,
    /// Its CTB (`+0x65c`) and what one rank of an action costs it
    /// (`MsGetNextCTB(actor, 1, 0, 0)`).
    pub ctb: u8,
    pub tick: u8,
    /// Its name in the game's encoding (`MsGetRamChrName`, `+0x540`).
    pub name: Vec<u8>,
}

/// A command with its user and targets (a cue entry, 0x48 bytes).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Action {
    pub actor: u8,
    pub command: u16,
    pub targets: u32,
}

impl Action {
    const NONE: Self = Self {
        actor: 0xff,
        command: 0xffff,
        targets: 0,
    };
}

/// A character's progress to its next sphere level.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Growth {
    /// `MsGetNextAP`: the AP its current level takes.
    pub next_ap: i32,
    /// The AP it has toward it (`MsGetSaveNextAP`).
    pub ap: u32,
    pub levels: u8,
    pub levels_spent: u8,
}

/// A row of the results screen's exchange list: a slot of the gear held
/// (`MsGetSaveWeapon`'s 22-byte record).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Gear {
    /// The ID the game lists (`0x5000 +` the slot).
    pub id: u16,
    /// `+0`: its name's record (`MsWeaponName`'s, with `character`).
    pub name: u16,
    /// `+2`: the slot holds gear (0: a free slot).
    pub in_use: u8,
    /// `+3`: bit 2 hidden, bits `0xd` lit by the exchange page.
    pub flags: u8,
    /// `+4`: whose it is.
    pub character: u8,
    /// `+6`: who wears it, `0xff` nobody.
    pub worn_by: u8,
}

/// What the battle UI shows of one update.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct View {
    pub update: u32,
    pub in_battle: bool,
    /// The game's own CTB window is hidden.
    pub ctb_hidden: bool,
    /// The actors the game's CTB window marks (the open command's targets).
    pub window_targets: u32,
    pub battlers: Vec<Battler>,
    /// The order as it stands.
    pub turns: [Turn; TURNS],
    /// The order with the menu command applied (`turns` without one).
    pub preview_turns: [Turn; TURNS],
    /// The rows of the game's own CTB window as it last arranged them.
    pub window: [Turn; WINDOW_ROWS],
    /// The menu command the preview is for and its CTB rank.
    pub preview: Option<(Action, u8)>,
    /// The command running now.
    pub acting: Action,
    /// Monsters overkilled this battle and their AP bonus (overkill AP less
    /// plain AP, before the characters' own multipliers).
    pub overkills: u16,
    pub overkill_ap: u32,
    pub growth: Vec<Growth>,
    /// The gear the results screen's exchange lists, in the game's order
    /// (empty unless the spoils don't fit), and whether names are in kana.
    pub gear: Vec<Gear>,
    pub kana: bool,
}

impl Default for View {
    fn default() -> Self {
        Self {
            update: 0,
            in_battle: false,
            ctb_hidden: false,
            window_targets: 0,
            battlers: Vec::new(),
            turns: [Turn::NONE; TURNS],
            preview_turns: [Turn::NONE; TURNS],
            window: [Turn::NONE; WINDOW_ROWS],
            preview: None,
            acting: Action::NONE,
            overkills: 0,
            overkill_ap: 0,
            growth: Vec::new(),
            gear: Vec::new(),
            kana: false,
        }
    }
}

/// The overkills seen so far in the running battle (edges of `+0xf5f`).
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct Overkills {
    seen: u32,
    pub count: u16,
    pub ap: u32,
}

fn list(mem: &mut impl Mem) -> [Turn; TURNS] {
    let at = ms_get_ctb_list(mem, 0, FRAME_AT);
    debug_assert_eq!(CTB_FRAME, 0xc8);
    let mut turns = [Turn::NONE; TURNS];
    for (k, t) in (0u32..).zip(turns.iter_mut()) {
        *t = Turn {
            actor: mem.read(at + 4 * k),
            ticks: mem.read(at + 4 * k + 2),
        };
    }
    turns
}

fn window(mem: &impl Mem) -> [Turn; WINDOW_ROWS] {
    let mut rows = [Turn::NONE; WINDOW_ROWS];
    for (k, t) in (0u32..).zip(rows.iter_mut()) {
        let row: u32 = mem.read(CTB_WINDOW_SLOTS + 4 * k);
        if row == 0 || mem.read::<u8>(row) == 0 {
            continue;
        }
        let ticks = mem.read::<i32>(row.wrapping_add(8)).clamp(0, 0xffff);
        *t = Turn {
            actor: mem.read(row.wrapping_add(1)),
            ticks: u16::try_from(ticks).unwrap_or(u16::MAX),
        };
    }
    rows
}

fn action(mem: &impl Mem, entry: u32) -> Action {
    let first: u16 = mem.read(entry + 8);
    let second: u16 = mem.read(entry + 0xa);
    Action {
        actor: mem.read(entry),
        // as `TOControlMsSetMenuCommand` hands it to the CTB window
        command: if second == 0xff { first } else { second },
        targets: mem.read(entry + 0x10),
    }
}

fn battlers(mem: &mut impl Mem) -> Vec<Battler> {
    let chars: u32 = mem.read(CHR_ARRAY);
    let count = mem.read::<i32>(CHR_COUNT).clamp(0, 256).cast_unsigned();
    (0..ACTORS)
        .filter_map(|i| {
            let a = ms_get_chr(mem, i);
            let b = |o: u32| mem.read::<u8>(a.wrapping_add(o));
            if b(0xdc8) == 0 {
                return None;
            }
            let dead = b(0xdcc) != 0;
            let stone = b(0x606) & 4 != 0;
            let mut flags = u8::from(b(0xdd7) != 0 && !dead && !stone);
            flags |= u8::from(dead) << 1;
            flags |= u8::from(b(0x613) != 0) << 2;
            flags |= u8::from(b(0x614) != 0) << 3;
            flags |= u8::from(b(0xdd2) != 0) << 4;
            flags |= u8::from(stone) << 5;
            let chara: u32 = mem.read(a);
            let slot = if chars != 0 && chara >= chars && (chara - chars).is_multiple_of(CHR_SIZE) {
                let n = (chara - chars) / CHR_SIZE;
                if n < count {
                    i16::try_from(n).unwrap_or(-1)
                } else {
                    -1
                }
            } else {
                -1
            };
            let name: Vec<u8> = (0..NAME_BYTES as u32)
                .map(|k| b(0x540 + k))
                .take_while(|&c| c != 0)
                .collect();
            let (icon_type, icon_number, ctb) = (b(0x5c2), b(0x5c3), b(0x65c));
            let id: u16 = mem.read(a.wrapping_add(0xe));
            let tick = ffx_battle::damage::bridge::ms_get_next_ctb(mem, a, 1, 0, 0);
            Some(Battler {
                index: i.to_le_bytes()[0],
                flags,
                icon_type,
                icon_number,
                id,
                slot,
                ctb,
                tick: u8::try_from(tick).unwrap_or(u8::MAX),
                name,
            })
        })
        .collect()
}

fn growth(mem: &mut impl Mem) -> Vec<Growth> {
    (0..CHARACTERS)
        .map(|c| {
            let save = PLY_SAVE + c * PLY_SAVE_SIZE;
            Growth {
                next_ap: ffx_battle::menu::bridge::ms_get_next_ap(mem, c.cast_signed()),
                ap: mem.read(save + 0x18),
                levels: mem.read(save + 0x3b),
                levels_spent: mem.read(save + 0x3c),
            }
        })
        .collect()
}

/// The exchange list of the results screen while it is open and the spoils
/// don't fit.
fn gear(mem: &mut impl Mem) -> Vec<Gear> {
    if mem.read::<u32>(MENU_MAIN_MASK) & MENU_BATTLE_END == 0 || mem.read::<u32>(END_GEAR_FULL) == 0
    {
        return Vec::new();
    }
    let list: u32 = mem.read(END_GEAR_LIST);
    if list == 0 {
        return Vec::new();
    }
    let n = mem
        .read::<i32>(END_GEAR_COUNT)
        .clamp(0, GEAR_ROWS.cast_signed());
    (0..n.cast_unsigned())
        .map(|k| {
            let id: u16 = mem.read(list.wrapping_add(2 * k));
            let slot = ffx_battle::save::bridge::ms_get_save_weapon(mem, u32::from(id), 0);
            if slot == 0 {
                return Gear {
                    id,
                    worn_by: 0xff,
                    ..Gear::default()
                };
            }
            let b = |o: u32| mem.read::<u8>(slot.wrapping_add(o));
            Gear {
                id,
                name: mem.read(slot),
                in_use: b(2),
                flags: b(3),
                character: b(4),
                worn_by: b(6),
            }
        })
        .collect()
}

/// The view of the game's memory now. `overkills` is carried from update to
/// update of one battle.
pub fn read<S: Source>(source: &S, update: u32, overkills: &mut Overkills) -> View {
    let mut mem = Overlay::new(source);
    let top = CHR_TOP.get(&mem);
    if STATUS.get(&mem) == 0 || top == 0 || mem.read::<u32>(CTB_BASE) == 0 {
        *overkills = Overkills::default();
        return View {
            update,
            growth: growth(&mut mem),
            gear: gear(&mut mem),
            kana: mem.read::<u32>(SAVE_MENU) & 8 != 0,
            ..View::default()
        };
    }
    for i in FIRST_MONSTER..ACTORS {
        let a = ms_get_chr(&mem, i);
        let bit = 1u32 << i;
        if mem.read::<u8>(a.wrapping_add(0xf5f)) == 0 {
            overkills.seen &= !bit;
        } else if overkills.seen & bit == 0 {
            overkills.seen |= bit;
            overkills.count = overkills.count.saturating_add(1);
            let loot: u32 = mem.read(a.wrapping_add(0xf88));
            if loot != 0 {
                let plain = u32::from(mem.read::<u16>(loot.wrapping_add(2)));
                let over = u32::from(mem.read::<u16>(loot.wrapping_add(4)));
                overkills.ap = overkills.ap.saturating_add(over.saturating_sub(plain));
            }
        }
    }
    let set = MENU_COMMAND_SET.get(&mem) != 0;
    let menu = MENU_COMMAND.ptr(&mem).addr;
    let menu_action = action(&mem, menu);
    let running = {
        let n = i32::from(COMMAND_CUE_COUNT.get(&mem)).clamp(0, 0x3e).cast_unsigned();
        let cue = COMMAND_CUE.ptr(&mem).addr;
        (0..n)
            .map(|k| cue + k * CUE_SIZE)
            .find(|&e| mem.read::<u8>(e + 4) != 0)
            .map_or(Action::NONE, |e| action(&mem, e))
    };
    let battlers = battlers(&mut mem);
    let growth = growth(&mut mem);
    let gear = gear(&mut mem);
    let kana = mem.read::<u32>(SAVE_MENU) & 8 != 0;
    let ctb_hidden = mem.read::<u32>(CTB_HIDDEN) == 1;
    let window_targets = mem.read::<u32>(CTB_WINDOW_MASK);
    let window = window(&mem);
    // the order as it stands: the port without the menu command
    MENU_COMMAND_SET.set(&mut mem, 0);
    let turns = list(&mut mem);
    let (preview_turns, preview) = if set {
        let mut with = Overlay::new(source);
        let rank = ffx_battle::command::bridge::ms_calc_cost_ctb(&mut with, menu);
        let turns = list(&mut with);
        (
            turns,
            Some((menu_action, u8::try_from(rank).unwrap_or(u8::MAX))),
        )
    } else {
        (turns, None)
    };
    View {
        update,
        in_battle: true,
        ctb_hidden,
        window_targets,
        battlers,
        turns,
        preview_turns,
        window,
        preview,
        acting: running,
        overkills: overkills.count,
        overkill_ap: overkills.ap,
        growth,
        gear,
        kana,
    }
}

pub const MAGIC: u32 = u32::from_le_bytes(*b"FXBV");
pub const VERSION: u16 = 2;
const HEADER: usize = 52;
const BATTLER: usize = 56;
const GEAR: usize = 8;

/// The view as bytes (little-endian; `native/include/ffx_unity_battle.h`).
#[must_use]
pub fn encode(v: &View) -> Vec<u8> {
    let (action, rank) = v.preview.unwrap_or((Action::NONE, 0));
    let mut b = Vec::with_capacity(
        HEADER
            + BATTLER * v.battlers.len()
            + 8 * TURNS
            + 12 * 18
            + 4 * WINDOW_ROWS
            + GEAR * v.gear.len(),
    );
    b.extend(MAGIC.to_le_bytes());
    b.extend(VERSION.to_le_bytes());
    b.extend((HEADER as u16).to_le_bytes());
    b.extend(v.update.to_le_bytes());
    b.push(u8::from(v.in_battle));
    b.push(u8::from(v.preview.is_some()));
    b.push(action.actor);
    b.push(rank);
    b.extend(action.targets.to_le_bytes());
    b.extend(action.command.to_le_bytes());
    b.push(v.acting.actor);
    b.push(u8::from(v.ctb_hidden));
    b.extend(v.acting.targets.to_le_bytes());
    b.extend(v.acting.command.to_le_bytes());
    b.push(u8::try_from(v.battlers.len()).unwrap_or(0));
    b.push(TURNS as u8);
    b.extend(v.overkills.to_le_bytes());
    b.extend(u16::try_from(v.gear.len()).unwrap_or(0).to_le_bytes());
    b.extend(v.overkill_ap.to_le_bytes());
    b.push(BATTLER as u8);
    b.push(u8::try_from(v.growth.len()).unwrap_or(0));
    b.push(u8::from(v.kana));
    b.push(GEAR as u8);
    b.extend(v.window_targets.to_le_bytes());
    b.extend([WINDOW_ROWS as u8, 0, 0, 0]);
    debug_assert_eq!(b.len(), HEADER);
    for x in &v.battlers {
        let start = b.len();
        b.extend([x.index, x.flags, x.icon_type, x.icon_number]);
        b.extend(x.id.to_le_bytes());
        b.extend(x.slot.to_le_bytes());
        let n = x.name.len().min(NAME_BYTES);
        b.extend([x.ctb, n as u8, x.tick, 0]);
        b.extend(&x.name[..n]);
        b.resize(start + BATTLER, 0);
    }
    for t in v.turns.iter().chain(&v.preview_turns) {
        b.extend([t.actor, 0]);
        b.extend(t.ticks.to_le_bytes());
    }
    for g in &v.growth {
        b.extend(g.next_ap.to_le_bytes());
        b.extend(g.ap.to_le_bytes());
        b.extend([g.levels, g.levels_spent, 0, 0]);
    }
    for t in &v.window {
        b.extend([t.actor, 0]);
        b.extend(t.ticks.to_le_bytes());
    }
    for g in &v.gear {
        b.extend(g.id.to_le_bytes());
        b.extend(g.name.to_le_bytes());
        b.extend([g.in_use, g.flags, g.character, g.worn_by]);
    }
    b
}

fn newest() -> &'static Mutex<Arc<View>> {
    static V: OnceLock<Mutex<Arc<View>>> = OnceLock::new();
    V.get_or_init(Mutex::default)
}

/// The newest view (empty before the first update).
#[must_use]
pub fn view() -> Arc<View> {
    Arc::clone(&newest().lock().unwrap_or_else(PoisonError::into_inner))
}

/// Registers the observer that reads each update's view on the game
/// `shared` (the boot's, before its entry runs).
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Shared> = Arc::downgrade(shared);
    let overkills = Mutex::new(Overkills::default());
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else { return };
        let arena = Arc::clone(shared.arena());
        let mut seen = overkills.lock().unwrap_or_else(PoisonError::into_inner);
        let update = snap.update;
        let read = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read(&arena, update, &mut seen)
        }));
        let v = read.unwrap_or_else(|_| View {
            update,
            ..View::default()
        });
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = Arc::new(v);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;

    /// A sparse fake of the game's memory.
    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, b) in (0u32..).zip(out.iter_mut()) {
                *b = m.get(&addr.wrapping_add(i)).copied().unwrap_or(0);
            }
            true
        }
    }

    const TOP: u32 = 0x1000_0000;
    const TABLE: u32 = 0x2000_0000;
    const SIZE: u32 = 0xf90;

    /// A battle of two party members and two monsters of one kind. The CTB
    /// base table gives agility `n` a tick of `40 - n`.
    fn battle() -> Fake {
        let m = Fake::default();
        m.put(0x0112_a8e0, &[1]);
        m.u32(0x0113_34d4, TOP);
        m.u32(CTB_BASE, TABLE);
        // one segment, records 0..=254 of one byte from +0x20
        m.put(TABLE, &1u16.to_le_bytes());
        m.put(TABLE + 8, &[0, 0, 254, 0, 1, 0, 0, 0, 0x20, 0, 0, 0]);
        for n in 0..255u32 {
            m.put(TABLE + 0x20 + n, &[40u8.saturating_sub(n as u8 + 1)]);
        }
        for (i, agility, ctb, name) in [
            (0u32, 20u8, 0u8, &b"Hero"[..]),
            (1, 10, 6, b"Mage"),
            (20, 16, 3, b"Wolf"),
            (21, 16, 9, b"Wolf"),
        ] {
            let a = TOP + i * SIZE;
            m.put(a + 0xdc8, &[1]);
            m.put(a + 0xdd2, &[1]);
            m.put(a + 0xdd7, &[1]);
            m.put(a + 0x5ac, &[agility]);
            m.put(a + 0x65c, &[ctb]);
            m.put(a + 0x540, name);
            if i >= 20 {
                m.put(a + 0x5c2, &[0x16, (i - 20) as u8]);
                m.put(a + 0xe, &0x1046u16.to_le_bytes());
            }
        }
        m
    }

    #[test]
    fn the_order_is_the_games_and_leaves_its_memory_alone() {
        let m = battle();
        let before = m.0.borrow().clone();
        let v = read(&m, 7, &mut Overkills::default());
        assert!(v.in_battle && v.preview.is_none());
        assert_eq!(v.update, 7);
        // Hero 0, Wolf A 3, Mage 6, Wolf B 9; then each one's tick times rank 3
        let order: Vec<(u8, u16)> = v.turns[..6].iter().map(|t| (t.actor, t.ticks)).collect();
        assert_eq!(
            order,
            [(0, 0), (20, 3), (1, 6), (21, 9), (0, 60), (20, 75)],
            "{order:?}"
        );
        assert_eq!(v.preview_turns, v.turns);
        assert_eq!(*m.0.borrow(), before, "the port wrote into the game");
    }

    #[test]
    fn battlers_carry_their_names_and_the_games_numbering() {
        let v = read(&battle(), 0, &mut Overkills::default());
        let names: Vec<(u8, &[u8], u8, u8)> = v
            .battlers
            .iter()
            .map(|b| (b.index, &b.name[..], b.icon_number, b.tick))
            .collect();
        assert_eq!(
            names,
            [
                (0, &b"Hero"[..], 0, 20),
                (1, b"Mage", 0, 30),
                (20, b"Wolf", 0, 24),
                (21, b"Wolf", 1, 24)
            ]
        );
        assert!(v.battlers.iter().all(|b| b.flags & 0x11 == 0x11));
        assert_eq!(v.battlers[2].id, 0x1046);
    }

    #[test]
    fn a_ko_leaves_the_order_and_haste_shows() {
        let m = battle();
        m.put(TOP + 20 * SIZE + 0xdcc, &[1]);
        m.put(TOP + SIZE + 0x613, &[3]);
        let v = read(&m, 0, &mut Overkills::default());
        assert!(v.turns.iter().all(|t| t.actor != 20));
        assert_eq!(v.battlers[2].flags & 3, 2);
        assert_eq!(v.battlers[1].flags & 4, 4);
        // hasted: half the tick for the turns its counter lasts
        let mage: Vec<u16> = v
            .turns
            .iter()
            .filter(|t| t.actor == 1)
            .map(|t| t.ticks)
            .take(3)
            .collect();
        assert_eq!(mage, [6, 6 + 45, 6 + 90]);
    }

    #[test]
    fn overkills_count_once_and_reset_with_the_battle() {
        let m = battle();
        let loot = 0x3000_0000;
        m.u32(TOP + 20 * SIZE + 0xf88, loot);
        m.put(loot + 2, &[5, 0, 8, 0]);
        let mut seen = Overkills::default();
        assert_eq!(read(&m, 0, &mut seen).overkills, 0);
        m.put(TOP + 20 * SIZE + 0xf5f, &[1]);
        let v = read(&m, 1, &mut seen);
        assert_eq!((v.overkills, v.overkill_ap), (1, 3));
        assert_eq!(read(&m, 2, &mut seen).overkills, 1);
        m.put(0x0112_a8e0, &[0]);
        let v = read(&m, 3, &mut seen);
        assert!(!v.in_battle && v.overkills == 0 && seen == Overkills::default());
    }

    #[test]
    fn the_encoding_matches_the_header() {
        let mut v = read(&battle(), 9, &mut Overkills::default());
        v.preview = Some((
            Action {
                actor: 0,
                command: 0x3001,
                targets: 1 << 20,
            },
            3,
        ));
        let b = encode(&v);
        assert_eq!(&b[..4], b"FXBV");
        assert_eq!(u16::from_le_bytes([b[6], b[7]]) as usize, HEADER);
        assert_eq!((b[12], b[13], b[14], b[15]), (1, 1, 0, 3));
        assert_eq!(u32::from_le_bytes(b[16..20].try_into().unwrap()), 1 << 20);
        assert_eq!((b[30], b[31], b[40], b[41]), (4, 32, 56, 18));
        assert_eq!(
            b.len(),
            HEADER + 4 * BATTLER + 8 * TURNS + 12 * 18 + 4 * WINDOW_ROWS
        );
        let wolf = &b[HEADER + 3 * BATTLER..];
        assert_eq!((wolf[0], wolf[2], wolf[3], wolf[9]), (21, 0x16, 1, 4));
        assert_eq!(&wolf[12..16], b"Wolf");
        let turns = &b[HEADER + 4 * BATTLER..];
        assert_eq!((turns[4], turns[6]), (20, 3));
        assert_eq!((b[4], b[34], b[42], b[43], b[48]), (2, 0, 0, 8, 16));
    }

    #[test]
    fn the_games_own_window_rows_are_read_as_it_arranged_them() {
        let m = battle();
        let rows = 0x3200_0000;
        // two rows in use (actor 20 at 3 ticks, actor 0 at 60), one freed,
        // the rest never set
        m.put(rows, &[1, 20]);
        m.u32(rows + 8, 3);
        m.put(rows + 0x18, &[1, 0]);
        m.u32(rows + 0x18 + 8, 60);
        m.put(rows + 0x30, &[0, 4]);
        for k in 0..3 {
            m.u32(CTB_WINDOW_SLOTS + 4 * k, rows + 0x18 * k);
        }
        let v = read(&m, 0, &mut Overkills::default());
        let seen: Vec<_> = v.window[..4].iter().map(|t| (t.actor, t.ticks)).collect();
        assert_eq!(seen, [(20, 3), (0, 60), (0xff, 0), (0xff, 0)]);
        let b = encode(&v);
        let at = HEADER + 4 * BATTLER + 8 * TURNS + 12 * 18;
        assert_eq!(&b[at..at + 8], [20, 0, 3, 0, 0, 0, 60, 0]);
    }

    #[test]
    fn the_exchange_lists_the_gear_held_only_while_the_spoils_dont_fit() {
        // after the battle (its status cleared), the results screen open
        let m = Fake::default();
        let (list, equipment) = (0x3100_0000, 0x0113_0f2c);
        m.u32(END_GEAR_LIST, list);
        m.u32(END_GEAR_COUNT, 3);
        m.put(list, &[0x02, 0x50, 0x00, 0x50, 0x05, 0x50]);
        // slot 2: a weapon of character 1 that it wears; slot 0: armor nobody
        // wears; slot 5 free
        m.put(equipment + 2 * 22, &[0x34, 0x12, 1, 0, 1, 0, 1]);
        m.put(equipment, &[0x40, 0x00, 1, 4, 3, 1, 0xff]);
        m.put(equipment + 5 * 22 + 6, &[0xff]);
        m.u32(SAVE_MENU, 8);
        let mut seen = Overkills::default();
        assert!(read(&m, 0, &mut seen).gear.is_empty(), "no results screen");
        m.u32(MENU_MAIN_MASK, MENU_BATTLE_END);
        assert!(read(&m, 1, &mut seen).gear.is_empty(), "the spoils fit");
        m.u32(END_GEAR_FULL, 1);
        let v = read(&m, 2, &mut seen);
        assert!(!v.in_battle && v.kana);
        let rows: Vec<_> = v
            .gear
            .iter()
            .map(|g| (g.id, g.name, g.in_use, g.flags, g.character, g.worn_by))
            .collect();
        assert_eq!(
            rows,
            [
                (0x5002, 0x1234, 1, 0, 1, 1),
                (0x5000, 0x0040, 1, 4, 3, 0xff),
                (0x5005, 0, 0, 0, 0, 0xff)
            ]
        );
        let b = encode(&v);
        assert_eq!((b[34], b[42], b[43]), (3, 1, 8));
        // no battlers; the turn lists are always there
        let at = HEADER + 8 * TURNS + 12 * 18 + 4 * WINDOW_ROWS;
        assert_eq!(b.len(), at + 3 * GEAR);
        assert_eq!(&b[at..][..8], [0x02, 0x50, 0x34, 0x12, 1, 0, 1, 1]);
    }
}
