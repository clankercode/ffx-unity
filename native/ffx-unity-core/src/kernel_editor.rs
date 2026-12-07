// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B138, kernel-text-editor): the kernel tables editor on the shared editor backend
// (`editor_mod`). Every table `ffx_kernel` knows (`SCHEMAS` and `SHARED_SCHEMAS`), grouped as
// ffx-studio groups them; records through the kernel's own TOML export and import (fields by
// name, other bytes as hex runs), references shown by name with named options, the archive's
// value beside an edited one. Modelled on ffx-studio's `kernel.rs` (MIT OR Apache-2.0).
//
// When an edit applies: `MsBattleInit` (0x00781700, once at the game's start) reads every
// `battle/kernel` table whole (`START_TABLES`, `Kernel_LoadTables`, the menu texts, key items,
// field items and weapon names), and the shared `jppc` tables (`weapon`, `takara`, `buki_get`,
// `shop_arms`) with them. So every kernel table edit needs a restart; the window says so.

//! The kernel tables editor: [`tables`], [`rows`], [`record`], [`save`], [`revert`].

use std::collections::HashMap;
use std::path::Path;

use ffx_kernel::{Kind, SCHEMAS, SHARED_SCHEMAS, Schema, Table};
use serde_json::{Map, Value, json};

use crate::editor_mod::{self, Ctx, GameData};

/// Why every kernel table edit waits for a restart (shown in the window and in each answer).
pub const RESTART_NOTE: &str = "The game reads every kernel table once at start (MsBattleInit, \
    0x00781700): edits apply after a restart.";

/// The window's groups, in order, with the tables each holds (ffx-studio's `editors()` groups,
/// then the rest of `SCHEMAS`).
/// A table in a group: (file, title, what it holds).
type Entry = (&'static str, &'static str, &'static str);

const GROUPS: &[(&str, &[Entry])] = &[
    (
        "Items and abilities",
        &[
            ("item", "Items", "Names, descriptions and effects of usable items"),
            ("command", "Abilities", "Battle commands, skills, spells and special abilities"),
            ("a_ability", "Auto-abilities", "Abilities on weapons and armour"),
            ("important", "Key items", "Names and descriptions of key items"),
        ],
    ),
    (
        "Equipment and treasure",
        &[
            ("weapon", "Starting equipment", "Weapons and armour the party has at a new game"),
            ("shop_arms", "Shop equipment", "Weapons and armour sold in shops"),
            ("buki_get", "Found equipment", "Weapons and armour found in chests"),
            ("takara", "Treasure", "What each chest and reward gives"),
            ("w_name", "Equipment names", "The names weapons and armour take from their abilities"),
        ],
    ),
    (
        "Battles",
        &[
            ("monmagic1", "Monster abilities", "Attacks and spells monsters use"),
            ("monmagic2", "Monster abilities 2", "More monster attacks and spells"),
            ("monster1", "Monsters 1", "Monster names and stats (0-100)"),
            ("monster2", "Monsters 2", "Monster names and stats (101-180)"),
            ("monster3", "Monsters 3", "Monster names and stats (181-365)"),
        ],
    ),
    (
        "Characters",
        &[
            ("ply_save", "Characters", "Party members, aeons and guests"),
            ("ply_rom", "Character data", "Each character's battle data"),
        ],
    ),
    (
        "Sphere grid",
        &[
            ("sphere", "Spheres", "Sphere names"),
            ("panel", "Grid nodes", "Sphere grid node names and help"),
        ],
    ),
    (
        "Menu and battle text",
        &[
            ("btl_txt", "Battle text", "Lines the battle shows"),
            ("btlend_txt", "Battle results text", "The results screen's lines"),
            ("arms_txt", "Equipment text", "The equipment menu's lines"),
            ("item_txt", "Item text", "The item menu's lines"),
            ("menu_txt", "Menu text", "Menu lines"),
            ("mmain_txt", "Main menu text", "The main menu's lines"),
            ("config_txt", "Config text", "The config menu's lines"),
            ("save_txt", "Save text", "The save screen's lines"),
            ("status_txt", "Status text", "Status effect names and help"),
            ("summon_txt", "Aeon text", "Aeon menu lines"),
            ("build_txt", "Customize text", "The customize menu's lines"),
            ("name_txt", "Name text", "The naming screen's lines"),
        ],
    ),
];

/// Fields only advanced mode shows (ffx-studio's list).
const ADVANCED: [&str; 6] = ["flags", "crit_flags", "in_use", "name", "model", "equipped_by"];

/// The schema for a table name (with or without `.bin`).
///
/// # Errors
/// Fails for a name `ffx_kernel` does not know.
pub fn schema(table: &str) -> Result<&'static Schema, String> {
    Schema::by_file(table).ok_or_else(|| format!("unknown kernel table {table}"))
}

/// Every table, `SCHEMAS` and `SHARED_SCHEMAS`, with its group, title and blurb. Tables no group
/// names land in "Other", so a table ffx-rust adds later still shows.
fn catalogue() -> Vec<(&'static str, &'static str, &'static str, &'static Schema)> {
    let mut out = Vec::new();
    let mut seen = Vec::new();
    for (group, tables) in GROUPS {
        for (file, title, about) in *tables {
            if let Some(s) = Schema::by_file(file) {
                out.push((*group, *title, *about, s));
                seen.push(s.file);
            }
        }
    }
    for s in SCHEMAS.iter().chain(SHARED_SCHEMAS) {
        if !seen.contains(&s.file) {
            out.push(("Other", s.file, "", s));
        }
    }
    out
}

fn load(ctx: &Ctx, mods: Option<&Path>, schema: &Schema) -> Result<Table, String> {
    let path = schema.path(ctx.language);
    Table::parse(&ctx.game.read(mods, &path)?).map_err(|e| format!("{path}: {e}"))
}

/// A table's records as exported JSON objects by id (the kernel's TOML export).
fn exported(ctx: &Ctx, table: &Table, schema: &Schema) -> Result<Vec<Map<String, Value>>, String> {
    let text = ffx_kernel::export(table, schema, &ctx.charset).map_err(|e| e.to_string())?;
    let doc: toml::Table = text.parse().map_err(|e: toml::de::Error| e.to_string())?;
    Ok(doc
        .get("record")
        .and_then(toml::Value::as_array)
        .map(|a| {
            a.iter()
                .filter_map(|r| match serde_json::to_value(r) {
                    Ok(Value::Object(o)) => Some(o),
                    _ => None,
                })
                .collect()
        })
        .unwrap_or_default())
}

/// Names for references between tables (items, auto-abilities, key items, characters), built from
/// the archive's tables once per game folder and language.
struct Names {
    items: Vec<(u16, String)>,
    abilities: Vec<(u16, String)>,
    key_items: Vec<(u16, String)>,
    characters: Vec<(u16, String)>,
}

impl Names {
    fn of(ctx: &Ctx) -> std::sync::Arc<Self> {
        // one entry per language: a HashMap keyed by the language's code
        let all = ctx
            .game
            .extra::<std::sync::Mutex<HashMap<&'static str, std::sync::Arc<Self>>>>("kernel_editor.names", |_| {
                std::sync::Mutex::new(HashMap::new())
            });
        let code = editor_mod::language_code(ctx.language);
        let mut map = all.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        std::sync::Arc::clone(map.entry(code).or_insert_with(|| std::sync::Arc::new(Self::load(ctx))))
    }

    fn load(ctx: &Ctx) -> Self {
        let names = |file: &str| -> Vec<(u16, String)> {
            let Ok(s) = schema(file) else { return Vec::new() };
            let Ok(t) = load(ctx, None, s) else { return Vec::new() };
            t.ids()
                .map(|id| (id, ctx.charset.decode(t.string(id, 0).unwrap_or_default())))
                .collect()
        };
        Self {
            items: names("item"),
            abilities: names("a_ability"),
            key_items: names("important"),
            characters: names("ply_save"),
        }
    }

    fn find(list: &[(u16, String)], id: u16) -> String {
        list.iter()
            .find(|(i, n)| *i == id && !n.is_empty())
            .map_or_else(|| format!("#{id}"), |(_, n)| n.clone())
    }

    /// The name of a reference value: `0x2000 + item`, `0x8000 + ability`, `0xa000 + key item`.
    fn reference(&self, v: u64) -> String {
        let id = u16::try_from(v & 0xfff).unwrap_or(0);
        match v >> 12 {
            2 => Self::find(&self.items, id),
            8 => Self::find(&self.abilities, id),
            0xa => Self::find(&self.key_items, id),
            _ => format!("{v:#x}"),
        }
    }

    fn character(&self, c: u64) -> String {
        Self::find(&self.characters, u16::try_from(c).unwrap_or(0))
    }

    /// Choices for a reference kind, as `{value, label}`.
    fn options(&self, kind: &str) -> Vec<Value> {
        let list = |l: &[(u16, String)], base: u64| -> Vec<Value> {
            l.iter()
                .filter(|(_, n)| !n.is_empty())
                .map(|(i, n)| json!({"value": base + u64::from(*i), "label": n}))
                .collect()
        };
        let with = |first: Value, rest: Vec<Value>| -> Vec<Value> { std::iter::once(first).chain(rest).collect() };
        match kind {
            "item" => with(json!({"value": 0, "label": "(none)"}), list(&self.items, 0x2000)),
            "ability" => with(json!({"value": 0xff, "label": "(empty)"}), list(&self.abilities, 0x8000)),
            "ability0" => with(json!({"value": 0, "label": "(none)"}), list(&self.abilities, 0x8000)),
            "key_item" => list(&self.key_items, 0xa000),
            "character" => list(&self.characters, 0),
            "treasure" => {
                let mut v = list(&self.items, 0x2000);
                v.extend(list(&self.key_items, 0xa000));
                v
            }
            _ => Vec::new(),
        }
    }
}

const OPTION_KINDS: [&str; 6] = ["item", "ability", "ability0", "key_item", "character", "treasure"];

fn max_of(kind: Kind) -> u64 {
    match kind {
        Kind::U8 => 0xff,
        Kind::U16 => 0xffff,
        Kind::U32 => 0xffff_ffff,
    }
}

/// How a field is edited: `(kind, ref, choices)` (ffx-studio's `editor`, in the record view's kinds).
fn editor(table: &str, key: &str) -> (&'static str, &'static str, Value) {
    if key.starts_with("ability_") {
        return ("ref", if table == "buki_get" { "ability0" } else { "ability" }, Value::Null);
    }
    match (table, key) {
        (_, "character") => ("ref", "character", Value::Null),
        (_, "armor") => ("choice", "", json!([[0, "Weapon"], [1, "Armour"]])),
        ("takara", "kind") => ("choice", "", json!([[0, "Gil"], [2, "Item"], [5, "Equipment"], [10, "Key item"]])),
        ("takara", "item") => ("ref", "treasure", Value::Null),
        (_, k) if k.starts_with("elem_") || k == "element" => ("elem_mask", "", Value::Null),
        _ => ("int", "", Value::Null),
    }
}

/// A human label for a key (`mp_cost` → `Mp cost`; hex runs → `Bytes at 2b`).
fn label(key: &str) -> String {
    if let Some(off) = key.strip_prefix("bytes_") {
        return format!("Bytes at {off}");
    }
    let mut s = key.replace('_', " ");
    if let Some(c) = s.get(..1) {
        s.replace_range(..1, &c.to_uppercase());
    }
    s
}

/// The fields of a record of `schema`: its strings, its named fields, then the hex runs.
fn fields(schema: &Schema, rec: &Map<String, Value>) -> Vec<Value> {
    let mut out = Vec::new();
    for (i, s) in schema.strings.iter().enumerate() {
        let main = i == 0 || s.starts_with("desc") || s.starts_with("name") || s.starts_with("scan");
        let mut f = editor_mod::field(
            s,
            &label(s),
            "Text; control codes show as {tags} and are kept byte for byte",
            "Text",
            if s.contains("desc") || s.contains("scan") { "textarea" } else { "text" },
            0,
        );
        f["advanced"] = json!(!main);
        f["requires_restart"] = json!(true);
        out.push(f);
    }
    for fd in schema.fields {
        let (kind, reference, choices) = editor(schema.file, fd.name);
        let mut f = editor_mod::field(fd.name, &label(fd.name), fd.doc, "Fields", kind, max_of(fd.kind));
        f["ref"] = json!(reference);
        if !choices.is_null() {
            f["choices"] = choices;
        }
        f["advanced"] = json!(ADVANCED.contains(&fd.name));
        f["requires_restart"] = json!(true);
        out.push(f);
    }
    for k in rec.keys().filter(|k| k.starts_with("bytes_")) {
        let mut f = editor_mod::field(k, &label(k), "Not identified yet; hexadecimal bytes kept as they are", "Bytes", "hex", 0);
        f["advanced"] = json!(true);
        f["requires_restart"] = json!(true);
        out.push(f);
    }
    out
}

/// A one-line description of a record without a name of its own (ffx-studio's `summary`).
fn summary(table: &str, rec: &Map<String, Value>, names: &Names) -> String {
    let get = |k: &str| rec.get(k).and_then(Value::as_u64).unwrap_or(0);
    match table {
        "takara" => match get("kind") {
            0 => format!("{} gil", get("amount") * 100),
            2 => format!("{} × {}", names.reference(get("item")), get("amount")),
            5 => format!("Equipment #{}", get("item")),
            10 => names.reference(get("item")),
            k => format!("kind {k}"),
        },
        "weapon" | "shop_arms" | "buki_get" => {
            if table != "buki_get" && get("in_use") == 0 {
                return "(empty slot)".into();
            }
            let abilities: Vec<String> = (1..=4)
                .map(|i| get(&format!("ability_{i}")))
                .filter(|&a| a != 0 && a != 0xff)
                .map(|a| names.reference(a))
                .collect();
            format!(
                "{} {}{}",
                names.character(get("character")),
                if get("armor") == 1 { "armour" } else { "weapon" },
                if abilities.is_empty() { String::new() } else { format!(": {}", abilities.join(", ")) }
            )
        }
        _ => String::new(),
    }
}

/// The text a row shows: its first string, else its summary, else `#id`.
fn row_label(schema: &Schema, rec: &Map<String, Value>, summary: &str, id: u64) -> String {
    let name = schema
        .strings
        .first()
        .and_then(|s| rec.get(*s))
        .and_then(Value::as_str)
        .unwrap_or("")
        .replace('\n', " ");
    if !name.trim().is_empty() {
        name
    } else if !summary.is_empty() {
        summary.to_owned()
    } else {
        format!("#{id}")
    }
}

/// Immutable archive table metadata cached once per language (avoids re-reading all 30 VBF tables
/// on every warm open).
struct TableMeta {
    group: &'static str,
    file: &'static str,
    title: &'static str,
    about: &'static str,
    path: String,
    records: usize,
    shared: bool,
}

fn table_meta(ctx: &Ctx) -> std::sync::Arc<Vec<TableMeta>> {
    let all = ctx.game.extra::<std::sync::Mutex<HashMap<&'static str, std::sync::Arc<Vec<TableMeta>>>>>(
        "kernel_editor.tables",
        |_| std::sync::Mutex::new(HashMap::new()),
    );
    let code = editor_mod::language_code(ctx.language);
    let mut map = all.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    std::sync::Arc::clone(map.entry(code).or_insert_with(|| {
        let mut list = Vec::new();
        for (group, title, about, s) in catalogue() {
            let path = s.path(ctx.language);
            if !ctx.game.has(&path) {
                continue;
            }
            let records = load(ctx, None, s).map(|t| t.ids().count()).unwrap_or(0);
            list.push(TableMeta {
                group,
                file: s.file,
                title,
                about,
                path,
                records,
                shared: s.is_shared(),
            });
        }
        std::sync::Arc::new(list)
    }))
}

/// The window's table list: groups with their tables, each with its record count and whether the
/// editor mod has a copy.
///
/// # Errors
/// Fails when the game folder or the language's charset can't be read.
pub fn tables(game_dir: &Path, mods_dir: &Path, language: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let meta = table_meta(ctx);
        let mut groups: Vec<(String, Vec<Value>)> = Vec::new();
        for m in meta.iter() {
            let entry = json!({
                "table": m.file, "title": m.title, "about": m.about, "path": m.path, "records": m.records,
                "shared": m.shared, "modified": editor_mod::is_modified(mods_dir, &m.path),
                "requires_restart": true,
            });
            match groups.iter_mut().find(|(g, _)| g == m.group) {
                Some((_, list)) => list.push(entry),
                None => groups.push((m.group.to_owned(), vec![entry])),
            }
        }
        let groups: Vec<Value> = groups
            .into_iter()
            .map(|(g, t)| json!({"group": g, "tables": t}))
            .collect();
        Ok(json!({
            "mod_id": editor_mod::EDITOR_MOD_ID,
            "mod_files": editor_mod::mod_files(mods_dir).len(),
            "restart_note": RESTART_NOTE,
            "groups": groups,
        }))
    })
}

/// One table's rows: id, label, summary, whether the editor mod changed it, and a search text
/// that holds every string of the record.
///
/// # Errors
/// Fails for an unknown table or one the archive lacks.
pub fn rows(game_dir: &Path, mods_dir: &Path, language: &str, table: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let s = schema(table)?;
        let overlay = editor_mod::overlay(mods_dir);
        let names = Names::of(ctx);
        let cur = exported(ctx, &load(ctx, overlay, s)?, s)?;
        let orig = if overlay.is_some() && editor_mod::is_modified(mods_dir, &s.path(ctx.language)) {
            exported(ctx, &load(ctx, None, s)?, s)?
        } else {
            Vec::new()
        };
        let rows: Vec<Value> = cur
            .iter()
            .enumerate()
            .map(|(i, r)| {
                let id = r.get("id").and_then(Value::as_u64).unwrap_or(0);
                let sum = summary(s.file, r, &names);
                let search: Vec<&str> = s.strings.iter().filter_map(|k| r.get(*k).and_then(Value::as_str)).collect();
                json!({
                    "id": id,
                    "label": row_label(s, r, &sum, id),
                    "detail": if s.strings.is_empty() { String::new() } else { sum },
                    "modified": orig.get(i).is_some_and(|o| o != r),
                    "search": search.join(" "),
                })
            })
            .collect();
        Ok(json!({"table": s.file, "path": s.path(ctx.language), "requires_restart": true, "rows": rows}))
    })
}

fn find_record(records: Vec<Map<String, Value>>, id: u64, table: &str) -> Result<Map<String, Value>, String> {
    records
        .into_iter()
        .find(|r| r.get("id").and_then(Value::as_u64) == Some(id))
        .ok_or_else(|| format!("{table} has no record {id}"))
}

fn record_in(ctx: &Ctx, mods_dir: &Path, s: &'static Schema, id: u64) -> Result<Value, String> {
    let overlay = editor_mod::overlay(mods_dir);
    let path = s.path(ctx.language);
    let modified = overlay.is_some() && editor_mod::is_modified(mods_dir, &path);
    let mut originals = find_record(exported(ctx, &load(ctx, None, s)?, s)?, id, s.file)?;
    let mut values = if modified {
        find_record(exported(ctx, &load(ctx, overlay, s)?, s)?, id, s.file)?
    } else {
        originals.clone()
    };
    values.remove("id");
    originals.remove("id");
    let names = Names::of(ctx);
    let mut options = Map::new();
    for kind in OPTION_KINDS {
        options.insert(kind.into(), Value::Array(names.options(kind)));
    }
    let label = row_label(s, &values, &summary(s.file, &values, &names), id);
    Ok(editor_mod::record_json(
        &values,
        &originals,
        fields(s, &values),
        json!({
            "id": id, "table": s.file, "label": label, "path": s.path(ctx.language),
            "requires_restart": true, "restart_note": RESTART_NOTE, "options": options,
        }),
    ))
}

/// One record: values, the archive's originals, fields with their game meaning and how to edit
/// them, and the named options for references.
///
/// # Errors
/// Fails for an unknown table or record.
pub fn record(game_dir: &Path, mods_dir: &Path, language: &str, table: &str, id: u64) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| record_in(ctx, mods_dir, schema(table)?, id))
}

fn to_toml(v: &Value) -> Option<toml::Value> {
    Some(match v {
        Value::String(s) => toml::Value::String(s.clone()),
        Value::Bool(b) => toml::Value::Boolean(*b),
        Value::Number(n) => toml::Value::Integer(n.as_i64()?),
        _ => return None,
    })
}

/// Applies `changes` (`{key: value}`) to record `id` of a table as the game sees it now, through
/// the kernel's import, and writes the table into the editor mod (or drops the mod's copy when it
/// matches the archive again).
fn apply(ctx: &Ctx, mods_dir: &Path, s: &'static Schema, id: u64, changes: &Map<String, Value>) -> Result<editor_mod::Saved, String> {
    let mut table = load(ctx, editor_mod::overlay(mods_dir), s)?;
    let mut rec = toml::Table::new();
    rec.insert("id".into(), toml::Value::Integer(i64::try_from(id).map_err(|e| e.to_string())?));
    for (k, v) in changes {
        if k != "id" {
            if s.strings.contains(&k.as_str())
                && let Some(text) = v.as_str()
            {
                editor_mod::encode_text(&ctx.charset, text).map_err(|e| format!("{k}: {e}"))?;
            }
            rec.insert(k.clone(), to_toml(v).ok_or_else(|| format!("{k}: unsupported value"))?);
        }
    }
    let mut doc = toml::Table::new();
    doc.insert("record".into(), toml::Value::Array(vec![toml::Value::Table(rec)]));
    let text = toml::to_string(&doc).map_err(|e| e.to_string())?;
    ffx_kernel::import(&mut table, s, &ctx.charset, &text).map_err(|e| e.to_string())?;
    let bytes = table.to_bytes().map_err(|e| e.to_string())?;
    editor_mod::save_file(ctx.game, mods_dir, &s.path(ctx.language), &bytes)
}

/// Saves `changes` (`{key: value}`) into record `id`; answers the record as saved.
///
/// # Errors
/// Fails for an unknown key, a value out of range, text the charset can't encode, or a failed
/// write.
pub fn save(game_dir: &Path, mods_dir: &Path, language: &str, table: &str, id: u64, changes: &Value) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let s = schema(table)?;
        let changes = changes.as_object().ok_or("changes must be an object")?;
        let saved = apply(ctx, mods_dir, s, id, changes)?;
        Ok(json!({
            "saved": s.path(ctx.language), "written": saved.written(), "requires_restart": true,
            "restart_note": RESTART_NOTE, "record": record_in(ctx, mods_dir, s, id)?,
        }))
    })
}

/// Reverts record `id` to the archive's values (the table file goes when nothing else differs).
///
/// # Errors
/// Fails for an unknown table or record, or a failed write.
pub fn revert(game_dir: &Path, mods_dir: &Path, language: &str, table: &str, id: u64) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let s = schema(table)?;
        let mut originals = find_record(exported(ctx, &load(ctx, None, s)?, s)?, id, s.file)?;
        originals.remove("id");
        apply(ctx, mods_dir, s, id, &originals)?;
        Ok(json!({"reverted": id, "requires_restart": true, "record": record_in(ctx, mods_dir, s, id)?}))
    })
}

/// Reverts a whole table: the editor mod's copy goes.
///
/// # Errors
/// Fails for an unknown table or a failed delete.
pub fn revert_table(game_dir: &Path, mods_dir: &Path, language: &str, table: &str) -> Result<Value, String> {
    editor_mod::with_game(game_dir, language, |ctx| {
        let s = schema(table)?;
        let path = s.path(ctx.language);
        let removed = editor_mod::revert_file(ctx.game, mods_dir, &path)?;
        Ok(json!({"reverted": path, "removed": removed, "requires_restart": true}))
    })
}

/// A record's values as the game sees them with the editor mod (for the Lua API): the exported
/// keys with `id`, or `None` for an unknown table or record.
pub fn values(game: &GameData, mods_dir: Option<&Path>, language: &str, table: &str, id: u64) -> Result<Value, String> {
    let lang = editor_mod::language(language);
    let charset = game
        .charset(lang)
        .ok_or_else(|| format!("no charset for {}", editor_mod::language_code(lang)))?;
    let ctx = Ctx { game, language: lang, charset };
    let s = schema(table)?;
    let overlay = mods_dir.and_then(editor_mod::overlay);
    let rec = find_record(exported(&ctx, &load(&ctx, overlay, s)?, s)?, id, s.file)?;
    Ok(Value::Object(rec))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn every_schema_is_in_the_catalogue_once() {
        let c = catalogue();
        for s in SCHEMAS.iter().chain(SHARED_SCHEMAS) {
            assert_eq!(c.iter().filter(|(_, _, _, x)| x.file == s.file).count(), 1, "{}", s.file);
        }
        // the brief's tables are all grouped, not "Other"
        for t in ["item", "a_ability", "weapon", "shop_arms", "buki_get", "takara", "important", "command", "sphere", "panel", "ply_rom", "ply_save"] {
            assert!(c.iter().any(|(g, _, _, s)| s.file == t && *g != "Other"), "{t}");
        }
    }

    #[test]
    fn references_edit_as_named_options() {
        assert_eq!(editor("weapon", "ability_1").1, "ability");
        assert_eq!(editor("buki_get", "ability_2").1, "ability0");
        assert_eq!(editor("takara", "item").0, "ref");
        assert_eq!(editor("takara", "kind").0, "choice");
        assert_eq!(editor("item", "power").0, "int");
        assert_eq!(label("mp_cost"), "Mp cost");
        assert_eq!(label("bytes_2b"), "Bytes at 2b");
    }

    /// Every table of every installed language round-trips byte-exact through the export the
    /// window shows and the import Save uses, with no change; a Potion edit saves, reads back and
    /// reverts to no file. Needs the game.
    #[test]
    fn every_table_round_trips_and_a_potion_edit_saves_and_reverts() {
        let Some(game_dir) = crate::test_support::game_dir("kernel_editor::every_table_round_trips_and_a_potion_edit_saves_and_reverts") else {
            return;
        };
        let root = std::env::temp_dir().join(format!("ffxu-kernel-editor-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        let mods = root.join("mods");
        let mut checked = 0;
        for lang in ["en", "jp", "fr", "de"] {
            editor_mod::with_game(&game_dir, lang, |ctx| {
                for (_, _, _, s) in catalogue() {
                    let path = s.path(ctx.language);
                    if !ctx.game.has(&path) {
                        continue;
                    }
                    let orig = ctx.game.original(&path)?;
                    let mut t = Table::parse(&orig).map_err(|e| e.to_string())?;
                    let text = ffx_kernel::export(&t, s, &ctx.charset).map_err(|e| e.to_string())?;
                    ffx_kernel::import(&mut t, s, &ctx.charset, &text).map_err(|e| format!("{path}: {e}"))?;
                    assert_eq!(t.to_bytes().map_err(|e| e.to_string())?, orig, "{path} changed in a no-op round trip");
                    checked += 1;
                }
                Ok(())
            })
            .unwrap();
        }
        assert!(checked >= 4 * 26, "only {checked} tables checked");

        // Potion (item 0): power is the HP it restores / formula's base
        let rec = record(&game_dir, &mods, "en", "item", 0).unwrap();
        assert_eq!(rec["label"], "Potion");
        assert_eq!(rec["requires_restart"], true);
        let power = rec["values"]["power"].as_u64().unwrap();
        let saved = save(&game_dir, &mods, "en", "item", 0, &json!({"power": power + 7})).unwrap();
        assert_eq!(saved["written"], true);
        assert_eq!(saved["record"]["values"]["power"], power + 7);
        assert_eq!(saved["record"]["originals"]["power"], power);
        assert_eq!(saved["record"]["modified_keys"], json!(["power"]));
        let rows = rows(&game_dir, &mods, "en", "item").unwrap();
        assert_eq!(rows["rows"][0]["modified"], true);
        assert_eq!(rows["rows"][1]["modified"], false);
        let back = revert(&game_dir, &mods, "en", "item", 0).unwrap();
        assert_eq!(back["record"]["modified"], false);
        assert!(editor_mod::mod_files(&mods).is_empty(), "a revert to the archive's values left a file");
        // Malformed text tags are refused without writing
        for bad in ["{01", "{unknown}", "bad}", "{raw:00}"] {
            assert!(save(&game_dir, &mods, "en", "item", 0, &json!({"name": bad})).is_err(), "expected refusal for {bad:?}");
            assert!(editor_mod::mod_files(&mods).is_empty(), "refused tag {bad:?} must not write a file");
        }
        let _ = std::fs::remove_dir_all(&root);
    }
}
