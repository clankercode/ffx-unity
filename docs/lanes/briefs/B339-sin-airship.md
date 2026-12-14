# B339 sin-airship: the airship's avatar for Cid's fights, and Sin's missing right fin

Owner bug reports 2026-12-14 (build 177, Remastered, the airship deck battles):
- 19:07 `ssbt00`: "The icon for cid in the sidebar for these is like weird and doesn't look like much. it should be
  for the airship instead. this includes all fights ont he airship with cid, like evrae too."
- 19:12 `ssbt01`: "sin's right fin is not visible, looks like a model / backface issue?"
- 19:13 `ssbt01`: "ahh, with sin's right fin, i think the model is meant to be like scaled by -1 in one of the axes,
  cause when we go closer we go near the actual thing we're targeting, but also it's inverted still so we're inside
  sin kinda"
- The reports, without their saves, are in the main tree at `.scratch/owner-2026-12-14-g/reports/
  2026-12-14_1907_ssbt00/`, `_1912_ssbt01/` and `_1913_ssbt01/` (`report.md`, `snapshot.txt`,
  `player-log-tail.txt`). Read the text files only. Their cameras and battlers are listed there.

## The owner's saves (permission given 2026-12-14)

The owner said: "you can use my save 530 (and before/after) as saves that are at the right point". Read-only copies
are in the main tree at `/data/projects/ffx-unity/.scratch/owner-2026-12-14-g/saves/ffx_528` to `ffx_531` (530 is
just before the Sin fights). Use them only for this lane:
- copy the one you need into your run folder and pass that copy with `--loadpack=PATH`; never edit the originals;
- never commit a save, and never copy one anywhere else;
- delete every copy on both boxes when you are done (`--host x-left clean --all`, then `--host x-boss`).
Developer saves and `--battle=...` warps are fine too, and are better for anything you can reach with them.

## What we know

- The bar's avatars are drawn at run time from each battler's own model (`Runtime/UI/Battle/BattlePortraits.cs`,
  framing in `PortraitFraming.cs`, tests in `PortraitSelfTest.cs`). In Cid's airship fights (Evrae, the Sin fights,
  the Sin fin and head fights) the airship's turn has a battler with no real body in the scene, so its avatar shows
  next to nothing.
- Lane B174 `backfaces` (landed a65c684c, BACKLOG) made character materials follow the game's pass cull; Sin has
  `DOUBLE_SIDED` materials. A part drawn with a mirroring transform (negative determinant) flips its winding, so a
  culled material shows its inside or nothing. `StateView3D.cs` has a mirror conversion (`Mirror * M * Mirror`,
  around line 1748) and `PoseBlend.NeedsSnapDet` reads the determinant.
- The owner's second report says the target camera goes to where the fin really is, but the drawn fin is inside out
  (we see the inside of Sin). So the right fin is most likely the left fin's mesh under a mirroring bone or object
  scale, and either the winding or the scale sign is lost somewhere (import, pose, skinning or the cull).

## Do

1. **Cid's avatar is the airship.** Reproduce the avatar in Evrae and the Sin fights. Find a rule from the game's
   data, not a list of battles: for example the battler the game shows as the airship (its command set, its model
   id, a battler with no model in the scene), and draw the airship there: its own model if the battle has one, or the
   field airship model drawn into the slot. Framing must suit it (the whole ship, side on, like the other avatars).
   Every other battler is unchanged.
2. **Sin's right fin.** Reproduce it in `ssbt01` from the owner's views. Find where the mirror is lost: the import
   (`native/ffx-import`), the bone or object scale, skinning, or the cull with a negative determinant. Fix it as a
   class: every mirrored part of every model draws with the right winding in both looks (Unity flips the cull for a
   negative-scale transform but not for a mirror baked into skinning; account for each path).
3. **Census:** every model and part with a mirroring transform (negative determinant at rest pose, or mirrored by its
   bones), before and after, in `.scratch/sin-airship/`, never in git. Check a few others by eye besides Sin.
4. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- EditMode: the airship avatar rule (picks the airship's battler, refuses ordinary battlers), and the mirrored-part
  winding rule; each fails before its fix.
- Live on x-left: the Sin fight from the owner's views (fin visible from outside, the target camera outside Sin),
  Evrae's avatar and one Sin fight's avatar, both looks; pictures in `.scratch/` (never in git).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Portrait|BattleInfo|CtbBar|Backface|Winding|Mirror|Pose"`.
- Native checks if you touch native code (`tools/native.sh clippy`, `test linux`, `build linux`, `install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-airship tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/sin-airship/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the airship rule and its evidence, the fin's cause, the fix, the census, tests (fail before, pass after), live
  pictures and sweep, and confirmation that the owner-save copies are deleted on both boxes;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/sin-airship`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-airship`.
  - Developer saves, or the owner's saves named above as described there; never other `.scratch/owner-*` saves, an
    owner report's `last-save/` or `quick-save/`, or anything in `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
