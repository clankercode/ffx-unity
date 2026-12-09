review blitz-ui: land with follow-ups
d8b2e50b

# Review of B154 blitz-ui slice 2 (Opus high)

Reviewed `lane/blitz-ui` at 61941aed (report 1655f211), after merging ffxu-dev (5aa7f4b5, no conflicts: B160, B163,
B165 and others). Two real bugs, each fixed in its own commit with a test. Everything else the prompt asked about
checks out.

## Findings and fixes

1. **The radar was mirrored left-right** (842dfee9). `PoolBounds.Map` drew game +z down with +x right, which is the
   pool seen from below: a player heading screen-left in the world went right on the radar.
   - Fix: `BlitzRadar.cs:240` flips z (`-(z - cz) / half`), and `BlitzRadar.cs:248` adds `ScreenHeading(dx, dz)`,
     used at `:292`, so headings flip the same way.
   - Test: `BlitzTests.cs:149` `TheRadarIsThePoolSeenFromAboveAsTheWorldIsDrawn` compares `Map` against a top-down
     camera (`LookRotation(down, forward)`) looking at the real `GameStateView.FieldPoint` points, and checks that the
     heading arrow points along the step.
   - `TheRadarShowsTheWholePoolFromTheStart` now expects the top and bottom the other way round.
2. **The radar stayed up under the Esc menu and its Saves page while the game was held** (d8b2e50b). Show and hide
   ran only in `RenderNow`, which runs only on a new game update. A paused game never got there, so the radar stayed
   over the menu, and an F7 look switch while paused kept the old style until the game resumed.
   - Fix: `BlitzRadar.cs:170` adds `Cover(blocked)`, called every frame from `Ui.cs:529` with
     `Pause.Blocking || _menuSaves || saveBlocking`, and from `RenderNow` (`:163`). It changes nothing on frames where
     the result is unchanged.
   - Test: `BlitzTests.cs:178` `TheRadarHidesUnderAMenuWithoutAGameUpdate` uses a real `BlitzRadar`.

### Checked, no change needed

- **Native reads** (`blitz.rs`, `abi/blitz.rs`, `ffx_unity_blitz.h`, `FfxGame.Blitz.cs`):
  - The ctrl/block/header/var/worker offsets match upstream `ffx-script/src/vm/mod.rs`.
  - Every read goes through `Source::read` → `Arena::is_mapped`.
  - Nothing is read unless the bltz flag is set and the event is a match.
  - The FXBZ v1 record is 384 bytes on both sides.
  - The observer is wrapped in `catch_unwind`, and `reset()` runs in `Game::stop` after the game thread is joined.
  - Blittable only, with no reflection or generics over the ABI, so it is safe under IL2CPP and Mono.
- **Radar:**
  - The whole pool is shown from the start.
  - Team colours are right: ours (slots 0-5) and theirs (slots 8-13) match the side each keeper defends.
  - The game never swaps ends at halftime (keepers stay at z ±580 in both halves), so the radar needs no swap.
  - The radar clears when the event is no longer bltz.
  - B148 load-anywhere refuses loads during blitzball.
  - No allocation per frame: labels are rebuilt only when the score or the clock second changes, and `Cover` only
    acts on a change.
- **B163:** map 62 is a booster map, so the match drops to ×1 and the speed comes back after it. In the live logs:
  "x1 for a booster map … player speed x4 kept" and "over, speed back to x4" in each half. `StateView3D`,
  `PauseView` and the camera near plane do not conflict with this lane.
- **Names and lines** (MessageView diff + uss):
  - Bare names are free text in both looks. The band shows only in Remastered.
  - Resize redoes the stored shifts. Japanese reads correctly in both looks: names, the halftime set-up menu (room
    347) and the results menu.
  - The 4 px leftover is the game's own spacing. The bare name "グラーブ" sits against the first HP digit because the
    game draws them that close.
- **ClickToMoveController.cs:** the only change is a test accessor, `internal Vector3 Waypoint(int i)`, for the
  self-test. There is no behaviour change.
- **Tests:** the Blitz tests call the real `BlitzState.Decode`, `PoolBounds`, `BlitzRadar` and the MessageView
  helpers, not copies.

## Checks

| Check | Result |
| --- | --- |
| Native, after the merge | `tools/native.sh build linux` / `install-unity` / `test` / `clippy`: all OK |
| `tools/unity.sh check` | "FFXU compile ok", before and after the fixes |
| `tools/unity.sh test EditMode "Blitz\|MessageView\|MessageText\|ClickToMove\|Minigame"` | 76/76 passed, 0 failed, 0 skipped, including both new tests |
| Player build (Mono, linux64) at d8b2e50b | Succeeded (0 errors), synced to x-boss and x-left |
| `tools/xleft.sh sweep 7 15 27` | 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255, median/worst mean RGB difference 6.903 / 9.208 |

Live match on x-boss with the fixed build: devsave 24, flags `--blitz-warp=62,0 --blitz-warp-story=440 --blitz-drill=0
--blitz-speed=8 --blitz-match-speed=4`, timeout 900.

- Both looks PASSED. Remastered and Classic each reported "warped match: room 62 played, room 212 shown 2x (half-time
  + results), field control back in room 0".
- Score 0-2, clock 300/300, log scan 0 errors.
- The radar was shown in 541/541 match log lines.
- 72 pictures per look: `.scratch/blitz-ui/review/shots-rem2/` and `shots-cla2/`, with the halftime set-up in
  031-choice and the results menu in 071-choice. The corrected radar and names are in `shots-rem/` and `shots-cla/`
  008-t.

Cost run on x-left (`--exclusive`, fixed build; other GPU use 0.6% avg / 1.0% max), times in ms:

| Window | Frames | Main mean/p95/p99 | Render mean/p95 | GPU mean/p95 | Radar mean/p95 |
| --- | --- | --- | --- | --- | --- |
| Outside (map 72) | 2415 | 3.65 / 6.35 / 29.95 | 0.70 / 1.11 | 1.31 / 1.30 | 0.0000 |
| Match (map 62), radar shown 7189/7189 | 7189 | 2.57 / 4.25 / 5.67 | 0.76 / 1.04 | 1.96 / 3.13 | 0.0022 / 0.035 |

## Follow-ups

- The first live runs at `--timeout 300` / `--blitz-seconds=280` timed out mid first half (clock 265/300). The cause
  is B163's ×1 booster-map drop, which makes the self-test match run at ×1. The docs/dev-tools.md recipe (devsave 24,
  `--blitz-seconds=900`) now needs `--blitz-match-speed=4` or a longer timeout. Update the recipe.
- There is no native ABI size-assert test. The 384-byte record is covered by `encode` and the C# decode test only.
  Add a `size_of` assert in `abi/blitz.rs`.
- From the lane report, still open:
  - The halftime set-up menu (room 347) has a row-pitch mismatch with its Lv column.
  - On the results screen, the digits overlap the team names.
  - The story walk from devsave 28 stops about 20 units short of the lchb13 trigger.
- At 16:9 the bare name "グラーブ" touches the first HP digit. This is the game's own spacing, but Remastered could
  add a small gap.
