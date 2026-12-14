# Review and fix B334 spectral-keeper (agy Gemini 4 Neon, high)

You own the independent review of lane B334 `spectral-keeper`: the worktree
`/data/projects/ffx-unity-wt/spectral-keeper` (branch `lane/spectral-keeper`). The implementer reported
`ready af8d296c9`; its report is `.scratch/spectral-keeper/REPORT.md`; the brief is
`docs/lanes/briefs/B334-spectral-keeper.md`. The diff is `git diff ffxu-dev...af8d296c9` (9 files, +317/-48):
native `battle.rs` `not_a_target` now also hides monster slots with `STAT_EVENT_CHR` (`+0xddd != 0`), and
`RagdollDirector` gets pure `HitPushSpeed` / `HitPushDirection` for KO pushes.

## Do

1. **The event-prop rule.** Check `+0xddd` against the game's own readers (the lane cites `MsGetCursorTarget`,
   `TOBtlMakeTargetChrStatusBit`, `TOBtlMakeTargetCommandBit`): is it really "not an ordinary target", and does the
   hide bit `0x80` reach every consumer (boss bars, HP plates, CTB bar, Sensor/Scan, targeting HUD, encounters mod,
   ragdolls, portraits) consistently? Check the census claim (4 monster ids: Spectral Keeper's circles, Oblitzerator's
   crane, Evrae Altana's gate locks) and that no real enemy or multi-part boss part is hidden. Trigger Command
   targets (Move onto a circle, Use crane, Open lock) must still work.
2. **The KO push.** `HitPushSpeed` / `HitPushDirection`: sane for tiny and huge damage, max HP 0 or 1, misses,
   multi-hit, splash, the attacker at the victim's spot (zero vector), NaN-free; 0 B per frame; pure and
   frame-rate independent.
3. **Tests** fail before their fixes (check one by reverting it), and the ABI change in `ffx_unity_battle.h` matches
   the C# side.
4. Fix what you find, each fix as its own commit with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `build linux`, `install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleInfo|BossBar|Modding|Sensor|Encounter|Ragdoll|BattleHud"`.
- Live (developer warps, log lines are enough): `--battle=71,0,0` (Spectral Keeper), `--battle=15,0,0`
  (Oblitzerator) and `--battle=55,1,0` (Evrae Altana): hidden counts, one Trigger Command used in each.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper-review tools/xleft.sh --host x-left sweep 7 15 27` exact.
- A progress build may hold the build lock: queue behind it.

## Finish

Write `.scratch/spectral-keeper/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, checks, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait. If a turn
  ends on a server error, carry on from your notes.
- **Players:** only through `tools/xleft.sh` with `--host x-left` (or `--host x-boss`) and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper-review`; developer saves only; never `.scratch/owner-*`
  saves or `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
