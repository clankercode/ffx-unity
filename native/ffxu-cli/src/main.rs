// SPDX-License-Identifier: MIT OR Apache-2.0

use ffx_import::Importer;
use sha2::{Digest, Sha256};
use std::collections::BTreeMap;
use std::ffi::OsString;
use std::io;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicUsize, Ordering};

const USAGE: &str = "ffxu doctor --game-dir DIR [--cache DIR]\nffxu import --game-dir DIR --cache DIR [--map LEVEL]... [--character NAME]... [--movie NAME]... [--all] [--include-motions] [--jobs N]\nffxu import --game-dir DIR --list [--include-motions]";
const BUILD: &str = "0537b2a1047f3266e73495cd4e35f63f0777f4231d417699f979954686da686d";
const SUFFIX: &str = ".dae.phyre";
const PREFIX: &str = "ffx_data/gamedata/ps3data/";

#[derive(Clone, Copy, Debug, Eq, Ord, PartialEq, PartialOrd)]
enum Kind {
    Map,
    Layers,
    Character,
    Motions,
    Movie,
}

impl Kind {
    fn name(self) -> &'static str {
        match self {
            Self::Map => "map",
            Self::Layers => "map2d",
            Self::Character => "chr",
            Self::Motions => "chr-motions",
            Self::Movie => "movie",
        }
    }

    fn import(self, importer: &Importer, name: &str, cache: &Path) -> ffx_import::Result<PathBuf> {
        match self {
            Self::Map => importer.import_map(name, cache),
            Self::Layers => importer.import_map_layers(name, cache),
            Self::Character => importer.import_character(name, cache),
            Self::Motions => importer.import_character_motions(name, cache),
            Self::Movie => importer.import_movie(name, cache),
        }
    }
}

type Jobs = BTreeMap<(Kind, String), String>;

// Compare candidates to the importer's canonical archive paths: the archive
// also contains alternate models that classic_request cannot address.
fn classify(path: &str, jobs: &mut Jobs, include_motions: bool) {
    let Some(rel) = path.strip_prefix(PREFIX) else {
        return;
    };
    let parts: Vec<_> = rel.split('/').collect();
    match parts.as_slice() {
        [root @ ("map" | "btlmap"), area, map, .., file] => {
            if file.strip_suffix(SUFFIX) != Some(map) {
                return;
            }
            let level = format!("/{root}/{area}/{map}/");
            if let Some(model) = ffx_import::map_model_path(&level) {
                let kind = if path == model {
                    Kind::Map
                } else if path == model.replacen("/mdl/d3d11/", "/2d/mdl/d3d11/", 1) {
                    Kind::Layers
                } else {
                    return;
                };
                jobs.insert((kind, level), path.to_owned());
            }
        }
        ["chr", _, name, "mdl", "d3d11", _]
            if ffx_import::character_model_path(name).as_deref() == Some(path) =>
        {
            jobs.insert((Kind::Character, (*name).into()), path.to_owned());
            if include_motions {
                jobs.insert((Kind::Motions, (*name).into()), path.to_owned());
            }
        }
        _ => {}
    }
}

#[derive(Default)]
struct Options {
    game: Option<PathBuf>,
    cache: Option<PathBuf>,
    maps: Vec<String>,
    characters: Vec<String>,
    movies: Vec<String>,
    all: bool,
    include_motions: bool,
    list: bool,
    jobs: Option<usize>,
}

fn parse(args: impl IntoIterator<Item = OsString>) -> Result<Options, String> {
    let mut options = Options::default();
    let mut args = args.into_iter();
    while let Some(flag) = args.next() {
        let mut value = || {
            args.next()
                .ok_or_else(|| format!("missing value for {}", flag.to_string_lossy()))
        };
        let mut text = || {
            value()?
                .into_string()
                .map_err(|_| "expected a UTF-8 value".to_owned())
        };
        match flag.to_str() {
            Some("--game-dir") if options.game.is_none() => options.game = Some(value()?.into()),
            Some("--cache") if options.cache.is_none() => options.cache = Some(value()?.into()),
            Some("--map") => options.maps.push(text()?),
            Some("--character") => options.characters.push(text()?),
            Some("--movie") => options.movies.push(text()?),
            Some("--all") if !options.all => options.all = true,
            Some("--include-motions") if !options.include_motions => options.include_motions = true,
            Some("--list") if !options.list => options.list = true,
            Some("--jobs") if options.jobs.is_none() => {
                options.jobs = Some(
                    text()?
                        .parse()
                        .ok()
                        .filter(|n| (1..=6).contains(n))
                        .ok_or("--jobs must be 1–6")?,
                );
            }
            _ => return Err(format!("unexpected option {}", flag.to_string_lossy())),
        }
    }
    Ok(options)
}

fn game_dir(options: &Options) -> Result<PathBuf, String> {
    options
        .game
        .clone()
        .or_else(|| std::env::var_os("FFX_GAME_DIR").map(Into::into))
        .ok_or_else(|| "set --game-dir or FFX_GAME_DIR".into())
}

fn archive_path(game: &Path) -> PathBuf {
    game.join("data/FFX_Data.vbf")
}

const FULL_CACHE_BYTES: u64 = 10_415_295_693; // ceil(9.7 GiB)
const ON_DEMAND_START_BYTES: u64 = 128 * 1024 * 1024;

#[cfg(unix)]
fn available_bytes(path: &Path) -> io::Result<u64> {
    let space = rustix::fs::statvfs(path)?;
    Ok(space.f_bavail.saturating_mul(space.f_frsize))
}

#[cfg(windows)]
fn available_bytes(path: &Path) -> io::Result<u64> {
    use std::os::windows::ffi::OsStrExt;
    let wide: Vec<u16> = path.as_os_str().encode_wide().chain([0]).collect();
    let mut bytes = 0;
    // SAFETY: a terminated UTF-16 path and one writable u64; both optional outputs are null.
    let ok = unsafe {
        windows_sys::Win32::Storage::FileSystem::GetDiskFreeSpaceExW(
            wide.as_ptr(),
            &mut bytes,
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

fn cache_space(cache: &Path) -> io::Result<u64> {
    let absolute = std::path::absolute(cache)?;
    for ancestor in absolute.ancestors() {
        match std::fs::metadata(ancestor) {
            Ok(m) if m.is_dir() => return available_bytes(&ancestor.canonicalize()?),
            Ok(_) => {
                return Err(io::Error::new(
                    io::ErrorKind::NotADirectory,
                    "cache path is not a directory",
                ));
            }
            Err(e) if e.kind() == io::ErrorKind::NotFound => continue,
            Err(e) => return Err(e),
        }
    }
    Err(io::Error::new(
        io::ErrorKind::NotFound,
        "cache has no existing ancestor",
    ))
}

fn doctor(game: &Path, cache: Option<&Path>) -> Result<(), Box<dyn std::error::Error>> {
    // Report all checks even if one fails.
    let archive = ffx_vbf::Archive::open(archive_path(game));
    match &archive {
        Ok(a) => println!("archive: readable, {} entries", a.entries().len()),
        Err(e) => println!("archive: {e}"),
    }
    let hash = (|| -> io::Result<_> {
        let mut hash = Sha256::new();
        io::copy(&mut std::fs::File::open(game.join("FFX.exe"))?, &mut hash)?;
        Ok(format!("{:x}", hash.finalize()))
    })();
    match &hash {
        Ok(h) if h == BUILD => println!("FFX.exe: supported Steam build (SHA-256 {h})"),
        Ok(h) => println!("FFX.exe: unsupported build (SHA-256 {h})"),
        Err(e) => println!("FFX.exe: {e}"),
    }
    let space = cache.map(cache_space).transpose();
    println!(
        "cache estimate: 128 MiB to start on demand (grows with play), 9.7 GiB full with previews"
    );
    match &space {
        Ok(Some(bytes)) => {
            println!(
                "cache: {:.2} GiB available",
                *bytes as f64 / (1u64 << 30) as f64
            );
            if *bytes < FULL_CACHE_BYTES {
                println!("cache: not enough free space for the full import with previews");
            }
        }
        Ok(None) => println!("cache: pass --cache DIR to check free space"),
        Err(e) => println!("cache: {e}"),
    }
    archive?;
    if hash? != BUILD {
        return Err("FFX.exe does not match the pinned core's supported build".into());
    }
    if space?.is_some_and(|bytes| bytes < ON_DEMAND_START_BYTES) {
        return Err("cache has less than the estimated space for starting on demand".into());
    }
    Ok(())
}

fn execute(importer: &Importer, cache: &Path, jobs: &Jobs, workers: usize) -> Result<(), String> {
    let work: Vec<_> = jobs.keys().collect();
    let next = AtomicUsize::default();
    let failed = AtomicUsize::default();
    std::thread::scope(|s| {
        for _ in 0..workers.min(work.len()) {
            s.spawn(|| {
                loop {
                    let i = next.fetch_add(1, Ordering::Relaxed);
                    let Some((kind, name)) = work.get(i) else {
                        break;
                    };
                    match kind.import(importer, name, cache) {
                        Ok(path) => println!(
                            "{}/{} ok {} {} {}",
                            i + 1,
                            work.len(),
                            kind.name(),
                            name,
                            path.display()
                        ),
                        Err(ffx_import::Error::None(msg)) => println!(
                            "{}/{} skipped {} {}: {msg}",
                            i + 1,
                            work.len(),
                            kind.name(),
                            name
                        ),
                        Err(e) => {
                            failed.fetch_add(1, Ordering::Relaxed);
                            println!(
                                "{}/{} failed {} {}: {e}",
                                i + 1,
                                work.len(),
                                kind.name(),
                                name
                            );
                        }
                    }
                }
            });
        }
    });
    match failed.into_inner() {
        0 => Ok(()),
        n => Err(format!("{n} import(s) failed")),
    }
}

fn classify_for_import(path: &str, jobs: &mut Jobs, options: &Options) {
    classify(path, jobs, options.include_motions);
}

fn import(options: &Options, game: &Path) -> Result<(), Box<dyn std::error::Error>> {
    let archive = ffx_vbf::Archive::open(archive_path(game))?;
    let mut jobs = Jobs::new();
    let mut sizes = BTreeMap::new();
    if options.list || options.all {
        for entry in archive.entries() {
            let path = entry.path.to_ascii_lowercase();
            let before = jobs.len();
            classify_for_import(&path, &mut jobs, options);
            if options.list && jobs.len() > before {
                sizes.insert(path, entry.size);
            }
        }
    }
    if options.list {
        for kind in [Kind::Map, Kind::Layers, Kind::Character, Kind::Motions] {
            println!(
                "{}: {}",
                kind.name(),
                jobs.keys().filter(|(k, _)| *k == kind).count()
            );
        }
        let source: u64 = jobs.values().filter_map(|path| sizes.get(path)).sum();
        println!(
            "rough size estimate: {} MiB (model source bytes only; embedded textures, shader data and motions can change it substantially)",
            source.div_ceil(1024 * 1024)
        );
        return Ok(());
    }
    for level in &options.maps {
        let model =
            ffx_import::map_model_path(level).ok_or_else(|| format!("invalid map: {level}"))?;
        let layers = model.replacen("/mdl/d3d11/", "/2d/mdl/d3d11/", 1);
        if archive.find(&model).is_none() && archive.find(&layers).is_none() {
            return Err(format!("map not found: {level}").into());
        }
        for path in [model, layers] {
            if archive.find(&path).is_some() {
                classify_for_import(&path, &mut jobs, options);
            }
        }
    }
    for name in &options.characters {
        let model = ffx_import::character_model_path(name)
            .filter(|p| archive.find(p).is_some())
            .ok_or_else(|| format!("character not found: {name}"))?;
        classify_for_import(&model, &mut jobs, options);
    }
    for name in &options.movies {
        jobs.insert((Kind::Movie, name.to_ascii_lowercase()), String::new());
    }
    if jobs.is_empty() {
        return Err("no import jobs; choose --map, --character, --movie, or --all".into());
    }
    let cache =
        ffx_import::cache_directory(options.cache.as_deref().ok_or("--cache is required")?, game)?;
    drop(archive);
    let importer = Importer::open(game)?;
    println!("queued {} imports", jobs.len());
    execute(&importer, &cache, &jobs, options.jobs.unwrap_or(1))?;
    Ok(())
}

fn run() -> Result<(), Box<dyn std::error::Error>> {
    let mut args = std::env::args_os().skip(1);
    let cmd = args.next();
    match cmd.as_deref().and_then(|s| s.to_str()) {
        Some("doctor") => {
            let o = parse(args)?;
            if o.list
                || o.all
                || o.include_motions
                || !o.maps.is_empty()
                || !o.characters.is_empty()
                || !o.movies.is_empty()
                || o.jobs.is_some()
            {
                return Err("doctor only accepts --game-dir and --cache".into());
            }
            doctor(&game_dir(&o)?, o.cache.as_deref())
        }
        Some("import") => {
            let o = parse(args)?;
            import(&o, &game_dir(&o)?)
        }
        Some("--help" | "-h") | None => {
            println!("{USAGE}");
            Ok(())
        }
        _ => Err("expected doctor or import (see --help)".into()),
    }
}

fn main() -> std::process::ExitCode {
    match run() {
        Ok(()) => std::process::ExitCode::SUCCESS,
        Err(e) => {
            eprintln!("ffxu: {e}");
            std::process::ExitCode::FAILURE
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn imports_only_addressable_models() {
        let mut jobs = Jobs::new();
        for path in [
            "map/bsil/bsil00/mdl/d3d11/bsil00.dae.phyre",
            "map/bsil/bsil00/2d/mdl/d3d11/bsil00.dae.phyre",
            "chr/pc/c001/mdl/d3d11/c001.dae.phyre",
            "chr/pc/c001/mdl/d3d11/c001_alt.dae.phyre",
            "btlmap/test/test00/mdl/d3d11/test00.dae.phyre",
        ] {
            classify(&format!("{PREFIX}{path}"), &mut jobs, true);
        }
        assert_eq!(jobs.len(), 5);
        assert!(jobs.contains_key(&(Kind::Layers, "/map/bsil/bsil00/".into())));
        assert!(jobs.contains_key(&(Kind::Motions, "c001".into())));
    }

    #[test]
    fn movie_is_an_explicit_import_option() {
        assert!(parse(["--movie", "synthetic.webm"].map(OsString::from)).is_ok());
        assert!(parse(["--movie"].map(OsString::from)).is_err());
    }

    #[test]
    fn all_imports_character_preview_only_if_requested() {
        let mut jobs = Jobs::new();
        let path = format!("{PREFIX}chr/pc/c001/mdl/d3d11/c001.dae.phyre");
        let options = parse(["--all"].map(OsString::from)).unwrap();
        classify_for_import(&path, &mut jobs, &options);
        assert!(jobs.contains_key(&(Kind::Character, "c001".into())));
        assert!(!jobs.contains_key(&(Kind::Motions, "c001".into())));
        let options = parse(["--list"].map(OsString::from)).unwrap();
        classify_for_import(&path, &mut jobs, &options);
        assert!(!jobs.contains_key(&(Kind::Motions, "c001".into())));
        let options = parse(["--all", "--include-motions"].map(OsString::from)).unwrap();
        classify_for_import(&path, &mut jobs, &options);
        assert!(jobs.contains_key(&(Kind::Motions, "c001".into())));
    }

    #[test]
    fn cache_space_checks_the_existing_parent_without_creating_cache() {
        let root = Path::new(env!("CARGO_MANIFEST_DIR"));
        let nonexistent = root.join(format!("missing-cache-{}", std::process::id()));
        assert!(cache_space(&nonexistent).is_ok());
        assert!(!nonexistent.exists());
        assert_eq!(
            cache_space(&root.join("Cargo.toml")).unwrap_err().kind(),
            io::ErrorKind::NotADirectory
        );
    }

    #[test]
    fn bounds_worker_count() {
        assert!(parse(["--jobs", "0"].map(OsString::from)).is_err());
        assert!(parse(["--jobs", "7"].map(OsString::from)).is_err());
        assert_eq!(
            parse(["--jobs", "6"].map(OsString::from)).unwrap().jobs,
            Some(6)
        );
    }
}
