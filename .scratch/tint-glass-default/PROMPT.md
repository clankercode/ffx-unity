# B346 tint-glass-default (small)

Owner, 2026-12-14 21:4x: "in bossbars, the 'tint glass to boss' option should be default on."

Worktree `/data/projects/ffx-unity-wt/tint-glass-default` (branch `lane/tint-glass-default`).

## Do

1. `unity/FFXUnity/Assets/StreamingAssets/mods/boss-bars/main.lua`: the `track_tint` setting ("Tint glass to boss")
   gets `default = true`, and the fallback in `cfg("track_tint", false)` (about line 54) becomes `true`, so both agree.
2. Check how mod settings are saved (`Runtime/Modding/`, the mod settings store): a player who never touched the row
   must get the new default. If the store writes every default on first run (so existing players have `false`
   saved), say so in the report; don't add a migration unless it's a one-liner the store already supports.
3. Grep for anything else that states the old default (tests, `docs/`, the mod's README, the boss-bars gallery
   manifest under `~/served-html/ffxu/` is NOT yours, leave it) and update tests/docs in this repo to match.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|Modding|HudAnim"`. No player runs needed.

## Report

`.scratch/tint-glass-default/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what changed, the settings-store
finding, test results; an owner-check line ("try in build NNN: …"). Commit it last with `git add -f`, then stop.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in this worktree; never edit the main tree, never push, never run
  `tools/wt.sh land`. Never `pgrep -f`, `pkill -f` or `killall`.
- Long jobs (Unity) run in the background; wait on their exact PID.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
