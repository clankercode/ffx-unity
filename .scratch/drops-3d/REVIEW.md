review drops-3d: land with follow-ups
7d1e4b9a

Lane B107 `drops-3d`, reviewed from its ready head 9a99217a (REPORT 14a170f6) to 7d1e4b9a: that code, 17 review
commits and 7 merges of `ffxu-dev` (B92 `7c9d5a9c`, B91 `e7c925a2`, R11 water last). Dropped weapons and armour
show as slowly turning 3D models under "Equipment won", read from the game's own tables at run time. The review
fixed one layout bug (tiles over the last equipment rows), the ABI problem the lead named (models inside bytes other
lanes claim) and smaller ones. Three of the lane's checks were weaker than they looked: the layout check passed
while tiles covered rows, the leak check judged the wrong count, and the cost check's GC column was empty. Nothing
of the game is committed.

## Findings (all fixed, one commit each)

By severity. Paths are under `unity/FFXUnity/Assets/FFXU/` unless they start with `native/`.

1. **High. The tray covered equipment rows.** `Runtime/UI/BattleEndView.cs:473-537`,
   `Runtime/UI/Resources/ffxu-battle-results.uss:157`. With six members and eight rows of equipment at 1861×1024
   the tiles sat over the last three "Equipment won" rows while the self-test logged `clear=True`. The panel is
   auto-height up to 100%, the list shrank to make room for the tray, and the tray was placed and checked against
   the list's shrunken box, not the rows that still drew below it. Now only the tray gives way: the column's other
   children keep their height, the tray starts where the drawn rows end (`MenuList.ContentBottom`,
   `Runtime/UI/MenuList.cs:115`), and with too little room it hides. Eight rows leave no tray at 16:9 and 21:9 and
   6 of 8 ("+2 more") at 4:3. Pictures under `.scratch/drops-3d/`: `review/r1/stress-remastered.png` (before),
   `review/live/a-fix-16x9/stress-remastered.png` (after). a08fb316; 28388ecb adapts the stress stage.

2. **Medium. Spoil models rode in the battle view's bytes** (the lead's B92 instruction). B107 wrote its count into
   FXBV header byte 71 and appended ids after the compare block without a version bump; B85 claims the same byte
   and tail. The models now come from an export of their own, `ffxu_battle_spoil_models(g, out, cap)`
   (`native/ffx-unity-core/src/abi/battle.rs:34`, `native/include/ffx_unity_battle.h:87-93`), read from the
   update's view (`native/ffx-unity-core/src/battle.rs:502`). 40c8bdc6.

3. **Medium. `--spoils-3d=on` did nothing in Classic.** The rule was `!classic && ...`. Now
   `cliOverride ?? (!classic && setting)` (`Runtime/UI/Battle/SpoilsModel.cs:176`); Classic stays off by default.
   15224970, docs d445f765.

4. **Medium. The 20-battle leak check judged the wrong count.** It compared Unity's total `RenderTexture` count
   between the first and the last close, which passes when a leak is offset by another feature freeing textures and
   fails when other features make theirs (the merged build "failed" 29 → 34 with nothing leaked). It now counts
   this lane's objects by name at every close and fails if any is alive or the total is at its highest at the last
   close. 9bb73a77, d6f81939.

5. **Medium. The cost check's GC column was empty.** My own 63657466 added it, reading the profiler counter
   "GC Allocated In Frame". The player has no such counter, and the check printed the silence as a result: "GC
   0.000 B/frame over 0 frame(s) with any". It now reads Boehm's running total (`GC_get_total_bytes`, every
   thread, as the intro-fire and look checks do) and says "n/a" where the player does not export it (9e39f034).
   With temporary counters in the same build the stage's own path (`Tick`, `BuildCommands`, the command buffer's
   execution, the tile sync and its mesh generation) allocated 0 bytes over 4171 frames; the counters are not
   committed. What the column does show is the results screen itself: about 1.4 KB of managed memory per rendered
   frame with the spoils off, not this lane's (follow-ups).

6. **Low. Allocations on the hot path.** `SpoilsModelRules.Active()` parsed `--spoils-3d` on every frame
   (b497b0e6); the "+N more" label was rebuilt on every game update (`BattleEndView.cs:532`; 267be3cd); the export
   built a heap `Vec` on every battle frame (797c7308).

7. **Low. `ffxu_weapon_model` had no test on real data.** The lookup is a free function of a parsed `w_name` table
   with two tests (`native/ffx-unity-core/src/abi/classic.rs:649`, `:675`). bfbe05b1.

8. **Low, checks and docs.** The leak check's 280 s limit could not hold 20 battles at ×1 (it stopped two of my
   runs at 9 and 11 battles): a leak check now gets 240 s plus 35 s per battle (1b5d03bd). The self-test counts
   the resting-camera fallback draws (9ce65c22) and stages the full layouts with `--drops-3d-stress` (63657466).
   The Interop README's export count is 184 for this revision (a50e3dd2). My first B92 merge resolution left B92's
   `win_battle_sets_end_forced_and_advances_status_only_when_active` without its `#[test]`: restored, c0601796.

The implementer's own nine fixes (7bb2a33a) were checked in the code and live: panel slack, shadows off with globals
set and restored, atlas clear and half-texel inset, resting-camera fallback, render-queue sort, grid cap, seven and
eight drops, the command line in Settings, and the ON pass really drawing (4481 atlas draws in 4481 frames).

## Not fixed (follow-ups)

- **Classic on by default, and the game's 2D item icons** (the owner said yes to both; BACKLOG 7e2f3fd7). Classic is
  not one flag: the default in `SpoilsModelRules.Enabled` and `Label` (`SpoilsModel.cs:176-190`), the Settings row
  locked in Classic (`Runtime/UI/OptionsPanel.cs:341-343`), three tests, the README and the brief.
- **The results screen allocates about 1.4 KB per rendered frame**, spoils on or off (1374 and 1436 B/frame in two
  runs with them off). 84 KB/s at 60 fps; worth a look by whoever owns `BattleEndView` and the host's frame.
  `--drops-3d-cost` now measures it.
- **Captions truncate on small tiles**: six members and six pieces at 16:9 give 52 px tiles that read
  "フラタ… クリス… ソロモ…". Cosmetic; shorter labels or no captions under 64 px.
- **The resting-camera fallback never ran live** (`fallback=0` everywhere, Blur and Dim included). Delete it
  (`Runtime/UI/Battle/SpoilsModelStage.cs:246-260`) or make the self-test force it once.
- **The layout test is a hand model of the panel** (`Tests/EditMode/Spoils3DTests.cs:116-191`); it missed finding 1.
- **`View::spoil_models` is a `Vec` per view read** while gear is pending (`native/.../battle.rs:502`): at most
  16 bytes.

## B92 and B85: how the merge went

The spoil models are not in the "FXBV" bytes at all, so there is nothing to coordinate: byte 71 is spare again,
nothing follows the compare block, and B85's reserve records are free to follow B92's target lists at the tail.
B92's layout is as B92 left it. A library without the export works: `Interop/FfxGame.Battle.cs:14-44` catches
`EntryPointNotFoundException` once, and the final C# with release 070's library (182 exports, neither B107 symbol)
passed with `models=0, tiles=0, shown=False` and the gear row intact.
`Spoils3DTests.BattleViewBytesNeverCarrySpoilModels` feeds a packet with byte 71 set and a tail after the compare
block; the native tests (`native/ffx-unity-core/src/battle.rs:1983`, `:2005`) cover the record encoding, free
records, zero ids and the cap of eight. Export count: 184 at this revision; recount if a lane with new exports lands
first.

## Checked and found sound

- **Game data stays the game's.** `ffxu_weapon_model` and the spoils read are read-only (`abi/pickups.rs:63`); the
  only constants are the game's own addresses. No gear: devsave 7 `--battle=6,0,0` gives `items=2, gear=0, models=0,
  tiles=0, shown=False`. Gear for a character outside the party is skipped (`RecordKey`, character 7 and up).
  Weapon and armour ids share `0x4000 | n`; `w066..w098` are armour. More than eight pieces cannot come from the
  game (its `BTL_END_MAX_GEAR` is 6) and the export caps at eight. The gear-full exchange page shows 6 of 6 at
  16:9 and 4:3 with `fit=True, clear=True`.
- **Layout** at 16:9, 21:9, 4:3 and 720p, with `--ui-layout` both ways and long names (live cases).
- **Rendering and lifetime.** One atlas render target and one `CommandBuffer` on `beginContextRendering`, cleared
  and reused, globals set and restored around the draw. Close, F7, the setting off and ×4 speed all end at
  `spoilRT=0 spoilInst=0`; every developer battle ends with the room reloading under the open results. The stage's
  per-frame path allocates nothing managed.
- **Classic** is off by default (`ready=0 draws=0`); `--spoils-3d=on` looks right in Classic.

## Live cases

All through `tools/xleft.sh`, developer saves only. Picture runs are from players c0601796 to e7c925a2; the hot
path did not change after c0601796. Every real drop on devsave 79 is `items=1, gear=1, models=1`, `fallback=0`.

- Windowed x-left, 1861×1024: battles 17 and 24 in Remastered; Classic by default (no tile, `draws=0`); Classic
  with `--spoils-3d=on`; `--spoils-3d=off`; `--ui-layout=21:9` and `16:9`; `--menu-background=blur` and `dim`;
  4:3 in a true 1024×768 window.
- Hidden on x-boss and x-left at 1024×768, 1920×823 and 1280×720: both looks, both UI layouts, Blur, ×4 speed;
  battle 24 at 4:3 and 16:9 in Classic, with and without `on`.
- Staged with `--drops-3d-stress`: six rows, then eight, at three aspects; the exchange page with six pieces.
  Geometry is in `review/live/summary.txt` (4:3: `rows..540, tray 548..676, column..684`; eight rows at 16:9:
  `rows..606`, tray hidden).
- 20-battle leak checks at ×4 on 9ce65c22, 9bb73a77, d6f81939 and e7c925a2, all PASS (e7c925a2: `spoilRT=0
  spoilInst=0 totalRTs 34->34, at most 34, alloc 230.8->232.5 MB`). At ×1 two runs stopped at 9 and 11 battles,
  every close clean, before finding 8; at ×1 on 7d1e4b9a: 20 of 20 in 420 s, PASS (`totalRTs 31->31, alloc
  231.4->233.0 MB`).
- On 7d1e4b9a, hidden on x-boss: 4:3 in Remastered (`draws=311`) and in Classic with `on` (`draws=314`), 21:9 with
  Blur (`draws=309`); all `fit=True, clear=True, fallback=0`.
- A 60 fps clip of the tray (`review/live/b24-clip/`): the model turns smoothly across six frames.

## Cost

`--drops-3d-cost` on x-left with `--exclusive`, 1861×1024, RX 5700 XT, Vulkan, other GPU use 0.6%: 3 rounds × 4 s
per pass with the results open, spoils off then on, uncapped (about 350 frames per second). Main-thread work is the
profiler's main-thread time less its waits; GPU time is `FrameTimingManager`'s.

| player | pass | frames | main-work mean / p95 / p99 ms | render mean / p95 / p99 ms | GPU mean / p95 / p99 ms | managed B per frame |
|---|---|---|---|---|---|---|
| c0601796 | off | 4679 | 1.721 / 2.798 / 3.079 | 0.704 / 0.870 / 1.028 | 1.711 / 1.806 / 1.817 | not measured (finding 5) |
| c0601796 | on | 4481 | 1.763 / 2.889 / 3.117 | 0.740 / 0.935 / 1.061 | 1.778 / 1.890 / 1.898 | not measured (finding 5) |
| 7d1e4b9a | off | 4374 | 2.023 / 3.133 / 3.414 | 0.766 / 1.003 / 1.063 | 1.797 / 1.863 / 1.871 | 1373.6 on every frame |
| 7d1e4b9a | on | 4157 | 2.139 / 3.229 / 3.388 | 0.812 / 1.045 / 1.110 | 1.883 / 1.947 / 1.952 | 1450.1 on every frame |

On less off (main-work, render, GPU): c0601796 +0.042 / +0.035 / +0.067 ms; 7d1e4b9a +0.116 / +0.046 / +0.086 ms;
the run with the temporary counters +0.094 / +0.058 / +0.073 ms. Means: +0.084 / +0.046 / +0.075 ms; the lane had
measured +0.073 / +0.071 / +0.083. The atlas drew once per frame in every ON pass. The column's difference between
off and on is noise (+76 B in one run, −50 B in the other) on a base that itself moved 60 B. Frame gap only beside
them: 2.565 → 2.679 and 2.745 → 2.888 ms mean. First open 13.9 ms on the self-test's screen, the spoils 5.5 ms of
it.

## Checks (before → after)

Before is the lane head on the `ffxu-dev` of 6c5ad390; after is 7d1e4b9a. The native numbers are from e7c925a2:
`native/` did not change in the water merge.

- `tools/native.sh test`: 298 passed / 0 failed / 3 ignored → `test result: ok. 305 passed; 0 failed; 2 ignored`
  for the crate (3 ignored over all targets).
- `tools/native.sh clippy`: clean → clean.
- `tools/unity.sh check`: `FFXU compile ok` → `FFXU compile ok`.
- `tools/unity.sh build linux64`: not run on the untouched head → `FFXU build linux64: Succeeded (0 errors)`.
- `tools/unity.sh test EditMode "Spoils3DTests|BattleUiTests|ResultsBackdropTests"`: 124 passed / 0 failed
  (30 + 71 + 23) → 138 / 0 (31 + 84 + 23).
- Full EditMode: 1636 / 1629 passed / 0 failed / 7 skipped (first run, c0601796) → 1684 / 1677 / 0 / 7 at
  e7c925a2 → 1700 / 1693 / 0 / 7 at 7d1e4b9a, water's 16 tests included. The 7 skipped are 4
  `EffectsWireTests.ScreenOverlayBlendsInGamma` cases and 3 `LookTests` blur-allocation tests.
  `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` passed the first time.
- Sweep `tools/xleft.sh sweep 7 15 27`: `3/3 self-checks PASS; 3 exact map/update matches; 3/3 within 12/255;
  median / worst mean RGB difference: 6.893 / 9.242` at e7c925a2 and `6.888 / 9.051` at 7d1e4b9a.
- `python3 -I tools/check-privacy.py`: clean after every `git add`.
- `nm -D`: 184 `ffxu_*` exports, the number in `Interop/README.md:111`.

## Lua

A read-only `ffxu.state.spoils` is not worth a follow-up of its own: the tray needs render targets, a command buffer
and glTFast, none of which the mod API has by design, so a mod could only print the list. It pays off with the item
icons, which need the same "spoils of the battle just won" list (items with names and counts, then gear with its
model names): expose that one table when that lane starts, API 2 only.

## For the lead

- Land `lane/drops-3d` at the commit after this file. `ffxu-dev` moved to ba1dc931 during the review and is merged.
- B85 needs nothing from this lane: its reserve records can follow B92's target lists, and old libraries keep
  working (shown live).
- Windowed `xleft.sh` runs ignore `--size` (B118); Unity's own `-screen-width 1024 -screen-height 768` after `--`
  give a true 4:3 window. A covered window gives black screenshots and loses keys.
- The leak check is fastest at ×4 (about 160 s for 20 battles); at ×1 it took 420 s hidden on x-boss.
- FrameClip JPEG frames are written bottom-first by design: flip them before looking.

## Left in .scratch

`.scratch/drops-3d` (108 MB: the lane's evidence, `review/` pictures and clips, the review prompt, this file),
`.scratch/review` (11 MB: logs, scripts, `live/summary.txt`), `.scratch/xleft` (74 MB), `.scratch/sweep`
(9 MB). The run folders on x-left and x-boss are removed.
