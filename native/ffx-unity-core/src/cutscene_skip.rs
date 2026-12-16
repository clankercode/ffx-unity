// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B344, cutscene-skip-fast): the cutscene skip's Confirm, paced by the game's own updates.
//
// Header block: native/include/ffx_unity_msg_skip.h (`ffxu_cutscene_skip_presses`, `ffxu_cutscene_skip_choice_seen`).

//! While FFXU's cutscene skip runs (`msg_skip::set_cutscene_skip_active`, pushed by C#'s `PauseView`), this holds the
//! game's Confirm key (Enter, the scan code C#'s skip tapped) in the keyboard state the game polls, the way a
//! player's press arrives, on every other update: down one update, up the next, so every press is a new edge and
//! none is a held key a window reads as one press. Before lane B344 the skip queued its taps from Unity's frame
//! (`GameInput.TapUpdates`), one every 8 updates after two snapshots of the same waiting line; at ×16 several
//! updates pass in one Unity frame, so most of the lines the game could have closed waited for the next tap.
//!
//! Every update, before it presses, the pacer reads the game's windows again and refuses the press when:
//! - any open window (state 1 or 2) of the current bank is a choice or a number entry: `g_AtelMsgWindows +0x1d`
//!   bits `0x62`, a choice count in `+0x16 >> 8`, a text box record that lays out rows (`g_MsgTable[w] +4/+5`),
//!   or the window's pad handler is `TOFuncPadMessageSelect` / `TOFuncPadMessageInputValue`. One Confirm on a
//!   choice picks the cursor's row (`TOFuncPadMessageSelect`, trigger bit 0x20), so this is checked on the update
//!   itself, never from an older snapshot; it is also reported (`choice_seen`) so C# stops the skip with
//!   `StopReason.Choice` and hands the choice back;
//! - a battle runs or is pending, a menu slot is open (`g_TkMenuMainActiveMask`: name entry, save points, the
//!   tutorial's screens, which C#'s own tutorial path taps), the Triangle-menu loop, the Esc menu or the pause runs,
//!   the message bank is not the field's (0), or the player has control;
//! - no plain field line waits for Confirm (state 2 with the waiting bit `0x10`; a window a pickup toast hides is
//!   FFXU's own and never pressed).
//!
//! Lane B443 (the owner, 2026-12-16, dome04: "when skipping a cutscene, it goes faster if i mash confirm button"):
//! a plain line counts as waiting as soon as it is open and the game's own pad handler takes Confirm on it
//! ([`open_dialogue_line`]), voiced or not, as the player's mashing does. Before, a voiced line (`0x2002`) was pressed
//! only once its script reached `Native_MsgWait` (the waiting bit), so a skip sat through every voiced line's crawl.
//! The refusals above still hold: choices, number entries, auto-advance windows, battles, menus, the player's
//! control. `--cutscene-skip-press=waiting` keeps the old rule for an A/B run.
//!
//! Off (no skip running) the observer returns after one atomic load: no guest reads and no key.

use std::sync::atomic::{AtomicBool, AtomicU16, AtomicU32, AtomicU64, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_bridge::{IMAGE_BASE, Mem};
use ffx_host::arena::{Arena, ArenaRef};
use ffx_host::exec::Shared;

use crate::battle::Source;

/// The game's Confirm on the keyboard (`DirectInput` scan code of Enter, the key C#'s skip tapped).
pub const CONFIRM_SCAN: u8 = 0x1c;

const ATEL_MSG_WINDOWS: u32 = 0x0132_6d70;
const ATEL_MSG_STRIDE: u32 = 0x2c;
const ATEL_BANK: u32 = 0x0132_6b82;
/// `g_MsgTable`: per script window, the text box record (`+4` first row, `+5` end row for a choice).
const MSG_TABLE: u32 = 0x0186_8a90;
/// `TOGetTable` window records (`+0xfc` the window's pad handler).
const TO_MSG_WINDOWS: u32 = 0x0186_76f0;
const TO_FUNC_PAD_MESSAGE_NORMAL: u32 = 0x008b_64a0;
const TO_FUNC_PAD_MESSAGE_SELECT: u32 = 0x008b_64e0;
const TO_FUNC_PAD_MESSAGE_INPUT_VALUE: u32 = 0x008b_62b0;
/// Unvoiced dialogue and auto-advance type bits (`g_AtelMsgWindows +0x18`, matching `msg_skip.rs`).
const ATEL_TYPE_UNVOICED_DIALOGUE: u32 = 0x1000;
const ATEL_TYPE_AUTO_ADVANCE: u32 = 0x0400;
/// Voice playback flags (`msg_skip.rs`): never press an unvoiced-type heuristic while a voice plays.
const VOICE_STANDBY_FLAG: u32 = 0x0132_5ad4;
const VOICE_START_FLAG: u32 = 0x0132_5adc;
const VOICE_PLAYING_FLAG: u32 = 0x0132_5ae4;
const SOUND_WAIT_FLAG: u32 = 0x0132_5aec;
const SND_VOICE_FLAGS: u32 = 0x0132_ff10;
/// The control work byte (`& 2`: the player has control; the snapshot's `player_control`).
const CTRL_WORK: u32 = 0x0132_5ba0;
const CTRL_CONTROL: u8 = 0x02;
const BTL_STATUS: u32 = 0x0112_a8e0;
const BATTLE_PENDING: u32 = 0x0112_a8e2;
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
/// The Triangle-menu loop (`g_MovieFading`), the pause (`g_PauseOn`), the Triangle menu's open word (`TOMenuTryOpen`),
/// the dummy-controller demo flag (`g_TkMenuDummyControlerFlag`) and the Esc menu's pointer.
const MENU_OPEN: u32 = 0x0134_0824;
const PAUSE_ON: u32 = 0x0134_0828;
const MENU_OPEN_WORD: u32 = 0x025d_16c0;
const MENU_DUMMY_CONTROLER_FLAG: u32 = 0x0186_a430;
const ESC_MENU: u32 = 0x00cc_c870;
/// `g_SaveMachineState` (1..=6 saving, 0xb..=0x11 loading, 0x15..=0x1b Al Bhed merge; `SaveLoadView.MachineShowsScreen`)
/// and `g_SaveScreenState` (0 closed, nonzero open/closing).
const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
const SAVE_SCREEN_STATE: u32 = 0x00cc_b994;
/// Movie playback: `g_MessageWindowMode` (`1` during movie subtitles) and `g_FMVPlayerManager` (`+0x6d0` playing).
const MESSAGE_WINDOW_MODE: u32 = 0x0186_59bc;
const FMV_MANAGER: u32 = 0x00cd_ed3c;
/// `g_CurrentMapNo` (`u16`): the title (0x17), the project-logo/boot map (0x15c) and the Blitzball match (62, whose
/// HUD windows read as open messages) are never pressed, as C#'s skip stops on them (review of lane B344).
const CURRENT_MAP: u32 = crate::cloister::CURRENT_MAP;
const NEVER_PRESS_MAPS: [u16; 3] = [0x17, 0x15c, 62];

/// `g_AtelMsgWindows +0x1d` bits for a choice (`0x20`/`0x02`) and a number entry (`0x40`).
pub const MODE_CHOICE_OR_NUMBER: u8 = 0x62;
/// `g_AtelMsgWindows +0x1d` bit set while the script waits for Confirm (`Native_MsgWait`).
pub const MODE_WAITING: u8 = 0x10;

/// What the pacer reads from the game on one update.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Sample {
    /// Bits of the plain field lines waiting for Confirm (window `i`: bit `i`).
    pub waiting: u8,
    /// A choice or a number entry is open (or opening).
    pub choice: bool,
    /// Something a press must never reach: a battle, a menu, the pause, another bank, the player's control.
    pub blocked: bool,
}

fn read<S: Source, const N: usize>(src: &S, addr: u32) -> Option<[u8; N]> {
    let mut b = [0u8; N];
    src.read(addr, &mut b).then_some(b)
}

fn u8_at<S: Source>(src: &S, addr: u32) -> u8 {
    read::<S, 1>(src, addr).map_or(0, |b| b[0])
}

fn u16_at<S: Source>(src: &S, addr: u32) -> u16 {
    read::<S, 2>(src, addr).map_or(0, u16::from_le_bytes)
}

fn u32_at<S: Source>(src: &S, addr: u32) -> u32 {
    read::<S, 4>(src, addr).map_or(0, u32::from_le_bytes)
}

/// Image base of the guest `FFX.exe` mapping (for rebasing `ffx.sym` addresses like `ffx_bridge::Mem::rebase`).
pub trait ImageBase {
    fn image_base(&self) -> u32 {
        IMAGE_BASE
    }

    fn rebase(&self, sym: u32) -> u32 {
        sym.wrapping_sub(IMAGE_BASE).wrapping_add(self.image_base())
    }
}

impl ImageBase for Arc<Arena> {
    fn image_base(&self) -> u32 {
        ArenaRef(self).image_base()
    }
}

/// Whether window `w`'s records say it is a choice or a number entry.
fn is_choice<S: Source + ImageBase>(src: &S, w: u32, mode: u8, flags: u16) -> bool {
    if mode & MODE_CHOICE_OR_NUMBER != 0 || (flags >> 8) != 0 {
        return true;
    }
    let rec = u32_at(src, MSG_TABLE + 4 * w);
    if rec != 0
        && let Some(b) = read::<S, 2>(src, rec.wrapping_add(4))
        && b[1].cast_signed() > b[0].cast_signed()
    {
        return true;
    }
    let to = u32_at(src, TO_MSG_WINDOWS + 4 * w);
    if to != 0 {
        if u16_at(src, to.wrapping_add(0x1c)) != 0 || u16_at(src, to.wrapping_add(0x1e)) != 0 {
            return true;
        }
        let pad = u32_at(src, to.wrapping_add(0xfc));
        if pad == src.rebase(TO_FUNC_PAD_MESSAGE_SELECT)
            || pad == src.rebase(TO_FUNC_PAD_MESSAGE_INPUT_VALUE)
        {
            return true;
        }
    }
    false
}

/// Whether any voice flag is currently active (matching `msg_skip::is_voice_active`).
fn is_voice_active<S: Source>(src: &S) -> bool {
    if u32_at(src, VOICE_STANDBY_FLAG) != 0
        || u32_at(src, VOICE_START_FLAG) != 0
        || u32_at(src, VOICE_PLAYING_FLAG) != 0
        || u32_at(src, SOUND_WAIT_FLAG) != 0
    {
        return true;
    }
    for i in 0..4u32 {
        if u32_at(src, SND_VOICE_FLAGS + i * 4) != 0 {
            return true;
        }
    }
    false
}

/// Whether an open (`state == 2`) non-choice window is an eligible unvoiced field dialogue window that accepts Confirm
/// even before `Native_MsgWait` sets `MODE_WAITING` (0x10): either still crawling (`st2e == 1`, where `msg_skip`
/// waives the lock during a cutscene skip and fast-forwards/dismisses on Confirm) or paused on an earlier `{01}` page
/// (`st2e == 2`, where `mode` stays 0 forever until Confirm turns the page).
fn unvoiced_dialogue_waiting<S: Source + ImageBase>(src: &S, at: u32, w: u32, flags: u16) -> bool {
    if (flags & 0x0f) != 0 || is_voice_active(src) {
        return false;
    }
    let atel_type = u32_at(src, at + 0x18);
    if (atel_type & ATEL_TYPE_UNVOICED_DIALOGUE) == 0 || (atel_type & ATEL_TYPE_AUTO_ADVANCE) != 0 {
        return false;
    }
    let to = u32_at(src, TO_MSG_WINDOWS + 4 * w);
    if to == 0 {
        return false;
    }
    u16_at(src, to) == 1
        && u16_at(src, to.wrapping_add(0x12)) == 0
        && u32_at(src, to.wrapping_add(0xfc)) == src.rebase(TO_FUNC_PAD_MESSAGE_NORMAL)
        && matches!(u16_at(src, to.wrapping_add(0x2e)), 1..=3)
}

/// Lane B443: whether an open (`state == 2`) non-choice window is a plain line that takes Confirm the way a player's
/// press does: the game's normal pad handler (`TOFuncPadMessageNormal`, which turns a `{01}` page or ends the line on
/// the trigger bit 0x20) owns it, it is drawn (`+0x2e` 1..=3), and nothing advances it on its own (no auto-advance
/// type bit `0x0400`, no `+0x12` timer, no `+0x16` low bits). Voiced and unvoiced lines alike: Confirm on a voiced line
/// ends it early, which is what the skip is for. The unvoiced rule ([`unvoiced_dialogue_waiting`]) is the subset
/// without a voice; it stays for `--cutscene-skip-press=waiting`.
fn open_dialogue_line<S: Source + ImageBase>(src: &S, at: u32, w: u32, flags: u16) -> bool {
    if (flags & 0x0f) != 0 || (u32_at(src, at + 0x18) & ATEL_TYPE_AUTO_ADVANCE) != 0 {
        return false;
    }
    let to = u32_at(src, TO_MSG_WINDOWS + 4 * w);
    to != 0
        && u16_at(src, to) == 1
        && u16_at(src, to.wrapping_add(0x12)) == 0
        && u32_at(src, to.wrapping_add(0xfc)) == src.rebase(TO_FUNC_PAD_MESSAGE_NORMAL)
        && matches!(u16_at(src, to.wrapping_add(0x2e)), 1..=3)
}

/// Lane B443: which lines the pacer presses.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PressRule {
    /// Every open plain line the normal pad handler owns ([`open_dialogue_line`]): the default.
    Open,
    /// B344's rule: lines with the waiting bit, and unvoiced lines before it (`--cutscene-skip-press=waiting`).
    Waiting,
}

impl PressRule {
    /// From the command line: `--cutscene-skip-press=waiting` is B344's rule, anything else the open-line rule.
    pub fn from_args<I, S>(args: I) -> Self
    where
        I: IntoIterator<Item = S>,
        S: AsRef<std::ffi::OsStr>,
    {
        if args.into_iter().any(|a| a.as_ref() == "--cutscene-skip-press=waiting") {
            Self::Waiting
        } else {
            Self::Open
        }
    }
}

fn press_rule() -> PressRule {
    static RULE: OnceLock<PressRule> = OnceLock::new();
    *RULE.get_or_init(|| PressRule::from_args(std::env::args_os()))
}

/// Reads the game's state for one update with the run's press rule ([`press_rule`]).
#[must_use]
pub fn sample<S: Source + ImageBase>(src: &S, hidden: u32) -> Sample {
    sample_with(src, hidden, press_rule())
}

/// Reads the game's state for one update; `hidden` are the windows a pickup toast hides (bit `i`: window `i`).
#[must_use]
pub fn sample_with<S: Source + ImageBase>(src: &S, hidden: u32, rule: PressRule) -> Sample {
    let mut s = Sample::default();
    let bank = u8_at(src, ATEL_BANK).cast_signed().clamp(0, 1).cast_unsigned();
    for w in 0..8u32 {
        let at = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + w) * ATEL_MSG_STRIDE;
        let state = u16_at(src, at + 0x14);
        if state != 1 && state != 2 {
            continue;
        }
        let mode = u8_at(src, at + 0x1d);
        let flags = u16_at(src, at + 0x16);
        if is_choice(src, w, mode, flags) {
            s.choice = true;
            continue;
        }
        let text = u32_at(src, at + 8);
        if state == 2
            && text != 0
            && hidden & (1 << w) == 0
            && (mode & MODE_WAITING != 0
                || match rule {
                    PressRule::Open => open_dialogue_line(src, at, w, flags),
                    PressRule::Waiting => unvoiced_dialogue_waiting(src, at, w, flags),
                })
        {
            s.waiting |= 1 << w;
        }
    }
    let esc = u32_at(src, ESC_MENU);
    let esc_up = esc != 0
        && (u8_at(src, esc.wrapping_add(0x70)) != 0 || u32_at(src, esc.wrapping_add(0xe4)).cast_signed() >= 0);
    let fmv = u32_at(src, FMV_MANAGER);
    let movie_playing = fmv != 0 && u8_at(src, fmv.wrapping_add(0x6d0)) != 0;
    let save_machine = matches!(
        u32_at(src, SAVE_MACHINE_STATE),
        1..=6 | 0xb..=0x11 | 0x15..=0x1b
    );
    let map = u16_at(src, CURRENT_MAP);
    s.blocked = bank != 0
        || NEVER_PRESS_MAPS.contains(&map)
        || u8_at(src, BTL_STATUS) != 0
        || u8_at(src, BATTLE_PENDING) != 0
        || u32_at(src, MENU_MAIN_MASK) != 0
        || u32_at(src, MENU_OPEN) != 0
        || u32_at(src, MENU_OPEN_WORD) != 0
        || u8_at(src, MENU_DUMMY_CONTROLER_FLAG) != 0
        || u8_at(src, PAUSE_ON) != 0
        || esc_up
        || save_machine
        || u32_at(src, SAVE_SCREEN_STATE) != 0
        || u32_at(src, MESSAGE_WINDOW_MODE) == 1
        || movie_playing
        || u8_at(src, CTRL_WORK) & CTRL_CONTROL != 0;
    s
}

/// The pacer's state across updates.
#[derive(Debug, Default)]
pub struct Pacer {
    active: bool,
    held: bool,
    presses: u32,
    generation: u64,
}

impl Pacer {
    /// The skip generation this update belongs to (`started` bumps it): a skip that started since the pacer's last
    /// update counts its presses from 0, even when C# cancelled and restarted inside one update.
    pub fn begin(&mut self, generation: u64) {
        if self.generation != generation {
            self.generation = generation;
            self.presses = 0;
        }
    }

    /// One update: whether Confirm is down for the game's next update. A press is one update down and at least one
    /// up, so every press the game reads is a new edge; the count starts again when a skip starts and stays after it
    /// ends (C#'s check reads it then).
    pub fn step(&mut self, active: bool, s: Sample) -> bool {
        if !active {
            self.active = false;
            self.held = false;
            return false;
        }
        if !self.active {
            self.active = true;
            self.presses = 0;
        }
        let press = !self.held && s.waiting != 0 && !s.choice && !s.blocked;
        if press {
            self.presses = self.presses.saturating_add(1);
        }
        self.held = press;
        press
    }

    #[must_use]
    pub const fn presses(&self) -> u32 {
        self.presses
    }
}

fn tracker() -> &'static Mutex<Pacer> {
    static T: OnceLock<Mutex<Pacer>> = OnceLock::new();
    T.get_or_init(|| Mutex::new(Pacer::default()))
}

/// The scan code held for the game (`0x100 | scan`), 0 none: the platform merges it into the keyboard state.
static HELD: AtomicU16 = AtomicU16::new(0);
/// The pacer ran on the last update (so it is cleared once after the skip ends).
static LIVE: AtomicBool = AtomicBool::new(false);
/// Presses since the running skip started (kept after it ends).
static PRESSES: AtomicU32 = AtomicU32::new(0);
/// A choice or number entry was open on the last update the skip ran.
static CHOICE_SEEN: AtomicBool = AtomicBool::new(false);
/// Bumped by `started`: the observer writes its count and choice flag only for the skip it began the update in, so a
/// cancel and restart inside one update never carries the old skip's presses into the new one.
static GENERATION: AtomicU64 = AtomicU64::new(0);
/// C#'s own reasons not to press (a movie, FFXU's save screen, a captured host, the PC menu, the cloister skip),
/// pushed every Unity frame the skip runs: the pacer refuses on them at once rather than a Unity frame later.
static UI_HOLD: AtomicBool = AtomicBool::new(false);

/// C#'s skip sees a movie or an FFXU screen that owns input (`true`) or not (`false`).
pub fn set_ui_hold(hold_on: bool) {
    UI_HOLD.store(hold_on, Ordering::Release);
    if hold_on {
        hold(false);
    }
}

/// The key held for the game now, if any (read by the platform's keyboard state).
#[must_use]
pub fn held_key() -> Option<u8> {
    if !crate::msg_skip::cutscene_skip_active() || UI_HOLD.load(Ordering::Acquire) {
        return None;
    }
    let h = HELD.load(Ordering::Acquire);
    #[allow(clippy::cast_possible_truncation)] // the low byte
    (h & 0x100 != 0).then_some(h as u8)
}

fn hold(on: bool) {
    HELD.store(if on { 0x100 | u16::from(CONFIRM_SCAN) } else { 0 }, Ordering::Release);
}

/// Presses since the running (or last) skip started.
#[must_use]
pub fn presses() -> u32 {
    PRESSES.load(Ordering::Acquire)
}

/// Whether the pacer saw a choice or a number entry on the last update the skip ran.
#[must_use]
pub fn choice_seen() -> bool {
    CHOICE_SEEN.load(Ordering::Acquire)
}

/// A skip starts (`msg_skip::set_cutscene_skip_active` false to true): the count and the choice flag C# reads belong to
/// the new skip from now on (the pacer's own count starts again on its first update of it). Any stale UI hold from a
/// previous skip that stopped on `StopReason.Ui` is cleared because C# already checked `!uiBlocked && !movieActive`.
pub fn started() {
    UI_HOLD.store(false, Ordering::Release);
    GENERATION.fetch_add(1, Ordering::AcqRel);
    CHOICE_SEEN.store(false, Ordering::Release);
    PRESSES.store(0, Ordering::Release);
}

/// A skip stops (`msg_skip::set_cutscene_skip_active` true to false): drop any held Confirm at once.
pub fn stopped() {
    hold(false);
}

/// Clears everything on game stop.
pub fn reset() {
    hold(false);
    LIVE.store(false, Ordering::Release);
    CHOICE_SEEN.store(false, Ordering::Release);
    PRESSES.store(0, Ordering::Release);
    UI_HOLD.store(false, Ordering::Release);
    GENERATION.fetch_add(1, Ordering::AcqRel);
    *tracker().lock().unwrap_or_else(PoisonError::into_inner) = Pacer::default();
}

/// Registers the update-boundary observer. Off: one atomic load an update.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let active = crate::msg_skip::cutscene_skip_active();
        if !active && !LIVE.load(Ordering::Acquire) {
            return;
        }
        let generation = GENERATION.load(Ordering::Acquire);
        let s = if active {
            let Some(arena) = weak.upgrade() else { return };
            let hidden = crate::abi::pickups::hidden_windows(snap.update);
            // a read that fails is never a press
            let mut s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| sample(&arena, hidden)))
                .unwrap_or(Sample { blocked: true, ..Sample::default() });
            s.blocked |= UI_HOLD.load(Ordering::Acquire);
            s
        } else {
            Sample::default()
        };
        let mut t = tracker().lock().unwrap_or_else(PoisonError::into_inner);
        t.begin(generation);
        let press = t.step(active, s);
        if GENERATION.load(Ordering::Acquire) == generation {
            PRESSES.store(t.presses(), Ordering::Release);
            if active && s.choice {
                CHOICE_SEEN.store(true, Ordering::Release);
            }
        }
        let live_press = press && crate::msg_skip::cutscene_skip_active() && !UI_HOLD.load(Ordering::Acquire);
        LIVE.store(active, Ordering::Release);
        hold(live_press);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    struct Fake {
        bytes: RefCell<HashMap<u32, u8>>,
        image_base: u32,
    }

    impl Default for Fake {
        fn default() -> Self {
            Self::with_image_base(IMAGE_BASE)
        }
    }

    impl Fake {
        fn with_image_base(image_base: u32) -> Self {
            Self {
                bytes: RefCell::new(HashMap::new()),
                image_base,
            }
        }
        fn put(&self, addr: u32, bytes: &[u8]) {
            let mut m = self.bytes.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(addr + i, *b);
            }
        }
        fn window(&self, w: u32, state: u16, mode: u8, flags: u16) {
            let at = ATEL_MSG_WINDOWS + w * ATEL_MSG_STRIDE;
            self.put(at + 8, &0x0200_0000u32.to_le_bytes());
            self.put(at + 0x14, &state.to_le_bytes());
            self.put(at + 0x16, &flags.to_le_bytes());
            self.put(at + 0x1d, &[mode]);
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.bytes.borrow();
            for (i, b) in (0u32..).zip(out.iter_mut()) {
                *b = m.get(&addr.wrapping_add(i)).copied().unwrap_or(0);
            }
            true
        }
    }

    impl ImageBase for Fake {
        fn image_base(&self) -> u32 {
            self.image_base
        }
    }

    fn plain() -> Sample {
        Sample { waiting: 1, ..Sample::default() }
    }

    #[test]
    fn a_waiting_plain_line_is_pressed_one_update_down_one_up() {
        let mut p = Pacer::default();
        let held: Vec<bool> = (0..6).map(|_| p.step(true, plain())).collect();
        assert_eq!(held, [true, false, true, false, true, false]);
        assert_eq!(p.presses(), 3);
    }

    #[test]
    fn a_choice_on_the_update_itself_stops_the_press() {
        let mut p = Pacer::default();
        assert!(p.step(true, plain()));
        assert!(!p.step(true, plain()));
        // the next update a choice is open beside the plain line: never pressed, however long it stays
        for _ in 0..4 {
            assert!(!p.step(true, Sample { choice: true, ..plain() }));
        }
        assert_eq!(p.presses(), 1);
    }

    #[test]
    fn nothing_is_pressed_while_blocked_or_without_a_waiting_line_or_off() {
        let mut p = Pacer::default();
        assert!(!p.step(true, Sample::default()));
        assert!(!p.step(true, Sample { blocked: true, ..plain() }));
        assert!(!p.step(false, plain()));
        assert_eq!(p.presses(), 0);
    }

    #[test]
    fn the_count_starts_with_each_skip_and_stays_after_it() {
        let mut p = Pacer::default();
        assert!(p.step(true, plain()));
        assert!(!p.step(false, plain()));
        assert_eq!(p.presses(), 1, "kept after the skip ends");
        assert!(p.step(true, plain()), "a new skip presses at once (the key went up when the last one ended)");
        assert_eq!(p.presses(), 1, "counted from the new start");
    }

    #[test]
    fn sample_reads_a_waiting_plain_line() {
        let f = Fake::default();
        f.window(2, 2, MODE_WAITING, 0x0080);
        assert_eq!(sample(&f, 0), Sample { waiting: 0b100, choice: false, blocked: false });
        // a pickup toast's window is FFXU's own
        assert_eq!(sample(&f, 0b100).waiting, 0);
        // still opening, or not waiting: no press
        f.window(2, 1, MODE_WAITING, 0);
        assert_eq!(sample(&f, 0).waiting, 0);
        f.window(2, 2, 0, 0);
        assert_eq!(sample(&f, 0).waiting, 0);
    }

    #[test]
    fn sample_sees_every_kind_of_choice_and_number_entry() {
        for (mode, flags) in [(0x02u8, 0u16), (0x20, 0), (0x40, 0), (MODE_WAITING | 0x40, 0), (0, 0x0200)] {
            let f = Fake::default();
            f.window(0, 2, mode, flags);
            let s = sample(&f, 0);
            assert!(s.choice, "mode {mode:#x} flags {flags:#x}");
            assert_eq!(s.waiting, 0);
        }
        // opening (state 1) counts too: the press must never land on the update it becomes live
        let f = Fake::default();
        f.window(0, 1, 0x40, 0);
        assert!(sample(&f, 0).choice);
        // the text box record lays out rows
        let f = Fake::default();
        f.window(1, 2, MODE_WAITING, 0);
        f.put(MSG_TABLE + 4, &0x0300_0000u32.to_le_bytes());
        f.put(0x0300_0004, &[0, 3]);
        assert!(sample(&f, 0).choice);
        // the window's pad handler is the choice's or the number entry's
        for pad in [TO_FUNC_PAD_MESSAGE_SELECT, TO_FUNC_PAD_MESSAGE_INPUT_VALUE] {
            let f = Fake::default();
            f.window(3, 2, MODE_WAITING, 0);
            f.put(TO_MSG_WINDOWS + 12, &0x0400_0000u32.to_le_bytes());
            f.put(0x0400_00fc, &pad.to_le_bytes());
            assert!(sample(&f, 0).choice, "pad {pad:#x}");
        }
    }

    #[test]
    fn sample_blocks_battles_menus_pause_control_and_the_menu_bank() {
        let cases: [(u32, &[u8]); 7] = [
            (BTL_STATUS, &[1]),
            (BATTLE_PENDING, &[1]),
            (MENU_MAIN_MASK, &0x4000u32.to_le_bytes()), // name entry
            (MENU_OPEN, &1u32.to_le_bytes()),
            (PAUSE_ON, &[1]),
            (CTRL_WORK, &[CTRL_CONTROL]),
            (ATEL_BANK, &[1]),
        ];
        for (addr, bytes) in cases {
            let f = Fake::default();
            f.window(0, 2, MODE_WAITING, 0);
            f.put(addr, bytes);
            assert!(sample(&f, 0).blocked, "{addr:#x}");
        }
        let f = Fake::default();
        f.put(ESC_MENU, &0x0500_0000u32.to_le_bytes());
        f.put(0x0500_00e4, &(-1i32).to_le_bytes());
        assert!(!sample(&f, 0).blocked, "an Esc menu object that is down");
        f.put(0x0500_0070, &[1]);
        assert!(sample(&f, 0).blocked, "the Esc menu up");
    }

    #[test]
    fn the_title_boot_and_blitzball_match_maps_are_never_pressed() {
        for map in NEVER_PRESS_MAPS {
            let f = Fake::default();
            f.window(0, 2, MODE_WAITING, 0);
            f.put(CURRENT_MAP, &map.to_le_bytes());
            assert!(sample(&f, 0).blocked, "map {map}");
        }
        let f = Fake::default();
        f.window(0, 2, MODE_WAITING, 0);
        f.put(CURRENT_MAP, &70u16.to_le_bytes());
        assert!(!sample(&f, 0).blocked, "a field map");
    }

    #[test]
    fn a_restart_inside_one_update_starts_a_fresh_count() {
        // the pacer counted 3 presses for the old skip; C# cancels and starts again before the next update
        let mut p = Pacer { generation: 1, presses: 3, ..Pacer::default() };
        let plain = Sample { waiting: 1, ..Sample::default() };
        p.active = true;
        p.begin(1);
        assert_eq!(p.presses(), 3, "same skip: the count stays");
        p.begin(2);
        assert!(p.step(true, plain));
        assert_eq!(p.presses(), 1, "only the new skip's press");
    }

    #[test]
    fn sample_blocks_save_screens_movies_dummy_controller_and_menu_open_word() {
        let cases: [(u32, &[u8], &str); 8] = [
            (0x00ce_72e8, &1u32.to_le_bytes(), "save machine saving"),
            (0x00ce_72e8, &0xbu32.to_le_bytes(), "save machine loading"),
            (0x00ce_72e8, &0x15u32.to_le_bytes(), "save machine Al Bhed merge"),
            (0x00cc_b994, &1u32.to_le_bytes(), "save screen open"),
            (0x0186_59bc, &1u32.to_le_bytes(), "movie subtitle mode"),
            (0x025d_16c0, &1u32.to_le_bytes(), "menu open word"),
            (0x0186_a430, &[1], "dummy controller demo"),
            (0x00ce_72e8, &6u32.to_le_bytes(), "save machine end of save range"),
        ];
        for (addr, bytes, label) in cases {
            let f = Fake::default();
            f.window(0, 2, MODE_WAITING, 0);
            f.put(addr, bytes);
            assert!(sample(&f, 0).blocked, "{label}");
        }
        // Idle / post-merge save machine states (0, 0xa, 0x14) must not block normal dialogue.
        for idle in [0u32, 0xa, 0x14] {
            let f = Fake::default();
            f.window(0, 2, MODE_WAITING, 0);
            f.put(0x00ce_72e8, &idle.to_le_bytes());
            assert!(!sample(&f, 0).blocked, "idle save machine {idle:#x}");
        }
        // Playing FMV manager (g_FMVPlayerManager -> +0x6d0 != 0) blocks natively.
        let f = Fake::default();
        f.window(0, 2, MODE_WAITING, 0);
        f.put(0x00cd_ed3c, &0x0600_0000u32.to_le_bytes());
        f.put(0x0600_06d0, &[1]);
        assert!(sample(&f, 0).blocked, "FMV manager playing");
        // TO_MSG_WINDOWS selection mode words (+0x1c, +0x1e) mark a choice.
        for off in [0x1cu32, 0x1eu32] {
            let f = Fake::default();
            f.window(2, 2, MODE_WAITING, 0);
            f.put(TO_MSG_WINDOWS + 8, &0x0400_0000u32.to_le_bytes());
            f.put(0x0400_0000 + off, &1u16.to_le_bytes());
            assert!(sample(&f, 0).choice, "TO_MSG_WINDOWS +{off:#x} selection mode");
        }
    }

    #[test]
    fn cancel_and_ui_hold_drop_confirm_immediately_and_new_skip_clears_stale_ui_hold() {
        let _lock = crate::msg_skip::tests_lock();
        reset();
        crate::msg_skip::set_cutscene_skip_active(true);
        hold(true);
        assert_eq!(held_key(), Some(CONFIRM_SCAN));
        // Raising UI_HOLD drops Confirm immediately (without waiting for the next observer update).
        set_ui_hold(true);
        assert_eq!(held_key(), None, "UI hold must immediately clear held Confirm");
        // Stopping a UI-held skip and starting a new skip must not inherit the stale UI_HOLD.
        crate::msg_skip::set_cutscene_skip_active(false);
        crate::msg_skip::set_cutscene_skip_active(true);
        assert!(!UI_HOLD.load(Ordering::Acquire), "new skip must clear stale UI_HOLD");
        hold(true);
        assert_eq!(held_key(), Some(CONFIRM_SCAN));
        // Stopping the skip drops Confirm immediately (even if observer hasn't run yet).
        crate::msg_skip::set_cutscene_skip_active(false);
        assert_eq!(held_key(), None, "cancel must immediately clear held Confirm");
        reset();
    }

    #[test]
    fn sample_rebases_pad_handler_addresses_against_image_base() {
        let shifted = 0x0100_0000u32;
        for sym in [TO_FUNC_PAD_MESSAGE_SELECT, TO_FUNC_PAD_MESSAGE_INPUT_VALUE] {
            let rebased = sym.wrapping_sub(IMAGE_BASE).wrapping_add(shifted);
            let f = Fake::with_image_base(shifted);
            f.window(3, 2, MODE_WAITING, 0);
            f.put(TO_MSG_WINDOWS + 12, &0x0400_0000u32.to_le_bytes());
            f.put(0x0400_00fc, &rebased.to_le_bytes());
            assert!(sample(&f, 0).choice, "rebased pad handler {rebased:#x} (sym {sym:#x}) must register as choice");

            let raw = Fake::with_image_base(shifted);
            raw.window(3, 2, MODE_WAITING, 0);
            raw.put(TO_MSG_WINDOWS + 12, &0x0400_0000u32.to_le_bytes());
            raw.put(0x0400_00fc, &sym.to_le_bytes());
            assert!(!sample(&raw, 0).choice, "un-rebased symbol {sym:#x} at shifted base must not match");
        }
    }

    #[test]
    fn b344_rule_advances_unvoiced_dialogue_pages_before_mode_waiting_and_skips_voiced_or_auto() {
        let sample = |f: &Fake, hidden: u32| sample_with(f, hidden, PressRule::Waiting);
        const TO_NORMAL: u32 = 0x008b_64a0;
        let setup_unvoiced = |image_base: u32, atel_type: u32, st2e: u16, auto_12: u16, pad_fn: u32| {
            let f = Fake::with_image_base(image_base);
            f.window(0, 2, 0, 0x0080);
            f.put(ATEL_MSG_WINDOWS + 0x18, &atel_type.to_le_bytes());
            f.put(TO_MSG_WINDOWS, &0x0400_0000u32.to_le_bytes());
            f.put(0x0400_0000, &1u16.to_le_bytes()); // in_use
            f.put(0x0400_0012, &auto_12.to_le_bytes()); // auto_12
            f.put(0x0400_002e, &st2e.to_le_bytes()); // st2e (1 crawling, 2 waiting on {01} page turn)
            f.put(0x0400_00fc, &pad_fn.to_le_bytes());
            f
        };

        // Multi-page ({01}) Al Bhed / plain unvoiced dialogue at state=2, mode=0 (crawling st2e=1 or page-wait st2e=2).
        for (atel_type, st2e) in [(0x3002u32, 1u16), (0x7002, 2), (0x3002, 3)] {
            let f = setup_unvoiced(IMAGE_BASE, atel_type, st2e, 0, TO_NORMAL);
            assert_eq!(sample(&f, 0).waiting, 1, "type={atel_type:#x} st2e={st2e} must press even when mode=0");
        }
        // Shifted image base must match rebased TO_FUNC_PAD_MESSAGE_NORMAL.
        let shifted = 0x0100_0000u32;
        let rebased_normal = TO_NORMAL.wrapping_sub(IMAGE_BASE).wrapping_add(shifted);
        let f = setup_unvoiced(shifted, 0x3002, 2, 0, rebased_normal);
        assert_eq!(sample(&f, 0).waiting, 1, "rebased TO_FUNC_PAD_MESSAGE_NORMAL must match");

        // Voiced line, auto-advance flag, msg_auto_12, active voice, or non-normal pad handler must NOT press.
        assert_eq!(sample(&setup_unvoiced(IMAGE_BASE, 0x2002, 2, 0, TO_NORMAL), 0).waiting, 0, "voiced/caption type");
        assert_eq!(sample(&setup_unvoiced(IMAGE_BASE, 0x3402, 2, 0, TO_NORMAL), 0).waiting, 0, "auto-advance type");
        assert_eq!(sample(&setup_unvoiced(IMAGE_BASE, 0x3002, 2, 1, TO_NORMAL), 0).waiting, 0, "msg_auto_12");
        assert_eq!(sample(&setup_unvoiced(IMAGE_BASE, 0x3002, 2, 0, 0), 0).waiting, 0, "no normal pad handler");
        let voiced = setup_unvoiced(IMAGE_BASE, 0x3002, 2, 0, TO_NORMAL);
        voiced.put(0x0132_5ae4, &1u32.to_le_bytes()); // VOICE_PLAYING_FLAG
        assert_eq!(sample(&voiced, 0).waiting, 0, "active voice flag");
    }

    /// Lane B443 (the owner's dome04 report: mashing Confirm made the skip faster): an open voiced or caption line
    /// (`0x2002`, mode 0, as the report's snapshot showed) is pressed like an unvoiced one, voice playing or not;
    /// auto-advance lines, timers, choices and number entries are still never pressed.
    #[test]
    fn open_rule_presses_open_voiced_lines_as_mashing_does_and_still_refuses_choices_and_auto_lines() {
        const TO_NORMAL: u32 = 0x008b_64a0;
        let line = |atel_type: u32, st2e: u16, auto_12: u16, pad_fn: u32, flags: u16| {
            let f = Fake::default();
            f.window(0, 2, 0, flags);
            f.put(ATEL_MSG_WINDOWS + 0x18, &atel_type.to_le_bytes());
            f.put(TO_MSG_WINDOWS, &0x0400_0000u32.to_le_bytes());
            f.put(0x0400_0000, &1u16.to_le_bytes());
            f.put(0x0400_0012, &auto_12.to_le_bytes());
            f.put(0x0400_002e, &st2e.to_le_bytes());
            f.put(0x0400_00fc, &pad_fn.to_le_bytes());
            f
        };
        let open = |f: &Fake| sample_with(f, 0, PressRule::Open);
        let waiting = |f: &Fake| sample_with(f, 0, PressRule::Waiting);

        // the owner's dome04 line: voiced, mode 0, crawling or done: pressed now, never before
        for st2e in 1..=3u16 {
            let f = line(0x2002, st2e, 0, TO_NORMAL, 0);
            assert_eq!(open(&f).waiting, 1, "voiced line st2e={st2e}");
            assert_eq!(waiting(&f).waiting, 0, "B344's rule left it for the script's wait");
        }
        // its voice still playing: pressed (mashing ends the line and its voice)
        let playing = line(0x2002, 2, 0, TO_NORMAL, 0x0080);
        playing.put(VOICE_PLAYING_FLAG, &1u32.to_le_bytes());
        assert_eq!(open(&playing).waiting, 1, "voice playing");
        // unvoiced lines as before
        assert_eq!(open(&line(0x3002, 2, 0, TO_NORMAL, 0)).waiting, 1, "unvoiced");

        // never: auto-advance type, a +0x12 timer, +0x16 low bits, another pad handler, not drawn yet, closing
        assert_eq!(open(&line(0x2402, 2, 0, TO_NORMAL, 0)).waiting, 0, "auto-advance type");
        assert_eq!(open(&line(0x2002, 2, 1, TO_NORMAL, 0)).waiting, 0, "msg_auto_12 timer");
        assert_eq!(open(&line(0x2002, 2, 0, TO_NORMAL, 0x0001)).waiting, 0, "+0x16 low bits");
        assert_eq!(open(&line(0x2002, 2, 0, 0, 0)).waiting, 0, "no normal pad handler");
        assert_eq!(open(&line(0x2002, 0, 0, TO_NORMAL, 0)).waiting, 0, "not drawn yet");
        assert_eq!(open(&line(0x2002, 4, 0, TO_NORMAL, 0)).waiting, 0, "closing");
        let opening = line(0x2002, 2, 0, TO_NORMAL, 0);
        opening.window(0, 1, 0, 0);
        assert_eq!(open(&opening).waiting, 0, "still opening (state 1)");

        // a real choice beside it: reported, and the pacer never presses on that update
        for (mode, flags) in [(0x20u8, 0u16), (0x02, 0), (0x40, 0), (0, 0x0200)] {
            let f = line(0x2002, 2, 0, TO_NORMAL, 0);
            f.window(1, 2, mode, flags);
            let s = open(&f);
            assert!(s.choice, "mode {mode:#x} flags {flags:#x}");
            let mut p = Pacer::default();
            assert!(!p.step(true, s), "a choice open: no press");
        }
        for pad in [TO_FUNC_PAD_MESSAGE_SELECT, TO_FUNC_PAD_MESSAGE_INPUT_VALUE] {
            let f = line(0x2002, 2, 0, pad, 0);
            let s = open(&f);
            assert!(s.choice && s.waiting == 0, "pad {pad:#x}: a choice, never a line");
        }
        // and every block still holds over an open voiced line
        let blocked = line(0x2002, 2, 0, TO_NORMAL, 0);
        blocked.put(CTRL_WORK, &[CTRL_CONTROL]);
        let s = open(&blocked);
        assert!(s.blocked);
        assert!(!Pacer::default().step(true, s), "the player's control: no press");
    }

    #[test]
    fn under_the_open_rule_every_block_holds_over_an_open_voiced_line() {
        // review of B443: the census of every refusal with the open rule's own kind of line (voiced, mode 0), so a
        // block can't be lost for the lines B443 newly taps: shops, name entry, saves, movies, menus, battles, pause
        const TO_NORMAL: u32 = 0x008b_64a0;
        let open_line = || {
            let f = Fake::default();
            f.window(0, 2, 0, 0);
            f.put(ATEL_MSG_WINDOWS + 0x18, &0x2002u32.to_le_bytes());
            f.put(TO_MSG_WINDOWS, &0x0400_0000u32.to_le_bytes());
            f.put(0x0400_0000, &1u16.to_le_bytes());
            f.put(0x0400_002e, &2u16.to_le_bytes());
            f.put(0x0400_00fc, &TO_NORMAL.to_le_bytes());
            f
        };
        let open = |f: &Fake| sample_with(f, 0, PressRule::Open);
        let free = open_line();
        assert_eq!(open(&free).waiting, 1, "the line is one the open rule taps");
        assert!(!open(&free).blocked);
        let cases: [(u32, &[u8], &str); 17] = [
            (BTL_STATUS, &[1], "battle"),
            (BATTLE_PENDING, &[1], "battle starting"),
            (MENU_MAIN_MASK, &0x4000u32.to_le_bytes(), "name entry"),
            (MENU_MAIN_MASK, &0x1000u32.to_le_bytes(), "shop"),
            (MENU_MAIN_MASK, &0x2000u32.to_le_bytes(), "shop (second kind)"),
            (MENU_OPEN, &1u32.to_le_bytes(), "menu open"),
            (MENU_OPEN_WORD, &1u32.to_le_bytes(), "menu open word"),
            (MENU_DUMMY_CONTROLER_FLAG, &[1], "dummy controller"),
            (PAUSE_ON, &[1], "paused"),
            (SAVE_MACHINE_STATE, &1u32.to_le_bytes(), "saving"),
            (SAVE_MACHINE_STATE, &0xbu32.to_le_bytes(), "loading"),
            (SAVE_MACHINE_STATE, &0x15u32.to_le_bytes(), "save merge"),
            (SAVE_SCREEN_STATE, &1u32.to_le_bytes(), "save screen"),
            (MESSAGE_WINDOW_MODE, &1u32.to_le_bytes(), "movie subtitles"),
            (CTRL_WORK, &[CTRL_CONTROL], "player control"),
            (ATEL_BANK, &[1], "menu bank"),
            (CURRENT_MAP, &NEVER_PRESS_MAPS[0].to_le_bytes(), "title / Blitzball map"),
        ];
        for (addr, bytes, label) in cases {
            let f = open_line();
            f.put(addr, bytes);
            let s = open(&f);
            assert!(s.blocked, "{label}");
            assert!(!Pacer { active: true, ..Pacer::default() }.step(true, s), "{label}: no press");
        }
        let movie = open_line();
        movie.put(FMV_MANAGER, &0x0600_0000u32.to_le_bytes());
        movie.put(0x0600_06d0, &[1]);
        assert!(open(&movie).blocked, "a movie playing");
        let esc = open_line();
        esc.put(ESC_MENU, &0x0500_0000u32.to_le_bytes());
        esc.put(0x0500_0070, &[1]);
        assert!(open(&esc).blocked, "the Esc menu up");
    }

    #[test]
    fn the_press_rule_comes_from_the_command_line() {
        assert_eq!(PressRule::from_args(["ffxu"]), PressRule::Open);
        assert_eq!(PressRule::from_args(["ffxu", "--cutscene-skip-press=waiting"]), PressRule::Waiting);
        assert_eq!(PressRule::from_args(["ffxu", "--cutscene-skip-press=open"]), PressRule::Open);
    }
}
