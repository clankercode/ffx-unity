// FFXU (lane B405, sin-clouds-flash): live diagnostic for effect sprites that flash for a frame (Sin's Sea of
// Sorrow clouds): per-quad dumps of the capture and of what the effects blend draws, plus a 60 fps clip.
#nullable enable
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Effects;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Dev-only runner (<c>--selftest-cloud-flash=OUT_DIR</c>, lane B405). Waits for the devsave's room
    /// (<c>--devsave=109</c> is in <c>sins02</c>), then for <c>--cloud-updates=N</c> captures writes one line per quad
    /// of every draw whose texture contains <c>--cloud-tex=NAME</c> (default <c>13824_19</c>, the sins02 cloud puffs):
    /// its centre, size, the corners' alpha, whether it is drawn, and where the blend starts it. Then a 60 fps clip of
    /// <c>--cloud-clip-frames</c> frames. <see cref="EffectDrawView.FlashQuads"/> counts what B405 is about.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class CloudFlashSelfTest : MonoBehaviour
    {
        private string _outDir = "";
        private string _tex = "13824_19";
        private int _updates = 90, _clipFrames = 240;
        private bool _done;
        private double _deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-cloud-flash");
            if (string.IsNullOrEmpty(dir) || GameHost.Instance == null) return;
            var go = new GameObject("FFXU cloud-flash self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<CloudFlashSelfTest>();
            t._outDir = Path.GetFullPath(Path.IsPathRooted(dir!) ? dir! : Path.Combine(Paths.Data, dir!));
            t._tex = GameSettings.Arg("cloud-tex") is { Length: > 0 } tex ? tex : t._tex;
            t._updates = Mathf.Clamp(GameSettings.Int("cloud-updates", 90), 0, 2000);
            t._clipFrames = Mathf.Clamp(GameSettings.Int("cloud-clip-frames", 240), 0, 1200);
        }

        private void Start()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            StartCoroutine(Run());
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble >= _deadline;

        // fail closed: a run whose coroutine threw or stalled past the deadline ends as a FAIL, never runs on
        private void Update()
        {
            if (!_done && _deadline > 0 && Time.realtimeSinceStartupAsDouble >= _deadline + 30) Finish(false, "no result 30 s after the deadline");
        }

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance is not { Started: true } h || h.StartupPackPending || h.View.Current == null))
                yield return null;
            var host = GameHost.Instance;
            var effects = EffectsRuntime.Instance;
            if (host?.Game == null || effects == null || Late()) { Finish(false, "host or effects runtime missing"); yield break; }
            foreach (var o in FindObjectsByType<StateOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            foreach (var o in FindObjectsByType<FpsOverlay>(FindObjectsSortMode.None)) o.enabled = false;
            Directory.CreateDirectory(_outDir);
            while (!Late() && !WarpWait.AnyRoomShown(host, requireControl: true)) yield return null;
            // --cloud-wait=S: seconds in the room before the capture (the sins02 cloud field fills in over minutes of
            // game time; the owner's report was taken ~17,000 event frames in)
            float wait = Mathf.Max(2f, GameSettings.Int("cloud-wait", 2));
            for (float wt = 0; !Late() && wt < wait; wt += Time.unscaledDeltaTime) yield return null;
            if (Late()) { Finish(false, "timed out waiting for the room"); yield break; }
            // the owner's view (report 2026-12-15_1947_sins02: scene-space eye and target, 31° vertical field of view);
            // --cloud-cam=off keeps the game's camera, --cloud-cam=ex,ey,ez,tx,ty,tz[,fov] sets another
            string camArg = GameSettings.Arg("cloud-cam") ?? "184.7,151.9,-926.9,174.8,33.7,-730.4,31";
            var world = StateView3D.Instance;
            if (camArg != "off" && world != null)
            {
                var v = camArg.Split(',');
                var n = new float[v.Length];
                bool parsed = v.Length is 6 or 7;
                for (int i = 0; parsed && i < v.Length; i++)
                    parsed = float.TryParse(v[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i]) && float.IsFinite(n[i]);
                if (!parsed) { Finish(false, $"bad --cloud-cam '{camArg}' (ex,ey,ez,tx,ty,tz[,fov] or off)"); yield break; }
                world.CloseUp = (new Vector3(n[0], n[1], n[2]), new Vector3(n[3], n[4], n[5]));
                if (v.Length > 6) world.CloseUpFov = n[6];
                for (int i = 0; i < 12 && !Late(); i++) yield return null;
            }
            var s0 = host.View.Current!;
            Debug.Log($"ffx cloud-flash: map={s0.World.Map} level={s0.World.Level} story={s0.World.Story} event={s0.World.Event} "
                + $"eventFrame={s0.World.EventFrame} speed={UserSettings.Effective().Speed} glow=({s0.Look.GlowNone},{s0.Look.GlowFull},"
                + $"{s0.Look.GlowGain},{s0.Look.GlowSpread}) fog=({s0.Look.FogNear},{s0.Look.FogFar}) bg={s0.Look.Background} "
                + $"colourScale={s0.Look.ColourScale} globalTime={s0.Look.GlobalTime}");

            var sb = new StringBuilder(1 << 20);
            var census = new System.Collections.Generic.Dictionary<string, (int Flat, int All, float MaxA, int Zero, int Draws)>();
            uint last = 0;
            int seen = 0, flashes = 0, quads = 0, hotStarts = 0;
            var eof = new WaitForEndOfFrame();
            while (!Late() && seen < _updates)
            {
                yield return eof;
                var draw = effects.Draw;
                var c = draw.Capture;
                if (c.Update == last) continue;
                last = c.Update;
                seen++;
                var f = draw.FlashQuads(_tex);
                flashes += f.Flashes; quads += f.Quads; hotStarts += f.HotStarts;
                sb.AppendFormat(CultureInfo.InvariantCulture, "=== update {0} blending={1} weight={2:F3} quads={3} flashes={4} hotStarts={5}\n",
                    c.Update, draw.Blended, draw.BlendWeight, f.Quads, f.Flashes, f.HotStarts);
                draw.DumpQuads(_tex, sb);
                draw.FlatUvCensus(census);
            }
            var cs = new StringBuilder();
            int flatAll = 0, triAll = 0;
            foreach (var kv in census)
            {
                flatAll += kv.Value.Flat; triAll += kv.Value.All;
                cs.AppendFormat(CultureInfo.InvariantCulture, "{0} flat={1} all={2} zeroUv={3} maxA={4:F3} drawUpdates={5}\n",
                    kv.Key, kv.Value.Flat, kv.Value.All, kv.Value.Zero, kv.Value.MaxA, kv.Value.Draws);
            }
            File.WriteAllText(Path.Combine(_outDir, "flat-uv-census.txt"), cs.ToString());
            Debug.Log($"ffx cloud-flash: flat-uv census {flatAll} of {triAll} drawn textured triangles over {census.Count} textures");
            File.WriteAllText(Path.Combine(_outDir, "quads.txt"), sb.ToString());
            Debug.Log($"ffx cloud-flash: {seen} updates, {quads} cloud quads, {flashes} flash quads, {hotStarts} hot-start quads "
                + $"(eventFrame {host.View.Current?.World.EventFrame})");

            if (_clipFrames > 0)
            {
                var clip = new FrameClip(Path.Combine(_outDir, "clip"), _clipFrames);
                int prevFps = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
                try
                {
                    while (!Late() && clip.Frames < _clipFrames)
                    {
                        yield return eof;
                        clip.Frame(host.View.Current?.Update ?? 0);
                    }
                    double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                    while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
                }
                finally
                {
                    clip.Close();
                    Application.targetFrameRate = prevFps; QualitySettings.vSyncCount = prevVsync;
                }
            }
            if (world != null) world.CloseUp = null;
            // B405: a drawn quad faded in from a start far brighter than itself is the flash this test is about
            // fail closed: a run cut short by the deadline, or one that never saw a quad of the texture, measured nothing
            bool measured = seen >= _updates && (quads > 0 || _updates == 0);
            bool ok = measured && (hotStarts == 0 || GameSettings.Flag("cloud-allow-hot"));
            Finish(ok, $"{(measured ? "" : "not measured: ")}updates={seen}/{_updates} quads={quads} flashes={flashes} hotStarts={hotStarts} out={_outDir}");
        }

        private void Finish(bool ok, string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest cloud-flash: {(ok ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
