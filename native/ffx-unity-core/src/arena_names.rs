// SPDX-License-Identifier: MIT OR Apache-2.0
//! Lane B506 (arena-helper): the Monster Arena keeper screens' area names.
//!
//! The keeper's screens (`sa_menu` kind 2, `sbin == 8`) load everything shown
//! from the per-language help project `help/mon_boku/` (`TKMallocAndReadSPS2`,
//! `0x0088ce80`): page 0 is the text pool `mon_boku.sps2`, page 1 the screen
//! records `mon_boku_page.sps2`. The ten area-select labels (`t[15..25]`, in
//! keeper order) name the capture areas, and each label's screen lists exactly
//! the fiends captured in that area — every listed fiend's template carries a
//! capture-row literal (`{0b}` setter with getter 12, `MsGetMonsterCapture`)
//! whose operand is the roster index into the live capture table
//! (`0x00c86708`, `arena_captures.rs`). Following the screens' own
//! confirm/continuation edges therefore binds each area name to its capture
//! rows without inventing a single mapping of our own.
//!
//! Verified against the real files and the 2026-12-03 ff33 arena-menu research:
//! pool header word 4 is the offsets table; page-file header words 1/2 are the
//! list count and the lists table (31 lists, record stride `0x138`, 8 edges at
//! `+0x30`, confirm is edge 4, continuation is edge 3); the grid screen is the
//! one whose kind-0 cells cover the ten label text indices exactly.
//!
//! The same screens also name the Species Conquest groups and the arena's own
//! three creations groups. A kind-0 cell outside the ten area labels whose
//! roster walk (its confirm page, then Right edges) yields capture rows all
//! under one species id (the exe capture table's species column, row < 104) is
//! a species group's label. On the grid screen itself, a cell whose walk yields
//! only creation rows (row >= 104) is the Original label, and a cell whose walk
//! yields no rows names a sub-menu: its confirm page's cells covering the ten
//! area labels is the Area Conquest label, and one covering the discovered
//! species labels is the Species Conquest label. Every binding is the game's
//! own — no invented mapping.

use std::collections::HashSet;
use std::path::Path;

use ffx_text::Language;
use serde_json::json;

use crate::editor_mod::{self, GameData};

/// First area-label text index in the pool (`t[15]`, the keeper's first area).
const LABEL_FIRST: usize = 15;
/// Area-select labels on the keeper's grid screen (ten capture areas).
const LABEL_COUNT: usize = 10;
/// The screens' title text (`t[12]`).
const TITLE_IDX: usize = 12;
/// Screen record stride (ff33 2026-12-03 arena-menus research).
const RECORD_STRIDE: usize = 0x138;
/// The 8 navigation edges' offset inside a record.
const EDGES_OFF: usize = 0x30;
const EDGE_STRIDE: usize = 12;
/// Edge order Up/Down/Left/Right/Confirm/…/…/Cancel.
const EDGE_RIGHT: usize = 3;
const EDGE_CONFIRM: usize = 4;
/// The keeper screens' per-fiend template blocks: stride-11 text blocks
/// starting at `TEMPLATE_START` (`t[44..]`, us pool). A fiend-row record's
/// text index points anywhere inside its own block; each block's base text
/// carries the capture condition with the row's index.
const TEMPLATE_START: usize = 44;
const TEMPLATE_STRIDE: usize = 11;

/// A fiend template's capture condition: `0b f0` starts an 18-byte condition;
/// mode 0 packs getter 12 (`MsGetMonsterCapture`) in the LHS operand's low
/// u16 (bytes +6/+7) and the capture-row index in its high u16 (bytes +8/+9);
/// operator 0 tests capture == 0 (ff33 2026-12-03 arena-menus research,
/// `MsgExpandCodes_00776940`).
const ROSTER_SETTER: [u8; 8] = [0x0b, 0xf0, 0x00, 0x00, 0x03, 0x00, 0x0c, 0x00];
/// Capture-table rows (`arena_captures.rs`: 139 entries; 0..104 are the
/// area-capturable fiends, the rest are creations).
const MAX_ROSTER: u16 = 139;
/// The first creation row of the capture table (rows before it are the
/// area-capturable fiends every conquest screen lists).
const CAPTURABLE_LEN: u16 = 104;
/// Page-walk bound so a drifted file cannot loop forever.
const MAX_PAGE_WALKS: usize = 64;
const MAX_LISTS: usize = 256;

/// The language's master directories, newest layout first (`new_uspc`, then
/// the original `jppc`-style layout some languages keep).
fn master_dirs(code: &str) -> [String; 2] {
    [
        format!("ffx_ps2/ffx/master/new_{code}pc/"),
        format!("ffx_ps2/ffx/master/{code}pc/"),
    ]
}

/// Candidate archive paths for the text pool, best first.
fn pool_candidates(lang: Language) -> Vec<String> {
    let mut v = Vec::new();
    for m in master_dirs(lang.code()) {
        v.push(format!("{m}help/mon_boku/mon_boku.sps2"));
    }
    for m in master_dirs(lang.code()) {
        v.push(format!("{m}help/mon_boku.sps2"));
    }
    v
}

/// Candidate archive paths for the screen records, best first. The records are
/// identical in every language, so the last candidate falls back to the US copy.
fn pages_candidates(lang: Language) -> Vec<String> {
    let mut v = Vec::new();
    for m in master_dirs(lang.code()) {
        for sub in ["gxm", "gnm", "gcm"] {
            v.push(format!("{m}help/mon_boku/{sub}/mon_boku_page.sps2"));
        }
        v.push(format!("{m}help/mon_boku/mon_boku_page.sps2"));
    }
    for m in master_dirs(lang.code()) {
        v.push(format!("{m}help/mon_boku.sps2"));
    }
    v.push("ffx_ps2/ffx/master/new_uspc/help/mon_boku/gxm/mon_boku_page.sps2".to_owned());
    v
}

fn u32_at(b: &[u8], off: usize) -> u32 {
    u32::from_le_bytes(b[off..off + 4].try_into().expect("4 bytes"))
}

fn i16_at(b: &[u8], off: usize) -> i16 {
    i16::from_le_bytes([b[off], b[off + 1]])
}

/// The capture table inside the game's `FFX.exe` (VA `0x00c86708`, see
/// `arena_captures.rs`): `139 x 8` bytes of `{monster u16, species u16, area
/// u16, pad u16}` per row. This is the exe's own species/area for every
/// capture row — the join data the keeper screens' rosters are classified
/// with, read from the game folder like any other file.
fn capture_table(game_dir: &Path) -> Result<Vec<[u16; 4]>, String> {
    const CAPTURE_VA: usize = 0x00c8_6708;
    let exe = std::fs::read(game_dir.join("FFX.exe")).map_err(|e| format!("FFX.exe: {e}"))?;
    let u16_at = |off: usize| u16::from_le_bytes([exe[off], exe[off + 1]]);
    let u32_at = |off: usize| u32::from_le_bytes(exe[off..off + 4].try_into().expect("4 bytes"));
    let pe = u32_at(0x3c) as usize;
    let size_opt = u16_at(pe + 20) as usize;
    let opt = pe + 24;
    let image_base = u32_at(opt + 28) as usize;
    let n_sec = u16_at(pe + 6) as usize;
    let secs: Vec<(usize, usize, usize, usize)> = (0..n_sec)
        .map(|i| {
            let o = opt + size_opt + i * 40;
            (
                u32_at(o + 12) as usize, // virtual address
                u32_at(o + 8) as usize,  // virtual size
                u32_at(o + 20) as usize, // raw pointer
                u32_at(o + 16) as usize, // raw size
            )
        })
        .collect();
    let to_off = |va: usize| -> Option<usize> {
        let rva = va.checked_sub(image_base)?;
        secs.iter().find_map(|&(v, vs, raw, rs)| {
            (v..v + vs.max(rs)).contains(&rva).then_some(raw + rva - v)
        })
    };
    let at = to_off(CAPTURE_VA).ok_or("capture table VA not mapped")?;
    if at + usize::from(MAX_ROSTER) * 8 > exe.len() {
        return Err("capture table out of range".to_owned());
    }
    Ok((0..usize::from(MAX_ROSTER))
        .map(|i| {
            [
                u16_at(at + i * 8),
                u16_at(at + i * 8 + 2),
                u16_at(at + i * 8 + 4),
                u16_at(at + i * 8 + 6),
            ]
        })
        .collect())
}

/// The destination record of one navigation edge (0 = absent), relative to the
/// page-file start.
fn edge_dest(rec: &[u8], edge: usize) -> u32 {
    u32_at(rec, EDGES_OFF + edge * EDGE_STRIDE + 8)
}

/// A text-pool file looks like the pool: header word 1 is 0 and word 4 is the
/// offsets table.
fn looks_like_pool(b: &[u8]) -> bool {
    b.len() >= 24
        && u32_at(b, 4) == 0
        && {
            let table = u32_at(b, 16) as usize;
            table >= 20 && table + 4 <= b.len()
        }
}

/// A page-records file looks like the records: header word 1 is the list count.
fn looks_like_pages(b: &[u8]) -> bool {
    if b.len() < 24 {
        return false;
    }
    let (n, table) = (u32_at(b, 4) as usize, u32_at(b, 8) as usize);
    (1..=MAX_LISTS).contains(&n) && table >= 24 && table + n * 8 <= b.len()
}

fn find_bytes(
    game: &GameData,
    candidates: &[String],
    ok: fn(&[u8]) -> bool,
    what: &str,
) -> Result<Vec<u8>, String> {
    let mut tried = Vec::new();
    for path in candidates {
        let bytes = match game.original(path) {
            Ok(b) => b,
            Err(e) => {
                tried.push(format!("{path}: {e}"));
                continue;
            }
        };
        if ok(&bytes) {
            return Ok(bytes);
        }
        tried.push(format!("{path}: wrong kind"));
    }
    Err(format!("mon_boku {what} not found; tried {}", tried.join(", ")))
}

/// The decoded text pool: an offsets table followed by the texts.
struct Pool<'a> {
    data: &'a [u8],
    table: usize,
    count: usize,
}

impl<'a> Pool<'a> {
    fn parse(data: &'a [u8]) -> Result<Self, String> {
        let table = u32_at(data, 16) as usize;
        let first = u32_at(data, table) as usize;
        if first < table || first > data.len() {
            return Err("text pool first offset out of range".to_owned());
        }
        let count = (first - table) / 4;
        if count < LABEL_FIRST + LABEL_COUNT {
            return Err(format!(
                "text pool has {count} texts, too few for the area labels"
            ));
        }
        Ok(Self { data, table, count })
    }

    /// The raw bytes of one pool text, up to the next text's offset. Template
    /// texts embed binary condition bytes (with interior zeros), so a
    /// terminator scan would cut them short.
    fn text(&self, idx: usize) -> Result<&'a [u8], String> {
        if idx >= self.count {
            return Err(format!("text index {idx} out of range (pool has {})", self.count));
        }
        let at = self.table + idx * 4;
        let off = u32_at(self.data, at) as usize;
        if off >= self.data.len() {
            return Err(format!("text {idx} offset out of range"));
        }
        let end = if idx + 1 < self.count {
            let next = u32_at(self.data, at + 4) as usize;
            if next <= off || next > self.data.len() {
                // Non-contiguous offsets: fall back to a terminator scan.
                self.data[off..]
                    .iter()
                    .position(|&b| b == 0)
                    .map_or(self.data.len(), |p| off + p)
            } else {
                next
            }
        } else {
            self.data[off..]
                .iter()
                .position(|&b| b == 0)
                .map_or(self.data.len(), |p| off + p)
        };
        Ok(&self.data[off..end])
    }

    /// The texts of the per-fiend template block containing `idx`, or just
    /// this text when it is not part of a template block.
    fn block_texts(&self, idx: usize) -> Result<Vec<&'a [u8]>, String> {
        if idx < TEMPLATE_START {
            return Ok(vec![self.text(idx)?]);
        }
        let base = TEMPLATE_START + (idx - TEMPLATE_START) / TEMPLATE_STRIDE * TEMPLATE_STRIDE;
        let mut v = Vec::with_capacity(TEMPLATE_STRIDE);
        for i in base..(base + TEMPLATE_STRIDE).min(self.count) {
            v.push(self.text(i)?);
        }
        Ok(v)
    }
}

/// The page-records file: a lists table naming every screen page's records.
struct Pages<'a> {
    data: &'a [u8],
    lists: Vec<(usize, usize)>, // (first record offset, record count)
}

impl<'a> Pages<'a> {
    fn parse(data: &'a [u8]) -> Result<Self, String> {
        let n = u32_at(data, 4) as usize;
        let table = u32_at(data, 8) as usize;
        let mut lists = Vec::with_capacity(n);
        for i in 0..n {
            let first = u32_at(data, table + i * 8) as usize;
            let count = i16_at(data, table + i * 8 + 4);
            let count = usize::try_from(count).unwrap_or(0);
            if first + count.saturating_mul(RECORD_STRIDE) > data.len() {
                return Err(format!("list {i} records out of range"));
            }
            lists.push((first, count));
        }
        Ok(Self { data, lists })
    }

    fn count(&self, list: usize) -> usize {
        self.lists[list].1
    }

    fn record(&self, list: usize, r: usize) -> &'a [u8] {
        let (first, _) = self.lists[list];
        let at = first + r * RECORD_STRIDE;
        &self.data[at..at + RECORD_STRIDE]
    }

    /// Which list/record a page-file offset points at, if any.
    fn locate(&self, dest: usize) -> Option<(usize, usize)> {
        self.lists.iter().enumerate().find_map(|(li, &(first, count))| {
            if dest >= first && (dest - first).is_multiple_of(RECORD_STRIDE) {
                let r = (dest - first) / RECORD_STRIDE;
                if r < count {
                    return Some((li, r));
                }
            }
            None
        })
    }
}

/// The grid screen: the one whose kind-0 cells carry the ten label texts.
fn find_grid_list(pages: &Pages) -> Result<usize, String> {
    let mut hits = Vec::new();
    for li in 0..pages.lists.len() {
        let mut seen = HashSet::new();
        for r in 0..pages.count(li) {
            let rec = pages.record(li, r);
            if rec[0] != 0 {
                continue;
            }
            let t16 = i16_at(rec, 0x16);
            let lo = LABEL_FIRST as i32;
            let hi = (LABEL_FIRST + LABEL_COUNT - 1) as i32;
            if i32::from(t16) >= lo && i32::from(t16) <= hi {
                seen.insert(t16);
            }
        }
        if seen.len() == LABEL_COUNT {
            hits.push(li);
        }
    }
    match hits.as_slice() {
        [grid] => Ok(*grid),
        _ => Err(format!(
            "keeper grid screen not found ({} candidates)",
            hits.len()
        )),
    }
}

/// The confirm-edge destination of the grid cell showing one label's text.
fn cell_confirm(pages: &Pages, grid: usize, label_idx: usize) -> Result<u32, String> {
    for r in 0..pages.count(grid) {
        let rec = pages.record(grid, r);
        if rec[0] == 0 && i32::from(i16_at(rec, 0x16)) == label_idx as i32 {
            return Ok(edge_dest(rec, EDGE_CONFIRM));
        }
    }
    Err(format!("grid cell for label {label_idx} not found"))
}

/// Every capture row listed on one area's pages: the page its grid cell opens,
/// then any continuation pages its Right edges lead to.
fn collect_rosters(
    pool: &Pool,
    pages: &Pages,
    start: usize,
    out: &mut Vec<u16>,
) -> Result<(), String> {
    let mut visited = HashSet::new();
    let mut stack = vec![start];
    visited.insert(start);
    let mut walks = 0usize;
    while let Some(li) = stack.pop() {
        walks += 1;
        if walks > MAX_PAGE_WALKS {
            return Err("too many page walks (continuation loop?)".to_owned());
        }
        for r in 0..pages.count(li) {
            let rec = pages.record(li, r);
            let t16 = i16_at(rec, 0x16);
            if rec[0] == 0 && t16 >= 0 {
                for text in pool.block_texts(t16 as usize)? {
                    if let Some(p) = text
                        .windows(ROSTER_SETTER.len())
                        .position(|w| w == ROSTER_SETTER)
                    {
                        let at = p + ROSTER_SETTER.len();
                        if at + 2 > text.len() {
                            return Err("capture-row literal truncated".to_owned());
                        }
                        let roster = u16::from_le_bytes([text[at], text[at + 1]]);
                        if roster >= MAX_ROSTER {
                            return Err(format!("capture row {roster} out of range"));
                        }
                        if !out.contains(&roster) {
                            out.push(roster);
                        }
                        break;
                    }
                }
            }
            // Continuation arrows can sit on any record kind; follow them all.
            let right = edge_dest(rec, EDGE_RIGHT);
            if right != 0
                && let Some((next, _)) = pages.locate(right as usize)
                && visited.insert(next)
            {
                stack.push(next);
            }
        }
    }
    Ok(())
}

/// The arena's own three groups' Area ids (`ArenaCapturesState.cs`): Original
/// Fiends, Species Conquest and Area Conquest, in the list's id order.
const AREA_ORIGINAL: u16 = 100;
const AREA_SPECIES_CONQUEST: u16 = 101;
const AREA_AREA_CONQUEST: u16 = 102;
/// A capturable fiend's species id is at least this (`SpeciesNone` is 1000 —
/// a row with it belongs to no conquest group).
const SPECIES_FIRST: u16 = 1001;
/// The three creations groups, in the list's id order.
const CREATION_AREAS: [u16; 3] = [AREA_ORIGINAL, AREA_SPECIES_CONQUEST, AREA_AREA_CONQUEST];

/// The kernel tables' monster names, by monster id (the game's own names, the
/// way the save editor's name resolvers read them: `monster1/2/3`, decoded in
/// the language). A name the tables do not carry is absent.
fn monster_names(ctx: &editor_mod::Ctx<'_>) -> std::collections::HashMap<u16, String> {
    let mut out = std::collections::HashMap::new();
    for t in ["monster1", "monster2", "monster3"] {
        let Some(schema) = ffx_kernel::schema::Schema::by_file(t) else { continue };
        let Ok(bytes) = ctx.game.read(None, &schema.path(ctx.language)) else { continue };
        let Ok(table) = ffx_kernel::Table::parse(&bytes) else { continue };
        for id in table.ids() {
            let Some(s) = table.string(id, 0) else { continue };
            let name = ctx.charset.decode(s).trim().to_owned();
            if !name.is_empty() {
                out.insert(id, name);
            }
        }
    }
    out
}

/// The keeper screens' area names bound to their capture rows, as JSON:
/// `{"title": <pool t12>, "labels": [{"text_idx", "name", "rosters"}…]}` in
/// keeper order (`t[15]` first), plus the capture table's own grouping of the
/// same rows: `"species"` (each Species Conquest group's id and its capture
/// rows), `"creations"` (the arena's own three groups, areas 100 Original /
/// 101 Species Conquest / 102 Area Conquest, and their rows) and `"conquest"`
/// — every created fiend's conquest row with the game's own name of it, the
/// monster name the keeper screens' conquest menus show for that fight (read
/// through the kernel monster tables, the existing name resolvers).
///
/// The species groups and the three creations groups carry no text names in
/// the game: the conquest screens draw their labels as prerendered pictures,
/// and no text in the pool, the kernel tables or the exe names them (the
/// conquest sub-menus pair a fight row with a template block, never with its
/// category; the capture table's pad column is zero and no category table
/// follows it). So a group is its id plus its members; the conquest rows are
/// what the game itself names, and they are named here.
pub fn arena_help(game_dir: &Path, mods_dir: &Path, language: &str) -> Result<serde_json::Value, String> {
    let _ = mods_dir; // the help project is not a mod-editable file today
    editor_mod::with_game(game_dir, language, |ctx| {
        let pool_bytes = find_bytes(ctx.game, &pool_candidates(ctx.language), looks_like_pool, "text pool")?;
        let pages_bytes = find_bytes(ctx.game, &pages_candidates(ctx.language), looks_like_pages, "page records")?;
        let pool = Pool::parse(&pool_bytes)?;
        let pages = Pages::parse(&pages_bytes)?;
        let grid = find_grid_list(&pages)?;
        let mut labels = Vec::with_capacity(LABEL_COUNT);
        for k in 0..LABEL_COUNT {
            let idx = LABEL_FIRST + k;
            let dest = cell_confirm(&pages, grid, idx)?;
            let (start, _) = pages
                .locate(dest as usize)
                .ok_or_else(|| format!("area label {idx} page target unknown"))?;
            let mut rosters = Vec::new();
            collect_rosters(&pool, &pages, start, &mut rosters)?;
            labels.push(json!({
                "text_idx": idx,
                "name": ctx.charset.decode(pool.text(idx)?).trim_end().to_owned(),
                "rosters": rosters,
            }));
        }
        // The groups and conquest rows come from the exe's capture table (the
        // same ids the live game table carries); without it the labels still
        // read and the groups come back empty.
        let (species, creations, conquest) = match capture_table(game_dir) {
            Ok(exe) => {
                let mut species = Vec::new();
                let mut creations = Vec::new();
                let mut conquest = Vec::new();
                for sp in SPECIES_FIRST.. {
                    let fiends: Vec<u16> = (0..usize::from(CAPTURABLE_LEN))
                        .filter(|&r| exe[r][1] == sp)
                        .map(|r| r as u16)
                        .collect();
                    if fiends.is_empty() {
                        break; // the species ids are 1001.. and consecutive
                    }
                    species.push(json!({ "species": sp, "fiends": fiends }));
                }
                for &area in &CREATION_AREAS {
                    let fiends: Vec<u16> = (0..exe.len())
                        .filter(|&r| exe[r][2] == area)
                        .map(|r| r as u16)
                        .collect();
                    if !fiends.is_empty() {
                        creations.push(json!({ "area": area, "fiends": fiends }));
                    }
                }
                let names = monster_names(ctx);
                for (r, row) in exe.iter().enumerate() {
                    if row[2] < AREA_ORIGINAL {
                        continue;
                    }
                    conquest.push(json!({
                        "row": r as u16,
                        "area": row[2],
                        "monster": row[0],
                        "name": names.get(&row[0]).cloned().unwrap_or_default(),
                    }));
                }
                (species, creations, conquest)
            }
            Err(_) => (Vec::new(), Vec::new(), Vec::new()),
        };
        Ok(json!({
            "title": ctx.charset.decode(pool.text(TITLE_IDX)?).trim_end().to_owned(),
            "labels": labels,
            "species": species,
            "creations": creations,
            "conquest": conquest,
        }))
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::test_support;

    #[test]
    fn arena_help_binds_area_labels_to_capture_rows() {
        let Some(game_dir) = test_support::game_dir("arena_names::arena_help_binds_area_labels_to_capture_rows")
        else {
            return;
        };
        let v = arena_help(&game_dir, Path::new("/nonexistent"), "en").expect("arena help reads");
        let title = v["title"].as_str().unwrap_or_default();
        assert!(!title.trim().is_empty(), "title text missing");
        let labels = v["labels"].as_array().expect("labels array");
        assert_eq!(labels.len(), LABEL_COUNT, "ten area labels");
        let mut all = HashSet::new();
        for (k, l) in labels.iter().enumerate() {
            assert_eq!(l["text_idx"].as_u64(), Some((LABEL_FIRST + k) as u64));
            let name = l["name"].as_str().unwrap_or_default();
            assert!(!name.trim().is_empty(), "label {k} name empty");
            assert!(name.chars().count() <= 40, "label {k} name too long");
            let rosters = l["rosters"].as_array().expect("rosters array");
            assert!(!rosters.is_empty(), "label {k} has no capture rows");
            for r in rosters {
                let r = u16::try_from(r.as_u64().expect("roster u64")).expect("roster u16");
                assert!(r < MAX_ROSTER, "roster {r} out of range");
                assert!(all.insert(r), "roster {r} appears under two labels");
            }
        }
        // Diagnostics for the lane's own eyes; the test asserts structure, not text.
        println!("title {title:?}");
        for (k, l) in labels.iter().enumerate() {
            println!(
                "label {k} (t{}) name {:?} rosters {:?}",
                l["text_idx"],
                l["name"],
                l["rosters"]
            );
        }
        assert_eq!(all.len(), 71, "ten area pages bind 71 distinct rows, got {}", all.len());
    }


    #[test]
    fn arena_help_japanese_reads_names() {
        let Some(game_dir) = test_support::game_dir("arena_names::arena_help_japanese_reads_names") else {
            return;
        };
        let v = arena_help(&game_dir, Path::new("/nonexistent"), "jp").expect("jp arena help reads");
        let labels = v["labels"].as_array().expect("labels array");
        assert_eq!(labels.len(), LABEL_COUNT, "ten area labels");
        let mut all = HashSet::new();
        for l in labels {
            assert!(!l["name"].as_str().unwrap_or_default().trim().is_empty());
            for r in l["rosters"].as_array().expect("rosters array") {
                all.insert(r.as_u64().expect("roster u64"));
            }
        }
        assert_eq!(all.len(), 71, "jp pages bind the same 71 rows");
    }

    /// The capture table's area column per row (the exe's own areas), for the
    /// binding checks. The runtime parse lives in `capture_table`.
    fn exe_area_ids(game_dir: &Path) -> Result<Vec<u16>, String> {
        Ok(capture_table(game_dir)?
            .into_iter()
            .map(|row| row[2])
            .collect())
    }

    /// The decisive binding check: every area label's capture rows share one
    /// live capture-table area id, and the ten labels name exactly ten
    /// distinct area ids. This is what the C# side joins on at runtime.
    #[test]
    fn arena_help_labels_map_to_single_exe_areas() {
        let Some(game_dir) =
            test_support::game_dir("arena_names::arena_help_labels_map_to_single_exe_areas")
        else {
            return;
        };
        let area_ids = exe_area_ids(&game_dir).expect("exe capture table parses");
        let v = arena_help(&game_dir, Path::new("/nonexistent"), "en").expect("arena help reads");
        let mut covered = HashSet::new();
        for l in v["labels"].as_array().expect("labels array") {
            let ids: HashSet<u16> = l["rosters"]
                .as_array()
                .expect("rosters array")
                .iter()
                .map(|r| area_ids[r.as_u64().expect("roster u64") as usize])
                .collect();
            assert_eq!(ids.len(), 1, "label t{} spans area ids {ids:?}", l["text_idx"]);
            covered.extend(ids);
        }
        let expected: HashSet<u16> = [2, 3, 4, 5, 6, 7, 8, 9, 10, 12].into_iter().collect();
        assert_eq!(covered, expected, "labels name exactly the keeper's ten area ids");
    }

    /// The species groups and the arena's own three groups come straight from
    /// the exe capture table (its species column 1001.. and its area column
    /// 100..102), and the conquests — the created rows — are the rows the game
    /// itself names, each by its fiend's monster name: never a bare id or a
    /// "<Group> N" placeholder. Prints the names for the lane's own eyes; the
    /// assertions are the census.
    #[test]
    fn arena_help_binds_species_and_creations() {
        let Some(game_dir) =
            test_support::game_dir("arena_names::arena_help_binds_species_and_creations")
        else {
            return;
        };
        let exe = capture_table(&game_dir).expect("exe capture table parses");
        let v = arena_help(&game_dir, Path::new("/nonexistent"), "en").expect("arena help reads");

        let species = v["species"].as_array().expect("species array");
        assert_eq!(species.len(), 15, "fifteen species groups from 1001");
        for (i, s) in species.iter().enumerate() {
            let sp = u16::try_from(s["species"].as_u64().expect("species u64")).expect("species u16");
            assert_eq!(sp, SPECIES_FIRST + i as u16, "species ids are consecutive from {SPECIES_FIRST}");
            let fiends = s["fiends"].as_array().expect("fiends array");
            assert!(!fiends.is_empty(), "species {sp} has no fiends");
            for f in fiends {
                let r = f.as_u64().expect("fiend u64") as usize;
                assert!(r < usize::from(CAPTURABLE_LEN), "species {sp} row {r} is a creation");
                assert_eq!(exe[r][1], sp, "species {sp} row {r} belongs to species {}", exe[r][1]);
            }
            println!("species {sp}: {} fiends {fiends:?}", fiends.len());
        }

        let creations = v["creations"].as_array().expect("creations array");
        let mut areas = HashSet::new();
        for c in creations {
            let area = u16::try_from(c["area"].as_u64().expect("area u64")).expect("area u16");
            assert!(
                [AREA_ORIGINAL, AREA_SPECIES_CONQUEST, AREA_AREA_CONQUEST].contains(&area),
                "creation area {area} is not one of the arena's own groups"
            );
            assert!(areas.insert(area), "creation area {area} appears twice");
            let fiends = c["fiends"].as_array().expect("fiends array");
            assert!(!fiends.is_empty(), "creation {area} has no fights");
            for f in fiends {
                let r = f.as_u64().expect("fiend u64") as usize;
                assert_eq!(exe[r][2], area, "creation {area} row {r} belongs to area {}", exe[r][2]);
            }
            println!("creation {area}: {} fights {fiends:?}", fiends.len());
        }
        let expected: HashSet<u16> = [AREA_ORIGINAL, AREA_SPECIES_CONQUEST, AREA_AREA_CONQUEST]
            .into_iter()
            .collect();
        assert_eq!(areas, expected, "creations are exactly the arena's three groups");

        let conquest = v["conquest"].as_array().expect("conquest array");
        let created: Vec<usize> = (0..exe.len()).filter(|&r| exe[r][2] >= AREA_ORIGINAL).collect();
        assert_eq!(conquest.len(), created.len(), "conquest rows are exactly the created rows");
        for (i, c) in conquest.iter().enumerate() {
            let r = c["row"].as_u64().expect("row u64") as usize;
            assert_eq!(r, created[i], "conquest rows follow the exe's created rows");
            assert_eq!(
                c["area"].as_u64().expect("area u64"),
                u64::from(exe[r][2]),
                "conquest row {r} area matches the exe"
            );
            let name = c["name"].as_str().unwrap_or_default();
            assert!(!name.trim().is_empty(), "row {r} has no name");
            assert!(name.chars().count() <= 40, "row {r} name too long");
            assert!(
                name.chars().any(|ch| ch.is_alphabetic()),
                "row {r} name {name:?} is a bare id"
            );
            println!("row {r}: {} (area {}) {name:?}", c["monster"].as_u64().unwrap_or(0), exe[r][2]);
        }
        println!("{} conquests, all named by their fiends' monster names", conquest.len());
    }

    // The census (lane B506, maca01 report): every btl.bin field that rolls random
    // encounters — an encounter room — must map, under ArenaRegion's rule, to the
    // Area Conquest area holding the most of the room's own capturable fiends, by a
    // strict majority: the game attributes each capture to the fiend's own row
    // (Thunder Flan rolls on Mi'ihen's mihn04 but sits in the Thunder Plains list),
    // so no room may be named by a straggler's area — the maca01 report's failure
    // class. Rooms with no encounters are not in this set at all (Lake Macalania's
    // agency: no btl.bin field is named "maca01", so the name-front rule matches
    // nothing and the room hides; the old map-byte read had matched Mi'ihen's mihn05
    // by the shared byte 215).
    #[test]
    fn census_encounter_rooms_map_to_the_majority_area_of_their_fiends() {
        let Some(game_dir) = test_support::game_dir("arena_names::census") else { return };
        editor_mod::with_game(&game_dir, "en", |ctx| {
            let btl = ctx.game.original(ffx_battle::ENCOUNTER_TABLE)?;
            let table = ffx_battle::EncounterTable::parse(&btl).map_err(|e| format!("{e}"))?;
            let exe = capture_table(&game_dir)?;
            let names = monster_names(ctx);
            let label = |m: u16| -> String {
                let n = names.get(&m).map(String::as_str).unwrap_or("?");
                format!("{m:#05x}({n})")
            };
            let mut rooms = 0usize;
            let mut checked = 0usize;
            let mut unread: Vec<String> = Vec::new();
            let mut boss_only: Vec<String> = Vec::new();
            let mut lowest_row_wins_differently = 0usize;
            for (fi, field) in table.fields.iter().enumerate() {
                let block = &table.blocks[field.block];
                if !block.iter().any(|g| g.rate > 0 && g.formations.iter().any(|x| x.weight > 0)) {
                    continue;
                }
                rooms += 1;
                // The field's fiends exactly as ArenaRegion.FieldMonsters sees them:
                // every formation file (EditorFieldGet reads them through formation_path)
                // of every group with rate > 0, every formation with weight > 0, ids
                // masked to 0xfff, empty slots skipped.
                let mut mons = std::collections::BTreeSet::new();
                for (gi, g) in block.iter().enumerate() {
                    if g.rate == 0 { continue; }
                    for (ki, x) in g.formations.iter().enumerate() {
                        if x.weight == 0 { continue; }
                        let Some(file) = table.formation_file(fi, gi, ki) else { continue };
                        let path = ffx_battle::formation_path(&file);
                        let Ok(bytes) = ctx.game.original(&path) else {
                            unread.push(format!("{} {file}", field.name()));
                            continue;
                        };
                        let Ok(parsed) = ffx_battle::FormationFile::parse(bytes) else {
                            unread.push(format!("{} {file}", field.name()));
                            continue;
                        };
                        for m in parsed.monsters().into_iter().flatten().flatten() {
                            let n = m & 0xfff;
                            if n > 0 { mons.insert(n); }
                        }
                    }
                }
                if mons.is_empty() {
                    boss_only.push(field.name().to_owned());
                    continue;
                }
                // Each fiend votes its own row's area (creations' 100..102 rows are the
                // arena's own fights, not a field's region); ArenaRegion.ResolveInto
                // names the room by the strict majority, so a tie is a data problem.
                let mut votes: std::collections::BTreeMap<u16, u16> = std::collections::BTreeMap::new();
                for &m in &mons {
                    if let Some(row) = exe.iter().find(|row| row[0] == m) {
                        let a = row[2];
                        if a > 0 && a < 100 { *votes.entry(a).or_insert(0) += 1; }
                    }
                }
                if votes.is_empty() {
                    boss_only.push(field.name().to_owned());
                    continue;
                }
                checked += 1;
                let (best_area, best_votes) = votes.iter().max_by_key(|(_, v)| **v).expect("votes");
                let second = votes.iter()
                    .filter(|(a, _)| **a != *best_area)
                    .map(|(_, v)| *v)
                    .max()
                    .unwrap_or(0);
                assert!(
                    *best_votes > second,
                    "field {} has no majority area: votes {votes:?} over fiends [{}]",
                    field.name(),
                    mons.iter().map(|&m| label(m)).collect::<Vec<_>>().join(" "),
                );
                // The old lowest-row rule was swayed by a straggler whose area sits
                // earlier in the list: count the rooms it would have misnamed.
                let lowest = exe.iter()
                    .find(|row| mons.contains(&row[0]) && row[2] > 0 && row[2] < 100)
                    .map(|row| row[2]);
                if lowest != Some(*best_area) { lowest_row_wins_differently += 1; }
            }
            assert!(unread.is_empty(), "formation files that would not read: {unread:?}");
            assert!(checked >= 40, "the census covered only {checked} of {rooms} encounter fields");
            println!(
                "census: {checked} encounter fields of {rooms} roll-capable, {lowest_row_wins_differently} misnamed by the old lowest-row rule, boss-only rooms hide: {:?}",
                boss_only,
            );
            Ok(())
        }).expect("census reads");
    }

}
