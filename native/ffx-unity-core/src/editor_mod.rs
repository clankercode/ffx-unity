// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B138, kernel-text-editor): the editor backend every in-game editor shares, pulled out
// of B134's Enemies editor: the game's archive and charsets (opened once per game folder), FFXU's
// editor file mod (`<mods_dir>/ffxu-editor/`, `mod.toml` on first save), atomic saves that drop a
// file again when it matches the archive, revert of a file or the whole mod, and the live overlay
// told about each change. Edits never go into the game folder.

//! The shared editor backend: [`with_game`] gives an editor the archive, the language's charset
//! and a per-editor cache; [`save_file`], [`revert_file`] and [`revert_all`] keep the editor mod.

use std::any::Any;
use std::collections::HashMap;
use std::path::{Component, Path, PathBuf};
use std::sync::{Arc, LazyLock, Mutex};

use ffx_text::{Charset, Language};
use ffx_vbf::Archive;
use serde_json::{Map, Value, json};

use crate::file_mods;

/// The id of FFXU's built-in editor file mod (`<mods_dir>/ffxu-editor/`).
pub const EDITOR_MOD_ID: &str = "ffxu-editor";

/// The game's archive, opened once per game folder, with the charsets read so far.
pub struct GameData {
    pub dir: PathBuf,
    pub archive: Archive,
    charsets: Mutex<HashMap<Language, Option<Arc<Charset>>>>,
    extras: Mutex<HashMap<&'static str, Arc<dyn Any + Send + Sync>>>,
}

/// What an editor call works with: the game's data and the language it edits.
pub struct Ctx<'a> {
    pub game: &'a GameData,
    pub language: Language,
    pub charset: Arc<Charset>,
}

static GAME: LazyLock<Mutex<Option<Arc<GameData>>>> = LazyLock::new(|| Mutex::new(None));

/// The language for a code FFXU or the game uses (`en`/`us`, `es`/`sp`, `jp`, …); English for an
/// unknown one.
#[must_use]
pub fn language(code: &str) -> Language {
    match code.to_ascii_lowercase().as_str() {
        "es" => Language::Spanish,
        other => Language::from_code(other).unwrap_or(Language::English),
    }
}

/// FFXU's code for a language (`GameSettings.GameLanguages`: `jp en fr de it es kr ch`).
#[must_use]
pub fn language_code(l: Language) -> &'static str {
    match l {
        Language::Japanese => "jp",
        Language::English => "en",
        Language::French => "fr",
        Language::Spanish => "es",
        Language::German => "de",
        Language::Italian => "it",
        Language::Korean => "kr",
        Language::Chinese => "ch",
    }
}

/// The game folder's data, opening its archive the first time (or when the folder changes).
///
/// # Errors
/// Fails when the folder has no `data/FFX_Data.vbf`.
pub fn game(game_dir: &Path) -> Result<Arc<GameData>, String> {
    let mut guard = GAME.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
    if let Some(g) = guard.as_ref().filter(|g| g.dir == game_dir) {
        return Ok(Arc::clone(g));
    }
    let vbf = game_dir.join("data/FFX_Data.vbf");
    if !vbf.is_file() {
        return Err(format!("game folder has no data/FFX_Data.vbf: {}", game_dir.display()));
    }
    let archive = Archive::open(&vbf).map_err(|e| format!("opening archive: {e}"))?;
    let g = Arc::new(GameData {
        dir: game_dir.to_path_buf(),
        archive,
        charsets: Mutex::new(HashMap::new()),
        extras: Mutex::new(HashMap::new()),
    });
    *guard = Some(Arc::clone(&g));
    Ok(g)
}

/// Runs `f` with the game's data and `lang`'s charset.
///
/// # Errors
/// Fails when the game folder or the language's charset can't be read, or with `f`'s error.
pub fn with_game<T>(game_dir: &Path, lang: &str, f: impl FnOnce(&Ctx) -> Result<T, String>) -> Result<T, String> {
    let game = game(game_dir)?;
    let language = language(lang);
    let charset = game
        .charset(language)
        .ok_or_else(|| format!("no charset for {}", language_code(language)))?;
    f(&Ctx {
        game: &game,
        language,
        charset,
    })
}

impl GameData {
    /// `language`'s charset (read once), or `None` when the install lacks it.
    pub fn charset(&self, language: Language) -> Option<Arc<Charset>> {
        let mut map = self.charsets.lock().unwrap_or_else(std::sync::PoisonError::into_inner);
        map.entry(language)
            .or_insert_with(|| {
                let table = read_archive(&self.archive, &language.charset_path()).ok()?;
                Charset::from_table(&table, language).ok().map(Arc::new)
            })
            .clone()
    }

    /// A value an editor keeps for this game folder (built once by `init`): reference names,
    /// indexes, search text.
    pub fn extra<T: Any + Send + Sync>(&self, key: &'static str, init: impl FnOnce(&Self) -> T) -> Arc<T> {
        if let Some(v) = self
            .extras
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .get(key)
            .and_then(|v| Arc::clone(v).downcast::<T>().ok())
        {
            return v;
        }
        // built without the lock: `init` may read other extras
        let v = Arc::new(init(self));
        self.extras
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .insert(key, Arc::clone(&v) as Arc<dyn Any + Send + Sync>);
        v
    }

    /// The archive's own copy of a file.
    ///
    /// # Errors
    /// Fails when the archive has no such file.
    pub fn original(&self, path: &str) -> Result<Vec<u8>, String> {
        read_archive(&self.archive, path)
    }

    /// The archive copy's size.
    #[must_use]
    pub fn original_size(&self, path: &str) -> Option<u64> {
        self.archive.find(path).map(|e| e.size)
    }

    /// Whether the archive has the file.
    #[must_use]
    pub fn has(&self, path: &str) -> bool {
        self.archive.find(path).is_some()
    }

    /// A file as the game sees it with the editor mod: the mod's copy when it has one, else the
    /// archive's.
    ///
    /// # Errors
    /// Fails when neither has it.
    pub fn read(&self, mods_dir: Option<&Path>, path: &str) -> Result<Vec<u8>, String> {
        if let Some(mods) = mods_dir {
            let candidate = editor_files_dir(mods).join(safe_relative(path)?);
            if candidate.is_file() {
                return std::fs::read(&candidate).map_err(|e| format!("reading {}: {e}", candidate.display()));
            }
        }
        self.original(path)
    }
}

/// Reads a whole file from the archive.
///
/// # Errors
/// Fails when the archive has no such file or it can't be read.
pub fn read_archive(archive: &Archive, path: &str) -> Result<Vec<u8>, String> {
    let entry = archive.find(path).ok_or_else(|| format!("archive has no file {path}"))?;
    archive.read(entry).map_err(|e| format!("reading {path}: {e}"))
}

/// An archive path as a relative path; refuses `..`, roots and drive letters.
///
/// # Errors
/// Fails on anything but plain parts.
pub fn safe_relative(path: &str) -> Result<PathBuf, String> {
    let rel = PathBuf::from(path);
    if path.is_empty() || rel.components().any(|c| !matches!(c, Component::Normal(_))) {
        return Err(format!("not a plain relative path: {path}"));
    }
    Ok(rel)
}

/// The editor mod's folder (`<mods_dir>/ffxu-editor`).
#[must_use]
pub fn editor_mod_dir(mods_dir: &Path) -> PathBuf {
    mods_dir.join(EDITOR_MOD_ID)
}

/// The editor mod's game files (`<mods_dir>/ffxu-editor/files`).
#[must_use]
pub fn editor_files_dir(mods_dir: &Path) -> PathBuf {
    editor_mod_dir(mods_dir).join("files")
}

/// Whether the editor mod holds its own copy of `path`.
#[must_use]
pub fn is_modified(mods_dir: &Path, path: &str) -> bool {
    safe_relative(path).is_ok_and(|rel| editor_files_dir(mods_dir).join(rel).is_file())
}

/// The editor mod's folder for reads: `Some(mods_dir)` once the mod has files.
#[must_use]
pub fn overlay(mods_dir: &Path) -> Option<&Path> {
    editor_files_dir(mods_dir).is_dir().then_some(mods_dir)
}

fn canonical_or_ancestor(path: &Path) -> PathBuf {
    if let Ok(c) = path.canonicalize() {
        return c;
    }
    if let Some(anc) = path.ancestors().find(|p| p.exists())
        && let Ok(canon) = anc.canonicalize()
        && let Ok(rest) = path.strip_prefix(anc)
    {
        return canon.join(rest);
    }
    path.to_path_buf()
}

/// Creates `<mods_dir>/ffxu-editor/files` and `mod.toml` on first save; refuses a mods folder
/// inside the game folder.
fn ensure_editor_mod(mods_dir: &Path, game_dir: &Path) -> Result<PathBuf, String> {
    let mod_dir = editor_mod_dir(mods_dir);
    if canonical_or_ancestor(&mod_dir).starts_with(canonical_or_ancestor(game_dir)) {
        return Err("refusing to write the editor mod inside the game folder".into());
    }
    let files_dir = mod_dir.join("files");
    std::fs::create_dir_all(&files_dir).map_err(|e| format!("creating {}: {e}", files_dir.display()))?;
    let manifest = mod_dir.join("mod.toml");
    if !manifest.is_file() {
        let toml = "id = \"ffxu-editor\"\nname = \"FFXU Editor\"\nversion = \"1.0.0\"\napi = 2\nenabled = true\n";
        std::fs::write(&manifest, toml).map_err(|e| format!("writing {}: {e}", manifest.display()))?;
    }
    Ok(files_dir)
}

/// Writes `bytes` to a temporary file beside `dest` and renames it over `dest`. The game's file
/// thread may open or size `dest` through the live overlay at any moment: an in-place write
/// (truncate, then write) would let it read an empty or half-written file, while a rename swaps
/// the whole file at once (a handle already open keeps the old file).
///
/// # Errors
/// Fails when the temporary file can't be written or renamed.
pub fn write_atomically(dest: &Path, bytes: &[u8]) -> Result<(), String> {
    let mut tmp_name = dest.file_name().unwrap_or_default().to_os_string();
    tmp_name.push(".ffxu-tmp");
    let tmp = dest.with_file_name(tmp_name);
    std::fs::write(&tmp, bytes).map_err(|e| format!("writing {}: {e}", tmp.display()))?;
    std::fs::rename(&tmp, dest).map_err(|e| {
        let _ = std::fs::remove_file(&tmp);
        format!("replacing {}: {e}", dest.display())
    })
}

/// What a save did to the editor mod's copy of a file.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Saved {
    /// The mod now has the file.
    Written,
    /// The bytes match the archive: the mod's copy is gone (or never was).
    Original,
}

impl Saved {
    #[must_use]
    pub fn written(self) -> bool {
        self == Self::Written
    }
}

/// Saves `bytes` as the editor mod's `path`, or removes the mod's copy when they match the
/// archive's (a mod never keeps a no-op copy). The live overlay serves the result from the next
/// load on.
///
/// # Errors
/// Fails on a path that is not plain, a mods folder in the game folder, or a failed write.
pub fn save_file(game: &GameData, mods_dir: &Path, path: &str, bytes: &[u8]) -> Result<Saved, String> {
    if game.original(path).is_ok_and(|orig| orig == bytes) {
        revert_file(game, mods_dir, path)?;
        return Ok(Saved::Original);
    }
    let files_dir = ensure_editor_mod(mods_dir, &game.dir)?;
    let dest = files_dir.join(safe_relative(path)?);
    if let Some(parent) = dest.parent() {
        std::fs::create_dir_all(parent).map_err(|e| format!("creating {}: {e}", parent.display()))?;
    }
    write_atomically(&dest, bytes)?;
    let _ = file_mods::set_editor_override(path, dest);
    Ok(Saved::Written)
}

/// Removes the editor mod's copy of `path` (and folders left empty); the live overlay goes back
/// to the archive's file. Whether there was one.
///
/// # Errors
/// Fails on a path that is not plain or a failed delete.
pub fn revert_file(game: &GameData, mods_dir: &Path, path: &str) -> Result<bool, String> {
    let files_dir = editor_files_dir(mods_dir);
    let dest = files_dir.join(safe_relative(path)?);
    let existed = dest.is_file();
    if existed {
        std::fs::remove_file(&dest).map_err(|e| format!("removing {}: {e}", dest.display()))?;
        prune_empty_parents(&dest, &files_dir);
    }
    file_mods::revert_editor_override(path, game.original_size(path));
    Ok(existed)
}

fn prune_empty_parents(file: &Path, stop_at: &Path) {
    let mut cur = file.parent();
    while let Some(dir) = cur {
        if dir == stop_at || !dir.starts_with(stop_at) || std::fs::remove_dir(dir).is_err() {
            break;
        }
        cur = dir.parent();
    }
}

/// Every file the editor mod holds, as archive paths, sorted.
#[must_use]
pub fn mod_files(mods_dir: &Path) -> Vec<String> {
    fn walk(base: &Path, dir: &Path, out: &mut Vec<String>) {
        let Ok(entries) = std::fs::read_dir(dir) else {
            return;
        };
        for e in entries.flatten() {
            let Ok(kind) = e.file_type() else {
                continue;
            };
            let p = e.path();
            if kind.is_dir() {
                walk(base, &p, out);
            } else if kind.is_file()
                && !p.extension().is_some_and(|x| x == "ffxu-tmp")
                && let Ok(rel) = p.strip_prefix(base)
            {
                out.push(rel.to_string_lossy().replace('\\', "/"));
            }
        }
    }
    let files_dir = editor_files_dir(mods_dir);
    let mut out = Vec::new();
    if files_dir.is_dir() {
        walk(&files_dir, &files_dir, &mut out);
    }
    out.sort();
    out
}

/// Deletes the whole editor mod and points the live overlay back at the archive for each file it
/// held. How many files it held.
///
/// # Errors
/// Fails when the folder can't be removed.
pub fn revert_all(game: &GameData, mods_dir: &Path) -> Result<usize, String> {
    let files = mod_files(mods_dir);
    for rel in &files {
        file_mods::revert_editor_override(rel, game.original_size(rel));
    }
    let mod_dir = editor_mod_dir(mods_dir);
    if mod_dir.is_dir() {
        std::fs::remove_dir_all(&mod_dir).map_err(|e| format!("removing {}: {e}", mod_dir.display()))?;
    }
    Ok(files.len())
}

/// The record shape every editor window shows: current `values`, the archive's `originals`, the
/// keys whose values differ, and the `fields` that say how to edit each key. `extra` adds the
/// editor's own top-level members (id, code, battles, options …).
#[must_use]
pub fn record_json(values: &Map<String, Value>, originals: &Map<String, Value>, fields: Vec<Value>, extra: Value) -> Value {
    let modified_keys: Vec<&String> = values
        .iter()
        .filter(|(k, v)| originals.get(*k) != Some(*v))
        .map(|(k, _)| k)
        .collect();
    let mut out = json!({
        "modified": !modified_keys.is_empty(),
        "modified_keys": modified_keys,
        "values": values,
        "originals": originals,
        "fields": fields,
    });
    if let (Some(o), Value::Object(e)) = (out.as_object_mut(), extra) {
        o.extend(e);
    }
    out
}

/// One field of a record view: how a value is shown and edited (`kind`: `int`, `text`,
/// `textarea`, `ref`, `choice`, `elem_mask`, `hex`), with its game meaning in `doc`.
#[allow(clippy::too_many_arguments)]
#[must_use]
pub fn field(key: &str, label: &str, doc: &str, group: &str, kind: &str, max: u64) -> Value {
    json!({
        "key": key, "label": label, "doc": doc, "group": group, "kind": kind,
        "min": 0, "max": max, "requires_restart": false, "advanced": false, "read_only": false,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn languages_map_both_ways() {
        for code in ["jp", "en", "fr", "de", "it", "es", "kr", "ch"] {
            assert_eq!(language_code(language(code)), code);
        }
        assert_eq!(language("us"), Language::English);
        assert_eq!(language("sp"), Language::Spanish);
        assert_eq!(language("??"), Language::English);
    }

    #[test]
    fn safe_relative_refuses_escapes() {
        assert!(safe_relative("ffx_ps2/a.bin").is_ok());
        assert!(safe_relative("../a.bin").is_err());
        assert!(safe_relative("/etc/passwd").is_err());
        assert!(safe_relative("").is_err());
    }

    #[test]
    fn record_json_lists_modified_keys_and_extra_members() {
        let mut v = Map::new();
        let mut o = Map::new();
        v.insert("a".into(), json!(1));
        o.insert("a".into(), json!(1));
        v.insert("b".into(), json!(2));
        o.insert("b".into(), json!(3));
        let r = record_json(&v, &o, vec![field("a", "A", "", "G", "int", 255)], json!({"id": 7}));
        assert_eq!(r["modified"], true);
        assert_eq!(r["modified_keys"], json!(["b"]));
        assert_eq!(r["id"], 7);
        assert_eq!(r["fields"][0]["kind"], "int");
    }

    /// The editor mod on a temporary folder: first save writes `mod.toml`, a save of the
    /// archive's own bytes leaves no file, revert and revert-all clean up. Needs the game.
    #[test]
    fn saves_reverts_and_drops_no_op_copies() {
        let Some(game_dir) = crate::test_support::game_dir("editor_mod::saves_reverts_and_drops_no_op_copies") else {
            return;
        };
        let root = std::env::temp_dir().join(format!("ffxu-editor-mod-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        let mods = root.join("mods");
        let g = game(&game_dir).unwrap();
        let path = "ffx_ps2/ffx/master/new_uspc/battle/kernel/item.bin";
        let orig = g.original(path).unwrap();
        let mut edited = orig.clone();
        let last = edited.len() - 1;
        edited[last] ^= 0x5a;
        assert_eq!(save_file(&g, &mods, path, &edited).unwrap(), Saved::Written);
        assert!(editor_mod_dir(&mods).join("mod.toml").is_file());
        assert!(is_modified(&mods, path));
        assert_eq!(g.read(Some(&mods), path).unwrap(), edited);
        assert_eq!(mod_files(&mods), vec![path.to_owned()]);
        // saving the archive's bytes again removes the copy
        assert_eq!(save_file(&g, &mods, path, &orig).unwrap(), Saved::Original);
        assert!(!is_modified(&mods, path));
        assert_eq!(g.read(Some(&mods), path).unwrap(), orig);
        save_file(&g, &mods, path, &edited).unwrap();
        assert!(revert_file(&g, &mods, path).unwrap());
        assert!(!revert_file(&g, &mods, path).unwrap());
        save_file(&g, &mods, path, &edited).unwrap();
        assert_eq!(revert_all(&g, &mods).unwrap(), 1);
        assert!(!editor_mod_dir(&mods).exists());
        let _ = std::fs::remove_dir_all(&root);
    }
}
