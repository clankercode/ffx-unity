// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane menu-instant-select-lists): the engine's own menus, for `menu_select`.
//
// Header block: native/include/ffx_unity_game_menu.h.

//! The Triangle menu, its pages' lists, the shops' and a dialog's choice. FFX.exe runs these, not a script: every
//! update the menu's owner calls one *controller* with the menu's record, and the controller reads the pad, moves the
//! cursor, sounds it and takes the Confirm. Six controllers cover all of them ([`Form`]):
//!
//! | form | controller | cursor | rows, first shown, shown at once | takes input in |
//! | --- | --- | --- | --- | --- |
//! | main menu | `0x008e0350` | `i32 0x01871548` | `i32 0x01871688` | `+0x1c` 5 |
//! | list, one column | `0x008b44b0` | `+0x48` | `+0x30`, `+0x32`, `+0x3a` | `+0x28` 2 |
//! | list, two columns | `0x008d0eb0` | `+0x48`, an entry | `+0x30` entries, `+0x32` and `+0x3a` lines | `+0x28` 2, 3 |
//! | items and commands, two columns | `0x008c6dd0` | line `+0x48`, column `+0x58` | `+0x94` entries, lines as above | `+0x28` 2 |
//! | tabs | `0x008e3880` | `+0x48` | `+0x30` | `+0x28` 5, faded in |
//! | dialog choice | `0x008b64e0` | `i8 +2` of the text box | `+4`..`+5` | not all picks made |
//!
//! (`docs/formats/menu.md` and `ffx-menu`'s `tk.rs` in ffx-rust.) [`WINDOWS`] says which record is which menu: where the
//! game keeps it, the page that must be open, and the control function it must have.
//!
//! **A jump** is made just before the controller runs: the cursor on the entry, the view moved no further than it must,
//! and the help line set by the game's own function, which is all a walk with the keys leaves behind. No direction is
//! pressed, so the controller has nothing to sound. A trigger gives that one call a pressed Confirm, and the game
//! decides: it sounds the Confirm, or its refusal, itself.
//!
//! **The player goes first.** In an update in which the player presses anything the request waits for the next one: no
//! press is taken from them, and none meant for one row lands on another.
//!
//! **Only what a list can undo.** Yes/no windows, amounts and targets are no menu here. A dialog's choice can be put on
//! an answer, never answered.

use super::{MenuMem, Menu, Request, top_for};
use crate::battle::Source;

/// `g_TkMenuMainActiveMask`: a bit per open menu slot; `g_TkMenuSlots`: each slot's record.
const MENU_MASK: u32 = 0x0184_08ec;
const MENU_SLOTS: u32 = 0x0184_0888;
const MAIN_CURSOR: u32 = 0x0187_1548;
const MAIN_COUNT: u32 = 0x0187_1688;
/// The tab bar (`g_TkMenuSubCmdWindow`) and the yes/no window (`TkMn2GetListMax2`).
const TABS_WINDOW: u32 = 0x023c_c128;
const YES_NO_WINDOW: u32 = 0x023c_c120;
/// `g_TkMenuHelpMessage`: the line shown, the one before, its timer.
const HELP_LINE: u32 = 0x0184_1c00;
/// `g_TkMenuDummyControlerFlag`: 1 while a tutorial plays the pad.
const DUMMY_PAD: u32 = 0x0186_a430;
/// The menus' two sets of pad words (`TOMenuGetControlPad`): held, pressed, repeated.
const PAD_SETS: [u32; 2] = [0x025d_09d2, 0x025d_09e2];
const PAD_CONFIRM: u16 = 0x20;
/// The aeon growth page's step and the customise page's: 2 while the list has the pad.
const GROWTH_STEP: u32 = 0x0186_a610;
const CUSTOMIZE_STEP: u32 = 0x0186_aa68;
/// The dialogs: `g_TOMessageWindowSlots`, the message records, and the text boxes with the choice.
const DIALOG_SLOTS: u32 = 0x0186_5b3c;
const DIALOG_MESSAGES: u32 = 0x0186_76f0;
const DIALOG_BOXES: u32 = 0x0186_8a90;

pub const KIND_MAIN_MENU: u32 = 4;
pub const KIND_MENU_TABS: u32 = 5;
pub const KIND_ITEMS: u32 = 6;
pub const KIND_ITEM_SORT: u32 = 7;
pub const KIND_GEAR_SORT: u32 = 8;
pub const KIND_KEY_ITEMS: u32 = 9;
pub const KIND_ABILITIES: u32 = 10;
pub const KIND_EQUIPMENT: u32 = 11;
pub const KIND_OVERDRIVES: u32 = 12;
pub const KIND_OVERDRIVE_MODES: u32 = 13;
pub const KIND_AEON_GROWTH: u32 = 14;
pub const KIND_AEON_STATS: u32 = 15;
pub const KIND_CUSTOMIZE_GEAR: u32 = 16;
pub const KIND_CUSTOMIZE_ABILITIES: u32 = 17;
pub const KIND_GEAR_SHOP_BUY: u32 = 18;
pub const KIND_GEAR_SHOP_SELL: u32 = 19;
pub const KIND_ITEM_SHOP_BUY: u32 = 20;
pub const KIND_ITEM_SHOP_SELL: u32 = 21;
pub const KIND_DIALOG_CHOICE: u32 = 22;

/// A controller: how its record is laid out.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Form {
    /// `TkMenuCtrlMain`.
    Main,
    /// `TkMenuListWindowCtrl`.
    List,
    /// `TkMn2CtrlSelItemsWindow`.
    Pairs,
    /// `MenuItem_ListWindowCtrl`.
    Grid,
    /// `MenuSubCmd_FlipWindowCtrl`.
    Tabs,
    /// `TOFuncPadMessageSelect`.
    Choice,
}

pub const FORMS: [Form; 6] = [Form::Main, Form::List, Form::Pairs, Form::Grid, Form::Tabs, Form::Choice];

impl Form {
    #[must_use]
    pub const fn controller(self) -> u32 {
        match self {
            Self::Main => 0x008e_0350,
            Self::List => 0x008b_44b0,
            Self::Pairs => 0x008d_0eb0,
            Self::Grid => 0x008c_6dd0,
            Self::Tabs => 0x008e_3880,
            Self::Choice => 0x008b_64e0,
        }
    }
}

/// The engine menu that is up.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Found {
    pub form: Form,
    /// What its controller is called with: the record, or the dialog's window.
    pub at: u32,
    pub menu: Menu,
}

/// Where a list has the pad: its page's slot and step.
#[derive(Clone, Copy, Debug)]
struct Page {
    slot: u32,
    step: u32,
    /// A step of the list's own beside it, 2 or whatever this says.
    also: Option<(u32, u32)>,
}

/// One list: its page, the word that points at its record, and the control function the record must have.
#[derive(Clone, Copy, Debug)]
struct Window {
    kind: u32,
    page: Page,
    record: u32,
    control: u32,
    form: Form,
    /// A Confirm picks the entry (in the others it only leaves the list).
    confirms: bool,
}

const fn window(kind: u32, slot: u32, step: u32, record: u32, control: u32, form: Form) -> Window {
    Window { kind, page: Page { slot, step, also: None }, record, control, form, confirms: true }
}

impl Window {
    const fn read_only(self) -> Self {
        Self { confirms: false, ..self }
    }
    const fn also(self, word: u32, value: u32) -> Self {
        Self { page: Page { also: Some((word, value)), ..self.page }, ..self }
    }
}

const WINDOWS: [Window; 16] = [
    window(KIND_ITEMS, 3, 6, 0x0186_a394, 0x008c_6dd0, Form::Grid),
    window(KIND_ITEM_SORT, 3, 0x1b, 0x0186_a394, 0x008c_6dd0, Form::Grid),
    window(KIND_GEAR_SORT, 3, 0x27, 0x0186_a37c, 0x008c_7630, Form::List),
    window(KIND_KEY_ITEMS, 3, 0x2f, 0x0186_a398, 0x008c_6dd0, Form::Grid).read_only(),
    window(KIND_ABILITIES, 2, 4, 0x0186_a394, 0x008c_6dd0, Form::Grid),
    window(KIND_EQUIPMENT, 4, 0x13, 0x0186_a61c, 0x008b_44b0, Form::List),
    window(KIND_OVERDRIVES, 21, 9, 0x0186_a714, 0x008d_0e90, Form::Pairs).read_only(),
    window(KIND_OVERDRIVE_MODES, 21, 6, 0x0186_a718, 0x008d_0e90, Form::Pairs),
    window(KIND_AEON_GROWTH, 7, 0x12, 0x0186_a5a8, 0x008c_d460, Form::List).also(GROWTH_STEP, 2),
    window(KIND_AEON_STATS, 7, 0x1a, 0x0186_a5ac, 0x008c_d6d0, Form::List),
    window(KIND_CUSTOMIZE_GEAR, 9, 1, 0x0186_aa30, 0x008d_5830, Form::List).also(CUSTOMIZE_STEP, 2),
    window(KIND_CUSTOMIZE_ABILITIES, 9, 1, 0x0186_aa34, 0x008d_5810, Form::List).also(CUSTOMIZE_STEP, 7),
    window(KIND_GEAR_SHOP_BUY, 12, 0xc, 0x0186_aaf0, 0x008d_77f0, Form::List),
    window(KIND_GEAR_SHOP_SELL, 12, 0x19, 0x0186_aaf4, 0x008d_79c0, Form::List),
    window(KIND_ITEM_SHOP_BUY, 13, 0xa, 0x0186_ac34, 0x008d_9da0, Form::List),
    window(KIND_ITEM_SHOP_SELL, 13, 0x15, 0x0186_ac38, 0x008d_9df0, Form::Pairs),
];
/// The pages with a tab bar: Items, Aeons, the two shops, Overdrive.
const TAB_PAGES: u32 = 1 << 3 | 1 << 7 | 1 << 12 | 1 << 13 | 1 << 21;
/// The main menu's step with the pad.
const MAIN_INPUT: u32 = 5;

/// A word of game memory; 0 where nothing is mapped.
fn word<const N: usize, S: Source>(src: &S, at: u32) -> [u8; N] {
    let mut b = [0; N];
    if src.read(at, &mut b) { b } else { [0; N] }
}
fn u32_at<S: Source>(src: &S, at: u32) -> u32 {
    u32::from_le_bytes(word(src, at))
}
fn u16_at<S: Source>(src: &S, at: u32) -> u16 {
    u16::from_le_bytes(word(src, at))
}
fn i16_at<S: Source>(src: &S, at: u32) -> i32 {
    i32::from(u16_at(src, at).cast_signed())
}
fn u8_at<S: Source>(src: &S, at: u32) -> u8 {
    word::<1, S>(src, at)[0]
}
fn i8_at<S: Source>(src: &S, at: u32) -> i32 {
    i32::from(u8_at(src, at).cast_signed())
}

/// The record a word points at, while it is one in use that is not closing.
fn record<S: Source>(src: &S, at: u32) -> Option<u32> {
    let w = u32_at(src, at);
    (w != 0 && u8_at(src, w.wrapping_add(0x40)) != 0 && u8_at(src, w.wrapping_add(0x41)) == 0).then_some(w)
}

/// Whether the record's controller reads the pad in its next run.
fn takes_input<S: Source>(src: &S, form: Form, at: u32) -> bool {
    let state = |o: u32| u32_at(src, at.wrapping_add(o));
    match form {
        Form::Main => state(0x1c) == MAIN_INPUT,
        Form::List | Form::Grid => state(0x28) == 2,
        Form::Pairs => matches!(state(0x28), 2 | 3),
        Form::Tabs => state(0x28) == 5 && u16_at(src, at.wrapping_add(0x46)) == 0x1000,
        Form::Choice => true, // its window is only found while it does
    }
}

/// The record's cursor, entries, first line shown, lines shown at once and entries a line.
fn rows<S: Source>(src: &S, form: Form, at: u32) -> [i32; 5] {
    let o = |o: u32| at.wrapping_add(o);
    let half = |a: u32| i32::from(u16_at(src, o(a)));
    match form {
        Form::Main => {
            let count = u32_at(src, MAIN_COUNT).cast_signed();
            [u32_at(src, MAIN_CURSOR).cast_signed(), count, 0, count, 1]
        }
        Form::List => [i16_at(src, o(0x48)), half(0x30), i16_at(src, o(0x32)), half(0x3a), 1],
        Form::Pairs => [i16_at(src, o(0x48)), half(0x30), i16_at(src, o(0x32)), half(0x3a), 2],
        Form::Grid => {
            let column = i32::from(u32_at(src, column(src, at)) != 0);
            let count = u32_at(src, o(0x94)).cast_signed();
            [2 * i16_at(src, o(0x48)) + column, count, i16_at(src, o(0x32)), half(0x3a), 2]
        }
        Form::Tabs => [i16_at(src, o(0x48)), half(0x30), 0, half(0x30), 1],
        Form::Choice => {
            let text = u32_at(src, DIALOG_BOXES.wrapping_add(at.wrapping_mul(4)));
            let [row, first, end] = [2, 4, 5].map(|k| i8_at(src, text.wrapping_add(k)));
            [row - first, end - first, 0, end - first, 1]
        }
    }
}

/// Where a [`Form::Grid`] keeps the column of the pick it is at.
fn column<S: Source>(src: &S, at: u32) -> u32 {
    let picked = i8_at(src, at.wrapping_add(0x45)).max(0).cast_unsigned();
    at.wrapping_add(0x58).wrapping_add(4 * picked)
}

/// The first of two entries, taken up already; -1 without one.
fn taken_up<S: Source>(src: &S, form: Form, at: u32) -> i32 {
    if !matches!(form, Form::List | Form::Grid) || i8_at(src, at.wrapping_add(0x45)) < 1 {
        return -1;
    }
    let line = i16_at(src, at.wrapping_add(0x2c));
    if form == Form::List { line } else { 2 * line + i32::from(u32_at(src, at.wrapping_add(0x58)) != 0) }
}

fn found<S: Source>(src: &S, kind: u32, form: Form, at: u32, confirms: bool) -> Option<Found> {
    let [row, count, line, lines, columns] = rows(src, form, at);
    if row < 0 || row >= count || line < 0 || lines <= 0 {
        return None;
    }
    let top = line * columns;
    let can = if takes_input(src, form, at) && u8_at(src, DUMMY_PAD) != 1 {
        super::CAN_SELECT | if confirms { super::CAN_TRIGGER } else { 0 }
    } else {
        0
    };
    let visible = (lines * columns).min(count - top);
    Some(Found { form, at, menu: Menu { kind, row, count, top, visible, picked: taken_up(src, form, at), can } })
}

/// The engine menu that is up. Reads only.
#[must_use]
pub fn find<S: Source>(src: &S) -> Option<Found> {
    let open = u32_at(src, MENU_MASK);
    if open == 0 {
        return dialog(src);
    }
    if record(src, YES_NO_WINDOW).is_some() {
        return None;
    }
    let step = |slot: u32| u32_at(src, u32_at(src, MENU_SLOTS + 4 * slot).wrapping_add(0x1c));
    // a record whose list waits for a pick: its answer is not in yet
    let waits = |at: u32, control: u32| {
        record(src, at).filter(|&w| {
            let answer = i8_at(src, w.wrapping_add(0x45));
            let picks = i32::from(u8_at(src, w.wrapping_add(0x42)));
            u32_at(src, w.wrapping_add(0xc)) == control && (0..picks).contains(&answer)
        })
    };
    if open & 1 << 1 != 0 && step(1) == MAIN_INPUT {
        return found(src, KIND_MAIN_MENU, Form::Main, u32_at(src, MENU_SLOTS + 4), true);
    }
    for w in &WINDOWS {
        let Page { slot, step: at_step, also } = w.page;
        if open & 1 << slot == 0 || step(slot) != at_step || also.is_some_and(|(at, value)| u32_at(src, at) != value) {
            continue;
        }
        if let Some(at) = waits(w.record, w.control) {
            return found(src, w.kind, w.form, at, w.confirms);
        }
    }
    if open & TAB_PAGES == 0 {
        return None;
    }
    let at = waits(TABS_WINDOW, Form::Tabs.controller())?;
    found(src, KIND_MENU_TABS, Form::Tabs, at, true)
}

/// The dialog window that waits for the player's pick. Two that wait at once are none: the pad moves both.
fn dialog<S: Source>(src: &S) -> Option<Found> {
    let waits = |&i: &u32| {
        let [slot, message, text] = [DIALOG_SLOTS, DIALOG_MESSAGES, DIALOG_BOXES].map(|at| u32_at(src, at + 4 * i));
        slot != 0
            && u16_at(src, slot) != 0
            && u16_at(src, slot.wrapping_add(6)) == 1
            && u16_at(src, message.wrapping_add(0x2c)) == 2
            && u32_at(src, message.wrapping_add(0xfc)) == Form::Choice.controller()
            && u8_at(src, text.wrapping_add(1)) != 2
            && i8_at(src, text.wrapping_add(7)) < i8_at(src, text.wrapping_add(6))
    };
    let mut windows = (0..8u32).filter(waits);
    let (window, None) = (windows.next()?, windows.next()) else { return None };
    found(src, KIND_DIALOG_CHOICE, Form::Choice, window, false)
}

/// Whether the player presses anything the menus read in this update.
#[must_use]
pub fn player_presses<S: Source>(src: &S) -> bool {
    PAD_SETS.iter().any(|&set| u16_at(src, set + 2) != 0 || u16_at(src, set + 4) != 0)
}

/// What a jump changed.
pub struct Applied {
    /// Each place written and its bytes before, in the order written.
    before: Vec<(u32, Vec<u8>)>,
    /// The pad words, when a Confirm was put in them.
    pad: Option<[[u8; 4]; 2]>,
}

impl Applied {
    fn write<M: MenuMem>(&mut self, mem: &mut M, at: u32, data: &[u8]) -> Result<(), String> {
        let mut old = vec![0; data.len()];
        if !mem.read(at, &mut old) || !mem.put(at, data) {
            self.restore(mem);
            return Err("the menu's memory is not writable".into());
        }
        self.before.push((at, old));
        Ok(())
    }
    fn restore<M: MenuMem>(&self, mem: &mut M) {
        for (at, old) in self.before.iter().rev() {
            mem.put(*at, old);
        }
    }
}

/// Calls one of the game's functions.
pub type Call<'a, M> = &'a mut dyn FnMut(&mut M, u32, &[u32]) -> u32;

/// Just before the controller: the cursor on the entry, the view, the help line, and for a trigger the Confirm.
///
/// # Errors
/// Why it cannot be done; nothing is changed then.
pub fn begin<M: MenuMem>(mem: &mut M, found: &Found, req: &Request, call: Call<'_, M>) -> Result<Applied, String> {
    let mut a = Applied { before: Vec::new(), pad: None };
    if req.row != found.menu.row {
        move_to(mem, &mut a, found, req.row)?;
        help(mem, &mut a, found, req.row, call)?;
    }
    if req.trigger {
        if found.form == Form::Pairs {
            // its first press takes it from step 2 to 3, whether it takes the Confirm or not
            let (at, mut step) = (found.at.wrapping_add(0x28), vec![0; 4]);
            mem.read(at, &mut step);
            a.before.push((at, step));
        }
        // pressed and repeated, as a real press is in its first update
        let mut pad = [[0; 4]; 2];
        for (set, old) in PAD_SETS.iter().zip(&mut pad) {
            mem.read(set + 2, old);
            let [lo, hi] = PAD_CONFIRM.to_le_bytes();
            mem.put(set + 2, &[lo, hi, lo, hi]);
        }
        a.pad = Some(pad);
    }
    Ok(a)
}

/// The cursor on `row`, and the view moved no further than it must.
fn move_to<M: MenuMem>(mem: &mut M, a: &mut Applied, found: &Found, row: i32) -> Result<(), String> {
    let at = |o: u32| found.at.wrapping_add(o);
    let half = |n: i32| [n.to_le_bytes()[0], n.to_le_bytes()[1]];
    let [_, count, top, shown, columns] = rows(mem, found.form, found.at);
    let line = row / columns;
    match found.form {
        Form::Main => a.write(mem, MAIN_CURSOR, &row.to_le_bytes())?,
        Form::Choice => {
            let text = u32_at(mem, DIALOG_BOXES + 4 * found.at);
            let first = u8_at(mem, text.wrapping_add(4));
            a.write(mem, text.wrapping_add(2), &[first.wrapping_add(row.to_le_bytes()[0])])?;
        }
        Form::Grid => {
            let column = column(mem, found.at);
            a.write(mem, at(0x48), &half(line))?;
            a.write(mem, column, &(row % columns).to_le_bytes())?;
        }
        Form::List | Form::Pairs | Form::Tabs => a.write(mem, at(0x48), &half(row))?,
    }
    if matches!(found.form, Form::List | Form::Pairs | Form::Grid) {
        let to = half(top_for(line, top, shown, (count - 1) / columns));
        a.write(mem, at(0x32), &to)?;
        a.write(mem, at(0x34), &to)?;
    }
    Ok(())
}

/// The help line of the entry the cursor is on now, set as the controller sets it after a key. The one-column lists' is
/// set by their page once the controller is back.
fn help<M: MenuMem>(mem: &mut M, a: &mut Applied, found: &Found, row: i32, call: Call<'_, M>) -> Result<(), String> {
    const SET: u32 = 0x008a_aeb0;
    if matches!(found.form, Form::List | Form::Choice) {
        return Ok(());
    }
    let mut line = [0; 12];
    if !mem.read(HELP_LINE, &mut line) {
        a.restore(mem);
        return Err("the menu's help line is not readable".into());
    }
    a.before.push((HELP_LINE, line.to_vec()));
    match found.form {
        Form::Main => {
            let option = call(mem, 0x008e_2270, &[row.cast_unsigned()]);
            let text = call(mem, 0x008d_df60, &[option]);
            call(mem, SET, &[text]);
        }
        Form::Tabs => {
            let text = u32_at(mem, found.at.wrapping_add(0x5c).wrapping_add(12 * row.cast_unsigned()));
            call(mem, SET, &[text]);
        }
        Form::Pairs => {
            call(mem, 0x008d_1a20, &[found.at]);
        }
        Form::Grid => {
            call(mem, 0x008c_7650, &[found.at]);
        }
        Form::List | Form::Choice => {}
    }
    Ok(())
}

/// Whether the controller took a Confirm in the run that just ended.
fn taken<S: Source>(src: &S, form: Form, at: u32) -> bool {
    let state = u32_at(src, at.wrapping_add(0x28));
    match form {
        Form::Main => u32_at(src, at.wrapping_add(0x1c)) != MAIN_INPUT,
        Form::List => state == 0xf,
        Form::Pairs => state == 0xc,
        Form::Grid => state == 0x11,
        Form::Tabs => state == 6,
        Form::Choice => false,
    }
}

/// Just after it: the pad as it was, and whether the game did what was asked; if not, everything is put back.
///
/// # Errors
/// What went wrong.
pub fn end<M: MenuMem>(mem: &mut M, found: &Found, req: &Request, applied: &Applied) -> Result<(), String> {
    for (set, old) in PAD_SETS.iter().zip(applied.pad.iter().flatten()) {
        mem.put(set + 2, old);
    }
    let why = if rows(mem, found.form, found.at)[0] != req.row {
        "the game's cursor went to another row"
    } else if req.trigger && !taken(mem, found.form, found.at) {
        "the game refused the entry"
    } else {
        return Ok(());
    };
    applied.restore(mem);
    Err(why.into())
}

#[cfg(test)]
mod tests;
