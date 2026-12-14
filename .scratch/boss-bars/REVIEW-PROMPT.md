# Review and fix B320 boss-bars (agy Gemini 4 Neon)

You own the independent review of lane B320 `boss-bars`: the worktree `/data/projects/ffx-unity-wt/boss-bars` (branch
`lane/boss-bars`). The implementer reported `ready 08d5f62cc`; its report is `.scratch/boss-bars/REPORT.md`; the brief
is `docs/lanes/briefs/B320-boss-bars.md`. The diff is `git diff ffxu-dev...08d5f62cc` (60 files, +8821/-18): a bundled
Lua mod `StreamingAssets/mods/boss-bars/` ported from `/data/projects/ffx-bossbars` (read-only; Unlicense OR CC0-1.0),
a new Mod API 14 (`ffxu.draw`, `ffxu.ui.settings`, `ffxu.ui.claim`, `battle_scene`, battler `extra_flags`), host
animation and drawing (`ModHudAnim`, `ModHudModel`, `ModHudView`, `HudGlassBackdrop`), a native battle ABI change
(`abi/battle.rs`, `ffx_unity_battle.h`, `FfxGame.Battle.cs`) and four bundled SIL OFL 1.1 fonts.

The owner asked for the boss bars as a Lua mod, with HP visibility as a setting: show all, or only with Sensor/Scan.

## Do

1. **Look at it.** Read the lane's pictures and clips in `.scratch/boss-bars/` (contact sheets, `stills/`, the mp4s),
   then make your own on x-left from the head you review, both looks, 16:9 and 4:3: a single boss (Geneaux), a
   multi-form boss, a multi-boss fight, a fiend fight, `Only with Sensor/Scan` on and off, ×1 and ×4. Is it polished
   and readable, clear of the battle menus, CTB bar, subtitles and the party panel? Fix anything that looks off.
2. **Safety of API 14.** Mods are untrusted: check budgets, caps, read-only tables and that `ffxu.draw` handles and
   `ffxu.ui.claim` can't be abused (unbounded groups/floats, a mod hiding another mod's or FFXU's own UI it shouldn't,
   claims surviving a mod reload or disable). API 1-13 behaviour must be unchanged (`ModdingTests`).
3. **The native change.** ABI size/version handling both ways (old plug-in, new C#; new plug-in, old reader), a native
   test and a C# test for the new fields; the overkill flag agrees with B319's Sensor reading if both read it.
4. **Licences.** The fonts' OFL texts, `THIRD-PARTY-NOTICES.md`, and that nothing GPL/LGPL or game-derived entered git.
5. **Cost.** The report says +0.29 ms main, +0.19 ms GPU and up to ~100 KB on 30 Hz ticks from battler proxy reads.
   Cut the per-tick garbage if it is cheap to do (the report's own follow-up); no per-frame strings.
6. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Mod|Lua|BattleHud|Sensor|Encounter|BossBar"`.
- Live (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`): `--selftest-boss-bars` PASS in both
  looks; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/boss-bars-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/boss-bars/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, what the pictures show, safety, licences, cost, checks, follow-ups, and the
  owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/boss-bars-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust, `/data/projects/ffx-bossbars`
  and Steam are read-only.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Never push, never run `tools/wt.sh land`, never edit the main tree. If `ffxu-dev` moves, merge it (keep both
  sides).
- Processes:
  - Never `pgrep -f`, `pkill -f` or `killall`, not even read-only. Stop only PIDs you started and recorded
    (`$!`); wait on exact PIDs.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A release build (`tools/release.sh`) may hold the build lock for a while: queue behind it, never break it.
