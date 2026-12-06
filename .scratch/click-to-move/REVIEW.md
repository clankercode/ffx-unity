review click-to-move: land with follow-ups
a9f7a9d5 (reviewed lane head 4bd13333; ffxu-dev merged again at 69aab36a, up to d08f798d)

Independent review (Opus high) of lane B70 click-to-move. Commits added by the review:

- fcc95df7 implementer report (`git add -f`)
- 773ba227 merge ffxu-dev
- e04eb54f fix: refuse a click-talk the game would give to another worker (see Talk)
- c289e7a2 self-test review stages A-D: hover cost, no pad packet before a click, clicks over 4 UIs, a pad in
  slot 0; timing for the talk query and walk-mesh load
- 95e94a5b self-test: a stage 2 failure logs the stop state and saves a picture
- 69aab36a merge ffxu-dev (63 commits). Conflict in `FfxuKeys.cs`: kept both enum entries, this lane's
  `ClickToMove` and B67's `LookToggle`.
- 216d29b6 fix: field clicks and hover use B74's gate `FfxuKeys.HotkeysFree(host)`. Nothing happens while the
  window is unfocused, a view captures input (`GameHost.Captured`, the PC menu, name entry) or a UI Toolkit text
  field has keyboard focus. Review stage C now also clicks with a focused text field (no walk).
- c97ab263 self-test: stage targets keep their paths above the room's water level
- e178ed02 dev-tools notes for the two self-test changes
- a9f7a9d5 self-test: floor points are picked on a still camera and projected again just before the click; the
  walk must go to the picked point (the cause of the stage 2 flake, see Water)

## 1. Native pad hotplug (`platform.rs`)

- **When it fires.** `Bridge::put_pad` sends `WM_DEVICECHANGE` (0x219) with `DBT_DEVICEARRIVAL` when any slot goes
  from None to Some. That covers a real pad plugged in and the first synthetic packet, not only click-to-move.
- **What the game does.** It sets its rescan flag and enumerates pads only. It skips pads it already knows
  (guidInstance), so known pads keep their XInput index, which is the enumeration order. Nothing else is reset.
- **Glyphs and vibration.** InputManager +0xa8 ("last input from pad") drives the vibration flag and the
  pad/keyboard prompt glyphs. Only pad buttons set it, the keyboard clears it, and the synthetic stick never
  sends buttons. A click-walk therefore doesn't flip the prompts to pad glyphs.
- **Players who never click.** No synthetic packet is ever sent, so nothing changes for them. Verified live:
  `SyntheticPadPackets=0` after idle and hover (review stage B, x-left and x-boss).
- **When it can fire.** Clicks are gated to the field (no movie, battle, menu or room load), so the first click
  can't land in those states. A real pad plugged in mid-battle or mid-load already did this before the lane.
- **A real pad in slot 0.** The synthetic stick is merged with it, not fought. Live: the walk moved 6.3 u, then a
  real stick tilt cancelled it (StickInput).
- **Follow-up.** After the first walk, slot 0 stays "connected" for the rest of the session, so the game polls
  XInput every frame. That is harmless but permanent. Release the slot after N idle seconds, or name it in the
  README.

## 2. Clicks over UIs

- **How it decides.** `CanAcceptFieldPointer` checks B74's `FfxuKeys.HotkeysFree(host)` (focus, `Captured`, the
  PC menu, name entry, a focused text field; since 216d29b6), HoldAll, startup pack, a /map/ level,
  messages, `IsMenuOrOverlayOpen` and the camera mode. `IsPointerOverUi` then does UI Toolkit picking on the main
  Ui panel. `WithholdLeftMouse` holds back only clicks the field takes.
- **Tried live** on x-left (GPU) and x-boss (hidden), save 7:

| Click under | Walk | Presses to the game |
|---|---|---|
| Operations menu | none | 0 |
| Debug launcher | none | 0 |
| F12 panel | none | 0 |
| Game's own field menu | none | 1 (the menu still gets the mouse) |
| A focused UI Toolkit text field (B74 rule) | none | 1 (only the field walk is refused) |

- **Read, not run.** The skip-FMV button never meets the field gate (movies are refused). The FPS HUD and toasts
  have pickingMode Ignore, so a click passes through to the field, which is intended for non-interactive HUDs.
  Battle UIs, name entry and the save sphere are excluded by game state (not a /map/ field, or a menu/message is
  open).

## 3. Talk

- **The bug.** When the game's own talk winner (ctx+0x1e8: nearest in reach and facing) wasn't the clicked
  worker, the lane logged and tapped Confirm anyway. That talks to the wrong person.
- **Fixed (e04eb54f).** `ClickToMoveMath.ConfirmTalk(predicted, clicked)`: Confirm only when the prediction is the
  clicked worker. Otherwise no Confirm, `WalkCancelReason.TalkRefused`, a log line and a `TalksRefused` count.
  EditMode test `TalkConfirm_OnlyWhenTheGamesCheckPicksTheClickedWorker`.
- **Retarget.** I chose not to retarget: a nudge-and-retry could still pick a third worker. Follow-up: step
  closer or turn harder before giving up.
- **Heading.** CameraModes (order 120) and click-to-move (order 140) both ask `heading::ask`, where the last ask
  in a frame wins and an ask goes stale after 0.5 s. Click-to-move releases with `SetPlayerHeading(false)` after
  Confirm, on refusal and in `StopWalk` from TurningToTalk, and First person asks again next frame. No lasting
  fight. Live: stage 4 First person walk arrived and stage 5 talk started (worker 18, predicted 18, confirms=1).

## 4. Pathing

- **Blocked triangles.** `MapData.Blocked` covers kinds 1 and 14, and A* never enters those triangles.
- **Islands.** Links between triangles come from the walk-mesh adjacency. A click on an unreachable island:
  FindPath returns false and no walk starts.
- **Stuck and cancels.** The stuck rule is 1.1 s. Cancels are in priority order (Disabled, RoomChanged,
  CameraHeld, MenuOpened, ControlLost, KeyInput, StickInput, PadButton, Stuck). Seen live: key, stick,
  locked-cursor refusal in Third and First person, and ControlLost.
- **Allocation.** 0 bytes per frame while idle, hovering and walking (self-test counters).
- **Exits.** No exit-trigger handling. A click on a door walks into it and the room changes; the walk stops with
  RoomChanged. That is acceptable (it is what the stick would do). Follow-up: say so in the README or refuse
  clicks on exit triggers.
- **Water (found by the review).** In Besaid (save 7), stage 2 failed with ControlLost in 3 of 5 x-left runs
  before the fix, and in 1 more run after the merge. Tidus swam into the lagoon and the game took control
  (`PlayerControl=False`; the player reads (0,0,0)). Picture: `review/pics7x/03b-detour-stopped-swimming.png`.
  - **Cause.** A stage 2 trace showed the target the test picked was dry (lowest floor on its path y=2.6, water at
    y=-2.5). The walk's destination was (-231.2, -24.7, -127.5) instead, the lagoon floor. The game camera was
    still turning after stage 1, and between the pick and the click (two frames) the same pixel came to point at
    the floor under the water.
  - **Fix (self-test only, a9f7a9d5).** Wait until the camera is still, project the picked world point to the
    screen again just before the click, and fail if the destination isn't the picked point. c97ab263 also keeps
    each target's path above the room's water. That uses FoliageRuntime's rule: the highest level surface drawn
    with the Classic water shader.
  - **After the fix.** 3/3 x-left runs PASS, stage 2 arriving at rem 3.1-3.3 u.
  - **Product behaviour (follow-up, not built).** The lagoon floor is part of the walk mesh, so a player who
    clicks the water walks Tidus in; the game then takes control and the walk stops safely (the stick goes to
    zero). The walk mesh doesn't mark swim areas. The water level is script state (`Sg_SetSuimen`,
    `upstream/ffx-rust/docs/formats/scene.md` "The water level"), so keeping paths dry needs that level per
    room. That is more than a small change: refuse targets under the water level, or keep steering while
    swimming.

## 5. Cost

All numbers are x-left, `--exclusive`, 1861×1024 Vulkan, save 7 (Besaid). The controller times are its own;
the frame columns are the whole frame.

| | Controller | Main work (mean / p95) | Render thread | GPU |
|---|---|---|---|---|
| Idle | 0.0012 ms, 0 B, 0 rays | 1.83 / 6.50 ms | 0.92 / 1.29 ms | 3.78 / 3.81 ms |
| Hover | 0.094 ms, 0 B/frame | 1.86 / 6.44 ms | 0.89 / 1.25 ms | 3.80 / 4.15 ms |
| Walk | 0.143 ms, 0 B/frame | 2.19 / 8.83 ms | 0.92 / 1.25 ms | 3.72 / 3.78 ms |

- **Gaps.** Idle gap 6.88 / 9.57 ms; walk gap 8.85 / 10.13 ms.
- **Merged head (a9f7a9d5).** Three non-exclusive x-left runs (shared GPU lock), so this is only a check that
  nothing regressed:
  - Controller: idle 0.0011-0.0012 ms, hover 0.097-0.107 ms, walk 0.142-0.155 ms, all 0 bytes per frame.
  - Main work while walking: 1.72-2.85 / 4.99-9.63 ms; render 0.86-0.96 / 1.04-1.38 ms; GPU 3.72-3.74 /
    3.78-3.80 ms.
  - Walk mesh parsed in 210-239 ms.
- **The repeat run (103027)** agrees: idle 2.04 / 8.03, hover 2.02 / 6.81, walk 2.43 / 9.97 ms main work, with
  render and GPU within 0.1 ms.
- **Hover talk query.** `ffxu_talk_targets` runs at most once per game update, not every mouse-move frame:
  91 queries in 436 frames at 0.032 ms each. It reads on the Unity thread between game updates (the same point
  every snapshot read uses).
- **First click in a room.** The walk mesh is parsed off the main thread: 204-218 ms on x-left, about 110 ms on
  x-boss. A click made before then waits as a pending click and starts when the mesh is ready.

## 6. Tests

- **Real input path.** The self-tests click through the InputSystem: a virtual Mouse with queued state events,
  `PressKey`, and a virtual Gamepad for `--click-move-pad`. They don't call the controller directly.
- **EditMode coverage** includes the funnel, blocked triangles, the 24 u snap rule, cancel priority, and (new)
  the talk confirm rule.
- **Touch.** Not driven live. The single-finger short tap shares the pointer path (read only).

## 7. Camera modes and touch

- **Camera modes.** Third and First person refuse locked-mouse clicks (live) and walk with a free cursor (live).
  Free camera cancels.
- **Left for later** (agreed with the lane): multi-finger gestures and pad-cursor walking. Add a live touch tap
  test.

## Checks run

**At the merged head a9f7a9d5** (ffxu-dev d08f798d merged in):

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test`: EditMode 1294 total, 1287 passed, 0 failed, 7 skipped.
  - Two earlier runs at c97ab263 each failed one test, `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos`
    (104 ms against its 100 ms limit), while the box's load average was 13-14.
  - That test belongs to the lua-mods lane and nothing here touches Modding. The same test failed in
    atel-breaks' run at 09:43, and other worktrees time it at 43-131 ms.
  - The next run passed it at 49 ms. Follow-up for lua-mods: a wall-clock limit in an EditMode test is load
    sensitive.
- Native: `tools/native.sh build linux`, `install-unity linux`, `test` 287 passed, 0 failed, 3 ignored; clippy
  clean (0 warnings). `FFX_GAME_DIR` was set.
- Click-to-move self-test, save 7, x-left, 3 runs in a row: 3/3 PASS (110300, 110349, 110445).
  - Every stage passed: review A-D (including the focused-text-field click), stage 2 detour arriving dry, Third
    and First person, and the talk to worker 18 (predicted 18, confirms 1).
- Sweep `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, worst mean RGB difference
  9.243/255.
- `python3 -I tools/check-privacy.py`: clean.

**Earlier, at c289e7a2 (before the merge):** EditMode 1268/1261/0/7; sweep 3/3 exact (9.245); self-test
PASS on x-boss and twice on x-left; stage 2 water stops on 3 x-left runs.

## Pictures

All under `.scratch/click-to-move/review/`.

- `pics7x/` (x-left GPU):
  - 01-walk-start (ground ring)
  - 03-detour-start, 03b-detour-stopped-swimming
  - 06-third-person-walk, 07-first-person-walk
  - 08-talk-hover (outline), 09-talk-started
  - r1-r4 clicks under the operations menu, debug launcher, F12 panel and game menu
- `pics7/` (x-boss): r1-r4.

## Follow-ups (not built)

1. Water: a click on the lagoon floor (part of the walk mesh) walks Tidus into the water, and the game takes
   control. The walk stops safely. Refuse targets under the room's water level, or keep steering while
   swimming; this needs the per-room water level (`Sg_SetSuimen`). The self-test side is fixed (a9f7a9d5).
2. Slot-0 synthetic pad stays connected for the session; release it after idle, or document it.
3. Talk refused: try a step closer or a harder turn before giving up.
4. Exit triggers: document walk-into-exit, or refuse those clicks.
5. A live touch-tap self-test; multi-finger and pad-cursor walking stay open.
6. Lua-mods: `NativeCapsStopHugeAllocationsAndPatternDos` uses a 100 ms wall-clock limit that fails under box
   load (104 ms seen here and in atel-breaks).
