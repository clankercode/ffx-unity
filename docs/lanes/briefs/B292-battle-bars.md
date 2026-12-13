# B292 battle-bars: HP labels only over real targets (no ???, Magic Urn, Cid or Fire Rifles)

Owner bug reports (in-game report tool, builds 151-159, Remastered, mostly at 2×, Lua mod `encounters` on).
Read-only copies (report.md, screenshot.png, map.png, snapshot.txt, player-log-tail.txt) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-14/reports/<name>/`.

1. `2026-12-13_1739_bika00_a` (Oasis battle): "for some reason, ??? 1/1 is shown as a helath bar in this fight (over
   tidus)".
2. `2026-12-13_1952_hiku15` (airship deck battle): "this battle's health bars are a bit weird, sometimes magic urn
   shows up, and right now "Cid" is showing up (who controls the airship)".
3. `2026-12-13_2100_stbv00` (Evrae Altana): "magic urn is back again with evrae altana. i assume it's not targetable,
   so we should hide it".
4. `2026-12-13_1958_bvyt00_a` (Bevelle, Fire Rifles): "Fire rifles healthbars shouldn't be shown, they're not
   targetable and die with the holder".

## Do

1. **Find why each label is drawn.** The HP labels come from the bundled `encounters` mod
   (`StreamingAssets/mods/encounters/main.lua`, `labels()`) over `ffxu.state.enemies`, and FFXU's own enemy windows
   read the same battler list. A "???" 1/1 actor, a stale "Magic Urn", "Cid" and the Fire Rifles all pass today's
   filter (`revealed`, not dead, on screen). Find which battle slots they are and what the game keeps that says they
   are not real targets: the battler's own flags (untargetable, hidden, not in the battle, a part that dies with its
   holder, a slot left from an earlier battle), `upstream/ffx-rust/docs/formats/battle.md` and the battle scripts.
2. **Fix the class, in one place.** Expose the game's rule to C# and Lua (e.g. `targetable` and `in_battle` on each
   battler; the next mod API version after B290/B291's 12/13: merge `ffxu-dev` first and coordinate with those lanes
   through the lead if both add a version), make `ffxu.state.enemies` (or the mod's filter) skip actors that are not
   real targets, and use the same rule in every FFXU enemy list (enemy HP window, target outlines, Sensor/Scan rows,
   B272's statuses). Stale slots from an earlier battle must never show.
3. **Census.** Over every battle formation you can read, list the slots the new rule hides and the ones it keeps;
   check multi-part bosses (B92 `multipart-battle`) keep their targetable parts.

## Checks

- `tools/native.sh clippy` and `test` if you touch native; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BattleInfo|Modding|Encounters|BattleHud|MultipartBattle"` (and any class you touch).
  Tests for the rule (a non-target slot, a stale slot, a holder-bound part, a real multi-part target), each failing
  without its change.
- Live: a developer-save battle with a non-target actor if one exists (`--battle=F,G,N` warps; the formations from
  the census), both looks, the label hidden; a picture you look at yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-bars tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/battle-bars/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- per report: the cause, the change, the class it covers (every room/fight, not just this one), before/after;
- the tests (each failing without its change), the pictures you looked at, the cost, the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth", "Lua first") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **The owner's reports** are read-only: read `report.md`, `screenshot.png`, `map.png`, `snapshot.txt` and
  `player-log-tail.txt`. Never load or copy their `last-save/`; reproduce on developer saves (`docs/dev-tools.md`) or
  warps. If no developer save reaches the place, say so in the report and test the rule by tests.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-bars`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and clips stay in `.scratch/battle-bars/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
