land with follow-ups
reviewed head 6cb1cbde1 (lead delta review of 4b921db51..6cb1cbde1: "walks let go short of exits; fail names cause")

## Findings
- MapExit.KeepClear (25) is the one value: FieldLoopPlanner.ExitMargin and ShowcaseMath.WalkExitMargin both alias it;
  the planner's behaviour is unchanged (same constant), and the test pins the two equal.
- The stop rule (within the margin AND nearer than where the stick began) is sound: a walk that starts by a door (save
  spheres often sit by one) and walks away is not stopped; turning back is. Rooms without readable map data get no
  exits (+inf) and behave as before.
- Cost: exits are parsed once per walk / once per clip (only when a `stick` action is in the timeline); the per-frame
  check is a short loop over the exit lines while a stick is held. Self-test only, never in a normal launch.
- A room change that still gets through keeps failing the clip (unchanged), and the fail line now names its cause
  (short / late steps / off pace / audio not in step) and carries the audio line.
- Test AHeldStickLetsGoShortOfAnExitButWalksAwayFromOne covers the XZ distance (height ignored, past a line's end, no
  exits), the margin, away vs back, and the shared value.
- Nit (fix before landing): in ShowcaseClip.cs the new RoomExits was inserted between PlayerRoot's `<summary>` and
  PlayerRoot, so RoomExits now has two summaries and PlayerRoot none. Move "The leader's drawn root..." back onto
  PlayerRoot.

## Checks (lane's)
- compile ok; filtered EditMode (ShowcaseClip|FrameClip|WarpWait|WalkModel|FieldLoop|ClickToMove|...) 252 total,
  250 passed, 0 failed, 2 skipped.

## Follow-ups
- Live proof: the next walk takes (s07 scouts, 09-r3) should show a "walk stopped ... from an exit" or "stick let go"
  line where a walk was aimed at a door, and no room change.
- Earlier follow-ups from the tooling review still stand (PullFrames 1 ms main-thread sleep, HideOverlays closure every
  16th frame, WarpWait scan-rule doc).

Owner check: none (dev tooling only).
