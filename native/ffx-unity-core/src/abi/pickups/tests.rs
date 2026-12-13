// SPDX-License-Identifier: MIT OR Apache-2.0
//! The pickup rule on the windows of three chests (gil, an item, a piece of
//! equipment) and a key item, as the reward native's calls come; and the
//! windows it must not claim: a story message with a variable, a message
//! opened after the treasure without the reward text, the ability
//! teacher's window, and a window of another update.

use super::*;
use std::collections::BTreeMap;

/// Sparse game memory.
#[derive(Default)]
struct Fake(BTreeMap<u32, u8>);

impl Mem for Fake {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        for (i, b) in out.iter_mut().enumerate() {
            *b = self.0.get(&addr.wrapping_add(i as u32)).copied().unwrap_or(0);
        }
    }
    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        for (i, b) in data.iter().enumerate() {
            self.0.insert(addr.wrapping_add(i as u32), *b);
        }
    }
    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

/// An excel table at `at`: one segment `first..=first+records-1` of
/// `stride`-byte records at `+0x20`, strings at `+0x200`.
fn table(m: &mut Fake, at: u32, first: u16, records: u16, stride: u16) {
    m.write(at, 1i16);
    m.write(at + 8, first);
    m.write(at + 10, first + records - 1);
    m.write(at + 12, stride);
    m.write(at + 14, 0x1e0u16); // strings: data + 0x1e0 = table + 0x200
    m.write(at + 16, 0x20u32);
}

/// A name in the game's encoding (code points from 0x30 up).
fn game_text(s: &str) -> Vec<u8> {
    s.bytes().map(|b| b - b'A' + 0x50).collect()
}

const ITEMS: u32 = 0x0900_0000;
const KEYS: u32 = 0x0901_0000;
const SPOIL: u32 = 0x0902_0000;
const WEAPONS: u32 = 0x0903_0000;

fn memory() -> Fake {
    let mut m = Fake::default();
    // the item table: item 0x200a's record at index 0xa, name at strings + 8 (Antidote)
    m.write(ffx_kernel::bridge::ITEM.sym, ITEMS);
    table(&mut m, ITEMS, 0, 0x20, 0x14);
    m.write(ITEMS + 0x20 + 0xa * 0x14, 8u16);
    m.write_bytes(ITEMS + 0x200 + 8, &game_text("ANTIDOTE"));
    // the key items: 0xa025's record at index 0x25, name at strings + 0x20
    m.write(ffx_battle::minor::bridge::IMPORTANT_ROM.sym, KEYS);
    table(&mut m, KEYS, 0, 0x40, 0x14);
    m.write(KEYS + 0x20 + 0x25 * 0x14, 0x20u16);
    m.write_bytes(KEYS + 0x200 + 0x20, &game_text("PRIMER"));
    // the weapon names: record 0x48's first name (owner 2) at strings + 0x40
    m.write(ffx_battle::menu::bridge::WEAPON_NAMES.sym, WEAPONS);
    table(&mut m, WEAPONS, 0, 0x60, 0x48);
    m.write(WEAPONS + 0x20 + 0x48 * 0x48 + 4 * 2, 0x40u16);
    m.write_bytes(WEAPONS + 0x200 + 0x40, &game_text("ROD"));
    m
}

fn spoils_item(m: &mut Fake, id: u16, n: u8) {
    m.write(SPOIL + ITEM_KINDS, 1u8);
    m.write(SPOIL + ITEM_ID, id);
    m.write(SPOIL + ITEM_COUNT, n);
}

/// The reward native's three calls in `update`, then its window opens.
fn reward(
    s: &mut State,
    update: u32,
    treasure: u32,
    text: u32,
    window: u32,
    given: Option<Given>,
) -> Option<Claim> {
    s.item_get(update, treasure);
    s.end_text(update, 0x401d);
    s.end_text(update, text);
    s.opened(update, window, 0, 0x7000 + window, true, |_, _| given)
}

#[test]
fn an_item_chest_is_claimed_with_its_name_and_count() {
    let mut m = memory();
    spoils_item(&mut m, 0x200a, 2);
    let given = read_given(&mut m, SPOIL, 2, false).unwrap();
    assert_eq!(given.kind, Kind::Item);
    assert_eq!((given.id, given.count), (0x200a, 2));
    assert_eq!(given.name, game_text("ANTIDOTE"));
    let mut s = State::new();
    let claim = reward(&mut s, 500, 9, 0x4019, 1, Some(given)).unwrap();
    assert_eq!((claim.update, claim.window, claim.treasure), (500, 1, 9));
    assert!(claim.toast);
    assert_eq!(s.pending.as_ref(), Some(&claim));
    // hidden from the snapshot after the open on, never before it
    assert_eq!(s.hidden(500), 0);
    s.observe(501, |w| (w == 1).then_some(0x7001));
    s.observe(502, |w| (w == 1).then_some(0x7001));
    assert_eq!((s.hidden(501), s.hidden(502)), (0b10, 0b10));
    // closing (the record still in use with its text) stays hidden; free: shown
    s.observe(503, |w| (w == 1).then_some(0x7001));
    s.observe(506, |_| None);
    assert_eq!((s.hidden(505), s.hidden(506), s.hidden(520)), (0b10, 0, 0));
    // a late snapshot still finds the window hidden
    assert_eq!(s.hidden(503), 0b10);
}

#[test]
fn a_gil_chest_gives_the_spoils_gil() {
    let mut m = memory();
    m.write(SPOIL + GIL, 400u32);
    let given = read_given(&mut m, SPOIL, 0, false).unwrap();
    assert_eq!((given.kind, given.count, given.name.len()), (Kind::Gil, 400, 0));
    let mut s = State::new();
    assert!(reward(&mut s, 7, 215, 0x401a, 0, Some(given)).is_some());
}

#[test]
fn an_equipment_chest_names_the_piece_and_says_when_it_did_not_fit() {
    let mut m = memory();
    m.write(SPOIL + GEAR, 1u8);
    m.write(SPOIL + GEAR_RECORDS, 0x48u16);
    m.write(SPOIL + GEAR_RECORDS + 4, 2u8);
    let given = read_given(&mut m, SPOIL, 5, false).unwrap();
    assert_eq!(given.kind, Kind::Equipment);
    assert_eq!(given.id, 0x48 | 2 << 16);
    assert_eq!(given.name, game_text("ROD"));
    let mut s = State::new();
    s.item_get(30, 368);
    s.equipment_added(30, 0);
    s.end_text(30, 0x4016);
    let claim = s
        .opened(30, 0, 0, 0x7000, true, |_, full| {
            read_given(&mut m, SPOIL, 5, full)
        })
        .unwrap();
    assert!(claim.given.full, "MsAddEquipment returned 0: inventory full");
}

#[test]
fn a_key_item_is_claimed() {
    let mut m = memory();
    m.write(SPOIL + KEY, 1u8);
    m.write(SPOIL + KEY_ID, 0xa025u16);
    let given = read_given(&mut m, SPOIL, 10, false).unwrap();
    assert_eq!((given.kind, given.id, given.count), (Kind::KeyItem, 0xa025, 1));
    assert_eq!(given.name, game_text("PRIMER"));
    let mut s = State::new();
    assert!(reward(&mut s, 3, 268, 0x4017, 0, Some(given)).is_some());
}

#[test]
fn other_windows_are_never_claimed() {
    let mut m = memory();
    spoils_item(&mut m, 0x200a, 1);
    let given = || read_given(&mut m.clone_fake(), SPOIL, 2, false);
    let mut s = State::new();
    // a story message with a text variable: the script opens it itself
    assert!(s.opened(10, 0, 0, 0x7100, true, |_, _| given()).is_none());
    // the treasure given, but the window takes another text (a scripted
    // "Received X!" after a silent grant)
    s.item_get(11, 9);
    assert!(s.opened(11, 0, 0, 0x7100, true, |_, _| given()).is_none());
    // the ability teacher (0x0216): its text 0x401e, no treasure
    s.end_text(12, 0x401e);
    assert!(s.opened(12, 0, 0, 0x7100, true, |_, _| given()).is_none());
    // the treasure and its text in one update, the window in the next
    s.item_get(13, 9);
    s.end_text(13, 0x4018);
    assert!(s.opened(14, 0, 0, 0x7100, true, |_, _| given()).is_none());
    // a window of the battle or menu bank
    s.item_get(15, 9);
    s.end_text(15, 0x4018);
    let claim = s.opened(15, 2, 1, 0x7100, true, |_, _| given()).unwrap();
    assert!(s.pending.is_none(), "{claim:?}: only bank 0 is closed");
    assert!(!claim.toast, "a window left to the game gives no toast as well");
    assert_eq!(s.hidden(16), 0);
    assert!(s.events.len() == 1);
}

fn antidote() -> Option<Given> {
    Some(Given {
        kind: Kind::Item,
        id: 0x200a,
        count: 1,
        name: Vec::new(),
        full: false,
    })
}

#[test]
fn a_new_claim_keeps_another_window_hidden() {
    let mut s = State::new();
    s.item_get(60, 9);
    s.end_text(60, 0x4018);
    assert!(s.opened(60, 1, 0, 0x7001, true, |_, _| antidote()).is_some());
    s.pending = None; // its close asked for
    // window 1 still closing when another reward opens window 2
    s.observe(62, |w| (w == 1).then_some(0x7001));
    s.item_get(63, 10);
    s.end_text(63, 0x4018);
    assert!(s.opened(63, 2, 0, 0x7002, true, |_, _| antidote()).is_some());
    assert_eq!(s.hidden(64), 0b110, "window 1 stays hidden while it closes");
}

#[test]
fn an_untaken_claim_gives_its_window_back() {
    let mut s = State::new();
    s.item_get(70, 9);
    s.end_text(70, 0x4018);
    assert!(s.opened(70, 1, 0, 0x7001, true, |_, _| antidote()).is_some());
    s.observe(71, |w| (w == 1).then_some(0x7001));
    assert_eq!(s.hidden(71), 0b10);
    // nobody asks for its close: shown again, and no toast for it
    s.observe(70 + UNTAKEN + 1, |w| (w == 1).then_some(0x7001));
    assert!(s.pending.is_none());
    assert_eq!((s.hidden(71), s.hidden(70 + UNTAKEN + 1)), (0, 0));
    assert!(s.events.iter().all(|e| !e.toast));
}

#[test]
fn turning_the_toasts_off_keeps_a_window_whose_close_was_asked_hidden() {
    let mut s = State::new();
    s.item_get(80, 9);
    s.end_text(80, 0x4018);
    let claim = s.opened(80, 1, 0, 0x7001, true, |_, _| antidote()).unwrap();
    s.pending = None; // its close asked for
    s.unclaim(); // the setting off
    assert_eq!(s.hidden(81), 0b10, "the closing window is not drawn");
    assert!(s.still_hidden(&claim));
    // a later reward window in the same record ends the first claim's
    s.item_get(90, 9);
    s.end_text(90, 0x4018);
    assert!(s.opened(90, 1, 0, 0x7001, true, |_, _| antidote()).is_some());
    assert!(!s.still_hidden(&claim), "a late close must not close the newer window");
}

#[test]
fn classic_reports_but_neither_hides_nor_closes() {
    let mut s = State::new();
    s.item_get(5, 9);
    s.end_text(5, 0x4018);
    let given = Given {
        kind: Kind::Item,
        id: 0x200a,
        count: 1,
        name: Vec::new(),
        full: false,
    };
    let claim = s.opened(5, 0, 0, 0x7000, false, |_, _| Some(given)).unwrap();
    assert!(!claim.toast);
    assert!(s.pending.is_none());
    assert_eq!(s.hidden(6), 0);
}

#[test]
fn a_reused_window_ends_the_hiding_at_its_new_message() {
    let mut s = State::new();
    let item = || {
        Some(Given {
            kind: Kind::Item,
            id: 0x200a,
            count: 1,
            name: Vec::new(),
            full: false,
        })
    };
    s.item_get(40, 9);
    s.end_text(40, 0x4018);
    assert!(s.opened(40, 0, 0, 0x7000, true, |_, _| item()).is_some());
    // the script opens its own message in window 0 at update 44
    assert!(s.opened(44, 0, 0, 0x7400, true, |_, _| item()).is_none());
    s.observe(45, |_| Some(0x7400));
    assert_eq!((s.hidden(44), s.hidden(45)), (1, 0));
    // another text pointer in the same window, without the window closing
    s.item_get(50, 9);
    s.end_text(50, 0x4018);
    assert!(s.opened(50, 0, 0, 0x7000, true, |_, _| item()).is_some());
    s.observe(52, |_| Some(0x7999));
    assert_eq!((s.hidden(51), s.hidden(52)), (1, 0));
}

#[test]
fn the_encoding_matches_the_header() {
    let claim = Claim {
        update: 0x0102_0304,
        window: 1,
        bank: 0,
        text: 0,
        treasure: 9,
        given: Given {
            kind: Kind::Item,
            id: 0x200a,
            count: 2,
            name: vec![0x50, 0x51, 0x52],
            full: false,
        },
        toast: true,
    };
    let b = encode(&[claim.clone(), claim]);
    assert_eq!(b.len(), 2 * 24);
    assert_eq!(&b[..4], &0x0102_0304u32.to_le_bytes());
    assert_eq!(&b[4..8], &[2, 1, 1, 3]);
    assert_eq!(&b[8..12], &0x200au32.to_le_bytes());
    assert_eq!(&b[12..16], &2u32.to_le_bytes());
    assert_eq!(&b[16..18], &9u16.to_le_bytes());
    assert_eq!(&b[20..23], &[0x50, 0x51, 0x52]);
}

impl Fake {
    fn clone_fake(&self) -> Self {
        Self(self.0.clone())
    }
}

/// The reward window through the script VM's own dispatch, as in the game: `Script_CallNative`
/// (`ffx-script` `script_call_native`) finds `Native_MsgOpen` (`0x00858b50`) in its Rust table
/// (`native::find`) and runs it without entering `0x00858b50` in the hook table; only its callees
/// go through the table. A hook on `0x00858b50` never sees this call (lane B255, the B254 class),
/// so the claim must come from `TOOpenWindowAndMessage` (`0x008ade10`), which `native_msg_open`
/// calls last. Nothing here calls a hooked address directly.
#[test]
fn script_native_msg_open_still_reaches_pickup_hook() {
    use ffx_host::table::{Args, Conv, Entry, Port, Ret, Table};
    use ffx_script::vm::bridge::{atel_push_stack_integer, run};

    fn noop(_: &mut Exec, _: &Args) -> Ret {
        Ret::eax(0)
    }

    /// `Native_MsgOpen`'s id (`0x006a`): group 0, entry 0x6a.
    const MSG_OPEN_ID: u32 = 0x006a;
    const NATIVE_MSG_OPEN: u32 = 0x0085_8b50;
    /// Scratch the test owns (inside the arena, zeroed).
    const GROUP0: u32 = 0x0200_0000;
    const STACK: u32 = 0x0200_8000;

    let mut tbl = Table::new();
    // the reward native's calls, `Native_MsgOpen` itself (a table entry the script VM skips) and
    // every callee `native_msg_open` reaches through the table
    for (addr, name, words) in [
        (FIELD_ITEM_GET, "MsFieldItemGet", 1),
        (ADD_EQUIPMENT, "MsAddEquipment_007ab910", 1),
        (BTL_END_TEXT, "TkBtlEndGetText", 1),
        (NATIVE_MSG_OPEN, "Native_MsgOpen", 3),
        (0x0087_1210, "Msg_ClampChoices", 2),
        (0x008a_da30, "TOInitSlot", 1),
        (0x0090_6d90, "TOSetWindowRGBA", 5),
        (0x008b_0000, "TOSetKindType", 3),
        (0x008b_89d0, "TOSetTexts", 3),
        (0x008a_f850, "TOSetPosition", 4),
        (0x008a_fb90, "TOSetValue", 2),
        (0x008a_f7d0, "TOSetActive", 1),
        (TO_OPEN_WINDOW_AND_MESSAGE, "TOOpenWindowAndMessage", 1),
    ] {
        tbl.register(
            addr,
            Entry {
                name,
                conv: Conv::Cdecl,
                words,
                port: Port::Exec(noop),
            },
        );
    }
    register(&mut tbl);

    let mut exec = crate::test_support::test_exec(tbl);
    let shared = std::sync::Arc::clone(exec.shared());

    TOASTS.store(true, Ordering::Release);
    *lock() = State::new();
    {
        let mut m = exec.mem();
        m.write(BANK, 0i8);
        // the script natives' group 0 table: entry 0x6a's start handler is Native_MsgOpen
        m.write(run::NATIVE_TABLES.ptr(&m).addr, GROUP0);
        m.write(GROUP0 + (MSG_OPEN_ID << 4), NATIVE_MSG_OPEN);
        // window 0's record: the reward text
        m.write(WINDOWS + 8, 0x7000u32);
        // spoils: 250 gil (kind 0: no item or treasure table needed)
        m.write(SPOILS + GIL, 250u32);
    }

    // `Script_CallNative(0x006a)` as the interpreter runs it: (window 0, mode 0) on the stack
    let script_msg_open = |exec: &mut Exec| {
        let me: &mut dyn ffx_bridge::route::Router = exec;
        // SAFETY: the executor outlives the guard and is reached only through it while it is set.
        let guard = unsafe { ffx_bridge::route::enter(std::ptr::NonNull::from(me)) };
        let mut raw = ffx_bridge::RawMem {
            image: ffx_bridge::IMAGE_BASE,
        };
        atel_push_stack_integer(&mut raw, STACK, 0); // window
        atel_push_stack_integer(&mut raw, STACK, 0); // mode
        let r = run::script_call_native(&mut raw, MSG_OPEN_ID, 0, 0, STACK);
        drop(guard);
        r
    };

    // 1. the reward native's own calls go through the table...
    exec.call_cdecl(FIELD_ITEM_GET, &[9]).expect("MsFieldItemGet");
    exec.call_cdecl(BTL_END_TEXT, &[0x401a]).expect("TkBtlEndGetText");
    // 2. ...then the window opens through the script VM, which runs Native_MsgOpen in Rust
    assert_eq!(script_msg_open(&mut exec), 0, "Native_MsgOpen returns the window");

    let events = std::mem::take(&mut lock().events);
    assert_eq!(
        events.len(),
        1,
        "the reward window opened by the script VM must be claimed"
    );
    assert_eq!(events[0].window, 0);
    assert_eq!(events[0].given.kind, Kind::Gil);
    assert_eq!(events[0].given.count, 250);
    let at = shared.clock.frame().wrapping_add(1);
    assert_eq!(lock().hidden(at), 1, "the claimed window is hidden");

    // 3. a later script message reuses window 0 (new text): the window shows again at once
    exec.mem().write(WINDOWS + 8, 0x7400u32);
    script_msg_open(&mut exec);
    assert_eq!(
        lock().hidden(at),
        0,
        "a reused window opened by the script VM must end the hiding"
    );
    *lock() = State::new();
    TOASTS.store(false, Ordering::Release);
}
