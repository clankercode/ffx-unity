// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lanes menu-instant-select, menu-instant-select-lists): put a game menu's cursor on a row in one step, and
// optionally confirm it.
//
// Header block: native/include/ffx_unity_game_menu.h.

//! FFXU used to bring a game menu's cursor to a row by feeding the game one direction key per row. That costs a few
//! updates a row, and the game sounds its cursor on every one. This module puts the cursor on the row in one of the
//! game's updates instead, with no key and no cursor sound.
//!
//! **Which menus.** Two families, one request at a time for both. The engine's own menus (the Triangle menu, its lists,
//! the shops, a dialog's choice) are in [`engine`]. This file has the ones an event script runs itself: a loop that
//! reads Up/Down, keeps the cursor row in a script variable, and redraws when the row differs from the one it drew
//! last. Each is one [`Layout`] in [`MENUS`]: the event's name, the variables, and how to tell the loop is the one
//! running. Another script menu of this shape is another row in that table. The airship NavMap (`hi/hiku2100` worker 9,
//! map 382) has two:
//!
//! | | list of destinations (`l110`) | List / Input / Search (`l26`) |
//! | --- | --- | --- |
//! | running when | `v29 == 1` and `v16 == v17` | `v29 == 0` and `v16 == 2` |
//! | cursor row, last row, row drawn | `v7`, `v16`, `v9` | `v7`, `v16`, `v9` |
//! | first row shown | `v25` (15 rows) | none |
//! | "redraw without the sound" | `v34` | `v33` |
//! | after Confirm | `v29 == 2`, `v36` = the row | `v29 == 1` |
//!
//! `v16 == v17` is what tells the list from Input and Search, which also run at `v29 == 1`: only the list's own fill
//! stores its last row in `v17`, and it has at least 13 rows.
//!
//! What follows is about the script's menus; [`engine`] says its own.
//!
//! **Silent by the script's own rule.** The script plays its cursor sound (SE `0x47`) in the redraw unless its
//! "redraw without the sound" variable is 1, which it sets for itself when it comes back from its question. A jump
//! sets the same variable, so nothing has to be muted and no other sound can be lost.
//!
//! **When.** Around the event's input pass (`Atel_RunCtrlWorkers`, ctrl work 0), so what is checked is what the
//! script reads next. For that one pass Up/Down read as not pressed, so a held key cannot move the cursor off the
//! row; and for a trigger the button the player's table maps to Confirm reads as the one pressed, which is the press
//! the script itself asks for. The pad words are put back after the pass. Then the script's variables are read again: a
//! jump counts as done only when the script drew the row, a trigger only when it took the Confirm on that row.
//!
//! Only variables of the event's own block are written (never the save's), and only while no shared battle borrows
//! the save.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use ffx_script::vm::store_int;

use crate::battle::Source;
use crate::completionist::{Vars, event_is};

pub mod engine;

/// `Atel_RunCtrlWorkers(ctrl, input, clear)`: one pass over an event's workers.
const RUN_CTRL_WORKERS: u32 = 0x0086_7950;
/// `g_AtelCtrlWorks`: ctrl work 0 runs the field's event.
const CTRL_WORK_0: u32 = 0x0132_5ba0;
/// `g_AtelPadHist1c`: the direction keys with their repeat, what `Native_0251_PadTestBit1c` reads.
const PAD_REPEAT: u32 = 0x0132_70cc;
/// `g_PadPressed`: the buttons pressed this update, what `Native_004d_PadIsPressed` reads.
const PAD_PRESSED: u32 = 0x0132_70d0;
/// `Pad_MapButtons`' row 0: which button each raw one stands for.
const PAD_BUTTON_MAP: u32 = 0x0133_0488;
/// Confirm, as the scripts ask for it (`Native_004d_PadIsPressed(5)`).
const CONFIRM_BUTTON: u8 = 5;
/// A request the game did not get to within this many updates is refused: the menu it was for may be another by then.
pub const EXPIRES_AFTER: u32 = 8;

/// No menu, or in a request "whichever is up".
pub const KIND_NONE: u32 = 0;
/// The airship's list of destinations.
pub const KIND_AIRSHIP_LIST: u32 = 1;
/// The airship's List / Input / Search.
pub const KIND_AIRSHIP_MENU: u32 = 2;
/// The airship's "travel here?" question: read only, its answer is the player's.
pub const KIND_AIRSHIP_CONFIRM: u32 = 3;

/// How to tell a layout's last-row variable belongs to it.
#[derive(Clone, Copy, Debug)]
enum LastRow {
    /// It equals this variable.
    SameAs(u32),
    /// It is this row.
    Is(i32),
}

/// What a selection needs beyond reading the menu.
#[derive(Clone, Copy, Debug)]
struct Select {
    /// The variable that makes the next redraw silent when it is 1.
    silent: u32,
    /// The state variable after the script took a Confirm.
    confirmed: i32,
}

/// One script menu: its event, its variables, and when it is the one running.
#[derive(Clone, Copy, Debug)]
struct Layout {
    kind: u32,
    event: &'static [u8],
    /// The state variable and its value while this menu's loop runs.
    state: (u32, i32),
    row: u32,
    last: u32,
    last_row: LastRow,
    /// The row the script drew last.
    drawn: u32,
    /// The first row shown and how many are, for a list that scrolls.
    scroll: Option<(u32, i32)>,
    /// The row a Confirm was taken on.
    picked: Option<u32>,
    /// `None`: this menu is only read.
    select: Option<Select>,
}

const MENUS: [Layout; 3] = [
    Layout {
        kind: KIND_AIRSHIP_LIST,
        event: b"hiku2100",
        state: (29, 1),
        row: 7,
        last: 16,
        last_row: LastRow::SameAs(17),
        drawn: 9,
        scroll: Some((25, 15)),
        picked: Some(36),
        select: Some(Select { silent: 34, confirmed: 2 }),
    },
    Layout {
        kind: KIND_AIRSHIP_MENU,
        event: b"hiku2100",
        state: (29, 0),
        row: 7,
        last: 16,
        last_row: LastRow::Is(2),
        drawn: 9,
        scroll: None,
        picked: None,
        select: Some(Select { silent: 33, confirmed: 1 }),
    },
    Layout {
        kind: KIND_AIRSHIP_CONFIRM,
        event: b"hiku2100",
        state: (29, 2),
        row: 7,
        last: 16,
        last_row: LastRow::Is(1),
        drawn: 9,
        scroll: None,
        picked: Some(36),
        select: None,
    },
];

/// The game menu that is up, as the C ABI hands it out (`ffxu_game_menu`).
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Menu {
    /// `KIND_*`; 0 when no supported menu is up (the rest is 0 then).
    pub kind: u32,
    /// The cursor's row, 0-based.
    pub row: i32,
    /// How many rows it has.
    pub count: i32,
    /// The first row shown and how many are shown at once.
    pub top: i32,
    pub visible: i32,
    /// The question: the row it is about. -1 in any other menu.
    pub picked: i32,
    /// What a request may do now ([`CAN_SELECT`], [`CAN_TRIGGER`]); 0 for a menu that is only read, or busy.
    pub can: u32,
}

/// The cursor can be put on a row.
pub const CAN_SELECT: u32 = 1;
/// And the row confirmed.
pub const CAN_TRIGGER: u32 = 2;

/// Game memory a selection may write.
pub trait MenuMem: Source {
    fn put(&mut self, addr: u32, data: &[u8]) -> bool;
}

impl MenuMem for Arc<Arena> {
    fn put(&mut self, addr: u32, data: &[u8]) -> bool {
        if !self.is_mapped(addr, data.len()) {
            return false;
        }
        self.write_bytes(addr, data);
        true
    }
}

fn find<S: Source>(src: &S) -> Option<(&'static Layout, Vars, Menu)> {
    let vars = Vars::find(src)?;
    for m in &MENUS {
        if !event_is(src, m.event) || vars.get(src, m.state.0) != Some(m.state.1) {
            continue;
        }
        let (Some(row), Some(last)) = (vars.get(src, m.row), vars.get(src, m.last)) else { continue };
        let own = match m.last_row {
            LastRow::SameAs(v) => vars.get(src, v) == Some(last),
            LastRow::Is(n) => last == n,
        };
        if !own || row < 0 || row > last {
            continue;
        }
        let count = last + 1;
        let (top, visible) = match m.scroll {
            Some((v, shown)) => (vars.get(src, v)?, shown.min(count)),
            None => (0, count),
        };
        // the list's own `picked` is an old pick: only the question is about a row
        let picked = if m.select.is_none() { m.picked.and_then(|v| vars.get(src, v)).unwrap_or(-1) } else { -1 };
        let can = if m.select.is_some() { CAN_SELECT | CAN_TRIGGER } else { 0 };
        let menu = Menu { kind: m.kind, row, count, top, visible, picked, can };
        return Some((m, vars, menu));
    }
    None
}

/// The supported menu that is up now ([`Menu::default`]: none). Reads only.
#[must_use]
pub fn state<S: Source>(src: &S) -> Menu {
    find(src).map(|(_, _, menu)| menu).or_else(|| engine::find(src).map(|f| f.menu)).unwrap_or_default()
}

/// The first row to show so that `row` is in view, moving the view no further than needed.
#[must_use]
fn top_for(row: i32, top: i32, shown: i32, last: i32) -> i32 {
    let most = (last + 1 - shown).max(0);
    if row < top {
        row
    } else if row > top + shown - 1 {
        row + 1 - shown
    } else {
        top
    }
    .clamp(0, most)
}

/// A selection asked for.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Request {
    /// The menu it is for; [`KIND_NONE`]: whichever is up.
    pub kind: u32,
    /// 0-based.
    pub row: i32,
    /// Confirm the row as well.
    pub trigger: bool,
}

/// The raw buttons `Pad_MapButtons` turns into Confirm (0: none).
fn confirm_buttons<S: Source>(src: &S) -> u16 {
    let mut map = [0u8; 16];
    if !src.read(PAD_BUTTON_MAP, &mut map) {
        return 0;
    }
    (0..16).filter(|&i| map[i] & 0x1f == CONFIRM_BUTTON).fold(0, |raw, i| raw | 1 << i)
}

/// Why `req` cannot be made of `menu`, the one that is up.
fn check_menu(menu: &Menu, req: &Request) -> Result<(), String> {
    if crate::save_borrow::borrowed() {
        return Err(crate::save_borrow::NOT_WHILE_BORROWED.into());
    }
    if menu.kind == KIND_NONE {
        return Err(NO_MENU.into());
    }
    if req.kind != KIND_NONE && req.kind != menu.kind {
        return Err("another game menu is open".into());
    }
    let question = matches!(menu.kind, KIND_AIRSHIP_CONFIRM | engine::KIND_DIALOG_CHOICE);
    if menu.can & CAN_SELECT == 0 {
        return Err(if menu.kind == KIND_AIRSHIP_CONFIRM { PLAYERS } else { "the game's menu is busy" }.into());
    }
    if req.row < 0 || req.row >= menu.count {
        return Err(format!("the menu has {} rows", menu.count));
    }
    if req.trigger && menu.can & CAN_TRIGGER == 0 {
        return Err(if question { PLAYERS } else { "a Confirm does nothing in this menu" }.into());
    }
    Ok(())
}

const PLAYERS: &str = "the game's question is the player's to answer";

/// Why `req` cannot be done now, or the script menu it would act on.
fn check<S: Source>(src: &S, req: &Request) -> Result<(&'static Layout, Select, Vars, Menu), String> {
    let found = find(src);
    check_menu(&found.as_ref().map(|(_, _, menu)| *menu).unwrap_or_default(), req)?;
    let Some((layout, vars, menu)) = found else { return Err(NO_MENU.into()) };
    let Some(select) = layout.select else { return Err(PLAYERS.into()) };
    if req.trigger && confirm_buttons(src) == 0 {
        return Err("no button is mapped to Confirm".into());
    }
    Ok((layout, select, vars, menu))
}

const NO_MENU: &str = "no game menu that can be selected in is open";

/// The ask's look: `req` with the menu that is up named, so that it is never for a later one.
///
/// # Errors
/// Why the request is refused, for the player or a mod's author.
pub fn check_request<S: Source>(src: &S, req: &Request) -> Result<Request, String> {
    let menu = match engine::find(src).filter(|_| find(src).is_none()) {
        Some(f) => check_menu(&f.menu, req).map(|()| f.menu)?,
        None => check(src, req)?.3,
    };
    Ok(Request { kind: menu.kind, ..*req })
}

/// What a pass changed, to look at the result and to put things back.
struct Applied {
    layout: &'static Layout,
    select: Select,
    vars: Vars,
    req: Request,
    /// The variables written and their bytes before.
    before: Vec<(u32, Vec<u8>)>,
    /// `PAD_REPEAT` and `PAD_PRESSED` as the game had them.
    pad: [[u8; 2]; 2],
}

fn write_var<M: MenuMem>(mem: &mut M, vars: &Vars, n: u32, value: i32) -> Option<(u32, Vec<u8>)> {
    let (at, kind) = vars.own_location(mem, n)?;
    let (bits, len) = store_int(kind, value, true)?;
    let mut old = vec![0u8; len as usize];
    (mem.read(at, &mut old) && mem.put(at, &bits.to_le_bytes()[..len as usize])).then_some((at, old))
}

/// Before the event's input pass: the cursor on the row, the redraw silent, and what the script will read of the pad.
fn begin<M: MenuMem>(mem: &mut M, req: Request) -> Result<Applied, String> {
    let (layout, select, vars, menu) = check(mem, &req)?;
    let mut pad = [[0u8; 2]; 2];
    if !mem.read(PAD_REPEAT, &mut pad[0]) || !mem.read(PAD_PRESSED, &mut pad[1]) {
        return Err("the game's pad is not readable".into());
    }
    let mut a = Applied { layout, select, vars, req, before: Vec::new(), pad };
    let mut writes = vec![(layout.row, req.row), (select.silent, 1)];
    if let Some((top, shown)) = layout.scroll {
        writes.push((top, top_for(req.row, menu.top, shown, menu.count - 1)));
    }
    for (n, value) in writes {
        let Some(old) = write_var(mem, &a.vars, n, value) else {
            a.restore(mem);
            return Err("the menu's variables are not writable".into());
        };
        a.before.push(old);
    }
    let confirm = confirm_buttons(mem);
    let pressed = if req.trigger {
        confirm.isolate_lowest_one()
    } else {
        // a Confirm pressed in this very update was meant for the row the cursor was on
        u16::from_le_bytes(pad[1]) & !confirm
    };
    mem.put(PAD_REPEAT, &[0; 2]);
    mem.put(PAD_PRESSED, &pressed.to_le_bytes());
    Ok(a)
}

impl Applied {
    fn restore<M: MenuMem>(&self, mem: &mut M) {
        for (at, old) in &self.before {
            mem.put(*at, old);
        }
    }
}

/// After the pass: the pad as it was, and whether the script did what was asked.
fn end<M: MenuMem>(mem: &mut M, a: &Applied) -> Result<(), String> {
    mem.put(PAD_REPEAT, &a.pad[0]);
    mem.put(PAD_PRESSED, &a.pad[1]);
    let var = |n: u32| a.vars.get(&*mem, n);
    let state = var(a.layout.state.0);
    if a.req.trigger && state == Some(a.select.confirmed) {
        return if a.layout.picked.is_none_or(|v| var(v) == Some(a.req.row)) {
            Ok(())
        } else {
            Err("the game confirmed another row".into())
        };
    }
    // the script clears it as it redraws: still set, it never got to the redraw in this pass
    if var(a.select.silent) != Some(0) {
        a.restore(mem);
        return Err("the game's menu was busy".into());
    }
    if state != Some(a.layout.state.1) {
        return Err("the game's menu closed".into());
    }
    if a.req.trigger {
        return Err("the game did not take the Confirm".into());
    }
    if var(a.layout.drawn) != Some(a.req.row) {
        return Err("the game's cursor went to another row".into());
    }
    Ok(())
}

/// Where a request is.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum Outcome {
    Pending,
    Done,
    Refused(String),
}

/// The one request there is at a time.
struct Slot {
    ticket: i64,
    req: Request,
    /// The game's update it was asked in.
    asked: u32,
    outcome: Outcome,
}

static SLOT: Mutex<Option<Slot>> = Mutex::new(None);
static TICKETS: Mutex<i64> = Mutex::new(0);
/// A request waits: the hook's one load otherwise.
static WAITING: AtomicBool = AtomicBool::new(false);

fn slot() -> MutexGuard<'static, Option<Slot>> {
    SLOT.lock().unwrap_or_else(PoisonError::into_inner)
}

fn expired(asked: u32, frame: u32) -> bool {
    frame < asked || frame - asked > EXPIRES_AFTER
}

const NOT_REACHED: &str = "the game did not get to the menu in time";

/// Queues `req` for the event's next input pass. The ticket for [`outcome`].
///
/// # Errors
/// When a request is still waiting.
pub fn ask(req: Request, frame: u32) -> Result<i64, String> {
    let mut s = slot();
    if s.as_ref().is_some_and(|s| s.outcome == Outcome::Pending && !expired(s.asked, frame)) {
        return Err("a selection is already on its way".into());
    }
    let mut n = TICKETS.lock().unwrap_or_else(PoisonError::into_inner);
    *n += 1;
    *s = Some(Slot { ticket: *n, req, asked: frame, outcome: Outcome::Pending });
    WAITING.store(true, Ordering::Release);
    Ok(*n)
}

/// How the request `ticket` went; `None` for one that is not the last asked.
#[must_use]
pub fn outcome(ticket: i64, frame: u32) -> Option<Outcome> {
    let mut s = slot();
    let s = s.as_mut().filter(|s| s.ticket == ticket)?;
    if s.outcome == Outcome::Pending && expired(s.asked, frame) {
        s.outcome = Outcome::Refused(NOT_REACHED.into());
        WAITING.store(false, Ordering::Release);
    }
    Some(s.outcome.clone())
}

/// Nothing waits any more (`Game::stop`).
pub fn reset() {
    *slot() = None;
    WAITING.store(false, Ordering::Release);
}

/// Hooks the event's worker pass and the engine menus' controllers (before the boot).
pub fn register(table: &mut Table) {
    assert!(table.chain(RUN_CTRL_WORKERS, Link::Rust(on_run_ctrl_workers)), "missing menu_select port");
    register_controllers(table);
}

/// Hooks the engine menus' controllers alone.
fn register_controllers(table: &mut Table) {
    for form in engine::FORMS {
        let at = form.controller();
        assert!(table.chain(at, Link::Rust(on_controller)), "missing menu_select port {at:#x}");
    }
}

/// The request that waits, when it is one for a script's menu (`script`) or for the engine's.
fn waiting(slot: &mut Option<Slot>, script: bool) -> Option<&mut Slot> {
    slot.as_mut().filter(|s| s.outcome == Outcome::Pending && (s.req.kind <= KIND_AIRSHIP_CONFIRM) == script)
}

/// A refusal goes into the run's notes. What worked does not: only the first 400 notes of a run are kept for a crash
/// report, and a mod may move a cursor all the time.
fn note(req: &Request, frame: u32, result: &Result<(), String>) {
    if let Err(why) = result {
        let (row, trigger) = (req.row, req.trigger);
        ffx_host::log::note(&format!("ffx game menu: refused row {row} trigger {trigger} in update {frame}: {why}"));
    }
}

impl From<Result<(), String>> for Outcome {
    fn from(result: Result<(), String>) -> Self {
        result.map_or_else(Self::Refused, |()| Self::Done)
    }
}

/// One of the engine's controllers, about to run for the menu record in its first argument.
fn on_controller(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !WAITING.load(Ordering::Acquire) {
        return next.call(e, args);
    }
    let (controller, at, frame) = (next.addr(e), args.arg(Conv::Cdecl, 0), e.shared().clock.frame());
    let mut mem = Arc::clone(e.shared().arena());
    let mut held = slot();
    let Some(s) = waiting(&mut held, false) else {
        drop(held);
        return next.call(e, args);
    };
    if expired(s.asked, frame) {
        s.outcome = Outcome::Refused(NOT_REACHED.into());
        WAITING.store(false, Ordering::Release);
        drop(held);
        return next.call(e, args);
    }
    let found = engine::find(&mem);
    // another menu's controller, or an update in which the player presses something: the next one
    let mine = found.is_none_or(|f| f.form.controller() == controller && f.at == at);
    if !mine || engine::player_presses(&mem) {
        drop(held);
        return next.call(e, args);
    }
    // from here on no hook below this one takes the lock again
    WAITING.store(false, Ordering::Release);
    let begun = check_menu(&found.map(|f| f.menu).unwrap_or_default(), &s.req).and_then(|()| {
        let found = found.ok_or(NO_MENU)?;
        let mut call = |_: &mut Arc<Arena>, f: u32, words: &[u32]| e.call_cdecl(f, words).unwrap_or(0);
        engine::begin(&mut mem, &found, &s.req, &mut call).map(|a| (found, a))
    });
    let ret = next.call(e, args);
    let result = begun.and_then(|(found, a)| engine::end(&mut mem, &found, &s.req, &a));
    note(&s.req, frame, &result);
    s.outcome = result.into();
    ret
}

fn on_run_ctrl_workers(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !WAITING.load(Ordering::Acquire)
        || !e.is_main()
        || args.arg(Conv::Cdecl, 0) != CTRL_WORK_0
        || args.arg(Conv::Cdecl, 1) == 0
    {
        return next.call(e, args);
    }
    let frame = e.shared().clock.frame();
    // held over the pass: an ask or a look from Unity's thread waits for the answer, a millisecond at most
    let mut held = slot();
    let Some(s) = waiting(&mut held, true) else {
        drop(held); // the engine's: its controller's
        return next.call(e, args);
    };
    WAITING.store(false, Ordering::Release);
    if expired(s.asked, frame) {
        s.outcome = Outcome::Refused(NOT_REACHED.into());
        return next.call(e, args);
    }
    let mut mem = Arc::clone(e.shared().arena());
    let (ret, result) = match begin(&mut mem, s.req) {
        Ok(a) => {
            let ret = next.call(e, args);
            (ret, end(&mut mem, &a))
        }
        Err(why) => (next.call(e, args), Err(why)),
    };
    note(&s.req, frame, &result);
    s.outcome = result.into();
    ret
}

#[cfg(test)]
mod tests;
