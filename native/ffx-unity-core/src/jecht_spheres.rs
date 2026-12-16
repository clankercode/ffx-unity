// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B436 (jecht-sphere-map): the Jecht Spheres placed in the rooms.
//!
//! A Jecht Sphere is a type-1 worker whose `e0` sets the memory sphere's model (`SetModel 0x5045`) and keeps it
//! hidden until the story is past a gate (`story_progress > 1450`, the scene at Lake Macalania) and its own bit of
//! the save's sphere flags is still clear. Then it places the model (`setPosition` or `0x0126`, `x y z`) and shows
//! it. Its talk entry asks (`0x013b`), sets the bit with an `or`, and changes into the sphere's memory scene, which
//! counts the viewing up in the byte after the flags. So a room's spheres, their places and their bits all come from
//! the room's own event script: nothing here is a list of spheres.
//!
//! The flags are ATEL storage-0 `0xa90`, a `u8[2]` (`g_SaveData + 0xc7c`; the game's `JechtSpheresSeen`): the first
//! byte is the eight spheres up to Macalania, bit 0 of the second is Mushroom Rock's, so the nine use bits 0..=8.
//! The byte after them (`0xa93`, `JechtSpheresCollected`) counts the spheres watched. The byte between, `0xa92`,
//! is not a sphere's: the Cid's ship scripts use it as a flag of their own (`cdsp0700` sets it, `cdsp0000` reads
//! and clears it), so nothing is counted there. The game's tenth sphere is
//! the recording Auron shows on the S.S. Winno (`swin0200`, story 380..400): no script sets a bit for it and no
//! worker places it, so there is nothing to mark. The key item "Jecht's Sphere" (`0xa020`) is never granted by a
//! script: the developers' saves hold it exactly once they have watched a sphere.

use std::collections::HashMap;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock};

use ffx_script::opcode::by_name;
use ffx_script::{Instr, Script};

/// The memory sphere's model (`SetModel 0x5045`).
const SPHERE_MODEL: i32 = 0x5045;
const SET_MODEL: u16 = 0x0001;
const SET_POSITION: u16 = 0x0013;
const SET_POSITION_0126: u16 = 0x0126;
/// ATEL storage-0 offset of the save's `u8[2]` of sphere flags.
pub const FLAGS: u32 = 0xa90;
/// ATEL storage-0 offset of `story_progress`.
const STORY: u32 = 0xa00;
/// The bits the placed spheres use in [`FLAGS`], a byte each: the census pins them.
pub const PLACED_MASK: [u8; 2] = [0xff, 0x01];
/// One Jecht Sphere a room's event script places, in the game's field space (y down).
#[derive(Debug, Clone, Copy, PartialEq)]
pub(crate) struct Placed
{
    pub x: f32,
    pub y: f32,
    pub z: f32,
    /// Its bit of [`FLAGS`]: byte `bit / 8`, mask `1 << (bit % 8)`.
    pub bit: u8,
    /// The story value the sphere stays hidden until (`story_progress` must be greater).
    pub story: u16,
}

fn native(i: &Instr) -> Option<u16>
{
    let func = by_name("func").unwrap_or(0xff);
    let func_facc = by_name("func_facc").unwrap_or(0xff);
    if i.opcode == func || i.opcode == func_facc { i.operand } else { None }
}

/// An immediate (`pushimm`) or a constant (`pushc`).
fn int(s: &Script, w: usize, i: &Instr) -> Option<i32>
{
    if is("pushimm", i) {
        return Some(i32::from(i.operand?.cast_signed()));
    }
    if is("pushc", i) {
        return s.int_const(w, i.operand?);
    }
    None
}

/// A float constant (`pushfc`), or an integer one as a float.
fn float(s: &Script, w: usize, i: &Instr) -> Option<f32>
{
    if is("pushfc", i) {
        return s.float_const(w, i.operand?);
    }
    let v = int(s, w, i)?;
    #[allow(clippy::cast_precision_loss)] // an integer constant used as a place
    Some(v as f32)
}

fn is(op: &str, i: &Instr) -> bool
{
    Some(i.opcode) == by_name(op)
}

/// The saved variable a `pushv`/`pushva`/`popv`/`popva` operand names: its storage-0 offset, when it is one.
fn saved(s: &Script, w: usize, i: &Instr) -> Option<u32>
{
    let (loc, _) = s.variable(w, i.operand?)?;
    ((loc >> 25) & 7 == 0).then_some(loc & 0xff_ffff)
}

/// The length of the variable a `pushva` operand names when it is the game's sphere flags as the scripts declare
/// them: the array of bytes (`U8`) at storage-0 [`FLAGS`]. A byte an element, so its element 1 is `0xa91`.
fn flag_bytes(s: &Script, w: usize, i: &Instr) -> Option<u16>
{
    let (loc, len) = s.variable(w, i.operand?)?;
    ((loc >> 28) == U8 && (loc >> 25) & 7 == 0 && loc & 0xff_ffff == FLAGS).then_some(len)
}

/// The ATEL type of a one-byte variable (`var::U8` in ffx-rust's script VM).
const U8: u32 = 0;

/// The sphere one worker places, when it is one: the pickup's whole shape, in that worker's code.
pub(crate) fn worker(s: &Script, w: usize, code: &[Instr]) -> Option<Placed>
{
    // the memory sphere's model
    if !code.windows(2).any(|p| native(&p[1]) == Some(SET_MODEL) && int(s, w, &p[0]) == Some(SPHERE_MODEL)) {
        return None;
    }
    // `pushimm INDEX; pushva FLAGS; pushimm MASK; and`: the bit the sphere is shown while clear
    let test = (1..code.len().saturating_sub(2)).find(|&n| {
        is("pushva", &code[n]) && flag_bytes(s, w, &code[n]) == Some(2) && is("and", &code[n + 2])
    })?;
    let flags_var = code[test].operand;
    let index = int(s, w, &code[test - 1])?;
    let mask = int(s, w, &code[test + 1])?;
    // `pushv story; pushimm GATE; gt` before it: the sphere stays hidden until the story is past the gate
    let story = code[..test].windows(3).rev().find_map(|p| {
        (is("pushv", &p[0]) && saved(s, w, &p[0]) == Some(STORY) && is("gt", &p[2]))
            .then(|| int(s, w, &p[1]))
            .flatten()
    })?;
    // `pushva FLAGS; pushimm MASK; or; popva FLAGS`: the pickup sets its bit
    if !code.windows(4).any(|p| {
        is("pushva", &p[0])
            && p[0].operand == flags_var
            && is("or", &p[2])
            && is("popva", &p[3])
            && p[3].operand == flags_var
            && int(s, w, &p[1]) == Some(mask)
    }) {
        return None;
    }
    // the first `setPosition` after the test, three constants before it
    let at = (test..code.len().saturating_sub(3)).find(|&j| {
        matches!(native(&code[j + 3]), Some(SET_POSITION | SET_POSITION_0126))
            && code[j..j + 3].iter().all(|i| float(s, w, i).is_some())
    })?;
    let (x, y, z) = (float(s, w, &code[at])?, float(s, w, &code[at + 1])?, float(s, w, &code[at + 2])?);
    // one bit of one of the two bytes
    if !(0..=1).contains(&index) || mask <= 0 || mask > 0x80 || mask & (mask - 1) != 0 || !x.is_finite() || !y.is_finite() || !z.is_finite() {
        return None;
    }
    let bit = u8::try_from(index * 8 + i32::try_from(mask.trailing_zeros()).unwrap_or(8)).ok()?;
    Some(Placed { x, y, z, bit, story: u16::try_from(story).unwrap_or(u16::MAX) })
}

/// Every sphere one event script places, in worker order.
pub(crate) fn scan(script: &Script) -> Vec<Placed>
{
    script
        .workers()
        .iter()
        .enumerate()
        .filter_map(|(k, w)| script.decode(w.range.clone()).ok().and_then(|code| worker(script, k, &code)))
        .collect()
}

/// How many of the placed bits a save's two flag bytes hold.
pub(crate) fn taken(bytes: [u8; 2]) -> u32
{
    (bytes[0] & PLACED_MASK[0]).count_ones() + (bytes[1] & PLACED_MASK[1]).count_ones()
}

/// The number of placed spheres there are (the bits of [`PLACED_MASK`]).
pub(crate) fn total() -> u32
{
    PLACED_MASK[0].count_ones() + PLACED_MASK[1].count_ones()
}

enum Room
{
    Reading,
    Read(Arc<[Placed]>),
}

fn rooms() -> &'static Mutex<HashMap<u16, Room>>
{
    static ROOMS: OnceLock<Mutex<HashMap<u16, Room>>> = OnceLock::new();
    ROOMS.get_or_init(|| Mutex::new(HashMap::new()))
}

/// The spheres room `map`'s event script places, from the classic archive: `None` on the first ask (the script is
/// then being read on a thread of its own; ask again) and without the archive. Read once per map.
pub(crate) fn room(map: u16) -> Option<Arc<[Placed]>>
{
    let mut all = lock(rooms());
    match all.get(&map) {
        Some(Room::Read(placed)) => Some(Arc::clone(placed)),
        Some(Room::Reading) => None,
        None => {
            all.insert(map, Room::Reading);
            drop(all);
            let spawned = std::thread::Builder::new()
                .name("ffxu jecht spheres".into())
                .spawn(move || {
                    let placed = read_room(map).unwrap_or_default();
                    lock(rooms()).insert(map, Room::Read(placed.into()));
                });
            if spawned.is_err() {
                lock(rooms()).insert(map, Room::Read(Vec::new().into()));
            }
            None
        }
    }
}

fn read_room(map: u16) -> Option<Vec<Placed>>
{
    let classic = crate::classic::classic();
    let (path, ..) = classic.resolve_event_script(map, "")?;
    let bytes = classic.read_archive(&path).ok()?;
    let container = ffx_script::Container::parse(bytes).ok()?;
    Some(scan(&container.script))
}

fn lock<T>(m: &Mutex<T>) -> MutexGuard<'_, T>
{
    m.lock().unwrap_or_else(std::sync::PoisonError::into_inner)
}

#[cfg(test)]
mod tests
{
    use std::collections::{BTreeMap, BTreeSet};

    use super::{FLAGS, PLACED_MASK, SET_MODEL, SPHERE_MODEL, STORY, int, is, native, saved, taken, total, worker};
    use ffx_script::opcode::by_name;

    /// The byte after the flags: how many spheres were watched.
    const WATCHED: u32 = 0xa93;
    /// The byte between the two: another script's flag, never a sphere's.
    const BETWEEN: u32 = 0xa92;
    /// A save file is `g_SaveData` from `+0x40` on.
    const GAMEDATA: u32 = 0x40;
    /// ATEL storage-0 starts at `g_SaveData + 0x1ec`.
    const STORAGE0: u32 = 0x1ec;
    /// The key items' bitmap (`g_SaveImportant`, 128 bits) in `g_SaveData` terms.
    const KEY_ITEMS: u32 = 0x448c;
    const JECHT_SPHERE_ITEM: u16 = 0xa020;
    /// The S.S. Winno, where the story shows a sphere that leaves no bit.
    const WINNO: u16 = 94;

    /// The nine placed spheres: (event, map, bit, x, y, z, the memory scene its pickup changes to).
    const PLACED: [(&str, u16, u8, f32, f32, f32, u16); 9] = [
        ("bsvr0000", 17, 0, -147.837, -35.161, -3.406, 337),    // Besaid Village, the crater
        ("kami0000", 140, 1, 62.4, -10.5, 403.0, 332),          // Thunder Plains, the south end
        ("genk0600", 235, 2, 186.859, 0.0, 13.668, 333),        // Moonflow, the south bank
        ("mihn0400", 115, 3, 90.764, 22.880, -1572.276, 334),   // Mi'ihen Highroad, the old road
        ("lchb1300", 72, 4, 13.903, -0.297, 26.407, 335),       // Luca, the Aurochs' locker room
        ("slik0300", 154, 5, 10.986, 0.0, -7.824, 336),         // S.S. Liki, the deck
        ("mtgz0100", 244, 6, -454.190, -191.164, 637.502, 383), // Mt. Gagazet, the mountain cave
        ("mcfr0000", 110, 7, 210.053, 69.284, 133.272, 339),    // Macalania Woods, by the travel agency
        ("kino0500", 128, 8, 140.326, -160.595, 47.951, 253),   // Mushroom Rock Road, by the crane
    ];

    fn importer(test: &str) -> Option<ffx_import::Importer>
    {
        let game_dir = crate::test_support::game_dir(test)?;
        Some(ffx_import::Importer::open(&game_dir).expect("open importer"))
    }

    /// Every event script, with what its workers do with the spheres' bytes.
    struct Census
    {
        events: usize,
        /// (event, map, bit, x, y, z, the scene its pickup changes to).
        spheres: Vec<(String, u16, u8, f32, f32, f32, u16)>,
        /// Workers that set the sphere's model but place no sphere: story props and Baaj's compilation sphere.
        props: usize,
        /// (event, worker) that read or write the sphere bytes or the watched byte outside a pickup or its scene.
        touches: Vec<(String, usize)>,
        /// (map, event) of the scripts that write the watched byte.
        watchers: BTreeMap<u16, String>,
        /// (map, event) of the scripts that touch the byte between the flags and the watched byte.
        others: BTreeMap<u16, String>,
    }

    fn survey(importer: &ffx_import::Importer) -> Census
    {
        let pushv = by_name("pushv").unwrap();
        let popv = by_name("popv").unwrap();
        let pushva = by_name("pushva").unwrap();
        let popva = by_name("popva").unwrap();
        // the nine memory scenes are allowed to write the watched byte: that is their job
        let scenes: BTreeSet<u16> = PLACED.iter().map(|&(_, _, _, _, _, _, scene)| scene).collect();
        let mut c = Census {
            events: 0,
            spheres: Vec::new(),
            props: 0,
            touches: Vec::new(),
            watchers: BTreeMap::new(),
            others: BTreeMap::new(),
        };
        let vars = [pushv, popv, pushva, popva];
        for e in importer.map_table().levels.iter().flat_map(|l| l.events.iter()) {
            let Ok(raw) = importer.read(&e.script) else { continue };
            let Ok(parsed) = ffx_script::Container::parse(raw) else { continue };
            c.events += 1;
            let s = &parsed.script;
            let name = e.name.to_ascii_lowercase();
            for (k, w) in s.workers().iter().enumerate() {
                let Ok(code) = s.decode(w.range.clone()) else { continue };
                let model = code.windows(2).any(|p| native(&p[1]) == Some(SET_MODEL) && int(s, k, &p[0]) == Some(SPHERE_MODEL));
                let placed = worker(s, k, &code);
                if code.iter().any(|i| vars.contains(&i.opcode) && saved(s, k, i) == Some(BETWEEN)) {
                    c.others.insert(e.map, name.clone());
                }
                if model && placed.is_none() {
                    c.props += 1;
                }
                if let Some(p) = placed {
                    // the pickup's map change: `pushimm SCENE; pushimm 0; func 0x0011 / 0x010b`
                    let scene = code.windows(3).find_map(|q| {
                        (is("pushimm", &q[0]) && matches!(native(&q[2]), Some(0x0011) | Some(0x010b)))
                            .then(|| u16::try_from(i32::from(q[0].operand?.cast_signed())).ok())
                            .flatten()
                    });
                    c.spheres.push((name.clone(), e.map, p.bit, p.x, p.y, p.z, scene.unwrap_or(0)));
                    continue;
                }
                for i in &code {
                    let sphere_byte = vars.contains(&i.opcode) && matches!(saved(s, k, i), Some(FLAGS) | Some(WATCHED));
                    if sphere_byte && !scenes.contains(&e.map) {
                        c.touches.push((name.clone(), k));
                    }
                    // `pushv WATCHED; pushimm 1; add; popv WATCHED`: the scene counts the viewing up
                    if (i.opcode == popv || i.opcode == popva) && saved(s, k, i) == Some(WATCHED) {
                        c.watchers.insert(e.map, name.clone());
                    }
                }
            }
        }
        c
    }

    /// Every event script of the game: exactly nine workers place a Jecht Sphere, each with its own bit 0..=8
    /// behind the same story gate 1450, and no other worker reads or writes the spheres' bytes outside a pickup
    /// or a memory scene. Pins each sphere's room and place, so a new game version moves one only on purpose.
    /// Writes the census to `FFXU_JECHT_CENSUS` when set.
    #[test]
    fn nine_spheres_are_placed_by_their_rooms_scripts()
    {
        let test = "jecht_spheres::nine_spheres_are_placed_by_their_rooms_scripts";
        let Some(importer) = importer(test) else { return };
        let c = survey(&importer);
        assert!(c.events > 300, "read {} event scripts", c.events);
        if let Some(out) = std::env::var_os("FFXU_JECHT_CENSUS") {
            let mut text = format!("event map bit x y z scene (props {}, other touches {})\n", c.props, c.touches.len());
            for s in c.spheres.iter() {
                text.push_str(&format!("{} {} {} {:.3} {:.3} {:.3} {}\n", s.0, s.1, s.2, s.3, s.4, s.5, s.6));
            }
            std::fs::write(out, text).expect("write census");
        }
        let mut want: Vec<_> = PLACED.iter().map(|&(n, m, b, x, y, z, scene)| (n.to_string(), m, b, x, y, z, scene)).collect();
        want.sort_by_key(|s| s.2);
        let mut found = c.spheres.clone();
        found.sort_by_key(|s| s.2);
        assert_eq!(found.len(), want.len(), "placed spheres: {found:#?}");
        for (f, w) in found.iter().zip(&want) {
            assert_eq!((&f.0, f.1, f.2, f.6), (&w.0, w.1, w.2, w.6), "a sphere moved: {f:?} against {w:?}");
            for (a, b) in [(f.3, w.3), (f.4, w.4), (f.5, w.5)] {
                assert!((a - b).abs() < 0.01, "{f:?}: its place {a} against {b}");
            }
        }
        assert!(c.touches.is_empty(), "other reads or writes of the spheres' bytes: {:?}", c.touches);
        assert_eq!(c.props, 13, "the other workers that set the sphere's model");
        assert_eq!(total(), 9);
        // the byte between the flags and the watched one belongs to the Cid's ship scripts alone
        let others: Vec<(u16, String)> = c.others.into_iter().collect();
        assert_eq!(others, vec![(64, "cdsp0700".to_string()), (71, "cdsp0000".to_string())]);
        // the S.S. Winno of the story places none and never touches the bytes (nothing to mark: its tenth sphere)
        assert!(!c.spheres.iter().any(|s| s.1 == WINNO));
    }

    /// The nine memory scenes each count the viewing up in the byte after the flags, and no other script writes it.
    #[test]
    fn the_memory_scenes_count_the_viewings()
    {
        let test = "jecht_spheres::the_memory_scenes_count_the_viewings";
        let Some(importer) = importer(test) else { return };
        let c = survey(&importer);
        let scenes: BTreeSet<u16> = PLACED.iter().map(|&(_, _, _, _, _, _, scene)| scene).collect();
        assert_eq!(scenes.len(), 9, "nine scenes, one per sphere");
        assert_eq!(c.watchers.keys().copied().collect::<Vec<_>>(), scenes.iter().copied().collect::<Vec<_>>(), "who writes the watched byte");
    }

    /// The developers' saves: the bits are set when a sphere is taken, the watched byte counts them, the key item
    /// comes with the first, and no save holds a sphere before the story gate. Pins where the bytes are.
    #[test]
    fn the_developers_saves_agree_with_the_scripts()
    {
        let test = "jecht_spheres::the_developers_saves_agree_with_the_scripts";
        let Some(importer) = importer(test) else { return };
        let (flags, watched, story) = (FLAGS + STORAGE0 + GAMEDATA, WATCHED + STORAGE0 + GAMEDATA, STORY + STORAGE0 + GAMEDATA);
        assert_eq!((flags, watched, story), (0xcbc, 0xcbf, 0xc2c), "the bytes in a save file");
        let mut reads = 0;
        for n in 1..=110u16 {
            let Ok(b) = importer.read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}")) else { continue };
            reads += 1;
            let at = |o: u32| o as usize;
            let u16_at = |o: u32| u16::from_le_bytes([b[at(o)], b[at(o) + 1]]);
            let bytes = [b[at(flags)], b[at(flags + 1)]];
            let seen = b[at(watched)];
            let item_at = at(KEY_ITEMS + GAMEDATA) + (usize::from(JECHT_SPHERE_ITEM & 0xfff) / 8);
            let item = (b[item_at] >> (JECHT_SPHERE_ITEM & 7)) & 1 != 0;
            let taken = taken(bytes);
            assert_eq!(u32::from(seen), taken, "save {n}: the watched byte counts the taken spheres");
            assert_eq!(item, seen >= 1, "save {n}: the key item comes with the first sphere");
            assert!(u16_at(story) > 1450 || taken == 0, "save {n}: a sphere before the story gate");
        }
        assert!(reads > 60, "read {reads} developer saves");
    }

    /// The flag read on its own: one bit per placed sphere, the nine bits the scripts use, nothing else counted.
    #[test]
    fn the_flag_read_counts_the_placed_bits_only()
    {
        assert_eq!(total(), 9);
        assert_eq!(taken([0, 0]), 0);
        assert_eq!(taken([u8::MAX; 2]), 9);
        assert_eq!(taken(PLACED_MASK), 9);
        // the rest of the second byte is not the spheres'
        assert_eq!(taken([0, 0xfe]), 0);
        assert_eq!(taken([0x81, 0x01]), 3);
        assert_eq!(taken([0xd2, 0x00]), 4);
    }
}
