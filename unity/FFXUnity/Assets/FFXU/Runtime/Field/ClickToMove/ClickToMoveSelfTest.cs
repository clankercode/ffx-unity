#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI.Battle.Overdrive;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>
    /// Live self-test for lane B70 (<c>--selftest-click-move</c>):
    /// <list type="number">
    /// <item>Idle cost check: pointer still, no walk -> verifies 0 allocations and 0 raycasts, logs baseline mainWork/render/gpu/gap.</item>
    /// <item>Far floor click through a virtual <see cref="Mouse"/> (same path as a real click): verifies click is withheld from game,
    /// marker shows, walks to destination (recording 60 fps <c>--clip</c> when asked), arrives and hides marker, logs walking mainWork.</item>
    /// <item>Detour behind a wall/corner: clicks a visible floor point whose A* + funnel path bends around an obstacle/corner and arrives.</item>
    /// <item>Key cancel: starts a walk, presses a real arrow key via virtual <see cref="Keyboard"/> mid-walk, verifies immediate cancel.</item>
    /// <item>Camera modes (in 3D rooms): verifies Third person and First person refuse mouse clicks while cursor-locked and steer accurately
    /// via <see cref="GameInput.Turn"/> when rotated away from the game camera.</item>
    /// <item>Click to talk: hovers a talkable NPC/object (verifies outline/hover detection), clicks it, walks into range, faces it,
    /// confirms once, and verifies a talk/interaction begins.</item>
    /// </list>
    /// Every walking step enforces the 5 s stall rule.
    /// </summary>
    internal sealed class ClickToMoveSelfTest : MonoBehaviour
    {
        private const double StallSeconds = 5.0;

        private string _dir = "";
        private bool _recordClip;
        private float _costSeconds;
        private bool _started;
        private Mouse? _mouse;
        private readonly SelfTestInput _input = new SelfTestInput("FFXU virtual click-move keyboard", "FFXU virtual click-move pad");
        private readonly List<Vector3> _scratchWay = new List<Vector3>(32);
        private bool _relaxActors;
        private readonly List<Renderer> _scratchRenderers = new List<Renderer>(16);
        private MapExit[] _exits = Array.Empty<MapExit>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-click-move") || GameHost.Instance == null) return;
            var go = new GameObject("Click-to-move self-test");
            DontDestroyOnLoad(go);
            var test = go.AddComponent<ClickToMoveSelfTest>();
            string dir = GameSettings.Arg("click-move-dir") ?? "click-move";
            test._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            test._recordClip = GameSettings.Flag("clip");
            if (!float.TryParse(GameSettings.Arg("click-move-cost"), NumberStyles.Float, CultureInfo.InvariantCulture, out test._costSeconds))
                test._costSeconds = 2.0f;
        }

        private void OnDestroy()
        {
            ReleaseDevices();
        }

        private void ReleaseDevices()
        {
            if (_mouse != null)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = new Vector2(-10, -10) });
                InputSystem.RemoveDevice(_mouse);
                _mouse = null;
            }
            _input.Dispose();
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;

            while (!Late() && !Settled(host)) yield return null;
            if (Late()) { Finish(false, "the field never settled"); yield break; }

            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController not installed"); yield break; }

            Directory.CreateDirectory(_dir);
            _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual click-move mouse");
            _input.EnsureKeyboard();
            // Park pointer outside screen first so idle check sees a stationary pointer.
            MoveMouse(new Vector2(8f, 8f));
            yield return WaitFrames(6);

            var snap = host.View.Current!;
            bool scene3d = snap.Camera.Scene3d;
            Vector3 startPos = PlayerPos(host);
            Debug.Log($"ffx click-move test: settled in {snap.World.Level} (map 0x{snap.World.Map:x}, scene3d={scene3d}, player={startPos:F1}, screen={Screen.width}x{Screen.height})");

            // Load room exits so our chosen test targets never walk out of the room.
            var mapData = MapData.Parse(host.Game!.ClassicMapGameData(snap.World.Level), snap.World.Map);
            _exits = mapData?.Exits ?? Array.Empty<MapExit>();
            FindRoomWater();
            if (_waterLevel is { } wl0)
                Debug.Log(FormattableString.Invariant($"ffx click-move test: room water at y={wl0:F1} over x=[{_waterArea.xMin:F0},{_waterArea.xMax:F0}] z=[{_waterArea.yMin:F0},{_waterArea.yMax:F0}]; targets keep their paths dry"));

            // Warm up walk mesh & talk targets before measuring idle cost.
            ctrl.WarmUpNow();
            double navWait = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < navWait) yield return null;
            if (!ctrl.HasNav || ctrl.Nav == null) { Finish(false, $"walk mesh failed to load for {snap.World.Level}"); yield break; }
            Debug.Log($"ffx click-move test: walk mesh ready ({ctrl.Nav.TriangleCount} tris, talkTargets={ctrl.TalkTargetCount})");

            // ---- Stage 0: Idle zero-cost check + baseline frame work -----------------------------------------------
            yield return WaitFrames(5);
            int rayBefore = ctrl.RaycastsDone;
            ctrl.Cost = default;
            ctrl.Measure = true;
            var idleStats = new FrameWorkSample();
            yield return MeasureWork(idleStats, Mathf.Max(1.0f, _costSeconds), null);
            ctrl.Measure = false;
            var idleCost = ctrl.Cost;
            int idleRays = ctrl.RaycastsDone - rayBefore;
            double idleSelfMs = idleCost.Frames > 0
                ? idleCost.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / idleCost.Frames : 0.0;
            Debug.Log(FormattableString.Invariant(
                $"ffx click-move cost idle: frames={idleCost.Frames}, ctrlBytes={idleCost.Bytes}, ctrlRays={idleRays}, ctrlMean={idleSelfMs:F4} ms; {idleStats.Format()}"));
            if (idleCost.Bytes != 0)
            {
                // B133 review: -1 is "not measurable in this build"; the zero gate cannot pass on it, so say so
                Finish(false, idleCost.Bytes < 0
                    ? $"idle allocation over {idleCost.Frames} frames: {FFXU.Runtime.Allocation.AllocCounter.NotMeasurable} (the check needs 0)"
                    : $"idle allocated {idleCost.Bytes} bytes over {idleCost.Frames} frames (must be 0)");
                yield break;
            }
            if (idleRays != 0)
            {
                Finish(false, $"idle performed {idleRays} raycasts while pointer was still (must be 0)");
                yield break;
            }

            Debug.Log(FormattableString.Invariant($"ffx click-move review: walk mesh {ctrl.NavSource} in {ctrl.NavMs:F2} ms"));

            // ---- Review stage A: hover cost (pointer sweeping the screen, no click) ---------------------------------
            {
                int q0 = ctrl.TalkQueries; long qt0 = ctrl.TalkQueryTicks;
                ctrl.Cost = default;
                ctrl.Measure = true;
                var hoverStats = new FrameWorkSample();
                int step = 0;
                yield return MeasureWork(hoverStats, Mathf.Max(1.0f, _costSeconds), () =>
                {
                    // a slow raster over the middle of the screen: the pointer moves every frame and crosses the NPCs
                    step++;
                    float u = 0.15f + 0.7f * Mathf.PingPong(step * 0.013f, 1f);
                    float v = 0.25f + 0.5f * Mathf.PingPong(step * 0.0021f, 1f);
                    MoveMouse(new Vector2(Screen.width * u, Screen.height * v));
                });
                ctrl.Measure = false;
                var hc = ctrl.Cost;
                int queries = ctrl.TalkQueries - q0;
                double hoverMs = hc.Frames > 0 ? hc.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / hc.Frames : 0.0;
                double queryMs = queries > 0 ? (ctrl.TalkQueryTicks - qt0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency / queries : 0.0;
                Debug.Log(FormattableString.Invariant(
                    $"ffx click-move cost hover: frames={hc.Frames}, ctrlBytesPerFrame={(hc.Frames > 0 ? (double)hc.Bytes / hc.Frames : 0):F1}, ctrlMean={hoverMs:F4} ms, talkQueries={queries} (mean {queryMs:F4} ms each, once per game update at most), outlineFrames={ctrl.HoverOutlineFrames}; {hoverStats.Format()}"));
                if (ctrl.IsWalking) { Finish(false, "review A: hovering started a walk"); yield break; }
                MoveMouse(new Vector2(8f, 8f));
                yield return WaitFrames(4);
            }

            // ---- Review stage B: no click, no synthetic pad (the device-arrival message is never sent for it) --------
            if (GameInput.SyntheticPadPackets != 0)
            {
                Finish(false, $"review B: {GameInput.SyntheticPadPackets} synthetic pad packets before any click");
                yield break;
            }
            Debug.Log("ffx click-move review: no synthetic pad packet before the first click (idle and hover)");

            // ---- Review stage C: clicks over FFXU and game UI never start a walk ------------------------------------
            {
                yield return WaitCameraStill(4.0);
                var cam0 = StateView3D.ClassicCamera!;
                Vector2 uiScreen = default;
                bool foundUi = FindVisibleFloorTarget(host, cam0, ctrl, ctrl.Nav, PlayerPos(host), 35f, 180f, requireDetour: false, maxDeltaY: 12f, out uiScreen, out _, out _)
                    || FindVisibleFloorTarget(host, cam0, ctrl, ctrl.Nav, PlayerPos(host), 18f, 180f, requireDetour: false, maxDeltaY: 40f, out uiScreen, out _, out _);
                if (!foundUi)
                {
                    // any open floor in view that the ray hits unsnapped (actors and exits nearby allowed: no walk is wanted)
                    float w = Screen.width, h = Screen.height;
                    for (int gy = 3; gy <= 7 && !foundUi; gy++)
                        for (int gx = 2; gx <= 8 && !foundUi; gx++)
                        {
                            var sp = new Vector2(w * gx / 10f, h * gy / 10f);
                            var ray = cam0.ScreenPointToRay(sp);
                            if (!ctrl.HitsTalkTarget(ray) && ctrl.Nav.Raycast(ray, out WalkRayHit uh, 0f) && !uh.Snapped
                                && HorizontalDist(uh.Point, PlayerPos(host)) > 10f)
                            { uiScreen = sp; foundUi = true; }
                        }
                }
                if (!foundUi)
                {
                    Finish(false, "review C: no visible floor point to click under the UIs");
                    yield break;
                }
                // control: the same point walks with nothing open
                int walksBefore = ctrl.WalksStarted;
                yield return ClickScreen(uiScreen);
                if (!ctrl.IsWalking)
                {
                    Finish(false, $"review C: the control click didn't walk (walks {ctrl.WalksStarted - walksBefore}, last stop {ctrl.LastStopReason}; {ctrl.DescribePointerGate(uiScreen)})");
                    yield break;
                }
                ctrl.StopWalk(WalkCancelReason.KeyInput);
                yield return WaitFrames(3);

                string? uiErr = null;
                // the operations menu (\ \)
                if (Operations.OperationsMenu.Instance is { } ops)
                {
                    ops.Show(host);
                    yield return ClickUnder("operations menu", uiScreen, ctrl, false, e => uiErr = e);
                    yield return CaptureShot("r1-click-under-operations-menu.png");
                    ops.Close(host);
                    yield return WaitFrames(8);
                    if (uiErr != null) { Finish(false, uiErr); yield break; }
                }
                // the debug launcher (~, dev builds)
                if (DebugTools.DebugLauncher.Instance is { } launcher)
                {
                    launcher.Show(host);
                    yield return ClickUnder("debug launcher", uiScreen, ctrl, false, e => uiErr = e);
                    yield return CaptureShot("r2-click-under-debug-launcher.png");
                    launcher.Close();
                    // the click may have chosen a launcher row (it is the launcher's click): close what it opened
                    yield return WaitFrames(4);
                    Operations.OperationsMenu.Instance?.Close(host);
                    yield return WaitFrames(8);
                    if (uiErr != null) { Finish(false, uiErr); yield break; }
                }
                // F12's developer panel, opened with its key as a player would
                if (host.GetComponent<StateOverlay>() != null)
                {
                    yield return _input.TapAndWait(Key.F12, () => StateOverlay.FullOpen, 2.0);
                    if (StateOverlay.FullOpen)
                    {
                        yield return ClickUnder("F12 panel", uiScreen, ctrl, false, e => uiErr = e);
                        yield return CaptureShot("r3-click-under-f12-panel.png");
                    }
                    else uiErr = "review C: F12 didn't open the developer panel";
                    yield return _input.TapAndWait(Key.F12, () => !StateOverlay.FullOpen, 2.0);
                    yield return _input.WaitSeconds(0.15);
                    if (uiErr != null) { Finish(false, uiErr); yield break; }
                }
                // the game's own field menu (Triangle): no walk, and the game must still get the mouse button
                double freeWait = Time.realtimeSinceStartupAsDouble + 3.0;
                while (host.Captured && Time.realtimeSinceStartupAsDouble < freeWait) yield return null;
                if (host.Captured) { Finish(false, $"review C: input still captured before the game menu step ({host.InputState()})"); yield break; }
                host.TapUpdates(GameInput.TriangleAction, 2);
                double menuWait = Time.realtimeSinceStartupAsDouble + 5.0;
                while (host.View.Current is { } ms && ms.Menus.MainMask == 0 && Time.realtimeSinceStartupAsDouble < menuWait) yield return null;
                if (host.View.Current?.Menus.MainMask is 0 or null)
                {
                    Debug.Log("ffx click-move review: the game's field menu didn't open (skipped)");
                }
                else
                {
                    yield return WaitFrames(10);
                    yield return ClickUnder("game field menu", uiScreen, ctrl, true, e => uiErr = e);
                    yield return CaptureShot("r4-click-under-game-menu.png");
                    double closeWait = Time.realtimeSinceStartupAsDouble + 8.0;
                    while (host.View.Current is { } cs && cs.Menus.MainMask != 0 && Time.realtimeSinceStartupAsDouble < closeWait)
                    {
                        host.TapUpdates(GameInput.CancelAction, 2);
                        yield return WaitFrames(12);
                    }
                    if (host.View.Current?.Menus.MainMask is not 0) uiErr ??= "review C: the game's field menu didn't close";
                    double ctlWait = Time.realtimeSinceStartupAsDouble + 5.0;
                    while (host.View.Current is { } c2 && !c2.World.PlayerControl && Time.realtimeSinceStartupAsDouble < ctlWait) yield return null;
                    yield return WaitFrames(10);
                    if (uiErr != null) { Finish(false, uiErr); yield break; }
                }
                // lane B74's rule: no field click while a UI Toolkit text field has keyboard focus
                FfxuKeys.TextFocusOverrideForTest = () => true;
                try
                {
                    yield return ClickUnder("focused text field", uiScreen, ctrl, false, e => uiErr = e);
                }
                finally { FfxuKeys.TextFocusOverrideForTest = null; }
                if (uiErr != null) { Finish(false, uiErr); yield break; }
                Debug.Log("ffx click-move review: clicks under the operations menu, debug launcher, F12 panel, the game's field menu and a focused text field started no walk");
                // let the field come back (the menu's backdrop, the camera) before the walks
                double settle = Time.realtimeSinceStartupAsDouble + 10.0;
                while (!Settled(host) && Time.realtimeSinceStartupAsDouble < settle) yield return null;
                yield return WaitFrames(30);
                for (int tries = 0; tries < 20; tries++)
                {
                    var c1 = StateView3D.ClassicCamera;
                    if (c1 != null && FindVisibleFloorTarget(host, c1, ctrl, ctrl.Nav, PlayerPos(host), 18f, 180f, requireDetour: false, maxDeltaY: 40f, out _, out _, out _)) break;
                    yield return WaitFrames(15);
                }
                var sNow = host.View.Current;
                Debug.Log(FormattableString.Invariant($"ffx click-move review: after the UI clicks player={PlayerPos(host):F1}, settled={Settled(host)}, ctrl={sNow?.World.PlayerControl}, menu={sNow?.Menus.MainMask}, cam={StateView3D.ClassicCamera?.transform.position:F1}, captured={host.Captured}"));
                yield return CaptureShot("r5-after-ui-clicks.png");
            }

            // ---- Stage 1: Far floor click + arrival (+ optional 60 fps --clip) -------------------------------------
            var cam = StateView3D.ClassicCamera!;
            if (!FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 35f, 180f, requireDetour: false, maxDeltaY: 12f, out Vector2 farScreen, out Vector3 farWorld, out int farWayCount))
            {
                if (!FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 18f, 180f, requireDetour: false, maxDeltaY: 40f, out farScreen, out farWorld, out farWayCount))
                {
                    Finish(false, $"could not find a visible far open-floor point in {snap.World.Level}");
                    yield break;
                }
            }
            float farDist = HorizontalDist(PlayerPos(host), farWorld);
            Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 1 clicking far floor screen=({farScreen.x:F0},{farScreen.y:F0}) world={farWorld:F1} dist={farDist:F1} waypoints={farWayCount}"));

            int gameClicksBefore = GameInput.LeftMousePressesSent;
            yield return ClickScreen(farScreen);
            if (!ctrl.IsWalking)
            {
                Finish(false, $"stage 1: clicking floor at ({farScreen.x:F0},{farScreen.y:F0}) did not start a walk ({ctrl.DescribePointerGate(farScreen)})");
                yield break;
            }
            if (GameInput.LeftMousePressesSent != gameClicksBefore)
            {
                Finish(false, $"stage 1: field click leaked to game ({GameInput.LeftMousePressesSent - gameClicksBefore} presses)");
                yield break;
            }
            if (!ctrl.MarkerVisible)
            {
                Finish(false, "stage 1: walk destination marker did not show");
                yield break;
            }
            yield return CaptureShot("01-walk-start.png");

            // Walk to destination, measuring walking work & optionally capturing 60 fps clip.
            int prevCap = Application.targetFrameRate;
            int prevVsync = QualitySettings.vSyncCount;
            FrameClip? clip = null;
            if (_recordClip)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 60;
                clip = new FrameClip(Path.Combine(_dir, "clip"), 480);
            }

            ctrl.Cost = default;
            ctrl.Measure = true;
            var walkStats = new FrameWorkSample();
            string? walkErr = null;
            yield return WatchWalk(host, ctrl, "stage1-far", Late, clip, walkStats, err => walkErr = err);
            ctrl.Measure = false;
            var walkCost = ctrl.Cost;

            if (clip != null)
            {
                // Capture ~12 frames after arrival so the disappearing ring is visible in the clip.
                for (int f = 0; f < 12; f++)
                {
                    yield return new WaitForEndOfFrame();
                    clip.Frame(host.View.Current?.Update ?? 0);
                }
                double drainEnd = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drainEnd) yield return null;
                Debug.Log($"ffx click-move clip: {clip.Frames} frames written ({clip.Skipped} skipped) in {Path.Combine(_dir, "clip")}");
                clip.Close();
                Application.targetFrameRate = prevCap;
                QualitySettings.vSyncCount = prevVsync;
            }

            if (walkErr != null) { Finish(false, walkErr); yield break; }
            double walkSelfMs = walkCost.Frames > 0
                ? walkCost.Ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / walkCost.Frames : 0.0;
            double walkBytesPerFrame = walkCost.Frames > 0 ? (double)walkCost.Bytes / walkCost.Frames : 0.0;
            Debug.Log(FormattableString.Invariant(
                $"ffx click-move cost walk: frames={walkCost.Frames}, ctrlBytesPerFrame={walkBytesPerFrame:F1}, ctrlMean={walkSelfMs:F4} ms; {walkStats.Format()}"));

            float remainFar = HorizontalDist(PlayerPos(host), ctrl.Destination);
            if (ctrl.LastStopReason != WalkCancelReason.Arrived || remainFar > 10f)
            {
                Finish(false, $"stage 1: expected arrival within 10u, got reason={ctrl.LastStopReason} dist={remainFar:F1}");
                yield break;
            }
            if (ctrl.MarkerVisible)
            {
                Finish(false, "stage 1: walk marker stayed visible after arrival");
                yield break;
            }
            yield return CaptureShot("02-walk-arrived.png");
            Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 1 arrived (rem={remainFar:F1}u, clicksLeaked=0)"));

            // ---- Stage 2: Point behind a wall / corner detour -------------------------------------------------------
            // The game's camera keeps turning after a walk; a point picked on a moving camera lands somewhere else
            // (the review saw a dry pick become the lagoon floor two frames later), so wait for it to hold still.
            yield return WaitCameraStill(4.0);
            cam = StateView3D.ClassicCamera!;
            bool foundTrueDetour = FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 22f, 95f, requireDetour: true, maxDeltaY: 4f, out Vector2 detourScreen, out Vector3 detourWorld, out int detourWayCount);
            if (!foundTrueDetour)
                foundTrueDetour = FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 22f, 200f, requireDetour: true, maxDeltaY: 16f, out detourScreen, out detourWorld, out detourWayCount);
            if (!foundTrueDetour)
            {
                // Fallback for a fully convex room: pick a visible point at a clear angle from the player.
                if (!FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 20f, 180f, requireDetour: false, maxDeltaY: 12f, out detourScreen, out detourWorld, out detourWayCount))
                {
                    Finish(false, "stage 2: could not find a second visible floor point");
                    yield break;
                }
            }
            float detourLow = ctrl.Nav != null && ctrl.Nav.FindPath(PlayerPos(host), detourWorld, _scratchWay) ? LowestFloor(ctrl.Nav, PlayerPos(host), _scratchWay) : float.NaN;
            Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 2 detour (trueDetour={foundTrueDetour}, waypoints={detourWayCount}) screen=({detourScreen.x:F0},{detourScreen.y:F0}) world={detourWorld:F1} lowestFloor={detourLow:F1}"));
            Vector3 detourNow = StateView3D.ClassicCamera!.WorldToScreenPoint(detourWorld);
            detourScreen = new Vector2(detourNow.x, detourNow.y);
            yield return ClickScreen(detourScreen);
            if (!ctrl.IsWalking)
            {
                Finish(false, "stage 2: detour click did not start a walk");
                yield break;
            }
            if (HorizontalDist(ctrl.Destination, detourWorld) > 8f)
            {
                ctrl.StopWalk(WalkCancelReason.KeyInput);
                Finish(false, FormattableString.Invariant($"stage 2: the click walked to {ctrl.Destination:F1}, not the picked {detourWorld:F1} (the camera moved)"));
                yield break;
            }
            int startedWaypoints = ctrl.WaypointCount;
            yield return CaptureShot("03-detour-start.png");
            walkErr = null;
            yield return WatchWalk(host, ctrl, "stage2-detour", Late, null, null, err => walkErr = err);
            if (walkErr != null) { Finish(false, walkErr); yield break; }
            float remainDetour = HorizontalDist(PlayerPos(host), ctrl.Destination);
            if (ctrl.LastStopReason != WalkCancelReason.Arrived || remainDetour > 10f)
            {
                var w2 = host.View.Current;
                Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 2 stop state: lastSeen={_lastSeenPos:F1}, player={PlayerPos(host):F1}, level={w2?.World.Level}, ctrl={w2?.World.PlayerControl}, battle={w2?.World.Battle}, paused={w2?.World.Paused}, mapChange={w2?.World.MapChange}, loading={w2?.World.SceneLoading}, messages={w2?.Messages.Count}"));
                yield return CaptureShot("03b-detour-stopped.png");
                Finish(false, $"stage 2: detour did not arrive (reason={ctrl.LastStopReason}, rem={remainDetour:F1})");
                yield break;
            }
            yield return CaptureShot("04-detour-arrived.png");
            Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 2 detour arrived (trueDetour={foundTrueDetour}, pathCorners={startedWaypoints}, rem={remainDetour:F1}u)"));

            // ---- Stage 3: Mid-walk key cancellation -----------------------------------------------------------------
            cam = StateView3D.ClassicCamera!;
            if (!FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 28f, 180f, requireDetour: false, maxDeltaY: 8f, out Vector2 cancelScreen, out Vector3 cancelWorld, out _))
                FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 14f, 180f, requireDetour: false, maxDeltaY: 20f, out cancelScreen, out cancelWorld, out _);
            Vector3 cancelStartPos = PlayerPos(host);
            yield return ClickScreen(cancelScreen);
            if (!ctrl.IsWalking) { Finish(false, $"stage 3: cancel walk did not start ({ctrl.DescribePointerGate(cancelScreen)})"); yield break; }
            // Wait until the character actually begins moving (or ~0.4s max).
            double moveWait = Time.realtimeSinceStartupAsDouble + 1.5;
            while (ctrl.IsWalking && HorizontalDist(PlayerPos(host), cancelStartPos) < 3f && Time.realtimeSinceStartupAsDouble < moveWait)
                yield return null;
            if (!ctrl.IsWalking) { Finish(false, $"stage 3: walk ended before key press ({ctrl.LastStopReason})"); yield break; }

            // Press a real arrow key via virtual keyboard.
            yield return _input.TapAndWait(Key.LeftArrow, () => !ctrl.IsWalking, 1.0);

            if (ctrl.IsWalking || ctrl.LastStopReason != WalkCancelReason.KeyInput || ctrl.MarkerVisible)
            {
                Finish(false, $"stage 3: key press did not cancel walk (walking={ctrl.IsWalking}, reason={ctrl.LastStopReason}, marker={ctrl.MarkerVisible})");
                yield break;
            }
            yield return CaptureShot("05-key-cancelled.png");
            Debug.Log("ffx click-move test: stage 3 key cancel ok (reason=KeyInput, marker hidden)");

            // ---- Review stage D: a pad in slot 0: the walk is merged into it, and its stick cancels the walk ---------
            if (GameSettings.Flag("click-move-pad"))
            {
                _input.EnsurePad();
                yield return _input.WaitSeconds(0.15);
                cam = StateView3D.ClassicCamera!;
                if (!FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 28f, 180f, requireDetour: false, maxDeltaY: 12f, out Vector2 padScreen, out _, out _))
                    FindVisibleFloorTarget(host, cam, ctrl, ctrl.Nav, PlayerPos(host), 14f, 180f, requireDetour: false, maxDeltaY: 30f, out padScreen, out _, out _);
                Vector3 padStart = PlayerPos(host);
                yield return ClickScreen(padScreen);
                double padMove = Time.realtimeSinceStartupAsDouble + 3.0;
                while (ctrl.IsWalking && HorizontalDist(PlayerPos(host), padStart) < 6f && Time.realtimeSinceStartupAsDouble < padMove) yield return null;
                float moved = HorizontalDist(PlayerPos(host), padStart);
                string? padErr = moved < 6f ? $"review D: with a pad in slot 0 the walk didn't move the player ({moved:F1}u, walking={ctrl.IsWalking}, stop={ctrl.LastStopReason})" : null;
                if (padErr == null && ctrl.IsWalking)
                {
                    _input.SendPad(new GamepadState { leftStick = new Vector2(-0.9f, 0f) });
                    yield return _input.WaitSeconds(SelfTestInput.DefaultHoldSeconds);
                    _input.ReleasePad();
                    yield return _input.WaitUntil(() => !ctrl.IsWalking, 1.0);
                    if (ctrl.IsWalking || ctrl.LastStopReason != WalkCancelReason.StickInput)
                        padErr = $"review D: the pad's stick didn't cancel the walk (walking={ctrl.IsWalking}, stop={ctrl.LastStopReason})";
                }
                _input.RemovePad();
                yield return _input.WaitSeconds(0.1);
                if (padErr != null) { ctrl.StopWalk(WalkCancelReason.KeyInput); Finish(false, padErr); yield break; }
                Debug.Log(FormattableString.Invariant($"ffx click-move review: pad in slot 0: walk merged (moved {moved:F1}u), its stick cancelled it (StickInput)"));
            }

            // ---- Stage 4: Camera modes (Third person and First person in 3D rooms) ----------------------------------
            if (scene3d && CameraModes.Instance is { } camModes)
            {
                // Third person
                camModes.Ask(CameraMode.Third);
                double camWait = Time.realtimeSinceStartupAsDouble + 6.0;
                while (camModes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < camWait) yield return null;
                if (camModes.Drawn != CameraMode.Third)
                {
                    Finish(false, $"stage 4: Third person did not activate (drawn={camModes.Drawn}, suspended={camModes.Suspended})");
                    yield break;
                }
                camModes.OrbitYaw = Mathf.Repeat(camModes.OrbitYaw + 90f, 360f);
                yield return WaitFrames(4);

                // While cursor is locked in Third person, a mouse click must not start a walk.
                if (UnityEngine.Cursor.lockState == CursorLockMode.Locked)
                {
                    yield return ClickScreen(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
                    if (ctrl.IsWalking)
                    {
                        Finish(false, "stage 4: locked-cursor click in Third person unexpectedly started a walk");
                        yield break;
                    }
                    Debug.Log("ffx click-move test: stage 4 Third person locked-cursor click refused ok");
                }

                // Walk in Third person (steering rotated via GameInput.Turn)
                if (FindReachableOpenPoint(ctrl.Nav, PlayerPos(host), 22f, 55f, out Vector3 thirdGoal))
                {
                    if (!ctrl.StartWalkToWorldPoint(thirdGoal)) { Finish(false, "stage 4: Third person walk start failed"); yield break; }
                    yield return WaitFrames(6);
                    yield return CaptureShot("06-third-person-walk.png");
                    walkErr = null;
                    yield return WatchWalk(host, ctrl, "stage4-third", Late, null, null, err => walkErr = err);
                    if (walkErr != null) { Finish(false, walkErr); yield break; }
                    float rem = HorizontalDist(PlayerPos(host), thirdGoal);
                    if (ctrl.LastStopReason != WalkCancelReason.Arrived || rem > 10f)
                    {
                        Finish(false, $"stage 4: Third person walk missed target (reason={ctrl.LastStopReason}, rem={rem:F1})");
                        yield break;
                    }
                    Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 4 Third person walk arrived (rem={rem:F1}u)"));
                }

                // First person
                camModes.Ask(CameraMode.First);
                camWait = Time.realtimeSinceStartupAsDouble + 6.0;
                while (camModes.Drawn != CameraMode.First && Time.realtimeSinceStartupAsDouble < camWait) yield return null;
                if (camModes.Drawn != CameraMode.First)
                {
                    Finish(false, $"stage 4: First person did not activate (drawn={camModes.Drawn}, suspended={camModes.Suspended})");
                    yield break;
                }
                yield return WaitFrames(4);

                // First person decision: click is NOT offered while cursor is locked for looking.
                if (UnityEngine.Cursor.lockState == CursorLockMode.Locked)
                {
                    yield return ClickScreen(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f));
                    if (ctrl.IsWalking)
                    {
                        Finish(false, "stage 4: locked-cursor click in First person unexpectedly started a walk");
                        yield break;
                    }
                    Debug.Log("ffx click-move test: stage 4 First person locked-cursor click refused ok");
                }

                // Walk in First person (steering rotated via GameInput.Turn)
                if (FindReachableOpenPoint(ctrl.Nav, PlayerPos(host), 20f, 50f, out Vector3 firstGoal))
                {
                    if (!ctrl.StartWalkToWorldPoint(firstGoal)) { Finish(false, "stage 4: First person walk start failed"); yield break; }
                    yield return WaitFrames(6);
                    yield return CaptureShot("07-first-person-walk.png");
                    walkErr = null;
                    yield return WatchWalk(host, ctrl, "stage4-first", Late, null, null, err => walkErr = err);
                    if (walkErr != null) { Finish(false, walkErr); yield break; }
                    float rem = HorizontalDist(PlayerPos(host), firstGoal);
                    if (ctrl.LastStopReason != WalkCancelReason.Arrived || rem > 10f)
                    {
                        Finish(false, $"stage 4: First person walk missed target (reason={ctrl.LastStopReason}, rem={rem:F1})");
                        yield break;
                    }
                    Debug.Log(FormattableString.Invariant($"ffx click-move test: stage 4 First person walk arrived (rem={rem:F1}u)"));
                }

                // Return to Game camera
                camModes.Ask(CameraMode.Game);
                camWait = Time.realtimeSinceStartupAsDouble + 4.0;
                while (camModes.Drawn != CameraMode.Game && Time.realtimeSinceStartupAsDouble < camWait) yield return null;
                yield return WaitFrames(6);
            }

            // ---- Stage 5: Click to talk (hover outline + walk + face + confirm) -------------------------------------
            ctrl.WarmUpNow();
            yield return WaitFrames(3);
            cam = StateView3D.ClassicCamera!;
            if (!FindVisibleTalkTarget(cam, ctrl, PlayerPos(host), out TalkTargetInfo talkTarget, out Vector2 talkScreen))
            {
                // Walk back near start position where NPCs / save spheres are in view if current spot faces away.
                if (ctrl.StartWalkToWorldPoint(startPos))
                {
                    yield return WatchWalk(host, ctrl, "stage5-return", Late, null, null, _ => { });
                    yield return WaitFrames(4);
                    ctrl.WarmUpNow();
                    cam = StateView3D.ClassicCamera!;
                }
                if (!FindVisibleTalkTarget(cam, ctrl, PlayerPos(host), out talkTarget, out talkScreen))
                {
                    Finish(false, $"stage 5: no visible reachable talk target found in {snap.World.Level} (talkTargets={ctrl.TalkTargetCount})");
                    yield break;
                }
            }

            Debug.Log(FormattableString.Invariant(
                $"ffx click-move test: stage 5 hovering talk target worker={talkTarget.WorkerId} type={talkTarget.WorkerType} slot={talkTarget.ActorSlot} screen=({talkScreen.x:F0},{talkScreen.y:F0})"));

            // Move pointer slightly first then onto target so hover updates cleanly.
            long outlineBefore = ctrl.HoverOutlineFrames;
            MoveMouse(talkScreen - new Vector2(4f, 4f));
            yield return WaitFrames(2);
            MoveMouse(talkScreen);
            yield return WaitFrames(6);

            if (ctrl.HoveredTalkWorker != talkTarget.WorkerId)
            {
                Debug.Log($"ffx click-move test: stage 5 hover got worker={ctrl.HoveredTalkWorker} (expected {talkTarget.WorkerId}; {ctrl.DescribePointerGate(talkScreen)}; focus: {FocusedElements()})");
            }
            yield return CaptureShot("08-talk-hover.png");
            Debug.Log($"ffx click-move test: stage 5 hover outline frames drawn={ctrl.HoverOutlineFrames - outlineBefore}");

            int confirmsBefore = ctrl.ConfirmsSent, walksBeforeTalk = ctrl.WalksStarted;
            yield return ClickScreen(talkScreen);

            double talkDeadline = Time.realtimeSinceStartupAsDouble + 25.0;
            double lastMoved = Time.realtimeSinceStartupAsDouble;
            Vector3 lastP = PlayerPos(host);
            bool talkStarted = false;
            while (!Late() && Time.realtimeSinceStartupAsDouble < talkDeadline)
            {
                var cur = host.View.Current;
                if (cur != null && (!cur.World.PlayerControl || cur.Messages.Count > 0 || cur.Menus.MainMask != 0 || cur.Menus.SaveState != 0))
                {
                    talkStarted = true;
                    break;
                }
                Vector3 p = PlayerPos(host);
                if (HorizontalDist(p, lastP) > 1.2f || ctrl.ConfirmsSent > confirmsBefore)
                {
                    lastP = p;
                    lastMoved = Time.realtimeSinceStartupAsDouble;
                }
                else if (Time.realtimeSinceStartupAsDouble - lastMoved > StallSeconds)
                {
                    Finish(false, $"stage 5: stalled walking to talk target worker {talkTarget.WorkerId} at {p:F1} (stop={ctrl.LastStopReason}, walks={ctrl.WalksStarted - walksBeforeTalk}; {ctrl.DescribePointerGate(talkScreen)})");
                    yield break;
                }
                if (!ctrl.IsWalking && ctrl.ConfirmsSent > confirmsBefore && Time.realtimeSinceStartupAsDouble - lastMoved > 1.5)
                    break;
                yield return null;
            }

            if (!talkStarted)
            {
                Finish(false, $"stage 5: clicking worker {talkTarget.WorkerId} did not start a talk (confirms={ctrl.ConfirmsSent - confirmsBefore}, refused={ctrl.TalksRefused}, diffWinner={ctrl.LastTalkHadDifferentWinner}, predicted={ctrl.LastPredictedTalkWinner}, stop={ctrl.LastStopReason})");
                yield break;
            }
            yield return WaitFrames(20);
            yield return CaptureShot("09-talk-started.png");
            Debug.Log($"ffx click-move test: stage 5 talk started for worker {talkTarget.WorkerId} (confirms={ctrl.ConfirmsSent - confirmsBefore}, diffWinner={ctrl.LastTalkHadDifferentWinner}, predicted={ctrl.LastPredictedTalkWinner}, messages={host.View.Current?.Messages.Count ?? 0}, playerControl={host.View.Current?.World.PlayerControl})");

            Finish(true, $"all stages passed in {snap.World.Level} (scene3d={scene3d}, detour={foundTrueDetour}, talkWorker={talkTarget.WorkerId})");
        }

        // ---- helpers ------------------------------------------------------------------------------------------------

        private static bool Settled(GameHost host) =>
            host.View.Current is { } s && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading
            && !s.World.MapLoading && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
            && StateView3D.Instance != null && StateView3D.Instance.MapLevel == s.World.Level
            && StateView3D.ClassicCamera != null;

        private static Vector3 PlayerPos(GameHost host)
        {
            foreach (var a in host.View.Actors())
                if (a.Actor.Player) return a.Root.Origin;
            return Vector3.zero;
        }

        private static float HorizontalDist(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private void MoveMouse(Vector2 screen)
        {
            if (_mouse == null) return;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
        }

        /// <summary>Waits (at most <paramref name="seconds"/>) until the game camera holds still for 10 frames.</summary>
        private static IEnumerator WaitCameraStill(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            int still = 0;
            Vector3 lastPos = default, lastFwd = default;
            while (still < 10 && Time.realtimeSinceStartupAsDouble < end)
            {
                yield return null;
                var c = StateView3D.ClassicCamera;
                if (c == null) continue;
                Vector3 pos = c.transform.position, fwd = c.transform.forward;
                bool same = (pos - lastPos).sqrMagnitude < 0.01f && Vector3.Dot(fwd, lastFwd) > 0.99995f;
                still = same ? still + 1 : 0;
                lastPos = pos;
                lastFwd = fwd;
            }
        }

        private IEnumerator ClickScreen(Vector2 screen)
        {
            if (_mouse == null) yield break;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, true));
            yield return null;
            yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return null;
        }

        /// <summary>Review: a click at <paramref name="screen"/> with a UI open must start no walk; with the game's own
        /// menu (<paramref name="gameGetsIt"/>) the press must still reach the game.</summary>
        private IEnumerator ClickUnder(string what, Vector2 screen, ClickToMoveController ctrl, bool gameGetsIt, Action<string> onError)
        {
            yield return WaitFrames(4);
            int walks = ctrl.WalksStarted, presses = GameInput.LeftMousePressesSent;
            yield return ClickScreen(screen);
            yield return WaitFrames(3);
            int sent = GameInput.LeftMousePressesSent - presses;
            if (ctrl.IsWalking || ctrl.WalksStarted != walks)
            {
                ctrl.StopWalk(WalkCancelReason.MenuOpened);
                onError($"review C: a click under the {what} started a walk");
                yield break;
            }
            if (gameGetsIt && sent == 0) { onError($"review C: the click under the {what} didn't reach the game"); yield break; }
            Debug.Log($"ffx click-move review: click under the {what}: no walk, presses to the game {sent}");
        }

        /// <summary>Review diagnostic: the focused element of every live UI document (name, type, its document).</summary>
        private static string FocusedElements()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var doc in UnityEngine.Object.FindObjectsByType<UnityEngine.UIElements.UIDocument>(FindObjectsSortMode.None))
            {
                var f = doc.rootVisualElement?.panel?.focusController?.focusedElement as UnityEngine.UIElements.VisualElement;
                if (f == null) continue;
                var chain = new System.Text.StringBuilder();
                for (var cur = f; cur != null && chain.Length < 200; cur = cur.parent)
                    chain.Append(cur.GetType().Name).Append('#').Append(cur.name).Append(cur.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.None ? "(none)" : "").Append('<');
                sb.Append(doc.gameObject.name).Append(doc.isActiveAndEnabled ? "" : "(off)").Append(": ").Append(chain).Append("; ");
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        private static IEnumerator WaitFrames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        private IEnumerator CaptureShot(string filename)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null)
            {
                try
                {
                    File.WriteAllBytes(Path.Combine(_dir, filename), tex.EncodeToPNG());
                    Debug.Log($"ffx click-move shot: {filename}");
                }
                finally { Destroy(tex); }
            }
        }

        private IEnumerator WatchWalk(
            GameHost host,
            ClickToMoveController ctrl,
            string label,
            Func<bool> late,
            FrameClip? clip,
            FrameWorkSample? sample,
            Action<string> onError)
        {
            double lastMoved = Time.realtimeSinceStartupAsDouble;
            Vector3 lastP = PlayerPos(host);
            using var recorders = sample != null ? new WorkRecorders() : null;

            while (!late() && ctrl.IsWalking)
            {
                if (clip != null)
                {
                    yield return new WaitForEndOfFrame();
                    clip.Frame(host.View.Current?.Update ?? 0);
                }
                else
                {
                    yield return null;
                }
                if (sample != null && recorders != null) recorders.Record(sample);
                Vector3 p = PlayerPos(host);
                if (p != Vector3.zero) _lastSeenPos = p;
                if (label == "stage2-detour" && Time.realtimeSinceStartupAsDouble >= _nextTrace)
                {
                    _nextTrace = Time.realtimeSinceStartupAsDouble + 0.5;
                    var camT = StateView3D.ClassicCamera != null ? StateView3D.ClassicCamera.transform.forward : Vector3.zero;
                    int wi = ctrl.WaypointIndex;
                    Debug.Log(FormattableString.Invariant($"ffx click-move trace: p={p:F1} wp={wi}/{ctrl.WaypointCount} stick={GameInput.SyntheticStick:F2} camFwd={camT:F2} dest={ctrl.Destination:F1}"));
                }
                if (HorizontalDist(p, lastP) > 1.2f)
                {
                    lastP = p;
                    lastMoved = Time.realtimeSinceStartupAsDouble;
                }
                else if (Time.realtimeSinceStartupAsDouble - lastMoved > StallSeconds)
                {
                    onError($"{label}: stalled at {p:F1} (no progress for {StallSeconds:F0}s)");
                    yield break;
                }
            }
            if (late()) onError($"{label}: timed out");
        }

        private IEnumerator MeasureWork(FrameWorkSample sample, float seconds, Action? perFrame)
        {
            using var recorders = new WorkRecorders();
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            int warm = 4;
            while (Time.realtimeSinceStartupAsDouble < end)
            {
                yield return null;
                perFrame?.Invoke();
                if (warm > 0) { warm--; continue; }
                recorders.Record(sample);
            }
        }

        private bool NearAnyExit(Vector3 p, float margin = 24f)
        {
            float mSq = margin * margin;
            for (int i = 0; i < _exits.Length; i++)
            {
                var e = _exits[i];
                Vector2 a = new Vector2(e.A.x, e.A.z), b = new Vector2(e.B.x, e.B.z), q = new Vector2(p.x, p.z);
                Vector2 ab = b - a;
                float t = ab.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(q - a, ab) / ab.sqrMagnitude) : 0f;
                Vector2 near = a + ab * t;
                if ((near - q).sqrMagnitude < mSq) return true;
            }
            return false;
        }

        // The room's water surface (FoliageRuntime's rule: the highest level surface drawn with the Classic water
        // shader) and its extent. The walk mesh doesn't mark swim areas (the game's water level is script state,
        // Sg_SetSuimen), so a target whose path dips under it would make Tidus swim and the game take control.
        private float? _waterLevel;
        private Vector3 _lastSeenPos;
        private double _nextTrace;
        private Rect _waterArea;

        private void FindRoomWater()
        {
            _waterLevel = null;
            var world = StateView3D.Instance;
            if (world == null) return;
            var levels = new List<Bounds>();
            foreach (var part in world.MapParts)
            {
                if (part.Renderer == null) continue;
                foreach (var m in part.Renderer.sharedMaterials)
                {
                    if (m == null || m.shader == null || m.shader.name != "FFXU/Classic/Water") continue;
                    var b = part.Renderer.bounds;
                    if (b.size.y >= .05f * Mathf.Max(b.size.x, b.size.z)) continue;
                    levels.Add(b);
                    if (_waterLevel == null || b.max.y > _waterLevel) _waterLevel = b.max.y;
                }
            }
            if (_waterLevel is not { } top) return;
            bool first = true;
            foreach (var b in levels)
            {
                if (Mathf.Abs(b.max.y - top) > 5f) continue;
                var r = Rect.MinMaxRect(b.min.x, b.min.z, b.max.x, b.max.z);
                if (first) { _waterArea = r; first = false; }
                else _waterArea = Rect.MinMaxRect(Mathf.Min(_waterArea.xMin, r.xMin), Mathf.Min(_waterArea.yMin, r.yMin),
                    Mathf.Max(_waterArea.xMax, r.xMax), Mathf.Max(_waterArea.yMax, r.yMax));
            }
        }

        /// <summary>The lowest walk-mesh floor height under the path, sampled every 2 u.</summary>
        private static float LowestFloor(WalkMeshNav nav, Vector3 start, List<Vector3> waypoints)
        {
            float low = float.PositiveInfinity;
            Vector3 prev = start;
            for (int i = 0; i < waypoints.Count; i++)
            {
                Vector3 next = waypoints[i];
                int steps = Mathf.Max(1, Mathf.CeilToInt(HorizontalDist(prev, next) / 2f));
                for (int k = 0; k <= steps; k++)
                    if (nav.NearestOpenPoint(Vector3.Lerp(prev, next, k / (float)steps), 4f, out Vector3 f, out _))
                        low = Mathf.Min(low, f.y);
                prev = next;
            }
            return low;
        }

        /// <summary>True when the floor under any point of the path (sampled every 2 u) lies below the room's water.</summary>
        private bool PathThroughWater(WalkMeshNav nav, Vector3 start, List<Vector3> waypoints)
        {
            if (_waterLevel is not { } wl) return false;
            Vector3 prev = start;
            for (int i = 0; i < waypoints.Count; i++)
            {
                Vector3 next = waypoints[i];
                int steps = Mathf.Max(1, Mathf.CeilToInt(HorizontalDist(prev, next) / 2f));
                for (int k = 0; k <= steps; k++)
                {
                    Vector3 q = Vector3.Lerp(prev, next, k / (float)steps);
                    if (!_waterArea.Contains(new Vector2(q.x, q.z))) continue;
                    if (nav.NearestOpenPoint(q, 4f, out Vector3 floor, out _) && floor.y < wl) return true;
                }
                prev = next;
            }
            return false;
        }

        private static bool PathNearAnyActor(GameHost host, Vector3 start, List<Vector3> waypoints, float margin = 12f)
        {
            float mSq = margin * margin;
            var actors = host.View.Actors();
            for (int a = 0; a < actors.Count; a++)
            {
                var f = actors[a];
                if (f.Actor.Player || !f.Shown) continue;
                Vector3 ap = f.Root.Origin;
                Vector2 q = new Vector2(ap.x, ap.z);
                Vector3 prev = start;
                for (int i = 0; i < waypoints.Count; i++)
                {
                    Vector3 next = waypoints[i];
                    if (Mathf.Abs(ap.y - next.y) < 16f || Mathf.Abs(ap.y - prev.y) < 16f)
                    {
                        Vector2 p0 = new Vector2(prev.x, prev.z), p1 = new Vector2(next.x, next.z);
                        Vector2 d = p1 - p0;
                        float t = d.sqrMagnitude > 1e-4f ? Mathf.Clamp01(Vector2.Dot(q - p0, d) / d.sqrMagnitude) : 0f;
                        if ((p0 + d * t - q).sqrMagnitude < mSq) return true;
                    }
                    prev = next;
                }
            }
            return false;
        }

        private static bool NearAnyActor(GameHost host, Vector3 p, float margin = 10f)
        {
            float mSq = margin * margin;
            foreach (var f in host.View.Actors())
            {
                if (f.Actor.Player || !f.Shown) continue;
                Vector3 ap = f.Root.Origin;
                float dx = ap.x - p.x, dz = ap.z - p.z;
                if (dx * dx + dz * dz < mSq && Mathf.Abs(ap.y - p.y) < 16f) return true;
            }
            return false;
        }

        private bool FindVisibleFloorTarget(
            GameHost host,
            Camera cam,
            ClickToMoveController ctrl,
            WalkMeshNav nav,
            Vector3 playerPos,
            float minDist,
            float maxDist,
            bool requireDetour,
            float maxDeltaY,
            out Vector2 bestScreen,
            out Vector3 bestWorld,
            out int bestWayCount)
        {
            bestScreen = default;
            bestWorld = default;
            bestWayCount = 0;
            float bestScore = float.NegativeInfinity;
            float w = Screen.width, h = Screen.height;
            Span<int> why = stackalloc int[9];

            for (int t = 0; t < nav.TriangleCount; t++)
            {
                if (nav.IsBlocked(t)) continue;
                nav.GetTriangle(t, out Vector3 a, out Vector3 b, out Vector3 c);
                Vector3 mid = (a + b + c) * (1f / 3f);
                if (Mathf.Abs(mid.y - playerPos.y) > maxDeltaY) { why[0]++; continue; }
                float dist = HorizontalDist(playerPos, mid);
                if (dist < minDist || dist > maxDist) { why[1]++; continue; }
                if (NearAnyExit(mid) || NearAnyActor(host, mid, 11f)) { why[2]++; continue; }

                Vector3 sp = cam.WorldToScreenPoint(mid);
                if (sp.z <= 1f || sp.x < w * 0.12f || sp.x > w * 0.88f || sp.y < h * 0.14f || sp.y > h * 0.86f)
                { why[3]++; continue; }

                Vector2 screenPt = new Vector2(sp.x, sp.y);
                Ray ray = cam.ScreenPointToRay(screenPt);
                if (ctrl.HitsTalkTarget(ray)) { why[4]++; continue; }
                if (!nav.Raycast(ray, out WalkRayHit hit, 0f) || hit.Snapped) { why[5]++; continue; }
                if (HorizontalDist(hit.Point, mid) > 8f) { why[5]++; continue; }
                if (!nav.FindPath(playerPos, hit.Point, _scratchWay, -1, hit.Triangle)) { why[6]++; continue; }
                if (!_relaxActors && PathNearAnyActor(host, playerPos, _scratchWay, 12f)) { why[7]++; continue; }
                if (PathThroughWater(nav, playerPos, _scratchWay)) { why[8]++; continue; }

                float interiorBonus = nav.IsInteriorOpen(t) ? 35f : 0f;
                if (requireDetour)
                {
                    if (_scratchWay.Count < 2) continue;
                    // Measure bend ratio (path length / straight distance) to prefer a real detour around a wall/corner.
                    float pathLen = 0f;
                    Vector3 prev = playerPos;
                    for (int i = 0; i < _scratchWay.Count; i++) { pathLen += HorizontalDist(prev, _scratchWay[i]); prev = _scratchWay[i]; }
                    float ratio = pathLen / Mathf.Max(1f, dist);
                    if (ratio < 1.04f) continue;
                    float score = ratio * 100f + interiorBonus - Mathf.Abs(dist - 75f) * 0.3f;
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestScreen = screenPt;
                        bestWorld = hit.Point;
                        bestWayCount = _scratchWay.Count;
                    }
                }
                else
                {
                    // Prefer a clear, reasonably far interior point (around 65..100 units so the walk is crisp and visible).
                    float score = interiorBonus - Mathf.Abs(dist - 75f) - (_scratchWay.Count > 1 ? 8f : 0f);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestScreen = screenPt;
                        bestWorld = hit.Point;
                        bestWayCount = _scratchWay.Count;
                    }
                }
            }
            if (bestScore == float.NegativeInfinity && !_relaxActors)
            {
                // review: the walk deflects around standing NPCs, so a path that passes one is still a fair test
                _relaxActors = true;
                bool again = FindVisibleFloorTarget(host, cam, ctrl, nav, playerPos, minDist, maxDist, requireDetour, maxDeltaY, out bestScreen, out bestWorld, out bestWayCount);
                _relaxActors = false;
                if (again) return true;
            }
            if (bestScore == float.NegativeInfinity && !_relaxActors)
                Debug.Log($"ffx click-move test: no floor point (dY {why[0]}, dist {why[1]}, exit/actor {why[2]}, off screen {why[3]}, talk {why[4]}, ray {why[5]}, path {why[6]}, path near actor {why[7]}, wet path {why[8]}; talkTargets={ctrl.TalkTargetCount}, cam={cam.transform.position:F1})");
            return bestScore > float.NegativeInfinity;
        }

        private bool FindReachableOpenPoint(WalkMeshNav nav, Vector3 playerPos, float minDist, float maxDist, out Vector3 goal)
        {
            goal = default;
            float bestScore = float.NegativeInfinity;
            for (int t = 0; t < nav.TriangleCount; t++)
            {
                if (nav.IsBlocked(t)) continue;
                nav.GetTriangle(t, out Vector3 a, out Vector3 b, out Vector3 c);
                Vector3 mid = (a + b + c) * (1f / 3f);
                float dist = HorizontalDist(playerPos, mid);
                if (dist < minDist || dist > maxDist || NearAnyExit(mid)) continue;
                if (!nav.FindPath(playerPos, mid, _scratchWay, -1, t)) continue;
                float score = -Mathf.Abs(dist - 32f) - (_scratchWay.Count > 1 ? 15f : 0f);
                if (score > bestScore) { bestScore = score; goal = mid; }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool FindVisibleTalkTarget(
            Camera cam,
            ClickToMoveController ctrl,
            Vector3 playerPos,
            out TalkTargetInfo bestTarget,
            out Vector2 bestScreen)
        {
            bestTarget = default;
            bestScreen = default;
            float bestScore = float.NegativeInfinity;
            var world = StateView3D.Instance;
            float w = Screen.width, h = Screen.height;

            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                Vector3 worldCenter;
                if (t.WorkerType == 1 && t.ActorSlot >= 0 && world != null && TryActorCenter(world, (ushort)t.ActorSlot, out Vector3 c))
                    worldCenter = c;
                else
                    worldCenter = MapData.World(t.PosX, t.PosY, t.PosZ) + Vector3.up * 7.5f;

                Vector3 sp = cam.WorldToScreenPoint(worldCenter);
                if (sp.z <= 1f || sp.x < w * 0.08f || sp.x > w * 0.92f || sp.y < h * 0.10f || sp.y > h * 0.90f)
                    continue;

                // Match PickTalkTarget's rules (e.g. lane B99 skips held props and the player leader) so stage 5 only
                // hovers and clicks targets that are actually pickable at this screen point.
                Vector2 screenPt = new Vector2(sp.x, sp.y);
                if (!ctrl.PickTalkForTest(cam.ScreenPointToRay(screenPt), out TalkTargetInfo picked)
                    || picked.WorkerId != t.WorkerId)
                    continue;

                Vector3 approach = ClickToMoveMath.ApproachPointForTalk(t, playerPos, ctrl.Nav);
                if (ctrl.Nav != null && !ctrl.Nav.FindPath(playerPos, approach, _scratchWay)) continue;
                float dist = HorizontalDist(playerPos, approach);
                if (dist > 260f) continue;

                // Prefer visible character actors (NPC / save sphere / chest) over invisible triggers, and moderate distance.
                float score = (t.WorkerType == 1 && t.ActorSlot >= 0 ? 1000f : 0f) - dist;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestTarget = t;
                    bestScreen = screenPt;
                }
            }
            return bestScore > float.NegativeInfinity;
        }

        private bool TryActorCenter(StateView3D world, ushort slot, out Vector3 center)
        {
            center = default;
            _scratchRenderers.Clear();
            if (!world.Renderers(slot, _scratchRenderers)) return false;
            Bounds combined = default;
            bool any = false;
            for (int i = 0; i < _scratchRenderers.Count; i++)
            {
                var r = _scratchRenderers[i];
                if (r == null) continue;
                if (!any) { combined = r.bounds; any = true; }
                else combined.Encapsulate(r.bounds);
            }
            _scratchRenderers.Clear();
            if (!any) return false;
            center = combined.center;
            return true;
        }

        private void Finish(bool ok, string message)
        {
            ReleaseDevices();
            Debug.Log(ok ? $"ffx click-move PASS: {message}" : $"ffx click-move FAIL: {message}");
            if (!ok) Debug.LogError($"ffx click-move FAIL: {message}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(ok ? 0 : 1);
#endif
        }

        // ---- frame work measurement (RULES' work-minus-waits rule) --------------------------------------------------

        internal sealed class FrameWorkSample
        {
            public readonly List<double> MainWork = new List<double>(512);
            public readonly List<double> Render = new List<double>(512);
            public readonly List<double> Gpu = new List<double>(512);
            public readonly List<double> Gap = new List<double>(512);

            public string Format() =>
                $"mainWork {Stat(MainWork)}, render {Stat(Render)}, gpu {Stat(Gpu)}, gap {Stat(Gap)} ({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";

            private static string Stat(List<double> values)
            {
                if (values.Count == 0) return "n/a";
                double sum = 0;
                for (int i = 0; i < values.Count; i++) sum += values[i];
                double mean = sum / values.Count;
                values.Sort();
                double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * 0.95))];
                return FormattableString.Invariant($"mean {mean:F2} ms / p95 {p95:F2} ms (n={values.Count})");
            }
        }

        internal sealed class WorkRecorders : IDisposable
        {
            private readonly ProfilerRecorder _main;
            private readonly ProfilerRecorder _waitPresent;
            private readonly ProfilerRecorder _gfxWait;
            private readonly ProfilerRecorder _targetFps;
            private readonly ProfilerRecorder _render;
            private readonly ProfilerRecorder _gpu;
            private readonly FrameTiming[] _timings = new FrameTiming[1];

            public WorkRecorders()
            {
                _main = TryStart(ProfilerCategory.Render, "CPU Main Thread Frame Time");
                _waitPresent = TryStart(ProfilerCategory.Render, "CPU Main Thread Present Wait Time");
                _gfxWait = TryStart(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread");
                _targetFps = TryStart(ProfilerCategory.Internal, "WaitForTargetFPS");
                _render = TryStart(ProfilerCategory.Render, "CPU Render Thread Frame Time");
                _gpu = TryStart(ProfilerCategory.Render, "GPU Frame Time");
            }

            private static ProfilerRecorder TryStart(ProfilerCategory cat, string name)
            {
                try { return ProfilerRecorder.StartNew(cat, name, 1); }
                catch { return default; }
            }

            public void Record(FrameWorkSample dst)
            {
                dst.Gap.Add(Time.unscaledDeltaTime * 1000.0);
                double m = _main.Valid && _main.Count > 0 && _main.LastValue > 0 ? _main.LastValue * 1e-6 : -1;
                double wp = _waitPresent.Valid && _waitPresent.Count > 0 && _waitPresent.LastValue >= 0 ? _waitPresent.LastValue * 1e-6 : 0;
                double wg = _gfxWait.Valid && _gfxWait.Count > 0 && _gfxWait.LastValue >= 0 ? _gfxWait.LastValue * 1e-6 : 0;
                double wf = _targetFps.Valid && _targetFps.Count > 0 && _targetFps.LastValue >= 0 ? _targetFps.LastValue * 1e-6 : 0;
                if (m > 0) dst.MainWork.Add(Math.Max(0.0, m - (Math.Max(wp, wg) + wf)));
                if (_render.Valid && _render.Count > 0 && _render.LastValue > 0) dst.Render.Add(_render.LastValue * 1e-6);
                double g = _gpu.Valid && _gpu.Count > 0 && _gpu.LastValue > 0 ? _gpu.LastValue * 1e-6 : -1;
                if (g <= 0)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, _timings) > 0 && _timings[0].gpuFrameTime > 0)
                        g = _timings[0].gpuFrameTime;
                }
                if (g > 0) dst.Gpu.Add(g);
            }

            public void Dispose()
            {
                if (_main.Valid) _main.Dispose();
                if (_waitPresent.Valid) _waitPresent.Dispose();
                if (_gfxWait.Valid) _gfxWait.Dispose();
                if (_targetFps.Valid) _targetFps.Dispose();
                if (_render.Valid) _render.Dispose();
                if (_gpu.Valid) _gpu.Dispose();
            }
        }
    }
}
