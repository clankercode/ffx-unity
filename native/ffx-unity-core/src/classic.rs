// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581.

//! Classic content on Unity's side (docs/importer.md): the game's own maps
//! and characters imported from the player's archive by `ffx-import`, on
//! background threads, into the configured Unity cache folder. Unity asks for
//! one ([`Classic::request`]) and picks the finished ones up each frame
//! ([`Classic::finished`]), then loads the `.glb`.

use std::collections::{HashMap, HashSet};
use std::path::PathBuf;
use std::sync::{Arc, Condvar, Mutex, OnceLock, PoisonError};
use std::time::{Duration, Instant};

use ffx_import::{Importer, Pixels};

mod save_picture;

/// Process-wide importer, available before the game instance starts.
pub(crate) fn classic() -> &'static Classic {
    static CLASSIC: OnceLock<Classic> = OnceLock::new();
    CLASSIC.get_or_init(Classic::default)
}

/// What is imported.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub enum Kind {
    /// A map model, by the scene's level name (`/map/bsil/bsil00/`).
    Map,
    /// A map's 2D layers, by the level name (`/map/kami/kami01/`).
    MapLayers,
    /// A character model, by its name (`c001`).
    Character,
    /// A character model with its motions as glTF animations (the editor's
    /// preview: `ffx_import::Importer::import_character_motions`).
    CharacterMotions,
}

impl Kind {
    /// From Unity's string (`map`, `chr`).
    #[must_use]
    pub fn parse(s: &str) -> Option<Self> {
        match s {
            "map" => Some(Self::Map),
            "map2d" => Some(Self::MapLayers),
            "chr" => Some(Self::Character),
            "chr-motions" => Some(Self::CharacterMotions),
            _ => None,
        }
    }

    /// As Unity's string.
    #[must_use]
    pub fn name(self) -> &'static str {
        match self {
            Self::Map => "map",
            Self::MapLayers => "map2d",
            Self::Character => "chr",
            Self::CharacterMotions => "chr-motions",
        }
    }
}

/// A finished import: the `.glb`, or why not.
#[derive(Debug, Clone)]
pub struct Done {
    /// What was asked.
    pub kind: Kind,
    /// Its name as asked.
    pub name: String,
    /// The `.glb`, or the error.
    pub result: Result<PathBuf, String>,
}

struct Open {
    importer: Arc<Importer>,
    cache: PathBuf,
    /// The game folder (its `FFX.exe`: the music id table).
    game_dir: PathBuf,
    charset: Mutex<Option<(String, ffx_text::Charset)>>,
    display_charset: Mutex<HashMap<ffx_text::Language, Vec<char>>>,
    asked: Mutex<HashSet<(Kind, String)>>,
    done: Mutex<Vec<Done>>,
    progress: Mutex<(u64, u64, u64)>,
    /// The latest imports and their state, newest last (B8's loading screen).
    recent: Mutex<RecentRing>,
    textures: Mutex<Vec<TextureDone>>,
    exits: Mutex<Exits>,
    /// Lane B614: each room's entrances as asked for ([`Classic::room_entrances`]).
    entrances: Mutex<HashMap<u16, Arc<Vec<u16>>>>,
    all_exits_json: OnceLock<String>,
    save_pictures: OnceLock<Option<save_picture::Pictures>>,
}

/// How far an import got ([`Classic::recent`]).
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RecentState {
    /// Asked; its thread has not started work yet.
    Asked,
    /// Importing now.
    Running,
    /// Imported (or nothing to import).
    Done,
    /// The import failed.
    Failed,
}

impl RecentState {
    /// As Unity's string.
    #[must_use]
    pub fn name(self) -> &'static str {
        match self {
            Self::Asked => "asked",
            Self::Running => "running",
            Self::Done => "done",
            Self::Failed => "failed",
        }
    }
}

/// One recent import: what, which, and how far it got. A sequence number orders them.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Recent {
    pub seq: u64,
    pub kind: Kind,
    pub name: String,
    pub state: RecentState,
}

/// How many recent imports are kept (a bounded ring; older ones drop off).
pub const RECENT_KEPT: usize = 256;

/// The latest imports, newest last, at most [`RECENT_KEPT`]: an import already listed moves to a new state in place.
#[derive(Debug, Default)]
pub struct RecentRing {
    rows: std::collections::VecDeque<Recent>,
    seq: u64,
}

impl RecentRing {
    /// Records `kind name` reaching `state`.
    pub fn note(&mut self, kind: Kind, name: &str, state: RecentState) {
        if let Some(entry) = self
            .rows
            .iter_mut()
            .rev()
            .find(|r| r.kind == kind && r.name == name)
        {
            entry.state = state;
            return;
        }
        self.seq += 1;
        if self.rows.len() == RECENT_KEPT {
            self.rows.pop_front();
        }
        self.rows.push_back(Recent {
            seq: self.seq,
            kind,
            name: name.to_string(),
            state,
        });
    }

    /// The rows, oldest first.
    #[must_use]
    pub fn rows(&self) -> Vec<Recent> {
        self.rows.iter().cloned().collect()
    }
}

fn note_recent(open: &Open, kind: Kind, name: &str, state: RecentState) {
    lock(&open.recent).note(kind, name, state);
}

/// A texture asked for in the background ([`Classic::texture_request`]).
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum TextureAsk {
    /// A material texture's face, by the path the model stores.
    Face(String, usize),
    /// A texture by the name the game holds at run time.
    Runtime(String),
}

/// A texture read in the background: the caller's id and the pixels
/// (`None`: not in the archive, or no such face).
pub type TextureDone = (i64, Option<Pixels>);

type TextureJob = (Arc<Open>, i64, TextureAsk);

/// Two decode workers share one queue. The queue is unbounded on purpose: a
/// map load asks for hundreds of faces at once, and a request turned away
/// would leave its texture missing for good (the fetcher caches the answer).
fn texture_pool() -> Option<&'static std::sync::mpsc::Sender<TextureJob>> {
    static POOL: std::sync::OnceLock<Option<std::sync::mpsc::Sender<TextureJob>>> =
        std::sync::OnceLock::new();
    POOL.get_or_init(|| {
        let (tx, rx) = std::sync::mpsc::channel::<TextureJob>();
        let rx = Arc::new(Mutex::new(rx));
        let mut started = false;
        for index in 0..2 {
            let rx = Arc::clone(&rx);
            started |= std::thread::Builder::new()
                .name(format!("ffx-texture-{index}"))
                .spawn(move || {
                    loop {
                        let job = lock(&rx).recv();
                        let Ok((open, id, ask)) = job else { break };
                        let px =
                            std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| match &ask {
                                TextureAsk::Face(path, face) => {
                                    open.importer.texture_rgba(path, *face)
                                }
                                TextureAsk::Runtime(name) => {
                                    open.importer.runtime_texture_rgba(name)
                                }
                            }))
                            .unwrap_or_default();
                        lock(&open.textures).push((id, px));
                    }
                })
                .is_ok();
        }
        started.then_some(tx)
    })
    .as_ref()
}

/// The importer, its cache and the imports under way.
#[derive(Default)]
pub struct Classic {
    open: Mutex<Option<Arc<Open>>>,
    /// The stock movie reads ([`Classic::import_movie_watched`]).
    movies: Mutex<MovieReads>,
    /// Woken whenever a stock movie read ends ([`Classic::reading_movie`]).
    movie_ended: Condvar,
}

/// A stock movie read the player watches (lane B226): the player's own number for
/// the ask, what it tells of how far it is, and whether it has ended (the movie
/// itself is [`MovieReads::files`]'s to tell apart: never two reads of one file).
struct WatchedMovie {
    ask: u64,
    read: Arc<ffx_import::MovieRead>,
    ended: bool,
}

/// The stock movie reads of the process: the watched ones by the player's numbers
/// ([`Classic::import_movie_watched`]; the ones that ended stay, a few, so that their
/// last count can still be read), every read going on by its file (lane B229: never
/// two reads of one file at a time, watched or not) and, of every read, how many run
/// and the most that ever ran at once (the player asks for a movie once at a time;
/// this tells whether it kept its word).
#[derive(Default)]
struct MovieReads {
    /// The movies being read now, each a [`MovieReads::key`].
    files: Vec<String>,
    watched: Vec<WatchedMovie>,
    running: usize,
    most: usize,
}

/// The watched asks kept once ended (their last count stays readable).
const WATCHED_KEPT: usize = 16;

/// Maximum time an unwatched stock movie read ([`Classic::import_movie`]) waits
/// for another read of the same file to finish before giving up (lane B234).
///
/// The largest stock movie in `FFX_Data.vbf` is `end_jp.webm` (618.26 MiB,
/// 9,893 blocks, 7,784 compressed): 1.31 s read+decompress on NVMe, ~20 s on a
/// slow spinning disk (read + cache write); B226's slowest simulated read was
/// 6 s (`--movie-slow-import=6`) and C# self-test callers time out at 60 s.
/// 30 s leaves ample margin for a slow disk on the largest movie while failing
/// cleanly well before C# callers give up.
const UNWATCHED_MOVIE_WAIT: Duration = Duration::from_secs(30);

impl MovieReads {
    /// A movie's name as the reads are told apart by: lower case, without `.webm`.
    fn key(name: &str) -> String {
        let lower = name.to_ascii_lowercase();
        lower.strip_suffix(".webm").unwrap_or(&lower).to_string()
    }

    /// Whether a read of the file `movie` (a [`Self::key`]) is going on.
    fn busy(&self, movie: &str) -> bool {
        self.files.iter().any(|f| f == movie)
    }

    /// Registers a read of the free file `movie` ([`Self::busy`] false): counted, and a
    /// watched one (`watched`: its ask's number and what it tells) kept by its number.
    fn register(&mut self, movie: &str, ask: u64, watched: Option<&Arc<ffx_import::MovieRead>>) {
        self.files.push(movie.to_string());
        if let Some(read) = watched {
            // the number is the player's own: an earlier read with it is gone
            self.watched.retain(|w| w.ask != ask);
            self.watched.push(WatchedMovie {
                ask,
                read: read.clone(),
                ended: false,
            });
            while self.watched.len() > WATCHED_KEPT {
                // the oldest one that ended goes
                match self.watched.iter().position(|w| w.ended) {
                    Some(oldest) => drop(self.watched.remove(oldest)),
                    None => break,
                }
            }
        }
        self.running += 1;
        self.most = self.most.max(self.running);
    }

    /// The read of the file `movie` is over: its file is free again, a watched one is
    /// marked ended by its number, and it is counted out.
    fn end(&mut self, movie: &str, watched: Option<(u64, &Arc<ffx_import::MovieRead>)>) {
        if let Some(i) = self.files.iter().position(|f| f == movie) {
            drop(self.files.swap_remove(i));
        }
        if let Some((ask, read)) = watched {
            let ended = self
                .watched
                .iter_mut()
                .find(|w| w.ask == ask && Arc::ptr_eq(&w.read, read));
            if let Some(w) = ended {
                w.ended = true;
            }
        }
        self.running = self.running.saturating_sub(1);
    }
}

/// How far a watched stock movie read has got ([`Classic::movie_read`]).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct MovieProgress {
    /// The bytes of the movie read from the archive so far.
    pub done: u64,
    /// The movie's size in bytes (0 until the archive has found it).
    pub total: u64,
    /// The read is going on.
    pub going: bool,
    /// The stock movie reads running now.
    pub running: usize,
    /// The most stock movie reads that ran at once.
    pub most: usize,
}

/// Counts a stock movie read as running until dropped, frees its file and marks a
/// watched one ended: also when the read panics, so that the file is never left
/// taken and one is never taken for going on.
struct MovieReading<'a> {
    registry: &'a Mutex<MovieReads>,
    /// Woken when any read ends: the reads waiting for a file look again.
    ended: &'a Condvar,
    movie: String,
    watched: Option<(u64, Arc<ffx_import::MovieRead>)>,
}

impl Drop for MovieReading<'_> {
    fn drop(&mut self) {
        lock(self.registry).end(&self.movie, self.watched.as_ref().map(|(ask, read)| (*ask, read)));
        self.ended.notify_all();
    }
}

/// A map's level and where its script jumps to ([`Classic::map_exits`]).
#[derive(Debug, Clone, Default)]
pub struct MapExits {
    /// The level the map's event most likely shows (`/map/bsil/bsil02/`;
    /// empty when not known).
    pub level: String,
    /// The maps its event script jumps to with constant arguments, each
    /// with its level (`ffx_import::Importer::map_exits`).
    pub exits: Vec<(u16, String)>,
}

type Exits = HashMap<u16, Option<Arc<MapExits>>>;

fn lock<T>(m: &Mutex<T>) -> std::sync::MutexGuard<'_, T> {
    m.lock().unwrap_or_else(PoisonError::into_inner)
}

impl Classic {
    /// Opens the player's archive in `game_dir` (read only) with `cache` as
    /// the output folder.
    ///
    /// # Errors
    /// When the archive cannot be opened.
    pub fn open(&self, game_dir: &std::path::Path, cache: PathBuf) -> Result<(), String> {
        let game_dir = game_dir.canonicalize().map_err(|e| e.to_string())?;
        let cache = ffx_import::cache_directory(&cache, &game_dir).map_err(|e| e.to_string())?;
        if lock(&self.open)
            .as_ref()
            .is_some_and(|o| o.game_dir == game_dir && o.cache == cache)
        {
            return Ok(());
        }
        let importer = Importer::open(&game_dir).map_err(|e| e.to_string())?;
        *lock(&self.open) = Some(Arc::new(Open {
            importer: Arc::new(importer),
            cache,
            game_dir,
            charset: Mutex::default(),
            display_charset: Mutex::default(),
            asked: Mutex::default(),
            done: Mutex::default(),
            progress: Mutex::default(),
            recent: Mutex::default(),
            textures: Mutex::default(),
            exits: Mutex::default(),
            entrances: Mutex::default(),
            all_exits_json: OnceLock::new(),
            save_pictures: OnceLock::new(),
        }));
        Ok(())
    }

    /// The game's encoded `text` as UTF-8 in `language`'s character set
    /// (loaded from the archive on first use); `None` without the archive.
    #[must_use]
    pub fn decode(&self, language: &str, text: &[u8]) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let mut cs = lock(&open.charset);
        if cs.as_ref().is_none_or(|(l, _)| l != language) {
            let charset = open.importer.charset(language).ok()?;
            *cs = Some((language.to_string(), charset));
        }
        cs.as_ref().map(|(_, c)| c.decode(text))
    }

    /// Game glyphs with complete TO control tokens, rather than the lossless
    /// codec's `{c:index}` escapes for duplicate glyphs and display aliases.
    pub fn decode_display(&self, language: &str, bytes: &[u8]) -> Option<String> {
        let language = ffx_text::Language::from_code(language)?;
        let open = lock(&self.open).clone()?;
        let mut tables = lock(&open.display_charset);
        if let std::collections::hash_map::Entry::Vacant(e) = tables.entry(language) {
            let table = open.importer.read(&language.charset_path()).ok()?;
            e.insert(std::str::from_utf8(&table).ok()?.chars().collect());
        }
        Some(crate::message_text::display(
            bytes,
            language,
            &tables[&language],
        ))
    }

    /// Display-form decoding of game text (lane B16b context-based opening quotes and complete TO tokens),
    /// falling back to lossless [`Self::decode`] if the display charset table cannot be loaded.
    #[must_use]
    pub fn decode_for_display(&self, language: &str, text: &[u8]) -> Option<String> {
        self.decode_display(language, text)
            .or_else(|| self.decode(language, text))
    }

    pub fn loc_text_for(
        &self,
        language: &str,
        index: u32,
        encoding: crate::abi::message_text::LocEncoding,
    ) -> Option<String> {
        use crate::abi::message_text::LocEncoding;
        match encoding {
            LocEncoding::GameCode => {
                let open = lock(&self.open).clone()?;
                let text = open.importer.loc_text(language, index)?;
                self.decode_display(language, &text)
            }
            LocEncoding::Utf8 => self.loc_text_utf8(language, index),
        }
    }

    /// The battle command, item, monster ability, auto-ability or key item
    /// `id`'s name in `language` as text; `None` without the archive or such a
    /// record.
    #[must_use]
    pub fn kernel_name(&self, language: &str, id: u16) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let name = open.importer.kernel_name(language, id)?;
        self.decode_for_display(language, &name)
    }

    /// The help description of kernel record `id` (item, command, auto-ability,
    /// key item; lane B151) in `language` as text; `None` without the archive
    /// or such a record.
    #[must_use]
    pub fn kernel_help(&self, language: &str, id: u16) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let help = open.importer.kernel_help(language, id)?;
        self.decode_for_display(language, &help)
    }

    /// Initial Overdrive mode learning thresholds for character `chr` from
    /// `ply_save.bin` (`+0x60..+0x88`, lane B162).
    #[must_use]
    pub fn ply_save_limit_thresholds(&self, language: &str, chr: u8) -> Option<[u16; 20]> {
        let open = lock(&self.open).clone()?;
        open.importer.ply_save_limit_thresholds(language, chr)
    }

    /// The learned-command words character `chr` starts with, from
    /// `ply_save.bin` (`+0x3e..+0x4a`, lane B431).
    #[must_use]
    pub fn ply_save_learned(&self, chr: u8) -> Option<[u16; 6]> {
        let open = lock(&self.open).clone()?;
        open.importer.ply_save_learned(chr)
    }

    /// The commands the Sphere Grid's node kinds teach, from `panel.bin`
    /// (`ffx_import::Importer::grid_taught_commands`, lane B431).
    #[must_use]
    pub fn grid_taught_commands(&self) -> Option<Vec<u16>> {
        let open = lock(&self.open).clone()?;
        open.importer.grid_taught_commands()
    }

    /// Sphere grid node kind `kind`'s name in `language`, decoded
    /// (`ffx_import::Importer::grid_node_name`).
    #[must_use]
    pub fn grid_node_name(&self, language: &str, kind: u16) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let name = open.importer.grid_node_name(language, kind)?;
        self.decode_for_display(language, &name)
    }

    /// The save list's place name `index` in `language`, decoded
    /// (`ffx_import::Importer::place_name`).
    #[must_use]
    pub fn place_name(&self, language: &str, index: u16) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let name = open.importer.place_name(language, index)?;
        self.decode_for_display(language, &name)
    }

    pub fn save_picture(&self, place: u32, position: [f32; 3], japanese: bool) -> Option<Vec<u8>> {
        let open = lock(&self.open).clone()?;
        let pictures = open
            .save_pictures
            .get_or_init(|| {
                let swf = open
                    .importer
                    .read("ffx_data/gamedata/ps3data/flash/saveload_jp.swf")
                    .ok()?;
                save_picture::Pictures::parse(&swf)
            })
            .as_ref()?;
        let number = save_picture::number(place, position);
        pictures
            .get(if number == 0 && japanese { 999 } else { number })
            .or_else(|| pictures.get(number))
            .map(<[u8]>::to_vec)
    }

    /// A piece of gear's name in `language`, decoded
    /// (`ffx_import::Importer::weapon_name`).
    #[must_use]
    pub fn weapon_name(
        &self,
        language: &str,
        name: u16,
        character: u8,
        kana: bool,
    ) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let text = open.importer.weapon_name(language, name, character, kana)?;
        self.decode_for_display(language, &text)
    }

    /// Lane B145: the clip motion `number` of character `name` starts with, as
    /// [`ffx_import::chars::MotionClip::to_bytes`] (`ffx_import::Importer::motion_clip`); `None`
    /// when unavailable. The battle's reserve portraits play their idles with it.
    #[must_use]
    pub fn motion_clip(&self, name: &str, number: u16) -> Option<Vec<u8>> {
        let open = lock(&self.open).clone()?;
        open.importer.motion_clip(name, number).map(|c| c.to_bytes())
    }

    /// As [`Self::motion_clip`] of `owner`, on the bones of `model`, which borrows its motions
    /// (`ffx_import::Importer::motion_clip_for`); `None` also when `model` does not.
    #[must_use]
    pub fn motion_clip_for(&self, model: &str, owner: &str, number: u16) -> Option<Vec<u8>> {
        let open = lock(&self.open).clone()?;
        open.importer.motion_clip_for(model, owner, number).map(|c| c.to_bytes())
    }

    /// Lane B252: model `name`'s base element per model from its `.chr`
    /// (`ffx_import::Importer::model_bases`); empty when unavailable.
    #[must_use]
    pub fn model_bases(&self, name: &str) -> Vec<u16> {
        lock(&self.open).clone().map(|open| open.importer.model_bases(name)).unwrap_or_default()
    }

    /// Lane B252: model `name`'s battle idle motion number from its `.chr`
    /// (`ffx_import::Importer::battle_idle`); `None` when unavailable.
    #[must_use]
    pub fn battle_idle(&self, name: &str) -> Option<u16> {
        let open = lock(&self.open).clone()?;
        open.importer.battle_idle(name)
    }

    /// A piece of gear's 3D model id (`0x4001..0x4062`, weapon or armour) from
    /// `w_name.bin` (`ffx_import::Importer::weapon_model`, lane B107); 0 when
    /// unavailable.
    #[must_use]
    pub fn weapon_model(&self, name: u16, character: u8) -> u16 {
        let Some(open) = lock(&self.open).clone() else {
            return 0;
        };
        open.importer.weapon_model(name, character).unwrap_or(0)
    }

    /// An item's 2D icon index on sheet `0x3dc0` from `item.bin` byte `+0x14`
    /// (`ffx_import::Importer::item_icon`, lane B121); `None` when unavailable
    /// or not an item id.
    #[must_use]
    pub fn item_icon(&self, id: u16) -> Option<u8> {
        let open = lock(&self.open).clone()?;
        open.importer.item_icon(id)
    }

    /// Line `index` of the localisation kit in `language`, decoded
    /// (`ffx_import::Importer::loc_text`).
    #[must_use]
    pub fn loc_text(&self, language: &str, index: u32) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let text = open.importer.loc_text(language, index)?;
        self.decode_for_display(language, &text)
    }

    /// Line `index` of the localisation kit in `language` as UTF-8 text: the
    /// lines the game hands its Flash pages and tips (the Esc menu's, the
    /// boosters' tips: `IggyValueSetStringUTF8RS`) are stored as UTF-8,
    /// not in the game's encoding (invalid bytes replaced).
    #[must_use]
    pub fn loc_text_utf8(&self, language: &str, index: u32) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let text = open.importer.loc_text(language, index)?;
        Some(String::from_utf8_lossy(&text).into_owned())
    }

    /// Flash movie `name` (`chocobo.swf`) from the archive, parsed
    /// (`ffx_import::Importer::flash_movie`).
    #[must_use]
    pub fn flash_movie(&self, name: &str) -> Option<Arc<ffx_import::flash::Movie>> {
        let open = lock(&self.open).clone()?;
        open.importer.flash_movie(name)
    }

    /// An original movie copied to the local classic cache; the game archive is read only.
    /// Never two reads of one file at a time (lane B229): a read of a file another
    /// read is still copying waits up to [`UNWATCHED_MOVIE_WAIT`] for it to end, then
    /// goes on (as a rule the file is in the cache by then), or fails with a timeout
    /// error if the holder does not finish in time (lane B234).
    ///
    /// # Errors
    /// Why not: the library is not open, the name is invalid, the archive
    /// has no such movie, the cache cannot be written, or another read of the
    /// same file did not finish within [`UNWATCHED_MOVIE_WAIT`].
    pub fn import_movie(&self, name: &str) -> Result<PathBuf, String> {
        self.read_movie(0, name, None)
    }

    /// An original movie copied to the local classic cache, its read watched
    /// (lane B226): the player gives the ask its own number `ask` and, while it
    /// runs, asks how far it has got ([`Classic::movie_read`]: a read that is
    /// slow keeps growing its bytes, one that is lost does not) and may end it
    /// ([`Classic::cancel_movie_read`]). Never two reads of one file at a time:
    /// a watched ask for a movie another read, watched or not, is still copying
    /// fails at once with "already being read".
    ///
    /// # Errors
    /// As [`Classic::import_movie`], when the movie is already being read, and
    /// when the read was cancelled.
    pub fn import_movie_watched(&self, ask: u64, name: &str) -> Result<PathBuf, String> {
        if ask == 0 {
            return Err("a watched read needs a number other than 0".to_string());
        }
        self.read_movie(ask, name, Some(Arc::new(ffx_import::MovieRead::default())))
    }

    /// How far the watched stock movie read `ask` has got: the bytes read and
    /// of how many, whether it is going on, and how many stock movie reads run
    /// now and ever ran at once (lane B226). An ask that was not made, or whose
    /// count is no longer kept, reads as not going on with no bytes.
    #[must_use]
    pub fn movie_read(&self, ask: u64) -> MovieProgress {
        use std::sync::atomic::Ordering::Relaxed;
        let movies = lock(&self.movies);
        let (done, total, going) = movies
            .watched
            .iter()
            .rev()
            .find(|w| w.ask == ask)
            .map_or((0, 0, false), |w| {
                (
                    w.read.done.load(Relaxed),
                    w.read.total.load(Relaxed),
                    !w.ended,
                )
            });
        MovieProgress {
            done,
            total,
            going,
            running: movies.running,
            most: movies.most,
        }
    }

    /// Tells the watched stock movie read `ask` to end at its next block. False
    /// when no such read is going on (ended, cancelled already, or never made).
    pub fn cancel_movie_read(&self, ask: u64) -> bool {
        use std::sync::atomic::Ordering::Relaxed;
        let movies = lock(&self.movies);
        match movies.watched.iter().rev().find(|w| w.ask == ask) {
            Some(w) if !w.ended => {
                w.read.cancel.store(true, Relaxed);
                true
            }
            _ => false,
        }
    }

    /// [`Classic::import_movie`] and [`Classic::import_movie_watched`]: the read is
    /// registered by its file ([`Classic::reading_movie`]) and goes on.
    fn read_movie(
        &self,
        ask: u64,
        name: &str,
        watched: Option<Arc<ffx_import::MovieRead>>,
    ) -> Result<PathBuf, String> {
        let unwatched = ffx_import::MovieRead::default();
        self.reading_movie(name, ask, watched.as_ref(), || {
            lock(&self.open)
                .clone()
                .ok_or_else(|| "the classic library is not open".to_string())
                .and_then(|open| {
                    open.importer
                        .import_movie_watched(name, &open.cache, watched.as_deref().unwrap_or(&unwatched))
                        .map_err(|e| e.to_string())
                })
        })
    }

    /// Runs `body` as a read of the stock movie `name` (lane B229: the rule of the
    /// stock movie reads, with no library needed). Never two reads of one file at a
    /// time: every read going on is registered by its file ([`MovieReads::key`]).
    /// A second watched ask (`watched`: its number and what it tells) for a file
    /// another read is still copying is refused at once, as lane B226 made it; an
    /// unwatched read waits up to [`UNWATCHED_MOVIE_WAIT`] for that read to end
    /// (woken whenever any read ends), then goes on or gives up (lane B234). The
    /// registry's mutex is held only while it is looked at, never while `body` runs
    /// or the read waits. The read is counted until `body` is over, also when it
    /// panics, and a watched one is marked ended by its number then.
    fn reading_movie<T>(
        &self,
        name: &str,
        ask: u64,
        watched: Option<&Arc<ffx_import::MovieRead>>,
        body: impl FnOnce() -> Result<T, String>,
    ) -> Result<T, String> {
        self.reading_movie_within(name, ask, watched, UNWATCHED_MOVIE_WAIT, || {}, body)
    }

    /// As [`Classic::reading_movie`], with an explicit wait bound for unwatched reads
    /// (`wait_limit`) and a hook (`on_wait`) called once right before the first wait
    /// while the registry mutex is still held (used by tests to synchronize without
    /// sleeps).
    fn reading_movie_within<T>(
        &self,
        name: &str,
        ask: u64,
        watched: Option<&Arc<ffx_import::MovieRead>>,
        wait_limit: Duration,
        mut on_wait: impl FnMut(),
        body: impl FnOnce() -> Result<T, String>,
    ) -> Result<T, String> {
        let movie = MovieReads::key(name);
        let counting = {
            let mut movies = lock(&self.movies);
            let mut deadline: Option<Instant> = None;
            loop {
                if !movies.busy(&movie) {
                    movies.register(&movie, ask, watched);
                    break MovieReading {
                        registry: &self.movies,
                        ended: &self.movie_ended,
                        movie,
                        watched: watched.map(|read| (ask, read.clone())),
                    };
                }
                if watched.is_some() {
                    return Err(format!("already being read: {movie}"));
                }
                let until = *deadline.get_or_insert_with(|| {
                    on_wait();
                    Instant::now() + wait_limit
                });
                let left = until.saturating_duration_since(Instant::now());
                if left.is_zero() {
                    return Err(format!("timed out waiting for another read: {movie}"));
                }
                let (guard, _) = self
                    .movie_ended
                    .wait_timeout(movies, left)
                    .unwrap_or_else(PoisonError::into_inner);
                movies = guard;
            }
        };
        let result = body();
        drop(counting);
        result
    }

    /// The game's sounds of kind `kind` (`music`, `sfx`, `voice`) by id, with
    /// their names and samples (`ffx_import::sounds`; `language` for sound
    /// effects and voice: `us`, `jp`).
    #[must_use]
    pub fn sounds(&self, kind: &str, language: &str) -> Vec<ffx_import::sounds::Sound> {
        let Some(open) = lock(&self.open).clone() else {
            return Vec::new();
        };
        match kind {
            "music" => open.importer.music_sounds(&open.game_dir.join("FFX.exe")),
            "sfx" => open.importer.sfx_sounds(language),
            "voice" => open.importer.voice_sounds(language),
            _ => Vec::new(),
        }
    }

    /// The archive's paths containing `needle` (lower case), sorted.
    #[must_use]
    pub fn list(&self, needle: &str) -> Vec<String> {
        lock(&self.open)
            .clone()
            .map(|o| o.importer.list(needle))
            .unwrap_or_default()
    }

    /// Sample `sample` of the archive's bank `bank`, decoded.
    #[must_use]
    pub fn sound_pcm(&self, bank: &str, sample: u32) -> Option<ffx_import::sounds::Pcm> {
        let open = lock(&self.open).clone()?;
        open.importer.sound_pcm(bank, sample)
    }

    /// A material texture's face as PNG (`ffx_import::Importer::texture_png`).
    #[must_use]
    pub fn texture_png(&self, path: &str, face: usize) -> Option<Vec<u8>> {
        let open = lock(&self.open).clone()?;
        open.importer.texture_png(path, face)
    }

    /// A texture by its run-time name as PNG (`ffx_import::Importer::runtime_texture_png`).
    #[must_use]
    pub fn runtime_texture_png(&self, name: &str) -> Option<Vec<u8>> {
        let open = lock(&self.open).clone()?;
        open.importer.runtime_texture_png(name)
    }

    /// A texture's pixels now (on the calling thread).
    #[must_use]
    pub fn texture_rgba(&self, ask: &TextureAsk) -> Option<Pixels> {
        let open = lock(&self.open).clone()?;
        match ask {
            TextureAsk::Face(path, face) => open.importer.texture_rgba(path, *face),
            TextureAsk::Runtime(name) => open.importer.runtime_texture_rgba(name),
        }
    }

    /// Queues texture decoding on the shared two-worker pool. False when
    /// the archive is not open or no worker could start; no completion
    /// follows then.
    pub fn texture_request(&self, id: i64, ask: TextureAsk) -> bool {
        let Some(open) = lock(&self.open).clone() else {
            return false;
        };
        texture_pool().is_some_and(|pool| pool.send((open, id, ask)).is_ok())
    }

    /// The textures read since the last call, by id (`None`: not in the
    /// archive, or no such face).
    #[must_use]
    pub fn textures_finished(&self) -> Vec<TextureDone> {
        lock(&self.open)
            .clone()
            .map_or_else(Vec::new, |o| std::mem::take(&mut *lock(&o.textures)))
    }

    /// Whether a material texture is a cube map.
    #[must_use]
    pub fn texture_is_cube(&self, path: &str) -> bool {
        lock(&self.open)
            .clone()
            .is_some_and(|o| o.importer.texture_is_cube(path))
    }

    /// Which of `names` an effect variant switches on
    /// (`ffx_import::Importer::effect_switches`).
    #[must_use]
    pub fn effect_switches(&self, effect: &str, names: &[&str]) -> Vec<String> {
        lock(&self.open).clone().map_or_else(Vec::new, |o| {
            o.importer
                .effect_switches(effect, names)
                .into_iter()
                .map(str::to_string)
                .collect()
        })
    }

    /// Every field map in the map catalogue with its exits (the map numbers its event script
    /// jumps to with constant arguments, without repeats), the sorted unique entrance ids
    /// targeted for each destination map, and the per-exit `story_progress` condition derived
    /// from each room's Atel script:
    /// `{"maps":{"70":[...],...},"entrances":{"70":[0,1,2],...},"conditions":{"70":{"17":{"kind":"always"},...}}}`.
    /// Cached per open archive so two-pass `ReadText` sizing never rescans the archive (lane B64/B66/B137).
    /// `None` without the archive.
    #[must_use]
    pub fn all_map_exits(&self) -> Option<String> {
        let o = lock(&self.open).clone()?;
        let cached = o.all_exits_json.get_or_init(|| {
            let table = o.importer.map_table();
            let mut by_map = serde_json::Map::new();
            let mut by_cond = serde_json::Map::new();
            let mut entrances_by_map: std::collections::BTreeMap<
                u16,
                std::collections::BTreeSet<u8>,
            > = std::collections::BTreeMap::new();
            for level in &table.levels {
                for event in &level.events {
                    let mut to: Vec<u16> = Vec::new();
                    let mut cond_map = serde_json::Map::new();
                    if let Ok(bytes) = o.importer.read(&event.script)
                        && let Ok(container) = ffx_script::Container::parse(bytes)
                    {
                        for (m, e) in ffx_import::exits::exits(&container.script) {
                            if !to.contains(&m) {
                                to.push(m);
                            }
                            entrances_by_map.entry(m).or_default().insert(e);
                        }
                        for (m, cond) in ffx_import::exits::exit_conditions(&container.script) {
                            let kind = cond.kind_name();
                            let val = match kind {
                                "always" | "unknown" => serde_json::json!({"kind": kind}),
                                "story" => {
                                    let ranges: Vec<[u16; 2]> = cond
                                        .open
                                        .intervals()
                                        .iter()
                                        .map(|&(a, b)| [a, b])
                                        .collect();
                                    serde_json::json!({"kind": kind, "open": ranges})
                                }
                                _ => {
                                    let open: Vec<[u16; 2]> = cond
                                        .open
                                        .intervals()
                                        .iter()
                                        .map(|&(a, b)| [a, b])
                                        .collect();
                                    let possible: Vec<[u16; 2]> = cond
                                        .possible
                                        .intervals()
                                        .iter()
                                        .map(|&(a, b)| [a, b])
                                        .collect();
                                    serde_json::json!({"kind": kind, "open": open, "possible": possible})
                                }
                            };
                            cond_map.insert(m.to_string(), val);
                        }
                    }
                    by_map.insert(event.map.to_string(), serde_json::json!(to));
                    if !cond_map.is_empty() {
                        by_cond.insert(event.map.to_string(), serde_json::Value::Object(cond_map));
                    }
                }
            }
            let mut by_entrance = serde_json::Map::new();
            for (m, set) in entrances_by_map {
                let list: Vec<u8> = set.into_iter().collect();
                by_entrance.insert(m.to_string(), serde_json::json!(list));
            }
            serde_json::json!({
                "maps": by_map,
                "entrances": by_entrance,
                "conditions": by_cond,
            })
            .to_string()
        });
        Some(cached.clone())
    }

    /// The map catalogue (`ffx_import::Importer::map_catalogue`) as JSON,
    /// with place names in `languages` (empty: all eight); `None` without
    /// the archive. The first call reads every event script (a few tenths
    /// of a second); later ones reuse that.
    #[must_use]
    pub fn map_catalogue(&self, languages: &[&str]) -> Option<String> {
        lock(&self.open)
            .clone()
            .map(|o| o.importer.map_catalogue(languages).to_string())
    }

    /// The textures `level`'s 3D model samples and the parts drawn with
    /// each (`ffx_import::Importer::texture_uses`) as JSON:
    /// `{"model": ID, "textures": [{"id", "samplers", "parts"}]}`, the part
    /// IDs relative to the model (`#<node>/<k>`); `None` without the archive
    /// or a 3D model, or when it does not parse.
    #[must_use]
    pub fn texture_uses(&self, level: &str) -> Option<String> {
        let o = lock(&self.open).clone()?;
        let path = o.importer.map_model(level)?;
        let uses = o.importer.texture_uses(&path).ok()?;
        let model = ffx_import::ids::model_id(&path);
        let textures: Vec<serde_json::Value> = uses
            .into_iter()
            .map(|u| {
                let parts: Vec<&str> = u
                    .parts
                    .iter()
                    .map(|p| p.strip_prefix(model.as_str()).unwrap_or(p))
                    .collect();
                serde_json::json!({"id": u.texture, "samplers": u.samplers, "parts": parts})
            })
            .collect();
        Some(serde_json::json!({"model": model, "textures": textures}).to_string())
    }

    /// `level`'s game data (`ffx_import::Importer::map_game_data`: walk
    /// meshes, scene cameras, entrances, workers) as JSON; `None` without the
    /// archive or for a level the catalogue does not have.
    #[must_use]
    pub fn map_game_data(&self, level: &str) -> Option<String> {
        let o = lock(&self.open).clone()?;
        o.importer.map_game_data(level).map(|v| v.to_string())
    }

    /// The archive's characters as JSON (`ffx_import::Importer::character_list`:
    /// model, kind, motions, the game's names in `languages`, attachment
    /// points); `None` without the archive.
    #[must_use]
    pub fn character_list(&self, languages: &[&str]) -> Option<String> {
        let o = lock(&self.open).clone()?;
        let charsets: Vec<(&str, ffx_text::Charset)> = languages
            .iter()
            .filter_map(|l| o.importer.charset(l).ok().map(|c| (*l, c)))
            .collect();
        let decode = |lang: &str, b: &[u8]| {
            charsets
                .iter()
                .find(|(l, _)| *l == lang)
                .map(|(_, c)| c.decode(b))
        };
        Some(o.importer.character_list(languages, decode).to_string())
    }

    /// Model `name`'s PS2 skeleton as JSON (`ffx_import::Importer::character_skeleton`):
    /// `[{"parent", "t", "r", "s"}]` per element (`parent` -1 for a root);
    /// `None` without the archive or the `.chr`.
    #[must_use]
    pub fn character_skeleton(&self, name: &str) -> Option<String> {
        let o = lock(&self.open).clone()?;
        let bones = o.importer.character_skeleton(name)?;
        let list: Vec<serde_json::Value> = bones
            .iter()
            .map(|b| {
                serde_json::json!({"parent": b.parent.map_or(-1, i32::from), "t": b.translation, "r": b.rotation, "s": b.scale})
            })
            .collect();
        Some(serde_json::Value::Array(list).to_string())
    }

    /// Lane B28: model `name`'s attachment points as JSON
    /// (`ffx_import::Importer::character_points`: `[{"id", "kind", "element",
    /// "offset"}]`, the `.chr`'s table that `Ch_OptposCalc` reads). Point 1 is
    /// the head the game aims at; `element` is the bone it hangs on. `None`
    /// without the archive.
    #[must_use]
    pub fn character_points(&self, name: &str) -> Option<String> {
        let o = lock(&self.open).clone()?;
        let list: Vec<serde_json::Value> = o
            .importer
            .character_points(name)
            .iter()
            .map(|p| serde_json::json!({"id": p.id, "kind": p.kind, "element": p.element, "offset": p.offset}))
            .collect();
        Some(serde_json::Value::Array(list).to_string())
    }

    /// Lane B302: whether sibling `data/FFX2_Data.vbf` is present beside `FFX_Data.vbf`.
    #[must_use]
    pub fn has_x2_archive(&self) -> bool {
        let Some(o) = lock(&self.open).clone() else {
            return false;
        };
        o.importer.has_x2_archive()
    }

    /// Lane B208: model `name`'s per-strand PS2 cloth parameters as JSON
    /// (`ffx_import::Importer::character_cloth_params`). `None` without the archive.
    #[must_use]
    pub fn character_cloth_params(&self, name: &str) -> Option<String> {
        let o = lock(&self.open).clone()?;
        let list: Vec<serde_json::Value> = o
            .importer
            .character_cloth_params(name)
            .iter()
            .map(|s| {
                serde_json::json!({
                    "model": s.model,
                    "strand": s.strand,
                    "gravity": s.gravity,
                    "damping": s.damping,
                    "fixedPts": s.fixed_pts,
                    "totalPts": s.total_pts,
                    "anchors": s.anchors,
                    "collisions": s.collisions,
                    "maxRods": s.max_rods,
                    "minRods": s.min_rods,
                    "fixRods": s.fix_rods,
                })
            })
            .collect();
        Some(serde_json::Value::Array(list).to_string())
    }

    /// The developers' saves (`ffx_import::Importer::dev_saves`); empty
    /// without the archive.
    #[must_use]
    pub fn dev_saves(&self) -> Vec<ffx_import::DevSave> {
        lock(&self.open)
            .clone()
            .map(|o| o.importer.dev_saves())
            .unwrap_or_default()
    }

    /// The latest imports (at most [`RECENT_KEPT`]), oldest first.
    pub(crate) fn recent(&self) -> Vec<Recent> {
        lock(&self.open)
            .as_ref()
            .map_or_else(Vec::new, |open| lock(&open.recent).rows())
    }

    pub(crate) fn progress(&self) -> (u64, u64, u64) {
        lock(&self.open)
            .as_ref()
            .map_or((0, 0, 0), |open| *lock(&open.progress))
    }

    /// Imports `name` on a thread of its own (once: a repeated ask while
    /// it runs or after it finished does nothing). False when the archive
    /// is not open.
    pub fn request(&self, kind: Kind, name: &str) -> bool {
        let Some(open) = lock(&self.open).clone() else {
            return false;
        };
        if !lock(&open.asked).insert((kind, name.to_string())) {
            return true;
        }
        lock(&open.progress).0 += 1;
        note_recent(&open, kind, name, RecentState::Asked);
        let name = name.to_string();
        let worker = Arc::clone(&open);
        let asked_name = name.clone();
        let spawned = std::thread::Builder::new()
            .name(format!("ffx-import {}", kind.name()))
            .spawn(move || {
                note_recent(&worker, kind, &name, RecentState::Running);
                let r = match kind {
                    Kind::Map => worker.importer.import_map(&name, &worker.cache),
                    Kind::MapLayers => worker.importer.import_map_layers(&name, &worker.cache),
                    Kind::Character => worker.importer.import_character(&name, &worker.cache),
                    Kind::CharacterMotions => worker
                        .importer
                        .import_character_motions(&name, &worker.cache),
                };
                let size = r
                    .as_ref()
                    .ok()
                    .and_then(|p| std::fs::metadata(p).ok())
                    .map_or(0, |m| m.len());
                {
                    let mut progress = lock(&worker.progress);
                    progress.1 += 1;
                    progress.2 = progress.2.saturating_add(size);
                }
                let state = match &r {
                    Ok(_) | Err(ffx_import::Error::None(_)) => RecentState::Done,
                    Err(_) => RecentState::Failed,
                };
                note_recent(&worker, kind, &name, state);
                lock(&worker.done).push(Done {
                    kind,
                    name,
                    result: r.map_err(|e| e.to_string()),
                });
            });
        if spawned.is_err() {
            note_recent(&open, kind, &asked_name, RecentState::Failed);
            lock(&open.asked).remove(&(kind, asked_name));
            lock(&open.progress).0 -= 1;
        }
        spawned.is_ok()
    }

    /// Map number `map`'s level and exits (its event from `eventid.bin`, the
    /// maps its script jumps to: `ffx_import::Importer::map_exits`), read on
    /// a thread of its own on the first ask; `None` until then and without
    /// the archive.
    #[must_use]
    pub fn map_exits(&self, map: u16) -> Option<Arc<MapExits>> {
        let open = lock(&self.open).clone()?;
        let mut all = lock(&open.exits);
        if let Some(x) = all.get(&map) {
            return x.clone();
        }
        all.insert(map, None);
        drop(all);
        let worker = Arc::clone(&open);
        let spawned = std::thread::Builder::new()
            .name("ffx-import exits".into())
            .spawn(move || {
                let imp = &worker.importer;
                let level = |m: u16| {
                    imp.event_name(m)
                        .and_then(|e| ffx_import::exits::event_level(&e))
                        .unwrap_or_default()
                };
                // each map once (a map is often entered at several entrances)
                let mut to: Vec<(u16, String)> = Vec::new();
                for (m, _) in imp.map_exits(map) {
                    if !to.iter().any(|&(x, _)| x == m) {
                        to.push((m, level(m)));
                    }
                }
                let x = MapExits {
                    level: level(map),
                    exits: to,
                };
                lock(&worker.exits).insert(map, Some(Arc::new(x)));
            });
        if spawned.is_err() {
            lock(&open.exits).insert(map, Some(Arc::new(MapExits::default())));
        }
        None
    }

    /// Lane B614: the entrance table of room `room`'s event script, from the archive: each entrance's encounter map
    /// (`ffx_import::maps::entrance_maps`). `None` without the archive; empty for a room without a script or a table.
    /// Read once a room (a few milliseconds).
    pub(crate) fn room_entrances(&self, room: u16) -> Option<Arc<Vec<u16>>> {
        let open = lock(&self.open).clone()?;
        if let Some(maps) = lock(&open.entrances).get(&room) {
            return Some(Arc::clone(maps));
        }
        let maps = Arc::new(open.importer.room_entrances(room));
        lock(&open.entrances).insert(room, Arc::clone(&maps));
        Some(maps)
    }

    /// The imports finished since the last call.
    #[must_use]
    pub fn finished(&self) -> Vec<Done> {
        lock(&self.open)
            .clone()
            .map_or_else(Vec::new, |o| std::mem::take(&mut *lock(&o.done)))
    }

    /// Lane B68 (atel-view): the opened game folder (for `FFX.exe`'s native table).
    #[must_use]
    pub(crate) fn game_dir(&self) -> Option<PathBuf> {
        lock(&self.open).as_ref().map(|o| o.game_dir.clone())
    }

    /// Lane B68 (atel-view): reads a raw file from the open classic archive.
    pub(crate) fn read_archive(&self, path: &str) -> Result<Vec<u8>, String> {
        let open = lock(&self.open)
            .clone()
            .ok_or_else(|| "classic archive is not open".to_string())?;
        open.importer.read(path).map_err(|e| e.to_string())
    }

    /// Lane B68 (atel-view): resolves a field map number or event name to `(script_path, event_name, level, map, place)`.
    #[must_use]
    pub(crate) fn resolve_event_script(
        &self,
        map: u16,
        event_name: &str,
    ) -> Option<(String, String, String, u16, String)> {
        let open = lock(&self.open).clone()?;
        let table = open.importer.map_table();
        let raw_name = event_name.rsplit('/').next().unwrap_or(event_name);
        let needle = raw_name.trim_end_matches(".ebp");
        let place_of = |place_index: Option<u16>| -> String {
            place_index
                .and_then(|idx| self.place_name("us", idx))
                .unwrap_or_default()
        };
        for level in &table.levels {
            for ev in &level.events {
                if (!needle.is_empty() && ev.name.eq_ignore_ascii_case(needle))
                    || (needle.is_empty() && ev.map == map)
                {
                    return Some((
                        ev.script.clone(),
                        ev.name.clone(),
                        level.level.clone(),
                        ev.map,
                        place_of(ev.place_index),
                    ));
                }
            }
        }
        if map != 0 {
            for level in &table.levels {
                for ev in &level.events {
                    if ev.map == map {
                        return Some((
                            ev.script.clone(),
                            ev.name.clone(),
                            level.level.clone(),
                            ev.map,
                            place_of(ev.place_index),
                        ));
                    }
                }
            }
        }
        None
    }

    /// Lane B68 (atel-view): finds an archive script path by suffix (`.ebp` or `.bin`).
    #[must_use]
    pub(crate) fn find_script_path(&self, needle: &str) -> Option<String> {
        let open = lock(&self.open).clone()?;
        let lower = needle.to_ascii_lowercase();
        let mut hits = open.importer.list(&lower);
        hits.sort();
        hits.into_iter()
            .find(|p| {
                let pl = p.to_ascii_lowercase();
                pl == lower
                    || pl.ends_with(&format!("/{lower}"))
                    || pl.ends_with(&format!("/{lower}.ebp"))
                    || pl.ends_with(&format!("/{lower}.bin"))
            })
    }
}

#[cfg(test)]
mod recent_tests {
    use super::*;

    #[test]
    fn the_ring_updates_in_place_and_drops_the_oldest() {
        let mut ring = RecentRing::default();
        ring.note(Kind::Map, "/map/bsil/bsil02/", RecentState::Asked);
        ring.note(Kind::Character, "c001", RecentState::Asked);
        ring.note(Kind::Map, "/map/bsil/bsil02/", RecentState::Running);
        ring.note(Kind::Map, "/map/bsil/bsil02/", RecentState::Done);
        let rows = ring.rows();
        assert_eq!(rows.len(), 2);
        assert_eq!((rows[0].seq, rows[0].state), (1, RecentState::Done));
        assert_eq!(
            (rows[1].name.as_str(), rows[1].state),
            ("c001", RecentState::Asked)
        );
        for i in 0..RECENT_KEPT + 10 {
            ring.note(Kind::Character, &format!("m{i:03}"), RecentState::Failed);
        }
        let rows = ring.rows();
        assert_eq!(rows.len(), RECENT_KEPT);
        assert_eq!(
            rows.last().unwrap().name,
            format!("m{:03}", RECENT_KEPT + 9)
        );
        assert!(rows.windows(2).all(|w| w[0].seq < w[1].seq));
    }
}

#[cfg(test)]
mod movie_read_tests {
    use super::*;

    /// On the player's game: a watched stock movie read tells its bytes while it goes on, a second ask for
    /// the same movie is refused while the first runs (never two reads of one file at a time), a read told to
    /// end fails with "cancelled" and leaves no file, and once ended it is no longer going on. Its own
    /// `Classic`, so the counts are this test's alone.
    #[test]
    fn a_watched_movie_read_is_told_apart_from_a_second_and_can_be_stopped() {
        let Some(game) = crate::test_support::game_dir(
            "classic::movie_read_tests::a_watched_movie_read_is_told_apart_from_a_second_and_can_be_stopped",
        ) else {
            return;
        };
        // the longest stock movie: still being read a moment after its first block
        let archive = ffx_vbf::Archive::open(game.join("data/FFX_Data.vbf")).unwrap();
        let video = archive
            .entries()
            .iter()
            .filter(|e| e.path.starts_with("ffx_data/gamedata/ps3data/video/") && e.path.ends_with(".webm"))
            .max_by_key(|e| e.size)
            .expect("the archive holds stock movies");
        assert!(video.size > 64 << 20, "a movie of more than a block or two: {}", video.path);
        let name = video.path.rsplit('/').next().unwrap().to_string();
        let stem = name.strip_suffix(".webm").unwrap();
        let cache = std::env::temp_dir().join(format!("ffxu-movie-read-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&cache);
        let classic = Arc::new(Classic::default());
        classic.open(&game, cache.clone()).unwrap();
        assert_eq!(classic.movie_read(1), MovieProgress::default(), "nothing is asked for yet");

        let first = std::thread::spawn({
            let classic = classic.clone();
            let name = name.clone();
            move || classic.import_movie_watched(1, &name)
        });
        // the first block is read: the read goes on and counts
        let deadline = Instant::now() + Duration::from_secs(20);
        let seen = loop {
            let p = classic.movie_read(1);
            if p.done > 0 || Instant::now() > deadline {
                break p;
            }
            std::thread::sleep(Duration::from_millis(2));
        };
        assert!(seen.going && seen.done > 0 && seen.total == video.size, "{seen:?}");
        assert_eq!((seen.running, seen.most), (1, 1));
        // a second ask for the same movie, by its stem and in upper case: refused, and nothing counted
        let again = classic.import_movie_watched(2, &stem.to_uppercase());
        assert_eq!(again.unwrap_err(), format!("already being read: {stem}"));
        let during = classic.movie_read(1);
        assert!(during.going && during.done >= seen.done, "{during:?}");
        assert_eq!((during.running, during.most), (1, 1), "never two reads of one file");
        assert!(!classic.movie_read(2).going, "the refused ask does not go on");
        // told to end: its ask fails with "cancelled", and no file is left
        assert!(classic.cancel_movie_read(1));
        assert!(!classic.cancel_movie_read(2));
        let why = first.join().unwrap().unwrap_err();
        assert_eq!(why, format!("cancelled: the read of ffx_data/gamedata/ps3data/video/{name} was stopped"));
        assert!(!cache.join("movies").join(&name).exists(), "a stopped read leaves no file");
        let after = classic.movie_read(1);
        assert!(!after.going && after.done < video.size, "{after:?}");
        assert_eq!((after.running, after.most), (0, 1));
        assert!(!classic.cancel_movie_read(1), "ended already");
        // the movie may be asked for again once the first read is over (stopped here at once: the whole
        // movie is not read for it)
        let third = std::thread::spawn({
            let classic = classic.clone();
            let name = name.clone();
            move || classic.import_movie_watched(3, &name)
        });
        let deadline = Instant::now() + Duration::from_secs(20);
        while !classic.cancel_movie_read(3) {
            assert!(Instant::now() < deadline, "the third ask never went on");
            std::thread::sleep(Duration::from_millis(2));
        }
        assert!(third.join().unwrap().unwrap_err().starts_with("cancelled: "));
        assert!(!classic.cancel_movie_read(3));
        let _ = std::fs::remove_dir_all(&cache);
    }

    #[test]
    fn a_watched_ask_needs_its_number_even_without_the_library() {
        let classic = Classic::default();
        assert_eq!(
            classic.import_movie_watched(0, "pro_us"),
            Err("a watched read needs a number other than 0".to_string())
        );
        assert_eq!(
            classic.import_movie_watched(7, "pro_us"),
            Err("the classic library is not open".to_string())
        );
        // the ask was made and counted (once, at most one at a time), and is over with no byte
        assert_eq!(
            classic.movie_read(7),
            MovieProgress { done: 0, total: 0, going: false, running: 0, most: 1 }
        );
        assert!(!classic.cancel_movie_read(7));
        // an unwatched ask is registered and counted too (lane B229)
        assert_eq!(classic.import_movie("pro_us"), Err("the classic library is not open".to_string()));
        assert!(!lock(&classic.movies).busy("pro_us"), "its file is free again");
        assert_eq!(lock(&classic.movies).running, 0);
    }

    /// A read that begins when `began` is told, and ends when its own `go` says so (the
    /// channel the test lets it go by; its other end waits for the body to time out on its own).
    type Began = std::sync::mpsc::Sender<usize>;
    type Go = Arc<std::sync::Mutex<std::sync::mpsc::Receiver<()>>>;

    fn held(began: &Began, who: usize, go: &Go) -> Result<(), String> {
        began.send(who).expect("the test is listening");
        go.lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .recv_timeout(Duration::from_secs(10))
            .map_err(|e| format!("the read was never let end: {e}"))
    }

    /// The two ends of a read's release: a sender for the test, a receiver the read waits on.
    fn release() -> (std::sync::mpsc::Sender<()>, Go) {
        let (send, recv) = std::sync::mpsc::channel();
        (send, Arc::new(std::sync::Mutex::new(recv)))
    }

    /// Lane B229: two reads of one file at once never run together. Three unwatched reads of
    /// one file, named three ways, are asked at once: one goes on, and no other begins while
    /// it runs; each next one begins only once the one before it ended. When all are over the
    /// file is free and nothing is counted running.
    #[test]
    fn two_reads_of_one_file_never_run_together() {
        let classic = Arc::new(Classic::default());
        let (began, saw) = std::sync::mpsc::channel();
        let releases: Vec<_> = (0..3).map(|_| release()).collect();
        std::thread::scope(|scope| {
            for (i, name) in ["lci_us.webm", "LCI_us", "lci_us"].into_iter().enumerate() {
                let (classic, began, go) = (classic.clone(), began.clone(), releases[i].1.clone());
                scope.spawn(move || classic.reading_movie(name, 0, None, || held(&began, i, &go)));
            }
            let first = saw.recv_timeout(Duration::from_secs(5)).expect("a read began");
            let registry = lock(&classic.movies);
            assert_eq!((registry.running, registry.most), (1, 1), "one read of the file runs");
            drop(registry);
            assert!(
                saw.recv_timeout(Duration::from_millis(300)).is_err(),
                "no second read of the file began while the first runs"
            );
            releases[first].0.send(()).expect("the first read is waiting");
            for _ in 0..2 {
                let next = saw.recv_timeout(Duration::from_secs(5)).expect("the next read began once the one before ended");
                assert!(
                    saw.recv_timeout(Duration::from_millis(100)).is_err(),
                    "and still one at a time"
                );
                releases[next].0.send(()).expect("this read is waiting");
            }
        });
        let registry = lock(&classic.movies);
        assert!(!registry.busy("lci_us"), "the file is free");
        assert_eq!((registry.running, registry.most), (0, 1), "none runs, and never two did");
    }

    /// Reads of other files go on together (the registry tells files apart by their key).
    #[test]
    fn reads_of_other_files_run_together() {
        let classic = Arc::new(Classic::default());
        let (began, saw) = std::sync::mpsc::channel();
        let releases: Vec<_> = (0..3).map(|_| release()).collect();
        std::thread::scope(|scope| {
            for (i, name) in ["lci_us.webm", "luca_480", "PRO_us"].into_iter().enumerate() {
                let (classic, began, go) = (classic.clone(), began.clone(), releases[i].1.clone());
                scope.spawn(move || classic.reading_movie(name, 0, None, || held(&began, i, &go)));
            }
            for _ in 0..3 {
                saw.recv_timeout(Duration::from_secs(5)).expect("three reads of three files begin together");
            }
            // one guard: the registry's mutex is not re-entrant, and a temporary guard lives to the statement's end
            let registry = lock(&classic.movies);
            assert_eq!((registry.running, registry.most), (3, 3));
            drop(registry);
            for (release, _) in &releases {
                release.send(()).expect("the reads are waiting");
            }
        });
        let registry = lock(&classic.movies);
        assert_eq!((registry.running, registry.most), (0, 3));
        assert!(["lci_us", "luca_480", "pro_us"].iter().all(|key| !registry.busy(key)));
    }

    /// A watched ask for a file another read is still copying is refused at once (lane B226's
    /// rule, now for every read): by another watched ask, and by an unwatched one. An unwatched
    /// read of the file waits for the watched one, and goes on once that ended; the refused ask
    /// is not registered.
    #[test]
    fn a_watched_ask_for_a_file_being_read_is_refused_and_an_unwatched_read_waits() {
        let classic = Arc::new(Classic::default());
        let (release, go) = release();
        let watch = Arc::new(ffx_import::MovieRead::default());
        let first = {
            let (classic, watch, go) = (classic.clone(), watch.clone(), go.clone());
            std::thread::spawn(move || {
                classic.reading_movie("lci_us", 1, Some(&watch), || {
                    go.lock()
                        .unwrap_or_else(std::sync::PoisonError::into_inner)
                        .recv_timeout(Duration::from_secs(10))
                        .map_err(|e| e.to_string())
                })
            })
        };
        let deadline = Instant::now() + Duration::from_secs(5);
        while !classic.movie_read(1).going {
            assert!(Instant::now() < deadline, "the watched read never began");
            std::thread::sleep(Duration::from_millis(2));
        }
        // a second watched ask, named another way: refused at once, with the first still going on
        assert_eq!(classic.import_movie_watched(2, "LCI_us"), Err("already being read: lci_us".to_string()));
        assert!(!classic.movie_read(2).going, "the refused ask is not registered");
        assert!(classic.movie_read(1).going);
        // an unwatched read of the file: it waits for the first, and ends well once it ended
        let waited = {
            let (classic, go) = (classic.clone(), go);
            std::thread::spawn(move || classic.reading_movie("LCI_us", 0, None, || {
                go.lock()
                    .unwrap_or_else(std::sync::PoisonError::into_inner)
                    .recv_timeout(Duration::from_secs(10))
                    .map_err(|e| format!("not let go: {e}"))
            }))
        };
        // nothing can tell it to end while it waits: a watched ask for the file is refused meanwhile
        assert_eq!(classic.import_movie_watched(3, "lci_us"), Err("already being read: lci_us".to_string()));
        release.send(()).expect("the first read is waiting");
        first.join().unwrap().unwrap();
        release.send(()).expect("the waiting read is going on now");
        waited.join().unwrap().unwrap();
        assert!(!classic.movie_read(1).going, "the first ended");
        assert_eq!(lock(&classic.movies).running, 0);
        // the file is free: a watched ask goes on (and fails for want of the library, as ever)
        assert_eq!(classic.import_movie_watched(4, "lci_us"), Err("the classic library is not open".to_string()));
        let registry = lock(&classic.movies);
        assert_eq!((registry.running, registry.most), (0, 1));
    }

    /// The registry's own rules: the key of a name, a file busy while read and free once the
    /// read ended, a watched ask kept by its number and marked ended by it.
    #[test]
    fn the_registry_frees_a_file_when_its_read_ends() {
        assert_eq!(MovieReads::key("LCI_us.webm"), "lci_us");
        assert_eq!(MovieReads::key("luca_480"), "luca_480");
        assert_eq!(MovieReads::key("pro_us.WEBM"), "pro_us");
        let mut reads = MovieReads::default();
        let read = Arc::new(ffx_import::MovieRead::default());
        assert!(!reads.busy("lci_us"));
        reads.register("lci_us", 5, Some(&read));
        assert!(reads.busy("lci_us"));
        assert_eq!((reads.running, reads.most), (1, 1));
        assert!(!reads.watched[0].ended);
        reads.end("lci_us", Some((5, &read)));
        assert!(!reads.busy("lci_us"), "free again");
        assert_eq!(reads.running, 0);
        assert!(reads.watched[0].ended, "marked ended by its number and its read");
        // an unwatched read: counted and freed, nothing kept by number
        reads.register("lci_us", 0, None);
        assert!(reads.busy("lci_us"));
        reads.end("lci_us", None);
        assert!(!reads.busy("lci_us") && reads.running == 0 && reads.watched.len() == 1);
    }

    /// Lane B229's review: a read whose body panics frees its file, is marked ended by its number, and
    /// wakes the read waiting for the file. A watched read of a file holds it and panics; an unwatched
    /// read of the same file, asked meanwhile, goes on only once the first is over, and never two ran
    /// together. Neither read is a scoped thread: were the file never freed, this would fail on its
    /// own deadlines, not hang in a scope's join.
    #[test]
    fn a_read_that_panics_frees_its_file_and_the_one_waiting_for_it_goes_on() {
        let classic = Arc::new(Classic::default());
        let (holding, held_now) = std::sync::mpsc::channel::<()>();
        let (panic_now, let_go) = release();
        let watch = Arc::new(ffx_import::MovieRead::default());
        let (began, saw) = std::sync::mpsc::channel();
        let (end_waiting, waiting_go) = release();
        let (waiting_done, waited) = std::sync::mpsc::channel::<()>();
        let panicking = {
            let (classic, watch, let_go) = (classic.clone(), watch.clone(), let_go.clone());
            std::thread::spawn(move || {
                // the watched read of the file: in its body until let go, then it panics, unwinding the
                // way a panic does (nothing is printed to the test log)
                std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    classic.reading_movie::<()>("lci_us", 1, Some(&watch), || -> Result<(), String> {
                        holding.send(()).expect("the test is listening");
                        let_go.lock()
                            .unwrap_or_else(std::sync::PoisonError::into_inner)
                            .recv_timeout(Duration::from_secs(10))
                            .map_err(|e| e.to_string())?;
                        std::panic::resume_unwind(Box::new("a read that panics"))
                    })
                }))
                .is_err()
            })
        };
        held_now.recv_timeout(Duration::from_secs(5)).expect("the watched read holds the file");
        // an unwatched read of the same file, named another way, asked meanwhile: it waits for the first
        {
            let (classic, began, waiting_go) = (classic.clone(), began.clone(), waiting_go.clone());
            std::thread::spawn(move || {
                let _ = classic.reading_movie("LCI_us", 0, None, || held(&began, 0, &waiting_go));
                let _ = waiting_done.send(());
            });
        }
        // nothing can be seen of a thread that waits: it has had time to ask, and cannot have begun
        std::thread::sleep(Duration::from_millis(200));
        assert!(saw.try_recv().is_err(), "the waiting read has not begun while the first holds the file");
        {
            let registry = lock(&classic.movies);
            assert_eq!((registry.running, registry.most), (1, 1));
        }
        panic_now.send(()).expect("the panicking read is waiting");
        assert!(panicking.join().unwrap(), "the read panicked");
        // the waiting read went on once the panicking one was over, and holds the file now
        saw.recv_timeout(Duration::from_secs(5)).expect("the read waiting for the panicking one went on");
        assert!(!classic.movie_read(1).going, "the panicked read is ended by its number");
        {
            let registry = lock(&classic.movies);
            assert!(registry.busy("lci_us"), "the waiting read holds the file");
            assert_eq!((registry.running, registry.most), (1, 1), "and never two did");
        }
        end_waiting.send(()).expect("the waiting read is waiting");
        waited.recv_timeout(Duration::from_secs(5)).expect("the waiting read ended");
        let registry = lock(&classic.movies);
        assert!(!registry.busy("lci_us"), "the file is free");
        assert_eq!((registry.running, registry.most), (0, 1), "none runs, and never two did");
    }

    /// Lane B234: an unwatched wait gives up at its bound with a clear error even while
    /// unrelated movie reads keep waking `movie_ended`, leaving the holder and registry intact.
    #[test]
    fn unwatched_wait_gives_up_at_the_bound() {
        use std::sync::Barrier;
        use std::sync::atomic::{AtomicBool, Ordering::Relaxed};

        let classic = Arc::new(Classic::default());
        let watch = Arc::new(ffx_import::MovieRead::default());
        let held = Arc::new(Barrier::new(2));
        let release = Arc::new(Barrier::new(2));
        let waiter_in = Arc::new(Barrier::new(2));
        let stop_noise = Arc::new(AtomicBool::new(false));
        let bound = Duration::from_millis(80);

        let holder = {
            let (classic, watch, held, release) =
                (classic.clone(), watch.clone(), held.clone(), release.clone());
            std::thread::spawn(move || {
                classic.reading_movie("lci_us", 1, Some(&watch), || {
                    held.wait();
                    release.wait();
                    Ok(())
                })
            })
        };
        held.wait();

        // Unrelated reads of another file keep calling `movie_ended.notify_all()`:
        // the waiter's deadline must stay fixed rather than resetting on each wakeup.
        let noise_ready = Arc::new(Barrier::new(2));
        let noise = {
            let (classic, stop_noise, noise_ready) =
                (classic.clone(), stop_noise.clone(), noise_ready.clone());
            std::thread::spawn(move || {
                noise_ready.wait();
                while !stop_noise.load(Relaxed) {
                    let _ = classic.reading_movie("luca_480", 0, None, || Ok(()));
                    std::thread::yield_now();
                }
            })
        };
        noise_ready.wait();

        let waiter = {
            let (classic, waiter_in) = (classic.clone(), waiter_in.clone());
            std::thread::spawn(move || {
                let mut wait_start = None;
                let res = classic.reading_movie_within(
                    "LCI_us.webm",
                    0,
                    None,
                    bound,
                    || {
                        waiter_in.wait();
                        wait_start = Some(Instant::now());
                    },
                    || -> Result<(), String> { panic!("timed-out waiter must not run its body") },
                );
                (res, wait_start.expect("wait hook ran").elapsed())
            })
        };
        waiter_in.wait();

        let (result, elapsed) = waiter.join().unwrap();
        stop_noise.store(true, Relaxed);
        noise.join().unwrap();

        assert_eq!(
            result,
            Err("timed out waiting for another read: lci_us".to_string())
        );
        assert!(
            elapsed >= bound,
            "gave up before the bound: {elapsed:?} < {bound:?}"
        );
        assert!(
            elapsed < Duration::from_secs(2),
            "did not give up promptly at the bound: {elapsed:?}"
        );
        assert!(classic.movie_read(1).going, "the holder is still running");
        {
            let registry = lock(&classic.movies);
            assert!(registry.busy("lci_us"), "the holder still owns the file");
            assert_eq!(registry.running, 1);
        }

        release.wait();
        holder.join().unwrap().unwrap();
        assert!(!classic.movie_read(1).going);
        let registry = lock(&classic.movies);
        assert!(!registry.busy("lci_us"));
        assert_eq!(registry.running, 0);
    }

    /// Lane B234: an unwatched wait goes on as soon as the holder ends (nowhere near the
    /// 30 s bound), and never two reads of the file run together.
    #[test]
    fn unwatched_wait_goes_on_as_soon_as_the_holder_ends() {
        use std::sync::Barrier;

        let classic = Arc::new(Classic::default());
        let watch = Arc::new(ffx_import::MovieRead::default());
        let held = Arc::new(Barrier::new(2));
        let release = Arc::new(Barrier::new(2));
        let waiter_in = Arc::new(Barrier::new(2));

        let holder = {
            let (classic, watch, held, release) =
                (classic.clone(), watch.clone(), held.clone(), release.clone());
            std::thread::spawn(move || {
                classic.reading_movie("lci_us", 1, Some(&watch), || {
                    held.wait();
                    release.wait();
                    Ok(())
                })
            })
        };
        held.wait();

        let waiter = {
            let (classic, waiter_in) = (classic.clone(), waiter_in.clone());
            std::thread::spawn(move || {
                classic.reading_movie_within(
                    "LCI_us",
                    0,
                    None,
                    UNWATCHED_MOVIE_WAIT,
                    || {
                        waiter_in.wait();
                    },
                    || Ok(42),
                )
            })
        };
        // `waiter_in` fires while the waiter holds `classic.movies`, right before
        // `Condvar::wait_timeout` atomically unlocks it, so the holder's drop is
        // guaranteed to run after the waiter is waiting.
        waiter_in.wait();
        let released_at = Instant::now();
        release.wait();

        holder.join().unwrap().unwrap();
        assert_eq!(waiter.join().unwrap(), Ok(42));
        assert!(
            released_at.elapsed() < Duration::from_secs(2),
            "waiter did not wake promptly after holder ended: {:?}",
            released_at.elapsed()
        );
        let registry = lock(&classic.movies);
        assert!(!registry.busy("lci_us"));
        assert_eq!((registry.running, registry.most), (0, 1));
    }

    /// Lane B234: even when the registry mutex is poisoned and the holder panics in its body,
    /// `MovieReading::drop` still frees the file and wakes the unwatched waiter through
    /// `wait_timeout`.
    #[test]
    fn poisoning_still_frees_the_file_and_wakes_unwatched_waiter() {
        use std::sync::Barrier;

        let classic = Arc::new(Classic::default());
        // Actually poison `classic.movies`.
        let poisoner = {
            let classic = classic.clone();
            std::thread::spawn(move || {
                let _guard = classic.movies.lock().unwrap();
                std::panic::resume_unwind(Box::new("poison the movie registry"));
            })
        };
        assert!(poisoner.join().is_err(), "poisoner panicked holding the mutex");
        assert!(classic.movies.is_poisoned(), "registry mutex is poisoned");

        let watch = Arc::new(ffx_import::MovieRead::default());
        let held = Arc::new(Barrier::new(2));
        let release = Arc::new(Barrier::new(2));
        let waiter_in = Arc::new(Barrier::new(2));

        let holder = {
            let (classic, watch, held, release) =
                (classic.clone(), watch.clone(), held.clone(), release.clone());
            std::thread::spawn(move || {
                std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
                    classic.reading_movie("lci_us", 1, Some(&watch), || -> Result<(), String> {
                        held.wait();
                        release.wait();
                        std::panic::resume_unwind(Box::new("panicking holder"))
                    })
                }))
                .is_err()
            })
        };
        held.wait();

        let waiter = {
            let (classic, waiter_in) = (classic.clone(), waiter_in.clone());
            std::thread::spawn(move || {
                classic.reading_movie_within(
                    "LCI_us.webm",
                    0,
                    None,
                    UNWATCHED_MOVIE_WAIT,
                    || {
                        waiter_in.wait();
                    },
                    || Ok("went on"),
                )
            })
        };
        waiter_in.wait();
        release.wait();

        assert!(holder.join().unwrap(), "the holder panicked");
        assert_eq!(waiter.join().unwrap(), Ok("went on"));
        assert!(!classic.movie_read(1).going, "the panicked read is marked ended");
        let registry = lock(&classic.movies);
        assert!(!registry.busy("lci_us"), "the file is free");
        assert_eq!((registry.running, registry.most), (0, 1));
    }
}

