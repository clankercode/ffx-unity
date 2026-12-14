# B314 results-smooth: the battle results screen moves smoothly, nothing pops

## Why

Owner request (2026-12-14): the battle results screen looks stuttery. Party members pop into the list as they are
counted into the results, and the panel jumps when its size changes. It should look polished and smooth, with every
size change animated.

The screen is `Runtime/UI/BattleEndView.cs` (lane B50 glass backdrop, B107 3D spoils tray, B182 won-gear card). Today
each `MemberRow` is shown or hidden outright (`Ui.Show(_rows[i].Root, false)` around line 385), with a short
per-row fade (`RowIn`, `RowStagger`), so the AP section, the panel and everything below it jump in height whenever
the number of members changes. The gil and items pages, the gear exchange and the spoils tray can change size too.

## Do

1. **Find every pop.** Run the results screen live (a battle that wins: e.g. `--devsave=7 --battle-win`, a battle
   where a member joins or leaves the counted party, one with many items and gear won, one with the gear exchange).
   Record a 60 fps clip (`docs/dev-tools.md`) and step it frame by frame. List each jump: which element, which frame,
   how many pixels, and why.
2. **Make each change smooth.**
   - A member row that joins grows its height from 0 and fades in; one that leaves shrinks and fades out. Rows below
     slide, they don't jump.
   - The panel (and every section whose size depends on content: AP, gil, items, gear won, the spoils tray, the
     exchange) animates its size to the new size, with one easing curve used throughout.
   - Page changes (AP → gil/items → exchange) cross-fade or slide, without a frame where the panel is the wrong size.
   - Numbers that count up keep their width (tabular figures or a fixed width), so text doesn't shuffle.
   - Use real time, not game time, so ×2/×4 speed doesn't make it twitchy; a frame-rate drop must not make it jump.
   - Keep the game's timing: input, the game's cursor and when the screen closes don't change. Classic and
     Remastered both keep working (Classic has no glass).
   - No per-frame garbage (`AllocCounter`), no layout rebuild every frame once settled.
3. **Pin it.** EditMode tests for the size animator (eases to target, retargets mid-way without a jump, settles
   exactly). A live self-test (extend `ResultsGlassSelfTest` or add one) that logs each frame's panel and row rects
   during the screen and fails if any rect moves or resizes more than a small step in one frame (say 1/8 of a row's
   height) outside a deliberate animation's curve.

## Tests

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "BattleEnd|Results|Spoils|WonGear|BattleUi|AllocCounter"` plus your new tests.
- Live on x-left from your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`): the new self-test PASS in
  both looks, `ResultsGlassSelfTest` and the spoils self-test still PASS, the sweep (3 saves, exact).
- Before/after 60 fps clips of the same battle end, and a contact sheet of the frames around each former pop, in
  `.scratch/results-smooth/` (not in git). Look at them yourself before you report.
- Cost: main-thread time of the results view while animating and once settled (mean + p95), before and after.

## Report

Write `.scratch/results-smooth/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the list of pops found and how each is fixed, the before/after clips and contact sheets (paths), the
  per-frame step numbers from the self-test, the cost, and an owner-check line: what to watch at the end of a battle.

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/results-smooth`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-smooth`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed, only for the cost runs.
  - Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git (no clips, pictures or logs). The game folder, `upstream/`, ffx-rust
  and Steam are read-only.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID in the foreground (`tail --pid=PID -f /dev/null`).
    Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it, never break it.
- Before each commit:
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
