review click-props: land
86f9f0f0

Independent review of lane B99 `click-props` (implementer head `4ddecbac`, merged with `ffxu-dev` through `5d93c209`, reviewed head `86f9f0f0`).

## Findings and fixes

1. **Medium — `HolderOf` step off-by-one, 2-cycle parity bug, party-leader guard, and held-prop obstacle dodge** (`ClickToMoveMath.cs:348-418`, `ClickToMoveController.cs:727,967-976`).
   - `depth <= MaxHoldDepth` followed 9 links instead of 8, and a 2-node loop (`1 <-> 2`) returned the other node (`IsHeld == true` for both, dropping both targets) while a 3-cycle returned itself (`IsHeld == false`).
   - `TalkIndexForSlot` and `PickTalkTarget` did not reject `Actor.Player` slots if a worker were bound to the leader; in `TickActiveWalk` obstacle avoidance, held props (`af.Actor.Parent >= 0`) were not skipped, so a visible prop held by Tidus or by the clicked talk target deflected Tidus's walk.
   - **Fixed (`50e49768`)**: `HolderOf` tracks visited slots via zero-alloc `stackalloc int[MaxHoldDepth + 1]`, caps at `MaxHoldDepth` (8) links, returns `slot` symmetrically on any loop/lasso, and halves actor scans per hop; added `IsPlayerSlot` guards and skipped `af.Actor.Parent >= 0` in `TickActiveWalk`. Added EditMode tests for out-of-range parents, 8/9-link limits, 2/3-cycles, lassos, leader props, and standalone chests/save spheres.

2. **Medium — Stationary hover stale on F7 look toggle and prop drop/swap; culled-holder outline mismatch** (`ClickToMoveController.cs:275,339,503,594-619`, `TalkHoverOutline.cs:57-86`).
   - When the mouse stayed still while hovering (`_hoveredIndex >= 0`), `Tick()` returned early: pressing F7 left `TalkHoverOutline` and `_hoverTriggerMarker` in the old look's palette, and a holder dropping/unparenting or swapping a prop left the old prop outlined or missed the new one.
   - `TalkHoverOutline.SetHover` short-circuited when `world.Renderers(actorSlot)` returned false (seen on save 79 where holder `#3` is distance-culled while prop `#10` is shown), mismatching `PickTalkTarget`.
   - **Fixed (`fcdee131`)**: added `RefreshStationaryHover` + `TalkHoverOutline.SetLook` (updates palette on the F7 press frame with 0 allocs/0 raycasts; refreshes active hover once per 30 Hz snapshot for drop/swap/unparent; non-hover idle cost remains 0), gathered holder + held-prop renderers before checking `_renderers.Count > 0`, and cleared hover when starting a floor walk. Added EditMode tests (`CollectHeldSlots_TracksDropSwapAndMultiLevelProps`, `TalkHoverOutline_SwitchesPaletteOnLookToggleAndClearsCleanly`).

3. **Medium — Per-hover `O(targets × actors × props)` rescan and combined AABB ballooning** (`ClickToMoveController.cs:927-1051`, `ClickToMoveMath.cs:432-442`).
   - Every mouse-move frame rescanned `s.Actors` and re-walked `HolderOf` per talk target and per prop, and merged holder + prop bounds with `Bounds.Encapsulate` (creating large empty corners around long props or a room-sized pick box if a prop were momentarily offset).
   - **Fixed (`f164b043`)**: cached held-prop `(PropSlot, HolderSlot)` pairs and `_playerSlot` once per 30 Hz snapshot in a preallocated list (zero allocs; zero per-target prop work in prop-free rooms), and tested holder and prop bounds independently via `IntersectExpandedBounds`. Added EditMode tests (`IntersectExpandedBounds_SeparateHolderAndPropAvoidsInflatedCorner`, `PropHelpers_AllocateZeroBytesPerCall`).

## Behaviour checks

- **Battle & non-field**: `CanAcceptFieldPointer`, `TickActiveWalk`, and `talk_targets.rs` gate on `!Battle`, `PlayerControl`, and `/map/`; battle monster props are never touched.
- **Standalone props**: live actor dumps on devsave 6 and devsave 7 (`/map/bsil/bsil00/`) confirm chests (`f002`, slots 11–12, kind 5) and save sphere (`f001`, slot 13, kind 5) all have `Parent = -1`, so `IsPropTarget` is false; devsave 7 live self-test hovered, clicked, walked to, and activated the save sphere (`worker 18`).
- **Untalkable holder fall-through**: clicking a prop whose holder has no talk target skips talk picking and casts the camera ray through the prop onto the walk mesh **behind** it (matching untalkable NPCs), snapping within 24 units or logging `"hit nothing to talk to and no floor: no walk"`.
- **Room change**: `Tick()` detects level/map change and clears `_hoveredIndex`, `_hoverOutline`, `_hoverTriggerMarker`, and the cached held-prop list.

## Checks (at `86f9f0f0`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "ClickPropsTests|ClickToMoveTests"`: `26 passed, 0 failed, 0 skipped` (`0.101 s`; 12 `ClickPropsTests`, 14 `ClickToMoveTests`, 0 bytes allocated in `PropHelpers_AllocateZeroBytesPerCall`).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `--selftest-click-props` on save 79 (Kilika map 46, `x-left`):
  - Remastered (`--headless`): `PASS` — hover outlined holder `#3` + prop `#10` (`f064`) together in cyan, click picked worker 3 (`approach (-148.7, 18.8, 219.3)`), walked to 14.6 from holder (`stop ControlLost` on room scene).
  - Classic (`--look=classic` windowed): `PASS` — gold outline on `#3` + `#10`, click picked worker 3, walked to 13.5 from holder.
- `--selftest-click-move --devsave=7` (`x-left --headless`, 1280×720 Vulkan, shared GPU): `PASS` (all stages including save sphere `worker 18`, `confirms=1`, `predicted=18`):
  - idle (`n=237`): `ctrlBytes=0`, `ctrlRays=0`, `ctrlMean=0.0011 ms`; mainWork 1.08 / p95 3.22 ms, render 0.90 / 1.34 ms, gpu 1.86 / 2.44 ms (gap 6.34 / 6.45 ms).
  - hover (`n=235`): `ctrlBytesPerFrame=0.0`, `ctrlMean=0.0859 ms`, `talkQueries=46` (mean `0.0571 ms`), `outlineFrames=37`; mainWork 1.09 / p95 3.49 ms, render 1.09 / 2.06 ms, gpu 1.85 / 2.44 ms (gap 6.37 / 6.36 ms).
  - walk (`n=145`): `ctrlBytesPerFrame=0.0`, `ctrlMean=0.0463 ms`; mainWork 0.86 / p95 2.63 ms, render 0.87 / 1.19 ms, gpu 1.82 / 2.41 ms (gap 7.02 / 6.27 ms).
- Devsave 6 (`x-left --headless`): `talkTargets=7` including both chests (`f002` workers 15 & 16, `parent -1`); idle `0 B/f` (`0.0012 ms`), hover `0.0 B/f` (`0.0422 ms`), all UI-click gates passed (`--selftest-click-move` Stage 1 fails on devsave 6 only because Tidus spawns in the bay at `y=-3.5` below water `y=-2.5` and the self-test rejects wet paths).
- Privacy & cleanliness: `python3 -I tools/check-privacy.py` clean; `upstream/`, `Settings/*.asset`, `ProjectSettings/*.asset`, and `Packages/` untouched; temporary save 79 copies deleted; `tools/xleft.sh clean` run on both `x-left` and `x-boss`.

## Follow-ups

1. **Unparented script-placed props (low):** On Besaid beach (`devsave 7`), the Aurochs' blitzballs (`w041`, kind 4, slots 7–10) have `Parent = -1` and their own talk workers co-located with the NPCs (not at `(0,0,0)`). Clicking one walks to the right place, though `ConfirmTalk` refuses if the NPC's lower-id worker wins `PredictTalkWinner`. Leaving unparented props alone is safer than guessing ownership by position.
2. **`ClickPropsSelfTest` diagnostics (low):** Running windowed on a busy shared desktop failed virtual-mouse delivery twice while other `FFXUnity` windows were open (isolated `--headless` passed cleanly). Logging `ctrl.DescribePointerGate(propScreen)` on failure would make desktop-focus flakes obvious.
