// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane menu-instant-select): the airship's own event script (read from the player's game) run in the script VM,
// so a jump is held against what the same script draws and sounds when its cursor is walked there with the keys.

use std::collections::{BTreeMap, BTreeSet, HashMap};

use ffx_bridge::{Host, Mem};
use ffx_script::vm::bridge::run::{Natives, script_run};
use ffx_script::vm::bridge::{
    atel_pop_stack_float, atel_pop_stack_integer, atel_push_stack_float, atel_push_stack_integer,
};
use ffx_script::vm::{Classes, block, ctrl, level, worker, worker_offset};

use super::*;

pub(super) const PAGE: u32 = 0x1000;

/// What this module put into the run's notes, of which only the first 400 are kept for a crash report.
fn noted() -> Vec<String> {
    ffx_host::log::notes().into_iter().filter(|line| line.starts_with("ffx game menu")).collect()
}

const EVENT_NAME: u32 = 0x023c_bc60;
const BLOCK: u32 = 0x3000_0000;
const WORKERS_AT: u32 = 0x3100_0000;
const SAVE: u32 = 0x3200_0000;
/// The script's cursor sound (`SfxPlay` of the constant `c18`).
const CURSOR: u32 = 0x8000_0047;
/// `Native_0251_PadTestBit1c`'s buttons for Up and Down, `Native_004d_PadIsPressed`'s for Cancel.
const UP: u16 = 1 << 12;
const DOWN: u16 = 1 << 14;
const CANCEL: u16 = 1 << 6;
/// The raw button this player's table maps to Confirm: not bit 5, so nothing passes by assuming it.
const RAW_CONFIRM: u16 = 1 << 3;

/// The game's memory by pages: an address no page holds reads as unmapped to FFXU and as 0 to the VM.
#[derive(Clone, Default)]
pub(super) struct World {
    pub(super) pages: HashMap<u32, Vec<u8>>,
    pub(super) sounds: Vec<u32>,
    /// What the script put on screen: each map part's frame and place, and which are shown.
    frames: BTreeMap<u32, u32>,
    offsets: BTreeMap<u32, (u32, u32)>,
    shown: BTreeSet<u32>,
}

/// The frames, the places and the parts shown.
type Screen<'a> = (&'a BTreeMap<u32, u32>, &'a BTreeMap<u32, (u32, u32)>, &'a BTreeSet<u32>);

impl World {
    pub(super) fn set(&mut self, at: u32, data: &[u8]) {
        for (a, b) in (at..).zip(data) {
            self.pages.entry(a / PAGE).or_insert_with(|| vec![0; PAGE as usize])[(a % PAGE) as usize] = *b;
        }
    }
    fn screen(&self) -> Screen<'_> {
        (&self.frames, &self.offsets, &self.shown)
    }
}

impl Mem for World {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) {
        for (a, o) in (addr..).zip(out) {
            *o = self.pages.get(&(a / PAGE)).map_or(0, |p| p[(a % PAGE) as usize]);
        }
    }
    fn write_bytes(&mut self, addr: u32, data: &[u8]) {
        self.set(addr, data);
    }
    fn image_base(&self) -> u32 {
        ffx_bridge::IMAGE_BASE
    }
}

impl Host for World {
    fn call(&mut self, _addr: u32, _args: &[u32]) -> u32 {
        0 // the run lock and the request hook
    }
}

impl Source for World {
    fn read(&self, addr: u32, out: &mut [u8]) -> bool {
        let last = addr.wrapping_add(u32::try_from(out.len()).unwrap().saturating_sub(1));
        if !self.pages.contains_key(&(addr / PAGE)) || !self.pages.contains_key(&(last / PAGE)) {
            return false;
        }
        self.read_bytes(addr, out);
        true
    }
}

impl MenuMem for World {
    fn put(&mut self, addr: u32, data: &[u8]) -> bool {
        self.set(addr, data);
        true
    }
}

/// The natives the airship's menu loops call, as the game answers them. Any other is a panic: a jump that made the
/// script do something its own redraw does not would show here.
struct MenuNatives;

impl Natives<World> for MenuNatives {
    fn start(&mut self, h: &mut World, id: u32, _w: u32, args: u32, s: u32) {
        if id == 0 {
            let n = atel_pop_stack_integer(h, s);
            h.write(args, n);
        }
    }
    fn poll(&mut self, h: &mut World, id: u32, _w: u32, args: u32) -> u8 {
        if id != 0 {
            return 5;
        }
        let n = h.read_u32(args).wrapping_sub(1);
        h.write(args, n);
        u8::from(n.cast_signed() <= 0)
    }
    fn finish(&mut self, h: &mut World, id: u32, _w: u32, _args: u32, s: u32) {
        let pop = |h: &mut World, n: usize| (0..n).map(|_| atel_pop_stack_integer(h, s)).collect::<Vec<_>>();
        let answer = match id {
            0x0000 | 0x005e => 0,
            0x0251 | 0x004d => {
                let bit = pop(h, 1)[0];
                let raw = h.read_u16(if id == 0x0251 { PAD_REPEAT } else { PAD_PRESSED });
                let mut map = [0u8; 16];
                h.read_bytes(PAD_BUTTON_MAP, &mut map);
                let mapped = (0..16).filter(|i| raw & (1 << i) != 0).fold(0u32, |m, i| m | 1 << map[i as usize]);
                mapped >> bit & 1
            }
            0x00df => {
                let se = pop(h, 1)[0];
                h.sounds.push(se);
                0
            }
            0x801d => {
                let a = pop(h, 2);
                h.frames.insert(a[1], a[0]);
                0
            }
            0x8011 => {
                let a = pop(h, 3);
                h.offsets.insert(a[2], (a[1], a[0]));
                0
            }
            0x800f => {
                let part = pop(h, 1)[0];
                h.shown.insert(part);
                0
            }
            0x8010 => {
                let part = pop(h, 1)[0];
                h.shown.remove(&part);
                0
            }
            0x0065 => pop(h, 4)[0],
            0x0064 | 0x0066 | 0x006a | 0x009d => pop(h, 2)[0],
            0x006b => pop(h, 1)[0],
            0x1019 => {
                let x = f32::from_bits(atel_pop_stack_float(h, s));
                atel_push_stack_float(h, s, x.abs().to_bits());
                return;
            }
            _ => panic!("the menu's script called native {id:#06x}"),
        };
        atel_push_stack_integer(h, s, answer);
    }
}

trait Words {
    fn read_u16(&self, at: u32) -> u16;
    fn read_u32(&self, at: u32) -> u32;
}
impl Words for World {
    fn read_u16(&self, at: u32) -> u16 {
        Mem::read(self, at)
    }
    fn read_u32(&self, at: u32) -> u32 {
        Mem::read(self, at)
    }
}

/// The airship's event with worker 9 (its menus) about to start; every destination found, so the list has 25 rows.
/// `None` without the game's files.
fn airship(test: &str) -> Option<(World, u32)> {
    let dir = crate::test_support::game_dir(test)?;
    let imp = ffx_import::Importer::open(&dir).expect("open importer");
    let table = imp.map_table();
    let event = table.levels.iter().flat_map(|l| l.events.iter()).find(|e| e.name.eq_ignore_ascii_case("hiku2100"));
    let bytes = imp.read(&event.expect("hiku2100 in the map table").script).expect("hiku2100.ebp");
    let script = ffx_script::Container::parse(bytes).expect("container").script;
    let mut h = World::default();
    h.set(BLOCK, script.bytes());
    h.set(EVENT_NAME, b"hi/hiku2100\0");
    h.set(EVENT_NAME + 12, &[0; 20]);
    h.set(SAVE, &[0; 0x1000]);
    h.set(SAVE + 0xa95, &[0xff, 0xff]); // v3: every destination found

    let counts = Classes {
        actors: Mem::read(&h, BLOCK + block::ACTORS),
        c5b8: Mem::read(&h, BLOCK + 0x14),
        c558: Mem::read(&h, BLOCK + 0x16),
        c2e8: Mem::read(&h, BLOCK + 0x1c),
    };
    let workers: u16 = Mem::read(&h, BLOCK + block::WORKERS);
    let c = CTRL_WORK_0;
    h.write(0x0132_6b28, c); // the running ctrl work
    h.write(0x0132_6bd8, 1f32.to_bits()); // script speed
    h.write(0x00c5_2740, 1u32); // the run lock exists
    h.write(c + ctrl::WORKERS, workers);
    h.write(c + ctrl::ACTORS, counts.actors);
    h.write(c + ctrl::CLASS_5B8, counts.c5b8);
    h.write(c + ctrl::CLASS_558, counts.c558);
    h.write(c + ctrl::CLASS_2E8, counts.c2e8);
    h.write(c + ctrl::WORK, WORKERS_AT);
    h.write(c + ctrl::STORAGE0, SAVE);
    h.write(c + ctrl::BLOCK, BLOCK);
    let headers: u32 = BLOCK + block::HEADERS;
    for i in 0..u32::from(workers) {
        let w = WORKERS_AT + worker_offset(i.cast_signed(), counts);
        let at: u32 = Mem::read(&h, headers + 4 * i);
        h.write(w + worker::HEADER, BLOCK + at);
        h.write(w + worker::BLOCK, BLOCK);
        h.write(w + worker::ID, u16::try_from(i).unwrap());
    }
    let w = WORKERS_AT + worker_offset(9, counts);
    h.write(w + worker::FLAGS, 6u16); // it runs, whatever battle does
    h.write(w + 0x94, 1f32.to_bits());
    let code: u32 = Mem::read(&h, BLOCK + block::CODE);
    h.write(w + worker::LEVELS + level::PC, BLOCK + code + script.workers()[9].entries[6]);

    let mut map: [u8; 16] = std::array::from_fn(|i| u8::try_from(i).unwrap());
    map.swap(3, 5); // Confirm on another raw button
    h.set(PAD_BUTTON_MAP, &map);
    pad(&mut h, 0, 0);
    Some((h, w))
}

fn pad(h: &mut World, repeat: u16, pressed: u16) {
    h.write(PAD_REPEAT, repeat);
    h.write(PAD_PRESSED, pressed);
}

/// One of the event's input passes with these buttons.
fn pass(h: &mut World, w: u32, repeat: u16, pressed: u16) {
    pad(h, repeat, pressed);
    script_run(h, &mut MenuNatives, w, 0, 0);
    pad(h, 0, 0);
}

/// One pass with a selection, as the hook makes it, the player holding `repeat` and pressing `pressed`.
fn select(h: &mut World, w: u32, req: Request, repeat: u16, pressed: u16) -> Result<(), String> {
    pad(h, repeat, pressed);
    let a = begin(h, req)?;
    script_run(h, &mut MenuNatives, w, 0, 0);
    let r = end(h, &a);
    assert_eq!((h.read_u16(PAD_REPEAT), h.read_u16(PAD_PRESSED)), (repeat, pressed), "the pad is the player's again");
    r
}

const fn to(row: i32) -> Request {
    Request { kind: KIND_NONE, row, trigger: false }
}
const fn trigger(row: i32) -> Request {
    Request { kind: KIND_NONE, row, trigger: true }
}

/// The airship's List / Input / Search, up and drawn.
fn on_menu(test: &str) -> Option<(World, u32)> {
    let (mut h, w) = airship(test)?;
    for _ in 0..200 {
        pass(&mut h, w, 0, 0);
        if state(&h).kind == KIND_AIRSHIP_MENU && h.frames.contains_key(&4) {
            pass(&mut h, w, 0, 0);
            h.sounds.clear();
            return Some((h, w));
        }
    }
    panic!("the airship's menu never came up: {:?}", state(&h));
}

/// The airship's list of destinations, up and drawn, cursor on row 0.
fn on_list(test: &str) -> Option<(World, u32)> {
    let (mut h, w) = on_menu(test)?;
    pass(&mut h, w, 0, RAW_CONFIRM);
    pass(&mut h, w, 0, 0);
    h.sounds.clear();
    assert_eq!(
        state(&h),
        Menu { kind: KIND_AIRSHIP_LIST, row: 0, count: 25, top: 0, visible: 15, picked: -1, can: 3 }
    );
    Some((h, w))
}

/// The list's cursor walked to `row` with the keys, the way the game and FFXU's old drive do it.
fn walk(h: &mut World, w: u32, row: i32) {
    for _ in 0..100 {
        let at = state(h).row;
        if at == row {
            return;
        }
        pass(h, w, if at < row { DOWN } else { UP }, 0);
    }
    panic!("the cursor never reached row {row}");
}

#[test]
fn a_walk_sounds_the_cursor_on_every_row() {
    // what the owner heard: this is the game's script, not a guess
    let Some((mut h, w)) = on_list("menu_select::a_walk_sounds_the_cursor_on_every_row") else { return };
    walk(&mut h, w, 13);
    assert_eq!(h.sounds, vec![CURSOR; 13]);
}

#[test]
fn a_jump_draws_what_a_walk_draws_in_one_pass_and_without_a_sound() {
    let Some((list, w)) = on_list("menu_select::a_jump_draws_what_a_walk_draws") else { return };
    // down from the top, so the view scrolls by the script's own rule and the two views can be compared
    for row in 0..25 {
        let mut walked = list.clone();
        walk(&mut walked, w, row);
        let mut jumped = list.clone();
        assert_eq!(select(&mut jumped, w, to(row), 0, 0), Ok(()), "row {row}");
        assert_eq!(state(&jumped), state(&walked), "row {row}");
        assert_eq!(jumped.screen(), walked.screen(), "row {row}: the same rows, marks and highlight on screen");
        assert_eq!(jumped.sounds, [0u32; 0], "row {row}: no sound at all");
        // and nothing is left over: the player's next key moves one row and sounds once
        if row < 24 {
            pass(&mut jumped, w, DOWN, 0);
            assert_eq!((state(&jumped).row, jumped.sounds.as_slice()), (row + 1, [CURSOR].as_slice()), "row {row}");
        }
    }
}

#[test]
fn a_jump_from_anywhere_keeps_the_row_in_view() {
    let Some((list, w)) = on_list("menu_select::a_jump_from_anywhere_keeps_the_row_in_view") else { return };
    for from in [0, 7, 14, 24] {
        let mut start = list.clone();
        walk(&mut start, w, from);
        start.sounds.clear();
        for row in 0..25 {
            let mut h = start.clone();
            assert_eq!(select(&mut h, w, to(row), 0, 0), Ok(()), "{from} to {row}");
            let m = state(&h);
            assert_eq!(m.row, row);
            assert!(m.top >= 0 && m.top <= 10 && (m.top..m.top + 15).contains(&row), "{from} to {row}: {m:?}");
            assert_eq!(h.offsets[&26].1, (84 + 18 * (row - m.top)).cast_unsigned(), "{from} to {row}: the highlight");
            assert_eq!(h.sounds, [0u32; 0], "{from} to {row}");
            // the script leaves the view where the jump put it
            pass(&mut h, w, 0, 0);
            assert_eq!((state(&h), h.sounds.len()), (m, 0), "{from} to {row}: at rest");
        }
    }
}

#[test]
fn a_trigger_opens_the_games_question_on_the_row_in_the_same_pass() {
    let Some((list, w)) = on_list("menu_select::a_trigger_opens_the_games_question") else { return };
    for row in [0, 1, 13, 24] {
        let mut h = list.clone();
        assert_eq!(select(&mut h, w, trigger(row), 0, 0), Ok(()), "row {row}");
        let m = state(&h);
        assert_eq!((m.kind, m.picked, m.row, m.count, m.can), (KIND_AIRSHIP_CONFIRM, row, 0, 2, 0));
        assert!(h.shown.contains(&29), "the question is on screen");
        assert_eq!(h.sounds, [0u32; 0], "row {row}: no cursor sound on the way");
        // the question sounds once as it opens, as it does after a key's Confirm
        pass(&mut h, w, 0, 0);
        assert_eq!(h.sounds, [CURSOR]);
        // No: back on the list, on the row
        pass(&mut h, w, DOWN, 0);
        pass(&mut h, w, 0, RAW_CONFIRM);
        pass(&mut h, w, 0, 0);
        assert_eq!((state(&h).kind, state(&h).row), (KIND_AIRSHIP_LIST, row));
    }
}

#[test]
fn a_held_direction_or_another_button_does_not_spoil_the_pass() {
    let Some((list, w)) = on_list("menu_select::a_held_direction_does_not_spoil_the_pass") else { return };
    for held in [UP, DOWN] {
        let mut h = list.clone();
        assert_eq!(select(&mut h, w, to(12), held, 0), Ok(()));
        assert_eq!(state(&h).row, 12, "the held key waits for the next pass");
        let mut h = list.clone();
        assert_eq!(select(&mut h, w, trigger(12), held, CANCEL), Ok(()));
        assert_eq!(state(&h).picked, 12);
    }
    // a Confirm pressed as a mod moves the cursor was meant for the row before: it is not taken on the new one
    let mut h = list.clone();
    assert_eq!(select(&mut h, w, to(12), 0, RAW_CONFIRM), Ok(()));
    assert_eq!((state(&h).kind, state(&h).row), (KIND_AIRSHIP_LIST, 12));
}

#[test]
fn the_airships_first_menu_takes_the_same_jump() {
    let Some((menu, w)) = on_menu("menu_select::the_airships_first_menu_takes_the_same_jump") else { return };
    let mut h = menu.clone();
    assert_eq!(state(&h), Menu { kind: KIND_AIRSHIP_MENU, row: 0, count: 3, top: 0, visible: 3, picked: -1, can: 3 });
    assert_eq!(select(&mut h, w, to(2), 0, 0), Ok(()));
    assert_eq!((state(&h).row, h.frames[&4], h.frames[&6]), (2, 0, 1), "Search is lit, List is not");
    assert_eq!(h.sounds, [0u32; 0]);
    let mut h = menu.clone();
    assert_eq!(select(&mut h, w, trigger(0), 0, 0), Ok(()));
    assert_eq!(state(&h).kind, KIND_AIRSHIP_LIST, "List opens the list");
}

#[test]
fn what_cannot_be_selected_is_refused_and_nothing_is_written() {
    let Some((list, w)) = on_list("menu_select::what_cannot_be_selected_is_refused") else { return };
    let refused = |h: &World, req: Request| {
        let mut after = h.clone();
        let why = begin(&mut after, req).err().unwrap_or_else(|| panic!("{req:?} was not refused"));
        assert_eq!(after.pages, h.pages, "{req:?}: nothing written");
        assert_eq!(check_request(h, &req), Err(why.clone()), "the ask says the same");
        why
    };
    for row in [-1, 25, i32::MAX, i32::MIN] {
        assert_eq!(refused(&list, to(row)), "the menu has 25 rows");
    }
    let other = Request { kind: KIND_AIRSHIP_MENU, row: 1, trigger: false };
    assert_eq!(refused(&list, other), "another game menu is open");
    // the question is the player's: neither moved nor answered
    let mut asks = list.clone();
    select(&mut asks, w, trigger(3), 0, 0).unwrap();
    assert_eq!(refused(&asks, trigger(0)), "the game's question is the player's to answer");
    // another event, no event, no Confirm on the pad
    let mut away = list.clone();
    away.set(EVENT_NAME, b"ka/kami0000\0");
    assert_eq!(state(&away), Menu::default());
    assert_eq!(refused(&away, to(1)), "no game menu that can be selected in is open");
    assert_eq!(refused(&World::default(), to(1)), "no game menu that can be selected in is open");
    let mut unmapped = list.clone();
    unmapped.set(PAD_BUTTON_MAP, &[0; 16]);
    assert_eq!(refused(&unmapped, trigger(1)), "no button is mapped to Confirm");
}

#[test]
fn a_pass_the_script_sat_out_is_refused_and_put_back() {
    let Some((list, _)) = on_list("menu_select::a_pass_the_script_sat_out") else { return };
    for req in [to(9), trigger(9)] {
        let mut h = list.clone();
        let a = begin(&mut h, req).unwrap();
        // the script does not run in this pass (it waits for something else)
        assert!(end(&mut h, &a).is_err(), "{req:?}: not done, so not said to be");
        assert_eq!(h.pages, list.pages, "{req:?}: the script finds its own variables again");
    }
}

#[test]
fn the_view_moves_no_further_than_it_must() {
    // rows 0..=24, 15 shown
    for (row, top, want) in [(0, 0, 0), (14, 0, 0), (15, 0, 1), (24, 0, 10), (24, 10, 10), (9, 10, 9), (0, 10, 0), (12, 5, 5)] {
        assert_eq!(top_for(row, top, 15, 24), want, "row {row} from top {top}");
    }
    assert_eq!(top_for(12, 0, 13, 12), 0, "a list that fits never scrolls");
}

// ---- the request and the hook, on a made-up event --------------------------------------------------------------

mod hook {
    use std::sync::atomic::AtomicU32;

    use ffx_host::table::{Entry, Port};
    use ffx_script::vm::{header, var};

    use super::super::*;
    use super::{EVENT_NAME, RAW_CONFIRM};

    const BLK: u32 = 0x0200_0000;
    const VARS: u32 = BLK + 0x200;
    const ST6: u32 = BLK + 0x400;

    const fn at(v: u32) -> u32 {
        ST6 + 4 * v
    }

    /// The pad words the script would have read in the last pass, and whether it plays its part.
    static SEEN: Mutex<(u16, u16)> = Mutex::new((0, 0));
    static PASSES: AtomicU32 = AtomicU32::new(0);
    static PLAYS: AtomicBool = AtomicBool::new(true);

    /// Stands in for the script's list loop under the hook: draws the row, takes a Confirm.
    fn script(e: &mut Exec, _: &Args) -> Ret {
        use ffx_bridge::Mem as _;
        PASSES.fetch_add(1, Ordering::SeqCst);
        let mut m = e.mem();
        let pressed: u16 = m.read(PAD_PRESSED);
        *SEEN.lock().unwrap() = (m.read(PAD_REPEAT), pressed);
        if PLAYS.load(Ordering::SeqCst) {
            let row: i32 = m.read(at(7));
            m.write(at(9), row);
            m.write(at(34), 0i32);
            if pressed & RAW_CONFIRM != 0 {
                m.write(at(29), 2i32);
                m.write(at(36), row);
            }
        }
        Ret::eax(0x77)
    }

    fn exec() -> Exec {
        use ffx_bridge::Mem as _;
        let mut table = Table::new();
        let port = Port::Exec(script);
        table.register(RUN_CTRL_WORKERS, Entry { name: "test_ctrl_workers", conv: Conv::Cdecl, words: 3, port });
        // the engine's menus are hooked with it: none of them runs here
        for form in super::super::engine::FORMS {
            let port = Port::Exec(|_: &mut Exec, _: &Args| Ret::eax(0));
            table.register(form.controller(), Entry { name: "test_controller", conv: Conv::Cdecl, words: 1, port });
        }
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut m = e.mem();
        m.write_bytes(EVENT_NAME, b"hi/hiku2100\0");
        m.write(CTRL_WORK_0 + ffx_script::vm::ctrl::BLOCK, BLK);
        m.write(BLK + ffx_script::vm::block::WORKERS, 1u16);
        m.write(BLK + ffx_script::vm::block::HEADERS, 0x100u32);
        m.write(BLK + ffx_script::vm::block::STORAGE6, ST6 - BLK);
        m.write(BLK + 0x100 + header::VARS, VARS - BLK);
        for v in 0..64u32 {
            m.write(VARS + v * var::SIZE + var::WORD, (var::I32 << 28) | (6 << 25) | (4 * v));
        }
        list(&e, 2);
        m.write(PAD_BUTTON_MAP + 3, 5u8);
        m.write(PAD_REPEAT, 0x4000u16);
        m.write(PAD_PRESSED, 0x40u16);
        e
    }

    /// The list of 20 rows up, the cursor on `row`.
    fn list(e: &Exec, row: i32) {
        use ffx_bridge::Mem as _;
        let mut m = e.mem();
        for (v, n) in [(29, 1), (7, row), (9, row), (16, 19), (17, 19), (25, 0), (34, 0), (36, 0)] {
            m.write(at(v), n);
        }
    }

    fn run(e: &mut Exec, ctrl: u32, input: u32) {
        assert_eq!(e.call_cdecl(RUN_CTRL_WORKERS, &[ctrl, input, 1]).expect("the pass runs"), 0x77, "the pass's answer");
    }

    #[test]
    fn a_request_is_served_by_the_events_next_input_pass_and_by_no_other() {
        if !crate::test_support::alone("menu_select::tests::hook::a_request_is_served_by_the_events_next_input_pass_and_by_no_other") {
            return;
        }
        use ffx_bridge::Mem as _;
        let mut e = exec();
        let ask_list = |row, trigger| ask(Request { kind: KIND_AIRSHIP_LIST, row, trigger }, 0);
        let row = |e: &Exec| e.mem().read::<i32>(at(7));
        let seen = || *SEEN.lock().unwrap();

        // nothing asked: the pass is the game's
        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!((row(&e), seen()), (2, (0x4000, 0x40)));

        let t = ask_list(11, true).unwrap();
        assert_eq!(outcome(t, 0), Some(Outcome::Pending));
        assert_eq!(ask_list(3, false), Err("a selection is already on its way".into()));
        // another ctrl work's pass, and the field's passes without input, are not the menu's
        run(&mut e, CTRL_WORK_0 + ffx_script::vm::ctrl::SIZE, 1);
        run(&mut e, CTRL_WORK_0, 0);
        assert_eq!((row(&e), outcome(t, 0)), (2, Some(Outcome::Pending)));

        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!(outcome(t, 0), Some(Outcome::Done));
        assert_eq!((e.mem().read::<i32>(at(29)), e.mem().read::<i32>(at(36))), (2, 11), "the script took the Confirm there");
        assert_eq!(seen(), (0, RAW_CONFIRM), "one press of Confirm, no direction");
        assert_eq!((e.mem().read::<u16>(PAD_REPEAT), e.mem().read::<u16>(PAD_PRESSED)), (0x4000, 0x40), "the pad is put back");
        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!(seen(), (0x4000, 0x40), "once only");
        assert_eq!(outcome(t + 1, 0), None, "a ticket nobody was given");

        // a jump alone presses nothing
        list(&e, 2);
        let t = ask_list(4, false).unwrap();
        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!((outcome(t, 0), row(&e), seen()), (Some(Outcome::Done), 4, (0, 0x40)));
        assert_eq!(super::noted(), [""; 0], "what worked takes none of the crash report's notes");

        // the menu went away between the ask and the pass
        let t = ask_list(5, true).unwrap();
        e.mem().write(at(29), 3i32);
        run(&mut e, CTRL_WORK_0, 1);
        assert!(matches!(outcome(t, 0), Some(Outcome::Refused(_))));
        let refused = format!("ffx game menu: refused row 5 trigger true in update 0: {NO_MENU}");
        assert_eq!(super::noted(), [refused], "a refusal is noted, with its reason");
        assert_eq!((row(&e), seen()), (4, (0x4000, 0x40)), "nothing touched");

        // the script sat the pass out
        list(&e, 2);
        PLAYS.store(false, Ordering::SeqCst);
        let t = ask_list(5, true).unwrap();
        run(&mut e, CTRL_WORK_0, 1);
        assert!(matches!(outcome(t, 0), Some(Outcome::Refused(_))));
        assert_eq!((row(&e), e.mem().read::<i32>(at(34))), (2, 0), "its variables are its own again");
        PLAYS.store(true, Ordering::SeqCst);

        // a request the game did not get to does not wait for some later menu
        let t = ask_list(5, true).unwrap();
        assert_eq!(outcome(t, EXPIRES_AFTER), Some(Outcome::Pending));
        assert_eq!(outcome(t, EXPIRES_AFTER + 1), Some(Outcome::Refused(NOT_REACHED.into())));
        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!((row(&e), seen()), (2, (0x4000, 0x40)));
        let t = ask_list(6, false).unwrap();
        reset();
        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!((row(&e), outcome(t, 0)), (2, None), "the game stopped: nothing waits");

        // a shared battle borrows the save: no menu is touched
        let t = ask_list(6, false).unwrap();
        crate::save_borrow::hold_for_self_check();
        run(&mut e, CTRL_WORK_0, 1);
        assert_eq!(outcome(t, 0), Some(Outcome::Refused(crate::save_borrow::NOT_WHILE_BORROWED.into())));
        assert_eq!(row(&e), 2);
    }
}

// ---- the engine's menus under the hook, their controllers made up ------------------------------------------------------

mod controllers {
    use std::sync::atomic::AtomicU32;

    use ffx_host::table::{Entry, Port};

    use super::super::engine::{FORMS, Form, KIND_EQUIPMENT, KIND_MAIN_MENU};
    use super::super::*;

    const MASK: u32 = 0x0184_08ec;
    const SLOT_1: u32 = 0x0184_0888 + 4;
    const RECORD: u32 = 0x0184_1000;
    const CURSOR: u32 = 0x0187_1548;
    const TRIGGERED: u32 = 0x025d_09d4;

    static CALLS: AtomicU32 = AtomicU32::new(0);
    /// The pressed word the controller saw last.
    static SEEN: AtomicU32 = AtomicU32::new(0);
    static TAKES: AtomicBool = AtomicBool::new(true);

    /// Stands in for the main menu's control: a Confirm goes on to the next step.
    fn control(e: &mut Exec, _: &Args) -> Ret {
        use ffx_bridge::Mem as _;
        CALLS.fetch_add(1, Ordering::SeqCst);
        let mut m = e.mem();
        let pressed: u16 = m.read(TRIGGERED);
        SEEN.store(u32::from(pressed), Ordering::SeqCst);
        if pressed & 0x20 != 0 && TAKES.load(Ordering::SeqCst) {
            m.write(RECORD + 0x1c, 0x19u32);
        }
        Ret::eax(0x77)
    }

    fn nothing(_: &mut Exec, _: &Args) -> Ret {
        Ret::eax(0)
    }

    fn exec() -> Exec {
        use ffx_bridge::Mem as _;
        let mut table = Table::new();
        for form in FORMS {
            let port = Port::Exec(control);
            table.register(form.controller(), Entry { name: "test_controller", conv: Conv::Cdecl, words: 1, port });
        }
        // the option's id, its help text, the help line
        for at in [0x008e_2270, 0x008d_df60, 0x008a_aeb0] {
            table.register(at, Entry { name: "test_help", conv: Conv::Cdecl, words: 1, port: Port::Exec(nothing) });
        }
        register_controllers(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut m = e.mem();
        m.write(MASK, 2u32);
        m.write(SLOT_1, RECORD);
        m.write(RECORD + 0x1c, 5u32);
        m.write(0x0187_1688, 10u32);
        m.write(CURSOR, 2u32);
        e
    }

    fn run(e: &mut Exec, form: Form, at: u32) {
        assert_eq!(e.call_cdecl(form.controller(), &[at]).expect("the controller runs"), 0x77, "its answer");
    }

    #[test]
    fn a_request_is_served_by_its_menus_own_controller() {
        if !crate::test_support::alone("menu_select::tests::controllers::a_request_is_served_by_its_menus_own_controller") {
            return;
        }
        use ffx_bridge::Mem as _;
        let mut e = exec();
        let row = |e: &Exec| e.mem().read::<i32>(CURSOR);
        let main = |row, trigger| ask(Request { kind: KIND_MAIN_MENU, row, trigger }, 0).unwrap();
        let seen = || SEEN.load(Ordering::SeqCst);

        // the ask names the menu that is up, so the request is never for a later one
        let named = check_request(e.shared().arena(), &Request { kind: KIND_NONE, row: 3, trigger: false }).unwrap();
        assert_eq!((named.kind, named.row), (KIND_MAIN_MENU, 3));

        let t = main(7, false);
        run(&mut e, Form::List, RECORD); // another menu's
        run(&mut e, Form::Main, RECORD + 0x100); // another record
        assert_eq!((row(&e), outcome(t, 0)), (2, Some(Outcome::Pending)));
        run(&mut e, Form::Main, RECORD);
        assert_eq!((row(&e), outcome(t, 0), seen()), (7, Some(Outcome::Done), 0), "no button for a jump");

        // the player presses something: their press is the game's, and the request waits an update
        let t = main(4, true);
        e.mem().write(TRIGGERED, 0x4000u16);
        run(&mut e, Form::Main, RECORD);
        assert_eq!((row(&e), outcome(t, 0), seen()), (7, Some(Outcome::Pending), 0x4000));
        e.mem().write(TRIGGERED, 0u16);
        run(&mut e, Form::Main, RECORD);
        assert_eq!((row(&e), outcome(t, 0), seen()), (4, Some(Outcome::Done), 0x20));
        assert_eq!(e.mem().read::<u16>(TRIGGERED), 0, "the pad is put back");
        assert_eq!(super::noted(), [""; 0], "what worked takes none of the crash report's notes");

        // refused by the game: as it was
        e.mem().write(RECORD + 0x1c, 5u32);
        TAKES.store(false, Ordering::SeqCst);
        let t = main(9, true);
        run(&mut e, Form::Main, RECORD);
        assert_eq!((row(&e), outcome(t, 0)), (4, Some(Outcome::Refused("the game refused the entry".into()))));
        let refused = "ffx game menu: refused row 9 trigger true in update 0: the game refused the entry".to_owned();
        assert_eq!(super::noted(), [refused], "a refusal is noted, with its reason");

        // another menu than the one asked for, a shared battle, no menu at all
        let t = ask(Request { kind: KIND_EQUIPMENT, row: 1, trigger: true }, 0).unwrap();
        run(&mut e, Form::Main, RECORD);
        assert_eq!(outcome(t, 0), Some(Outcome::Refused("another game menu is open".into())));
        let t = main(1, false);
        crate::save_borrow::hold_for_self_check();
        run(&mut e, Form::Main, RECORD);
        assert_eq!(outcome(t, 0), Some(Outcome::Refused(crate::save_borrow::NOT_WHILE_BORROWED.into())));
        assert_eq!(row(&e), 4);
        e.mem().write(MASK, 0u32);
        let t = main(1, false);
        run(&mut e, Form::Main, RECORD);
        assert!(matches!(outcome(t, 0), Some(Outcome::Refused(_))));
        assert_eq!((row(&e), seen()), (4, 0));
        assert_eq!(CALLS.load(Ordering::SeqCst), 9, "every call reached the game once");
    }
}
