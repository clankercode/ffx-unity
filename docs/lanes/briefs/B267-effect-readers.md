# B267 effect-readers: B261's follow-ups (a), (c), (e)

B261 `effect-hold` made every effect drawing path read `Draw.VisibleVertices`: while a draw is held for one update
after growing, it is the old vertex count, not the whole `Vertices`. Its review left these follow-ups. See
`/data/projects/ffx-unity/.scratch/landed/effect-hold/REVIEW.md` (read-only), section "Follow-ups".

1. **Measurement readers (a).** These still read whole `d.Vertices`, so a held tail can shift one update's estimate:
   - `FireDetector` (around lines 317-642, 826 and 916);
   - `WeaponFireTracker` (207, 614, 667);
   - `ScreenFadeView` (41-94);
   - `FallingWaterPlace:86`, `FieldPyreflies:119`, `FireRuntime:1135`.

   Grep every `.Vertices` read of a captured effect draw under `Runtime/` (not only these files) and move each one
   that reads vertex data to `VisibleVertices`. Keep whole `Vertices` only where it must stay: blend pairing, index
   ranges, copies. List each site and your choice in the report.
2. **Bench (c).** Re-bench `fx.build-all` on kami00 (devsave 51) with `--exclusive`, windowed, at most 300 s, on
   ffxu-dev before your change and on your head after. Save the per-probe rows. Report main-thread work mean and p95,
   and GC bytes, as `docs/lanes/RULES.md` "frame time is work" asks.
3. **RoomAnimTest wording (e).** When the Remastered falls take the listed always-1x draws, the "always-1x effects
   drawn" counter reads 0. That reads like a regression. Make the test say so ("taken by falling-water", with the count),
   or count those draws, whichever is the real state. Garuda checks keep using `--falling-water=classic`.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode
  "FxCaptureCost|GameFrames|AlwaysAtOne|FallingWater|FireScreen|FireDetector|WeaponFire|ScreenFade|PyreSmoke"`
  (adjust the filter to the real test class names). Add a test that a held draw's tail is not measured by at least
  one reader (fire detector or falling-water place), failing without the change.
- Live, developer saves only: devsave 51 kami00 at ×2 with `--fx-verify` (0 mismatches); devsave 7
  `--battle=8,0,4` with and without `--falling-water=classic`, to show item 3's new line.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/effect-readers tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/effect-readers/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then the site table, the test (failing without the change), the bench rows before and after, item 3's log lines
  and the sweep.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "frame time is
  work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/effect-readers`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs
  run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/effect-readers/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
