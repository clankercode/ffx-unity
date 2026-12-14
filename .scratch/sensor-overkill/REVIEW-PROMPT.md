# Review and fix B319 sensor-overkill (agy Gemini 4 Neon)

You own the independent review of lane B319 `sensor-overkill`: the worktree
`/data/projects/ffx-unity-wt/sensor-overkill` (branch `lane/sensor-overkill`). The implementer (glm-5.4, which may
not read images) reported `ready 162710673` (report commit c53f94ce2); its report is
`.scratch/sensor-overkill/REPORT.md`; the brief is `docs/lanes/briefs/B319-sensor-overkill.md`. The diff is
`git diff ffxu-dev...162710673` (12 files, +913/-17): `native/ffx-unity-core/src/sensor.rs` reads the target's
overkill threshold (actor +0x5a4) and the `NO_OVERKILL` flag, packed at the end of the Sensor header (52 → 61 bytes);
`SensorModel`/`SensorView` show `Overkill N` as the Sensor panel's first row and Scan's popup shows `OVERKILL` beside
STR/MAG.

The owner asked: "the sensor info that comes up above command input menu in battle (says weaknesses, brief status
line info, etc), that should show overkill damage requirement too."

## Do

1. **Look at it.** The implementer could not see its own pictures: `.scratch/sensor-overkill/sensor-overkill-box-*.png`,
   `sensor-off-box-*.png`, `scan-popup-overkill-*.png`, `sensor-scanned-aim-overkill-*.png`. Then make your own on
   x-left from the head you review, both looks: the aiming box with and without Sensor, while the aim moves between
   two monsters (no width change or jump), a boss, a fight with `NO_OVERKILL` (no line), and Scan's popup. Is the line
   readable, aligned with the other rows, styled like them, and is the box's height change when Sensor info appears
   acceptable (388×62 → 388×85)? Fix anything that looks off.
2. **The rule.** The report says the counter +0xf60 is reset per action by `MsCalcCommand` (0x007892e0), so it shows
   the threshold. Check that against `upstream/ffx-rust` (read-only): is the threshold what a single killing blow must
   exceed? Is the comparison `<=` or `<`, so should the line say the threshold or threshold+1? Make the wording match.
3. **Packing and visibility.** The C# reader refuses a short buffer; old/new size handling; the same visibility as HP
   (party Sensor + not hidden, or Scanned); multi-target and party aims show nothing. A native and a C# test each.
4. **No per-frame strings.** Text built only when the number changes (`AllocCounter`).
5. Fix what you find, each as its own commit with a test where one fits.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Sensor|BattleMenu|BattleHud"`.
- Live (fresh `tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`): the Sensor self-test PASS in both
  looks and for Scan; `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sensor-overkill-review tools/xleft.sh --host x-left
  sweep 7 15 27` stays exact.

## Finish

Write `.scratch/sensor-overkill/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the rule answer, what the pictures show, checks, follow-ups, and the
  owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures, clips or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sensor-overkill-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder, `upstream/`, ffx-rust and Steam are read-only.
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
