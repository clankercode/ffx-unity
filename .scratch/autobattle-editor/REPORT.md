not ready — stills retaken; waiting on land lane/save-editor-5, then API 48

# Lane B464 autobattle-editor

**Changed.** Mod API 47 (`CurrentApi` was 46). A reusable `flow` window item: `FlowGraph` / `FlowLayout` / `FlowView`, laid out top-down, then squeezed so a row wider than the canvas stays inside it (even overlap, never boxes off the edge). Smarter Autobattle 1.1.0 (`api = 47`): profile manager (list, create, copy, rename, delete on a second press, export, import, all through `ffxu.files` in the mod sandbox), rule editor (cycle character / when / action / target, move, add, delete, toggle; saves on each change), live flowchart that lights the last decision and opens the editor on a node click. Opened from the battle panel's [Editor] button and from Esc › Mods › Profiles › Editor. Documented in `docs/modding.md`.

**Not done.** Item 4, the node-graph editor that builds profiles by wiring nodes. Not started. The window API has no text field, so rule fields cycle a fixed list; they cannot be typed. Rename is copy + delete (the sandbox has no rename). The three windows all anchor `center`, so they stack.

**Checks** (on `b510eec9a`, before the merge; the merge did not change our C# or Lua). `tools/unity.sh check` (`.scratch/autobattle-editor/check9.log`): `FFXU compile ok`. Filter (re-run on the merged tree): `python3 -I tools/check-test-filter.py "SmartAutobattle|ModWindows|Modding|LuaApi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|AbilitiesUnlearn|CaptureFloat"` selects all 6 changed test classes. The brief's filter alone misses `AbilitiesUnlearnTests` and `CaptureFloatTests` (one-line `CurrentApi` pins).

Red, then green:
- `.scratch/autobattle-editor/red1.log`: compile failed. `ModItemKind` has no `Flow`; `FlowGraph` / `FlowShape` / `FlowTone` did not exist yet.
- `.scratch/unity-EditMode.OAw4Trjb.xml`: `FlowLayoutStaysInsideACanvasNarrowerThanTheRows` failed, 0/1. `r1a hangs off the left edge (Cx=50.25, W=150)`.
- `.scratch/unity-EditMode.utjxw4M4.xml`: 6/6 passed (that layout test, after the squeeze).
- `.scratch/unity-EditMode.6P8VCtfI.xml`: 418 passed, 0 failed. The suite is `Failed(Child)` because `RealDataIsolation.OneTimeTearDown` threw `InconclusiveException` ("the real data folder changed while a live FFXU player was active"). Not a test failure.
- `.scratch/unity-EditMode.UCrh3uCH.xml`: 418 passed, 1 failed. `ModdingTests.TasksGoWithTheirModOverAHundredReloads` (`ModdingB396ReviewTaskTests.cs:78`): "no reloaded mod (and its tasks' scripts) is kept alive / Expected: 0 / But was: 1". Not this lane's test. Rerun alone: `.scratch/unity-EditMode.43znnrEd.xml` 1/1 passed. A flake under load.

Unity was not re-run after merging `ffxu-dev`. The only file both sides changed is `docs/modding.md`; it auto-merged. `CurrentApi` is still 47.

**Live** (x-boss hidden, synced from `b510eec9a`, `--devsave=110 --battle=88,0,12 --selftest-smart-autobattle=editor`, exit 0, log-scan ok both runs):
- 1280x720, run `20261217-222751-3111364`: `ffx selftest smart-autobattle [editor]: PASS — manager+editor+flow ok; stepped route lit: start>r2?>r2a`
- 2974x1338 (`InitializeOrResetSwapChain 2974x1338`), run `20261217-222839-3144817`: the same PASS line.

The first stills were deleted with the run folders. Retaken once at 1280x720, both looks, run `20261217-224211-3733206` (synced from `089bd0451`, same args, PASS `start>r2?>r2a`, log-scan ok). Copied to `.scratch/autobattle-editor/shots/` (not committed; they are game pictures). Looked at each file:

- `editor_manager_rem.png` — manager alone: boss-safe, default, plain, steal-first; New / Copy default / Rename / Delete / Export / Import; Edit Rules and Rule Flow. Fits.
- `editor_rules_rem.png` — editor over the manager. Seven two-line rules, On/Off through Add Rule all visible. Manager title and New Profile / Rename show through behind it.
- `editor_flow_rem.png` — chart lit on `When: chest_needs_thief (Any)` and `swap:thief -> default`. `Fallback (vanilla)` is on screen. The editor window is still open behind the chart (its rule list shows on both sides). Action boxes overlap the next diamond's label (the squeeze keeps them inside the window; they are not readable where they overlap).
- `editor_stack_rem.png` — a copy of `editor_flow_rem.png`. That is the frame with all three windows open. The flow window covers the centre; the editor peeks out on both sides; the manager is hidden under both. They all anchor `center`.
- `editor_flow_cla.png`, `editor_rules_cla.png`, `editor_manager_cla.png` — the self-test does not close the flow window before the Classic captures, so all three are the same stacked frame as the Remastered flow shot, in Classic. They are not a clear Classic view of the manager or the editor alone.

**Cost** (shared hidden x-boss, 1280x720 remastered, `--devsave=7 --battle=8,0,4 --bench=battle --bench-seconds=12 --bench-auto-battle`). `--exclusive` was refused ("for a GPU (windowed) run"), so both runs are shared. This is the game's own auto-battle: the chart was not open.
- with `--mods`, run `20261217-223005-3204826`: work 3.50/6.13/9.26 ms, render 0.62/0.96/1.86, gpu 1.15/1.64/1.90 (mean/p95/p99); 348 draws, 11.2 KB GC a frame.
- `--no-mods`, run `20261217-223140-3283484`: work 3.04/4.98/6.68 ms, render 0.60/0.91/1.43, gpu 0.78/1.40/1.56; 342 draws, 3.7 KB GC a frame.
Delta: main-thread work +0.46 ms mean / +2.58 ms p99, GC 3.7 → 11.2 KB/frame, for the mod loaded and ticking, not for the chart. The chart rebuilds only when the rules or the lit route change (`refresh_flow` returns on an unchanged signature). `Api47FlowViewBuildsBoxesAndClicksNodes` asserts 0 redraws while idle and 1 per decision.

**Merge.** `ffxu-dev` merged at `6462cc33b`. 0 behind after that. Both boxes' run folders cleaned.

**Held.** B518 save-editor-5 also takes API 47 and lands first. This lane stays on 47 until `git log ffxu-dev` shows `land lane/save-editor-5`, then moves to API 48 and re-runs compile plus the filter on the merged tree.

**Follow-ups.** Node-graph editor (item 4). A text field for rule conditions, if the window API grows one. The three windows stack (see `editor_stack_rem.png`). Chart boxes overlap the next diamond's label on a full profile. Classic manager and rules stills are the stacked frame, not each window alone. A bench with the chart open, if the chart's own cost is wanted. The reload flake above.
