#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// <c>--selftest-entry</c>: the story battles' entry effect's player check (lane B512). From a field
    /// (<c>--devsave</c> or <c>--loadpack</c>) it asks for a battle (<c>--battle=FIELD,GROUP,FORMATION</c>, default
    /// 8,0,4) that starts with the story entry (<c>--battle-entry=1</c>, native's switch) and follows the effect the
    /// game draws until the battle's first command window. It fails when:
    /// <list type="bullet">
    /// <item>the game is stuck (no new update for 5 s), or the time runs out (<c>--selftest-timeout</c>, 120 s);</item>
    /// <item>the game drew no swirl within 5 s of the battle, or by its first command window;</item>
    /// <item>the game drew it and FFXU drew none of it; the lines never lit; the game's blur was never on;</item>
    /// <item>the start is not the field's last copy (none was made in the 30 updates before: <see cref="ShatterCopy"/>).</item>
    /// </list>
    /// <c>--entry-trace=FILE</c> writes one line per update (the decoded state) for study; <c>--entry-shots=DIR</c>
    /// writes a picture a frame from the request until a second after the effect (a 60 fps cap), copied on the GPU,
    /// and fails when the field picture before the request reads black.
    /// </summary>
    internal sealed class EntrySelfTest : MonoBehaviour
    {
        private const double StuckSeconds = 5;
        private ScreenPassesRuntime _runtime = null!;
        private bool _done;

        internal static void Install(ScreenPassesRuntime runtime)
        {
            if (!GameSettings.Flag("selftest-entry")) return;
            var test = runtime.gameObject.AddComponent<EntrySelfTest>();
            test._runtime = runtime;
        }

        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 120);
            bool Late() => Time.realtimeSinceStartupAsDouble > deadline;
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.View.Current == null)) yield return null;
            var host = GameHost.Instance!;
            if (Late()) { Finish(false, "the game never started"); yield break; }
            uint lastUpdate = 0; double changed = Time.realtimeSinceStartupAsDouble;
            bool Stuck()
            {
                uint u = host.View.Current?.Update ?? 0;
                double now = Time.realtimeSinceStartupAsDouble;
                if (u != lastUpdate) { lastUpdate = u; changed = now; return false; }
                return now - changed > StuckSeconds && !host.Game!.IsPaused;
            }
            // the field first, with the player's control
            while (!Late() && host.View.Current is { } s0 && (!s0.World.PlayerControl || s0.World.MapChange || s0.World.Battle))
            {
                if (Stuck()) { Finish(false, $"stuck before the battle at update {lastUpdate}, map {s0.World.Map}"); yield break; }
                yield return null;
            }
            if (Late()) { Finish(false, "no field control in time"); yield break; }
            var parts = (GameSettings.Arg("battle") ?? "8,0,4").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
            { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); yield break; }
            // a moment on the field, so the last field frame is a settled one
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;) yield return null;
            if (!host.Game!.RequestBattle(field, group, formation)) { Finish(false, $"the game refused the battle: {host.Game.LastError}"); yield break; }
            Debug.Log($"ffxu entry check: battle {field},{group},{formation} asked at update {host.View.Current?.Update} in {host.View.Current?.World.Level}");
            string? tracePath = GameSettings.Arg("entry-trace");
            var trace = tracePath != null ? new StringBuilder() : null;
            string? shots = GameSettings.Arg("entry-shots");
            if (shots != null) { Directory.CreateDirectory(shots); Application.targetFrameRate = 60; QualitySettings.vSyncCount = 0; }
            int gameUpdates = 0, blurUpdates = 0, framesBefore = _runtime.EntryFramesDrawn, shot = 0;
            uint lastSeen = uint.MaxValue, firstUpdate = 0, lastOnUpdate = 0;
            float maxStrength = 0, maxTime = 0;
            double battleSince = 0;
            // until the battle's first command window (or the effect ended a second ago)
            while (true)
            {
                if (Late()) { Finish(false, $"timed out: {gameUpdates} entry update(s), battle {host.View.Current?.World.Battle}"); yield break; }
                if (Stuck()) { Finish(false, $"stuck at update {lastUpdate} during the battle start ({gameUpdates} entry update(s))"); yield break; }
                var e = _runtime.Entry;
                if (e.Update != lastSeen)
                {
                    lastSeen = e.Update;
                    if (e.Drawn || e.BlurActive)
                    {
                        if (firstUpdate == 0) firstUpdate = e.Update;
                        lastOnUpdate = e.Update;
                        if (e.Drawn) gameUpdates++;
                        if (e.BlurActive) { blurUpdates++; maxTime = Mathf.Max(maxTime, e.BlurTime); }
                        maxStrength = Mathf.Max(maxStrength, e.Strength());
                    }
                    trace?.Append(Line(e, _runtime)).Append('\n');
                }
                // the clip: every frame from the request until a second after the effect (a 60 fps cap)
                if (shots != null && shot < 900 && (lastOnUpdate == 0 || unchecked((host.View.Current?.Update ?? 0) - lastOnUpdate) < 30))
                {
                    yield return new WaitForEndOfFrame();
                    Shoot(Path.Combine(shots, $"entry-{shot:D4}.jpg"), shot == 0);
                    shot++;
                }
                var s = host.View.Current;
                if (s != null && s.World.Battle && gameUpdates > 0 && !e.Drawn && !e.BlurActive && unchecked(s.Update - lastOnUpdate) > 60) break;
                if (s != null && s.World.Battle && battleSince == 0) battleSince = Time.realtimeSinceStartupAsDouble;
                // the game makes the swirl in the update the battle starts: none 5 s on is a battle with no story entry
                if (s != null && s.World.Battle && gameUpdates == 0 && (s.Menus.BattleWindow != 0 || Time.realtimeSinceStartupAsDouble - battleSince > StuckSeconds)) break;
                yield return null;
            }
            // the clip's last pictures are read back and written on worker threads
            for (double t0 = Time.realtimeSinceStartupAsDouble; Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble - t0 < 5;) yield return null;
            if (trace != null) { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(tracePath!))!); File.WriteAllText(tracePath!, trace.ToString()); }
            int ffxuFrames = _runtime.EntryFramesDrawn - framesBefore;
            string summary = string.Format(CultureInfo.InvariantCulture, "{0} entry update(s) {1}..{2}, lines up to {3:F2}, the blur on in {4} update(s), its time up to {5:F2}, FFXU drew {6} frame(s), {7} picture(s); glass copied at update {8} ({9})",
                gameUpdates, firstUpdate, lastOnUpdate, maxStrength, blurUpdates, maxTime, ffxuFrames, shot, _runtime.CopiedUpdate, _runtime.Copy.Current);
            if (shots != null)
            {
                float firstMean = Volatile.Read(ref _firstMean);
                summary += string.Format(CultureInfo.InvariantCulture, "; the field picture before the request: mean {0:F1}", firstMean);
                if (firstMean < 0) { Finish(false, "the first picture was never read back: " + summary); yield break; }
                if (firstMean < 8) { Finish(false, "the pictures are black (the field before the request reads black): " + summary); yield break; }
            }
            if (gameUpdates == 0) { Finish(false, "the battle started with no story entry (no swirl was drawn): " + summary); yield break; }
            if (ffxuFrames == 0) { Finish(false, "the game drew the entry but FFXU drew none of it: " + summary); yield break; }
            if (maxStrength <= 0) { Finish(false, "the lines never lit (their depths and fade bytes stayed 0): " + summary); yield break; }
            if (blurUpdates == 0) { Finish(false, "the game's blur was never on (its update was not reached): " + summary); yield break; }
            if (!_runtime.EntryGlassFresh) { Finish(false, "the entry does not start on the field's last copy: " + summary); yield break; }
            Finish(true, summary);
        }

        private static int _pending;
        /// <summary>The first picture's mean brightness, written on a worker thread (-1 until it is).</summary>
        private static float _firstMean = -1;

        /// <summary>
        /// One picture of the frame drawn, copied on the GPU (not read from the window, which another window over it
        /// leaves black) and read back without waiting; written as JPEG, rows top first, on a worker thread. The
        /// first picture's mean brightness is kept, to tell a black capture from a clip (as the shatter check's).
        /// </summary>
        private static void Shoot(string file, bool measure)
        {
            if (Volatile.Read(ref _pending) > 24) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            int w = rt.width, h = rt.height;
            bool bottomFirst = SystemInfo.graphicsUVStartsAtTop;
            Interlocked.Increment(ref _pending);
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                RenderTexture.ReleaseTemporary(rt);
                if (request.hasError) { Interlocked.Decrement(ref _pending); return; }
                var data = new NativeArray<byte>(request.GetData<byte>(), Allocator.Persistent);
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        if (bottomFirst)
                        {
                            var row = new byte[w * 4];
                            for (int y = 0; y < h / 2; y++)
                            {
                                var a = data.GetSubArray(y * w * 4, w * 4);
                                var b = data.GetSubArray((h - 1 - y) * w * 4, w * 4);
                                a.CopyTo(row); b.CopyTo(a); b.CopyFrom(row);
                            }
                        }
                        if (measure)
                        {
                            long sum = 0;
                            for (int i = 0; i < data.Length; i += 4) sum += data[i] + data[i + 1] + data[i + 2];
                            Volatile.Write(ref _firstMean, sum / (3f * Math.Max(1, data.Length / 4)));
                        }
                        var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 90);
                        File.WriteAllBytes(file, jpg.ToArray());
                        jpg.Dispose();
                    }
                    finally { data.Dispose(); Interlocked.Decrement(ref _pending); }
                });
            });
        }

        private static string Line(BattleEntry e, ScreenPassesRuntime runtime)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0} battle {1} part {2} effect {3} draws {4} hold {5} read {6} blur {7} time {8:F3} weights {9:F3} {10:F3} zoom a {11:F5} {12:F5} b {13:F5} {14:F5} lines {15:F3} colour {16},{17},{18} depths {19:F3} {20:F3} look {21} ffxu {22} window {23}x{24}",
                e.Update, e.Battle, e.Part, e.EffectId, e.Draws, e.Hold ? 1 : 0, e.ReadHold, e.BlurActive ? 1 : 0, e.BlurTime, e.WeightA, e.WeightB,
                e.ZoomA.x, e.ZoomA.y, e.ZoomB.x, e.ZoomB.y, e.Strength(), e.ColourR, e.ColourG, e.ColourB, e.Far, e.Near,
                runtime.Classic ? "classic" : "remastered", runtime.EntryFramesDrawn, Screen.width, Screen.height);
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest entry: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
