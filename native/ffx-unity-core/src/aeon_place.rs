// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B576 (battle-leftovers): every aeon stands on one of its stage's aeon spots.
//!
//! `MsSetRamChrData` (`0x0079c110`, ffx-battle save_param.rs) gives each aeon
//! actor (8-0x11) battle place kind 4 (`+0x4fd`) with index `i - 8`
//! (`+0x4fe`): Valefor 0 ... the Magus Sisters 7, 8 and 9. The stage's
//! battle-position file (`POS_FILE`, `0x0112a9b0`) holds a kind-4 table per
//! group with its own count (record `+5`, table at `+0x18`). `MsBtlGetPos`
//! (pos.rs `locate`) refuses an index past that count, so the aeon's place
//! reads as nothing: the aeon stands at the stage's origin, and the
//! summoner's spot (kinds 12-14, `summoner_pos`, the mean of the Sisters'
//! places for the Sisters) is taken from there. On a stage whose table is
//! shorter than ten (the owner's Sanctuary Keeper fight, stage 68: seven
//! entries) the Sisters stand at the origin, about 1600 units from the
//! party, and Yuna's exit walk heads there: "Yuna runs away forever"
//! (report mtgz08, build 202). A stage whose origin happens to lie near the
//! party (stage 41: four entries) hides the same fault.
//!
//! The fix covers every aeon on every stage at once: after
//! `MsSetRamChrData`, any aeon whose kind-4 index is outside its group's
//! table is given [`remap`]'s index inside it. An index the table holds is
//! never touched, so every aeon that already stood on its spot is
//! unchanged. Logged once per battle set-up that changes something.

use ffx_battle::actor::bridge::ms_get_chr;
use ffx_battle::pos::bridge::POS_FILE;
use ffx_bridge::Mem;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `MsSetRamChrData()` (`0x0079c110`): every actor's defaults, the aeons'
/// battle places among them.
pub const MS_SET_RAM_CHR_DATA: u32 = 0x0079_c110;

/// The first and one past the last aeon actor.
const AEONS: std::ops::Range<u32> = 8..0x12;

/// Battle place kind 4: an aeon's spot.
const KIND_AEON: u8 = 4;

/// The index aeon place `index` should use in a kind-4 table of `count`
/// spots, or `None` to leave it (it is in the table, or there is no table
/// to move it into). An index past the end wraps (`index % count`): the
/// three Sisters (7, 8, 9) get indices of their own whenever the stage has
/// three or more.
///
/// Aeons now share indices: a wrapped Sister with the aeon whose spot it is,
/// and Sisters 8 and 9 on a two-spot stage. A stage may also map several
/// indices to one position (Keeper: 0, 1 and 2 are the same spot, where the
/// three Sisters and Ifrit all stand). The game reads a place by actor, so
/// nothing picks the wrong aeon; only `actor_at` (a debug lookup the other
/// way round, first match wins) can. Pure: tested below.
#[must_use]
pub fn remap(index: i32, count: i32) -> Option<i32> {
    if count <= 0 || (0..count).contains(&index) {
        return None;
    }
    Some(index.rem_euclid(count))
}

/// One aeon place changed by [`fix_places`].
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Moved {
    pub actor: u32,
    pub group: i32,
    pub from: i32,
    pub to: i32,
    pub count: i32,
}

/// The kind-4 count of `group` in the battle-position file, or `None` when
/// the file has no such group or holds no kind-4 tables (a flat file).
fn aeon_count(mem: &impl Mem, group: i32) -> Option<i32> {
    let file: u32 = POS_FILE.get(mem);
    if file == 0 {
        return None;
    }
    let i8_at = |p: u32, o: u32| i32::from(mem.read::<i8>(p.wrapping_add(o)));
    if group < 0 || group >= i8_at(file, 1) || mem.read::<u8>(file) != 0 {
        return None;
    }
    let rec = file.wrapping_add(group.cast_unsigned() * 0x60);
    Some(i8_at(rec, 5))
}

/// Puts every aeon whose kind-4 place is outside its group's table onto a
/// spot inside it ([`remap`]); returns what it moved.
pub fn fix_places(mem: &mut impl Mem) -> Vec<Moved> {
    let mut moved = Vec::new();
    for actor in AEONS {
        let a = ms_get_chr(mem, actor);
        if mem.read::<u8>(a.wrapping_add(0x4fd)) != KIND_AEON {
            continue;
        }
        let group = i32::from(mem.read::<i8>(a.wrapping_add(0x4fc)));
        let index = i32::from(mem.read::<i8>(a.wrapping_add(0x4fe)));
        let Some(count) = aeon_count(mem, group) else { continue };
        if let Some(to) = remap(index, count) {
            mem.write(a.wrapping_add(0x4fe), to.to_le_bytes()[0]);
            moved.push(Moved { actor, group, from: index, to, count });
        }
    }
    moved
}

/// `--no-aeon-place`: the fix is off (the stage-origin aeons of before, for
/// before/after clips). Read once.
fn off() -> bool {
    static OFF: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *OFF.get_or_init(|| std::env::args_os().any(|a| a == "--no-aeon-place"))
}

/// Chains [`on_set_ram_chr_data`] onto `MsSetRamChrData`.
pub fn register(table: &mut Table) {
    assert!(
        table.chain(MS_SET_RAM_CHR_DATA, Link::Rust(on_set_ram_chr_data)),
        "missing MsSetRamChrData port {MS_SET_RAM_CHR_DATA:#x}"
    );
}

fn on_set_ram_chr_data(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if off() {
        return ret;
    }
    let moved = fix_places(&mut e.mem());
    if !moved.is_empty() {
        let list: Vec<String> =
            moved.iter().map(|m| format!("{:#x} {}->{}", m.actor, m.from, m.to)).collect();
        let (group, count) = (moved[0].group, moved[0].count);
        eprintln!(
            "ffxu aeon-place: group {group} has {count} aeon spot(s); aeon places past it moved in: {} (lane B576)",
            list.join(", ")
        );
    }
    ret
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn places_in_the_table_are_left_alone() {
        for count in 1..16 {
            for index in 0..count {
                assert_eq!(remap(index, count), None, "{index} of {count}");
            }
        }
    }

    #[test]
    fn the_sisters_past_a_short_table_get_spots_of_their_own() {
        // Sanctuary Keeper (stage 68): seven kind-4 spots, the Sisters' places 7, 8, 9
        assert_eq!([7, 8, 9].map(|i| remap(i, 7)), [Some(0), Some(1), Some(2)]);
        // stage 41: four spots; Valefor's 0 stays, the Sisters wrap
        assert_eq!(remap(0, 4), None);
        assert_eq!([7, 8, 9].map(|i| remap(i, 4)), [Some(3), Some(0), Some(1)]);
        // a one-spot stage: everybody on it
        assert_eq!([3, 7, 9].map(|i| remap(i, 1)), [Some(0); 3]);
    }

    #[test]
    fn a_stage_without_aeon_spots_is_left_alone() {
        assert_eq!(remap(7, 0), None);
        assert_eq!(remap(7, -1), None);
    }

    #[test]
    fn a_negative_place_wraps_into_the_table() {
        // `+0x4fe` is a byte: 0xff reads as -1
        assert_eq!(remap(-1, 7), Some(6));
    }

    /// A sparse memory (unwritten bytes read 0) for [`fix_places`].
    #[derive(Default)]
    struct Sparse(std::collections::HashMap<u32, u8>);
    impl Mem for Sparse {
        fn image_base(&self) -> u32 {
            ffx_bridge::IMAGE_BASE
        }
        fn read_bytes(&self, at: u32, out: &mut [u8]) {
            for (k, b) in out.iter_mut().enumerate() {
                *b = self.0.get(&at.wrapping_add(k as u32)).copied().unwrap_or(0);
            }
        }
        fn write_bytes(&mut self, at: u32, data: &[u8]) {
            for (k, &b) in data.iter().enumerate() {
                self.0.insert(at.wrapping_add(k as u32), b);
            }
        }
    }

    const FILE: u32 = 0x0200_0000;
    const TOP: u32 = 0x0300_0000;

    /// A battle as `MsSetRamChrData` leaves it: one group with `count` aeon
    /// spots, every aeon in group 0 with kind 4 and index `i - 8`.
    fn battle(count: i8) -> Sparse {
        let mut m = Sparse::default();
        POS_FILE.set(&mut m, FILE);
        ffx_battle::actor::bridge::CHR_TOP.set(&mut m, TOP);
        m.write(FILE, 0u8); // not flat
        m.write(FILE + 1, 1i8); // one group
        m.write(FILE + 5, count);
        for i in AEONS {
            let a = ms_get_chr(&m, i);
            m.write(a + 0x4fc, 0u8);
            m.write(a + 0x4fd, KIND_AEON);
            m.write(a + 0x4fe, (i - 8) as u8);
        }
        m
    }

    fn places(m: &Sparse) -> Vec<i8> {
        AEONS.map(|i| m.read::<i8>(ms_get_chr(m, i) + 0x4fe)).collect()
    }

    #[test]
    fn keeper_the_sisters_move_onto_the_stage_and_nobody_else_moves() {
        // the owner's report (mtgz08): Sanctuary Keeper's stage has 7 aeon spots
        let mut m = battle(7);
        let moved = fix_places(&mut m);
        assert_eq!(places(&m), [0, 1, 2, 3, 4, 5, 6, 0, 1, 2]);
        assert_eq!(moved.iter().map(|m| (m.actor, m.from, m.to)).collect::<Vec<_>>(), [(0xf, 7, 0), (0x10, 8, 1), (0x11, 9, 2)]);
    }

    #[test]
    fn a_stage_with_ten_spots_is_untouched() {
        let mut m = battle(12);
        assert!(fix_places(&mut m).is_empty());
        assert_eq!(places(&m), [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]);
    }

    #[test]
    fn party_members_and_other_kinds_are_never_touched() {
        let mut m = battle(2);
        let a = ms_get_chr(&m, 9);
        m.write(a + 0x4fd, 3u8); // an aeon actor holding a party place (not kind 4)
        fix_places(&mut m);
        assert_eq!(m.read::<i8>(a + 0x4fe), 1);
        // and no position file: nothing moves
        let mut m = battle(2);
        POS_FILE.set(&mut m, 0);
        assert!(fix_places(&mut m).is_empty());
    }

    #[test]
    fn the_hook_is_on_the_games_port() {
        let mut table = ffx_host::ports::table();
        register(&mut table);
        assert!(table.get(MS_SET_RAM_CHR_DATA).is_some());
    }
}
