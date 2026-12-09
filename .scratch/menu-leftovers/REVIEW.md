review menu-leftovers: land with follow-ups
reviewed head: d9e8657a (report ready c30390d2); review fixes 0719ecc0 + 198209e4 on top

# B171 menu-leftovers review (Opus high)

## Findings and fixes

1. **Picker poses stepped at 30 Hz (fixed, 0719ecc0).** `PickerCadence.ShouldPose` re-posed a member only when
   `Quantize(t)` (30 Hz) changed, so the active strip member and every Select/Target card held each pose 2-5 frames
   at 60-144 fps, against the all-3D-animation-smooth rule. `PartyPickerStage.cs:519` now keys the pose by the exact
   blended sample time (`PickerCadence.PoseKey`, `PartyPickerStage.cs:1082`); inactive strip thumbnails and paused
   members stay clean as before. Tests: `PickerActiveMemberPosesOnEveryDisplayedFrameAt144Hz` and the rewritten
   cadence test, both red on the old key (Expected 144, But was 30; Expected True, But was False), green after
   (PartyPicker 26/26).
2. **Item 4 doc named the wrong function (fixed, doc only, 198209e4).** `Ui.cs:1227` credited
   `resetDefaultPlayerNameStatus` with the load-time rename; in ffx-rust that runs only from the language-0xb menu path
   (`ffx-menu tk.rs` mode 0x80000). Normal loads go `TkMenuCopyLoadedSave` → `setDefaultPlayerName`
   (`ffx-battle save.rs`): default names become the active language's defaults, custom names convert only between
   scripts 1 and 9/10. `TkDebugLoadViewerSave` (`ffx-system wp5h_devsave.rs`) is a bare memcpy. **The claim holds:
   the game shows a Western devsave's names garbled under JP too; the BACKLOG item closes as "matches the game".**

## Checked, no change needed

- Changed members redraw: `Show` dirties a cell on member swap/new member, `SetMark` on cursor/hover, `SetBackdrop`
  on F7 look, `EnsureTargets` on resize (new RTs clear the atlas cache), `Hide(release)` on leaving Triangle (room
  change, battle). Equipment/KO change no 3D pose (cards' text redraws through the change key).
- `forceMatrixRecalculationPerRender` is set true on exactly the cells drawn that frame (`SetSkinRecalc` before
  `BuildCommands`/`WarmDrawCell`); clean cells are not drawn, so stale skinning is never sampled.
- Warm-up: never activates layer-31 models visible to a camera (stage at y −20000, `HideFromWorld` culls layer 31 from
  the world camera, the water mirror copies that mask). JIT precompile is under `#if !ENABLE_IL2CPP`
  (`PartyPickerView.cs:164`). Runs once per session (~11 frames after `Pause.Warm`), before the field guard
  (`Ui.cs:445`), so at boot/title, never in battle, movies or the sweep's checked frames.
- ListWindow: cursor pin, wheel, keys/pad, track click and thumb drag share one pure `ListWindow`; the scroll
  override resets only when the game's cursor/view changes, so snap-back never fights a player's scroll. Range
  strings build only on change (change key), not per frame. `MenuList.AbsoluteCursor` defaults −1 and only
  `FieldMenuPage` sets it: Config and every other `MenuList` (Esc/PC menu B7) behave as before.

## Checks (review head 198209e4)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "FieldMenu|PartyPicker|StatusPage|OverdrivePage|ItemsPage|AbilitiesPage|UiText|
  Formation|MenuListWindow|EquipmentPage|StatusOverdrive|PcMenu|MenuList"`: 165/165 passed.
- Sweep `7 15 27`: 3/3 PASS, 3 exact map/update matches, median/worst 6.897 / 9.500.
- Live picker x-boss devsave 52 (`--picker-cycles=20`): PASS, 0 exceptions; first open worst 11.52 ms work, picker
  1.59 ms.
- Member-page bench, x-left `--exclusive`, devsave 52, Abilities + strip, 1861×1024 Vulkan (main-thread work minus
  waits / render / GPU, mean and p99; both runs had ffx-wasm chrome-headless on the box, same conditions):
  - before ffxu-dev 60c8f31f (`GPU during the run: others 8.7% on average, 13.8% at most ...; box CPU busy 59% on
    average, 67% at most`): open main 10.78 / 15.45 ms, render 0.85 / 1.95, GPU 3.55 / 4.03, picker 3.685 ms.
  - after 0719ecc0 (`GPU during the run: others 10.7% on average, 19.9% at most ...; box CPU busy 65% on average,
    79% at most`): open main 8.91 / 16.70 ms, render 1.62 / 4.26, GPU 2.81 / 2.85, picker 0.060 ms.
  - Contended (others ~10%, CPU ~60%): mean main −1.9 ms and GPU −0.74 ms hold; the p99s are not comparable.
    Smooth posing costs 0.06 ms picker vs the lane's 0.011 ms (30 Hz); render rises ~0.8 ms because the active
    member redraws every frame.
- 4:3 picture x-left (hidden, `--size 1024x768`, `--selftest-abilities-page --devsave=52`, 0719ecc0): PASS, 7/7
  members via the strip, 7 target cards, 0 exception lines; `01-list-remastered.png` and `03-member-0.png` (in
  `.scratch/review/shot43/`) show strip, tabs, two-column list and detail inside the window, nothing clipped. A first
  windowed try with `-screen-width/-height` after `--` stalled at "Triangle main menu open" (open=False) on devsaves
  52 and 105; the same build passed at 1861×1024 and hidden at 4:3, so treated as the windowed run, not the lane
  (follow-up 4).

## Follow-ups

1. Re-run the member-page bench `--exclusive` on a quiet box (both runs here had chrome-headless at ~10% GPU).
2. Boot p95 (lane: 22.6 → 26.7 ms): plausibly the warm-up's ~11 steps landing on boot frames (`Ui.cs:445` runs before
   the field guard); once per session, small. Gate `WarmUpTick` on the field (after `View.Current`) or measure it.
3. Render thread +0.8 ms with the active member redrawing every frame; if it matters, redraw only the active cell's
   canvas region (already the case) and skip its outline pass when the mark is unchanged.
4. Windowed x-left run at 1024x768 via `-screen-width 1024 -screen-height 768` after `--` stalled before the Triangle
   menu opened (Abilities self-test, devsaves 52 and 105; log `.scratch/xleft/20261209-151347-1788658.log`); hidden
   `--size 1024x768` passes. Check whether the windowed 4:3 path loses input focus or the open tap.
