land
reviewed head 179f54661

# B318 speed-16x: review

Originating submission: `ready 522331d8b` (report commit `dae4c269e`, branch `lane/speed-16x`, implementer `glm-5.4`).
Review merges of `ffxu-dev`: `0e4ba73d6`, `b2bae058d`, and `179f54661` (`ffxu-dev` `8bf9733d1`, B313 `selftest-retaps`;
zero file overlap with this lane; `ffxu-dev` later added one docs-only brief `500fbe81b` with no overlap).
Three review fix commits landed on-branch before final verification: `09bda6145`, `a61f49c9f`, and `b49dc6859`.
All native, EditMode, and live x-left checks were run on `b2bae058d` (identical lane files to `179f54661`), and Unity
compile + EditMode (including B313's `SelfTestRetapGuard`) were re-run on `179f54661`.

## Verdict

Ready to land. The single speed list (`UserSettings.Speeds`), carried upstream host patch, audio stretcher up to ×16,
and reusable `PcMenuChoiceRow` are clean and well-tested. Four review findings (mouse-wheel bypass on `PcMenuChoiceRow`,
visual spacing/sizing/alignment defects + transient-scale measurement in `UiSelfTest`, a missed `8f` clamp in
`CutsceneSkipSelfTest`, and missing native ×12/×16 audio stretch/multi-bus tests) were fixed in atomic commits with
tests and verified live on `x-left` across both looks, 16:9 and 4:3, scales 75%–162%, battles and cutscenes at ×12 and
×16, and the `sweep 7 15 27` regression check.

## Findings and fixes

1. **`PcMenuChoiceRow` mouse wheel bypassed `OptionsPanel.PickChoice`** (fixed in `09bda6145`).
   - *Finding:* `PcMenuChoiceRow`'s `WheelEvent` callback called `Step(d)` directly instead of routing through `_onPick`
     (`OptionsPanel.PickChoice`). Scrolling the mouse wheel over Game speed therefore applied the speed without saving
     `settings.json`, without moving the page cursor onto the row, and without checking `RowAvailable`.
   - *Fix:* Extracted `PcMenuChoiceRow.Wheel(float deltaY)` and routed wheel steps through `Click(next)` / `_onPick`
     (matching button clicks). Added `OptionsButtonRowTests.WheelRoutesThroughThePageHandlerAndRespectsWrap`, extended the
     zero-allocation test to cover `Wheel`, and added `MinigameSpeedTests.DropsToOneAndRestoresNewSpeeds3x12xAnd16x`.

2. **Speed-button row visual polish and `UiSelfTest.GamePage` transient scale measurement** (fixed in `a61f49c9f`).
   - *Finding (from inspecting the implementer's pictures in `.scratch/xleft/shots-169/` and `shots-43/`):*
     - `.pc-choice-group` had `margin: 4px 10px 4px 0;` on top of `.pc-choice`'s `margin: 0 4px 0 0;`, creating an uneven
       14 px gap between `2×` and `3×` (vs 4 px between all other buttons) and 14 px of dead space after `16×`.
     - `.pc-choice` used `14px` text (visibly small beside `22px` row labels, especially `¼×`/`½×` at 75% scale) and had
       uneven button widths (`69..81 px` at 100%).
     - `.pc-choice-name` inherited default `Label` left padding (~2–3 px indented relative to `Button.pc-setting` rows
       below it).
     - `UiSelfTest.GamePage` checked `SpeedButtonsFit` one frame after `ui.SetScale(...)` without calling
       `ui.Pause.FitShell()` and changed scale on the same frame it called `Shot(...)`. That logged bogus transient
       layout numbers (e.g., claiming 2 lines in a 515 px page at 125% while `settings-game-125.png` actually showed 1 line)
       and never tested `InterfaceScale.Max` (162%).
   - *Fix:* Updated `unity/FFXUnity/Assets/FFXU/Runtime/UI/Resources/pc-menu.uss` so `.pc-choice-group` has `margin: 2px 0;`,
     `.pc-choice-line` has `margin: 0 -2px;`, `.pc-choice` has `min-width: 44px; margin: 0 2px; padding: 0 5px; font-size: 16px;`,
     `.pc-choice-name` has `margin: 0 10px 0 0; padding: 0;`, and `.pc-choice-row` has `padding: 4px 12px 4px 13px;`.
     Updated `UiSelfTest.GamePage` to call `ui.SetScale(s); ui.Pause.FitShell();`, wait one settle frame, check
     `SpeedButtonsFit`, and take each screenshot on its own frame, adding `InterfaceScale.Max` (`settings-game-162.png`).

3. **Missed hardcoded ×8 clamp in `CutsceneSkipSelfTest`** (fixed in `a61f49c9f`).
   - *Finding:* `CutsceneSkipSelfTest.cs:92` clamped `--skip-natural-speed` to `0.25f..8f`, silently reverting `--skip-natural-speed=12`
     or `16` to `1.0`.
   - *Fix:* Changed the check to `UserSettings.MinSpeed..UserSettings.MaxSpeed` and updated the doc comment.

4. **Missing native audio time-stretch tests at ×12 and ×16** (fixed in `b49dc6859`).
   - *Finding:* `stretch.rs` raised `RATES` to `0.25..=16.0` and pinned the constant against `ffx_host::clock::SPEEDS`,
     but neither `stretch.rs` nor `buses.rs` exercised `Stretcher` or `BusMix` at ×12/×16.
   - *Fix:* Extended `the_stretcher_never_grows_its_output` to include `12.0, 16.0, 20.0`, added
     `stretching_at_12x_and_16x_is_finite_bounded_and_flushes_cleanly` in `stretch.rs`, extended
     `nothing_grows_after_the_first_blocks` in `buses.rs` to `12.0, 16.0`, and added
     `voice_and_effects_stretch_at_12x_and_16x_alongside_realtime_music` verifying finite output, zero drops, zero silent
     stalls, clean return to ×1, and zero buffer reallocation.

## What the pictures show

Inspected the implementer's pictures (`.scratch/xleft/shots-169/` and `shots-43/`) and then took and inspected 16 new
Game-page pictures plus HUD speed-notice pictures on `x-left` from `b2bae058d` across both looks, both aspects, and four
Interface scales (`rev-rem-169`, `rev-rem-43`, `rev-cls-169`, `rev-cls-43` under `.scratch/xleft/`):

- **Before (`522331d8b`):** visible 14 px split gap between `2×` and `3×`, dead space right of `16×`, slight left inset
  on `Game speed`, small 14 px labels, and no 162% max-scale shot.
- **After (`a61f49c9f` / `b2bae058d`):**
  - **Remastered 16:9 (1280×720) and 4:3 (1024×768):** `Game speed` sits flush with `Flickering lights at normal speed`
    below it; at 75%, 100%, and 125% all 10 buttons (`¼×` `½×` `1×` `1.5×` `2×` `3×` `4×` `8×` `12×` `16×`) sit on 1 crisp
    horizontal line beside the name with uniform gaps, near-uniform widths (`60..63 px` at 100%, `53..54 px` at 125%),
    crisp 16 px labels (`widest label 31.3–33.3 px` with 9–20 px spare), and a clear gold-bordered active `1×` button even
    when the row itself is selected. At **162% (max Interface scale)** the row wraps cleanly into an aligned 2×5 grid
    (`¼×`–`2×` over `3×`–`16×`, `70..72 px` wide, row `580.2 × 77.9` in page `616.5` wide), with zero clipping or overflow.
  - **Classic 16:9 (1280×720) and 4:3 (1024×768):** `KO'd fighters Classic (Classic look)` and `Item pickups Classic message (Classic look)` confirm Classic look is active; the Game speed row is identical and clean at 75%, 100%, 125%, and 162%.
  - **HUD notice (`speed-notice.png`):** `Game speed ×1.5` renders cleanly inside the top-right safe area at both 16:9 and 4:3.

## Audit summary

- **Carried patch (`docs/upstream/ffx-host-clock-speed-16.patch`):** minimal and clean against read-only `upstream/ffx-rust`
  (`0bdfabe4`, `git apply --check` clean, `upstream/ffx-rust` untouched). Changes only `clock::SPEEDS` (`0.25..=8.0` →
  `0.25..=16.0`) and 2 lines in `docs/host.md`. Audited `ffx-host`: `Clock::set_speed` is the sole clamp; the frame limiter
  divides `ms / speed` (1 ms sleep from ×8 up to ×32); game time is `f64` host delta × speed; virtual clock ignores speed;
  movies stay capped at ×2 in `media.rs` while keeping the requested speed; `CutsceneSkip.SkipSpeed` stays `const double = 8`
  (pinned by `CutsceneSkipTests.TheSkipSpeedStaysAtEightWhateverTheSpeedListsTopIs`). Old `settings.json` files with ×8,
  out-of-range, or odd values (e.g. `6`, `20`, `0.1`, `-3`) clamp to `0.25..16` and snap to the nearest entry via `SpeedIndex`.
- **Every reader of the speed list:** `UserSettings.Speeds` is the single source of truth for `SpeedLabels`, `SpeedNotices`,
  `SpeedRangeNotice`, `SpeedIndex`, `StepSpeed`, `OptionsPanel`, `PauseView` (`[`/`]` hotkeys, HUD notice, `WarmGlyphs` with
  `¼½`), `BuiltInRows` (operations menu Speed row), `ModRuntime` (`ffxu.state.speed` and `ffxu.request.speed`), `MovieView`,
  `TextureVideo`, `StateOverlay` (`0.25–16×`), `CutsceneSkipSelfTest`, and `UiSelfTest`. `MinigameSpeed`, `AlwaysAtOne`,
  `EffectDrawView.AtOne`, `UpdateCursor`, `RunningSpeedNow`, `FallingWaterRuntime`, `TextureAnimations`, and `RagdollTiming`
  have no hardcoded ×8 ceiling and behave cleanly at ×3/×12/×16.
- **Audio (`stretch.rs`, `buses.rs`):** `Wsola::process` clamps overlap advances (`clamp(1, p)`) and pre-allocated buffers
  are sized for the slowest rate (`0.25`), so ×12/×16 cannot overrun or reallocate. Verified by native tests and live `--audio`
  runs (0 skipped feeder blocks, 0 audio error lines).

## Checks

- **Native (on `b2bae058d`, identical native files to `179f54661`):**
  - `tools/native.sh clippy`: PASS (`0` warnings).
  - `tools/native.sh test linux`: PASS (`ffx-import` 70/0, `ffx-state-cs` 6/0, `ffx-unity-core` 629/0/2 ignored + all
    integration tests passed, `0` game-gated tests skipped).
  - `tools/native.sh build linux` & `tools/native.sh install-unity`: PASS (`libffx_unity_core.so` installed from `b2bae058d`).
- **Unity:**
  - `tools/unity.sh check` on `179f54661`: PASS (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "PcSettings|Options|Speed|CutsceneSkip|Modding|UssStyleSheet|SelfTestRetapGuard"` on
    `179f54661`: PASS (**260/260 passed, 0 failed, 0 skipped**, `.scratch/unity-EditMode.41BaNQhX.xml`).
  - `tools/unity.sh test EditMode UiWarmGlyphs` on `b2bae058d`: PASS (**7/7 passed**, `.scratch/unity-EditMode.iriStgU6.xml`).
  - `tools/unity.sh build linux64` on `b2bae058d`: PASS (`Succeeded (0 errors)`).
- **Live on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-16x-review`, player synced from `b2bae058d`):**
  - `--selftest-ux` (devsave 7): PASS with `0` exception lines in all 4 combinations — Remastered 16:9 (`1280×720`),
    Remastered 4:3 (`1024×768`), Classic 16:9 (`1280×720`), Classic 4:3 (`1024×768`); all 4 scales (75%, 100%, 125%, 162%)
    fit with click pick (`1.5×`) and speed-key step verified.
  - `--selftest-speed` (devsave 7, `--audio`):
    - ×3: PASS (`78.0 ticks/s`, `2.60×` on loaded box; feeder `557 mixed, 0 skipped`; `0` exceptions).
    - ×12: PASS (`92.9 ticks/s`, `3.10×`, `9.0 ticks/update`, `main_sleep_ms 0.000`; feeder `697 mixed, 0 skipped`; `0` exceptions).
    - ×16: PASS (`97.7 ticks/s`, `3.26×`, `9.0 ticks/update`, `main_sleep_ms 0.000`; stepped down to ×12 and back to ×16; feeder `654 mixed, 0 skipped`; `0` exceptions).
  - Battle (`--selftest-battle --devsave=7 --battle=3,0,0 --audio`, `/btlmap/cdsp/cdsp00_a/`):
    - ×12: PASS (`command menu, HUD, target selection: Piranha A, 2 damage number(s)`; feeder `476 mixed, 0 skipped`; `0` exceptions).
    - ×16: PASS (`command menu, HUD, target selection: Piranha A, 2 damage number(s)`; feeder `504 mixed, 0 skipped`; `0` exceptions).
  - Cutscene (`--selftest-cutscene-skip=natural --devsave=6 --audio`, Besaid arrival incl. pre-scene movie):
    - ×12: PASS (`map=70 level=/map/bsil/bsil00/ story=113 gil=465 speed=12 elapsed=29.26s`; feeder `2057 mixed, 0 skipped`; `0` exceptions).
    - ×16: PASS (`map=70 level=/map/bsil/bsil00/ story=113 gil=465 speed=16 elapsed=25.72s`; movie stream cleanly released; `0` exceptions).
  - `tools/xleft.sh --host x-left sweep 7 15 27`: PASS — **3/3 exact map/update matches**, 3/3 within 12/255 (devsave 7 mean
    9.400, 15 mean 6.897, 27 mean 6.681; median 6.897, worst 9.400).
- **Cleanup:** both `x-left` (`Removed /data/shared/ffxu-runs/speed-16x-review (520M)`) and `x-boss` (`Nothing on the box`)
  cleaned via `clean --all`.

## Follow-ups (non-blocking)

- As noted in the implementer's report, heavy field rooms like `bsil00` are game-thread CPU-bound (~7–8 ms/tick, 9-tick
  per-update cap), so ×12 and ×16 top out near ~3.1–4.4× there; lighter scenes/menus accelerate further (e.g. Besaid
  arrival cutscene dropped from 29.26 s at ×12 to 25.72 s at ×16).
- Real hardware mouse click / wheel and physical gamepad navigation on `PcMenuChoiceRow`, plus `TextureVideo` at ×16, are
  left for the owner's hands-on check.

## Left in `.scratch/`

- `.scratch/speed-16x/`: `PROMPT.md`, `REPORT.md`, `REVIEW-PROMPT.md`, `REVIEW.md` (committed), `STATE.md`, `review-live.sh`,
  `review-logs/`, and the implementer's scripts/`logs/` (untracked).
- `.scratch/xleft/`: reviewer shots (`rev-rem-169`, `rev-rem-43`, `rev-cls-169`, `rev-cls-43`), implementer shots, and player
  logs (untracked).
- `.scratch/sweep/`: `sweep 7 15 27` report and comparison images (untracked).

## Owner check

try in build 173: Settings › Game: click and wheel the ten speed buttons (`¼×`–`16×`) at normal and large Interface scale in both looks, step with `[` `]`, and try ×3, ×12, and ×16 in the field, a battle, and a cutscene.
