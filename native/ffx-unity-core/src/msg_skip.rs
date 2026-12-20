// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B98, msg-skip): fast dismiss of unvoiced field dialogue lines,
// plus opt-in `--msg-trace` / `FFXU_MSG_TRACE=1` lock diagnostics.
//
// Step 1 live traces on Kilika map 46 (`ptkl1300[6]` & `[7]`), Besaid Village
// (`bsvr0200[171]` & `[172]`), and Besaid Beach (`bsil0000` Keepa) proved that
// the game's lock on unvoiced dialogue is `TOTextScrollStep` (`0x008ded60`)
// crawling `+0xa0` up to `+0xa8` at 2 chars/tick (`SCALE_PAIR * +0xac / 30`),
// compounded by `{01}` page breaks that FFXU's `MessageView` already displays
// in one box from tick 0 (`message_text.rs` reads `+0x5c` to `0x00`, and
// `MessageView.Markup` strips `{01}`). While `+0x2c != 2`, `TOGetControlPadStatus`
// drops Confirm; after each `{01}` page finishes crawling, `+0x2e` stalls at `2`
// until Confirm flips to the next page and crawls it from zero; only after the
// last page reaches `+0x2e == 3` do `Native_MsgIsReady` and `Native_MsgWait`
// allow Confirm to close the window.
//
// Seam:
// - With no Confirm press, zero bytes are written to guest memory and zero
//   return values change (so the 3-save sweep is bit-exact).
// - In Classic mode (`set_fast_enabled(false)`), zero bytes are written and
//   zero return values change.
// - In Fast mode (default) on an eligible unvoiced field dialogue window:
//   - Lock = `ceil(classic_ticks / 10)` game ticks (counted per actual
//     `TOControlMessageWindow` tick so pauses never drift and game speed scales
//     linearly), with a `FLOOR_MS` (150 ms) real-time floor so a quick double
//     press cannot skip two consecutive lines.
//   - Confirm inside the lock finishes the current page's text crawl (`+0xa0 =
//     +0xa8`, `+0xb0 = 0`, `+0xb4 = 0`) while holding the window open until
//     both the tick lock and real-time floor expire.
//   - Lane B294 (the owner, 2026-12-13: "show half then when I confirm to
//     continue it shows the next one briefly and closes it"): the lock is per
//     `{01}` page. A page with another after it (its end byte `[+0x98]` not
//     0) is never fast-forwarded or closed by us: Confirm inside the lock or
//     while it still crawls finishes its crawl and is held; Confirm on a page
//     the game has finished (`+0x2c == 2`) is the game's own: its pad handler
//     turns one page (`TOMessageCallF8`). Each new page (`+0x94` moved) starts
//     its own lock and 150 ms floor. FFXU draws one page at a time (lane B248),
//     so the old fast-forward through every page on one press showed the last
//     page only for the window's close (~200 ms).
//   - Confirm once unlocked on the last page finishes its crawl, sets
//     `+0x2e = 3` and lets the game's own `Atel_RunCtrlWorkers` ->
//     `Native_MsgIsReady` -> `Native_MsgWait` -> `Msg_CloseWindow` flow close
//     the window cleanly on that press.

use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{Mutex, OnceLock};
use std::time::Instant;

use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

// Game function addresses (ffx.sym / upstream ffx-rust).
const TO_CONTROL_MESSAGE_WINDOW: u32 = 0x008a_b910;
const TO_OPEN_WINDOW_AND_MESSAGE: u32 = 0x008a_de10;
const TO_GET_CONTROL_PAD_STATUS: u32 = 0x008b_6b70;
const TO_GET_MESSAGE_STATUS: u32 = 0x008b_7ca0;
const TO_IS_MESSAGE_STATUS3_PRESSED: u32 = 0x008b_8530;
const TO_FUNC_PAD_MESSAGE_NORMAL: u32 = 0x008b_64a0;
const TEXT_SCROLL_DONE: u32 = 0x008e_02c0;
const MSG_CLOSE_WINDOW: u32 = 0x0086_40f0;
const TK_MENU_MESSAGE_LAYOUT: u32 = 0x008d_e370;
const TK_MENU_MESSAGE_LAYOUT2: u32 = 0x008d_e5d0;
const ATEL_RUN_CTRL_WORKERS: u32 = 0x0086_7950;
const ATEL_WINDOWS_BUSY: u32 = 0x0086_c8b0;
const PAD_MAP_BUTTONS: u32 = 0x0088_8c40;
const SND_GET_STREAM_STATE: u32 = 0x0088_64b0;
const TK_INIT_SCENE: u32 = 0x0088_e070;
const TK_MENU_JUMP_TO_LOADED_SCENE: u32 = 0x008b_4ec0;

// Game globals.
const BTL_STATUS: u32 = 0x0112_a8e0;
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const MESSAGE_WINDOW_MODE: u32 = 0x0186_59bc;
const MENU_DUMMY_CONTROLER_FLAG: u32 = 0x0186_a430;
const ATEL_BANK: u32 = 0x0132_6b82;
const ATEL_MSG_WINDOWS: u32 = 0x0132_6d70;
const ATEL_MSG_STRIDE: u32 = 0x2c;
const TO_WINDOWS: u32 = 0x0187_6da8;
const TO_MSG_WINDOWS: u32 = 0x0186_76f0;
const SCRIPT_CONTEXT: u32 = 0x0132_6b28;
const SCALE_PAIR: u32 = 0x0132_5b98;
const ATEL_PAD_PRESSED: u32 = 0x0132_70d0;
const TO_PAD_HELD: u32 = 0x025d_09d2;
const TO_PAD_TRIG: u32 = 0x025d_09d4;
const VOICE_STANDBY_FLAG: u32 = 0x0132_5ad4;
const VOICE_START_FLAG: u32 = 0x0132_5adc;
const VOICE_PLAYING_FLAG: u32 = 0x0132_5ae4;
const SOUND_WAIT_FLAG: u32 = 0x0132_5aec;
const SND_VOICE_FLAGS: u32 = 0x0132_ff10;
const CURRENT_MAP_NO: u32 = 0x012f_bc40;

/// Unvoiced dialogue flag bit (`0x3002` / `0x7002` Al Bhed; clear on `0x2002`
/// voiced lines and cutscene captions).
const ATEL_TYPE_UNVOICED_DIALOGUE: u32 = 0x1000;
/// Auto-advance flag bit (`TOSetMessageType` sets `mw + 0x12 = 1`, making
/// `TkMenuMessageCb_008e02c0` advance pages automatically with no press).
const ATEL_TYPE_AUTO_ADVANCE: u32 = 0x0400;
/// `g_AtelMsgWindows +0x1d` bits for choice (`0x20`/`0x02`) and number entry (`0x40`).
const ATEL_MODE_CHOICE_OR_NUMBER: u8 = 0x62;
/// `g_AtelMsgWindows +0x1d` bit set by `Native_MsgWait` / `Native_MsgWaitEx`.
const ATEL_MODE_WAITING: u8 = 0x10;
/// Confirm button bit in mapped pad flags.
const PAD_CONFIRM: u32 = 0x20;
/// Size of `TO_MSG_WINDOWS` record read by our checks (`+0x00..+0x120`).
const MSG_WINDOW_RECORD_LEN: usize = 0x120;
/// Maximum `{01}` pages scanned or fast-forwarded per window.
const MAX_PAGES: usize = 32;
/// Maximum bytes scanned per page when estimating total lock ticks.
const MAX_PAGE_BYTES: u32 = 2048;
/// Estimated glyph count for unexpanded group-3 macros when estimating segments.
const ESTIMATED_MACRO_CHARS: u32 = 4;

/// Divisor cutting the game's lock to 1/10 in game ticks.
pub const FAST_LOCK_DIVISOR: u32 = 10;
/// Real-time floor in milliseconds so an instant double press cannot skip two lines.
pub const FLOOR_MS: u64 = 150;
/// Lane B294: the game's updates per second at ×1 (a voiced line's ×1 time on screen is its updates over this).
pub const X1_UPDATES_PER_SECOND: u64 = 30;
/// Lane B307 + B582: the longest ×1 voice time [`voice_x1_ms`] reports (real milliseconds). In B294-B380 it was the
/// voice-end hold's limit; since B582 nothing is held and it is only the report's ceiling.
pub const VOICE_X1_CAP_MS: u64 = 4000;
/// Lane B380: a window takes a voice `SndGetStreamState` reports only if it heard it within this many game ticks of
/// opening (real voiced dialogue opens within ~15 ticks of `Native_VoiceStart_End`); a stale window left open for
/// seconds before an uncaptioned voice clip must not be taken for that voice's line. B582: the rule holds nothing
/// any more. It decides which windows [`voice_x1_ms`] reports, so the self-tests judge only the line the voice
/// belongs to.
pub const MAX_PRE_VOICE_TICKS: u32 = 30;

static START: OnceLock<Instant> = OnceLock::new();
static TRACE: OnceLock<bool> = OnceLock::new();
static FAST_ENABLED: AtomicBool = AtomicBool::new(true);
static TRACE_TAIL: AtomicU32 = AtomicU32::new(0);
static STATE: Mutex<Tracker> = Mutex::new(Tracker::new());

/// Sets fast message skip on (`true`, default) or off (`false`, Classic).
pub fn set_fast_enabled(fast: bool) {
    FAST_ENABLED.store(fast, Ordering::Release);
}

/// Whether fast message skip is currently active.
#[must_use]
pub fn fast_enabled() -> bool {
    FAST_ENABLED.load(Ordering::Acquire)
}

/// Review B294: whether FFXU's cutscene skip (`CutsceneSkip`) drives the scene. Set by C# each frame it changes.
static CUTSCENE_SKIP_ACTIVE: AtomicBool = AtomicBool::new(false);

/// Lane B344: whether FFXU's cutscene skip runs (read by `crate::cutscene_skip`'s pacer every update).
#[must_use]
pub fn cutscene_skip_active() -> bool {
    CUTSCENE_SKIP_ACTIVE.load(Ordering::Acquire)
}

/// Lane B344: whether the per-page lock's hooks act: the Fast setting, or a running cutscene skip (which asks for
/// every line to end as soon as the game allows, in Classic too: there the lock is waived only while it runs).
fn hooks_on() -> bool {
    fast_enabled() || cutscene_skip_active()
}

/// Review B294 + lane B344: tells `msg_skip` that FFXU's cutscene skip runs (`true`) or not (`false`): the per-page
/// lock is waived while it does, and `crate::cutscene_skip`'s pacer presses.
pub fn set_cutscene_skip_active(active: bool) {
    let was = CUTSCENE_SKIP_ACTIVE.swap(active, Ordering::AcqRel);
    if active && !was {
        // lane B344: a new skip's press count and choice flag start now, before the pacer's first update
        crate::cutscene_skip::started();
    } else if !active && was {
        crate::cutscene_skip::stopped();
    }
}

/// Lane B307 + B311: voiced line's ×1 duration in ms (capped at [`VOICE_X1_CAP_MS`]) for window `win`.
/// - `closed == false`: active slot only (`-1` if inactive; never falls back to `last_closed`).
/// - `closed == true`: `last_closed[win]` (outgoing page/line once another replaced `slots[win]`, cleared
///   on room change and save load).
///
/// Returns `-1` if unvoiced (or invalid/inactive window), `0` if voiced and still playing, `> 0` once the
/// voice has ended.
#[must_use]
pub fn voice_x1_ms(win: u32, closed: bool) -> i32 {
    if win >= 8 {
        return -1;
    }
    let t = lock();
    let slot = if closed {
        &t.last_closed[win as usize]
    } else {
        if !t.slots[win as usize].active {
            return -1;
        }
        &t.slots[win as usize]
    };
    if !slot.voice_heard {
        return -1;
    }
    match slot.voice_x1_ms() {
        Some(ms) => i32::try_from(ms).unwrap_or(i32::MAX),
        None => 0,
    }
}

/// Clears per-session window tracking on game stop/restart (keeps setting).
pub fn reset() {
    TRACE_TAIL.store(0, Ordering::Relaxed);
    // review of lane B344: a skip a stopped game ended (C# could not push false) never runs into the next game
    CUTSCENE_SKIP_ACTIVE.store(false, Ordering::Release);
    *lock() = Tracker::new();
}

fn wall_ms() -> u64 {
    let start = START.get_or_init(Instant::now);
    u64::try_from(start.elapsed().as_millis()).unwrap_or(u64::MAX)
}

fn trace_arg_present<I, S>(args: I) -> bool
where
    I: IntoIterator<Item = S>,
    S: AsRef<std::ffi::OsStr>,
{
    args.into_iter().any(|a| a.as_ref() == "--msg-trace")
}

fn trace_enabled() -> bool {
    *TRACE.get_or_init(|| {
        std::env::var_os("FFXU_MSG_TRACE").is_some_and(|v| v == "1")
            || trace_arg_present(std::env::args_os())
    })
}

fn lock() -> std::sync::MutexGuard<'static, Tracker> {
    STATE
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

/// Computes the Fast-mode lock in game ticks from the game's own lock `classic_ticks`:
/// `ceil(classic_ticks / 10)` (`0` stays `0`).
#[must_use]
pub const fn compute_fast_lock_ticks(classic_ticks: u32) -> u32 {
    if classic_ticks == 0 {
        0
    } else {
        classic_ticks.div_ceil(FAST_LOCK_DIVISOR)
    }
}

/// Computes the crawl ticks for one speed segment (without the page's `+ 1`
/// `TOTextScrollStep` completion tick).
#[must_use]
fn segment_crawl_ticks(
    chars: u32,
    pause_ticks: u32,
    scale: f32,
    step_ac: i32,
    per_line: u32,
) -> (u32, bool) {
    if step_ac <= 0 || chars == 0 {
        return (pause_ticks, false);
    }
    #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)]
    let num = (f64::from(scale) * f64::from(step_ac))
        .trunc()
        .clamp(1.0, f64::from(u32::MAX)) as u32;
    let per = per_line.max(1);
    let crawl = chars.saturating_mul(per).div_ceil(num);
    (crawl.saturating_add(pause_ticks), true)
}

/// Computes the game's crawl ticks for a single uniform-speed page matching
/// `TOTextScrollStep` + `TOTextScrollTick` (which checks `pos >= end && b4 == 0`
/// before adding `trunc(scale * step_ac) / per_line` each tick, hence the `+ 1`
/// completion tick whenever the page crawls any characters).
#[must_use]
pub fn page_crawl_ticks(
    chars: u32,
    pause_ticks: u32,
    scale: f32,
    step_ac: i32,
    per_line: u32,
) -> u32 {
    let (ticks, crawled) = segment_crawl_ticks(chars, pause_ticks, scale, step_ac, per_line);
    ticks.saturating_add(u32::from(crawled))
}

/// Pure read-only scan of all `{01}` pages in a message buffer to estimate the
/// game's total crawl lock in game ticks (zero writes to guest memory). Handles
/// mid-page `{09:n}` speed changes by accumulating each speed segment separately.
/// Lane B294: the live hooks lock each page on its own (`estimate_page_lock_ticks`);
/// this whole-message sum is kept for the estimator tests.
#[cfg(test)]
#[allow(clippy::too_many_arguments)]
pub fn estimate_message_lock_ticks(
    read_byte: impl Fn(u32) -> u8,
    start_ptr: u32,
    page1_pos: i32,
    page1_end: i32,
    initial_ac: i32,
    initial_b4: u32,
    scale: f32,
    per_line: u32,
) -> u32 {
    estimate_lock_ticks_for_pages(
        read_byte, start_ptr, page1_pos, page1_end, initial_ac, initial_b4, scale, per_line, MAX_PAGES,
    )
}

/// Lane B294: the game's crawl lock of the page the window shows now (its `+0x94`
/// page), without the pages after it: each page gets its own lock.
#[allow(clippy::too_many_arguments)]
pub fn estimate_page_lock_ticks(
    read_byte: impl Fn(u32) -> u8,
    start_ptr: u32,
    page_pos: i32,
    page_end: i32,
    initial_ac: i32,
    initial_b4: u32,
    scale: f32,
    per_line: u32,
) -> u32 {
    estimate_lock_ticks_for_pages(
        read_byte, start_ptr, page_pos, page_end, initial_ac, initial_b4, scale, per_line, 1,
    )
}

#[allow(clippy::too_many_arguments)]
fn estimate_lock_ticks_for_pages(
    read_byte: impl Fn(u32) -> u8,
    start_ptr: u32,
    page1_pos: i32,
    page1_end: i32,
    initial_ac: i32,
    initial_b4: u32,
    scale: f32,
    per_line: u32,
    pages: usize,
) -> u32 {
    let page1_lead = u32::try_from(page1_pos.max(0)).unwrap_or(0);
    let page1_rem = u32::try_from(page1_end.saturating_sub(page1_pos).max(0)).unwrap_or(0);
    if start_ptr == 0 {
        return page_crawl_ticks(page1_rem, initial_b4, scale, initial_ac, per_line);
    }
    let mut p = start_ptr;
    let mut ac = initial_ac;
    let mut total = 0u32;
    for page_idx in 0..pages.min(MAX_PAGES) {
        let mut scanned = 0u32;
        let mut seg_words = 0u32;
        let mut seg_pause = if page_idx == 0 { initial_b4 } else { 0 };
        let mut page_ticks = 0u32;
        let mut page_crawled = false;
        let mut changed_ac_on_page = false;
        let mut lead_left = if page_idx == 0 { page1_lead } else { 0 };
        let mut term = 0u8;
        while scanned < MAX_PAGE_BYTES {
            let b0 = read_byte(p);
            if b0 <= 2 {
                term = b0;
                break;
            }
            let len = ffx_system::msg::skip_code(|i| read_byte(p.wrapping_add(i)));
            if len == 0 {
                term = 0;
                break;
            }
            if b0 == 0x09 && len >= 2 {
                let arg = read_byte(p.wrapping_add(1));
                if arg >= 0xc0 {
                    seg_pause = seg_pause.saturating_add(u32::from(arg - 0xc0));
                    // `TOCountMessageWords` counts `{09:c0+}` as 1 word.
                    seg_words = seg_words.saturating_add(1);
                } else {
                    let chars = seg_words.saturating_sub(lead_left);
                    lead_left = lead_left.saturating_sub(seg_words);
                    let (t, crawled) = segment_crawl_ticks(chars, seg_pause, scale, ac, per_line);
                    page_ticks = page_ticks.saturating_add(t);
                    page_crawled |= crawled;
                    seg_words = 0;
                    seg_pause = 0;
                    changed_ac_on_page = true;
                    ac = if arg == 0x30 {
                        0
                    } else {
                        i32::from(arg.saturating_sub(0x30))
                    };
                }
            } else {
                let grp = ffx_system::msg::group(u32::from(b0));
                if grp == 4 || b0 == 0x0b {
                    seg_words = seg_words.saturating_add(1);
                } else if grp == 3
                    || (b0 == 0x10
                        && len >= 2
                        && (0x50..0x60).contains(&read_byte(p.wrapping_add(1))))
                {
                    seg_words = seg_words.saturating_add(ESTIMATED_MACRO_CHARS);
                }
            }
            p = p.wrapping_add(len);
            scanned = scanned.saturating_add(len);
        }
        if page_idx == 0 && !changed_ac_on_page {
            // Exact word count already computed by `TkMenuMessageLayout`/`Layout2`.
            let (t, crawled) = segment_crawl_ticks(page1_rem, seg_pause, scale, ac, per_line);
            page_ticks = page_ticks.saturating_add(t);
            page_crawled |= crawled;
        } else {
            let chars = seg_words.saturating_sub(lead_left);
            let (t, crawled) = segment_crawl_ticks(chars, seg_pause, scale, ac, per_line);
            page_ticks = page_ticks.saturating_add(t);
            page_crawled |= crawled;
        }
        total = total.saturating_add(page_ticks.saturating_add(u32::from(page_crawled)));
        if term == 0 {
            break;
        }
        p = p.wrapping_add(1);
    }
    total
}

/// All inputs that determine whether an open message window is an eligible
/// unvoiced field dialogue line.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Eligibility {
    pub fast_mode: bool,
    pub in_battle: bool,
    pub menu_active: bool,
    pub voice_active: bool,
    pub movie_subtitle: bool,
    pub dummy_controller: bool,
    pub bank: u8,
    pub atel_state: u16,
    pub atel_flags: u16,
    pub atel_type: u32,
    pub atel_mode: u8,
    pub msg_in_use: u16,
    pub msg_auto_12: u16,
    pub msg_sel_1e: u16,
    pub msg_sel_1c: u16,
    pub pad_fn_is_normal: bool,
    /// Lane B380: true for corner-anchored borderless HUD/help/map labels (`TO_WINDOWS +4` kind 1 or 2,
    /// `TO_MSG_WINDOWS +0x18` anchor != 4), matching `MessageView.IsBorderlessLabel`.
    pub borderless_label: bool,
    pub classic_ticks: u32,
}

/// Shared scope predicate for eligible field dialogue windows (lane B307), used by the unvoiced
/// per-page lock (`is_eligible`, `on_control_message_window`). Excludes battle (`BTL_STATUS`),
/// menus and tutorials (`MENU_MAIN_MASK` /
/// `TkMenuCtrlTuto`, `MENU_DUMMY_CONTROLER_FLAG`, non-zero `ATEL_BANK`), movie subtitles
/// (`MESSAGE_WINDOW_MODE`), corner-anchored borderless HUD labels (lane B380: `borderless_label`,
/// e.g. airship NavMap Help bar and route-map place names), choice/number windows (`atel_flags`,
/// `atel_mode`, `msg_sel_1c`/`1e`, non-normal pad handler), and closed/closing windows.
#[must_use]
pub const fn is_dialogue_window(e: Eligibility) -> bool {
    !e.in_battle
        && !e.menu_active
        && !e.movie_subtitle
        && !e.dummy_controller
        && !e.borderless_label
        && e.bank == 0
        && (e.atel_state == 1 || e.atel_state == 2)
        && (e.atel_flags >> 8) == 0
        && (e.atel_flags & 0x0f) == 0
        && (e.atel_mode & ATEL_MODE_CHOICE_OR_NUMBER) == 0
        && e.msg_in_use == 1
        && e.msg_sel_1e == 0
        && e.msg_sel_1c == 0
        && e.pad_fn_is_normal
}

/// Returns `true` only for unvoiced field dialogue lines whose crawl lock may
/// be shortened. Excludes Classic mode, battle messages (`0x7043`/`0x70a9` and
/// `TODrawAMES*`), menus/tutorials (`TkMenuCtrlTuto`), movie subtitles, dummy
/// controller demos, auto-advance windows (`0x0400` / `+0x12`), voiced lines,
/// timed auto-close captions (`0x2002`), choice windows, number entry, and
/// instant `{09:30}` popups (`classic_ticks == 0`).
#[must_use]
pub const fn is_eligible(e: Eligibility) -> bool {
    is_dialogue_window(e)
        && e.fast_mode
        && !e.voice_active
        && (e.atel_type & ATEL_TYPE_UNVOICED_DIALOGUE) != 0
        && (e.atel_type & ATEL_TYPE_AUTO_ADVANCE) == 0
        && e.msg_auto_12 == 0
        && e.classic_ticks > 0
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum PressOutcome {
    /// Window is ineligible (or Classic/voiced/etc.): leave completely untouched.
    Ignore,
    /// Confirm arrived inside the page's 1/10 tick lock or 150 ms real-time
    /// floor, or on a page with another after it that is still crawling:
    /// finish the text crawl on the current page and do not close or turn it.
    FinishCrawlAndHold,
    /// Lane B294: unlocked on a finished page with another after it: the
    /// game's own pad handler turns exactly one page; no writes.
    GameTurnsPage,
    /// Unlocked on the last page while the game is still crawling it or
    /// waiting on `Native_MsgIsReady`: finish it (`st2e = 3`) and let this
    /// Confirm press close the window cleanly.
    FastForwardAndDismiss,
    /// Unlocked, and the game already reached `st2e = 3` inside `Native_MsgWait`:
    /// the game's own path closes it with no writes needed.
    NaturalDismiss,
}

#[derive(Debug, Clone, Copy, Default)]
pub struct Slot {
    pub active: bool,
    pub eligible: bool,
    pub saw_voice: bool,
    pub crawl_finished: bool,
    /// Actual `TOControlMessageWindow` ticks elapsed since this window opened
    /// (freezes across pauses and scales accurately with `EXEC_FRAMES`).
    pub ticks_open: u32,
    pub opened_ms: u64,
    pub text_ptr: u32,
    pub classic_ticks: u32,
    pub fast_ticks: u32,
    /// Lane B294: the page the lock belongs to (`+0x94`, its first byte); a
    /// new value is a new page with its own lock.
    pub page_ptr: u32,
    /// Lane B294: `SndGetStreamState` said the line's voice plays.
    pub voice_heard: bool,
    /// Lane B307: `ticks_open` when `SndGetStreamState` first returned 0 after `voice_heard` (0 while playing).
    pub voice_end_ticks: u32,
}

impl Slot {
    #[must_use]
    pub const fn unlocked(&self, now_ms: u64) -> bool {
        let ms = now_ms.saturating_sub(self.opened_ms);
        self.ticks_open >= self.fast_ticks && ms >= FLOOR_MS
    }

    /// Lane B344: [`Slot::unlocked`], or always while FFXU's cutscene skip runs (`skip`): the skip asks for every
    /// line to end as soon as the game allows, so neither the 1/10 lock nor the 150 ms floor holds it. A page with
    /// another after it still turns one page per press ([`Slot::decide_press_in`]).
    #[must_use]
    pub const fn unlocked_in(&self, now_ms: u64, skip: bool) -> bool {
        skip || self.unlocked(now_ms)
    }

    /// What a Confirm press does to this window: `st2c` is the page's crawl
    /// state (`+0x2c`, 2 once the page is shown in full), `st2e` the text's
    /// (`+0x2e`, 3 once the last page is shown), `end_b` the byte the page ends
    /// at (`[+0x98]`, not 0 while another page follows).
    #[cfg(test)]
    #[must_use]
    pub const fn decide_press(
        &self,
        now_ms: u64,
        st2c: u16,
        st2e: u16,
        end_b: u8,
        atel_mode: u8,
    ) -> PressOutcome {
        self.decide_press_in(now_ms, st2c, st2e, end_b, atel_mode, false)
    }

    /// [`Slot::decide_press`] with lane B344's `skip`: while FFXU's cutscene skip runs the lock is waived
    /// ([`Slot::unlocked_in`]).
    #[must_use]
    pub const fn decide_press_in(
        &self,
        now_ms: u64,
        st2c: u16,
        st2e: u16,
        end_b: u8,
        atel_mode: u8,
        skip: bool,
    ) -> PressOutcome {
        if !self.active || !self.eligible || self.saw_voice {
            return PressOutcome::Ignore;
        }
        if !self.unlocked_in(now_ms, skip) {
            return PressOutcome::FinishCrawlAndHold;
        }
        if end_b != 0 {
            // Lane B294: never skip a page the player has not seen.
            return if st2c == 2 {
                PressOutcome::GameTurnsPage
            } else {
                PressOutcome::FinishCrawlAndHold
            };
        }
        if st2e == 3 && (atel_mode & ATEL_MODE_WAITING) != 0 {
            return PressOutcome::NaturalDismiss;
        }
        PressOutcome::FastForwardAndDismiss
    }

    /// Lane B294: the window shows a new page (`+0x94` moved to `page_ptr`):
    /// its own lock of `fast_ticks` ticks and 150 ms floor start now.
    pub const fn start_page(&mut self, page_ptr: u32, now_ms: u64, classic_ticks: u32) {
        self.page_ptr = page_ptr;
        self.ticks_open = 0;
        self.opened_ms = now_ms;
        self.crawl_finished = false;
        self.classic_ticks = classic_ticks;
        self.fast_ticks = compute_fast_lock_ticks(classic_ticks);
        self.voice_heard = false;
        self.voice_end_ticks = 0;
    }

    /// Lane B307: records the first update the line's voice reads as ended (at any speed).
    pub const fn note_voice_end(&mut self) {
        if self.active && self.voice_heard && self.voice_end_ticks == 0 {
            self.voice_end_ticks = if self.ticks_open == 0 { 1 } else { self.ticks_open };
        }
    }

    /// Lane B307: the line's ×1 voice duration in milliseconds (capped at [`VOICE_X1_CAP_MS`]), or `None` if no
    /// voice end has been observed for this slot.
    #[must_use]
    pub fn voice_x1_ms(&self) -> Option<u32> {
        if !self.voice_heard || self.voice_end_ticks == 0 {
            return None;
        }
        let x1_ms =
            (u64::from(self.voice_end_ticks) * 1000 / X1_UPDATES_PER_SECOND).clamp(1, VOICE_X1_CAP_MS);
        Some(u32::try_from(x1_ms).unwrap_or(u32::MAX))
    }
}

#[derive(Debug, Clone, Copy)]
struct ForceBusy {
    pass_id: u32,
    win: u32,
    text_ptr: u32,
}

#[derive(Debug)]
struct Tracker {
    slots: [Slot; 8],
    /// Lane B307: snapshot of the last closed or page-turned slot per window so `voice_x1_ms`
    /// remains readable after the window closes or turns a page.
    last_closed: [Slot; 8],
    /// Monotonic counter incremented per `Atel_RunCtrlWorkers` input pass so
    /// per-pass flags never collide across pauses or multi-step frames.
    pass_id: u32,
    /// One-shot override for `Atel_WindowsBusy` (consumed on first call so
    /// `Atel_RunCtrlWorkers`'s rerun loop cannot re-arm `ctrl_b0 |= 4`).
    force_busy: Option<ForceBusy>,
    /// Whether `Atel_WindowsBusy` should return 2 for the current input pass
    /// (only set when an eligible window held AND no window is dismissing).
    block_busy_pass: Option<u32>,
    /// Per-window bitmask of slots whose `TOGetControlPadStatus` should drop
    /// pad input on the current tick (cleared at the end of `TOControlMessageWindow`).
    block_pad_mask: u8,
}

impl Tracker {
    const fn empty_slot() -> Slot {
        Slot {
            active: false,
            eligible: false,
            saw_voice: false,
            crawl_finished: false,
            ticks_open: 0,
            opened_ms: 0,
            text_ptr: 0,
            classic_ticks: 0,
            fast_ticks: 0,
            page_ptr: 0,
            voice_heard: false,
            voice_end_ticks: 0,
        }
    }

    const fn new() -> Self {
        Self {
            slots: [Self::empty_slot(); 8],
            last_closed: [Self::empty_slot(); 8],
            pass_id: 0,
            force_busy: None,
            block_busy_pass: None,
            block_pad_mask: 0,
        }
    }

    fn mark_all_voiced(&mut self) {
        for s in &mut self.slots {
            if s.active {
                s.saw_voice = true;
                s.eligible = false;
            }
        }
    }

    /// Lane B311 + review: forgets every window of the room being left (a room change or a load).
    /// `TkInitScene` closes all message windows itself (`TOAllCloseMessageWindow`), but a slot only
    /// moves to `last_closed` on the next `TOControlMessageWindow` tick, which would carry the old
    /// room's line past this clear; so the active slots go too. Dropping a slot leaves a window still open to the
    /// game's own timing: nothing is finished, turned or closed for it, and nothing is held.
    fn clear_room(&mut self) {
        self.slots = [Self::empty_slot(); 8];
        self.last_closed = [Self::empty_slot(); 8];
    }
}

pub fn register(table: &mut Table) {
    let _ = START.get_or_init(Instant::now);
    for (at, hook) in [
        (TO_OPEN_WINDOW_AND_MESSAGE, Link::Rust(on_open_window_and_message)),
        (TO_CONTROL_MESSAGE_WINDOW, Link::Rust(on_control_message_window)),
        (ATEL_RUN_CTRL_WORKERS, Link::Rust(on_run_ctrl_workers)),
        (ATEL_WINDOWS_BUSY, Link::Rust(on_atel_windows_busy)),
        (TO_GET_MESSAGE_STATUS, Link::Rust(on_get_message_status)),
        (
            TO_IS_MESSAGE_STATUS3_PRESSED,
            Link::Rust(on_is_message_status3_pressed),
        ),
        (TO_GET_CONTROL_PAD_STATUS, Link::Rust(on_get_control_pad_status)),
        (SND_GET_STREAM_STATE, Link::Rust(on_snd_get_stream_state)),
        (TK_INIT_SCENE, Link::Rust(on_init_scene)),
        (TK_MENU_JUMP_TO_LOADED_SCENE, Link::Rust(on_jump_to_loaded_scene)),
    ] {
        assert!(table.chain(at, hook), "missing msg_skip port {at:#x}");
    }
    if trace_enabled() {
        for (at, hook) in [
            (TO_FUNC_PAD_MESSAGE_NORMAL, Link::Rust(on_func_pad_message_normal)),
            (MSG_CLOSE_WINDOW, Link::Rust(on_msg_close_window)),
            (TK_MENU_MESSAGE_LAYOUT, Link::Rust(on_layout)),
            (TK_MENU_MESSAGE_LAYOUT2, Link::Rust(on_layout2)),
        ] {
            assert!(table.chain(at, hook), "missing msg_skip trace port {at:#x}");
        }
    }
}

fn tick_and_update(e: &Exec) -> (u32, u32) {
    (crate::media::updates(), e.shared().clock.frame())
}

fn read_mapped_u8(e: &Exec, addr: u32) -> u8 {
    if addr != 0 && e.shared().arena().is_mapped(addr, 1) {
        e.mem().read::<u8>(addr)
    } else {
        0
    }
}

fn is_voice_active(mem: &impl Mem) -> bool {
    if mem.read::<u32>(VOICE_STANDBY_FLAG) != 0
        || mem.read::<u32>(VOICE_START_FLAG) != 0
        || mem.read::<u32>(VOICE_PLAYING_FLAG) != 0
        || mem.read::<u32>(SOUND_WAIT_FLAG) != 0
    {
        return true;
    }
    for i in 0..4u32 {
        if mem.read::<u32>(SND_VOICE_FLAGS + i * 4) != 0 {
            return true;
        }
    }
    false
}

fn read_eligibility_from(
    mem: &impl Mem,
    arena: &Arena,
    win: u32,
    classic_ticks: u32,
    fast_mode: bool,
    voice_active: bool,
) -> Eligibility {
    let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
    let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + win.min(7)) * ATEL_MSG_STRIDE;
    let atel_state = mem.read::<u16>(aw + 0x14);
    let atel_flags = mem.read::<u16>(aw + 0x16);
    let atel_type = mem.read::<u32>(aw + 0x18);
    let atel_mode = mem.read::<u8>(aw + 0x1d);
    let mw: u32 = mem.read(TO_MSG_WINDOWS + win.min(7) * 4);
    let (msg_in_use, msg_auto_12, msg_anchor, msg_sel_1c, msg_sel_1e, pad_fn) =
        if mw != 0 && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN) {
            (
                mem.read::<u16>(mw),
                mem.read::<u16>(mw + 0x12),
                mem.read::<u16>(mw + 0x18),
                mem.read::<u16>(mw + 0x1c),
                mem.read::<u16>(mw + 0x1e),
                mem.read::<u32>(mw + 0xfc),
            )
        } else {
            (0, 0, 4, 0, 0, 0)
        };
    let to_w: u32 = mem.read(TO_WINDOWS + win.min(7) * 4);
    let win_kind = if to_w != 0 && arena.is_mapped(to_w, 6) && mem.read::<u16>(to_w) != 0 {
        mem.read::<i16>(to_w + 4)
    } else {
        0
    };
    let borderless_label = (win_kind == 1 || win_kind == 2) && msg_anchor != 4;
    Eligibility {
        fast_mode,
        in_battle: mem.read::<u8>(BTL_STATUS) != 0,
        menu_active: mem.read::<u32>(MENU_MAIN_MASK) != 0,
        voice_active,
        movie_subtitle: mem.read::<u32>(MESSAGE_WINDOW_MODE) == 1,
        dummy_controller: mem.read::<u8>(MENU_DUMMY_CONTROLER_FLAG) != 0,
        bank,
        atel_state,
        atel_flags,
        atel_type,
        atel_mode,
        msg_in_use,
        msg_auto_12,
        msg_sel_1e,
        msg_sel_1c,
        pad_fn_is_normal: pad_fn == mem.rebase(TO_FUNC_PAD_MESSAGE_NORMAL),
        borderless_label,
        classic_ticks,
    }
}

fn read_eligibility(e: &Exec, win: u32, classic_ticks: u32, fast_mode: bool) -> Eligibility {
    let mem = e.mem();
    let voice_active = is_voice_active(&mem);
    read_eligibility_from(&mem, e.shared().arena(), win, classic_ticks, fast_mode, voice_active)
}

fn any_window_open(e: &Exec) -> bool {
    let mem = e.mem();
    let arena = e.shared().arena();
    let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
    for i in 0..8u32 {
        let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + i) * ATEL_MSG_STRIDE;
        if mem.read::<u16>(aw + 0x14) != 0 {
            return true;
        }
        let mw: u32 = mem.read(TO_MSG_WINDOWS + i * 4);
        if mw != 0 && arena.is_mapped(mw, 2) && mem.read::<u16>(mw) != 0 {
            return true;
        }
    }
    false
}

fn on_init_scene(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        lock().clear_room();
    }
    next.call(e, args)
}

fn on_jump_to_loaded_scene(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        lock().clear_room();
    }
    next.call(e, args)
}

fn on_snd_get_stream_state(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !e.is_main() {
        return ret;
    }
    if ret.eax != 0 {
        let mut t = lock();
        t.mark_all_voiced();
        for s in &mut t.slots {
            if s.active && (s.voice_heard || s.ticks_open <= MAX_PRE_VOICE_TICKS) {
                s.voice_heard = true;
            }
        }
        return ret;
    }
    // Lane B307: record when a voiced window's voice ends (at any speed), for `voice_x1_ms`.
    // Lane B582: the voice's end is never held. B294 held it above ×1 until the line had been up as long as at ×1
    // (up to 4 s): the voice plays sped up (B24), so the scene's script, which waits on this same state
    // (`Native_SoundWait_Poll`, `Native_VoiceIsPlaying`), sat through silence after every voiced line until the hold
    // ran out or Confirm released it (the owner, 2026-12-20, bsvr01 at ×2: "should not cause the scene to hang or
    // take longer"). Now a voiced line ends when its sped-up voice does: the game's own updates, at every speed.
    let mut t = lock();
    for s in &mut t.slots {
        if s.active && s.voice_heard {
            s.note_voice_end();
        }
    }
    drop(t);
    ret
}

/// Lane B294: the game's crawl lock (in game ticks) of the page message record `mw` shows now:
/// read-only, from its `+0x94` page, position, end, speed and pause.
fn page_lock_ticks(e: &Exec, mw: u32) -> u32 {
    let mem = e.mem();
    let arena = e.shared().arena();
    let start_ptr = mem.read::<u32>(mw + 0x94);
    let page_pos = mem.read::<i32>(mw + 0xa0);
    let page_end = mem.read::<i32>(mw + 0xa8);
    let ac = mem.read::<i32>(mw + 0xac);
    let b4 = mem.read::<u32>(mw + 0xb4);
    let english = usize::from(ffx_battle::getmem::bridge::ms_get_save_config_english() != 0);
    let scale = mem.read::<f32>(SCALE_PAIR + u32::try_from(english * 4).unwrap_or(0));
    let per_line = if ffx_system::config::bridge::video_mode(&mem) == 0 {
        30
    } else {
        25
    };
    estimate_page_lock_ticks(
        |addr| {
            if addr != 0 && arena.is_mapped(addr, 1) {
                mem.read::<u8>(addr)
            } else {
                0
            }
        },
        start_ptr,
        page_pos,
        page_end,
        ac,
        b4,
        scale,
        per_line,
    )
}

fn on_open_window_and_message(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let win = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if !e.is_main() || win >= 8 {
        return ret;
    }
    let (tick, upd) = tick_and_update(e);
    let now_ms = wall_ms();
    // Pre-check structural eligibility before scanning guest text so Classic/battle/
    // menu/voiced/caption windows never touch guest text bytes.
    let pre = read_eligibility(e, win, 1, true);
    let mem = e.mem();
    let arena = e.shared().arena();
    let aw = ATEL_MSG_WINDOWS + (u32::from(pre.bank) * 8 + win) * ATEL_MSG_STRIDE;
    let text_ptr = mem.read::<u32>(aw + 8);
    let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
    let (classic_ticks, page_ptr) =
        if is_eligible(pre) && mw != 0 && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN) {
            (page_lock_ticks(e, mw), mem.read::<u32>(mw + 0x94))
        } else {
            (0, 0)
        };
    let fast_ticks = compute_fast_lock_ticks(classic_ticks);
    let eligible = is_eligible(Eligibility {
        classic_ticks,
        ..pre
    });
    let slot = Slot {
        active: true,
        eligible,
        saw_voice: pre.voice_active,
        crawl_finished: false,
        ticks_open: 0,
        opened_ms: now_ms,
        text_ptr,
        classic_ticks,
        fast_ticks,
        page_ptr,
        ..Slot::default()
    };
    {
        let mut t = lock();
        if t.slots[win as usize].active {
            t.last_closed[win as usize] = t.slots[win as usize];
        }
        t.slots[win as usize] = slot;
    }

    if trace_enabled() {
        let map = mem.read::<u32>(CURRENT_MAP_NO);
        eprintln!(
            "ffxu msg-trace: OPEN tick={tick} upd={upd} ms={now_ms} map={map} w={win} bank={} atel_flags={:#x} atel_type={:#x} atel_mode={:#x} classic_ticks={classic_ticks} fast_ticks={fast_ticks} eligible={eligible} fast_mode={}",
            pre.bank,
            pre.atel_flags,
            pre.atel_type,
            pre.atel_mode,
            fast_enabled()
        );
    }
    ret
}

fn is_window_status_held(win: u32) -> bool {
    if win >= 8 {
        return false;
    }
    let now_ms = wall_ms();
    let slot = lock().slots[win as usize];
    slot.active && slot.eligible && !slot.saw_voice && slot.crawl_finished && !slot.unlocked_in(now_ms, cutscene_skip_active())
}

fn on_get_message_status(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let mut ret = next.call(e, args);
    if !e.is_main() || !hooks_on() {
        return ret;
    }
    let win = args.arg(Conv::Cdecl, 0);
    if ret.eax >= 3 && is_window_status_held(win) {
        // Confirm finished the crawl while still inside the lock: keep Native_MsgIsReady
        // gated until both the 1/10 tick lock and 150 ms real-time floor expire.
        ret.eax = 2;
    }
    ret
}

fn on_is_message_status3_pressed(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let mut ret = next.call(e, args);
    if !e.is_main() || !hooks_on() || ret.eax == 0 {
        return ret;
    }
    let win = args.arg(Conv::Cdecl, 0);
    if is_window_status_held(win) {
        // `TOIsMessageStatus3Pressed` (`0x008b8530`, ffx-system/src/window.rs:267) calls
        // `message_status` directly in Rust, bypassing `TOGetMessageStatus` (`0x008b7ca0`).
        // Keep its answer consistent with the held status `2` (lane B255).
        if trace_enabled() {
            eprintln!(
                "ffxu msg-trace: STATUS3_HELD w={win} game={} ms={}",
                ret.eax,
                wall_ms()
            );
        }
        ret.eax = 0;
    }
    ret
}

fn on_atel_windows_busy(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let mut ret = next.call(e, args);
    if !e.is_main() || !hooks_on() {
        return ret;
    }
    let (block, force) = {
        let mut t = lock();
        let pass = t.pass_id;
        let block = t.block_busy_pass == Some(pass);
        let force = if !block && ret.eax == 0 && t.force_busy.is_some_and(|f| f.pass_id == pass) {
            // Consume on first use so `Atel_RunCtrlWorkers`'s rerun loop never re-arms `ctrl_b0 |= 4`.
            t.force_busy.take()
        } else {
            None
        };
        (block, force)
    };
    if block {
        // Return 2 (busy-other) so ctrl_pass_input neither sets ctrl_b0 |= 4
        // nor triggers a field talk while the confirm press is held by the lock.
        ret.eax = 2;
    } else if let Some(fb) = force {
        let mem = e.mem();
        let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
        let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + fb.win.min(7)) * ATEL_MSG_STRIDE;
        if bank == 0 && mem.read::<u16>(aw + 0x14) == 2 && mem.read::<u32>(aw + 8) == fb.text_ptr {
            // Return 1 so ctrl_pass_input sets ctrl_b0 |= 4 for the single-page line
            // (`atel_flags == 0`, `atel_mode == 0`) that we just fast-forwarded to ready.
            ret.eax = 1;
        }
    }
    ret
}

fn on_get_control_pad_status(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let win = args.arg(Conv::Cdecl, 0);
    if e.is_main() && hooks_on() && win < 8 {
        let bit = 1u8 << win;
        if (lock().block_pad_mask & bit) != 0 {
            return Ret::eax(win);
        }
    }
    if e.is_main() && trace_enabled() && win < 8 {
        let mem = e.mem();
        let arena = e.shared().arena();
        let trig = mem.read::<u16>(TO_PAD_TRIG);
        if trig & 0x20 != 0 {
            let (tick, upd) = tick_and_update(e);
            let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
            let valid = mw != 0 && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN);
            let st2c = if valid { mem.read::<u16>(mw + 0x2c) } else { 0 };
            let st2e = if valid { mem.read::<u16>(mw + 0x2e) } else { 0 };
            let f_fc = if valid { mem.read::<u32>(mw + 0xfc) } else { 0 };
            let pos = if valid { mem.read::<i32>(mw + 0xa0) } else { 0 };
            let end = if valid { mem.read::<i32>(mw + 0xa8) } else { 0 };
            let action = if st2c != 2 { "DROP(2c!=2)" } else { "PASS" };
            eprintln!(
                "ffxu msg-trace: PAD_CTRL {action} tick={tick} upd={upd} ms={} w={win} trig={trig:#x} st2c={st2c} st2e={st2e} pos={pos}/{end} fn_fc={f_fc:#x}",
                wall_ms()
            );
        }
    }
    next.call(e, args)
}

fn handle_confirm_press_before_ctrl_workers(e: &mut Exec, pass_id: u32, tick: u32, upd: u32) {
    if !hooks_on() {
        return;
    }
    // Fast path: with no pad press (including 100% of the 3-save sweep), do nothing.
    let (raw_pad, input_blocked, candidate_exists) = {
        let mem = e.mem();
        let raw_pad = mem.read::<u16>(ATEL_PAD_PRESSED);
        let blocked = mem.read::<i32>(SCRIPT_CONTEXT + 8) >= 2;
        let has_cand = raw_pad != 0
            && !blocked
            && lock()
                .slots
                .iter()
                .any(|s| s.active && s.eligible && !s.saw_voice);
        (raw_pad, blocked, has_cand)
    };
    if !candidate_exists || input_blocked {
        return;
    }
    let mapped = e
        .call_cdecl(PAD_MAP_BUTTONS, &[0, 0, u32::from(raw_pad)])
        .unwrap_or(0)
        & 0xffff;
    if mapped & PAD_CONFIRM == 0 {
        return;
    }
    let now_ms = wall_ms();
    let skip = cutscene_skip_active();
    let slots_snapshot = lock().slots;
    let mut any_held = false;
    let mut any_dismissing = false;
    let mut held_pad_mask = 0u8;
    let mut force_busy_candidate: Option<ForceBusy> = None;

    for (idx, mut slot) in slots_snapshot.into_iter().enumerate() {
        if !slot.active || !slot.eligible || slot.saw_voice {
            continue;
        }
        let win = u32::try_from(idx).unwrap_or(0);
        // Re-verify live eligibility from guest memory before touching anything.
        let elig = read_eligibility(e, win, slot.classic_ticks, true);
        if elig.voice_active {
            lock().mark_all_voiced();
            return;
        }
        let (text_ptr, mw, st2c, st2e, end_b) = {
            let mem = e.mem();
            let arena = e.shared().arena();
            let aw = ATEL_MSG_WINDOWS + (u32::from(elig.bank) * 8 + win) * ATEL_MSG_STRIDE;
            let text_ptr = mem.read::<u32>(aw + 8);
            let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
            let valid = mw != 0 && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN);
            let st2c = if valid { mem.read::<u16>(mw + 0x2c) } else { 0 };
            let st2e = if valid { mem.read::<u16>(mw + 0x2e) } else { 0 };
            let end_ptr = if valid { mem.read::<u32>(mw + 0x98) } else { 0 };
            let end_b = if end_ptr != 0 && arena.is_mapped(end_ptr, 1) {
                mem.read::<u8>(end_ptr)
            } else {
                0
            };
            (text_ptr, if valid { mw } else { 0 }, st2c, st2e, end_b)
        };
        // Only act once the window is fully open (`a14 == 2`) and matches the tracked text.
        if !is_eligible(elig) || elig.atel_state != 2 || text_ptr != slot.text_ptr || mw == 0 {
            continue;
        }
        match slot.decide_press_in(now_ms, st2c, st2e, end_b, elig.atel_mode, skip) {
            PressOutcome::Ignore => {}
            PressOutcome::GameTurnsPage => {
                // Lane B294: the game's own pad handler turns one page this tick; the new page
                // gets its own lock in `on_control_message_window`.
                if trace_enabled() {
                    eprintln!(
                        "ffxu msg-trace: PAGE_TURN tick={tick} upd={upd} ms={now_ms} w={win} elapsed_ticks={}/{} elapsed_ms={}",
                        slot.ticks_open,
                        slot.fast_ticks,
                        now_ms.saturating_sub(slot.opened_ms)
                    );
                }
            }
            PressOutcome::NaturalDismiss => {
                any_dismissing = true;
            }
            PressOutcome::FinishCrawlAndHold => {
                // Press inside the lock: finish the current page's text crawl visually/internally
                // without closing the window, and hold close until the lock expires.
                {
                    let mut mem = e.mem();
                    let st2c = mem.read::<u16>(mw + 0x2c);
                    if st2c == 1 && !slot.crawl_finished {
                        let end = mem.read::<i32>(mw + 0xa8);
                        mem.write(mw + 0xa0, end);
                        mem.write(mw + 0xb0, 0u32);
                        mem.write(mw + 0xb4, 0u32);
                        slot.crawl_finished = true;
                    }
                }
                lock().slots[idx].crawl_finished = slot.crawl_finished;
                any_held = true;
                held_pad_mask |= 1u8 << win;
                if trace_enabled() {
                    eprintln!(
                        "ffxu msg-trace: HOLD_LOCK tick={tick} upd={upd} ms={now_ms} w={win} elapsed_ticks={}/{} elapsed_ms={}/{FLOOR_MS} crawl_finished={}",
                        slot.ticks_open,
                        slot.fast_ticks,
                        now_ms.saturating_sub(slot.opened_ms),
                        slot.crawl_finished
                    );
                }
            }
            PressOutcome::FastForwardAndDismiss => {
                // Lane B294: only the last page gets here (`decide_press` never skips a page
                // with another after it); finish its crawl and let this press close it.
                // Check final terminator before promoting `+0x2e` to `3` ("text shown").
                let reached_last_page = {
                    let mem = e.mem();
                    let arena = e.shared().arena();
                    let ep = mem.read::<u32>(mw + 0x98);
                    ep == 0 || !arena.is_mapped(ep, 1) || mem.read::<u8>(ep) == 0
                };
                {
                    let mut mem = e.mem();
                    let end = mem.read::<i32>(mw + 0xa8);
                    let done = mem.rebase(TEXT_SCROLL_DONE);
                    mem.write(mw + 0xa0, end);
                    mem.write(mw + 0xb0, 0u32);
                    mem.write(mw + 0xb4, 0u32);
                    mem.write(mw + 0x2c, 0x0002_0002u32);
                    if reached_last_page {
                        mem.write(mw + 0x2e, 3u16);
                    }
                    mem.write(mw + 0x114, done);
                }
                if reached_last_page {
                    any_dismissing = true;
                    if elig.atel_flags == 0
                        && (elig.atel_mode & ATEL_MODE_WAITING) == 0
                        && force_busy_candidate.is_none()
                    {
                        force_busy_candidate = Some(ForceBusy {
                            pass_id,
                            win,
                            text_ptr,
                        });
                    }
                }
                if trace_enabled() {
                    eprintln!(
                        "ffxu msg-trace: FAST_DISMISS tick={tick} upd={upd} ms={now_ms} w={win} elapsed_ticks={}/{} (classic={}) elapsed_ms={}/{FLOOR_MS} final={reached_last_page}",
                        slot.ticks_open,
                        slot.fast_ticks,
                        slot.classic_ticks,
                        now_ms.saturating_sub(slot.opened_ms)
                    );
                }
            }
        }
    }

    if held_pad_mask != 0 || any_held || force_busy_candidate.is_some() {
        let mut t = lock();
        t.block_pad_mask |= held_pad_mask;
        // Only block Atel_WindowsBusy when at least one window held AND no window is dismissing.
        if any_held && !any_dismissing {
            t.block_busy_pass = Some(pass_id);
        } else if let Some(fb) = force_busy_candidate {
            t.force_busy = Some(fb);
        }
    }
}

fn on_run_ctrl_workers(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let input = args.arg(Conv::Cdecl, 1);
    let event = args.arg(Conv::Cdecl, 0);
    let (pass_id, tick, upd) = if e.is_main() && input != 0 {
        let pass_id = {
            let mut t = lock();
            t.pass_id = t.pass_id.wrapping_add(1);
            t.pass_id
        };
        let (tick, upd) = tick_and_update(e);
        handle_confirm_press_before_ctrl_workers(e, pass_id, tick, upd);
        (pass_id, tick, upd)
    } else {
        (0, 0, 0)
    };
    let trace = e.is_main() && trace_enabled() && input != 0 && any_window_open(e);
    let (pad_before, b0_before) = if trace {
        let mem = e.mem();
        (mem.read::<u16>(ATEL_PAD_PRESSED), mem.read::<u8>(event))
    } else {
        (0, 0)
    };
    let ret = next.call(e, args);
    if e.is_main() && input != 0 {
        let mut t = lock();
        if t.force_busy.is_some_and(|f| f.pass_id == pass_id) {
            t.force_busy = None;
        }
        if t.block_busy_pass == Some(pass_id) {
            t.block_busy_pass = None;
        }
    }
    if trace {
        let mem = e.mem();
        let b0_after = mem.read::<u8>(event);
        if pad_before != 0 || (b0_before & 4) != 0 || (b0_after & 4) != 0 {
            eprintln!(
                "ffxu msg-trace: CTRL_WORKERS tick={tick} upd={upd} ms={} pad_atel={pad_before:#x} ctrl_b0={b0_before:#x}->{b0_after:#x}",
                wall_ms()
            );
        }
    }
    ret
}

/// Lane B294: starts the lock of the page each window in `mask` now shows (read-only on guest memory).
fn restart_page_locks(e: &Exec, mask: u8, tick: u32, upd: u32) {
    let now_ms = wall_ms();
    for i in 0..8u32 {
        if mask & (1u8 << i) == 0 {
            continue;
        }
        let mw: u32 = e.mem().read(TO_MSG_WINDOWS + i * 4);
        let page = e.mem().read::<u32>(mw + 0x94);
        let classic_ticks = page_lock_ticks(e, mw);
        let mut t = lock();
        t.last_closed[i as usize] = t.slots[i as usize];
        let slot = &mut t.slots[i as usize];
        slot.start_page(page, now_ms, classic_ticks);
        let fast_ticks = slot.fast_ticks;
        drop(t);
        if trace_enabled() {
            eprintln!(
                "ffxu msg-trace: PAGE tick={tick} upd={upd} ms={now_ms} w={i} page={page:#x} classic_ticks={classic_ticks} fast_ticks={fast_ticks}"
            );
        }
    }
}

fn on_control_message_window(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !e.is_main() {
        return ret;
    }
    let (tick, upd) = tick_and_update(e);
    let mut new_pages = 0u8;
    // Keep per-window tracking synchronized (read-only on guest memory).
    {
        let mem = e.mem();
        let arena = e.shared().arena();
        let voice = is_voice_active(&mem);
        let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
        let mut t = lock();
        t.block_pad_mask = 0;
        if voice {
            t.mark_all_voiced();
        }
        for i in 0..8usize {
            if !t.slots[i].active {
                continue;
            }
            let win = u32::try_from(i).unwrap_or(0);
            let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + win) * ATEL_MSG_STRIDE;
            let atel_st = mem.read::<u16>(aw + 0x14);
            let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
            let msg_use = if mw != 0 && arena.is_mapped(mw, 2) {
                mem.read::<u16>(mw)
            } else {
                0
            };
            if (atel_st == 0 || atel_st == 4) && msg_use == 0 {
                t.last_closed[i] = t.slots[i];
                t.slots[i] = Slot::default();
                continue;
            }
            t.slots[i].ticks_open = t.slots[i].ticks_open.saturating_add(1);
            if t.slots[i].eligible {
                let elig = read_eligibility_from(&mem, arena, win, t.slots[i].classic_ticks, true, voice);
                if !is_dialogue_window(elig) {
                    t.slots[i].eligible = false;
                    continue;
                }
            }
            // Lane B294: a new `{01}` page (the game moved `+0x94`) gets its own lock.
            if t.slots[i].eligible
                && !t.slots[i].saw_voice
                && mw != 0
                && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN)
            {
                let page = mem.read::<u32>(mw + 0x94);
                if page != 0 && page != t.slots[i].page_ptr {
                    new_pages |= 1u8 << i;
                }
            }
        }
    }
    if new_pages != 0 {
        restart_page_locks(e, new_pages, tick, upd);
    }

    if !trace_enabled() {
        return ret;
    }
    let open = any_window_open(e);
    if open {
        TRACE_TAIL.store(2, Ordering::Relaxed);
    } else {
        let tail = TRACE_TAIL.load(Ordering::Relaxed);
        if tail == 0 {
            return ret;
        }
        TRACE_TAIL.store(tail - 1, Ordering::Relaxed);
    }
    let mem = e.mem();
    let arena = e.shared().arena();
    let bank = mem.read::<i8>(ATEL_BANK).clamp(0, 1).cast_unsigned();
    let scale0 = mem.read::<f32>(SCALE_PAIR);
    let scale1 = mem.read::<f32>(SCALE_PAIR + 4);
    let pad_h = mem.read::<u16>(TO_PAD_HELD);
    let pad_t = mem.read::<u16>(TO_PAD_TRIG);
    let pad_a = mem.read::<u16>(ATEL_PAD_PRESSED);
    let ctx: u32 = mem.read(SCRIPT_CONTEXT);
    let ctrl0 = if ctx != 0 && arena.is_mapped(ctx, 1) {
        mem.read::<u8>(ctx)
    } else {
        0
    };
    let v_play = mem.read::<u32>(VOICE_PLAYING_FLAG);
    let v_wait = mem.read::<u32>(SOUND_WAIT_FLAG);
    let v_snd = mem.read::<u32>(SND_VOICE_FLAGS);
    for i in 0..8u32 {
        let aw = ATEL_MSG_WINDOWS + (u32::from(bank) * 8 + i) * ATEL_MSG_STRIDE;
        let atel_st = mem.read::<u16>(aw + 0x14);
        let atel_mode = mem.read::<u8>(aw + 0x1d);
        let atel_fl16 = mem.read::<u16>(aw + 0x16);
        let atel_fl32 = mem.read::<u32>(aw + 0x18);
        let ww: u32 = mem.read(TO_WINDOWS + i * 4);
        let win_st = if ww != 0 && arena.is_mapped(ww, 10) {
            mem.read::<i16>(ww + 8)
        } else {
            -1
        };
        let mw: u32 = mem.read(TO_MSG_WINDOWS + i * 4);
        let valid_mw = mw != 0 && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN);
        let msg_use = if valid_mw { mem.read::<u16>(mw) } else { 0 };
        if atel_st == 0 && msg_use == 0 {
            continue;
        }
        let kind = if valid_mw { mem.read::<u32>(mw + 8) } else { 0 };
        let fl_c = if valid_mw { mem.read::<u16>(mw + 0xc) } else { 0 };
        let fl_12 = if valid_mw { mem.read::<u16>(mw + 0x12) } else { 0 };
        let st2c = if valid_mw { mem.read::<u16>(mw + 0x2c) } else { 0 };
        let st2e = if valid_mw { mem.read::<u16>(mw + 0x2e) } else { 0 };
        let pos = if valid_mw { mem.read::<i32>(mw + 0xa0) } else { 0 };
        let drawn = if valid_mw { mem.read::<i32>(mw + 0xa4) } else { 0 };
        let end = if valid_mw { mem.read::<i32>(mw + 0xa8) } else { 0 };
        let ac = if valid_mw { mem.read::<i32>(mw + 0xac) } else { 0 };
        let b0 = if valid_mw { mem.read::<i32>(mw + 0xb0) } else { 0 };
        let b4 = if valid_mw { mem.read::<u32>(mw + 0xb4) } else { 0 };
        let end_ptr = if valid_mw { mem.read::<u32>(mw + 0x98) } else { 0 };
        let end_b = if end_ptr != 0 && arena.is_mapped(end_ptr, 1) {
            mem.read::<u8>(end_ptr)
        } else {
            0xff
        };
        let fn114 = if valid_mw { mem.read::<u32>(mw + 0x114) } else { 0 };
        eprintln!(
            "ffxu msg-trace: TICK tick={tick} upd={upd} ms={} w={i} a14={atel_st} amode={atel_mode:#x} afl={atel_fl16:#x}/{atel_fl32:#x} win8={win_st} use={msg_use} k={kind} c={fl_c} f12={fl_12} st2c={st2c} st2e={st2e} pos={pos}/{end} drawn={drawn} ac={ac} b0={b0} b4={b4} sc={scale0:.2}/{scale1:.2} eb={end_b:#04x} fn={fn114:#x} pad_h={pad_h:#x} pad_t={pad_t:#x} pad_a={pad_a:#x} ctrl0={ctrl0:#x} v={v_play}/{v_wait}/{v_snd}",
            wall_ms()
        );
    }
    ret
}

fn log_layout(e: &Exec, tag: &str, m: u32) {
    let (tick, upd) = tick_and_update(e);
    let mem = e.mem();
    if m == 0 || !e.shared().arena().is_mapped(m, MSG_WINDOW_RECORD_LEN) {
        return;
    }
    let id = mem.read::<i16>(m + 4);
    let pos = mem.read::<i32>(m + 0xa0);
    let end = mem.read::<i32>(m + 0xa8);
    let ac = mem.read::<i32>(m + 0xac);
    let b4 = mem.read::<u32>(m + 0xb4);
    let start_ptr: u32 = mem.read(m + 0x94);
    let end_ptr: u32 = mem.read(m + 0x98);
    let end_byte = if end_ptr != 0 {
        read_mapped_u8(e, end_ptr)
    } else {
        0xff
    };
    eprintln!(
        "ffxu msg-trace: {tag} tick={tick} upd={upd} ms={} w={id} pos={pos}/{end} ac={ac} b4={b4} start={start_ptr:#x} end={end_ptr:#x} end_b={end_byte:#04x}",
        wall_ms()
    );
}

fn on_layout(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let m = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() {
        log_layout(e, "LAYOUT1", m);
    }
    ret
}

fn on_layout2(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let m = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() {
        log_layout(e, "LAYOUT2", m);
    }
    ret
}

fn on_func_pad_message_normal(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let win = args.arg(Conv::Cdecl, 0);
        let mem = e.mem();
        let arena = e.shared().arena();
        let trig = mem.read::<u16>(TO_PAD_TRIG);
        if trig & 0x20 != 0 && win < 8 {
            let (tick, upd) = tick_and_update(e);
            let mw: u32 = mem.read(TO_MSG_WINDOWS + win * 4);
            let end_ptr = if mw != 0 && arena.is_mapped(mw, MSG_WINDOW_RECORD_LEN) {
                mem.read::<u32>(mw + 0x98)
            } else {
                0
            };
            let end_b = if end_ptr != 0 && arena.is_mapped(end_ptr, 1) {
                mem.read::<u8>(end_ptr)
            } else {
                0xff
            };
            eprintln!(
                "ffxu msg-trace: PAD_NORMAL_CONFIRM tick={tick} upd={upd} ms={} w={win} end_b={end_b:#04x} (advances_page={})",
                wall_ms(),
                end_b != 0
            );
        }
    }
    next.call(e, args)
}

fn on_msg_close_window(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let win = args.arg(Conv::Cdecl, 0);
    let ret = next.call(e, args);
    if e.is_main() && ret.eax != 0 {
        let (tick, upd) = tick_and_update(e);
        eprintln!(
            "ffxu msg-trace: CLOSE tick={tick} upd={upd} ms={} w={win}",
            wall_ms()
        );
    }
    ret
}

#[cfg(test)]
pub(crate) fn tests_lock() -> std::sync::MutexGuard<'static, ()> {
    tests::HOOK_TEST_LOCK
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn base_eligible() -> Eligibility {
        Eligibility {
            fast_mode: true,
            in_battle: false,
            menu_active: false,
            voice_active: false,
            movie_subtitle: false,
            dummy_controller: false,
            bank: 0,
            atel_state: 2,
            atel_flags: 0x80,
            atel_type: 0x3002,
            atel_mode: 0,
            msg_in_use: 1,
            msg_auto_12: 0,
            msg_sel_1e: 0,
            msg_sel_1c: 0,
            pad_fn_is_normal: true,
            borderless_label: false,
            classic_ticks: 85,
        }
    }

    #[test]
    fn fast_lock_ticks_is_one_tenth_ceiling() {
        assert_eq!(compute_fast_lock_ticks(0), 0);
        assert_eq!(compute_fast_lock_ticks(1), 1);
        assert_eq!(compute_fast_lock_ticks(10), 1);
        assert_eq!(compute_fast_lock_ticks(30), 3);
        assert_eq!(compute_fast_lock_ticks(85), 9);
        assert_eq!(compute_fast_lock_ticks(100), 10);
        assert_eq!(compute_fast_lock_ticks(110), 11);
    }

    #[test]
    fn page_crawl_matches_kilika_and_besaid_traces() {
        // Kilika map 46 ptkl1300[6]: 76 + 90 chars -> 39 + 46 = 85 ticks
        assert_eq!(page_crawl_ticks(76, 0, 2.0, 30, 30), 39);
        assert_eq!(page_crawl_ticks(90, 0, 2.0, 30, 30), 46);
        // Kilika map 46 ptkl1300[7]: 58 chars -> 30 ticks
        assert_eq!(page_crawl_ticks(58, 0, 2.0, 30, 30), 30);
        // Besaid Keepa: 56 chars after 6-char speaker prefix -> 29 ticks
        assert_eq!(page_crawl_ticks(56, 0, 2.0, 30, 30), 29);
        // Instant {09:30} popup (`ac = 0`): 0 ticks
        assert_eq!(page_crawl_ticks(40, 0, 2.0, 0, 30), 0);
    }

    #[test]
    fn multipage_estimator_counts_all_01_pages_and_midpage_time_codes() {
        // Page 1 (76 words via layout) + 0x01 + Page 2 (90 glyph bytes) + 0x00.
        let mut buf = vec![0x50u8; 76];
        buf.push(0x01);
        buf.extend(std::iter::repeat_n(0x50u8, 90));
        buf.push(0x00);
        let read = |addr: u32| buf.get((addr - 0x1000) as usize).copied().unwrap_or(0);
        let total = estimate_message_lock_ticks(read, 0x1000, 0, 76, 30, 0, 2.0, 30);
        assert_eq!(total, 85);
        assert_eq!(compute_fast_lock_ticks(total), 9);

        // {09:30} at start of page -> instant (0 ticks).
        let instant = [0x09u8, 0x30, 0x50, 0x50, 0x00];
        let read_inst = |addr: u32| instant.get((addr - 0x2000) as usize).copied().unwrap_or(0);
        assert_eq!(
            estimate_message_lock_ticks(read_inst, 0x2000, 0, 2, 30, 0, 2.0, 30),
            0
        );

        // Mid-page {09:30}: 40 crawling chars (20 ticks) + {09:30} + 40 instant chars (0 ticks) + 1 = 21 ticks.
        let mut mid_instant = vec![0x50u8; 40];
        mid_instant.extend_from_slice(&[0x09, 0x30]);
        mid_instant.extend(std::iter::repeat_n(0x50u8, 40));
        mid_instant.push(0x00);
        let read_mid = |addr: u32| mid_instant.get((addr - 0x2800) as usize).copied().unwrap_or(0);
        assert_eq!(
            estimate_message_lock_ticks(read_mid, 0x2800, 0, 80, 30, 0, 2.0, 30),
            21
        );

        // Instant prefix {09:30} + 40 chars + {09:4e} (ac=30) + 40 crawling chars -> 20 + 1 = 21 ticks.
        let mut inst_then_crawl = vec![0x09u8, 0x30];
        inst_then_crawl.extend(std::iter::repeat_n(0x50u8, 40));
        inst_then_crawl.extend_from_slice(&[0x09, 0x4e]);
        inst_then_crawl.extend(std::iter::repeat_n(0x50u8, 40));
        inst_then_crawl.push(0x00);
        let read_ic = |addr: u32| {
            inst_then_crawl
                .get((addr - 0x2c00) as usize)
                .copied()
                .unwrap_or(0)
        };
        assert_eq!(
            estimate_message_lock_ticks(read_ic, 0x2c00, 0, 80, 30, 0, 2.0, 30),
            21
        );

        // Inline {09:fc} pause adds 60 ticks (0xfc - 0xc0 = 60).
        let paused = [0x50u8, 0x50, 0x09, 0xfc, 0x00];
        let read_pause = |addr: u32| paused.get((addr - 0x3000) as usize).copied().unwrap_or(0);
        assert_eq!(
            estimate_message_lock_ticks(read_pause, 0x3000, 0, 3, 30, 0, 2.0, 30),
            63
        );
    }

    #[test]
    fn eligibility_excludes_classic_voiced_captions_choices_numbers_tutorials_and_battle() {
        assert!(is_eligible(base_eligible()));
        // Al Bhed unvoiced dialogue (0x7002 = 0x4000 | 0x3002) is eligible.
        assert!(is_eligible(Eligibility {
            atel_type: 0x7002,
            ..base_eligible()
        }));
        // Classic mode.
        assert!(!is_eligible(Eligibility {
            fast_mode: false,
            ..base_eligible()
        }));
        // Voiced line (voice active OR 0x2002 without 0x1000).
        assert!(!is_eligible(Eligibility {
            voice_active: true,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            atel_type: 0x2002,
            ..base_eligible()
        }));
        // Auto-advance (`0x0400` / `mw + 0x12`), movie subtitles, dummy controller demos.
        assert!(!is_eligible(Eligibility {
            atel_type: 0x3402,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            msg_auto_12: 1,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            movie_subtitle: true,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            dummy_controller: true,
            ..base_eligible()
        }));
        // Battle message (including 0x7043/0x70a9 AMES captions).
        assert!(!is_eligible(Eligibility {
            in_battle: true,
            ..base_eligible()
        }));
        // Menu / tutorial (`TkMenuCtrlTuto`).
        assert!(!is_eligible(Eligibility {
            menu_active: true,
            ..base_eligible()
        }));
        // Choice window (high byte of atel_flags, mode 0x20/0x02, sel_1e, non-normal pad fn).
        assert!(!is_eligible(Eligibility {
            atel_flags: 0x0200,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            atel_mode: 0x20,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            msg_sel_1e: 1,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            pad_fn_is_normal: false,
            ..base_eligible()
        }));
        // Number entry (low nibble of atel_flags, mode 0x40, sel_1c = 2).
        assert!(!is_eligible(Eligibility {
            atel_flags: 0x0004,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            atel_mode: 0x40,
            ..base_eligible()
        }));
        assert!(!is_eligible(Eligibility {
            msg_sel_1c: 2,
            ..base_eligible()
        }));
        // Instant `{09:30}` popup (`classic_ticks == 0`).
        assert!(!is_eligible(Eligibility {
            classic_ticks: 0,
            ..base_eligible()
        }));
    }

    #[test]
    fn press_decision_enforces_tick_lock_floor_and_double_press_guard() {
        let mut kilika = Slot {
            active: true,
            eligible: true,
            saw_voice: false,
            crawl_finished: false,
            ticks_open: 3,
            opened_ms: 5000,
            text_ptr: 0x1234,
            classic_ticks: 85,
            fast_ticks: 9,
            page_ptr: 0,
            ..Slot::default()
        };
        // Press inside tick lock and floor: finish crawl and hold.
        assert_eq!(
            kilika.decide_press(5080, 1, 1, 0, 0),
            PressOutcome::FinishCrawlAndHold
        );
        // Past 150 ms floor but still before 9 game ticks (e.g. x1 at 200 ms = 6 ticks): hold.
        kilika.ticks_open = 6;
        assert_eq!(
            kilika.decide_press(5200, 1, 1, 0, 0),
            PressOutcome::FinishCrawlAndHold
        );
        // Past 9 game ticks (e.g. x4 at 75 ms) but inside 150 ms floor: hold.
        kilika.ticks_open = 9;
        assert_eq!(
            kilika.decide_press(5075, 1, 1, 0, 0),
            PressOutcome::FinishCrawlAndHold
        );
        // Both >= 9 ticks and >= 150 ms while crawling the last page: finish it and dismiss.
        assert_eq!(
            kilika.decide_press(5150, 1, 1, 0, 0),
            PressOutcome::FastForwardAndDismiss
        );
        // Already at st2e=3 inside Native_MsgWait: natural dismiss (no writes).
        kilika.ticks_open = 90;
        assert_eq!(
            kilika.decide_press(7800, 2, 3, 0, ATEL_MODE_WAITING),
            PressOutcome::NaturalDismiss
        );

        // Consecutive short line (classic 30 -> fast 3 ticks): a second press 50 ms after
        // line 1 closed lands < 50 ms after line 2 opened, blocked by the 150 ms floor.
        let line2 = Slot {
            active: true,
            eligible: true,
            saw_voice: false,
            crawl_finished: false,
            ticks_open: 3,
            opened_ms: 5183,
            text_ptr: 0x5678,
            classic_ticks: 30,
            fast_ticks: 3,
            page_ptr: 0,
            ..Slot::default()
        };
        assert_eq!(
            line2.decide_press(5200, 2, 3, 0, ATEL_MODE_WAITING),
            PressOutcome::FinishCrawlAndHold
        );
        assert_eq!(
            line2.decide_press(5333, 1, 1, 0, 0),
            PressOutcome::FastForwardAndDismiss
        );
    }

    /// Lane B294 (the owner, 2026-12-13, nagi00 at x2: "show half then when I confirm to continue it shows the
    /// next one briefly and closes it"): a press on a page with another after it never skips or closes; once the
    /// page is shown in full it is the game's own one-page turn, and each page has its own lock.
    /// Lane B344: while the cutscene skip runs, a line ends as soon as the game allows: no 1/10 lock, no 150 ms
    /// floor; a page with another after it still turns one page per press, and voiced/ineligible windows stay the
    /// game's.
    #[test]
    fn the_cutscene_skip_waives_the_lock_but_never_skips_a_page() {
        let s = Slot { active: true, eligible: true, fast_ticks: 9, opened_ms: 1_000, ticks_open: 0, ..Slot::default() };
        assert_eq!(s.decide_press_in(1_001, 2, 3, 0, ATEL_MODE_WAITING, false), PressOutcome::FinishCrawlAndHold);
        assert_eq!(s.decide_press_in(1_001, 2, 3, 0, ATEL_MODE_WAITING, true), PressOutcome::NaturalDismiss);
        assert_eq!(s.decide_press_in(1_001, 1, 2, 0, 0, true), PressOutcome::FastForwardAndDismiss);
        assert_eq!(s.decide_press_in(1_001, 1, 2, 0x31, 0, true), PressOutcome::FinishCrawlAndHold, "still crawling a page with more after it");
        assert_eq!(s.decide_press_in(1_001, 2, 2, 0x31, 0, true), PressOutcome::GameTurnsPage, "one page per press");
        assert!(s.unlocked_in(1_001, true) && !s.unlocked_in(1_001, false));
        let voiced = Slot { saw_voice: true, ..s };
        assert_eq!(voiced.decide_press_in(1_001, 2, 3, 0, ATEL_MODE_WAITING, true), PressOutcome::Ignore);
        let other = Slot { eligible: false, ..s };
        assert_eq!(other.decide_press_in(1_001, 2, 3, 0, ATEL_MODE_WAITING, true), PressOutcome::Ignore);
    }

    #[test]
    fn a_press_never_skips_a_page_with_another_after_it() {
        let mut slot = Slot {
            active: true,
            eligible: true,
            saw_voice: false,
            crawl_finished: false,
            ticks_open: 40,
            opened_ms: 1000,
            text_ptr: 0x1234,
            classic_ticks: 39,
            fast_ticks: 4,
            page_ptr: 0x1234,
            ..Slot::default()
        };
        // Page 1 of 2 (`[+0x98]` = 0x01), unlocked, still crawling: finish its crawl, hold.
        assert_eq!(
            slot.decide_press(2000, 1, 1, 1, 0),
            PressOutcome::FinishCrawlAndHold
        );
        // Page 1 shown in full (`+0x2c` = 2): the game turns one page, nothing closes.
        assert_eq!(slot.decide_press(2000, 2, 2, 1, 0), PressOutcome::GameTurnsPage);
        // Even with the script already waiting (`Native_MsgWait`), a page with more never closes.
        assert_eq!(
            slot.decide_press(2000, 2, 2, 1, ATEL_MODE_WAITING),
            PressOutcome::GameTurnsPage
        );
        // The game moved `+0x94`: page 2's own lock starts (46 crawl ticks -> 5), at the turn.
        slot.start_page(0x1300, 2010, 46);
        assert_eq!(slot.fast_ticks, 5);
        assert_eq!(slot.ticks_open, 0);
        // A second press 50 ms later (key repeat, a double tap): page 2 holds, never closes.
        assert_eq!(
            slot.decide_press(2060, 1, 1, 0, 0),
            PressOutcome::FinishCrawlAndHold
        );
        slot.ticks_open = 2;
        assert_eq!(
            slot.decide_press(2300, 2, 3, 0, ATEL_MODE_WAITING),
            PressOutcome::FinishCrawlAndHold
        );
        // Past page 2's own lock and floor: the press closes the last page.
        slot.ticks_open = 5;
        assert_eq!(
            slot.decide_press(2300, 2, 3, 0, ATEL_MODE_WAITING),
            PressOutcome::NaturalDismiss
        );
    }

    #[test]
    fn page_lock_counts_only_the_page_shown() {
        // Page 1 (76 words via layout) + 0x01 + page 2 (90 glyphs): page 1's lock is its own 39 ticks, not 85.
        let mut buf = vec![0x50u8; 76];
        buf.push(0x01);
        buf.extend(std::iter::repeat_n(0x50u8, 90));
        buf.push(0x00);
        let read = |addr: u32| buf.get((addr - 0x1000) as usize).copied().unwrap_or(0);
        assert_eq!(estimate_page_lock_ticks(read, 0x1000, 0, 76, 30, 0, 2.0, 30), 39);
        // Page 2 starts one byte past the break.
        assert_eq!(estimate_page_lock_ticks(read, 0x1000 + 77, 0, 90, 30, 0, 2.0, 30), 46);
    }

    #[test]
    fn register_chains_all_ports() {
        let mut table = ffx_host::ports::table();
        register(&mut table);
    }

    pub(crate) static HOOK_TEST_LOCK: Mutex<()> = Mutex::new(());

    struct HookTestGuard(#[allow(dead_code)] std::sync::MutexGuard<'static, ()>);

    impl HookTestGuard {
        fn acquire() -> Self {
            let g = HOOK_TEST_LOCK
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            reset();
            set_cutscene_skip_active(false);
            crate::media::set_requested_speed(1.0);
            Self(g)
        }
    }

    impl Drop for HookTestGuard {
        fn drop(&mut self) {
            reset();
            set_cutscene_skip_active(false);
            crate::media::set_requested_speed(1.0);
        }
    }

    /// Sets up a `test_exec` with window 0 as a live voiced field dialogue window whose voice just
    /// ended (`SndGetStreamState` raw returns 0) at `speed`, with 60 ticks open (2 s at ×1).
    fn setup_voiced_dialogue_exec(speed: f64) -> Exec {
        let mut table = ffx_host::ports::table();
        register(&mut table);
        let exec = crate::test_support::test_exec(table);
        let mw: u32 = 0x0200_0000;
        {
            let mut m = exec.mem();
            let normal_pad = m.rebase(TO_FUNC_PAD_MESSAGE_NORMAL);
            m.write(BTL_STATUS, 0u8);
            m.write(MENU_MAIN_MASK, 0u32);
            m.write(MESSAGE_WINDOW_MODE, 0u32);
            m.write(MENU_DUMMY_CONTROLER_FLAG, 0u8);
            m.write(ATEL_BANK, 0i8);
            m.write(ATEL_MSG_WINDOWS + 0x14, 2u16);
            m.write(ATEL_MSG_WINDOWS + 0x16, 0x80u16);
            m.write(ATEL_MSG_WINDOWS + 0x18, 0x2002u32);
            m.write(ATEL_MSG_WINDOWS + 0x1d, 0u8);
            m.write(TO_MSG_WINDOWS, mw);
            m.write(mw, 1u16);
            m.write(mw + 0x1c, 0u16);
            m.write(mw + 0x1e, 0u16);
            m.write(mw + 0xfc, normal_pad);
            m.write(SND_VOICE_FLAGS, 0u32);
            m.write(SND_VOICE_FLAGS + 4, 0u32);
        }
        crate::media::set_requested_speed(speed);
        let now = wall_ms();
        lock().slots[0] = Slot {
            active: true,
            voice_heard: true,
            ticks_open: 60,
            opened_ms: now,
            ..Slot::default()
        };
        exec
    }

    #[test]
    fn status3_pressed_respects_held_window_lock() {
        let _guard = HookTestGuard::acquire();
        const TO_IS_MESSAGE_STATUS3_PRESSED_ADDR: u32 = 0x008b_8530;
        let mut table = ffx_host::ports::table();
        register(&mut table);
        let mut exec = crate::test_support::test_exec(table);

        set_fast_enabled(true);
        let mw: u32 = 0x0200_0000;
        {
            let mut m = exec.mem();
            m.write(TO_MSG_WINDOWS, mw);
            m.write(mw + 0x2e, 3i16);
            m.write(TO_PAD_TRIG, 0x20u8);
        }
        let now = wall_ms();
        lock().slots[0] = Slot {
            active: true,
            eligible: true,
            saw_voice: false,
            crawl_finished: true,
            ticks_open: 0,
            opened_ms: now,
            text_ptr: 0x1000,
            classic_ticks: 100,
            fast_ticks: 10,
            page_ptr: 0,
            ..Slot::default()
        };

        // TOGetMessageStatus holds status at 2 while inside the lock.
        assert_eq!(exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(), 2);
        // TOIsMessageStatus3Pressed (0x008b8530) calls message_status directly in Rust,
        // bypassing 0x008b7ca0, so it must also report 0 while window 0 is held.
        assert_eq!(
            exec.call_cdecl(TO_IS_MESSAGE_STATUS3_PRESSED_ADDR, &[0])
                .unwrap(),
            0,
            "TOIsMessageStatus3Pressed must respect msg_skip's held lock"
        );

        // Once the hold clears (or Classic mode), TOIsMessageStatus3Pressed reports 1 again.
        lock().slots[0].crawl_finished = false;
        assert_eq!(
            exec.call_cdecl(TO_IS_MESSAGE_STATUS3_PRESSED_ADDR, &[0])
                .unwrap(),
            1
        );
    }

    #[test]
    fn trace_arg_present_handles_non_utf8_os_args() {
        use std::ffi::OsString;
        #[cfg(unix)]
        let bad = <OsString as std::os::unix::ffi::OsStringExt>::from_vec(vec![b'-', 0xff, b'x']);
        #[cfg(windows)]
        let bad = <OsString as std::os::windows::ffi::OsStringExt>::from_wide(&[0xd800]);
        assert!(!trace_arg_present([OsString::from("ffxu"), bad.clone()]));
        assert!(trace_arg_present([
            OsString::from("ffxu"),
            bad,
            OsString::from("--msg-trace"),
        ]));
    }

    /// Lane B582: every place the B294/B307/B380 hold used to apply (eligible field dialogue, a centred style-1
    /// cutscene subtitle, a corner HUD label, a menu, a tutorial, battle, the cutscene skip, a stale window), each at
    /// ×1, ×2, ×3, ×4 and ×8.
    type ScopeSetup = (&'static str, fn(&mut Exec));

    fn voice_end_scopes() -> Vec<ScopeSetup> {
        fn none(_: &mut Exec) {}
        fn subtitle(e: &mut Exec) {
            let (to_win, mw) = (0x0200_1000u32, 0x0200_0000u32);
            let mut m = e.mem();
            m.write(mw + 0x18, 4u16);
            m.write(TO_WINDOWS, to_win);
            m.write(to_win, 1u16);
            m.write(to_win + 4, 1i16);
        }
        fn hud_label(e: &mut Exec) {
            let (to_win, mw) = (0x0200_1000u32, 0x0200_0000u32);
            let mut m = e.mem();
            m.write(ATEL_MSG_WINDOWS + 0x18, 0x3002u32);
            m.write(mw + 0x18, 0u16);
            m.write(TO_WINDOWS, to_win);
            m.write(to_win, 1u16);
            m.write(to_win + 4, 1i16);
        }
        fn menu(e: &mut Exec) {
            e.mem().write(MENU_MAIN_MASK, 0x2u32);
        }
        fn tutorial(e: &mut Exec) {
            e.mem().write(MENU_DUMMY_CONTROLER_FLAG, 1u8);
        }
        fn battle(e: &mut Exec) {
            e.mem().write(BTL_STATUS, 1u8);
        }
        fn skip(_: &mut Exec) {
            set_cutscene_skip_active(true);
        }
        fn stale(_: &mut Exec) {
            let mut t = lock();
            t.slots[0].voice_heard = false;
            t.slots[0].ticks_open = 90;
        }
        vec![
            ("field dialogue", none),
            ("centred cutscene subtitle", subtitle),
            ("corner HUD label", hud_label),
            ("menu", menu),
            ("tutorial", tutorial),
            ("battle", battle),
            ("cutscene skip", skip),
            ("stale window", stale),
        ]
    }

    #[test]
    fn a_voiced_line_ends_when_its_voice_does_at_every_speed() {
        // Lane B582 (the owner, bsvr01 at ×2, 2026-12-20: "with sped up cutscenes, the audio should also be sped up
        // and should not cause the scene to hang or take longer"). The voice plays at the game's speed (B24), so its
        // end comes after the game's own updates at any speed; `SndGetStreamState` must say so. Before, above ×1 it
        // kept saying "playing" for up to 4 s after the voice had ended, and the scene's script (which waits on the
        // same state) sat through the silence unless Confirm was pressed. This test fails on that code: ×2 returned 1.
        let _guard = HookTestGuard::acquire();
        for (scope, setup) in voice_end_scopes() {
            for speed in [1.0, 2.0, 3.0, 4.0, 8.0] {
                let mut exec = setup_voiced_dialogue_exec(speed);
                setup(&mut exec);
                assert_eq!(
                    exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(),
                    0,
                    "{scope} at ×{speed}: an ended voice must read as ended"
                );
                set_cutscene_skip_active(false);
            }
        }
    }

    #[test]
    fn an_ended_voice_reads_as_ended_on_every_later_poll() {
        // Lane B582: the script polls the voice state every update; none of the polls after the end (here 120, 4 s
        // at ×1, longer than the old 4 s cap at any speed) may say "playing", and Confirm is never needed.
        let _guard = HookTestGuard::acquire();
        for speed in [2.0, 3.0, 4.0] {
            let mut exec = setup_voiced_dialogue_exec(speed);
            for poll in 0..120 {
                assert_eq!(
                    exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(),
                    0,
                    "×{speed}: poll {poll} after the voice ended"
                );
            }
        }
    }

    #[test]
    fn a_playing_voice_still_reads_as_playing_and_its_end_is_recorded() {
        // The hook passes the game's own answer through both ways, and still records the line's ×1 voice time
        // (B307's `voice_x1_ms`, which `MsgPagesTest` reads) at the first poll that sees the end.
        let _guard = HookTestGuard::acquire();
        let mut exec = setup_voiced_dialogue_exec(2.0);
        {
            let mut t = lock();
            t.slots[0].voice_heard = false;
            t.slots[0].ticks_open = 3;
        }
        exec.mem().write(SND_VOICE_FLAGS, 1u32);
        assert_eq!(exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(), 1, "a playing voice reads as playing");
        assert!(lock().slots[0].voice_heard, "the window heard its voice");
        assert_eq!(voice_x1_ms(0, false), 0, "still playing: no ×1 time yet");
        lock().slots[0].ticks_open = 18;
        exec.mem().write(SND_VOICE_FLAGS, 0u32);
        assert_eq!(exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(), 0, "the voice's end passes straight through");
        assert_eq!(voice_x1_ms(0, false), 600, "the end is recorded at 18 updates (0.6 s at ×1)");
    }

    #[test]
    fn voice_x1_ms_tracks_active_and_last_closed_voiced_slots() {
        let _guard = HookTestGuard::acquire();
        assert_eq!(voice_x1_ms(0, false), -1);
        assert_eq!(voice_x1_ms(8, false), -1);
        // Active voiced slot still playing -> 0.
        lock().slots[0] = Slot {
            active: true,
            voice_heard: true,
            ticks_open: 18,
            ..Slot::default()
        };
        assert_eq!(voice_x1_ms(0, false), 0);
        // Once voice end is noted -> 18 * 1000 / 30 = 600 ms.
        lock().slots[0].note_voice_end();
        assert_eq!(voice_x1_ms(0, false), 600);
        // After close (moved to last_closed, active slot reset): closed=false returns -1 (no stale
        // fallback), while closed=true still reads last_closed (600 ms).
        {
            let mut t = lock();
            t.last_closed[0] = t.slots[0];
            t.slots[0] = Slot::default();
        }
        assert_eq!(voice_x1_ms(0, false), -1);
        assert_eq!(voice_x1_ms(0, true), 600);
        // Replaced by a new unvoiced line: closed=false reads active (-1), closed=true reads outgoing (600).
        lock().slots[0] = Slot {
            active: true,
            ..Slot::default()
        };
        assert_eq!(voice_x1_ms(0, false), -1);
        assert_eq!(voice_x1_ms(0, true), 600);
        // Long voice line is capped at VOICE_X1_CAP_MS (4000 ms).
        let mut long = Slot {
            active: true,
            voice_heard: true,
            ticks_open: 600,
            ..Slot::default()
        };
        long.note_voice_end();
        assert_eq!(long.voice_x1_ms(), Some(4000));
    }

    #[test]
    fn a_new_page_starts_with_no_voice_state() {
        let mut s = Slot { active: true, voice_heard: true, voice_end_ticks: 40, ticks_open: 94, ..Slot::default() };
        s.start_page(0x10, 2_000, 30);
        assert!(!s.voice_heard && s.voice_end_ticks == 0 && s.ticks_open == 0);
    }

    fn noop_port(_: &mut Exec, _: &Args) -> Ret {
        Ret::eax(0)
    }

    /// Sets up a `test_exec` with `TO_CONTROL_MESSAGE_WINDOW`, `TK_INIT_SCENE`, and
    /// `TK_MENU_JUMP_TO_LOADED_SCENE` stubbed to no-ops beneath `msg_skip::register`, and seeds
    /// window 0 as an eligible unvoiced field dialogue window whose crawl finished inside its lock.
    fn setup_control_window_exec(atel_state: u16, pad_fn_override: Option<u32>) -> Exec {
        use ffx_host::table::{Entry, Port};

        let mut table = ffx_host::ports::table();
        for (addr, words) in [
            (TO_CONTROL_MESSAGE_WINDOW, 0),
            (TK_INIT_SCENE, 1),
            (TK_MENU_JUMP_TO_LOADED_SCENE, 0),
        ] {
            table.register(
                addr,
                Entry {
                    name: "msg_skip_test_noop",
                    conv: Conv::Cdecl,
                    words,
                    port: Port::Exec(noop_port),
                },
            );
        }
        register(&mut table);
        let exec = crate::test_support::test_exec(table);
        set_fast_enabled(true);
        let mw: u32 = 0x0200_0000;
        let page_ptr: u32 = 0x0200_1000;
        {
            let mut m = exec.mem();
            let normal_pad = m.rebase(TO_FUNC_PAD_MESSAGE_NORMAL);
            m.write(BTL_STATUS, 0u8);
            m.write(MENU_MAIN_MASK, 0u32);
            m.write(MESSAGE_WINDOW_MODE, 0u32);
            m.write(MENU_DUMMY_CONTROLER_FLAG, 0u8);
            m.write(ATEL_BANK, 0i8);
            m.write(ATEL_MSG_WINDOWS + 0x14, atel_state);
            m.write(ATEL_MSG_WINDOWS + 0x16, 0x80u16);
            m.write(ATEL_MSG_WINDOWS + 0x18, 0x3002u32);
            m.write(ATEL_MSG_WINDOWS + 0x1d, 0u8);
            m.write(TO_MSG_WINDOWS, mw);
            m.write(mw, 1u16);
            m.write(mw + 0x12, 0u16);
            m.write(mw + 0x1c, 0u16);
            m.write(mw + 0x1e, 0u16);
            m.write(mw + 0x2e, 3u16);
            m.write(mw + 0x94, page_ptr);
            m.write(mw + 0xfc, pad_fn_override.unwrap_or(normal_pad));
            m.write(TO_PAD_TRIG, 0u16);
            m.write(VOICE_STANDBY_FLAG, 0u32);
            m.write(VOICE_START_FLAG, 0u32);
            m.write(VOICE_PLAYING_FLAG, 0u32);
            m.write(SOUND_WAIT_FLAG, 0u32);
            for i in 0..4u32 {
                m.write(SND_VOICE_FLAGS + i * 4, 0u32);
            }
        }
        lock().slots[0] = Slot {
            active: true,
            eligible: true,
            saw_voice: false,
            crawl_finished: true,
            ticks_open: 0,
            opened_ms: wall_ms(),
            text_ptr: page_ptr,
            classic_ticks: 100,
            fast_ticks: 10,
            page_ptr,
            ..Slot::default()
        };
        exec
    }

    #[test]
    fn control_message_window_keeps_hold_for_state_2_and_normal_pad() {
        let _guard = HookTestGuard::acquire();
        // State 2 + normal pad handler keep eligibility and the held status.
        let mut exec = setup_control_window_exec(2, None);
        assert_eq!(exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(), 2);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        {
            let slot = lock().slots[0];
            assert!(slot.active && slot.eligible, "state 2 + normal pad must keep eligibility");
            assert_eq!(slot.ticks_open, 1);
        }
        assert!(is_window_status_held(0));
        assert_eq!(exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(), 2);

        // State 1 (opening) + normal pad handler also keeps eligibility.
        let mut exec_opening = setup_control_window_exec(1, None);
        exec_opening.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(lock().slots[0].eligible, "state 1 + normal pad must keep eligibility");
        assert!(is_window_status_held(0));
    }

    #[test]
    fn control_message_window_drops_hold_on_menu_bank_and_choice_and_stays_sticky() {
        let _guard = HookTestGuard::acquire();
        const TO_FUNC_PAD_MESSAGE_SELECT: u32 = 0x008b_64e0;

        // 1. Menu bit (MENU_MAIN_MASK != 0) drops eligibility and hold, and stays sticky after clearing.
        let mut exec = setup_control_window_exec(2, None);
        exec.mem().write(MENU_MAIN_MASK, 0x2u32);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "menu bit must drop eligibility");
        assert!(!is_window_status_held(0), "menu bit must drop status hold");
        assert_eq!(exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(), 3);
        exec.mem().write(MENU_MAIN_MASK, 0u32);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "per-tick drop must remain sticky after menu bit clears");

        // 2. Non-zero bank (ATEL_BANK = 1) drops eligibility and hold.
        let mut exec = setup_control_window_exec(2, None);
        {
            let mut m = exec.mem();
            m.write(ATEL_BANK, 1i8);
            // Keep bank-1 atel_state=2 so we test the bank check rather than window close.
            m.write(ATEL_MSG_WINDOWS + 8 * ATEL_MSG_STRIDE + 0x14, 2u16);
        }
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "bank 1 must drop eligibility");
        assert!(!is_window_status_held(0), "bank 1 must drop status hold");

        // 3a. Choice window via high byte of atel_flags.
        let mut exec = setup_control_window_exec(2, None);
        exec.mem().write(ATEL_MSG_WINDOWS + 0x16, 0x0200u16);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "choice atel_flags must drop eligibility");
        assert!(!is_window_status_held(0));

        // 3b. Choice window via atel_mode (0x20).
        let mut exec = setup_control_window_exec(2, None);
        exec.mem().write(ATEL_MSG_WINDOWS + 0x1d, 0x20u8);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "choice atel_mode must drop eligibility");
        assert!(!is_window_status_held(0));

        // 3c. Choice window via msg_sel_1e.
        let mut exec = setup_control_window_exec(2, None);
        exec.mem().write(0x0200_0000 + 0x1e, 1u16);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "choice msg_sel_1e must drop eligibility");
        assert!(!is_window_status_held(0));

        // 3d. Choice window via non-normal pad handler (TOFuncPadMessageSelect).
        let mut exec = setup_control_window_exec(2, None);
        let select_pad = exec.mem().rebase(TO_FUNC_PAD_MESSAGE_SELECT);
        exec.mem().write(0x0200_0000 + 0xfc, select_pad);
        exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        assert!(!lock().slots[0].eligible, "non-normal pad handler must drop eligibility");
        assert!(!is_window_status_held(0));
    }

    #[test]
    fn voice_x1_ms_clears_last_closed_on_room_change_and_load() {
        let _guard = HookTestGuard::acquire();
        let mut exec = setup_control_window_exec(2, None);
        let seed_last_closed = || {
            let mut t = lock();
            t.slots = [Tracker::empty_slot(); 8];
            let mut s0 = Slot {
                active: true,
                voice_heard: true,
                ticks_open: 18,
                ..Slot::default()
            };
            s0.note_voice_end();
            let mut s3 = Slot {
                active: true,
                voice_heard: true,
                ticks_open: 36,
                ..Slot::default()
            };
            s3.note_voice_end();
            t.last_closed[0] = s0;
            t.last_closed[3] = s3;
        };

        // Inactive slot with closed=false returns -1 even when last_closed is populated.
        seed_last_closed();
        assert_eq!(voice_x1_ms(0, false), -1);
        assert_eq!(voice_x1_ms(0, true), 600);
        assert_eq!(voice_x1_ms(3, false), -1);
        assert_eq!(voice_x1_ms(3, true), 1200);

        // Room change (TkInitScene) clears last_closed across all windows.
        exec.call_cdecl(TK_INIT_SCENE, &[70]).unwrap();
        assert_eq!(voice_x1_ms(0, true), -1);
        assert_eq!(voice_x1_ms(3, true), -1);

        // Save load (TkMenuJumpToLoadedScene) also clears last_closed across all windows.
        seed_last_closed();
        assert_eq!(voice_x1_ms(0, true), 600);
        assert_eq!(voice_x1_ms(3, true), 1200);
        exec.call_cdecl(TK_MENU_JUMP_TO_LOADED_SCENE, &[]).unwrap();
        assert_eq!(voice_x1_ms(0, true), -1);
        assert_eq!(voice_x1_ms(3, true), -1);
    }

    /// Review B311: `TkInitScene` closes every message window itself (`TOAllCloseMessageWindow`), but a
    /// slot only moves to `last_closed` on the next `TOControlMessageWindow` tick. A voiced line still open
    /// when the room changes must not land in `last_closed` after the clear and be read in the new room.
    #[test]
    fn voice_x1_ms_line_open_across_room_change_or_load_is_not_kept() {
        let _guard = HookTestGuard::acquire();
        for (at, args) in [(TK_INIT_SCENE, &[70u32][..]), (TK_MENU_JUMP_TO_LOADED_SCENE, &[][..])] {
            let mut exec = setup_control_window_exec(2, None);
            {
                let mut t = lock();
                let s = &mut t.slots[0];
                s.eligible = false;
                s.saw_voice = true;
                s.voice_heard = true;
                s.ticks_open = 18;
                s.note_voice_end();
            }
            assert_eq!(voice_x1_ms(0, false), 600, "{at:#x}: the open voiced line reads 600 ms");
            exec.call_cdecl(at, args).unwrap();
            // The game closed the window during the scene change; the next control tick sees it closed.
            {
                let mut m = exec.mem();
                m.write(ATEL_MSG_WINDOWS + 0x14, 0u16);
                m.write(0x0200_0000u32, 0u16);
            }
            exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
            assert_eq!(voice_x1_ms(0, false), -1, "{at:#x}: no active slot after the change");
            assert_eq!(voice_x1_ms(0, true), -1, "{at:#x}: the old room's line must not be kept");
        }
    }

    // ---- Review B582: a two-page talk box through the hooks, Confirm on the pad ----

    /// `Pad_MapButtons(0, 0, buttons)` reads `PAD_BUTTON_MAP` row 0 (`ffx-menu/src/tk.rs`): the raw pad bit that row
    /// sends to bit 5 is Confirm.
    const PAD_BUTTON_MAP: u32 = 0x0133_0488;
    const PAD_RAW_CONFIRM: u16 = 0x0001;
    /// What `Atel_WindowsBusy` answers while a press is held (busy for another reason: no field talk on it).
    const HELD_BUSY: u32 = 2;
    /// What `Atel_WindowsBusy` answered inside the last `Atel_RunCtrlWorkers` pass ([`ctrl_workers_probe`] asks).
    static BUSY_IN_PASS: AtomicU32 = AtomicU32::new(u32::MAX);

    /// The box's message, the Kilika line of the B98 traces: page 1 is 76 words, then `{01}`; page 2 is 90 words,
    /// then `{00}`.
    const TP_TEXT: u32 = 0x0200_0400;
    const TP_BREAK: u32 = TP_TEXT + 76;
    const TP_P2: u32 = TP_TEXT + 77;
    const TP_END: u32 = TP_TEXT + 167;
    const TP_MW: u32 = 0x0200_0000;

    /// Stands in for the game's `Atel_RunCtrlWorkers(event, input, clear)` beneath `msg_skip`'s hook: on its input
    /// pass the real one asks `Atel_WindowsBusy`; this asks it and does nothing else.
    fn ctrl_workers_probe(e: &mut Exec, _: &Args) -> Ret {
        BUSY_IN_PASS.store(e.call_cdecl(ATEL_WINDOWS_BUSY, &[]).unwrap_or(u32::MAX), Ordering::SeqCst);
        Ret::eax(0)
    }

    /// The fields of the box's record a press could write or move.
    #[derive(Debug, Clone, Copy, PartialEq, Eq)]
    struct BoxRecord {
        st2c: u16,
        st2e: u16,
        page: u32,
        page_end: u32,
        pos: i32,
        end: i32,
        b0: i32,
        b4: u32,
        done_fn: u32,
    }

    fn read_box(exec: &Exec) -> BoxRecord {
        let m = exec.mem();
        BoxRecord {
            st2c: m.read(TP_MW + 0x2c),
            st2e: m.read(TP_MW + 0x2e),
            page: m.read(TP_MW + 0x94),
            page_end: m.read(TP_MW + 0x98),
            pos: m.read(TP_MW + 0xa0),
            end: m.read(TP_MW + 0xa8),
            b0: m.read(TP_MW + 0xb0),
            b4: m.read(TP_MW + 0xb4),
            done_fn: m.read(TP_MW + 0x114),
        }
    }

    /// The game's record as it shows `page` (its first byte; the byte it ends at, where `{01}` or `{00}` stands):
    /// `words` of text, still crawling (`st2c` 1) or shown in full (`st2c` 2).
    fn show_page(m: &mut impl Mem, page: u32, page_end: u32, words: i32, st2c: u16) {
        m.write(TP_MW + 0x94, page);
        m.write(TP_MW + 0x98, page_end);
        m.write(TP_MW + 0xa0, if st2c == 2 { words } else { 0 });
        m.write(TP_MW + 0xa8, words);
        m.write(TP_MW + 0x2c, st2c);
    }

    /// Review B582: window 0 as a two-page talk box just opened, Confirm on the pad. `msg_skip`'s hooks run as in
    /// the game; the game's own code under them (`TOOpenWindowAndMessage`, `TOControlMessageWindow`,
    /// `Atel_RunCtrlWorkers`) is stood in for. `voiced`: a `0x2002` line whose voice is on standby as it opens.
    fn setup_two_page_exec(voiced: bool) -> Exec {
        use ffx_host::table::{Entry, Port};

        let noop: fn(&mut Exec, &Args) -> Ret = noop_port;
        let probe: fn(&mut Exec, &Args) -> Ret = ctrl_workers_probe;
        let mut table = ffx_host::ports::table();
        for (addr, port) in [
            (TO_OPEN_WINDOW_AND_MESSAGE, noop),
            (TO_CONTROL_MESSAGE_WINDOW, noop),
            (TK_INIT_SCENE, noop),
            (TK_MENU_JUMP_TO_LOADED_SCENE, noop),
            (ATEL_RUN_CTRL_WORKERS, probe),
        ] {
            let words = table.get(addr).map_or(0, |e| e.words);
            table.register(
                addr,
                Entry {
                    name: "msg_skip_test_noop",
                    conv: Conv::Cdecl,
                    words,
                    port: Port::Exec(port),
                },
            );
        }
        register(&mut table);
        let exec = crate::test_support::test_exec(table);
        set_fast_enabled(true);
        {
            let mut m = exec.mem();
            let normal_pad = m.rebase(TO_FUNC_PAD_MESSAGE_NORMAL);
            m.write(BTL_STATUS, 0u8);
            m.write(MENU_MAIN_MASK, 0u32);
            m.write(MESSAGE_WINDOW_MODE, 0u32);
            m.write(MENU_DUMMY_CONTROLER_FLAG, 0u8);
            m.write(ATEL_BANK, 0i8);
            m.write(ATEL_MSG_WINDOWS + 8, TP_TEXT);
            m.write(ATEL_MSG_WINDOWS + 0x14, 2u16);
            m.write(ATEL_MSG_WINDOWS + 0x16, 0x80u16);
            m.write(ATEL_MSG_WINDOWS + 0x18, if voiced { 0x2002u32 } else { 0x3002u32 });
            m.write(ATEL_MSG_WINDOWS + 0x1d, 0u8);
            m.write(TO_MSG_WINDOWS, TP_MW);
            m.write(TP_MW, 1u16);
            m.write(TP_MW + 0x12, 0u16);
            m.write(TP_MW + 0x18, 4u16);
            m.write(TP_MW + 0x1c, 0u16);
            m.write(TP_MW + 0x1e, 0u16);
            m.write(TP_MW + 0xfc, normal_pad);
            m.write(TP_MW + 0xac, 30i32);
            m.write(SCALE_PAIR, 2.0f32);
            m.write(SCALE_PAIR + 4, 2.0f32);
            m.write(ATEL_PAD_PRESSED, PAD_RAW_CONFIRM);
            m.write(PAD_BUTTON_MAP, 5u8);
            m.write(VOICE_STANDBY_FLAG, u32::from(voiced));
            m.write(VOICE_START_FLAG, 0u32);
            m.write(VOICE_PLAYING_FLAG, 0u32);
            m.write(SOUND_WAIT_FLAG, 0u32);
            for i in 0..4u32 {
                m.write(SND_VOICE_FLAGS + i * 4, 0u32);
            }
            for i in 0..76u32 {
                m.write(TP_TEXT + i, 0x50u8);
            }
            m.write(TP_BREAK, 0x01u8);
            for i in 0..90u32 {
                m.write(TP_P2 + i, 0x50u8);
            }
            m.write(TP_END, 0x00u8);
            show_page(&mut m, TP_TEXT, TP_BREAK, 76, 1);
        }
        exec
    }

    /// The game's `TOControlMessageWindow`, `ticks` times.
    fn game_ticks(exec: &mut Exec, ticks: u32) {
        for _ in 0..ticks {
            exec.call_cdecl(TO_CONTROL_MESSAGE_WINDOW, &[]).unwrap();
        }
    }

    /// `ms` of play at ×`speed`: that many of the box's control ticks (30 a second at ×1).
    fn time_passes(exec: &mut Exec, ms: u64, speed: u32) {
        let ticks = (ms * X1_UPDATES_PER_SECOND * u64::from(speed)).div_ceil(1000);
        game_ticks(exec, u32::try_from(ticks).unwrap_or(u32::MAX));
    }

    /// Makes window 0's page lock read `ms` old on its own clock (`opened_ms`, real time). The lock reads its crawl
    /// ticks and its clock apart, and these tests feed them apart: the ticks by driving the box, the clock here. The
    /// real clock only ever grows, so a slow test run moves a page further out of its lock, never back into one. The
    /// one age read as inside the floor is 20 ms: a page would need a stall of 130 ms between two statements of the
    /// test to cross it.
    fn page_lock_age(ms: u64) {
        while wall_ms() <= ms {
            std::thread::sleep(std::time::Duration::from_millis(2));
        }
        let now_ms = wall_ms();
        let mut t = lock();
        t.slots[0].opened_ms = now_ms - ms;
    }

    /// The player presses Confirm: the game's input pass, `Atel_RunCtrlWorkers` with its input flag.
    fn press_confirm(exec: &mut Exec) {
        BUSY_IN_PASS.store(u32::MAX, Ordering::SeqCst);
        exec.call_cdecl(ATEL_RUN_CTRL_WORKERS, &[0, 1, 0]).unwrap();
    }

    /// `Atel_WindowsBusy` as the game answers it with no press held: what a pass that is not held must give.
    fn own_busy(exec: &mut Exec) -> u32 {
        exec.call_cdecl(ATEL_WINDOWS_BUSY, &[]).unwrap()
    }

    /// Review B582 ("the hold existed for reasons; removing it must not bring any of them back"). B294's owner box
    /// was an unvoiced two-page talk box that B98's fast dismiss closed on one press; its fix is the per-page lock,
    /// which B582 does not touch. This drives that box through the hooks with Confirm on the pad: a press inside a
    /// page's lock (its 1/10 ticks or the 150 ms floor) turns and closes nothing, a press on a page shown in full
    /// with another after it is the game's one-page turn (no write), the new page gets its own lock, and only a
    /// press past the last page's lock lets the game close the box. So each page stays up until Confirm, once each.
    #[test]
    fn a_two_page_talk_box_takes_one_confirm_per_page_at_every_speed() {
        let _guard = HookTestGuard::acquire();
        for speed in [2u32, 3, 4] {
            crate::media::set_requested_speed(f64::from(speed));
            let mut exec = setup_two_page_exec(false);
            exec.call_cdecl(TO_OPEN_WINDOW_AND_MESSAGE, &[0]).unwrap();
            {
                let page1 = lock().slots[0];
                assert!(page1.active && page1.eligible && !page1.saw_voice, "×{speed}: the unvoiced box is under the lock");
                assert_eq!((page1.classic_ticks, page1.fast_ticks), (39, 4), "×{speed}: page 1's own lock (76 words)");
            }
            let own = own_busy(&mut exec);
            assert_ne!(own, HELD_BUSY, "the game's own answer must differ from a held pass's");

            // 1. Press at once, page 1 still crawling: the page stays; only its crawl is finished, so it can be read.
            let crawling = read_box(&exec);
            assert_eq!((crawling.st2c, crawling.pos, crawling.end), (1, 0, 76), "×{speed}: page 1 crawls");
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), HELD_BUSY, "×{speed}: a press inside page 1's lock is held");
            let held = read_box(&exec);
            assert_eq!(
                (held.st2c, held.st2e, held.page, held.page_end, held.done_fn),
                (crawling.st2c, crawling.st2e, TP_TEXT, TP_BREAK, 0),
                "×{speed}: page 1 is neither turned past nor closed; its status is the game's"
            );
            assert_eq!((held.pos, held.end), (76, 76), "×{speed}: the crawl is finished for the reader");

            // 2. 200 ms on, page 1 shown in full: the press is the game's one-page turn, and nothing is written.
            show_page(&mut exec.mem(), TP_TEXT, TP_BREAK, 76, 2);
            time_passes(&mut exec, 200, speed);
            page_lock_age(200);
            let shown = read_box(&exec);
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), own, "×{speed}: a page shown in full is not held");
            assert_eq!(read_box(&exec), shown, "×{speed}: the game turns the page; FFXU writes nothing and page 1 is not closed");

            // 3. The game turned to page 2 (`TOMessageCallF8`): the next tick starts page 2's own lock, ...
            show_page(&mut exec.mem(), TP_P2, TP_END, 90, 1);
            game_ticks(&mut exec, 1);
            {
                let page2 = lock().slots[0];
                assert!(page2.active && page2.eligible && !page2.saw_voice);
                assert_eq!(
                    (page2.page_ptr, page2.classic_ticks, page2.fast_ticks, page2.ticks_open),
                    (TP_P2, 46, 5, 0),
                    "×{speed}: page 2's own lock (90 words) starts at the turn"
                );
            }
            // ... so a second press at once (a double tap) holds page 2 instead of closing it.
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), HELD_BUSY, "×{speed}: a double tap inside page 2's lock is held");
            let held = read_box(&exec);
            assert_eq!((held.page, held.page_end, held.st2c), (TP_P2, TP_END, 1), "×{speed}: page 2 is not closed by the second tap");
            assert_eq!((held.pos, held.end), (90, 90), "×{speed}: page 2's crawl is finished; nothing else moves");

            // 4. The last page is shown in full and the script waits on it (`Native_MsgWait`). Its crawl ticks are
            //    over at every speed (asserted below); on the lock's clock the page began 20 ms ago, well inside the
            //    150 ms floor, where a quick second tap finds it at ×2 and more. The press is held: the script is not
            //    told the box may close on it.
            show_page(&mut exec.mem(), TP_P2, TP_END, 90, 2);
            {
                let mut m = exec.mem();
                m.write(TP_MW + 0x2e, 3u16);
                m.write(ATEL_MSG_WINDOWS + 0x1d, ATEL_MODE_WAITING);
            }
            time_passes(&mut exec, 100, speed);
            page_lock_age(20);
            assert!(lock().slots[0].ticks_open >= 5, "×{speed}: past the tick lock; only the floor can hold");
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), HELD_BUSY, "×{speed}: the 150 ms floor holds the press");
            assert_eq!(
                exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(),
                2,
                "×{speed}: Native_MsgIsReady does not say the box may close"
            );

            // 5. Past the floor too (the lock's clock: 200 ms): the press is the game's own close of the last page.
            time_passes(&mut exec, 100, speed);
            page_lock_age(200);
            let last = read_box(&exec);
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), own, "×{speed}: past the lock the press is the game's");
            assert_eq!(read_box(&exec), last, "×{speed}: nothing is fast-forwarded");
            assert_eq!(
                exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(),
                3,
                "×{speed}: the game closes the box on this press"
            );

            // 6. The game closed it (its MsgWait flow): nothing stays held.
            {
                let mut m = exec.mem();
                m.write(ATEL_MSG_WINDOWS + 0x14, 0u16);
                m.write(TP_MW, 0u16);
            }
            game_ticks(&mut exec, 1);
            assert!(
                !lock().slots[0].active && !is_window_status_held(0),
                "×{speed}: nothing stays held after the close"
            );
        }
    }

    /// Review B582: the same box as a voiced line (`0x2002`, its voice on standby as it opens), at ×2, ×3 and ×4.
    /// FFXU's hooks leave it alone: no press is held for it, no byte of its record is written, its second page starts
    /// no lock of ours, and when its voice ends `SndGetStreamState` says so at once, long before the line's ×1 time
    /// (the B294 hold answered "playing" there). Its pages are the game's own (`TOFuncPadMessageNormal` turns one
    /// per Confirm once a page is shown in full) and its script's (`Native_MsgWait` keeps the box until it closes),
    /// as at ×1.
    #[test]
    fn a_voiced_two_page_box_is_left_to_the_game_at_every_speed() {
        let _guard = HookTestGuard::acquire();
        for speed in [2u32, 3, 4] {
            crate::media::set_requested_speed(f64::from(speed));
            let mut exec = setup_two_page_exec(true);
            exec.call_cdecl(TO_OPEN_WINDOW_AND_MESSAGE, &[0]).unwrap();
            {
                let line = lock().slots[0];
                assert!(line.active && !line.eligible && line.saw_voice, "×{speed}: a voiced box is never under the per-page lock");
            }
            // `Native_VoiceStart_End`: the voice plays.
            {
                let mut m = exec.mem();
                m.write(VOICE_STANDBY_FLAG, 0u32);
                m.write(VOICE_PLAYING_FLAG, 1u32);
                m.write(SND_VOICE_FLAGS, 1u32);
            }
            assert_eq!(exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(), 1, "×{speed}: the voice plays");
            let own = own_busy(&mut exec);

            // Presses on page 1: at once, then on the page shown in full with the script already waiting.
            let record = read_box(&exec);
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), own, "×{speed}: no press is held on a voiced box");
            assert_eq!(read_box(&exec), record, "×{speed}: FFXU writes nothing to a voiced box");
            show_page(&mut exec.mem(), TP_TEXT, TP_BREAK, 76, 2);
            time_passes(&mut exec, 300, speed);
            {
                let mut m = exec.mem();
                m.write(TP_MW + 0x2e, 3u16);
                m.write(ATEL_MSG_WINDOWS + 0x1d, ATEL_MODE_WAITING);
            }
            let record = read_box(&exec);
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), own, "×{speed}: a page shown in full is not held");
            assert_eq!(read_box(&exec), record, "×{speed}: the press is the game's own page turn");
            assert_eq!(
                exec.call_cdecl(TO_GET_MESSAGE_STATUS, &[0]).unwrap(),
                3,
                "×{speed}: the game's own status, not held"
            );

            // The game turned to page 2: no lock of ours starts for it, and a press on it is the game's own too.
            show_page(&mut exec.mem(), TP_P2, TP_END, 90, 1);
            game_ticks(&mut exec, 1);
            {
                let line = lock().slots[0];
                assert!(line.active && !line.eligible && line.saw_voice);
                assert_eq!((line.page_ptr, line.fast_ticks), (0, 0), "×{speed}: page 2 starts no lock of ours");
            }
            let record = read_box(&exec);
            press_confirm(&mut exec);
            assert_eq!(BUSY_IN_PASS.load(Ordering::SeqCst), own, "×{speed}: a press on page 2 is the game's own");
            assert_eq!(read_box(&exec), record, "×{speed}: FFXU writes nothing to a voiced box");

            // The voice ends 300 ms in (a half or less of the line's ×1 time): its end is the game's at once.
            {
                let mut m = exec.mem();
                m.write(VOICE_PLAYING_FLAG, 0u32);
                m.write(SND_VOICE_FLAGS, 0u32);
            }
            assert_eq!(
                exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(),
                0,
                "×{speed}: the voice's end passes through: no wait for the ×1 time, no Confirm needed"
            );
            assert!(voice_x1_ms(0, false) > 0, "×{speed}: the self-tests still read the line's ×1 voice time");
        }
    }

    /// Review B582: B380's rule once nothing is held. A window open for more than [`MAX_PRE_VOICE_TICKS`] game ticks
    /// before a voice starts (the airship's Help bar, or another window left open while Cid's line plays) does not
    /// take that voice: `voice_x1_ms` reports nothing for it, so no self-test measures that window as a line left
    /// up after its voice. Either way the voice ends when it ends, and no window is under the per-page lock.
    #[test]
    fn a_window_open_long_before_the_voice_does_not_take_it() {
        let _guard = HookTestGuard::acquire();
        for speed in [1.0, 2.0, 3.0, 4.0] {
            for (ticks_open, takes_it) in [(MAX_PRE_VOICE_TICKS, true), (MAX_PRE_VOICE_TICKS + 1, false)] {
                let mut exec = setup_voiced_dialogue_exec(speed);
                {
                    let mut t = lock();
                    t.slots[0].voice_heard = false;
                    t.slots[0].ticks_open = ticks_open;
                }
                exec.mem().write(SND_VOICE_FLAGS, 1u32);
                assert_eq!(exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(), 1, "×{speed}: the voice plays");
                assert_eq!(
                    lock().slots[0].voice_heard,
                    takes_it,
                    "×{speed}: {ticks_open} ticks open when the voice starts"
                );
                assert!(lock().slots[0].saw_voice, "×{speed}: no window is under the per-page lock while a voice plays");
                exec.mem().write(SND_VOICE_FLAGS, 0u32);
                assert_eq!(exec.call_cdecl(SND_GET_STREAM_STATE, &[]).unwrap(), 0, "×{speed}: its end passes through");
                assert_eq!(
                    voice_x1_ms(0, false),
                    if takes_it { 1000 } else { -1 },
                    "×{speed}: {ticks_open} ticks open: only the line the voice belongs to is reported"
                );
            }
        }
    }
}
