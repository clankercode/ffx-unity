# B291 capture-helper: a bundled mod that tracks Monster Arena captures

Owner request (2026-12-14): "new plugin: capture helper. activates when an active (first 3) party member has a
capture weapon equipped. shows captured x/10 for fiends that haven't been captured enough yet. in airship, show
species complete x/y counter next to destinations."

Mods (the owner's "plugins") are Lua, `docs/modding.md` (API 1-11). Lua first: build the helper as a bundled mod
(`StreamingAssets/mods/capture-helper/`, off by default like the other bundled mods) and grow the mod API for what
it needs to read.

## Do

1. **Reads (Mod API 13).** Expose, read-only:
   - each party member's equipped weapon and whether it has the Capture ability (the first three are the active
     ones; read the battle party order in battle and the field party order outside it);
   - the arena's capture count for a fiend (0-10) and the list of fiends that count toward each area, as the game
     keeps them. Lane B289 arena-ui is adding a native capture-count reader at the same time: share one reader (if
     B289 hasn't landed, write it so B289 can take it over, and say so in the report);
   - in battle, which arena fiend each enemy is.
   Native readers with tests; no writes.
2. **In battle:** while one of the first three members has a capture weapon, each enemy still under 10 captures
   shows "Captured x/10" (near its name or over its head, in FFXU's style, both looks). Fiends at 10 and enemies
   that aren't arena fiends show nothing.
3. **On the airship:** next to each destination in the airship's destination list, the area's species complete
   counter "x/y" (fiends of that area captured at least once? or at 10? Check what the arena keeper's Area
   Conquest uses and use the same rule; say which in the report). If the destination list is a game screen FFXU
   doesn't draw yet, find out and report it; add the counter to whatever draws the list, through the mod API if it
   fits (a hook for "extra text beside a list row"), else in C# with a clear note.
4. Document API 13 in `docs/modding.md` like the other versions, with an example.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Mod|Capture|Arena|<your tests>"`. Each test fails without its change; run one
  mutation yourself.
- Live (developer saves; ask the lead if none has a capture weapon or the airship): a battle with and without a
  capture weapon on the first three, and the airship destination list. Pictures in both looks, looked at yourself.
- The mod costs nothing measurable when no capture weapon is equipped; report its cost in battle.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-helper tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/capture-helper/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the reads, the rule used for x/y,
each change and test, the mutation, pictures, cost, sweep, an owner-check text. Commit it with `git add -f` last,
and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Lane B290 mod-actions adds Mod API 12 at the same time: this lane is API 13. When you merge `ffxu-dev`, keep both.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-helper`; developer
  saves only (never `~/.config/unity3d/` or `.scratch/owner-*`); never touch windows on this machine's desktop;
  player built from your head (`xleft.sh sync`); clean both boxes after (`--host x-left clean --all`, then
  `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; never end your
  turn to wait.
- Nothing derived from the game in git. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
