// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B613, mp-replay-check).

//! Does FFXU play a battle of the desktop game turn for turn? A recording of a shared battle of the desktop
//! multiplayer mod is read here: its Start, its commands and its per-turn state hashes.
//!
//! **A recording holds a player's save block.** It is never copied into the repository: its path comes in
//! `FFXU_DESKTOP_REPLAY`, and without that these tests say so and do nothing. Nothing of a save is printed.
//!
//! Two kinds of lines are read, both one JSON object a line:
//! - a relay proxy's `t/conn/dir/ty/len/hex`, a frame of the relay's protocol (`docs/protocol.md` there). `hex` is
//!   missing where the proxy kept only the length;
//! - the relay bot's `{"type":"Relayed","channel":..,"from":..,"payload_hex":..}`.
//!
//! Then each battle with a Start is driven here (`src/battle_sync/drive.rs`), one game per process on the virtual clock
//! as in `battle_sync_drive.rs`, and compared. What differs is printed, as a measurement: it fails no test.
//!
//! The desktop sends only a hash a turn. Its mod's log, when the battle was recorded with the hash trace on, has the
//! hashed fields too: named in `FFXU_DESKTOP_REPLAY_TRACE`, its rows are used where they hash to what was sent.
//!
//! A proxy that kept no Start's bytes leaves a battle without a beginning. It can be rebuilt from what else is there:
//! the seed, the rules and the label from the same log, and a dump of the host's save block from before the battle,
//! named in `FFXU_DESKTOP_REPLAY_BLOCK` as `battle=path`, the battle in hex as the tables here have it. That is no
//! recording: turn 1's hash must show that it is the same battle.
//!
//! A battle is played by the rules its Start names, ParityV2 (`src/battle_sync/ai_stream.rs`) included, or not at all.
//! `FFXU_DESKTOP_REPLAY_PROBE=1` asks another question of a battle under ParityV2: played without it, is the monsters'
//! private stream all that is missing? Until a turn is accepted, `brnd[2]`, which their draws come from then, is what
//! that stream was in the desktop's turn (from the trace). It is no replay, and its table says so.
//!
//! After its last turn the battle is played to its end, and the save it leaves is compared by the hash the desktop's End
//! message has (`save_hash` there; lane mp-coop-rules-parity). Only where every turn was equal: that one must be too.
//!
//! Cheats that were on in the desktop game are in no message. `FFXU_DESKTOP_REPLAY_CHEATS` names them, with commas:
//! `party-invincible`, `always-crit`, `damage-99999`. Each is on for the whole battle; or `name@A-B`, from the update
//! turn A was accepted in (0: from the start) to the one turn B was (nothing after the dash: to the end). A battle that
//! ends before turn B ends with the cheat on.

use std::collections::{BTreeMap, VecDeque};
use std::ffi::{CStr, CString, c_char};
use std::path::{Path, PathBuf};
use std::process::Command;
use std::thread::sleep;
use std::time::{Duration, Instant};

/// The recording to read: a file.
const RECORDING: &str = "FFXU_DESKTOP_REPLAY";
const TRACE: &str = "FFXU_DESKTOP_REPLAY_TRACE";
const CHEATS: &str = "FFXU_DESKTOP_REPLAY_CHEATS";
const DUMP: &str = "FFXU_DESKTOP_REPLAY_BLOCK";
const PROBE: &str = "FFXU_DESKTOP_REPLAY_PROBE";

const BLOCK: usize = 0x68c0;
/// The protocol's SeedBlock: 68 words of `brnd`, `rnd`, `rnd2`, `rand_fixed` (u16).
const SEED: usize = 68 * 4 + 4 + 4 + 2;
const COMMAND: usize = 0x48;
/// Actor slots a Start has a seat for.
const SEATS: usize = 31;

/// The relay's battle channel.
const BATTLE: u8 = 3;

const FLAG_RALLY: u8 = 0x40;
const RULE_PARITY_V1: u8 = 0x01;
const RULE_PARITY_V2: u8 = 0x02;
const RULE_RALLY_CALL: u8 = 0x04;
const RULE_PURSUERS: u8 = 0x08;
const RULE_FULL_PARTY: u8 = 0x10;
const RULE_PVP: u8 = 0x20;
const RULE_HASH_NO_CUES: u8 = 0x80;

/// Reads a payload from its front; `None` once it is too short.
struct Reader<'a>(&'a [u8]);

impl<'a> Reader<'a> {
    fn take(&mut self, n: usize) -> Option<&'a [u8]> {
        let (head, rest) = self.0.split_at_checked(n)?;
        self.0 = rest;
        Some(head)
    }

    fn u8(&mut self) -> Option<u8> {
        self.take(1).map(|b| b[0])
    }

    fn u32(&mut self) -> Option<u32> {
        self.take(4).map(|b| u32::from_le_bytes(b.try_into().unwrap()))
    }
}

/// A shared battle's Start, as its host sent it. No `Debug`: it holds a save.
#[derive(Clone, PartialEq)]
struct DesktopStart {
    label: u32,
    flags: u8,
    rules: u8,
    seed: Vec<u8>,
    block: Vec<u8>,
    encounter: [u8; 2],
}

impl DesktopStart {
    /// The payload after its kind and battle number.
    fn read(r: &mut Reader) -> Option<Self> {
        let (label, flags) = (r.u32()?, r.u8()?);
        let seed = r.take(SEED)?.to_vec();
        let raw = r.u32()? as usize;
        let packed = r.u32()? as usize;
        let block = inflate(r.take(packed)?).filter(|b| b.len() == raw && raw == BLOCK)?;
        r.take(4 * SEATS)?;
        if flags & FLAG_RALLY != 0 {
            r.take(3)?;
            let late = usize::from(r.u8()?);
            r.take(3 * late)?;
        }
        // the rules byte is there only when it is not 0, and the encounter's two bytes are always last
        let rules = if r.0.len() > 2 { r.u8()? } else { 0 };
        if rules & RULE_PURSUERS != 0 {
            let n = usize::from(r.u8()?);
            r.take(4 * n)?;
        }
        if rules & RULE_FULL_PARTY != 0 {
            let n = usize::from(r.u8()?);
            r.take(3 * n + 1)?;
        }
        let rest = r.take(r.0.len())?;
        // a duel's opponent block is not read: such a battle is not played here
        let encounter = match rest {
            &[a, b] => [a, b],
            [.., a, b] if rules & RULE_PVP != 0 => [*a, *b],
            _ => return None,
        };
        Some(Self { label, flags, rules, seed, block, encounter })
    }
}

/// Exactly one raw deflate stream, with nothing after it.
fn inflate(packed: &[u8]) -> Option<Vec<u8>> {
    let mut out = Vec::new();
    let mut stream = flate2::bufread::DeflateDecoder::new(packed);
    std::io::Read::read_to_end(&mut stream, &mut out).ok()?;
    (stream.total_in() == packed.len() as u64).then_some(out)
}

#[derive(Clone, Debug, PartialEq)]
struct DesktopCommand {
    turn: u32,
    actor: u8,
    block: Vec<u8>,
    gil: i32,
}

impl DesktopCommand {
    fn read(r: &mut Reader) -> Option<Self> {
        let (turn, actor) = (r.u32()?, r.u8()?);
        let block = r.take(COMMAND)?.to_vec();
        let gil = r.u32()?.cast_signed();
        // one more byte under the Rally call rule: who called
        (r.0.len() <= 1 && block[0] == actor && block[3] <= 3).then_some(Self { turn, actor, block, gil })
    }
}

/// What a recording tells of one shared battle.
#[derive(Clone, Default)]
struct Shared {
    start: Option<DesktopStart>,
    /// In the order they were relayed, each once.
    commands: Vec<DesktopCommand>,
    /// Each sender's (turn, hash), in order.
    hashes: BTreeMap<u32, Vec<(u32, u32)>>,
    /// The End, from whoever hosted then: the result and the save hash.
    end: Option<(u32, u32)>,
    /// The other messages of the battle, by kind.
    others: BTreeMap<u8, usize>,
}

/// A whole recording, and how much of it was understood.
#[derive(Default)]
struct Recording {
    battles: BTreeMap<u32, Shared>,
    lines: usize,
    /// Lines that are no JSON object, or whose bytes are no hex.
    broken: usize,
    /// Relayed battle messages this reader cannot read, by kind.
    unread: BTreeMap<u8, usize>,
    /// Relay frames the proxy kept only the length of: how many, and the lengths of those that can be a Start.
    without_bytes: usize,
    start_sized: Vec<u64>,
    /// Relay frames of other channels.
    other_channels: usize,
    /// Everything else: pings, acknowledgements, notes, room messages.
    not_relays: usize,
    /// This game's own player number (from Welcome).
    me: u32,
}

/// The smallest a Start's frame can be, less a little: its fixed parts and a well packed save block. Every other
/// message a game relays is far below it.
const START_SIZED: u64 = 3500;

fn unhex(s: &str) -> Option<Vec<u8>> {
    if !s.len().is_multiple_of(2) || !s.is_ascii() {
        return None;
    }
    (0..s.len() / 2).map(|k| u8::from_str_radix(&s[2 * k..2 * k + 2], 16).ok()).collect()
}

impl Recording {
    fn read(text: &str) -> Self {
        let mut all = Self::default();
        for line in text.lines().filter(|l| !l.trim().is_empty()) {
            all.lines += 1;
            if all.line(line).is_none() {
                all.broken += 1;
            }
        }
        all
    }

    fn line(&mut self, line: &str) -> Option<()> {
        let v: serde_json::Value = serde_json::from_str(line).ok()?;
        let v = v.as_object()?;
        if v.get("type").is_some_and(|t| t == "Relayed") {
            let from = u32::try_from(v.get("from")?.as_u64()?).ok()?;
            let channel = u8::try_from(v.get("channel")?.as_u64()?).ok()?;
            self.relayed(from, channel, &unhex(v.get("payload_hex")?.as_str()?)?);
            return Some(());
        }
        let ty = v.get("ty").and_then(|t| t.as_str());
        let relay = matches!(ty, Some("0x06" | "0x89"));
        let Some(hex) = v.get("hex") else {
            if relay {
                self.without_bytes += 1;
                self.start_sized.extend(v.get("len").and_then(serde_json::Value::as_u64).filter(|&n| n >= START_SIZED));
            } else {
                self.not_relays += 1;
            }
            return Some(());
        };
        let body = unhex(hex.as_str()?)?;
        self.frame(&body)
    }

    /// A frame's body: its type byte and fields.
    fn frame(&mut self, body: &[u8]) -> Option<()> {
        let mut r = Reader(body);
        match r.u8()? {
            // Relay: channel, target, flags, payload
            0x06 => {
                let channel = r.u8()?;
                r.take(4 + 1)?;
                let n = r.u32()? as usize;
                self.relayed(self.me, channel, r.take(n)?);
            }
            // Relayed: from, channel, flags, seq, server_ms, payload
            0x89 => {
                let (from, channel) = (r.u32()?, r.u8()?);
                r.take(1 + 8 + 8)?;
                let n = r.u32()? as usize;
                self.relayed(from, channel, r.take(n)?);
            }
            // Welcome: proto, player_id
            0x81 => {
                r.take(2)?;
                self.me = r.u32()?;
                self.not_relays += 1;
            }
            _ => self.not_relays += 1,
        }
        Some(())
    }

    fn relayed(&mut self, from: u32, channel: u8, payload: &[u8]) {
        if channel != BATTLE {
            self.other_channels += 1;
        } else if self.battle_message(from, payload).is_none() {
            *self.unread.entry(payload.first().copied().unwrap_or(0)).or_default() += 1;
        }
    }

    /// A message sent to everyone comes back to its sender, so a proxy sees it twice: what is there already is not
    /// kept again.
    fn battle_message(&mut self, from: u32, payload: &[u8]) -> Option<()> {
        let mut r = Reader(payload);
        let kind = r.u8()?;
        let battle = r.u32()?;
        match kind {
            1 => {
                let start = DesktopStart::read(&mut r)?;
                self.battles.entry(battle).or_default().start.get_or_insert(start);
            }
            4 => {
                let c = DesktopCommand::read(&mut r)?;
                let commands = &mut self.battles.entry(battle).or_default().commands;
                if !commands.contains(&c) {
                    commands.push(c);
                }
            }
            5 => {
                let turn = (r.u32()?, r.u32()?);
                r.0.is_empty().then_some(())?;
                let hashes = self.battles.entry(battle).or_default().hashes.entry(from).or_default();
                if !hashes.contains(&turn) {
                    hashes.push(turn);
                }
            }
            // Ready, Go, End, Dropped, Seat, Limit, Reel, Away, Call, After
            2 | 3 | 7 | 9..=15 => {
                let b = self.battles.entry(battle).or_default();
                *b.others.entry(kind).or_default() += 1;
                if kind == 7 {
                    b.end = b.end.or(r.u32().zip(r.u32()));
                }
            }
            _ => return None,
        }
        Some(())
    }

    /// Counts and headers only.
    fn tell(&self) {
        eprintln!(
            "RECORDING: {} lines: {} broken, {} no relay, {} relayed on other channels, {} relayed without their bytes",
            self.lines, self.broken, self.not_relays, self.other_channels, self.without_bytes
        );
        eprintln!("  battle messages not understood, by kind: {:?}", self.unread);
        if !self.start_sized.is_empty() {
            eprintln!("  of those without bytes, large enough for a Start: {:?} bytes", self.start_sized);
        }
        for (id, b) in &self.battles {
            let hashes: Vec<_> = b.hashes.iter().map(|(from, h)| format!("{} from player {from}", h.len())).collect();
            eprintln!(
                "  battle {id:08x}: {}; {} commands; hashes: {}; other messages by kind {:?}",
                b.start.as_ref().map_or("NO START".to_owned(), |s| format!(
                    "Start of {:08x}, flags {:#04x}, rules {:#04x}, encounter {:?}",
                    s.label, s.flags, s.rules, s.encounter
                )),
                b.commands.len(),
                hashes.join(", "),
                b.others
            );
        }
    }
}

/// The recording's path; without one `test` is skipped, and says why.
fn recording_path(test: &str) -> Option<PathBuf> {
    let path = std::env::var_os(RECORDING).filter(|p| !p.is_empty()).map(PathBuf::from);
    if path.is_none() {
        eprintln!(
            "SKIP (no {RECORDING}): desktop_replay::{test}: name a recording of a desktop battle; it holds a save, so \
             none is in the repository"
        );
    }
    path
}

fn read_recording(path: &Path) -> Recording {
    // a recording's folder says whose it is: no more than the file is named
    let text = std::fs::read_to_string(path).unwrap_or_else(|e| panic!("{RECORDING}: {e}"));
    Recording::read(&text)
}

#[test]
fn a_recording_is_read() {
    let Some(path) = recording_path("a_recording_is_read") else { return };
    let r = read_recording(&path);
    r.tell();
    assert_eq!(r.broken, 0, "lines that cannot be read");
    assert!(r.unread.is_empty(), "battle messages that cannot be read: {:?}", r.unread);
    if r.battles.is_empty() {
        assert!(r.without_bytes > 0, "no relay frame in it");
        eprintln!("  NOT COMPARABLE: the proxy kept only the lengths of the relayed messages");
    }
    for (id, b) in &r.battles {
        for hashes in b.hashes.values() {
            assert!(hashes.windows(2).all(|w| w[0].0 < w[1].0), "battle {id:08x}: hashes out of turn");
        }
    }
}

/// Made-up messages, with nothing of the game in them.
mod made_up {
    use super::*;

    pub fn block() -> Vec<u8> {
        (0..BLOCK).map(|k| (k * 7 % 251) as u8).collect()
    }

    /// `tail`: from the Rally block on, up to the encounter's bytes.
    pub fn start(battle: u32, flags: u8, tail: &[u8]) -> Vec<u8> {
        let mut packed = flate2::write::DeflateEncoder::new(Vec::new(), flate2::Compression::default());
        std::io::Write::write_all(&mut packed, &block()).unwrap();
        let packed = packed.finish().unwrap();
        let mut p = vec![1];
        p.extend(battle.to_le_bytes());
        p.extend(0x0046_0005u32.to_le_bytes());
        p.push(flags);
        p.extend((0..SEED).map(|k| k as u8));
        p.extend((BLOCK as u32).to_le_bytes());
        p.extend((packed.len() as u32).to_le_bytes());
        p.extend(packed);
        p.extend([0; 4 * SEATS]);
        p.extend(tail);
        p.extend([7, 9]);
        p
    }

    pub fn command(battle: u32, turn: u32, actor: u8) -> Vec<u8> {
        let mut p = vec![4];
        p.extend(battle.to_le_bytes());
        p.extend(turn.to_le_bytes());
        p.push(actor);
        p.push(actor);
        p.extend([0; COMMAND - 1]);
        p.extend((-5i32).to_le_bytes());
        p
    }

    pub fn small(kind: u8, battle: u32, a: u32, b: u32) -> Vec<u8> {
        let words = [battle, a, b];
        std::iter::once(kind).chain(words.into_iter().flat_map(u32::to_le_bytes)).collect()
    }

    fn hex(b: &[u8]) -> String {
        b.iter().map(|b| format!("{b:02x}")).collect()
    }

    /// The proxy's lines of a message this game (player 1) sends, or gets from `from`.
    pub fn sent(channel: u8, payload: &[u8]) -> String {
        let mut f = vec![0x06, channel, 0, 0, 0, 0, 0];
        f.extend((payload.len() as u32).to_le_bytes());
        f.extend(payload);
        format!(r#"{{"t":1.5,"conn":1,"dir":"c2s","ty":"0x06","len":{},"hex":"{}"}}"#, f.len(), hex(&f))
    }

    pub fn got(from: u32, channel: u8, payload: &[u8]) -> String {
        let mut f = vec![0x89];
        f.extend(from.to_le_bytes());
        f.extend([channel, 0]);
        f.extend([0; 16]);
        f.extend((payload.len() as u32).to_le_bytes());
        f.extend(payload);
        format!(r#"{{"t":1.5,"conn":1,"dir":"s2c","ty":"0x89","len":{},"hex":"{}"}}"#, f.len(), hex(&f))
    }

    pub fn bot(from: u32, payload: &[u8]) -> String {
        format!(r#"{{"type":"Relayed","channel":3,"flags":0,"from":{from},"payload_hex":"{}"}}"#, hex(payload))
    }

    pub const WELCOME: &str = r#"{"t":0,"conn":1,"dir":"s2c","ty":"0x81","len":7,"hex":"81020001000000"}"#;
}

#[test]
fn frames_become_starts_commands_and_hashes() {
    use made_up::*;
    let lines = [
        r#"{"t": 0, "note": "listening"}"#.to_owned(),
        WELCOME.to_owned(),
        r#"{"t":1,"conn":1,"dir":"c2s","ty":"0x07","len":9}"#.to_owned(),
        sent(3, &start(0x1_0002, 0x02, &[0x83])),
        // this game's own command comes back to it
        sent(3, &command(0x1_0002, 1, 4)),
        got(1, 3, &command(0x1_0002, 1, 4)),
        got(2, 3, &command(0x1_0002, 2, 3)),
        sent(3, &small(5, 0x1_0002, 1, 0xaabb_ccdd)),
        got(2, 3, &small(5, 0x1_0002, 1, 0xaabb_ccdd)),
        sent(3, &small(5, 0x1_0002, 2, 7)),
        sent(3, &small(7, 0x1_0002, 1, 0)),
        got(2, 1, &[1, 2, 3]),
        // not a message of the battle channel, one cut short, a Start whose bytes were not kept, no JSON
        got(2, 3, &small(6, 0x1_0002, 0, 0)),
        got(2, 3, &command(0x1_0002, 3, 3)[..40]),
        r#"{"t":2,"conn":1,"dir":"c2s","ty":"0x06","len":6984}"#.to_owned(),
        "{".to_owned(),
    ];
    let r = Recording::read(&lines.join("\n"));
    assert_eq!((r.lines, r.broken, r.not_relays, r.other_channels), (16, 1, 3, 1));
    assert_eq!((r.without_bytes, &r.start_sized), (1, &vec![6984]));
    assert_eq!(r.unread, BTreeMap::from([(4, 1), (6, 1)]));
    assert_eq!(r.battles.len(), 1);
    let b = &r.battles[&0x1_0002];
    assert_eq!(b.end, Some((1, 0)));
    let s = b.start.as_ref().unwrap();
    assert_eq!((s.label, s.flags, s.rules, s.encounter), (0x0046_0005, 2, 0x83, [7, 9]));
    assert_eq!(s.rules & (RULE_PARITY_V1 | RULE_PARITY_V2), 3);
    assert!(s.block == block() && s.seed == (0..SEED).map(|k| k as u8).collect::<Vec<_>>());
    let commands: Vec<_> = b.commands.iter().map(|c| (c.turn, c.actor, c.block.len(), c.gil)).collect();
    assert_eq!(commands, [(1, 4, COMMAND, -5), (2, 3, COMMAND, -5)]);
    assert_eq!(b.hashes, BTreeMap::from([(1, vec![(1, 0xaabb_ccdd), (2, 7)]), (2, vec![(1, 0xaabb_ccdd)])]));
    assert_eq!(b.others, BTreeMap::from([(7, 1)]));
}

#[test]
fn every_shape_of_a_start_is_read() {
    use made_up::*;
    let read = |flags, tail: &[u8]| {
        let r = Recording::read(&bot(1, &start(1, flags, tail)));
        r.battles.get(&1).and_then(|b| b.start.clone()).map(|s| (s.rules, s.encounter))
    };
    assert_eq!(read(0x02, &[]), Some((0, [7, 9])), "no rules byte");
    assert_eq!(read(0x02, &[0x83]), Some((0x83, [7, 9])));
    assert_eq!(read(0x42, &[0, 1, 2, 1, 3, 3, 2]), Some((0, [7, 9])), "Rally without rules");
    assert_eq!(read(0x42, &[0, 1, 2, 0, RULE_RALLY_CALL]), Some((RULE_RALLY_CALL, [7, 9])));
    let pursuers = [RULE_PURSUERS, 1, 0x14, 0x18, 0x10, 5];
    assert_eq!(read(0, &pursuers), Some((RULE_PURSUERS, [7, 9])));
    assert_eq!(read(0, &[RULE_FULL_PARTY, 1, 3, 3, 0, 1]), Some((RULE_FULL_PARTY, [7, 9])));
    assert_eq!(read(0, &[RULE_PVP, 1, 2, 3, 4, 5]), Some((RULE_PVP, [7, 9])), "a duel");
    assert_eq!(read(0, &[0x01, 5]), None, "a byte too many");
    // cut short, and a block that is no save block
    let whole = start(1, 0, &[]);
    assert_eq!(Recording::read(&bot(1, &whole[..whole.len() - 130])).unread, BTreeMap::from([(1, 1)]));
    assert!(inflate(&[1, 2, 3]).is_none());
}

/// The hashed fields of an actor, in their order.
const FIELDS: [(&str, usize); 8] = [
    ("id", 2),
    ("max HP/MP", 8),
    ("overdrive", 2),
    ("HP/MP", 8),
    ("statuses", 18),
    ("CTB and stat steps", 8),
    ("in battle", 1),
    ("KO/escaped/stone", 3),
];
const FIELDS_LEN: usize = 50;

/// What a turn's hash is made of.
#[derive(Clone, Default, PartialEq)]
struct Hashed {
    /// Each actor's slot and its [`FIELDS`].
    actors: Vec<(u8, Vec<u8>)>,
    rand_fixed: [u8; 2],
    cues: u8,
    /// The monsters' private stream, hashed under ParityV2 only. Newer desktop logs have it whatever the rules.
    ai_stream: Option<u32>,
}

fn fnv1a(h: u32, bytes: &[u8]) -> u32 {
    bytes.iter().fold(h, |h, &b| (h ^ u32::from(b)).wrapping_mul(16_777_619))
}

impl Hashed {
    /// The tap's own `state` of a turn (`docs/multiplayer-battle-tap.md`): the actors, `rand_fixed`, the cue count and,
    /// under ParityV2, the stream. `None` for any other length.
    fn of_tap(state: &[u8]) -> Option<Self> {
        const ACTOR: usize = 1 + FIELDS_LEN;
        let actors = state.len() / ACTOR * ACTOR;
        let (actors, tail) = state.split_at(actors);
        let (&[a, b, cues], ai_stream) = match tail.len() {
            3 => (tail.first_chunk()?, None),
            7 => (tail.first_chunk()?, Some(u32::from_le_bytes(*tail.last_chunk()?))),
            _ => return None,
        };
        let actors = actors.chunks(ACTOR).map(|a| (a[0], a[1..].to_vec())).collect();
        Some(Self { actors, rand_fixed: [a, b], cues, ai_stream })
    }

    /// The per-turn hash under `rules`; `None` where the stream is part of it and is not known.
    fn hash(&self, rules: u8) -> Option<u32> {
        let h = self.actors.iter().fold(2_166_136_261, |h, (_, a)| fnv1a(h, a));
        let h = fnv1a(h, &self.rand_fixed);
        let h = if rules & RULE_HASH_NO_CUES != 0 { h } else { fnv1a(h, &[self.cues]) };
        if rules & RULE_PARITY_V2 == 0 {
            return Some(h);
        }
        self.ai_stream.map(|ai| fnv1a(h, &ai.to_le_bytes()))
    }

    /// The cue count that alone makes this state's hash under `rules` `hash`, if one does: one in 2^24 by chance.
    fn cues_for(&self, rules: u8, hash: u32) -> Option<u8> {
        if rules & RULE_HASH_NO_CUES != 0 {
            return None;
        }
        (0..=u8::MAX).find(|&cues| Self { cues, ..self.clone() }.hash(rules) == Some(hash))
    }

    fn differs(&self, other: &Self) -> Vec<String> {
        let mut out = Vec::new();
        let slots: std::collections::BTreeSet<_> = self.actors.iter().chain(&other.actors).map(|a| a.0).collect();
        let of = |s: &Self, slot| s.actors.iter().find(|a| a.0 == slot).map(|a| a.1.clone());
        for slot in slots {
            let (Some(a), Some(b)) = (of(self, slot), of(other, slot)) else {
                out.push(format!("actor {slot:#04x}: only in one of them"));
                continue;
            };
            let mut at = 0;
            for (name, len) in FIELDS {
                let (a, b) = (&a[at..at + len], &b[at..at + len]);
                at += len;
                if a != b {
                    out.push(format!("actor {slot:#04x} {name}: desktop {a:02x?}, here {b:02x?}"));
                }
            }
        }
        if self.rand_fixed != other.rand_fixed {
            out.push(format!("rand_fixed: desktop {:02x?}, here {:02x?}", self.rand_fixed, other.rand_fixed));
        }
        if self.cues != other.cues {
            out.push(format!("command cue count: desktop {}, here {}", self.cues, other.cues));
        }
        // a game without ParityV2 has none to compare
        if let (Some(a), Some(b)) = (self.ai_stream, other.ai_stream)
            && a != b
        {
            out.push(format!("the monsters' private stream: desktop {a:08x}, here {b:08x}"));
        }
        out
    }
}

/// A row of the desktop's hash trace.
#[derive(Clone)]
struct Traced {
    turn: u32,
    actor: u32,
    hashed: Hashed,
    /// The random streams when it was hashed.
    brnd: Vec<u32>,
}

impl Traced {
    /// Whether the row is what was hashed to `hash`, under any rules.
    fn hashes_to(&self, hash: u32) -> bool {
        let rules = [0, RULE_PARITY_V2, RULE_HASH_NO_CUES, RULE_PARITY_V2 | RULE_HASH_NO_CUES];
        rules.iter().any(|&rules| self.hashed.hash(rules) == Some(hash))
    }
}

/// `hash trace turn N actor A: [00 E=0000 594=.. ...] [01 ..] brnd= [..] cues=0 fixed=0000`; `fixed` is newer than the
/// oldest logs and 0 in them.
fn traced(line: &str) -> Option<Traced> {
    let rest = line.split_once("hash trace turn ")?.1;
    let mut head = rest.split([' ', ':']);
    let turn = head.next()?.parse().ok()?;
    let actor = head.nth(1)?.parse().ok()?;
    let (actors, tail) = rest.split_once("brnd= [")?;
    let (brnd, tail) = tail.split_once(']')?;
    let brnd = brnd.split_whitespace().map(|w| u32::from_str_radix(w, 16).ok()).collect::<Option<Vec<_>>>()?;
    let mut hashed = Hashed::default();
    for part in actors.split('[').skip(1) {
        let mut words = part.split(']').next()?.split_whitespace();
        let slot = u8::from_str_radix(words.next()?, 16).ok()?;
        let fields: Vec<u8> = words.map(|w| unhex(w.split_once('=')?.1)).collect::<Option<Vec<_>>>()?.concat();
        (fields.len() == FIELDS_LEN).then_some(())?;
        hashed.actors.push((slot, fields));
    }
    for word in tail.split_whitespace() {
        match word.split_once('=') {
            Some(("cues", n)) => hashed.cues = n.parse().ok()?,
            Some(("ai", n)) => hashed.ai_stream = Some(u32::from_str_radix(n, 16).ok()?),
            Some(("fixed", n)) => hashed.rand_fixed = u16::from_str_radix(n, 16).ok()?.to_le_bytes(),
            _ => {}
        }
    }
    Some(Traced { turn, actor, hashed, brnd })
}

#[test]
fn a_trace_row_is_what_was_hashed() {
    // two made-up actors
    let actor = |slot: u8, b: u8| {
        let f = |name: &str, n: usize| format!(" {name}={}", format!("{b:02X}").repeat(n));
        let fields = [("E", 2), ("594", 8), ("5BC", 2), ("5D0", 8), ("606", 18), ("65C", 8), ("DC8", 1), ("DCC", 3)];
        format!("[{slot:02X}{}] ", fields.map(|(name, n)| f(name, n)).concat())
    };
    let actors = actor(0, 1) + &actor(0x15, 2);
    let row = format!("x: hash trace turn 12 actor 20:  {actors}brnd= [0000000a ffffffff] cues=3");
    let t = traced(&row).unwrap();
    assert_eq!((t.turn, t.actor, &t.brnd, t.hashed.cues), (12, 20, &vec![10, u32::MAX], 3));
    let bytes = [vec![1; FIELDS_LEN], vec![2; FIELDS_LEN], vec![0, 0]].concat();
    let h = fnv1a(2_166_136_261, &bytes);
    let (no_cues, v2) = (RULE_HASH_NO_CUES, RULE_PARITY_V2);
    assert_eq!((t.hashed.hash(no_cues), t.hashed.hash(0)), (Some(h), Some(fnv1a(h, &[3]))));
    assert_eq!(t.hashed.hash(v2), None, "no stream in the row");
    let ai = traced(&format!("{row} fixed=0000 ai=0a0b0c0d w2=00000001 h=00000002")).unwrap();
    assert!(ai.hashes_to(fnv1a(h, &[0x0d, 0x0c, 0x0b, 0x0a])) && ai.hashes_to(h) && !t.hashes_to(h ^ 1));
    // the tap's own bytes, without ParityV2 and with it
    let tap = [vec![0], vec![1; FIELDS_LEN], vec![0x15], vec![2; FIELDS_LEN], vec![0, 0, 3]].concat();
    let with_stream = [tap.clone(), vec![0x0d, 0x0c, 0x0b, 0x0a]].concat();
    assert!(Hashed::of_tap(&tap).unwrap() == t.hashed);
    assert!(Hashed::of_tap(&with_stream).unwrap() == ai.hashed);
    for more in [1, 2, 3, 5, 8, FIELDS_LEN] {
        assert!(Hashed::of_tap(&[tap.clone(), vec![9; more]].concat()).is_none(), "{more} bytes too many");
    }
    assert!(Hashed::of_tap(&tap[..2]).is_none() && Hashed::of_tap(&[]).is_none());
    // the cue count alone, with the stream in the hash where the rules say so
    assert_eq!(t.hashed.cues_for(0, fnv1a(h, &[7])), Some(7));
    assert_eq!(t.hashed.cues_for(0, h ^ 0x100), None);
    let under_v2 = fnv1a(h, &[7, 0x0d, 0x0c, 0x0b, 0x0a]);
    assert_eq!((ai.hashed.cues_for(v2, under_v2), t.hashed.cues_for(v2, under_v2)), (Some(7), None));
    assert_eq!(ai.hashed.cues_for(v2 | no_cues, under_v2), None, "no cue count in the hash");
    let mut other = ai.hashed.clone();
    other.ai_stream = Some(0x0a0b_0c0e);
    assert_ne!(ai.hashed.hash(v2 | no_cues), other.hash(v2 | no_cues));
    let stream = "the monsters' private stream: desktop 0a0b0c0d, here 0a0b0c0e";
    assert_eq!((ai.hashed.differs(&other), t.hashed.differs(&other)), (vec![stream.to_owned()], vec![]));
    other.actors[1].1[2 + 8 + 2] = 9;
    other.cues = 4;
    let differs = ai.hashed.differs(&other);
    assert_eq!(differs.len(), 3, "{differs:?}");
    assert!(differs[0].starts_with("actor 0x15 HP/MP") && differs[1].starts_with("command cue count"));
    assert_eq!(traced(&format!("{row} fixed=1234")).unwrap().hashed.rand_fixed, [0x34, 0x12]);
    assert!(traced("nothing").is_none());
}

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

/// `ffxu_battle_start` (native/include/ffx_unity_core.h).
#[repr(C)]
#[derive(Clone)]
struct Start {
    battle: u32,
    update: u32,
    scene: u32,
    first_strike: i32,
    encounter_a: u32,
    encounter_b: u32,
    rules: u32,
    seed_digest: u32,
    block_digest: u32,
    block_len: u32,
    brnd: [u32; 68],
    rnd: u32,
    rnd2: u32,
    rand_fixed: u32,
}

/// `ffxu_battle_sync_state`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
struct Status {
    armed: u32,
    running: u32,
    battle: u32,
    turn: u32,
    actor: u32,
    hash: u32,
    update: u32,
}

/// `ffxu_battle_event`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default)]
struct Event {
    seq: u64,
    kind: u32,
    battle: u32,
    update: u32,
    turn: u32,
    a: u32,
    b: u32,
    c: u32,
    point: u32,
}
const END: u32 = 4;
const REFUSED: u32 = 5;
const READY: u32 = 6;
const BEGAN: u32 = 7;
const COMMAND_GIVEN: u32 = 9;
const UNFIT: u32 = 11;
/// `FFXU_BATTLE_UNFIT_*`, from 1.
const WHY_UNFIT: [&str; 6] = [
    "its bytes are none the menu sets",
    "no command of this actor's now",
    "its cost",
    "its item, character, aeon or weapon",
    "its targets",
    "its gil",
];
/// How many turns ahead of the newest one the drive takes a command (else `FFXU_BATTLE_COMMAND_FAR`).
const AHEAD: u32 = 64;
/// A seat's owner: another game's player.
const REMOTE: u8 = 2;

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_write(g: *mut Game, addr: u32, data: *const u8, len: u32) -> i32;
    fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_start(dir: *const c_char, documents: *const c_char, error: *mut c_char, cap: u32) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_battle_sync_arm(g: *mut Game, on: i32, rules: u32) -> i32;
    fn ffxu_battle_sync_start(g: *mut Game, out: *mut Start, block: *mut u8, cap: u32) -> i32;
    fn ffxu_battle_sync_status(g: *mut Game, out: *mut Status) -> i32;
    fn ffxu_request_save_borrow(g: *mut Game, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_battle_sync_drive_start(g: *mut Game, s: *const Start, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_battle_sync_go(g: *mut Game) -> i32;
    fn ffxu_battle_sync_seats(g: *mut Game, owners: *const u8, count: u32) -> i32;
    fn ffxu_battle_sync_submit(
        g: *mut Game,
        battle: u32,
        turn: u32,
        actor: u32,
        point: u32,
        block: *const u8,
        len: u32,
        gil: i32,
    ) -> i32;
    fn ffxu_battle_sync_events(g: *mut Game, after: u64, out: *mut Event, max: u32, lost: *mut u64) -> i32;
}

/// Which battle this process plays: `battle=folder`.
const CHILD: &str = "FFXU_DESKTOP_REPLAY_CHILD";
const BRND: u32 = 0x0113_5ee0;
/// The game's debug bytes: the party takes no damage; every hit is a critical one.
const PARTY_INVINCIBLE: u32 = 0x0112_a8f9;
const ALWAYS_CRIT: u32 = 0x0112_a90d;
const DAMAGE_99999: u32 = 0x0112_a910;
/// The stream the camera's and the motions' draws come from, whose number follows the frames. ParityV2 is for it.
const COSMETIC: usize = 2;

/// A cheat byte, and the turns it goes on and off at.
#[derive(Clone, Copy, Debug, PartialEq)]
struct Cheat {
    addr: u32,
    on: u32,
    off: Option<u32>,
}

impl Cheat {
    fn read(list: &str) -> Vec<Self> {
        let one = |cheat: &str| {
            let (name, turns) = cheat.split_once('@').unwrap_or((cheat, "0-"));
            let addr = match name {
                "party-invincible" => PARTY_INVINCIBLE,
                "always-crit" => ALWAYS_CRIT,
                "damage-99999" => DAMAGE_99999,
                _ => panic!("{CHEATS}: no cheat {name}"),
            };
            let (on, off) = turns.split_once('-').unwrap_or_else(|| panic!("{CHEATS}: {cheat}: name@A-B"));
            let turn = |t: &str| t.parse().unwrap_or_else(|_| panic!("{CHEATS}: {cheat}: no turn {t:?}"));
            let c = Self { addr, on: turn(on), off: (!off.is_empty()).then(|| turn(off)) };
            assert!(c.off.is_none_or(|off| c.on < off), "{CHEATS}: {cheat}: it goes off before it is on");
            c
        };
        list.split(',').filter(|c| !c.is_empty()).map(one).collect()
    }

    /// Whether the byte at `addr` is to be on after the update turn `turn` was accepted in.
    fn is_on(cheats: &[Self], addr: u32, turn: u32) -> bool {
        cheats.iter().any(|c| c.addr == addr && c.on <= turn && c.off.is_none_or(|off| turn < off))
    }

    /// The bytes that change with turn `turn`, each with its new value.
    fn changes(cheats: &[Self], turn: u32) -> Vec<(u32, bool)> {
        let addrs: std::collections::BTreeSet<_> = cheats.iter().map(|c| c.addr).collect();
        let before = |addr| turn > 0 && Self::is_on(cheats, addr, turn - 1);
        let now = addrs.into_iter().map(|addr| (addr, Self::is_on(cheats, addr, turn)));
        now.filter(|&(addr, on)| on != before(addr)).collect()
    }
}

#[test]
#[should_panic(expected = "it goes off before it is on")]
fn a_cheat_goes_off_after_it_is_on() {
    Cheat::read("always-crit@9-3");
}

#[test]
fn cheats_are_read() {
    assert_eq!(Cheat::read(""), []);
    assert_eq!(
        Cheat::read("party-invincible,damage-99999@3-,always-crit@0-77"),
        [
            Cheat { addr: PARTY_INVINCIBLE, on: 0, off: None },
            Cheat { addr: DAMAGE_99999, on: 3, off: None },
            Cheat { addr: ALWAYS_CRIT, on: 0, off: Some(77) }
        ]
    );
    let cheats = Cheat::read("party-invincible@3-9,always-crit,party-invincible@12-");
    let changes = |turn| Cheat::changes(&cheats, turn);
    assert_eq!((changes(0), changes(1)), (vec![(ALWAYS_CRIT, true)], vec![]));
    assert_eq!((changes(3), changes(9)), (vec![(PARTY_INVINCIBLE, true)], vec![(PARTY_INVINCIBLE, false)]));
    assert_eq!(changes(12), [(PARTY_INVINCIBLE, true)]);
    // a battle of 7 turns ends with it on
    let on = |turn| Cheat::is_on(&cheats, PARTY_INVINCIBLE, turn);
    assert_eq!([2, 3, 7, 8, 9, 11, 12, 99].map(on), [false, true, true, true, false, false, true, true]);
}

/// No run of the game may reach a Steam account.
fn no_steam() {
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"), "FFX_NO_STEAM");
}

/// How many seconds the game gets for one update or write: it is often loading, on a machine that builds.
const PATIENCE: u64 = 120;

/// The game under test, parked.
struct Play {
    g: *mut Game,
    _slot: ffx_import::test_support::GameSlot,
}

impl Play {
    fn state(&self) -> serde_json::Value {
        let mut bytes = vec![0; 16384];
        let len = unsafe { ffxu_state(self.g, bytes.as_mut_ptr(), 16384) };
        assert!((0..16384).contains(&len));
        serde_json::from_str(&unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy()).unwrap()
    }

    fn update(&self) -> i64 {
        unsafe { ffxu_snapshot_update(self.g) }
    }

    fn wait(&self, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
        let deadline = Instant::now() + Duration::from_secs(seconds);
        while !ready() {
            assert_eq!(unsafe { ffxu_is_running(self.g) }, 1, "{what}: {}", self.state());
            assert!(Instant::now() < deadline, "{what}: {}", self.state());
            sleep(Duration::from_millis(1));
        }
    }

    /// One update, parked before and after.
    fn step(&self) {
        let from = self.update();
        assert_eq!(unsafe { ffxu_step(self.g, 1) }, 1);
        self.wait(PATIENCE, "step", || unsafe { ffxu_is_paused(self.g) } == 1 && self.update() > from);
    }

    fn step_until(&self, limit: u32, what: &str, mut ready: impl FnMut() -> bool) {
        for _ in 0..limit {
            if ready() {
                return;
            }
            self.step();
        }
        assert!(ready(), "{what} not after {limit} updates: {}", self.state());
    }

    fn brnd(&self) -> Vec<u32> {
        let mut out = vec![0u8; 68 * 4];
        assert_eq!(unsafe { ffxu_eval_read(self.g, BRND, out.as_mut_ptr(), 68 * 4) }, 68 * 4);
        out.as_chunks::<4>().0.iter().map(|w| u32::from_le_bytes(*w)).collect()
    }

    fn status(&self) -> Status {
        let mut s = Status::default();
        assert_eq!(unsafe { ffxu_battle_sync_status(self.g, &mut s) }, 1);
        s
    }

    fn told(&self, kind: u32) -> Vec<Event> {
        let (mut all, mut after, mut lost) = (Vec::new(), 0, 0);
        loop {
            let mut out = [Event::default(); 64];
            let n = unsafe { ffxu_battle_sync_events(self.g, after, out.as_mut_ptr(), 64, &mut lost) };
            assert_eq!(lost, 0);
            let Some(last) = out[..usize::try_from(n).unwrap()].last() else { return all };
            after = last.seq;
            all.extend(out[..n as usize].iter().filter(|e| e.kind == kind));
        }
    }

    /// The game booted in `scratch`, parked in the room of developer save 109: a field to start a battle from.
    fn boot(scratch: &Path) -> Self {
        no_steam();
        let dir = std::env::var("FFX_GAME_DIR").unwrap();
        let docs = scratch.join("documents");
        let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
        std::fs::create_dir_all(&ini).unwrap();
        std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
        std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
        let dir = CString::new(dir).unwrap();
        let docs = CString::new(docs.to_str().unwrap()).unwrap();
        let mut error = [0; 512];
        unsafe { ffxu_enable_dev_eval() };
        let slot = ffx_import::test_support::game_slot();
        let g = unsafe { ffxu_start(dir.as_ptr(), docs.as_ptr(), error.as_mut_ptr(), 512) };
        assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
        let p = Self { g, _slot: slot };
        unsafe { ffxu_set_focus(g, 1) };
        p.wait(300, "boot", || p.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && p.update() > 30);
        assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
        p.wait(PATIENCE, "park", || unsafe { ffxu_is_paused(g) } == 1);
        assert_eq!(unsafe { ffxu_set_fast(g, 1) }, 1);
        let asked = p.state()["updates"].as_u64().unwrap();
        assert_eq!(unsafe { ffxu_request_devsave(g, 109) }, 1);
        p.step_until(4000, "the developer save", || {
            let s = p.state();
            s["updates"].as_u64().is_some_and(|n| n > asked + 1) && s["event_frame"].as_u64().is_some_and(|n| n > 45)
        });
        (0..30).for_each(|_| p.step());
        p
    }

    fn byte(&self, addr: u32) -> u8 {
        let mut now = [0u8];
        assert_eq!(unsafe { ffxu_eval_read(self.g, addr, now.as_mut_ptr(), 1) }, 1);
        now[0]
    }

    /// Puts `word` into the stream the monsters' draws come from here, before the next update.
    fn put_stream(&self, word: u32) {
        let addr = BRND + 4 * COSMETIC as u32;
        assert_eq!(unsafe { ffxu_eval_write(self.g, addr, word.to_le_bytes().as_ptr(), 4) }, 1);
        self.wait(PATIENCE, "the probe's write", || self.brnd()[COSMETIC] == word);
    }

    /// Turns the cheats of turn `turn` on or off before the next update, and sees that it is done.
    fn cheat(&self, cheats: &[Cheat], turn: u32) {
        for (addr, on) in Cheat::changes(cheats, turn) {
            let value = u8::from(on);
            assert_eq!(unsafe { ffxu_eval_write(self.g, addr, [value].as_ptr(), 1) }, 1);
            self.wait(PATIENCE, "a cheat's write", || self.byte(addr) == value);
            eprintln!("  cheat {addr:#x} is {value} from turn {turn} on");
        }
    }

    fn stop(self) {
        assert_eq!(unsafe { ffxu_set_paused(self.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_stop(self.g, 10.0) }, 1);
    }
}

/// The Start as the drive takes it. The forced first strike is in no field of its own: the flags say what the battle
/// came with (4 the party's, 8 the monsters').
fn driven(s: &DesktopStart) -> Start {
    let word = |k: usize| u32::from_le_bytes(s.seed[4 * k..4 * k + 4].try_into().unwrap());
    Start {
        battle: 0,
        update: 0,
        scene: s.label,
        first_strike: match s.flags & 0x0c {
            4 => 1,
            8 => 2,
            _ => -1,
        },
        encounter_a: u32::from(s.encounter[0]),
        encounter_b: u32::from(s.encounter[1]),
        rules: u32::from(s.rules),
        seed_digest: 0,
        block_digest: 0,
        block_len: BLOCK as u32,
        brnd: std::array::from_fn(word),
        rnd: word(68),
        rnd2: word(69),
        rand_fixed: u32::from(u16::from_le_bytes([s.seed[280], s.seed[281]])),
    }
}

/// Which random streams differ.
fn streams(a: &[u32], b: &[u32]) -> Vec<usize> {
    (0..68).filter(|&k| a.get(k) != b.get(k)).collect()
}

/// The recording's commands still to give, by turn, each with its menu point's number: the drive counts how often an
/// actor came to one in a turn, from 1. A Switch out and in again makes a second.
struct Orders(VecDeque<(DesktopCommand, u32)>);

impl Orders {
    fn new(commands: &[DesktopCommand]) -> Self {
        let mut points = BTreeMap::new();
        let numbered = commands.iter().map(|c| {
            let point = points.entry((c.turn, c.actor)).or_insert(0);
            *point += 1;
            (c.clone(), *point)
        });
        let mut all: Vec<_> = numbered.collect();
        all.sort_by_key(|(c, _)| c.turn);
        Self(all.into())
    }

    /// The next one the drive takes while `now` is the newest turn.
    fn due(&mut self, now: u32) -> Option<(DesktopCommand, u32)> {
        let near = self.0.front().is_some_and(|(c, _)| c.turn <= now + AHEAD);
        if near { self.0.pop_front() } else { None }
    }
}

#[test]
fn commands_are_given_as_the_battle_goes() {
    let c = |turn, actor| DesktopCommand { turn, actor, block: vec![actor; COMMAND], gil: 0 };
    // actor 4 switches out and in again in turn 2; two players' commands crossed
    let mut orders = Orders::new(&[c(1, 3), c(2, 4), c(2, 5), c(2, 4), c(66, 3), c(64, 4), c(65, 5)]);
    let mut due = |now| {
        let given = std::iter::from_fn(|| orders.due(now));
        given.map(|(c, point)| (c.turn, c.actor, point)).collect::<Vec<_>>()
    };
    assert_eq!(due(0), [(1, 3, 1), (2, 4, 1), (2, 5, 1), (2, 4, 2), (64, 4, 1)]);
    assert_eq!((due(0), due(1), due(2), due(200)), (vec![], vec![(65, 5, 1)], vec![(66, 3, 1)], vec![]));
}

impl Play {
    /// Gives the drive every command it takes now.
    fn give(&self, orders: &mut Orders) {
        let now = self.status();
        while let Some((c, point)) = orders.due(now.turn) {
            let (block, len) = (c.block.as_ptr(), COMMAND as u32);
            let (turn, actor) = (c.turn, u32::from(c.actor));
            let said = unsafe { ffxu_battle_sync_submit(self.g, now.battle, turn, actor, point, block, len, c.gil) };
            assert_eq!(said, 0, "the command of turn {turn} actor {actor} point {point} at turn {}", now.turn);
        }
    }

    /// Drives the battle up to its first update, with every party seat played elsewhere, and played by the Start's own
    /// `rules`.
    fn begin(&self, s: &DesktopStart, rules: u8, orders: &mut Orders) {
        assert_eq!(unsafe { ffxu_battle_sync_arm(self.g, 1, 0) }, 1);
        let mut seats = [0u8; 0x1c];
        seats[..0x12].fill(REMOTE);
        assert_eq!(unsafe { ffxu_battle_sync_seats(self.g, seats.as_ptr(), 0x1c) }, 1);
        let start = Start { rules: rules.into(), ..driven(s) };
        // the player's own save first, as every guest must (lane B611)
        assert_eq!(unsafe { ffxu_request_save_borrow(self.g, s.block.as_ptr(), BLOCK as u32, 0) }, 1);
        let said = unsafe { ffxu_battle_sync_drive_start(self.g, &start, s.block.as_ptr(), BLOCK as u32, 0) };
        assert_eq!(said, 0, "the drive refused the Start (rules {rules:#04x})");
        self.step_until(3000, "the driven battle's start", || {
            let refused = self.told(REFUSED);
            assert!(refused.is_empty(), "refused: {refused:?}");
            self.status().running == 1
        });
        let mut now = std::mem::MaybeUninit::<Start>::zeroed();
        let mut block = vec![0u8; BLOCK];
        assert_eq!(unsafe { ffxu_battle_sync_start(self.g, now.as_mut_ptr(), block.as_mut_ptr(), BLOCK as u32) }, 1);
        let now = unsafe { now.assume_init() };
        assert_eq!((now.scene, now.brnd, now.rnd, now.rnd2), (start.scene, start.brnd, start.rnd, start.rnd2));
        assert_eq!(now.rules, start.rules, "the rules the battle is hashed under");
        // where they differ, never what is there
        let differ: Vec<_> = (0..BLOCK).filter(|&k| block[k] != s.block[k]).collect();
        eprintln!("  driven: label {:08x}, first strike {}, block differs at {differ:x?}", now.scene, now.first_strike);
        self.step_until(3000, "the barrier", || !self.told(READY).is_empty());
        eprintln!("  streams the load moved here: {:?}", streams(&start.brnd, &self.brnd()));
        self.give(orders);
        assert_eq!(unsafe { ffxu_battle_sync_go(self.g) }, 1);
        self.step_until(600, "the battle after Go", || !self.told(BEGAN).is_empty());
        // ParityV1 puts the seed back here, and ParityV2's stream starts from it
        let restored = self.told(BEGAN)[0].b == 1;
        assert_eq!(restored, rules & RULE_PARITY_V1 != 0, "the seed put back");
        eprintln!("  begun under rules {rules:#04x}, the Start's seed put back: {restored}");
    }
}

/// The turns the tap wrote into `path`: (turn, actor, hash, what was hashed).
fn tapped(path: &Path) -> Vec<(u32, u32, u32, Hashed)> {
    let text = std::fs::read_to_string(path).unwrap();
    let lines = text.lines().map(|l| serde_json::from_str::<serde_json::Value>(l).unwrap());
    let turns = lines.filter(|l| l["kind"] == "turn").map(|l| {
        let n = |k: &str| l[k].as_u64().unwrap() as u32;
        let hash = u32::from_str_radix(l["hash"].as_str().unwrap(), 16).unwrap();
        let state = unhex(l["state"].as_str().unwrap()).unwrap();
        let hashed = Hashed::of_tap(&state).unwrap_or_else(|| panic!("a state line of {} bytes", state.len()));
        (n("turn"), n("actor"), hash, hashed)
    });
    turns.collect()
}

/// The desktop's own state in turn `turn`, where the trace has a row that hashes to what the desktop sent.
fn desktop_state(trace: &[Traced], turn: u32, hash: u32) -> Option<&Traced> {
    trace.iter().find(|t| t.turn == turn && t.hashes_to(hash))
}

fn trace_text() -> String {
    let Some(path) = std::env::var_os(TRACE).filter(|p| !p.is_empty()) else { return String::new() };
    std::fs::read_to_string(path).unwrap_or_else(|e| panic!("{TRACE}: {e}"))
}

/// The seed a host's log has of battle `id`'s Start, as its SeedBlock, with the label and the rules:
/// `host starts 0xLABEL (..` and then `battle seed trace battle=N start host-snapshot rules=R brnd=[..] rnd=.. rnd2=..
/// fixed=..`.
fn logged_start(log: &str, id: u32) -> Option<(u32, u8, Vec<u8>)> {
    let hex = |s: &str| u32::from_str_radix(s, 16).ok();
    let head = format!("battle seed trace battle={id} start host-snapshot rules=");
    let mut label = None;
    for line in log.lines() {
        if let Some((_, rest)) = line.split_once("host starts 0x") {
            // `LABEL (Scripted, rules=3) ..`: any other flag says there is more in the Start than the log tells
            let (at, flags) = rest.split_once(" (")?;
            let known = flags.split(')').next()?.split(", ").all(|f| f == "Scripted" || f.starts_with("rules="));
            label = hex(at).filter(|_| known);
        }
        let Some((_, rest)) = line.split_once(&head) else { continue };
        let (rules, rest) = rest.split_once(" brnd=[")?;
        let (words, tail) = rest.split_once(']')?;
        let mut seed = Vec::new();
        for w in words.split_whitespace() {
            seed.extend(hex(w)?.to_le_bytes());
        }
        let of = |name: &str| tail.split_whitespace().find_map(|w| w.strip_prefix(name)).and_then(hex);
        seed.extend(of("rnd=")?.to_le_bytes());
        seed.extend(of("rnd2=")?.to_le_bytes());
        seed.extend(&of("fixed=")?.to_le_bytes()[..2]);
        return (seed.len() == SEED).then_some((label?, rules.parse().ok()?, seed));
    }
    None
}

/// The battle and the path [`DUMP`] names. It is there for one battle of the recording that lost its Start: any other
/// name is a mistake.
fn named_dump<'a>(named: &'a str, battles: &BTreeMap<u32, Shared>) -> Result<(u32, &'a str), String> {
    let (battle, path) = named.split_once('=').ok_or("no battle=path")?;
    let there = || battles.keys().map(|id| format!("{id:08x}")).collect::<Vec<_>>().join(", ");
    let id = u32::from_str_radix(battle, 16).map_err(|_| format!("{battle:?} is no battle in hex, as {}", there()))?;
    match battles.get(&id) {
        None => Err(format!("no battle {id:08x} in the recording, which has {}", there())),
        Some(b) if b.start.is_some() => Err(format!("battle {id:08x} has its own Start in the recording")),
        Some(_) => Ok((id, path)),
    }
}

#[test]
fn a_dump_is_for_a_battle_without_a_start() {
    use made_up::*;
    let lines = [sent(3, &start(0x1_0001, 0, &[])), sent(3, &command(0x1_0002, 1, 4))];
    let battles = Recording::read(&lines.join("\n")).battles;
    let why = |named| named_dump(named, &battles).unwrap_err();
    assert_eq!(named_dump("00010002=/a=b", &battles), Ok((0x1_0002, "/a=b")));
    assert_eq!(why("00010002"), "no battle=path");
    assert_eq!(why("0x00010002=d"), "\"0x00010002\" is no battle in hex, as 00010001, 00010002");
    // the number the desktop's own log has: 0x00010002 in decimal
    assert_eq!(why("65538=d"), "no battle 00065538 in the recording, which has 00010001, 00010002");
    assert_eq!(why("00010001=d"), "battle 00010001 has its own Start in the recording");
}

/// The one Start that can be put together from the log and a dump ([`DUMP`]), and its battle. What neither tells is as
/// in every Start of the recordings that kept theirs: no forced first strike, the encounter's bytes 0.
fn rebuilt(battles: &BTreeMap<u32, Shared>) -> Option<(u32, DesktopStart)> {
    let named = std::env::var(DUMP).ok().filter(|v| !v.is_empty())?;
    let (id, path) = named_dump(&named, battles).unwrap_or_else(|why| panic!("{DUMP}: {why}"));
    let block = std::fs::read(path).unwrap_or_else(|e| panic!("{DUMP}: {e}"));
    assert_eq!(block.len(), BLOCK, "{DUMP}: no save block");
    let logged = logged_start(&trace_text(), id);
    let (label, rules, seed) = logged.unwrap_or_else(|| panic!("{TRACE}: no Start of {id:08x} that can be rebuilt"));
    Some((id, DesktopStart { label, flags: 0x02, rules, seed, block, encounter: [0, 0] }))
}

#[test]
fn a_logged_start_is_read() {
    let words = |from: u32| (from..from + 68).map(|w| format!("{w:08x}")).collect::<Vec<_>>().join(" ");
    let start = |id: u32, from| {
        let seed = format!("brnd=[{}] rnd=0000000a rnd2=0000000b fixed=1234", words(from));
        format!("x: host starts 0x00DD000{id} (Scripted) seed 0 for 1 guest(s)\n")
            + &format!("x: battle seed trace battle={id} start host-snapshot rules=131 {seed}\n")
    };
    let log = start(1, 100) + &start(2, 200);
    let (label, rules, seed) = logged_start(&log, 2).unwrap();
    assert_eq!((label, rules, seed.len()), (0x00dd_0002, 0x83, SEED));
    assert_eq!((&seed[..4], &seed[272..]), (&[200, 0, 0, 0][..], &[10, 0, 0, 0, 11, 0, 0, 0, 0x34, 0x12][..]));
    assert!(logged_start(&log, 3).is_none());
    assert!(logged_start(&log.replace("(Scripted)", "(Scripted, Rally, rules=7)"), 2).is_none());
}

/// The battle's turns as its host hashed them: the player who sent the Start's battle number (its high half).
fn host_hashes(id: u32, b: &Shared) -> &[(u32, u32)] {
    b.hashes.get(&(id >> 16)).or_else(|| b.hashes.values().next()).map_or(&[], Vec::as_slice)
}

/// A battle in which nothing is accepted for so many updates goes no further: it waits for a command the recording does
/// not have, or shows its Game Over.
const QUIET: u32 = 3000;

impl Play {
    /// Plays on until `turns` turns were accepted, the battle ends or nothing happens any more; why it stopped, and the
    /// newest turn then. `streams` gets the random streams after each turn's update; `probe`: the desktop's private
    /// stream by turn.
    fn play_on(
        &self,
        turns: u32,
        orders: &mut Orders,
        cheats: &[Cheat],
        probe: &BTreeMap<u32, u32>,
        streams: &mut BTreeMap<u32, Vec<u32>>,
    ) -> (&'static str, u32) {
        let (mut last, mut quiet) = (0, 0);
        self.cheat(cheats, 0);
        loop {
            let s = self.status();
            for turn in last + 1..=s.turn {
                self.cheat(cheats, turn);
                streams.insert(turn, self.brnd());
            }
            let unfit = self.told(UNFIT);
            for e in &unfit {
                let why = WHY_UNFIT.get((e.b as usize).wrapping_sub(1)).copied().unwrap_or("why is not known here");
                eprintln!("UNFIT: turn {} actor {} point {}: the game did not get it: {why}", e.turn, e.a, e.point);
            }
            if s.turn >= turns {
                return ("every recorded turn was played", s.turn);
            } else if s.running == 0 {
                return ("the battle ended here", s.turn);
            } else if !unfit.is_empty() {
                // its turn waits for another one, which the recording does not have
                return ("a command was not fit to be given", s.turn);
            } else if quiet == QUIET {
                return ("no turn came any more", s.turn);
            }
            self.give(orders);
            quiet = if s.turn == last { quiet + 1 } else { 0 };
            last = s.turn;
            if let Some(&word) = probe.get(&(s.turn + 1)) {
                self.put_stream(word);
            }
            self.step();
        }
    }
}

impl Play {
    /// Plays the battle out after its last recorded turn: its result and the hash of the save it leaves, or `None` when it
    /// does not end.
    fn play_out(&self, orders: &mut Orders) -> Option<(u32, u32)> {
        for _ in 0..QUIET {
            if self.status().running == 0 {
                break;
            }
            self.give(orders);
            self.step();
        }
        self.told(END).first().map(|e| (e.a, e.point))
    }
}

/// One turn of both games.
struct Pair<'a> {
    turn: u32,
    expected: Option<u32>,
    here: Option<&'a (u32, u32, u32, Hashed)>,
    desktop: Option<&'a Traced>,
    /// The random streams that differ after its update.
    streams: Option<Vec<usize>>,
    /// The desktop's rules.
    rules: u8,
    /// Played without the ParityV2 of those rules ([`PROBE`]).
    probed: bool,
}

impl Pair<'_> {
    /// Equal; or equal but for the command cue count, with the desktop's.
    fn verdict(&self) -> Result<Option<u8>, &'static str> {
        let (Some(expected), Some((_, _, got, state))) = (self.expected, self.here) else {
            return Err("one side only");
        };
        if expected == *got {
            return Ok(None);
        }
        if !self.probed {
            return state.cues_for(self.rules, expected).map(Some).ok_or("DIFFERS");
        }
        // its stream is hashed and is not here: with the desktop's own the rest of the hash is still compared
        let ai_stream = self.desktop.and_then(|d| d.hashed.ai_stream);
        ai_stream.ok_or("no stream to compare with")?;
        let same = Hashed { ai_stream, ..state.clone() }.hash(self.rules) == Some(expected);
        if same { Ok(None) } else { Err("DIFFERS") }
    }

    fn tell(&self) {
        let or = |v: Option<String>| v.unwrap_or_else(|| "-".to_owned());
        eprintln!(
            "| {} | {} | {} | {} | {} | {} | {} |",
            self.turn,
            or(self.desktop.map(|d| d.actor.to_string())),
            or(self.here.map(|h| h.1.to_string())),
            or(self.expected.map(|h| format!("{h:08x}"))),
            or(self.here.map(|h| format!("{:08x}", h.2))),
            match self.verdict() {
                Ok(None) if self.probed => "equal, with the desktop's stream".to_owned(),
                Ok(None) => "equal".to_owned(),
                Ok(Some(n)) => format!("cue count only: {n}, here {}", self.here.unwrap().3.cues),
                Err(why) => why.to_owned(),
            },
            or(self.streams.as_ref().map(|s| format!("{s:?}")))
        );
    }
}

/// The child: battle `id` of the recording.
fn play(id: u32, folder: &Path) {
    let r = read_recording(&PathBuf::from(std::env::var_os(RECORDING).unwrap()));
    let b = &r.battles[&id];
    let hashes = host_hashes(id, b);
    let p = Play::boot(folder);
    let from_dump = || rebuilt(&r.battles).filter(|r| r.0 == id).map(|r| r.1);
    let start = b.start.clone().or_else(from_dump).unwrap();
    if b.start.is_none() {
        let (label, rules) = (start.label, start.rules);
        eprintln!("  REBUILT Start of {id:08x}: label {label:08x}, rules {rules:#04x}: from a log and a dump");
    }
    let cheats = Cheat::read(&std::env::var(CHEATS).unwrap_or_default());
    let trace: Vec<_> = trace_text().lines().filter_map(traced).collect();
    let probed = start.rules & RULE_PARITY_V2 != 0 && std::env::var(PROBE).is_ok_and(|v| v == "1");
    let asked = hashes.iter().filter(|_| probed);
    let probe = asked.filter_map(|&(turn, hash)| Some((turn, desktop_state(&trace, turn, hash)?.hashed.ai_stream?)));
    let probe = probe.collect();
    let rules = if probed { start.rules & !RULE_PARITY_V2 } else { start.rules };
    let mut orders = Orders::new(&b.commands);
    p.begin(&start, rules, &mut orders);
    let mut brnd = BTreeMap::new();
    let (why, reached) = p.play_on(hashes.last().unwrap().0, &mut orders, &cheats, &probe, &mut brnd);
    // each was seen to take when it was written: did the game leave it so? told after the table
    let changed: Vec<_> =
        cheats.iter().filter(|c| p.byte(c.addr) != u8::from(Cheat::is_on(&cheats, c.addr, reached))).collect();
    let end = b.end.filter(|_| !probed).map(|e| (e, p.play_out(&mut orders)));
    let given = p.told(COMMAND_GIVEN).iter().filter(|e| e.c == 1).count();
    p.stop();
    let own = tapped(Path::new(&std::env::var_os("FFXU_BATTLE_TAP_RECORD").unwrap()));
    let last = own.len().max(hashes.last().unwrap().0 as usize) as u32;
    let pairs = (1..=last).map(|turn| {
        let expected = hashes.iter().find(|h| h.0 == turn).map(|h| h.1);
        let desktop = expected.and_then(|h| desktop_state(&trace, turn, h));
        let streams = desktop.zip(brnd.get(&turn)).map(|(d, here)| streams(&d.brnd, here));
        Pair { turn, expected, here: own.iter().find(|t| t.0 == turn), desktop, streams, rules: start.rules, probed }
    });
    let pairs: Vec<_> = pairs.collect();
    if probed {
        eprintln!("PROBE, no replay: brnd[{COSMETIC}] is the desktop's private stream before {} turns", probe.len());
    }
    eprintln!("BATTLE {id:08x}: {why}; {given} of {} commands given", b.commands.len());
    eprintln!("| turn | actor, desktop | actor, here | expected | got | | streams apart |");
    eprintln!("|---|---|---|---|---|---|---|");
    pairs.iter().for_each(Pair::tell);
    if rules & RULE_PARITY_V2 != 0 {
        // told in the hash of the turn after the one that drew
        let moved: Vec<_> = own.windows(2).filter(|t| t[0].3.ai_stream != t[1].3.ai_stream).map(|t| t[1].0).collect();
        let n = own.len();
        eprintln!("PARITYV2: the monsters' private stream is in all {n} hashes here; it moved by turns {moved:?}");
    }
    tell_verdict(id, b, &pairs, probed);
    let all_equal = pairs.iter().all(|p| p.verdict() == Ok(None));
    if let Some(((result, save), here)) = end {
        let here = here.map_or("no end".to_owned(), |(r, h)| format!("result {r}, save {h:08x}"));
        let same = here == format!("result {result}, save {save:08x}");
        eprintln!("END {id:08x}: the desktop's: result {result}, save {save:08x}; here: {here}; every turn equal: {all_equal}");
        assert!(same || !all_equal, "the same battle left another save here");
    }
    // after all that was measured is told
    assert!(own.iter().all(|t| t.3.hash(rules) == Some(t.2)), "a hash here is not that of its own state");
    assert!(changed.is_empty(), "the game changed a cheat by turn {reached}: {changed:x?}");
}

/// How far the two games are equal, and what differs in the first turn that is not.
fn tell_verdict(id: u32, b: &Shared, pairs: &[Pair], probed: bool) {
    let hashes_equal = pairs.iter().take_while(|p| p.verdict() == Ok(None)).count();
    let states_equal = pairs.iter().take_while(|p| p.verdict().is_ok()).count();
    if b.start.is_none() && hashes_equal == 0 {
        eprintln!("VERDICT {id:08x}: not comparable: the rebuilt Start is not this battle's");
        return;
    }
    let how = if probed { " (PROBE; the hash is compared with the desktop's stream in it)" } else { "" };
    let all = host_hashes(id, b).len();
    eprintln!("VERDICT {id:08x}: the first {hashes_equal} of {all} turns are equal{how}");
    if states_equal != hashes_equal {
        eprintln!("  the first {states_equal} but for the command cue count");
    }
    // read after the turn's update here, at the hash there: what the rest of that update draws is apart for one turn
    let apart = |p: &Pair| p.streams.as_ref().is_some_and(|s| s.iter().any(|&k| k != COSMETIC));
    let seen = pairs[..states_equal].iter().filter(|p| p.streams.is_some()).count();
    let turns: Vec<_> = pairs[..states_equal].iter().filter(|p| apart(p)).map(|p| p.turn).collect();
    let twice = turns.windows(2).filter(|t| t[1] == t[0] + 1).count();
    eprintln!(
        "STREAMS: in {seen} equal turns with a trace, streams other than {COSMETIC} are apart in turns {turns:?}, \
         {twice} times in two turns running"
    );
    let Some(split) = pairs.get(states_equal) else { return };
    eprintln!("FIRST SPLIT: turn {}", split.turn);
    let (Some(d), Some(h)) = (split.desktop, split.here) else {
        return eprintln!("  the hashed fields are not known of both");
    };
    let differs = d.hashed.differs(&h.3);
    if differs.is_empty() {
        eprintln!("  in no field that both have");
    }
    differs.iter().for_each(|d| eprintln!("  {d}"));
}

/// The folder of a child's own recording, which holds a save too: never the work tree, and gone with the test.
struct Private(PathBuf);

impl Private {
    fn new(name: &str) -> Self {
        let base = std::env::var_os("FFXU_XLEFT_DIR").map_or_else(std::env::temp_dir, PathBuf::from);
        let dir = base.join(format!("desktop-replay-{name}-{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        Self(dir)
    }
}

impl Drop for Private {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

/// Why a battle cannot be played here, if it cannot.
fn not_comparable(b: &Shared, start: Option<&DesktopStart>) -> Option<&'static str> {
    match start {
        None => Some("its Start's bytes were not recorded"),
        Some(s) if s.rules & RULE_PVP != 0 => Some("a duel"),
        Some(s) if s.rules & (RULE_RALLY_CALL | RULE_PURSUERS | RULE_FULL_PARTY) != 0 => Some("late members"),
        Some(s) if s.flags & FLAG_RALLY != 0 => Some("late members"),
        Some(_) if b.hashes.is_empty() => Some("no hashes"),
        Some(_) => None,
    }
}

#[test]
fn a_desktop_battle_is_played_again() {
    let test = "a_desktop_battle_is_played_again";
    if let Ok(v) = std::env::var(CHILD) {
        let (id, folder) = v.split_once('=').expect("battle=folder");
        return play(u32::from_str_radix(id, 16).unwrap(), Path::new(folder));
    }
    let Some(path) = recording_path(test) else { return };
    if ffx_import::test_support::game_dir(&format!("desktop_replay::{test}")).is_none() {
        return;
    }
    no_steam();
    let battles = read_recording(&path).battles;
    let rebuilt = rebuilt(&battles);
    for (id, b) in &battles {
        let from_dump = rebuilt.as_ref().filter(|r| r.0 == *id).map(|r| &r.1);
        if let Some(why) = not_comparable(b, b.start.as_ref().or(from_dump)) {
            eprintln!("VERDICT {id:08x}: not comparable: {why}");
            continue;
        }
        let private = Private::new(&format!("{id:08x}"));
        let status = Command::new(std::env::current_exe().unwrap())
            .args(["--exact", test, "--nocapture", "--test-threads=1"])
            .env(CHILD, format!("{id:08x}={}", private.0.display()))
            .env("FFXU_VIRTUAL_CLOCK", "1")
            .env("FFXU_BATTLE_TAP_RECORD", private.0.join("own.jsonl"))
            .env_remove("FFXU_FAST_VERIFY")
            .status()
            .unwrap();
        assert!(status.success(), "battle {id:08x}: {status}");
    }
}
