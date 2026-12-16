land with follow-ups
reviewed head f5379970e

# B455 clip-end-of-frame: lead review

Reviewer: the lead (small dev-tool lane; the implementer, glm-5.4, viewed no pictures, so the lead did).

## Findings
- FrameClip.Frame refuses a frame unless RenderPipelineManager.endFrameRendering has fired for this Time.frameCount;
  refused frames are counted, logged in frames.csv and warned once. The hook is installed only when a FrameClip is
  made (self-tests), so normal play has no new per-frame work.
- Both off-path callers (FollowSmoothSelfTest, AirshipLanguageSelfTest) now capture after WaitForEndOfFrame; the
  radar clip's update column is now the game update, not the frame counter.
- EndOfFrameScan pins every FrameClip.Frame call in Assets/FFXU to the end-of-frame path (census 25 calls, 2 off
  before, 0 after).

## Pictures (looked at by the lead)
- radar-x3.mp4 (frame at 2 s): the airship destination list and world map, upright, full brightness. B451's clips
  were near black.
- shop-hold.mp4 (frame at 3 s): the item shop with the cursor on Ability Distiller, upright.
- The raw JPEG stills are upside down. That is expected: frames.csv says the rows are bottom first and to flip when
  encoding, which the mp4s do.

## Checks (lane)
- compile ok; filtered EditMode 106/106; red first (8/11 with the old callers).
- x-left: radar x1/x3 300 frames each, 0 skipped, 0 refused; shop hold 359 frames, 0 refused, 13.2/13.4 Hz.

## Follow-ups (BACKLOG)
- 139 other immediate ScreenCapture calls in Runtime (39 syntactically off the end-of-frame path): one shared recorder.
- About 20 clip log lines print frames/skipped but not refused.
- The scan finds clips by declared name or "var x = new FrameClip("; a cast hides one.
