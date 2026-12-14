# Review and fix B317 grid-lines (agy Gemini 4 Neon)

You own the independent review of lane B317 `grid-lines`: the worktree `/data/projects/ffx-unity-wt/grid-lines`
(branch `lane/grid-lines`). The implementer (another agy session) reported `ready 2185437d9`; its report is
`.scratch/grid-lines/REPORT.md`; the brief is `docs/lanes/briefs/B317-grid-lines.md`. The diff is
`git diff ffxu-dev...2185437d9` (10 files, +1408/-169): `Runtime/UI/SphereGridView.cs`, `Runtime/UI/SphereGrid/`
(canvas strips and curves, icon atlas, vanilla backdrop, `SphereGridBoard.UnlockedCharactersOf`),
`ffxu-sphere-grid.uss` and `Tests/EditMode/SphereGridViewTests.cs`.

The owner asked for this from an in-game report: the Sphere Grid's lines should be readable, curves should be true
curves, lines should join without gaps, and hovering a node should show who unlocked it.

## Do

1. **Does it look right?** Look at the lane's before/after pictures yourself (`.scratch/grid-lines/before/`,
   `after/`), then take your own on a fresh build (developer save 109 or another with several characters' progress),
   both looks, at default zoom, at Fit and at the closest zoom. Look for:
   - a line that is still hard to read over a bright blurred room or a dark shadow;
   - a notch, overlap, double-alpha spot or gap at a join, at a ring, or where a link meets a node;
   - a miter spike on a sharp turn (a strip join at a small angle must not shoot out);
   - lock, active, other-character and pending-move colours that no longer mean what the game's mean;
   - the Classic look changed more than the brief allows.
2. **Unlocked-by.** Check `UnlockedCharactersOf` against the game's `ActMask` for a few nodes (one unlocked by
   nobody, one by one character, one by several, a lock node). The card and footer chips must show the right
   characters by pointer and by keyboard/pad cursor, and must not flicker or allocate per frame when the hovered node
   doesn't change. Check a character not yet in the party and Japanese text in the card.
3. **Cost.** The report's own table shows `panning_zoomout` main work 10.73 → 11.39 ms mean (p95 12.33 → 13.21) and
   canvas draw 4.58 → 5.18 ms, with 17% more triangles. Find where that comes from (miter maths per frame, the
   adaptive arc counts at Fit, index growth?) and cut what can be cut without losing the look: e.g. cache tessellation
   while the zoom doesn't change, cap arc segments by screen size at Fit, avoid per-frame allocation. Settled, idle
   must stay 0 B/frame. Measure before and after on x-left with `--exclusive` the same way as the report.
4. **Edge cases:** zoom while panning, resize the window with the grid open, 4:3 and 21:9, Interface scale 150%,
   the Standard grid if a developer save has it, closing and reopening the grid, F7 with the grid open.
5. **Mutation:** run one mutation of your own (e.g. drop the shared vertex at a join, or swap two character bits)
   and confirm a test fails.
6. Fix what you find, each as its own commit with a test where one fits. The report's follow-up (hide the floating
   cursor card at Fit) is yours to judge: do it if it's a few lines and it reads better.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|UssStyleSheet"`.
- Live from the head you review (fresh `tools/unity.sh build`, `xleft.sh sync`, `--host x-left`): the sphere-grid
  self-test(s) the report used PASS in both looks.

## Finish

Write `.scratch/grid-lines/REVIEW.md`:
- line 1 is the verdict: `land`, `land with follow-ups` or `not ready`;
- line 2 is `reviewed head <sha>`;
- then findings, fixes with commits, the cost before/after your fixes, checks, follow-ups, and the owner-check line.

Commit it last (`git add -f` for REVIEW.md only; no pictures or logs in git) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Commit each working step. After any code change: `free -g` (wait while under 10 GB), then the checks.
- **Players:**
  - Only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grid-lines-review`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Prefer `--host x-left`.
  - Never touch windows on this machine's desktop.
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
