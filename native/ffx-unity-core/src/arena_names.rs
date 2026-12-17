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

/// The keeper screens' area names bound to their capture rows, as JSON:
/// `{"title": <pool t12>, "labels": [{"text_idx", "name", "rosters"}…]}` in
/// keeper order (`t[15]` first). Names are the game's own strings for the
/// language; capture rows join to area ids through the live capture table.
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
        Ok(json!({
            "title": ctx.charset.decode(pool.text(TITLE_IDX)?).trim_end().to_owned(),
            "labels": labels,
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

    /// The capture table inside the game's `FFX.exe` (VA `0x00c86708`, see
    /// `arena_captures.rs`): `139 x 8` bytes of `{monster u16, species u16,
    /// area u16, pad u16}`. Test-only static parse (the game folder is fixed).
    fn exe_area_ids(game_dir: &Path) -> Result<Vec<u16>, String> {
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
        let at = to_off(0x00c8_6708).ok_or("capture table VA not mapped")?;
        if at + MAX_ROSTER as usize * 8 > exe.len() {
            return Err("capture table out of range".to_owned());
        }
        Ok((0..usize::from(MAX_ROSTER)).map(|i| u16_at(at + i * 8 + 4)).collect())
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
}
