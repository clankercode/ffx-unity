// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B16, pickup-toasts): the field pickup rule and its close.
//
// Header block: native/include/ffx_unity_pickups.h.

//! What a chest (or another single "Obtained X!" field pickup) gives, and
//! the close of its message window through the game's own path.
//!
//! The game's field reward natives (`Native_015b_GiveEventReward`,
//! `0x0085a8a0`, 694 calls in 128 shipped event scripts) give the treasure
//! (`MsFieldItemGet`, `0x00798fd0`), pick the window's text from the battle
//! end texts (`TkBtlEndGetText`, `0x008bda60`: `0x401d`, item `0x4018`/`0x4019`,
//! key item `0x4017`, equipment `0x4016`, gil `0x401a`) and open the window
//! (`Native_MsgOpen`, `0x00858b50` -> `TOOpenWindowAndMessage`, `0x008ade10`),
//! all in one call of the native. Their text variables are plain names and
//! numbers (kinds 0 and 1), never the field pickup variable (`0x37`), so the
//! rule follows those calls, not the window's text. The script VM runs
//! `Native_MsgOpen` (`0x00858b50`) as Rust (`ffx-script` `native_msg_open`)
//! without entering the table for script calls, while `native_msg_open` always
//! calls `TOOpenWindowAndMessage` (`0x008ade10`) through the table, so the
//! window-open hook sits on `TOOpenWindowAndMessage` (lane B255).
//!
//! - `Native_0216` (teach an ability, text `0x401e`) never calls
//!   `MsFieldItemGet`: not a pickup.
//! - `Native_01a7_FieldItemGet` gives without a window: there is nothing to
//!   close (7 calls in the shipped scripts).
//! - A window a script opens itself (`MsgSetText` and `MsgOpen`) never goes
//!   through `TkBtlEndGetText`: never claimed, whatever its variables.
//!
//! What was given is the spoils record `MsFieldItemGet` filled
//! (`g_BtlCountsBattle`, `0x02310ea0`), read when the window opens. Its name
//! is the game's own text, in the game's language and kana setting, as the
//! game's encoding: the frontend decodes it.
//!
//! The close is `Msg_CloseWindow` (`0x008640f0`), what the reward native's
//! own wait (`Native_MsgWaitEx_Poll`) calls after a confirm press: a
//! boundary job (`Game::enqueue_boundary_job`) the frontend asks for, so the
//! script goes on from its poll exactly as after the press. The pickup
//! sound (`0x80000026`) has played at the native's start.

use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, Ordering};

use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

use super::{Buf, with_game};
use crate::game::Game;

/// `MsFieldItemGet(i)` (`0x00798fd0`): treasure `i` into the spoils.
const FIELD_ITEM_GET: u32 = 0x0079_8fd0;
/// `TkBtlEndGetText(id)` (`0x008bda60`): a battle end text.
const BTL_END_TEXT: u32 = 0x008b_da60;
/// `MsAddEquipment(record)` (`0x007ab910`): 0 when all 200 slots are used.
const ADD_EQUIPMENT: u32 = 0x007a_b910;
/// `TOOpenWindowAndMessage(window)` (`0x008ade10`): called through the table
/// at the end of `Native_MsgOpen` (`ffx-script` `native_msg_open`), even when
/// the script VM bypasses `0x00858b50` in the table.
const TO_OPEN_WINDOW_AND_MESSAGE: u32 = 0x008a_de10;
/// `Msg_CloseWindow(window)` (`0x008640f0`).
const MSG_CLOSE: u32 = 0x0086_40f0;
/// `AtelRequestTrigger_008764f0(from, to, kind)`: the talk request.
const REQUEST_TRIGGER: u32 = 0x0087_64f0;

/// `g_BtlCountsBattle` (`0x02310ea0`): the spoils `MsFieldItemGet` fills.
const SPOILS: u32 = 0x0231_0ea0;
/// `g_AtelMenuExecStatus` (`0x01326b82`, `i8`): the message window bank.
const BANK: u32 = 0x0132_6b82;
/// `g_AtelMsgWindows` (`0x01326d70`): 0x2c-byte records, eight a bank.
const WINDOWS: u32 = 0x0132_6d70;
const WINDOW: u32 = 0x2c;

/// The texts the field reward natives open their window with.
const REWARD_TEXTS: [u32; 6] = [0x4016, 0x4017, 0x4018, 0x4019, 0x401a, 0x401d];

/// The longest name kept (game-encoded bytes).
const NAME: usize = 64;

/// Whether the toasts replace the game's window (the frontend's setting).
static TOASTS: AtomicBool = AtomicBool::new(false);
static STATE: Mutex<State> = Mutex::new(State::new());

/// A pickup kind, as the treasure table (`takara`) and the spoils give it.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u8)]
pub(crate) enum Kind {
    Gil = 0,
    Item = 2,
    Equipment = 5,
    KeyItem = 10,
}

/// What a pickup gave, read from the spoils.
#[derive(Debug, Clone, PartialEq, Eq)]
pub(crate) struct Given {
    pub(crate) kind: Kind,
    /// The item (`0x2000` + index) or key item (`0xa000` + index) id; for
    /// equipment the name record `name | owner << 16 | kana << 24` (as
    /// `ffxu_weapon_name` takes it); 0 for gil.
    pub(crate) id: u32,
    /// How many items, or the gil.
    pub(crate) count: u32,
    /// The name in the game's encoding (empty for gil).
    pub(crate) name: Vec<u8>,
    /// Equipment: the inventory was full (the game opens its discard menu).
    pub(crate) full: bool,
}

/// One claimed window.
#[derive(Debug, Clone, PartialEq, Eq)]
pub(crate) struct Claim {
    /// The update the window opened in (its snapshot is `update + 1`).
    pub(crate) update: u32,
    pub(crate) window: u8,
    pub(crate) bank: u8,
    /// The window record's text pointer when it opened (`+8`).
    pub(crate) text: u32,
    /// The treasure (`takara` index).
    pub(crate) treasure: u16,
    pub(crate) given: Given,
    /// Whether the toasts replace the window (else Classic: logged only).
    pub(crate) toast: bool,
}

/// The rule's memory between the three calls of one reward native.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Armed {
    update: u32,
    treasure: u32,
    text: bool,
    /// `MsAddEquipment` found no free slot (the game's discard menu follows).
    full: bool,
}

#[derive(Debug)]
pub(crate) struct State {
    armed: Option<Armed>,
    /// The pickup windows the toasts replace, by the snapshots that show
    /// them (the frontend draws a snapshot an update or more behind).
    hidden: Vec<Hidden>,
    /// A claim whose close the frontend has not asked for yet.
    pending: Option<Claim>,
    /// Claims the frontend has not taken yet (at most [`QUEUE`]).
    events: Vec<Claim>,
}

const QUEUE: usize = 16;

impl State {
    const fn new() -> Self {
        Self {
            armed: None,
            hidden: Vec::new(),
            pending: None,
            events: Vec::new(),
        }
    }

    /// `MsFieldItemGet(treasure)` ran in `update`.
    pub(crate) fn item_get(&mut self, update: u32, treasure: u32) {
        self.armed = Some(Armed {
            update,
            treasure,
            text: false,
            full: false,
        });
    }

    /// `MsAddEquipment` returned `slot` in `update` (0: no free slot).
    pub(crate) fn equipment_added(&mut self, update: u32, slot: u32) {
        if let Some(a) = self.armed.as_mut()
            && a.update == update
        {
            a.full = slot == 0;
        }
    }

    /// `TkBtlEndGetText(id)` ran in `update`.
    pub(crate) fn end_text(&mut self, update: u32, id: u32) {
        if let Some(a) = self.armed.as_mut()
            && a.update == update
            && REWARD_TEXTS.contains(&id)
        {
            a.text = true;
        }
    }

    /// `Native_MsgOpen` opened `window` (bank `bank`, text `text`) in
    /// `update`: the claim when it is the reward native's window, read with
    /// `given`. Any other window of bank 0 drops its slot's claim.
    pub(crate) fn opened(
        &mut self,
        update: u32,
        window: u32,
        bank: u8,
        text: u32,
        toast: bool,
        given: impl FnOnce(u32, bool) -> Option<Given>,
    ) -> Option<Claim> {
        let armed = self.armed.take();
        let window = u8::try_from(window).ok().filter(|w| *w < 8)?;
        if bank == 0 {
            // the window shows its new message from snapshot update + 1 on
            self.end(window, update + 1);
        }
        let a = armed.filter(|a| a.update == update && a.text)?;
        // Only a field (bank 0) window with its text is hidden and closed: any other stays the game's, and so
        // gives no toast either.
        let toast = toast && bank == 0 && text != 0;
        let claim = Claim {
            update,
            window,
            bank,
            text,
            treasure: u16::try_from(a.treasure).unwrap_or(u16::MAX),
            given: given(a.treasure, a.full)?,
            toast,
        };
        if toast {
            // finished windows go after KEEP updates; another window still hidden stays so
            self.hidden.retain(|h| h.until.is_none_or(|u| u + KEEP > update));
            self.hidden.push(Hidden {
                window,
                text,
                from: update + 1,
                until: None,
            });
            self.pending = Some(claim.clone());
        }
        if self.events.len() < QUEUE {
            self.events.push(claim.clone());
        }
        Some(claim)
    }

    fn end(&mut self, window: u8, at: u32) {
        for h in &mut self.hidden {
            if h.window == window && h.until.is_none() {
                h.until = Some(at.max(h.from));
            }
        }
    }

    /// The boundary before update `update` (its snapshot): `text_of(window)`
    /// is bank 0's window record's text pointer while the window is in use
    /// (`None` when free, or the bank is another). A pickup window no longer
    /// showing its message is hidden up to the snapshot before this one.
    /// A claim the frontend has not taken for [`UNTAKEN`] updates (so no
    /// close was asked for) gives its window back: shown, waiting for the
    /// press as in Classic.
    pub(crate) fn observe(&mut self, update: u32, text_of: impl Fn(u8) -> Option<u32>) {
        if self
            .pending
            .as_ref()
            .is_some_and(|p| update > p.update + UNTAKEN)
        {
            self.unclaim();
        }
        for h in &mut self.hidden {
            if h.until.is_none() && update >= h.from && text_of(h.window) != Some(h.text) {
                h.until = Some(update);
            }
        }
    }

    /// The pending claim's window back to the game (drawn, closed by the
    /// player's press) and its toast off: nothing has asked for its close.
    pub(crate) fn unclaim(&mut self) {
        let Some(p) = self.pending.take() else { return };
        self.hidden
            .retain(|h| !(h.window == p.window && h.from == p.update + 1));
        for e in &mut self.events {
            if e.update == p.update && e.window == p.window {
                e.toast = false;
            }
        }
    }

    /// Whether `claim`'s window is still the hidden one (not ended by its
    /// own close, another message in its record or a later claim).
    fn still_hidden(&self, claim: &Claim) -> bool {
        self.hidden.iter().any(|h| {
            h.window == claim.window && h.from == claim.update + 1 && h.until.is_none()
        })
    }

    /// The windows hidden in the snapshot of update `update`, as bits.
    pub(crate) fn hidden(&self, update: u32) -> u32 {
        self.hidden
            .iter()
            .filter(|h| update >= h.from && h.until.is_none_or(|u| update < u))
            .fold(0, |bits, h| bits | 1 << h.window)
    }
}

/// A pickup window the toasts replace: hidden in snapshots `from..until`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Hidden {
    window: u8,
    text: u32,
    from: u32,
    until: Option<u32>,
}

/// Updates a finished hidden window is kept for late snapshots.
const KEEP: u32 = 300;
/// Updates a claim waits for the frontend to take it (normally the next
/// frame) before its window is given back to the game.
const UNTAKEN: u32 = 60;

fn lock() -> std::sync::MutexGuard<'static, State> {
    STATE
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

/// Bytes at `at` up to the text's terminator, at most [`NAME`].
fn text_at(mem: &impl Mem, at: u32) -> Vec<u8> {
    let mut out = Vec::new();
    let mut p = at;
    while out.len() < NAME {
        let len = ffx_system::msg::skip_code(|i| mem.read(p.wrapping_add(i))) as usize;
        if len == 0 || out.len() + len > NAME {
            break;
        }
        for i in 0..len {
            out.push(mem.read(p.wrapping_add(i as u32)));
        }
        p = p.wrapping_add(len as u32);
    }
    out
}

/// The kana flag of the save's menu config (`MsGetSaveConfigHiragana`).
fn kana(mem: &impl Mem) -> u32 {
    ffx_battle::save::bridge::ms_get_save_config_hiragana(mem)
}

/// An item's name (`TkMsGetRomItem`'s text: the record's `u16` at `+0`, or
/// `+4` in kana, from its segment's strings).
fn item_name(mem: &impl Mem, id: u32) -> Vec<u8> {
    let (record, strings) = ffx_kernel::bridge::rom_strings(mem, ffx_kernel::bridge::ITEM, id);
    let at = record.wrapping_add(kana(mem) * 4);
    text_at(mem, strings.wrapping_add(u32::from(mem.read::<u16>(at))))
}

/// Spoils offsets (`BattleRewards_AddItem`, `msFieldItemGet`, `new_gear`).
const GIL: u32 = 0xcc;
const ITEM_KINDS: u32 = 0xd0;
const KEY: u32 = 0xd1;
const GEAR: u32 = 0xd2;
const ITEM_ID: u32 = 0xd4;
const ITEM_COUNT: u32 = 0xe4;
const KEY_ID: u32 = 0xec;
const GEAR_RECORDS: u32 = 0xfe;

/// What `MsFieldItemGet` put into the spoils at `spoils` for a treasure of
/// `kind` (`takara` `+0`). `full`: `MsAddEquipment` found no free slot.
pub(crate) fn read_given(mem: &mut impl Mem, spoils: u32, kind: u8, full: bool) -> Option<Given> {
    let at = |o: u32| spoils.wrapping_add(o);
    Some(match kind {
        2 => {
            if mem.read::<i8>(at(ITEM_KINDS)) < 1 {
                return None;
            }
            let id = u32::from(mem.read::<u16>(at(ITEM_ID)));
            Given {
                kind: Kind::Item,
                id,
                count: u32::from(mem.read::<u8>(at(ITEM_COUNT))),
                name: item_name(mem, id),
                full: false,
            }
        }
        10 => {
            if mem.read::<u8>(at(KEY)) == 0 {
                return None;
            }
            let id = u32::from(mem.read::<u16>(at(KEY_ID)));
            let name = ffx_battle::minor::bridge::ms_important_name(mem, id);
            Given {
                kind: Kind::KeyItem,
                id,
                count: 1,
                name: text_at(mem, name),
                full: false,
            }
        }
        5 => {
            if mem.read::<i8>(at(GEAR)) < 1 {
                return None;
            }
            let gear = at(GEAR_RECORDS);
            let name = u32::from(mem.read::<u16>(gear));
            let owner = u32::from(mem.read::<u8>(gear.wrapping_add(4)));
            let k = kana(mem);
            let text = ffx_battle::menu::bridge::ms_weapon_name(mem, name, owner, 0, 0);
            Given {
                kind: Kind::Equipment,
                id: name | owner << 16 | k << 24,
                count: 1,
                name: text_at(mem, text),
                full,
            }
        }
        _ => Given {
            kind: Kind::Gil,
            id: 0,
            count: mem.read::<u32>(at(GIL)),
            name: Vec::new(),
            full: false,
        },
    })
}

/// The treasure's kind (`takara` `+0`, `MsGetExcelData` of
/// `g_BtlFieldItem`).
fn treasure_kind(mem: &impl Mem, treasure: u32) -> u8 {
    let table = ffx_battle::reward::bridge::FIELD_ITEMS.get(mem);
    if table == 0 {
        return 0xff;
    }
    #[allow(clippy::cast_possible_wrap)] // the game's own index
    let (record, _) = ffx_kernel::bridge::excel_data(mem, treasure as i32, table);
    mem.read(record)
}

fn update(e: &Exec) -> u32 {
    e.shared().clock.frame()
}

fn on_item_get(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() {
        let u = update(e);
        lock().item_get(u, args.arg(Conv::Cdecl, 0));
    }
    ret
}

fn on_add_equipment(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if e.is_main() {
        let u = update(e);
        lock().equipment_added(u, ret.eax);
    }
    ret
}

fn on_end_text(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let u = update(e);
        lock().end_text(u, args.arg(Conv::Cdecl, 0));
    }
    next.call(e, args)
}

fn on_open(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let window = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() && window < 8 {
        let u = update(e);
        let mut mem = e.mem();
        let bank = mem.read::<i8>(BANK).clamp(0, 1).cast_unsigned();
        let record = WINDOWS + (u32::from(bank) * 8 + window) * WINDOW;
        let text = mem.read::<u32>(record + 8);
        let toast = TOASTS.load(Ordering::Acquire);
        let claim = lock().opened(u, window, bank, text, toast, |treasure, full| {
            let kind = treasure_kind(&mem, treasure);
            read_given(&mut mem, SPOILS, kind, full)
        });
        if let Some(c) = claim {
            eprintln!(
                "ffxu pickup: update {} window {} treasure {} kind {} id {:#x} count {} {}",
                c.update,
                c.window,
                c.treasure,
                c.given.kind as u8,
                c.given.id,
                c.given.count,
                if c.toast { "toast" } else { "classic" }
            );
        }
    }
    ret
}

/// Hooks the calls of the reward natives and window open (before the boot).
pub(crate) fn register(table: &mut Table) {
    assert!(table.chain(FIELD_ITEM_GET, Link::Rust(on_item_get)));
    assert!(table.chain(ADD_EQUIPMENT, Link::Rust(on_add_equipment)));
    assert!(table.chain(BTL_END_TEXT, Link::Rust(on_end_text)));
    assert!(table.chain(TO_OPEN_WINDOW_AND_MESSAGE, Link::Rust(on_open)));
}

/// The close, on the game thread at a boundary: only the window the claim
/// names, still open (opening or shown: `Msg_CloseWindow` takes either, as a
/// script's own close does) with the same text in the same bank, and still
/// that claim's (a later reward window in the same record is its own claim).
fn close(exec: &mut Exec, claim: &Claim) -> Result<String, String> {
    let mem = exec.mem();
    let bank = mem.read::<i8>(BANK).clamp(0, 1).cast_unsigned();
    let record = WINDOWS + (u32::from(bank) * 8 + u32::from(claim.window)) * WINDOW;
    let state = mem.read::<u16>(record + 0x14);
    if bank != claim.bank
        || mem.read::<u32>(record + 8) != claim.text
        || !matches!(state, 1 | 2)
        || !lock().still_hidden(claim)
    {
        return Ok(format!(
            "pickup window {} already closed (state {state})",
            claim.window
        ));
    }
    exec.call_cdecl(MSG_CLOSE, &[u32::from(claim.window)])
        .map_err(|e| e.to_string())?;
    let at = update(exec);
    eprintln!(
        "ffxu pickup: update {at} closed window {} in state {state} (opened in {})",
        claim.window, claim.update
    );
    Ok(format!("pickup window {} closed", claim.window))
}

/// Encodes claims for `ffxu_pickups` (the header's layout).
pub(crate) fn encode(claims: &[Claim]) -> Vec<u8> {
    let mut out = Vec::new();
    for c in claims {
        let name = &c.given.name[..c.given.name.len().min(NAME)];
        out.extend_from_slice(&c.update.to_le_bytes());
        out.push(c.given.kind as u8);
        out.push(c.window);
        out.push(u8::from(c.toast) | u8::from(c.given.full) << 1);
        out.push(name.len() as u8);
        out.extend_from_slice(&c.given.id.to_le_bytes());
        out.extend_from_slice(&c.given.count.to_le_bytes());
        out.extend_from_slice(&c.treasure.to_le_bytes());
        out.extend_from_slice(&[0, 0]);
        out.extend_from_slice(name);
        out.resize(out.len().next_multiple_of(4), 0);
    }
    out
}

/// Turns the toasts on (1) or off (0): off, the game's window stays. A
/// window whose close was already asked for stays hidden while it closes;
/// one not asked for yet is given back to the game.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_set_pickup_toasts(_: *mut Game, on: i32) {
    TOASTS.store(on != 0, Ordering::Release);
    if on == 0 {
        lock().unclaim();
    }
}

/// Asks for the pending claim's close (a boundary job) and hands out the
/// claims since the last call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pickups(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller passes a writable ffxu_buf or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |g| {
            let (pending, events) = {
                let mut s = lock();
                (s.pending.take(), std::mem::take(&mut s.events))
            };
            let mut refused = false;
            if let Some(claim) = pending {
                let job = claim.clone();
                if !g.enqueue_boundary_job(move |exec| close(exec, &job)) {
                    // asked again at the next call; the claims still go out
                    let mut s = lock();
                    s.pending.get_or_insert(claim);
                    refused = true;
                }
            }
            g.held = encode(&events);
            *out = Buf::from_slice(&g.held);
            if refused {
                -1
            } else {
                i32::from(!out.ptr.is_null())
            }
        })
    }
}

/// The field windows the toasts replace in the snapshot of update `update`,
/// as bits (bit i: window i); the frontend doesn't draw them.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_pickup_hidden(_: *mut Game, update: u32) -> u32 {
    lock().hidden(update)
}

/// Lane B344: the field windows the toasts replace in update `update` (bit i: window i), for the cutscene skip's
/// pacer, which never presses a window FFXU shows as a toast.
pub(crate) fn hidden_windows(update: u32) -> u32 {
    lock().hidden(update)
}

/// Follows the hidden windows at every boundary (the game thread), from
/// the window records, so a late snapshot still knows its windows.
pub(crate) fn observe(shared: &ffx_host::exec::Shared) {
    let weak = std::sync::Arc::downgrade(shared.arena());
    shared.observers.add(std::sync::Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mut state = lock();
        if state.hidden.iter().all(|h| h.until.is_some()) {
            return;
        }
        let read = |at: u32, n: usize| -> Option<u32> {
            let mut b = [0; 4];
            arena.is_mapped(at, n).then(|| {
                arena.read_bytes(at, &mut b[..n]);
                u32::from_le_bytes(b)
            })
        };
        let bank = read(BANK, 1).unwrap_or(1);
        state.observe(snap.update, |w| {
            let record = WINDOWS + u32::from(w) * WINDOW;
            (bank == 0 && read(record + 0x14, 2)? != 0).then(|| read(record + 8, 4))?
        });
    }));
}

/// Self-checks only: asks worker `worker` of the running event for its talk
/// entry, as the player's confirm press next to it does
/// (`AtelRequestTrigger(0xffff, worker, 0)`, a boundary job). 1 when asked.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_pickup_test_talk(g: *mut Game, worker: i32) -> i32 {
    let Ok(worker @ 0..=0x3ff) = u32::try_from(worker) else {
        return 0;
    };
    unsafe {
        with_game(g, |g| {
            i32::from(g.enqueue_boundary_job(move |exec| {
                // A confirm press sends the worker trigger `ctrl +0x1e6`: 1, or 0
                // with the other button; ask for 0, then 1 when 0 was refused.
                let mut r = 0;
                let mut kind = 0;
                for k in 0..2 {
                    kind = k;
                    r = exec
                        .call_cdecl(REQUEST_TRIGGER, &[0xffff, worker, k])
                        .map_err(|e| e.to_string())?;
                    if r != 0 {
                        break;
                    }
                }
                let line = format!("talk requested of worker {worker}: trigger {kind} gave {r:#x}");
                eprintln!("ffxu pickup: {line}");
                Ok(line)
            }))
        })
    }
}

#[cfg(test)]
mod tests;
