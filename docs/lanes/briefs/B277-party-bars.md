# B277 party-bars: HP, MP and S.Lv bars in the Triangle menu's party table

Owner idea `2026-12-13_1716_maca04` (build 151, Remastered, Triangle menu). Read-only copy (report.md,
screenshot.png, snapshot.txt) in `/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/2026-12-13_1716_maca04/`
(leave its `last-save` alone; developer saves only):

> idea: for the party table in triangle menu: HP and MP could have like bars behind them or integrated with those
> parts somehow to indicate if they're full or not. it'd make checking at a glance easier. could also add a similar
> bar to S.Lv to show progress to next s.lv.

The party table is drawn by `unity/FFXUnity/Assets/FFXU/Runtime/UI/FieldMenuView.cs` (the Triangle menu's main
page, ours, not Iggy). HP colours (orange under 50%, red-orange at 25% or less, KO wins) come from lane B94
`hp-orange`; the battle HUD (`UI/BattleHudView.cs`) already draws HP/MP bars to match in style.

## Do

1. **HP and MP bars** behind or under each party member's HP and MP values, filled current/max, in every row of the
   table (active and reserve members). Thin, readable, not covering the digits; the HP bar uses B94's colour rule,
   MP its own calm colour. Full bars must read as full at a glance; zero (KO, 0 MP) reads as empty.
2. **S.Lv progress bar:** progress to the next Sphere Level from the character's AP (the game keeps AP and the
   AP-to-next value; find them in the native snapshot or `upstream/ffx-rust/docs/` and expose them if missing, with
   a native test). Clamp at max S.Lv.
3. Both looks (Remastered and Classic) and every aspect the menu supports (16:9, 21:9, 4:3), at UI scale 100% and
   the largest. Bars update live when an item or ability changes HP/MP or AP while the menu is open.
4. If the table is also drawn somewhere else with the same values (party picker, formation), use the same bar
   drawing there only if it fits without crowding; otherwise note it as a follow-up.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FieldMenu|PartyPicker|Formation|HpColour|BattleHud"` (and any
  class you touch). Tests for the fill rule (0, partial, full, over-max clamp, KO) and the S.Lv progress maths, each
  failing without its change. If you touched native: `tools/native.sh clippy` and `tools/native.sh test`.
- Pictures (both looks, 16:9 and 21:9) of the Triangle menu on developer saves with a hurt party and a full one; look
  at them yourself. Cost: the menu open adds no per-frame allocation and ≤0.05 ms main-thread work.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-bars tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/party-bars/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the change, where the AP values come from, the pictures, the tests (each failing without its change), the cost,
  the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first" where
  it fits) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-bars`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git (no game art or text); pictures stay in
  `.scratch/party-bars/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
