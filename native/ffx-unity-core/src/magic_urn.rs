// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B516, magic-urn-helper): the Magic Urn battles' live pick, as the game's own battle scripts read it.
//
// Formations nagi05_06 (scene 0x01AE0006) and nagi05_50 (scene 0x01AE0032) field m202 at slot 20 (the real Magic Urn)
// and four m255 copies at slots 21..24. AtelBattleSetUp writes ctrl+0x30 = ATEL_WORKS (0x01134570) for every battle ctrl
// work, so the formation script (ctrl work 2) and the monster scripts (ctrl work 3) share the same storage 1. m202's
// handler k=0 entry e2 rolls `pick = Random16() % 5` into storage1+0x24 once per battle (m202 worker1 v0 = m255 worker0
// v4); on a first hit, m202 e3 checks pick == 0 and m255 e3 checks pick == slot-20, giving Wrong! for the matching urn
// (trap slot 20+pick). Outcome storage1+0x28 is the transient outcome passed to m202's reaction (100 = none). The
// pick is read live, never guessed; nothing is written to the game.
//
// Rule: the right urn is the best still-un-hit non-trap urn — the real urn slot 20 first (it alone pays
// the rare prize table), then the lowest living un-hit copy (21..24, never the trap). A first hit on any
// un-hit non-trap urn is 75% Bingo! (m202 e3 l31 / m255 e3 l32); a second hit on an already-hit urn is
// always Wrong! (m202 e3 l28 / m255 e3 l28 on their already-hit latches), so once an urn has been hit it
// is spent and the badge moves to the next urn in that order, until every non-trap urn has been hit
// (B522: the owner's hit_mask 17/29/31 lines). The pick is rolled once per battle (m202 worker1 e2, v3
// latch) and never re-picked. A pick outside 0..4, or every non-trap urn already hit, shows nothing.
// The per-urn hit latches are read live into `hit_mask` (m202 worker1 v4 = storage3+0x10; m255 worker0 v8 =
// storage3+0xc), each from the one worker that owns the latch (B522 review: a block's workers share one variable
// table, and a worker with no private data shares the next worker's slice, so it must not be read); nothing is
// written to the game.

use ffx_script::vm::{Classes, ctrl, header, var, worker, worker_offset};

use crate::battle::Source;

/// The ctrl works (<c>ffx_script::vm::bridge::CTRL_WORKS</c>); battle managers 0 and 1 use ctrl works 2 and 3.
const CTRL_WORKS: u32 = 0x0132_5ba0;
/// The battle ctrl work of the monster scripts (`ms_atel_set_up` kind 1: kind + 2).
pub const MONSTER_CTRL: u32 = 3;
/// Storage 1's offset in the monster script's variables (shared by the scripts: `AtelBattleSetUp`'s x30).
pub const PICK_OFFSET: u32 = 0x24;
pub const OUTCOME_OFFSET: u32 = 0x28;

/// Battle scene (`MsGetBattleScene`, field << 16 | formation) of `nagi05_06`.
pub const SCENE_NAGI05_06: u32 = 0x01AE_0006;
/// Battle scene of `nagi05_50`.
pub const SCENE_NAGI05_50: u32 = 0x01AE_0032;

/// The live values the C ABI hands out (`ffxu_magic_urn_record`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(C)]
pub struct Record {
    /// 1 where an urn battle runs and its shared variables were read; 0 otherwise (the rest is 0 then).
    pub known: u32,
    /// The battle's scene (`MsGetBattleScene`).
    pub scene: u32,
    /// `pick` (0..4): the trap index; trap slot = 20 + pick.
    pub pick: i32,
    /// The transient outcome at storage1+0x28 (100 at rest, 0..7 Bingo prize, 8 Wrong!).
    pub outcome: i32,
    /// Bits 0..4: urn slot 20+k already hit this battle (m202 v4 / m255 v8 latch != 0). A second hit on a
    /// latched urn is always Wrong!, so a latched urn is spent. Unknown worker/latch reads leave the bit 0
    /// only when the latch itself reads 0; an urn whose worker can't be found contributes no bit.
    pub hit_mask: u32,
}

/// m202's already-hit latch: worker1 `v4`, storage 3 `+0x10`.
pub const M202_HIT_OFFSET: u32 = 0x10;
/// m255's already-hit latch: worker0 `v8`, storage 3 `+0xc`.
pub const M255_HIT_OFFSET: u32 = 0x0c;
/// Descriptor indices of the latches (m202 worker1 `v4`; m255 worker0 `v8`).
pub const M202_HIT_VAR: u32 = 4;
pub const M255_HIT_VAR: u32 = 8;
/// The worker header's private data length (`docs/formats/script.md`, worker header `+0x10`): all that
/// `AtelSetMyWorkAdrs` clears of the worker's slice in battle, so all the worker owns of storage 3.
const HEADER_PRIV_LEN: u32 = 0x10;
/// Battle slots of the five urns (slot 20 is m202; 21..24 are m255).
pub const FIRST_URN_SLOT: u32 = 20;
pub const URN_COUNT: usize = 5;

/// Whether `scene` is one of the two Magic Urn formations.
#[must_use]
pub fn is_urn_scene(scene: u32) -> bool {
    scene == SCENE_NAGI05_06 || scene == SCENE_NAGI05_50
}

/// The right urn's battle slot for a `pick` (0..4), the 5-bit `hit_mask` (bit k = slot 20+k already hit) and
/// the living urn `slots`: the best still-un-hit non-trap urn — slot 20 first (it alone pays the rare prize
/// table), then the lowest living un-hit copy 21..24. A hit urn is spent (a second hit is always Wrong!:
/// m202 e3 l28 / m255 e3 l28), so the answer walks down that order as urns are hit (B522: the owner's
/// hit_mask 17/29 lines keep slot 21 badged); `None` outside 0..4 or when every non-trap urn is hit/gone.
/// The trap slot (20+pick) is never returned. The pick is rolled once per battle and never re-picked
/// (m202 worker1 e2, v3 latch).
/// Kept as the model's documented rule (the Lua helper applies it; native reads the pick and the latches).
#[allow(dead_code, clippy::cast_possible_truncation)]
#[must_use]
pub fn right_slot_pick(pick: i32, hit_mask: u32, slots: &[u32]) -> Option<u32> {
    if !(0..=4).contains(&pick) {
        return None;
    }
    let trap = FIRST_URN_SLOT + pick as u32;
    let alive_unhit = |slot: u32| {
        slots.contains(&slot) && slot != trap && (hit_mask & (1u32 << (slot - FIRST_URN_SLOT))) == 0
    };
    if alive_unhit(FIRST_URN_SLOT) {
        return Some(FIRST_URN_SLOT);
    }
    (FIRST_URN_SLOT + 1..FIRST_URN_SLOT + URN_COUNT as u32).find(|&s| alive_unhit(s))
}

/// Legacy scene+pick rule (lowest copy on pick 0, assuming every urn alive and un-hit): slot 20 when the pick
/// is 1..4, slot 21 when pick == 0; `None` outside 0..4 or for a non-urn scene.
#[allow(dead_code)]
#[must_use]
pub fn right_slot(scene: u32, pick: i32) -> Option<u32> {
    if !is_urn_scene(scene) {
        return None;
    }
    right_slot_pick(pick, 0, &[20, 21, 22, 23, 24])
}

fn rd_u32<S: Source>(src: &S, addr: u32) -> Option<u32> {
    if addr == 0 {
        return None;
    }
    let mut b = [0u8; 4];
    src.read(addr, &mut b).then(|| u32::from_le_bytes(b))
}

/// Reads the shared pick and outcome of a Magic Urn battle. Any other battle or scene, or memory that isn't mapped:
/// not known.
#[must_use]
pub fn read<S: Source>(src: &S, scene: u32, in_battle: bool) -> Record {
    if !in_battle || !is_urn_scene(scene) {
        return Record::default();
    }
    let ctrl = CTRL_WORKS + MONSTER_CTRL * ffx_script::vm::ctrl::SIZE;
    let Some(storage1) = rd_u32(src, ctrl + ffx_script::vm::ctrl::STORAGE1) else { return Record::default() };
    let (Some(pick), Some(outcome)) = (
        rd_u32(src, storage1 + PICK_OFFSET).map(|v| i32::from_le_bytes(v.to_le_bytes())),
        rd_u32(src, storage1 + OUTCOME_OFFSET).map(|v| i32::from_le_bytes(v.to_le_bytes())),
    ) else {
        return Record::default();
    };
    Record { known: 1, scene, pick, outcome, hit_mask: hit_mask(src, ctrl) }
}

/// Reads one worker's already-hit latch, or `None` when it can't be
/// resolved read-only as the game resolves it.
///
/// `AtelBattleSetUp` sets ctrl `VAR_ADDRESS` (rebased `0x008756b0`,
/// `GetFieldPtrb8`: `u32[w+0xb8] + off`), and `AtelSetMyWorkAdrs` stores
/// each worker's private work at `w+0xb8` — so in battle, storage 3 is
/// `u32[w+0xb8] + off`, NOT the header's STORAGE3 area (that path only
/// applies with no callback). The descriptor is verified first (kind i32,
/// storage 3, the dumped offset), so a different script's worker with the
/// same slot byte contributes nothing.
fn latch_hit<S: Source>(src: &S, w: u32, var: u32, off: u32) -> Option<bool> {
    let hdr = rd_u32(src, w + worker::HEADER)?;
    let blk = rd_u32(src, w + worker::BLOCK)?;
    let table = rd_u32(src, hdr.wrapping_add(header::VARS))?.wrapping_add(blk);
    let word = rd_u32(src, table.wrapping_add(var.wrapping_mul(var::SIZE)))?;
    if var::kind(word) != var::I32 || var::storage(word) != 3 || var::offset(word) != off {
        return None;
    }
    // The latch must lie inside this worker's own private data. A block's workers share one variable table, so a
    // worker that never runs the hit code passes the check above as well. m255's worker 1 and m202's worker 0
    // have no private data (length 0): they get no bytes of their own, `AtelSetMyWorkAdrs` clears nothing, and
    // their `+0xb8` is where the next worker's slice starts (past the whole area for the last worker). An `i32`
    // there is the next copy's latch, or memory outside the area (B522 review: the fourth copy's worker 1 read
    // past the end, so every battle began with bit 4 of `hit_mask` set and slot 24 counted as already hit).
    if rd_u32(src, hdr.wrapping_add(HEADER_PRIV_LEN))? < off + 4 {
        return None;
    }
    let base = rd_u32(src, w + 0xb8)?;
    if base == 0 {
        return None;
    }
    rd_u32(src, base.wrapping_add(off)).map(|v| v != 0)
}

fn rd_u8<S: Source>(src: &S, addr: u32) -> Option<u8> {
    if addr == 0 {
        return None;
    }
    let mut b = [0u8; 1];
    src.read(addr, &mut b).then_some(b[0])
}

/// The 5-bit already-hit mask for slots 20..24, read live from each urn
/// worker's storage-3 latch exactly as `AtelGetRealVarAdrs` resolves it in
/// battle (see [`latch_hit`]). A worker is matched to its battle slot by
/// the battle-actor byte at `w+0xc0` (`MsAtelChrInit` stamps 20..27 for
/// monster workers; 0xff = none) — monster workers are not bound through
/// `BIND_PC`. m202's latch lives in its worker 1 (v4), m255's in worker 0
/// (v8); descriptors are verified per worker, so only those contribute.
/// Unmapped/zero workers contribute no bit. Both workers of an urn carry the slot byte (`MsAtelChrInit`
/// stamps the workers of signals `0x3d`, `4` and `0x40`), so the private-data check in [`latch_hit`] is
/// what leaves only the worker that owns the latch: m202's worker 1 (length 0x1c) and each m255's worker 0
/// (length 0x18); the others have length 0.
fn hit_mask<S: Source>(src: &S, c: u32) -> u32 {
    let count: u32 = rd_u32(src, c + ctrl::WORKERS).map(|v| v & 0xffff).unwrap_or(0);
    let Some(work_base) = rd_u32(src, c + ctrl::WORK) else { return 0 };
    if work_base == 0 || count == 0 || count > 256 {
        return 0;
    }
    let classes = Classes {
        actors: rd_u32(src, c + ctrl::ACTORS).map(|v| (v & 0xffff) as u16).unwrap_or(0),
        c5b8: rd_u32(src, c + ctrl::CLASS_5B8).map(|v| (v & 0xffff) as u16).unwrap_or(0),
        c558: rd_u32(src, c + ctrl::CLASS_558).map(|v| (v & 0xffff) as u16).unwrap_or(0),
        c2e8: rd_u32(src, c + ctrl::CLASS_2E8).map(|v| (v & 0xffff) as u16).unwrap_or(0),
    };
    if classes.actors > count as u16
        || u32::from(classes.actors)
            < u32::from(classes.c5b8) + u32::from(classes.c558) + u32::from(classes.c2e8)
    {
        return 0;
    }
    let mut mask = 0u32;
    for i in 0..count {
        #[allow(clippy::cast_possible_wrap)]
        let w = work_base.wrapping_add(worker_offset(i as i32, classes));
        let Some(slot) = rd_u8(src, w + worker::BATTLE_ID).map(u32::from) else { continue };
        if !(FIRST_URN_SLOT..FIRST_URN_SLOT + URN_COUNT as u32).contains(&slot) {
            continue;
        }
        // m202's hit latch is worker1 v4; m255's is worker0 v8. Both workers of an urn carry the slot byte;
        // latch_hit takes the latch only from the worker whose private data holds it.
        let (var, off) = if slot == FIRST_URN_SLOT {
            (M202_HIT_VAR, M202_HIT_OFFSET)
        } else {
            (M255_HIT_VAR, M255_HIT_OFFSET)
        };
        if latch_hit(src, w, var, off) == Some(true) {
            mask |= 1u32 << (slot - FIRST_URN_SLOT);
        }
    }
    mask
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    /// A small fake memory: byte at an address, sparse.
    struct Fake(HashMap<u32, u8>);

    impl Fake {
        fn new() -> Self {
            Fake(HashMap::new())
        }
        fn write(&mut self, addr: u32, bytes: &[u8]) {
            for (i, &b) in bytes.iter().enumerate() {
                self.0.insert(addr + i as u32, b);
            }
        }
        fn w32(&mut self, addr: u32, v: u32) {
            self.write(addr, &v.to_le_bytes());
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, o) in out.iter_mut().enumerate() {
                let Some(&b) = self.0.get(&(addr + i as u32)) else { return false };
                *o = b;
            }
            true
        }
    }

    const STORAGE1: u32 = 0x0113_4570;
    const WORK_BASE: u32 = 0x0200_0000;
    const BLK: u32 = 0x0210_0000;

    fn urn_memory(pick: i32, outcome: i32) -> Fake {
        let mut f = Fake::new();
        let ctrl = CTRL_WORKS + MONSTER_CTRL * ffx_script::vm::ctrl::SIZE;
        f.w32(ctrl + ffx_script::vm::ctrl::STORAGE1, STORAGE1);
        f.w32(STORAGE1 + PICK_OFFSET, pick as u32);
        f.w32(STORAGE1 + OUTCOME_OFFSET, outcome as u32);
        f
    }

    #[test]
    fn right_slot_is_the_real_urn_unless_pick_is_zero() {
        assert_eq!(right_slot(SCENE_NAGI05_06, 1), Some(20));
        assert_eq!(right_slot(SCENE_NAGI05_06, 2), Some(20));
        assert_eq!(right_slot(SCENE_NAGI05_50, 3), Some(20));
        assert_eq!(right_slot(SCENE_NAGI05_50, 4), Some(20));
        assert_eq!(right_slot(SCENE_NAGI05_06, 0), Some(21), "pick 0 makes the real urn the trap: a copy is right");
        assert_eq!(right_slot(SCENE_NAGI05_06, 5), None, "never guess outside 0..4");
        assert_eq!(right_slot(SCENE_NAGI05_06, -1), None);
        assert_eq!(right_slot(0x01A2_0000, 2), None, "Evrae's airship and other battles are off");
        assert_eq!(right_slot(0x01B4_0000, 1), None, "Evrae Altana's m255 copies are off");
        assert_eq!(right_slot(0, 1), None, "the field is off");
    }

    #[test]
    fn read_reads_the_shared_storage_of_urn_battles() {
        let f = urn_memory(2, 100);
        let r = read(&f, SCENE_NAGI05_06, true);
        assert_eq!(r, Record { known: 1, scene: SCENE_NAGI05_06, pick: 2, outcome: 100, hit_mask: 0 });

        let f = urn_memory(0, 8);
        let r = read(&f, SCENE_NAGI05_50, true);
        assert_eq!(r, Record { known: 1, scene: SCENE_NAGI05_50, pick: 0, outcome: 8, hit_mask: 0 });
    }

    #[test]
    fn read_is_unknown_outside_urn_battles_and_on_unmapped_memory() {
        let f = urn_memory(2, 100);
        assert_eq!(read(&f, SCENE_NAGI05_06, false), Record::default(), "outside battle");
        assert_eq!(read(&f, 0x01A2_0000, true), Record::default(), "another battle (Evrae)");
        assert_eq!(read(&f, 0, true), Record::default(), "no scene");
        assert_eq!(read(&Fake::new(), SCENE_NAGI05_06, true), Record::default(), "unmapped storage pointer");
        let mut no_ptr = urn_memory(1, 100);
        no_ptr.w32(CTRL_WORKS + MONSTER_CTRL * ffx_script::vm::ctrl::SIZE + ffx_script::vm::ctrl::STORAGE1, 0);
        assert_eq!(read(&no_ptr, SCENE_NAGI05_06, true), Record::default(), "storage 1 not set up");
    }

    #[test]
    fn right_slot_picks_lowest_living_unhit_copy_on_pick_zero_and_clears_when_hit() {
        // pick 0, slot 21 gone: lowest living copy wins.
        assert_eq!(right_slot_pick(0, 0, &[20, 22, 23, 24]), Some(22));
        // pick 0, slot 21 already hit: next un-hit copy.
        assert_eq!(right_slot_pick(0, 0b00010, &[20, 21, 22, 23, 24]), Some(22));
        // pick != 0, real urn already hit: the best remaining un-hit copy (B522: copies pay Bingo! too).
        assert_eq!(right_slot_pick(2, 0b00001, &[20, 21, 22, 23, 24]), Some(21));
        // Owner lines: pick 4 with mask 17/29 -> slot 21; mask 31 -> nothing.
        assert_eq!(right_slot_pick(4, 17, &[20, 21, 22, 23, 24]), Some(21));
        assert_eq!(right_slot_pick(4, 29, &[20, 21, 22, 23, 24]), Some(21));
        assert_eq!(right_slot_pick(4, 31, &[20, 21, 22, 23, 24]), None);
        // pick != 0, real urn un-hit: slot 20.
        assert_eq!(right_slot_pick(2, 0b11110, &[20, 21, 22, 23, 24]), Some(20));
        // Every non-trap urn hit: nothing. Trap is never badged.
        assert_eq!(right_slot_pick(1, 0b11101, &[20, 21, 22, 23, 24]), None);
        assert_eq!(right_slot_pick(0, 0b11111, &[20, 21, 22, 23, 24]), None);
        // Out-of-range pick / trap-only living: nothing.
        assert_eq!(right_slot_pick(5, 0, &[20, 21, 22, 23, 24]), None);
        assert_eq!(right_slot_pick(3, 0, &[23]), None);
    }

    /// The private data of worker `i` of an urn battle (its header's `+0x10`): the scripts' own headers.
    const PRIV_LEN: [u32; 10] = [0, 0x1c, 0x18, 0, 0x18, 0, 0x18, 0, 0x18, 0];
    /// Where `AtelBattleSetUp` puts worker `i`'s slice: in worker order, each as long as its private data
    /// rounded up to 16 bytes, so a worker without private data starts where the next one does (and the last
    /// one where the area ends).
    const SLICE: [u32; 10] = [0, 0, 0x20, 0x40, 0x40, 0x60, 0x60, 0x80, 0x80, 0xa0];
    const AREA: u32 = 0x0230_0000;
    const HDRS: u32 = 0x0240_0000;

    /// The ten workers of an urn battle as the game sets them up: slot 20's m202 (worker 0 with no private
    /// data, worker 1 with the hit latch `v4`), then four m255 (worker 0 with the hit latch `v8`, worker 1
    /// with no private data). One variable table for the block, so every worker's `v4` and `v8` have the
    /// latches' descriptors; `MsAtelChrInit` stamps both workers of an urn with its slot.
    fn urn_workers(f: &mut Fake) {
        let ctrl = CTRL_WORKS + MONSTER_CTRL * ffx_script::vm::ctrl::SIZE;
        f.w32(ctrl + ffx_script::vm::ctrl::ACTORS, 10);
        f.w32(ctrl + ffx_script::vm::ctrl::WORKERS, 10);
        f.w32(ctrl + ffx_script::vm::ctrl::CLASS_5B8, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::CLASS_558, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::CLASS_2E8, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::VAR_ADDRESS, 0x0087_56b0);
        f.w32(ctrl + ffx_script::vm::ctrl::WORK, WORK_BASE);
        for i in 0..10u32 {
            let w = WORK_BASE + i * 0xb58;
            let hdr = HDRS + i * 0x40;
            f.w32(w + 0xb8, AREA + SLICE[i as usize]);
            f.write(w + ffx_script::vm::worker::BATTLE_ID, &[(FIRST_URN_SLOT + i / 2) as u8]);
            f.w32(w + ffx_script::vm::worker::HEADER, hdr);
            f.w32(w + ffx_script::vm::worker::BLOCK, BLK);
            f.w32(hdr + ffx_script::vm::header::VARS, 0x40); // the block's variable table, at BLK + 0x40
            f.w32(hdr + HEADER_PRIV_LEN, PRIV_LEN[i as usize]);
        }
        // m202 worker1 v4 = (i32, storage 3, +0x10); m255 worker0 v8 = (i32, storage 3, +0xc).
        f.w32(BLK + 0x40 + 4 * ffx_script::vm::var::SIZE, (5u32 << 28) | (3 << 25) | 0x10);
        f.w32(BLK + 0x40 + 8 * ffx_script::vm::var::SIZE, (5u32 << 28) | (3 << 25) | 0x0c);
    }

    #[test]
    fn read_builds_hit_mask_from_worker_latches() {
        let mut f = urn_memory(2, 100);
        urn_workers(&mut f);
        // Latches: slot 20 (worker 1 of m202) and slot 22 (worker 0 of the second m255) hit.
        f.w32(AREA + 0x10, 1);
        f.w32(AREA + 0x40 + 0xc, 1);
        let r = read(&f, SCENE_NAGI05_06, true);
        assert_eq!(r.hit_mask, 0b00101, "slots 20 and 22 already hit");
        assert_eq!(r.pick, 2);
        // The other three latches: slots 21, 23 and 24 are the three other m255 worker 0s.
        f.w32(AREA + 0x20 + 0xc, 1);
        f.w32(AREA + 0x60 + 0xc, 1);
        f.w32(AREA + 0x80 + 0xc, 1);
        assert_eq!(read(&f, SCENE_NAGI05_06, true).hit_mask, 0b11111, "every urn hit");
    }

    /// B522 review: before the private-data check, a worker without private data was read too, and its `+0xb8`
    /// is the next worker's slice (the end of the area for the last one): each copy's worker 1 read the next
    /// copy's latch and the fourth copy's worker 1 read past the area, so every live battle began with
    /// `hit_mask` 16 (the first line of the owner's logs and of the lane's runs) and slot 24 was never badged.
    #[test]
    fn hit_mask_reads_only_the_worker_that_owns_the_latch() {
        let mut f = urn_memory(4, 100);
        urn_workers(&mut f);
        // Nothing hit; the words past the last slice are whatever the heap held.
        f.w32(AREA + 0xa0 + 0xc, 0x0113_4570);
        assert_eq!(read(&f, SCENE_NAGI05_06, true).hit_mask, 0, "no urn hit: no bit, whatever lies past the area");

        // Slot 22 (worker 4) hit: its bit alone, though the first m255's worker 1 (worker 3) points at the
        // same slice.
        f.w32(AREA + 0x40 + 0xc, 1);
        assert_eq!(read(&f, SCENE_NAGI05_06, true).hit_mask, 0b00100, "a hit on slot 22 is not a hit on slot 21");

        // Slot 24 (worker 8) hit: its bit alone (the third m255's worker 1, worker 7, points there too).
        f.w32(AREA + 0x80 + 0xc, 1);
        assert_eq!(read(&f, SCENE_NAGI05_06, true).hit_mask, 0b10100, "a hit on slot 24 is not a hit on slot 23");

        // Slot 20 (m202's worker 1) hit: m202's worker 0 points at that slice too and adds nothing.
        f.w32(AREA + 0x10, 1);
        assert_eq!(read(&f, SCENE_NAGI05_06, true).hit_mask, 0b10101, "slots 20, 22 and 24");

        // A worker whose private data stops short of the variable does not own it either: with 0x10 bytes,
        // m202's worker 1 no longer covers v4 at +0x10.
        f.w32(HDRS + 0x40 + HEADER_PRIV_LEN, 0x10);
        assert_eq!(read(&f, SCENE_NAGI05_06, true).hit_mask, 0b10100, "the latch lies past the worker's private data");
    }
}
