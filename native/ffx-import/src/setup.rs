// SPDX-License-Identifier: MIT OR Apache-2.0
//! Read-only installation and disk checks shared by the CLI and Unity.
use sha2::{Digest, Sha256};
use std::fs::{self, File};
use std::io::{self, Read};
use std::path::{Path, PathBuf};

const BUILD: &str = "0537b2a1047f3266e73495cd4e35f63f0777f4231d417699f979954686da686d";
pub const FULL_CACHE_BYTES: u64 = 10_415_295_693; // ceil(9.7 GiB), including motion previews
pub const ON_DEMAND_START_BYTES: u64 = 128 * 1024 * 1024;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
#[repr(u32)]
pub enum Stage {
    Archive = 1,
    Hash = 2,
    Space = 3,
}

#[derive(Clone, Copy, Debug)]
pub struct Progress {
    pub stage: Stage,
    pub done: u64,
    pub total: u64,
}

pub struct Executable {
    pub hash: String,
    pub supported: bool,
}

pub struct CacheSpace {
    pub available: u64,
    /// Existing directory on the filesystem that would hold the cache.
    pub volume: PathBuf,
}

impl CacheSpace {
    #[must_use]
    pub fn enough(&self, full: bool) -> bool {
        self.available
            >= if full {
                FULL_CACHE_BYTES
            } else {
                ON_DEMAND_START_BYTES
            }
    }
}

pub struct GameCheck {
    pub archive: Result<usize, String>,
    pub executable: Result<Executable, String>,
    pub cache: io::Result<Option<CacheSpace>>,
    pub startup_error: Option<String>,
}

/// Check every prerequisite, even when another fails. This never creates the cache.
pub fn check_game(
    game: &Path,
    cache: Option<&Path>,
    mut progress: impl FnMut(Progress),
) -> GameCheck {
    let mut report = |stage, done, total| progress(Progress { stage, done, total });
    report(Stage::Archive, 0, 0);
    let path = game.join("data/FFX_Data.vbf");
    let archive = if path.is_file() {
        ffx_vbf::Archive::open(path)
            .map(|archive| archive.entries().len())
            .map_err(|e| format!("Could not open data/FFX_Data.vbf. In Steam, choose Verify integrity of game files. ({e})"))
    } else {
        Err(
            "data/FFX_Data.vbf is missing. Choose the folder Steam opens with Browse local files."
                .into(),
        )
    };
    report(Stage::Hash, 0, 0);
    let path = game.join("FFX.exe");
    let executable =
        hash_file(&path, |done, total| report(Stage::Hash, done, total)).map_err(|e| {
            if e.kind() == io::ErrorKind::NotFound {
                "FFX.exe is missing. Choose the folder Steam opens with Browse local files.".into()
            } else {
                format!(
                    "Could not read FFX.exe. In Steam, choose Verify integrity of game files. ({e})"
                )
            }
        });
    report(Stage::Space, 0, 0);
    // The pinned core opens this C runtime beside FFX.exe before its notice.
    // Optional loose overrides are probed by the core but fall back to the archive.
    let startup_error = ["msvcr110.dll"].into_iter().find_map(|name| {
        let path = game.join(name);
        let readable = File::open(&path)
            .and_then(|file| file.metadata())
            .is_ok_and(|meta| meta.is_file() && meta.len() > 0);
        (!readable).then(|| {
            format!(
                "{name} is missing or unreadable. In Steam, choose Verify integrity of game files."
            )
        })
    });
    GameCheck {
        startup_error,
        archive,
        executable,
        cache: cache.map(cache_space).transpose(),
    }
}

fn hash_file(path: &Path, mut progress: impl FnMut(u64, u64)) -> io::Result<Executable> {
    let mut file = File::open(path)?;
    let total = file.metadata()?.len();
    let mut hash = Sha256::new();
    let mut buffer = vec![0; 1024 * 1024];
    let mut done = 0;
    // The stage has already announced 0 bytes. Only report read progress after that.
    loop {
        let bytes = file.read(&mut buffer)?;
        if bytes == 0 {
            break;
        }
        hash.update(&buffer[..bytes]);
        done += bytes as u64;
        progress(done, total);
    }
    let hash = format!("{:x}", hash.finalize());
    Ok(Executable {
        supported: hash == BUILD,
        hash,
    })
}

#[cfg(unix)]
fn available_bytes(path: &Path) -> io::Result<u64> {
    let space = rustix::fs::statvfs(path)?;
    Ok(space.f_bavail.saturating_mul(space.f_frsize))
}

#[cfg(windows)]
fn available_bytes(path: &Path) -> io::Result<u64> {
    use std::os::windows::ffi::OsStrExt;
    let mut wide: Vec<u16> = path.as_os_str().encode_wide().collect();
    if !wide.ends_with(&[u16::from(b'\\')]) {
        wide.push(u16::from(b'\\'));
    }
    wide.push(0);
    let mut bytes = 0;
    // SAFETY: a terminated UTF-16 directory and one writable u64; both optional outputs are null.
    let ok = unsafe {
        windows_sys::Win32::Storage::FileSystem::GetDiskFreeSpaceExW(
            wide.as_ptr(),
            &raw mut bytes,
            std::ptr::null_mut(),
            std::ptr::null_mut(),
        )
    };
    if ok == 0 {
        Err(io::Error::last_os_error())
    } else {
        Ok(bytes)
    }
}

/// Report free space on the closest existing parent without creating directories.
///
/// # Errors
/// Returns an I/O error if the cache cannot be located on an accessible directory.
pub fn cache_space(cache: &Path) -> io::Result<CacheSpace> {
    let absolute = std::path::absolute(cache)?;
    for ancestor in absolute.ancestors() {
        match fs::metadata(ancestor) {
            Ok(m) if m.is_dir() => {
                let volume = ancestor.canonicalize()?;
                return Ok(CacheSpace {
                    available: available_bytes(&volume)?,
                    volume,
                });
            }
            Ok(_) => {
                return Err(io::Error::new(
                    io::ErrorKind::NotADirectory,
                    "cache path is not a directory",
                ));
            }
            Err(e) if e.kind() == io::ErrorKind::NotFound => {}
            Err(e) => return Err(e),
        }
    }
    Err(io::Error::new(
        io::ErrorKind::NotFound,
        "cache has no existing ancestor",
    ))
}

/// Build the canonical map, 2D layer and character assets (no motion previews).
///
/// # Errors
/// Returns an error if one or more required asset imports fail.
pub fn import_all(
    game: &Path,
    cache: &Path,
    report: impl Fn(u64, u64) + Sync,
) -> Result<(), String> {
    use crate::{Error, Importer, character_model_path, map_model_path};
    use std::sync::atomic::{AtomicUsize, Ordering};
    let cache = crate::cache_directory(cache, game).map_err(|e| e.to_string())?;
    let importer = Importer::open(game).map_err(|e| e.to_string())?;
    let mut jobs = Vec::new();
    for file in importer.list(".dae.phyre") {
        let Some(local) = file.strip_prefix("ffx_data/gamedata/ps3data/") else {
            continue;
        };
        let parts: Vec<_> = local.split('/').collect();
        match parts.as_slice() {
            [root @ ("map" | "btlmap"), area, name, ..] => {
                let level = format!("/{root}/{area}/{name}/");
                if let Some(model) = map_model_path(&level) {
                    if file == model {
                        jobs.push((0, level));
                    } else if file == model.replacen("/mdl/d3d11/", "/2d/mdl/d3d11/", 1) {
                        jobs.push((1, level));
                    }
                }
            }
            ["chr", _, name, ..]
                if character_model_path(name).as_deref() == Some(file.as_str()) =>
            {
                jobs.push((2, (*name).to_string()));
            }
            _ => {}
        }
    }
    jobs.sort_unstable();
    jobs.dedup();
    let total = jobs.len() as u64;
    report(0, total);
    let next = AtomicUsize::new(0);
    let counts = std::sync::Mutex::new((0_u64, 0_usize));
    std::thread::scope(|scope| {
        for _ in 0..4 {
            scope.spawn(|| {
                while let Some((kind, name)) = jobs.get(next.fetch_add(1, Ordering::Relaxed)) {
                    let result = match kind {
                        0 => importer.import_map(name, &cache),
                        1 => importer.import_map_layers(name, &cache),
                        _ => importer.import_character(name, &cache),
                    };
                    let mut counts = counts
                        .lock()
                        .unwrap_or_else(std::sync::PoisonError::into_inner);
                    counts.0 += 1;
                    counts.1 += usize::from(!matches!(result, Ok(_) | Err(Error::None(_))));
                    report(counts.0, total);
                }
            });
        }
    });
    let (_, failed) = counts
        .into_inner()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    let rig_err = importer.import_rig_maps(&cache).err();
    if failed == 0 && rig_err.is_none() {
        Ok(())
    } else if let Some(e) = rig_err
        && failed == 0
    {
        Err(format!("Could not write character rig maps: {e}"))
    } else {
        Err(format!(
            "Could not prepare {failed} assets. Check cache space or start with on-demand import."
        ))
    }
}

/// Write `<cache>/chr/<model>.rig.json` for every character and monster model
/// in `game` without re-importing any `.glb` files.
///
/// # Errors
/// Returns an error if the cache path is rejected, the archive cannot be opened,
/// or writing a rig map fails.
pub fn import_rig_maps(game: &Path, cache: &Path) -> Result<crate::rig::RigReport, String> {
    let cache = crate::cache_directory(cache, game).map_err(|e| e.to_string())?;
    let importer = crate::Importer::open(game).map_err(|e| e.to_string())?;
    importer
        .import_rig_maps(&cache)
        .map_err(|e| e.to_string())
}
