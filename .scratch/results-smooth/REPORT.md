ready cf268135e

# B314 `results-smooth` — Smooth Battle Results Screen

## Summary
Removed every layout pop from the battle results screen (`Runtime/UI/BattleEndView.cs`, `Runtime/UI/Resources/ffxu-battle-results.uss`). All member row joins/leaves, dense-mode transitions, spoils growth, 3D tray resizing, gear-full banner, and normal ↔ gear-exchange page transitions now animate smoothly along one cubic Hermite ease-in-out curve (`ResultsSizeAnimator`, real-time `Time.unscaledDeltaTime`, clamped `MaxStepDt = 1/45s`, `DefaultDuration = 0.30s`), with fixed-width tabular numeric columns, zero settled layout writes, and zero settled allocations.

## Pops Found (Before) and Fixes

Baseline audit (`--devsave=79 --battle=17,0,1 --selftest-results-smooth --results-smooth-observe`, `before-rects.csv`) recorded **220 pop events** across live battle end (25 pops) and staged transitions (195 pops):

| Transition / Cause | Before (element, frame, jump) | Fix |
|---|---|---|
| Live & staged member join (`Ui.Show(row, true)` + instant flex height) | `row1` f2/c0 **46.6px** appear; `row2` f4/c2 **46.6px**; `ap`/`panel` **45.7–46.6px**; `spoils`/`gil`/`items` **22.6–22.9px** shift; `row0` **27.9px** jump | Character-keyed `MemberRow` slots grow height `0 → 46px` (or `32px` dense) with smooth opacity fade-in and subtle slide; rows below and spoils/panel slide continuously. |
| Member leave (middle or tail) | `staged-leave-mid-5m`: `row2`–`row5` **31.6–32.5px** vanish/rebind pop; `ap`/`panel` **31.6px** collapse | Leaving rows shrink height to `0` & fade out in place before hiding; remaining rows keep their character slot and slide smoothly upward. |
| Normal ↔ dense row height (`> 4` members) | `staged-join-5m-dense` f16/c17: `panel` **-36.9px**, `row3` **-29.9px**, `ap` **-23.7px**; reverse **+36.9px** on `staged-leave-4m-undense` | Per-row height animator retargets smoothly between `46px` and `32px` (and header margin `18px ↔ 8px`) without snapping CSS height. |
| Gil counting box (`+N gil` bar appear/disappear) | Counted bar toggled `display: none` (`38px` instant collapse/expand) | `_countedBox` animates height (`0 ↔ 38px`), top margin, and opacity; gil column stays smooth. |
| Items list & empty placeholders (`noItems`/`noGear`) | `staged-many-spoils` f47/c48: `panel`/`spoils`/`gil`/`items`/`gear` **+244.3px**; `staged-max-spoils` f52/c53: `item6`/`item7` **36.0px** appear; `item1` **28.1px** on dense | `ItemRow` animates height (`0 ↔ 36px`/`28px`) & opacity with reserved icon slot; `_noItems` / `_noGear` animate height (`0 ↔ 24px`) & opacity. |
| Equipment won list & 3D spoils tray | `staged-many-spoils` f47/c48: `tray` **+136.2px**; `staged-max-spoils` f52/c53: `tray` **+58.9px** move / **-45.7px** shrink; `staged-full-warn` f57/c58: `tray` **-102.0px** | `_gearBox` animates height from `count * rowHeight`; `_modelsTray` computes its plan against target layout bounds (hash-cached) and animates height, margin, and opacity; `.br-col-gear > * { flex-shrink: 0; }` preserved so tiles stay clear of text rows. |
| Gear-full banner | `staged-full-warn` f57/c58: `full` **+30.8px** appear (`panel` **-168.8px**, `spoils` **-210.1px**) | `_fullBox` clips and animates height, margin, and opacity smoothly. |
| Normal ↔ gear exchange page change | `staged-exchange-enter` f62/c63 & `staged-exchange-exit` f85/c86: `row0`–`row3` **516.8–517.7px** wrap jump; `held` **321.7px** appear/disappear; `gil`/`items` **261.9–285.6px** snap; `gear` **174.0px** shift | `_apRows` locks height and smoothly animates height while cross-fading opacity (`1 → 0 → 1`) across the compact 2-column swap (deferring member updates until the opacity=0 midpoint). `_heldColumn` sits at index 0 of `_spoils` and expands in place from the left (`dx = 0`) as `_gilSection`/`_itemsColumn` collapse rightward and `_gearColumn` widens `1/3 → 1/2`; `_spoilsHeightAnim` animates total spoils height using measured title height; `.br-hint` `min-height: 44px` prevents Done/Back height jitter. |
| Counting number horizontal jitter | Variable-width text caused AP / Next / Lv / Party gil text to shift while counting | Lato fonts already have exact tabular digit advances (`1160/2000` em); paired with fixed widths in `ffxu-battle-results.uss` (`.br-level` 78px, `.br-next` 138px, `.br-ap-cell` 152px, `.br-party-value` min-width 112px right-aligned). |
| Close pop | `live` f73/c71: `panel` **534.4px** instant disappear | Closing fade smoothly drives root opacity (`PanelIn`) before hiding. |

## Media & Visual Verification (`.scratch/results-smooth/`, untracked)
All clips (60 fps, `--devsave=79 --battle=17,0,1`) and before/after contact sheets were generated and visually inspected:
- Live battle end clips: `.scratch/results-smooth/before-live.mp4` (76f/0skip), `.scratch/results-smooth/after-live.mp4` (204f/0skip)
- Staged transition clips: `.scratch/results-smooth/before-staged.mp4` (99f/0skip), `.scratch/results-smooth/after-staged.mp4` (244f/0skip)
- Rect logs: `.scratch/results-smooth/before-rects.csv` (220 pops), `.scratch/results-smooth/after-rects.csv` (0 pops)
- Side-by-side contact sheets (inspected):
  - `.scratch/results-smooth/contact-compare-live.png` — live member row joins & panel growth
  - `.scratch/results-smooth/contact-compare-dense.png` — dense 5–6 member join, mid-row leave, undense
  - `.scratch/results-smooth/contact-compare-spoils.png` — many/max spoils, 3D tray growth, gear-full banner
  - `.scratch/results-smooth/contact-compare-exchange.png` — normal ↔ gear-exchange column cross-fade & slide

## Per-Frame Step Numbers (`--selftest-results-smooth`, commit `cf268135e`)
Every element's per-frame move/resize/appear/disappear delta is checked against `5.75px` (1/8 of a 46px row) outside animations and against the active curve's analytical derivative bound during deliberate animations:
- **Before (baseline, Remastered, observe):** `frames=167 [live=75, staged=92], pops=220 [live=25, staged=195], maxStep=534.38px [live=534.38px, staged=517.68px, outsideAnim=534.38px]`
- **After (Remastered, 60 fps clip run):** **PASS** — `frames=407 [live=175, staged=232, settled=168], pops=0 [live=0, staged=0], maxStep=61.52px [live=8.79px, staged=61.52px, outsideAnim=0.88px, settled=0.88px]`
- **After (Remastered, uncapped `cf268135e`):** **PASS** — `frames=823 [live=196, staged=627, settled=460], pops=0 [live=0, staged=0], maxStep=36.91px [live=10.55px, staged=36.91px, outsideAnim=0.00px, settled=0.00px], worst='staged-exchange-enter f288 gil move/resize 36.9px', worstOutside='none'`
- **After (Classic, uncapped `cf268135e`):** **PASS** — `frames=1504 [live=583, staged=921, settled=923], pops=0 [live=0, staged=0], maxStep=62.50px [live=5.00px, staged=62.50px, outsideAnim=1.25px, settled=1.25px], worst='staged-exchange-enter f808 gil move/resize 62.5px', worstOutside='live f90 tray move/resize 1.3px'`

## Cost (Exclusive GPU on `x-left`, 1861×1024 Vulkan `AMD Radeon RX 5700 XT (RADV NAVI10)`, `--results-smooth-cost`, 3 rounds × 4s)

- **Before (`GPU during the run: others 0.5% on average, 1.1% at most (09:41:53 gnome-shell:1.1), over 28 samples; GPU busy 54% on average; shader clock 800-1455 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 28% at most`):**
  - **Settled (4290 frames):** `view-own` mean **0.074** / p95 **0.150** / p99 0.166 ms; `main-work` mean **1.904** / p95 **2.529** / p99 2.750 ms; `render` mean 0.758 / p95 0.954 ms; `gpu` mean 1.923 / p95 2.291 ms; `frame-gap` mean 2.798 / p95 3.210 ms; `own-alloc` **0.000 B/frame**.
  - **Animating (3882 frames):** `view-own` mean **0.141** / p95 **0.219** / p99 0.284 ms; `main-work` mean **2.078** / p95 **2.732** / p99 4.221 ms; `render` mean 0.790 / p95 0.991 ms; `gpu` mean 2.106 / p95 2.788 ms; `frame-gap` mean 3.093 / p95 3.503 ms; `own-alloc` **72.754 B/frame** (~282 KB total across 54 staged state swaps).
- **After (`GPU during the run: others 0.6% on average, 1.1% at most (10:01:20 gnome-shell:1.1), over 28 samples; GPU busy 51% on average; shader clock 800-1210 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`):**
  - **Settled (4394 frames):** `view-own` mean **0.073** / p95 **0.134** / p99 0.152 ms; `main-work` mean **1.889** / p95 **2.486** / p99 2.760 ms; `render` mean 0.740 / p95 0.927 ms; `gpu` mean 1.879 / p95 2.292 ms; `frame-gap` mean 2.732 / p95 3.106 ms; `own-alloc` **0.000 B/frame**.
  - **Animating (2251 frames):** `view-own` mean **0.198** / p95 **0.306** / p99 0.407 ms; `main-work` mean **4.385** / p95 **6.489** / p99 7.718 ms; `render` mean 0.829 / p95 1.023 ms; `gpu` mean 2.613 / p95 2.860 ms; `frame-gap` mean 5.334 / p95 7.204 ms; `own-alloc` **128.775 B/frame** (~290 KB total across the same 54 staged state swaps; 0 B/frame once settled).

Settled cost is unchanged/slightly faster (`0.073 ms` vs `0.074 ms`, `0.000 B/frame`, zero layout rebuilds). During continuous retargeting every 0.22s, `view-own` rises by only `+0.057 ms` mean (`0.198 ms`), while `main-work` rises from `2.078 ms` to `4.385 ms` because UI Toolkit's layout/mesh rebuild now runs every animated frame rather than sitting idle after a 1-frame snap (~187 fps uncapped, well under a 16.6 ms frame budget).

## Verification
- `tools/unity.sh check`: ok (`dotnet: 15 projects`, 0 errors).
- `tools/unity.sh test EditMode "BattleEnd|Results|Spoils|WonGear|BattleUi|AllocCounter"`: **200/200 PASSED** (includes 7 new `ResultsSmoothTests` covering curve easing, exact settlement, same- & opposite-direction retargeting, frame-drop clamping, derivative bounds, zero allocations, and stylesheet checks).
- Live on `x-left` (`cf268135e` synced to `/data/shared/ffxu-runs/results-smooth`):
  - `--selftest-results-smooth` Remastered: **PASS** (0 pops)
  - `--selftest-results-smooth` Classic: **PASS** (0 pops)
  - `--selftest-results-glass` Remastered: **PASS** (`capture=Overworld /map/bsil/bsil00/`)
  - `--selftest-results-glass` Classic: **PASS** (`capture=None`)
  - `--selftest-drops-3d`: **PASS** (`1280x720, firstOpen 20.290 ms`)
  - `tools/xleft.sh --host x-left sweep 7 18 45`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 (save 7: 9.299; save 18: 7.600; save 45: 9.199; median/worst 9.199/9.299).
- C# vs Lua: stayed in C# (`BattleEndView.cs` / `ResultsSizeAnimator.cs`) because the results screen is an engine-driven UI Toolkit view tightly coupled to `ResultsModel`, `CountFollow`, `SpoilsModelStage`, and `PcMenuBackdrop`, requiring zero-allocation 60 fps per-frame layout stepping.
- Cleanup: ran `clean --all` on `x-left` and `x-boss`; left only the cited MP4 clips, comparison contact sheets, CSVs, `STATE.md`, and `REPORT.md` in `.scratch/results-smooth/`.

## Owner Check
Win a battle with multiple party members (and, if carrying 200 pieces of gear, enter the gear exchange) and watch the results panel: each member row should grow smoothly from height 0 as they join without pushing the panel or spoils in a jump, AP/gil numbers should count cleanly without shifting horizontally, the spoils/3D tray should glide to their height, and entering/leaving gear exchange should cross-fade and slide with zero frame at the wrong size.
