// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane menu-instant-select-lists): the engine's menus, opened by the game's own openers and run by its own
// controllers (ffx-rust's ports, held to FFX.exe by its oracle), so a jump is held against what the keys do.

use ffx_bridge::Mem;
use ffx_menu::tk::bridge as tk;

use super::super::tests::{PAGE, World};
use super::super::{CAN_SELECT, CAN_TRIGGER, KIND_NONE, Menu, Request, check_menu, state};
// by name: `Source::read` would be in the way of `Mem::read`
use super::{
    CUSTOMIZE_STEP, DIALOG_BOXES, DIALOG_MESSAGES, DIALOG_SLOTS, DUMMY_PAD, FORMS, Form, HELP_LINE, KIND_ABILITIES,
    KIND_AEON_GROWTH, KIND_AEON_STATS, KIND_CUSTOMIZE_ABILITIES, KIND_CUSTOMIZE_GEAR, KIND_DIALOG_CHOICE,
    KIND_EQUIPMENT, KIND_GEAR_SHOP_BUY, KIND_GEAR_SHOP_SELL, KIND_GEAR_SORT, KIND_ITEMS, KIND_ITEM_SHOP_BUY,
    KIND_ITEM_SHOP_SELL, KIND_ITEM_SORT, KIND_KEY_ITEMS, KIND_MAIN_MENU, KIND_MENU_TABS, KIND_OVERDRIVES,
    KIND_OVERDRIVE_MODES, MAIN_COUNT, MENU_MASK, MENU_SLOTS, PAD_CONFIRM, PAD_SETS, TABS_WINDOW, YES_NO_WINDOW, begin,
    end, find, player_presses,
};

const UP: u16 = 0x1000;
const RIGHT: u16 = 0x2000;
const DOWN: u16 = 0x4000;
const LEFT: u16 = 0x8000;
const CANCEL: u16 = 0x40;
const SOUND: u32 = 0x0088_6e80;
/// `SndPlayClick`: what a dialog's choice sounds with.
const CLICK: u32 = 0x0088_6ba0;
const REFUSED: u32 = 0x8000_0003;
const ITEMS: u32 = 0x0159_7770;
/// The slots' records, the texts of a tab bar, the dialog's objects.
const RECORDS: u32 = 0x0300_0000;
const TEXTS: u32 = 0x0301_0000;
const DIALOG: u32 = 0x0302_0000;
const WINDOWS_AT: u32 = 0x0184_0900;
/// The entry every list refuses to confirm.
const BAD: i32 = 5;

/// The request on its way and how it went, as the hook keeps them.
#[derive(Default)]
struct Play {
    req: Option<Request>,
    result: Option<Result<(), String>>,
}

/// The game's functions the menus call: the ones that matter run as the game's, the others answer 0.
fn game(h: &mut World, p: &mut Play, f: u32, a: &[u32]) -> u32 {
    let arg = |i: usize| a.get(i).copied().unwrap_or(0);
    if FORMS.iter().any(|form| form.controller() == f) {
        return controller(h, p, f, arg(0));
    }
    let entry = |h: &World, i: u32, o: u32| u32::from(h.read::<u8>(ITEMS + 4 * i + o));
    match f {
        SOUND | CLICK => {
            h.sounds.push(arg(0));
            0
        }
        0x008b_e410 | 0x008b_e4b0 | 0x008b_e470 => {
            let which = [0x008b_e410, 0x008b_e4b0, 0x008b_e470].iter().position(|&g| g == f).unwrap();
            let dummy = u32::from(h.read::<u8>(DUMMY_PAD));
            u32::from(ffx_system::pad::bridge::control_pad(h, which, dummy))
        }
        0x008a_a1a0 => tk::tk_menu_main_alloc_window(h),
        0x008a_ab00 => tk::tk_menu_main_regist_window(h, arg(0), &mut |h, f, a| game(h, p, f, a)),
        0x008a_aeb0 => {
            tk::tk_menu_set_help_message(h, arg(0).cast_signed());
            0
        }
        0x008c_7650 => tk::menu_item_refresh_help(h, arg(0), &mut |h, f, a| game(h, p, f, a)).unwrap_or(0),
        0x008d_1a20 => {
            tk::tk_mn2_draw_sel_items_help(h, arg(0), &mut |h, f, a| game(h, p, f, a));
            0
        }
        // the main menu's options
        0x008e_2270 => tk::tk_menu_main_get_option_menu(h, arg(0).cast_signed()),
        0x008e_2280 => h.read(MAIN_COUNT),
        0x008e_2290 => tk::tk_menu_main_get_option_enabled(h, arg(0).cast_signed()).cast_unsigned(),
        // whether an entry can be confirmed (the callbacks at +0x1c): its last byte
        0x008c_6a30 | 0x008c_6a40 | 0x008d_9b00 | 0x008c_f960 | 0x008c_d420 | 0x008d_57a0 | 0x008d_5730 | 0x008d_75d0 => {
            entry(h, arg(1), 3)
        }
        // how many items, key items; whether a key item is owned
        0x008c_8c30 | 0x008c_8a10 | 0x008c_8a20 | 0x008c_8a00 => h.read(0x0186_a384),
        0x008a_b2c0 => 1,
        // a help text for each item, command, ability, stat, option
        0x008a_98f0 | 0x008d_dea0 | 0x008c_19e0 | 0x008c_1960 | 0x008c_1b30 | 0x008d_df60 | 0x008b_ee90 => 0x5000_0000 + arg(0),
        _ => 0,
    }
}

/// One of the controllers, with the request around it as the hook puts it.
fn controller(h: &mut World, p: &mut Play, f: u32, at: u32) -> u32 {
    let found = find(h).filter(|m| m.form.controller() == f && m.at == at);
    let mut begun = None;
    if let (Some(m), Some(req)) = (found, p.req) {
        p.req = None;
        match check_menu(&m.menu, &req).and_then(|()| begin(h, &m, &req, &mut |h, f, a| game(h, &mut Play::default(), f, a))) {
            Ok(applied) => begun = Some((m, req, applied)),
            Err(why) => p.result = Some(Err(why)),
        }
    }
    let mut call = |h: &mut World, f: u32, a: &[u32]| game(h, p, f, a);
    let eax = match f {
        0x008e_0350 => tk::tk_menu_ctrl_main(h, at, &mut call),
        0x008b_44b0 => {
            tk::tk_menu_list_window_ctrl(h, at, &mut call);
            0
        }
        0x008d_0eb0 => {
            tk::tk_mn2_ctrl_sel_items_window(h, at, &mut call);
            0
        }
        0x008c_6dd0 => tk::menu_item_list_window_ctrl(h, at, &mut call),
        0x008e_3880 => tk::menu_sub_cmd_flip_window_ctrl(h, at, &mut call),
        _ => ffx_system::tolib::bridge::func_pad_message_select(h, at, call),
    };
    if let Some((m, req, applied)) = begun {
        p.result = Some(end(h, &m, &req, &applied));
    }
    eax
}

/// One of the game's updates with these buttons pressed: every open menu's control step.
fn tick(h: &mut World, p: &mut Play, keys: u16) {
    for set in PAD_SETS {
        h.write(set, [keys; 3]);
    }
    if h.read::<u32>(MENU_MASK) & 2 != 0 {
        let m = h.read(MENU_SLOTS + 4);
        controller(h, p, Form::Main.controller(), m);
    }
    for k in 0..32u32 {
        let w = WINDOWS_AT + 0x98 * k;
        if h.read::<u8>(w + 0x40) == 0 {
            continue;
        }
        let f: u32 = h.read(w + 0xc);
        let mut call = |h: &mut World, f: u32, a: &[u32]| game(h, p, f, a);
        match f {
            0x008d_9df0 => tk::menu_list_window_ctrl_by_row(h, 0, w, &mut call),
            0x008c_7630 => tk::menu_list_window_ctrl_by_row(h, 1, w, &mut call),
            0x008d_0e90 => tk::menu_list_window_ctrl_by_row(h, 2, w, &mut call),
            0x008d_5810 => tk::menu_kaizou_list_window_ctrl(h, w, &mut call),
            0x008d_5830 => tk::update_gear_customization_menu_state(h, w, TEXTS + 0x800, &mut call),
            0x008d_77f0 => tk::menu_wshop_stock_window_ctrl(h, w, &mut call),
            0x008d_79c0 => tk::menu_wshop_sub_window1_ctrl(h, w, TEXTS + 0x800, &mut call),
            0x008d_9da0 => tk::menu_wshop_buy_window_ctrl(h, w, &mut call),
            0x008c_d6d0 => tk::menu_summon_window_ctrl(h, w, &mut call),
            0x008c_d460 => tk::menu_summon_grow_window_ctrl(h, w, &mut call),
            _ => call(h, f, &[w]),
        };
    }
    // TOControlMessageWindow: a window that waits for the pad
    for i in 0..8u32 {
        let (slot, msg): (u32, u32) = (h.read(DIALOG_SLOTS + 4 * i), h.read(DIALOG_MESSAGES + 4 * i));
        if slot != 0 && h.read::<u16>(slot) != 0 && h.read::<u16>(slot + 6) == 1 && h.read::<u16>(msg + 0x2c) == 2 {
            let f = h.read(msg + 0xfc);
            game(h, p, f, &[i]);
        }
    }
    for set in PAD_SETS {
        h.write(set, [0u16; 3]);
    }
}

/// Updates with nothing pressed until the menu takes input.
fn settle(h: &mut World) -> Menu {
    for _ in 0..60 {
        let menu = state(h);
        if menu.can != 0 {
            return menu;
        }
        tick(h, &mut Play::default(), 0);
    }
    panic!("no menu takes input: {:?}", state(h));
}

fn press(h: &mut World, keys: u16) {
    tick(h, &mut Play::default(), keys);
}

/// One update with a request, the player pressing nothing.
fn ask(h: &mut World, req: Request) -> Result<(), String> {
    let mut p = Play { req: Some(req), result: None };
    tick(h, &mut p, 0);
    p.result.unwrap_or_else(|| panic!("no controller took {req:?}"))
}

const fn to(kind: u32, row: i32) -> Request {
    Request { kind, row, trigger: false }
}
const fn trigger(kind: u32, row: i32) -> Request {
    Request { kind, row, trigger: true }
}

/// The key a player presses next to get from `from` to `row`.
fn key(form: Form, from: i32, row: i32) -> u16 {
    let columns = matches!(form, Form::Pairs | Form::Grid);
    match form {
        Form::Tabs => if from < row { RIGHT } else { LEFT },
        _ if columns && from / 2 == row / 2 => if from < row { RIGHT } else { LEFT },
        _ => if from < row { DOWN } else { UP },
    }
}

/// The cursor walked to `row` with the keys, one press at a time.
fn walk(h: &mut World, row: i32) {
    for _ in 0..200 {
        let menu = settle(h);
        if menu.row == row {
            return;
        }
        let form = find(h).unwrap().form;
        press(h, key(form, menu.row, row));
    }
    panic!("the keys never reached {row}: {:?}", state(h));
}

/// Everything but what a walk leaves of its way: the pad, the help line before this one and its timer, and whether a
/// two-column list has had a first press (state 2 or 3, both of which take input).
fn after(h: &World) -> World {
    let mut h = h.clone();
    for set in PAD_SETS {
        h.write(set, [0u16; 3]);
    }
    h.write(HELP_LINE + 4, [0u32; 2]);
    if let Some(m) = find(&h).filter(|m| m.form == Form::Pairs && m.menu.can != 0) {
        h.write(m.at + 0x28, 3u32);
    }
    h
}

// ---- the menus, as the game opens them ---------------------------------------------------------------------------------

fn base(count: u16) -> World {
    let mut h = World::default();
    for (from, to) in [
        (0x0159_6000u32, 0x0159_9000u32),
        (0x0184_0000, 0x0184_2000),
        (0x0186_5000, 0x0186_b000),
        (0x0187_1000, 0x0187_2000),
        (0x023c_c000, 0x023c_d000),
        (0x025d_0000, 0x025d_1000),
        (RECORDS, RECORDS + 0x3000),
        (TEXTS, TEXTS + 0x1000),
        (DIALOG, DIALOG + 0x4000),
    ] {
        for page in (from..to).step_by(PAGE as usize) {
            h.set(page, &[0]);
        }
    }
    for k in 0..25u32 {
        h.write(MENU_SLOTS + 4 * k, RECORDS + 0x100 * k);
    }
    // every list's length, wherever its opener takes it from
    for at in [0x0186_a384u32, 0x0186_a24c, 0x0186_a250, 0x0186_a620, 0x0186_aa3c, 0x0186_ab10, 0x0186_ac24] {
        h.write(at, u32::from(count));
    }
    // the menus' shared list: every entry an item that can be confirmed, but one
    for i in 0..0x80u32 {
        h.write(ITEMS + 4 * i, [0x20 + i.to_le_bytes()[0], 0x20, 18, u8::from(i != BAD.cast_unsigned())]);
        h.write(0x0159_6f70 + 2 * i, 0xa000 + u16::try_from(i).unwrap());
    }
    h
}

/// Page `slot` open, its control in `step`.
fn page(h: &mut World, slot: u32, step: u32) {
    h.write(MENU_MASK, 1u32 << slot);
    h.write(RECORDS + 0x100 * slot + 0x1c, step);
}

fn call(h: &mut World, f: u32, a: &[u32]) -> u32 {
    game(h, &mut Play::default(), f, a)
}

/// The tab bar with `n` tabs, `answer` as it stands (0: the player is on it).
fn tabs(h: &mut World, n: u32, answer: i8) -> u32 {
    for k in 0..n {
        h.write(TEXTS + 4 * k, 0x10 + k);
        h.write(TEXTS + 0x100 + 4 * k, 0x6000_0000 + k);
    }
    let w = tk::tk_menu_open_sub_cmd_window_row(h, [0, TEXTS, TEXTS + 0x100, n, 0x165, 2], &mut call);
    h.write(TABS_WINDOW, w);
    h.write(w + 0x45, answer);
    if answer != 0 {
        h.write(w + 0x28, 7u32);
    }
    w
}

/// Menu `kind` up with `count` entries, the cursor on the first.
fn open(kind: u32, count: u16) -> World {
    let mut h = base(count);
    let h = &mut h;
    let n = u32::from(count);
    // the list `at` points to, its page having just handed it the pad
    let fresh = |h: &mut World, at: u32| {
        let w: u32 = h.read(at);
        h.write(w + 0x45, 0u8);
        h.write(w + 0x28, 0u32);
    };
    match kind {
        KIND_MAIN_MENU => {
            page(h, 1, 5);
            h.write(MAIN_COUNT, n);
            h.write(0x0187_1544, 0x1000u16); // faded in: it takes no input before
            for i in 0..n {
                h.write(0x0187_1568 + 8 * i, [20 + i, u32::from(i != BAD.cast_unsigned())]);
            }
        }
        KIND_MENU_TABS => {
            page(h, 3, 0x35);
            tabs(h, n, 0);
        }
        KIND_ITEMS | KIND_ITEM_SORT | KIND_KEY_ITEMS | KIND_ABILITIES => {
            let (list, slot, step, at) = match kind {
                KIND_ITEMS => (0, 3, 6, 0x0186_a394),
                KIND_ITEM_SORT => (0, 3, 0x1b, 0x0186_a394),
                KIND_KEY_ITEMS => (1, 3, 0x2f, 0x0186_a398),
                _ => (2, 2, 4, 0x0186_a394),
            };
            page(h, slot, step);
            let w = tk::menu_item_open_list_window(h, list, &mut call);
            h.write(at, w);
            fresh(h, at);
            match kind {
                KIND_ITEMS => h.write(w + 0x1c, 0x008c_6a40u32),
                KIND_ITEM_SORT => h.write(w + 0x42, 2u8),
                KIND_ABILITIES => {
                    h.write(w + 0x30, count.div_ceil(2));
                    h.write(w + 0x94, n);
                    h.write(0x0186_a38c, n);
                }
                _ => {}
            }
        }
        KIND_GEAR_SORT => {
            page(h, 3, 0x27);
            tk::menu_item_open_gear_window(h, &mut call);
            fresh(h, 0x0186_a37c);
        }
        KIND_EQUIPMENT => {
            page(h, 4, 19);
            tk::menu_equip_open_weapon_window(h, 0, 0, &mut call);
        }
        KIND_OVERDRIVES => {
            page(h, 21, 9);
            tk::menu_limit_open_window(h, 0, &mut call);
            fresh(h, 0x0186_a714);
        }
        KIND_OVERDRIVE_MODES => {
            page(h, 21, 6);
            tk::menu_limit_open_mode_window(h, 0, &mut call);
            fresh(h, 0x0186_a718);
        }
        KIND_AEON_GROWTH => {
            page(h, 7, 0x12);
            let w = tk::tk_mn2_open_summon_grow_window(h, &mut call);
            h.write(w + 0x30, count);
        }
        KIND_AEON_STATS => {
            page(h, 7, 0x1a);
            let w = tk::menu_summon_open_window2(h, &mut call);
            h.write(w + 0x30, count);
        }
        KIND_CUSTOMIZE_GEAR | KIND_CUSTOMIZE_ABILITIES => {
            page(h, 9, 1);
            tk::menu_kaizou_open_window(h, &mut call);
            h.write(CUSTOMIZE_STEP, 2u32);
            if kind == KIND_CUSTOMIZE_ABILITIES {
                h.write(CUSTOMIZE_STEP, 7u32);
                tk::menu_kaizou_open_list_window(h, 0, &mut call);
            }
        }
        KIND_GEAR_SHOP_BUY | KIND_GEAR_SHOP_SELL | KIND_ITEM_SHOP_BUY | KIND_ITEM_SHOP_SELL => {
            let (slot, step, at) = match kind {
                KIND_GEAR_SHOP_BUY => (12, 0xc, 0x0186_aaf0),
                KIND_GEAR_SHOP_SELL => (12, 0x19, 0x0186_aaf4),
                KIND_ITEM_SHOP_BUY => (13, 0xa, 0x0186_ac34),
                _ => (13, 0x15, 0x0186_ac38),
            };
            page(h, slot, step);
            let bar = tabs(h, 3, 1);
            h.write(bar + 0x48, u16::from(matches!(kind, KIND_GEAR_SHOP_SELL | KIND_ITEM_SHOP_SELL)));
            match kind {
                KIND_GEAR_SHOP_BUY => tk::menu_wshop_open_list_window(h, &mut call),
                KIND_GEAR_SHOP_SELL => {
                    let r = tk::menu_wshop_open_sub_window1(h, &mut call);
                    let w: u32 = h.read(at);
                    h.write(w + 0x30, count);
                    r
                }
                KIND_ITEM_SHOP_BUY => tk::menu_wshop_open_sel_window(h, &mut call),
                _ => tk::menu_wshop_open_sell_window(h, &mut call),
            };
            fresh(h, at);
        }
        _ => dialog(h, 3, count),
    }
    let mut h = h.clone();
    settle(&mut h);
    h.sounds.clear();
    h
}

/// Dialog window 2 waits for one pick among `count` rows of its text, the first on line `first`.
fn dialog(h: &mut World, first: u8, count: u16) {
    for i in 0..8u32 {
        h.write(DIALOG_SLOTS + 4 * i, DIALOG + 0x400 * i);
        h.write(DIALOG_MESSAGES + 4 * i, DIALOG + 0x400 * i + 0x100);
        h.write(DIALOG_BOXES + 4 * i, DIALOG + 0x400 * i + 0x280);
    }
    let at = DIALOG + 0x800;
    h.write(at, 1u16);
    h.write(at + 6, 1u16);
    h.write(at + 0x100 + 0x2c, 2u16);
    h.write(at + 0x100 + 0xfc, Form::Choice.controller());
    h.write(at + 0x280, [0u8, 0, first, first, first, first + count.to_le_bytes()[0], 1, 0]);
}

/// Every menu, how many entries to try it with, and whether a Confirm means something there.
const MENUS: [(u32, u16, bool); 19] = [
    (KIND_MAIN_MENU, 12, true),
    (KIND_MENU_TABS, 4, true),
    (KIND_ITEMS, 23, true),
    (KIND_ITEM_SORT, 23, true),
    (KIND_GEAR_SORT, 23, true),
    (KIND_KEY_ITEMS, 23, false),
    (KIND_ABILITIES, 24, true),
    (KIND_EQUIPMENT, 23, true),
    (KIND_OVERDRIVES, 17, false),
    (KIND_OVERDRIVE_MODES, 17, true),
    (KIND_AEON_GROWTH, 23, true),
    (KIND_AEON_STATS, 10, true),
    (KIND_CUSTOMIZE_GEAR, 23, true),
    (KIND_CUSTOMIZE_ABILITIES, 23, true),
    (KIND_GEAR_SHOP_BUY, 16, true),
    (KIND_GEAR_SHOP_SELL, 23, true),
    (KIND_ITEM_SHOP_BUY, 16, true),
    (KIND_ITEM_SHOP_SELL, 23, true),
    (KIND_DIALOG_CHOICE, 4, false),
];

/// Runs `check` for each menu, and fails with every menu that went wrong rather than with the first.
fn each(menus: &[(u32, u16, bool)], check: impl Fn(u32, u16, bool)) {
    let failed = |&(kind, count, confirms): &(u32, u16, bool)| {
        let run = std::panic::AssertUnwindSafe(|| check(kind, count, confirms));
        std::panic::catch_unwind(run).is_err().then_some(kind)
    };
    let wrong: Vec<u32> = menus.iter().filter_map(failed).collect();
    assert_eq!(wrong, [0u32; 0], "these kinds went wrong");
}

/// The two memories are the same; else says where they are not.
fn same(a: &World, b: &World, what: &str) {
    if a.pages == b.pages {
        return;
    }
    let mut at: Vec<u32> = a.pages.keys().chain(b.pages.keys()).flat_map(|p| p * PAGE..(p + 1) * PAGE).collect();
    at.sort_unstable();
    at.dedup();
    let byte = |h: &World, at: u32| h.read::<u8>(at);
    at.retain(|&at| byte(a, at) != byte(b, at));
    let shown: Vec<_> = at.iter().take(12).map(|&at| format!("{at:#x} {:#x}/{:#x}", byte(a, at), byte(b, at))).collect();
    assert!(at.is_empty(), "{what}: {} bytes differ: {}", at.len(), shown.join(", "));
}

// ---- the tests ---------------------------------------------------------------------------------------------------------

#[test]
fn every_menu_is_read_as_the_game_has_it() {
    each(&MENUS, |kind, count, confirms| {
        let h = open(kind, count);
        let m = state(&h);
        assert_eq!((m.kind, m.row, m.top, m.picked), (kind, 0, 0, -1), "{m:?}");
        assert_eq!(m.count, i32::from(count), "kind {kind}");
        assert_eq!(m.can, CAN_SELECT | if confirms { CAN_TRIGGER } else { 0 }, "kind {kind}");
        // the entry under the cursor is always one of those shown, wherever the keys take it
        let mut h = h;
        for row in (0..m.count).chain((0..m.count).rev()) {
            walk(&mut h, row);
            let m = state(&h);
            assert!(m.top <= row && row < m.top + m.visible && m.top + m.visible <= m.count, "{m:?}");
        }
    });
}

#[test]
fn a_jump_leaves_what_a_walk_leaves_in_one_update_and_without_a_sound() {
    each(&MENUS, |kind, count, _| {
        let start = open(kind, count);
        let last = i32::from(count) - 1;
        for from in [0, last / 2, last] {
            let mut start = start.clone();
            walk(&mut start, from);
            for row in 0..=last {
                let mut walked = start.clone();
                walk(&mut walked, row);
                settle(&mut walked);
                let mut jumped = start.clone();
                jumped.sounds.clear();
                assert_eq!(ask(&mut jumped, to(kind, row)), Ok(()), "kind {kind}: {from} to {row}");
                assert_eq!(jumped.sounds, [0u32; 0], "kind {kind}: {from} to {row}: no sound");
                assert_eq!(state(&jumped), state(&walked), "kind {kind}: {from} to {row}");
                same(&after(&jumped), &after(&walked), &format!("kind {kind}: {from} to {row}"));
                // nothing is left over: the menu is at rest, and the next key moves one entry and sounds
                let still = jumped.clone();
                press(&mut jumped, 0);
                same(&jumped, &still, &format!("kind {kind}: {from} to {row}: at rest"));
                if row > 0 {
                    walk(&mut jumped, row - 1);
                    assert!(!jumped.sounds.is_empty(), "kind {kind}: {row}: the player's own key sounds");
                }
            }
        }
    });
}

#[test]
fn a_trigger_is_the_players_confirm_on_that_entry() {
    each(&MENUS, |kind, count, confirms| {
        if !confirms {
            return;
        }
        let start = open(kind, count);
        for row in 0..i32::from(count) {
            let mut pressed = start.clone();
            walk(&mut pressed, row);
            pressed.sounds.clear();
            press(&mut pressed, PAD_CONFIRM);
            let mut triggered = start.clone();
            let answer = ask(&mut triggered, trigger(kind, row));
            assert_eq!(triggered.sounds, pressed.sounds, "kind {kind} row {row}: the Confirm's own sound, no more");
            if triggered.sounds == [REFUSED] {
                assert!(answer.is_err(), "kind {kind} row {row}: the game said no");
                same(&triggered, &start, &format!("kind {kind} row {row}: all as it was"));
            } else {
                assert_eq!(answer, Ok(()), "kind {kind} row {row}");
                same(&after(&triggered), &after(&pressed), &format!("kind {kind} row {row}: what the press does"));
                assert_ne!(state(&triggered).can & CAN_TRIGGER, CAN_TRIGGER, "kind {kind} row {row}: taken once");
            }
        }
    });
}

#[test]
fn the_game_refuses_what_it_refuses_the_player() {
    // these ask before they take the Confirm
    let asks = [
        KIND_MAIN_MENU, KIND_ITEMS, KIND_ABILITIES, KIND_EQUIPMENT, KIND_GEAR_SHOP_SELL, KIND_ITEM_SHOP_SELL,
        KIND_AEON_STATS, KIND_CUSTOMIZE_ABILITIES,
    ];
    let asks: Vec<_> = MENUS.into_iter().filter(|(kind, ..)| asks.contains(kind)).collect();
    assert_eq!(asks.len(), 8);
    each(&asks, |kind, count, _| {
        let start = open(kind, count);
        let mut h = start.clone();
        assert!(ask(&mut h, trigger(kind, BAD)).is_err(), "kind {kind}");
        assert_eq!(h.sounds, [REFUSED], "kind {kind}: once");
        same(&h, &start, &format!("kind {kind}: the cursor, the view and the help line are back"));
        assert_eq!(ask(&mut h, trigger(kind, BAD + 1)), Ok(()), "kind {kind}: and the next one is taken");
    });
}

#[test]
fn the_sorts_say_which_entry_is_taken_up() {
    for kind in [KIND_ITEM_SORT, KIND_GEAR_SORT] {
        let mut h = open(kind, 23);
        ask(&mut h, trigger(kind, 13)).unwrap();
        let m = settle(&mut h);
        assert_eq!((m.kind, m.row, m.picked), (kind, 13, 13), "the first of the two");
        ask(&mut h, to(kind, 2)).unwrap();
        assert_eq!((state(&h).row, state(&h).picked), (2, 13));
        ask(&mut h, trigger(kind, 2)).unwrap();
        press(&mut h, 0);
        assert_eq!(state(&h).kind, KIND_NONE, "both picked: the page swaps them");
    }
}

#[test]
fn a_dialogs_choice_is_moved_and_never_answered() {
    let start = open(KIND_DIALOG_CHOICE, 4);
    let mut h = start.clone();
    assert_eq!(ask(&mut h, to(KIND_DIALOG_CHOICE, 3)), Ok(()));
    assert_eq!((state(&h).row, h.sounds.len()), (3, 0));
    let mut asked = h.clone();
    assert_eq!(ask(&mut asked, trigger(KIND_DIALOG_CHOICE, 1)), Err("the game's question is the player's to answer".into()));
    assert!(asked.pages == h.pages, "neither moved nor answered");
    // answered by the player: no choice any more
    press(&mut h, PAD_CONFIRM);
    assert_eq!(state(&h), Menu::default());
    // a window that is open but does not wait for the pad, one of plain text, one that asks for a number
    for (at, value) in [(0u32, 0u16), (6, 0), (0x12c, 1)] {
        let mut h = start.clone();
        h.write(DIALOG + 0x800 + at, value);
        assert_eq!(state(&h), Menu::default(), "+{at:#x} {value}");
    }
    // two windows wait at once: the pad moves both cursors, so neither is the menu
    let mut two = start.clone();
    let copy: [u8; 0x400] = two.read(DIALOG + 0x800);
    two.write(DIALOG + 0x1400, copy);
    assert_eq!(state(&two), Menu::default(), "two windows");
    let mut number = start.clone();
    number.write(DIALOG + 0x800 + 0x100 + 0xfc, 0x008b_62b0u32);
    assert_eq!(state(&number), Menu::default());
}

#[test]
fn nothing_is_offered_that_the_game_would_not_take() {
    each(&MENUS, |kind, count, _| {
        let start = open(kind, count);
        let refused = |h: &World, req: Request| {
            let m = find(h).map(|f| f.menu).unwrap_or_default();
            check_menu(&m, &req).expect_err("refused")
        };
        for row in [-1, i32::from(count), i32::MAX, i32::MIN] {
            assert_eq!(refused(&start, to(kind, row)), format!("the menu has {count} rows"), "kind {kind}");
        }
        let other = if kind == KIND_ITEMS { KIND_ABILITIES } else { KIND_ITEMS };
        assert_eq!(refused(&start, to(other, 0)), "another game menu is open", "kind {kind}");
        // a tutorial plays the pad
        let mut h = start.clone();
        h.write(DUMMY_PAD, 1u8);
        assert_eq!(state(&h).can, 0, "kind {kind}: a tutorial");
        if kind == KIND_DIALOG_CHOICE {
            return;
        }
        // the game asks yes or no over it
        let mut h = start.clone();
        h.write(YES_NO_WINDOW, WINDOWS_AT + 0x98 * 31);
        h.write(WINDOWS_AT + 0x98 * 31 + 0x40, 1u8);
        assert_eq!(state(&h).kind, KIND_NONE, "kind {kind}: a question over it");
        // the page went to sleep, its windows still fading
        let mut h = start.clone();
        h.write(MENU_MASK, 0u32);
        assert_eq!(state(&h).kind, KIND_NONE, "kind {kind}: closed");
        // the window is another's by now
        if kind != KIND_MAIN_MENU {
            let at = find(&start).unwrap().at;
            let mut h = start.clone();
            h.write(at + 0xc, 0x008d_26d0u32);
            assert_eq!(state(&h).kind, KIND_NONE, "kind {kind}: another control");
            let mut h = start.clone();
            h.write(at + 0x41, 1u8);
            assert_eq!(state(&h).kind, KIND_NONE, "kind {kind}: closing");
        }
    });
    assert_eq!(state(&World::default()), Menu::default());
}

#[test]
fn a_list_that_scrolls_is_busy_until_it_rests() {
    each(&MENUS, |kind, count, _| {
        let mut h = open(kind, count);
        let m = state(&h);
        if m.visible == m.count {
            return;
        }
        walk(&mut h, m.visible - 1);
        press(&mut h, DOWN);
        let m = state(&h);
        assert_eq!((m.kind, m.can), (kind, 0), "kind {kind}: still there, and busy");
        assert!(m.top <= m.row && m.row < m.top + m.visible, "{m:?}");
        assert_eq!(check_menu(&m, &to(kind, 0)), Err("the game's menu is busy".into()));
        assert_ne!(settle(&mut h).can, 0);
    });
}

#[test]
fn a_press_of_the_players_is_seen_in_either_pad() {
    let h = open(KIND_ITEMS, 23);
    assert!(!player_presses(&h));
    for set in PAD_SETS {
        for word in [2, 4] {
            for keys in [UP, DOWN, LEFT, RIGHT, PAD_CONFIRM, CANCEL, 1, 8] {
                let mut h = h.clone();
                h.write(set + word, keys);
                assert!(player_presses(&h), "{set:#x}+{word} {keys:#x}");
            }
        }
        // held on from before moves nothing
        let mut h = h.clone();
        h.write(set, DOWN);
        assert!(!player_presses(&h));
    }
}
