// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B134, enemy-editor): Enemies and Formations editor backend over ffx-monster,
// ffx-kernel, ffx-battle, ffx-text and ffx-vbf. Edits are saved exclusively into FFXU's
// editor file mod (<mods_dir>/ffxu-editor/files/<archive path>), never into the game folder.
// Lane B138 (kernel-text-editor): the archive, charsets, editor mod and saves are the shared
// backend's (`editor_mod`); this module keeps only what is about monsters and formations.

//! Backend for the in-game Enemies & Formations editor (`~` › Enemies editor) and Lua API v3's
//! monster record reads.

use std::collections::{BTreeMap, HashMap};
use std::path::Path;
use std::sync::{Arc, Mutex};

use ffx_battle::{ENCOUNTER_TABLE, EncounterTable, FormationFile, formation_path};
use ffx_kernel::record::hex;
use ffx_kernel::schema::{Field, Kind, MONSTER_FIELDS, SCHEMAS, Schema};
use ffx_kernel::Table;
use ffx_monster::{MonsterFile, SPOILS_FIELDS, archive_path};
use serde_json::{Map, Value, json};

use crate::editor_mod::{self, Ctx, GameData};

pub use crate::editor_mod::EDITOR_MOD_ID;

const MONSTER_TABLES: [&str; 3] = ["monster1", "monster2", "monster3"];

/// Byte offsets inside the 128-byte monster stat record (`section 2` and `section 6`).
const STATS_TAIL_START: usize = 0x28;
const STATS_LEN: usize = 128;
const OFF_SPECIAL_FLAGS: usize = 0x28; // u16 -> actor +0x5b8
const OFF_POISON_DAMAGE: usize = 0x2a; // u8  -> actor +0x5ba
const OFF_ELEM_ABSORB: usize = 0x2b; // u8  -> actor +0x5da
const OFF_ELEM_IMMUNE: usize = 0x2c; // u8  -> actor +0x5db
const OFF_ELEM_RESIST: usize = 0x2d; // u8  -> actor +0x5dc
const OFF_ELEM_WEAK: usize = 0x2e; // u8  -> actor +0x5dd
const OFF_STATUS_BASE: usize = 0x2f; // u8 * 25 -> actor +0x641..+0x659

/// The 25 status resistance bytes at `0x2f..=0x47` (`+0x641..+0x659`), in the game's exact order.
pub const STATUSES: [(&str, &str, &str); 25] = [
    ("death", "Death", "Resistance to KO (0-254, 255 immune)"),
    ("zombie", "Zombie", "Resistance to Zombie (0-254, 255 immune)"),
    ("petrify", "Petrify", "Resistance to Petrify (0-254, 255 immune)"),
    ("poison", "Poison", "Resistance to Poison (0-254, 255 immune)"),
    ("power_break", "Power Break", "Resistance to Power Break (0-254, 255 immune)"),
    ("magic_break", "Magic Break", "Resistance to Magic Break (0-254, 255 immune)"),
    ("armor_break", "Armor Break", "Resistance to Armor Break (0-254, 255 immune)"),
    ("mental_break", "Mental Break", "Resistance to Mental Break (0-254, 255 immune)"),
    ("confuse", "Confuse", "Resistance to Confuse (0-254, 255 immune)"),
    ("berserk", "Berserk", "Resistance to Berserk (0-254, 255 immune)"),
    ("provoke", "Provoke", "Resistance to Provoke (0-254, 255 immune)"),
    ("threaten", "Threaten", "Chance % for Threaten to succeed (0-100; 0 immune)"),
    ("sleep", "Sleep", "Resistance to Sleep (0-254, 255 immune)"),
    ("silence", "Silence", "Resistance to Silence (0-254, 255 immune)"),
    ("darkness", "Darkness", "Resistance to Darkness (0-254, 255 immune)"),
    ("shell", "Shell", "Resistance to Shell (0-254, 255 immune)"),
    ("protect", "Protect", "Resistance to Protect (0-254, 255 immune)"),
    ("reflect", "Reflect", "Resistance to Reflect (0-254, 255 immune)"),
    ("nul_tide", "NulTide", "Resistance to NulTide (0-254, 255 immune)"),
    ("nul_blaze", "NulBlaze", "Resistance to NulBlaze (0-254, 255 immune)"),
    ("nul_shock", "NulShock", "Resistance to NulShock (0-254, 255 immune)"),
    ("nul_frost", "NulFrost", "Resistance to NulFrost (0-254, 255 immune)"),
    ("regen", "Regen", "Resistance to Regen (0-254, 255 immune)"),
    ("haste", "Haste", "Resistance to Haste (0-254, 255 immune)"),
    ("slow", "Slow", "Resistance to Slow (0-254, 255 immune)"),
];

/// Battle location where a monster appears (used for "the battles it is in" and "Fight it").
#[derive(Debug, Clone)]
struct BattleRef {
    field: usize,
    group: usize,
    formation: usize,
    field_name: String,
    file: String,
    map: i16,
}

impl BattleRef {
    fn json(&self) -> Value {
        json!({
            "field": self.field,
            "group": self.group,
            "formation": self.formation,
            "field_name": self.field_name,
            "file": self.file,
            "map": self.map,
        })
    }
}

/// The reverse index from monster id to the battles containing it (the archive's formations),
/// built once per game folder.
fn battles(game: &GameData) -> Arc<HashMap<u16, Vec<BattleRef>>> {
    game.extra("enemy_editor.battles", |g| build_battle_index(&g.archive))
}

fn model_name(game: &GameData, id: u16) -> String {
    let name = format!("m{id:03}");
    let path = format!("ffx_data/gamedata/ps3data/chr/mon/{name}/mdl/d3d11/{name}.dae.phyre");
    if game.has(&path) { name } else { String::new() }
}

fn kernel_schema(name: &str) -> Result<&'static Schema, String> {
    SCHEMAS
        .iter()
        .find(|s| s.file == name)
        .ok_or_else(|| format!("unknown kernel table {name}"))
}

fn load_kernel(ctx: &Ctx, mods: Option<&Path>, schema: &'static Schema) -> Result<Table, String> {
    let bytes = ctx.game.read(mods, &schema.path(ctx.language))?;
    Table::parse(&bytes).map_err(|e| format!("kernel {}: {e}", schema.file))
}

/// Item options `[(0x2000 + id, name)]` for the drop/steal/bribe pickers, cached once per language.
fn item_options(ctx: &Ctx) -> Arc<Vec<(u64, String)>> {
    let all = ctx
        .game
        .extra::<Mutex<HashMap<&'static str, Arc<Vec<(u64, String)>>>>>("enemy_editor.items", |_| {
            Mutex::new(HashMap::new())
        });
    let code = editor_mod::language_code(ctx.language);
    let mut map = all.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    Arc::clone(map.entry(code).or_insert_with(|| {
        let mut out = vec![(0, "(none)".to_owned())];
        if let Ok(table) = kernel_schema("item").and_then(|s| load_kernel(ctx, None, s)) {
            for id in table.ids() {
                let label = ctx.charset.decode(table.string(id, 0).unwrap_or_default());
                let label = if label.is_empty() { format!("Item {id}") } else { label };
                out.push((0x2000 + u64::from(id), label));
            }
        }
        Arc::new(out)
    }))
}

fn build_battle_index(archive: &ffx_vbf::Archive) -> HashMap<u16, Vec<BattleRef>> {
    let mut index: HashMap<u16, Vec<BattleRef>> = HashMap::new();
    let Ok(btl_bytes) = editor_mod::read_archive(archive, ENCOUNTER_TABLE) else {
        return index;
    };
    let Ok(table) = EncounterTable::parse(&btl_bytes) else {
        return index;
    };
    let mut parsed_cache: HashMap<String, Vec<u16>> = HashMap::new();
    for (fi, field) in table.fields.iter().enumerate() {
        let field_name = field.name();
        let groups = &table.blocks[field.block];
        for (gi, group) in groups.iter().enumerate() {
            for (ki, _) in group.formations.iter().enumerate() {
                let Some(file) = table.formation_file(fi, gi, ki) else {
                    continue;
                };
                let monster_ids = parsed_cache.entry(file.clone()).or_insert_with(|| {
                    let path = formation_path(&file);
                    let Ok(bytes) = editor_mod::read_archive(archive, &path) else {
                        return Vec::new();
                    };
                    let Ok(form) = FormationFile::parse(bytes) else {
                        return Vec::new();
                    };
                    let mut ids: Vec<u16> = form
                        .monsters()
                        .unwrap_or_default()
                        .into_iter()
                        .flatten()
                        .filter(|&raw| (0x1000..0x1400).contains(&raw))
                        .map(|raw| raw & 0x0fff)
                        .collect();
                    ids.sort_unstable();
                    ids.dedup();
                    ids
                });
                for &mid in monster_ids.iter() {
                    index.entry(mid).or_default().push(BattleRef {
                        field: fi,
                        group: gi,
                        formation: ki,
                        field_name: field_name.clone(),
                        file: file.clone(),
                        map: field.map,
                    });
                }
            }
        }
    }
    index
}

/// The editor mod's `files/` folder (`<mods_dir>/ffxu-editor/files`).
#[must_use]
pub fn editor_files_dir(mods_dir: &Path) -> std::path::PathBuf {
    editor_mod::editor_files_dir(mods_dir)
}

fn kernel_table_for_monster(
    ctx: &Ctx,
    mods: Option<&Path>,
    id: u16,
) -> Result<(&'static str, Table), String> {
    for name in MONSTER_TABLES {
        let schema = kernel_schema(name)?;
        let table = load_kernel(ctx, mods, schema)?;
        if table.ids().any(|i| i == id) {
            return Ok((name, table));
        }
    }
    Err(format!("no kernel record for monster {id}"))
}

fn pretty_field_label(key: &str) -> String {
    match key {
        "hp" => "HP".into(),
        "mp" => "MP".into(),
        "overkill" => "Overkill threshold".into(),
        "strength" => "Strength".into(),
        "defense" => "Defense".into(),
        "magic" => "Magic".into(),
        "magic_defense" => "Magic Defense".into(),
        "stat_24" => "Agility (stat_24)".into(),
        "stat_25" => "Luck (stat_25)".into(),
        "stat_26" => "Evasion (stat_26)".into(),
        "stat_27" => "Accuracy (stat_27)".into(),
        _ => {
            let mut s = key.replace('_', " ");
            if let Some(c) = s.get(..1) {
                s.replace_range(..1, &c.to_uppercase());
            }
            s.replace("Hp", "HP")
                .replace("Mp", "MP")
                .replace(" ap", " AP")
                .replace("Ap", "AP")
        }
    }
}

fn stat_doc(f: &Field) -> &'static str {
    match f.name {
        "stat_24" => "Agility (actor +0x5ac, clamped 1..255)",
        "stat_25" => "Luck (actor +0x5ad, clamped 1..255)",
        "stat_26" => "Evasion (actor +0x5ae, clamped 0..255)",
        "stat_27" => "Accuracy (actor +0x5af, clamped 1..255)",
        _ => f.doc,
    }
}

fn extract_monster_values(
    ctx: &Ctx,
    file: &MonsterFile,
    kernel: &Table,
    id: u16,
) -> Result<Map<String, Value>, String> {
    let mut values = Map::new();
    values.insert(
        "name".into(),
        json!(ctx.charset.decode(kernel.string(id, 0).unwrap_or_default())),
    );
    values.insert(
        "scan".into(),
        json!(ctx.charset.decode(kernel.string(id, 3).unwrap_or_default())),
    );
    let doc: toml::Table = file
        .export()
        .map_err(|e| format!("exporting m{id:03}: {e}"))?
        .parse()
        .map_err(|e| format!("parsing exported TOML: {e}"))?;
    for (group, table) in &doc {
        if let Some(t) = table.as_table() {
            for (k, v) in t {
                if k.starts_with("bytes_") {
                    continue;
                }
                let jv = serde_json::to_value(v).map_err(|e| format!("json: {e}"))?;
                values.insert(format!("{group}.{k}"), jv);
            }
        }
    }
    if let Some(stats) = file.stats()
        && stats.len() >= STATS_LEN
    {
        let flags = u16::from_le_bytes([stats[OFF_SPECIAL_FLAGS], stats[OFF_SPECIAL_FLAGS + 1]]);
        values.insert("stats.special_flags".into(), json!(flags));
        values.insert("stats.poison_damage".into(), json!(stats[OFF_POISON_DAMAGE]));
        values.insert("elements.absorb".into(), json!(stats[OFF_ELEM_ABSORB]));
        values.insert("elements.immune".into(), json!(stats[OFF_ELEM_IMMUNE]));
        values.insert("elements.resist".into(), json!(stats[OFF_ELEM_RESIST]));
        values.insert("elements.weak".into(), json!(stats[OFF_ELEM_WEAK]));
        for (idx, (key, _, _)) in STATUSES.iter().enumerate() {
            values.insert(
                format!("statuses.{key}"),
                json!(stats[OFF_STATUS_BASE + idx]),
            );
        }
    }
    Ok(values)
}

fn monster_schema_fields() -> Vec<Value> {
    let mut fields = Vec::new();
    for f in MONSTER_FIELDS {
        let max: u64 = match f.kind {
            Kind::U8 => 0xff,
            Kind::U16 => 0xffff,
            Kind::U32 => 0xffff_ffff,
        };
        fields.push(json!({
            "key": format!("stats.{}", f.name),
            "label": pretty_field_label(f.name),
            "doc": stat_doc(f),
            "group": "Stats",
            "kind": "int",
            "min": 0,
            "max": max,
            "requires_restart": false,
        }));
    }
    fields.push(json!({
        "key": "stats.special_flags",
        "label": "Special flags",
        "doc": "Actor +0x5b8 bits: 0 Armored, 1 Ratio immune, 2 Zombie 1-hit, 3 Hidden from Sensor, 5 Phys immune, 6 Magic immune, 7 All immune, 9 Zanmato-proof, 10 Bribe immune",
        "group": "Stats",
        "kind": "int",
        "min": 0,
        "max": 65535,
        "requires_restart": false,
    }));
    fields.push(json!({
        "key": "stats.poison_damage",
        "label": "Poison damage %",
        "doc": "Actor +0x5ba: % of max HP lost per Poison tick",
        "group": "Stats",
        "kind": "int",
        "min": 0,
        "max": 255,
        "requires_restart": false,
    }));
    for (key, label, doc) in [
        ("elements.weak", "Weak", "Elements that deal 1.5x damage (bits: 1 Fire, 2 Ice, 4 Lightning, 8 Water, 16 Holy)"),
        ("elements.resist", "Halved / Resist", "Elements that deal 0.5x damage (bits: 1 Fire, 2 Ice, 4 Lightning, 8 Water, 16 Holy)"),
        ("elements.immune", "Immune", "Elements that deal 0 damage (bits: 1 Fire, 2 Ice, 4 Lightning, 8 Water, 16 Holy)"),
        ("elements.absorb", "Absorb", "Elements that heal instead of damaging (bits: 1 Fire, 2 Ice, 4 Lightning, 8 Water, 16 Holy)"),
    ] {
        fields.push(json!({
            "key": key,
            "label": label,
            "doc": doc,
            "group": "Elements",
            "kind": "elem_mask",
            "min": 0,
            "max": 31,
            "requires_restart": false,
        }));
    }
    for (key, label, doc) in STATUSES {
        fields.push(json!({
            "key": format!("statuses.{key}"),
            "label": label,
            "doc": doc,
            "group": "Statuses",
            "kind": "int",
            "min": 0,
            "max": 255,
            "requires_restart": false,
        }));
    }
    for f in SPOILS_FIELDS {
        let max: u64 = match f.kind {
            Kind::U8 => 0xff,
            Kind::U16 => 0xffff,
            Kind::U32 => 0xffff_ffff,
        };
        let is_item = f.kind == Kind::U16
            && !f.name.ends_with("count")
            && ["drop", "steal", "bribe", "overkill_drop"]
                .iter()
                .any(|p| f.name.starts_with(p));
        fields.push(json!({
            "key": format!("spoils.{}", f.name),
            "label": pretty_field_label(f.name),
            "doc": f.doc,
            "group": "Rewards",
            "kind": if is_item { "ref" } else { "int" },
            "ref": if is_item { "item" } else { "" },
            "min": 0,
            "max": max,
            "requires_restart": false,
        }));
    }
    fields.push(json!({
        "key": "name",
        "label": "Name",
        "doc": "Shown in battle and Scan (kernel table; takes effect on next start)",
        "group": "Text",
        "kind": "text",
        "requires_restart": true,
    }));
    fields.push(json!({
        "key": "scan",
        "label": "Scan text",
        "doc": "Description shown by Scan (kernel table; takes effect on next start)",
        "group": "Text",
        "kind": "textarea",
        "requires_restart": true,
    }));
    fields
}

/// Lists every monster that has a monster file: id, name, HP (overlay + original), modified flag,
/// and the battles it appears in.
pub fn list_monsters(game_dir: &Path, mods_dir: &Path, language: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let files_dir = editor_files_dir(mods_dir);
        let overlay = editor_mod::overlay(mods_dir);
        let mod_files = editor_mod::mod_files(mods_dir);
        let battles_map = battles(ctx.game);
        let mut rows = Vec::new();

        for name in MONSTER_TABLES {
            let schema = kernel_schema(name)?;
            let orig_table = load_kernel(ctx, None, schema)?;
            let kmod = overlay.is_some() && editor_mod::is_modified(mods_dir, &schema.path(ctx.language));
            let cur_owned = if kmod { Some(load_kernel(ctx, overlay, schema)?) } else { None };
            let cur_table = cur_owned.as_ref().unwrap_or(&orig_table);
            for id in orig_table.ids() {
                let path = archive_path(id);
                if ctx.game.archive.find(&path).is_none() {
                    continue;
                }
                let label = ctx
                    .charset
                    .decode(cur_table.string(id, 0).unwrap_or_default());
                let orig_hp = orig_table.record(id).map_or(0, |r| {
                    u32::from_le_bytes(r[0x14..0x18].try_into().expect("4 bytes"))
                });
                let mod_file_path = files_dir.join(&path);
                let modified_file = overlay.is_some() && mod_file_path.is_file();
                let cur_hp = if modified_file {
                    std::fs::read(&mod_file_path)
                        .ok()
                        .and_then(|b| MonsterFile::parse(b).ok())
                        .and_then(|m| {
                            m.stats().map(|s| {
                                u32::from_le_bytes(s[0x14..0x18].try_into().expect("4 bytes"))
                            })
                        })
                        .unwrap_or(orig_hp)
                } else {
                    orig_hp
                };
                let modified_text = kmod
                    && (cur_table.string(id, 0) != orig_table.string(id, 0)
                        || cur_table.string(id, 3) != orig_table.string(id, 3));
                let battles: Vec<Value> = battles_map
                    .get(&id)
                    .map(|list| list.iter().take(12).map(BattleRef::json).collect())
                    .unwrap_or_default();
                let total_battles = battles_map
                    .get(&id)
                    .map_or(0, Vec::len);
                rows.push(json!({
                    "id": id,
                    "code": format!("m{id:03}"),
                    "name": if label.is_empty() { format!("m{id:03}") } else { label },
                    "hp": cur_hp,
                    "original_hp": orig_hp,
                    "modified": modified_file || modified_text,
                    "model": model_name(ctx.game, id),
                    "battle_count": total_battles,
                    "battles": battles,
                }));
            }
        }
        Ok(json!({
            "mod_id": EDITOR_MOD_ID,
            "mod_files": mod_files.len(),
            "rows": rows,
        }))
    })
}

/// Full editable record for monster `id`: current `values`, archive `originals`, schema `fields`,
/// item `options`, `battles`, and `model` name.
pub fn get_monster(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    id: u16,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let overlay = editor_mod::overlay(mods_dir);
        let path = archive_path(id);

        let orig_file = MonsterFile::parse(ctx.game.original(&path)?)
            .map_err(|e| format!("parsing original {path}: {e}"))?;
        let (table_name, orig_kernel) = kernel_table_for_monster(ctx, None, id)?;
        let kpath = kernel_schema(table_name)?.path(ctx.language);
        let mon_mod = overlay.is_some() && editor_mod::is_modified(mods_dir, &path);
        let kmod = overlay.is_some() && editor_mod::is_modified(mods_dir, &kpath);

        let originals = extract_monster_values(ctx, &orig_file, &orig_kernel, id)?;
        let values = if mon_mod || kmod {
            let cur_file_owned = if mon_mod {
                Some(
                    MonsterFile::parse(ctx.game.read(overlay, &path)?)
                        .map_err(|e| format!("parsing {path}: {e}"))?,
                )
            } else {
                None
            };
            let cur_kernel_owned = if kmod {
                Some(load_kernel(ctx, overlay, kernel_schema(table_name)?)?)
            } else {
                None
            };
            extract_monster_values(
                ctx,
                cur_file_owned.as_ref().unwrap_or(&orig_file),
                cur_kernel_owned.as_ref().unwrap_or(&orig_kernel),
                id,
            )?
        } else {
            originals.clone()
        };
        let battles: Vec<Value> = battles(ctx.game)
            .get(&id)
            .map(|list| list.iter().map(BattleRef::json).collect())
            .unwrap_or_default();
        let items: Vec<Value> = item_options(ctx)
            .iter()
            .map(|(v, label)| json!({"value": v, "label": label}))
            .collect();
        Ok(editor_mod::record_json(
            &values,
            &originals,
            monster_schema_fields(),
            json!({
                "id": id,
                "code": format!("m{id:03}"),
                "archive_path": path,
                "model": model_name(ctx.game, id),
                "options": {"item": items},
                "battles": battles,
            }),
        ))
    })
}

/// Applies `changes` (JSON object of field keys -> new values) for monster `id` and saves into
/// `<mods_dir>/ffxu-editor/files/...` (creating `mod.toml` on first save). If the resulting file
/// is byte-identical to the original archive, removes the mod file instead of keeping a no-op copy.
pub fn save_monster(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    id: u16,
    changes: &Value,
) -> Result<Value, String> {
    let obj = changes
        .as_object()
        .ok_or_else(|| "changes must be a JSON object".to_owned())?;
    editor_mod::with_game(game_dir, language, |ctx| {
        let overlay = editor_mod::overlay(mods_dir);
        let path = archive_path(id);

        let orig_bytes = ctx.game.original(&path)?;
        let mut file = MonsterFile::parse(ctx.game.read(overlay, &path)?)
            .map_err(|e| format!("parsing {path}: {e}"))?;

        let mut stats_tbl = toml::Table::new();
        let mut spoils_tbl = toml::Table::new();
        let mut tail_bytes: Vec<u8> = file
            .stats()
            .ok_or_else(|| format!("m{id:03} has no stats section"))?
            [STATS_TAIL_START..STATS_LEN]
            .to_vec();
        let mut tail_dirty = false;
        let mut texts: Vec<(usize, String)> = Vec::new();

        for (k, v) in obj {
            if k == "name" {
                let s = v.as_str().ok_or("name must be a string")?;
                texts.push((0, s.to_owned()));
            } else if k == "scan" {
                let s = v.as_str().ok_or("scan must be a string")?;
                texts.push((3, s.to_owned()));
            } else if let Some(field) = k.strip_prefix("stats.") {
                let n = v
                    .as_i64()
                    .or_else(|| v.as_u64().and_then(|u| i64::try_from(u).ok()))
                    .ok_or_else(|| format!("{k}: expected integer"))?;
                if field == "special_flags" {
                    let u = u16::try_from(n).map_err(|_| format!("{k}: must be 0..65535"))?;
                    let off = OFF_SPECIAL_FLAGS - STATS_TAIL_START;
                    tail_bytes[off..off + 2].copy_from_slice(&u.to_le_bytes());
                    tail_dirty = true;
                } else if field == "poison_damage" {
                    let u = u8::try_from(n).map_err(|_| format!("{k}: must be 0..255"))?;
                    tail_bytes[OFF_POISON_DAMAGE - STATS_TAIL_START] = u;
                    tail_dirty = true;
                } else {
                    stats_tbl.insert(field.to_owned(), toml::Value::Integer(n));
                }
            } else if let Some(elem) = k.strip_prefix("elements.") {
                let n = v
                    .as_u64()
                    .and_then(|u| u8::try_from(u).ok())
                    .ok_or_else(|| format!("{k}: expected 0..31"))?;
                let off = match elem {
                    "absorb" => OFF_ELEM_ABSORB,
                    "immune" => OFF_ELEM_IMMUNE,
                    "resist" => OFF_ELEM_RESIST,
                    "weak" => OFF_ELEM_WEAK,
                    _ => return Err(format!("unknown element key {k}")),
                };
                tail_bytes[off - STATS_TAIL_START] = n & 0x1f;
                tail_dirty = true;
            } else if let Some(st) = k.strip_prefix("statuses.") {
                let n = v
                    .as_u64()
                    .and_then(|u| u8::try_from(u).ok())
                    .ok_or_else(|| format!("{k}: expected 0..255"))?;
                let idx = STATUSES
                    .iter()
                    .position(|(name, _, _)| *name == st)
                    .ok_or_else(|| format!("unknown status {k}"))?;
                tail_bytes[OFF_STATUS_BASE - STATS_TAIL_START + idx] = n;
                tail_dirty = true;
            } else if let Some(field) = k.strip_prefix("spoils.") {
                let n = v
                    .as_i64()
                    .or_else(|| v.as_u64().and_then(|u| i64::try_from(u).ok()))
                    .ok_or_else(|| format!("{k}: expected integer"))?;
                spoils_tbl.insert(field.to_owned(), toml::Value::Integer(n));
            } else {
                return Err(format!("unknown monster field {k}"));
            }
        }

        if tail_dirty {
            stats_tbl.insert(
                format!("bytes_{STATS_TAIL_START:02x}"),
                toml::Value::String(hex(&tail_bytes)),
            );
        }

        let mut saved_paths = Vec::new();
        let mut requires_restart = false;

        if !stats_tbl.is_empty() || !spoils_tbl.is_empty() {
            let mut doc = toml::Table::new();
            if !stats_tbl.is_empty() {
                doc.insert("stats".into(), toml::Value::Table(stats_tbl));
            }
            if !spoils_tbl.is_empty() {
                doc.insert("spoils".into(), toml::Value::Table(spoils_tbl));
            }
            let text = toml::to_string(&doc).map_err(|e| format!("toml: {e}"))?;
            file.import(&text).map_err(|e| format!("import: {e}"))?;
            if file.bytes() == orig_bytes.as_slice() {
                let _ = editor_mod::revert_file(ctx.game, mods_dir, &path)?;
            } else {
                editor_mod::save_file(ctx.game, mods_dir, &path, file.bytes())?;
                saved_paths.push(path);
            }
        }

        if !texts.is_empty() {
            let (table_name, mut table) = kernel_table_for_monster(ctx, overlay, id)?;
            let schema = kernel_schema(table_name)?;
            let kpath = schema.path(ctx.language);
            let orig_kbytes = ctx.game.original(&kpath)?;
            let mut changed = false;
            for (field_idx, text) in texts {
                let encoded = editor_mod::encode_text(&ctx.charset, &text)
                    .map_err(|e| format!("encoding text: {e}"))?;
                if table.string(id, field_idx) != Some(encoded.as_slice()) {
                    table
                        .set_string(id, field_idx, &encoded)
                        .map_err(|e| format!("setting text: {e}"))?;
                    changed = true;
                }
            }
            if changed {
                let bytes = table.to_bytes().map_err(|e| format!("kernel write: {e}"))?;
                if bytes == orig_kbytes {
                    let _ = editor_mod::revert_file(ctx.game, mods_dir, &kpath)?;
                } else {
                    editor_mod::save_file(ctx.game, mods_dir, &kpath, &bytes)?;
                    saved_paths.push(kpath);
                    requires_restart = true;
                }
            }
        }

        Ok(json!({
            "saved": saved_paths,
            "requires_restart": requires_restart,
            "applies_next_battle": !saved_paths.is_empty() && !requires_restart,
        }))
    })
}

/// Reverts one monster back to its original archive values (removes `mNNN.bin` and restores its
/// kernel name/scan strings if modified).
pub fn revert_monster(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    id: u16,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let path = archive_path(id);
        let removed_mon = editor_mod::revert_file(ctx.game, mods_dir, &path)?;

        let overlay = editor_mod::overlay(mods_dir);
        let (table_name, mut cur_kernel) = kernel_table_for_monster(ctx, overlay, id)?;
        let (_, orig_kernel) = kernel_table_for_monster(ctx, None, id)?;
        let schema = kernel_schema(table_name)?;
        let kpath = schema.path(ctx.language);
        let mut kernel_changed = false;
        for field_idx in [0usize, 3usize] {
            if cur_kernel.string(id, field_idx) != orig_kernel.string(id, field_idx) {
                let orig_bytes = orig_kernel.string(id, field_idx).unwrap_or_default();
                cur_kernel
                    .set_string(id, field_idx, orig_bytes)
                    .map_err(|e| format!("reverting text: {e}"))?;
                kernel_changed = true;
            }
        }
        if kernel_changed {
            let bytes = cur_kernel
                .to_bytes()
                .map_err(|e| format!("kernel write: {e}"))?;
            if bytes == ctx.game.original(&kpath)? {
                let _ = editor_mod::revert_file(ctx.game, mods_dir, &kpath)?;
            } else {
                editor_mod::save_file(ctx.game, mods_dir, &kpath, &bytes)?;
            }
        }
        Ok(json!({
            "reverted": removed_mon || kernel_changed,
            "archive_path": path,
        }))
    })
}

/// Deletes the entire `<mods_dir>/ffxu-editor` mod folder and reverts every live override it held
/// (the shared backend's revert-all: every editor's edits go).
pub fn revert_all_mod(game_dir: &Path, mods_dir: &Path, language: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let removed = editor_mod::revert_all(ctx.game, mods_dir)?;
        Ok(json!({
            "removed_files": removed,
            "mod_id": EDITOR_MOD_ID,
        }))
    })
}

// ---- Formations and Encounters (Item 3) ---------------------------------------------------------

fn monster_name_map(ctx: &Ctx, overlay: Option<&Path>) -> BTreeMap<u16, String> {
    let mut out = BTreeMap::new();
    for name in MONSTER_TABLES {
        let Ok(schema) = kernel_schema(name) else {
            continue;
        };
        let Ok(table) = load_kernel(ctx, overlay, schema) else {
            continue;
        };
        for id in table.ids() {
            if ctx.game.archive.find(&archive_path(id)).is_none() {
                continue;
            }
            let label = ctx.charset.decode(table.string(id, 0).unwrap_or_default());
            let display = if label.is_empty() {
                format!("m{id:03}")
            } else {
                format!("{label} (m{id:03})")
            };
            out.insert(0x1000 + id, display);
        }
    }
    out
}

/// Lists all battle fields from `btl.bin`, noting which match `current_map` (if `>= 0`).
pub fn list_fields(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    current_map: i32,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let files_dir = editor_files_dir(mods_dir);
        let overlay = editor_mod::overlay(mods_dir);
        let btl_bytes = ctx.game.read(overlay, ENCOUNTER_TABLE)?;
        let btl_modified = files_dir.join(ENCOUNTER_TABLE).is_file();
        let table = EncounterTable::parse(&btl_bytes).map_err(|e| format!("btl.bin: {e}"))?;
        let orig_table = btl_modified
            .then(|| {
                ctx.game
                    .original(ENCOUNTER_TABLE)
                    .ok()
                    .and_then(|b| EncounterTable::parse(&b).ok())
            })
            .flatten();

        let mut current_fields = Vec::new();
        let mut rows = Vec::new();
        for (i, f) in table.fields.iter().enumerate() {
            let groups = &table.blocks[f.block];
            let form_count: usize = groups.iter().map(|g| g.formations.len()).sum();
            let random = groups
                .iter()
                .any(|g| g.rate > 0 && g.formations.iter().any(|x| x.weight > 0));
            let shared = table.fields[..i]
                .iter()
                .find(|o| o.block == f.block)
                .map(ffx_battle::Field::name);
            let is_current = current_map >= 0 && i32::from(f.map) == current_map;
            if is_current {
                current_fields.push(i);
            }
            let any_form_mod = groups.iter().enumerate().any(|(g, grp)| {
                grp.formations.iter().enumerate().any(|(k, _)| {
                    table
                        .formation_file(i, g, k)
                        .is_some_and(|file| files_dir.join(formation_path(&file)).is_file())
                })
            });
            let group_mod = orig_table
                .as_ref()
                .and_then(|ot| ot.fields.get(i).map(|of| &ot.blocks[of.block] != groups))
                .unwrap_or(false);
            rows.push(json!({
                "id": i,
                "name": f.name(),
                "map": f.map,
                "groups": groups.len(),
                "formations": form_count,
                "random": random,
                "shared_with": shared.unwrap_or_default(),
                "is_current_map": is_current,
                "modified": any_form_mod || group_mod,
            }));
        }
        Ok(json!({
            "btl_modified": btl_modified,
            "current_map": current_map,
            "current_fields": current_fields,
            "rows": rows,
        }))
    })
}

/// Detailed view of battle field `field_index`: groups (rate, battle_map, weights + originals) and
/// each formation's monsters, underwater flag, footsteps byte, and original values.
pub fn get_field(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    field_index: usize,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let files_dir = editor_files_dir(mods_dir);
        let overlay = editor_mod::overlay(mods_dir);
        let orig_table =
            EncounterTable::parse(&ctx.game.original(ENCOUNTER_TABLE)?).map_err(|e| format!("{e}"))?;
        let cur_table =
            EncounterTable::parse(&ctx.game.read(overlay, ENCOUNTER_TABLE)?).map_err(|e| format!("{e}"))?;

        let f = cur_table
            .fields
            .get(field_index)
            .ok_or_else(|| format!("no battle field {field_index}"))?;
        let orig_f = orig_table
            .fields
            .get(field_index)
            .ok_or_else(|| format!("no original battle field {field_index}"))?;

        let names = monster_name_map(ctx, overlay);
        let name_of = |id: u16| -> String {
            names
                .get(&id)
                .cloned()
                .unwrap_or_else(|| format!("{id:#06x}"))
        };

        let mut groups_json = Vec::new();
        for (gi, group) in cur_table.blocks[f.block].iter().enumerate() {
            let orig_group = &orig_table.blocks[orig_f.block][gi];
            let total: u32 = group.formations.iter().map(|x| u32::from(x.weight)).sum();
            let mut forms_json = Vec::new();
            for (ki, x) in group.formations.iter().enumerate() {
                let orig_weight = orig_group.formations[ki].weight;
                let file = cur_table
                    .formation_file(field_index, gi, ki)
                    .unwrap_or_default();
                let fpath = formation_path(&file);
                let cur_parsed = ctx.game
                    .read(overlay, &fpath)
                    .ok()
                    .and_then(|b| FormationFile::parse(b).ok());
                let orig_parsed = ctx.game
                    .original(&fpath)
                    .ok()
                    .and_then(|b| FormationFile::parse(b).ok());
                let cur_monsters = cur_parsed
                    .as_ref()
                    .and_then(FormationFile::monsters)
                    .unwrap_or([None; 8]);
                let orig_monsters = orig_parsed
                    .as_ref()
                    .and_then(FormationFile::monsters)
                    .unwrap_or([None; 8]);
                let cur_flags = cur_parsed
                    .as_ref()
                    .and_then(FormationFile::formation)
                    .map(|b| (b[2], b[3] == 1))
                    .unwrap_or((0, false));
                let orig_flags = orig_parsed
                    .as_ref()
                    .and_then(FormationFile::formation)
                    .map(|b| (b[2], b[3] == 1))
                    .unwrap_or((0, false));
                let form_modified = files_dir.join(&fpath).is_file();

                let monsters_json: Vec<Value> = cur_monsters
                    .iter()
                    .enumerate()
                    .map(|(slot, m)| {
                        let orig = orig_monsters[slot];
                        json!({
                            "slot": slot,
                            "id": m,
                            "name": m.map_or_else(|| "(empty)".to_owned(), name_of),
                            "original_id": orig,
                            "original_name": orig.map_or_else(|| "(empty)".to_owned(), name_of),
                        })
                    })
                    .collect();

                forms_json.push(json!({
                    "position": ki,
                    "id": x.id,
                    "file": file,
                    "archive_path": fpath,
                    "weight": x.weight,
                    "original_weight": orig_weight,
                    "chance": if total > 0 { f64::from(x.weight) * 100.0 / f64::from(total) } else { 0.0 },
                    "monsters": monsters_json,
                    "footsteps": cur_flags.0,
                    "original_footsteps": orig_flags.0,
                    "underwater": cur_flags.1,
                    "original_underwater": orig_flags.1,
                    "modified": form_modified,
                }));
            }
            groups_json.push(json!({
                "index": gi,
                "rate": group.rate,
                "original_rate": orig_group.rate,
                "battle_map": group.battle_map,
                "original_battle_map": orig_group.battle_map,
                "weight_total": total,
                "formations": forms_json,
            }));
        }

        let shared: Vec<String> = cur_table
            .fields
            .iter()
            .enumerate()
            .filter(|(k, o)| *k != field_index && o.block == f.block)
            .map(|(_, o)| o.name())
            .collect();

        let monster_options: Vec<Value> = names
            .iter()
            .map(|(v, label)| json!({"value": v, "label": label}))
            .collect();

        Ok(json!({
            "id": field_index,
            "name": f.name(),
            "map": f.map,
            "btl_modified": files_dir.join(ENCOUNTER_TABLE).is_file(),
            "shared_with": shared,
            "groups": groups_json,
            "monster_options": monster_options,
        }))
    })
}

/// Saves encounter group changes (`{field, group, rate, battle_map, weights: [...]}`) to `btl.bin`.
pub fn save_group(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    args: &Value,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let overlay = editor_mod::overlay(mods_dir);
        let orig_bytes = ctx.game.original(ENCOUNTER_TABLE)?;
        let mut table = EncounterTable::parse(&ctx.game.read(overlay, ENCOUNTER_TABLE)?)
            .map_err(|e| format!("btl.bin: {e}"))?;

        let fi = usize::try_from(args["field"].as_u64().ok_or("missing field")?)
            .map_err(|_| "field out of range")?;
        let gi = usize::try_from(args["group"].as_u64().ok_or("missing group")?)
            .map_err(|_| "group out of range")?;
        let block = table
            .fields
            .get(fi)
            .ok_or_else(|| format!("no battle field {fi}"))?
            .block;
        let group = table.blocks[block]
            .get_mut(gi)
            .ok_or_else(|| format!("no group {gi}"))?;

        if let Some(rate) = args.get("rate").and_then(Value::as_u64) {
            group.rate = u8::try_from(rate).map_err(|_| "rate must be 0..255")?;
        }
        if let Some(map) = args.get("battle_map").and_then(Value::as_u64) {
            group.battle_map = u16::try_from(map).map_err(|_| "battle_map must be 0..65535")?;
        }
        if let Some(weights) = args.get("weights").and_then(Value::as_array) {
            if weights.len() != group.formations.len() {
                return Err("weights length must match formations count".into());
            }
            for (f, w) in group.formations.iter_mut().zip(weights) {
                let n = w.as_u64().ok_or("weights must be integers")?;
                if n > 15 {
                    return Err("formation weights must be 0..15".into());
                }
                f.weight = u8::try_from(n).expect("<=15");
            }
        }
        let total: u32 = group.formations.iter().map(|f| u32::from(f.weight)).sum();
        if total > 255 {
            return Err("group weights sum exceeds 255".into());
        }

        let bytes = table.write();
        if bytes == orig_bytes {
            let _ = editor_mod::revert_file(ctx.game, mods_dir, ENCOUNTER_TABLE)?;
        } else {
            editor_mod::save_file(ctx.game, mods_dir, ENCOUNTER_TABLE, &bytes)?;
        }
        Ok(json!({
            "saved": ENCOUNTER_TABLE,
            "requires_restart": true,
        }))
    })
}

/// Saves formation changes (`{file, monsters: [id or null; <= 8], underwater, footsteps}`).
/// Formation files are loaded fresh on each battle, so changes apply immediately on next battle.
pub fn save_formation(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    args: &Value,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let overlay = editor_mod::overlay(mods_dir);
        let name = args["file"].as_str().ok_or("missing file")?;
        let path = formation_path(name);
        let orig_bytes = ctx.game.original(&path)?;
        let mut form = FormationFile::parse(ctx.game.read(overlay, &path)?)
            .map_err(|e| format!("parsing {path}: {e}"))?;

        let mut t = toml::Table::new();
        if let Some(m) = args.get("monsters").and_then(Value::as_array) {
            let list: Vec<toml::Value> = m
                .iter()
                .map(|v| {
                    v.as_u64().map_or_else(
                        || "-".into(),
                        |id| toml::Value::Integer(i64::try_from(id).unwrap_or(0)),
                    )
                })
                .collect();
            t.insert("monsters".into(), toml::Value::Array(list));
        }
        if let Some(u) = args.get("underwater").and_then(Value::as_bool) {
            t.insert("underwater".into(), u.into());
        }
        if let Some(f) = args.get("footsteps").and_then(Value::as_u64) {
            let f = u8::try_from(f).map_err(|_| "footsteps must be 0..255")?;
            t.insert("footsteps".into(), toml::Value::Integer(i64::from(f)));
        }
        let mut doc = toml::Table::new();
        doc.insert("formation".into(), toml::Value::Table(t));
        let text = toml::to_string(&doc).map_err(|e| format!("toml: {e}"))?;
        form.import(&text).map_err(|e| format!("import: {e}"))?;

        if form.bytes() == orig_bytes.as_slice() {
            let _ = editor_mod::revert_file(ctx.game, mods_dir, &path)?;
        } else {
            editor_mod::save_file(ctx.game, mods_dir, &path, form.bytes())?;
        }
        Ok(json!({
            "saved": path,
            "requires_restart": false,
            "applies_next_battle": true,
        }))
    })
}

/// Reverts one formation file (`name` like `"bsil00_00"`) or `"btl.bin"` back to the archive copy.
pub fn revert_formation(
    game_dir: &Path,
    mods_dir: &Path,
    language: &str,
    name: &str,
) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let path = if name == "btl.bin" || name == ENCOUNTER_TABLE {
            ENCOUNTER_TABLE.to_owned()
        } else {
            formation_path(name)
        };
        let removed = editor_mod::revert_file(ctx.game, mods_dir, &path)?;
        Ok(json!({
            "reverted": removed,
            "archive_path": path,
        }))
    })
}

#[cfg(test)]
mod tests {
    use super::*;


    #[test]
    fn schema_covers_stats_elements_statuses_and_rewards() {
        let fields = monster_schema_fields();
        let keys: Vec<&str> = fields
            .iter()
            .filter_map(|f| f["key"].as_str())
            .collect();
        assert!(keys.contains(&"name"));
        assert!(keys.contains(&"scan"));
        assert!(keys.contains(&"stats.hp"));
        assert!(keys.contains(&"stats.strength"));
        assert!(keys.contains(&"elements.weak"));
        assert!(keys.contains(&"elements.absorb"));
        assert!(keys.contains(&"statuses.death"));
        assert!(keys.contains(&"statuses.slow"));
        assert!(keys.contains(&"spoils.gil"));
        assert!(keys.contains(&"spoils.ap"));
        assert!(keys.contains(&"spoils.steal"));
        assert!(keys.contains(&"spoils.bribe"));
        assert!(keys.contains(&"spoils.drop_1"));
    }

    #[test]
    fn round_trip_monster_and_formation_edits_in_temp_mod_dir() {
        let Some(game_dir) =
            crate::test_support::game_dir("enemy_editor::round_trip_monster_and_formation_edits_in_temp_mod_dir")
        else {
            return;
        };
        let root = std::env::temp_dir().join(format!("ffxu-enemy-ed-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        let mods_dir = root.join("mods");

        // List monsters
        let list = list_monsters(&game_dir, &mods_dir, "en").unwrap();
        let rows = list["rows"].as_array().unwrap();
        assert!(rows.len() >= 300, "expected >= 300 monsters, got {}", rows.len());

        // Inspect Raldo (id 1)
        let rec = get_monster(&game_dir, &mods_dir, "en", 1).unwrap();
        let orig_hp = rec["originals"]["stats.hp"].as_u64().unwrap();
        assert_eq!(orig_hp, 240);
        assert_eq!(rec["values"]["stats.hp"].as_u64().unwrap(), 240);
        assert_eq!(rec["modified"], false);

        // Edit HP, weak element, poison resistance, and gil
        let save = save_monster(
            &game_dir,
            &mods_dir,
            "en",
            1,
            &json!({
                "stats.hp": 7777,
                "elements.weak": 0x01,
                "statuses.poison": 123,
                "spoils.gil": 999,
            }),
        )
        .unwrap();
        assert_eq!(save["applies_next_battle"], true);
        assert!(editor_mod::editor_mod_dir(&mods_dir).join("mod.toml").is_file());
        assert!(editor_files_dir(&mods_dir).join(archive_path(1)).is_file());

        // Reload and verify values + originals
        let edited = get_monster(&game_dir, &mods_dir, "en", 1).unwrap();
        assert_eq!(edited["values"]["stats.hp"].as_u64(), Some(7777));
        assert_eq!(edited["originals"]["stats.hp"].as_u64(), Some(240));
        assert_eq!(edited["values"]["elements.weak"].as_u64(), Some(1));
        assert_eq!(edited["values"]["statuses.poison"].as_u64(), Some(123));
        assert_eq!(edited["values"]["spoils.gil"].as_u64(), Some(999));
        assert_eq!(edited["modified"], true);

        // Revert one monster
        let rev = revert_monster(&game_dir, &mods_dir, "en", 1).unwrap();
        assert_eq!(rev["reverted"], true);
        assert!(!editor_files_dir(&mods_dir).join(archive_path(1)).is_file());
        let after = get_monster(&game_dir, &mods_dir, "en", 1).unwrap();
        assert_eq!(after["values"]["stats.hp"].as_u64(), Some(240));
        assert_eq!(after["modified"], false);

        // review B134: an HP edit changes only the HP bytes (stats section and its copy), the
        // file stays the archive's size, and saving the original value back leaves no mod file
        let orig_bytes = editor_mod::game(&game_dir).unwrap().original(&archive_path(1)).unwrap();
        save_monster(&game_dir, &mods_dir, "en", 1, &json!({"stats.hp": 241})).unwrap();
        let saved = std::fs::read(editor_files_dir(&mods_dir).join(archive_path(1))).unwrap();
        assert_eq!(saved.len(), orig_bytes.len());
        let diffs: Vec<usize> = (0..saved.len()).filter(|&i| saved[i] != orig_bytes[i]).collect();
        assert_eq!(diffs.len(), 2, "only the low HP byte of both stat copies: {diffs:x?}");
        assert!(diffs.iter().all(|&i| saved[i] == 241 && orig_bytes[i] == 240));
        assert!(
            !editor_files_dir(&mods_dir)
                .join(archive_path(1))
                .with_file_name("m001.bin.ffxu-tmp")
                .exists(),
            "no temporary file left behind"
        );
        save_monster(&game_dir, &mods_dir, "en", 1, &json!({"stats.hp": 240})).unwrap();
        assert!(!editor_files_dir(&mods_dir).join(archive_path(1)).is_file());

        // Formations & encounters: field 3 (Besaid)
        let fields = list_fields(&game_dir, &mods_dir, "en", -1).unwrap();
        assert!(!fields["rows"].as_array().unwrap().is_empty());
        let f3 = get_field(&game_dir, &mods_dir, "en", 3).unwrap();
        let first_form = &f3["groups"][0]["formations"][0];
        let first_file = first_form["file"].as_str().unwrap().to_owned();
        let orig_underwater = first_form["underwater"].as_bool().unwrap();
        let fsave = save_formation(
            &game_dir,
            &mods_dir,
            "en",
            &json!({"file": first_file, "underwater": !orig_underwater}),
        )
        .unwrap();
        assert_eq!(fsave["applies_next_battle"], true);

        // Revert whole mod
        let rall = revert_all_mod(&game_dir, &mods_dir, "en").unwrap();
        assert!(rall["removed_files"].as_u64().unwrap() >= 1);
        assert!(!editor_mod::editor_mod_dir(&mods_dir).exists());

        let _ = std::fs::remove_dir_all(&root);
    }
}
