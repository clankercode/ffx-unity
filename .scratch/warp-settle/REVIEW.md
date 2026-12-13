land with follow-ups
reviewed head 7fd4aca98

Implementer head 7fd4aca98; review fixes on top (last code commit 060e90a6d), merged with ffxu-dev at e28c5fa1e.

# B309 warp-settle review (Opus, medium)

## 1. The rule (`WarpWait.IsReady`, `CoverUp`)

Sound. "Room shown" = snapshot map is the target, `!MapChange && !MapLoading`, `World.Level` non-empty and equal to
`StateView3D.MapLevel`, no cover (`LoadCover.Rule.Active`, `LoadingScreen.Shown`, `StateView3D.LoadHolding`).

- Old room's view: can't pass. `World.Map` is the save's map, which `TkSetEventJump` writes before it sets the jump
  request; `World.Level` is the Phyre scene's level name, which changes only when the new scene loads. In the gap
  between `TkInitScene` clearing `g_TkEventJumpRequest` and the new scene being in place, `Map == target` but `Level`
  is still the old room's, and the old room's view matches it. What stops a pass there is
  `graphicActivateLoadingScreen` (cover up) for every map but 0x17/0x15c, plus `MapLoading` once the field map starts
  to load. That gap (map change cleared, old level, cover not yet shown) is the rule's thinnest edge; the tests that
  read 3D state all add `ModelsPending == 0` and most a settle time, and the live runs showed no early pass. Noted as a
  follow-up, not a fix: a "level changed since the warp" check would close it fully.
- Mid-fade: `World.Fading` is not in the rule. The tests that cared before (shop, arena, msg-skip) still check it
  themselves. The look-only waits lean on their own settle time (water +3 s, underwater 1.5 s, SSAO 0.5 s, ...) as
  before.
- 3D/water/foliage built: the rule only says the room's view is shown; callers add `ModelsPending == 0`,
  `Posed.Models > 0`, `foliage.Ready`, `RebuiltRoom` checks as they did before. Water: `WaterSelfTest` then waits 3 s
  and its own visibility gate; unchanged.

## 2. Behaviour where control does come (brief item 2): FIXED

The lane dropped the old "player has control" wait from the look-only tests and put nothing in its place. In rooms
that do give control (most of them) these tests then went on as soon as the room was shown, i.e. during the room's
opening fade-in and before control: earlier pictures and measurements than before, against brief item 2.

Tests that could (old wait asked for `PlayerControl`, new one didn't):
water warp, underwater dry room, sky toggle `--sky-jump` without `--sky-walk`, pose warp (without
`--pose-warp-scene`), look-switch mesh warp, foliage jump / path-leak / off jumps, model-detail jump + room-leak
sequence; SSAO and character-shadow census (both already had a 4 s / 4.5 s fall-back for cutscene rooms, which the
lane bypassed for warps).

Fix: `WarpWait.ControlOrGrace`: "room shown and control, or room shown for 5 s without control". Where control comes,
the wait is the old one (control is the same moment as before, and the room-shown checks are at least as strict as the
old ones); in cutscene rooms (znkd07, bvyt10) the test goes on 5 s after the room is shown, as the brief wants. The
grace clock restarts whenever the room stops being shown (a reload or cover). Allocation-free (one object per wait).
SSAO and character shadows go back to their own old control-or-4 s / 4.5 s rules.

Tutorial: the lane's control-mode jump wait (`requireControl: !tutorial && !AnyWaiting(s)`) was stricter than the old
one (map arrived) and could time out (30 s) in a room that opens with a cutscene; `Approach` waits for control itself.
Back to room shown.

Unchanged and right: hair (old wait never asked for control), HD faces, HD sleeves, fire census, torch bob, missing
geometry, rooms-3d, room shadows (none asked for control), bench (luca/field never asked for it), and the control-mode
tests (shop, arena, autosave, room-warp, msg-skip, ops-cameras, sphere-load, map, battle-info): same conditions plus
the cover/view checks, same settle times.

## 3. The four left alone

Agree with all four. RoomGraphView is the developer panel, not a self-test; Blitz and Minigame watch every frame through
the jump on purpose (talks/arrival/speed drops); ResultsLoadFlash counts loading-screen frames across the change, which a
cover-gated wait would hide.

## 4. Allocation-free

`IsReady`, `CoverUp`, `AnyRoomShown` and `ControlOrGrace.Step` allocate nothing (no LINQ, no closures, no strings
built; `Level.Contains` is a search). The lane's zero-allocation test could not fail: it read `GC.GetAllocatedBytesForCurrentThread`, which reads 0 in the EditMode runner. Fix 060e90a6d moves it to `AllocCounter` (FFXU.Runtime.Allocation, Assert.Ignore where it can't count) and adds 
`AllocationCounter_SeesAnAllocation` (the counter sees a 64 KB array in this runner) and a zero-allocation test for
`ControlOrGrace.Step`.

## 5. Tests and mutations

Each mutation edited WarpWait.cs alone, ran `tools/unity.sh test EditMode "WarpWaitTests"`, then restored the file
(script `.scratch/warp-settle/review/mutate.sh`, not in git). All six failed, each on its own test:

| mutation | change | failed test |
|---|---|---|
| map | drop `world.Map != targetMap` | MapMismatch_IsNotReady |
| view | drop `viewMapLevel == level` | ViewNotLoaded_IsNotReady |
| cover | drop `coverUp` | CoverUp_IsNotReady |
| change (own) | drop `MapChange` (keep `MapLoading`) | MapChangeInFlight_IsNotReady |
| alloc (own) | `new int[4]` per call | IsReady_AllocatesZeroBytesPerFrame (only after 060e90a6d; it passed on the lane's counter) |
| grace (own) | control check always true | 3 ControlOrGrace tests |

## Checks

- `tools/unity.sh check`: compile ok on 060e90a6d and on the merge e28c5fa1e.
- `tools/unity.sh test EditMode "WarpWait|Water|FallingWater|SelfTest"`: 157/157 on 060e90a6d and 157/157 on e28c5fa1e.
- Live on x-left, fresh Mono player built at 060e90a6d:
  - water to znkd07 PASS; water to bvyt10 PASS (both cutscene rooms: they go on through the 5 s grace);
  - control mode: arena probe (devsave 82) PASS;
  - look-only: foliage jump 17 (devsave 7) PASS ("pictures taken"); SSAO w42 → bsyt00 PASS.
  - log-scan ok on all five runs.
- Sweep 7 15 27: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.221.
- The ffxu-dev merge (B300/B302/B306/B307) is clean; none of its new self-tests jumps rooms, so nothing more to move.
- Both boxes cleaned (x-left 677 MB removed; x-boss empty).

## Fixes (commits)

- 614a606b5: `WarpWait.ControlOrGrace`; look-only warp waits back to "control, else 5 s shown"; SSAO / char-shadow census back
  to their own control-or-4 s rules; tutorial jump back to room shown.
- 060e90a6d: zero-allocation tests on `AllocCounter`, a test that the counter sees a planted allocation, and 4
  ControlOrGrace tests plus a zero-allocation Step test.

## Follow-ups

- The rule's thin edge (section 1): a "level differs from the one at the warp request" guard would make it watertight;
  live runs show no early pass today.
- `WarpWait.ControlGrace` (5 s) is a guess at "longer than any opening fade-in"; tune if a look-only test in a
  control room is ever seen to pass on the grace.
