// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581.

//! The game's music, sound effects, voice and movies as it asks for them,
//! for replacement by id (R7; docs/architecture.md, "Sound", "Replacing
//! music, sound effects, voice and movies").
//!
//! The mix stays ffx-rust's (its FMOD engine); what the game asks of it is
//! seen at one place, `Fmod_PushCommand(mgr; cmd, a, b, c, d)`
//! (`0x006fa300`, wrapped in the function table as `crate::flash` wraps its
//! functions): every `iMusic*`, `iSfx*` and `iVoice*` call queues one
//! command there (ffx-rust's sound.md, "FMOD command queue"), from the
//! game's main thread or the loader. Each is noted for Unity
//! ([`take_audio`]) and, for an id Unity replaces ([`set_replaced`]), made
//! silent in the game's mix while the game still plays it (its timing,
//! play states and ends stay the game's):
//!
//! - **music** (`iMusicStart` 0x27, `CrossPlay` 0x17, `MultiPlay` 0x21,
//!   `PhrasePlay` 0x1b, `PlayFast` 0x18): the music volume (command 0x43,
//!   `FfxFmod +0x1c`, which the settings' music volume sets) is 0 while a
//!   replaced music is the one playing, and the settings' again when another
//!   starts or it stops;
//! - **voice** (`iVoiceRead(id)` 0x10, then `iVoiceStart(pan, volume)`
//!   0x0f): likewise the voice volume (0x44) while a replaced line plays;
//! - **sound effects** (`iSfxStart(id, volume, pan)` 0x33, `ForceStart`
//!   0x34, `SetVolume(id, volume)` 0x3b, `SetVolumeTranslate(id, volume,
//!   frames)` 0x3c): the effect's own volume is 0 (the commands' handlers:
//!   ffx-sound's ffxfmod.rs).
//!
//! Movies: `PVideoPlaybackWin32_open(player; path, loop)` (`0x00a27f20`)
//! names the movie, `PVideoPlaybackWin32_terminate(player)` (`0x00a28430`)
//! ends it, and the movie's sound (the FMOD user stream's read callback
//! `0x00a27ee0`, stdcall(sound, data, bytes)) is silenced while Unity plays
//! a replacement ([`set_movie_muted`]). Where the movie is (its frame,
//! paused, ended) is the manager's (`g_FMVPlayerManager`, [`movie_state`]).

use std::collections::{HashMap, HashSet, VecDeque};
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU32, AtomicU64, Ordering};

use ffx_bridge::Mem as _;
use ffx_host::exec::Exec;
use ffx_host::table::{Args, Conv, Entry, Port, Ret, Table};

/// `Fmod_PushCommand` (thiscall, 5 words): `push ebp; mov ebp, esp; push
/// ebx; push esi`.
const PUSH: u32 = 0x006f_a300;
const PUSH_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x53, 0x56];
/// `Sg_MainLoop(dt)` (cdecl, 1 word), once an update on the game's main
/// thread: `push ebp; mov ebp, esp; sub esp, 0xa4`. Where a change of the
/// replaced ids silences or restores the music and voice playing now.
const MAIN_LOOP: u32 = 0x0082_0ae0;
const MAIN_LOOP_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x81, 0xec, 0xa4, 0x00, 0x00, 0x00];
/// `g_FmodManager` (a pointer).
const FMOD_MANAGER: u32 = 0x00ce_9010;
/// `PVideoPlaybackWin32_open` (thiscall, 2 words): `push ebp; mov ebp, esp;
/// sub esp, 0x28`.
const OPEN: u32 = 0x00a2_7f20;
const OPEN_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x83, 0xec, 0x28];
/// `PVideoPlaybackWin32_terminate` (thiscall, 0 words): `push ebp; mov ebp,
/// esp; push ecx; push esi`.
const TERMINATE: u32 = 0x00a2_8430;
const TERMINATE_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x51, 0x56];
/// `PVideoPlaybackWin32_FmodReadCallback_00a27ee0` (stdcall, 3 words): `push
/// ebp; mov ebp, esp; push ecx; lea eax, [ebp - 4]`.
const READ: u32 = 0x00a2_7ee0;
const READ_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x51, 0x8d, 0x45, 0xfc];
/// libvpx's `vpx_codec_decode(ctx, data, size, user_priv, deadline)` (cdecl, 5 words): `push ebp; mov ebp, esp;
/// push esi; mov esi, [ebp + 8]`. The movie player's decode loop calls it once per video packet.
const VPX_DECODE: u32 = 0x0040_9680;
const VPX_DECODE_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x56, 0x8b, 0x75, 0x08];
/// `vpx_codec_get_frame(ctx, iter)` (cdecl, 2 words): `push ebp; mov ebp, esp; mov eax, [ebp + 8]`.
const VPX_GET_FRAME: u32 = 0x0040_96e0;
const VPX_GET_FRAME_PROLOGUE: &[u8] = &[0x55, 0x8b, 0xec, 0x8b, 0x45, 0x08];
/// The player's VP8 decoder context (`PVideoPlaybackWin32 +0x130`), and the frame size it was opened at
/// (`+0x14c` by `+0x150`).
const PLAYER_VPX: u32 = 0x130;
const PLAYER_WIDTH: u32 = 0x14c;
const PLAYER_HEIGHT: u32 = 0x150;

/// `g_Settings` (a pointer): the PC settings; `+0x10` sound off, the music
/// volume at `+0x1c`, the voice volume at `+0x18` (0..100).
const SETTINGS: u32 = 0x022f_b504;
const SETTINGS_MUTE: u32 = 0x10;
/// `[0x00cded3c]`: `g_FMVPlayerManager`; `+0x6d0` playing, `+0x6d8` the
/// current frame (0xfffe ended or skipped), `+0x6fc` paused, `+0x710` ended.
const FMV_MANAGER: u32 = 0x00cd_ed3c;

/// The kinds of sound.
pub const MUSIC: u8 = 0;
pub const SFX: u8 = 1;
pub const VOICE: u8 = 2;
/// The settings' volumes (commands 0x42..0x45).
pub const SETTINGS_KIND: u8 = 3;

/// What happened.
pub const START: u8 = 1;
pub const STOP: u8 = 2;
pub const VOLUME: u8 = 3;
pub const FADE_OUT: u8 = 4;
pub const PAUSE: u8 = 5;
pub const STOP_ALL: u8 = 6;
pub const OTHER: u8 = 7;

/// One command the game queued, as Unity reads it.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AudioEvent {
    pub kind: u8,
    pub action: u8,
    /// The command (FMOD's queue number).
    pub cmd: u32,
    /// The sound's id (music, effect, voice line; the volume's command for
    /// the settings).
    pub id: u32,
    /// The arguments as the command has them (volume 0..127, frames, pan).
    pub args: [u32; 3],
    /// Whether the game's own sound was made silent for it.
    pub replaced: bool,
}

/// The newest events kept for Unity (older ones dropped).
const MAX_EVENTS: usize = 4096;

#[derive(Default)]
struct Audio {
    events: VecDeque<AudioEvent>,
    replaced: [HashSet<u32>; 3],
    /// The voice line `iVoiceRead` asked for last.
    voice: Option<u32>,
    /// The music started last (`None` after a stop of all).
    music: Option<u32>,
    /// Whether the music / voice volume is held at 0 for a replacement.
    music_muted: bool,
    voice_muted: bool,
    /// Every id seen so far per kind, with how often it started.
    seen: [HashMap<u32, u32>; 3],
    /// The replaced ids changed: the music and voice holds are checked at
    /// the next update.
    pending: bool,
    /// The game's own volume for the music playing (0..127; iMusicVolume*).
    music_volume: u32,
    /// The player's own levels (FFXU's settings, 0..100) by [`LEVEL_COMMANDS`]
    /// kind: master, music, voice, sound effects; `None` keeps the game's
    /// settings (`ffxu_set_audio_volume`).
    levels: [Option<u32>; 4],
    /// A level changed: pushed at the next update.
    levels_pending: bool,
}

/// The game's settings commands per level kind (0 master, 1 music, 2 voice,
/// 3 sound effects): `iSoundSetMasterVolume` 0x42, `iSoundSetMusicVolume`
/// 0x43, `iSoundSetVoiceVolume` 0x44, `iSoundSetSfxVolume` 0x45, each one
/// percent word (ffx-sound's ffxfmod.rs `sound_set_volume`).
pub const LEVEL_COMMANDS: [u32; 4] = [0x42, 0x43, 0x44, 0x45];

/// Sets the player's own level of `kind` (0 master, 1 music, 2 voice, 3
/// sound effects) to `level` (0..100); false (nothing changed) for any other
/// kind or level. Applied at the next update through the game's own settings
/// command; a replacement's hold (music, voice at 0) stays on top of it.
pub fn set_volume(kind: i32, level: i32) -> bool {
    let (Ok(k), Ok(v)) = (usize::try_from(kind), u32::try_from(level)) else {
        return false;
    };
    if k >= LEVEL_COMMANDS.len() || v > 100 {
        return false;
    }
    let Ok(mut a) = audio().lock() else {
        return false;
    };
    a.levels[k] = Some(v);
    a.levels_pending = true;
    drop(a);
    // lane B470: at once in FFXU's own mix, which goes on while the game is held (the Esc menu, Settings): the game's
    // own settings command waits for its next update
    if let Some(b) = crate::game::BRIDGE.get() {
        b.audio.set_level(k, v);
    }
    true
}

/// Lane B470: the levels the game's own settings commands get. With the mix one bus at a time
/// ([`crate::buses::enabled`]) the player's Music, Voice and Sound effects levels are FFXU's mix's
/// ([`crate::platform::AudioQueue::set_level`]), so the game keeps those at 100 and nothing scales twice; Master and
/// the whole-mix mode take the player's levels as they are.
fn game_levels(levels: [Option<u32>; 4]) -> [Option<u32>; 4] {
    game_levels_in(levels, crate::buses::enabled())
}

fn game_levels_in(levels: [Option<u32>; 4], bus_mode: bool) -> [Option<u32>; 4] {
    if !bus_mode {
        return levels;
    }
    let mut out = levels;
    for (k, level) in out.iter_mut().enumerate() {
        if k > 0 && crate::buses::LEVEL_OF_BUS.contains(&Some(k)) && level.is_some() {
            *level = Some(100);
        }
    }
    out
}

/// Lane B470: the mix's mode changed (`ffxu_audio_set_buses`): the game's settings get the levels for it at the next
/// update.
pub fn levels_mode_changed() {
    if let Ok(mut a) = audio().lock() {
        a.levels_pending = true;
    }
}

/// The player's own levels (master, music, voice, sound effects; `None`:
/// the game's settings).
#[must_use]
pub fn levels() -> [Option<u32>; 4] {
    audio().lock().map(|a| a.levels).unwrap_or_default()
}

/// The level kind of settings command `cmd` (0x42..=0x45).
fn level_kind(cmd: u32) -> Option<usize> {
    LEVEL_COMMANDS.iter().position(|&c| c == cmd)
}

/// The settings command's value with the player's level and the holds on
/// top: the player's level of its kind (else `game`, the game's own
/// value), 0 while a replacement holds the music or voice.
fn level_value(
    levels: &[Option<u32>; 4],
    held: (bool, bool),
    cmd: u32,
    game: impl FnOnce() -> u32,
) -> u32 {
    if (cmd == MUSIC_VOLUME.0 && held.0) || (cmd == VOICE_VOLUME.0 && held.1) {
        return 0;
    }
    level_kind(cmd)
        .and_then(|k| levels[k])
        .unwrap_or_else(game)
}

fn audio() -> &'static Mutex<Audio> {
    static A: std::sync::OnceLock<Mutex<Audio>> = std::sync::OnceLock::new();
    A.get_or_init(|| Mutex::new(Audio::default()))
}

/// `FFX_AUDIO_LOG=1`: every command noted in the log.
fn log_commands() -> bool {
    static L: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *L.get_or_init(|| std::env::var("FFX_AUDIO_LOG").is_ok_and(|v| v == "1"))
}

/// The ids of `kind` Unity plays itself: the game's own are made silent.
pub fn set_replaced(kind: u8, ids: impl IntoIterator<Item = u32>) {
    if let Ok(mut a) = audio().lock()
        && let Some(set) = a.replaced.get_mut(usize::from(kind))
    {
        *set = ids.into_iter().collect();
        a.pending = true;
    }
}

/// The events since the last call.
#[must_use]
pub fn take_audio() -> Vec<AudioEvent> {
    audio()
        .lock()
        .map(|mut a| a.events.drain(..).collect())
        .unwrap_or_default()
}

/// Every id seen so far per kind (music, sound effects, voice) with its
/// start count.
#[must_use]
pub fn seen() -> [Vec<(u32, u32)>; 3] {
    let Ok(a) = audio().lock() else {
        return Default::default();
    };
    a.seen.clone().map(|m| {
        let mut v: Vec<(u32, u32)> = m.into_iter().collect();
        v.sort_unstable();
        v
    })
}

/// Wraps the functions above in the function table at the boot.
pub fn register(table: &mut Table) {
    for (addr, name, conv, words, port, prologue) in [
        (
            PUSH,
            "Fmod_PushCommand (ffx-unity: the sounds the game plays, replacements by id)",
            Conv::Thiscall,
            5,
            Port::Exec(push_command),
            PUSH_PROLOGUE,
        ),
        (
            MAIN_LOOP,
            "Sg_MainLoop (ffx-unity: the replaced sounds' holds after a change)",
            Conv::Cdecl,
            1,
            Port::Exec(main_loop),
            MAIN_LOOP_PROLOGUE,
        ),
        (
            OPEN,
            "PVideoPlaybackWin32_open (ffx-unity: the movie played)",
            Conv::Thiscall,
            2,
            Port::Exec(movie_open),
            OPEN_PROLOGUE,
        ),
        (
            TERMINATE,
            "PVideoPlaybackWin32_terminate (ffx-unity: the movie ended)",
            Conv::Thiscall,
            0,
            Port::Exec(movie_terminate),
            TERMINATE_PROLOGUE,
        ),
        (
            READ,
            "PVideoPlaybackWin32_FmodReadCallback (ffx-unity: a replaced movie's sound silenced)",
            Conv::Stdcall,
            3,
            Port::Exec(movie_read),
            READ_PROLOGUE,
        ),
        (
            VPX_DECODE,
            "vpx_codec_decode (ffx-unity: the full-screen movie's picture is Unity's; its packets are not decoded)",
            Conv::Cdecl,
            5,
            Port::Exec(movie_decode),
            VPX_DECODE_PROLOGUE,
        ),
        (
            VPX_GET_FRAME,
            "vpx_codec_get_frame (ffx-unity: an undecoded movie frame's stand-in image)",
            Conv::Cdecl,
            2,
            Port::Exec(movie_get_frame),
            VPX_GET_FRAME_PROLOGUE,
        ),
    ] {
        if table.get(addr).is_none() {
            ffx_host::log::note(&format!(
                "ffx-unity: {addr:#010x} has no port to wrap ({name})"
            ));
        }
        table.wrap(
            addr,
            Entry {
                name,
                conv,
                words,
                port,
            },
            prologue,
        );
    }
}

/// Queues command `cmd` with arguments `a` through the original (the
/// manager in `ecx`).
fn push(e: &mut Exec, mgr: u32, cmd: u32, a: [u32; 4]) {
    if log_commands() {
        ffx_host::log::note(&format!(
            "ffx-unity: audio command {cmd:#04x} ({:#x}, {:#x}, {:#x}, {:#x}) pushed for a replacement",
            a[0], a[1], a[2], a[3]
        ));
    }
    let args = Args {
        ecx: mgr,
        edx: 0,
        stack: vec![cmd, a[0], a[1], a[2], a[3]],
        slots: 0,
    };
    let _ = e.call_original(PUSH, Conv::Thiscall, &args);
}

/// The settings' volume at `+off` (0..100; 0 while the sound is off).
fn setting(e: &Exec, off: u32) -> u32 {
    let mem = e.mem();
    let s: u32 = mem.read(SETTINGS);
    if s == 0 {
        return 100;
    }
    if mem.read::<u32>(s + SETTINGS_MUTE) != 0 {
        0
    } else {
        mem.read::<u32>(s + off).min(100)
    }
}

/// The music bank the game's last `MUSIC_SWITCH_BGM` (0x2e) asked for: 0 arranged, 1 original, -1 none yet.
static MUSIC_BANK: AtomicI32 = AtomicI32::new(-1);

/// The music bank from the game's last soundtrack switch (-1 none yet, 0 arranged, 1 original).
#[must_use]
pub fn music_bank() -> i32 {
    MUSIC_BANK.load(Ordering::Relaxed)
}

/// The name of a `MUSIC_SWITCH_BGM` bank type for logs.
#[must_use]
pub fn bank_name(bank: i32) -> &'static str {
    match bank {
        0 => "arranged",
        1 => "original",
        _ => "unknown",
    }
}

/// The music volume command and the settings' offset of its value.
const MUSIC_VOLUME: (u32, u32) = (0x43, 0x1c);
const VOICE_VOLUME: (u32, u32) = (0x44, 0x18);

/// The music or voice volume (`cmd`) once its hold ends: the player's own
/// level, else the game's settings.
fn unheld(e: &Exec, levels: &[Option<u32>; 4], cmd: u32) -> u32 {
    level_value(levels, (false, false), cmd, || {
        setting(
            e,
            if cmd == MUSIC_VOLUME.0 {
                MUSIC_VOLUME.1
            } else {
                VOICE_VOLUME.1
            },
        )
    })
}

// one match over the commands; a, b, c as the commands' arguments
#[allow(clippy::too_many_lines, clippy::many_single_char_names)]
fn push_command(e: &mut Exec, args: &Args) -> Ret {
    let mgr = args.ecx;
    let w = |i: usize| args.stack.get(i).copied().unwrap_or(0);
    let (cmd, a, b, c) = (w(0), w(1), w(2), w(3));
    let mut call = args.clone();
    // what the command is, and the volume holds to change around it
    let mut event: Option<AudioEvent> = None;
    let mut before: Vec<(u32, u32)> = Vec::new();
    let mut after: Vec<(u32, u32)> = Vec::new();
    let mut levels = [None; 4];
    if let Ok(mut s) = audio().lock() {
        levels = game_levels(s.levels);
        let ev = |kind, action, id, args3: [u32; 3], replaced| AudioEvent {
            kind,
            action,
            cmd,
            id,
            args: args3,
            replaced,
        };
        match cmd {
            // music starts
            0x27 | 0x17 | 0x21 | 0x1b | 0x18 => {
                let replaced = s.replaced[0].contains(&a);
                *s.seen[0].entry(a).or_default() += 1;
                s.music = Some(a);
                s.music_volume = 0x7f;
                if replaced && !s.music_muted {
                    before.push((MUSIC_VOLUME.0, 0));
                    s.music_muted = true;
                } else if !replaced && s.music_muted {
                    before.push((MUSIC_VOLUME.0, u32::MAX));
                    s.music_muted = false;
                }
                if replaced {
                    // and the track's own volume (iMusicVolumeDirect(id, 0, 1)) after its start
                    after.push((0x23, a));
                }
                event = Some(ev(MUSIC, START, a, [b, c, 0], replaced));
            }
            // music stops: stop, clear, stop all, clear all
            0x26 | 0x25 | 0x2c | 0x2d => {
                let all = cmd == 0x2c || cmd == 0x2d;
                let id = if all { s.music.unwrap_or(u32::MAX) } else { a };
                let replaced = s.replaced[0].contains(&id);
                if (all || s.music == Some(a)) && s.music_muted {
                    after.push((MUSIC_VOLUME.0, u32::MAX));
                    s.music_muted = false;
                }
                if all || s.music == Some(a) {
                    s.music = None;
                }
                event = Some(ev(
                    MUSIC,
                    if all { STOP_ALL } else { STOP },
                    id,
                    [0; 3],
                    replaced,
                ));
            }
            // lane B517 (soundtrack-toggle): iMuiscSetBgmType -> MUSIC_SWITCH_BGM: 0 arranged, 1 original
            0x2e => {
                if a <= 1 {
                    MUSIC_BANK.store(a as i32, Ordering::Relaxed);
                }
            }
            0x2f => {
                event = Some(ev(
                    MUSIC,
                    PAUSE,
                    s.music.unwrap_or(u32::MAX),
                    [a, 0, 0],
                    false,
                ));
            }
            // iMusicVolumeDirect(id, v, 1), iMusicVolumeTranslate(id, frames, v)
            0x23 => {
                let replaced = s.replaced[0].contains(&a);
                if s.music == Some(a) {
                    s.music_volume = b.min(0x7f);
                }
                if replaced {
                    call.stack[2] = 0;
                }
                event = Some(ev(MUSIC, VOLUME, a, [b, 0, 0], replaced));
            }
            0x22 => {
                let replaced = s.replaced[0].contains(&a);
                if s.music == Some(a) {
                    s.music_volume = c.min(0x7f);
                }
                if replaced {
                    call.stack[3] = 0;
                }
                event = Some(ev(MUSIC, VOLUME, a, [c, b, 0], replaced));
            }
            0x1c => {
                let replaced = s.replaced[0].contains(&a);
                event = Some(ev(MUSIC, FADE_OUT, a, [b, 0, 0], replaced));
            }
            // sound effects
            0x33 | 0x34 => {
                let replaced = s.replaced[1].contains(&a);
                *s.seen[1].entry(a).or_default() += 1;
                if replaced {
                    call.stack[2] = 0; // its volume
                }
                event = Some(ev(SFX, START, a, [b, c, 0], replaced));
            }
            0x3b => {
                let replaced = s.replaced[1].contains(&a);
                if replaced {
                    call.stack[2] = 0;
                }
                event = Some(ev(SFX, VOLUME, a, [b, 0, 0], replaced));
            }
            // iSfxSetVolumeTranslate(id, volume, frames)
            0x3c => {
                let replaced = s.replaced[1].contains(&a);
                if replaced {
                    call.stack[2] = 0;
                }
                event = Some(ev(SFX, VOLUME, a, [b, c, 0], replaced));
            }
            0x3a => event = Some(ev(SFX, PAUSE, a, [b, 0, 0], s.replaced[1].contains(&a))),
            // stop (id), stop all non-blocking, stop non-blocking (id), stop all non-looping
            0x36 | 0x38 => event = Some(ev(SFX, STOP, a, [0; 3], s.replaced[1].contains(&a))),
            0x37 | 0x39 => event = Some(ev(SFX, STOP_ALL, u32::MAX, [0; 3], false)),
            0x30..=0x41 => {
                event = Some(ev(SFX, OTHER, a, [b, c, w(4)], s.replaced[1].contains(&a)));
            }
            // voice: the line read, then started
            0x10 => {
                s.voice = Some(a);
                event = Some(ev(VOICE, OTHER, a, [0; 3], s.replaced[2].contains(&a)));
            }
            0x0f => {
                let id = s.voice.unwrap_or(u32::MAX);
                let replaced = s.replaced[2].contains(&id);
                *s.seen[2].entry(id).or_default() += 1;
                if replaced && !s.voice_muted {
                    before.push((VOICE_VOLUME.0, 0));
                    s.voice_muted = true;
                } else if !replaced && s.voice_muted {
                    before.push((VOICE_VOLUME.0, u32::MAX));
                    s.voice_muted = false;
                }
                event = Some(ev(VOICE, START, id, [a, b, 0], replaced));
            }
            // iVoiceVolumeDirect(volume, 1), iVoiceVolumeTranslate(frames, volume), the voice stopped
            0x0e => {
                let id = s.voice.unwrap_or(u32::MAX);
                event = Some(ev(
                    VOICE,
                    VOLUME,
                    id,
                    [a, 0, 0],
                    s.replaced[2].contains(&id),
                ));
            }
            0x0d => {
                let id = s.voice.unwrap_or(u32::MAX);
                event = Some(ev(
                    VOICE,
                    VOLUME,
                    id,
                    [b, a, 0],
                    s.replaced[2].contains(&id),
                ));
            }
            0x0a => {
                let id = s.voice.unwrap_or(u32::MAX);
                event = Some(ev(VOICE, STOP, id, [0; 3], s.replaced[2].contains(&id)));
            }
            0x0b | 0x0c | 0x11..=0x13 => {
                let id = s.voice.unwrap_or(u32::MAX);
                event = Some(ev(VOICE, OTHER, id, [a, b, c], s.replaced[2].contains(&id)));
            }
            // the settings' volumes: master (also the movies'), music, voice, sound
            // effects; the player's own level replaces the game's, a hold stays on top
            0x42..=0x45 => {
                call.stack[1] = level_value(&levels, (s.music_muted, s.voice_muted), cmd, || a);
                event = Some(ev(SETTINGS_KIND, VOLUME, cmd, [a, 0, 0], false));
            }
            _ => {}
        }
        if let Some(ev) = event {
            if s.events.len() >= MAX_EVENTS {
                s.events.pop_front();
            }
            s.events.push_back(ev);
        }
    }
    if log_commands() {
        if cmd == 0x2e {
            ffx_host::log::note(&format!(
                "ffx-unity: soundtrack bank {} (type {a})",
                bank_name(a as i32)
            ));
        }
        ffx_host::log::note(&format!(
            "ffx-unity: audio command {cmd:#04x} ({a:#x}, {b:#x}, {c:#x}, {:#x}){}",
            w(4),
            if event.is_some_and(|e| e.replaced) {
                " replaced"
            } else {
                ""
            }
        ));
    }
    let resolve = |e: &Exec, (cmd, v): (u32, u32)| {
        if v != u32::MAX {
            return v;
        }
        unheld(e, &levels, cmd)
    };
    for hold in before {
        let v = resolve(e, hold);
        push(e, mgr, hold.0, [v, 0, 0, 0]);
    }
    let ret = e
        .call_original(PUSH, Conv::Thiscall, &call)
        .unwrap_or(Ret::eax(0));
    for hold in after {
        if hold.0 == 0x23 {
            // a replaced track's own volume: 0
            push(e, mgr, 0x23, [hold.1, 0, 1, 0]);
            continue;
        }
        let v = resolve(e, hold);
        push(e, mgr, hold.0, [v, 0, 0, 0]);
    }
    ret
}

/// Each update: after a change of the replaced ids, the music or voice line
/// playing is silenced (now replaced) or given the settings' volume again
/// (no longer replaced, e.g. replacements switched off).
fn main_loop(e: &mut Exec, args: &Args) -> Ret {
    count_loop();
    apply_movie_skip(e);
    let mut holds: Vec<(u32, u32)> = Vec::new();
    let mut track: Option<(u32, u32)> = None;
    let mut levels = [None; 4];
    if let Ok(mut s) = audio().lock() {
        levels = game_levels(s.levels);
        let mgr_up = e.mem().read::<u32>(FMOD_MANAGER) != 0;
        if s.pending {
            s.pending = false;
            let music = s.music.is_some_and(|m| s.replaced[0].contains(&m));
            if music != s.music_muted {
                holds.push((MUSIC_VOLUME.0, if music { 0 } else { u32::MAX }));
                s.music_muted = music;
                // the track's own volume: 0, or the game's again
                if let Some(m) = s.music {
                    track = Some((m, if music { 0 } else { s.music_volume }));
                }
            }
            let voice = s.voice.is_some_and(|v| s.replaced[2].contains(&v));
            if voice != s.voice_muted {
                holds.push((VOICE_VOLUME.0, if voice { 0 } else { u32::MAX }));
                s.voice_muted = voice;
            }
        }
        // the player's levels, once the FMOD manager is up to take them
        if s.levels_pending && mgr_up {
            s.levels_pending = false;
            let held = (s.music_muted, s.voice_muted);
            for (k, level) in levels.iter().enumerate() {
                if level.is_some() && !holds.iter().any(|h| h.0 == LEVEL_COMMANDS[k]) {
                    let cmd = LEVEL_COMMANDS[k];
                    holds.push((cmd, level_value(&levels, held, cmd, || 0)));
                }
            }
        }
    }
    if !holds.is_empty() {
        let mgr: u32 = e.mem().read(FMOD_MANAGER);
        if mgr != 0 {
            for (cmd, v) in holds {
                let v = if v == u32::MAX {
                    unheld(e, &levels, cmd)
                } else {
                    v
                };
                push(e, mgr, cmd, [v, 0, 0, 0]);
            }
            if let Some((id, v)) = track {
                push(e, mgr, 0x23, [id, v, 1, 0]);
            }
        }
    }
    e.call_original(MAIN_LOOP, Conv::Cdecl, args)
        .unwrap_or(Ret::eax(0))
}

/// The game's FMOD volumes now (`FfxFmod +0x18..+0x24`: master, music,
/// voice, sound effects, 0..1; the music and voice ones are 0 while a
/// replacement holds them), and whether the music and voice are held.
#[must_use]
pub fn fmod_volumes(shared: &ffx_host::exec::Shared) -> ([f32; 4], bool, bool) {
    let arena = shared.arena();
    let read = |at: u32| -> u32 {
        if at == 0 || !arena.is_mapped(at, 4) {
            return 0;
        }
        ffx_host::arena::ArenaMem {
            arena: std::sync::Arc::clone(arena),
        }
        .read(at)
    };
    let mgr = read(FMOD_MANAGER);
    let fmod = if mgr == 0 { 0 } else { read(mgr + 8) };
    let v = if fmod == 0 {
        [0.0; 4]
    } else {
        [0x18, 0x1c, 0x20, 0x24].map(|o| f32::from_bits(read(fmod + o)))
    };
    let (m, vo) = audio()
        .lock()
        .map(|a| (a.music_muted, a.voice_muted))
        .unwrap_or_default();
    (v, m, vo)
}

/// A movie the game opened.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct MovieEvent {
    /// 1 opened, 2 terminated.
    pub action: u8,
    /// The movie's file name (`IWK_us.webm`; empty on terminate).
    pub name: String,
    /// The path as the game gave it.
    pub path: String,
    pub player: u32,
    pub looping: bool,
    /// The open's number (1, 2, ...; every open counts): a skip request
    /// names it, so it never applies to a later movie on the same player.
    /// A terminate carries the manager movie's number (0 for others).
    pub seq: u32,
}

fn movies() -> &'static Mutex<VecDeque<MovieEvent>> {
    static M: std::sync::OnceLock<Mutex<VecDeque<MovieEvent>>> = std::sync::OnceLock::new();
    M.get_or_init(|| Mutex::new(VecDeque::new()))
}

static MOVIE_MUTED: AtomicBool = AtomicBool::new(false);
/// The player whose movie is the manager's (the last opened one with sound).
static MOVIE_PLAYER: AtomicU32 = AtomicU32::new(0);
/// Opens so far, and the number of the manager's movie's open.
static OPENS: AtomicU32 = AtomicU32::new(0);
static MOVIE_SEQ: AtomicU32 = AtomicU32::new(0);
/// A skip was asked for the manager's movie: every PCM chunk its read
/// callback delivers from then on is silence (cleared at the next open and
/// at its terminate).
static SKIP_SILENCE: AtomicBool = AtomicBool::new(false);
/// `Sg_MainLoop` calls so far (the skip trace's clock).
static LOOPS: AtomicU32 = AtomicU32::new(0);
/// The RMS (f32 bits, 0..1) of the last chunk the movie's read callback
/// delivered (after our silencing).
static READ_LEVEL: AtomicU32 = AtomicU32::new(0);

/// `PVideoPlaybackWin32_getEndTime(player)` (thiscall, `edx:eax`).
const GET_END_TIME: u32 = 0x00a2_7c40;
/// `PVideoPlaybackWin32_seek(player; time lo, hi)` (thiscall; a stub in
/// ffx-rust that returns 1: the decoder does not move).
const SEEK: u32 = 0x00a2_7e10;
/// `PVideoPlaybackWin32_setVolume(player; f32)` (thiscall, `al` 1 when
/// FMOD took it): `Channel::setVolume` on the movie's channel, which
/// ffx-host's mixer applies to the movie stream's next mix block.
const SET_VOLUME: u32 = 0x00a2_8330;
/// `g_MovieVolume` (f32): the volume the game gives a resumed movie.
const MOVIE_VOLUME: u32 = 0x00c3_4420;
/// `g_FMVSkipped` (u8): the scripts' end check reads it.
const FMV_SKIPPED: u32 = 0x00cd_ed31;
/// The manager's playback (`PVideoPlaybackWin32`), its only player.
const PLAYBACK: u32 = 0x38;
/// How long the output stays silent at most after a skip press while the
/// game thread has not run its next update (that update's flush releases
/// it; a longer hitch or a parked game lets the movie's last read chunk,
/// up to about 85 ms, be heard).
pub const SKIP_HOLD: std::time::Duration = std::time::Duration::from_millis(1000);

/// Frames of the movie's sound one read of its callback delivers (`decodebuffersize`, ffx-host's movie `CHUNK`).
pub const CHUNK_FRAMES: f64 = 4096.0;
/// The reads whose mix positions the movie clock keeps.
const CLOCK_READS: usize = 8;

/// Where the manager's movie's sound is in what is heard ([`MovieClock::heard`]).
#[derive(Debug, Clone, Copy, PartialEq)]
pub enum MovieHeard {
    /// Nothing read since the movie opened: no sound track (or not up yet).
    NoSound,
    /// Only `createSound`'s first reads: not playing yet.
    NotYet,
    /// The movie frames (48,000 a second) heard so far.
    At(f64),
}

/// Reads whose delivered frames the movie clock keeps (about 2.7 s of the stream; what is heard is a few chunks behind
/// the last read).
const CLOCK_KEPT: usize = 32;

/// The movie's sound in the game's mix, from its reads (B18). ffx-host mixes the movie's stream as one more voice at
/// the mix's rate and reads its next chunk once the play position passes each multiple of [`CHUNK_FRAMES`]; the read
/// runs in the next `EventSystem::update`, late when the game thread lags. So read `n` (from 1; `createSound` makes
/// the first two, which in the game come before the open's reset and so are not counted: the clock starts two chunks
/// later, the reads delivered nothing there anyway) puts the stream's start at most its mix position less `(n - 2)` chunks, the bound a read on time
/// meets: the anchor is the lowest of the last reads' bounds, the next lowest really (a read can see the mix a block
/// before the feeder counted it). The game's movie frame is not this: it follows the picture's decoder, which drifts
/// from the sound by up to 160 ms above 1×.
///
/// A read is not always the movie's sound: the game's reader writes nothing while its player prebuffers (and
/// `createSound`'s two reads come before it has a player at all), and stops short when its packet queue runs dry (its
/// thread busy decoding the picture). The rest of the chunk stays silence. So the stream's position is mapped onto the
/// movie's own sound through what each read delivered.
#[derive(Debug, Default, Clone)]
pub struct MovieClock {
    sound: u32,
    reads: u32,
    bounds: [f64; CLOCK_READS],
    /// Reads more than a chunk late: the stream had a chunk ahead, so its voice ran dry or its channel was paused, and
    /// its sound slipped against the mix.
    slips: u32,
    /// The last reads: (the movie's frames delivered before it, frames it delivered), by read number modulo
    /// [`CLOCK_KEPT`].
    kept: [(f64, f64); CLOCK_KEPT],
    /// The movie's frames delivered so far.
    content: f64,
    /// Silence in the stream after the movie's sound began: frames and the reads that came short.
    gap_frames: f64,
    short_reads: u32,
}

impl MovieClock {
    /// A new movie: nothing read.
    pub fn reset(&mut self) {
        *self = Self::default();
    }

    /// Sound `sound`'s callback read a chunk, delivering `delivered` frames of the movie's sound (the rest silence),
    /// with `mixed` frames of the game's mix pushed so far. The first sound read is the movie's; others are ignored.
    pub fn read(&mut self, sound: u32, mixed: f64, delivered: f64) {
        if self.reads == 0 {
            self.sound = sound;
        } else if sound != self.sound {
            return;
        }
        self.reads += 1;
        let delivered = delivered.clamp(0.0, CHUNK_FRAMES);
        if self.content > 0.0 && delivered < CHUNK_FRAMES {
            self.gap_frames += CHUNK_FRAMES - delivered;
            self.short_reads += 1;
        }
        self.kept[self.reads as usize % CLOCK_KEPT] = (self.content, delivered);
        self.content += delivered;
        if self.reads > 2 {
            let played = f64::from(self.reads - 2) * CHUNK_FRAMES;
            let bound = mixed - played;
            // the anchor over the bounds written before this one (its own slot is not yet)
            if self.reads > 5
                && let Some(anchor) = self.anchor_of((self.reads as usize - 3).min(CLOCK_READS))
                && bound - anchor > CHUNK_FRAMES
            {
                // the voice stopped (dry or paused) for what it waited past its last chunk: its sound is that much later
                let dry = bound - anchor - CHUNK_FRAMES;
                let kept = (self.reads as usize - 3).min(CLOCK_READS);
                for b in &mut self.bounds[..kept] {
                    *b += dry;
                }
                self.slips += 1;
            }
            self.bounds[(self.reads as usize - 3) % CLOCK_READS] = bound;
        }
    }

    /// Reads that came more than a chunk late: the movie's voice ran dry or was paused (its sound slipped).
    #[must_use]
    pub fn slips(&self) -> u32 {
        self.slips
    }

    /// Silence in the stream after the movie's sound began: (frames, reads that came short).
    #[must_use]
    pub fn gaps(&self) -> (f64, u32) {
        (self.gap_frames, self.short_reads)
    }

    /// Where the stream's start is in the mix (frames), once it plays.
    fn anchor(&self) -> Option<f64> {
        self.anchor_of((self.reads.checked_sub(2)? as usize).min(CLOCK_READS))
    }

    /// The anchor over the first `kept` bound slots: the next lowest of them (the lowest with two or fewer).
    fn anchor_of(&self, kept: usize) -> Option<f64> {
        if kept == 0 {
            return None;
        }
        let mut b = self.bounds;
        let b = &mut b[..kept];
        b.sort_by(f64::total_cmp);
        Some(if kept > 2 { b[1] } else { b[0] })
    }

    /// The movie's own sound heard when the mix's frame `heard` is (the mix as heard, in pushed frames): the stream's
    /// position, never past the end of what was read (a paused channel, a stalled read: the voice holds still there),
    /// mapped through what each read delivered.
    #[must_use]
    pub fn heard(&self, heard: f64) -> MovieHeard {
        match self.reads {
            0 => MovieHeard::NoSound,
            1 | 2 => MovieHeard::NotYet,
            n => {
                let anchor = self.anchor().unwrap_or(heard);
                let cap = f64::from(n) * CHUNK_FRAMES;
                let at = (heard - anchor).clamp(0.0, cap);
                // stream chunk k is read k + 1 (the end of the last chunk read is that chunk's end, not a next one's
                // start); older than the kept reads: the oldest kept one's start
                #[allow(clippy::cast_possible_truncation, clippy::cast_sign_loss)] // a chunk number
                let chunk = ((at / CHUNK_FRAMES).floor() as u32).min(n - 1);
                let read = (chunk + 1).max((n + 1).saturating_sub(CLOCK_KEPT as u32));
                let within = (at - f64::from(read - 1) * CHUNK_FRAMES).max(0.0);
                let (before, delivered) = self.kept[read as usize % CLOCK_KEPT];
                MovieHeard::At(before + within.min(delivered))
            }
        }
    }
}

/// The manager's movie's clock (reset at its open and at its terminate).
fn movie_clock() -> &'static Mutex<MovieClock> {
    static C: std::sync::OnceLock<Mutex<MovieClock>> = std::sync::OnceLock::new();
    C.get_or_init(|| Mutex::new(MovieClock::default()))
}

/// The manager's movie's sound as heard when the mix's frame `heard` is.
#[must_use]
pub fn movie_heard(heard: f64) -> MovieHeard {
    movie_clock().lock().map_or(MovieHeard::NoSound, |c| c.heard(heard))
}

/// The manager's movie's reads that came more than a chunk late (its voice ran dry or was paused).
#[must_use]
pub fn movie_slips() -> u32 {
    movie_clock().lock().map_or(0, |c| c.slips())
}

/// Silence in the manager's movie's stream after its sound began: (frames, reads that came short).
#[must_use]
pub fn movie_gaps() -> (f64, u32) {
    movie_clock().lock().map_or((0.0, 0), |c| c.gaps())
}

/// The skip asked for the manager's movie, and what became of it (the
/// trace's update counts are `Sg_MainLoop` calls after the press).
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct SkipTrace {
    /// The movie's open (`MovieEvent::seq`); 0: no request.
    pub seq: u32,
    /// Asked, not applied yet (waiting for the first frames).
    pub pending: bool,
    /// The game's skip writes are done.
    pub applied: bool,
    /// Refused after it was accepted (the movie changed or forbids it).
    pub rejected: bool,
    press_loop: u32,
    /// Updates from the press to the movie channel's volume 0 and the
    /// output queue's flush, to the skip writes, to the player's
    /// terminate (-1: not yet).
    pub silenced_after: i32,
    pub applied_after: i32,
    pub ended_after: i32,
    /// Frames of mixed sound dropped from the output queue at the press
    /// (the hold) and at the flush.
    pub held: u32,
    pub flushed: u32,
    /// Chunks the movie's read callback delivered after the press, and
    /// their largest RMS (0: silence, as it must be).
    pub reads: u32,
    pub read_peak: f32,
}

fn skip() -> &'static Mutex<SkipTrace> {
    static S: std::sync::OnceLock<Mutex<SkipTrace>> = std::sync::OnceLock::new();
    S.get_or_init(|| Mutex::new(SkipTrace::default()))
}

/// What the manager's movie allows a skip to do now.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Gate {
    /// The game's own skip writes may run.
    Apply,
    /// Not yet: the decoder has not shown its first frames (the same
    /// writes at frame 0 hung the game thread live, ff33 2026-11-29).
    Wait,
    /// Never for this movie (another movie, forbidden, over).
    Refuse,
}

/// The manager's fields a skip depends on (`g_FMVPlayerManager`).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
struct Manager {
    /// `+0x6d2`: the player is up.
    up: bool,
    /// `+0x6d0`: the movie plays.
    playing: bool,
    /// `+0x6d8`: the frame shown (0xfffe ended or skipped).
    frame: u32,
    /// `+0x6e4`: a frame was shown since the start.
    shown: bool,
    /// `+0x710`: ended (since this open: [`movie_open`] clears it).
    ended: bool,
    /// `+0x74e`: the game forbids skips here (map 0xb8).
    no_skip: bool,
}

fn read_manager(read_u8: impl Fn(u32) -> u8, read_u32: impl Fn(u32) -> u32, m: u32) -> Manager {
    Manager {
        up: read_u8(m + 0x6d2) != 0,
        playing: read_u8(m + 0x6d0) != 0,
        frame: read_u32(m + 0x6d8),
        shown: read_u8(m + 0x6e4) != 0,
        ended: read_u8(m + 0x710) != 0,
        no_skip: read_u8(m + 0x74e) != 0,
    }
}

/// The skip gate for `player`'s open `seq`, with the manager at `manager`
/// (`m` its fields) and `current` the manager movie's (player, open).
fn skip_gate(m: Manager, manager: u32, current: (u32, u32), player: u32, seq: u32) -> Gate {
    if player == 0
        || manager == 0
        || manager.checked_add(PLAYBACK) != Some(player)
        || current != (player, seq)
        || m.no_skip
        || !m.up
        || !m.playing
        || m.ended
        || m.frame >= 0xfffe
    {
        Gate::Refuse
    } else if !m.shown || m.frame < 2 {
        Gate::Wait
    } else {
        Gate::Apply
    }
}

/// Asks for the skip of the manager's movie, open `seq` on `player`: from
/// now on its read callback delivers silence, and the next update zeroes
/// its channel and runs the game's own skip writes once the movie has
/// shown its first frames. False when that movie cannot be skipped (gone,
/// over, forbidden, or another one).
pub fn request_skip(shared: &ffx_host::exec::Shared, player: u32, seq: u32) -> bool {
    let (manager, m) = manager_now(shared);
    let current = (
        MOVIE_PLAYER.load(Ordering::Acquire),
        MOVIE_SEQ.load(Ordering::Acquire),
    );
    if skip_gate(m, manager, current, player, seq) == Gate::Refuse {
        return false;
    }
    let Ok(mut t) = skip().lock() else {
        return false;
    };
    if t.seq == seq && (t.pending || t.applied) {
        return true;
    }
    // from now on: no new movie sound read, nothing queued played
    SKIP_SILENCE.store(true, Ordering::Release);
    let held = crate::game::BRIDGE
        .get()
        .map_or(0, |b| b.audio.hold(SKIP_HOLD));
    *t = SkipTrace {
        seq,
        pending: true,
        press_loop: LOOPS.load(Ordering::Acquire),
        silenced_after: -1,
        applied_after: -1,
        ended_after: -1,
        held: u32::try_from(held).unwrap_or(u32::MAX),
        ..SkipTrace::default()
    };
    true
}

/// The skip trace of open `seq` (default when it has none).
#[must_use]
pub fn skip_trace(seq: u32) -> SkipTrace {
    skip()
        .lock()
        .ok()
        .filter(|t| t.seq == seq && seq != 0)
        .map(|t| *t)
        .unwrap_or_default()
}

fn since(press: u32) -> i32 {
    i32::try_from(LOOPS.load(Ordering::Acquire).wrapping_sub(press)).unwrap_or(i32::MAX)
}

/// `PVideoPlaybackWin32_setVolume(player, volume)`; whether FMOD took it.
fn set_movie_volume(e: &mut Exec, player: u32, volume: u32) -> bool {
    let args = Args {
        ecx: player,
        edx: 0,
        stack: vec![volume],
        slots: 0,
    };
    e.call(SET_VOLUME, Conv::Thiscall, &args)
        .is_ok_and(|r| r.eax & 0xff != 0)
}

/// At the top of each update, on the game thread: a skip asked for is
/// silenced (the movie channel's volume 0, the output queue's mixed sound
/// dropped) and, once the gate opens, applied with the game's own armed
/// skip writes (`PhyFMVPlayerManager_handleInput`, `0x006d9460`). The
/// seek is a stub in ffx-rust (the decoder does not move): the writes
/// tell the scripts the movie ended, and the script tears the player down.
fn apply_movie_skip(e: &mut Exec) {
    let Some(t) = skip().lock().ok().map(|t| *t) else {
        return;
    };
    if t.seq == 0 || !SKIP_SILENCE.load(Ordering::Acquire) && !t.pending {
        return;
    }
    let manager: u32 = e.mem().read(FMV_MANAGER);
    let player = manager.wrapping_add(PLAYBACK);
    let current = (
        MOVIE_PLAYER.load(Ordering::Acquire),
        MOVIE_SEQ.load(Ordering::Acquire),
    );
    let mine = manager != 0 && current == (player, t.seq);
    if !mine {
        // A movie opened between the request's gate and its silence (the open
        // cleared the flag first): the silence is not the new movie's.
        SKIP_SILENCE.store(false, Ordering::Release);
    }
    let silence = mine
        && SKIP_SILENCE.load(Ordering::Acquire)
        && e.mem().read::<u8>(manager + 0x6d2) != 0;
    // the channel's volume 0 again each update while the player is up (a
    // resume sets it back)
    let zeroed = silence && set_movie_volume(e, player, 0.0f32.to_bits());
    if t.silenced_after < 0 {
        // the first update after the press: what was mixed before the zeroing
        // goes, and the output (held since the press) runs again
        let flushed = crate::game::BRIDGE
            .get()
            .map_or(0, |b| b.audio.flush());
        let after = since(t.press_loop);
        if let Ok(mut s) = skip().lock()
            && s.seq == t.seq
        {
            s.silenced_after = after;
            s.flushed = u32::try_from(flushed).unwrap_or(u32::MAX);
        }
        ffx_host::log::note(&format!(
            "ffx-unity: movie skip: channel volume 0 ({}), {flushed} queued frames dropped, {after} update(s) after the press",
            if zeroed { "taken" } else if silence { "refused" } else { "no movie" }
        ));
    }
    if !t.pending {
        return;
    }
    let m = {
        let mem = e.mem();
        read_manager(|a| mem.read(a), |a| mem.read(a), manager)
    };
    match skip_gate(m, manager, current, player, t.seq) {
        Gate::Wait => return,
        Gate::Refuse => {
            // over or torn down: nothing to undo; forbidden on a live movie: its sound back
            let live = mine && m.up && m.playing && !m.ended && m.frame < 0xfffe;
            if live {
                SKIP_SILENCE.store(false, Ordering::Release);
                let v: u32 = e.mem().read(MOVIE_VOLUME);
                set_movie_volume(e, player, v);
            }
            if let Ok(mut s) = skip().lock()
                && s.seq == t.seq
            {
                s.pending = false;
                s.rejected = live || !mine;
            }
            return;
        }
        Gate::Apply => {}
    }
    let mut args = Args {
        ecx: player,
        edx: 0,
        stack: Vec::new(),
        slots: 0,
    };
    let Ok(end) = e.call(GET_END_TIME, Conv::Thiscall, &args) else {
        return;
    };
    let hi = end.edx.unwrap_or(0);
    if end.eax == 0 && hi == 0 {
        return; // no end time yet: the next update
    }
    args.stack.extend([end.eax, hi]);
    if e.call(SEEK, Conv::Thiscall, &args).is_err() {
        return;
    }
    let mut mem = e.mem();
    mem.write(manager + 0x6e0, 0xfffeu32);
    mem.write(manager + 0x6d8, 0xfffeu32);
    mem.write(FMV_SKIPPED, 1u8);
    if mem.read::<u8>(manager + 0x720) == 0 {
        mem.write(manager + 0x6d0, 0u8);
    }
    mem.write(manager + 0x74c, 0u8);
    mem.write(manager + 0x710, 1u8);
    let after = since(t.press_loop);
    if let Ok(mut s) = skip().lock()
        && s.seq == t.seq
    {
        s.pending = false;
        s.applied = true;
        s.applied_after = after;
    }
    ffx_host::log::note(&format!(
        "ffx-unity: movie skip applied at frame {}, {after} update(s) after the press",
        m.frame
    ));
}

/// Silences the movie's own sound while Unity plays a replacement.
pub fn set_movie_muted(on: bool) {
    MOVIE_MUTED.store(on, Ordering::Release);
}

/// The movie events since the last call.
#[must_use]
pub fn take_movies() -> Vec<MovieEvent> {
    movies()
        .lock()
        .map(|mut m| m.drain(..).collect())
        .unwrap_or_default()
}

fn c_string(e: &Exec, at: u32, max: u32) -> String {
    if at == 0 {
        return String::new();
    }
    let mem = e.mem();
    let mut b = Vec::new();
    for i in 0..max {
        let c: u8 = mem.read(at + i);
        if c == 0 {
            break;
        }
        b.push(c);
    }
    String::from_utf8_lossy(&b).into_owned()
}

fn note_movie(ev: MovieEvent) {
    ffx_host::log::note(&format!(
        "ffx-unity: movie {} {} (player {:#x}, open {}{})",
        if ev.action == 1 {
            "opened"
        } else {
            "terminated"
        },
        if ev.path.is_empty() {
            "-"
        } else {
            ev.path.as_str()
        },
        ev.player,
        ev.seq,
        if ev.looping { ", looping" } else { "" }
    ));
    if let Ok(mut m) = movies().lock() {
        if m.len() >= 256 {
            m.pop_front();
        }
        m.push_back(ev);
    }
}

/// A new movie on the manager's playback: its "ended" flag `+0x710` is
/// cleared. The game sets it at a movie's end and at a skip and clears it
/// only in the manager's constructor (ffx-rust: h4_i6.rs `movie_end`,
/// h4_h6.rs `handle_input`, h4_h7.rs `fmv_manager_ctor`); nothing in the
/// game reads it, but our [`movie_state`] reports it, and left over it
/// ended every later movie at once.
fn clear_ended(mem: &mut impl ffx_bridge::Mem, manager: u32, player: u32) {
    if manager != 0 && manager.checked_add(PLAYBACK) == Some(player) {
        mem.write(manager + 0x710, 0u8);
    }
}

fn movie_open(e: &mut Exec, args: &Args) -> Ret {
    let path = c_string(e, args.stack.first().copied().unwrap_or(0), 512);
    let looping = args.stack.get(1).copied().unwrap_or(0) != 0;
    let ret = e
        .call_original(OPEN, Conv::Thiscall, args)
        .unwrap_or(Ret::eax(u32::MAX));
    let name = path.rsplit(['/', '\\']).next().unwrap_or(&path).to_string();
    let seq = OPENS.fetch_add(1, Ordering::AcqRel).wrapping_add(1);
    if !name.to_ascii_lowercase().contains("_480") {
        let manager: u32 = e.mem().read(FMV_MANAGER);
        clear_ended(&mut e.mem(), manager, args.ecx);
        SKIP_SILENCE.store(false, Ordering::Release);
        MOVIE_PLAYER.store(args.ecx, Ordering::Release);
        MOVIE_SEQ.store(seq, Ordering::Release);
        // The game decodes this movie's picture only for textures FFXU never draws (MovieView plays the movie):
        // its packets are passed over from the first one (a decoder never sees half a stream).
        let skip = !game_decode_kept();
        if let Ok(mut u) = undecoded().lock() {
            u.ctx = if skip { args.ecx.wrapping_add(PLAYER_VPX) } else { 0 };
            u.pending = false;
            u.packets = 0;
            u.frames = 0;
        }
        apply_movie_cap(e, skip);
        if let Ok(mut c) = movie_clock().lock() {
            c.reset();
        }
    }
    note_movie(MovieEvent {
        action: 1,
        name,
        path,
        player: args.ecx,
        looping,
        seq,
    });
    ret
}

fn movie_terminate(e: &mut Exec, args: &Args) -> Ret {
    let ret = e
        .call_original(TERMINATE, Conv::Thiscall, args)
        .unwrap_or(Ret::eax(0));
    let mine = args.ecx == MOVIE_PLAYER.load(Ordering::Acquire);
    let seq = if mine {
        MOVIE_SEQ.load(Ordering::Acquire)
    } else {
        0
    };
    if mine {
        SKIP_SILENCE.store(false, Ordering::Release);
        if let Ok(mut c) = movie_clock().lock() {
            c.reset();
        }
        if let Ok(mut u) = undecoded().lock() {
            u.ctx = 0;
            u.pending = false;
            if let Some((at, _)) = u.block.take() {
                e.release(at);
            }
        }
        apply_movie_cap(e, false);
        if let Ok(mut t) = skip().lock()
            && t.seq == seq
            && t.seq != 0
        {
            t.pending = false;
            if t.ended_after < 0 {
                t.ended_after = since(t.press_loop);
            }
        }
    }
    note_movie(MovieEvent {
        action: 2,
        name: String::new(),
        path: String::new(),
        player: args.ecx,
        looping: false,
        seq,
    });
    ret
}

/// The game speed asked for (f64 bits), whatever a movie caps it to; [`set_requested_speed`] keeps it.
static REQUESTED_SPEED: AtomicU64 = AtomicU64::new(0x3ff0_0000_0000_0000);
/// A full-screen movie with its picture undecoded is playing: the game runs at most [`movie_speed_cap`].
static MOVIE_CAPPED: AtomicBool = AtomicBool::new(false);

/// The highest game speed a full-screen movie plays at with its picture undecoded (B18 slice 3): above it Unity's
/// picture no longer keeps lip sync within 45 ms on test-box. `FFXU_MOVIE_SPEED_CAP` overrides it (the measurement).
#[must_use]
pub fn movie_speed_cap() -> f64 {
    static C: std::sync::OnceLock<f64> = std::sync::OnceLock::new();
    *C.get_or_init(|| {
        std::env::var("FFXU_MOVIE_SPEED_CAP")
            .ok()
            .and_then(|v| v.parse::<f64>().ok())
            .filter(|v| v.is_finite() && *v >= 1.0)
            .unwrap_or(MOVIE_SPEED_CAP)
    })
}
/// [`movie_speed_cap`]'s default.
pub const MOVIE_SPEED_CAP: f64 = 2.0;

/// The speed the game runs at for a request: the request, or the movie's cap while a capped movie plays (never
/// raised: a request below the cap stays as asked).
#[must_use]
pub fn effective_speed(requested: f64, capped: bool, cap: f64) -> f64 {
    if capped { requested.min(cap) } else { requested }
}

/// Keeps the speed asked for; the speed to run at now (capped while a capped movie plays).
pub fn set_requested_speed(speed: f64) -> f64 {
    REQUESTED_SPEED.store(speed.to_bits(), Ordering::Release);
    speed_now()
}

/// The speed the game is to run at now: ×1 in a shared battle (lane B611, `battle_sync::enforced`), else what was asked
/// for, capped while a capped movie plays.
fn speed_now() -> f64 {
    if crate::battle_sync::enforced() {
        return 1.0;
    }
    effective_speed(requested_speed(), MOVIE_CAPPED.load(Ordering::Acquire), movie_speed_cap())
}

/// Lane B611: gives the game's clock [`speed_now`].
pub(crate) fn apply_speed(clock: &ffx_host::clock::Clock) {
    clock.set_speed(speed_now());
    crate::stretch::set_requested(clock.speed());
}

/// The speed asked for (not the movie's cap).
#[must_use]
pub fn requested_speed() -> f64 {
    f64::from_bits(REQUESTED_SPEED.load(Ordering::Acquire))
}

/// Turns the movie's cap on or off and applies the speed it gives to the game's clock.
fn apply_movie_cap(e: &Exec, on: bool) {
    let was = MOVIE_CAPPED.swap(on, Ordering::AcqRel);
    if was == on {
        return;
    }
    let requested = requested_speed();
    let speed = speed_now();
    apply_speed(&e.shared().clock);
    if on && speed < requested {
        static LOGGED: AtomicBool = AtomicBool::new(false);
        if !LOGGED.swap(true, Ordering::AcqRel) {
            ffx_host::log::note(&format!(
                "ffx-unity: a full-screen movie plays at most at ×{speed:.2} (asked ×{requested:.2}): Unity's picture keeps lip sync up to there"
            ));
        }
    }
}

/// The full-screen movie whose picture the game does not decode (B18 slice 3): the game's VP8 decode set its speed
/// above 1× (`docs/upstream/ffx-host-movie-decode-wait.md`), for textures FFXU never draws.
#[derive(Debug, Default)]
struct Undecoded {
    /// The decoder context passed over (the player's `+0x130`); 0: none.
    ctx: u32,
    /// The last packet was a shown frame, not yet taken.
    pending: bool,
    /// The stand-in image and its planes, one block of game memory reused for every frame: (address, bytes).
    block: Option<(u32, u32)>,
    /// Packets passed over and frames handed out since the open.
    packets: u64,
    frames: u64,
}

fn undecoded() -> &'static Mutex<Undecoded> {
    static U: std::sync::OnceLock<Mutex<Undecoded>> = std::sync::OnceLock::new();
    U.get_or_init(|| Mutex::new(Undecoded::default()))
}

/// `FFXU_GAME_MOVIE_DECODE=1`: the game decodes the full-screen movie's picture as before (the A/B control).
fn game_decode_kept() -> bool {
    static K: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *K.get_or_init(|| std::env::var("FFXU_GAME_MOVIE_DECODE").is_ok_and(|v| v == "1"))
}

/// Packets the current full-screen movie's decoder passed over, and frames it handed out undecoded.
#[must_use]
pub fn movie_undecoded() -> (u64, u64) {
    undecoded().lock().map_or((0, 0), |u| (u.packets, u.frames))
}

/// Whether a VP8 frame is shown: the tag's `show_frame` bit (bit 4 of its first byte). An empty packet is a flush.
fn vp8_shown(first: Option<u8>) -> bool {
    first.is_some_and(|b| b & 0x10 != 0)
}

/// The stand-in `vpx_image_t` (23 words) for a `width` x `height` I420 frame with its planes at `planes`: what the
/// player's decode loop reads (the planes at `+0x24..`, the strides at `+0x34..`), packed, strides the widths.
fn stand_in_image(width: u32, height: u32, planes: [u32; 3]) -> [u32; 23] {
    let mut img = [0u32; 23];
    img[0] = 0x102; // VPX_IMG_FMT_I420
    img[2] = width;
    img[3] = height;
    img[4] = 8;
    img[5] = width;
    img[6] = height;
    img[7] = 1;
    img[8] = 1;
    img[9..12].copy_from_slice(&planes);
    img[13] = width;
    img[14] = width.div_ceil(2);
    img[15] = width.div_ceil(2);
    img[17] = 12;
    img
}

/// The bytes of the stand-in block: the image (0x60) and one packed I420 frame.
fn stand_in_bytes(width: u32, height: u32) -> u32 {
    let (cw, ch) = (width.div_ceil(2), height.div_ceil(2));
    0x60 + (width * height).next_multiple_of(16) + 2 * (cw * ch).next_multiple_of(16)
}

/// `vpx_codec_decode` for the full-screen movie: the packet is only looked at (is it a shown frame?), not decoded;
/// every other decoder (the maps' `_480` videos) decodes as before.
fn movie_decode(e: &mut Exec, args: &Args) -> Ret {
    let (ctx, data, size) = (
        args.stack.first().copied().unwrap_or(0),
        args.stack.get(1).copied().unwrap_or(0),
        args.stack.get(2).copied().unwrap_or(0),
    );
    if ctx != 0
        && let Ok(mut u) = undecoded().lock()
        && u.ctx == ctx
    {
        let first = (data != 0 && size != 0).then(|| e.mem().read::<u8>(data));
        u.pending = vp8_shown(first);
        u.packets += 1;
        return Ret::eax(0);
    }
    e.call_original(VPX_DECODE, Conv::Cdecl, args).unwrap_or(Ret::eax(1))
}

/// `vpx_codec_get_frame` for the full-screen movie: one stand-in image per shown frame (its planes are not the
/// movie's: nothing draws them), at most once per packet as the original (`*iter` 0 on entry).
fn movie_get_frame(e: &mut Exec, args: &Args) -> Ret {
    let (ctx, iter) = (
        args.stack.first().copied().unwrap_or(0),
        args.stack.get(1).copied().unwrap_or(0),
    );
    let Ok(mut u) = undecoded().lock() else {
        return e.call_original(VPX_GET_FRAME, Conv::Cdecl, args).unwrap_or(Ret::eax(0));
    };
    if ctx == 0 || u.ctx != ctx {
        drop(u);
        return e.call_original(VPX_GET_FRAME, Conv::Cdecl, args).unwrap_or(Ret::eax(0));
    }
    if iter == 0 || !u.pending || e.mem().read::<u32>(iter) != 0 {
        return Ret::eax(0);
    }
    u.pending = false;
    let player = ctx.wrapping_sub(PLAYER_VPX);
    let (w, h): (u32, u32) = (e.mem().read(player + PLAYER_WIDTH), e.mem().read(player + PLAYER_HEIGHT));
    if w == 0 || h == 0 || w > 8192 || h > 8192 {
        return Ret::eax(0);
    }
    let need = stand_in_bytes(w, h);
    let block = match u.block {
        Some((at, bytes)) if bytes >= need => at,
        old => {
            if let Some((at, _)) = old {
                e.release(at);
            }
            let at = e.alloc(need);
            if at == 0 {
                u.block = None;
                return Ret::eax(0);
            }
            e.mem().write_bytes(at, &vec![0u8; need as usize]);
            u.block = Some((at, need));
            at
        }
    };
    let (cw, ch) = (w.div_ceil(2), h.div_ceil(2));
    let y = block + 0x60;
    let cb = y + (w * h).next_multiple_of(16);
    let cr = cb + (cw * ch).next_multiple_of(16);
    let mut mem = e.mem();
    for (i, word) in (0u32..).zip(stand_in_image(w, h, [y, cb, cr])) {
        mem.write::<u32>(block + 4 * i, word);
    }
    mem.write::<u32>(iter, block);
    u.frames += 1;
    Ret::eax(block)
}

/// What the movie's read hook writes before the game's reader (an i16 the reader's clamped output rarely makes): the
/// untouched tail is what the reader did not deliver.
const SENTINEL: [u8; 2] = (-32_757_i16).to_le_bytes();

/// The bytes at the end of `pcm` (whole stereo 16-bit frames) still [`SENTINEL`]: what the game's reader left.
fn untouched_tail(pcm: &[u8]) -> u32 {
    let (frames, _) = pcm.as_chunks::<4>();
    let left = frames.iter().rev().take_while(|f| f[..2] == SENTINEL && f[2..] == SENTINEL).count();
    u32::try_from(left * 4).unwrap_or(0)
}

/// The RMS (0..1) of 16-bit PCM.
fn pcm_rms(bytes: &[u8]) -> f32 {
    let (samples, _) = bytes.as_chunks::<2>();
    if samples.is_empty() {
        return 0.0;
    }
    let sum: f64 = samples
        .iter()
        .map(|b| f64::from(i16::from_le_bytes(*b)) / 32768.0)
        .map(|x| x * x)
        .sum();
    #[allow(clippy::cast_precision_loss, clippy::cast_possible_truncation)] // a level
    let rms = (sum / samples.len() as f64).sqrt() as f32;
    rms
}

fn movie_read(e: &mut Exec, args: &Args) -> Ret {
    let (data, len) = (
        args.stack.get(1).copied().unwrap_or(0),
        args.stack.get(2).copied().unwrap_or(0),
    );
    let fits = data != 0 && len != 0 && len <= 1 << 20;
    // FFXU's pause parks the game thread, not the FMOD thread that reads the movie's sound: the reader would go on
    // pulling the movie's sound under the menu. Parked, the stream gets silence and the movie stays where it paused
    // (its picture with it: nothing is delivered).
    if fits && crate::game::parked() {
        e.mem().write_bytes(data, &vec![0u8; len as usize]);
        if let Some(b) = crate::game::BRIDGE.get()
            && let Ok(mut c) = movie_clock().lock()
        {
            #[allow(clippy::cast_precision_loss)] // frames
            c.read(args.stack.first().copied().unwrap_or(0), b.audio.mixed_frames() as f64, 0.0);
        }
        READ_LEVEL.store(0.0f32.to_bits(), Ordering::Release);
        return Ret::eax(0);
    }
    // what the game's reader writes: it fills from the start and leaves the rest (a prebuffer, a dry packet queue)
    if fits {
        e.mem().write_bytes(data, &SENTINEL.repeat(len as usize / 2));
    }
    let ret = e
        .call_original(READ, Conv::Stdcall, args)
        .unwrap_or(Ret::eax(0));
    if !fits {
        return ret;
    }
    {
        let mut pcm = vec![0u8; len as usize];
        e.mem().read_bytes(data, &mut pcm);
        let left = untouched_tail(&pcm);
        if left > 0 {
            // the stream gets silence there, as before
            e.mem().write_bytes(data + (len - left), &vec![0u8; left as usize]);
        }
        // where the mix is at this read, and how much of the movie's sound came: the movie's sound clock
        if let Some(b) = crate::game::BRIDGE.get()
            && let Ok(mut c) = movie_clock().lock()
        {
            #[allow(clippy::cast_precision_loss)] // frames
            c.read(
                args.stack.first().copied().unwrap_or(0),
                b.audio.mixed_frames() as f64,
                f64::from((len - left) / 4),
            );
        }
    }
    let skipped = SKIP_SILENCE.load(Ordering::Acquire);
    if MOVIE_MUTED.load(Ordering::Acquire) || skipped {
        e.mem().write_bytes(data, &vec![0u8; len as usize]);
    }
    // what the stream gets now (the silence above, else the movie's sound)
    let mut pcm = vec![0u8; len as usize];
    e.mem().read_bytes(data, &mut pcm);
    let rms = pcm_rms(&pcm);
    READ_LEVEL.store(rms.to_bits(), Ordering::Release);
    if skipped
        && let Ok(mut t) = skip().lock()
        && t.seq != 0
    {
        t.reads += 1;
        t.read_peak = t.read_peak.max(rms);
    }
    ret
}

/// The RMS (0..1) of the last chunk the movie's read callback delivered.
#[must_use]
pub fn movie_read_level() -> f32 {
    f32::from_bits(READ_LEVEL.load(Ordering::Acquire))
}

/// Counts an update (`Sg_MainLoop`), for the skip trace.
fn count_loop() {
    LOOPS.fetch_add(1, Ordering::AcqRel);
}

/// The game's updates (`Sg_MainLoop`) so far, wrapping: 30 a second at 1× (the mix's time-stretch follows them,
/// [`crate::stretch::GameRate`]).
#[must_use]
pub fn updates() -> u32 {
    LOOPS.load(Ordering::Acquire)
}

/// Where the manager's movie is.
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct MovieState {
    pub playing: bool,
    /// The frame shown (29.97 a second; 0xfffe ended or skipped).
    pub frame: u32,
    pub paused: bool,
    /// Ended or skipped since this movie's open.
    pub ended: bool,
    /// The player that plays it.
    pub player: u32,
    /// The movie's number in the game's list (`+0x6dc`; 0 the opening).
    pub id: u32,
    /// Its open (`MovieEvent::seq`).
    pub seq: u32,
    /// Its skip, if one was asked for.
    pub skip: SkipTrace,
}

fn manager_now(shared: &ffx_host::exec::Shared) -> (u32, Manager) {
    let arena = shared.arena();
    let mem = ffx_host::arena::ArenaMem {
        arena: std::sync::Arc::clone(arena),
    };
    let read_u32 = |at: u32| -> u32 {
        if at == 0 || !arena.is_mapped(at, 4) {
            return 0;
        }
        mem.read(at)
    };
    let read_u8 = |at: u32| -> u8 {
        if at == 0 || !arena.is_mapped(at, 1) {
            return 0;
        }
        mem.read(at)
    };
    let m = read_u32(FMV_MANAGER);
    if m == 0 {
        return (0, Manager::default());
    }
    (m, read_manager(read_u8, read_u32, m))
}

/// The manager's movie now (read from the game's memory).
#[must_use]
pub fn movie_state(shared: &ffx_host::exec::Shared) -> MovieState {
    let (manager, m) = manager_now(shared);
    if manager == 0 {
        return MovieState::default();
    }
    let arena = shared.arena();
    let mem = ffx_host::arena::ArenaMem {
        arena: std::sync::Arc::clone(arena),
    };
    let at = |off: u32| manager + off;
    let id = if arena.is_mapped(at(0x6dc), 4) {
        mem.read(at(0x6dc))
    } else {
        0
    };
    let paused = arena.is_mapped(at(0x6fc), 1) && mem.read::<u8>(at(0x6fc)) != 0;
    let seq = MOVIE_SEQ.load(Ordering::Acquire);
    MovieState {
        playing: m.playing,
        frame: m.frame,
        paused,
        ended: m.ended,
        player: MOVIE_PLAYER.load(Ordering::Acquire),
        id,
        seq,
        skip: skip_trace(seq),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_capped_movie_runs_at_most_at_the_cap_and_never_faster_than_asked() {
        assert!((effective_speed(8.0, true, 2.0) - 2.0).abs() < 1e-12);
        assert!((effective_speed(1.5, true, 2.0) - 1.5).abs() < 1e-12);
        assert!((effective_speed(0.5, true, 2.0) - 0.5).abs() < 1e-12);
        assert!((effective_speed(8.0, false, 2.0) - 8.0).abs() < 1e-12);
    }

    #[test]
    fn a_vp8_packet_is_a_shown_frame_by_its_tags_show_bit() {
        // key frame, shown (0x10 set), and an alt-ref frame coded hidden; an empty packet is a flush
        assert!(vp8_shown(Some(0x10)));
        assert!(vp8_shown(Some(0x9d)));
        assert!(!vp8_shown(Some(0x00)));
        assert!(!vp8_shown(Some(0x0f)));
        assert!(!vp8_shown(None));
    }

    #[test]
    fn the_stand_in_image_is_the_i420_layout_the_decode_loop_reads() {
        let img = stand_in_image(640, 361, [0x1000, 0x2000, 0x3000]);
        assert_eq!(img[0], 0x102);
        assert_eq!((img[5], img[6]), (640, 361));
        // the planes at image +0x24/+0x28/+0x2c, the strides at +0x34/+0x38/+0x3c (words 9..12, 13..16)
        assert_eq!(&img[9..12], &[0x1000, 0x2000, 0x3000]);
        assert_eq!(&img[13..16], &[640, 320, 320]);
        // the block holds the image and every plane the loop copies (Y w*h, U and V (w/2)*(h/2) rounded up)
        let bytes = stand_in_bytes(640, 361);
        assert!(bytes >= 0x60 + 640 * 361 + 2 * 320 * 181);
        assert_eq!(bytes % 16, 0);
    }

    /// The mix frames at which read `n` (from 1; `createSound` makes the first two) of a movie whose first frame is
    /// mixed at `start` runs: as soon as the play position passes `(n - 2)` chunks, at the end of that mix block
    /// (1,600 frames), `late` frames after it.
    fn read_at(start: f64, n: u32, late: f64) -> f64 {
        let crossed = start + f64::from(n - 2) * CHUNK_FRAMES;
        (crossed / 1600.0).ceil() * 1600.0 + late
    }

    /// The movie's voice read as the game runs at `speed`: one read per game update (as `EventSystem::update` reads),
    /// each update mixing 1600 frames, the read late by up to an update; at every speed the heard movie sound tracks
    /// the mix within a mix block.
    #[test]
    fn the_movies_heard_sound_tracks_the_mix_at_every_game_speed() {
        let mut worsts = Vec::new();
        for speed in [1.0_f64, 2.0, 4.0, 8.0] {
            let (sound, start) = (0x1_2501, 96_000.0);
            let mut c = MovieClock::default();
            c.read(sound, 40_000.0, CHUNK_FRAMES);
            c.read(sound, 40_000.0, CHUNK_FRAMES);
            let mut mixed = start;
            let mut reads = 2_u32;
            let mut worst = 0.0_f64;
            // 60 s of movie at this speed: the mix pushes a block per update; a chunk is read at the first update after
            // the voice passed its start (reads - 2 chunks), late by a pseudo-random part of that update
            let mut seed = 0x2545_f491_u32;
            while mixed < start + 60.0 * 48_000.0 {
                mixed += 1600.0;
                while start + f64::from(reads - 1) * CHUNK_FRAMES <= mixed {
                    seed ^= seed << 13;
                    seed ^= seed >> 17;
                    seed ^= seed << 5;
                    let late = f64::from(seed % 1600);
                    reads += 1;
                    c.read(sound, mixed + late / speed.max(1.0), CHUNK_FRAMES);
                }
                // heard: the mix as played, a block behind what is pushed
                let heard = mixed - 1600.0;
                if heard > start + 4.0 * CHUNK_FRAMES {
                    let MovieHeard::At(at) = c.heard(heard) else { panic!("anchored at ×{speed}") };
                    worst = worst.max((at - (heard - start)).abs());
                }
            }
            worsts.push((speed, worst, c.slips()));
        }
        assert!(worsts.iter().all(|w| w.1 <= 3_200.0 && w.2 == 0), "heard off the mix (speed, worst frames, slips): {worsts:?}");
    }

    #[test]
    fn the_movies_heard_sound_is_where_its_reads_put_it_in_the_mix() {
        let (sound, start) = (0x1_2501, 96_000.0);
        let mut c = MovieClock::default();
        // nothing read: no sound track (the picture keeps the game's time)
        assert_eq!(c.heard(200_000.0), MovieHeard::NoSound);
        // createSound's two reads say nothing about where it plays (full here: this test is the mix's anchor alone)
        c.read(sound, 40_000.0, CHUNK_FRAMES);
        c.read(sound, 40_000.0, CHUNK_FRAMES);
        assert_eq!(c.heard(200_000.0), MovieHeard::NotYet);
        // the reads as the play position passes each chunk: some late (a slow game update), one a block early (the
        // feeder mixed the block but had not pushed it yet)
        let late = [0.0, 3_000.0, 4_000.0, 400.0, 1_600.0, 0.0, 3_800.0, -1_600.0, 200.0, 2_500.0];
        for (k, l) in late.iter().enumerate() {
            let n = u32::try_from(k).unwrap() + 3;
            c.read(sound, read_at(start, n, *l), CHUNK_FRAMES);
        }
        // another stream's read is not this movie's
        c.read(0x9_9901, 1e9, CHUNK_FRAMES);
        // read 12 ran once the position passed 10 chunks; half a chunk on
        let heard = start + 10.5 * CHUNK_FRAMES;
        let MovieHeard::At(at) = c.heard(heard) else { panic!("anchored") };
        // within a mix block (33 ms) of the truth, never ahead of it by more than the early read's block
        let truth = heard - start;
        assert!((at - truth).abs() <= 1_600.0, "heard {at}, truth {truth}");
        // never past the end of what was read (12 chunks), whatever the mix says (a paused
        // channel, a stalled game)
        let MovieHeard::At(capped) = c.heard(1e7) else { panic!("anchored") };
        assert!((capped - 12.0 * CHUNK_FRAMES).abs() < 1e-9, "capped {capped}");
        // the late reads so far were within a chunk: no slip
        assert_eq!(c.slips(), 0);
        // the channel paused for 10 s of mix: the first read after it slips the anchor
        let resumed = start + 480_000.0;
        for n in 13..=22 {
            c.read(sound, read_at(resumed, n, 0.0), CHUNK_FRAMES);
        }
        let heard = resumed + 20.5 * CHUNK_FRAMES;
        let MovieHeard::At(after) = c.heard(heard) else { panic!("anchored") };
        let truth = heard - resumed;
        assert!((after - truth).abs() <= 1_600.0, "heard {after}, truth {truth}");
        assert_eq!(c.slips(), 1);
        // a read two chunks late: the voice ran dry for one
        c.read(sound, read_at(resumed, 23, 2.0 * CHUNK_FRAMES), CHUNK_FRAMES);
        assert_eq!(c.slips(), 2);
        // it ran dry for a chunk: what is heard is a chunk behind where it was
        let MovieHeard::At(slipped) = c.heard(heard + 2.0 * CHUNK_FRAMES) else { panic!("anchored") };
        let truth = heard + 2.0 * CHUNK_FRAMES - resumed - CHUNK_FRAMES;
        assert!((slipped - truth).abs() <= 1_600.0, "heard {slipped}, truth {truth}");
        // a new movie starts again
        c.reset();
        assert_eq!(c.heard(heard), MovieHeard::NoSound);
    }

    /// A movie up and playing at `frame`, its first frame shown.
    fn live(frame: u32) -> Manager {
        Manager {
            up: true,
            playing: true,
            frame,
            shown: true,
            ended: false,
            no_skip: false,
        }
    }

    /// The game's reader delivers nothing in `createSound`'s reads and its prebuffer and comes short when its packets run
    /// dry: what is heard is the movie's own sound, not the stream's position.
    #[test]
    fn the_heard_movie_skips_the_silence_its_reader_left() {
        let (sound, start) = (0x1_2501, 96_000.0);
        let mut c = MovieClock::default();
        c.read(sound, 40_000.0, 0.0);
        c.read(sound, 40_000.0, 0.0);
        // read 3 (the prebuffer): nothing; 4 on full; 5 half; then full
        let delivered = [0.0, CHUNK_FRAMES, 2_048.0, CHUNK_FRAMES, CHUNK_FRAMES, CHUNK_FRAMES];
        for (k, d) in delivered.iter().enumerate() {
            let n = u32::try_from(k).unwrap() + 3;
            // on time, at the chunk's very frame (this test is the mapping alone)
            c.read(sound, start + f64::from(n - 2) * CHUNK_FRAMES, *d);
        }
        let at = |stream: f64| match c.heard(start + stream) {
            MovieHeard::At(f) => f,
            h => panic!("{h:?}"),
        };
        // chunks 0..3 (reads 1-3) are silence: the movie's sound has not begun
        assert!(at(2.5 * CHUNK_FRAMES).abs() < 1e-9);
        // chunk 3 (read 4) is its first 4,096 frames
        assert!((at(3.25 * CHUNK_FRAMES) - 1_024.0).abs() < 1e-9);
        // chunk 4 (read 5) delivered half: its second half holds the sound where it stopped
        assert!((at(4.25 * CHUNK_FRAMES) - (CHUNK_FRAMES + 1_024.0)).abs() < 1e-9);
        assert!((at(4.75 * CHUNK_FRAMES) - (CHUNK_FRAMES + 2_048.0)).abs() < 1e-9);
        assert!((at(5.5 * CHUNK_FRAMES) - (CHUNK_FRAMES + 2_048.0 + 2_048.0)).abs() < 1e-9);
        // the short read after the sound began is a gap; the prebuffer before it is not
        assert_eq!(c.gaps(), (2_048.0, 1));
    }

    #[test]
    fn the_readers_untouched_tail_is_counted_in_whole_frames() {
        let s = SENTINEL;
        let mut pcm = vec![1u8, 2, 3, 4];
        pcm.extend(s.repeat(6));
        assert_eq!(untouched_tail(&pcm), 12);
        // a sentinel sample in the delivered sound, not at the end, is sound
        let mut pcm = [s, s].concat();
        pcm.extend([1u8, 2, 3, 4]);
        assert_eq!(untouched_tail(&pcm), 0);
        // one channel's sentinel only: delivered
        let pcm = [s, [0, 0]].concat();
        assert_eq!(untouched_tail(&pcm), 0);
    }

    #[test]
    fn a_skip_waits_for_the_first_frames_and_refuses_what_is_not_this_movie() {
        let (manager, player, seq) = (0x1000, 0x1038, 7);
        let gate = |m: Manager| skip_gate(m, manager, (player, seq), player, seq);
        // frames 0 and 1, or none shown yet: wait (the writes at frame 0 hung the game)
        assert_eq!(gate(live(0)), Gate::Wait);
        assert_eq!(gate(live(1)), Gate::Wait);
        assert_eq!(gate(Manager { shown: false, ..live(5) }), Gate::Wait);
        assert_eq!(gate(live(2)), Gate::Apply);
        assert_eq!(gate(live(0xfffd)), Gate::Apply);
        // ended or skipped (0xfffe and up), over, down, forbidden: refuse
        assert_eq!(gate(live(0xfffe)), Gate::Refuse);
        assert_eq!(gate(live(0xffff)), Gate::Refuse);
        assert_eq!(gate(Manager { ended: true, ..live(5) }), Gate::Refuse);
        assert_eq!(gate(Manager { playing: false, ..live(5) }), Gate::Refuse);
        assert_eq!(gate(Manager { up: false, ..live(5) }), Gate::Refuse);
        assert_eq!(gate(Manager { no_skip: true, ..live(5) }), Gate::Refuse);
        // another player, another open on the same player, no manager
        assert_eq!(skip_gate(live(5), manager, (player, seq), 0x2038, seq), Gate::Refuse);
        assert_eq!(skip_gate(live(5), manager, (player, seq + 1), player, seq), Gate::Refuse);
        assert_eq!(skip_gate(live(5), 0x2000, (player, seq), player, seq), Gate::Refuse);
        assert_eq!(skip_gate(live(5), 0, (0, seq), 0, seq), Gate::Refuse);
        assert_eq!(skip_gate(live(5), manager, (player, seq), 0, seq), Gate::Refuse);
    }

    #[test]
    fn a_new_movie_on_the_manager_is_not_ended_by_the_last_one() {
        let manager = 0x1000;
        let mut mem = ffx_bridge::VecMem::new(manager, 0x800);
        mem.write(manager + 0x710, 1u8); // the last movie ended
        // a movie on another player leaves it alone
        clear_ended(&mut mem, manager, 0x5038);
        assert_eq!(mem.read::<u8>(manager + 0x710), 1);
        // the manager's own playback opens a movie: not ended
        clear_ended(&mut mem, manager, manager + PLAYBACK);
        assert_eq!(mem.read::<u8>(manager + 0x710), 0);
        let m = read_manager(|a| mem.read(a), |a| mem.read(a), manager);
        assert!(!m.ended);
        // and no manager: nothing written
        clear_ended(&mut mem, 0, PLAYBACK);
    }

    #[test]
    fn the_movie_read_level_is_the_pcm_rms() {
        assert!(pcm_rms(&[0; 64]).abs() < f32::EPSILON);
        assert!(pcm_rms(&[]).abs() < f32::EPSILON);
        let full: Vec<u8> = [i16::MIN, i16::MIN].iter().flat_map(|s| s.to_le_bytes()).collect();
        assert!((pcm_rms(&full) - 1.0).abs() < 1e-6);
    }

    #[test]
    fn player_levels_replace_the_game_settings_and_holds_stay_on_top() {
        let levels = [Some(80), Some(40), None, Some(0)];
        let free = (false, false);
        // the player's level replaces the game's value of its kind
        assert_eq!(level_value(&levels, free, 0x42, || 100), 80);
        assert_eq!(level_value(&levels, free, 0x43, || 100), 40);
        assert_eq!(level_value(&levels, free, 0x45, || 100), 0);
        // no level of its own: the game's settings
        assert_eq!(level_value(&levels, free, 0x44, || 70), 70);
        // a held music or voice stays silent whatever the level
        assert_eq!(level_value(&levels, (true, false), 0x43, || 100), 0);
        assert_eq!(level_value(&levels, (false, true), 0x44, || 100), 0);
        // the hold of one kind leaves the others alone
        assert_eq!(level_value(&levels, (true, true), 0x42, || 100), 80);
        // out of range: refused
        assert!(!set_volume(4, 50));
        assert!(!set_volume(-1, 50));
        assert!(!set_volume(0, 101));
        assert!(!set_volume(0, -1));
    }

    /// Lane B470: with the mix one bus at a time, the game's own Music, Voice and Sound effects commands keep 100 (the
    /// player's level is FFXU's mix's, applied while the game is held too), so nothing scales twice; Master and the
    /// whole-mix mode keep the player's levels as before.
    #[test]
    fn bus_mode_keeps_the_game_levels_at_full_and_master_its_own() {
        let levels = [Some(80), Some(0), Some(40), None];
        assert_eq!(game_levels_in(levels, true), [Some(80), Some(100), Some(100), None]);
        assert_eq!(game_levels_in(levels, false), levels);
        // a replacement's hold stays on top of the full level
        let held = game_levels_in(levels, true);
        assert_eq!(level_value(&held, (true, false), 0x43, || 100), 0);
        assert_eq!(level_value(&held, (false, false), 0x43, || 7), 100);
        assert_eq!(level_value(&held, (false, false), 0x45, || 7), 7);
    }

    #[test]
    fn replaced_ids_are_kept_per_kind() {
        set_replaced(SFX, [5, 7]);
        set_replaced(MUSIC, [0x10]);
        let a = audio().lock().unwrap();
        assert!(a.replaced[1].contains(&7));
        assert!(a.replaced[0].contains(&0x10));
        assert!(!a.replaced[2].contains(&5));
    }
}
