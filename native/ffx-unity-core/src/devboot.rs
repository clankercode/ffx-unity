//! Lane B490 (devboot-sphere-totals): the sphere grid's totals after the developers' boot loader.
//!
//! `--devsave=N` loads one of the developers' own saves through the ported `TkDebugLoadViewerSave`
//! (`ffx_host::devsave`): the save block is copied over `g_SaveData` and its map is jumped to. The menus' load
//! path does one more thing before its jump, `eiAbmParaGet()` (`0x00a54860`): after `MsInitChrAbilityMap` it
//! sums, for each of the seven characters, what the grid nodes that character activated give (the save's grid:
//! `0x400` nodes of a kind and a bit per character), and ends with `MsSetSaveParamAll()`, which works all
//! eighteen records out again from bonus, grid and gear (`MsSetSaveParam`). Without it the totals
//! (`g_BtlAbilityMap`) are whatever was there before, empty at boot, and every value before gear reads as the
//! record's own bonus alone until the first in-game load (developer save 108: Strength 15 where the game's own
//! load gives 55, max HP 520 where it gives 4,420, the file's stored maximum being 100 over its bonus and
//! grid).
//!
//! So the frame a developer save is copied in, [`observe`] runs that routine: the request is served at the
//! frame boundary (`FFXApplication_animate`'s entry) and [`observe`] is the first of the observers in
//! `game::run_frame_jobs`, a moment later in the same frame, before its update and before anything else of
//! FFXU reads the records. It is the one call: `eiAbmParaGet` ends with `MsSetSaveParamAll` itself. While a
//! battle runs (`g_BtlStatus` or `g_BtlExe` nonzero: the condition
//! `docs/multiplayer/ffx-multiplayer-surface.md` states for the call) it waits, for a bounded number of
//! frames, then gives up and says so.

use std::sync::atomic::{AtomicU32, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;

use crate::map_jump::{BATTLE, BATTLE_PENDING};

/// `eiAbmParaGet()` (`0x00a54860`): the menus' load path's rebuild of the sphere grid's totals (see the module
/// doc).
pub const EI_ABM_PARA_GET: u32 = 0x00a5_4860;

/// The prefix of every line [`observe`] returns, in the request results: it marks the line as a note about a
/// developer-save boot rather than the answer to a request (lane B496), so a reader that picks a request's own
/// answer skips it.
pub const NOTE_PREFIX: &str = "devboot: ";

/// The developer save whose totals wait to be rebuilt (its number); 0 when none does.
static PENDING: AtomicU32 = AtomicU32::new(0);
/// The frames that wait has lasted so far.
static WAITED: AtomicU32 = AtomicU32::new(0);

/// Frames a rebuild waits for a battle to end before it is dropped.
const MAX_WAIT: u32 = 600;

/// The party, in character order.
const PARTY: [&str; 7] = crate::save_editor::PARTY_NAMES;

/// A new run of the game: nothing waits.
pub(crate) fn reset() {
    PENDING.store(0, Ordering::Release);
    WAITED.store(0, Ordering::Release);
}

/// Developer save `n` was copied in by its request (the reply was `Ok`): its totals wait for this frame's end.
pub(crate) fn loaded(n: u32) {
    PENDING.store(n, Ordering::Release);
    WAITED.store(0, Ordering::Release);
}

/// Each frame, straight after its boundary: serves the rebuild that waits (see the module doc); its line for
/// the log and the request results (prefixed [`NOTE_PREFIX`], not a request answer), `None` when nothing
/// happened. Runs on the game's main thread, as the request's reply does, a moment earlier in the same frame.
pub(crate) fn observe(exec: &mut Exec) -> Option<String> {
    let save = PENDING.load(Ordering::Acquire);
    if save == 0 {
        return None;
    }
    let mut state = State {
        save,
        waited: WAITED.load(Ordering::Acquire),
    };
    let line = state.serve(exec);
    WAITED.store(state.waited, Ordering::Release);
    PENDING.store(state.save, Ordering::Release);
    line
}

/// What waits for the frame's end: the developer save's number (0: nothing) and how many frames it has waited.
#[derive(Debug, Default, Clone, Copy, PartialEq, Eq)]
struct State {
    save: u32,
    waited: u32,
}

impl State {
    /// Serves what waits: a [`NOTE_PREFIX`] line for the log and the request results when something happened,
    /// `None` when nothing waited or the wait goes on.
    fn serve(&mut self, game: &mut impl Game) -> Option<String> {
        if self.save == 0 {
            return None;
        }
        if game.byte(BATTLE) != 0 || game.byte(BATTLE_PENDING) != 0 {
            self.waited += 1;
            if self.waited <= MAX_WAIT {
                return None;
            }
            let save = std::mem::take(&mut self.save);
            self.waited = 0;
            return Some(format!(
                "{NOTE_PREFIX}developer save {save}: the sphere grid's totals were not rebuilt: a battle was \
                 still running {MAX_WAIT} frames later"
            ));
        }
        let save = std::mem::take(&mut self.save);
        self.waited = 0;
        let before = party(game);
        match rebuild(game) {
            Ok(()) => {
                let after = party(game);
                let rows: Vec<String> = PARTY
                    .iter()
                    .zip(before.into_iter().zip(after))
                    .map(|(name, (before, after))| {
                        format!(
                            "{name} Strength {} -> {}, max HP {} -> {}",
                            before[0], after[0], before[8], after[8]
                        )
                    })
                    .collect();
                Some(format!(
                    "{NOTE_PREFIX}developer save {save}: the sphere grid's totals rebuilt after the developers' \
                     loader: {}",
                    rows.join("; ")
                ))
            }
            Err(e) => {
                Some(format!("{NOTE_PREFIX}developer save {save}: the sphere grid's totals were not rebuilt: {e}"))
            }
        }
    }
}

/// The party's seven values before gear (the eight stats, then max HP and max MP).
fn party(game: &impl Game) -> [[i32; 10]; 7] {
    std::array::from_fn(|chr| game.before_gear(u8::try_from(chr).expect("below 7")))
}

/// The menus' load path's rebuild, the one call: `eiAbmParaGet()` ends with `MsSetSaveParamAll()`.
fn rebuild(game: &mut impl Game) -> Result<(), String> {
    game.call(EI_ABM_PARA_GET, &[]).map(|_| ())
}

/// What [`State::serve`] needs of the game. `Exec` is the game; the tests have a fixture.
trait Game {
    /// Calls the game's cdecl function at `at` with `args`.
    fn call(&mut self, at: u32, args: &[u32]) -> Result<u32, String>;
    /// A byte of the game's memory.
    fn byte(&self, at: u32) -> u8;
    /// Party member `chr`'s ten values before gear (the eight stats, max HP, max MP): its own bonus plus the
    /// grid's totals, as the save editor reads them.
    fn before_gear(&self, chr: u8) -> [i32; 10];
}

impl Game for Exec {
    fn call(&mut self, at: u32, args: &[u32]) -> Result<u32, String> {
        self.call_cdecl(at, args).map_err(|e| e.to_string())
    }
    fn byte(&self, at: u32) -> u8 {
        self.mem().read::<u8>(at)
    }
    fn before_gear(&self, chr: u8) -> [i32; 10] {
        ffx_battle::save_param::bridge::chr_ability_map(&self.mem(), u32::from(chr)).0
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::{Host, Mem, VecMem};
    use ffx_battle::menu::bridge::PLY_ROM;
    use ffx_battle::minor::bridge::{ABILITY_MAP as TOTALS, ENCOUNT_ON, ms_ability_map_set_command, ms_init_chr_ability_map};
    use ffx_battle::save::bridge::{ABILITY_MAP as SAVE_GRID, EQUIPMENT, PLY_SAVE, ms_get_save_ability_map};
    use ffx_battle::save_param::bridge::{PLY_SAVE_SIZE, ms_get_ability_map, ms_set_save_param};
    use ffx_kernel::bridge::{A_ABILITY, ms_get_excel_data};
    use ffx_sg::abmap::bridge as menus;
    use serde_json::{Value, json};

    use crate::save_editor::{PLY_FLAG_JOIN, PLY_FLAG_JOINED, SAVE_DATA_BASE};

    /// From `0x0110_0000`: the game's data area, with room for the tables.
    const BASE: u32 = 0x0110_0000;
    const LEN: usize = 0x0130_0000;
    const PLY_ROM_T: u32 = 0x0180_0000;
    const SUM_ASSURE_T: u32 = 0x0181_0000;
    const A_ABILITY_T: u32 = 0x0181_2000;
    /// The node kinds' table (`g_AbmapNodeKinds`).
    const NODE_KINDS_T: u32 = 0x0181_4000;
    /// `MsSetSaveParam(chr)`.
    const MS_SET_SAVE_PARAM: u32 = 0x0078_60f0;
    /// What the developers' loader copies over `g_SaveData`.
    const SAVE_BLOCK: usize = 0x68c0;
    /// The `ply_save` record's fields the fixture writes.
    const BONUS_HP: u32 = 0x04; // u32
    const BONUS_MP: u32 = 0x08; // u32
    const BONUS_STAT: u32 = 0x0c; // 8 × u8
    const HP: u32 = 0x1c; // u32
    const MP: u32 = 0x20; // u32
    const MAX_HP: u32 = 0x24; // u32
    const MAX_MP: u32 = 0x28; // u32
    const STAT: u32 = 0x2f; // 8 × u8, with gear
    const FLAGS: u32 = 0x2c; // u8
    const LIMIT_COUNT: u32 = 0x60; // 20 × u16

    /// The node kinds of the fixture's grid: (a bit per stat a node gives, its amount, the command it teaches).
    /// HP comes in units of 50; the stat bits are the record's order (Strength, Defense, Magic, Magic Defense,
    /// Agility, Luck, Evasion, Accuracy).
    const KINDS: [(u16, u8, u16); 5] = [
        (0, 0, 0),
        (1 << 0, 5, 0),                     // Strength +5
        (1 << 8, 1, 0),                     // one HP node (50 HP)
        (0, 0, 0x300a),                     // teaches 0x300a
        ((1 << 0) | (1 << 2), 3, 0),        // Strength +3 and Magic +3
    ];

    /// The game's memory with the routines `eiAbmParaGet` calls behind its calls (ffx-rust's ports).
    struct Fixture {
        mem: VecMem,
        /// What the rebuild asked of the game, then what that asked in turn: (address, arguments).
        asked: Vec<(u32, Vec<u32>)>,
        /// The rebuild's call fails, as the game's can.
        fails: bool,
    }

    impl Mem for Fixture {
        fn read_bytes(&self, addr: u32, out: &mut [u8]) {
            self.mem.read_bytes(addr, out);
        }
        fn write_bytes(&mut self, addr: u32, data: &[u8]) {
            self.mem.write_bytes(addr, data);
        }
        fn image_base(&self) -> u32 {
            self.mem.image_base()
        }
    }

    impl Host for Fixture {
        fn call(&mut self, addr: u32, args: &[u32]) -> u32 {
            self.asked.push((addr, args.to_vec()));
            match addr {
                menus::INIT_CHR_ABILITY_MAP => {
                    ms_init_chr_ability_map(&mut self.mem);
                    0
                }
                menus::GET_ABILITY_MAP => ms_get_ability_map(&self.mem, args[0]),
                menus::GET_SAVE_ABILITY_MAP => ms_get_save_ability_map(&self.mem),
                menus::GET_EXCEL_DATA => {
                    ms_get_excel_data(&mut self.mem, i32::try_from(args[0]).unwrap(), args[1], args[2])
                }
                menus::ABILITY_MAP_SET_COMMAND => {
                    ms_ability_map_set_command(&mut self.mem, args[0], args[1]);
                    0
                }
                // as the original is: encounters on, then the eighteen characters
                menus::SET_SAVE_PARAM_ALL => {
                    ENCOUNT_ON.set(&mut self.mem, 1);
                    (0..0x12u32).fold(0, |_, chr| Host::call(self, MS_SET_SAVE_PARAM, &[chr]))
                }
                MS_SET_SAVE_PARAM => ms_set_save_param(&mut self.mem, args[0]),
                other => panic!("eiAbmParaGet called {other:#010x}, which the fixture does not have"),
            }
        }
    }

    impl Game for Fixture {
        fn call(&mut self, at: u32, args: &[u32]) -> Result<u32, String> {
            self.asked.push((at, args.to_vec()));
            if self.fails {
                return Err("the game refused the call (the fixture was told to)".into());
            }
            match (at, args) {
                (EI_ABM_PARA_GET, []) => Ok(menus::ei_abm_para_get(self, 0)),
                _ => panic!("the rebuild asked {at:#010x} {args:?}, not eiAbmParaGet() alone"),
            }
        }
        fn byte(&self, at: u32) -> u8 {
            self.mem.read(at)
        }
        fn before_gear(&self, chr: u8) -> [i32; 10] {
            ffx_battle::save_param::bridge::chr_ability_map(&self.mem, u32::from(chr)).0
        }
    }

    fn ply(chr: u8) -> u32 {
        PLY_SAVE.sym + PLY_SAVE_SIZE * u32::from(chr)
    }

    /// A table as `MsGetExcelData` reads it: ids `0..=last`, `stride` bytes each, the data `0x20` bytes after
    /// the table's own header.
    fn table(mem: &mut VecMem, at: u32, last: u16, stride: u16) {
        mem.write(at, 1i16);
        mem.write(at + 8, 0u16);
        mem.write(at + 10, last);
        mem.write(at + 12, stride);
        mem.write(at + 14, 0u16);
        mem.write(at + 16, 0x20u32);
    }

    /// A game with a save in it: Tidus as developer save 108 has him (Strength 15 of his own over the grid's
    /// 40, max HP 520 over the grid's 3,900, a weapon with Strength +10%), Yuna with six Strength and six
    /// Magic from her nodes, and the tables the routines read.
    fn game() -> Fixture {
        let mut f = Fixture {
            mem: VecMem::new(BASE, LEN),
            asked: Vec::new(),
            fails: false,
        };
        let m = &mut f.mem;
        m.write(crate::map_jump::CURRENT_MAP, 1u32);
        // ply_rom: ten AP a level; every aeon at half of Yuna's HP and MP and with Yuna's stats whole
        table(m, PLY_ROM_T, 17, 0x40);
        for chr in 0..18u32 {
            let r = PLY_ROM_T + 0x20 + 0x40 * chr;
            m.write(r + 0x13, 10u8);
            if chr >= 8 {
                m.write(r + 0x19, 50u8);
                m.write(r + 0x1b, 50u8);
                for o in [0x1c, 0x1e, 0x20, 0x22, 0x24, 0x26, 0x28] {
                    m.write(r + o, 255u8);
                    m.write(r + o + 1, 10u8);
                }
            }
        }
        m.write(PLY_ROM.sym, PLY_ROM_T);
        // sum_assure: record `id` floors HP at 60 + id, MP at 5 + id and every stat at 20 + id
        table(m, SUM_ASSURE_T, 199, 0x10);
        for id in 0..200u32 {
            let r = SUM_ASSURE_T + 0x20 + 0x10 * id;
            m.write(r, u16::try_from(60 + id).unwrap());
            m.write(r + 2, u16::try_from(5 + id).unwrap());
            for o in 4..=10u32 {
                m.write(r + o, u8::try_from(20 + id).unwrap());
            }
        }
        m.write(ffx_battle::save_param::bridge::SUM_ASSURE.sym, SUM_ASSURE_T);
        // a_ability: id 1 is Strength +10%
        table(m, A_ABILITY_T, 1, 0x6c);
        m.write(A_ABILITY_T + 0x20 + 0x6c + 0x55, 10u8);
        m.write(A_ABILITY_T + 0x20 + 0x6c + 0x56, 1u16);
        m.write(A_ABILITY.sym, A_ABILITY_T);
        // the node kinds: each record names the stats a node of that kind gives, its command and its amount
        table(m, NODE_KINDS_T, u16::try_from(KINDS.len() - 1).unwrap(), 0x20);
        for (kind, (stats, amount, command)) in (0u32..).zip(KINDS) {
            let r = NODE_KINDS_T + 0x20 + 0x20 * kind;
            m.write(r + 0x10, stats);
            m.write(r + 0x12, command);
            m.write(r + 0x14, amount);
        }
        m.write(menus::NODE_KINDS.sym, NODE_KINDS_T);
        // the save's grid: (kind, a bit per character that activated the node)
        let mut nodes = vec![[0u8; 2]; menus::SAVE_NODES as usize];
        let mut next = nodes.iter_mut();
        for (kind, n, bits) in [(1u8, 8u8, 1u8), (2, 78, 1), (3, 1, 1), (4, 2, 1 << 1)] {
            for _ in 0..n {
                let node = next.next().unwrap();
                *node = [kind, bits];
            }
        }
        m.write_bytes(SAVE_GRID.sym, nodes.as_flattened());
        // every character joined, no weapon or armour, 100 HP, 10 MP and 5 of every stat of their own
        for chr in 0..18u8 {
            let p = ply(chr);
            m.write(p + BONUS_HP, 100u32);
            m.write(p + BONUS_MP, 10u32);
            m.write_bytes(p + BONUS_STAT, &[5; 8]);
            m.write(p + FLAGS, PLY_FLAG_JOIN | PLY_FLAG_JOINED);
            m.write(p + 0x2d, 0xffu8);
            m.write(p + 0x2e, 0xffu8);
            for mode in 0..20u32 {
                m.write(p + LIMIT_COUNT + 2 * mode, u16::MAX);
            }
        }
        // Tidus: 520 HP of his own, Strength 15, and equipment slot 0 for his weapon, with Strength +10%
        let t = ply(0);
        m.write(t + BONUS_HP, 520u32);
        m.write(t + BONUS_MP, 30u32);
        m.write_bytes(t + BONUS_STAT, &[15, 10, 5, 10, 12, 20, 5, 5]);
        m.write(t + 0x2d, 0u8);
        let slot = EQUIPMENT.sym;
        m.write(slot + 2, 1u8);
        m.write(slot + 0xe, 1u16);
        m.write(slot + 0x10, 0xffffu16);
        m.write(slot + 0x12, 0xffffu16);
        m.write(slot + 0x14, 0xffffu16);
        // Yuna: Magic 11 of her own
        m.write_bytes(ply(1) + BONUS_STAT, &[5, 5, 11, 5, 5, 5, 5, 5]);
        // aeons: no bonus of their own
        for chr in 8..18u8 {
            let p = ply(chr);
            m.write(p + BONUS_HP, 0u32);
            m.write(p + BONUS_MP, 0u32);
            m.write_bytes(p + BONUS_STAT, &[0; 8]);
        }
        f
    }

    /// The menus' load of the save, the game's own record: the totals as the grid gives them, then every
    /// character by `MsSetSaveParam`, encounters on and everyone at full HP and MP. What the game writes into
    /// the file is this.
    fn the_menus_load(f: &mut Fixture) {
        let g = TOTALS.sym;
        let m = &mut f.mem;
        m.write(g, 78i32);
        m.write(g + 8, 40u8);
        m.write(g + 0x10, 1u16 << 10);
        m.write(g + 0x1c + 8, 6u8);
        m.write(g + 0x1c + 8 + 2, 6u8);
        ENCOUNT_ON.set(m, 1);
        for chr in 0..0x12u32 {
            ms_set_save_param(m, chr);
        }
        for chr in 0..0x12u8 {
            let p = ply(chr);
            let (hp, mp) = (m.read::<u32>(p + MAX_HP), m.read::<u32>(p + MAX_MP));
            m.write(p + HP, hp);
            m.write(p + MP, mp);
        }
    }

    /// The save as its file holds it: the save block.
    fn save_block(f: &Fixture) -> Vec<u8> {
        let at = (SAVE_DATA_BASE - BASE) as usize;
        f.mem.bytes[at..at + SAVE_BLOCK].to_vec()
    }

    /// The developers' loader at boot (`TkDebugLoadViewerSave`): the block copied over `g_SaveData`, the map
    /// jumped to, and no rebuild. The totals are outside the block and stay as they were: empty as a fresh
    /// boot leaves them (`stale` false), or an earlier game's.
    fn developers_loader(f: &mut Fixture, block: &[u8], stale: bool) {
        f.mem.write_bytes(SAVE_DATA_BASE, block);
        if !stale {
            ms_init_chr_ability_map(&mut f.mem);
        }
    }

    /// The save editor's Attributes page of `chr`, as the host reads it.
    fn stats(f: &Fixture, chr: u8) -> Value {
        crate::save_editor::read_section(&MemSrc(&f.mem), &format!("stats:{chr}"))
            .expect("stats")
            .expect("a game is loaded")
    }

    struct MemSrc<'a>(&'a VecMem);

    impl crate::battle::Source for MemSrc<'_> {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            self.0.read_bytes(addr, out);
            true
        }
    }

    /// Tidus's page as the brief's numbers: (with gear, before gear, before gear's lowest, max HP, base max HP,
    /// the grid's part of it).
    fn tidus(f: &Fixture) -> [i64; 6] {
        let out = stats(f, 0);
        ["strength", "base_strength", "min_strength", "max_hp", "base_max_hp", "min_max_hp"]
            .map(|key| out[key].as_i64().unwrap())
    }

    /// Another game loaded before: the totals of a save with another grid (Tidus Strength +9 and seven HP
    /// nodes, Yuna Magic +30), worked into the records.
    fn an_earlier_game(f: &mut Fixture) {
        let g = TOTALS.sym;
        let m = &mut f.mem;
        m.write_bytes(g, &[0u8; 0xe0]);
        m.write(g, 7i32);
        m.write(g + 8, 9u8);
        m.write(g + 0x1c + 8 + 2, 30u8);
        for chr in 0..0x12u32 {
            ms_set_save_param(m, chr);
        }
    }

    /// Tidus's Strength before gear, with gear, and his base max HP: what reads wrong without the totals.
    fn tidus_reads(f: &Fixture) -> (i32, u8, i32) {
        (f.before_gear(0)[0], f.mem.read::<u8>(ply(0) + STAT), f.before_gear(0)[8])
    }

    /// Where two memories first differ (the byte from each), so a failed comparison prints one address and
    /// not the fixture's twenty megabytes.
    fn first_diff(a: &[u8], b: &[u8]) -> Option<(usize, u8, u8)> {
        a.iter().zip(b).position(|(x, y)| x != y).map(|i| (i, a[i], b[i]))
    }

    const TIDUS_LINE: &str = "Tidus Strength 15 -> 55, max HP 520 -> 4420";
    const OTHERS: &str = "Yuna Strength 5 -> 11, max HP 100 -> 100; Auron Strength 5 -> 5, max HP 100 -> 100; \
                          Kimahri Strength 5 -> 5, max HP 100 -> 100; Wakka Strength 5 -> 5, max HP 100 -> 100; \
                          Lulu Strength 5 -> 5, max HP 100 -> 100; Rikku Strength 5 -> 5, max HP 100 -> 100";
    const REBUILT: &str =
        "devboot: developer save 108: the sphere grid's totals rebuilt after the developers' loader: ";

    #[test]
    fn a_developer_save_boots_with_the_grid_in_its_stats() {
        let mut f = game();
        the_menus_load(&mut f);
        let loaded = f.mem.bytes.clone();
        let block = save_block(&f);
        developers_loader(&mut f, &block, false);
        // The game's own values are held, but before gear only the bonus is read
        assert_eq!(tidus_reads(&f), (15, 60, 520));
        let mut state = State { save: 108, waited: 0 };
        let line = state.serve(&mut f);
        // Strength is the bonus, the grid's and the gear's: 15 + 40 before gear, a tenth more with the weapon
        assert_eq!(
            tidus_reads(&f),
            (55, 60, 4420),
            "a character's Strength after a dev boot is base + sphere grid + gear, not the bonus alone"
        );
        let [strength, base, grid, max_hp, base_max_hp, grid_hp] = tidus(&f);
        assert_eq!((base, grid, strength, base_max_hp, grid_hp, max_hp), (55, 40, 60, 4420, 3900, 4420));
        assert_eq!(line, Some(format!("{REBUILT}{TIDUS_LINE}; {OTHERS}")));
        // the totals are the grid's again: Tidus's Strength and HP nodes, the node that teaches 0x300a
        let g = TOTALS.sym;
        assert_eq!(
            (f.mem.read::<i32>(g), f.mem.read::<u8>(g + 8), f.mem.read::<u16>(g + 0x10)),
            (78, 40, 1 << 10)
        );
        assert_eq!(f.mem.read::<u16>(ply(0) + 0x3e) & (1 << 10), 1 << 10);
        // Yuna, and the aeons from her: Valefor's Magic is hers, his maximum HP half of hers (the fixture's
        // ply_rom), both without a bonus of his own
        let yuna = stats(&f, 1);
        assert_eq!((yuna["base_strength"].clone(), yuna["base_magic"].clone()), (json!(11), json!(17)));
        let valefor = stats(&f, 8);
        assert_eq!((valefor["magic"].clone(), valefor["max_hp"].clone()), (json!(17), json!(50)));
        // the menus' load path, whole: eiAbmParaGet() alone, and in it MsSetSaveParam for all eighteen
        assert_eq!(&f.asked[..2], &[(EI_ABM_PARA_GET, vec![]), (menus::INIT_CHR_ABILITY_MAP, vec![])]);
        let all = f.asked.iter().position(|c| *c == (menus::SET_SAVE_PARAM_ALL, vec![])).expect("MsSetSaveParamAll");
        let eighteen: Vec<_> = (0..0x12u32).map(|chr| (MS_SET_SAVE_PARAM, vec![chr])).collect();
        assert_eq!(f.asked[all + 1..], eighteen[..]);
        assert_eq!(f.asked.iter().filter(|c| c.0 == EI_ABM_PARA_GET).count(), 1);
        // and the game's own record again, byte for byte
        assert_eq!(first_diff(&f.mem.bytes, &loaded), None);
        // nothing waits any more
        assert_eq!(state, State::default());
        assert_eq!(state.serve(&mut f), None);
        assert_eq!(f.asked.len(), all + 19);
    }

    #[test]
    fn an_earlier_game_totals_do_not_last_into_the_next_boot() {
        let mut f = game();
        the_menus_load(&mut f);
        let loaded = f.mem.bytes.clone();
        let block = save_block(&f);
        // another save was loaded: the totals are its grid's, and its records were worked out from them
        an_earlier_game(&mut f);
        assert_eq!(tidus_reads(&f), (24, 26, 870));
        developers_loader(&mut f, &block, true);
        // The block is the file's, so the game's own values are held again; before gear reads the other grid
        assert_eq!(tidus_reads(&f), (24, 60, 870));
        let line = State { save: 108, waited: 0 }.serve(&mut f);
        assert_eq!(tidus_reads(&f), (55, 60, 4420));
        assert_eq!(
            line,
            Some(format!(
                "{REBUILT}Tidus Strength 24 -> 55, max HP 870 -> 4420; {OTHERS}"
            ))
        );
        assert_eq!(first_diff(&f.mem.bytes, &loaded), None);
    }

    #[test]
    fn a_rebuild_waits_for_a_battle_and_gives_up_after_a_bound() {
        let mut f = game();
        the_menus_load(&mut f);
        let block = save_block(&f);
        for flag in [BATTLE, BATTLE_PENDING] {
            developers_loader(&mut f, &block, false);
            f.mem.write(flag, 1u8);
            let held = f.mem.bytes.clone();
            let mut state = State { save: 108, waited: 0 };
            for _ in 0..MAX_WAIT {
                assert_eq!(state.serve(&mut f), None);
            }
            assert_eq!((state.waited, state.save, f.asked.len()), (MAX_WAIT, 108, 0));
            assert_eq!(first_diff(&f.mem.bytes, &held), None, "nothing is touched while a battle runs");
            // the battle over: the rebuild runs
            f.mem.write(flag, 0u8);
            assert_eq!(state.serve(&mut f), Some(format!("{REBUILT}{TIDUS_LINE}; {OTHERS}")));
            assert_eq!(tidus_reads(&f), (55, 60, 4420));
            assert_eq!(state, State::default());
            // a battle that never ends: dropped, once, with a line
            f.asked.clear();
            developers_loader(&mut f, &block, false);
            f.mem.write(flag, 1u8);
            let held = f.mem.bytes.clone();
            let mut state = State { save: 108, waited: 0 };
            for _ in 0..MAX_WAIT {
                assert_eq!(state.serve(&mut f), None);
            }
            assert_eq!(
                state.serve(&mut f).as_deref(),
                Some(
                    "devboot: developer save 108: the sphere grid's totals were not rebuilt: a battle was still \
                     running 600 frames later"
                )
            );
            assert_eq!((state, f.asked.as_slice()), (State::default(), [].as_slice()));
            assert_eq!(first_diff(&f.mem.bytes, &held), None);
            assert_eq!(state.serve(&mut f), None);
            f.mem.write(flag, 0u8);
        }
    }

    #[test]
    fn nothing_waits_and_nothing_happens() {
        let mut f = game();
        the_menus_load(&mut f);
        let block = save_block(&f);
        developers_loader(&mut f, &block, false);
        let before = f.mem.bytes.clone();
        let mut state = State::default();
        assert_eq!(state.serve(&mut f), None);
        assert_eq!((f.asked.as_slice(), f.mem.bytes == before), ([].as_slice(), true));
    }

    #[test]
    fn a_rebuild_note_is_not_a_developer_saves_answer() {
        // A dev-save request is answered once ("developer save N map M ..."); the rebuild's own lines follow it
        // in the request results. They carry a prefix no request answer has, so a reader that picks the request's
        // answer can tell them apart (lane B496). All three forms: rebuilt, given up in a battle, refused.
        let mut f = game();
        the_menus_load(&mut f);
        let block = save_block(&f);
        developers_loader(&mut f, &block, false);
        let rebuilt = State { save: 108, waited: 0 }.serve(&mut f).expect("rebuilt");
        assert!(rebuilt.starts_with("devboot: "), "{rebuilt}");
        assert!(!rebuilt.starts_with("developer save"), "not an answer: {rebuilt}");
        assert!(
            rebuilt.starts_with("devboot: developer save 108: the sphere grid's totals rebuilt"),
            "{rebuilt}"
        );
        developers_loader(&mut f, &block, false);
        f.mem.write(BATTLE, 1u8);
        let mut state = State { save: 108, waited: 0 };
        for _ in 0..MAX_WAIT {
            assert_eq!(state.serve(&mut f), None);
        }
        let gave_up = state.serve(&mut f).expect("gave up");
        assert!(
            gave_up.starts_with(
                "devboot: developer save 108: the sphere grid's totals were not rebuilt: a battle was still running"
            ),
            "{gave_up}"
        );
        f.mem.write(BATTLE, 0u8);
        developers_loader(&mut f, &block, false);
        f.fails = true;
        let refused = State { save: 108, waited: 0 }.serve(&mut f).expect("refused");
        assert!(
            refused.starts_with("devboot: developer save 108: the sphere grid's totals were not rebuilt: "),
            "{refused}"
        );
    }

    #[test]
    fn a_refused_call_is_reported_once_and_changes_nothing() {
        let mut f = game();
        the_menus_load(&mut f);
        let block = save_block(&f);
        developers_loader(&mut f, &block, false);
        let before = f.mem.bytes.clone();
        f.fails = true;
        let mut state = State { save: 108, waited: 0 };
        assert_eq!(
            state.serve(&mut f).as_deref(),
            Some(
                "devboot: developer save 108: the sphere grid's totals were not rebuilt: the game refused the \
                 call (the fixture was told to)"
            )
        );
        assert_eq!((state, f.mem.bytes == before, f.asked.len()), (State::default(), true, 1));
        assert_eq!(state.serve(&mut f), None);
        assert_eq!(f.asked.len(), 1);
    }
}
