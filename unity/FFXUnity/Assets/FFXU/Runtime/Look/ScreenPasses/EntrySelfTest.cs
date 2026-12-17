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
    /// <item>the start is not the field's last copy (none was made in the 30 updates before: <see cref="ShatterCopy"/>);</item>
    /// <item>with <c>--entry-shots</c>, the field never showed a picture before the request (a room under its cover for
    /// <see cref="FieldSeconds"/>);</item>
    /// <item>with <c>--entry-probe</c>, the trail read back while it covers the picture is not a picture (a flat colour:
    /// the pass's draws did not get their textures; <see cref="TrailFollows"/>).</item>
    /// </list>
    /// <c>--entry-trace=FILE</c> writes one line per update (the decoded state) for study; <c>--entry-shots=DIR</c>
    /// writes the field's picture before the request (<c>before.jpg</c>), then a picture a frame from the
    /// request until a second after the effect (a 60 fps cap), copied on the GPU and, with the probe on, the pass's
    /// own composite beside it (<c>own-NNNN.jpg</c>), with the pass's state a frame
    /// (<c>frames.txt</c>), and fails when the field picture before the request reads black. <c>--entry-probe</c> has
    /// the pass also keep its buffers for the self-test to read back as they are (<c>buffers.txt</c>,
    /// <see cref="EntryPass.Probe"/>).
    /// </summary>
    internal sealed class EntrySelfTest : MonoBehaviour
    {
        private const double StuckSeconds = 5;
        /// <summary>How long the field's picture is waited for (<c>--entry-shots</c>): a room just come into is under its cover.</summary>
        internal const double FieldSeconds = 12;
        /// <summary>The mean brightness (0..255) a picture has to have to be a picture and not a black cover.</summary>
        internal const float PictureMean = 8f;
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
            string? shots = GameSettings.Arg("entry-shots");
            EntryPass.Probe = GameSettings.Flag("entry-probe");
            var frames = shots != null ? new StringBuilder() : null;
            if (shots != null)
            {
                Directory.CreateDirectory(shots);
                Application.targetFrameRate = 60;
                QualitySettings.vSyncCount = 0;
                // the field before the battle is a frame drawn before the request (the game blanks its own picture as
                // soon as the battle starts). A room just come into is under its cover, and a window's first captures
                // can read black (the room checks retake theirs), so pictures are taken until one reads as a picture
                // (FieldReady; a black one is not kept). The request is then made where the game's own code makes it
                // (in the frame's update: made at the frame's end it costs the game 40 frames)
                for (double waitFrom = Time.realtimeSinceStartupAsDouble;
                     !FieldReady(Volatile.Read(ref _firstMean), Time.realtimeSinceStartupAsDouble - waitFrom);)
                {
                    yield return new WaitForEndOfFrame();
                    Shoot(Path.Combine(shots, "before.jpg"), true);
                    for (int w = 0; w < 3; w++) yield return null;
                }
            }
            if (!host.Game!.RequestBattle(field, group, formation)) { Finish(false, $"the game refused the battle: {host.Game.LastError}"); yield break; }
            Debug.Log($"ffxu entry check: battle {field},{group},{formation} asked at update {host.View.Current?.Update} in {host.View.Current?.World.Level}");
            string? tracePath = GameSettings.Arg("entry-trace");
            var trace = tracePath != null ? new StringBuilder() : null;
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
                    Shoot(Path.Combine(shots, $"entry-{shot:D4}.jpg"), false);
                    if (_runtime.EntryShot is { } own) ShootRt(own.rt, Path.Combine(shots, $"own-{shot:D4}.jpg"));
                    // the probe's readings, every frame of the effect: the camera picture, the composite and the pass's
                    // buffers, read back from their textures as the frame leaves them
                    if (EntryPass.Probe && _runtime.EntryRenderer is { } pass && pass.ProbeTarget != null)
                    {
                        bool cover = _runtime.Entry.BlurAlpha >= 0.99f;
                        Read(shots, "source", shot, pass.ProbeSource, cover);
                        Read(shots, "target", shot, pass.ProbeTarget, cover);
                        Read(shots, "live", shot, pass.LiveTexture, cover);
                        Read(shots, "hist0", shot, pass.HistTexture(0), cover);
                        Read(shots, "hist1", shot, pass.HistTexture(1), cover);
                        Read(shots, "front0", shot, pass.FrontTexture(0), cover);
                        Read(shots, "front1", shot, pass.FrontTexture(1), cover);
                    }
                    frames?.Append("frame ").Append(shot).Append(": update ").Append(host.View.Current is { } now ? now.Update : 0u)
                        .Append(" drawn ").Append(_runtime.EntryFramesDrawn).Append(' ').Append(_runtime.EntryLast).Append('\n');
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
            for (double t0 = Time.realtimeSinceStartupAsDouble; (Volatile.Read(ref _pending) > 0 || Volatile.Read(ref _reading) > 0) && Time.realtimeSinceStartupAsDouble - t0 < 5;) yield return null;
            if (trace != null) { Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(tracePath!))!); File.WriteAllText(tracePath!, trace.ToString()); }
            if (frames != null) File.WriteAllText(Path.Combine(shots!, "frames.txt"), frames.ToString());
            if (shots != null && _buffers.Length > 0) File.WriteAllText(Path.Combine(shots!, "buffers.txt"), _buffers.ToString());
            int ffxuFrames = _runtime.EntryFramesDrawn - framesBefore;
            string summary = string.Format(CultureInfo.InvariantCulture, "{0} entry update(s) {1}..{2}, lines up to {3:F2}, the blur on in {4} update(s), its time up to {5:F2}, FFXU drew {6} frame(s), {7} picture(s); glass copied at update {8} ({9})",
                gameUpdates, firstUpdate, lastOnUpdate, maxStrength, blurUpdates, maxTime, ffxuFrames, shot, _runtime.CopiedUpdate, _runtime.Copy.Current);
            var result = new Result
            {
                FirstMean = shots != null ? Volatile.Read(ref _firstMean) : -1f, GameUpdates = gameUpdates, FfxuFrames = ffxuFrames,
                BlurUpdates = blurUpdates, MaxStrength = maxStrength, GlassFresh = _runtime.EntryGlassFresh,
                Probed = EntryPass.Probe, TrailMean = _coverShot < 0 ? -1f : _coverTrail, LiveMean = _coverLive
            };
            if (shots != null)
                summary += string.Format(CultureInfo.InvariantCulture, "; the field picture before the request: mean {0:F1}", result.FirstMean);
            if (result.Probed)
                summary += string.Format(CultureInfo.InvariantCulture, "; the trail's mean {0:F1} beside the live copy's {1:F1}", result.TrailMean, result.LiveMean);
            string? problem = Problem(result, shots != null);
            Finish(problem == null, problem == null ? summary : problem + ": " + summary);
        }

        /// <summary>
        /// Whether the battle is asked for now (<c>--entry-shots</c>): the field's latest picture read back as a picture
        /// (its mean at least <see cref="PictureMean"/>), or <paramref name="waited"/> seconds passed (<see cref="FieldSeconds"/>:
        /// the verdict tells when none came). The game's swirl starts on the field's picture, and a room just come into
        /// is still under its cover.
        /// </summary>
        internal static bool FieldReady(float mean, double waited) => mean >= PictureMean || waited >= FieldSeconds;

        /// <summary>The run's counts, for <see cref="Problem"/>.</summary>
        internal struct Result
        {
            /// <summary>The brightest mean of the field's pictures before the request: -1 when none was taken or read back.</summary>
            public float FirstMean;
            /// <summary>The updates the game drew the swirl or ran its blur for.</summary>
            public int GameUpdates;
            /// <summary>The frames FFXU's pass drew in.</summary>
            public int FfxuFrames;
            /// <summary>The updates the game's blur was on in.</summary>
            public int BlurUpdates;
            /// <summary>The lines' greatest strength.</summary>
            public float MaxStrength;
            /// <summary>The entry started on the field's last copy.</summary>
            public bool GlassFresh;
            /// <summary>The probe was on: the trail and the live copy were read back (<see cref="TrailMean"/>, <see cref="LiveMean"/>).</summary>
            public bool Probed;
            /// <summary>The probe's reading of the trail (the brighter of its two buffers) in the last frame read while it covered the picture, or -1: linear, times 255.</summary>
            public float TrailMean;
            /// <summary>The probe's reading of the live copy in that frame: linear, times 255.</summary>
            public float LiveMean;
        }

        /// <summary>The least share of the live copy's mean the trail's may have (<see cref="TrailFollows"/>).</summary>
        internal const float TrailShare = 0.2f;

        /// <summary>
        /// Whether the trail, read back while it covers the picture (<c>--entry-probe</c>), is a picture like the copy
        /// under it: its mean at least <see cref="TrailShare"/> of the live copy's. The trail starts on the field's
        /// picture and keeps 99 of it 100 an update, zooming into it; a trail that reads as a flat dark colour is a pass
        /// whose draws do not get their textures.
        /// </summary>
        internal static bool TrailFollows(float trail, float live) => trail >= TrailShare * live;

        /// <summary>
        /// The probe's stride in pixels over a texture <paramref name="width"/> wide: the first from
        /// <paramref name="wanted"/> on that shares no factor with the width. One that does lands the samples on a few
        /// columns, and the grid read is not the picture (930, a half of 1860, is 2 x 3 x 5 x 31).
        /// </summary>
        internal static int ReadStep(int wanted, int width)
        {
            int s = Math.Max(1, wanted);
            for (; Gcd(s, width) > 1; s++) { }
            return s;
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0) (a, b) = (b, a % b);
            return a;
        }

        /// <summary>
        /// Why the run fails, or null when it passes. <paramref name="pictures"/>: the run took pictures (then the
        /// field's picture before the request is judged first).
        /// </summary>
        internal static string? Problem(in Result r, bool pictures)
        {
            if (pictures)
            {
                if (r.FirstMean < 0) return "the first picture was never read back";
                if (r.FirstMean < PictureMean) return "the pictures are black (the field before the request reads black)";
            }
            if (r.Probed && r.TrailMean < 0) return "the probe read no trail while it covered the picture";
            if (r.Probed && !TrailFollows(r.TrailMean, r.LiveMean)) return "the trail is not the field's picture (it reads as a flat colour)";
            if (r.GameUpdates == 0) return "the battle started with no story entry (no swirl was drawn)";
            if (r.FfxuFrames == 0) return "the game drew the entry but FFXU drew none of it";
            if (r.MaxStrength <= 0) return "the lines never lit (their depths and fade bytes stayed 0)";
            if (r.BlurUpdates == 0) return "the game's blur was never on (its update was not reached)";
            if (!r.GlassFresh) return "the entry does not start on the field's last copy";
            return null;
        }

        private static int _pending;
        /// <summary>The brightest measured picture's mean brightness, written on worker threads (-1 until one is).</summary>
        private static float _firstMean = -1;

        /// <summary>
        /// One picture of the window's frame drawn, copied on the GPU (not read from the window, which another window
        /// over it leaves black) and read back without waiting; written as JPEG, rows top first, on a worker thread.
        /// The measured pictures' brightest mean is kept (the field before the battle), to tell a black capture from
        /// a picture (as the shatter check's).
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
                Write(request, w, h, bottomFirst, file, measure);
            });
        }

        /// <summary>
        /// One picture of the pass's own composite (<see cref="EntryPass.Shot"/>, with the probe on), read back from
        /// its texture without waiting: beside the window's, it tells what the window showed of the pass's work.
        /// </summary>
        private static void ShootRt(RenderTexture rt, string file)
        {
            if (Volatile.Read(ref _pending) > 24) return;
            int w = rt.width, h = rt.height;
            Interlocked.Increment(ref _pending);
            AsyncGPUReadback.Request(rt, 0, TextureFormat.RGBA32, request =>
            {
                if (request.hasError) { Interlocked.Decrement(ref _pending); return; }
                Write(request, w, h, true, file, false);
            });
        }

        /// <summary>
        /// The read-back picture, its rows turned top first, its mean kept when it is measured, written as JPEG on a
        /// worker thread.
        /// </summary>
        private static void Write(AsyncGPUReadbackRequest request, int w, int h, bool bottomFirst, string file, bool measure)
        {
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
                            a.CopyTo(row);
                            b.CopyTo(a);
                            b.CopyFrom(row);
                        }
                    }
                    if (measure)
                    {
                        long sum = 0;
                        for (int i = 0; i < data.Length; i += 4) sum += data[i] + data[i + 1] + data[i + 2];
                        float mean = sum / (3f * Math.Max(1, data.Length / 4));
                        float seen;
                        do
                        {
                            seen = Volatile.Read(ref _firstMean);
                            if (mean <= seen) break;
                        } while (Interlocked.CompareExchange(ref _firstMean, mean, seen) != seen);
                        // a black cover is not the field's picture: only a picture is kept
                        if (mean < PictureMean) return;
                    }
                    var jpg = ImageConversion.EncodeNativeArrayToJPG(data, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, (uint)w, (uint)h, 0, 90);
                    File.WriteAllBytes(file, jpg.ToArray());
                    jpg.Dispose();
                }
                finally { data.Dispose(); Interlocked.Decrement(ref _pending); }
            });
        }

        /// <summary>The probe's readings (<c>buffers.txt</c>): a line per buffer per frame read.</summary>
        private static readonly StringBuilder _buffers = new StringBuilder();
        private static int _reading;
        private const int ReadStride = 5;

        /// <summary>
        /// Reads a texture back as the frame leaves it (no draw of the pass's in between) and notes its green channel:
        /// mean, least and greatest over the pixels (every <see cref="ReadStride"/>th), and a 4 x 4 grid of means. A float
        /// buffer is read in its own numbers times 255 (linear); a byte one as its bytes (encoded, as the window shows them).
        /// </summary>
        private static void Read(string shots, string name, int shot, Texture? t, bool cover)
        {
            if (t == null) return;
            bool linear = t.graphicsFormat != UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB;
            int w = t.width, h = t.height, id = t.GetInstanceID();
            _reading++;
            AsyncGPUReadback.Request(t, 0, linear ? TextureFormat.RGBAFloat : TextureFormat.RGBA32, request =>
            {
                try
                {
                    if (request.hasError) { _buffers.Append(shot).Append(' ').Append(name).Append(" error\n"); return; }
                    var data = linear ? request.GetData<float>() : new NativeArray<float>(0, Allocator.Temp);
                    if (linear) Note(data, 4, 1, w, h, linear, shot, name, id, cover);
                    else
                    {
                        var b = request.GetData<byte>();
                        var f = new NativeArray<float>(b.Length, Allocator.Temp);
                        for (int i = 0; i < b.Length; i++) f[i] = b[i];
                        Note(f, 4, 1, w, h, false, shot, name, id, cover);
                        f.Dispose();
                        data.Dispose();
                    }
                    if (!linear) data.Dispose();
                }
                finally { _reading--; }
            });
        }

        /// <summary>The last frame read while the trail covered the picture, its trail (the brighter buffer) and its live copy.</summary>
        private static int _coverShot = -1;
        private static float _coverTrail, _coverLive;

        private static void Note(NativeArray<float> f, int stride, int channel, int w, int h, bool linear, int shot, string name, int id, bool cover)
        {
            double sum = 0; float lo = float.MaxValue, hi = float.MinValue; long n = 0;
            var grid = new double[16];
            var count = new int[16];
            int step = stride * ReadStep(ReadStride, w);
            for (int i = channel; i < f.Length; i += step)
            {
                float v = f[i];
                if (linear) v *= 255f;
                sum += v; n++;
                if (v < lo) lo = v;
                if (v > hi) hi = v;
                int pixel = i / stride, x = pixel % w, y = pixel / w;
                if (y < h) { int g = Math.Min(3, y * 4 / h) * 4 + Math.Min(3, x * 4 / w); grid[g] += v; count[g]++; }
            }
            var sb = new StringBuilder(200);
            sb.Append(shot).Append(' ').Append(name).Append(' ').Append(w).Append('x').Append(h).Append(" id ").Append(id)
              .Append(linear ? " lin mean " : " srgb mean ").Append((sum / Math.Max(1, n)).ToString("F2", CultureInfo.InvariantCulture))
              .Append(" min ").Append(lo.ToString("F1", CultureInfo.InvariantCulture)).Append(" max ").Append(hi.ToString("F1", CultureInfo.InvariantCulture)).Append(" grid");
            for (int g = 0; g < 16; g++) sb.Append(' ').Append((grid[g] / Math.Max(1, count[g])).ToString("F1", CultureInfo.InvariantCulture));
            _buffers.AppendLine(sb.ToString());
            if (cover)
            {
                float mean = (float)(sum / Math.Max(1, n));
                if (shot > _coverShot) { _coverShot = shot; _coverTrail = 0f; _coverLive = 0f; }
                if (shot == _coverShot)
                {
                    if (name == "live") _coverLive = mean;
                    else if (name.StartsWith("front", StringComparison.Ordinal)) _coverTrail = Mathf.Max(_coverTrail, mean);
                }
            }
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
