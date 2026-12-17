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
// Rule: the right urn is the real urn slot 20 when pick != 0; when pick == 0 the real urn is the trap, so a copy
// (slot 21) is right. A pick outside 0..4 is not known: no right urn.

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
}

/// Whether `scene` is one of the two Magic Urn formations.
#[must_use]
pub fn is_urn_scene(scene: u32) -> bool {
    scene == SCENE_NAGI05_06 || scene == SCENE_NAGI05_50
}

/// The right urn's battle slot for an urn battle's `pick`: the real urn slot 20 when the pick is 1..4, copy slot 21
/// when pick == 0 (the real urn is the trap); `None` outside 0..4 or for a non-urn scene.
/// Kept as the model's documented rule (the Lua helper applies it; native only reads the pick).
#[allow(dead_code)]
#[must_use]
pub fn right_slot(scene: u32, pick: i32) -> Option<u32> {
    if !is_urn_scene(scene) {
        return None;
    }
    match pick {
        0 => Some(21),
        1..=4 => Some(20),
        _ => None,
    }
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
    Record { known: 1, scene, pick, outcome }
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
        assert_eq!(r, Record { known: 1, scene: SCENE_NAGI05_06, pick: 2, outcome: 100 });

        let f = urn_memory(0, 8);
        let r = read(&f, SCENE_NAGI05_50, true);
        assert_eq!(r, Record { known: 1, scene: SCENE_NAGI05_50, pick: 0, outcome: 8 });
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
}
