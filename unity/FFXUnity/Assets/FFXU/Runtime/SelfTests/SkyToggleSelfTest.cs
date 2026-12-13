#nullable enable
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B88 (<c>sky-toggle</c>): <c>--selftest-sky --devsave=N [--sky-jump=MAP,ENTRANCE] [--sky-walk=MAP,...] [--battle=F,G,N]
    /// [--sky-shots=DIR] [--sky-tag=NAME]</c>. Waits for the field (and jumps to MAP, or starts the battle), then takes
    /// <c>NAME-sky-on.png</c>, turns <see cref="SkyToggle.Hidden"/> on live (as F12's toggle does) and takes
    /// <c>NAME-sky-off.png</c>. It passes when the room has sky meshes, they stop drawing and the camera clears to the
    /// toggle's grey, and fails at once when the game stops updating for 5 s. <c>--no-sky</c> is not needed (the test
    /// switches it itself); with it, the "on" picture is taken with the sky hidden already.
    /// </summary>
    [DefaultExecutionOrder(1113)]
    internal sealed class SkyToggleSelfTest : MonoBehaviour
    {
        private readonly SelfTestProgress _stall = new("SkyToggle");
        private int _waitSerial;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-sky")) new GameObject("Sky toggle self-test").AddComponent<SkyToggleSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private static void Say(string what) => Debug.Log($"ffx selftest sky: {what}");

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            string? dir = GameSettings.Arg("sky-shots");
            string tag = GameSettings.Arg("sky-tag") ?? "sky";
            yield return WaitFor(deadline, s => s.World.PlayerControl && !s.World.MapChange && s.World.Level.StartsWith("/map/", StringComparison.Ordinal), "the field with control");
            if (_finished) yield break;
            var host = GameHost.Instance!;
            var game = host.Game!;
            if (GameSettings.Arg("sky-jump") is { } jump)
            {
                var p = jump.Split(',');
                if (p.Length != 2 || !int.TryParse(p[0], out int map) || !int.TryParse(p[1], out int entrance))
                { Finish(false, "--sky-jump takes MAP,ENTRANCE"); yield break; }
                if (!game.RequestMapJump(map, entrance)) { Finish(false, $"the game refused the jump to map {map}: {game.LastError}"); yield break; }
                bool needControl = GameSettings.Arg("sky-walk") != null;
                // B309 review: control as before where the room gives it; look-only runs go on after the grace in cutscene rooms
                var gate = new WarpWait.ControlOrGrace();
                yield return WaitFor(deadline, _ => needControl
                    ? WarpWait.IsReady(host, map, requireControl: true)
                    : gate.Step(host, map, Time.realtimeSinceStartupAsDouble), $"map {map}");
                if (_finished) yield break;
            }
            // the room check's walker (lane B19): MAP,... with / between alternatives (Besaid's falls: 20,21/22,22)
            if (GameSettings.Arg("sky-walk") is { } walk)
            {
                var walker = RoomAnimTest.Walker(gameObject);
                foreach (var step in walk.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var targets = new System.Collections.Generic.List<int>();
                    foreach (var w in step.Split('/')) if (int.TryParse(w, out int m)) targets.Add(m);
                    if (host.View.Current is { } now && targets.Contains(now.World.Map)) continue;
                    yield return walker.Walk(host, targets, () => Time.realtimeSinceStartupAsDouble > deadline);
                    if (walker.Error != null) { Finish(false, "walk: " + walker.Error); yield break; }
                    yield return WaitFor(deadline, s => s.World.PlayerControl && !s.World.MapChange, $"control after the walk to {step}");
                    if (_finished) yield break;
                }
            }
            if (GameSettings.Arg("battle") is { } battle)
            {
                var p = battle.Split(',');
                if (p.Length != 3 || !int.TryParse(p[0], out int f) || !int.TryParse(p[1], out int g) || !int.TryParse(p[2], out int n)
                    || !game.RequestBattle(f, g, n)) { Finish(false, $"the battle {battle} was refused: {game.LastError}"); yield break; }
                yield return WaitFor(deadline, s => s.World.Battle && MapPrefetch.IsMapLevel(s.World.Level), "the battle");
                if (_finished) yield break;
            }
            // the room is shown and its people placed; let the intro camera settle a moment
            yield return WaitFor(deadline, s => StateView3D.Instance is { } w && w.MapLevel == s.World.Level, "the room shown");
            if (_finished) yield break;
            for (double t = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t < 3;) yield return null;
            var world = StateView3D.Instance!;
            var sky = world.SkyRenderers;
            string level = world.MapLevel;
            Say($"{level}: {sky.Count} sky mesh(es): {world.SkyNames()}");
            if (sky.Count == 0) { Finish(false, $"{level}: no sky found"); yield break; }
            if (SkyToggle.Hidden) Say("--no-sky given: the 'on' picture shows the sky hidden");
            yield return Shot(dir, $"{tag}-sky-on.png");
            if (_finished) yield break;
            SkyToggle.Hidden = true;
            for (int i = 0; i < 4; i++) yield return null;
            int drawn = 0;
            foreach (var r in sky) if (r != null && !r.forceRenderingOff) drawn++;
            var clear = Camera.main != null ? Camera.main.backgroundColor : Color.black;
            if (drawn > 0) { Finish(false, $"{drawn} sky mesh(es) still drawn after the switch"); yield break; }
            if (clear != SkyToggle.Clear.gamma) { Finish(false, $"the camera clears to {clear}, not the toggle's grey"); yield break; }
            yield return Shot(dir, $"{tag}-sky-off.png");
            if (_finished) yield break;
            Finish(true, $"{level}: {sky.Count} sky mesh(es) hidden live, clear colour {SkyToggle.Clear} (shown)");
        }

        private IEnumerator WaitFor(double deadline, Func<Api.Snapshot, bool> ready, string what)
        {
            int serial = ++_waitSerial;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, $"{what} never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (GameHost.Instance?.View.Current is { } s)
                {
                    if (_stall.Check(now, what, serial, $"{what}: a game update"))
                    { Finish(false, _stall.Message); yield break; }
                    if (ready(s)) yield break;
                }
                yield return null;
            }
        }

        private IEnumerator Shot(string? dir, string name)
        {
            if (dir == null) yield break;
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 4; i++) yield return null;
            yield return new WaitForEndOfFrame();
            var rgba = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(rgba.width, rgba.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(rgba.GetPixels32());
            rgb.Apply();
            string file = Path.Combine(dir, name);
            File.WriteAllBytes(file, rgb.EncodeToPNG());
            Say($"picture {file} ({rgb.width}x{rgb.height})");
            Destroy(rgb); Destroy(rgba);
        }

        private void Finish(bool pass, string detail)
        {
            if (_finished) return;
            _finished = true;
            if (pass) Debug.Log($"ffx selftest sky PASS: {detail}");
            else Debug.LogError($"ffx selftest sky FAIL: {detail}");
#if !UNITY_EDITOR
            SelfTestExit.Quit(pass ? 0 : 1);
#endif
        }
    }
}
