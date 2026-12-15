ready 17d40f139
# B402 battle-ui-polish: report

Branch `lane/battle-ui-polish`. There are five commits on `ffxu-dev` 8e718cb0a: one per item, plus the self-tests used for the live checks.

| Commit | What |
|---|---|
| 097d3ced3 | 1. Steady overhead anchor for floating-part monsters |
| a4ca979d8 | 2. Skip fully empty battle results by tapping through the game's own waits |
| 1399e594b | 3. The boss-bar glass uses the menu's caustic-glass blur |
| 7a8ea6e3d | 4. CTB fiend portraits crop to their drawn pixels (minimum fill), and dark fiends are lit up |
| 17d40f139 | Self-tests for the live checks (`--battle-ui-then-flee`, flee view/skip in the rlf line, `--portrait-until=NAME`) |

Live runs used developer saves only, on x-left (windowed; `--exclusive` only for the cost runs, ≤300 s) and hidden on x-boss.
The "before" player is build 198 (a separate copy at `$FFXU_XLEFT_DIR/b198`); the "after" player is this branch.
Run evidence is in `.scratch/battle-ui-polish/runs/<name>/` (logs, pictures, clips) and `pics/` (comparisons).
Both boxes were cleaned afterwards with `xleft.sh clean --all`, for the lane folder and b198, on x-left and x-boss.

## 1. Health bar and badges dance on floating-part monsters (nagi05_a Dark Element, ×3)

**Cause.** The bar and badges followed the head bone through a smoother that ran on real time. A Dark Element's
floating parts swing that bone well past the smoother's dead zone, so the anchor followed every swing. At ×3 or ×4
the game swings it 3-4× as often per real second, so it danced faster.

**Fix (097d3ced3, `ModBadges.StepWorld`, `ModRuntime.cs`).** The anchor is now the drawn body point plus a steady
head offset:
- The offset uses the middle of the sideways swing and the top of the height over the last 1.5 game seconds.
- It is eased in game time (tau 0.15 s), with a dead zone of max(0.3, 3% of the height).
- Body moves are followed at once, and a paused game holds still.
- Without a body point, the old smoother runs as before.

The change applies to every monster, not only this one.

**Test that failed first.** `OverheadBadgeTests.FloatingPartAnchorStaysStillAtEverySpeedAndFollowsRealMovesInGameTime`,
which replays a recorded swinging head path at ×1, ×2 and ×4:
- Red: "anchor dances at x1 (max step 1.004)"; ×2 2.01, ×4 3.91 (`.scratch/unity-EditMode.E7oCPmB5.xml`).
- Green: 0.0000 at every speed, and a real body move is still followed.

**Live (devsave 82, `--battle=63,0,1`: Dark Element A/B + Nidhogg, 60 fps clips of the plates).** The measure is
the plate's height over the grounded Nidhogg plate, so camera moves cancel out (`relbob3.py`, `relbob.out`):

| Clip | Plate | Height range | Mean step/frame | p95 step | Swings ≥3 px |
|---|---|---|---|---|---|
| before ×1 | A / B | 211 / 184.5 px | 2.53 / 2.14 | 6.0 / 5.5 | 1.2 / 1.4 per s |
| after ×1 | A / B | 100 / 77.5 px | 0.87 / 0.68 | 3.4 / 2.5 | 0.6 / 0.4 per s |
| before ×3 | A / B | 192 / 174 px | 6.39 / 5.33 | 14.9 / 13.5 | 4.0 / 4.0 per s |
| after ×3 | A / B | 71 / 58 px | 1.53 / 1.14 | 5.7 / 5.7 | 1.8 / 1.4 per s |
| after ×3 Classic | A / B | 70 / 56 px | 1.40 / 1.03 | 5.0 / 5.0 | 1.7 / 1.7 per s |

All five clip runs PASS: `selftest-boss-bars: fiends ok (groups=3, plates=3)`. Classic is the classic=True run.

Pictures:
- `pics/i1-plate-tracks.png`: each plate's height over time, before (top) and after.
  - Before ×1: a regular ±70-120 px bob with a period of about 80 frames.
  - After: a few slow single moves. The Dark Element really rises and sinks; the bar follows it calmly and doesn't bob with each swing.
- `pics/i1-x1-strip-before-top-after-bottom.png` and `pics/i1-x3-strip-...`: frame strips of the three plates.
  - Before: the Dark Element plates jump up and down between neighbouring frames.
  - After: they stay level, and x drifts only with the camera's orbit.
- Clips: `runs/i1-{before,after}-x{1,3}/*-clip/`, plus `runs/i1-after-x3-classic/`.

**Cost.** A few float operations per plate per frame; no allocations. The ring of samples is preallocated.

## 2. Skip battle results when they are fully empty (nagi00, flee, ×2)

**Cause.** The results screen always opened after a flee, even with 0 gil, 0 AP and no items.

**Fix (a4ca979d8, `EmptyResultsSkip`, `BattleEndView`, `BattleData.Shared.EmptySkip`).**
- "Empty" means no gil, no AP, no items, no equipment, no level-up, and nothing stolen or mugged during the battle.
  Steals and Mug are caught by watching inventory and gil from the battle's start: any rise above the low point counts.
- When empty, the view stays hidden. Confirm is tapped only in the two states where the game waits for it (0x13 gil panel, 0x1a close).
  - The taps are paced by game updates: one tap per update, and none while paused or while the same update is drawn again.
  - So the game runs its own results states, and FFXU writes no game memory.
- When anything is on the screen, the results show as before for the whole time they are open.

**Test that failed first.** `EmptyResultsSkipTests` (5 tests: the owner's empty flee, the game's wait states, no
tap while paused, a steal after an item use, a later empty flee). All 5 were red before the fix
(`.scratch/unity-EditMode.2mKWC7u3.xml`, e.g. "the owner's flee: nothing on the screen, Expected True But was False")
and are green after.

**Live:**
- Empty flee, ×1 and ×4 (`ResultsLoadFlashTest` flee mode, `runs/i2-flee`): PASS 2/2 battles.
  - Both had `view=0, skipped=1`: the view never opened, and the skip tapped through the game's states.
  - `shownF=0` and `flashes=0` both times, and the game was back on the field.
  - Before (build 198, `runs/i2-flee-before`): PASS 1/1 with the results opened (`res=1`), as the owner saw.
- Steal then flee (devsave 82, `--battle=6,0,0`, `--battle-ui-command=Steal --battle-ui-then-flee`), in both looks (`runs/i2c-steal`, `runs/i2c-steal-cl`):
  - Both PASS: "Steal used… Stole Sleeping Powder!; fled; gained in battle True, results shown True, skipped 0; back on the field".
  - `runs/i2c-steal/flee-results.png`: the results screen is open after the flee, over the blurred Besaid field.
    - It shows "Battle results", "AP earned" with no rows, Gil +0 gil (party gil 276,130), "No items" and "No equipment".
    - At the bottom are "Confirm: continue" and "Click or tap to continue".
    - The stolen item isn't listed, because the game adds a steal straight to the inventory, not as a spoil. This is the case the inventory watch catches.
    - Classic (`runs/i2c-steal-cl/flee-results.png`): the same panel with the same values, over a plain dark-teal backdrop with no field behind it.
  - So a flee after a steal still shows the screen, as the brief asks.
  - The self-test fails a battle that was won instead of fled. The first steal runs (`i2-steal*` on 57,0,1) were won, so they don't count.

**Cost.** One inventory and gil compare per decoded battle snapshot (two preallocated 4096-entry short arrays); nothing while out of battle and no allocations.

## 3. Boss-bar blur: reuse the menu's caustic-glass blur

**Cause.** `HudGlassBackdrop` (B320) had its own blur: a quarter-size copy through `PcMenuBlur`, weaker than the menu's
and not shared with it.

**Fix (1399e594b, `HudGlassBackdrop`).** The HUD glass now records the menu's shared `MaskedBlur`:
- It uses `PcMenuBackdrop.Settings.Glass.Blur` with the CausticGlass mask, so the look is the same as the Esc menu and caustics.
- The target is half-size and cached; it is rebuilt only on a resize.
- There is no GPU or render-pass cost while no glass-backed bar is visible (unchanged).

**Test that failed first.** `HudGlassBackdropTests`: "the boss-bar glass records the shared masked blur" (Expected True,
was False) and "1920x1080 width" (Expected 960, was 480) (`.scratch/unity-EditMode.dxRRXeem.xml`). Both are green after.

**Live (devsave 7, `--battle=11,0,0` Sinspawn Geneaux, boss-bars mod).** These runs all PASS with `groups=2, bars=1, plates=2`:
- `i3-after`, `i3-after-cl`, `i3-before` and `i3-before-cl`, which also report `glass=yes`.
- The hit runs `i3h-after` and `i3h-before`.

Pictures:
- `pics/i3-bar-before-top-after-bottom.png`, `pics/i3-glass-zoom-...`: the bar at full HP, before and after.
  - They look the same. The glass only lies behind the empty part of the track, and at full HP the green fill covers all of it.
  - A high-frequency measure in the title band reads 2.48/3.38 before and 2.56/3.51 after, which is noise.
- `pics/i3h-{before,after}-half.png`: after one hit, Geneaux 2,911/3,000 with "-89". The bar, the two tentacle plates and the CTB column are the same in both.
- `pics/i3h-track-before-top-after-bottom.png`, a zoom on the right end:
  - The 3% the hit took away is covered by the orange damage trail, so the glass is still not visible.
  - Before and after differ by under 1/255 there.
- **So no picture shows the new blur.** It needs a boss at well under full HP once the damage trail has gone.
  The proof is the red/green test (the same `MaskedBlur` source and size as the menu) and `glass=yes` in both looks.
  I suggest an owner check: a boss bar at about half HP, with the Esc menu opened over it to compare.

**Cost (x-left, `--exclusive`, Remastered, 1861×1024 Vulkan, ~3,800-4,200 frames per window, bars on vs off).**

| | mods mean / p95 / p99 (ms) | main-thread work mean / p95 | render mean | GPU mean / p95 | GC/frame mean |
|---|---|---|---|---|---|
| after, on | 0.302-0.306 / 0.74-0.80 / 0.84-0.87 | 3.39-3.43 / 4.81-4.90 | 1.49 | 3.73-3.75 / 5.09-5.23 | 23.7 KB |
| after, off | 0.104 / 0.19 / 0.21 | 3.06-3.10 / 4.10-4.25 | 1.45 | 3.46 / 4.37-4.39 | 2.4-3.0 KB |
| before, on | 0.254-0.258 / 0.71-0.72 / 0.75-0.84 | 3.41-3.47 / 4.81-4.92 | 1.40-1.42 | 3.62-3.64 / 4.70-4.79 | 22.9-23.0 KB |
| before, off | 0.092-0.093 / 0.18 / 0.20 | 3.10-3.14 / 4.22 | 1.39-1.42 | 3.42-3.45 / 4.08-4.23 | 2.4-3.0 KB |

- The bars' own cost, on minus off: GPU +0.27 ms after vs +0.19 ms before, so the shared blur adds about +0.08 ms GPU (mean).
- Mods +0.05 ms mean (the shared blur's command recording), main-thread work about the same, render +0.07 ms.
- The GC alloc per frame is the boss-bars Lua mod's own (about 17 KB mean while on), the same before and after; it isn't from the blur.
- The gap between frames was 5.24 ms after vs 5.06-5.09 ms before, while on; I cite it only beside the work figures.

## 4. Mimic's CTB portrait "looks kinda average" (omeg00_a)

**Cause.** Fiend portraits were framed from the model's shape (B37). A small or thin monster could fill only part
of the disc, and a dark one (the Mimic's dark brown) had little contrast against the backdrop.

**Fix (7a8ea6e3d, `PortraitCrop`, `BattlePortraits`).** This is for every fiend:
- After the portrait is drawn, its drawn pixels are found, keyed on the backdrop colour too.
- If they fill less than 60% of the disc (the larger half-extent) and don't touch the edge, the picture is cropped and centred on them, to 80% fill. The zoom is at most 4×, and the crop eases in.
- A fiend whose mean brightness (HSV value) is below 0.45 is lit up, by up to 1.8×.
- `--no-portrait-crop` turns both off, for before pictures.

**Test that failed first.** `PortraitCropTests` (`.scratch/unity-EditMode.KTh5Mt6w.xml`):
- `ADarkFiendIsLitUpAndABrightOneIsNot`: "the Mimic's dark brown: Expected > 1.3, was 1.0".
- `ASmallPictureIsCroppedToItsDrawnPixelsWithAMinimumFill`: "Expected 56, was 0".
- Both are green after.

**Census (live, `--selftest-portraits --portrait-large`, after build; `runs/p-after-*/player.log`, "drawn pixels" lines).**
The share is the drawn pixels' share of the disc, worst first:

| Fiend (battle) | Drawn share | At edge | Crop | Light |
|---|---|---|---|---|
| Dark Element A (63,0,1) | 21% | no (box ±0.88 × ±0.56) | none: half-extent 0.85 ≥ 0.60 | ×1.40 |
| Geneaux's Tentacle A (11,0,0) | 22% | yes | none | ×1.08 |
| Dark Element B (63,0,1) | 22% | yes | none | ×1.41 |
| Geneaux's Tentacle B (11,0,0) | 23% | yes | none | ×1.07 |
| Piranha B (3,0,0) | 32% | yes | none | ×1.36 |
| Condor/flier (6,0,1, m028) | 33-38% | yes | none | ×1.29-1.33 |
| Dingo-type (6,0,1, m009) | 46-57% | yes | none | ×1.01-1.05 |
| Piranha A (3,0,0) | 47% | yes | none | ×1.48 |
| Nidhogg (63,0,1) | 54% | yes | none | ×1.19 |
| Zaurus (88,0,12) | 55-56% | yes | none | ×1.51 |
| Sinspawn Geneaux (11,0,0) | 79% | yes | none | ×1.63 |

- Every low share comes from a thin, spread-out shape (tentacles, the Dark Elements' floating parts, fins).
  Their outline already reaches the disc's edge, so cropping would cut them off.
- No fiend in these battles was a small blob in the middle, which is the case the crop is for.
  So the crop did not trigger live, and the crop rule is proven by the EditMode test only.
- The lift triggered on every dark fiend. Mean RGB before → after:

| Fiend | Before | After |
|---|---|---|
| Geneaux | 52.9 | 71.6 |
| Piranha A | 55.0 | 67.3 |
| Zaurus | 76.3 | 89.0 |
| Condor | 63.4 | 69.8 |
| Nidhogg | 61.1 | 65.5 |
| Dark Element A | 62.1 | 65.0 |

**Pictures.** `pics/i4-portraits-before-after.png` has one pair of rows per battle (top before, bottom after): Geneaux and its tentacles, Piranhas, Nidhogg and the Dark Elements, then Zaurus.
- In every pair the framing is the same, and the after row is clearly brighter. Geneaux's shell, the Piranhas' red fins and the Zaurus show more detail.
- The Dark Elements barely change (×1.4 on a dark purple).
- Each battle's `*-screen.png` shows the CTB column in place.

**Mimic: not reached live.** In 88,0,12 the Mimic joins later. Two runs on devsave 109 (`p-mimic-after`,
`p-mimic-nocrop`, `--portrait-until=Mimic`, which taps Confirm on turns until it joins) timed out in phase 1, before it
joined: the fight ended or stalled first. So I have no live picture of the Mimic.
- The fix's Mimic case is the test's "Mimic's dark brown" (RGB .25/.20/.18, my estimate from the owner's description, not measured): a lift of more than 1.3×. The test's "small blob, a quarter of the disc wide, low and right of the middle" case is the crop the owner's screenshot describes.
- B419 mimic-look (the model itself) is a separate lane.
- I suggest an owner check in omeg00_a.

**Cost.** One read-back of each fiend portrait when it is drawn (not per frame), and a CPU scan of its pixels (128² in the large mode). It runs once per portrait.

## Checks

| Check | Result |
|---|---|
| `tools/unity.sh check` on 17d40f139 | FFXU compile ok (`.scratch/battle-ui-polish/final-check.log`) |
| `tools/unity.sh test EditMode "Battle\|BossBar\|Ctb\|Portrait\|Badge\|Results\|BattleEnd\|Modding\|QuitCodes\|SelfTestRetapGuard\|FloatSortGuard\|AllocationWindowsRuleTests\|UiOrderTests"` on 17d40f139 | Passed 727/727, 0 failed, 0 skipped (`.scratch/unity-EditMode.Drrdl2cg.xml`) |
| Same filter on 7a8ea6e3d (before the self-test commit) | 727/727 passed; the top-level "Failed(Child)" came only from the RealDataIsolation teardown, caused by the owner's live player |
| Red tests before each fix | t1 1/1 red, t2 5/5 red, t3 2/2 red, t4 2/3 red (1 already passing guard); all green after |
| Live item 1 (×1/×3, both looks, before/after) | 5/5 PASS, measures above |
| Live item 2 (empty flee ×1/×4, before flee, steal-then-flee both looks) | 4/4 PASS |
| Live item 3 (both looks before/after, hit before/after, cost before/after) | 8/8 PASS |
| Live item 4 (census 7 battles before/after) | portraits taken; Mimic runs 0/2 (timed out before the Mimic joined) |
| Privacy check before each commit | clean |
| Boxes | x-left and x-boss lane and b198 folders removed |

## Open points for the lead

1. No picture shows the new boss-bar blur: it is hidden under the fill or the damage trail at high HP. Owner check: a boss at about half HP, compared against the Esc menu's glass.
2. No live Mimic picture. Owner check: Mimic in omeg00_a, for the CTB portrait's brightness; B419 covers the model.
3. The crop never triggered live, because all real low-fill fiends are spread out to the edge. The rule is there for small centred fiends.
