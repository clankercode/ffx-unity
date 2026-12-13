ready d3ad0766b

# Lane B301 `cloister-shiva`: Macalania cloister skip after Seymour

## Cause
Owner report `2026-12-14_0045_mcyt05` (`snapshot.txt`: `room=239`, `story=1550`, `World.Battle=False`, `World.PlayerControl=True`, `Menus.BattleWindow=1`) hit **two independent blockers**:

1. **Class bug across all 6 cloisters (and CutsceneSkip):** `CutsceneSkip.HasBlockingMenu` checked `m.BattleWindow != 0` without gating on `s.World.Battle`. `Menus.BattleWindow` reads `BTL_WINDOW_OPEN`, a global battle-menu RAM word outside `g_SaveData` that FFX leaves non-zero when a battle ends. Every other runtime reader (`BattleMenuView.cs:327`, `BattleHudView.cs:126`, `BattleWinShortcut.cs:52`) already gates it on `World.Battle`. Fighting Seymour left `BattleWindow=1` on the field, permanently blocking `CloisterView.Tick` (and `CutsceneSkip`) for the rest of the process — while a fresh load of a post-Seymour save started with `BattleWindow=0` and worked.
2. **Macalania `done_story` / `w35 e4` bug:** `cloister.rs` and `CloisterSites.cs` set Macalania `done_story=1550` and first step `w35 e4`, mistaking `mcyt0500 w35 e4` (the ice-bridge collapse intro cutscene at `z=52`, which shatters tiles 8..11 and writes `story=1550` while the trial is still unsolved) for completion. Solving sets `save+0x486=1` without advancing `story`; exiting forward via `w44 e4` (`MapChange(106, 1)`) runs `mcyt0200 w35 e1` (`1545 <= story <= 1552`) and `w35 e11` writes **`1557`** → road `153`.

## Change & Class Covered
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/CutsceneSkip.cs`: gate `m.BattleWindow != 0` on `s.World.Battle` in `HasBlockingMenu`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Cloister/CloisterRules.cs`, `CloisterView.cs`: extract pure `CloisterRules.IsOfferUiBlocked(Snapshot, bool, bool)` so EditMode tests exercise the exact live UI gate (after battle, cutscene, name entry, blocking menus, F7).
- `native/ffx-unity-core/src/cloister.rs`, `unity/FFXUnity/Assets/FFXU/Runtime/Debug/TestHelper/CloisterSites.cs`: Macalania `unsolved_from=1542`, `done_story=1557`, `MACALANIA_STEPS=[w44 e4 (done_story: None)]` (matching Kilika/Bevelle direct exit-room pattern); `docs/upstream/ffx-wasm-cloister-skip.md` updated.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Cloister/CloisterSelfTest.cs`: add `storypt:`, `--cloister-win-battle` (waits for `BattleWindow != 0`), `BattleEnd`/NameEntry handling, repeating-map waypoint fix, and `btlWin` logging.
- **Audit (all 6 cloisters + all `Runtime/` `BattleWindow` readers):** stale `BattleWindow` affected **6/6 cloisters** before → **0/6** after; mid-trial intro story bump affected **1/6 cloisters** (Macalania `1545→1550`) before → **0/6** after.

## Cloister Entry-State Table
| Cloister | Room | Script | Unsolved window | Entry / mid-trial story states | Exit step | Skip end |
|---|---:|---|---|---|---|---|
| Besaid | 122 | `bsyt0100` | `0..164` | `154..163` unsolved; `>=164` done | `w30 e5` (`164`) | room `103`, story `164` |
| Kilika | 108 | `klyt1000` | `0..344` | `338..343` unsolved; `>=344` done | `w37 e4` (→ `45`) | room `45`, `klyt1100` writes `344` |
| Djose | 214 | `djyt0600` | `0..998` | entry bumps `<995→995` (still `<998`); `>=998` done | `w6 e6` (`998`), `w66 e4` | room `90`, story `998` |
| Macalania | 239 | `mcyt0500` | `1542..1557` | way-in `1530` solved; after Shiva `1545` & after `w35 e4` bridge collapse `1550` both unsolved; `>=1557` done | `w44 e4` (→ `106`) | room `106`, `mcyt0200 w35 e11` writes `1557` |
| Bevelle | 306 | `bvyt1100` | `0..2145` | `2135..2144` unsolved; `>=2145` done | `w56 e4` (→ `226`) | room `226`, `bvyt1200` writes `2145` |
| Zanarkand | 320 | `dome0700` | `0..2775` | `2760..2774` unsolved; `>=2775` done | `w39 e46` (`2775`), `w33 e2` | room `318`, story `2785` |

## Pictures (visually inspected)
- Pre-Seymour (`devsave 57`) → Seymour (`btlWin=1`) → Shiva → `239` (`story=1545`, `btlWin=1`):
  - `.scratch/cloister-shiva/shots/preseymour-1545/panel.png` (offer panel visible in `mcyt05` with `btlWin=1`)
  - `.scratch/cloister-shiva/shots/preseymour-1545/end.png` (`Prize taken: Luck Sphere · Trial skipped` + `Luck Sphere` toast)
  - `.scratch/cloister-shiva/shots/preseymour-1545/linger-end.png` (landed in Great Hall `106` with Guado guards waiting)
- Same path + ice-bridge collapse (`storypt:0;0;60`, `story=1550`, `btlWin=1` — exact owner report state):
  - `.scratch/cloister-shiva/shots/preseymour-1550/panel.png` (offer panel visible at shattered bridge)
  - `.scratch/cloister-shiva/shots/preseymour-1550/end.png` (`Prize taken: Luck Sphere · Trial skipped` + `Luck Sphere` toast)
  - `.scratch/cloister-shiva/shots/preseymour-1550/linger-end.png` (landed in Great Hall `106`)

## Checks, Mutation Proof, Cost & Sweep
- `tools/native.sh test linux cloister`: **24 passed, 0 failed**. `tools/native.sh clippy`: **0 warnings**.
- `tools/unity.sh check`: `FFXU compile ok`. `tools/unity.sh test EditMode "CloisterSkipTests|CutsceneSkipTests|TestHelperTests"`: **44/44 passed**. `python3 -I tools/check-privacy.py`: `privacy: clean`.
- **Mutation proof:**
  - M1 (`cloister.rs` `done_story: 1557→1550`): native rc=101; failed `all_six_cloisters_entry_state_table`, `macalania_skips_from_both_1545_and_1550_via_great_hall_exit`, `macalania_way_in_is_not_unfinished_and_way_out_is`, `room_table_has_all_six_cloisters_and_exact_steps`.
  - M2+M3 (`CutsceneSkip.cs` drop `s.World.Battle &&` + `CloisterSites.cs` Macalania `1557/0→1550/1550`): EditMode rc=8 (39/44 passed, 5 failed: `OfferShowsAfterBattleWithStaleBattleWindowAcrossAllSixCloisters`, `OfferFollowsLiveStateAcrossCutsceneNameEntryMenuAndF7`, `StaleBattleWindowOnFieldDoesNotBlockSkipOrMenus`, `MacalaniaIsUnsolvedOnlyOnTheWayOut`, `TheSixCloistersMatchTheSkipsTable`).
- **Live runs (`d3ad0766b`, `x-boss` & `x-left`):**
  - `devsave 57` → `1545` (`btlWin=1`) `prize`: PASS (`239→106`, `bits 0x07→0x0f`, `roomFlag=True`, `items 39→40`).
  - `devsave 57` → `1550` (`btlWin=1`, post-bridge collapse) `prize`: PASS (`239→106`, `bits 0x07→0x0f`, `roomFlag=True`, `items 39→40`).
  - `devsave 57` way-in `1530` `none`: PASS (`no offer shown in room 239 (story 1530, unfinished=False)`).
  - `devsave 58` Macalania `prize` (`x-left`) & `manual` (`x-boss`): PASS.
  - `devsave 18` Kilika `skip` (`x-boss`): PASS (`108→45`, `story 340→340`, `bits 0x01`, `fallback=False`).
  - Note: `--selftest-cloister-manual --devsave=7 --cloister-site=macalania` fails at Besaid Beach `field-ready` (`map=70`, before any cloister warp) on 4 pre-existing hidden focusable `ScrollerSlider` controls in `FFXU game UI` (unrelated to B301).
- **Cost:** zero added allocations/work; one boolean short-circuit (`s.World.Battle &&`) in `HasBlockingMenu`.
- **Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloister-shiva tools/xleft.sh sweep 7 15 27`):** **3/3 PASS**, 3 exact map/update matches, median/worst mean RGB diff `6.893 / 9.334`.
- **Lua / scripting:** N/A (internal C#/Rust offer-gating and native room-table fix; no mod API surface added).

## Owner-Check Text
- **Macalania Cloister skip after Seymour & Shiva (`2026-12-14_0045_mcyt05`):** Load a save before the Seymour fight in Macalania Temple, fight Seymour, name Shiva, and walk out into Macalania's Cloister of Trials. Confirm the "Cloister of Trials" skip prompt appears both right at the entrance (`story 1545`) and after walking onto the ice bridge so it shatters (`story 1550`). Choose "Skip it + Destruction Sphere" and verify you receive the Luck Sphere and land at the top of the Great Hall stairs with the Guado escape scene ready; also verify no prompt appears on the way *in* before Seymour.

## `.scratch/cloister-shiva/` Inventory
- `PROMPT.md`, `STATE.md`, `REPORT.md`
- `shots/preseymour-1545/{panel,end,linger-end}.png`
- `shots/preseymour-1550/{panel,end,linger-end}.png`
