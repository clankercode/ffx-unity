// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B384, blitz-top-scorers): read-only reader for blitzball league & tournament top scorers.

//! Reads the running blitzball competition (Spira League or Yevon Cup tournament) and its top
//! scorers directly from `g_SaveData` (`0x0112_ca90`), combining the saved cumulative competition
//! tally with the live in-match goal log (`bltz0000`/`bltz0002` write each goal live to storage 0
//! `+0x14b6`, `g_SaveData + 0x16a2`, before `bltz0201` commits them at full-time).
//!
//! All offsets were verified against `upstream/ffx-rust/docs/formats/save.md` and the shipped
//! `bltz0000.ebp`, `bltz0002.ebp`, `bltz0200.ebp`, and `bltz0201.ebp` scripts. Read-only, fixed
//! size, zero heap allocations per update, zero cost outside `bltz*` events.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, OnceLock, PoisonError};

use crate::battle::Source;
use crate::blitz::{BlitzState, FLAG_ACTIVE, FLAG_SETUP, FLAG_TUTORIAL};

/// `g_SaveData` (`upstream/ffx-rust/crates/ffx-state/src/read.rs`).
pub const SAVE_DATA: u32 = 0x0112_ca90;

/// Offsets inside `g_SaveData` (storage 0 starts at `+0x1ec`).
pub mod off {
    /// `u16`: story progress (`st0 0x0a00`); `> 582` is post-Luca free blitzball (`bltz0000`/`bltz0201`).
    pub const STORY_PROGRESS: u32 = 0x0bec;
    /// `u8[6]`: `BlitzballTeamSizes` (`st0 0x0a88`); team 5 is Besaid Aurochs.
    pub const TEAM_SIZES: u32 = 0x0c74;
    /// `u8[48]` (`6 * 8`): `BlitzballTeamRosters` (`st0 0x141a`), player ids `0..60`.
    pub const TEAM_ROSTERS: u32 = 0x1606;
    /// `u8`: match half flag (`st0 0x1454`): 0 pre-match/1st half, 1 half-time/2nd half/overtime.
    pub const MATCH_HALF: u32 = 0x1640;
    /// `u8`: Spira League round (`st0 0x1486`): 1..=10 while a league is running.
    pub const LEAGUE_ROUND: u32 = 0x1672;
    /// `u8`: main stadium menu choice (`st0 0x148e`): 0 League, 1 Tournament, 2 Exhibition, 3 Tutorial.
    pub const COMPETITION_MODE: u32 = 0x167a;
    /// `u8`: Yevon Cup state (`st0 0x14b3`): 20 Round 1, 21 Semifinals, 22 Finals.
    pub const TOURNEY_STATE: u32 = 0x169f;
    /// `u8[100]`: in-match goal log (`st0 0x14b6`), filled with sentinel `92` by `bltz0200` before kickoff;
    /// each goal writes `player_id` or `player_id + 100` (`entry % 100` is the scorer `0..60`).
    pub const GOAL_LOG: u32 = 0x16a2;
    /// `u16[60]`: cumulative Spira League goals per player (`st0 0x16a8`, `bltz0201` v37).
    pub const LEAGUE_GOALS: u32 = 0x1894;
    /// `u16[60]`: cumulative Yevon Cup (Tournament) goals per player (`st0 0x1720`, `bltz0201` v38).
    pub const TOURNEY_GOALS: u32 = 0x190c;
}

/// Story progress threshold: `<= 582` is the Luca story match, `> 582` is free post-Luca blitzball.
pub const STORY_AFTER_LUCA: u16 = 582;
pub const PLAYERS: usize = 60;
pub const TEAMS: usize = 6;
pub const ROSTER_SLOTS: usize = 8;
pub const GOAL_LOG_LEN: usize = 100;
/// Sentinel written by `bltz0200` to unused `goal_log` slots before kickoff (`bltz0201` skips `== 92`).
pub const GOAL_LOG_SENTINEL: u8 = 92;
/// Team index of the Besaid Aurochs (the player's team).
pub const AUROCHS_TEAM: u8 = 5;
/// Team id for a free agent (not on any of the 6 rosters).
pub const FREE_AGENT_TEAM: u8 = 0xff;

/// Wire format constants (`native/include/ffx_unity_blitz.h`, `ffxu_blitz_scorers`).
pub const MAGIC: [u8; 4] = *b"FXBS";
pub const VERSION: u16 = 1;
pub const MAX_ROWS: usize = 10;
pub const BYTES: usize = 16 + MAX_ROWS * 8; // 96 bytes

/// Competition kinds in the wire record.
pub const COMP_NONE: u8 = 0;
pub const COMP_LEAGUE: u8 = 1;
pub const COMP_TOURNAMENT: u8 = 2;
/// Competition selector for `read_competition` / `ffxu_blitz_competition_scorers` (auto-detect active competition).
pub const COMP_AUTO: u8 = 0;

/// Record flags in the wire record.
pub const FLAG_IN_MATCH: u8 = 0x01;
pub const FLAG_IN_SETUP: u8 = 0x02;
pub const FLAG_HALF_TIME: u8 = 0x04;
pub const FLAG_LIVE_GOALS: u8 = 0x08;

/// Row flags in the wire record.
pub const ROW_OURS: u8 = 0x01;

/// One ranked scorer row (8 bytes on the wire).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct ScorerRow {
    pub player: u8,
    pub team: u8,
    pub rank: u8,
    pub flags: u8,
    pub goals: u16,
    pub match_goals: u16,
}

/// Read-only snapshot of the active competition's top scorers (fixed size, zero heap allocations).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct BlitzScorers {
    pub update: u32,
    pub competition: u8,
    pub round: u8,
    pub flags: u8,
    pub count: u8,
    pub rows: [ScorerRow; MAX_ROWS],
}

static ACTIVE: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<BlitzScorers> {
    static STATE: OnceLock<Mutex<BlitzScorers>> = OnceLock::new();
    STATE.get_or_init(|| Mutex::new(BlitzScorers::default()))
}

pub fn store(s: BlitzScorers) {
    let active = s.competition != COMP_NONE;
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
    ACTIVE.store(active, Ordering::Release);
}

pub fn clear(update: u32) {
    if ACTIVE.swap(false, Ordering::AcqRel) {
        *newest().lock().unwrap_or_else(PoisonError::into_inner) =
            BlitzScorers { update, ..BlitzScorers::default() };
    }
}

pub fn reset() {
    ACTIVE.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = BlitzScorers::default();
}

#[must_use]
pub fn is_active() -> bool {
    ACTIVE.load(Ordering::Acquire)
}

#[must_use]
pub fn state() -> BlitzScorers {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

fn read_u8<S: Source>(src: &S, addr: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(addr, &mut b).then_some(b[0])
}

fn read_u16<S: Source>(src: &S, addr: u32) -> Option<u16> {
    let mut b = [0u8; 2];
    src.read(addr, &mut b).then(|| u16::from_le_bytes(b))
}

/// True when any open `bltz0200` window is showing a team-setup screen (Assign Positions 16..18,
/// Set Techs 19..35, Set Mark / Mark: / Proceed 36..40, tech/opponent cards 41..134) rather than
/// the main stadium menu (`0..=15`, `135`).
fn has_setup_window(blitz: &BlitzState) -> bool {
    blitz.window_msg.iter().any(|&m| (16..=134).contains(&m))
}

/// Reads the running competition's top scorers from guest memory (read-only, zero heap allocation).
#[must_use]
pub fn read<S: Source>(src: &S, blitz: &BlitzState) -> BlitzScorers {
    let out = BlitzScorers { update: blitz.update, ..BlitzScorers::default() };
    let in_match = (blitz.flags & FLAG_ACTIVE) != 0 && (blitz.flags & FLAG_TUTORIAL) == 0;
    let in_setup_event = (blitz.flags & FLAG_SETUP) != 0;
    if !in_match && !in_setup_event {
        return out;
    }

    // Luca story match has story_progress <= 582 (560..=575) with competition_mode == 0: not a league.
    let Some(story) = read_u16(src, SAVE_DATA + off::STORY_PROGRESS) else { return out };
    if story <= STORY_AFTER_LUCA {
        return out;
    }

    let Some(match_half) = read_u8(src, SAVE_DATA + off::MATCH_HALF) else { return out };
    let half_time = match_half != 0;

    // In `bltz0200`, only treat a competition as active while a team-setup window (`16..=134`) is
    // actually open. This hides the main stadium menu (`match_half == 0`, messages `0..=15` / `135`),
    // half-time fade-in/out frames, and Yevon Cup tournament-bye fadeouts (where `bltz0200` sets
    // `match_half = 1` before `MapChange(212, 0)` with all windows closed).
    if in_setup_event && !has_setup_window(blitz) {
        return out;
    }

    let Some(mode) = read_u8(src, SAVE_DATA + off::COMPETITION_MODE) else { return out };
    let (competition, round, goals_off) = match mode {
        0 => {
            let r = read_u8(src, SAVE_DATA + off::LEAGUE_ROUND).unwrap_or(0);
            if !(1..=10).contains(&r) {
                return out;
            }
            (COMP_LEAGUE, r, off::LEAGUE_GOALS)
        }
        1 => {
            let st = read_u8(src, SAVE_DATA + off::TOURNEY_STATE).unwrap_or(0);
            if !(20..=22).contains(&st) {
                return out;
            }
            (COMP_TOURNAMENT, st - 19, off::TOURNEY_GOALS)
        }
        _ => return out,
    };

    let include_live = in_match || (in_setup_event && half_time);
    build_scorers(src, blitz.update, competition, round, goals_off, in_match, in_setup_event, half_time, include_live)
        .unwrap_or(out)
}

/// Reads the save's Spira League or Yevon Cup top scorers on demand (API 23, `ffxu_blitz_competition_scorers`),
/// including on the main stadium menu and on the field whenever a post-Luca save is loaded.
///
/// `comp_req`: `0` (`COMP_AUTO`) picks the active competition (preferring `COMPETITION_MODE`), `1` (`COMP_LEAGUE`)
/// reads Spira League, `2` (`COMP_TOURNAMENT`) reads Yevon Cup. Live `GOAL_LOG` entries are added only when a
/// match (or half-time) is running for the same competition.
#[must_use]
pub fn read_competition<S: Source>(src: &S, comp_req: u8, blitz: Option<&BlitzState>) -> Option<BlitzScorers> {
    if !crate::cheats::is_game_loaded(src) {
        return None;
    }
    let story = read_u16(src, SAVE_DATA + off::STORY_PROGRESS)?;
    if story <= STORY_AFTER_LUCA {
        return None;
    }

    let mode = read_u8(src, SAVE_DATA + off::COMPETITION_MODE)?;
    let league_round = read_u8(src, SAVE_DATA + off::LEAGUE_ROUND).unwrap_or(0);
    let tourney_state = read_u8(src, SAVE_DATA + off::TOURNEY_STATE).unwrap_or(0);
    let league_active = (1..=10).contains(&league_round);
    let tourney_active = (20..=22).contains(&tourney_state);

    let (competition, round, goals_off) = match comp_req {
        COMP_LEAGUE => {
            if !league_active && !has_any_goals(src, off::LEAGUE_GOALS) {
                return None;
            }
            let r = if league_active { league_round } else { 0 };
            (COMP_LEAGUE, r, off::LEAGUE_GOALS)
        }
        COMP_TOURNAMENT => {
            if !tourney_active && !has_any_goals(src, off::TOURNEY_GOALS) {
                return None;
            }
            let r = if tourney_active { tourney_state - 19 } else { 0 };
            (COMP_TOURNAMENT, r, off::TOURNEY_GOALS)
        }
        COMP_AUTO => {
            if mode == 0 && league_active {
                (COMP_LEAGUE, league_round, off::LEAGUE_GOALS)
            } else if mode == 1 && tourney_active {
                (COMP_TOURNAMENT, tourney_state - 19, off::TOURNEY_GOALS)
            } else if league_active {
                (COMP_LEAGUE, league_round, off::LEAGUE_GOALS)
            } else if tourney_active {
                (COMP_TOURNAMENT, tourney_state - 19, off::TOURNEY_GOALS)
            } else if has_any_goals(src, off::LEAGUE_GOALS) {
                (COMP_LEAGUE, 0, off::LEAGUE_GOALS)
            } else if has_any_goals(src, off::TOURNEY_GOALS) {
                (COMP_TOURNAMENT, 0, off::TOURNEY_GOALS)
            } else {
                return None;
            }
        }
        _ => return None,
    };

    let mode_matches = (mode == 0 && competition == COMP_LEAGUE) || (mode == 1 && competition == COMP_TOURNAMENT);
    let (update, in_match, in_setup) = match blitz {
        Some(b) if mode_matches => {
            let m = (b.flags & FLAG_ACTIVE) != 0 && (b.flags & FLAG_TUTORIAL) == 0;
            let s = (b.flags & FLAG_SETUP) != 0 && has_setup_window(b);
            (b.update, m, s)
        }
        _ => (0, false, false),
    };
    let half_time = (in_match || in_setup) && read_u8(src, SAVE_DATA + off::MATCH_HALF).is_some_and(|v| v != 0);
    let include_live = in_match || (in_setup && half_time);

    build_scorers(src, update, competition, round, goals_off, in_match, in_setup, half_time, include_live)
}

fn has_any_goals<S: Source>(src: &S, goals_off: u32) -> bool {
    let mut raw = [0u8; PLAYERS * 2];
    src.read(SAVE_DATA + goals_off, &mut raw) && raw.iter().any(|&b| b != 0)
}

#[allow(clippy::too_many_arguments)]
fn build_scorers<S: Source>(
    src: &S,
    update: u32,
    competition: u8,
    round: u8,
    goals_off: u32,
    in_match: bool,
    in_setup: bool,
    half_time: bool,
    include_live: bool,
) -> Option<BlitzScorers> {
    let mut out = BlitzScorers { update, ..BlitzScorers::default() };

    // Map each player 0..60 to his current team (0..6, or FREE_AGENT_TEAM).
    let mut team_of = [FREE_AGENT_TEAM; PLAYERS];
    let mut sizes = [0u8; TEAMS];
    let mut rosters = [0xffu8; TEAMS * ROSTER_SLOTS];
    if src.read(SAVE_DATA + off::TEAM_SIZES, &mut sizes)
        && src.read(SAVE_DATA + off::TEAM_ROSTERS, &mut rosters)
    {
        for t in 0..TEAMS {
            let count = usize::from(sizes[t]).min(ROSTER_SLOTS);
            #[allow(clippy::cast_possible_truncation)] // t < 6
            let team_id = t as u8;
            for s in 0..count {
                let pid = usize::from(rosters[t * ROSTER_SLOTS + s]);
                if pid < PLAYERS {
                    team_of[pid] = team_id;
                }
            }
        }
    }

    // Saved cumulative goals for the selected competition (`u16[60]`).
    let mut raw_goals = [0u8; PLAYERS * 2];
    if !src.read(SAVE_DATA + goals_off, &mut raw_goals) {
        return None;
    }
    let mut total_goals = [0u16; PLAYERS];
    for p in 0..PLAYERS {
        total_goals[p] = u16::from_le_bytes([raw_goals[p * 2], raw_goals[p * 2 + 1]]);
    }

    // Live in-match goals from `goal_log` (`bltz0000` writes each goal live here; `bltz0201` commits
    // them at full-time; `bltz0200` pre-fills all 100 slots with sentinel `92` before kickoff).
    let mut live_goals = [0u16; PLAYERS];
    let mut live_included = false;
    if include_live {
        let mut log = [GOAL_LOG_SENTINEL; GOAL_LOG_LEN];
        if src.read(SAVE_DATA + off::GOAL_LOG, &mut log) {
            live_included = true;
            for &entry in &log {
                if entry == GOAL_LOG_SENTINEL {
                    continue;
                }
                let pid = usize::from(entry % 100);
                if pid < PLAYERS {
                    live_goals[pid] = live_goals[pid].saturating_add(1);
                    total_goals[pid] = total_goals[pid].saturating_add(1);
                }
            }
        }
    }

    // Collect all players with goals > 0 and sort descending by goals, then ours first, then player id.
    let mut cand = [ScorerRow::default(); PLAYERS];
    let mut cand_n = 0usize;
    for p in 0..PLAYERS {
        let g = total_goals[p];
        if g == 0 {
            continue;
        }
        let team = team_of[p];
        #[allow(clippy::cast_possible_truncation)] // p < 60
        let row = ScorerRow {
            player: p as u8,
            team,
            rank: 0,
            flags: if team == AUROCHS_TEAM { ROW_OURS } else { 0 },
            goals: g,
            match_goals: live_goals[p],
        };
        cand[cand_n] = row;
        cand_n += 1;
    }

    cand[..cand_n].sort_unstable_by(|a, b| {
        b.goals
            .cmp(&a.goals)
            .then_with(|| (b.flags & ROW_OURS).cmp(&(a.flags & ROW_OURS)))
            .then_with(|| a.player.cmp(&b.player))
    });

    let take = cand_n.min(MAX_ROWS);
    let mut cur_rank = 1u8;
    for i in 0..take {
        if i > 0 && cand[i].goals != cand[i - 1].goals {
            #[allow(clippy::cast_possible_truncation)] // i < MAX_ROWS (10)
            {
                cur_rank = (i + 1) as u8;
            }
        }
        let mut row = cand[i];
        row.rank = cur_rank;
        out.rows[i] = row;
    }

    out.competition = competition;
    out.round = round;
    let mut flags = 0u8;
    if in_match {
        flags |= FLAG_IN_MATCH;
    }
    if in_setup {
        flags |= FLAG_IN_SETUP;
    }
    if half_time {
        flags |= FLAG_HALF_TIME;
    }
    if live_included {
        flags |= FLAG_LIVE_GOALS;
    }
    out.flags = flags;
    #[allow(clippy::cast_possible_truncation)] // take <= MAX_ROWS (10)
    {
        out.count = take as u8;
    }
    Some(out)
}

/// Encodes `s` into the fixed 96-byte `"FXBS"` v1 wire record.
#[must_use]
pub fn encode(s: &BlitzScorers) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // 96
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12] = s.competition;
    b[13] = s.round;
    b[14] = s.flags;
    b[15] = s.count;
    for (i, r) in s.rows.iter().enumerate() {
        let at = 16 + i * 8;
        b[at] = r.player;
        b[at + 1] = r.team;
        b[at + 2] = r.rank;
        b[at + 3] = r.flags;
        b[at + 4..at + 6].copy_from_slice(&r.goals.to_le_bytes());
        b[at + 6..at + 8].copy_from_slice(&r.match_goals.to_le_bytes());
    }
    b
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct FakeMem(RefCell<HashMap<u32, u8>>);

    impl FakeMem {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u8(&self, at: u32, v: u8) {
            self.put(at, &[v]);
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
    }

    impl Source for FakeMem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, slot) in out.iter_mut().enumerate() {
                match m.get(&addr.wrapping_add(i as u32)) {
                    Some(b) => *slot = *b,
                    None => return false,
                }
            }
            true
        }
    }

    /// Builds a known `g_SaveData` buffer with populated rosters, zeroed goals, and empty goal log (`92`).
    fn known_save() -> FakeMem {
        let m = FakeMem::default();
        m.put(SAVE_DATA, &vec![0u8; 0x2000]);
        m.u16(SAVE_DATA + off::STORY_PROGRESS, 600); // post-Luca
        // 6 teams, 6 players each: team t holds players t*6..t*6+6 (so team 5 = Aurochs holds 30..36,
        // and let's put Tidus (0) and Wakka (1) on Aurochs slot 0..1 to be realistic)
        let sizes = [6u8; TEAMS];
        m.put(SAVE_DATA + off::TEAM_SIZES, &sizes);
        let mut rosters = [0xffu8; TEAMS * ROSTER_SLOTS];
        // Team 0 (Luca Goers): players 10..16
        for (s, slot) in rosters.iter_mut().take(6).enumerate() {
            *slot = 10 + s as u8;
        }
        // Team 2 (Al Bhed Psyches): players 20..26
        for (s, slot) in rosters[2 * ROSTER_SLOTS..].iter_mut().take(6).enumerate() {
            *slot = 20 + s as u8;
        }
        // Team 5 (Besaid Aurochs): Tidus(0), Wakka(1), Datto(2), Letty(3), Jassu(4), Keepa(5)
        for (s, slot) in rosters[5 * ROSTER_SLOTS..].iter_mut().take(6).enumerate() {
            *slot = s as u8;
        }
        m.put(SAVE_DATA + off::TEAM_ROSTERS, &rosters);
        // Empty in-match goal log: 100 entries of sentinel 92
        m.put(SAVE_DATA + off::GOAL_LOG, &[GOAL_LOG_SENTINEL; GOAL_LOG_LEN]);
        m
    }

    fn match_state(update: u32) -> BlitzState {
        BlitzState { update, flags: FLAG_ACTIVE, ..BlitzState::default() }
    }

    fn setup_state(update: u32, msg0: u8) -> BlitzState {
        let mut s = BlitzState { update, flags: FLAG_SETUP, ..BlitzState::default() };
        s.window_msg[0] = msg0;
        s
    }

    #[test]
    fn league_match_reads_saved_plus_live_goals_ranks_ties_and_marks_ours() {
        let m = known_save();
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 0); // Spira League
        m.u8(SAVE_DATA + off::LEAGUE_ROUND, 4);
        m.u8(SAVE_DATA + off::MATCH_HALF, 0);
        // Saved league goals:
        // player 10 (Luca Goers, team 0): 5 goals
        // player 0  (Tidus, Aurochs, team 5): 3 goals
        // player 20 (Al Bhed, team 2): 4 goals
        // player 50 (Free agent, not on any roster): 2 goals
        // player 1  (Wakka, Aurochs, team 5): 1 goal
        m.u16(SAVE_DATA + off::LEAGUE_GOALS + 10 * 2, 5);
        m.u16(SAVE_DATA + off::LEAGUE_GOALS, 3);
        m.u16(SAVE_DATA + off::LEAGUE_GOALS + 20 * 2, 4);
        m.u16(SAVE_DATA + off::LEAGUE_GOALS + 50 * 2, 2);
        m.u16(SAVE_DATA + off::LEAGUE_GOALS + 2, 1);

        // Live in-match goal log: Tidus (0) scored twice (once +0, once +100 side bit),
        // and Wakka (1) scored once in overtime (after a gap sentinel 92).
        m.u8(SAVE_DATA + off::GOAL_LOG, 0);
        m.u8(SAVE_DATA + off::GOAL_LOG + 1, 100); // 100 % 100 == 0 (Tidus)
        m.u8(SAVE_DATA + off::GOAL_LOG + 3, 1); // after sentinel gap at index 2 (Wakka)

        let sc = read(&m, &match_state(77));
        assert_eq!(sc.update, 77);
        assert_eq!(sc.competition, COMP_LEAGUE);
        assert_eq!(sc.round, 4);
        assert_eq!(sc.flags, FLAG_IN_MATCH | FLAG_LIVE_GOALS);
        assert_eq!(sc.count, 5);

        // Tied at 5 goals: Tidus (ours) sorts before Luca Goers #10, both rank 1!
        assert_eq!(
            sc.rows[0],
            ScorerRow { player: 0, team: AUROCHS_TEAM, rank: 1, flags: ROW_OURS, goals: 5, match_goals: 2 }
        );
        assert_eq!(
            sc.rows[1],
            ScorerRow { player: 10, team: 0, rank: 1, flags: 0, goals: 5, match_goals: 0 }
        );
        // Next rank is 3 (standard competition ranking matching bltz0201: 1, 1, 3, 4, 4)
        assert_eq!(
            sc.rows[2],
            ScorerRow { player: 20, team: 2, rank: 3, flags: 0, goals: 4, match_goals: 0 }
        );
        assert_eq!(
            sc.rows[3],
            ScorerRow { player: 1, team: AUROCHS_TEAM, rank: 4, flags: ROW_OURS, goals: 2, match_goals: 1 }
        );
        assert_eq!(
            sc.rows[4],
            ScorerRow { player: 50, team: FREE_AGENT_TEAM, rank: 4, flags: 0, goals: 2, match_goals: 0 }
        );
    }

    #[test]
    fn tournament_halftime_reads_tourney_table_and_live_first_half_goals() {
        let m = known_save();
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 1); // Yevon Cup (Tournament)
        m.u8(SAVE_DATA + off::TOURNEY_STATE, 22); // Finals (round 3)
        m.u8(SAVE_DATA + off::MATCH_HALF, 1); // Half-time
        // Put different numbers in league vs tournament to prove we read TOURNEY_GOALS!
        m.u16(SAVE_DATA + off::LEAGUE_GOALS + 10 * 2, 99);
        m.u16(SAVE_DATA + off::TOURNEY_GOALS + 20 * 2, 3);
        m.u8(SAVE_DATA + off::GOAL_LOG, 2); // Datto (Aurochs) scored in 1st half

        let sc = read(&m, &setup_state(12, 37)); // Set Mark in bltz0200
        assert_eq!(sc.competition, COMP_TOURNAMENT);
        assert_eq!(sc.round, 3);
        assert_eq!(sc.flags, FLAG_IN_SETUP | FLAG_HALF_TIME | FLAG_LIVE_GOALS);
        assert_eq!(sc.count, 2);
        assert_eq!(sc.rows[0].player, 20);
        assert_eq!(sc.rows[0].goals, 3);
        assert_eq!(sc.rows[1].player, 2);
        assert_eq!(sc.rows[1].goals, 1);
        assert_eq!(sc.rows[1].match_goals, 1);
        assert_eq!(sc.rows[1].flags, ROW_OURS);
    }

    #[test]
    fn exhibition_tutorial_story_and_main_menu_return_none() {
        let m = known_save();
        m.u8(SAVE_DATA + off::LEAGUE_ROUND, 2);
        m.u16(SAVE_DATA + off::LEAGUE_GOALS, 7);

        // Exhibition (mode 2)
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 2);
        assert_eq!(read(&m, &match_state(1)).competition, COMP_NONE);

        // Tutorial flag
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 0);
        let tut = BlitzState { update: 2, flags: FLAG_ACTIVE | FLAG_TUTORIAL, ..BlitzState::default() };
        assert_eq!(read(&m, &tut).competition, COMP_NONE);

        // Luca story match (story_progress <= 582 even though competition_mode == 0)
        m.u16(SAVE_DATA + off::STORY_PROGRESS, 575);
        assert_eq!(read(&m, &match_state(3)).competition, COMP_NONE);

        // Main stadium menu (bltz0200, match_half == 0, window 0 shows msg 0)
        m.u16(SAVE_DATA + off::STORY_PROGRESS, 600);
        m.u8(SAVE_DATA + off::MATCH_HALF, 0);
        assert_eq!(read(&m, &setup_state(4, 0)).competition, COMP_NONE);
        assert_eq!(read(&m, &setup_state(5, 1)).competition, COMP_NONE);

        // Pre-match team setup (bltz0200, match_half == 0, window 0 shows msg 37 Set Mark)
        let pre = read(&m, &setup_state(6, 37));
        assert_eq!(pre.competition, COMP_LEAGUE);
        assert_eq!(pre.flags & FLAG_IN_SETUP, FLAG_IN_SETUP);
        assert_eq!(pre.flags & FLAG_HALF_TIME, 0);
    }

    #[test]
    fn halftime_and_tourney_bye_without_setup_window_return_none() {
        let m = known_save();
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 1); // Yevon Cup (Tournament)
        m.u8(SAVE_DATA + off::TOURNEY_STATE, 20); // Round 1
        m.u8(SAVE_DATA + off::MATCH_HALF, 1); // bltz0200 sets match_half = 1 on a tournament bye before MapChange(212)
        m.u16(SAVE_DATA + off::TOURNEY_GOALS + 20 * 2, 2);

        // No setup window open (all window_msg == 0xff): fade-in/out or tournament bye transition -> COMP_NONE
        assert_eq!(read(&m, &setup_state(7, 0xff)).competition, COMP_NONE);
        // Main menu / bracket / prizes message while match_half == 1 -> COMP_NONE
        assert_eq!(read(&m, &setup_state(8, 6)).competition, COMP_NONE);
        // Actual half-time Assign Positions (msg 16) -> active Tournament half-time
        let ht = read(&m, &setup_state(9, 16));
        assert_eq!(ht.competition, COMP_TOURNAMENT);
        assert_eq!(ht.flags & (FLAG_IN_SETUP | FLAG_HALF_TIME), FLAG_IN_SETUP | FLAG_HALF_TIME);
    }

    #[test]
    fn encodes_96_byte_wire_record() {
        let mut s = BlitzScorers { update: 42, competition: COMP_LEAGUE, round: 5, flags: FLAG_IN_MATCH, count: 1, rows: [ScorerRow::default(); MAX_ROWS] };
        s.rows[0] = ScorerRow { player: 7, team: 5, rank: 1, flags: ROW_OURS, goals: 11, match_goals: 3 };
        let b = encode(&s);
        assert_eq!(b.len(), 96);
        assert_eq!(&b[0..4], b"FXBS");
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), VERSION);
        assert_eq!(u16::from_le_bytes([b[6], b[7]]), 96);
        assert_eq!(u32::from_le_bytes([b[8], b[9], b[10], b[11]]), 42);
        assert_eq!((b[12], b[13], b[14], b[15]), (COMP_LEAGUE, 5, FLAG_IN_MATCH, 1));
        assert_eq!((b[16], b[17], b[18], b[19]), (7, 5, 1, ROW_OURS));
        assert_eq!(u16::from_le_bytes([b[20], b[21]]), 11);
        assert_eq!(u16::from_le_bytes([b[22], b[23]]), 3);
    }

    #[test]
    fn zero_goal_kickoff_and_top_ten_cap_and_corrupt_entries_stay_safe() {
        let m = known_save();
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 0);
        m.u8(SAVE_DATA + off::LEAGUE_ROUND, 1);

        // Kickoff with zero goals: competition is active, count is 0
        let empty = read(&m, &match_state(10));
        assert_eq!(empty.competition, COMP_LEAGUE);
        assert_eq!(empty.count, 0);

        // 15 players with goals -> capped at MAX_ROWS (10), top 10 in descending order
        for p in 0..15u32 {
            m.u16(SAVE_DATA + off::LEAGUE_GOALS + p * 2, (p as u16) + 1);
        }
        // Corrupt goal_log entry >= 60 (e.g., 75, 199) is ignored safely
        m.u8(SAVE_DATA + off::GOAL_LOG, 75);
        m.u8(SAVE_DATA + off::GOAL_LOG + 1, 199);
        let top = read(&m, &match_state(11));
        assert_eq!(top.count as usize, MAX_ROWS);
        assert_eq!(top.rows[0].player, 14);
        assert_eq!(top.rows[0].goals, 15);
        assert_eq!(top.rows[9].player, 5);
        assert_eq!(top.rows[9].goals, 6);
    }

    #[test]
    fn read_competition_works_on_stadium_menu_in_match_and_respects_gates() {
        let m = known_save();
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 0);
        m.u8(SAVE_DATA + off::LEAGUE_ROUND, 4);
        m.u8(SAVE_DATA + off::TOURNEY_STATE, 21);
        m.u16(SAVE_DATA + off::LEAGUE_GOALS, 23); // Tidus
        m.u16(SAVE_DATA + off::LEAGUE_GOALS + 10 * 2, 18); // Bickson
        m.u16(SAVE_DATA + off::TOURNEY_GOALS + 1 * 2, 6); // Wakka
        m.u8(SAVE_DATA + off::GOAL_LOG, 0); // Tidus live goal 1
        m.u8(SAVE_DATA + off::GOAL_LOG + 1, 100); // Tidus live goal 2

        // No game loaded (CURRENT_MAP missing or 0/title): None
        assert!(read_competition(&m, COMP_AUTO, None).is_none());
        m.put(crate::map_jump::CURRENT_MAP, &23u32.to_le_bytes()); // TITLE_MAP
        assert!(read_competition(&m, COMP_AUTO, None).is_none());

        // Loaded on stadium menu (no active match/setup): returns saved league scorers WITHOUT live goal_log
        m.put(crate::map_jump::CURRENT_MAP, &347u32.to_le_bytes());
        let stadium = read_competition(&m, COMP_AUTO, None).expect("league readable on stadium menu");
        assert_eq!(stadium.competition, COMP_LEAGUE);
        assert_eq!(stadium.round, 4);
        assert_eq!(stadium.flags, 0);
        assert_eq!(stadium.rows[0].player, 0);
        assert_eq!(stadium.rows[0].goals, 23);
        assert_eq!(stadium.rows[0].match_goals, 0);

        // In a League match: live goals are included for League, NOT leaked into explicit Tournament read
        let ms = match_state(55);
        let live = read_competition(&m, COMP_AUTO, Some(&ms)).expect("league readable in match");
        assert_eq!(live.rows[0].goals, 25);
        assert_eq!(live.rows[0].match_goals, 2);
        assert_ne!(live.flags & FLAG_LIVE_GOALS, 0);
        assert_ne!(live.flags & FLAG_IN_MATCH, 0);

        let cup = read_competition(&m, COMP_TOURNAMENT, Some(&ms)).expect("tournament explicitly readable");
        assert_eq!(cup.competition, COMP_TOURNAMENT);
        assert_eq!(cup.round, 2);
        assert_eq!(cup.flags, 0, "league match flags and GOAL_LOG must not leak into tournament");
        assert_eq!(cup.rows[0].player, 1);
        assert_eq!(cup.rows[0].goals, 6);

        // During an Exhibition match (mode == 2): flags must be 0 and GOAL_LOG must not be added
        m.u8(SAVE_DATA + off::COMPETITION_MODE, 2);
        let exh = read_competition(&m, COMP_LEAGUE, Some(&ms)).expect("league still readable during exhibition");
        assert_eq!(exh.flags, 0);
        assert_eq!(exh.rows[0].goals, 23);
        assert_eq!(exh.rows[0].match_goals, 0);

        // Out-of-range league_round (e.g. 11 after league finishes) clamps round to 0 when goals remain
        m.u8(SAVE_DATA + off::LEAGUE_ROUND, 11);
        let ended = read_competition(&m, COMP_LEAGUE, None).expect("finished league with goals stays readable");
        assert_eq!(ended.round, 0);

        // Pre-Luca save: None
        m.u16(SAVE_DATA + off::STORY_PROGRESS, STORY_AFTER_LUCA);
        assert!(read_competition(&m, COMP_AUTO, Some(&ms)).is_none());
    }
}
