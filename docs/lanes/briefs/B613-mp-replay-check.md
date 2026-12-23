# B613 mp-replay-check: does FFXU play a desktop battle turn for turn?

Owner request, 2026-12-23: two-stage FFX multiplayer. Test and report only; nothing here ships. Size S to M. Stack on
`lane/mp-battle-drive` (B606). Common rules: `.scratch/mp-plan/COMMON.md` in the main tree.

Why: nobody has shown that ffx-rust and the original game stay equal through a battle. Until this check passes, FFXU meets
desktop players only in Wander rooms. A clear "no, they split here, because of this" is as useful as a yes.

## What is known

- Recordings, READ ONLY, all from the desktop game. **Every one holds a save block: never copy one into the repository, a
  commit, a report or a log line.** Pass the path in an environment variable; without it the test says "skipped" and why.
  - Best: `/data/ff33-wt/notes/mp-mixed/joint12/evidence/run.I1WdLhdB/frames-24.jsonl`, rules 0x83 (both parity rules, hash
    without the cue count), battle 00010002, 9 turns, all 9 hashes equal between a desktop host and a browser guest. The
    same file has 3 duels with rules 0xA3: leave those out.
  - Rules 3: under `/data/ff33-wt/notes/mp-mixed/coop13/` and the older `coop*/`. The run folder the plan names is not there,
    so look, and read the rules byte from each BattleStart.
  - No rules byte: `/data/ff33-wt/notes/mp-hosthand/HL/evidence/L0b.RSsTRv/` (1 Start, 28 commands, 78 hashes). A late split
    there may be the missing rules and not the engine.
- Lines are `t/conn/dir/ty/len/hex`. The frame and message layouts are in the relay's `docs/protocol.md` (MIT,
  `/data/ff33-wt/mps-main`) and the desktop mod's `docs/design.md` (`/data/ff33-wt/mp-main`, no licence: read the document,
  never copy source).
- B606's drive takes a Start and commands by (turn, actor); `native/ffx-unity-core/tests/battle_sync_drive.rs` shows how.
- 0x83 needs ParityV2, which is lane B612. Until it is merged in, monsters that choose at random will split the battle:
  expected, not a finding.

## Do, one commit each

1. Read a recording: Starts, commands and per-turn hashes in order, with a count of each and of what was not understood.
2. Apply its Start and compare turn 1.
3. Replay all commands on the virtual clock and compare every turn: a table of turn, actor, expected, got.
4. At the first split, name the hashed field that differs. The desktop sends only the hash, so work from FFXU's own state:
   what was drawn, by whom, and what a one-step change would give. Say what is proven and what is a guess.
5. After B612 is merged in: the 0x83 battle again. This is the result the plan waits for.

## Deliver

`native/ffx-unity-core/tests/desktop_replay.rs` and REPORT.md with the table for each recording and one plain verdict: equal
for all turns, equal up to turn N, or not comparable and why. If the engine is at fault, name the function and its address;
do not patch `upstream/` or work around it here.

## Checks

`tools/native.sh test` with and without the variable set, clippy, the privacy check, and `git status` showing no recording.
