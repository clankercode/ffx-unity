# Review and fix B318 speed-16x (agy Gemini 4 Neon)

You own the independent review of lane B318 `speed-16x`: the worktree `/data/projects/ffx-unity-wt/speed-16x`
(branch `lane/speed-16x`). The implementer (glm-5.4, which may not read images) reported `ready 522331d8b` (report
commit dae4c269e); its report is `.scratch/speed-16x/REPORT.md`; the brief is `docs/lanes/briefs/B318-speed-16x.md`.
The diff is `git diff ffxu-dev...522331d8b` (28 files, +890/-42):
- `UserSettings.Speeds` = 0.25…16 (×3, ×12, ×16 added; a saved speed loads to the nearest entry);
- a carried host patch `ffx-host-clock-speed-16.patch` and `stretch.rs` rates up to 16;
- a reusable `PcMenuChoiceRow` (speed buttons, current one highlighted, click/Left/Right/wheel/confirm).

## Do

1. **Look at it.** The implementer could not see its pictures (`.scratch/xleft/` in the worktree). Look at them,
   then make your own on x-left from the head you review: the speed row in the Esc/PC menu in both looks, at 16:9
   and 4:3, with a large Interface scale. Are the ten buttons readable, aligned and styled like the page's other
   rows, with no clipping? Fix anything that looks off.
2. **The patch.** Read `ffx-host-clock-speed-16.patch` against the upstream it patches (read-only). Is it minimal?
   Does anything else in the host assume a speed of 8 or less (tables, clamps, audio, the movie path, the cutscene
   skip at ×8)? Check that an old settings file with ×8 or an odd value loads right.
3. **Every reader of the speed list.** Hotkeys that step the speed, the HUD speed label, mods (`ffxu.state`),
   minigames held at ×1 and the always-1x paths: do they all use the one list and behave at ×3/×12/×16?
4. **Sound.** Voice and effects stretched up to ×16 (`stretch.rs`): no crash or buffer overrun at the new rates; a
   native test for ×16.
5. **Live.** `--selftest-speed` and `--selftest-ux` PASS. Run one battle and one cutscene at ×12 and ×16 on x-left
   with no exception lines.
6. Fix what you find, each fix as its own commit, with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "PcSettings|Options|Speed|CutsceneSkip|Modding|UssStyleSheet"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-16x-review tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Finish

Write `.scratch/speed-16x/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, what the pictures show, the checks, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-16x-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only;
  upstream changes stay as the carried `.patch` file.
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
