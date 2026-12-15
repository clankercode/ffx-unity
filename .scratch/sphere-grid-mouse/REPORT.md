ready c2308e25d

# B388 sphere-grid-mouse — Report

## Summary

Implemented all four owner requests on the Sphere Grid in commit `c2308e25d` (`lane(sphere-grid-mouse): lock/empty activation, mouse menu, grouped sweeps`) using pure game inputs through `SphereGridDriver` (zero direct grid memory writes):

1. **Lock sphere Activate button:** inspecting a Level 1–4 Lock node shows `Activate (Lv. N Key)` when the character is adjacent and holds the matching Key Sphere (`sphere.bin` `Special` 1..4), or a disabled `Activate (Need Lv. N Key)` / `Activate (Not adjacent)` button otherwise. Clicking runs `SphereGridDriver.StartUseSphere` through the game's own `Command -> Use -> target node` flow.
2. **Collapsible empty-node fill section:** inspecting an adjacent or current Empty node when at least one stat-creating fill sphere is held (`sphere.bin` `Special` 5..7, 16..22: HP, MP, Strength, Defense, Magic, Magic Def, Agility, Evasion, Accuracy, Luck — excluding Key and Clear spheres) shows a **collapsed-by-default** `▸ Fill Empty Node (N)` section that resets to collapsed when switching nodes/characters. Expanding shows pooled color-coded buttons (`{Name} ×{Count}` in HUD stat order) that invoke `SphereGridDriver.StartUseSphere`.
3. **Mouse-only Command menu & wheel stepping:** added a visible `Command` button (`sphere-command-btn`) in the bottom-right toolbar next to `Back` that opens the game's `COMMAND` panel (`Move` / `Use`) via `SphereGridDriver.StartOpenCommandMenu()`. All panel rows remain clickable, left-clicking a selectable node in `ItemTarget` mode targets it via `StartUseSphere`, the header shows the visible window range when scrollable (e.g. `USE SPHERE (13–16 / 16)`), and mouse-wheel scrolling over `_panelBox` steps the game's list cursor by 1 row (`SphereGridDriver.StepPanelWheel`) while stopping propagation so the board does not zoom.
4. **Grouped sweep preview, red short spheres, and halt-before-skip setting:** replaced the `"+N more"` truncation in the top-left inspector with `SphereGridPlanner.FormatSweepSummary` grouping stats in HUD stat order with summed increments (e.g. `12× HP (+2500), 9× MP (+180), 7× Strength (+16)`) followed by abilities; replaced the single `Spheres:` label with pooled inline labels flagging any `Need > Held` sphere with `.sg-insp-sphere-short` (bold red) in both Remastered and Classic looks; added the `"Stop before a skipped node"` checkbox (`sphere-stop-before-skip`) directly under `Move & Sweep`, persisted in `UserSettings.SphereGridStopBeforeSkip` (`--sphere-grid-stop-before-skip=on|off`) and obeyed by `SphereGridPlanner.PlanSweep(..., stopBeforeSkipped)` so the sweep halts before the first skipped node while keeping full-route `SphereNeeds` visible.

## Causes & Evidence

1. **Lock spheres had no inspector Activate button** (`2026-12-15_1453_sins09`):
   - `SphereGridPlanner.TryPlanActivateNow` explicitly rejected `kind.IsLock` (`HasBasicGain` is false for locks) and only searched `IsOrdinaryActivator` spheres. Ground truth in `upstream/ffx-rust/crates/ffx-field/src/abmap.rs` (`abmap_special_effect`, `abmap_try_use_item`) confirms Level 1–4 Key Spheres (`sphere.bin` `Special` 1..4) use the same `Command -> Use -> adjacent target` menu flow as ordinary activators.
2. **Empty nodes had no fill-sphere UI and no mouse path to Command/Use + wheel scrolling** (`2026-12-15_1454_sins09`):
   - `SphereGridView` had no empty-node fill section, no toolbar trigger for `CommandPanel` (only keyboard Confirm opened it), and no `WheelEvent` handler on `_panelBox` (wheel always fell through to `_canvasEl` zoom; `upstream/ffx-rust/crates/ffx-pcui/src/panel.rs` confirms the game's `ItemsPanel` advances 1 row per `Up`/`Down` tap).
   - `abmap_special_effect` (`Special` 5=Luck, 6=HP, 7=MP, 16..22=Str/Def/Mag/MDef/Agi/Eva/Acc) defines the exact 10 empty-node fill spheres.
3. **Long sweeps truncated to `+N more`, didn't highlight short stock, and had no halt-before-skip toggle** (`2026-12-15_1510_sins09`):
   - `SphereGridView.PopulateInspectorCard` capped node names at 6 (`+N more`) and rendered all needed spheres in one unstyled label.
   - `SphereGridPlanner.PlanSweep` only supported `leaveDark: true` (skip and continue) or `leaveDark: false` (refuse whole route), with no halt-before-first-skip mode or persisted user setting.

## Fixes (`c2308e25d`)

- `unity/FFXUnity/Assets/FFXU/Runtime/UI/SphereGrid/SphereGridBoard.cs`: added `BoardSphere.IsEmptyNodeFillSphere` (`Special` 5..7 or 16..22).
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/SphereGrid/SphereGridStock.cs`: added `TryGetEmptyFillVisual` mapping fill-sphere `Special` codes to HUD stat order and board glyph colors.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/SphereGrid/SphereGridPlanner.cs`: added `SweepSphereNeed.IsShort`, `SweepPlan.HaltedBeforeSkip`/`HaltNode`/`FirstSkippedNode`/`FirstSkippedSphereItemId`/`HasShortSpheres`, `PlanSweep(..., stopBeforeSkipped)`, `LockActivationPlan` + `EvaluateLockActivation`, `IsEmptyNodeInRange` + `CollectEmptyNodeFillSpheres`, and `SweepLightGroup` + `SummarizeSweepLights` + `FormatSweepSummary`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/SphereGrid/SphereGridDriver.cs`: added `GoalKind.OpenCommandMenu` (`StartOpenCommandMenu`, `StepOpenCommandMenu`), `StepPanelWheel` (1-row stepping with rapid-notch accumulation on non-confirming `PanelRow`, never interrupting Move/Use/Sweep), and `PanelTargetRow`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UserSettings.cs`: added `public bool SphereGridStopBeforeSkip` and CLI override `--sphere-grid-stop-before-skip=on|off`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/SphereGridView.cs`: wired lock Activate button, collapsed-by-default pooled empty-node fill section, toolbar `Command` button, `_panelBox` `WheelEvent` stepping + scrollable header range + `ItemTarget` node click, grouped sweep summary, pooled `_inspSpheresRow` with `.sg-insp-sphere-short`, `"Stop before a skipped node"` `Toggle` persisted via `UserSettings.Current.Save(Paths.Data)`, and null-safe `SphereShortName`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/ffxu-sphere-grid.uss`: styled `.sg-insp-spheres-row`, `.sg-insp-sphere-short` (bold red), `.sg-insp-checkbox`, and `.sg-empty-fill*` for both Remastered and `.sg-classic` looks, and capped `.sg-inspector` max-width / fixed separator spacing.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/SphereGridSelfTest.cs` & `docs/dev-tools.md`: added and documented `--selftest-sphere-grid=mouse`.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/SphereGridUpgradeTests.cs` & `SphereGridViewTests.cs`: added 12 EditMode tests (5 written RED first before production edits).

## Tests That Failed First (RED -> GREEN)

Before modifying any production code, 5 view-level tests were added to `SphereGridViewTests.cs` and run with `tools/unity.sh test EditMode "SphereGridViewTests"` (archived at `.scratch/sphere-grid-mouse/red-test-results.xml`):

- **RED result:** Total: 23, Passed: 18, **Failed: 5**
  1. `LockNodeShowsActivateWhenAdjacentAndKeyHeldAndGreyedWithReasonOtherwise` -> `Adjacent lock with key sphere held must show Activate button | Expected: not equal to None | But was: None`
  2. `EmptyAdjacentNodeShowsCollapsedFillSectionListingHeldFillSpheres` -> `Empty adjacent node must have a fill-sphere section | Expected: not null | But was: null`
  3. `MouseCommandButtonExistsInToolbar` -> `Toolbar must expose a mouse-only Command menu button | Expected: not null | But was: null`
  4. `LongSweepPreviewGroupsByStatTypeWithSumsAndFlagsShortSpheresInRed` -> `Expected: String containing "4× HP (+900)" | But was: "Sweep unlocks 11 basic nodes (11 S.Lv): HP +200, HP +200, HP +200, HP +300, Defense +2, Defense +2 +5 more"`
  5. `StopBeforeSkippedNodeCheckboxExistsAndHaltsSweepBeforeFirstSkippedNode` -> `Inspector must expose 'Stop before a skipped node' checkbox under Move & Sweep | Expected: not null | But was: null`

Added 7 further planner/driver/settings/view tests (`EvaluateLockActivationChecksAdjacencyMatchingKeyAndHeldStock`, `CollectEmptyNodeFillSpheresFiltersToHeldStatCreatorsInHudOrder`, `SummarizeSweepLightsGroupsStatsWithSummedIncrementsAndAbilities`, `PlanSweepStopBeforeSkippedHaltsBeforeFirstSkippedNodeAndKeepsShortStockFlag`, `DriverOpensCommandMenuAndStepsPanelWheelByOne`, `UserSettingsStopBeforeSkipSavesLoadsAndRespectsCliOverride`, `EmptyFillSectionExpandsToListOnlyUsableFillSpheresAndPanelWheelStepsByOne`).

- **GREEN result** (`tools/unity.sh test EditMode "SphereGrid"`, archived at `.scratch/sphere-grid-mouse/green-test-results.xml`): **Total: 94, Passed: 94, Failed: 0** (8.03 s test execution, 35 s wall).

## Census for the Class

Checked all Sphere Grid UI/planner/driver surfaces and callers across `unity/FFXUnity/Assets/FFXU/`:

- **Node classes in inspector:**
  - Ordinary stat/ability node: `Activate (<Sphere>)` via `TryPlanActivateNow` + `StartUseSphere` (pre-existing).
  - Level 1–4 Lock node: now handled via `EvaluateLockActivation` + `StartUseSphere` (enabled with Key Sphere, disabled with reason otherwise).
  - Empty node: now handled via `CollectEmptyNodeFillSpheres` + collapsed-by-default `Fill Empty Node` section + `StartUseSphere`.
- **Interactive game panels & mouse-only paths:**
  - `CommandPanel` (opened via toolbar `Command` button -> `StartOpenCommandMenu`; rows clickable via `StartPanelRow`).
  - `ItemsPanel` (opened by clicking `Use`; rows clickable via `StartPanelRow`; wheel steps +/-1 via `StepPanelWheel` without zooming canvas; visible window range shown in header).
  - `ItemTarget` mode (left-click on selectable node runs `StartUseSphere`).
  - `MoveConfirmPanel` / `QuitConfirmPanel` (rows clickable; non-interactive panels like `StatusPanel` with `Handler == 0` ignore wheel).
- **`WheelEvent` handlers in Sphere Grid:** only `_canvasEl` (`OnWheel` zoom) and `_panelBox` (`OnPanelWheel` 1-row step with `evt.StopPropagation()`). No wheel leakage.
- **`+N more` sweep truncation across `Runtime/UI/`:** audited with grep — zero remaining `+N more` sweep preview truncations anywhere in `Runtime/UI/`.
- **`PlanSweep` callers:** `SphereGridView.cs` (now passes `StopBeforeSkipSetting()`), `SphereGridSelfTest.cs`, and EditMode tests; all verified.
- **Lua exposure rationale:** The Sphere Grid renderer, planner, and B29 input-tapping driver are entirely C# (`FXSB`/`FXSG` binary record decoding, batched GPU mesh canvas, DirectInput scan tapping via `GameHost.TapUpdates`), with no existing Sphere Grid Lua API. Work stayed in C#.

## Pictures (Inspected Directly)

All 11 screenshots were captured at `1920x1080` on `x-boss` (`--headless`) from developer saves (`--devsave=109` and `--devsave=27`) and visually inspected with `read_file`:

1. `.scratch/sphere-grid-mouse/shots/01-lock-activate-remastered.png` (devsave 109, Remastered): Auron stands on Drain (`#224`) adjacent to `Lv. 1 Lock` (`#158`); inspector displays `Lv. 1 Lock`, `Blocked by Lv.1 Lock`, and enabled gold `Activate (Lv. 1 Key)` button. Live click consumed `0x2051` (`12->11`) and turned `#158` into an Empty node.
2. `.scratch/sphere-grid-mouse/shots/02-lock-activate-classic.png` (devsave 109, Classic): Same adjacent `Lv. 1 Lock` state in Classic look (square FFX navy panels, silver borders, crisp gold `Activate (Lv. 1 Key)` button).
3. `.scratch/sphere-grid-mouse/shots/02b-lock-greyed-remastered.png` (devsave 27, Remastered): Yuna stands adjacent to `Lv. 1 Lock` (`#12`) with 0 Lv. 1 Key Spheres held; button is greyed out and clearly states `Activate (Need Lv. 1 Key)`.
4. `.scratch/sphere-grid-mouse/shots/03-empty-node-remastered.png` (devsave 109, Remastered): Tidus inspects adjacent Empty Node (`#116`); section started collapsed (`collapsedByDefault=True`) and is shown expanded as `▾ Fill Empty Node (2)` with colored pill buttons `HP ×1` (green dot) and `MP ×2` (blue dot). Live click on `HP ×1` consumed `0x2055` (`1->0`) and turned `#116` into `HP +300`.
5. `.scratch/sphere-grid-mouse/shots/04-empty-node-classic.png` (devsave 109, Classic): Same expanded `▾ Fill Empty Node (2)` section in Classic look with square-cornered dark-navy pill buttons and crisp green/blue dots.
6. `.scratch/sphere-grid-mouse/shots/05-command-menu-remastered.png` (devsave 109, Remastered): Bottom-right toolbar shows the `Command` button highlighted gold next to `Back`, with the game's `COMMAND` panel (`Move` / `▸ Use`) open top-right (and the newly placed `+300` HP node visible next to Tidus).
7. `.scratch/sphere-grid-mouse/shots/06-command-menu-classic.png` (devsave 109, Classic): Same `Command` toolbar button and `COMMAND` panel in Classic look with square corners and gold active border.
8. `.scratch/sphere-grid-mouse/shots/07-use-list-wheel-remastered.png` (devsave 109, Remastered): Clicking `Use` opened `USE SPHERE (13–16 / 16)`; wheel stepping moved the cursor cleanly by 1 row in both directions (`15->14->15`, left on `▸ Friend Sphere ×1` for capture).
9. `.scratch/sphere-grid-mouse/shots/08-long-sweep-short-remastered.png` (devsave 27, Remastered): Yuna's 72-node sweep preview to `Luck +1` (`#785`) groups all stats with summed values (`12× HP (+2500), 9× MP (+180), 7× Strength (+16), 5× Defense (+10), 7× Magic (+24), 7× Magic Def (+18), 10× Agility (+33), 1× Evasion (+2), 4× Accuracy (+10)` plus abilities, zero `+N more`); the `Spheres:` row highlights short spheres in bold red (`25× Power (24 held)` and `1× Fortune (0 held)`) while sufficient spheres stay normal gold; unchecked `Stop before a skipped node` sits directly under `Move & Sweep (+72, 97 S.Lv)`.
10. `.scratch/sphere-grid-mouse/shots/09-long-sweep-short-classic.png` (devsave 27, Classic): Same 72-node grouped sweep with bold red short spheres and checkbox rendered in Classic look.
11. `.scratch/sphere-grid-mouse/shots/10-long-sweep-halted-remastered.png` (devsave 27, Remastered): After toggling `Stop before a skipped node` ON, the checkbox shows a gold checkmark, detail updates to `Sweep needs 95 S.Lv (have 13) for 72 nodes (stops before skipped node)`, button updates to `Move & Sweep (+72, 95 S.Lv)` halting at `#773`, and the red short-stock spheres remain visible.

## Cost, Allocations & Timings

- **Steady-frame cost:** All new inspector elements (`_inspSphereItems[8]`, `_inspSphereSeps[8]`, `_emptyFillButtons[12]`, `_stopBeforeSkipToggle`, `_btnCommand`) are pooled at `SphereGridView` construction; no per-frame `VisualElement` creation. `CollectEmptyNodeFillSpheres` writes into a pre-allocated `SphereStockEntry[12]` buffer with insertion sort (zero allocations). `FormatSweepSummary` runs only on inspector preview state changes (guarded by `_previewStateKey`), never per frame.
- **Measured timings (final verified run):**
  - `tools/unity.sh check`: 58 s (editor fallback; no `.csproj` stamp — build-wait note written to `/data/projects/ffx-unity/.scratch/build-waits/sphere-grid-mouse.md`)
  - `tools/unity.sh test EditMode "SphereGrid"`: 35 s wall (8.03 s NUnit execution)
  - `tools/unity.sh build linux64 --full`: 58 s (warm shader cache after first `--full` build)
  - `x-boss` `--selftest-sphere-grid=mouse` (`--devsave=109` + `--devsave=27`): 67 s total (~33 s each)
  - `x-left` `sweep 7 15 27`: 65 s total (19.1 s + 23.2 s + 20.3 s)

## Checks Run & Exact Results

1. `tools/unity.sh check`
   - Result: `FFXU compile ok` (exit 0)
2. `tools/unity.sh test EditMode "SphereGrid"`
   - Result: `Total: 94, Passed: 94, Failed: 0` (exit 0; `.scratch/sphere-grid-mouse/green-test-results.xml`)
3. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse tools/xleft.sh --host x-boss run --headless --size 1920x1080 --timeout 240 -- --devsave=109 --selftest-sphere-grid=mouse --assume-focus --sphere-shots=mouse-shots-109`
   - Result: `exit 0`; `log-scan: ok: 0 exception/error line(s)`; `PASS (mouse pass: lock=#158 empty=#116 sweep=#660 (lights=89, short=False) shots=68)`
4. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse tools/xleft.sh --host x-boss run --headless --size 1920x1080 --timeout 240 -- --devsave=27 --selftest-sphere-grid=mouse --assume-focus --sphere-shots=mouse-shots-27`
   - Result: `exit 0`; `log-scan: ok: 0 exception/error line(s)`; `PASS (mouse pass: lock=#12 empty=#9 sweep=#785 (lights=72, short=True) shots=33)`
5. `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse tools/xleft.sh --host x-left sweep 7 15 27`
   - Result:
     - `7: PASS, checkpoint matched=True, mean=9.224, 19.1 s`
     - `15: PASS, checkpoint matched=True, mean=6.893, 23.2 s`
     - `27: PASS, checkpoint matched=True, mean=6.681, 20.3 s`
     - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.893 / 9.224 (0–255).`
6. `python3 -I tools/check-privacy.py`
   - Result: `privacy: clean`
7. Remote cleanup:
   - `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse tools/xleft.sh --host x-boss clean --all` -> `Removed /data/shared/ffxu-runs/sphere-grid-mouse (511M)`
   - `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-grid-mouse tools/xleft.sh --host x-left clean --all` -> `Removed /data/shared/ffxu-runs/sphere-grid-mouse (296M)`

## Left in `.scratch/`

Only the lane evidence files remain in `.scratch/sphere-grid-mouse/`:
- `.scratch/sphere-grid-mouse/PROMPT.md`
- `.scratch/sphere-grid-mouse/REPORT.md`
- `.scratch/sphere-grid-mouse/red-test-results.xml`
- `.scratch/sphere-grid-mouse/green-test-results.xml`
- `.scratch/sphere-grid-mouse/shots/` (the 11 cited PNGs listed above)

Temporary player builds (`.build/player/`), `.scratch/xleft/`, `.scratch/sweep/`, and temporary Unity logs/XMLs were removed.
