review aeon-tutorial: land with follow-ups
e60fc21f

# Review: B196 aeon-tutorial

Reviewed branch `lane/aeon-tutorial` (base `dc268f9a`, merged `ffxu-dev` `4ae96130` at `38e6346f`; dry-run `git merge-tree` against `a5c4499b` B195 is conflict-free).

## Findings and fixes

1. **High — Native reader bounds, sentinel rows (`0x0000` in Customize), window ctrl validation, missing `SUMMON_WINDOW` (`FocusAeonList`), `GrowMask`, and lists > 64 rows** (`23688156`):
   - `native/ffx-unity-core/src/extra_menus.rs:254` (`table_record`): did not bounds-check `index` against segment 0's record count or check `stride == 8`, risking out-of-bounds reads into kernel memory. Fixed to check `stride == 8`, `last_id >= first_id`, and `index < count`.
   - `native/ffx-unity-core/src/extra_menus.rs:270` (`item_rows`) and `Runtime/UI/FieldMenu/ExtraMenuPages.cs:223`: did not filter empty growth slots (`kind == 0`) or Customize's missing-item sentinel (`0xff11_0000`, `id = 0, kind = 0x11`), which rendered a live **`0x0000`** row in `guad00` Customize after customizing Firestrike (and looked up record 0 on zero growth slots). Fixed in both native (`item_rows`) and C# (`AeonsPage`/`CustomizePage`).
   - `native/ffx-unity-core/src/extra_menus.rs:342-343`: `KAIZOU_WINDOW`, `KAIZOU_LIST_WINDOW` and `SUB_CMD_WINDOW` did not verify their `+0xc` control callback pointer, allowing recycled windows (such as yes/no prompts) to spoof an open list. Fixed with `CTRL_KAIZOU` (`0x008d_5830`), `CTRL_KAIZOU_LIST` (`0x008d_5810`), `CTRL_SUB_CMD` (`0x008e_3880`), and `CTRL_SUMMON` (`0x008c_ced0`).
   - `native/ffx-unity-core/src/extra_menus.rs:323-338`, `ExtraMenusState.cs`, `ExtraMenuPages.cs:104-189`: `pick_slot` picks up normal (non-tutorial) Triangle › Aeons and Customize menus as well as tutorials, yet `read_aeons` never read `SUMMON_WINDOW` (`0x0186_a5a0`), so picking an aeon (`TkMenuCtrlSummon` state 13, including the `"then select an aeon."` step of Belgemine's tutorial) showed the command bar instead of the aeons list, and `FocusAeonStats` ignored `GrowMask` (`0x0186_a600`). Added `FOCUS_AEON_LIST = 7` (lists owned aeons with HP/MP and active command in title) and wired `GrowMask` into `rows.Enabled` for `FocusAeonStats`.
   - `native/ffx-unity-core/src/extra_menus.rs:289-339, 419-439`, `native/include/ffx_unity_extra_menus.h:37`, `ExtraMenusState.cs:108`: lists over 64 entries (up to 178 gear pieces or ~118 Customize abilities) truncated at index 63 with out-of-range cursor. Added `row_base: u16` at unused header offset `100..102` (keeping v1 1512-byte wire size) to window around `first`/`cursor`.
2. **High — Tutorial skip (and default-on Auto-Skip) kept skipping voiced post-tutorial story cutscenes** (`4e200c45`):
   - `Runtime/UI/PauseView.cs:490` (`SkipTutorial`) and `Runtime/UI/CutsceneSkip.cs:250, 464`: `SkipTutorial` started a normal `CutsceneSkip`, which stayed at 8× speed after slot `0x16` cleared and skipped Belgemine's post-tutorial dialogue in `genk00` and Rikku's post-Customize scene in `guad00`. Added `tutorialOnly` mode and `StopReason.TutorialEnd` so `SkipTutorial` stops as soon as the tutorial closes, restoring player speed and leaving post-tutorial story dialogue untouched (`Ctrl+Shift+Right` keeps full cutscene skip). Also clears `PcMenuRouting.CancelScan` alongside `ConfirmScan` on movie/control transitions.
3. **Medium — Per-frame GC allocation in `SkipTutorialButton.LateUpdate` and hardcoded `"End"` key label** (`fa1a1fb2`):
   - `Runtime/UI/SkipTutorialButton.cs:113, 181`: passing method group `AutoSetting` as `Func<bool>` allocated a delegate every frame in C# 9 even when no tutorial was open, and the button text hardcoded `(End / L3)` instead of reflecting `FfxuAction.SkipMovie` rebinds. Cached `AutoSettingGetter`, early-returned while hidden (0 B/frame verified via `Allocations.Least`), and formatted the label dynamically from `FfxuKeys.KeyOf(FfxuAction.SkipMovie)`.
4. **Medium — `FieldMenuPage` bottom overflow on 1280×720** (`34bacb16`):
   - `Runtime/UI/FieldMenu/FieldMenuPage.cs:79, 114, 197-207`: `_panel` sits at `top: 12%`, but `FitList` assumed `41px` rows and `100px` chrome without accounting for ~48px CJK rows or 2–3 lines of help + tutorial copy, clipping row 10 of Aeons and rows 11–12 of Customize off the bottom of a 1280×720 screen. Capped `_panel.style.maxHeight = 84%`, updated `RowLinePixels = 48f`, and reserved multi-line copy height.
5. **Self-test enhancements** (`3fdfad95`, `e60fc21f`):
   - `Runtime/SelfTests/TutorialSelfTest.cs`: added `--tutorial-skip-after=S` (mid-tutorial/submenu skip), `--tutorial-ui-scale=80..130`, `mainCursor`/`Weapon`/`Armour`/`WeaponGear`/`OverdriveMode` in `STATE`, post-close `!ui.Pause.Skipping` assertion, and `GC Allocated In Frame` probe in `MeasureCost`.

## Census, game-data verification, and controls

- **Tutorial table `0x00c5a868` (verified read-only from `FFX.exe`):**
  - Entry 0 (`slot 0x7`, unused), Entry 1 (`slot 0x13` Sphere Grid, `cdsp00`, B32 `SphereGridView`), Entry 2 (`slot 0x13`, unused), Entry 3 (`slot 0x9` Customize, `guad00`, `CustomizePage`), Entry 4 (`slot 0x7` Aeons Abilities / Summoner's Soul, `genk00`/`lmyt01`, `AeonsPage`), **Entry 5 (`slot 0x7` Aeons Attributes / Aeon's Soul, `nagi00`/`lmyt01`/`dbg_nagi00`, `AeonsPage`)**, **Entry 6 (`slot 0x15` Overdrive, unused in story scripts — and `OverdrivePage` B162 already covers slot `0x15` at `FieldMenuView` Order 7, ahead of `TutorialPage` Order 11)**. (`REPORT.md` misattributed entry 5 to Overdrive; Overdrive does not fall back to `TutorialPage`, and `TutorialPage` cleanly handles the `0x400000` transition frames and any unmapped slot.)
  - Probed devsave 82 (`nagi00`, story 2400): Belgemine (`m250`) is not spawned at that story point, so entry 5 was not reached live; `FocusAeonStats` + `GrowMask` are covered by unit and EditMode tests.
- **Game-data match (`upstream/ffx-rust/crates/ffx-menu/src/tk.rs`):** verified all globals, window callbacks, `STAT_TABLE` (`0x00c5a608`), `build_grow_rows`, `build_kaizou_rows`, `TkMenuCtrlSummon`, `TkMenuCtrlKaizou`, and `TkMenuCtrlTuto` (which copies all `0x68c0` bytes of `g_SaveData` to `0x0186ac60` on entry and restores them verbatim on exit). Verified live across two aeons (Valefor 725/24, Ifrit 857/23), growth rows (`NulBlaze` Bomb Fragment ×2, `Fire (learnt)` ×1, `Fira` Bomb Core ×2 → learnt), and Customize steps (13-item gear list, `Firestrike`/`Lightningstrike`/`Icestrike` ×4, post-customize removal of `Firestrike` with zero `0x0000` sentinel, and `Baroque Sword` → `Flametongue`).
- **Controls / B54 conflicts:** `End` (`FfxuAction.SkipMovie`, `FfxuKeys.cs:82`) refuses gameplay/booster keys and never overlaps with movies; `L3` (`PadLeftStick`) is only used in Free Camera (`CameraModes.cs:554`) and Battle (`BattleCameraBar.cs:243`), neither active during a story tutorial.
- **IL2CPP / hot path:** no reflection, no capturing lambdas on the hot path, zero native reads/locks when closed, 0 B/frame when `SkipTutorialButton` is idle.

## Pictures and live results

All review screenshots are in `.scratch/aeon-tutorial/review-shots/` (verified visually: no blank frames, no bottom overflow at 720p or 3440×1440, both looks, UI scale 0.8 and 1.0, English and Japanese, zero `0x0000` sentinel rows).

| Tutorial | Mode | Look | Res / UI scale | Lang / Speed | Closed after | LastStop | Blank | STATE hash | Shots |
|---|---|---|---|---|---|---|---|---|---|
| Aeons (`genk00`, save 47) | play | Remastered | 1280×720 / 1.0 | EN / ×1 | 30.8 s (89 steps) | None | 0 | `6659f7214a7f` | `review-shots/aeons-play-rem-720-en/` |
| Aeons | mid-skip (12 s, growth submenu) | Classic | 1280×720 / 1.0 | JP / ×2 | 17.1 s (90 steps) | `TutorialEnd` | 0 | `6659f7214a7f` | `review-shots/aeons-midskip-cls-720-jp/` |
| Aeons | auto (`--tutorial-skip=on`) | Remastered | 3440×1440 / 0.8 | EN / ×1 | 17.4 s (85 steps) | `TutorialEnd` | 0 | `6659f7214a7f` | `review-shots/aeons-auto-rem-3440-u80/` |
| Aeons | play | Classic | 3440×1440 / 0.8 | EN / ×1 | 34.2 s (83 steps) | None | 0 | `6659f7214a7f` | `review-shots/aeons-play-cls-3440-u80-en/` |
| Aeons | skip (start) | Classic | 3440×1440 / 1.0 | EN / ×1 | 17.2 s (87 steps) | `TutorialEnd` | 0 | `6659f7214a7f` | `review-shots/aeons-skip-cls-3440-u100-en/` |
| Customize (`guad00`, save 49) | play | Remastered | 1280×720 / 1.0 | EN / ×1 | 31.0 s (95 steps) | None | 0 | `a4cd430e9aa5` | `review-shots/cust-play-rem-720-en/` |
| Customize | play | Classic | 1280×720 / 1.0 | JP / ×1 | 39.2 s (94 steps) | None | 0 | `a4cd430e9aa5` | `review-shots/cust-play-cls-720-jp/` |
| Customize | mid-skip (12 s, abilities submenu) | Classic | 3440×1440 / 0.8 | JP / ×2 | 19.6 s (97 steps) | `TutorialEnd` | 0 | `a4cd430e9aa5` | `review-shots/cust-midskip-cls-3440-u80-jp/` |
| Customize | auto (`--tutorial-skip=on`) | Remastered | 3440×1440 / 1.0 | EN / ×1 | 18.7 s (95 steps) | `TutorialEnd` | 0 | `a4cd430e9aa5` | `review-shots/cust-auto-rem-3440-u100-en/` |

## Cost (x-left `--exclusive`, 1861×1024 Vulkan, `--tutorial-cost=4`)

- **Remastered** (`20261210-072220-1804568.log`): `GPU during the run: others 0.5% on average, 1.1% at most (07:22:25 gnome-shell:1.1), over 58 samples; GPU busy 58% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 35% at most`
- **Classic** (`20261210-072442-1804567.log`): `GPU during the run: others 0.7% on average, 1.3% at most (07:24:48 gnome-shell:1.3), over 57 samples; GPU busy 23% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 29% at most`

| Look | Window | Main-thread work (mean / p95) | Render thread (mean / p95) | GPU (mean / p95) | Frame gap (mean / p95) | Page renders / mean |
|---|---|---|---|---|---|---|
| Remastered | field (`pageOpen=False`) | 2.486 / 3.609 ms | 1.252 / 1.705 ms | 3.192 / 4.915 ms | 4.527 / 5.396 ms | 0 / 0.0000 ms |
| Remastered | tutorial (Aeons page) | 2.638 / 3.897 ms | 1.302 / 1.767 ms | 3.033 / 3.675 ms | 4.237 / 5.061 ms | 300 / 0.0348 ms |
| Classic | field (`pageOpen=False`) | 1.980 / 2.955 ms | 0.552 / 0.746 ms | 1.346 / 1.366 ms | 3.164 / 3.844 ms | 0 / 0.0000 ms |
| Classic | tutorial (Aeons page) | 2.042 / 2.956 ms | 0.596 / 0.780 ms | 1.701 / 1.747 ms | 2.797 / 3.400 ms | 299 / 0.0333 ms |

GC per frame: `GC Allocated In Frame` is unavailable in non-Development release players (`n/a`); `Allocations.Least` EditMode tests verify **0 B/frame** for `SkipTutorialButton.Controller.Tick` (idle) and `CutsceneSkip.Tick` (steady state), and `ExtraMenuPage` executes 0 renders when closed.

## Checks

- `tools/native.sh clippy`: clean (0 warnings)
- `tools/native.sh test`: **483 passed / 0 failed / 3 ignored** (476 unit + 7 integration, +3 new `extra_menus` tests; game-gated tests ran with 0 skipped)
- `tools/native.sh build linux && tools/native.sh install-unity linux`: ok (`nm -D` confirmed `ffxu_extra_menus_state`)
- `tools/unity.sh check`: `FFXU compile ok`
- `tools/unity.sh test EditMode "Tutorial|CutsceneSkip|SphereGrid|FieldMenu|Message|Controls|UserSettings"`: **194/194 passed** (+5 new review tests in `TutorialPagesTests`)
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS, 3 exact map/update matches**, median / worst mean RGB diff **6.897 / 9.250** (save 7: 9.25, save 15: 6.897, save 27: 6.681)
- `python3 -I tools/check-privacy.py`: `privacy: clean`
- Cleaned remote run folders on both `x-left` and `x-boss` (`clean --all`).

## Owner check (try in the next build)

"Story tutorials (Aeons and Customize): Belgemine's Moonflow aeon tutorial and Guadosalam's Customize tutorial now draw FFXU's Aeons and Customize pages in both Remastered and Classic looks instead of a black screen (including at 3440×1440 / 80% UI scale and 1280×720), and normal Triangle › Aeons and Customize use the same pages. Settings › Game › Story tutorials is **Skip** by default (auto-skips each story tutorial as it opens and stops as soon as the tutorial ends, leaving post-tutorial voiced dialogue intact). Set it to **Show** to watch a tutorial and use the lower-left **Skip tutorial (End / L3)** button (or End / pad L3) at any step."

## Follow-ups

- **Aeon Attributes (`nagi00`, entry 5) sphere cost display & live save:** `FocusAeonStats` shows the ten stats and greys out non-growable rows via `GrowMask`, but does not yet show the highlighted stat's sphere item & cost (`MenuSummon_GrowInfo`), and no devsave in the current set reaches Belgemine in Calm Lands.
- **Full styled Aeons & Customize pages + Lua API:** these pages use the plain `FieldMenuPage` layout; dedicated B150-style pages (with aeon preview/status details, gear ability slots, and `ExtraMenusState` Lua exposure) can build on the same `ffxu_extra_menus_state` reader.
- **Instant tutorial abort (optional):** skipping a tutorial runs the game's scripted dummy-controller playback at 8× (~15–19 s instead of ~31–39 s) so `TkMenuCtrlTuto` restores `g_SaveData` cleanly; an instant abort would need upstream/safe controller fast-exit research.
