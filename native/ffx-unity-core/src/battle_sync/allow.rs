// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B606, mp-battle-drive).

//! Whether a command from another game is one the game's own menu could have given this actor, now.
//!
//! The game trusts its menu: a block with a wrong ID or target can hang it, end it or spend the party's gil. So this is
//! a list of what may be, taken from the menu's own steps (`TOCheckBtlCommandUse`, `MsGetSaveWindow`, the
//! `TOBtlMakeTarget*Bit`, `TOControlMsSetMenuCommand`), and everything else is refused.
//!
//! **The same answer in every game.** Only what the battle and its save block hold is read. Not read: the menu's own
//! state (`MsGetSaveItemNum` leaves out the item this game's menu has in hand) and the debug switches (which
//! `MsCheckUseCommand` asks), as they are one game's own.
//!
//! **The block** (0x48 bytes): `+0` the actor, `+3` how many entries, then three entries of 0x10 bytes from `+8`: two
//! IDs (0xff none) and at `+8` the targets, a bit for each slot. An entry is a command alone, or the command that opened
//! the last window and what was picked in it. The entries past the count are not looked at, as the game reads none; but in
//! the plain command, which has none, all are zero: there the game still reads the first one's IDs (Mimic, the turn order).
//!
//! **The first list.** Most menus list what the actor has learned. A battle's script can write an actor's first list
//! itself (natives `0x70f1` and `0x70f2` clear and fill it): the Magus Sisters' menus are made so before each of their
//! turns, of commands their records say nothing of. So what stands in that list now is the actor's too ([`listed`]). The
//! script runs in every game of the battle, so the list is the same in all.
//!
//! **A monster's command.** The game has no menu for one, so each implementation has its own, and they fill the targets
//! differently: ours as the cursor would, the desktop mod's and the web version's by a rule of their own ([`offhand`]). All
//! play the same bytes, whoever chose, so both forms are taken as they come.

use ffx_battle::ability::bridge::{PARTY_EXTRA, ms_get_chr_command_flag};
use ffx_battle::actor::bridge::{
    ms_get_chr, ms_get_chr_cursor_flag, ms_get_chr_event_flag, ms_get_chr_group, ms_get_chr_stat_death,
    ms_get_ram_chr_megas, ms_get_ram_chr_monster,
};
use ffx_battle::command::bridge::{ms_get_command_mp, record};
use ffx_battle::damage::bridge::ms_get_ram_chr_summon;
use ffx_battle::menu::bridge::{CHR_LISTS_SIZE, SKIP_ON};
use ffx_battle::minor::bridge::ms_chr_unable_to_act;
use ffx_battle::misc::bridge::ITEM_MEM2;
use ffx_battle::save::bridge::{EQUIPMENT, ITEM_COUNTS, ITEM_IDS, ms_get_gil};
use ffx_battle::save::{ITEM_SLOTS, item_count};
use ffx_bridge::Mem;
use ffx_kernel::bridge::{COMMAND, ITEM, MON_MAGIC1, MON_MAGIC2};

use super::commands::BLOCK;

/// Why a command is not one the actor could have been given (`FFXU_BATTLE_UNFIT_*`).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
#[repr(u32)]
pub enum Unfit {
    /// Bytes the menu never sets, or another number of entries than the command has.
    Shape = 1,
    /// The actor does not have this command, or cannot use it in this battle.
    Command = 2,
    /// Not enough MP or overdrive, or silenced.
    Cost = 3,
    /// What goes with the command is not there: the item, the character, the aeon, the weapon.
    Argument = 4,
    /// Targets the command cannot be given now.
    Target = 5,
    /// Gil for a command that takes none, or more than the party has.
    Gil = 6,
}

/// No ID.
const NONE: u16 = 0xff;
const SWITCH: u16 = 0x3002;
/// Its gil window goes up to this, the others' to all the party has.
const BRIBE: u16 = 0x3024;
const BRIBE_MOST: i32 = 100_000;
/// Two spells, each with its own targets.
const DOUBLECAST: u16 = 0x3029;
/// Two items.
const MIX: u16 = 0x311e;
/// The three sisters, summoned as one.
const SISTERS: u16 = 0x30ff;
/// The slots of an actor's first list, at the head of its [`CHR_LISTS_SIZE`] bytes.
const FIRST_LIST: u32 = 0x14;

// A command's record: how it opens a window (u8: 8 and 0x10 do; bits 0-2 set: it stands in the first list), the window
// it opens, the list it stands in, what it targets (u16), its flags (u32), the overdrive it takes (u8).
const CLASS: u32 = 0x16;
const WINDOW: u32 = 0x17;
const LIST: u32 = 0x18;
const TARGETS: u32 = 0x1a;
const FLAGS: u32 = 0x1c;
const OVERDRIVE: u32 = 0x26;
/// [`FLAGS`]: usable in battle; an item of the Use command, not of Item; magic, which silence stops.
const IN_BATTLE: u32 = 2;
const BY_USE: u32 = 0x400;
const MAGIC: u32 = 0x2_0000;

struct Entry {
    ids: [u16; 2],
    targets: u32,
}

/// Whether `block` with `gil` may be given to the game as its actor's command at this menu point. The plain command (the
/// actor and nothing else) always may.
pub(super) fn check(mem: &mut impl Mem, block: &[u8; BLOCK], gil: i32) -> Result<(), Unfit> {
    let clear = |from: usize, to: usize| block[from..to].iter().all(|&b| b == 0);
    let count = usize::from(block[3]);
    // the game hangs on another second byte, and keeps its own marks in the others
    if count > 3 || !clear(1, 3) || !clear(4, 8) || !clear(0x38, BLOCK) || (count == 0 && !clear(8, 0x38)) {
        return Err(Unfit::Shape);
    }
    let mut entries = Vec::with_capacity(count);
    for at in (8..).step_by(0x10).take(count) {
        if !clear(at + 4, at + 8) || !clear(at + 0xc, at + 0x10) {
            return Err(Unfit::Shape);
        }
        let id = |o: usize| u16::from_le_bytes([block[at + o], block[at + o + 1]]);
        let targets = u32::from_le_bytes([block[at + 8], block[at + 9], block[at + 10], block[at + 11]]);
        entries.push(Entry { ids: [id(0), id(2)], targets });
    }
    let actor = u32::from(block[0]);
    let most = match entries.split_first() {
        None => 0,
        Some((first, [])) if ms_get_ram_chr_monster(actor) != 0 => own_move(mem, actor, first)?,
        Some(_) if ms_get_ram_chr_monster(actor) != 0 => return Err(Unfit::Shape),
        Some((first, rest)) => menu_choice(mem, actor, first, rest)?,
    };
    // the game takes the gil whatever the command is
    if (0..=most).contains(&gil) { Ok(()) } else { Err(Unfit::Gil) }
}

fn byte(mem: &impl Mem, at: u32, o: u32) -> u8 {
    mem.read(at.wrapping_add(o))
}

/// The record of a command or an item the game has data for: for others its own lookup gives the table's first.
fn known(mem: &mut impl Mem, id: u16) -> Option<u32> {
    let table = match id >> 12 {
        2 => ITEM,
        3 => COMMAND,
        4 => MON_MAGIC1,
        6 => MON_MAGIC2,
        _ => return None,
    };
    let at = table.get(mem);
    if at == 0 {
        return None;
    }
    let there = (0..u32::from(mem.read::<u16>(at))).any(|k| {
        let part: [u16; 2] = mem.read(at.wrapping_add(8 + 12 * k));
        (part[0]..=part[1]).contains(&(id & 0xfff))
    });
    there.then(|| record(mem, id.into()))
}

/// Whether picking the command opens another window.
fn opens(mem: &impl Mem, record: u32) -> bool {
    matches!(byte(mem, record, CLASS) & 0xf8, 8 | 0x10)
}

/// A monster's own move: one of its record's list, or the one it makes when berserk.
fn own_move(mem: &mut impl Mem, actor: u32, entry: &Entry) -> Result<i32, Unfit> {
    let [id, second] = entry.ids;
    if ![0, NONE].contains(&second) {
        return Err(Unfit::Shape);
    }
    let data: u32 = mem.read(ms_get_chr(mem, actor).wrapping_add(0xf80));
    let own = data != 0
        && id != 0
        && ((0..16).any(|k| mem.read::<u16>(data.wrapping_add(0x50 + 2 * k)) == id)
            || mem.read::<u16>(data.wrapping_add(0x70)) == id);
    let r = known(mem, id).filter(|&r| own && !opens(mem, r)).ok_or(Unfit::Command)?;
    pay(mem, actor, r, 0)?;
    if !offhand(mem, actor, r, entry.targets) {
        aim(mem, actor, id, r, entry.targets)?;
    }
    Ok(0)
}

/// Whether these are the targets the desktop mod's own fiend menu gives a move (its `FiendMenu.Mask`, public domain; the web
/// version's are the same): the monster itself for a move without targets or on itself; all of one side who stand for a
/// move on a whole side; else one of them, for a move on a group too. For a move that raises those who are down in place
/// of those who stand. It asks neither the cursor nor the battle's script who can be picked.
fn offhand(mem: &impl Mem, actor: u32, record: u32, targets: u32) -> bool {
    let flags: u16 = mem.read(record.wrapping_add(TARGETS));
    let spread = flags >> 2 & 3;
    if flags & 1 == 0 || spread == 3 {
        return targets == 1 << actor;
    }
    let [own, other] = sides(actor);
    let slots = if flags & 2 != 0 { other } else { own };
    let there = (0..0x1c).filter(|&i| {
        let a = ms_get_chr(mem, i);
        let on = |o: u32| byte(mem, a, o) != 0;
        slots >> i & 1 != 0 && on(0xdd2) && on(0xdc8) && on(0xdcc) == (flags & 0x40 != 0)
    });
    let set = there.fold(0, |m, i| m | 1 << i);
    targets != 0 && if spread == 2 { targets == set } else { targets.is_power_of_two() && targets & set != 0 }
}

/// A party member's or an aeon's command, as the menu's windows give it; the most gil that may go with it.
fn menu_choice(mem: &mut impl Mem, actor: u32, first: &Entry, rest: &[Entry]) -> Result<i32, Unfit> {
    let [id, picked] = first.ids;
    let r = known(mem, id).filter(|_| id >> 12 == 3).ok_or(Unfit::Command)?;
    if rest.len() != usize::from([DOUBLECAST, MIX].contains(&id)) || rest.iter().any(|e| e.ids[1] != NONE) {
        return Err(Unfit::Shape);
    }
    if picked == NONE {
        // the skip button's command stands in no list, and is the actor's own
        let skip: u16 = mem.read(ms_get_chr(mem, actor).wrapping_add(0x6c8));
        if SKIP_ON.get(mem) != 0 && skip == id {
            return if first.targets == 1 << actor { Ok(0) } else { Err(Unfit::Target) };
        }
        if opens(mem, r) || !at_hand(mem, actor, id, r) {
            return Err(Unfit::Command);
        }
        pay(mem, actor, r, 0)?;
        aim(mem, actor, id, r, first.targets)?;
        return Ok(0);
    }
    if !opens(mem, r) || !offered(mem, actor, id, r) {
        return Err(Unfit::Command);
    }
    pay(mem, actor, r, 0)?;
    match byte(mem, r, WINDOW) {
        window @ (1..=4 | 0xe) => {
            let mut spent = 0;
            for (id, targets) in std::iter::once((picked, first.targets)).chain(rest.iter().map(|e| (e.ids[0], e.targets))) {
                let r = known(mem, id).filter(|_| id >> 12 == 3).ok_or(Unfit::Command)?;
                let listed = byte(mem, r, CLASS) & 7 == 0 && byte(mem, r, LIST) == window;
                if !listed || opens(mem, r) || !usable(mem, actor, id) {
                    return Err(Unfit::Command);
                }
                spent += pay(mem, actor, r, spent)?;
                aim(mem, actor, id, r, targets)?;
            }
            return Ok(0);
        }
        window @ (6 | 0x11) => {
            let r = held(mem, picked, 1)?;
            let flags: u32 = mem.read(r.wrapping_add(FLAGS));
            if flags & IN_BATTLE == 0 || (flags & BY_USE != 0) != (window == 0x11) {
                return Err(Unfit::Argument);
            }
            return aim(mem, actor, picked, r, first.targets).map(|()| 0);
        }
        // Mix takes any two items; the game chooses the targets of what they make
        0x14 => {
            let second = rest.first().map_or(NONE, |e| e.ids[0]);
            held(mem, picked, if picked == second { 2 } else { 1 })?;
            held(mem, second, 1)?;
            let [own, other] = sides(actor);
            let there = pickable(mem, own | other, 0, 0xffff);
            let within = first.targets & !there == 0 && rest.iter().all(|e| e.targets & !there == 0);
            return if within { Ok(0) } else { Err(Unfit::Target) };
        }
        // an amount of gil, then targets
        window @ (0x15 | 0x16) => {
            let gives = if window == 0x15 { 0x3121 } else { 0x3122 };
            let r = known(mem, picked).filter(|_| picked == gives).ok_or(Unfit::Command)?;
            aim(mem, actor, picked, r, first.targets)?;
            let most = if id == BRIBE { BRIBE_MOST } else { i32::MAX };
            return Ok(i32::try_from(ms_get_gil(mem)).map_or(most, |gil| gil.min(most)));
        }
        5 if summons(mem, actor, picked) => {}
        kind @ (7 | 0xf) if wears(mem, actor, picked, u8::from(kind == 0xf)) => {}
        0xa if waits_in_reserve(mem, picked) => {}
        _ => return Err(Unfit::Argument),
    }
    // these have no targets
    if first.targets == 0 { Ok(0) } else { Err(Unfit::Target) }
}

/// The actor has the command, and this battle has not taken it away.
fn usable(mem: &impl Mem, actor: u32, id: u16) -> bool {
    match ms_get_chr_command_flag(mem, actor, id.into()) {
        1 => true,
        0 => added(mem, actor, id),
        _ => false,
    }
}

/// One of the commands this battle's script gave the actor.
fn added(mem: &impl Mem, actor: u32, id: u16) -> bool {
    let a = ms_get_chr(mem, actor);
    (0..u32::from(byte(mem, a, 0x6cb)).min(4)).any(|k| mem.read::<u16>(a.wrapping_add(0x71a + 2 * k)) == id)
}

/// The command stands in the actor's first list, where a script may have put one the actor has not learned.
fn listed(mem: &impl Mem, actor: u32, id: u16) -> bool {
    let lists = ITEM_MEM2.get(mem);
    let own = lists.wrapping_add(CHR_LISTS_SIZE * actor);
    lists != 0 && (0..FIRST_LIST).any(|k| mem.read::<u16>(own.wrapping_add(2 * k)) == id)
}

/// The command can be picked without opening a window first, and this battle has not taken it away.
fn at_hand(mem: &impl Mem, actor: u32, id: u16, record: u32) -> bool {
    let learned = byte(mem, record, CLASS) & 7 != 0 && usable(mem, actor, id);
    let given = added(mem, actor, id) || listed(mem, actor, id);
    learned || given && ms_get_chr_command_flag(mem, actor, id.into()) & 2 == 0
}

/// The command can be reached in the actor's menu: it is at hand, or a window that lists it can be opened.
fn offered(mem: &mut impl Mem, actor: u32, id: u16, record: u32) -> bool {
    if id == SWITCH {
        // a button of its own, for all but aeons
        return ms_get_ram_chr_summon(mem, actor) == 0 && ms_get_chr_command_flag(mem, actor, id.into()) & 2 == 0;
    }
    if at_hand(mem, actor, id, record) {
        return true;
    }
    let list = byte(mem, record, LIST);
    usable(mem, actor, id)
        && (0x3000..0x3140).any(|by| {
            known(mem, by).is_some_and(|r| opens(mem, r) && byte(mem, r, WINDOW) == list && at_hand(mem, actor, by, r))
        })
}

/// What `MsCheckUseCommand` asks, without the debug switches: overdrive, silence, MP. The MP, on top of `spent`. Of a
/// monster only the overdrive: it pays no MP, and other games let a silenced one choose its magic, which the game itself
/// then stops in every one of them.
fn pay(mem: &mut impl Mem, actor: u32, record: u32, spent: i32) -> Result<i32, Unfit> {
    let a = ms_get_chr(mem, actor);
    let full = byte(mem, a, 0x5bc) >= byte(mem, a, 0x5bd) && mem.read::<u16>(a.wrapping_add(0x616)) & 0x400 == 0;
    if byte(mem, record, OVERDRIVE) != 0 && !full {
        return Err(Unfit::Cost);
    }
    if ms_get_ram_chr_monster(actor) != 0 {
        return Ok(0);
    }
    if byte(mem, a, 0x609) != 0 && mem.read::<u32>(record.wrapping_add(FLAGS)) & MAGIC != 0 {
        return Err(Unfit::Cost);
    }
    let mp = ms_get_command_mp(mem, actor, record);
    if mem.read::<i32>(a.wrapping_add(0x5d4)) >= spent + mp { Ok(mp) } else { Err(Unfit::Cost) }
}

/// The targets are ones the cursor offers for the command.
fn aim(mem: &impl Mem, actor: u32, id: u16, record: u32, targets: u32) -> Result<(), Unfit> {
    let flags: u16 = mem.read(record.wrapping_add(TARGETS));
    let spread = flags >> 2 & 3;
    let fits = if flags & 1 == 0 {
        targets == 0
    } else if spread == 3 {
        targets == 1 << actor
    } else {
        // bit 1: the other side; bit 5: the cursor may change sides
        let theirs = flags & 2 != 0;
        [false, true].into_iter().zip(sides(actor)).any(|(other, slots)| {
            if targets == 0 || (other != theirs && flags & 0x20 == 0) {
                return false;
            }
            let set = pickable(mem, slots, id, flags);
            match spread {
                0 => targets.is_power_of_two() && targets & set != 0,
                // a duel's team is one group (`super::duel`)
                1 if super::duel::sides(actor).is_some() => targets == set,
                1 => {
                    let group = ms_get_chr_group(mem, targets.trailing_zeros());
                    let of_group = |i: &u32| set >> i & 1 != 0 && ms_get_chr_group(mem, *i) == group;
                    targets == (0..0x1c).filter(of_group).fold(0, |m, i| m | 1 << i)
                }
                _ => targets == set,
            }
        })
    };
    if fits { Ok(()) } else { Err(Unfit::Target) }
}

/// The slots of the actor's own side and of the other: the party's (with its aeons) and the monsters', or in a duel the
/// two teams'.
fn sides(actor: u32) -> [u32; 2] {
    const PARTY: u32 = 0x3_ffff;
    const MONSTERS: u32 = 0xff0_0000;
    super::duel::sides(actor).unwrap_or(if ms_get_ram_chr_monster(actor) != 0 {
        [MONSTERS, PARTY]
    } else {
        [PARTY, MONSTERS]
    })
}

/// Those of these slots the cursor can stand on for a command with these target flags.
fn pickable(mem: &impl Mem, slots: u32, id: u16, flags: u16) -> u32 {
    (0..0x1c)
        .filter(|&i| {
            if slots >> i & 1 == 0 {
                return false;
            }
            let a = ms_get_chr(mem, i);
            let on = |o: u32| byte(mem, a, o) != 0;
            let within = on(0x10) && !on(0xdcd) && (on(0xdc8) || on(0xdca));
            let reached = match ms_get_chr_event_flag(mem, i, id.into()) {
                0 => flags & 0x400 != 0,
                1 => flags & 0x800 != 0,
                _ => false,
            };
            within
                && reached
                && ms_get_chr_cursor_flag(mem, i) == 1
                && (flags & 0x40 != 0 || ms_get_chr_stat_death(mem, i) == 0)
        })
        .fold(0, |m, i| m | 1 << i)
}

/// The record of an item the party has at least `n` of.
fn held(mem: &mut impl Mem, id: u16, n: u32) -> Result<u32, Unfit> {
    let r = known(mem, id).filter(|_| id >> 12 == 2).ok_or(Unfit::Argument)?;
    let (ids, counts) = (ITEM_IDS.ptr(mem).addr, ITEM_COUNTS.ptr(mem).addr);
    let ids: Vec<u16> = (0..ITEM_SLOTS).map(|k| mem.read(ids + 2 * k)).collect();
    let counts: Vec<u8> = (0..ITEM_SLOTS).map(|k| mem.read(counts + k)).collect();
    if item_count(&ids, &counts, id.into(), 0) >= n { Ok(r) } else { Err(Unfit::Argument) }
}

/// An aeon that can come; the sisters only as one.
fn summons(mem: &impl Mem, actor: u32, id: u16) -> bool {
    let there = |i: u32| {
        byte(mem, ms_get_chr(mem, i), 0x10) != 0
            && ms_get_ram_chr_summon(mem, i) != 0
            && ms_chr_unable_to_act(mem, i) == 0
    };
    if id == SISTERS {
        return ms_get_chr_command_flag(mem, actor, id.into()) & 2 == 0 && (0xf..0x12).all(there);
    }
    let i = u32::from(id);
    i < 0x12 && there(i) && ms_get_ram_chr_megas(mem, i) == 0
}

/// A weapon (`kind` 0) or an armor (1) of the actor's own.
fn wears(mem: &impl Mem, actor: u32, id: u16, kind: u8) -> bool {
    let Some(k) = id.checked_sub(0x5000).filter(|&k| k < 200) else { return false };
    let piece = EQUIPMENT.ptr(mem).addr + 22 * u32::from(k);
    let b = |o: u32| byte(mem, piece, o);
    b(2) != 0 && b(3) & 2 == 0 && u32::from(b(4)) == actor && b(5) == kind
}

/// A character who can be switched in.
fn waits_in_reserve(mem: &impl Mem, id: u16) -> bool {
    let i = u32::from(id);
    let named = i < 8 || (i < 0x12 && PARTY_EXTRA.get(mem).iter().any(|&p| u32::from(p) == i));
    let a = ms_get_chr(mem, i);
    named
        && byte(mem, a, 0x10) != 0
        && byte(mem, a, 0xdc8) == 0
        && byte(mem, a, 0xdcd) == 0
        && ms_chr_unable_to_act(mem, i) == 0
}

#[cfg(test)]
pub(super) mod tests {
    use super::super::tests::{fresh, game};
    use super::*;
    use ffx_battle::actor::bridge::CHR_TOP;
    use ffx_battle::misc::bridge::ITEM_MEM2;
    use ffx_battle::save::bridge::GIL;
    use ffx_host::exec::Exec;

    /// Spare mapped places in the image, for the actors, the command tables, a monster's record and the menu lists.
    const ACTORS: u32 = 0x0220_0000;
    const TABLES: u32 = 0x0222_0000;
    const MOVES: u32 = 0x0224_0000;
    const LISTS: u32 = 0x0225_0000;

    fn put(e: &Exec, actor: u32, o: u32, v: impl ffx_bridge::Value) {
        e.mem().write(ACTORS + 0xf90 * actor + o, v);
    }

    fn give(e: &Exec, actor: u32, id: u16) {
        let (at, k) = (ACTORS + 0xf90 * actor + 0x664, u32::from(id & 0xfff));
        let was: u16 = e.mem().read(at + 2 * (k >> 4));
        e.mem().write(at + 2 * (k >> 4), was | 1 << (k & 0xf));
    }

    /// The actor's first list, as a battle's script fills it: these, and the rest of its 20 slots free.
    fn list(e: &Exec, actor: u32, ids: &[u16]) {
        for k in 0..20 {
            e.mem().write(LISTS + 0x478 * actor + 2 * k, ids.get(k as usize).copied().unwrap_or(NONE));
        }
    }

    /// (ID, class, window, list, targets, flags, MP, overdrive)
    type Record = (u16, u8, u8, u8, u16, u32, u8, u8);

    /// The real tables' records of the commands used here.
    const RECORDS: [Record; 39] = [
        (0x2000, 0, 2, 0, 0x431, 0x105, 0, 0),
        (0x2001, 0, 2, 0, 0x431, 0x2, 0, 0),
        (0x2002, 0, 2, 0, 0x427, 0x2, 0, 0),
        (0x2003, 0, 2, 0, 0x423, 0x402, 0, 0),
        (0x206a, 0, 2, 0, 0, 0, 0, 0),
        (0x3000, 1, 0, 0, 0x633, 0x1104_005a, 0, 0),
        (0x3001, 0x11, 6, 6, 0x400, 0x1000_0002, 0, 0),
        (0x3002, 0x11, 0xa, 0xa, 0x400, 0x800_0002, 0, 0),
        (0x3003, 1, 8, 8, 0x140d, 0x1800_0802, 0, 0),
        (0x3004, 0x11, 7, 7, 0x400, 0x802, 0, 0),
        (0x3006, 0, 3, 3, 0x4633, 0x1504_205e, 8, 0),
        (0x3017, 0x10, 0x11, 0xe, 0x500, 0x1000_0006, 0, 0),
        (0x301f, 0, 0xe, 0xe, 0x587, 0x1510_0006, 0, 0),
        (0x3021, 0, 0xe, 0xe, 0x58d, 0x1110_0002, 0, 0),
        (0x3024, 0x10, 0x15, 0xe, 0x400, 0x1000_0006, 0, 0),
        (0x3029, 0x10, 1, 0xe, 0x2580, 0x1000_0006, 0, 0),
        (0x302a, 0x10, 0x15, 0xe, 0x400, 0x9401_0006, 0, 0),
        (0x302b, 0, 2, 2, 0x5b1, 0x1513_0087, 4, 0),
        (0x3041, 0, 1, 1, 0xdb3, 0x1513_0086, 4, 0),
        (0x3052, 0, 1, 1, 0x5bb, 0x1523_0086, 54, 0),
        (0x3056, 1, 0, 0, 0x589, 0x806, 0, 0),
        (0x3060, 0, 4, 4, 0x413, 0x401_1006, 0, 100),
        (0x30cc, 1, 0, 0, 0x4593, 0x501_2006, 0, 0),
        (0x30cd, 1, 0, 0, 0x517, 0x4401_1006, 0, 20),
        (0x30ff, 0, 0, 0, 0x400, 0xc00_0000, 0, 0),
        (0x3101, 1, 0, 0, 0x803, 0x8_1006, 0, 0),
        (0x3113, 9, 3, 3, 0x400, 0x400_0002, 0, 0),
        (0x3114, 9, 0xe, 0xe, 0x400, 0x400_0002, 0, 0),
        (0x3115, 9, 1, 1, 0x400, 0x400_0002, 0, 0),
        (0x3117, 0x11, 5, 5, 0x400, 0x400_0002, 0, 0),
        (0x3119, 0x11, 4, 4, 0x400, 0x400_1002, 0, 100),
        (0x311e, 0x11, 0x14, 0x14, 0x409, 0x401_1002, 0, 100),
        (0x3121, 0, 0x15, 0x15, 0x593, 0, 0, 0),
        (0x3123, 0x11, 0x16, 0x16, 0x580, 2, 0, 0),
        (0x3122, 0, 0x16, 0x16, 0x58d, 0, 0, 0),
        (0x3124, 0, 0, 0, 0x58d, 2, 0, 0),
        (0x312a, 0, 0, 0, 0x58d, 2, 0, 0),
        (0x4000, 0, 0, 0, 0x423, 0, 0, 0),
        (0x6001, 0, 0, 0, 0x42b, 0, 0, 0),
    ];

    /// A battle: 3 to 6 fight, 1 waits; aeon 8 and the sisters can come; monsters 0x14 to 0x16, the last in a group of
    /// its own. Actor 3 has every command of the party's, 8 its own. The sisters have learned nothing: their first lists
    /// are as their script leaves them on the real game.
    pub(in super::super) fn stage(e: &Exec) {
        let mut mem = e.mem();
        mem.write_bytes(ACTORS, &vec![0; 0xf90 * 0x1f]);
        CHR_TOP.set(&mut mem, ACTORS);
        for i in [1, 3, 4, 5, 6, 8, 0xf, 0x10, 0x11, 0x14, 0x15, 0x16] {
            put(e, i, 0x10, 1u8);
            put(e, i, 0xdc8, u8::from(!matches!(i, 1 | 8 | 0xf..=0x11)));
            put(e, i, 0xdd2, 1u8);
            put(e, i, 0xdd4, 1u8);
            put(e, i, 0xdd9, 1u8);
            put(e, i, 0x5d0, 100i32);
            put(e, i, 0x5d4, 60i32);
            put(e, i, 0x5bd, 100u8);
            put(e, i, 0x6c8, if i < 8 { 0x3021u16 } else { 0 });
        }
        for i in [8, 0xf, 0x10, 0x11] {
            put(e, i, 0x590, if i == 8 { 4u8 } else { 0xc });
        }
        put(e, 0x16, 0x504, 1u8);
        SKIP_ON.set(&mut mem, 1);
        // one part each, over the IDs of the real ones
        for (n, (table, last, kind)) in
            [(ITEM, 0x6fu16, 2), (COMMAND, 0x13f, 3), (MON_MAGIC1, 0x12b, 4), (MON_MAGIC2, 0xf6, 6)].into_iter().enumerate()
        {
            let at = TABLES + 0x8000 * n as u32;
            mem.write_bytes(at, &vec![0; 0x8000]);
            table.set(&mut mem, at);
            mem.write(at, 1u16);
            mem.write(at + 8, [0u16, last, 0x60, 0]);
            mem.write(at + 16, 0x20u32);
            for (id, class, window, list, targets, flags, mp, overdrive) in RECORDS.into_iter().filter(|r| r.0 >> 12 == kind) {
                let r = at + 0x20 + 0x60 * u32::from(id & 0xfff);
                mem.write(r + CLASS, [class, window, list, 0xff]);
                mem.write(r + TARGETS, targets);
                mem.write(r + FLAGS, flags);
                mem.write(r + 0x25, [mp, overdrive]);
                if kind == 3 && class & 7 | list & 0xf != 0 && !(0x30cb..=0x30ff).contains(&id) && ![0x3056, 0x3101].contains(&id) {
                    give(e, 3, id);
                }
            }
        }
        [0x30cc, 0x30cd, 0x3123].into_iter().for_each(|id| give(e, 8, id));
        give(e, 4, 0x3000);
        give(e, 5, 0x3000);
        ITEM_MEM2.set(&mut mem, LISTS);
        (0..0x1f).for_each(|i| list(e, i, &[]));
        list(e, 0xf, &[0x3124, 0x3056]);
        list(e, 0x10, &[0x3124, 0x312a, 0x3056]);
        list(e, 0x11, &[0x3124, 0x3056]);
        for k in 0..ITEM_SLOTS {
            let (id, n) = [(0x2001u16, 3u8), (0x2003, 1), (0x2002, 1), (0x206a, 9)].get(k as usize).copied().unwrap_or((0xff, 0));
            mem.write(ITEM_IDS.ptr(&mem).addr + 2 * k, id);
            mem.write(ITEM_COUNTS.ptr(&mem).addr + k, n);
        }
        GIL.set(&mut mem, 5000);
        // a weapon of 3's, an armor of 3's, a weapon of 4's, one that was sold
        let pieces = [[1u8, 0, 3, 0], [1, 0, 3, 1], [1, 0, 4, 0], [0, 0, 3, 0]];
        pieces.into_iter().zip(0..).for_each(|(p, k)| mem.write(EQUIPMENT.ptr(&mem).addr + 22 * k + 2, p));
        for i in [0x14, 0x15, 0x16] {
            put(e, i, 0xf80, MOVES);
        }
        mem.write_bytes(MOVES, &[0; 0x80]);
        mem.write(MOVES + 0x50, [0x4000u16, 0x3041]);
        mem.write(MOVES + 0x70, 0x6001u16);
    }

    /// A block as the menu makes it.
    pub(in super::super) fn block(actor: u8, entries: &[(u16, u16, u32)]) -> [u8; BLOCK] {
        let mut b = [0; BLOCK];
        (b[0], b[3]) = (actor, entries.len() as u8);
        for k in 0..if entries.is_empty() { 0 } else { 3 } {
            let (first, second, targets) = entries.get(k).copied().unwrap_or((NONE, NONE, 0));
            let at = 8 + 0x10 * k;
            b[at..at + 2].copy_from_slice(&first.to_le_bytes());
            b[at + 2..at + 4].copy_from_slice(&second.to_le_bytes());
            b[at + 8..at + 12].copy_from_slice(&targets.to_le_bytes());
        }
        b
    }

    /// The party in the battle, all monsters in it.
    const PARTY: u32 = 0x78;
    const FOES: u32 = 0x70_0000;
    const FOE: u32 = 0x10_0000;
    const SISTERS_SLOTS: u32 = 7 << 0xf;

    fn asked(e: &Exec, actor: u8, entries: &[(u16, u16, u32)], gil: i32) -> Result<(), Unfit> {
        check(&mut e.mem(), &block(actor, entries), gil)
    }

    /// What the menu can give, by what it is.
    type Case = (&'static str, u8, Vec<(u16, u16, u32)>, i32);

    fn menus_own() -> Vec<Case> {
        vec![
            ("attack", 3, vec![(0x3000, NONE, FOE)], 0),
            ("attack on a friend", 3, vec![(0x3000, NONE, 1 << 4)], 0),
            ("item", 3, vec![(0x3001, 0x2001, 1 << 4)], 0),
            ("item on a group", 3, vec![(0x3001, 0x2002, 0x30_0000)], 0),
            ("item by Use", 3, vec![(0x3017, 0x2003, FOE)], 0),
            ("switch", 3, vec![(0x3002, 1, 0)], 0),
            ("weapon", 3, vec![(0x3004, 0x5000, 0)], 0),
            ("escape", 3, vec![(0x3003, NONE, 1 << 3)], 0),
            ("skill", 3, vec![(0x3113, 0x3006, FOE)], 0),
            ("magic", 3, vec![(0x3115, 0x3041, FOE)], 0),
            ("magic on all", 3, vec![(0x3115, 0x3052, FOES)], 0),
            ("two spells", 3, vec![(0x3029, 0x3041, FOE), (0x3041, NONE, 1 << 5)], 0),
            ("special on a group", 3, vec![(0x3114, 0x301f, 0x40_0000)], 0),
            ("gil", 3, vec![(0x302a, 0x3121, FOE)], 5000),
            ("skip", 3, vec![(0x3021, NONE, 1 << 3)], 0),
            ("summon", 3, vec![(0x3117, 8, 0)], 0),
            ("the sisters", 3, vec![(0x3117, SISTERS, 0)], 0),
            ("an aeon's own", 8, vec![(0x30cc, NONE, FOE)], 0),
            ("an aeon's pay", 8, vec![(0x3123, 0x3122, 1 << 8)], 100),
            ("a sister's own", 0xf, vec![(0x3124, NONE, 1 << 0xf)], 0),
            ("a monster's own", 0x14, vec![(0x4000, 0, 1 << 3)], 0),
            ("a monster's spell", 0x14, vec![(0x3041, NONE, 1 << 4)], 0),
            ("a berserk monster's", 0x15, vec![(0x6001, 0, PARTY)], 0),
            ("the plain one", 5, vec![], 0),
            ("the plain one of a monster", 0x16, vec![], 0),
        ]
    }

    fn overdrives() -> Vec<Case> {
        vec![
            ("overdrive", 3, vec![(0x3119, 0x3060, FOE)], 0),
            ("mix", 3, vec![(MIX, 0x2001, PARTY | FOES), (0x2001, NONE, 0)], 0),
            ("an aeon's overdrive", 8, vec![(0x30cd, NONE, 0x30_0000)], 0),
        ]
    }

    #[test]
    fn what_the_menu_offers_is_accepted() {
        let _one = fresh();
        let e = game();
        stage(&e);
        for (what, actor, entries, gil) in menus_own() {
            assert_eq!(asked(&e, actor, &entries, gil), Ok(()), "{what}");
        }
        // with the gauge full, and not before
        for (what, actor, entries, gil) in overdrives() {
            assert_eq!(asked(&e, actor, &entries, gil), Err(Unfit::Cost), "{what}");
            put(&e, actor.into(), 0x5bc, 100u8);
            assert_eq!(asked(&e, actor, &entries, gil), Ok(()), "{what}");
            put(&e, actor.into(), 0x5bc, 99u8);
        }
        // what the battle's script gave the actor, at the target it is for
        let talk = [(0x3101, NONE, FOE)];
        assert_eq!(asked(&e, 3, &talk, 0), Err(Unfit::Command));
        put(&e, 3, 0x6cb, 1u8);
        put(&e, 3, 0x71a, 0x3101u16);
        assert_eq!(asked(&e, 3, &talk, 0), Err(Unfit::Target));
        put(&e, 0x14, 0xddd, 1u8);
        put(&e, 0x14, 0xdde, 0x3101u16);
        assert_eq!(asked(&e, 3, &talk, 0), Ok(()));
        assert_eq!(asked(&e, 4, &talk, 0), Err(Unfit::Command), "another actor");
    }

    /// In a duel the sides are the teams (lane mp-duel-six-actor-spike): 3 and 4 against 5 and 6 here.
    #[test]
    fn a_duels_commands_are_for_a_team() {
        let _one = fresh();
        let mut e = game();
        stage(&e);
        super::super::duel::tests::fight(&mut e, &[3, 4], &[5, 6]);
        give(&e, 5, 0x3052);
        list(&e, 5, &[0x3052]);
        let (own, other) = (0x18, 0x60);
        let all = |targets| asked(&e, 3, &[(0x3115, 0x3052, targets)], 0);
        assert_eq!(all(other), Ok(()), "the whole other team");
        assert_eq!(all(own), Ok(()), "a command that may change sides");
        for wrong in [PARTY, PARTY | FOES, FOES, 1 << 5, other | 1 << 3] {
            assert_eq!(all(wrong), Err(Unfit::Target), "{wrong:#x}");
        }
        assert_eq!(asked(&e, 5, &[(0x3052, NONE, own)], 0), Ok(()), "and from the other side");
        // a group is a team too, whatever group the game has for each
        put(&e, 6, 0x504, 1u8);
        let group = |targets| asked(&e, 3, &[(0x3114, 0x301f, targets)], 0);
        assert_eq!((group(other), group(1 << 5), group(own)), (Ok(()), Err(Unfit::Target), Err(Unfit::Target)));
        // one target: anybody of the six, and never the hidden monster
        let one = |targets| asked(&e, 3, &[(0x3000, NONE, targets)], 0);
        assert_eq!([1 << 4, 1 << 5, FOE].map(one), [Ok(()), Ok(()), Err(Unfit::Target)]);
        super::super::duel::reset();
        assert_eq!((all(FOES), all(other)), (Ok(()), Err(Unfit::Target)), "the game's own sides again");
    }

    /// The sisters learn nothing: a script writes their first list before each of their turns, and that is their menu.
    #[test]
    fn what_a_script_put_in_the_first_list_is_accepted() {
        use Unfit::{Command, Gil, Shape, Target};
        let _one = fresh();
        let e = game();
        stage(&e);
        (3..7).for_each(|i| put(&e, i, 0xdc8, 0u8));
        (0xf..0x12).for_each(|i| put(&e, i, 0xdc8, 1u8));
        let own = |actor: u8, id: u16, targets: u32| asked(&e, actor, &[(id, NONE, targets)], 0);
        for actor in [0xf, 0x10, 0x11] {
            let own_slot = 1 << actor;
            assert_eq!(own(actor, 0x3124, own_slot), Ok(()), "{actor:#x}");
            assert_eq!(own(actor, 0x3056, SISTERS_SLOTS), Ok(()), "{actor:#x} leaves");
            assert_eq!(own(actor, 0x312a, own_slot), if actor == 0x10 { Ok(()) } else { Err(Command) }, "{actor:#x}");
            // its targets and all else are checked as any command's
            for targets in [0, SISTERS_SLOTS, FOE, 1 << 3, 1 << (actor ^ 0x1f), 0x0fff_ffff, u32::MAX] {
                assert_eq!(own(actor, 0x3124, targets), Err(Target), "{actor:#x} {targets:#x}");
            }
            assert_eq!(own(actor, 0x3056, own_slot), Err(Target), "{actor:#x} alone");
            assert_eq!(asked(&e, actor, &[(0x3124, NONE, own_slot)], 1), Err(Gil));
            assert_eq!(asked(&e, actor, &[(0x3124, 0x3124, own_slot)], 0), Err(Command), "it opens no window");
            assert_eq!(asked(&e, actor, &[(0x3124, NONE, own_slot), (0x3124, NONE, own_slot)], 0), Err(Shape));
            // review 1's blocks are still none of hers
            for id in [0x206a, 0x3000, 0x301f] {
                for targets in [FOE, 0x0fff_ffff, u32::MAX] {
                    assert_eq!(own(actor, id, targets), Err(Command), "{actor:#x} {id:#x} {targets:#x}");
                }
            }
        }
        for actor in [3, 4, 8] {
            assert_eq!(own(actor, 0x3124, 1 << actor), Err(Command), "{actor:#x} has it in no list");
        }
        // one that opens a window opens it from there, on what the actor has learned; and only what stands in a window
        // comes out of it
        list(&e, 4, &[0x3115, 0x3052]);
        give(&e, 4, 0x3041);
        assert_eq!(asked(&e, 4, &[(0x3115, 0x3041, FOE)], 0), Ok(()));
        assert_eq!(own(4, 0x3052, FOES), Ok(()));
        for wrong in [(0x3115, NONE, FOE), (0x3115, 0x3052, FOES), (0x3041, NONE, FOE), (0x3113, 0x3006, FOE)] {
            assert_eq!(asked(&e, 4, &[wrong], 0), Err(Command), "{wrong:x?}");
        }
        // what the battle took away stays away, in the list or not
        put(&e, 0xf, 0x690 + 2 * 0x12, 1u16 << 4);
        assert_eq!(own(0xf, 0x3124, 1 << 0xf), Err(Command), "taken away");
        // the list as it is now, its 20 slots and no more
        list(&e, 0x10, &[]);
        assert_eq!(own(0x10, 0x3124, 1 << 0x10), Err(Command), "the script cleared it");
        e.mem().write(LISTS + 0x478 * 0x10 + 2 * 20, 0x3124u16);
        assert_eq!(own(0x10, 0x3124, 1 << 0x10), Err(Command), "past the first list");
        // an ID in it that is no command of the menu's
        let others = [0x206a, 0x4000, 0x6001, 0x3fff, 0];
        list(&e, 0x10, &others);
        for id in others {
            assert_eq!(own(0x10, id, 1 << 0x10), Err(Command), "{id:#x}");
        }
        ITEM_MEM2.set(&mut e.mem(), 0);
        assert_eq!(own(0x11, 0x3124, 1 << 0x11), Err(Command), "no lists");
    }

    /// The desktop mod and the web version have a fiend menu of their own, which fills the targets otherwise than ours. Every
    /// game plays the bytes as they came, so both forms are good; and nothing else is.
    #[test]
    fn what_another_games_fiend_menu_gives_is_accepted() {
        use Unfit::{Command, Cost, Target};
        let _one = fresh();
        let e = game();
        stage(&e);
        // 4 cannot be picked by the cursor, but is there
        put(&e, 4, 0xdd9, 0u8);
        let own = |targets| asked(&e, 0x14, &[(0x4000, 0, targets)], 0);
        let is = |flags: u16| e.mem().write(TABLES + 2 * 0x8000 + 0x20 + TARGETS, flags);
        let check = |flags: u16, good: &[u32], bad: &[u32]| {
            is(flags);
            good.iter().for_each(|&t| assert_eq!(own(t), Ok(()), "{flags:#x} at {t:#x}"));
            bad.iter().chain(&[u32::MAX, 0x0fff_ffff, PARTY | FOES, 0x80_0000, 1 << 1, 1 << 0x1f]).for_each(|&t| {
                assert_eq!(own(t), Err(Target), "{flags:#x} at {t:#x}");
            });
        };
        let (me, seen) = (1u32 << 0x14, PARTY & !(1 << 4));
        // no targets: ours says none, theirs itself
        check(0x422, &[0, me], &[1 << 3, FOES]);
        check(0x42f, &[me], &[0, 1 << 3, 1 << 0x15]);
        // one of the other side, of its own, of either (of which theirs offers the first alone)
        check(0x403, &[1 << 3, 1 << 4], &[0, me, 0x18]);
        check(0x401, &[me, 1 << 0x16], &[0, 1 << 3]);
        check(0x423, &[1 << 4, me], &[0]);
        // a group: ours marks all of it, theirs the one that was picked
        check(0x407, &[seen, 1 << 3, 1 << 4], &[0, 0x28, me]);
        check(0x405, &[0x30_0000, 1 << 0x15, 0x40_0000], &[0, 0x50_0000]);
        // a side: those the cursor can stand on, or all who stand
        check(0x40b, &[seen, PARTY], &[0, 1 << 3, 0x18, FOES]);
        check(0x409, &[FOES], &[0, me, 0x30_0000]);
        // 5 is down: out of all of these, and what a move that raises is for
        put(&e, 5, 0xdcc, 1u8);
        check(0x40b, &[PARTY & !(1 << 5), seen & !(1 << 5)], &[PARTY, seen]);
        check(0x403, &[1 << 3], &[1 << 5]);
        check(0x443, &[1 << 5, 1 << 3], &[0, 1 << 4]);
        check(0x44b, &[1 << 5, seen], &[0, PARTY, 1 << 3]);
        put(&e, 5, 0xdcc, 0u8);
        check(0x44b, &[seen], &[0, 1 << 5]);
        // a silenced monster may be told to cast: the game stops it itself. Without the gauge no overdrive is chosen anywhere
        put(&e, 0x14, 0x609, 1u8);
        assert_eq!(asked(&e, 0x14, &[(0x3041, 0, 1 << 3)], 0), Ok(()));
        is(0x423);
        e.mem().write(TABLES + 2 * 0x8000 + 0x20 + OVERDRIVE, 1u8);
        assert_eq!(own(1 << 3), Err(Cost));
        put(&e, 0x14, 0x5bc, 100u8);
        assert_eq!(own(1 << 3), Ok(()));
        // only a monster's own moves, and of the party's commands nothing is freer than it was
        assert_eq!(asked(&e, 0x14, &[(0x3052, 0, FOES)], 0), Err(Command));
        assert_eq!(asked(&e, 3, &[(0x3114, 0x301f, 1 << 0x14)], 0), Err(Target), "half a group");
        assert_eq!(asked(&e, 3, &[(0x3000, NONE, 1 << 4)], 0), Err(Target), "whom the cursor cannot pick");
    }

    #[test]
    fn a_bribe_is_as_high_as_its_window_goes() {
        let _one = fresh();
        let e = game();
        stage(&e);
        let (bribe, spare) = ([(0x3024, 0x3121, FOE)], [(0x302a, 0x3121, FOE)]);
        assert_eq!((asked(&e, 3, &bribe, 5000), asked(&e, 3, &bribe, 5001)), (Ok(()), Err(Unfit::Gil)));
        GIL.set(&mut e.mem(), 300_000);
        assert_eq!((asked(&e, 3, &bribe, 100_000), asked(&e, 3, &bribe, 100_001)), (Ok(()), Err(Unfit::Gil)));
        assert_eq!((asked(&e, 3, &spare, 300_000), asked(&e, 3, &spare, 300_001)), (Ok(()), Err(Unfit::Gil)));
    }

    #[test]
    fn everything_else_is_refused() {
        use Unfit::{Argument, Command, Gil, Shape, Target};
        let _one = fresh();
        let e = game();
        stage(&e);
        let cases: Vec<(Unfit, Case)> = vec![
            // review 1: one ended the game, the others hung it
            (Command, ("a command of the item table", 3, vec![(0x206a, 0x206a, FOE)], 0)),
            (Argument, ("an item that is held and has no use in battle", 3, vec![(0x3001, 0x206a, FOE)], 0)),
            (Target, ("attack on every bit", 3, vec![(0x3000, NONE, u32::MAX)], 0)),
            (Target, ("attack on every slot", 3, vec![(0x3000, NONE, 0x0fff_ffff)], 0)),
            (Target, ("a special on every bit", 3, vec![(0x3114, 0x301f, u32::MAX)], 0)),
            (Command, ("a special without its window", 3, vec![(0x301f, NONE, u32::MAX)], 0)),
            (Target, ("no target", 3, vec![(0x3000, NONE, 0)], 0)),
            (Target, ("two targets for one", 3, vec![(0x3000, NONE, 0x30_0000)], 0)),
            (Target, ("a monster that is not there", 3, vec![(0x3000, NONE, 0x80_0000)], 0)),
            (Target, ("a character who waits", 3, vec![(0x3000, NONE, 1 << 1)], 0)),
            (Target, ("half a group", 3, vec![(0x3114, 0x301f, FOE)], 0)),
            (Target, ("a friend for what takes foes", 3, vec![(0x3114, 0x301f, PARTY)], 0)),
            (Target, ("a target for a switch", 3, vec![(0x3002, 1, FOE)], 0)),
            (Target, ("another's escape", 3, vec![(0x3003, NONE, 1 << 4)], 0)),
            (Command, ("no such command", 3, vec![(0x313f, NONE, FOE)], 0)),
            (Command, ("past the table", 3, vec![(0x3fff, NONE, FOE)], 0)),
            (Command, ("no ID", 3, vec![(0, 0, FOE)], 0)),
            (Command, ("another's command", 4, vec![(0x3115, 0x3041, FOE)], 0)),
            (Command, ("a monster's move", 3, vec![(0x4000, NONE, FOE)], 0)),
            (Command, ("a window and nothing from it", 3, vec![(0x3115, NONE, FOE)], 0)),
            (Command, ("a spell from the skills", 3, vec![(0x3113, 0x3041, FOE)], 0)),
            (Command, ("a party command of an aeon", 8, vec![(0x3000, NONE, FOE)], 0)),
            (Command, ("an aeon's switch", 8, vec![(0x3002, 1, 0)], 0)),
            (Command, ("a move that is not the monster's", 0x14, vec![(0x3000, NONE, 1 << 3)], 0)),
            (Shape, ("a monster's two moves", 0x14, vec![(0x4000, 0, 8), (0x4000, 0, 8)], 0)),
            (Argument, ("an item nobody holds", 3, vec![(0x3001, 0x2000, 8)], 0)),
            (Argument, ("an item of the other window", 3, vec![(0x3001, 0x2003, FOE)], 0)),
            (Argument, ("a switch with one who fights", 3, vec![(0x3002, 4, 0)], 0)),
            (Argument, ("a switch with a monster", 3, vec![(0x3002, 0x14, 0)], 0)),
            (Argument, ("one of the sisters", 3, vec![(0x3117, 0xf, 0)], 0)),
            (Argument, ("no aeon", 3, vec![(0x3117, 1, 0)], 0)),
            (Argument, ("another's weapon", 3, vec![(0x3004, 0x5002, 0)], 0)),
            (Argument, ("an armor for a weapon", 3, vec![(0x3004, 0x5001, 0)], 0)),
            (Argument, ("a sold weapon", 3, vec![(0x3004, 0x5003, 0)], 0)),
            (Shape, ("one spell of two", 3, vec![(0x3029, 0x3041, FOE)], 0)),
            (Shape, ("two attacks", 3, vec![(0x3000, NONE, FOE), (0x3000, NONE, FOE)], 0)),
            (Gil, ("gil with an attack", 3, vec![(0x3000, NONE, FOE)], 1)),
            (Gil, ("more gil than there is", 3, vec![(0x302a, 0x3121, FOE)], 5001)),
            (Gil, ("gil taken back", 3, vec![(0x302a, 0x3121, FOE)], -1)),
            (Gil, ("gil with the plain one", 3, vec![], 1)),
        ];
        for (why, (what, actor, entries, gil)) in cases {
            assert_eq!(asked(&e, actor, &entries, gil), Err(why), "{what}");
        }
        // the bytes between
        let good = block(3, &[(0x3000, NONE, FOE)]);
        for at in [1, 2, 4, 5, 6, 7, 0xc, 0xf, 0x14, 0x17, 0x38, 0x47] {
            let mut b = good;
            b[at] = 1;
            assert_eq!(check(&mut e.mem(), &b, 0), Err(Shape), "+{at:#x}");
        }
        let mut b = [0; BLOCK];
        (b[0], b[8]) = (3, 1);
        assert_eq!(check(&mut e.mem(), &b, 0), Err(Shape), "plain, and something more");
    }

    #[test]
    fn a_command_must_be_there_to_be_used() {
        let _one = fresh();
        let e = game();
        let spells = [(0x3029, 0x3041, FOE), (0x3041, NONE, FOE)];
        let magic = [(0x3115, 0x3041, FOE)];
        let mix = [(MIX, 0x2002, PARTY), (0x2002, NONE, 0)];
        type Change<'a> = (&'a str, &'a dyn Fn(&Exec), &'a [(u16, u16, u32)], Unfit);
        let changes: [Change; 12] = [
            ("MP for one of two spells", &|e| put(e, 3, 0x5d4, 7i32), &spells, Unfit::Cost),
            ("silence", &|e| put(e, 3, 0x609, 1u8), &magic, Unfit::Cost),
            ("the spell taken away", &|e| put(e, 3, 0x690 + 8, 2u16), &magic, Unfit::Command),
            ("its window taken away", &|e| put(e, 3, 0x690 + 0x22, 0x20u16), &magic, Unfit::Command),
            ("switching taken away", &|e| put(e, 3, 0x690, 4u16), &[(0x3002, 1, 0)], Unfit::Command),
            ("the aeon is down", &|e| put(e, 8, 0x5d0, 0i32), &[(0x3117, 8, 0)], Unfit::Argument),
            ("a sister is down", &|e| put(e, 0x10, 0x5d0, 0i32), &[(0x3117, SISTERS, 0)], Unfit::Argument),
            ("the one who waits is down", &|e| put(e, 1, 0x5d0, 0i32), &[(0x3002, 1, 0)], Unfit::Argument),
            ("the target is down", &|e| put(e, 0x14, 0xdcc, 1u8), &[(0x3000, NONE, FOE)], Unfit::Target),
            ("the target left", &|e| put(e, 0x14, 0xdcd, 1u8), &[(0x3000, NONE, FOE)], Unfit::Target),
            ("the target cannot be picked", &|e| put(e, 0x14, 0xdd9, 0u8), &[(0x3000, NONE, FOE)], Unfit::Target),
            ("one of an item for two", &|e| put(e, 3, 0x5bc, 100u8), &mix, Unfit::Argument),
        ];
        for (what, change, entries, why) in changes {
            stage(&e);
            if entries != mix {
                assert_eq!(asked(&e, 3, entries, 0), Ok(()), "before: {what}");
            }
            change(&e);
            assert_eq!(asked(&e, 3, entries, 0), Err(why), "{what}");
        }
    }

    /// What differs between two games of one battle: the player's menu, the settings, the debug switches.
    #[test]
    fn the_answer_does_not_depend_on_this_games_menu() {
        use ffx_battle::command::bridge::DEBUG_FREE_MP;
        use ffx_battle::damage::bridge::DEBUG_NO_COST;
        let _one = fresh();
        let e = game();
        stage(&e);
        let all: Vec<_> = menus_own().into_iter().chain(overdrives()).collect();
        let answers = || all.iter().map(|(_, actor, entries, gil)| asked(&e, *actor, entries, *gil)).collect::<Vec<_>>();
        let mut before = answers();
        put(&e, 3, 0x5d4, 0i32);
        before.extend(answers());
        stage(&e);
        // the last one of the item is picked in this game's menu
        ffx_battle::save::bridge::USE_ITEM.set(&mut e.mem(), 0x2002);
        DEBUG_FREE_MP.set(&mut e.mem(), 1);
        DEBUG_NO_COST.set(&mut e.mem(), 1);
        ffx_battle::menu::bridge::SKIP_ALL.set(&mut e.mem(), 1);
        e.mem().write_bytes(0x0133_c93c, &[0xff; 0x1000]);
        e.mem().write_bytes(0x023c_c038, &[0xff; 0x60]);
        let mut after = answers();
        put(&e, 3, 0x5d4, 0i32);
        after.extend(answers());
        assert_eq!(before, after);
    }

    /// No block, however wrong, gets through with a target or an ID that is not there; none makes the check itself fail.
    #[test]
    fn random_blocks_never_get_a_wrong_target_through() {
        let _one = fresh();
        let e = game();
        stage(&e);
        put(&e, 3, 0x5bc, 100u8);
        put(&e, 8, 0x5bc, 100u8);
        let mut x = 0x9e37_79b9_7f4a_7c15u64;
        let mut next = || {
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            x
        };
        let good: Vec<_> = menus_own().into_iter().chain(overdrives()).map(|c| (block(c.1, &c.2), c.3)).collect();
        let (mut taken, mut random) = (0, 0);
        for n in 0..60_000u32 {
            let (mut b, mut gil) = good[next() as usize % good.len()];
            if n % 2 == 0 {
                b[1..].iter_mut().for_each(|v| *v = next() as u8);
                b[3] = next() as u8 & 3;
            }
            for _ in 0..next() % 3 {
                let at = 8 + 0x10 * (next() as usize % 3);
                match next() % 6 {
                    0 | 1 => {
                        let id = [0x2000, 0x3000, 0x3100, 0x4000, 0x6000][next() as usize % 5] + next() as u16 % 0x120;
                        let slot = at + 2 * (next() as usize % 2);
                        b[slot..slot + 2].copy_from_slice(&id.to_le_bytes());
                    }
                    2 => b[at + 8..at + 12].copy_from_slice(&(next() as u32).to_le_bytes()),
                    3 => b[at + 8..at + 12].copy_from_slice(&(1u32 << (next() % 32)).to_le_bytes()),
                    4 => gil = next() as i32,
                    _ => b[next() as usize % BLOCK] = next() as u8,
                }
            }
            if check(&mut e.mem(), &b, gil).is_err() {
                continue;
            }
            taken += 1;
            random += usize::from(!good.contains(&(b, gil)));
            assert!((0..=5000).contains(&gil) && b[3] <= 2);
            for at in (8..).step_by(0x10).take(b[3].into()) {
                let targets = u32::from_le_bytes(b[at + 8..at + 12].try_into().unwrap());
                assert_eq!(targets & !(PARTY | FOES | 1 << 8 | SISTERS_SLOTS), 0, "{b:02x?}");
                let id = u16::from_le_bytes([b[at], b[at + 1]]);
                assert!(RECORDS.iter().any(|r| r.0 == id), "{b:02x?}");
            }
        }
        eprintln!("60000 blocks: {taken} taken, {random} of them not in the list");
        assert!(taken > 5000 && random > 50, "{taken} {random}");
    }
}
