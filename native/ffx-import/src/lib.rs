// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Copied from gd-ffx at dc64581; ffx-unity uses pinned local dependencies.
// Changes: game-data tests under .scratch/, shared cache validation and atomic writes,
// models without meshes (maps, characters) reported as Error::None, a short
// level name rejected without slicing.

//! The classic importer (docs/importer.md): the game's own maps and
//! characters, read from the player's `FFX_Data.vbf`, as glTF binaries
//! (`.glb`) that Godot loads at run time. Built on ffx-rust's readers:
//! `ffx-vbf` (the archive) and `ffx-phyre` (`PhyreEngine` models and
//! textures, `Model::to_glb_with`).
//!
//! Everything runs on the player's machine from the player's copy; the
//! output is a cache of gd-ffx's own (Godot's user folder), never shipped
//! and never committed.
//!
//! Spaces: a map model is written as stored (y up); the game places its
//! instances at the file's node worlds times 10 in its render space, which
//! is Godot's (ffx-rust's docs/state-api.md, "Spaces"), so Godot scales the
//! map by [`MAP_SCALE`]. A character model is written as stored too (y
//! down, the game's character space, in which its bones are posed): Godot
//! turns it half a turn about z under the character's root
//! (`GameStateView`).

use std::collections::HashMap;
use std::path::{Path, PathBuf};

use serde_json::{Value, json};

pub mod chars;
pub mod effect;
pub mod exits;
pub mod flash;
pub mod gamedata;
pub mod ids;
pub mod maps;
pub mod morph;
pub mod rig;
pub mod setup;
pub mod sounds;
#[doc(hidden)]
pub mod test_support;
pub mod texanim;

/// The version of what the importer writes into a `.glb`
/// (`asset.extras.ffx_import`): a cached import of another version is made
/// again. 2: the materials' effect variant states (`ffx_switches`,
/// `ffx_passes`, `ffx_inputs`, `ffx_input_types`), UV set bindings
/// (`ffx_texcoords`) and sampler address modes (`ffx_wrap`), the meshes'
/// `ffx_render_order`. 3: the meshes' instance (`ffx_instance`) and morph
/// fields (`ffx_obj_id`, `ffx_anim_ct`, `ffx_mime_ct`, `ffx_dobj_flag`), the
/// position morphs as glTF morph targets, the colour morphs' second colour
/// as `TEXCOORD_2`/`TEXCOORD_3`, the materials' `ffx_colors`
/// (docs/importer.md, "Morphing meshes"); the meshes' and primitives'
/// segment model ids (`ffx_model_id`). 4: a primitive whose own stream
/// bindings put an input on another `TEXCOORD_n` than its material's
/// `ffx_texcoords` says gets its attributes re-pointed to match
/// ([`align_texcoords`]). 5: a character's cloth segments (`ffx_cloth` and
/// a vertex number attribute, [`add_cloth`]). 6: stable part IDs
/// ([`ids`], [`add_ids`]): `ffx_id` on the nodes, meshes and primitives,
/// `ffx_texture_ids` on the materials, `asset.extras.ffx_model`.
/// 7: contiguous UV attributes so glTFast reads the packed morph and cloth data.
pub const FORMAT: u64 = 7;

/// The game places a 3D map's instances at the file's node worlds times
/// this (`PhyreScene_doOnFieldMapAssetLoaded`; ffx-rust's
/// docs/formats/scene.md).
pub const MAP_SCALE: f32 = 10.0;

/// The archive's prefix of the remaster's data.
const PS3DATA: &str = "ffx_data/gamedata/ps3data";
const X2_PS3DATA: &str = "ffx-2_data/gamedata/ps3data";

/// What can go wrong.
#[derive(Debug)]
pub enum Error {
    /// Reading the archive or writing the output.
    Io(std::io::Error),
    /// The archive: not found, unreadable.
    Archive(String),
    /// No such model in the archive.
    Missing(String),
    /// The level has no model of that kind, as many do: a map of 2D layers
    /// only has no 3D model, most 3D maps have no 2D layers.
    None(String),
    /// A model that does not parse.
    Model(String),
    /// A stock movie's read that the one who asked for it stopped
    /// ([`MovieRead::cancel`], lane B226): the read had brought no bytes for a
    /// while, and was asked for again instead.
    Cancelled(String),
}

impl std::fmt::Display for Error {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            Self::Io(e) => write!(f, "io: {e}"),
            Self::Archive(e) => write!(f, "archive: {e}"),
            Self::Missing(p) => write!(f, "not in the archive: {p}"),
            Self::None(p) => write!(f, "none: {p}"),
            Self::Model(e) => write!(f, "model: {e}"),
            Self::Cancelled(p) => write!(f, "cancelled: the read of {p} was stopped"),
        }
    }
}

impl std::error::Error for Error {}

impl From<std::io::Error> for Error {
    fn from(e: std::io::Error) -> Self {
        Self::Io(e)
    }
}

/// Results.
pub type Result<T> = std::result::Result<T, Error>;

/// How far [`Importer::import_movie_watched`]'s read has got, for another
/// thread to see (lane B226): the player tells a stock movie that is merely
/// slow from one whose read is lost by whether [`MovieRead::done`] still
/// grows, and stops a read that stands still with [`MovieRead::cancel`],
/// which the read honours between two blocks of the archive.
#[derive(Debug, Default)]
pub struct MovieRead {
    /// Bytes of the movie read from the archive so far.
    pub done: std::sync::atomic::AtomicU64,
    /// The movie's size in bytes (0 until the archive has found it).
    pub total: std::sync::atomic::AtomicU64,
    /// Set by the watcher: the read ends at its next block with
    /// [`Error::Cancelled`].
    pub cancel: std::sync::atomic::AtomicBool,
}

/// A level name as the game's scene holds it (`/map/znkd/znkd06/`, or an
/// event name's map such as `bsil0000`) as the archive path of its map
/// model: `.../map/<area>/<map>/mdl/d3d11/<map>.dae.phyre`. `None` when it
/// names no map.
#[must_use]
pub fn map_model_path(level: &str) -> Option<String> {
    let l = level.trim().trim_matches('/').to_ascii_lowercase();
    let parts: Vec<&str> = l.split('/').filter(|p| !p.is_empty()).collect();
    // `/map/<area>/<map>/` (the field), `/btlmap/<area>/<map>/` (a battle)
    let (root, map) = match parts.as_slice() {
        [root @ ("map" | "btlmap"), _, map, ..] => (*root, (*map).to_string()),
        [one] => ("map", one.get(..6)?.to_string()),
        _ => return None,
    };
    if map.len() < 4 || !map.chars().all(|c| c.is_ascii_alphanumeric() || c == '_') {
        return None;
    }
    let area = &map[..4];
    Some(format!(
        "{PS3DATA}/{root}/{area}/{map}/mdl/d3d11/{map}.dae.phyre"
    ))
}

/// A character model's name (`c001`, `m009`, `w041`...) as the archive
/// path of its model: `.../chr/<kind>/<name>/mdl/d3d11/<name>.dae.phyre`.
#[must_use]
pub fn character_model_path(model: &str) -> Option<String> {
    let m = model.trim().to_ascii_lowercase();
    if m.len() < 2 || !m.chars().all(|c| c.is_ascii_alphanumeric() || c == '_') {
        return None;
    }
    let kind = match m.as_bytes()[0] {
        b'c' => "pc",
        b'm' => "mon",
        b'n' => "npc",
        b's' => "sum",
        b'w' => "wep",
        b'f' => "obj",
        b'k' => "skl",
        _ => return None,
    };
    Some(format!("{PS3DATA}/chr/{kind}/{m}/mdl/d3d11/{m}.dae.phyre"))
}

/// An FFX-2 character model's name (`c001`, `c026`, `c201`, `c202`...) as its
/// path inside `FFX2_Data.vbf`.
#[must_use]
pub fn x2_character_model_path(model: &str) -> Option<String> {
    let m = model.trim().to_ascii_lowercase();
    if m.len() < 2 || !m.chars().all(|c| c.is_ascii_alphanumeric() || c == '_') {
        return None;
    }
    let kind = match m.as_bytes()[0] {
        b'c' => "pc",
        b'm' => "mon",
        b'n' => "npc",
        b's' => "sum",
        b'w' => "wep",
        b'f' => "obj",
        b'k' => "skl",
        _ => return None,
    };
    Some(format!("{X2_PS3DATA}/chr/{kind}/{m}/mdl/d3d11/{m}.dae.phyre"))
}

/// Resolve a cache directory before any writes, rejecting Steam and game paths.
///
/// # Errors
/// Missing existing ancestor, unresolved symlink, parent traversal, or protected path.
pub fn cache_directory(path: &Path, game: &Path) -> std::io::Result<PathBuf> {
    use std::io::{Error, ErrorKind};
    fn resolve(path: &Path) -> std::io::Result<PathBuf> {
        match path.canonicalize() {
            Ok(p) => Ok(p),
            Err(e) if e.kind() == ErrorKind::NotFound && !path.is_symlink() => {
                let (Some(parent), Some(name)) = (path.parent(), path.file_name()) else {
                    return Err(e);
                };
                Ok(resolve(parent)?.join(name))
            }
            Err(e) => Err(e),
        }
    }
    let path = std::path::absolute(path)?;
    let game = game.canonicalize()?;
    let denied = || {
        Error::new(
            ErrorKind::PermissionDenied,
            "cache must be isolated from the game and Steam, with no symlinked content directories or '..'",
        )
    };
    if path
        .components()
        .any(|c| c == std::path::Component::ParentDir)
    {
        return Err(denied());
    }
    let resolved = resolve(&path)?;
    if resolved.starts_with(&game)
        || resolved.components().any(|c| {
            c.as_os_str().eq_ignore_ascii_case("steamapps")
                || c.as_os_str().eq_ignore_ascii_case("compatdata")
        })
    {
        return Err(denied());
    }
    for kind in ["map", "map2d", "chr", "chr-motions", "movies"] {
        if resolved.join(kind).is_symlink() || game.starts_with(resolved.join(kind)) {
            return Err(denied());
        }
    }
    // The checks use the resolved path; the caller gets the absolute one
    // (no `\\?\` verbatim prefix on Windows in the paths Unity loads).
    Ok(path)
}

/// A model without mesh segments has nothing to draw: [`Error::None`], as
/// for a map without a 3D model, not a failure.
fn none_without_meshes<T>(r: Result<T>, what: impl FnOnce() -> String) -> Result<T> {
    match r {
        Err(Error::Model(e)) if e.contains("no PMeshSegment") => Err(Error::None(what())),
        r => r,
    }
}

// A GLB published atomically; another process's identical GLB already in
// place counts as written.
fn write_glb(out: &Path, glb: &[u8]) -> std::io::Result<()> {
    write_atomic(out, glb, || glb_format(out) == Some(FORMAT))
}

// Create a unique temporary file without following symlinks or clobbering
// another worker's output, then publish by rename. No readers see half a
// file. When the rename fails, `published` says whether another process's
// copy already in place counts as written.
fn write_atomic(
    out: &Path,
    bytes: &[u8],
    published: impl FnOnce() -> bool,
) -> std::io::Result<()> {
    use std::io::{ErrorKind, Write as _};
    use std::sync::atomic::{AtomicU64, Ordering};
    static TEMP: AtomicU64 = AtomicU64::new(0);
    if let Some(dir) = out.parent() {
        std::fs::create_dir_all(dir)?;
    }
    let ext = out.extension().and_then(|e| e.to_str()).unwrap_or("out");
    let (tmp, mut file) = loop {
        let part = format!(
            "{ext}.{}.{}.part",
            std::process::id(),
            TEMP.fetch_add(1, Ordering::Relaxed)
        );
        let tmp = out.with_extension(part);
        match std::fs::File::create_new(&tmp) {
            Ok(f) => break (tmp, f),
            Err(e) if e.kind() == ErrorKind::AlreadyExists => (),
            Err(e) => return Err(e),
        }
    };
    let result = file.write_all(bytes);
    drop(file);
    let result = result.and_then(|()| std::fs::rename(&tmp, out));
    if result.is_err() {
        let _ = std::fs::remove_file(&tmp);
        // Another process (ffxu beside the game) published it first and a
        // reader holds it open (Windows refuses to replace an open file).
        if published() {
            return Ok(());
        }
    }
    result
}

/// [`Importer::weapon_model`] on a parsed `w_name` table: record `name & 0x0fff`
/// (the first record for one outside the table, as `MsGetExcelData` gives
/// it), the `u16` at `+0x38 + 2 * character`. `None` for `character >= 7`,
/// without the record, or when the entry is zero. A free function of the
/// table so that a test can give it one (lane B107's review).
#[must_use]
pub fn weapon_model_of(t: &ffx_kernel::Table, name: u16, character: u8) -> Option<u16> {
    if character >= 7 {
        return None;
    }
    let id = name & 0x0fff;
    let id = if t.record(id).is_some() {
        id
    } else {
        t.ids().next()?
    };
    let rec = t.record(id)?;
    let off = 0x38 + 2 * usize::from(character);
    let bytes = rec.get(off..off + 2)?;
    let model = u16::from_le_bytes([bytes[0], bytes[1]]);
    (model != 0).then_some(model)
}

/// [`Importer::item_icon`] on a parsed `item` table: record `id & 0x0fff`'s
/// byte `+0x14` (the 2D icon index on sheet `0x3dc0`, `MsGetRomItem` /
/// `DrawCrossMenuIconItemName`, lane B121). `None` without the record or when
/// the record is too short.
#[must_use]
pub fn item_icon_of(t: &ffx_kernel::Table, id: u16) -> Option<u8> {
    let rec = t.record(id & 0x0fff)?;
    rec.get(0x14).copied()
}

/// The player's archive, open.
pub struct Importer {
    archive: ffx_vbf::Archive,
    /// The archive's file (ranged reads: [`Importer::read_range`]).
    vbf: PathBuf,
    /// Optional sibling `data/FFX2_Data.vbf`, opened lazily on first FFX-2 model request.
    x2_vbf: PathBuf,
    x2_archive: std::sync::OnceLock<Option<ffx_vbf::Archive>>,
    /// Effect variants read from `FFX2_Data.vbf`, by import id.
    x2_effects: std::sync::Mutex<HashMap<String, Option<Value>>>,
    /// Kernel tables read so far, by archive path.
    kernel: std::sync::Mutex<HashMap<String, Option<std::sync::Arc<ffx_kernel::Table>>>>,
    /// Localisation kits read so far ([`Importer::loc_text`]), by archive path.
    lockit: std::sync::Mutex<HashMap<String, Option<std::sync::Arc<Vec<u8>>>>>,
    /// Effect variants read so far ([`effect::variant_extras`]), by import id.
    effects: std::sync::Mutex<HashMap<String, Option<Value>>>,
    /// The event names by map number ([`exits::event_names`]), read once.
    events: std::sync::OnceLock<Vec<String>>,
    /// Flash movies parsed so far ([`Importer::flash_movie`]), by name.
    flash: std::sync::Mutex<HashMap<String, Option<std::sync::Arc<flash::Movie>>>>,
    /// The map catalogue's table ([`Importer::map_table`]), read once.
    maps: std::sync::OnceLock<std::sync::Arc<maps::Table>>,
    /// The archive-wide canonical rig maps ([`Importer::rig_catalog`]), built once.
    rigs: std::sync::OnceLock<rig::RigCatalog>,
}

impl std::fmt::Debug for Importer {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("Importer")
            .field("entries", &self.archive.entries().len())
            .finish_non_exhaustive()
    }
}

/// A developer save (`Importer::dev_saves`): where its load starts.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct DevSave {
    /// 1..=110, as `--devsave=N` and `request_devsave` take it.
    pub number: u16,
    /// The map number (`World.map`) its load jumps to.
    pub map: u16,
    pub entrance: u16,
    pub scenario: u16,
}

/// Whether the environment hides `FFX2_Data.vbf` (for missing-file tests, never moving game files).
fn x2_disabled_flag(val: Option<&str>) -> bool {
    matches!(
        val.map(str::trim),
        Some(v) if v == "1" || v.eq_ignore_ascii_case("true") || v.eq_ignore_ascii_case("yes")
    )
}

fn x2_disabled_by_env() -> bool {
    x2_disabled_flag(std::env::var("FFXU_DISABLE_X2_ARCHIVE").ok().as_deref())
}

impl Importer {
    /// Opens `game_dir`'s `data/FFX_Data.vbf` (only reads it).
    ///
    /// # Errors
    /// When the archive is missing or unreadable.
    pub fn open(game_dir: &Path) -> Result<Self> {
        let path = game_dir.join("data").join("FFX_Data.vbf");
        let x2_vbf = game_dir.join("data").join("FFX2_Data.vbf");
        let archive = ffx_vbf::Archive::open(&path)
            .map_err(|e| Error::Archive(format!("{}: {e}", path.display())))?;
        Ok(Self {
            archive,
            vbf: path,
            x2_vbf,
            x2_archive: std::sync::OnceLock::new(),
            x2_effects: std::sync::Mutex::default(),
            kernel: std::sync::Mutex::default(),
            lockit: std::sync::Mutex::default(),
            effects: std::sync::Mutex::default(),
            events: std::sync::OnceLock::new(),
            flash: std::sync::Mutex::default(),
            maps: std::sync::OnceLock::new(),
            rigs: std::sync::OnceLock::new(),
        })
    }

    /// Whether `data/FFX2_Data.vbf` sits beside `data/FFX_Data.vbf` (and is not hidden by `FFXU_DISABLE_X2_ARCHIVE`).
    #[must_use]
    pub fn has_x2_archive(&self) -> bool {
        !x2_disabled_by_env() && self.x2_vbf.is_file()
    }

    pub(crate) fn x2_archive(&self) -> Option<&ffx_vbf::Archive> {
        if x2_disabled_by_env() {
            return None;
        }
        self.x2_archive
            .get_or_init(|| {
                if !self.x2_vbf.is_file() {
                    return None;
                }
                ffx_vbf::Archive::open(&self.x2_vbf).ok()
            })
            .as_ref()
    }

    pub(crate) fn read_x2(&self, path: &str) -> Result<Vec<u8>> {
        let archive = self
            .x2_archive()
            .ok_or_else(|| Error::Missing("data/FFX2_Data.vbf".to_string()))?;
        let entry = archive
            .find(path)
            .ok_or_else(|| Error::Missing(path.to_string()))?;
        archive
            .read(entry)
            .map_err(|e| Error::Archive(format!("{path}: {e}")))
    }

    fn x2_effect_extras(&self, effect: &str) -> Option<Value> {
        let mut cache = self
            .x2_effects
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        cache
            .entry(effect.to_ascii_lowercase())
            .or_insert_with(|| {
                let x2_path = effect::variant_path(effect).replacen("ffx_data/", "ffx-2_data/", 1);
                self.read_x2(&x2_path)
                    .ok()
                    .and_then(|bytes| effect::variant_extras(bytes).ok())
            })
            .clone()
            .or_else(|| self.effect_extras(effect))
    }

    fn x2_model_glb(&self, path: &str) -> Result<Vec<u8>> {
        let archive = self
            .x2_archive()
            .ok_or_else(|| Error::Missing("data/FFX2_Data.vbf".to_string()))?;
        let bytes = self.read_x2(path)?;
        let model =
            ffx_phyre::Model::parse(&bytes).map_err(|e| Error::Model(format!("{path}: {e}")))?;
        let mut pngs: HashMap<String, Option<Vec<u8>>> = HashMap::new();
        let glb = model.to_glb_with(
            false,
            |t| {
                let x2_tex = t.archive_path().replacen("ffx_data/", "ffx-2_data/", 1);
                pngs.entry(x2_tex)
                    .or_insert_with_key(|p| {
                        let entry = archive.find(p)?;
                        let tx = ffx_phyre::Texture::parse(archive.read(entry).ok()?).ok()?;
                        Some(tx.to_png())
                    })
                    .clone()
            },
            &[],
        );
        let tags = morph::tags(&bytes);
        let model_ids = segment_model_ids(&bytes);
        let cloth = if path.contains("/chr/") {
            segment_cloth(&bytes)
        } else {
            Vec::new()
        };
        let morphs = morph::read(&bytes);
        let part_ids = ids::ModelIds::of(path, &model);
        edit_glb(&glb, |doc, bin| {
            self.add_x2_extras(&model, &tags, doc);
            add_morph_targets(&model, &morphs, doc, bin);
            add_color_morph_streams(&model, doc, bin);
            add_model_ids(&model_ids, doc);
            add_cloth(&cloth, doc, bin);
            fill_texcoord_gaps(doc);
            add_ids(&model, &part_ids, doc);
        })
        .ok_or_else(|| Error::Model(format!("{path}: bad glTF from the export")))
    }

    fn add_x2_extras(&self, model: &ffx_phyre::Model, tags: &[morph::Tags], doc: &mut Value) {
        if let Some(mats) = doc.get_mut("materials").and_then(Value::as_array_mut) {
            for (m, src) in mats.iter_mut().zip(&model.materials) {
                let Some(fx) = src.effect.as_deref().and_then(|e| self.x2_effect_extras(e)) else {
                    continue;
                };
                if !m["extras"].is_object() {
                    m["extras"] = json!({});
                }
                if let (Some(extras), Some(add)) = (m["extras"].as_object_mut(), fx.as_object()) {
                    for (k, v) in add {
                        extras.insert(k.clone(), v.clone());
                    }
                }
            }
        }
        let texcoords = match doc.get_mut("meshes").and_then(Value::as_array_mut) {
            Some(meshes) => self.mesh_extras(model, None, tags, meshes),
            None => HashMap::new(),
        };
        if let Some(mats) = doc.get_mut("materials").and_then(Value::as_array_mut) {
            for (i, (t, c)) in texcoords {
                if let Some(m) = mats.get_mut(i).filter(|m| m["extras"].is_object()) {
                    m["extras"]["ffx_texcoords"] = t;
                    m["extras"]["ffx_colors"] = c;
                }
            }
        }
        if !doc["asset"].is_object() {
            doc["asset"] = json!({"version": "2.0"});
        }
        doc["asset"]["extras"] = json!({"ffx_import": FORMAT});
    }

    /// The archive's paths containing `needle` (lower case), sorted.
    #[must_use]
    pub fn list(&self, needle: &str) -> Vec<String> {
        let needle = needle.to_ascii_lowercase();
        let mut v: Vec<String> = self
            .archive
            .entries()
            .iter()
            .map(|e| e.path.to_ascii_lowercase())
            .filter(|p| p.contains(&needle))
            .collect();
        v.sort();
        v
    }

    /// Whether the archive holds `path`.
    #[must_use]
    pub fn has(&self, path: &str) -> bool {
        self.archive.find(path).is_some()
    }

    /// A file of the archive.
    ///
    /// # Errors
    /// When it is not there or cannot be read.
    pub fn read(&self, path: &str) -> Result<Vec<u8>> {
        let entry = self
            .archive
            .find(path)
            .ok_or_else(|| Error::Missing(path.to_string()))?;
        self.archive
            .read(entry)
            .map_err(|e| Error::Archive(format!("{path}: {e}")))
    }

    /// The developers' saves (`savesforviewer/1..110`) the archive holds:
    /// each one's number, the map and entrance its load jumps to (the save
    /// data block at `+0x40`: `+0xba`, `+0xb8`) and its scenario
    /// (`+0xbec`; ffx-rust's docs/harness.md, "Developer saves").
    #[must_use]
    pub fn dev_saves(&self) -> Vec<DevSave> {
        (1..=110u16)
            .filter_map(|n| {
                let b = self
                    .read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}"))
                    .ok()?;
                let u16_at = |o: usize| {
                    b.get(0x40 + o..0x40 + o + 2)
                        .map_or(0, |s| u16::from_le_bytes([s[0], s[1]]))
                };
                Some(DevSave {
                    number: n,
                    map: u16_at(0xba),
                    entrance: u16_at(0xb8),
                    scenario: u16_at(0xbec),
                })
            })
            .collect()
    }

    /// The Flash movie `name` (`chocobo.swf`, from
    /// `ffx_data/gamedata/ps3data/flash/`), parsed once; `None` when the
    /// archive lacks it or it does not parse.
    #[must_use]
    pub fn flash_movie(&self, name: &str) -> Option<std::sync::Arc<flash::Movie>> {
        let key = name.to_ascii_lowercase();
        let mut cache = self
            .flash
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        cache
            .entry(key.clone())
            .or_insert_with(|| {
                let data = self.read(&flash::movie_path(&key)).ok()?;
                flash::Movie::parse(&data).ok().map(std::sync::Arc::new)
            })
            .clone()
    }

    /// The game's character set for `language` (`us`, `jp`, `de`...; the
    /// archive's table), to decode the game's text
    /// (`ffx_text::Charset::decode`).
    ///
    /// # Errors
    /// An unknown language, or a missing or bad table.
    pub fn charset(&self, language: &str) -> Result<ffx_text::Charset> {
        let lang = ffx_text::Language::from_code(language)
            .ok_or_else(|| Error::Missing(format!("language {language}")))?;
        let path = lang.charset_path();
        let table = self.read(&path)?;
        ffx_text::Charset::from_table(&table, lang)
            .map_err(|_| Error::Model(format!("{path}: not a character table")))
    }

    /// The name of the battle command, item, monster ability, auto-ability or
    /// key item `id` (the menus' ids: `id >> 12` 2 an item, 3 a command, 4 and
    /// 6 a monster's, 8 an auto-ability, 0xa a key item (`important.bin`, lane
    /// B151); the low 12 bits the record) in `language`, encoded (the kernel
    /// tables' first string; docs/formats/kernel.md in ffx-rust); `None` for
    /// an id of another kind or without a record.
    #[must_use]
    pub fn kernel_name(&self, language: &str, id: u16) -> Option<Vec<u8>> {
        self.kernel_string(language, id, 0)
    }

    /// The help description of a kernel record `id` (string index 2,
    /// `NAME_HELP`'s `"description"`, lane B151) in `language`, encoded;
    /// `None` for an id of another kind or without a record.
    #[must_use]
    pub fn kernel_help(&self, language: &str, id: u16) -> Option<Vec<u8>> {
        self.kernel_string(language, id, 2)
    }

    /// The commands character `chr` (0..18) starts the game with: the six
    /// learned-command words of its kernel `ply_save.bin` record
    /// (`+0x3e..+0x4a`, little-endian `u16`s, bit `id & 0xfff` of the
    /// command `id`), as `MsGetSaveCommand` reads the live copy (lane B431).
    #[must_use]
    pub fn ply_save_learned(&self, chr: u8) -> Option<[u16; 6]> {
        if chr >= 18 {
            return None;
        }
        let t = self.kernel_table("us", "ply_save")?;
        let rec = t.record(u16::from(chr))?;
        if rec.len() < 0x4a {
            return None;
        }
        let mut out = [0u16; 6];
        for (i, slot) in out.iter_mut().enumerate() {
            let off = 0x3e + i * 2;
            *slot = u16::from_le_bytes([rec[off], rec[off + 1]]);
        }
        Some(out)
    }

    /// The commands the Sphere Grid teaches: every non-zero command of the
    /// kernel's `panel.bin` node kinds (record `+0x12`, the command
    /// `AbmapShowNodeMessage` names and activating the node learns), sorted
    /// and without repeats (lane B431 review). `None` without the table.
    #[must_use]
    pub fn grid_taught_commands(&self) -> Option<Vec<u16>> {
        let t = self.kernel_table("us", "panel")?;
        let mut out: Vec<u16> = t
            .ids()
            .filter_map(|k| t.record(k))
            .filter(|r| r.len() >= 0x14)
            .map(|r| u16::from_le_bytes([r[0x12], r[0x13]]))
            .filter(|&c| c != 0)
            .collect();
        out.sort_unstable();
        out.dedup();
        Some(out)
    }

    /// Initial Overdrive mode learning thresholds for character `chr` (0..18)
    /// from the kernel's `ply_save.bin` (`+0x60..+0x88`, 20 little-endian
    /// `u16`s, lane B162); `0xffff` means not learnable by counter.
    #[must_use]
    pub fn ply_save_limit_thresholds(&self, language: &str, chr: u8) -> Option<[u16; 20]> {
        if chr >= 18 {
            return None;
        }
        let t = self
            .kernel_table(language, "ply_save")
            .or_else(|| self.kernel_table("us", "ply_save"))?;
        let rec = t.record(u16::from(chr))?;
        if rec.len() < 0x88 {
            return None;
        }
        let mut out = [0xffffu16; 20];
        for (i, slot) in out.iter_mut().enumerate() {
            let off = 0x60 + i * 2;
            *slot = u16::from_le_bytes([rec[off], rec[off + 1]]);
        }
        Some(out)
    }

    fn kernel_string(&self, language: &str, id: u16, string_index: usize) -> Option<Vec<u8>> {
        let table = match id >> 12 {
            2 => "item",
            3 => "command",
            4 => "monmagic1",
            6 => "monmagic2",
            8 => "a_ability",
            0xa => "important",
            _ => return None,
        };
        let t = self.kernel_table(language, table)?;
        t.string(id & 0x0fff, string_index).map(<[u8]>::to_vec)
    }

    /// The kernel table `table` (`item`, `w_name`...) of `language`, read
    /// once; `None` without it.
    pub(crate) fn kernel_table(
        &self,
        language: &str,
        table: &str,
    ) -> Option<std::sync::Arc<ffx_kernel::Table>> {
        let lang = ffx_text::Language::from_code(language)?;
        let path = format!("{}{table}.bin", lang.kernel_dir());
        let mut cache = self
            .kernel
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        cache
            .entry(path.clone())
            .or_insert_with(|| {
                self.read(&path)
                    .ok()
                    .and_then(|b| ffx_kernel::Table::parse(&b).ok())
                    .map(std::sync::Arc::new)
            })
            .clone()
    }

    /// The name of a piece of gear in `language`, encoded, as
    /// `MsGetSaveWeaponName` gives it: `MsWeaponName(name, character,
    /// kana)` (`0x007a0c50`) on the gear's equipment record (`+0` the
    /// `w_name` record, chosen when the gear is made; `+4` its character,
    /// 0..6 the party): string `character` of the kernel's `w_name.bin`
    /// record `name & 0xfff`, or string `7 + character` (`+0x1c + 4 k`, the
    /// hiragana form) with `kana` (the config's hiragana bit, save
    /// `+0x3d0c` bit 3). A record outside the table is the first record,
    /// as `MsGetExcelData` gives it. `None` without the table.
    #[must_use]
    pub fn weapon_name(
        &self,
        language: &str,
        name: u16,
        character: u8,
        kana: bool,
    ) -> Option<Vec<u8>> {
        let t = self.kernel_table(language, "w_name")?;
        let id = name & 0x0fff;
        let id = if t.record(id).is_some() {
            id
        } else {
            t.ids().next()?
        };
        let field = usize::from(character) + if kana { 7 } else { 0 };
        t.string(id, field).map(<[u8]>::to_vec)
    }

    /// The 3D model id (`0x4000 | n`, e.g. `0x4001` = `w001`) of a piece of
    /// gear (weapon or armour) from the US kernel's `w_name.bin`, as
    /// [`weapon_model_of`] reads it (`+0x38 + 2 * character`, as
    /// `MsWeaponName` writes into equipment `+0xc`; lane B107). `None`
    /// without the table.
    #[must_use]
    pub fn weapon_model(&self, name: u16, character: u8) -> Option<u16> {
        weapon_model_of(self.kernel_table("us", "w_name")?.as_ref(), name, character)
    }

    /// The 2D menu icon index (sheet `0x3dc0`, `menu_us/d3d11/icon.dds.phyre`,
    /// 17 icons per row of 15 × 18 logical texels over 256 × 128) of an item
    /// (`0x2000..=0x2fff`) from the US kernel's `item.bin` byte `+0x14`
    /// (`MsGetRomItem` / `DrawCrossMenuIconItemName`, lane B121). `None` for
    /// non-item ids or without the table/record.
    #[must_use]
    pub fn item_icon(&self, id: u16) -> Option<u8> {
        if (id >> 12) != 2 {
            return None;
        }
        item_icon_of(self.kernel_table("us", "item")?.as_ref(), id)
    }

    /// Line `index` of the remaster's localisation kit for `language`
    /// (`LocalizationManager_getText`, `0x006db1f0`; `SaveDataGetLoc`):
    /// `FFX_Data/GameData/PS3Data/LocKit/FFX_LOC_KIT_PS3_<LANG>.BIN`
    /// (`LocalizationManager_readLocalizationKit`), lines ending at `\n`,
    /// `\r` dropped, past the last line the last one. The bytes as stored
    /// (the game's encoding for most lines); `None` without the file.
    #[must_use]
    pub fn loc_text(&self, language: &str, index: u32) -> Option<Vec<u8>> {
        let lang = ffx_text::Language::from_code(language)?;
        let path = format!(
            "ffx_data/gamedata/ps3data/lockit/ffx_loc_kit_ps3_{}.bin",
            lang.code()
        );
        let b = {
            let mut cache = self
                .lockit
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            cache
                .entry(path.clone())
                .or_insert_with(|| self.read(&path).ok().map(std::sync::Arc::new))
                .clone()?
        };
        Some(loc_line(&b, index))
    }

    /// The name of sphere grid node kind `kind` (a node's `+6`) in
    /// `language`, encoded: the first string of record `kind` of the
    /// kernel's `panel.bin` (`g_AbmapNodeKinds`, which `eiAbmLoad` loads for
    /// the grid); `None` without the table or the record.
    #[must_use]
    pub fn grid_node_name(&self, language: &str, kind: u16) -> Option<Vec<u8>> {
        let t = self.kernel_table(language, "panel")?;
        t.string(kind, 0).map(<[u8]>::to_vec)
    }

    /// The save list's place name `index` (a save's header `+0x18`,
    /// `AtelGetSaveDic`) in `language`, encoded: as `AtelGetSaveDicName`
    /// reads it (ffx-rust's `ffx-script` `atel_get_save_dic_name`) from the
    /// macro dictionary (`menu/macrodic.dcp`, 16 section offsets;
    /// `TOGetSaveDicAdrs` takes section 11, `+0x2c`): the section's first
    /// `u16` / 4 entries, entry `i` the text at the section plus its
    /// `u16` `2 i` (`2 i + 1` is the hiragana form), up to a 0; an index past
    /// the count gives entry 0. `None` without the file.
    #[must_use]
    pub fn place_name(&self, language: &str, index: u16) -> Option<Vec<u8>> {
        let lang = ffx_text::Language::from_code(language)?;
        let path = format!("ffx_ps2/ffx/master/new_{}pc/menu/macrodic.dcp", lang.code());
        let b = self.read(&path).ok()?;
        place_name_in(&b, index)
    }

    /// A material's texture as PNG: `path` as the model stores it (the
    /// glTF's `extras.ffx_textures`, e.g.
    /// `PS3Data/map/bsil/bsil00/tex/reflection3.dds`), face `face` (0 for a
    /// 2D texture, 0..6 for a cube map: D3D's +x, -x, +y, -y, +z, -z).
    /// `None` when the texture is missing or has no such face.
    #[must_use]
    pub fn texture_png(&self, path: &str, face: usize) -> Option<Vec<u8>> {
        let t = ffx_phyre::MaterialTexture {
            sampler: String::new(),
            path: path.to_string(),
        };
        let tex = ffx_phyre::Texture::parse(self.read(&t.archive_path()).ok()?).ok()?;
        tex.face_png(face)
    }

    /// A texture by the name the game holds at run time (an effect
    /// segment's, e.g. `../../../FFX_Data/GameData/PS3Data/map/bsil/bsil00/fp/tex/D3D11/x.dds.phyre`):
    /// its top level as PNG; `None` when it is not in the archive.
    #[must_use]
    pub fn runtime_texture_png(&self, name: &str) -> Option<Vec<u8>> {
        let lower = name.replace('\\', "/").to_ascii_lowercase();
        let at = lower.find("ffx_data/")?;
        let tex = ffx_phyre::Texture::parse(self.read(&lower[at..]).ok()?).ok()?;
        Some(tex.to_png())
    }

    /// A material's texture face as RGBA8 rows, top row first, as
    /// [`Importer::texture_png`] without the PNG: width, height, the
    /// texture's faces (6 for a cube map) and the pixels.
    #[must_use]
    pub fn texture_rgba(&self, path: &str, face: usize) -> Option<Pixels> {
        let t = ffx_phyre::MaterialTexture {
            sampler: String::new(),
            path: path.to_string(),
        };
        let tex = ffx_phyre::Texture::parse(self.read(&t.archive_path()).ok()?).ok()?;
        let rgba = tex.face_rgba(face)?;
        Some(Pixels {
            width: tex.width,
            height: tex.height,
            faces: tex.kind.faces(),
            rgba,
        })
    }

    /// A run-time texture's top level as RGBA8 rows, as
    /// [`Importer::runtime_texture_png`] without the PNG.
    #[must_use]
    pub fn runtime_texture_rgba(&self, name: &str) -> Option<Pixels> {
        let lower = name.replace('\\', "/").to_ascii_lowercase();
        let at = lower.find("ffx_data/")?;
        let tex = ffx_phyre::Texture::parse(self.read(&lower[at..]).ok()?).ok()?;
        Some(Pixels {
            width: tex.width,
            height: tex.height,
            faces: tex.kind.faces(),
            rgba: tex.to_rgba(),
        })
    }

    /// Whether the texture at `path` (as [`Importer::texture_png`]) is a cube map.
    #[must_use]
    pub fn texture_is_cube(&self, path: &str) -> bool {
        let t = ffx_phyre::MaterialTexture {
            sampler: String::new(),
            path: path.to_string(),
        };
        self.read(&t.archive_path())
            .ok()
            .and_then(|b| ffx_phyre::Texture::parse(b).ok())
            .is_some_and(|t| t.kind.faces() == 6)
    }

    /// Which of `names` a material's effect variant switches on
    /// (`extras.ffx_effect`, e.g.
    /// `PS3Data/Shaders/PhyrePrerenderedShader.fx#987968AD...`; the
    /// switches such as `MASK_DEPTH`, `ADDITIVE_BLENDING`;
    /// `PEffectVariant.m_switches`, read by [`Importer::effect_extras`]).
    /// Empty when the variant is not in the archive.
    #[must_use]
    pub fn effect_switches<'n>(&self, effect: &str, names: &[&'n str]) -> Vec<&'n str> {
        let Some(fx) = self.effect_extras(effect) else {
            return Vec::new();
        };
        names
            .iter()
            .filter(|n| fx["ffx_switches"].get(**n).is_some())
            .copied()
            .collect()
    }

    /// The extras of effect variant `effect` (a material's import id):
    /// [`effect::variant_extras`], read once; `None` when it is not in the
    /// archive or does not parse.
    #[must_use]
    pub fn effect_extras(&self, effect: &str) -> Option<Value> {
        let mut cache = self
            .effects
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        cache
            .entry(effect.to_ascii_lowercase())
            .or_insert_with(|| {
                let bytes = self.read(&effect::variant_path(effect)).ok()?;
                effect::variant_extras(bytes).ok()
            })
            .clone()
    }

    /// The stable part IDs ([`ids::ModelIds`]) of the model at `path`.
    ///
    /// # Errors
    /// When the model is missing or does not parse.
    pub fn model_ids(&self, path: &str) -> Result<ids::ModelIds> {
        let bytes = self.read(path)?;
        let model =
            ffx_phyre::Model::parse(&bytes).map_err(|e| Error::Model(format!("{path}: {e}")))?;
        Ok(ids::ModelIds::of(path, &model))
    }

    /// Which parts of the model at `path` sample which textures: per
    /// texture ID ([`ids::texture_id`]), its samplers and the part IDs
    /// whose segment's material (the instance's material set, else the
    /// segment's own) names it, in the model's order. Parsing only: no
    /// glTF, no pixels (the remaster's where-used index,
    /// docs/remaster-editor.md).
    ///
    /// # Errors
    /// When the model is missing or does not parse.
    pub fn texture_uses(&self, path: &str) -> Result<Vec<ids::TextureUse>> {
        let bytes = self.read(path)?;
        let model =
            ffx_phyre::Model::parse(&bytes).map_err(|e| Error::Model(format!("{path}: {e}")))?;
        Ok(ids::texture_uses(&model, &ids::ModelIds::of(path, &model)))
    }

    /// The model at `path` as a glTF binary with its base colour textures
    /// embedded (PNG), as stored (no axis change: see the module's doc),
    /// with gd-ffx's extras ([`Importer::add_extras`]).
    ///
    /// # Errors
    /// When the model is missing or does not parse.
    pub fn model_glb(&self, path: &str) -> Result<Vec<u8>> {
        self.model_glb_with(path, &[])
    }

    /// Extract a stock video by basename into the classic cache (not the game folder).
    ///
    /// # Errors
    /// The movie name is invalid, the archive cannot supply it, or the cache cannot be written.
    pub fn import_movie(&self, name: &str, cache: &Path) -> Result<PathBuf> {
        self.import_movie_watched(name, cache, &MovieRead::default())
    }

    /// As [`Importer::import_movie`], with `read` telling how far the
    /// archive's read has got: the movie is read one 64 KiB block at a time
    /// ([`Importer::read_movie`]), `done` counts its bytes, and a `cancel`
    /// set before the read or between two of its blocks ends it with
    /// [`Error::Cancelled`] (nothing is written to the cache): one the
    /// watcher set before the read began is not cleared. A movie already in
    /// the cache counts as read whole. The read itself is the same as
    /// [`Importer::read`]'s: each block is the archive's own.
    ///
    /// # Errors
    /// As [`Importer::import_movie`], or [`Error::Cancelled`].
    pub fn import_movie_watched(&self, name: &str, cache: &Path, read: &MovieRead) -> Result<PathBuf> {
        use std::sync::atomic::Ordering::Relaxed;
        let name = name.to_ascii_lowercase();
        let stem = name.strip_suffix(".webm").unwrap_or(&name);
        if stem.is_empty()
            || stem.len() > 64
            || !stem.bytes().all(|b| b.is_ascii_alphanumeric() || b == b'_')
        {
            return Err(Error::Missing(format!(
                "invalid movie name {name:?} (letters, digits and _ only)"
            )));
        }
        let name = format!("{stem}.webm");
        let out = cache.join("movies").join(&name);
        // `cancel` is not cleared here: the watcher may have told this read to end after its ask was
        // made known and before the read began (lane B226's review), and that one is honoured
        read.total.store(0, Relaxed);
        read.done.store(0, Relaxed);
        if out.is_file() && !out.is_symlink() {
            let len = std::fs::metadata(&out).map_or(0, |m| m.len());
            read.total.store(len, Relaxed);
            read.done.store(len, Relaxed);
            return Ok(out);
        }
        let bytes = self.read_movie(&format!("ffx_data/gamedata/ps3data/video/{name}"), read)?;
        let len = bytes.len() as u64;
        let complete = || {
            !out.is_symlink() && std::fs::metadata(&out).is_ok_and(|m| m.is_file() && m.len() == len)
        };
        write_atomic(&out, &bytes, complete)?;
        Ok(out)
    }

    /// A file of the archive a block at a time, for [`Importer::import_movie_watched`]:
    /// each block is read as an entry of its own (the offset, block index and
    /// size the archive lists for it), through [`ffx_vbf::Archive::read`], so
    /// `read.done` grows by one block at a time and `read.cancel` is honoured
    /// between two. The bytes are those of [`Importer::read`].
    ///
    /// # Errors
    /// When the file is not there or cannot be read, or the read was cancelled.
    fn read_movie(&self, path: &str, read: &MovieRead) -> Result<Vec<u8>> {
        use std::sync::atomic::Ordering::Relaxed;
        let entry = self
            .archive
            .find(path)
            .ok_or_else(|| Error::Missing(path.to_string()))?;
        let blocks = self
            .archive
            .blocks(entry)
            .map_err(|e| Error::Archive(format!("{path}: {e}")))?;
        read.total.store(entry.size, Relaxed);
        let mut out = Vec::with_capacity(usize::try_from(entry.size).unwrap_or(0));
        // the block as an entry of its own: the fields Archive::read reads
        let mut part = ffx_vbf::Entry {
            path_digest: entry.path_digest,
            path: entry.path.clone(),
            first_block: entry.first_block,
            unknown_04: entry.unknown_04,
            size: 0,
            offset: 0,
            path_offset: entry.path_offset,
        };
        for (n, block) in blocks.iter().enumerate() {
            if read.cancel.load(Relaxed) {
                return Err(Error::Cancelled(path.to_string()));
            }
            part.first_block = u32::try_from(block.index)
                .map_err(|_| Error::Archive(format!("{path}: block index overflow")))?;
            part.size = block.size as u64;
            part.offset = block.offset;
            let bytes = self
                .archive
                .read(&part)
                .map_err(|e| Error::Archive(format!("{path}: {e}")))?;
            out.extend_from_slice(&bytes);
            read.done
                .store(((n + 1) as u64 * ffx_vbf::BLOCK_SIZE as u64).min(entry.size), Relaxed);
        }
        Ok(out)
    }

    /// As [`Importer::model_glb`], with `animations` (glTF animations of the
    /// model's nodes: a character's motions, [`Importer::character_animations`]).
    ///
    /// # Errors
    /// As [`Importer::model_glb`].
    pub fn model_glb_with(
        &self,
        path: &str,
        animations: &[ffx_phyre::Animation],
    ) -> Result<Vec<u8>> {
        let bytes = self.read(path)?;
        let model =
            ffx_phyre::Model::parse(&bytes).map_err(|e| Error::Model(format!("{path}: {e}")))?;
        let mut pngs = self.encode_model_textures(&model);
        let glb = model.to_glb_with(
            false,
            |t| {
                pngs.entry(t.archive_path())
                    .or_insert_with_key(|p| self.encode_texture_png(p))
                    .clone()
            },
            animations,
        );
        // the morphing instances (map clusters only), the segments' model ids
        let tags = morph::tags(&bytes);
        let model_ids = segment_model_ids(&bytes);
        // a character's cloth segments (the PS2 model and piece the game's
        // cloth binds them to): characters only
        let cloth = if path.contains("/chr/") {
            segment_cloth(&bytes)
        } else {
            Vec::new()
        };
        let morphs = morph::read(&bytes);
        // the segment contexts' stream bindings (which UV set a water
        // shader's TEXCOORD4/6/7 read): only a map cluster has them
        let scene = ffx_scene::map::MapModel::parse(bytes).ok();
        let part_ids = ids::ModelIds::of(path, &model);
        edit_glb(&glb, |doc, bin| {
            self.add_extras(&model, scene.as_ref(), &tags, doc);
            add_morph_targets(&model, &morphs, doc, bin);
            add_color_morph_streams(&model, doc, bin);
            add_model_ids(&model_ids, doc);
            add_cloth(&cloth, doc, bin);
            fill_texcoord_gaps(doc);
            add_ids(&model, &part_ids, doc);
        })
        .ok_or_else(|| Error::Model(format!("{path}: bad glTF from the export")))
    }

    fn encode_texture_png(&self, archive_path: &str) -> Option<Vec<u8>> {
        let entry = self.archive.find(archive_path)?;
        let texture = ffx_phyre::Texture::parse(self.archive.read(entry).ok()?).ok()?;
        Some(texture.to_png())
    }

    /// Lane B95: decode and PNG-encode a model's unique textures in parallel (up to 4 threads total
    /// including the caller, bounded globally so concurrent character+map imports never oversubscribe)
    /// before `Model::to_glb_with` writes the `.glb`, producing byte-for-byte identical output.
    fn encode_model_textures(
        &self,
        model: &ffx_phyre::Model,
    ) -> HashMap<String, Option<Vec<u8>>> {
        use std::collections::HashSet;
        use std::sync::atomic::{AtomicUsize, Ordering};

        const MAX_GLOBAL_HELPERS: usize = 3;
        static ACTIVE_HELPERS: AtomicUsize = AtomicUsize::new(0);

        struct HelperGuard(usize);
        impl Drop for HelperGuard {
            fn drop(&mut self) {
                if self.0 > 0 {
                    ACTIVE_HELPERS.fetch_sub(self.0, Ordering::Release);
                }
            }
        }

        let mut unique: Vec<String> = Vec::new();
        let mut seen: HashSet<String> = HashSet::new();
        let mut add = |t: &ffx_phyre::MaterialTexture| {
            let p = t.archive_path();
            if seen.insert(p.clone()) {
                unique.push(p);
            }
        };
        for m in &model.materials {
            if let Some(t) = m.base_color() {
                add(t);
            }
            if let Some(t) = m.texture("NormalMapSampler") {
                add(t);
            }
            if let Some(t) = m.texture("EmissionMapSampler") {
                add(t);
            }
        }
        if unique.len() < 4 {
            return unique
                .into_iter()
                .map(|p| {
                    let png = self.encode_texture_png(&p);
                    (p, png)
                })
                .collect();
        }
        let desired_helpers = std::thread::available_parallelism()
            .map_or(1, std::num::NonZeroUsize::get)
            .clamp(1, 4)
            - 1;
        let mut helpers = 0;
        for _ in 0..desired_helpers {
            let mut cur = ACTIVE_HELPERS.load(Ordering::Acquire);
            while cur < MAX_GLOBAL_HELPERS {
                match ACTIVE_HELPERS.compare_exchange_weak(
                    cur,
                    cur + 1,
                    Ordering::AcqRel,
                    Ordering::Acquire,
                ) {
                    Ok(_) => {
                        helpers += 1;
                        break;
                    }
                    Err(actual) => cur = actual,
                }
            }
            if cur >= MAX_GLOBAL_HELPERS {
                break;
            }
        }
        let _guard = HelperGuard(helpers);
        if helpers == 0 {
            return unique
                .into_iter()
                .map(|p| {
                    let png = self.encode_texture_png(&p);
                    (p, png)
                })
                .collect();
        }
        let next = AtomicUsize::new(0);
        let run_worker = || {
            let mut local = Vec::new();
            loop {
                let i = next.fetch_add(1, Ordering::Relaxed);
                let Some(p) = unique.get(i) else { break };
                local.push((i, self.encode_texture_png(p)));
            }
            local
        };
        let mut out: HashMap<String, Option<Vec<u8>>> = HashMap::with_capacity(unique.len());
        std::thread::scope(|s| {
            let handles: Vec<_> = (0..helpers).map(|_| s.spawn(run_worker)).collect();
            for (i, png) in run_worker() {
                out.insert(unique[i].clone(), png);
            }
            for handle in handles {
                if let Ok(entries) = handle.join() {
                    for (i, png) in entries {
                        out.insert(unique[i].clone(), png);
                    }
                }
            }
        });
        out
    }

    /// Adds to the export's JSON what gd-ffx draws the model with:
    /// - each material's effect variant states ([`Importer::effect_extras`]:
    ///   `ffx_switches`, `ffx_passes`, `ffx_inputs`), merged into its
    ///   `extras` (glTF material `i` is the model's material `i`);
    /// - each mesh's instance's `m_render_order` (`extras.ffx_render_order`;
    ///   the export writes one mesh per instance with drawable segments, in
    ///   instance order, named as the instance) and its `m_DObjKind` when not
    ///   0 (`extras.ffx_dobj_kind`; 1 sorts first,
    ///   `MorphManager_registerClusterMorphs` `0x006aca10`);
    /// - per material, which of the primitive's `TEXCOORD_n` each of its
    ///   vertex program's `TEXCOORD` inputs reads (`extras.ffx_texcoords`,
    ///   e.g. `{"TEXCOORD0": 0, "TEXCOORD6": 1}`), from the first primitive
    ///   drawn with it ([`texcoord_sources`]); the material's other
    ///   primitives get their `TEXCOORD_n` attributes re-pointed so the same
    ///   numbers hold for them ([`align_texcoords`]); likewise which `COLOR_n`
    ///   each `COLOR` input reads (`extras.ffx_colors`);
    /// - each mesh's instance (`extras.ffx_instance`, its index among the
    ///   cluster's `PMeshInstance`s) and the instance's morph fields
    ///   ([`morph::Tags`]: `ffx_obj_id`, and when not 0 `ffx_anim_ct`,
    ///   `ffx_mime_ct`, `ffx_dobj_flag`);
    /// - [`FORMAT`] as `asset.extras.ffx_import`.
    fn add_extras(
        &self,
        model: &ffx_phyre::Model,
        scene: Option<&ffx_scene::map::MapModel>,
        tags: &[morph::Tags],
        doc: &mut Value,
    ) {
        if let Some(mats) = doc.get_mut("materials").and_then(Value::as_array_mut) {
            for (m, src) in mats.iter_mut().zip(&model.materials) {
                let Some(fx) = src.effect.as_deref().and_then(|e| self.effect_extras(e)) else {
                    continue;
                };
                if !m["extras"].is_object() {
                    m["extras"] = json!({});
                }
                if let (Some(extras), Some(add)) = (m["extras"].as_object_mut(), fx.as_object()) {
                    for (k, v) in add {
                        extras.insert(k.clone(), v.clone());
                    }
                }
            }
        }
        let texcoords = match doc.get_mut("meshes").and_then(Value::as_array_mut) {
            Some(meshes) => self.mesh_extras(model, scene, tags, meshes),
            None => HashMap::new(),
        };
        if let (Some(mats), Some(sc)) = (
            doc.get_mut("materials").and_then(Value::as_array_mut),
            scene,
        ) {
            add_wraps(model, sc, mats);
        }
        if let Some(mats) = doc.get_mut("materials").and_then(Value::as_array_mut) {
            for (i, (t, c)) in texcoords {
                if let Some(m) = mats.get_mut(i).filter(|m| m["extras"].is_object()) {
                    m["extras"]["ffx_texcoords"] = t;
                    m["extras"]["ffx_colors"] = c;
                }
            }
        }
        if !doc["asset"].is_object() {
            doc["asset"] = json!({"version": "2.0"});
        }
        doc["asset"]["extras"] = json!({"ffx_import": FORMAT});
    }

    /// Each mesh's instance, render order, `DObj` kind and morph fields into
    /// its `extras` (see [`Importer::add_extras`]); returns each material's
    /// [`texcoord_sources`] for its `TEXCOORD` and `COLOR` inputs, from the
    /// first primitive drawn with it.
    fn mesh_extras(
        &self,
        model: &ffx_phyre::Model,
        scene: Option<&ffx_scene::map::MapModel>,
        tags: &[morph::Tags],
        meshes: &mut [Value],
    ) -> HashMap<usize, (Value, Value)> {
        let mut texcoords: HashMap<usize, (Value, Value)> = HashMap::new();
        let mut next = 0;
        for mesh in meshes.iter_mut() {
            let Some(name) = mesh.get("name").and_then(Value::as_str).map(str::to_owned) else {
                continue;
            };
            let mesh_segments: Vec<u64> = mesh["extras"]["ffx_segments"]
                .as_array()
                .map(|a| a.iter().filter_map(Value::as_u64).collect())
                .unwrap_or_default();
            // the next instance of that name whose segments hold the mesh's
            let found = model.instances[next.min(model.instances.len())..]
                .iter()
                .position(|inst| {
                    inst.name == name
                        && mesh_segments
                            .iter()
                            .all(|&s| inst.segments.iter().any(|&(x, _)| x as u64 == s))
                })
                .map(|k| next + k);
            let Some(i) = found else {
                continue;
            };
            next = i + 1;
            mesh["extras"]["ffx_instance"] = json!(i);
            if let Some(t) = tags.get(i) {
                mesh["extras"]["ffx_obj_id"] = json!(t.obj_id);
                for (k, v) in [
                    ("ffx_anim_ct", i64::from(t.anim_ct)),
                    ("ffx_mime_ct", i64::from(t.mime_ct)),
                    ("ffx_dobj_flag", i64::from(t.dobj_flag)),
                ] {
                    if v != 0 {
                        mesh["extras"][k] = json!(v);
                    }
                }
            }
            if let Some(b) = model.instances[i].bounds {
                mesh["extras"]["ffx_render_order"] = json!(b.render_order);
            }
            // m_DObjKind 1: the game puts the bounds in the first sort class at map init
            if let Some(si) = scene
                .and_then(|sc| sc.instances.get(i))
                .filter(|si| si.name == model.instances[i].name && si.dobj_kind != 0)
            {
                mesh["extras"]["ffx_dobj_kind"] = json!(si.dobj_kind);
            }
            let Some(prims) = mesh["primitives"].as_array_mut() else {
                continue;
            };
            for p in prims {
                let (Some(seg), Some(mat)) =
                    (p["extras"]["ffx_segment"].as_u64(), p["material"].as_u64())
                else {
                    continue;
                };
                let (Ok(seg), Ok(mat)) = (usize::try_from(seg), usize::try_from(mat)) else {
                    continue;
                };
                let Some(fx) = model
                    .materials
                    .get(mat)
                    .and_then(|m| m.effect.as_deref())
                    .and_then(|e| self.effect_extras(e))
                else {
                    continue;
                };
                let bindings = scene
                    .and_then(|sc| sc.instances.get(i))
                    .filter(|si| si.name == model.instances[i].name)
                    .and_then(|si| {
                        let k = si.segments.iter().position(|&x| x == seg)?;
                        si.contexts.get(k)
                    })
                    .map_or(&[][..], Vec::as_slice);
                let sets = |key: &str| -> Vec<u64> {
                    p["extras"][key]
                        .as_array()
                        .map(|a| a.iter().filter_map(Value::as_u64).collect())
                        .unwrap_or_default()
                };
                let uvs = texcoord_sources(&fx, bindings, &sets("ffx_uv_sets"), "TEXCOORD");
                if let Some((first, _)) = texcoords.get(&mat) {
                    // the material's numbers come from its first primitive: this one's
                    // streams follow them (bsil06's ground shares materials between
                    // instances whose bound UV stream sits at TEXCOORD_1 and TEXCOORD_0)
                    if let Some(attrs) = p["attributes"].as_object_mut() {
                        align_texcoords(attrs, first, &uvs);
                    }
                    continue;
                }
                texcoords.insert(
                    mat,
                    (
                        uvs,
                        texcoord_sources(&fx, bindings, &sets("ffx_color_sets"), "COLOR"),
                    ),
                );
            }
        }
        texcoords
    }

    /// Writes the model at `path` to `out` (made with its folders) unless
    /// `out` is there already; returns `out`.
    ///
    /// # Errors
    /// As [`Importer::model_glb`], and writing.
    pub fn import(&self, path: &str, out: &Path) -> Result<PathBuf> {
        if out.is_file() && glb_format(out) == Some(FORMAT) {
            return Ok(out.to_path_buf());
        }
        let glb = self.model_glb(path)?;
        write_glb(out, &glb)?;
        Ok(out.to_path_buf())
    }

    /// The map model of `level` imported under `cache`
    /// (`<cache>/map/<map>.glb`).
    ///
    /// # Errors
    /// When `level` names no map, [`Error::None`] when it is a map of 2D
    /// layers only ([`Importer::map_layers_model`]), or as
    /// [`Importer::import`].
    pub fn import_map(&self, level: &str, cache: &Path) -> Result<PathBuf> {
        let path = map_model_path(level).ok_or_else(|| Error::Missing(level.to_string()))?;
        if !self.has(&path) && self.map_layers_model(level).is_some() {
            return Err(Error::None(format!("{level} has 2D layers only")));
        }
        let name = file_stem(&path);
        match self.import(&path, &cache.join("map").join(format!("{name}.glb"))) {
            Err(Error::Model(e)) if e.contains("no PMeshSegment") => Err(Error::None(format!(
                "{level}'s 3D model has no drawable meshes"
            ))),
            Ok(glb) => {
                // lane B19: the map's texture animations, beside the model
                self.write_texture_animations(&path, &glb);
                Ok(glb)
            }
            r => r,
        }
    }

    /// Map number `map`'s event name (`bsil0200` for map `0x14`): entry
    /// `map` of `event/header/eventid.bin` ([`exits::event_names`]); `None`
    /// past the table or without it.
    #[must_use]
    pub fn event_name(&self, map: u16) -> Option<String> {
        let names = self.events.get_or_init(|| {
            self.list("/event/header/eventid.bin")
                .first()
                .and_then(|p| self.read(p).ok())
                .map(|f| exits::event_names(&f))
                .unwrap_or_default()
        });
        names
            .get(usize::from(map))
            .filter(|n| !n.is_empty())
            .cloned()
    }

    /// Lane B614: each entrance's map index in map `map`'s own event script ([`maps::entrance_maps`]); empty without
    /// the event, its script or its table.
    #[must_use]
    pub fn room_entrances(&self, map: u16) -> Vec<u16> {
        let Some(name) = self.event_name(map).map(|n| n.to_ascii_lowercase()) else {
            return Vec::new();
        };
        let Some(area) = name.get(..2) else {
            return Vec::new();
        };
        self.read(&format!("ffx_ps2/ffx/master/jppc/event/obj/{area}/{name}/{name}.ebp"))
            .ok()
            .and_then(|b| maps::entrance_maps(&b))
            .unwrap_or_default()
    }

    /// The maps (and entrances) map `map`'s event script jumps to with
    /// constant arguments ([`exits::exits`]): where the player most likely
    /// goes next. Empty without the event or its script.
    #[must_use]
    pub fn map_exits(&self, map: u16) -> Vec<(u16, u8)> {
        let Some(name) = self.event_name(map) else {
            return Vec::new();
        };
        let file = format!("/{name}.ebp");
        let Some(path) = self.list(&file).into_iter().find(|p| p.ends_with(&file)) else {
            return Vec::new();
        };
        self.read(&path)
            .ok()
            .and_then(|b| ffx_script::Container::parse(b).ok())
            .map(|c| exits::exits(&c.script))
            .unwrap_or_default()
    }

    /// The archive path of `level`'s map model ([`map_model_path`]) when
    /// the archive has it.
    #[must_use]
    pub fn map_model(&self, level: &str) -> Option<String> {
        map_model_path(level).filter(|p| self.has(p))
    }

    /// The archive path of `level`'s 2D layers when it has them:
    /// `.../map/<area>/<map>/2d/mdl/d3d11/<map>.dae.phyre`, with the
    /// textures in `2d/tex/`. The meshes `scene<s>layer<l>` hold each layer
    /// as a quad in PS2 screen pixels (x, y; 512 x 448) at its depth (z);
    /// ffx-rust's docs/formats/scene-maps.md, "How the game draws the 2D
    /// layers". Maps of 2D layers only (`ptkl14`, `mihn03`, `kami01`...)
    /// have no 3D model; 3D maps may have them too (`bsil00`).
    #[must_use]
    pub fn map_layers_model(&self, level: &str) -> Option<String> {
        let path = map_model_path(level)?.replacen("/mdl/d3d11/", "/2d/mdl/d3d11/", 1);
        self.has(&path).then_some(path)
    }

    /// `level`'s 2D layers ([`Importer::map_layers_model`]) imported under
    /// `cache` (`<cache>/map2d/<map>.glb`).
    ///
    /// # Errors
    /// When `level` names no map, [`Error::None`] when it has no 2D
    /// layers, or as [`Importer::import`].
    pub fn import_map_layers(&self, level: &str, cache: &Path) -> Result<PathBuf> {
        map_model_path(level).ok_or_else(|| Error::Missing(level.to_string()))?;
        let path = self
            .map_layers_model(level)
            .ok_or_else(|| Error::None(format!("{level} has no 2D layers")))?;
        let name = file_stem(&path);
        match self.import(&path, &cache.join("map2d").join(format!("{name}.glb"))) {
            // a 2D model without meshes (`znkd06`)
            Err(Error::Model(e)) if e.contains("no PMeshSegment") => {
                Err(Error::None(format!("{level}'s 2D model has no layers")))
            }
            Ok(glb) => {
                // lane B19: the layers' texture animations, beside the model
                self.write_texture_animations(&path, &glb);
                Ok(glb)
            }
            r => r,
        }
    }

    /// The character model `model` imported under `cache`
    /// (`<cache>/chr/<model>.glb`). Names prefixed with `x2_` import from the
    /// sibling `data/FFX2_Data.vbf` archive.
    ///
    /// # Errors
    /// When `model` names no character, or as [`Importer::import`].
    pub fn import_character(&self, model: &str, cache: &Path) -> Result<PathBuf> {
        let trimmed = model.trim().to_ascii_lowercase();
        if let Some(x2_name) = trimmed.strip_prefix("x2_") {
            let path =
                x2_character_model_path(x2_name).ok_or_else(|| Error::Missing(model.to_string()))?;
            let out = cache.join("chr").join(format!("{trimmed}.glb"));
            if !out.is_file() || glb_format(&out) != Some(FORMAT) {
                let glb = none_without_meshes(self.x2_model_glb(&path), || {
                    format!("{model} has no drawable meshes")
                })?;
                write_glb(&out, &glb)?;
            }
            self.write_x2_rig_map(&trimmed, x2_name, &out);
            return Ok(out);
        }
        let path = character_model_path(model).ok_or_else(|| Error::Missing(model.to_string()))?;
        let name = file_stem(&path);
        match none_without_meshes(
            self.import(&path, &cache.join("chr").join(format!("{name}.glb"))),
            || format!("{model} has no drawable meshes"),
        ) {
            Ok(glb) => {
                // lane B156: canonical rig map, beside the classic character model
                self.write_rig_map(&name, &glb);
                // lane B324: character texture animations (eyes, tears, mouths, glowing parts)
                self.write_char_texture_animations(&path, &glb);
                Ok(glb)
            }
            r => r,
        }
    }
}

/// Which glTF `TEXCOORD_n` of a primitive each `TEXCOORD` input of a
/// material's vertex program reads, as `{"TEXCOORD4": n, ...}` (with
/// `prefix` `COLOR`: which `COLOR_n` each `COLOR` input reads): the
/// game binds an input to the segment's stream of its render type whose
/// `m_streamSet` the instance's segment context names for it
/// (`PMeshInstanceSegmentStreamBinding.m_inputSet`; the water's
/// `TEXCOORD4/6/7`), else to the first such stream (ffx-rust's
/// `ffx_scene::build::vertex_inputs`). The export writes a segment's UV
/// streams as `TEXCOORD_0..` with their sets in `ffx_uv_sets` (`sets`;
/// empty: every set 0).
fn texcoord_sources(
    fx: &Value,
    bindings: &[ffx_scene::map::StreamBinding],
    sets: &[u64],
    prefix: &str,
) -> Value {
    let mut out = serde_json::Map::new();
    let names = fx["ffx_inputs"].as_array().cloned().unwrap_or_default();
    let types = fx["ffx_input_types"]
        .as_array()
        .cloned()
        .unwrap_or_default();
    for (name, ty) in names.iter().zip(&types) {
        let (Some(name), Some(ty)) = (name.as_str(), ty.as_str()) else {
            continue;
        };
        let Some(index) = name.strip_prefix(prefix).and_then(|i| i.parse::<u8>().ok()) else {
            continue;
        };
        let set = bindings
            .iter()
            .find(|b| b.render_type == ty && b.index == index)
            .map(|b| u64::from(b.input_set));
        let k = match set {
            Some(set) if sets.is_empty() => (set == 0).then_some(0),
            Some(set) => sets.iter().position(|&s| s == set),
            None => Some(0),
        };
        if let Some(k) = k {
            out.insert(name.to_owned(), json!(k));
        }
    }
    Value::Object(out)
}

/// Re-points a primitive's `TEXCOORD_n` attributes so that each `TEXCOORD`
/// input reads, at the number its material says (`material`, the
/// material's `ffx_texcoords` from its first primitive), the stream this
/// primitive's own bindings give it (`own`, [`texcoord_sources`] for this
/// primitive): `TEXCOORD_<material[input]>` takes the accessor of
/// `TEXCOORD_<own[input]>`. Accessors are shared, nothing is copied.
fn align_texcoords(attrs: &mut serde_json::Map<String, Value>, material: &Value, own: &Value) {
    let (Some(material), Some(own)) = (material.as_object(), own.as_object()) else {
        return;
    };
    let before = attrs.clone();
    for (input, at) in material {
        let (Some(at), Some(from)) = (at.as_u64(), own.get(input).and_then(Value::as_u64)) else {
            continue;
        };
        if at == from {
            continue;
        }
        if let Some(acc) = before.get(&format!("TEXCOORD_{from}")) {
            attrs.insert(format!("TEXCOORD_{at}"), acc.clone());
        }
    }
    // glTF numbers a primitive's sets from 0 without gaps
    let mut k = 0;
    while !attrs.contains_key(&format!("TEXCOORD_{k}")) {
        let Some(acc) = (k + 1..8).find_map(|j| attrs.get(&format!("TEXCOORD_{j}")).cloned())
        else {
            break;
        };
        attrs.insert(format!("TEXCOORD_{k}"), acc);
        k += 1;
    }
}

/// glTFast stops at the first missing UV set. Fill gaps after adding the
/// packed colour and cloth streams, keeping the real accessor indices intact.
/// Alias an existing accessor: the padding needs no additional vertex data.
fn fill_texcoord_gaps(doc: &mut Value) {
    const SETS: [&str; 8] = [
        "TEXCOORD_0",
        "TEXCOORD_1",
        "TEXCOORD_2",
        "TEXCOORD_3",
        "TEXCOORD_4",
        "TEXCOORD_5",
        "TEXCOORD_6",
        "TEXCOORD_7",
    ];
    let Some(meshes) = doc["meshes"].as_array_mut() else {
        return;
    };
    for mesh in meshes {
        let Some(primitives) = mesh["primitives"].as_array_mut() else {
            continue;
        };
        for primitive in primitives {
            let Some(attrs) = primitive["attributes"].as_object_mut() else {
                continue;
            };
            let Some(last) = SETS.iter().rposition(|key| attrs.contains_key(*key)) else {
                continue;
            };
            let padding = attrs.get(SETS[0]).unwrap_or(&attrs[SETS[last]]).clone();
            for &key in &SETS[..last] {
                if !attrs.contains_key(key) {
                    attrs.insert(key.to_owned(), padding.clone());
                }
            }
        }
    }
}

/// Each material's sampler address modes ([`sampler_wraps`]) into its
/// `extras.ffx_wrap`.
fn add_wraps(model: &ffx_phyre::Model, sc: &ffx_scene::map::MapModel, mats: &mut [Value]) {
    // the scene reader's material list is not the model's (more entries, another
    // order): the same material by its effect and textures
    let key = |effect: &str, mut tex: Vec<String>| {
        tex.sort();
        (effect.to_ascii_lowercase(), tex)
    };
    let mut by_key: HashMap<(String, Vec<String>), &ffx_scene::map::Material> = HashMap::new();
    for sm in &sc.materials {
        let tex = sm
            .textures
            .iter()
            .map(|t| t.import.to_ascii_lowercase())
            .collect();
        by_key.entry(key(&sm.effect, tex)).or_insert(sm);
    }
    for (m, src) in mats.iter_mut().zip(&model.materials) {
        let tex = src
            .textures
            .iter()
            .map(|t| t.path.to_ascii_lowercase())
            .collect();
        let Some(sm) = by_key.get(&key(src.effect.as_deref().unwrap_or(""), tex)) else {
            continue;
        };
        let wrap = sampler_wraps(src, sm);
        if m["extras"].is_object() && !wrap.is_empty() {
            m["extras"]["ffx_wrap"] = Value::Object(wrap);
        }
    }
}

/// Each texture sampler's address modes (u, v) as the game creates its
/// sampler state (`PSamplerStateD3D11` `0x0058ab10`: 1 wrap, 3 border, 4
/// mirror, else clamp; ffx-rust's `ffx_scene::build::sampler_desc`):
/// `{"TextureSampler": ["WRAP", "CLAMP"], ...}`. A texture and its sampler
/// state share the material's slot offset.
fn sampler_wraps(
    m: &ffx_phyre::Material,
    sm: &ffx_scene::map::Material,
) -> serde_json::Map<String, Value> {
    let name = |w: u8| match w {
        1 => "WRAP",
        3 => "BORDER",
        4 => "MIRROR",
        _ => "CLAMP",
    };
    let mut out = serde_json::Map::new();
    for t in &m.textures {
        let Some(r) = sm
            .textures
            .iter()
            .find(|r| r.import.eq_ignore_ascii_case(&t.path))
        else {
            continue;
        };
        if let Some((_, st)) = sm.samplers.iter().find(|(o, _)| *o == r.offset) {
            out.insert(
                t.sampler.clone(),
                json!([name(st.wrap[0]), name(st.wrap[1])]),
            );
        }
    }
    out
}

/// A glTF binary's JSON chunk: its offset range in `glb`.
fn glb_json_range(glb: &[u8]) -> Option<std::ops::Range<usize>> {
    if glb.get(0..4)? != b"glTF" || glb.get(16..20)? != b"JSON" {
        return None;
    }
    let len = u32::from_le_bytes(glb.get(12..16)?.try_into().ok()?) as usize;
    (20 + len <= glb.len()).then_some(20..20 + len)
}

/// `glb` with its JSON chunk and binary chunk changed by `edit` (which may
/// append to the binary data; `buffers[0].byteLength` follows it).
fn edit_glb(glb: &[u8], edit: impl FnOnce(&mut Value, &mut Vec<u8>)) -> Option<Vec<u8>> {
    let r = glb_json_range(glb)?;
    let mut doc: Value = serde_json::from_slice(&glb[r.clone()]).ok()?;
    // the binary chunk: length, "BIN\0", data
    let mut bin = match glb.get(r.end..r.end + 8) {
        Some(h) if &h[4..8] == b"BIN\0" => {
            let len = u32::from_le_bytes(h[0..4].try_into().ok()?) as usize;
            glb.get(r.end + 8..r.end + 8 + len)?.to_vec()
        }
        _ => Vec::new(),
    };
    let had_bin = !bin.is_empty();
    edit(&mut doc, &mut bin);
    while !bin.len().is_multiple_of(4) {
        bin.push(0);
    }
    if had_bin || !bin.is_empty() {
        doc["buffers"] = json!([{"byteLength": bin.len()}]);
    }
    let mut text = serde_json::to_vec(&doc).ok()?;
    while !text.len().is_multiple_of(4) {
        text.push(b' ');
    }
    let total = 20 + text.len() + if bin.is_empty() { 0 } else { 8 + bin.len() };
    let mut out = Vec::with_capacity(total);
    out.extend(b"glTF");
    out.extend(2u32.to_le_bytes());
    out.extend(u32::try_from(total).ok()?.to_le_bytes());
    out.extend(u32::try_from(text.len()).ok()?.to_le_bytes());
    out.extend(b"JSON");
    out.extend(&text);
    if !bin.is_empty() {
        out.extend(u32::try_from(bin.len()).ok()?.to_le_bytes());
        out.extend(b"BIN\0");
        out.extend(&bin);
    }
    Some(out)
}

/// Appends `bytes` to the binary chunk as a buffer view and an accessor
/// (`accessor`'s fields plus the view); returns the accessor's index.
fn push_accessor(doc: &mut Value, bin: &mut Vec<u8>, bytes: &[u8], mut accessor: Value) -> usize {
    while !bin.len().is_multiple_of(4) {
        bin.push(0);
    }
    if !doc["bufferViews"].is_array() {
        doc["bufferViews"] = json!([]);
    }
    if !doc["accessors"].is_array() {
        doc["accessors"] = json!([]);
    }
    let views = doc["bufferViews"].as_array_mut().expect("an array");
    views.push(
        json!({"buffer": 0, "byteOffset": bin.len(), "byteLength": bytes.len(), "target": 34962}),
    );
    accessor["bufferView"] = json!(views.len() - 1);
    bin.extend_from_slice(bytes);
    let accessors = doc["accessors"].as_array_mut().expect("an array");
    accessors.push(accessor);
    accessors.len() - 1
}

/// A float accessor's bytes, count and per-component bounds.
fn float_accessor<const N: usize>(values: &[[f32; N]]) -> (Vec<u8>, Value) {
    let mut min = [f32::INFINITY; N];
    let mut max = [f32::NEG_INFINITY; N];
    for v in values {
        for k in 0..N {
            min[k] = min[k].min(v[k]);
            max[k] = max[k].max(v[k]);
        }
    }
    let bytes = values
        .iter()
        .flatten()
        .flat_map(|f| f.to_le_bytes())
        .collect();
    let ty = match N {
        2 => "VEC2",
        3 => "VEC3",
        _ => "VEC4",
    };
    (
        bytes,
        json!({"componentType": 5126, "count": values.len(), "type": ty, "min": min.as_slice(), "max": max.as_slice()}),
    )
}

/// The position morphs ([`morph::read`]) as glTF morph targets on the
/// meshes of their instances (`extras.ffx_instance`): the game's vertices
/// are `in0 (1 - w) + in1 w` (docs/importer.md, "Morphing meshes"). Where
/// the stored `Vertex` stream is `in0` (every map seen), one target
/// `in1 - in0` with weight `w`; otherwise two, `in0 - stored` and
/// `in1 - stored`, with weights `1 - w`, `w` (`extras.ffx_morph_targets`
/// 2). A mesh with a segment not covered is left as it is.
#[allow(clippy::many_single_char_names)] // glTF indices
fn add_morph_targets(
    model: &ffx_phyre::Model,
    morphs: &[morph::InstanceMorph],
    doc: &mut Value,
    bin: &mut Vec<u8>,
) {
    let mesh_count = doc["meshes"].as_array().map_or(0, Vec::len);
    for mi in 0..mesh_count {
        let Some(i) = doc["meshes"][mi]["extras"]["ffx_instance"].as_u64() else {
            continue;
        };
        let Some(mo) = morphs.iter().find(|m| m.instance as u64 == i) else {
            continue;
        };
        let Some(inst) = usize::try_from(i).ok().and_then(|i| model.instances.get(i)) else {
            continue;
        };
        // per primitive: its targets (relative positions)
        let prims = doc["meshes"][mi]["primitives"]
            .as_array()
            .cloned()
            .unwrap_or_default();
        let mut per_prim: Vec<Vec<Vec<[f32; 3]>>> = Vec::new();
        for p in &prims {
            let Some(s) = p["extras"]["ffx_segment"]
                .as_u64()
                .and_then(|s| usize::try_from(s).ok())
            else {
                break;
            };
            let Some(k) = inst.segments.iter().position(|&(x, _)| x == s) else {
                break;
            };
            let (Some(sm), Some(seg)) =
                (mo.segments.iter().find(|x| x.k == k), model.segments.get(s))
            else {
                break;
            };
            let (Some(a), Some(b)) = (sm.inputs.first(), sm.inputs.get(1)) else {
                break;
            };
            let n = seg.positions.len();
            if a.width != 3 || b.width != 3 || a.values.len() != n * 3 || b.values.len() != n * 3 {
                break;
            }
            let at = |x: &morph::Input, v: usize| {
                [x.values[3 * v], x.values[3 * v + 1], x.values[3 * v + 2]]
            };
            let same = (0..n).all(|v| {
                let (p, q) = (seg.positions[v], at(a, v));
                (0..3).all(|c| (p[c] - q[c]).abs() <= 1e-6)
            });
            let sub = |x: [f32; 3], y: [f32; 3]| [x[0] - y[0], x[1] - y[1], x[2] - y[2]];
            per_prim.push(if same {
                vec![(0..n).map(|v| sub(at(b, v), at(a, v))).collect()]
            } else {
                vec![
                    (0..n).map(|v| sub(at(a, v), seg.positions[v])).collect(),
                    (0..n).map(|v| sub(at(b, v), seg.positions[v])).collect(),
                ]
            });
        }
        if per_prim.len() != prims.len() || per_prim.is_empty() {
            continue;
        }
        // glTF: every primitive of a mesh has the same number of targets
        let count = per_prim.iter().map(Vec::len).max().unwrap_or(1);
        for (pi, targets) in per_prim.into_iter().enumerate() {
            let targets = if targets.len() == count {
                targets
            } else {
                // in0 is the stored stream here: target 0 is zero, target 1 the delta
                let n = targets[0].len();
                vec![vec![[0.0; 3]; n], targets[0].clone()]
            };
            let mut list = Vec::new();
            for t in &targets {
                let (bytes, acc) = float_accessor(t);
                let a = push_accessor(doc, bin, &bytes, acc);
                list.push(json!({"POSITION": a}));
            }
            doc["meshes"][mi]["primitives"][pi]["targets"] = json!(list);
        }
        let mesh = &mut doc["meshes"][mi];
        if count == 1 {
            mesh["weights"] = json!([0.0]);
            mesh["extras"]["targetNames"] = json!(["morph"]);
        } else {
            mesh["weights"] = json!([1.0, 0.0]);
            mesh["extras"]["targetNames"] = json!(["morph_in0", "morph_in1"]);
        }
        mesh["extras"]["ffx_morph_targets"] = json!(count);
    }
}

/// The stable part IDs ([`ids`]) into the export's JSON: `extras.ffx_id` on
/// glTF node 0 (the model), on each `PNode`'s node (glTF node `1 + n`), on
/// each instance's mesh and its node (the instance, `#<node>/*`) and on each
/// primitive (its part, `#<node>/<k>`: `k` the segment's place in the
/// instance's list); `extras.ffx_texture_ids` on each material (sampler to
/// texture ID); `asset.extras.ffx_model`. Run after [`Importer::add_extras`]
/// (which finds each mesh's instance, `ffx_instance`).
fn add_ids(model: &ffx_phyre::Model, part_ids: &ids::ModelIds, doc: &mut Value) {
    if let Some(mats) = doc.get_mut("materials").and_then(Value::as_array_mut) {
        for (m, src) in mats.iter_mut().zip(&model.materials) {
            if src.textures.is_empty() {
                continue;
            }
            if !m["extras"].is_object() {
                m["extras"] = json!({});
            }
            let texture_ids: serde_json::Map<String, Value> = src
                .textures
                .iter()
                .map(|t| (t.sampler.clone(), json!(ids::texture_id(&t.path))))
                .collect();
            m["extras"]["ffx_texture_ids"] = Value::Object(texture_ids);
        }
    }
    let mut mesh_ids: Vec<Option<String>> = Vec::new();
    if let Some(meshes) = doc.get_mut("meshes").and_then(Value::as_array_mut) {
        for mesh in meshes.iter_mut() {
            // the mesh of a model without instances holds every segment once
            let instance = if model.instances.is_empty() {
                Some(0)
            } else {
                mesh["extras"]["ffx_instance"]
                    .as_u64()
                    .and_then(|i| usize::try_from(i).ok())
            };
            let Some(i) = instance.filter(|&i| i < part_ids.instances.len()) else {
                mesh_ids.push(None);
                continue;
            };
            let id = part_ids.instances[i].clone();
            if !mesh["extras"].is_object() {
                mesh["extras"] = json!({});
            }
            mesh["extras"]["ffx_id"] = json!(id);
            mesh_ids.push(Some(id));
            let segments: Vec<usize> = model
                .instances
                .get(i)
                .map(|inst| inst.segments.iter().map(|&(s, _)| s).collect())
                .unwrap_or_default();
            let mut used = vec![false; segments.len()];
            for p in mesh["primitives"].as_array_mut().into_iter().flatten() {
                let Some(s) = p["extras"]["ffx_segment"]
                    .as_u64()
                    .and_then(|s| usize::try_from(s).ok())
                else {
                    continue;
                };
                let k = if model.instances.is_empty() {
                    Some(s)
                } else {
                    let k = (0..segments.len()).find(|&k| !used[k] && segments[k] == s);
                    if let Some(k) = k {
                        used[k] = true;
                    }
                    k
                };
                if let Some(part) = k.and_then(|k| part_ids.parts[i].get(k)) {
                    p["extras"]["ffx_id"] = json!(part);
                }
            }
        }
    }
    if let Some(nodes) = doc.get_mut("nodes").and_then(Value::as_array_mut) {
        for (j, node) in nodes.iter_mut().enumerate() {
            let id = if j == 0 {
                Some(part_ids.model.clone())
            } else if let Some(m) = node.get("mesh").and_then(Value::as_u64) {
                usize::try_from(m)
                    .ok()
                    .and_then(|m| mesh_ids.get(m).cloned().flatten())
            } else {
                part_ids.nodes.get(j - 1).cloned()
            };
            if let Some(id) = id {
                if !node["extras"].is_object() {
                    node["extras"] = json!({});
                }
                node["extras"]["ffx_id"] = json!(id);
            }
        }
    }
    if doc["asset"]["extras"].is_object() {
        doc["asset"]["extras"]["ffx_model"] = json!(part_ids.model);
    }
}

/// Each `PMeshSegment`'s model id (`+0x18`, a word; the segments are
/// `0x6c` bytes): the model a character's unskinned mesh belongs to,
/// which `graphicCharacterInstanceSetWorldMatrixByMdlID` (`0x0063c430`)
/// places at the model's base element (ffx-rust's `ffx-graphic`
/// `character_set_world_matrix_by_mdl_id`). Empty for other layouts.
fn segment_model_ids(bytes: &[u8]) -> Vec<u32> {
    let Ok(c) = ffx_phyre::cluster::Cluster::parse(bytes) else {
        return Vec::new();
    };
    let Some(l) = c.list("PMeshSegment").filter(|l| l.object_size() == 0x6c) else {
        return Vec::new();
    };
    (0..l.count)
        .map_while(|i| {
            let o = l.object(i) + 0x18;
            Some(u32::from_le_bytes(bytes.get(o..o + 4)?.try_into().ok()?))
        })
        .collect()
}

/// Each primitive's segment's model id ([`segment_model_ids`]) as
/// `extras.ffx_model_id`, and each mesh's (its first primitive's) as the
/// mesh's `extras.ffx_model_id`.
fn add_model_ids(ids: &[u32], doc: &mut Value) {
    let Some(meshes) = doc["meshes"].as_array_mut() else {
        return;
    };
    for mesh in meshes {
        let mut first = None;
        if let Some(prims) = mesh["primitives"].as_array_mut() {
            for p in prims {
                let id = p["extras"]["ffx_segment"]
                    .as_u64()
                    .and_then(|s| usize::try_from(s).ok())
                    .and_then(|s| ids.get(s));
                if let Some(&id) = id {
                    p["extras"]["ffx_model_id"] = json!(id);
                    first.get_or_insert(id);
                }
            }
        }
        if let Some(id) = first {
            mesh["extras"]["ffx_model_id"] = json!(id);
        }
    }
}

/// Each `PMeshSegment`'s PS2 model and piece (`+0x20`, `+0x24`, the low
/// words, as ffx-rust's `ffx_host::cloth` reads them): a segment the game's
/// cloth moves has both other than `0xffff` (`Sg_ClothPlaceAnchors` binds
/// its vertices to PS2 sub-mesh `piece % 100` of that model; ffx-rust's
/// docs/state-api.md, "Cloth"). `None` for the others; empty for other
/// layouts.
fn segment_cloth(bytes: &[u8]) -> Vec<Option<(u16, u16)>> {
    let Ok(c) = ffx_phyre::cluster::Cluster::parse(bytes) else {
        return Vec::new();
    };
    let Some(l) = c.list("PMeshSegment").filter(|l| l.object_size() == 0x6c) else {
        return Vec::new();
    };
    let word = |at: usize| Some(u16::from_le_bytes(bytes.get(at..at + 2)?.try_into().ok()?));
    (0..l.count)
        .map(|i| {
            let seg = l.object(i);
            match (word(seg + 0x20), word(seg + 0x24)) {
                (Some(model), Some(piece)) if model != 0xffff && piece != 0xffff => {
                    Some((model, piece))
                }
                _ => None,
            }
        })
        .collect()
}

/// The cloth segments ([`segment_cloth`]) of each mesh (one per instance):
/// each such primitive gets `extras.ffx_cloth` = `[model, piece, first,
/// count, texcoord]` and a vertex number attribute: the mesh's cloth
/// vertices numbered in primitive order (`first` the primitive's first,
/// `count` its vertices, its vertex `k` numbered `first + k`), written as
/// `TEXCOORD_<texcoord>` (`[first + k, 0]`), the first `TEXCOORD_n` from 2
/// the primitive does not have (Godot's glTF loader reads `TEXCOORD_2` and
/// up as its `CUSTOM0..3` channels, two to a channel, in order). The
/// frontend finds the game's cloth vertex `k` (`ffx_host::cloth`, in the
/// segment's vertex order, which the export keeps) by that number whatever
/// order and sharing Godot's loader gives the vertices. The mesh gets
/// `extras.ffx_cloth_vertices`, its cloth vertices in all.
fn add_cloth(cloth: &[Option<(u16, u16)>], doc: &mut Value, bin: &mut Vec<u8>) {
    if cloth.iter().all(Option::is_none) {
        return;
    }
    let mesh_count = doc["meshes"].as_array().map_or(0, Vec::len);
    for mi in 0..mesh_count {
        let prim_count = doc["meshes"][mi]["primitives"]
            .as_array()
            .map_or(0, Vec::len);
        let mut first: u64 = 0;
        for pi in 0..prim_count {
            let p = &doc["meshes"][mi]["primitives"][pi];
            let Some(Some((model, piece))) = p["extras"]["ffx_segment"]
                .as_u64()
                .and_then(|s| usize::try_from(s).ok())
                .and_then(|s| cloth.get(s))
                .copied()
            else {
                continue;
            };
            let Some(count) = p["attributes"]["POSITION"]
                .as_u64()
                .and_then(|a| doc["accessors"][usize::try_from(a).ok()?]["count"].as_u64())
            else {
                continue;
            };
            let Some(texcoord) =
                (2..8).find(|n| p["attributes"].get(format!("TEXCOORD_{n}")).is_none())
            else {
                continue;
            };
            #[allow(clippy::cast_precision_loss)] // vertex numbers below 2^24
            let numbers: Vec<[f32; 2]> = (first..first + count).map(|k| [k as f32, 0.0]).collect();
            let (bytes, acc) = float_accessor(&numbers);
            let a = push_accessor(doc, bin, &bytes, acc);
            let p = &mut doc["meshes"][mi]["primitives"][pi];
            p["attributes"][format!("TEXCOORD_{texcoord}")] = json!(a);
            p["extras"]["ffx_cloth"] = json!([model, piece, first, count, texcoord]);
            first += count;
        }
        if first > 0 {
            doc["meshes"][mi]["extras"]["ffx_cloth_vertices"] = json!(first);
        }
    }
}

/// For materials of a vertex colour morph (`VERTEX_COLOR_MORPH`: the vertex
/// program's colour is `COLOR0 + w (COLOR1 - COLOR0)`), the `COLOR_n` that
/// `COLOR1` reads (the material's `ffx_colors`) as two float pairs,
/// `TEXCOORD_2` (r, g) and `TEXCOORD_3` (b, a): Godot imports no `COLOR_1`
/// but reads those as its `CUSTOM0`.
#[allow(clippy::many_single_char_names)] // glTF indices
fn add_color_morph_streams(model: &ffx_phyre::Model, doc: &mut Value, bin: &mut Vec<u8>) {
    let Some(mats) = doc["materials"].as_array() else {
        return;
    };
    let second: Vec<Option<u64>> = mats
        .iter()
        .map(|m| {
            let x = &m["extras"];
            x["ffx_switches"]
                .get("VERTEX_COLOR_MORPH")
                .map(|_| x["ffx_colors"]["COLOR1"].as_u64().unwrap_or(1))
        })
        .collect();
    let mesh_count = doc["meshes"].as_array().map_or(0, Vec::len);
    for mi in 0..mesh_count {
        let prim_count = doc["meshes"][mi]["primitives"]
            .as_array()
            .map_or(0, Vec::len);
        for pi in 0..prim_count {
            let p = &doc["meshes"][mi]["primitives"][pi];
            let (Some(mat), Some(s)) =
                (p["material"].as_u64(), p["extras"]["ffx_segment"].as_u64())
            else {
                continue;
            };
            let Some(Some(k)) = usize::try_from(mat).ok().and_then(|m| second.get(m)) else {
                continue;
            };
            if p["attributes"].get("TEXCOORD_2").is_some() {
                continue;
            }
            let Some(seg) = usize::try_from(s).ok().and_then(|s| model.segments.get(s)) else {
                continue;
            };
            let colors = match *k {
                0 => &seg.colors,
                k => match usize::try_from(k - 1)
                    .ok()
                    .and_then(|k| seg.extra_colors.get(k))
                {
                    Some(c) => c,
                    None => continue,
                },
            };
            if colors.len() != seg.positions.len() || colors.is_empty() {
                continue;
            }
            let f = |c: u8| f32::from(c) / 255.0;
            let rg: Vec<[f32; 2]> = colors.iter().map(|c| [f(c[0]), f(c[1])]).collect();
            let ba: Vec<[f32; 2]> = colors.iter().map(|c| [f(c[2]), f(c[3])]).collect();
            let (bytes, acc) = float_accessor(&rg);
            let a = push_accessor(doc, bin, &bytes, acc);
            let (bytes, acc) = float_accessor(&ba);
            let b = push_accessor(doc, bin, &bytes, acc);
            let p = &mut doc["meshes"][mi]["primitives"][pi];
            p["attributes"]["TEXCOORD_2"] = json!(a);
            p["attributes"]["TEXCOORD_3"] = json!(b);
        }
    }
}

/// The importer format (`asset.extras.ffx_import`) of the `.glb` at
/// `path`; `None` for an older import or an unreadable file.
pub(crate) fn glb_format(path: &Path) -> Option<u64> {
    use std::io::Read;
    let mut f = std::fs::File::open(path).ok()?;
    let mut head = [0u8; 20];
    f.read_exact(&mut head).ok()?;
    if &head[0..4] != b"glTF" || &head[16..20] != b"JSON" {
        return None;
    }
    let len = u32::from_le_bytes(head[12..16].try_into().ok()?) as usize;
    let mut text = vec![0u8; len];
    f.read_exact(&mut text).ok()?;
    let doc: Value = serde_json::from_slice(&text).ok()?;
    doc["asset"]["extras"]["ffx_import"].as_u64()
}

/// `.../<name>.dae.phyre`'s name.
fn file_stem(path: &str) -> String {
    let file = path.rsplit('/').next().unwrap_or(path);
    file.strip_suffix(".dae.phyre").unwrap_or(file).to_string()
}

/// A texture face's pixels ([`Importer::texture_rgba`]).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Pixels {
    pub width: u32,
    pub height: u32,
    /// The texture's faces (1, or 6 for a cube map).
    pub faces: usize,
    /// RGBA8 rows, top row first.
    pub rgba: Vec<u8>,
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn write_atomic_publishes_whole_files_under_their_own_part_name() {
        let dir = std::env::temp_dir().join(format!("ffx-import-atomic-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let out = dir.join("movies").join("synthetic.webm");
        write_atomic(&out, b"0123", || false).unwrap();
        assert_eq!(std::fs::read(&out).unwrap(), b"0123");
        let names: Vec<String> = std::fs::read_dir(dir.join("movies"))
            .unwrap()
            .map(|e| e.unwrap().file_name().to_string_lossy().into_owned())
            .collect();
        assert_eq!(names, ["synthetic.webm"], "no part file left behind");
        write_atomic(&out, b"4567", || false).unwrap();
        assert_eq!(std::fs::read(&out).unwrap(), b"4567");
        let _ = std::fs::remove_dir_all(&dir);
    }

    /// On the player's game (skips without `FFX_GAME_DIR`; lane B226): a stock movie read block by
    /// block is the whole movie, its count of bytes grows a block at a time to the movie's size, a
    /// cancelled read writes nothing, and a movie already in the cache counts as read whole.
    #[test]
    fn a_stock_movie_is_read_block_by_block_and_can_be_stopped() {
        use std::sync::atomic::Ordering::Relaxed;
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::a_stock_movie_is_read_block_by_block_and_can_be_stopped",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let name = imp
            .list("ps3data/video/")
            .into_iter()
            .find(|p| {
                std::path::Path::new(p)
                    .extension()
                    .is_some_and(|ext| ext.eq_ignore_ascii_case("webm"))
            })
            .expect("the archive holds stock movies");
        let stem = name.rsplit('/').next().unwrap();
        let path = format!("ffx_data/gamedata/ps3data/video/{stem}");
        let whole = imp.read(&path).unwrap();
        let dir = std::env::temp_dir().join(format!("ffx-import-movie-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let out = dir.join("movies").join(stem);
        // cancelled before its first block: nothing is read into the cache
        let stopped = MovieRead::default();
        stopped.cancel.store(true, Relaxed);
        assert!(matches!(
            imp.import_movie_watched(stem, &dir, &stopped),
            Err(Error::Cancelled(_))
        ));
        assert!(!out.exists(), "a stopped read leaves no file");
        assert_eq!(stopped.done.load(Relaxed), 0);
        // the whole movie, its bytes the same as Importer::read's
        let read = MovieRead::default();
        let got = imp.import_movie_watched(stem, &dir, &read).unwrap();
        assert_eq!(got, out);
        assert_eq!(std::fs::read(&out).unwrap(), whole);
        assert_eq!(read.total.load(Relaxed), whole.len() as u64);
        assert_eq!(read.done.load(Relaxed), whole.len() as u64);
        // in the cache: read whole at once
        let again = MovieRead::default();
        imp.import_movie_watched(stem, &dir, &again).unwrap();
        assert_eq!(again.done.load(Relaxed), whole.len() as u64);
        assert_eq!(again.total.load(Relaxed), whole.len() as u64);
        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn level_names_as_map_models() {
        assert_eq!(
            map_model_path("/map/znkd/znkd06/").as_deref(),
            Some("ffx_data/gamedata/ps3data/map/znkd/znkd06/mdl/d3d11/znkd06.dae.phyre")
        );
        assert_eq!(
            map_model_path("bsil0000").as_deref(),
            Some("ffx_data/gamedata/ps3data/map/bsil/bsil00/mdl/d3d11/bsil00.dae.phyre")
        );
        assert_eq!(
            map_model_path("/btlmap/cdsp/cdsp00_a/").as_deref(),
            Some("ffx_data/gamedata/ps3data/btlmap/cdsp/cdsp00_a/mdl/d3d11/cdsp00_a.dae.phyre")
        );
        assert_eq!(map_model_path(""), None);
        assert_eq!(map_model_path("/map/../x/"), None);
    }

    #[test]
    fn character_names_as_models() {
        assert_eq!(
            character_model_path("c001").as_deref(),
            Some("ffx_data/gamedata/ps3data/chr/pc/c001/mdl/d3d11/c001.dae.phyre")
        );
        assert_eq!(
            character_model_path("w041").as_deref(),
            Some("ffx_data/gamedata/ps3data/chr/wep/w041/mdl/d3d11/w041.dae.phyre")
        );
        assert_eq!(character_model_path("x001"), None);
        assert_eq!(character_model_path("c0/1"), None);
        assert_eq!(
            x2_character_model_path("c001").as_deref(),
            Some("ffx-2_data/gamedata/ps3data/chr/pc/c001/mdl/d3d11/c001.dae.phyre")
        );
        assert_eq!(
            x2_character_model_path("c026").as_deref(),
            Some("ffx-2_data/gamedata/ps3data/chr/pc/c026/mdl/d3d11/c026.dae.phyre")
        );
        assert_eq!(x2_character_model_path("x001"), None);
        assert_eq!(
            chars::x2_chr_path("c026").as_deref(),
            Some("ffx_ps2/ffx2/master/jppc/chr/pc/c026/mdl/c026.chr")
        );
        assert!(x2_disabled_flag(Some("1")));
        assert!(x2_disabled_flag(Some("true")));
        assert!(x2_disabled_flag(Some("YES")));
        assert!(!x2_disabled_flag(Some("0")));
        assert!(!x2_disabled_flag(Some("")));
        assert!(!x2_disabled_flag(None));
    }

    #[test]
    fn x2_default_models_import_rig_points_cloth_and_idle() {
        let Some(dir) = crate::test_support::game_dir("x2_default_models_import_rig_points_cloth_and_idle") else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        if !imp.has_x2_archive() {
            return;
        }
        let cache = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../.scratch")
            .join(format!("ffx-import-test-x2-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&cache);
        for (model, min_cloth) in [
            ("x2_c001", 6usize),
            ("x2_c026", 11),
            ("x2_c201", 6),
            ("x2_c202", 13),
        ] {
            let glb = imp.import_character(model, &cache).unwrap();
            let raw = std::fs::read(&glb).unwrap();
            assert_eq!(&raw[0..4], b"glTF", "{model} must export a valid GLB");
            let rig_file = glb.with_extension("rig.json");
            let rig_text = std::fs::read_to_string(&rig_file).unwrap();
            let rig_val: Value = serde_json::from_str(&rig_text).unwrap();
            assert_eq!(rig_val["kind"].as_str(), Some("person"), "{model}");
            let rig_bones = rig_val["bones"].as_array().expect("rig bones array");
            assert!(
                rig_bones.len() >= 23,
                "{model} needs >=23 canonical bones (including split-pelvis Pelvis), got {}",
                rig_bones.len()
            );
            let hips_el = rig_bones
                .iter()
                .find(|b| b["name"].as_str() == Some("Hips"))
                .and_then(|b| b["element"].as_u64())
                .unwrap_or_else(|| panic!("{model} missing Hips"));
            let pelvis_el = rig_bones
                .iter()
                .find(|b| b["name"].as_str() == Some("Pelvis"))
                .and_then(|b| b["element"].as_u64())
                .unwrap_or_else(|| panic!("{model} missing Pelvis"));
            assert_ne!(hips_el, pelvis_el, "{model} Hips and Pelvis must be distinct split branches");
            if model == "x2_c202" {
                assert_eq!(hips_el, 34, "x2_c202 Hips must sit on the upper spine branch (e34)");
                assert_eq!(pelvis_el, 5, "x2_c202 Pelvis must sit on the lower leg branch (e5)");
            }
            assert!(
                rig_val["chains"]
                    .as_array()
                    .is_some_and(|cs| cs.iter().any(|c| c["name"].as_str().is_some_and(|n| n.starts_with("Cloth")))),
                "{model} expected Cloth.* chain(s) in rig.json"
            );
            let pts = imp.character_points(model);
            assert!(pts.iter().any(|p| p.id == 0x0e), "{model} missing weapon point 0x0e");
            assert!(pts.iter().any(|p| p.id == 0x0f), "{model} missing armour point 0x0f");
            let cloth = imp.character_cloth_params(model);
            assert!(
                cloth.len() >= min_cloth,
                "{model} expected >={min_cloth} cloth strands, got {}",
                cloth.len()
            );
        }
        for model in ["x2_c001", "x2_c026"] {
            let idle = imp.battle_idle(model).expect("x2 battle idle");
            let clip = imp
                .motion_clip(model, idle)
                .expect("x2 battle idle clip");
            assert!(clip.frames > 1 && clip.bones > 100, "{model} bad idle clip");
        }
        let _ = std::fs::remove_dir_all(&cache);
    }

    fn glb_json(glb: &[u8]) -> Value {
        serde_json::from_slice(&glb[glb_json_range(glb).unwrap()]).unwrap()
    }

    #[test]
    fn texcoord_inputs_follow_the_stream_bindings() {
        let fx = json!({
            "ffx_inputs": ["POSITION0", "TEXCOORD0", "TEXCOORD6", "TEXCOORD7"],
            "ffx_input_types": ["Vertex", "ST", "ST", "ST"],
        });
        let bind = |index, input_set| ffx_scene::map::StreamBinding {
            render_type: "ST".into(),
            name: String::new(),
            index,
            input_set,
        };
        // TEXCOORD7 bound to stream set 1, the primitive's second UV set; the others unbound
        let t = texcoord_sources(&fx, &[bind(7, 1)], &[0, 1], "TEXCOORD");
        assert_eq!(t, json!({"TEXCOORD0": 0, "TEXCOORD6": 0, "TEXCOORD7": 1}));
        // a set the primitive does not have: left out
        let t = texcoord_sources(&fx, &[bind(6, 2)], &[0, 1], "TEXCOORD");
        assert_eq!(t, json!({"TEXCOORD0": 0, "TEXCOORD7": 0}));
    }

    #[test]
    fn texcoords_follow_the_material_on_its_other_primitives() {
        // the material's first primitive reads TEXCOORD0 at TEXCOORD_1; this one has
        // its bound stream at TEXCOORD_0 (one UV stream, set 1)
        let mut attrs = json!({"POSITION": 0, "TEXCOORD_0": 5})
            .as_object()
            .unwrap()
            .clone();
        align_texcoords(
            &mut attrs,
            &json!({"TEXCOORD0": 1}),
            &json!({"TEXCOORD0": 0}),
        );
        assert_eq!(
            Value::Object(attrs),
            json!({"POSITION": 0, "TEXCOORD_0": 5, "TEXCOORD_1": 5})
        );
        // the other way: the material reads TEXCOORD_0, this primitive's stream is its second
        let mut attrs = json!({"TEXCOORD_0": 5, "TEXCOORD_1": 6})
            .as_object()
            .unwrap()
            .clone();
        align_texcoords(
            &mut attrs,
            &json!({"TEXCOORD0": 0}),
            &json!({"TEXCOORD0": 1}),
        );
        assert_eq!(
            Value::Object(attrs),
            json!({"TEXCOORD_0": 6, "TEXCOORD_1": 6})
        );
        // the same numbers: nothing changes
        let mut attrs = json!({"TEXCOORD_0": 5, "TEXCOORD_1": 6})
            .as_object()
            .unwrap()
            .clone();
        align_texcoords(
            &mut attrs,
            &json!({"TEXCOORD0": 0, "TEXCOORD7": 1}),
            &json!({"TEXCOORD0": 0, "TEXCOORD7": 1}),
        );
        assert_eq!(
            Value::Object(attrs),
            json!({"TEXCOORD_0": 5, "TEXCOORD_1": 6})
        );
    }

    #[test]
    fn glb_json_edits_keep_the_binary_chunk() {
        let mut glb = b"glTF".to_vec();
        let text = br#"{"asset":{"version":"2.0"}}  "#;
        let bin = [1u8, 2, 3, 4];
        let total = 20 + text.len() + 8 + bin.len();
        glb.extend(2u32.to_le_bytes());
        glb.extend(u32::try_from(total).unwrap().to_le_bytes());
        glb.extend(u32::try_from(text.len()).unwrap().to_le_bytes());
        glb.extend(b"JSON");
        glb.extend(text);
        glb.extend(4u32.to_le_bytes());
        glb.extend(b"BIN\0");
        glb.extend(bin);
        let out = edit_glb(&glb, |d, _| {
            d["asset"]["extras"] = json!({"ffx_import": FORMAT});
        })
        .unwrap();
        assert_eq!(glb_json(&out)["asset"]["extras"]["ffx_import"], FORMAT);
        assert_eq!(&out[out.len() - 12..], &glb[glb.len() - 12..]);
        let declared = u32::from_le_bytes(out[8..12].try_into().unwrap()) as usize;
        assert_eq!(declared, out.len());
        // appended data: a view after the old bytes, the buffer's length follows
        let out = edit_glb(&glb, |d, b| {
            push_accessor(d, b, &[5, 6, 7, 8, 9, 10, 11, 12], json!({"count": 2}));
        })
        .unwrap();
        let doc = glb_json(&out);
        assert_eq!(doc["bufferViews"][0]["byteOffset"], 4);
        assert_eq!(doc["accessors"][0]["bufferView"], 0);
        assert_eq!(doc["buffers"][0]["byteLength"], 12);
        assert_eq!(
            &out[out.len() - 12..],
            &[1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]
        );
    }

    /// The cloth segments' primitives get their PS2 model and piece, their
    /// first vertex number among the mesh's cloth vertices and a vertex
    /// number attribute on the first free `TEXCOORD_n` from 2; the others
    /// are left as they are.
    #[test]
    fn numbers_the_cloth_vertices() {
        let mut doc = json!({
            "accessors": [{"count": 3}, {"count": 2}, {"count": 4}],
            "meshes": [{"primitives": [
                {"attributes": {"POSITION": 0, "TEXCOORD_0": 0}, "extras": {"ffx_segment": 0}},
                {"attributes": {"POSITION": 1}, "extras": {"ffx_segment": 1}},
                {"attributes": {"POSITION": 2, "TEXCOORD_2": 0}, "extras": {"ffx_segment": 2}},
            ]}],
        });
        let mut bin = Vec::new();
        add_cloth(&[Some((0, 1)), None, Some((1, 102))], &mut doc, &mut bin);
        let prims = &doc["meshes"][0]["primitives"];
        assert_eq!(prims[0]["extras"]["ffx_cloth"], json!([0, 1, 0, 3, 2]));
        assert!(prims[1]["extras"].get("ffx_cloth").is_none());
        assert!(prims[1]["attributes"].get("TEXCOORD_2").is_none());
        assert_eq!(prims[2]["extras"]["ffx_cloth"], json!([1, 102, 3, 4, 3]));
        assert_eq!(doc["meshes"][0]["extras"]["ffx_cloth_vertices"], 7);
        // the second cloth primitive's numbers: 3..7 as (k, 0) floats
        let acc = &doc["accessors"]
            [usize::try_from(prims[2]["attributes"]["TEXCOORD_3"].as_u64().unwrap()).unwrap()];
        assert_eq!(acc["count"], 4);
        assert_eq!(acc["type"], "VEC2");
        let view =
            &doc["bufferViews"][usize::try_from(acc["bufferView"].as_u64().unwrap()).unwrap()];
        let at = usize::try_from(view["byteOffset"].as_u64().unwrap()).unwrap();
        let f = |i: usize| f32::from_le_bytes(bin[at + 4 * i..at + 4 * i + 4].try_into().unwrap());
        assert_eq!([f(0), f(1), f(2), f(6)], [3.0, 0.0, 4.0, 6.0]);
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): the beach's
    /// event (map `0x46`, `bsil0000`) walks off to map `0x14` (`bsil0200`,
    /// `Native_MapChange(20)` on its exit line; ffx-rust's docs/harness.md).
    #[test]
    fn the_beach_exits_to_the_next_map() {
        let Some(dir) = crate::test_support::game_dir("ffx_import::the_beach_exits_to_the_next_map")
        else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        assert_eq!(imp.event_name(0x46).as_deref(), Some("bsil0000"));
        assert_eq!(imp.event_name(0x14).as_deref(), Some("bsil0200"));
        let exits = imp.map_exits(0x46);
        assert!(exits.iter().any(|&(m, _)| m == 0x14), "{exits:x?}");
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): Besaid's birds
    /// (objects 18..32, display objects the scripts fly) are position morphs
    /// whose base is the stored mesh; their mesh gets one morph target and
    /// the instance's fields.
    #[test]
    fn exports_the_morphing_meshes() {
        let Some(dir) = crate::test_support::game_dir("ffx_import::exports_the_morphing_meshes")
        else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let path = imp.map_model("/map/bsil/bsil00/").unwrap();
        let bytes = imp.read(&path).unwrap();
        let morphs = morph::read(&bytes);
        assert_eq!(morphs.len(), 22);
        assert!(morphs.iter().all(|m| m.modifier == "Morph23"));
        let tags = morph::tags(&bytes);
        assert_eq!(tags[7].obj_id, 18);
        assert_eq!(tags[7].mime_ct, 1);
        let doc = glb_json(&imp.model_glb(&path).unwrap());
        let bird = doc["meshes"]
            .as_array()
            .unwrap()
            .iter()
            .find(|m| m["name"] == "FBXASC0498_0Shape")
            .unwrap();
        assert_eq!(bird["extras"]["ffx_obj_id"], 18);
        assert_eq!(bird["extras"]["ffx_mime_ct"], 1);
        assert_eq!(bird["extras"]["ffx_morph_targets"], 1);
        assert_eq!(bird["weights"], json!([0.0]));
        let target = &bird["primitives"][0]["targets"][0]["POSITION"];
        let acc = &doc["accessors"][usize::try_from(target.as_u64().unwrap()).unwrap()];
        assert_eq!(acc["count"], 96);
        // Tidus's cloth (ffx-rust's docs/state-api.md, "Cloth": model 0
        // pieces 0, 1, 2 and model 1 pieces 1, 2; 68, 28, 22, 16 and 64
        // vertices), all in his one mesh
        let path = character_model_path("c001").unwrap();
        let doc = glb_json(&imp.model_glb(&path).unwrap());
        let mut cloth: Vec<(u64, u64, u64)> = doc["meshes"][0]["primitives"]
            .as_array()
            .unwrap()
            .iter()
            .filter_map(|p| {
                let c = p["extras"]["ffx_cloth"].as_array()?;
                Some((c[0].as_u64()?, c[1].as_u64()?, c[3].as_u64()?))
            })
            .collect();
        cloth.sort_unstable();
        assert_eq!(
            cloth,
            [(0, 0, 68), (0, 1, 28), (0, 2, 22), (1, 1, 16), (1, 2, 64)]
        );
        assert_eq!(doc["meshes"][0]["extras"]["ffx_cloth_vertices"], 198);
        // the save sphere's three unskinned parts: models 0, 1, 2 (MeshNode0..2)
        let path = character_model_path("f001").unwrap();
        let doc = glb_json(&imp.model_glb(&path).unwrap());
        let ids: Vec<(String, Value)> = doc["meshes"]
            .as_array()
            .unwrap()
            .iter()
            .map(|m| {
                (
                    m["name"].as_str().unwrap().to_owned(),
                    m["extras"]["ffx_model_id"].clone(),
                )
            })
            .collect();
        assert_eq!(
            ids,
            [
                ("MeshNode0Shape".to_owned(), json!(0)),
                ("MeshNode1Shape".to_owned(), json!(1)),
                ("MeshNode2Shape".to_owned(), json!(2))
            ]
        );
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): Besaid beach's
    /// stable part IDs on the glTF nodes, meshes, primitives and materials,
    /// the same on a second export.
    #[test]
    fn exports_stable_part_ids() {
        let Some(dir) = crate::test_support::game_dir("ffx_import::exports_stable_part_ids") else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let path = imp.map_model("/map/bsil/bsil00/").unwrap();
        let model = "x:/ffx_data/gamedata/ps3data/map/bsil/bsil00/mdl/d3d11/bsil00.dae.phyre";
        let doc = glb_json(&imp.model_glb(&path).unwrap());
        assert_eq!(doc["asset"]["extras"]["ffx_model"], model);
        assert_eq!(doc["nodes"][0]["extras"]["ffx_id"], model);
        // a bird (object 18): an instance without a node of its own
        let bird = doc["meshes"]
            .as_array()
            .unwrap()
            .iter()
            .find(|m| m["name"] == "FBXASC0498_0Shape")
            .unwrap();
        assert_eq!(
            bird["extras"]["ffx_id"],
            format!("{model}#FBXASC0498_0Shape/*")
        );
        assert_eq!(
            bird["primitives"][0]["extras"]["ffx_id"],
            format!("{model}#FBXASC0498_0Shape/0")
        );
        // every mesh, its node and every primitive has an ID; parts are unique
        let mut parts = std::collections::HashSet::new();
        for (m, mesh) in doc["meshes"].as_array().unwrap().iter().enumerate() {
            let id = mesh["extras"]["ffx_id"].as_str().unwrap();
            assert!(
                id.starts_with(&format!("{model}#")) && id.ends_with("/*"),
                "{id}"
            );
            let node = doc["nodes"]
                .as_array()
                .unwrap()
                .iter()
                .find(|n| n["mesh"] == m)
                .unwrap();
            assert_eq!(node["extras"]["ffx_id"], id);
            for p in mesh["primitives"].as_array().unwrap() {
                let part = p["extras"]["ffx_id"].as_str().unwrap();
                assert_eq!(ids::instance_of(part).as_deref(), Some(id));
                assert!(parts.insert(part.to_owned()), "{part} twice");
            }
        }
        assert!(parts.len() > 100, "{} parts", parts.len());
        // the textures by their archive path
        let tex = doc["materials"]
            .as_array()
            .unwrap()
            .iter()
            .find_map(|m| m["extras"]["ffx_texture_ids"]["TextureSampler"].as_str())
            .unwrap();
        assert!(
            tex.starts_with("x:/ffx_data/gamedata/ps3data/map/bsil/bsil00/tex/d3d11/")
                && tex.ends_with(".dds.phyre"),
            "{tex}"
        );
        assert!(imp.has(&tex[3..]), "{tex} is in the archive");
        // a second export: the same IDs
        let again = glb_json(&imp.model_glb(&path).unwrap());
        let ids_of = |d: &Value| -> Vec<Value> {
            d["meshes"]
                .as_array()
                .unwrap()
                .iter()
                .flat_map(|m| {
                    m["primitives"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .map(|p| p["extras"]["ffx_id"].clone())
                })
                .collect()
        };
        assert_eq!(ids_of(&doc), ids_of(&again));
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): a character
    /// model without meshes (skeleton-only `k002`) is nothing to draw, not
    /// a failure, and writes nothing; a cache in the game folder is refused.
    #[test]
    fn a_character_without_meshes_is_skipped() {
        let Some(dir) =
            crate::test_support::game_dir("ffx_import::a_character_without_meshes_is_skipped")
        else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let cache = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../.scratch")
            .join(format!("ffx-import-test-k-{}", std::process::id()));
        assert!(matches!(
            imp.import_character("k002", &cache),
            Err(Error::None(_))
        ));
        assert!(matches!(
            imp.import_character_motions("k002", &cache),
            Err(Error::None(_))
        ));
        assert!(!cache.exists());
        assert!(cache_directory(&Path::new(&dir).join("cache"), Path::new(&dir)).is_err());
    }

    /// Every primitive that carries the packed channel `TEXCOORD_<last>` also
    /// has every lower set, so glTFast reads up to it.
    fn assert_no_uv_gaps(files: &[(&std::path::PathBuf, usize)]) {
        for &(p, last) in files {
            let doc = glb_json(&std::fs::read(p).unwrap());
            let channel = format!("TEXCOORD_{last}");
            let payloads: Vec<_> = doc["meshes"]
                .as_array()
                .unwrap()
                .iter()
                .flat_map(|m| m["primitives"].as_array().unwrap())
                .filter_map(|p| p.get("attributes").filter(|a| a.get(&channel).is_some()))
                .collect();
            assert!(!payloads.is_empty(), "no payloads for {}", p.display());
            for attributes in payloads {
                for i in 0..last {
                    assert!(
                        attributes.get(format!("TEXCOORD_{i}")).is_some(),
                        "UV gap before the packed channel in {}",
                        p.display()
                    );
                }
            }
        }
    }

    /// On the player's game (skips without `FFX_GAME_DIR`), lane B80: an
    /// auto-ability (0x8000 + `a_ability` ID) has a name; 0xff (an empty
    /// slot) has none.
    #[test]
    fn names_auto_abilities_from_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::names_auto_abilities_from_the_players_archive",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let cs = imp.charset("us").unwrap();
        assert_ne!(cs.decode(&imp.kernel_name("us", 0x8000).unwrap()), "");
        assert_eq!(imp.kernel_name("us", 0x00ff), None);
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): a node kind's
    /// name is the first string of its record in the language's
    /// `panel.bin`, and that table is read once for all of them.
    #[test]
    fn grid_node_names_read_their_table_once() {
        let Some(dir) =
            crate::test_support::game_dir("ffx_import::grid_node_names_read_their_table_once")
        else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        for language in ["us", "de"] {
            let kernel = ffx_text::Language::from_code(language).unwrap().kernel_dir();
            let path = format!("{kernel}panel.bin");
            let table = ffx_kernel::Table::parse(&imp.read(&path).unwrap()).unwrap();
            let names: Vec<_> = (0..0x100).map(|kind| imp.grid_node_name(language, kind)).collect();
            assert!(names.iter().any(Option::is_some));
            for (kind, name) in (0u16..).zip(names) {
                assert_eq!(name.as_deref(), table.string(kind, 0), "{language} {kind}");
            }
            assert!(imp.kernel.lock().unwrap().contains_key(&path), "{language}: the table is kept");
        }
    }

    /// On the player's game (skips without `FFX_GAME_DIR`), lane B152: a
    /// command's description is the kernel's third string (Attack's is the
    /// line the battle menu shows), Cure has one, an item and an
    /// auto-ability too; ids of no table have none.
    #[test]
    fn describes_commands_from_the_players_archive() {
        let Some(dir) = crate::test_support::game_dir(
            "ffx_import::describes_commands_from_the_players_archive",
        ) else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let cs = imp.charset("us").unwrap();
        let help = |id| imp.kernel_help("us", id).map(|b| cs.decode(&b));
        assert_eq!(help(0x3000).as_deref(), Some("Attack an enemy with equipped weapon."));
        let cure = help(0x302b).unwrap();
        assert!(cure.to_ascii_lowercase().contains("hp"), "{cure}");
        assert_ne!(help(0x2000).unwrap(), "");
        assert_ne!(help(0x8000).unwrap(), "");
        assert_eq!(help(0x00ff), None);
        assert_eq!(help(0x7000), None);
        // the name and the description are different strings
        assert_ne!(imp.kernel_name("us", 0x302b), imp.kernel_help("us", 0x302b));
    }

    fn assert_besaid_materials(imp: &Importer, cache: &std::path::Path) {
        // bsil00: blended scenery (src alpha over the frame, writing depth), the beach sea's
        // refraction water (postTransparent, no depth write) reading UV sets 0 and 1
        let besaid =
            glb_json(&std::fs::read(imp.import_map("/map/bsil/bsil00/", cache).unwrap()).unwrap());
        let mats = besaid["materials"].as_array().unwrap();
        let blended = mats
            .iter()
            .find(|m| {
                m["extras"]["ffx_switches"]["ALPHA_ENABLED"].is_string()
                    && m["extras"]["ffx_effect"]
                        .as_str()
                        .unwrap()
                        .contains("DefaultLit")
            })
            .unwrap();
        let pass = &blended["extras"]["ffx_passes"][0];
        assert_eq!(pass["blend"]["src"], "SRC_ALPHA");
        assert_eq!(pass["blend"]["dst"], "INV_SRC_ALPHA");
        assert_eq!(pass["depth_write"], true);
        let sea = mats
            .iter()
            .find(|m| m["extras"]["ffx_switches"]["REFRACTION_ENABLED"].is_string())
            .unwrap();
        let post = sea["extras"]["ffx_passes"]
            .as_array()
            .unwrap()
            .iter()
            .find(|p| p["pass"] == "postTransparent")
            .unwrap();
        assert_eq!(post["depth_write"], false);
        assert_eq!(sea["extras"]["ffx_texcoords"]["TEXCOORD6"], 0);
        assert_eq!(sea["extras"]["ffx_texcoords"]["TEXCOORD7"], 1);
    }

    /// On the player's game (skips without `FFX_GAME_DIR`): the opening's
    /// map and Tidus import.
    #[test]
    fn imports_from_the_players_archive() {
        let Some(dir) =
            crate::test_support::game_dir("ffx_import::imports_from_the_players_archive")
        else {
            return;
        };
        let imp = Importer::open(&dir).unwrap();
        let cache = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../.scratch")
            .join(format!("ffx-import-test-{}", std::process::id()));
        // the English character set decodes plain letters
        let cs = imp.charset("us").unwrap();
        assert_ne!(cs.decode(&[0x30, 0x31]), "");
        // the first battle command is Attack
        let attack = imp.kernel_name("us", 0x3000).unwrap();
        assert_eq!(cs.decode(&attack), "Attack");
        // auto-abilities (0x8000 + a_ability ID) have names; 0xff (empty slot) none
        assert_ne!(cs.decode(&imp.kernel_name("us", 0x8000).unwrap()), "");
        assert_eq!(imp.kernel_name("us", 0x00ff), None);
        // gear names (MsWeaponName): w_name record 0 is each character's
        // strongest weapon; string k is character k's
        let w = |name, chr| cs.decode(&imp.weapon_name("us", name, chr, false).unwrap());
        assert_eq!(w(0, 0), "Caladbolg");
        assert_eq!(w(0, 6), "Godhand");
        assert_eq!(w(1, 0), "Brotherhood");
        assert_eq!(w(0x1000, 0), "Caladbolg", "the low 12 bits");
        assert_eq!(w(0xfff, 1), w(0, 1), "a record past the table: the first");
        // the localisation kit: the config's PC row (title 0x1cd, options
        // 0x1d0 - 2 k)
        let loc = |i| cs.decode(&imp.loc_text("us", i).unwrap());
        assert_eq!(loc(0x1cd), "Music");
        assert_eq!(loc(0x1d0), "Arranged");
        assert_eq!(loc(0x1ce), "Original");
        let map = imp.import_map("/map/znkd/znkd06/", &cache).unwrap();
        assert!(matches!(
            imp.import_map("/btlmap/bika/bika04_a/", &cache),
            Err(Error::None(_))
        ));
        // a map of 2D layers only, a 2D model without meshes
        assert!(matches!(
            imp.import_map("/map/kami/kami01/", &cache),
            Err(Error::None(_))
        ));
        let layers = imp.import_map_layers("/map/kami/kami01/", &cache).unwrap();
        // kami01's lamp glows (layers 7..10) add and write no depth; its pictures do neither
        let names = ["MASK_DEPTH", "ADDITIVE_BLENDING"];
        let fx = "PS3Data/Shaders/PhyrePrerenderedShader.fx#";
        assert_eq!(
            imp.effect_switches(&format!("{fx}76FCBCF8ED1839AC14A6288F177585D7"), &names),
            names
        );
        assert_eq!(
            imp.effect_switches(&format!("{fx}987968ADFCEDE47EA4871B4290C3ED1B"), &names),
            Vec::<&str>::new()
        );
        assert!(layers.ends_with("map2d/kami01.glb"), "{}", layers.display());
        assert!(matches!(
            imp.import_map_layers("/map/znkd/znkd06/", &cache),
            Err(Error::None(_))
        ));
        // the map's materials carry their effect variant's states, its meshes their render order
        let doc = glb_json(&std::fs::read(&map).unwrap());
        assert_eq!(doc["asset"]["extras"]["ffx_import"], FORMAT);
        let mats = doc["materials"].as_array().unwrap();
        assert!(mats.iter().all(|m| m["extras"]["ffx_passes"].is_array()));
        assert!(
            mats.iter()
                .any(|m| m["extras"]["ffx_wrap"]["TextureSampler"].is_array())
        );
        let meshes = doc["meshes"].as_array().unwrap();
        assert!(
            meshes
                .iter()
                .all(|m| m["extras"]["ffx_render_order"].is_i64())
        );
        assert_besaid_materials(&imp, &cache);
        let chr = imp.import_character("c001", &cache).unwrap();
        let tint = imp.import_map("/map/klyt/klyt05/", &cache).unwrap();
        assert_no_uv_gaps(&[(&chr, 2), (&tint, 3)]);
        for p in [&map, &chr, &layers] {
            let b = std::fs::read(p).unwrap();
            assert_eq!(&b[0..4], b"glTF", "{}", p.display());
            assert!(b.len() > 10_000, "{}: {} bytes", p.display(), b.len());
        }
        std::fs::remove_dir_all(&cache).unwrap();
    }
}

/// Line `index` of a localisation kit's bytes, as
/// `LocalizationManager_getText` takes it: lines end at `\n`, `\r` is
/// dropped, an index past the last line gives the last one (the text after
/// the last `\n`, which may be empty).
#[must_use]
pub fn loc_line(kit: &[u8], index: u32) -> Vec<u8> {
    let mut line = Vec::new();
    let mut seen = 0u32;
    for &c in kit {
        match c {
            b'\n' => {
                if seen == index {
                    break;
                }
                seen += 1;
                line.clear();
            }
            b'\r' => {}
            _ => line.push(c),
        }
    }
    // the original copies up to the first NUL
    if let Some(end) = line.iter().position(|&c| c == 0) {
        line.truncate(end);
    }
    line
}

/// [`Importer::place_name`] on the dictionary's bytes.
#[must_use]
pub fn place_name_in(dic: &[u8], index: u16) -> Option<Vec<u8>> {
    const SECTION: usize = 11;
    let u32_at = |o: usize| {
        dic.get(o..o + 4)
            .map(|s| u32::from_le_bytes([s[0], s[1], s[2], s[3]]))
    };
    let u16_at = |o: usize| dic.get(o..o + 2).map(|s| u16::from_le_bytes([s[0], s[1]]));
    let sec = usize::try_from(u32_at(SECTION * 4)?).ok()?;
    if sec == 0 {
        return None;
    }
    let count = usize::from(u16_at(sec)? >> 2);
    let i = if usize::from(index) >= count {
        0
    } else {
        usize::from(index)
    };
    let at = sec + usize::from(u16_at(sec + 4 * i)?);
    let text = dic.get(at..)?;
    let end = text.iter().position(|&c| c == 0).unwrap_or(text.len());
    Some(text[..end].to_vec())
}

#[cfg(test)]
mod place_tests {
    use super::{loc_line, place_name_in};

    /// The localisation kit's lines: `\r` dropped, past the end the last.
    #[test]
    fn loc_lines_are_counted_by_newlines() {
        let kit = b"zero\r\none\n\nthree";
        assert_eq!(loc_line(kit, 0), b"zero");
        assert_eq!(loc_line(kit, 1), b"one");
        assert_eq!(loc_line(kit, 2), b"");
        assert_eq!(loc_line(kit, 3), b"three");
        assert_eq!(loc_line(kit, 9), b"three", "past the end: the last line");
        assert_eq!(
            loc_line(b"a\n", 5),
            b"",
            "a kit ending in a newline: an empty last line"
        );
    }

    /// A made-up dictionary: section 11 with two entries (each a name and
    /// its hiragana form).
    #[test]
    fn place_names_come_from_section_11() {
        let sec = 0x40_usize;
        let mut d = vec![0u8; sec];
        d[44..48].copy_from_slice(&u32::try_from(sec).unwrap().to_le_bytes());
        // 2 entries: 4 u16 offsets (count = first / 4 = 8 / 4 = 2)
        let offs: [u16; 4] = [8, 11, 11, 14];
        for o in offs {
            d.extend_from_slice(&o.to_le_bytes());
        }
        d.extend_from_slice(&[0x41, 0x42, 0, 0x43, 0x44, 0, 0x45, 0]);
        assert_eq!(place_name_in(&d, 0).as_deref(), Some(&[0x41, 0x42][..]));
        assert_eq!(place_name_in(&d, 1).as_deref(), Some(&[0x43, 0x44][..]));
        assert_eq!(
            place_name_in(&d, 9).as_deref(),
            Some(&[0x41, 0x42][..]),
            "past the count: entry 0"
        );
        assert_eq!(place_name_in(&[0u8; 8], 0), None);
    }
}
