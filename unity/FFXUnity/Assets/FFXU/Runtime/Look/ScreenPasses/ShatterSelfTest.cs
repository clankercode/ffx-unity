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
    /// <c>--selftest-shatter</c>: the battle-entry transition's player check. From a field (<c>--devsave</c> or
    /// <c>--loadpack</c>) it asks for a random encounter (<c>--battle=FIELD,GROUP,FORMATION</c>, default 3,0,0) and
    /// follows the transition the game draws until the battle's first command window. It fails when:
    /// <list type="bullet">
    /// <item>the game is stuck (no new update for 5 s), or the time runs out (<c>--selftest-timeout</c>, 120 s);</item>
    /// <item>the battle starts with no transition frames (the game drew no pieces within 5 s of the battle, or by its
    /// first command window), or FFXU drew none of them;</item>
    /// <item>the pieces do not fall (their opacity never drops below 1 before the battle);</item>
    /// <item>the glass was not copied in the two updates before the first piece (<see cref="ShatterCopy"/>).</item>
    /// </list>
    /// <c>--shatter-trace=FILE</c> writes one line per update (the raw state) for study; <c>--shatter-shots=DIR</c>
    /// writes a picture a frame while the pieces draw (a 60 fps cap) for the clip, copied on the GPU, and fails when the
    /// field picture before the request reads black (a capture that cannot show the transition).
    /// </summary>
    internal sealed class ShatterSelfTest : MonoBehaviour
    {
        private const double StuckSeconds = 5;
        private ScreenPassesRuntime _runtime = null!;
        private bool _done;

        internal static void Install(ScreenPassesRuntime runtime)
        {
            if (!GameSettings.Flag("selftest-shatter")) return;
            var test = runtime.gameObject.AddComponent<ShatterSelfTest>();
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
            var parts = (GameSettings.Arg("battle") ?? "3,0,0").Split(',');
            if (parts.Length != 3 || !int.TryParse(parts[0], out int field) || !int.TryParse(parts[1], out int group) || !int.TryParse(parts[2], out int formation))
            { Finish(false, "use --battle=FIELD,GROUP,FORMATION"); yield break; }
            // a moment on the field, so the last field frame is a settled one
            for (double t0 = Time.realtimeSinceStartupAsDouble; Time.realtimeSinceStartupAsDouble - t0 < 1.5;) yield return null;
            if (!host.Game!.RequestBattle(field, group, formation)) { Finish(false, $"the game refused the battle: {host.Game.LastError}"); yield break; }
            Debug.Log($"ffxu shatter check: battle {field},{group},{formation} asked at update {host.View.Current?.Update} in {host.View.Current?.World.Level}");
            string? tracePath = GameSettings.Arg("shatter-trace");
            var trace = tracePath != null ? new StringBuilder() : null;
            string? shots = GameSettings.Arg("shatter-shots");
            if (shots != null) { Directory.CreateDirectory(shots); Application.targetFrameRate = 60; QualitySettings.vSyncCount = 0; }
            int gameUpdates = 0, framesBefore = _runtime.ShatterFramesDrawn, missedBefore = _runtime.MissedSetUps, copiesBefore = _runtime.CopiesMade, maxPieces = 0, shot = 0;
            uint lastSeen = 0, firstUpdate = 0, lastDrawnUpdate = 0;
            double battleSince = 0;
            float minOpacity = 2;
            bool sampled = false;
            // until the battle's first command window (or the transition ended long ago)
            while (true)
            {
                if (Late()) { Finish(false, $"timed out: {gameUpdates} transition update(s), battle {host.View.Current?.World.Battle}"); yield break; }
                if (Stuck()) { Finish(false, $"stuck at update {lastUpdate} during the battle start ({gameUpdates} transition update(s))"); yield break; }
                var sh = _runtime.Shatter;
                if (sh.Update != lastSeen)
                {
                    lastSeen = sh.Update;
                    if (sh.Drawn)
                    {
                        gameUpdates++;
                        if (firstUpdate == 0) firstUpdate = sh.Update;
                        lastDrawnUpdate = sh.Update;
                        maxPieces = Math.Max(maxPieces, sh.Pieces.Count);
                        minOpacity = Math.Min(minOpacity, sh.Opacity);
                        if (!sampled) { sampled = true; Debug.Log("ffxu shatter check: first drawn update: " + Sample(sh)); }
                    }
                    trace?.Append(Line(sh)).Append('\n');
                }
                // the clip: every frame from the request until a second after the last piece (a 60 fps cap)
                if (shots != null && shot < 900 && (gameUpdates == 0 || unchecked((host.View.Current?.Update ?? 0) - lastDrawnUpdate) < 30))
                {
                    yield return new WaitForEndOfFrame();
                    Shoot(Path.Combine(shots, $"shatter-{shot:D4}.jpg"), shot == 0);
                    shot++;
                }
                var s = host.View.Current;
                if (s != null && s.World.Battle && gameUpdates > 0 && !sh.Drawn && unchecked(s.Update - lastDrawnUpdate) > 60) break;
                if (s != null && s.World.Battle && battleSince == 0) battleSince = Time.realtimeSinceStartupAsDouble;
                // the game draws its first piece in the update the battle starts: none 5 s on is a battle with no transition
                if (s != null && s.World.Battle && gameUpdates == 0 && (s.Menus.BattleWindow != 0 || Time.realtimeSinceStartupAsDouble - battleSince > StuckSeconds)) break;
                yield return null;
            }
            // the clip's last pictures are read back and written on worker threads
            for (double t0 = Time.realtimeSinceStartupAsDouble; Volatile.Read(ref _pending) > 0 && Time.realtimeSinceStartupAsDouble - t0 < 5;) yield return null;
            if (trace != null) { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(tracePath!))!); File.WriteAllText(tracePath!, trace.ToString()); }
            int ffxuFrames = _runtime.ShatterFramesDrawn - framesBefore;
            int missed = _runtime.MissedSetUps - missedBefore;
            string summary = string.Format(CultureInfo.InvariantCulture, "{0} transition update(s) {1}..{2}, up to {3} pieces, opacity down to {4:F2}, FFXU drew {5} frame(s), {6} picture(s); glass copied at update {7} ({8} cop(ies), {9})",
                gameUpdates, firstUpdate, lastDrawnUpdate, maxPieces, minOpacity, ffxuFrames, shot, _runtime.CopiedUpdate, _runtime.CopiesMade - copiesBefore, _runtime.Copy.Current);
            if (shots != null)
            {
                float firstMean = Volatile.Read(ref _firstMean);
                summary += string.Format(CultureInfo.InvariantCulture, "; the field picture before the request: mean {0:F1}", firstMean);
                if (firstMean < 0) { Finish(false, "the first picture was never read back: " + summary); yield break; }
                if (firstMean < 8) { Finish(false, "the pictures are black (the field before the request reads black): " + summary); yield break; }
            }
            if (gameUpdates == 0) { Finish(false, "the battle started with no transition frames: " + summary); yield break; }
            if (ffxuFrames == 0) { Finish(false, "the game drew the transition but FFXU drew none of it: " + summary); yield break; }
            if (missed > 0) { Finish(false, "the glass was not copied in the two updates before the first piece (an older or black picture): " + summary); yield break; }
            if (minOpacity >= 1) { Finish(false, "the pieces never fell (opacity stayed 1): " + summary); yield break; }
            Finish(true, summary);
        }

        private int _pending;
        /// <summary>The first picture's mean brightness, written on a worker thread (-1 until it is).</summary>
        private float _firstMean = -1;

        /// <summary>
        /// One picture of the frame drawn, copied on the GPU (not read from the window, which another window over it on
        /// the box's desktop leaves black) and read back without waiting; written as JPEG, rows top first, on a worker
        /// thread. The first picture's mean brightness is kept, to tell a black capture from a clip.
        /// </summary>
        private void Shoot(string file, bool measure)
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

        private static string Line(BattleShatter sh)
        {
            var b = new StringBuilder();
            // the game's target for the pieces beside FFXU's own frame (the window), to tell game space from window space
            b.Append(string.Format(CultureInfo.InvariantCulture, "{0} renders {1} captures {2} setups {13} armed {3} once {4} opacity {5:F3} battle {6} paused {7} target {9}x{10} window {11}x{12} pieces {8}",
                sh.Update, sh.Renders, sh.Captures, sh.Armed ? 1 : 0, sh.Once ? 1 : 0, sh.Opacity, sh.BattleStatus, sh.Paused ? 1 : 0, sh.Pieces.Count,
                sh.TargetWidth, sh.TargetHeight, Screen.width, Screen.height, sh.Setups));
            if (sh.Pieces.Count > 0) b.Append(" first ").Append(HalfText(sh.Pieces[0].First));
            return b.ToString();
        }

        private static string Sample(BattleShatter sh)
        {
            var b = new StringBuilder(Line(sh));
            for (int i = 0; i < Math.Min(3, sh.Pieces.Count); i++)
                b.Append($" | piece {i}: first {HalfText(sh.Pieces[i].First)} second {HalfText(sh.Pieces[i].Second)}");
            return b.ToString();
        }

        private static string HalfText(BattleShatter.Half h)
        {
            var b = new StringBuilder();
            b.Append(h.Count).Append(string.Format(CultureInfo.InvariantCulture, " verts mode {0} draw({1:G3},{2:G3},{3:G3},{4:G3}) m[", h.Mode, h.Draw.r, h.Draw.g, h.Draw.b, h.Draw.a));
            for (int k = 0; k < 16; k++) b.Append(string.Format(CultureInfo.InvariantCulture, k == 0 ? "{0:G4}" : " {0:G4}", h.Matrix[k % 4, k / 4]));
            b.Append("]");
            for (int j = 0; j < h.Count; j++)
                b.Append(string.Format(CultureInfo.InvariantCulture, " p({0:G4},{1:G4},{2:G4}) uv({3:G4},{4:G4}) c({5:G3},{6:G3},{7:G3},{8:G3})",
                    h.Position[j].x, h.Position[j].y, h.Position[j].z, h.Uv[j].x, h.Uv[j].y, h.Colour[j].r, h.Colour[j].g, h.Colour[j].b, h.Colour[j].a));
            return b.ToString();
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest shatter: {(pass ? "PASS" : "FAIL")} ({why})");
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
