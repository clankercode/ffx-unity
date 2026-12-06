// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B134, enemy-editor): file mods at boot (through ffx-host's mod setup) and
// live file overrides (for the in-game Enemies/Formations editor and Lua API v3).

//! File mods for FFXU.
//!
//! - **Boot-time disk mods**: before `ffx_host::boot_opts`, [`setup_at_boot`] calls
//!   `ffx_host::mods::setup` with FFXU's configured mod roots and the enabled file-mod ids
//!   (respecting Settings › Mods, `--no-mods`, `--mods`, `--mods-dir`, and the automated-run
//!   rule). Pure Lua mods (no `files/`, `ffx_ps2/`, or `ffx_data/` directory) are excluded so
//!   `.lua` scripts are never indexed as game archive files.
//! - **Live overlay**: when mods are enabled or in dev builds, [`register_live_overlay`] chains
//!   lightweight hooks in front of `ffx-host`'s hooks on `openFile` and `CDfileSize_PC`. When
//!   no live overrides are registered, the hooks exit after one relaxed atomic load (zero cost).
//!   Live edits saved by the in-game editor (`ffxu-editor`) or registered by Lua (`ffxu.data.override_file`)
//!   apply on the next map or battle load without a restart; files read once at boot (`btl.bin`,
//!   kernel tables) still require a restart.

use std::collections::{HashMap, HashSet};
use std::path::{Component, Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{LazyLock, Mutex, RwLock};

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::mods::{FileIndex, Mod, Selection, discover, normalize};
use ffx_host::table::{Args, Conv, Link, Ret, Table};
use serde_json::{Value, json};

/// `Phyre_PSerialization_PStreamFileWin32_openFile(file; path, mode, 3 unused)`.
const OPEN_FILE: u32 = 0x0060_7f40;
/// `CDfileSize_CD(number)`.
const CD_FILE_SIZE_CD: u32 = 0x0076_c320;
/// `CDfileSize_PC(number)`.
const CD_FILE_SIZE_PC: u32 = 0x00a4_28a0;
/// `CDfileName_PC(number)`.
const CD_FILE_NAME: u32 = 0x00a4_2830;
/// `BigFileStream_sBigFileStreamInstacne` (`+0x3c`: root prefix length).
const FILE_SYS: u32 = 0x00cc_9c48;

/// Boot-time mod configuration handed from Unity before `ffxu_start`.
#[derive(Debug, Clone, Default)]
pub struct BootConfig {
    pub roots: Vec<PathBuf>,
    pub enabled_ids: Vec<String>,
    pub allow_live_overlay: bool,
}

/// Summary of what loaded at boot (reported back to Unity for logging & Settings › Mods).
#[derive(Debug, Clone, Default)]
pub struct BootModInfo {
    pub id: String,
    pub name: String,
    pub files: usize,
}

#[derive(Debug, Clone, Default)]
pub struct BootSummary {
    pub enabled: bool,
    pub allow_live_overlay: bool,
    pub mods: Vec<BootModInfo>,
    pub total_files: usize,
}

#[derive(Debug, Clone, Default)]
struct LiveSlot {
    /// Highest priority: a file saved by the in-game editor (`ffxu-editor`).
    editor: Option<PathBuf>,
    /// Lua mod overrides `(mod_id, host_path)`, last wins.
    lua: Vec<(String, PathBuf)>,
    /// Original VBF archive byte size recorded when a boot-loaded file is reverted/deleted.
    reverted_size: Option<u64>,
}

impl LiveSlot {
    fn is_empty(&self) -> bool {
        self.editor.is_none() && self.lua.is_empty() && self.reverted_size.is_none()
    }

    fn active_file(&self) -> Option<(&str, &Path)> {
        if let Some(p) = &self.editor {
            return Some(("ffxu-editor", p.as_path()));
        }
        self.lua
            .last()
            .map(|(owner, path)| (owner.as_str(), path.as_path()))
    }
}

static BOOT_CONFIG: LazyLock<Mutex<BootConfig>> = LazyLock::new(|| Mutex::new(BootConfig::default()));
static BOOT_SUMMARY: LazyLock<Mutex<BootSummary>> = LazyLock::new(|| Mutex::new(BootSummary::default()));
static LIVE_OVERLAY_HOOKED: AtomicBool = AtomicBool::new(false);
static HAS_LIVE_ENTRIES: AtomicBool = AtomicBool::new(false);
static BOOT_EDITOR_FILES: LazyLock<RwLock<HashSet<String>>> =
    LazyLock::new(|| RwLock::new(HashSet::new()));
static LIVE_OVERRIDES: LazyLock<RwLock<HashMap<String, LiveSlot>>> =
    LazyLock::new(|| RwLock::new(HashMap::new()));

/// Configures boot-time file mods (called from Unity before `ffxu_start`).
pub fn configure(roots: Vec<PathBuf>, enabled_ids: Vec<String>, allow_live_overlay: bool) {
    if let Ok(mut cfg) = BOOT_CONFIG.lock() {
        cfg.roots = roots;
        cfg.enabled_ids = enabled_ids;
        cfg.allow_live_overlay = allow_live_overlay;
    }
}

/// Whether `m` provides game archive files (either `files/` or legacy top-level `ffx_ps2/`/`ffx_data/`).
/// Pure Lua mods with only `main.lua` return `false` so `.lua` files are never indexed as game files.
#[must_use]
pub fn has_game_files(m: &Mod) -> bool {
    m.dir.join("files").is_dir()
        || m.dir.join("ffx_ps2").is_dir()
        || m.dir.join("ffx_data").is_dir()
}

/// Filters `enabled_ids` against discovered mods in `roots`, keeping only enabled mods that carry
/// game files and returning `(selected_ids, per_mod_info)`.
#[must_use]
pub fn resolve_file_mods(roots: &[PathBuf], enabled_ids: &[String]) -> (Vec<String>, Vec<BootModInfo>) {
    if roots.is_empty() || enabled_ids.is_empty() {
        return (Vec::new(), Vec::new());
    }
    let found = discover(roots);
    let mut ids = Vec::new();
    let mut infos = Vec::new();
    for id in enabled_ids {
        let Some(m) = found.iter().find(|m| &m.id == id) else {
            continue;
        };
        if !has_game_files(m) {
            continue;
        }
        if let Some(root) = m.content()
            && let Some(link) = std::fs::symlink_metadata(&root)
                .is_ok_and(|md| md.file_type().is_symlink())
                .then(|| root.clone())
                .or_else(|| first_symlink(&root, 0))
        {
            // ffx-host's walk follows links: a link could serve files from outside the mod's
            // folder, and a link loop recurses until the stack overflows at boot.
            eprintln!(
                "ffx mods: file mod {}: {} is a symbolic link; the mod's files are not loaded",
                m.id,
                link.display()
            );
            continue;
        }
        let count = FileIndex::build(std::slice::from_ref(m)).len();
        if count == 0 {
            continue;
        }
        ids.push(m.id.clone());
        infos.push(BootModInfo {
            id: m.id.clone(),
            name: m.name().to_owned(),
            files: count,
        });
    }
    (ids, infos)
}

/// The first symbolic link under `dir` (not following links), or a too-deep tree as itself.
fn first_symlink(dir: &Path, depth: usize) -> Option<PathBuf> {
    if depth > 32 {
        return Some(dir.to_path_buf());
    }
    let entries = std::fs::read_dir(dir).ok()?;
    for e in entries.flatten() {
        let Ok(kind) = e.file_type() else {
            continue;
        };
        if kind.is_symlink() {
            return Some(e.path());
        }
        if kind.is_dir()
            && let Some(found) = first_symlink(&e.path(), depth + 1)
        {
            return Some(found);
        }
    }
    None
}

/// Installs boot-time file mods through `ffx_host::mods::setup`, plus the dynamic live-override
/// hook when `allow_live_overlay` is set. Called once from `game::run_game` before `boot_opts`.
pub fn setup_at_boot(table: &mut Table) -> BootSummary {
    // Reset per-boot dynamic overlay state so stale entries never carry across reboots.
    if let Ok(mut map) = LIVE_OVERRIDES.write() {
        map.clear();
    }
    if let Ok(mut boot_ed) = BOOT_EDITOR_FILES.write() {
        boot_ed.clear();
    }
    HAS_LIVE_ENTRIES.store(false, Ordering::Release);

    let cfg = BOOT_CONFIG
        .lock()
        .map(|c| c.clone())
        .unwrap_or_default();

    let (file_ids, infos) = resolve_file_mods(&cfg.roots, &cfg.enabled_ids);
    let enabled = !cfg.roots.is_empty() && !cfg.enabled_ids.is_empty();
    let mut total_files = 0usize;

    if !file_ids.is_empty() {
        // Track which archive keys were supplied by `ffxu-editor` at boot so reverting them later
        // restores the VBF size only for keys `ffxu-editor` actually owned (not other boot mods).
        let found = discover(&cfg.roots);
        let selected_mods: Vec<Mod> = file_ids
            .iter()
            .filter_map(|id| found.iter().find(|m| &m.id == id).cloned())
            .collect();
        let combined = FileIndex::build(&selected_mods);
        if let Some(ed_mod) = selected_mods.iter().find(|m| m.id == crate::enemy_editor::EDITOR_MOD_ID) {
            let ed_index = FileIndex::build(std::slice::from_ref(ed_mod));
            if let Ok(mut boot_ed) = BOOT_EDITOR_FILES.write() {
                for key in walk_mod_keys(ed_mod) {
                    if ed_index.get(&key).is_some()
                        && combined
                            .get(&key)
                            .is_some_and(|mf| mf.owner == crate::enemy_editor::EDITOR_MOD_ID)
                    {
                        boot_ed.insert(key);
                    }
                }
            }
        }

        let selection = Selection::Only(file_ids);
        let loaded = ffx_host::mods::setup(table, &cfg.roots, None, &selection);
        total_files = loaded.files;
        for info in &infos {
            eprintln!(
                "ffx mods: file mod {} ({}): {} file(s)",
                info.id, info.name, info.files
            );
        }
        eprintln!(
            "ffx mods: {} file mod(s) active, {} game file(s) replaced",
            infos.len(),
            total_files
        );
    }

    LIVE_OVERLAY_HOOKED.store(cfg.allow_live_overlay, Ordering::Release);
    if cfg.allow_live_overlay {
        register_live_overlay(table);
    }

    let summary = BootSummary {
        enabled,
        allow_live_overlay: cfg.allow_live_overlay,
        mods: infos,
        total_files,
    };
    if let Ok(mut slot) = BOOT_SUMMARY.lock() {
        *slot = summary.clone();
    }
    summary
}

fn walk_mod_keys(m: &Mod) -> Vec<String> {
    fn walk(base: &Path, dir: &Path, out: &mut Vec<String>) {
        let Ok(entries) = std::fs::read_dir(dir) else {
            return;
        };
        for e in entries.flatten() {
            let p = e.path();
            if p.is_dir() {
                walk(base, &p, out);
            } else if let Ok(rel) = p.strip_prefix(base) {
                out.push(normalize(&rel.to_string_lossy()));
            }
        }
    }
    let Some(root) = m.content() else {
        return Vec::new();
    };
    let mut out = Vec::new();
    walk(&root, &root, &mut out);
    out
}

/// Chains the dynamic live-override hooks in front of any boot-time `ffx_host::mods` hooks.
pub fn register_live_overlay(table: &mut Table) {
    let _ = table.chain(OPEN_FILE, Link::Rust(open_file));
    let _ = table.chain(CD_FILE_SIZE_CD, Link::Rust(cd_file_size));
    let _ = table.chain(CD_FILE_SIZE_PC, Link::Rust(cd_file_size));
}

/// Validates and normalizes an archive path (relative, forward slashes, ASCII lowercase, no `..`).
pub fn safe_archive_path(path: &str) -> Result<String, String> {
    let norm = normalize(path.trim());
    if norm.is_empty() {
        return Err("archive path is empty".into());
    }
    if norm.len() > 260 {
        return Err("archive path is too long".into());
    }
    let p = Path::new(&norm);
    if p.components()
        .any(|c| !matches!(c, Component::Normal(_)))
    {
        return Err(format!("archive path must be a plain relative path: {path}"));
    }
    Ok(norm)
}

/// Registers a live file override from the in-game editor (`ffxu-editor`).
pub fn set_editor_override(archive_path: &str, host_path: PathBuf) -> Result<(), String> {
    let key = safe_archive_path(archive_path)?;
    if !host_path.is_file() {
        return Err(format!("override file does not exist: {}", host_path.display()));
    }
    let mut map = LIVE_OVERRIDES
        .write()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    let slot = map.entry(key).or_default();
    slot.editor = Some(host_path);
    slot.reverted_size = None;
    HAS_LIVE_ENTRIES.store(!map.is_empty(), Ordering::Release);
    Ok(())
}

/// Clears an editor override and records the original archive byte size only if `ffxu-editor`
/// owned that archive path at boot (so other boot mods keep their own `CDfileSize`, and
/// reverting a non-boot file cleanly removes the map entry and resets `HAS_LIVE_ENTRIES`).
pub fn revert_editor_override(archive_path: &str, original_size: Option<u64>) {
    let Ok(key) = safe_archive_path(archive_path) else {
        return;
    };
    let owned_at_boot = BOOT_EDITOR_FILES
        .read()
        .map(|s| s.contains(&key))
        .unwrap_or(false);
    let mut map = LIVE_OVERRIDES
        .write()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    if let Some(slot) = map.get_mut(&key) {
        slot.editor = None;
        slot.reverted_size = owned_at_boot.then_some(original_size).flatten();
        if slot.is_empty() {
            map.remove(&key);
        }
    } else if owned_at_boot && let Some(sz) = original_size {
        map.insert(
            key,
            LiveSlot {
                editor: None,
                lua: Vec::new(),
                reverted_size: Some(sz),
            },
        );
    }
    HAS_LIVE_ENTRIES.store(!map.is_empty(), Ordering::Release);
}

/// Registers a live file override owned by a Lua mod (`owner`).
pub fn set_lua_override(owner: &str, archive_path: &str, host_path: PathBuf) -> Result<(), String> {
    if !LIVE_OVERLAY_HOOKED.load(Ordering::Acquire) {
        return Err("live file overlay is not active; restart with mods enabled".into());
    }
    if owner.is_empty() {
        return Err("owner id is empty".into());
    }
    let key = safe_archive_path(archive_path)?;
    if !host_path.is_file() {
        return Err(format!("override file does not exist: {}", host_path.display()));
    }
    let mut map = LIVE_OVERRIDES
        .write()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    let slot = map.entry(key).or_default();
    slot.lua.retain(|(o, _)| o != owner);
    slot.lua.push((owner.to_owned(), host_path));
    HAS_LIVE_ENTRIES.store(!map.is_empty(), Ordering::Release);
    Ok(())
}

/// Removes one live file override owned by a Lua mod. Returns `true` if one was removed.
pub fn clear_lua_override(owner: &str, archive_path: &str) -> bool {
    let Ok(key) = safe_archive_path(archive_path) else {
        return false;
    };
    let mut map = LIVE_OVERRIDES
        .write()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    let mut removed = false;
    if let Some(slot) = map.get_mut(&key) {
        let before = slot.lua.len();
        slot.lua.retain(|(o, _)| o != owner);
        removed = slot.lua.len() != before;
        if slot.is_empty() {
            map.remove(&key);
        }
    }
    HAS_LIVE_ENTRIES.store(!map.is_empty(), Ordering::Release);
    removed
}

/// Removes every live file override owned by `owner` (called on Lua mod unload/reload).
pub fn clear_lua_owner(owner: &str) -> usize {
    let mut map = LIVE_OVERRIDES
        .write()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    let mut removed = 0usize;
    map.retain(|_, slot| {
        let before = slot.lua.len();
        slot.lua.retain(|(o, _)| o != owner);
        removed += before - slot.lua.len();
        !slot.is_empty()
    });
    HAS_LIVE_ENTRIES.store(!map.is_empty(), Ordering::Release);
    removed
}

/// Number of archive paths currently in the live overlay table.
#[must_use]
pub fn live_override_count() -> usize {
    LIVE_OVERRIDES
        .read()
        .map(|m| m.values().filter(|s| s.active_file().is_some()).count())
        .unwrap_or(0)
}

/// Current summary as JSON for Unity logging and diagnostics.
#[must_use]
pub fn summary_json() -> Value {
    let summary = BOOT_SUMMARY
        .lock()
        .map(|s| s.clone())
        .unwrap_or_default();
    let mods: Vec<Value> = summary
        .mods
        .iter()
        .map(|m| json!({"id": m.id, "name": m.name, "files": m.files}))
        .collect();
    json!({
        "enabled": summary.enabled,
        "allow_live_overlay": summary.allow_live_overlay,
        "mods": mods,
        "total_files": summary.total_files,
        "live_overrides": live_override_count(),
    })
}

fn c_string(e: &Exec, at: u32) -> String {
    let mem = e.mem();
    let mut bytes = Vec::new();
    for i in 0..1024 {
        let b: u8 = mem.read(at + i);
        if b == 0 {
            break;
        }
        bytes.push(b);
    }
    String::from_utf8_lossy(&bytes).into_owned()
}

fn open_file(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !HAS_LIVE_ENTRIES.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let file = args.ecx;
    let path = args.stack.first().copied().unwrap_or(0);
    let mode = args.stack.get(1).copied().unwrap_or(0);
    if path != 0 && mode & 0xff != 0 {
        let fs: u32 = e.mem().read(FILE_SYS);
        let root = if fs == 0 {
            0
        } else {
            e.mem().read::<u32>(fs + 0x3c) as usize
        };
        let full = normalize(&c_string(e, path));
        let key = full.get(root..).unwrap_or(&full);
        let active: Option<(String, PathBuf)> = LIVE_OVERRIDES
            .read()
            .ok()
            .and_then(|map| {
                map.get(key)
                    .and_then(|slot| slot.active_file().map(|(o, p)| (o.to_owned(), p.to_path_buf())))
            });
        if let Some((owner, host_path)) = active {
            let handle = e
                .shared()
                .files
                .lock()
                .ok()
                .and_then(|mut f| f.open_host(&host_path));
            if let Some(h) = handle {
                eprintln!("ffx mods: {key} from {owner} (live)");
                let mut mem = e.mem();
                mem.write(file, h);
                mem.write(file + 4, 0u32);
                return Ret::eax(0);
            }
            eprintln!("ffx mods: {key}: cannot open {}", host_path.display());
        }
    }
    next.call(e, args)
}

fn cd_file_size(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !HAS_LIVE_ENTRIES.load(Ordering::Relaxed) {
        return next.call(e, args);
    }
    let number = args.stack.first().copied().unwrap_or(0);
    let size = (|| -> Option<u32> {
        let name_args = Args {
            stack: vec![number],
            ..Args::default()
        };
        let name = e.call(CD_FILE_NAME, Conv::Cdecl, &name_args).ok()?.eax;
        if name == 0 {
            return None;
        }
        let path = normalize(&c_string(e, name));
        let rest = path
            .strip_prefix("host0:")
            .or_else(|| path.strip_prefix("cdrom0:"))?;
        let key = format!("ffx_ps2/{}", rest.trim_start_matches('/'));
        let resolved_size: Option<u64> = LIVE_OVERRIDES.read().ok().and_then(|map| {
            let slot = map.get(&key)?;
            if let Some((_, p)) = slot.active_file() {
                return std::fs::metadata(p).ok().map(|m| m.len());
            }
            slot.reverted_size
        });
        u32::try_from(resolved_size?.next_multiple_of(16)).ok()
    })();
    match size {
        Some(s) => Ret::eax(s),
        None => next.call(e, args),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn write_file(path: &Path, bytes: &[u8]) {
        std::fs::create_dir_all(path.parent().unwrap()).unwrap();
        std::fs::write(path, bytes).unwrap();
    }

    #[test]
    fn host_table_exposes_file_mod_hook_targets() {
        let table = ffx_host::ports::table();
        assert!(
            table.get(OPEN_FILE).is_some(),
            "OPEN_FILE must exist in ffx_host::ports::table()"
        );
        assert!(
            table.get(CD_FILE_SIZE_PC).is_some(),
            "CD_FILE_SIZE_PC must exist in ffx_host::ports::table()"
        );
    }

    #[test]
    fn resolves_only_enabled_file_and_hybrid_mods_excluding_pure_lua() {
        let root = std::env::temp_dir().join(format!("ffxu-file-mods-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&root);
        let mods = root.join("mods");

        // Pure Lua mod (no files/): must NOT be treated as a file mod
        write_file(
            &mods.join("lua-only/mod.toml"),
            b"id = \"lua-only\"\nname = \"Lua Only\"\nversion = \"1.0\"\napi = 2\n",
        );
        write_file(&mods.join("lua-only/main.lua"), b"ffxu.log('hi')\n");

        // File-only mod (files/ without main.lua)
        write_file(
            &mods.join("file-only/mod.toml"),
            b"id = \"file-only\"\nname = \"File Only\"\nversion = \"1.0\"\napi = 2\n",
        );
        write_file(
            &mods.join("file-only/files/ffx_ps2/ffx/master/jppc/battle/mon/_m001/m001.bin"),
            b"1234",
        );

        // Hybrid mod (main.lua + files/)
        write_file(
            &mods.join("hybrid/mod.toml"),
            b"id = \"hybrid\"\nname = \"Hybrid\"\nversion = \"1.0\"\napi = 2\n",
        );
        write_file(&mods.join("hybrid/main.lua"), b"-- lua\n");
        write_file(
            &mods.join("hybrid/files/ffx_ps2/ffx/master/jppc/battle/mon/_m002/m002.bin"),
            b"5678",
        );

        // Disabled file mod (not in enabled_ids)
        write_file(
            &mods.join("disabled-mod/mod.toml"),
            b"id = \"disabled-mod\"\nname = \"Disabled\"\nenabled = false\n",
        );
        write_file(
            &mods.join("disabled-mod/files/ffx_ps2/a.bin"),
            b"9",
        );

        let enabled = vec![
            "file-only".to_owned(),
            "hybrid".to_owned(),
            "lua-only".to_owned(),
        ];
        let (ids, infos) = resolve_file_mods(std::slice::from_ref(&mods), &enabled);
        assert_eq!(ids, vec!["file-only", "hybrid"]);
        assert_eq!(infos.len(), 2);
        assert_eq!(infos[0].id, "file-only");
        assert_eq!(infos[0].files, 1);
        assert_eq!(infos[1].id, "hybrid");
        assert_eq!(infos[1].files, 1);

        // A file mod with a symbolic link anywhere under files/ is refused (escape or loop)
        #[cfg(unix)]
        {
            write_file(
                &mods.join("linked/mod.toml"),
                b"id = \"linked\"\nname = \"Linked\"\n",
            );
            write_file(&mods.join("linked/files/ffx_ps2/a.bin"), b"1");
            std::os::unix::fs::symlink(&mods, mods.join("linked/files/ffx_ps2/loop")).unwrap();
            let (ids, _) = resolve_file_mods(std::slice::from_ref(&mods), &["linked".to_owned()]);
            assert!(ids.is_empty(), "a mod with a symlink must not load");
        }

        // Empty enabled list (e.g. --no-mods or automated run) resolves nothing
        let (none_ids, none_infos) = resolve_file_mods(std::slice::from_ref(&mods), &[]);
        assert!(none_ids.is_empty());
        assert!(none_infos.is_empty());

        let _ = std::fs::remove_dir_all(&root);
    }

    #[test]
    fn safe_archive_path_rejects_traversal_and_normalizes() {
        assert_eq!(
            safe_archive_path("\\FFX_PS2\\Ffx\\Master\\a.BIN").unwrap(),
            "ffx_ps2/ffx/master/a.bin"
        );
        assert!(safe_archive_path("").is_err());
        assert!(safe_archive_path("../secret.bin").is_err());
        assert!(safe_archive_path("ffx_ps2/../etc/passwd").is_err());
    }

    #[test]
    fn live_override_precedence_and_owner_cleanup() {
        LIVE_OVERLAY_HOOKED.store(true, Ordering::Release);
        let dir = std::env::temp_dir().join(format!("ffxu-live-ov-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let a = dir.join("a.bin");
        let b = dir.join("b.bin");
        let ed = dir.join("ed.bin");
        write_file(&a, b"aaaa");
        write_file(&b, b"bbbb");
        write_file(&ed, b"eeee");

        let key = "ffx_ps2/ffx/master/jppc/battle/mon/_m999/m999.bin";
        set_lua_override("mod-a", key, a.clone()).unwrap();
        set_lua_override("mod-b", key, b.clone()).unwrap();
        assert!(HAS_LIVE_ENTRIES.load(Ordering::Acquire));

        {
            let map = LIVE_OVERRIDES.read().unwrap();
            assert_eq!(map[key].active_file(), Some(("mod-b", b.as_path())));
        }

        // Editor takes precedence over Lua
        set_editor_override(key, ed.clone()).unwrap();
        {
            let map = LIVE_OVERRIDES.read().unwrap();
            assert_eq!(map[key].active_file(), Some(("ffxu-editor", ed.as_path())));
        }

        // Reverting editor restores Lua mod-b
        revert_editor_override(key, None);
        {
            let map = LIVE_OVERRIDES.read().unwrap();
            assert_eq!(map[key].active_file(), Some(("mod-b", b.as_path())));
        }

        // Clearing mod-b falls back to mod-a; clearing mod-a clears entry
        assert_eq!(clear_lua_owner("mod-b"), 1);
        {
            let map = LIVE_OVERRIDES.read().unwrap();
            assert_eq!(map[key].active_file(), Some(("mod-a", a.as_path())));
        }
        assert!(clear_lua_override("mod-a", key));
        {
            let map = LIVE_OVERRIDES.read().unwrap();
            assert!(!map.contains_key(key));
        }

        let _ = std::fs::remove_dir_all(&dir);
    }
}
