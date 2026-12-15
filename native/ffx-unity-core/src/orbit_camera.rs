// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B380, airship-navmap): keep continuous ambient polar camera orbits
// (e.g. Airship NavMap `hiku21` terrain spin, blitzball stadium orbit) at ×1 speed
// independent of game speed, without slowing anything else in the room.
//
// In `hiku2100` (worker 0 e8 l1) and 8 other events (full 329-event census:
// `hiku2100`, `hiku0800`, `bltz0000`, `bltz0001`, `bltz0002`, `bltz0004`,
// `bltz0005`, `bltz0006`, `lchb0806`; 0 of 361 monster scripts), the script
// continuously orbits the 3D camera around the scene by looping:
//   Native_Cam_6011(360)        // MsCameraMoveFrame(cam, 1, 1, 360, 1)
//   Native_Cam_6005(-180, 0, 0) // relative polar azimuth delta
//   Native_CamWait()
// Because `MsCameraProcess` advances each linear lane (`mv + 0xe`) by +1 per
// game update, running the game at ×2/×3 spins the terrain 2×/3× faster.
//
// Seam:
// - Detects ambient polar orbit loops from script bytecode (zero per-room hardcoding).
// - At ×1 (`speed <= 1.01`): zero guest-memory writes (sweep bit-exact); the game ends every lane itself.
// - Above ×1: scales each active orbit lane's `(total, frame)` (`mv + 0xc`, `+0xe`)
//   by `speed` before `MsCameraProcess` runs, advancing logical progress by `1 / speed`
//   per update so `MsCameraProcess` itself interpolates smoothly at exact ×1 angular
//   velocity (15.0°/real-s in `hiku21`) and reacts instantly to live speed toggles.

use std::collections::HashMap;
use std::ops::Range;
use std::sync::{Arc, LazyLock, Mutex};

use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use ffx_script::Script;
use ffx_script::opcode::{OPCODES, Operand, by_name};
use ffx_script::vm::{Classes, block, bridge, ctrl, level, worker, worker_offset};

const MS_CAMERA_MOVE_FRAME: u32 = 0x007b_de50;
const MS_CAMERA_MOVE_ACC: u32 = 0x007b_d860;
const MS_CAMERA_PROCESS: u32 = 0x007b_e110;
const MS_CAMERA_RESET_MOVE: u32 = 0x007b_ed60;
const MS_CAMERA_RESET: u32 = 0x007b_eae0;
const TK_INIT_SCENE: u32 = 0x0088_e070;
const TK_MENU_JUMP_TO_LOADED_SCENE: u32 = 0x008b_4ec0;

const CAMERAS: u32 = 0x0113_7540;
const CAMERA_SIZE: u32 = 0xda0;

const NATIVE_ID_CAM_6011: u16 = 0x6011;
const NATIVE_ID_CAM_6005: u16 = 0x6005;
const NATIVE_ID_CAM_WAIT: u16 = 0x601a;
const CURVE_LINEAR: u16 = 1;
const MIN_ORBIT_FRAMES: u32 = 30;
const MAX_SCALED_TOTAL: f64 = 30_000.0;

#[derive(Debug, Clone)]
pub struct TrackedOrbit {
    pub lanes: [u32; 5],
    pub lane_count: usize,
    pub base_total: i16,
    pub progress: f64,
    pub scaled: bool,
}

impl TrackedOrbit {
    #[must_use]
    pub fn new(lanes: &[u32], base_total: i16) -> Self {
        let mut arr = [0u32; 5];
        let n = lanes.len().min(5);
        arr[..n].copy_from_slice(&lanes[..n]);
        Self {
            lanes: arr,
            lane_count: n,
            base_total,
            progress: 0.0,
            scaled: false,
        }
    }

    #[must_use]
    pub fn active_lanes(&self) -> &[u32] {
        &self.lanes[..self.lane_count]
    }

    /// Computes `[total, frame]` to write to each tracked lane right before
    /// `MsCameraProcess` runs, or `None` when no write is needed (constant ×1).
    pub fn prepare_before_process(&mut self, speed: f64) -> Option<(i16, i16)> {
        if self.base_total <= 0 {
            return None;
        }
        if speed > 1.01 {
            self.scaled = true;
            let st = scaled_total(self.base_total, speed);
            #[allow(clippy::cast_possible_truncation)]
            let sf = (self.progress * speed).round().clamp(0.0, f64::from(st)) as i16;
            Some((st, sf))
        } else if self.scaled {
            // Returned to ×1 mid-orbit: restore unscaled total and exact current frame once.
            self.scaled = false;
            #[allow(clippy::cast_possible_truncation)]
            let sf = self.progress.round().clamp(0.0, f64::from(self.base_total)) as i16;
            Some((self.base_total, sf))
        } else {
            None
        }
    }

    /// Advances logical 1× progress after `MsCameraProcess` runs (`1 / speed` base frames above ×1, 1 at ×1).
    /// Never asks for a write: the game ends the lane itself (`MsCameraMoveCalc` zeroes the total once the
    /// frame passes it), on the update that draws the last frame, at ×1 (frame `base`) and above ×1 (the
    /// pre-process frame `round(progress * speed)` reaching the scaled total).
    pub fn advance_after_process(&mut self, speed: f64) {
        self.progress += if speed > 1.01 { 1.0 / speed } else { 1.0 };
    }
}

#[must_use]
fn scaled_total(base_total: i16, speed: f64) -> i16 {
    #[allow(clippy::cast_possible_truncation)]
    let v = (f64::from(base_total) * speed).round().clamp(1.0, MAX_SCALED_TOTAL) as i16;
    v
}

#[derive(Default)]
struct State {
    /// Cached ambient polar orbit loop byte ranges per script block `(blk_addr, blk_len)`.
    cache: HashMap<(u32, u32), Arc<[Range<u32>]>>,
    /// Currently running ambient polar camera orbits.
    orbits: Vec<TrackedOrbit>,
}

impl State {
    fn clear_orbits(&mut self) {
        self.orbits.clear();
    }

    fn clear_all(&mut self) {
        self.cache.clear();
        self.clear_orbits();
    }

    fn untrack_lanes(&mut self, lanes: &[u32]) {
        self.orbits.retain(|o| !o.active_lanes().iter().any(|l| lanes.contains(l)));
    }
}

static STATE: LazyLock<Mutex<State>> = LazyLock::new(|| Mutex::new(State::default()));

fn lock() -> std::sync::MutexGuard<'static, State> {
    STATE.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
}

/// Clears tracked orbits and cached script loops on game stop/restart.
pub fn reset() {
    lock().clear_all();
}

/// The native an instruction calls (`func` / `func_facc`), if any.
fn native_of(ins: &ffx_script::Instr) -> Option<u16> {
    let func = by_name("func").unwrap_or(0xff);
    let func_facc = by_name("func_facc").unwrap_or(0xff);
    if ins.opcode == func || ins.opcode == func_facc { ins.operand } else { None }
}

/// Bytecode ranges (code offsets, end exclusive) of every ambient polar camera orbit loop in `script`:
/// a backward-branch loop that calls `Native_Cam_6011` (`0x6011`) and `Native_Cam_6005` (`0x6005`)
/// and no natives outside `{0x6011, 0x6005, 0x601a}` (`Native_CamWait`).
#[must_use]
pub fn orbit_loops(script: &Script) -> Vec<Range<u32>> {
    let mut out = Vec::new();
    for w in script.workers() {
        let Ok(code) = script.decode(w.range.clone()) else {
            continue;
        };
        for (k, ins) in code.iter().enumerate() {
            let Some(v) = ins.operand else { continue };
            if OPCODES[usize::from(ins.opcode)].operand != Operand::Label {
                continue;
            }
            let Some(&target) = w.labels.get(usize::from(v)) else {
                continue;
            };
            if target > ins.offset {
                continue;
            }
            let start = code.partition_point(|i| i.offset < target);
            let body = &code[start..=k];
            let mut has_6011 = false;
            let mut has_6005 = false;
            let mut other = false;
            for n in body.iter().filter_map(native_of) {
                match n {
                    NATIVE_ID_CAM_6011 => has_6011 = true,
                    NATIVE_ID_CAM_6005 => has_6005 = true,
                    NATIVE_ID_CAM_WAIT => {}
                    _ => {
                        other = true;
                        break;
                    }
                }
            }
            if has_6011 && has_6005 && !other {
                out.push(target..ins.offset + ins.len());
            }
        }
    }
    out
}

fn cached_orbit_loops(arena: &Arena, blk: u32, blk_len: u32) -> Arc<[Range<u32>]> {
    let key = (blk, blk_len);
    let mut st = lock();
    if let Some(existing) = st.cache.get(&key) {
        return Arc::clone(existing);
    }
    if st.cache.len() >= 32 {
        st.cache.clear();
    }
    let parsed: Arc<[Range<u32>]> = crate::atel_view::parse_script_from_arena(arena, blk, blk_len)
        .map(|s| orbit_loops(&s).into())
        .unwrap_or_default();
    st.cache.insert(key, Arc::clone(&parsed));
    parsed
}

/// True when any active Atel script worker on any active controller currently has its PC
/// inside a bytecode-detected `{0x6011, 0x6005, 0x601a}` ambient polar orbit loop.
/// Called only from `MsCameraMoveFrame` when `(side=1, mode=1, kind=1)` (unique to `Native_Cam_6011`).
fn any_worker_in_orbit_loop(e: &Exec) -> bool {
    let arena = e.shared().arena();
    let mem = e.mem();
    for controller in 0..ctrl::COUNT {
        let c = bridge::atel_get_ctrl_work(&mem, controller);
        if !arena.is_mapped(c, ctrl::SIZE as usize) {
            continue;
        }
        if mem.read::<u8>(c + ctrl::FLAGS) & 1 == 0 {
            continue;
        }
        let count = mem.read::<u16>(c + ctrl::WORKERS);
        let classes = Classes {
            actors: mem.read(c + ctrl::ACTORS),
            c5b8: mem.read(c + ctrl::CLASS_5B8),
            c558: mem.read(c + ctrl::CLASS_558),
            c2e8: mem.read(c + ctrl::CLASS_2E8),
        };
        let base: u32 = mem.read(c + ctrl::WORK);
        if base == 0
            || classes.actors > count
            || u32::from(classes.actors)
                < u32::from(classes.c5b8) + u32::from(classes.c558) + u32::from(classes.c2e8)
        {
            continue;
        }
        let mut blk: u32 = mem.read(c + ctrl::BLOCK);
        if blk == 0 && classes.actors > 0 && arena.is_mapped(base, 0x2e8) {
            blk = mem.read(base + worker::BLOCK);
        }
        if blk == 0 || !arena.is_mapped(blk, 0x38) {
            continue;
        }
        let code_len: u32 = mem.read(blk);
        let hdr_len: u32 = mem.read(blk + 0x10);
        let code_off: u32 = mem.read(blk + block::CODE);
        let blk_len = hdr_len.max(code_off.saturating_add(code_len));
        let loops = cached_orbit_loops(arena, blk, blk_len);
        if loops.is_empty() {
            continue;
        }
        let code_base = blk.wrapping_add(code_off);
        for index in 0..count {
            let w = base.wrapping_add(worker_offset(i32::from(index), classes));
            if w == 0 || !arena.is_mapped(w, (worker::LEVEL + 1) as usize) {
                continue;
            }
            if mem.read::<u32>(w + worker::BLOCK) != blk {
                continue;
            }
            let lvl_idx: u8 = mem.read(w + worker::LEVEL);
            let lvl = bridge::script_worker_level(&mem, w, i32::from(lvl_idx));
            if lvl == 0 || !arena.is_mapped(lvl, level::SIZE as usize) {
                continue;
            }
            let pc: u32 = mem.read(lvl + level::PC);
            if let Some(pc_off) = pc.checked_sub(code_base)
                && loops.iter().any(|r| r.contains(&pc_off))
            {
                return true;
            }
        }
    }
    false
}

fn side_lanes(mem: &impl Mem, id: u32, side: u32) -> ([u32; 5], usize) {
    let cam = mem.rebase(CAMERAS).wrapping_add((id & 0xff).wrapping_mul(CAMERA_SIZE));
    let one = side & 1 != 0;
    let s = cam.wrapping_add(0x30).wrapping_add(u32::from(one) * 0x61c);
    if one {
        (
            [
                cam.wrapping_add(0xd78),
                cam.wrapping_add(0xd88),
                s.wrapping_add(0x580),
                s.wrapping_add(0x590),
                s.wrapping_add(0x5a0),
            ],
            5,
        )
    } else {
        ([s.wrapping_add(0x580), s.wrapping_add(0x590), s.wrapping_add(0x5a0), 0, 0], 3)
    }
}

pub fn register(table: &mut Table) {
    for (at, hook) in [
        (MS_CAMERA_MOVE_FRAME, Link::Rust(on_ms_camera_move_frame)),
        (MS_CAMERA_MOVE_ACC, Link::Rust(on_ms_camera_move_acc)),
        (MS_CAMERA_PROCESS, Link::Rust(on_ms_camera_process)),
        (MS_CAMERA_RESET_MOVE, Link::Rust(on_ms_camera_reset_move)),
        (MS_CAMERA_RESET, Link::Rust(on_ms_camera_reset)),
        (TK_INIT_SCENE, Link::Rust(on_clear_scene)),
        (TK_MENU_JUMP_TO_LOADED_SCENE, Link::Rust(on_clear_scene)),
    ] {
        assert!(table.chain(at, hook), "missing orbit_camera port {at:#x}");
    }
}

fn on_clear_scene(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        lock().clear_orbits();
    }
    next.call(e, args)
}

fn on_ms_camera_move_frame(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !e.is_main() {
        return ret;
    }
    let id = args.arg(Conv::Cdecl, 0);
    let side = args.arg(Conv::Cdecl, 1);
    let mode = args.arg(Conv::Cdecl, 2) & 0xff;
    let frames = args.arg(Conv::Cdecl, 3) & 0xffff;
    let kind = args.arg(Conv::Cdecl, 4) & 0xffff;

    // `Native_Cam_6011` is the only native that calls `MsCameraMoveFrame` with (side=1, mode=1, kind=1).
    let in_orbit = side == 1
        && mode == 1
        && kind == u32::from(CURVE_LINEAR)
        && frames >= MIN_ORBIT_FRAMES
        && frames <= i16::MAX as u32
        && any_worker_in_orbit_loop(e);

    let mem = e.mem();
    let arena = e.shared().arena();
    let (all_lanes, count) = side_lanes(&mem, id, side);
    let slice = &all_lanes[..count];

    let mut st = lock();
    st.untrack_lanes(slice);
    if in_orbit {
        #[allow(clippy::cast_possible_truncation)]
        let base_total = frames as i16;
        let mut active = [0u32; 5];
        let mut n = 0usize;
        for &lane in slice {
            if arena.is_mapped(lane, 16)
                && mem.read::<u16>(lane) == CURVE_LINEAR
                && mem.read::<i16>(lane + 0xc) == base_total
                && mem.read::<i16>(lane + 0xe) == 0
            {
                active[n] = lane;
                n += 1;
            }
        }
        if n > 0 {
            st.orbits.push(TrackedOrbit::new(&active[..n], base_total));
        }
    }
    ret
}

fn on_ms_camera_move_acc(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let id = args.arg(Conv::Cdecl, 0);
        let side = args.arg(Conv::Cdecl, 1);
        let (all_lanes, count) = side_lanes(&e.mem(), id, side);
        lock().untrack_lanes(&all_lanes[..count]);
    }
    next.call(e, args)
}

fn on_ms_camera_reset_move(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let id = args.arg(Conv::Cdecl, 0);
        let flags = args.arg(Conv::Cdecl, 1);
        let (all_lanes, count) = side_lanes(&e.mem(), id, flags & 1);
        lock().untrack_lanes(&all_lanes[..count]);
    }
    next.call(e, args)
}

fn on_ms_camera_reset(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let id = args.arg(Conv::Cdecl, 0);
        let side = args.arg(Conv::Cdecl, 1);
        let (all_lanes, count) = side_lanes(&e.mem(), id, side & 1);
        lock().untrack_lanes(&all_lanes[..count]);
    }
    next.call(e, args)
}

fn lane_still_running(mem: &impl Mem, arena: &Arena, lane: u32) -> bool {
    arena.is_mapped(lane, 16) && mem.read::<u16>(lane) == CURVE_LINEAR && mem.read::<i16>(lane + 0xc) > 0
}

fn on_ms_camera_process(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !e.is_main() {
        return next.call(e, args);
    }
    let speed = e.shared().clock.speed();
    let has_orbits = {
        let arena = e.shared().arena();
        let mut mem = e.mem();
        let mut st = lock();
        if st.orbits.is_empty() {
            false
        } else {
            // Drop any orbit whose lanes were cancelled or overwritten outside our hooks.
            st.orbits.retain(|o| o.active_lanes().iter().any(|&l| lane_still_running(&mem, arena, l)));
            for o in &mut st.orbits {
                if let Some((total, frame)) = o.prepare_before_process(speed) {
                    for &lane in o.active_lanes() {
                        if lane_still_running(&mem, arena, lane) {
                            mem.write(lane + 0xc, [total, frame]);
                        }
                    }
                }
            }
            !st.orbits.is_empty()
        }
    };

    let ret = next.call(e, args);

    if has_orbits {
        let arena = e.shared().arena();
        let mem = e.mem();
        let mut st = lock();
        st.orbits.retain_mut(|o| {
            o.advance_after_process(speed);
            o.active_lanes().iter().any(|&l| lane_still_running(&mem, arena, l))
        });
    }
    ret
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn orbit_progress_matches_x1_angular_rate_across_speeds_and_live_toggles() {
        // hiku21: 360 base frames = 180 deg in 12 s (15 deg/s, 30 base frames/s).
        // Constant x1: zero writes.
        let mut x1 = TrackedOrbit::new(&[0x1000], 360);
        for _ in 0..30 {
            assert_eq!(x1.prepare_before_process(1.0), None);
            x1.advance_after_process(1.0);
        }
        assert!((x1.progress - 30.0).abs() < 1e-9);

        // Constant x3: 90 ticks (1 real second) advance 30 base frames (15 deg).
        let mut x3 = TrackedOrbit::new(&[0x1000], 360);
        for tick in 0..90 {
            let (tot, fr) = x3.prepare_before_process(3.0).expect("scales at x3");
            assert_eq!(tot, 1080);
            assert_eq!(fr, tick);
            x3.advance_after_process(3.0);
        }
        assert!((x3.progress - 30.0).abs() < 1e-6, "90 ticks at x3 = 30 base frames (1 s of x1)");

        // Tick 1080 (12 real seconds at 90 ticks/s) is handed the scaled total's last frame.
        for _ in 90..1080 {
            let _ = x3.prepare_before_process(3.0);
            x3.advance_after_process(3.0);
        }
        assert_eq!(x3.prepare_before_process(3.0), Some((1080, 1080)));

        // Live toggle x3 -> x1 -> x2 mid-orbit preserves exact angle without jump.
        let mut live = TrackedOrbit::new(&[0x1000], 360);
        for _ in 0..180 {
            let _ = live.prepare_before_process(3.0);
            live.advance_after_process(3.0);
        }
        // 180 ticks at x3 = 60 base frames (30 deg).
        assert!((live.progress - 60.0).abs() < 1e-6);
        // Switch to x1: restores unscaled (360, 60) once, then zero writes on subsequent x1 ticks.
        assert_eq!(live.prepare_before_process(1.0), Some((360, 60)));
        live.advance_after_process(1.0);
        assert_eq!(live.prepare_before_process(1.0), None);
        live.advance_after_process(1.0);
        assert!((live.progress - 62.0).abs() < 1e-6);
        // Switch to x2: continues seamlessly from frame 62 / 360 -> 124 / 720.
        assert_eq!(live.prepare_before_process(2.0), Some((720, 124)));
    }

    /// One game update of a tracked lane through the hook's protocol around `MsCameraProcess`:
    /// the hook's pre-process write, the game's `MsCameraMoveCalc` step (computes at `frame / total`,
    /// then `frame += 1` and `total = 0` once `frame > total`), the hook's post-process write.
    /// Returns `(fraction drawn this update, hook writes)`.
    fn game_tick(o: &mut TrackedOrbit, lane: &mut [i16; 2], speed: f64) -> (f64, u32) {
        let mut writes = 0;
        if lane[0] > 0 && let Some((t, f)) = o.prepare_before_process(speed) {
            *lane = [t, f];
            writes += 1;
        }
        let drawn = f64::from(lane[1]) / f64::from(lane[0]);
        lane[1] += 1;
        if lane[1] > lane[0] {
            lane[0] = 0;
        }
        o.advance_after_process(speed);
        (drawn, writes)
    }

    #[test]
    fn orbit_never_writes_at_x1_and_finishes_on_the_games_own_last_frame() {
        // The game at x1: `Cam_6011(360)` runs 361 updates (frames 0..=360, the last one draws the full
        // turn) and CamWait sees the lane idle after update 361. The hook must not write at x1, and above
        // x1 must still draw the full turn and end after 361 x1-updates' worth of time.
        let mut o = TrackedOrbit::new(&[0x1000], 360);
        let mut lane = [360i16, 0];
        let mut updates = 0;
        let mut last = 0.0;
        while lane[0] > 0 {
            let (drawn, writes) = game_tick(&mut o, &mut lane, 1.0);
            assert_eq!(writes, 0, "no guest write at x1 (update {updates})");
            last = drawn;
            updates += 1;
        }
        assert_eq!(updates, 361);
        assert!((last - 1.0).abs() < 1e-9, "x1 draws the full turn");

        for speed in [2.0, 3.0, 1.5] {
            let mut o = TrackedOrbit::new(&[0x1000], 360);
            let mut lane = [360i16, 0];
            let mut updates = 0u32;
            let mut last = 0.0;
            while lane[0] > 0 && updates < 5000 {
                last = game_tick(&mut o, &mut lane, speed).0;
                updates += 1;
            }
            assert!((last - 1.0).abs() < 1e-9, "x{speed} draws the full turn (last {last})");
            // The game's own rule on the scaled lane: frames 0..=360*speed, the same turn time as x1.
            let expect = u32::try_from(scaled_total(360, speed)).unwrap_or(0) + 1;
            assert_eq!(updates, expect, "x{speed} updates");
        }
    }

    #[test]
    fn untrack_removes_cancelled_or_overridden_orbit() {
        let mut st = State::default();
        st.orbits.push(TrackedOrbit::new(&[0x1000, 0x1010], 360));
        st.orbits.push(TrackedOrbit::new(&[0x2000], 360));
        st.untrack_lanes(&[0x1010, 0x1020]);
        assert_eq!(st.orbits.len(), 1);
        assert_eq!(st.orbits[0].active_lanes(), &[0x2000]);
    }

    #[test]
    fn census_only_ambient_polar_orbit_events_match_orbit_loops() {
        let test = "orbit_camera::census_only_ambient_polar_orbit_events_match_orbit_loops";
        let Some(game_dir) = crate::test_support::game_dir(test) else { return };
        let importer = ffx_import::Importer::open(&game_dir).expect("open importer");

        let mut events_read = 0usize;
        let mut matched_events = Vec::new();
        for path in importer.list("ffx_ps2/ffx/master/jppc/event/obj/") {
            if !path.ends_with(".ebp") {
                continue;
            }
            let Some(name) = path.rsplit('/').next().and_then(|n| n.strip_suffix(".ebp")) else {
                continue;
            };
            // Skip Vita/Chinese duplicate variants (`psv_*`, `cn_*`, `psvcn_*`) and unused `test39`
            // from the base event list, while confirming every match is either one of the 9 base events
            // or a regional/test copy of them.
            let Ok(raw) = importer.read(&path) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            events_read += 1;
            if !orbit_loops(&c.script).is_empty() {
                matched_events.push(name.to_string());
            }
        }
        matched_events.sort();
        matched_events.dedup();
        assert!(events_read >= 320, "read {events_read} event scripts");
        assert_eq!(
            matched_events,
            vec![
                "bltz0000",
                "bltz0001",
                "bltz0002",
                "bltz0004",
                "bltz0005",
                "bltz0006",
                "cn_bltz0000",
                "cn_bltz0005",
                "cn_bltz0006",
                "hiku0800",
                "hiku2100",
                "lchb0806",
                "psv_bltz0000",
                "psv_bltz0005",
                "psv_bltz0006",
                "psv_hiku2100",
                "psvcn_bltz0000",
                "psvcn_bltz0005",
                "psvcn_bltz0006",
                "test39",
            ]
        );

        let mut monsters_read = 0usize;
        let mut matched_monsters = Vec::new();
        for path in importer.list("battle/mon/_m") {
            let Some(name) = path.rsplit('/').next().filter(|n| n.starts_with('m') && n.ends_with(".bin")) else {
                continue;
            };
            let Ok(raw) = importer.read(&path) else { continue };
            let Ok(c) = ffx_script::Container::parse(raw) else { continue };
            monsters_read += 1;
            if !orbit_loops(&c.script).is_empty() {
                matched_monsters.push(name.to_string());
            }
        }
        assert!(monsters_read > 300, "read {monsters_read} monster scripts");
        assert!(matched_monsters.is_empty(), "no monster script matches: {matched_monsters:?}");
    }
}
