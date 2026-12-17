// FFXU (lane B463a, airship-world-map): greybox self-test (--selftest-airship-map).
// Boots any field save, opens the 3D world-map screen over it, activates and hovers every place in
// turn, confirms one (Selected state + PlaceConfirmed), and checks with numbers: every found label's
// screen rect lies on screen with alpha settled, no two found labels overlap unresolved (crowded
// only after the shift budget), the terrain source is logged, and each step fails fast (~5 s stall).
// Stills land in --airship-map-shots=DIR. The game lock-step (driving the game's own list on map 382)
// is step 3 of METHOD.md and gets its own checks there; this test proves the greybox mechanics.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime.AirshipMap
{
    [DefaultExecutionOrder(1130)]
    internal sealed class AirshipMapSelfTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private bool _finished;
        private bool _stepOk; // result of the last WaitUntil (iterators cannot take ref parameters)

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-airship-map"))
                new GameObject("Airship map self-test").AddComponent<AirshipMapSelfTest>();
        }

        private void Start()
        {
            Application.logMessageReceived += OnLog;
            StartCoroutine(Run());
        }

        private void OnDestroy() => Application.logMessageReceived -= OnLog;

        // A throw inside Run() ends the coroutine without a verdict, so the run would hang to its time limit: the
        // log callback only notes an AirshipMap exception and the next Update fails the run (no quit inside a callback).
        private string? _exception;

        private void OnLog(string message, string stack, LogType type)
        {
            if (_finished || _exception != null || type != LogType.Exception) return;
            if (stack.Contains("AirshipMap") || message.Contains("AirshipMap")) _exception = message;
        }

        private void Update()
        {
            if (_exception != null && !_finished) Finish(false, "exception: " + _exception);
        }

        private static void Say(string what) => Debug.Log("ffx selftest airship-map: " + what);

        private static double Now => Time.realtimeSinceStartupAsDouble;

        private IEnumerator WaitUntil(Func<bool> ok, string what)
        {
            _stepOk = false;
            double began = Now;
            while (!ok())
            {
                if (Now - began > StepLimit) { Finish(false, "stalled waiting for " + what); yield break; }
                yield return null;
            }
            _stepOk = true;
        }

        private IEnumerator Run()
        {
            double deadline = Now + GameSettings.Int("selftest-timeout", 150);
            double readySince = -1;
            while (true)
            {
                if (Now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, "the game failed: " + error); yield break; }
                if (Ready()) { if (readySince < 0) readySince = Now; } else readySince = -1;
                if (readySince >= 0 && Now - readySince > 1.2) break;
                yield return null;
            }
            if (AirshipMapView.Instance == null) { Finish(false, "AirshipMapView is not installed"); yield break; }
            var view = AirshipMapView.Instance;

            // --airship-map-warp=MAP[,ENT]: jump first (382 = the NavMap room, where Spira's mesh is drawn) so the
            // live terrain read has the game's world map to sample.
            if (GameSettings.Arg("airship-map-warp") is { Length: > 0 } warp)
            {
                string[] parts = warp.Split(',');
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int map)
                    || (parts.Length > 1 && !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
                { Finish(false, "--airship-map-warp takes MAP[,ENTRANCE]"); yield break; }
                int ent = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
                var game = GameHost.Instance!.Game!;
                if (!game.RequestMapJump(map, ent)) { Finish(false, $"jump to {map},{ent} refused: {game.LastError}"); yield break; }
                double settledSince = -1, warpDeadline = Now + 60.0;
                while (true)
                {
                    if (Now > warpDeadline) { Finish(false, $"map {map} never settled after the jump"); yield break; }
                    var cur = GameHost.Instance.View.Current;
                    var stage = StateView3D.Instance;
                    bool there = cur != null && cur.World.Map == map && !cur.World.MapChange && !cur.World.SceneLoading
                        && stage != null && stage.MapLevel == cur.World.Level && stage.ModelsPending == 0;
                    if (there) { if (settledSince < 0) settledSince = Now; } else settledSince = -1;
                    if (settledSince >= 0 && Now - settledSince > 2.0) break;
                    yield return null;
                }
                Say($"warped to map {map},{ent}: parts={StateView3D.Instance?.MapParts?.Count ?? 0}");
            }
            if (StateView3D.Instance?.MapParts is { Count: > 0 } stageParts && GameSettings.Flag("airship-map-probe"))
                AirshipMapData.LogParts(stageParts);

            // Open with the offline test world when asked (--airship-map-offline), else the live read.
            bool offline = GameSettings.Flag("airship-map-offline");
            bool opened = offline
                ? view.Open(AirshipMapData.TestWorld(), AirshipMapLook.Greybox())
                : view.OpenLive();
            if (!opened) { Finish(false, "view.Open returned false"); yield break; }
            yield return WaitUntil(() => view.IsOpen && view.FramesOpen > 2, "the map view to draw");
            if (!_stepOk) yield break;
            var world = view.World!;
            Say(string.Format(CultureInfo.InvariantCulture,
                "open: places={0} fromGame={1} seaLevel={2:F2} screen={3}x{4}",
                world.Places.Length, world.FromGame, world.SeaLevel, Screen.width, Screen.height));

            string? shots = GameSettings.Arg("airship-map-shots") is { Length: > 0 } d
                ? (Path.IsPathRooted(d) ? d : Path.Combine(Paths.Data, d)) : null;
            yield return Shot(shots, "airship-map-overview.png");

            // Activate every found place in turn; let the eased camera and labels settle; record rects.
            int confirmed = -1;
            view.PlaceConfirmed += i => confirmed = i;
            int foundCount = 0;
            for (int i = 0; i < world.Places.Length; i++)
            {
                var place = world.Places[i];
                if (!place.Found) continue;
                foundCount++;
                view.SetActive(i);
                var label = view.Labels[i];
                yield return WaitUntil(() =>
                        view.ActiveIndex == i && label.State == AirshipLabelState.Active && label.Alpha > 0.95f,
                    "label " + place.Id + " to settle Active");
                if (!_stepOk) yield break;
                Rect r = label.ScreenRect;
                Say(string.Format(CultureInfo.InvariantCulture,
                    "place {0} (id={1} bit={2} map={3}) rect=({4:F0},{5:F0} {6:F0}x{7:F0}) alpha={8:F2} crowded={9}",
                    i, place.Id, place.Bit, place.Map, r.x, r.y, r.width, r.height, label.Alpha, label.Crowded));
                if (!OnScreen(r))
                {
                    Finish(false, string.Format(CultureInfo.InvariantCulture,
                        "active label for {0} is off screen: ({1:F0},{2:F0} {3:F0}x{4:F0}) on {5}x{6}",
                        place.Id, r.x, r.y, r.width, r.height, Screen.width, Screen.height));
                    yield break;
                }
            }
            if (foundCount == 0) { Finish(false, "no found places to exercise"); yield break; }

            // Hover path: the hovered label must reach Hover and grow past an Idle found label (both carry
            // the same camera-distance scale, so the ratio is the look's Hover/Idle size ratio).
            int hoverIdx = -1, idleIdx = -1;
            for (int i = 0; i < world.Places.Length; i++)
            {
                if (!world.Places[i].Found || i == view.ActiveIndex) continue;
                if (hoverIdx < 0) hoverIdx = i;
                else if (idleIdx < 0) idleIdx = i;
            }
            if (hoverIdx >= 0)
            {
                view.SetHoverForTest(hoverIdx);
                var label = view.Labels[hoverIdx];
                var idle = idleIdx >= 0 ? view.Labels[idleIdx] : null;
                yield return WaitUntil(() => label.State == AirshipLabelState.Hover
                        && (idle == null || label.Scale > idle.Scale * 1.05f),
                    "label " + world.Places[hoverIdx].Id + " to settle Hover");
                if (!_stepOk) yield break;
                Say(string.Format(CultureInfo.InvariantCulture, "hover {0}: scale={1:F3} idle={2:F3}",
                    world.Places[hoverIdx].Id, label.Scale, idle?.Scale ?? 0f));
                yield return Shot(shots, "airship-map-hover.png");
            }

            // Overlap census: every found label pair must be disjoint or the lower one flagged crowded.
            int unresolved = 0;
            for (int i = 0; i < world.Places.Length; i++)
            for (int j = i + 1; j < world.Places.Length; j++)
            {
                if (!world.Places[i].Found || !world.Places[j].Found) continue;
                var a = view.Labels[i]; var b = view.Labels[j];
                if (a.ScreenRect.Overlaps(b.ScreenRect) && !a.Crowded && !b.Crowded) unresolved++;
            }
            Say($"overlap census: unresolved={unresolved} found={foundCount}");
            if (unresolved > 0) { Finish(false, unresolved + " unresolved label overlaps"); yield break; }

            // Confirm the active place: Selected state + the event the lock-step will consume.
            int expect = view.ActiveIndex;
            if (!view.Confirm()) { Finish(false, "Confirm() refused the active place"); yield break; }
            var sel = view.Labels[expect];
            yield return WaitUntil(() => sel.State == AirshipLabelState.Selected && confirmed == expect,
                "the Selected state after Confirm");
            if (!_stepOk) yield break;
            yield return Shot(shots, "airship-map-selected.png");

            view.Close();
            yield return WaitUntil(() => !view.IsOpen, "the view to close");
            if (!_stepOk) yield break;
            Finish(true, $"greybox mechanics OK: {foundCount} found places, 0 unresolved overlaps, "
                + "terrain source=" + (world.FromGame ? "game" : "procedural-fallback"));
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange;

        private static bool OnScreen(Rect r)
        {
            const float slack = 40f;
            return r.width > 0f && r.height > 0f
                && r.xMin >= -slack && r.yMin >= -slack
                && r.xMax <= Screen.width + slack && r.yMax <= Screen.height + slack;
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            int w = rgba.width, h = rgba.height;
            var rgb = new Texture2D(w, h, TextureFormat.RGB24, false);
            rgb.SetPixels32(rgba.GetPixels32());
            rgb.Apply();
            string file = Path.Combine(dir, name);
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Destroy(rgb);
            Destroy(rgba);
            Say($"picture {file} ({w}x{h})");
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log("ffx selftest airship-map PASS: " + detail);
            else Debug.LogError("ffx selftest airship-map FAIL: " + detail);
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
