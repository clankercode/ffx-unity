land
reviewed head 4b8bdd4b2

# Independent Review: B389 `blitz-tech-menu`

Reviewed lane `lane/blitz-tech-menu` starting from implementer baseline `7ec3008ed` (report `ec75d760f`), merged `ffxu-dev`, audited native/ABI/C#/USS/tests/live behavior, fixed 4 bugs + expanded live self-test coverage across 5 commits, and re-verified on `x-left` (Vulkan, `--exclusive`) and `sweep 7 15 27`.

## Merge & Review Commits

| Commit | Summary |
| --- | --- |
| `4117bb329` | `Merge branch 'ffxu-dev' into lane/blitz-tech-menu` (48 commits, including `AllocationWindowsRuleTests` and `UiOrderTests`) |
| `abfdf9f02` | `lane(blitz-tech-menu): wrap TryWindowRect doc comment under 120 chars` |
| `24a88606a` | `lane(blitz-tech-menu): ring-wrap mouse walks on 32-cell tech grid` |
| `a64abb8d6` | `lane(blitz-tech-menu): sync Classic footer to window 4 and fix learned count` |
| `f0ca7c6c0` | `lane(blitz-tech-menu): scope HiddenMessageMask to active window 4 in bltz` |
| `4b8bdd4b2` | `lane(blitz-tech-menu): expand live Set Techs self-test coverage` |

## Findings & Fixes

1. **`MessageView.cs` line length violation (fixed in `abfdf9f02`)**
   - **Finding**: `MessageView.cs:1877` (`TryWindowRect` doc comment) was 128 characters, failing the existing EditMode guard test `FFXU.Tests.MessagePagesTests.MessageViewHasNoLinesOver120Characters`.
   - **Failing test before fix**: `MessagePagesTests.MessageViewHasNoLinesOver120Characters` failed (`L1877 (128)`).
   - **Fix**: Wrapped the doc comment under 120 chars. Guard test now passes.

2. **Mouse clicks on distant cells (`Drop Tech`, `Next Page`, far columns) timed out at 1× speed (fixed in `24a88606a`)**
   - **Finding**: `bltz0200`'s window 4 wraps its 32-choice cursor (`0..31`) in `TOFuncPadMessageSelect` (`0x008b64e0`), but `MenuList` walked linearly (`0 -> 31` = 31 taps = ~5.2 s at 1×) and aborted after a hard 2 s wall timeout (`now - _lastRequest > 2`), causing clicks on `Next Page` (31), `Drop Tech` (30), or distant cells to abort before reaching the target. Additionally, `BlitzTechMenu.RenderCore` skipped `_grid.Present` when only `_pick.Opening` (`scope`) changed.
   - **Failing test before fix**: `BlitzTechMenuTests.WrapWalkTakesShortestRingPathAndAllowsProgressPastTwoSeconds` failed before fix (`WrapDistance(0, 32)` returned 31 instead of 1).
   - **Fix**: Added `CursorIntent.NextWrap` / `WrapDistance`, `MenuList.RingWrap` with progress-based timeout `WalkTimedOut(now, lastRequest, lastProgress, ringWrap)` plus wrong-way/stall aborts, enabled `_grid.RingWrap = true; _grid.Total = 32` and `_lastScope` change check in `BlitzTechMenu.cs`, and wired `Rows.RingWrap` on grid windows in `MessageView.cs`. Verified live on `x-left`: clicking `Next Page` (31) from cursor 2 ring-wrapped Up and opened Page 2 cleanly, and clicking `Drop Tech` (30) ring-wrapped cleanly.

3. **Classic footer misaligned after live F7 look switch, learned count omitted pre-equipped story techs, and 5-slot footer `nowrap` clipping risk (fixed in `a64abb8d6`)**
   - **Finding**:
     - Visible in lane screenshots `029` & `031`: `footer=(73,718,1455x58)` vs `w4=(87,249,1505x459)`. On F7 switch to Classic, `TryWindowRect(4)` returned false on the switch frame before UI Toolkit laid out Window 4, and `Cover()` never re-queried it; `PlaceClassicFooter()` also mutated inline styles every update.
     - `BlitzTechMenuState.LearnedCount()` only counted bits in `v10`/`v11`, omitting pre-equipped story techs whose `v10` bit is clear (Tidus's `Sphere Shot` at Luca halftime), so the header showed `1 learned` when 2 techs were visibly learned/equipped.
     - `.blitz-tech-set-list` had `white-space: nowrap; overflow: hidden; text-overflow: ellipsis;`, which could clip slots 4–5 on narrow viewports for a 5-slot player.
   - **Failing tests before fix**: `BlitzTechMenuTests.LearnedCountIncludesPreEquippedTechWhenLearnedBitIsClear` failed (`Expected: 2, But was: 1`); `BlitzTechMenuTests.ClassicFooterRealignsWhenWindow4RectBecomesAvailableAfterLookSwitch` failed (`Expected: 87.0f +/- 1.0f, But was: 57.5999756f`). Also added `SteadyStateRenderAndCoverAllocateZeroBytesInBothLooks` (`Allocations.LeastBytes`, 0 B/frame in both Remastered and Classic).
   - **Fix**: Added `SyncClassicWindow4Anchor()` called from `Cover()` with `_lastClassicPlacedRect` caching in `BlitzTechMenu.cs`; updated `LearnedCount()` and key-tech learned coloring to include `IsEquipped(id)`; changed `.blitz-tech-set-list` to `white-space: normal` in `ffxu.uss`. Live Classic alignment verified to 1 px on GPU (`footer=(88,714,1505x58)` vs `w4=(87,249,1505x459)` at 16:9; `footer=(360,714,1505x58)` vs `w4=(359,249,1505x459)` at 21:9).

4. **`HiddenMessageMask` stayed non-zero during window 4 close fade and was not gated by snapshot room/battle state (fixed in `f0ca7c6c0`)**
   - **Finding**: `Ui.cs` called the 4-arg `HiddenMessageMask` without checking `Snapshot` (battle, non-blitz event, or window 4 `State == 3` close fade). During window 4's close fade (`State == 3`), `blitz.window_msg[4]` still held 33/34 while window 0 (`msg 22..26` slot list) was reopening, keeping windows 0/1/4/5 hidden until window 4 finished fading. `BlitzTechMenu.Hide()` also did not clear `_lastSnap`.
   - **Failing test before fix**: `BlitzTechMenuTests.HiddenMessageMaskClearsOutsideBlitzInBattleAndWhenWindow4IsClosing` failed on `State == 3`.
   - **Fix**: Added `HasActiveWindow4(Snapshot?)` (requiring `Window == 4 && (State == 1 || State == 2)`) and 5-arg `HiddenMessageMask(blitz, menu, snap, classic, blocked)`, wired into both `Ui.cs` call sites, and cleared `_lastSnap` in `Hide()`.

5. **Expanded live Set Techs self-test coverage (`4b8bdd4b2`)**
   - Expanded `--blitz-tech-menu` (`BlitzSelfTest.Menus.cs` + read-only test hook `BlitzRadar.TechMenuOverrideForTest` + `BlitzTechMenu.GridRowElement`) to verify live on `x-left`: 1× keyboard Down/Up + fast double-press, 4× keyboard fast double-press, virtual gamepad D-pad Down/Up, mouse hover cell 2, ring-wrap mouse click `Next Page` -> Page 2 shots -> `Previous Page`, Confirm on unlearned cell 4, exact click on cell 0 (`Jecht Shot`), ring-wrap click on `Drop Tech`, `HiddenMessageMask == 0` and Window 0 restoration on leaving, Classic footer GPU alignment assertion, 1-slot & 5-slot screenshots across both looks and both aspect ratios, and 1× `--blitz-cost=6`.

## Audit Verification

### 1. Read-Only Native Reader & Game Cursor / Confirm Behavior
- **Read-only verified**: `native/ffx-unity-core/src/blitz_tech_menu.rs` reads guest memory strictly through the read-only `Source` trait, performs zero writes, and uses zero heap allocations (`Copy` struct + fixed `[u8; 172]` wire buffer).
- **Variable & bit-index audit against shipped `bltz0200.ebp` (read-only) and `ffx-rust`**:
  - All 14 `bltz0200` variable descriptors verified (`v10`, `v11`, `v15`, `v16`, `v60`, `v61`, `v74`, `v75`, `v81`, `v85`, `v86`, `v87`, `v118`, `v120`), matching storage, types, lengths, and bit indexing (`1 << id` for `1..=30`, `1 << (id - 30)` for `31..=60`).
  - Passive HP cost tech IDs (`50, 52, 53, 54, 56, 57`) and `CurrentHp < (newCost - oldCost)` check verified directly against `bltz0200.ebp` (`0x1aeaf..0x1b079`).
  - Window 4 cursor offset verified against `upstream/ffx-rust/crates/ffx-system/src/tolib.rs:12592-12656` (`0x01868a90[w]`: `+2` cursor, `+4` first, `+5` end; Down/Right `+1`, Up/Left `-1`, wrapping `0..31`).
- **Confirm on unlearned / too-costly tech verified against `bltz0200.ebp` bytecode**:
  - Disassembly of `bltz0200.ebp` (`0x1adef..0x1b470`) confirms the game's exact Confirm rules:
    - Unlearned cell (`0x1b110` Page 1 / `0x1b42f` Page 2): writes `v15[player*5 + edit_slot] = 0` (clears slot) and exits grid back to Window 0.
    - Already-equipped cell (`v133 == 1`): leaves `v15` unchanged and exits grid.
    - Passive HP cost exceeds current HP (`v133 == 2`, `0x1b0b8`): plays buzzer SFX (`CALL 223(72)`), opens Window 3 msg 35 ("Not enough HP"), awaits confirm, leaves `v15` unchanged.
  - Because `BlitzTechMenu` passes `enabled: null, greyed: null` to `_grid.Present`, it never swallows or alters Confirm on any cell, and Window 3 is never masked in `HiddenMessageMask`. Confirmed live on `x-left`: clicking unlearned cell 4 (`Venom Shot`) executed the game's `0x1b110` path (`eq0=0, gridOpen=False, mask=0x0, menuMsg=22`), clicking cell 0 equipped `Jecht Shot` (`eq0=1`), and clicking `Drop Tech` cleared `eq0=0`.

### 2. Hidden Windows Scope
- `HiddenMessageMask(blitz, menu, snap, classic, blocked)` returns `0u` whenever: `blocked`, `snap.World.Battle`, `!MessageView.IsBlitzEvent(snap.World.Event)`, window 4 is absent or closing (`State != 1 && State != 2`), `!blitz.SetUp`, `blitz.MessageIn(4)` is not `33` or `34`, or `!menu.GridOpen`.
- Remastered hides `(1<<0)|(1<<1)|(1<<4)|(1<<5)` (keeping Window 3 tech description visible above the card); Classic hides `(1<<0)|(1<<5)` (keeping Windows 1, 3, and 4).
- Verified both in EditMode (`HiddenMessageMaskClearsOutsideBlitzInBattleAndWhenWindow4IsClosing`) and live on `x-left` (`mask=0x0` and Window 0 visibly restored on leaving via unlearned confirm, cell 0 pick, and `Drop Tech`).

### 3. ABI & Buffer Safety
- `native/include/ffx_unity_blitz.h` (`ffxu_blitz_tech_menu`, 172 bytes `"FXBT"` v1), `native/ffx-unity-core/src/abi/blitz.rs` (`const _: () = assert!(BYTES == 172)`), `FfxGame.Blitz.cs` (`BlitzTechMenuRecordBytes = 172`), `BlitzTechMenuState.cs` (`WireBytes = 172`), and `NativeExportsTests` (`dlopen`/`dlsym` reflection over all `[DllImport("ffx_unity_core")]` imports) all agree.
- Null game pointer, null output buffer, and short buffers (`cap < 172`) safely return `0` in `abi::blitz::tests::tech_menu_abi_refuses_null_and_short_buffers` and `BlitzTechMenuTests.DecodeRejectsBadMagicShortBufferAndClearsState`.
- Installed `unity/FFXUnity/Assets/FFXU/Plugins/Linux/x86_64/libffx_unity_core.so` and built player plugin export `0000000000c540b0 T ffxu_blitz_tech_menu`.

## Pictures Inspected

- **Owner report reference**: `/data/projects/ffx-unity/.scratch/owner-2026-12-15b/reports/2026-12-15_1523_bltz02/screenshot.png` — confirmed original overlap where `Current HP` / `Key Techniques` (window 5) sat across the middle of window 4's tech grid while window 0 bled out the lower-left.
- **Lane baseline shots** (`.scratch/blitz-tech-menu/shots/028..031`): confirmed Remastered card cleanly fixed overlap, and identified the Classic footer alignment bug (`footer=(73,718,1455x58)` vs `w4=(87,249,1505x459)` in `029`/`031`) and `1 learned` header count bug (`028`/`030`) that were fixed in `a64abb8d6`.
- **Review shots** (run `20261215-215005-582256`, `devsave=24`, Luca halftime `bltz0200`, saved in `.scratch/blitz-tech-menu/review-shots/`):
  1. `028-techmenu-p1-1slot-1280x720-remastered.png` (16:9, Page 1, 1-slot, Remastered): `card=(73,248,1455x446)` below Window 3 (`Jecht Shot / HP Cost: 120 SH +5 / Knocks away up to two opposing players.`), header `LF Tidus · Slot 1/1` | `Page 1 / 2 · 2 learned`, `▸ Jecht Shot 120 HP`, `Sphere Shot SET · 90 HP`, `Drop Tech` / `Next Page`, footer `Current HP 166`, `Set Techs: [1] Sphere Shot 90 HP`, `Key Techniques: Venom Tackle · Drain Tackle 2 · Anti-Venom 2`. Zero overlap.
  2. `029-techmenu-p1-1slot-1280x720-classic.png` (16:9, Page 1, 1-slot, Classic): Classic Window 4 (`87,249,1505x459`) + Window 1 + Window 3; windows 0/5 hidden; square white-rimmed Classic footer (`88,714,1505x58`) flush left and right with Window 4, 6 px below it.
  3. `030-techmenu-p1-1slot-1680x720-remastered.png` (21:9, Page 1, 1-slot, Remastered): Centered card (`323,248,1455x446`) cleanly below Window 3 (`813,65,250x191`), crisp layout, zero clipping.
  4. `031-techmenu-p1-1slot-1680x720-classic.png` (21:9, Page 1, 1-slot, Classic): Centered Window 4 (`359,249,1505x459`) with Classic footer (`360,714,1505x58`) flush to Window 4 on both edges.
  5. `032-techmenu-p2-1slot-1280x720-remastered.png` (16:9, Page 2, 1-slot, Remastered): Header `Page 2 / 2 · 2 learned`, cursor on cell 0 (empty `·`), Page 2 uncovered dashes (`--------`) matching game state, bottom-right button reads `Previous Page  ‹ Page 1`, footer intact.
  6. `033-techmenu-p2-1slot-1280x720-classic.png` (16:9, Page 2, 1-slot, Classic): Classic Page 2 Window 4 showing `Drop Tech` / `Previous Page` with aligned Classic footer (`88,714,1505x58`) underneath.
  7. `034-techmenu-p2-1slot-1680x720-remastered.png` (21:9, Page 2, 1-slot, Remastered): Centered Page 2 card (`323,248,1455x446`), `Previous Page ‹ Page 1`, clean footer.
  8. `035-techmenu-p2-1slot-1680x720-classic.png` (21:9, Page 2, 1-slot, Classic): Centered Page 2 Window 4 with aligned Classic footer (`360,714,1505x58`).
  9. `036-techmenu-p1-5slot-1280x720-remastered.png` (16:9, Page 1, 5-slot drill, Remastered): Header `LF Tidus · Slot 4/5` | `Page 1 / 2 · 12 learned`; grid shows available (`Jecht Shot 120 HP`, `Sphere Shot 90 HP`, `Nap Pass 3 510 HP`), equipped (`Venom Shot SET · 20 HP`, `Wither Shot SET · 30 HP`, `Venom Tackle 2 SET · 70 HP`), and cyan key tech (`Nap Tackle 40 HP`); footer shows `Current HP 864 (base 934)`, all 5 equipped slots (`1 Venom Shot 20 HP  2 Wither Shot 30 HP  3 Venom Tackle 2 70 HP  [4] Anti-Drain 10 HP  5 Pile Wither 70 HP`), and all 3 key techs with zero truncation or overlap.
  10. `037-techmenu-p1-5slot-1280x720-classic.png` (16:9, Page 1, 5-slot drill, Classic): Classic footer (`88,714,1505x58`) aligned to Window 4 displays `Current HP 864 (base 934)`, all 5 equipped techs with costs, and all 3 key techs cleanly without clipping.
  11. `038-techmenu-p1-5slot-1680x720-remastered.png` (21:9, Page 1, 5-slot drill, Remastered): Centered 5-slot Remastered card (`323,248,1455x446`) cleanly below Window 3, all 5 slots and costs legible.
  12. `039-techmenu-p1-5slot-1680x720-classic.png` (21:9, Page 1, 5-slot drill, Classic): Centered 5-slot Classic footer (`360,714,1505x58`) flush with Window 4, all 5 slots legible.

*(Note: Developer viewer saves `1..346` max out at 2 unlocked blitzball slots on the Aurochs, so the 5-slot visual check used a read-only FFXU-side buffer override `BlitzRadar.TechMenuOverrideForTest`, matching `AsleepForTest` without touching guest memory or any owner save.)*

## Frame Cost & Allocations

### Steady-State `BlitzTechMenu` Allocation (EditMode)
- `BlitzTechMenuTests.SteadyStateRenderAndCoverAllocateZeroBytesInBothLooks` (`Allocations.LeastBytes`): **0 B/frame** in both Remastered and Classic steady-state `Render` + `Cover` + `HiddenMessageMask`.

### Live 1× Whole-Player Cost (`x-left`, `--exclusive`, Vulkan, map 347)
Run `20261215-215005-582256`:
`GPU during the run: others 0.6% on average, 1.1% at most (21:50:26 gnome-shell:1.1), over 112 samples; GPU busy 49% on average; shader clock 800-2005 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 36% at most`

| Mode | Frames | Main-thread work (mean / p95) | Render thread (mean / p95) | GPU (mean / p95) | Whole-player GC/frame |
| --- | --- | --- | --- | --- | --- |
| Remastered (`techmenu-remastered`) | 3199 | 1.7704 / 2.2638 ms | 0.5597 / 0.7196 ms | 1.2676 / 1.6933 ms | 334 B |
| Classic (`techmenu-classic`) | 3950 | 1.4820 / 1.9959 ms | 0.4333 / 0.5566 ms | 0.9903 / 1.0640 ms | 1252 B |

*(Whole-player GC/frame reflects pre-existing 30 Hz `Snapshot` + `MessageView` decoding of Window 3 in Remastered and Windows 1/3/4 in Classic; `BlitzTechMenu` itself allocates 0 B/frame in steady state.)*

## Checks Run

| Check | Result |
| --- | --- |
| `tools/native.sh clippy` | PASS (0 warnings; no native changes after `4117bb329`) |
| `tools/native.sh test linux` | PASS (`867 passed; 0 failed; 4 ignored; 0 skipped`) |
| `tools/native.sh build linux && tools/native.sh install-unity linux` | PASS (`0000000000c540b0 T ffxu_blitz_tech_menu` verified) |
| `tools/unity.sh check` (at `4b8bdd4b2`) | PASS (`FFXU compile ok`) |
| `tools/unity.sh test EditMode "Blitz\|MessageView\|NativeExports\|Ui\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` (at `4b8bdd4b2`) | PASS (`total=392 passed=392 failed=0 inconclusive=0 skipped=0`) |
| `tools/unity.sh build linux64` | PASS (`Succeeded (0 errors)`; bundled plugin exports `ffxu_blitz_tech_menu`) |
| Live `--blitz-tech-menu` on `x-left` (`--exclusive`, run `20261215-215005-582256`) | PASS (`exit 0`, `log-scan: ok: 0 exception/error line(s)`, 1×/4×/double kbd, gamepad, mouse hover/ring-wrap/Page 2/unlearned/pick/Drop Tech, 1-slot & 5-slot, Classic aligned, mask cleared) |
| `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-menu-review tools/xleft.sh --host x-left sweep 7 15 27` | PASS (`3/3 self-checks PASS; 3/3 within 12/255; median/worst mean RGB diff: 6.891 / 9.224` — save 7: `9.224`, save 15: `6.891`, save 27: `6.681`) |
| `tools/xleft.sh --host x-left clean --all` & `--host x-boss clean --all` | PASS (`Removed /data/shared/ffxu-runs/blitz-tech-menu-review (990M)` on `x-left`; nothing on `x-boss`) |
| `python3 -I tools/check-privacy.py` | PASS (`privacy: clean`) |

## Follow-Ups

None blocking landing.
