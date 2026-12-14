# B338 bossbar-kill-overkill: the killing blow's damage shows, and the full overkill animation

Owner (2026-12-14): "new bossbar issue: when it kills a boss, it should still show the damage. also we want to port the
sweet overkill animation too when we overkill (for both fiends and bosses)".

## What we know

- The boss-bars Lua mod (lane B320, landed f2f3749f0; notes in `/data/projects/ffx-unity/.scratch/landed/boss-bars/`,
  text files only) lives in `unity/FFXUnity/Assets/StreamingAssets/mods/boss-bars/` (`main.lua`, `lib/model.lua`).
  `model.lua` emits `kill` / `overkill` events with the shown damage (bosses ~line 272, fiends ~line 560 and the
  vanished-fiend path ~line 585); `main.lua` `dispatch_floats` sends them to `ffxu.draw.float` with `kind` and
  `overkill_style`, and the blade shatters on a kill.
- The host side is `Runtime/Modding/ModHost.Api14.cs` (`ffxu.draw.float`) and `Runtime/Modding/ModHudAnim.cs`
  (`HudOverkillStyle`: four looks, D Crimson Radiance default, and the float state machine).
- The reference is the owner's own PC mod at `/data/projects/ffx-bossbars` (read-only): `Shared/HpOverkill.Pure.cs`
  (374 lines: the look as pure functions of ms since the kill, the OVERKILL word as its own actor, its rise, letter
  spacing, the burn-away in its last 840 ms on the boss title's burn, embers, rays, ring, shake, the number held
  twice as long) and `Shared/Game/BarRenderer.HpBars.cs` (how it draws), `HpFloat.Pure.cs`, `CHANGELOG.md`,
  `README.md` ("an overkill finishes in its own style"). The owner tuned it over three rounds (fix1-fix3 in the file's
  header): port that final look, not an earlier one.

## Do

1. **Kill damage.** Reproduce: kill a boss (and a fiend, and a boss with a co-boss/helper, and a multi-part boss) and
   check the killing blow's number. Find why it doesn't show for bosses (the float dropped when the bar or its group
   is removed or hidden on the kill, a visibility check that reads the dead state, the event missed, or the
   `ending` path). Fix the class: the killing blow's damage always shows, for every role, and plays out in full even
   while the bar shatters or the battle ends (the float outlives its bar).
2. **Overkill.** Compare FFXU's overkill float with the reference frame by frame (same kill time, both at 1080p) and
   port what is missing or different from the reference's final look, for bosses and fiends (fiends at their smaller
   scale), so all four styles match the reference. Keep it in the host (`ModHudAnim`) with the mod choosing the
   style, as now; extend the Lua API only if needed (and document it).
3. Timing is pure (ms since the kill), so 30/60/120 fps and every game speed draw the same picture. No per-frame
   allocations (`AllocCounter`); cost flat.

## Tests

- EditMode: a kill float survives its bar being removed (fails before, passes after); the overkill sample at fixed
  times matches the reference's values (word position, scale, spacing, burn alpha) within a small tolerance.
- Live on x-left: a boss kill and a boss overkill, a fiend kill and a fiend overkill (developer saves, `--battle=...`;
  grant-ap/overkill helpers as needed), clips at 60 fps in both looks, kept in `.scratch/` (never in git).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|Modding|HudAnim|BattleInfo|Lua"`.
- Native checks only if you touch native code.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bossbar-kill-overkill tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

Write `.scratch/bossbar-kill-overkill/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the cause of the missing kill number, the fix, what the overkill port changed (before/after per style), tests,
  clip paths, sweep, follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/bossbar-kill-overkill`. Never edit the main tree or
  `/data/projects/ffx-bossbars`, never push, never run `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bossbar-kill-overkill`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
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
