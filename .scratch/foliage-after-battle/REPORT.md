# Lane B427 `foliage-after-battle` Report

## Changes & Why
- **`a0a2ffd6b`** (`lane(foliage-after-battle): keep field foliage parked across battles`): `StateView3D.ShowMap` parked the pre-battle map while `FoliageRuntime` tore down on `/btlmap/`. On `bsil07` return, temporarily hidden terrain bypassed `ShouldDeferForVisibility`, releasing the hold with 0 grass/cover/moss and popping in 53,404 blades / 14,390 cover / 70 moss over 38 uncovered frames.
- **Brief 1:** Repro on devsave 10→`bsil07` (`--foliage-jump=69,2 --battle=6,0,2`) and devsave 15 `klyt00` (`--battle=3,0,0`) with `--foliage-legacy-battle-rebuild --no-foliage-hold` failed (`uncovNotReady=44f`/`31f`, `first3PassDelta=0`, `minUncov=0`).
- **Brief 2:** Exposed `StateView3D.ParkedMapLevel/ParkedMapParts`; `FoliageBattlePark` (`FoliageRevealHold.cs`) parks ready field foliage/grass/flora/moss/path-relief across `/btlmap/` (Classic materials restored while parked, 0 battle draws, frame-0 resume on `win`/`flee`/`auto`). Non-parked returns (`retry`, evicted maps) rebuild under `resultsCovering` hold, `FoliageRevealHold.Reset()`, and `FloraVisibilityGate.ShouldSettlePartialVisibility` (0.12 s).
- **Brief 3:** Added `--foliage-after-battle=win|flee|auto|retry|all`, `--foliage-battle-cost`, `--foliage-legacy-battle-rebuild` (`FoliageSelfTest.cs`), EditMode tests (`FoliageRevealHoldTests.cs`, `FloraTests.cs`), docs (`Runtime/Look/Foliage/README.md`, `docs/dev-tools.md`).

## Checks & Live Runs
- `unity.sh check`: ok; `build linux64`: 0 errors; `check-privacy.py`: clean.
- EditMode (`Foliage|Flora|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`): **139 passed, 0 failed**.
- Sweep `7 15 27` (`x-left`): **3/3 PASS** (`7`: 9.181, `15`: 6.891, `27`: 6.681; median 6.891).
- Live (`x-boss --headless`, `bsil07` & `klyt00`, `win,flee,auto,retry`): **PASS** (0 log errors; `win/flee/auto`: `parkedInBattle=True`, `setupFrames=0`, `uncovNotReady=0f`, `first3PassDelta=3`; `retry`: covered rebuild, `uncovNotReady=0f`, `first3PassDelta=3`).
- Battle cost (`x-left --exclusive`, Vulkan, `1861x1024`, `bsil07`, 8 s):
  - **Kept (PASS):** main-work 3.403 ms (p95 4.754/p99 5.229), render 1.432 (1.826/2.118), GPU 3.499 (3.747/4.080), gap 5.15 (p95 6.25), alloc 352.1 MB, RTs 41. `GPU during the run: others 0.6% on average, 1.2% at most (03:09:44 gnome-shell:1.2), over 13 samples; GPU busy 44% on average; shader clock 800-920 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 36% at most`
  - **Legacy (expected FAIL; 482 ms hold/74 setup frames):** main-work 3.290 ms (4.690/5.535), render 1.516 (1.859/2.206), GPU 3.567 (3.898/4.241), gap 5.31 (6.33), alloc 346.6 MB, RTs 39. `GPU during the run: others 0.6% on average, 1.1% at most (03:10:46 gnome-shell:1.1), over 12 samples; GPU busy 38% on average; shader clock 800-940 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 23% at most`
  - **Delta:** render -0.084 ms, GPU -0.068 ms (0 draw cost), +5.5 MB alloc, +2 RTs.
- Stills (`.scratch/foliage-after-battle/stills/`): `before-bsil07-win-strip.png`, `after-bsil07-win-strip.png`, `after-bsil07-auto-strip.png`, `after-bsil07-retry-strip.png`, `before-klyt00-win-strip.png`, `after-klyt00-win-strip.png`.

## Notes & Follow-ups
- **Lua:** Stayed in C# (URP mesh/material/GPU-buffer lifecycle).
- **Leftovers:** `.scratch/foliage-after-battle/` holds `PROMPT.md`, `REPORT.md`, 6 stills (6.8 MB); remote runs cleaned (`xleft.sh clean --all`).
- **Limits:** `retry` uses field `SavesTestHook(1)` (field-only native hook); multi-arena battles evicting `_parked` rebuild under reveal hold.
