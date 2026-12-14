# B331 light-flicker-1x: every flickering light plays at 1×, not only the Besaid temple's

Owner bug report 2026-12-14 10:51 (build 168, `mtgz07` Gagazet · Submerged Passage, field, Remastered, ×4): "the
light flickering here should be run at 1x like flame flicker otherwise too fast at 4x."
- The report, without its save, is in the main tree at `.scratch/owner-2026-12-14-c/reports/2026-12-14_1051_mtgz07/`
  (`report.md`, `snapshot.txt`, `player-log-tail.txt`, `screenshot.png`). Read the text files; you may look at the
  screenshot. Never load or copy its `quick-save/`.

## What we know

- `Runtime/AlwaysAtOne.cs` (lane B43, `docs/lanes/briefs/B43-always-1x.md`) is a hand list of classic effects that
  play on the wall clock: only the Besaid temple's five lamp effects (`bsyt03-fp0..4`) and the Besaid falls. The
  setting is Settings › Game, "Flickering lights at normal speed" (`UserSettings.AlwaysAtOne`, `--always-1x`).
- The effect clock above ×1 and the ids (`EffectOwners.IdAt`: `<level>-fp<n>`, `magic-<id>`) come from B43.
- The Remastered fire (B59/B131/B136, `Runtime/Look/Fire/`) already keeps flames at 1×; "like flame flicker" means
  this light should behave the same.
- What flickers in `mtgz07` is not known yet: a field program (effect), a room texture/UV animation (B19
  room-animations, B59 sped-up texture animations), a light/colour animation in the map, or a Remastered light.

## Do

1. **Find what flickers in mtgz07** and how it is driven (which clock, which id). Use a developer save or
   `--warp`/room-warp to map 310; say which.
2. **Fix the class, not the instance.** A hand list grows one owner report at a time. Find a rule that picks out
   flickering lights in every room (for example: field-program effects that only change a light's or a glow's colour
   or brightness and loop; room colour/texture animations that are light flicker), and apply 1× to all of them while
   the setting is on. Keep the hand list for what the rule can't see (the falls). Things a script or the field code
   sets stay at game speed (AlwaysAtOne's rule).
3. **Census** over every room our tooling can reach: list each room with something the rule puts at 1× and what it
   is, and spot-check at least 5 rooms (Besaid temple, mtgz07, one Macalania or Bevelle room, one cave, one town) at
   ×4 that the flicker now matches ×1 and nothing else (walking NPCs, water, story effects) slowed down.
4. Both looks. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- EditMode tests for the rule (fails before, passes after): an effect/animation that is light flicker is picked; a
  moving effect, a story effect and a water effect are not; the setting off puts everything back at game speed.
- Live on x-left: mtgz07 at ×1 and ×4, logging the flicker's period in real time (×4 within 10% of ×1), plus one other
  census room.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AlwaysAtOne|RoomAnim|Effect|TextureAnim|Fire"`.
- Native checks if you touch native code (`tools/native.sh clippy`, `test linux`, `build linux`, `install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/light-flicker-1x tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/light-flicker-1x/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- what flickers in mtgz07, the rule, the census table, the spot checks;
- tests (fail before, pass after), live log lines, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/light-flicker-1x`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/light-flicker-1x`.
  - Developer saves only; never the owner's saves or `last-save/`, never `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. `upstream/`, ffx-rust, Steam and the game folder are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
