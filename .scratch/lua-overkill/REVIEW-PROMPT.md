# Review and fix B328 lua-overkill (agy Gemini 4 Neon)

You own the independent review of lane B328 `lua-overkill`: the worktree `/data/projects/ffx-unity-wt/lua-overkill`
(branch `lane/lua-overkill`). The implementer reported `ready 2d7c53783`; its report is
`.scratch/lua-overkill/REPORT.md`; the brief is `docs/lanes/briefs/B328-lua-overkill.md`. The diff is
`git diff ffxu-dev...2d7c53783` (15 files, +691/-21): Lua mod API 15 with `ffxu.state.sensor` / `no_overkill`,
per-battler `scanned`, `overkill_threshold` / `overkill_left`, and `raw_*` twins that ignore the Sensor gate. Native
`battle.rs` grew the FXBV battler record from 80 to 88 bytes.

The owner's rule: "lua mods should be able to access it all the time, but should also be able to know if sensor is
active (and it's okay to have helpers that only return when sensor is active)".

## Do

1. **ABI.** The battler record grew 80 → 88 bytes. Find every reader of that record (C#, tests, the header,
   `ffx_unity_battle.h`, any stride constant) and check they all agree. A stale stride reads garbage for every
   battler after the first. Check the new offsets (`+0x5a4` threshold, `+0xf60` overkill left) against the game's
   battle struct notes in the repo, and the clamp to `>= 0`.
2. **Behaviour change.** `revealed` now respects `SensorHidden` until scanned. Check the shipped B320 boss-bars mod
   (`ffxu-mods/` or wherever it lives) and every other in-repo mod and FFXU view that reads `revealed`: does any of
   them now hide something it showed before, in a way the owner did not ask for? Old mods (`api < 15`) must see
   exactly what they saw before.
3. **Gating.** Gated values are `nil` when hidden, `raw_*` always set, and a mod on `api < 15` gets no new fields.
   `scanned` resets per slot on reinforcement. Outside battle `sensor`/`no_overkill` are `false`.
4. **Cost.** Values update only when changed; check there are no new per-frame allocations (`AllocCounter`) and no
   per-frame string building in the mod host.
5. Fix what you find, each fix as its own commit with a test where one fits.

## Checks

- Native: `tools/native.sh clippy`, `test linux`, `build linux`, `install-unity linux`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Modding|Sensor|BattleInfo|ModHost|BossBar|BattleHud"`.
- Live (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`): the lane's API 15 probe mod on a
  Sensor devsave and a no-Sensor devsave, plus the boss-bars mod in one boss fight (log lines are enough).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-overkill-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/lua-overkill/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then the findings, fixes with commits, checks, follow-ups and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/lua-overkill-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
