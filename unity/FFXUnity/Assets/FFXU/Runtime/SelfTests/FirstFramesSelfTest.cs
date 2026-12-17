// FFXU (lane B527, sin-water-load-flash): dev-only check that a room's first drawn frames already show its
// effect textures. Every frame from the moment the room is first shown is captured at 60 fps, with the
// effect view's pending texture loads logged per capture, so a texture drawn in too late is seen and named.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.Effects;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Dev-only runner (<c>--selftest-first-frames=OUT_DIR</c>, lane B527). Boots with <c>--devsave=N</c>,
    /// waits for the room (control), then records <c>--first-frames=N</c> rendered frames (default 180, 3 s at
    /// 60 fps) into OUT_DIR/clip, one JPEG per frame, plus <c>frames.txt</c>: for each effect capture, how many
    /// of its textured draws were drawn and how many of its textures were still loading
    /// (<see cref="Effects.EffectDrawView.PendingTextureLoads"/>). With <c>--first-frames-warp=MAP[,ENTRANCE]</c>
    /// it asks for that room jump first and starts recording at the request itself, so the warped-to room's
    /// first drawn frames (the loads a player would see right after a room load) are what is measured.
    /// PASS when the target room was measured (textured draws seen) and no effect texture was still loading on
    /// any of its captures while the room was on screen (the load hold/cover hides frames, so loads still in
    /// flight behind it are not a flash); FAIL names the late textures.
    /// </summary>
    [DefaultExecutionOrder(1100)]
    internal sealed class FirstFramesSelfTest : MonoBehaviour
    {
        private string _outDir = "";
        private int _frames = 180;
        private bool _done;
        private double _deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev) return;
            string? dir = GameSettings.Arg("selftest-first-frames");
            if (string.IsNullOrEmpty(dir) || GameHost.Instance == null) return;
            var go = new GameObject("FFXU first-frames self-test");
            DontDestroyOnLoad(go);
            var t = go.AddComponent<FirstFramesSelfTest>();
            t._outDir = Path.GetFullPath(Path.IsPathRooted(dir!) ? dir! : Path.Combine(Paths.Data, dir!));
            t._frames = Mathf.Clamp(GameSettings.Int("first-frames", 180), 1, 1200);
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
            if (Late()) { Finish(false, "timed out waiting for the room"); yield break; }
            // --first-frames-warp=MAP[,ENTRANCE]: jump to another room (e.g. 322 sins00 from a sins02 save) and
            // start recording AT the jump request, so the target room's first drawn frames are in the clip —
            // waiting for the room to be shown first would miss exactly the flash this check exists to catch.
            int warpMap = -1, entrance = 0;
            if (GameSettings.Arg("first-frames-warp") is { Length: > 0 } warpArg)
            {
                var parts = warpArg.Split(',');
                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out warpMap)
                    || (parts.Length > 1 && !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out entrance)))
                { Finish(false, $"bad --first-frames-warp '{warpArg}'"); yield break; }
                // the game refuses while its current scene is starting: ask again until it accepts (FallingWaterPlace)
                double askUntil = Time.realtimeSinceStartupAsDouble + 60;
                while (!Late() && Time.realtimeSinceStartupAsDouble < askUntil
                       && !string.IsNullOrEmpty(host.Game!.MapJumpRefusal(warpMap, entrance)))
                    yield return null;
                if (Late() || !host.Game!.RequestMapJump(warpMap, entrance))
                { Finish(false, $"warp to map {warpMap} refused: {host.Game!.LastError}"); yield break; }
                Debug.Log($"ffx first-frames: warp to map {warpMap} accepted");
            }
            var s0 = host.View.Current!;
            Debug.Log($"ffx first-frames: map={s0.World.Map} level={s0.World.Level} story={s0.World.Story} event={s0.World.Event} "
                + $"eventFrame={s0.World.EventFrame} update={s0.Update} speed={UserSettings.Effective().Speed} warpMap={warpMap}");

            var clip = new FrameClip(Path.Combine(_outDir, "clip"), _frames);
            int prevFps = Application.targetFrameRate, prevVsync = QualitySettings.vSyncCount;
            QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60;
            var lines = new List<string>();
            var seenTextures = new HashSet<string>();
            int totalTextured = 0;
            var eof = new WaitForEndOfFrame();
            try
            {
                uint last = 0;
                while (!Late() && clip.Frames < _frames)
                {
                    yield return eof;
                    clip.Frame(host.View.Current?.Update ?? 0);
                    var draw = effects.Draw;
                    var c = draw.Capture;
                    if (c.Update == last || c.Update == 0) continue;
                    last = c.Update;
                    // count only the target room's own captures (the room booted into, or the warped-to one), and
                    // only while the room is actually on screen: a texture still loading behind the room-load
                    // cover is not a flash — the player never sees that frame. The capture must also be the one
                    // actually built for the screen (shown.Update == its own update): during the room change the
                    // prefetch reads the incoming capture while the previous room's build is still the picture,
                    // and that frame is not one of the new room's drawn frames.
                    int curMap = host.View.Current?.World.Map ?? -1;
                    var shown = draw.Shown;
                    bool inTarget = (warpMap < 0 || curMap == warpMap) && !WarpWait.CoverUp && shown.Update == c.Update;
                    var pending = draw.PendingTextureLoads();
                    if (inTarget)
                    {
                        foreach (var p in pending) seenTextures.Add(p);
                        if (shown.Textured > totalTextured) totalTextured = shown.Textured;
                    }
                    lines.Add(string.Format(CultureInfo.InvariantCulture,
                        "update {0} map={1} shown update={2} draws={3} textured={4} pending={5} [{6}] visible={7}",
                        c.Update, curMap, shown.Update, shown.Draws, shown.Textured, pending.Count, string.Join(",", pending), inTarget));
                }
                double drain = Time.realtimeSinceStartupAsDouble + 15.0;
                while (clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < drain) yield return null;
            }
            finally
            {
                clip.Close();
                Application.targetFrameRate = prevFps; QualitySettings.vSyncCount = prevVsync;
            }
            File.WriteAllLines(Path.Combine(_outDir, "frames.txt"), lines);
            bool measured = clip.Frames >= _frames && totalTextured > 0;
            bool ok = measured && seenTextures.Count == 0;
            Finish(ok, $"{(measured ? "" : "not measured: ")}frames={clip.Frames}/{_frames} texturedDraws={totalTextured} "
                + $"pendingTextures={seenTextures.Count} [{string.Join(",", seenTextures)}] out={_outDir}");
        }

        private void Finish(bool ok, string note)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest first-frames: {(ok ? "PASS" : "FAIL")} ({note})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
