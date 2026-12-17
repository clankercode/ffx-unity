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
// Rule: the right urn is the real urn slot 20 when pick != 0; when pick == 0 the real urn is the trap, so the
// lowest living un-hit copy (21..24, never the trap) is right. A second hit on any urn is always Wrong!
// (m202 e3 l28 / m255 e3 l28 on their already-hit latches), so once the right urn has been hit it is spent:
// slot 20 simply clears; on pick 0 the badge moves to the next un-hit copy. A pick outside 0..4, or every
// non-trap urn already hit, shows nothing. The per-urn hit latches are read live into `hit_mask`
// (m202 worker1 v4 = storage3+0x10; m255 worker0 v8 = storage3+0xc); nothing is written to the game.

use ffx_battle::actor::ACTOR_SIZE;
use ffx_battle::actor::bridge::CHR_TOP;
use ffx_script::vm::{Classes, ctrl, header, worker, worker_offset};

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
/// Battle slots of the five urns (slot 20 is m202; 21..24 are m255).
pub const FIRST_URN_SLOT: u32 = 20;
pub const URN_COUNT: usize = 5;

/// Whether `scene` is one of the two Magic Urn formations.
#[must_use]
pub fn is_urn_scene(scene: u32) -> bool {
    scene == SCENE_NAGI05_06 || scene == SCENE_NAGI05_50
}

/// The right urn's battle slot for a `pick` (0..4), the 5-bit `hit_mask` (bit k = slot 20+k already hit) and
/// the living urn `slots`: slot 20 when pick is 1..4 and it is alive and un-hit; the lowest living un-hit copy
/// 21..24 when pick == 0; `None` outside 0..4, when the would-be right urn is dead/gone or already hit (a second
/// hit is always Wrong!: slot 20 clears rather than moving to a copy, since only the real urn pays the rare prize
/// table), or when every non-trap urn is hit/gone. The trap slot (20+pick) is never returned.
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
    if pick == 0 {
        (FIRST_URN_SLOT + 1..FIRST_URN_SLOT + URN_COUNT as u32).find(|&s| alive_unhit(s))
    } else if alive_unhit(FIRST_URN_SLOT) {
        Some(FIRST_URN_SLOT)
    } else {
        None
    }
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

/// The 5-bit already-hit mask for slots 20..24, read live from each urn worker's storage-3 latch exactly as
/// `AtelGetRealVarAdrs` resolves storage 3 (ctrl `VAR_ADDRESS` callback 0: header `STORAGE3` + offset +
/// block). A worker is matched to its battle slot through its bound character (`BIND_PC` == `MsGetChr(slot)`,
/// as `AtelFindActorByChar` does); with a `VAR_ADDRESS` callback set the latch address can't be resolved
/// read-only, so that urn contributes no bit. Unmapped/zero workers contribute no bit.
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
    // Storage 3 goes through the ctrl's VAR_ADDRESS callback when set: can't call it read-only.
    if rd_u32(src, c + ctrl::VAR_ADDRESS).unwrap_or(0) != 0 {
        return 0;
    }
    // Slots 20..24 are all < 0x1f, so MsGetChr(slot) is always an Actor record: CHR_TOP + slot*ACTOR_SIZE.
    let Some(chr_top) = rd_u32(src, CHR_TOP.sym) else { return 0 };
    if chr_top == 0 {
        return 0;
    }
    let mut mask = 0u32;
    for i in 0..count {
        #[allow(clippy::cast_possible_wrap)]
        let w = work_base.wrapping_add(worker_offset(i as i32, classes));
        let Some(bound) = rd_u32(src, w + worker::BIND_PC) else { continue };
        if bound == 0 {
            continue;
        }
        // Which urn slot is this worker bound to? (AtelFindActorByChar matches BIND_PC == MsGetChr(slot).)
        let Some(urn_slot) = (FIRST_URN_SLOT..FIRST_URN_SLOT + URN_COUNT as u32)
            .find(|&s| chr_top.wrapping_add(s * ACTOR_SIZE) == bound)
        else {
            continue;
        };
        let latch_offset = if urn_slot == FIRST_URN_SLOT { M202_HIT_OFFSET } else { M255_HIT_OFFSET };
        let (Some(hdr_rel), Some(blk)) = (rd_u32(src, w + worker::HEADER), rd_u32(src, w + worker::BLOCK)) else { continue };
        if blk == 0 {
            continue;
        }
        let Some(s3_base_rel) = rd_u32(src, blk.wrapping_add(hdr_rel).wrapping_add(header::STORAGE3)) else { continue };
        let at = blk.wrapping_add(s3_base_rel).wrapping_add(latch_offset);
        if rd_u32(src, at).is_some_and(|v| v != 0) {
            mask |= 1u32 << (urn_slot - FIRST_URN_SLOT);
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
    const S3_BASE: u32 = 0x0220_0000;
    const CHR_TOP: u32 = 0x0230_0000;
    const CHR_TOP_ADDR: u32 = 0x0113_34d4;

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
        // pick != 0, real urn already hit: cleared (a second hit is always Wrong!).
        assert_eq!(right_slot_pick(2, 0b00001, &[20, 21, 22, 23, 24]), None);
        // pick != 0, real urn un-hit: slot 20.
        assert_eq!(right_slot_pick(2, 0b11110, &[20, 21, 22, 23, 24]), Some(20));
        // Every non-trap urn hit: nothing. Trap is never badged.
        assert_eq!(right_slot_pick(1, 0b11101, &[20, 21, 22, 23, 24]), None);
        assert_eq!(right_slot_pick(0, 0b11111, &[20, 21, 22, 23, 24]), None);
        // Out-of-range pick / trap-only living: nothing.
        assert_eq!(right_slot_pick(5, 0, &[20, 21, 22, 23, 24]), None);
        assert_eq!(right_slot_pick(3, 0, &[23]), None);
    }

    #[test]
    fn read_builds_hit_mask_from_worker_latches() {
        let mut f = urn_memory(2, 100);
        // ctrl 3 classes + base
        let ctrl = CTRL_WORKS + MONSTER_CTRL * ffx_script::vm::ctrl::SIZE;
        f.w32(ctrl + ffx_script::vm::ctrl::ACTORS, 8);
        f.w32(ctrl + ffx_script::vm::ctrl::WORKERS, 8);
        f.w32(ctrl + ffx_script::vm::ctrl::CLASS_5B8, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::CLASS_558, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::CLASS_2E8, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::VAR_ADDRESS, 0);
        f.w32(ctrl + ffx_script::vm::ctrl::WORK, WORK_BASE);
        // battler addr for slot 20
        f.w32(CHR_TOP_ADDR, CHR_TOP);
        // workers: index 0 = m202 worker1 latch v4 s3+0x10; indices 1..4 = m255 v8 s3+0xc
        // header per worker: rel to block. Put headers at HDR_BASE + i*0x40, blocks share BLK.
        // worker i: HEADER field value = header offset rel to block? Code: base = read(header+STORAGE3); addr = base+off+block
        // So header content lives at blk + header_offset. Set worker.HEADER = i*0x40 (rel), BLK same for all.
        for i in 0..5u32 {
            let w = WORK_BASE + i * 0xb58;
            f.w32(w + ffx_script::vm::worker::HEADER, i * 0x40);
            f.w32(w + ffx_script::vm::worker::BLOCK, BLK);
            f.w32(w + ffx_script::vm::worker::BIND_PC, CHR_TOP + (20 + i) * 0xf90);
            // storage3 base in header (blk + i*0x40 + STORAGE3) -> S3_BASE + i*0x100
            f.w32(BLK + i * 0x40 + ffx_script::vm::header::STORAGE3, S3_BASE + i * 0x100);
            // also give it a var table entry so descriptor path works if used: skip (resolved directly)
        }
        // latch values: slot20 hit=1, slot22 hit=1 (final address = BLK + s3_base_rel + latch)
        f.w32(BLK + S3_BASE + 0x10, 1);
        f.w32(BLK + S3_BASE + 2 * 0x100 + 0x0c, 1);
        let r = read(&f, SCENE_NAGI05_06, true);
        assert_eq!(r.hit_mask, 0b00101, "slots 20 and 22 already hit");
        assert_eq!(r.pick, 2);
    }
}
