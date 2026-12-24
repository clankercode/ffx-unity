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

use std::collections::BTreeMap;
use std::path::{Path, PathBuf};

/// The recording to read: a file.
const RECORDING: &str = "FFXU_DESKTOP_REPLAY";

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
                *self.battles.entry(battle).or_default().others.entry(kind).or_default() += 1;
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
