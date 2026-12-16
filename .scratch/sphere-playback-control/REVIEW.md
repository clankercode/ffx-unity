land with follow-ups
reviewed head a968229a0

# Review B444 sphere-playback-control (Opus, high)

The lane's head was 2cec5827d. I merged ffxu-dev at 2d5cde9ce; the merge brought native changes, so I rebuilt and
installed the native library before the player build. My fix is a968229a0.

## Findings

1. **Bug, fixed (a968229a0): the "leader drawn 10 in a row" latch counted frames, not updates.**
   `SceneHold.Tick` runs once per Unity frame. The game often shows one update across many frames: at 60-240 fps,
   during a room's load hold, or while paused. In those cases the walker's draw on the room's first update reached
   10 frames and latched "field", so the scene was never held. That is the bug this lane fixes, and it came back on
   any fast player. The run now grows only when `s.Update` changes. The lane's live run probably passed because its
   headless player ran near the game's own update rate (not measured).
   - New test: `ManyFramesOfOneUpdateAreOneDraw`. It failed before the fix (11/12) and passes after it.
2. **False holds: none found.**
   - "Leader drawn" is `GameStateView.Drawn`, which reads the game's own draw state: the render instance's drawn
     byte, the hide bits, alpha and a non-zero matrix. FFXU's first-person hiding (`forceRenderingOff` on Unity
     renderers) and see-through/fade (B104/B115) never touch the game's state, so they can't fool it.
   - Culling by FFXU's own cameras after the latch keeps the room a field (test
     `ALeaderCulledAfterItWasDrawnKeepsTheField`). The free camera (B458) is the same case.
   - Every hold also needs save availability 2, which the game sets only when it refuses its menu here. Normal field
     rooms, dark rooms, swimming, vehicles and party changes give availability 1 with the leader drawn.
   - Blitzball and minigames run with control off or with a drawn player, so the rule never applies to them.
   - 2D rooms draw their leader through the same instance.
   - The hold ends at once when the leader is drawn or control drops, and it resets on a map or level change (tests
     `ALeaderDrawnNowBreaksTheHold` and `TheHoldEndsWithTheRoomAndWithControl`).
3. **Census: 1 hold in 395 owner snapshots, and it is the sphere.**
   - 135 snapshots have control on with the leader drawn: 0 held.
   - 13 have control on, no battle and no leader drawn. 12 of those have the main menu open (MainMask 131072:
     klyt00, mihn00 ×2, mtgz01 ×2, sins04 ×5, nagi00, zkrn02) and are excluded by GameMenu. The 13th is the sphere
     (mihn01, map 381), which holds.
   - Airship NavMap (hiku21) and blitz snapshots never match.
   - Live on developer saves 5 (Besaid cdsp00, map 71) and 41 (Kilika kino02, map 119), each in first and third
     person: 0 holds. Each run logged "leader drawn ... never held here" 3-6 updates into the room.
   - I didn't sweep all 110 developer saves: each needs a ~45 s player run, and x-boss is busy. That is follow-up 3.
4. **Direction suppression: nothing stays stuck.**
   - `GameInput.SuppressDirectionalInput` is reset every frame by `FieldMenuView.SyncHorizontalNav` and set again by
     GameHost while the hold is on.
   - Keyboard arrows/WASD are cleared, and pad directions go through `SuppressPadDirections`.
   - When the hold ends, `BlockDirectionalHeld()` keeps a held key blocked until it is released, so the player
     doesn't start walking on a key held from the scene.
   - Click-to-move: a walk in progress is cancelled (`WalkCancelReason.ControlLost`), and new clicks are refused
     because they start only under `SceneHold.PlayerControl`.
   - Lua `control` follows the hold (ModRuntime).
5. **Other spheres.**
   - kamm0300 and mamm0000 never call ControlEnable: control stays off, so they work without the hold.
   - mimm0200 has six ControlEnable/Disable pairs a few instructions apart. Those windows are far shorter than the
     30-update settle, so they never hold.
   - gemm0100 (worker 0: SetPos, ChrHide(0), ControlEnable) may be a second scene like isho0000. Not checked live
     (follow-up 1).
6. **Clip flip: the clip tool's doing, not this lane's.**
   `PoseSelfTest.WatchClip` (B40) captures with `ScreenCapture.CaptureScreenshotIntoRenderTexture`, reads it back with
   `AsyncGPUReadback`, and encodes the rows with `ImageConversion.EncodeNativeArrayToJPG`. Nothing flips the rows in
   between, so they come out bottom first; the method's own header says "flip them to read". B455
   clip-end-of-frame owns that tool.
7. **Cost: holds up, by reading (not measured).**
   - Each frame: one pass over the actor list, one P/Invoke returning an atomic (`ffxu_save_availability`), and the
     GameMenu bit checks.
   - `ZeroSize` and `MachineShowsScreen` are pure checks. Logging happens only on a state change or once per room.
   - Nothing allocates in steady state.

## Fixes

- a968229a0 `lane(sphere-playback-control): count drawn updates, not frames`: `SceneHold.cs` plus the test
  `ManyFramesOfOneUpdateAreOneDraw`.

## Checks

- `tools/unity.sh check` after the merge and after the fix: compile ok.
- Red, before the fix: 12 tests, 11 passed, 1 failed (`.scratch/sphere-playback-control/review/red.xml`).
- Green, the brief's filter
  (`Sphere|Camera|ThirdPerson|ClickToMove|CutsceneSkip|MapView|BugReport|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`):
  783/783, 0 failed (`.scratch/sphere-playback-control/review/green.xml`).
- Native: `tools/native.sh build linux` and `install-unity linux` succeeded; then `tools/unity.sh build linux64`
  succeeded.
- Live on x-left, headless, developer saves only, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-playback-review`
  (logs in `.scratch/sphere-playback-control/review/run-*.log`):
  - devsave 93 → warp 381 (sphere), third person: "ffx scene hold: on at map 381 (is/isho0000)". Self-test PASS,
    60 s watch.
  - devsave 5 (cdsp00), third and first person: "never held here", 0 holds, PASS.
  - devsave 41 (kino02), third and first person: "never held here", 0 holds, PASS.
- Run folders: x-left `sphere-playback-review` removed (`xleft.sh clean --all`); I made none on x-boss.

## Follow-ups

1. gemm0100 (Gagazet sphere?): worker 0 runs ChrHide(0) then ControlEnable. Check live whether it needs the hold or is
   already a drawn-leader scene.
2. `PoseSelfTest.WatchClip` writes JPEG rows bottom first (the upside-down clip). This belongs to B455.
3. Sweep every developer save headless for "scene hold: on" lines once x-boss/x-left have room (~110 × 45 s).
4. Mouse-look/camera drag isn't part of direction suppression. The game camera owns the scene and FFXU's cameras give
   way, so it has no effect today. If a free-look camera that ignores PlayerControl is ever added, check it.

## Owner check

Watch Yuna's sphere at the Mi'ihen agency:
- WASD and clicks do nothing;
- the game's camera frames the scene;
- the minimap stays off;
- a bug report says cutscene;
- walking in the field afterwards works.

If you can, play it on a high-refresh display (120 Hz or more). That is the case the review fix covers.

## Pictures

- Review, live x-left, fixed build: `.scratch/sphere-playback-control/review/shots/sphere-watch-03.png` and
  `sphere-watch-05.png` (the game's camera on Wakka, no minimap, Yuna's subtitle).
- Lane: `.scratch/sphere-playback-control/live-fix/watch-02.png` … `watch-08.png`, `clip-sheet.png`,
  `sphere-playback-upright.mp4` (the flipped copy of the upside-down clip).
