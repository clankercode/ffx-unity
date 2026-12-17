// FFXU (lane B503 decal-flicker): counts z-fighting around a coplanar decal as flickering pixels, while a camera
// pans over it. Dev builds only. The owner saw a wall glyph flicker in Omega Ruins' Third camera and not under the
// game's; this probe measures the same thing numerically (a pixel counts as flickering when it moves more than
// 8/255 in a channel between consecutive frames, inside a square crop centred on the decal point).
//
//   --selftest-decal-flicker=DIR            (under the data folder) where the files go
//   --flicker-warp=MAP[:ENT]                jump there first (a map number or room code, e.g. omeg00)
//   --flicker-at=x,y,z                      the decal point, Unity scene space
//                                           (omeg00's glyph wall: -608,-323,492)
//   --flicker-mode=third|closeup|boom|owner third pans FFXU's own Third camera (the own-mode near rule); closeup
//                                           holds StateView3D.CloseUp at exact distances (which draws through the
//                                           game camera, the game-near rule); boom sweeps the Third camera at its
//                                           tightest zoom and First person in a narrow room, recording each frame
//                                           how close the nearest scenery sits to the camera against the near plane
//                                           (the boom-clipping check) — one run each; owner reproduces the Omega
//                                           Ruins glyph report (2026-12-17 00:57): it poses the game camera at the
//                                           report's exact drawn pose, identifies the glowing cyan glyph by
//                                           solo-capturing every renderer candidate (stills + identify.tsv), then
//                                           pans ±degrees and dollies ±units around that pose, counting flicker
//                                           only inside the glyph's own pixels and its overhang pixels
//   --flicker-eye=x,y,z                     the owner camera's eye, Unity scene space
//                                           (default -566.6,-292.4,496.8 for owner and third)
//   --flicker-rot=x,y,z                     the owner camera's euler degrees (default 24.2,269.3,0)
//   --flicker-fovy=F                        the owner camera's vertical fov, degrees (default 31)
//   --flicker-pan=F                         the owner pan half-span, degrees (default 3)
//   --flicker-dolly=F                       the owner dolly half-span, units along the view dir (default 2)
//   --flicker-dists=7,15,27                 the closeup sweep distances
//   --flicker-seconds=S                     seconds per half-sweep (default 3)
//   --flicker-zoom=F                        the third camera's zoom (default 1)
//   --flicker-speed=F                       the game speed for the clip, x0.25..x8 (default 1; the owner played x2).
//                                           In third mode the boom is posed on the owner report's own geometry —
//                                           the pivot on the reported view dir, the orbit at the reported yaw and
//                                           pitch, so the drawn camera lands on the reported eye (glyph ~31 units
//                                           away, as the owner had it) — and the glyph-masked count uses a
//                                           world-space disc at that point: the one-shot glow fade is long over
//                                           by the time the Third boom draws, so there is no bright frame to
//                                           mask from.
//
// B503 contrast probe: every mode logs a decal-on vs decal-hidden line — the effect draws held back for one
// frame, mean |diff| inside the glyph mask (owner mode, at the glow-active identification frame) or the glyph's
// disc (third mode, the faded steady state). Below the 8/255 flicker threshold that state cannot show flicker,
// so a zero there means "cannot see", not "no fight"; the report must say so.
//
// DIR/counts.tsv: one row per frame (clip, frame, game update, near and far plane of the drawn camera, the drawn
// mode, the decal point's viewport position and view distance, flickering pixels in the crop). DIR/crops/ keeps
// every 20th crop as a jpg. DIR/summary.tsv: per clip the frames counted, the mean and peak flickering pixels, and
// the near planes seen. boom instead writes DIR/booms.tsv (per frame the camera's distance to the leader's chest and
// to the nearest scenery ray hit, and whether either sits inside the near plane) and full frames to DIR/shots. It
// passes only when every clip counted the frames it asked for — a clip the deadline or a camera-mode wait cut
// short is a FAIL, never a PASS over 1-frame numbers (B503: the omeg00 runs ate a 240 s deadline and still said PASS).
// Review 2026-12-17: a FAIL is final (no PASS line follows one), a run that counted no clip cannot PASS, and in third
// mode every captured frame must be drawn from the orbit the probe poses (PinnedPoseVerdict).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Fire;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;

namespace FFXU.Runtime
{
    internal sealed class DecalFlickerSelfTest : MonoBehaviour
    {
        private const int CropHalf = 96;
        private const int DiffThreshold = 8;
        private const int CropSize = CropHalf * 2;

        private string _dir = "";
        private Vector3 _at = new(-608f, -323f, 492f); // omeg00's glyph wall (owner report 2026-12-17, scene space)
        private Vector3 _eye = new(-575.34f, -321.07f, 549.24f); // the owner's game eye, for the closeup direction
        private string _warp = "";
        private int _warpEnt;
        private bool _closeup, _boom, _owner;
        private float[] _dists = { 7f, 15f, 27f };
        private float _seconds = 3f;
        private float _zoom = 1f;
        private Vector3 _ownerRot = new(24.2f, 269.3f, 0f); // the owner's drawn camera (report 2026-12-17 00:57 omeg00)
        private float _fov = 31f, _panDeg = 3f, _dolly = 2f;
        private float _speed = 1f; // game speed for the clip (the owner played at ×2)
        private Vector3 _glyphWorld; private Renderer? _glyphRenderer;
        private bool[]? _overhang; private int _screenW, _screenH; // the overhang mask, full-frame pixel space
        private bool[]? _glyphMask; // the glyph's own pixels from the brightest settle-scan frame (stored: the count stays at the glyph's position once the glow fades)
        private bool _discMask; // third mode: mask by the world-space disc at the glyph point (no bright phase to store a mask from)
        private const float PoseTolerance = .25f; // units; the pose loop's own tolerance for "the camera is on the owner's eye"
        private bool _pinnedPose; // third mode: each capture checks the drawn camera against the orbit the probe posed
        private Vector3 _expectedPose; // where that orbit puts the camera for the frame about to render
        private float _boomLength; // the orbit's radius at the run's zoom (CameraModes.Third: leader height x boom heights x zoom)
        /// <summary>The glyph disc's radius, world units (the diamond is ≈3.2×1.9 units at its wall).</summary>
        internal const float DiscRadius = 2f;
        /// <summary>Round 5, owner mode (the game camera at the owner's eye, vertical fov 31°): the glyph's bbox in the
        /// probe's own capture was x 632–823, y 700–811 of 1861×1024. The capture's rows count from the bottom, so its
        /// centre is viewport (0.391, 0.738); the 0.263 this line used to carry is the top-down reading. The 31 units
        /// along the ray are the fallback OwnerMode takes where no collider answers, not a measured distance. Kept for
        /// the record: nothing reads these; third mode masks with the world point set in ThirdClipPinned, which is on
        /// that ray (review 2026-12-17 checked it against the pose).</summary>
        internal const float GlyphVpX = 0.391f, GlyphVpY = 0.738f, GlyphDist = 31f;
        private double _deadline;
        private bool _done;
        private readonly StringBuilder _rows = new(), _summary = new(), _booms = new();
        private Texture2D? _tex, _shotTex;
        private Texture2D? _pulseTex; // the pulse phases' glyph-rect capture (sized to the rect)
        private Color32[]? _previous, _current;
        private GameHost? _host;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            string? dir = GameSettings.Arg("selftest-decal-flicker");
            if (!BuildFlavor.IsDev || string.IsNullOrEmpty(dir)) return;
            var t = new GameObject("Decal flicker self-test").AddComponent<DecalFlickerSelfTest>();
            t._dir = Path.GetFullPath(Path.Combine(Paths.Data, dir));
            t._warp = GameSettings.Arg("flicker-warp") ?? "";
            var warpParts = t._warp.Split(':');
            if (warpParts.Length >= 2 && int.TryParse(warpParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int e)) t._warpEnt = e;
            t._warp = warpParts[0];
            if (GameSettings.Arg("flicker-at") is { } at && !ReadPoint(at, out t._at)) { Debug.Log("ffx selftest decal-flicker: FAIL (--flicker-at)"); return; }
            if (GameSettings.Arg("flicker-eye") is { } eye && !ReadPoint(eye, out t._eye)) { Debug.Log("ffx selftest decal-flicker: FAIL (--flicker-eye)"); return; }
            string mode = GameSettings.Arg("flicker-mode") ?? "";
            t._closeup = string.Equals(mode, "closeup", StringComparison.OrdinalIgnoreCase);
            t._boom = string.Equals(mode, "boom", StringComparison.OrdinalIgnoreCase);
            t._owner = string.Equals(mode, "owner", StringComparison.OrdinalIgnoreCase);
            if ((t._owner || string.Equals(mode, "third", StringComparison.OrdinalIgnoreCase)) && GameSettings.Arg("flicker-eye") == null)
                t._eye = new Vector3(-566.6f, -292.4f, 496.8f); // the owner's drawn camera, scene space (third poses its boom here too)
            if (GameSettings.Arg("flicker-rot") is { } rr && !ReadPoint(rr, out t._ownerRot)) { Debug.Log("ffx selftest decal-flicker: FAIL (--flicker-rot)"); return; }
            if (float.TryParse(GameSettings.Arg("flicker-fovy"), NumberStyles.Float, CultureInfo.InvariantCulture, out float fov) && fov > 5f && fov < 150f) t._fov = fov;
            if (float.TryParse(GameSettings.Arg("flicker-pan"), NumberStyles.Float, CultureInfo.InvariantCulture, out float pan) && pan >= .5f) t._panDeg = pan;
            if (float.TryParse(GameSettings.Arg("flicker-dolly"), NumberStyles.Float, CultureInfo.InvariantCulture, out float dolly) && dolly >= .5f) t._dolly = dolly;
            if (GameSettings.Arg("flicker-dists") is { } ds)
            {
                var list = ds.Split(',').Select(s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float d) && d >= 1f ? d : 0f).Where(d => d > 0f).ToArray();
                if (list.Length > 0) t._dists = list;
            }
            if (float.TryParse(GameSettings.Arg("flicker-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out float s) && s >= 1f) t._seconds = s;
            if (float.TryParse(GameSettings.Arg("flicker-zoom"), NumberStyles.Float, CultureInfo.InvariantCulture, out float z) && z >= .45f) t._zoom = z;
            if (float.TryParse(GameSettings.Arg("flicker-speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out float spd) && spd >= .25f && spd <= 8f) t._speed = spd;
            t._tex = new Texture2D(CropSize, CropSize, TextureFormat.RGBA32, false);
            t._current = new Color32[CropSize * CropSize];
            t._previous = new Color32[CropSize * CropSize];
        }

        private static bool ReadPoint(string arg, out Vector3 v)
        {
            v = default;
            var p = arg.Split(',');
            if (p.Length != 3) return false;
            var f = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])) return false;
            v = new Vector3(f[0], f[1], f[2]);
            return true;
        }

        private bool Late() => Time.realtimeSinceStartupAsDouble > _deadline;
        private static void Log(string s) => Debug.Log("ffx selftest decal-flicker: " + s);

        private void Start() { _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300); StartCoroutine(Run()); }

        private void OnDestroy()
        {
            // review 2026-12-17: the player can be stopped or torn down with a probe half done; the two hooks are
            // process-wide state and are not this object's to keep
            EffectDrawView.TestHide = false;
            if (CameraModes.Instance is { } modes) modes.PinOrbitForTest = false;
        }

        private static bool Settled(GameHost host)
        {
            var s = host.View.Current;
            var w = StateView3D.Instance;
            return s != null && !s.World.MapChange && w != null && w.MapLevel == s.World.Level && w.ModelsPending == 0
                && s.World.Level.StartsWith("/map/", StringComparison.Ordinal);
        }

        private IEnumerator Run()
        {
            while (!Late() && (GameHost.Instance is not { Started: true } h0 || h0.View.Current == null)) yield return null;
            var host = GameHost.Instance!;
            _host = host;
            while (!Late() && !(host.View.Current?.World.PlayerControl ?? false)) yield return null;
            if (Late()) { Fail("the first room never gave the control"); yield break; }
            if (_warp.Length > 0)
            {
                int? map = null;
                yield return Room(_warp, Late, m => map = m, why => Fail($"warp lookup: {why}"));
                if (map is not int target) yield break;
                while (!Late())
                {
                    if (host.View.Current is { } cs && cs.World.PlayerControl)
                    {
                        string? refusal = host.Game!.MapJumpRefusal(target, _warpEnt);
                        if (string.IsNullOrEmpty(refusal)) break; // the jump is allowed
                        bool transient = refusal == FFXU.Interop.FfxGame.MapJumpChecking
                            || refusal.IndexOf("paused", StringComparison.OrdinalIgnoreCase) >= 0
                            || refusal.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (!transient) { Fail($"warp refused: {refusal}"); yield break; }
                    }
                    yield return null;
                }
                string? err = null;
                yield return FFXU.Runtime.Looks.Fire.FireCensusSelfTest.WarpToMap(host, target, _warpEnt, Late, e => err = e);
                if (err != null) { Fail($"warp: {err}"); yield break; }
                while (!Late() && !(Settled(host) && (host.View.Current?.World.PlayerControl ?? false))) yield return null;
                if (Late()) { Fail("the warped room never settled"); yield break; }
                Log($"warped to {host.View.Current?.World.Level}");
            }
            // the clip runs at --flicker-speed (x1 unless given); what the player ran at goes back afterwards, be it
            // x1 or not (review 2026-12-17: the restore used to write a hard-coded x1)
            double speedBefore = _host.Game?.Speed ?? 1.0;
            bool speedSet = false;
            if (Math.Abs(_speed - speedBefore) > 1e-3 && _host.Game is { } gspd)
            { speedSet = true; gspd.SetSpeed(_speed); Log($"game speed x{_speed:0.##} for the clip (the player ran x{speedBefore:0.##})"); }
            Directory.CreateDirectory(_dir);
            Directory.CreateDirectory(Path.Combine(_dir, "crops"));
            _rows.AppendLine("clip,frame,update,mode,near,far,drawn,vpx,vpy,view_dist,flicker_px");
            if (_boom) yield return BoomClip();
            else if (_closeup) yield return CloseUpClips();
            else if (_owner) yield return OwnerMode();
            else yield return ThirdClip();
            if (speedSet) _host.Game?.SetSpeed(speedBefore);
            // review 2026-12-17: a clip can FAIL before it asks for its first frame (no camera, no glyph found, a warp
            // refused inside a mode). The count rule then sees nothing missing and this coroutine used to go on to
            // print PASS (0 clips) and ask for a second quit, code 0. A FAIL is final.
            if (_done) yield break;
            _tex = null;
            // the verdict gate: a clip short of its asked-for frames is a FAIL (deadline-eaten or mode-wait cut)
            var counted = new Dictionary<string, int>();
            foreach (var kv in _acc) counted[kv.Key] = kv.Value.Frames;
            string? verdict = ShortClipVerdict(_expected, counted, _boom ? _boomRows : int.MaxValue, _expectedBoom)
                ?? PinnedPoseVerdict(_posedFrames, _offPose)
                ?? (_boom ? null : NoClipVerdict(_acc.Count)); // the boom clips are rows in booms.tsv, not clips in _acc
            if (verdict != null) { Fail(verdict); yield break; }
            FinishRows();
            File.WriteAllText(Path.Combine(_dir, "counts.tsv"), _rows.ToString());
            File.WriteAllText(Path.Combine(_dir, "summary.tsv"), _summary.ToString());
            if (_boom) File.WriteAllText(Path.Combine(_dir, "booms.tsv"), _booms.ToString());
            Log($"PASS ({_acc.Count} clips); counts in {_dir}");
            yield return QuitSoon(true);
        }

        /// <summary>The third-person clips (round 6: the owner's real conditions — Third camera, ×2 game
        /// speed, the graphics API chosen by the runner): FFXU's own Third camera orbits the leader, panning
        /// (yaw sweep) and dollying (zoom sweep) past the glyph wall. The glyph point comes from the owner
        /// snapshot's pose (the diamond's viewport centre at its measured 31-unit distance), and the boom is
        /// aimed at it (orbit yaw puts the camera on the far side of the pivot). The glyph-masked count uses
        /// a world-space disc at that point — there is no bright glow phase to mask from in Third (the
        /// one-shot settle fade is long over by the time the boom draws), and the disc follows the glyph
        /// under camera motion.</summary>
        private IEnumerator ThirdClip()
        {
            var modes = CameraModes.Instance;
            if (modes == null) { Fail("no camera modes"); yield break; }
            modes.PinOrbitForTest = true;
            try { yield return ThirdClipPinned(modes); }
            finally
            {
                // review 2026-12-17: every way out — a FAIL, the end of the clips, an exception thrown inside — leaves
                // the hooks off and gives the room back the game's view. Before, the FAILs after the pin and any
                // exception left the pin set, and an exception between the two TestHide lines left it set for good.
                modes.PinOrbitForTest = false;
                EffectDrawView.TestHide = false;
                _pinnedPose = false;
                _discMask = false;
                modes.Ask(CameraMode.Game); // give the room back the game's view
            }
        }

        private IEnumerator ThirdClipPinned(CameraModes modes)
        {
            modes.Ask(CameraMode.Third);
            double until = Time.realtimeSinceStartupAsDouble + 30;
            while (!Late() && modes.Drawn != CameraMode.Third && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (modes.Drawn != CameraMode.Third) { Fail("Third never drew"); yield break; }
            modes.Zoom = _zoom;
            _zoom = modes.Zoom; // what the camera keeps of it (it clamps): the clips' poses are scaled from this
            var cam = Camera.main;
            if (cam == null) { Fail("no camera for the third clip"); yield break; }
            Directory.CreateDirectory(Path.Combine(_dir, "stills"));

            // the glyph's world point, measured round 5 in both trees from the owner snapshot's pose
            // (bbox 632–823 × 700–811 at 31 units along the owner camera's ray; the same in both trees)
            _glyphWorld = new Vector3(-596.09f, -301.25f, 493.08f);
            Log($"third glyph point {_glyphWorld:F1} (measured from the owner snapshot's pose, round 5)");

            // pose the boom on the owner's own geometry: the pivot in front of the report's eye along its view
            // direction, the orbit at the report's yaw and pitch, so the drawn camera lands on the reported eye
            // (glyph ~31 units away, as the owner had it) while the near rule stays the Third camera's own. The
            // follow step drifts the pivot back to the leader every LateUpdate, so every loop below re-poses it.
            var ownerDir = Quaternion.Euler(_ownerRot) * Vector3.forward;
            float pitch0 = _ownerRot.x, yaw0 = _ownerRot.y, boomGuess = 9.5f;
            // the pin is on (ThirdClip): the boom exactly where posed — no follow drift, no scenery clamps
            for (int k = 0; k < 3 && !Late(); k++)
            {
                modes.PlaceOrbitForTest(_eye + ownerDir * boomGuess, yaw0, pitch0);
                for (int i = 0; i < 15 && !Late(); i++) yield return null; // the orbit settles onto the posed boom
                cam = Camera.main;
                if (cam == null) { Fail("no camera for the third clip"); yield break; }
                float err = Vector3.Dot(cam.transform.position - _eye, ownerDir);
                Log($"third boom pose {k}: camera {cam.transform.position:F1}, {err:F2} units off the owner's eye along the view dir");
                if (Mathf.Abs(err) < 0.25f) break;
                boomGuess -= err;
            }
            var pivotVec = _eye + ownerDir * boomGuess;
            modes.PlaceOrbitForTest(pivotVec, yaw0, pitch0);
            for (int i = 0; i < 15 && !Late(); i++) yield return null;
            cam = Camera.main;
            if (cam == null) { Fail("no camera for the third clip"); yield break; }
            // review 2026-12-17: the pose loop measures only the offset along the view dir. This is the whole distance,
            // and a gate: every still frame below counts as "the owner's view" because this camera is the owner's eye.
            float eyeOff = Vector3.Distance(cam.transform.position, _eye);
            if (!(eyeOff <= PoseTolerance))
            { Fail($"the pinned Third camera sits {eyeOff:F2} units off the owner's eye (pose lines above)"); yield break; }
            _boomLength = Vector3.Distance(cam.transform.position, pivotVec); // the orbit's radius at the run's zoom

            // verify the glyph region is actually in the Third view. The glow has long faded by now (the
            // one-shot settle fade is over ~1 s after the warp, the boom needs longer), so the glyph's own
            // pixels are too dim for the teal test — verify geometrically instead and log the crop's
            // brightness so a mis-aim (empty rock/corridor crop) is still visible in the log.
            yield return new WaitForEndOfFrame(); // read the frame just rendered, as every other grab does (review)
            var (vx, vw, vh) = GrabFrame();
            if (vx == null) { Fail("third verify grab failed"); yield break; }
            _screenW = vw; _screenH = vh;
            var vv = cam.WorldToViewportPoint(_glyphWorld);
            if (!(vv.x >= .05f && vv.x <= .95f && vv.y >= .05f && vv.y <= .95f && vv.z > 0)) // a NaN fails too
            { Fail($"the glyph point projects outside the aimed Third view (viewport {vv.x:F2},{vv.y:F2}, dist {vv.z:F0}; stills/third-verify.jpg)"); yield break; }
            int vcx = Mathf.Clamp(Mathf.RoundToInt(vv.x * vw), CropHalf, vw - 1 - CropHalf);
            int vcy = Mathf.Clamp(Mathf.RoundToInt((SystemInfo.graphicsUVStartsAtTop ? 1f - vv.y : vv.y) * vh), CropHalf, vh - 1 - CropHalf);
            int maxG = 0; long sumG = 0, n = 0;
            for (int y = vcy - CropHalf; y <= vcy + CropHalf; y++)
                for (int x = vcx - CropHalf; x <= vcx + CropHalf; x++)
                { byte g = vx[y * vw + x].g; if (g > maxG) maxG = g; sumG += g; n++; }
            SaveFrame(vx, vw, vh, Path.Combine(_dir, "stills", "third-verify.jpg"), 90);
            Log($"third aimed: glyph viewport ({vv.x:F2},{vv.y:F2}) dist {vv.z:F0}, crop max g {maxG}, mean g {sumG / n:0.0} (glow faded: dim is expected), near {cam.nearClipPlane:0.###}, boom yaw {yaw0:F1}");

            // B503 lead note: before trusting a zero here, check what this run can see. The same pose,
            // the effect draws held back for one frame: the mean |diff| inside the glyph's disc is the
            // decal's contrast against the wall — below the 8/255 flicker threshold a depth fight
            // between the decal and the wall is invisible to this run, and the zero is "cannot see".
            // Review 2026-12-17: both frames are read after their own frame rendered (WaitForEndOfFrame, as every other
            // grab here). The "hidden" one used to be read in the next frame's coroutine phase, before that frame's
            // LateUpdate and render: what the back buffer holds there is the graphics API's to say (a flip model hands
            // back the buffer of two frames ago), so "pixel-identical" did not prove the glyph is not an effect draw.
            yield return new WaitForEndOfFrame();
            var (onPx, ow, oh) = GrabFrame();
            int atOneParts = EffectsRuntime.Instance?.Draw?.AtOnePartCountForTest ?? 0;
            Color32[]? offPx = null;
            EffectDrawView.TestHide = true;
            try
            {
                yield return new WaitForEndOfFrame(); // this frame rendered with every effect draw held back, camera un-moved
                modes.PlaceOrbitForTest(pivotVec, yaw0, pitch0);
                (offPx, _, _) = GrabFrame();
            }
            finally { EffectDrawView.TestHide = false; }
            yield return new WaitForEndOfFrame(); // normal drawing resumes before the clips start
            if (onPx != null && offPx != null && onPx.Length == offPx.Length && ow == vw && oh == vh)
            {
                var tr = cam.transform;
                float VpY(float y) => (SystemInfo.graphicsUVStartsAtTop ? 1f - y : y) * oh;
                float dcx = vv.x * ow, dcy = VpY(vv.y);
                float da = Mathf.Abs(vv.x - cam.WorldToViewportPoint(_glyphWorld + tr.right * DiscRadius).x) * ow;
                float db = Mathf.Abs(VpY(vv.y) - VpY(cam.WorldToViewportPoint(_glyphWorld + tr.up * DiscRadius).y));
                double psum = 0; int pn = 0, pmoves = 0, anymoves = 0;
                for (int i = 0; i < onPx.Length; i++)
                {
                    var a = onPx[i]; var b = offPx[i];
                    int d = Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
                    if (d > 4) anymoves++;
                    int x = i % ow, y = i / ow;
                    if (!InDisc(x + .5f - dcx, y + .5f - dcy, da, db)) continue;
                    psum += d; pn++; if (d > 4) pmoves++;
                }
                // the whole-frame count is the probe's own control (review 2026-12-17): when the hide changed no pixel
                // anywhere it is not shown to have reached the two frames compared, and the disc figure proves nothing.
                if (pn > 0)
                {
                    string control = anymoves == 0
                        ? " - inconclusive: the hide changed no pixel anywhere, so it is not shown to have reached these frames"
                        : " - the hide changed pixels elsewhere in the frame, so it did reach them";
                    string atOne = atOneParts > 0
                        ? FormattableString.Invariant(
                            $" - {atOneParts} always-at-x1 parts draw outside the effect loop and are not held back")
                        : "";
                    // the numbers line goes through Invariant on its own: a concatenated expression is a string,
                    // not a FormattableString
                    Log(FormattableString.Invariant(
                        $"contrast decal-on vs decal-hidden: disc mean {psum / pn:F2}/255, {pmoves} px over 4 in disc, whole frame {anymoves} px over 4 (flicker threshold 8/255)")
                        + control + atOne);
                }
            }

            var rows = new StringBuilder();
            rows.AppendLine("clip,frame,update,near,far,crop_px,glyph_px,over_px,pose_err"); // pose_err: units off the posed orbit
            _discMask = true;
            _pinnedPose = true; // from here every capture checks the drawn camera against the posed orbit
            // still-camera control (B503 lead): the owner-posed boom held for 240 frames — the
            // disc-masked count here is not camera motion, it is the glyph's own animation or a
            // depth fight flipping under a fixed view.
            _expected["thirdstill"] = 240;
            _hasPrev = false;
            for (int i = 0; i < 240 && !Late(); i++)
            {
                PosePinned(modes, pivotVec, yaw0, pitch0, _zoom);
                yield return new WaitForEndOfFrame();
                CaptureOwner("thirdstill", i, cam, rows);
            }
            const float span = 25f;
            _expected["thirdpan"] = 2 * Mathf.CeilToInt(_seconds * 60f);
            for (int pass = 0; pass < 2 && !Late(); pass++)
            {
                int frames = Mathf.CeilToInt(_seconds * 60f);
                float from = pass == 0 ? yaw0 - span : yaw0 + span, to = pass == 0 ? yaw0 + span : yaw0 - span;
                _hasPrev = false;
                for (int i = 0; i < frames && !Late(); i++)
                {
                    PosePinned(modes, pivotVec, Mathf.Lerp(from, to, i / (float)(frames - 1)), pitch0, _zoom);
                    yield return new WaitForEndOfFrame();
                    CaptureOwner("thirdpan", i, cam, rows);
                }
            }
            _expected["thirddolly"] = 2 * Mathf.CeilToInt(_seconds * 60f);
            float z1 = _zoom * .8f, z2 = _zoom * 1.2f;
            for (int pass = 0; pass < 2 && !Late(); pass++)
            {
                int frames = Mathf.CeilToInt(_seconds * 60f);
                float from = pass == 0 ? z1 : z2, to = pass == 0 ? z2 : z1;
                _hasPrev = false;
                for (int i = 0; i < frames && !Late(); i++)
                {
                    float zoom = Mathf.Lerp(from, to, i / (float)(frames - 1));
                    modes.Zoom = zoom;
                    PosePinned(modes, pivotVec, yaw0, pitch0, modes.Zoom); // the kept zoom: the camera clamps it
                    yield return new WaitForEndOfFrame();
                    CaptureOwner("thirddolly", i, cam, rows);
                }
            }
            _discMask = false;
            File.WriteAllText(Path.Combine(_dir, "third.tsv"), rows.ToString());
        }

        /// <summary>The closeup clips: exact distances to the decal, drawn through the game camera (the game-near rule).</summary>
        private IEnumerator CloseUpClips()
        {
            var world = StateView3D.Instance;
            if (world == null) { Fail("no 3D view"); yield break; }
            Vector3 dir0 = (_eye - _at);
            if (dir0.sqrMagnitude < 1e-4f) dir0 = new Vector3(.4f, .1f, .9f);
            dir0.Normalize();
            world.CloseUpFov = 30f;
            // hoist the game camera once, like the boom sweep does: the clip must measure with the camera it
            // started with even if the room's entry event changes Camera.main mid-clip (a disabled camera
            // still reports, and the screen still shows the mode's view)
            var cam = Camera.main;
            if (cam == null) { Fail("no game camera for the closeups"); yield break; }
            foreach (float d in _dists)
            {
                const float span = 20f;
                _expected[$"closeup{d:0}"] = 2 * Mathf.CeilToInt(_seconds * 60f);
                for (int pass = 0; pass < 2 && !Late(); pass++)
                {
                    int frames = Mathf.CeilToInt(_seconds * 60f);
                    float from = pass == 0 ? -span : span, to = pass == 0 ? span : -span;
                    for (int i = 0; i < frames && !Late(); i++)
                    {
                        float angle = Mathf.Lerp(from, to, i / (float)(frames - 1));
                        var dir = Quaternion.AngleAxis(angle, Vector3.up) * dir0;
                        world.CloseUp = (_at + dir * d, _at);
                        yield return new WaitForEndOfFrame();
                        Capture($"closeup{d:0}", i, $"closeup{d:0}", cam);
                    }
                }
            }
            world.CloseUp = null;
        }

        /// <summary>The owner clip (report 2026-12-17 00:57 omeg00): pose the game camera at the report's exact
        /// drawn pose, identify the glowing cyan glyph by solo-capturing every renderer candidate around its
        /// screen region (stills + identify.tsv), then pan and dolly around that pose counting flicker only
        /// inside the glyph's own pixels — and its overhang pixels (glyph pixels whose ray misses the scenery
        /// colliders or hits them well behind the glyph: the corner that draws past the wall's edge).</summary>
        private IEnumerator OwnerMode()
        {
            var world = StateView3D.Instance;
            if (world == null) { Fail("no 3D view"); yield break; }
            var cam0 = Camera.main;
            if (cam0 == null) { Fail("no game camera for the owner clip"); yield break; }
            Directory.CreateDirectory(Path.Combine(_dir, "stills"));
            _screenW = Screen.width; _screenH = Screen.height;
            var rot = Quaternion.Euler(_ownerRot);
            world.CloseUpFov = _fov;
            world.CloseUp = (_eye, _eye + rot * Vector3.forward * 10f);
            for (int i = 0; i < 20 && !Late(); i++) yield return new WaitForEndOfFrame();
            var cam = Camera.main;
            if (cam == null) { Fail("owner camera vanished"); yield break; }
            Log($"owner pose eye {_eye} rot {_ownerRot} fovy {_fov:0.#} screen {_screenW}x{_screenH}");

            // settle scan: the glyph's glow pulses — a single grab can land on a dim phase — so scan
            // 60 frames and keep the largest glyph cluster as the identification frame and mask
            Color32[]? px = null; int w = 0, h = 0;
            var scanBest = (MinX: 0, MinY: 0, MaxX: 0, MaxY: 0, Cells: 0);
            int scanMin = int.MaxValue, scanMax = 0;
            for (int i = 0; i < 60 && !Late(); i++)
            {
                yield return new WaitForEndOfFrame();
                var (fx, fw, fh) = GrabFrame();
                if (fx == null) continue;
                var reg = GlyphRegion(fx, fw, fh);
                if (reg.Cells < scanMin) scanMin = reg.Cells;
                if (reg.Cells > scanMax) scanMax = reg.Cells;
                if (reg.Cells > scanBest.Cells) { scanBest = reg; px = fx; w = fw; h = fh; }
            }
            if (px == null) { Fail("no full frame for the glyph identification"); yield break; }
            var (minX, minY, maxX, maxY, cells) = scanBest;
            _glyphMask = new bool[w * h];
            for (int i = 0; i < w * h; i++) _glyphMask[i] = IsGlyph(px[i]);
            int fullCyan = 0;
            if (cells > 0)
                for (int y = minY; y <= maxY; y++) for (int x = minX; x <= maxX; x++)
                    if (IsGlyph(px[y * w + x])) fullCyan++;
            Log($"settle scan: {scanMin}..{scanMax} cluster cells over 60 frames; identification frame = the largest ({cells} cells)");
            Log(cells == 0 ? "no cyan glyph found in the owner pose"
                : $"cyan glyph: {cells} cluster cells, {fullCyan} px, bbox {minX}-{maxX} x {minY}-{maxY}");
            SaveFrame(px, w, h, Path.Combine(_dir, "stills", "identify-full.jpg"), 90);

            // B503 lead note: the identification frame is the one state where the glyph visibly differs
            // from the wall — measure there what the run can see: the same pose with the effect draws
            // held back for one frame (the wall alone; the room and camera are static), mean |diff|
            // inside the glyph mask. Below the 8/255 flicker threshold zeros here are "cannot see".
            Color32[]? hpx; int hw, hh;
            EffectDrawView.TestHide = true;
            try
            {
                yield return new WaitForEndOfFrame();
                (hpx, hw, hh) = GrabFrame();
            }
            finally { EffectDrawView.TestHide = false; } // review 2026-12-17: a failed grab or an exception never leaves it on
            yield return new WaitForEndOfFrame();
            if (hpx != null && hw == w && hh == h && hpx.Length == px.Length)
            {
                double csum = 0; int cn = 0, anymoves = 0;
                for (int i = 0; i < px.Length; i++)
                {
                    var a = px[i]; var b = hpx[i];
                    int d = Mathf.Max(Mathf.Abs(a.r - b.r), Mathf.Max(Mathf.Abs(a.g - b.g), Mathf.Abs(a.b - b.b)));
                    if (d > 4) anymoves++;
                    if (!_glyphMask[i]) continue;
                    csum += d; cn++;
                }
                SaveFrame(hpx, hw, hh, Path.Combine(_dir, "stills", "identify-hidden.jpg"), 90);
                if (cn > 0)
                    Log(FormattableString.Invariant(
                        $"contrast glow-active: decal-on vs decal-hidden mean {csum / cn:F1}/255 inside the glyph mask ({cn} px), whole frame {anymoves} px over 4 (flicker threshold 8/255)"));
            }

            if (cells < 25)
            {
                Fail(cells == 0 ? "the owner pose shows no cyan glyph"
                    : $"the cyan cluster is too small to be the glyph (scan saw {scanMin}..{scanMax} cells over 60 frames — was every frame a dim pulse phase?)");
                yield break;
            }

            // candidates: every enabled renderer whose projected bounds overlap the glyph bbox (expanded 40 px)
            const int pad = 40;
            var cands = new List<Renderer>();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || r.GetComponentInParent<Canvas>() != null) continue;
                var rect = ScreenRect(cam, r.bounds, w, h);
                if (rect.xMax < minX - pad || rect.xMin > maxX + pad || rect.yMax < minY - pad || rect.yMin > maxY + pad) continue;
                cands.Add(r);
            }
            Log($"candidates near the glyph: {cands.Count}");
            var all = FindObjectsByType<Renderer>(FindObjectsSortMode.None).Where(r => r.enabled).ToArray();
            var inst = world.MapInstance;
            var ident = new StringBuilder();
            ident.AppendLine("index,type,path,layer,material,shader,queue,part_order,part_dobj,cx,cy,cz,sx,sy,sz,cam_dist,cyan_px");
            Renderer? best = null; int bestCyan = 0;
            for (int ci = 0; ci < cands.Count && !Late(); ci++)
            {
                var r = cands[ci];
                var prev = new List<(Renderer R, bool E)>();
                foreach (var o in all) { prev.Add((o, o.enabled)); o.enabled = o == r; }
                Color32[]? spx; int sw, sh;
                try
                {
                    yield return new WaitForEndOfFrame();
                    (spx, sw, sh) = GrabFrame();
                }
                finally { foreach (var (o, e) in prev) o.enabled = e; } // every renderer back, whatever happens to the grab
                yield return new WaitForEndOfFrame();
                if (spx == null) continue;
                int cy = CountGlyph(spx, sw, sh);
                var part = inst?.Parts.FirstOrDefault(p => p.Renderer == r);
                var mat = r.sharedMaterial;
                ident.Append(FormattableString.Invariant(
                    $"{ci},{r.GetType().Name},{NodePath(r.transform)},{LayerMask.LayerToName(r.gameObject.layer)},{mat?.name ?? "-"},"));
                ident.Append(FormattableString.Invariant(
                    $"{mat?.shader?.name ?? "-"},{(mat != null ? mat.renderQueue : -1)},"));
                ident.Append(FormattableString.Invariant(
                    $"{(part is { } pp ? pp.Meta.RenderOrder?.ToString() ?? "-1" : "-")},{(part is { } pq ? pq.Meta.DobjKind?.ToString() ?? "-1" : "-")},"));
                ident.Append(FormattableString.Invariant(
                    $"{r.bounds.center.x:F2},{r.bounds.center.y:F2},{r.bounds.center.z:F2},{r.bounds.size.x:F2},{r.bounds.size.y:F2},{r.bounds.size.z:F2},"));
                ident.AppendLine(FormattableString.Invariant(
                    $"{Vector3.Distance(cam.transform.position, r.bounds.center):F2},{cy}"));
                if (cy > 0) File.WriteAllBytes(Path.Combine(_dir, "stills", $"cand{ci:00}.jpg"), TexFrom(spx, sw, sh).EncodeToJPG(90));
                if (cy > bestCyan) { bestCyan = cy; best = r; }
            }
            File.WriteAllText(Path.Combine(_dir, "identify.tsv"), ident.ToString());
            if (best != null && bestCyan * 2 >= fullCyan)
            {
                _glyphRenderer = best;
                _glyphWorld = best.bounds.center;
                Log($"glyph renderer: {NodePath(best.transform)} ({best.GetType().Name}) cyan {bestCyan}/{fullCyan}");
            }
            else
            {
                // no single renderer reproduces the cyan: an effect drawn outside renderers, or a spread —
                // fall back to the cyan centre unprojected onto the first scenery hit (the wall behind it)
                var centre = new Vector2((minX + maxX) * .5f, (minY + maxY) * .5f);
                var ray = cam.ScreenPointToRay(centre);
                float d = Physics.Raycast(ray, out var hit, 500f, Cameras.RoomColliders.Mask, QueryTriggerInteraction.Ignore)
                    ? Mathf.Max(1f, hit.distance * .98f) : 30f;
                _glyphWorld = ray.GetPoint(d);
                Log(best == null
                    ? $"no renderer reproduces the cyan (drawn outside renderers?); glyph point at ~{d:F1} units"
                    : $"no single renderer covers the cyan (best {NodePath(best.transform)} {bestCyan}/{fullCyan}); glyph point at ~{d:F1} units");
            }

            // overhang: per glyph pixel, the ray through it must hit scenery at the glyph's own distance;
            // a miss or a hit well behind means the glyph draws past the wall's edge (the corner overhang)
            float glyphDist = Vector3.Distance(cam.transform.position, _glyphWorld);
            _overhang = new bool[w * h];
            int over = 0, hits = 0;
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            {
                if (x < minX || x > maxX || y < minY || y > maxY || !IsGlyph(px[y * w + x])) continue;
                var ray = cam.ScreenPointToRay(new Vector3(x + .5f, y + .5f, 0));
                if (Physics.Raycast(ray, out var hit, 500f, Cameras.RoomColliders.Mask, QueryTriggerInteraction.Ignore))
                {
                    hits++;
                    if (hit.distance > glyphDist + 1f) { _overhang[y * w + x] = true; over++; }
                }
                else { _overhang[y * w + x] = true; over++; }
            }
            Log($"glyph at {glyphDist:F1} units: {fullCyan} px, overhang {over} px ({hits} ray hits on the scenery)");
            File.WriteAllText(Path.Combine(_dir, "glyph.txt"),
                $"renderer:{(_glyphRenderer != null ? NodePath(_glyphRenderer.transform) : "(none — drawn outside renderers)")}\n" +
                $"type:{_glyphRenderer?.GetType().Name ?? "-"}\n" +
                $"material:{_glyphRenderer?.sharedMaterial?.name ?? "-"}\n" +
                $"shader:{_glyphRenderer?.sharedMaterial?.shader?.name ?? "-"}\n" +
                $"queue:{_glyphRenderer?.sharedMaterial?.renderQueue.ToString() ?? "-"}\n" +
                $"world:{_glyphWorld.x:F2},{_glyphWorld.y:F2},{_glyphWorld.z:F2}\n" +
                $"cam_dist:{glyphDist:F2}\n" +
                $"glyph_px:{fullCyan}\noverhang_px:{over}\nray_hits:{hits}\n");
            SaveMask(Path.Combine(_dir, "stills", "glyph-mask.png"), w, h, (x, y) => IsGlyph(px[y * w + x]));
            SaveMask(Path.Combine(_dir, "stills", "overhang-mask.png"), w, h, (x, y) => _overhang![y * w + x]);

            // the glyph's glow pulse: period and fade smoothness at the owner pose, Remastered vs
            // Classic at ×1 and ×2 (owner rule: animation must be smooth, never 30 Hz steps)
            var pulseRows = new List<string> { "config,frame,speed,teal_px,rect_mean_g,rect_max_g,flicker_px" };
            var game = _host?.Game;
            if (game == null) { Fail("no FfxGame for the pulse measurement"); yield break; }
            var fallback = (MinX: minX, MinY: minY, MaxX: maxX, MaxY: maxY, Cells: cells);
            var pulses = new StringBuilder();
            bool lookBefore = LiveLook.Classic;
            try
            {
                foreach (var (name, classic, speed) in new[] { ("rem1", false, 1.0), ("rem2", false, 2.0), ("cla1", true, 1.0), ("cla2", true, 2.0) })
                {
                    if (LiveLook.Classic != classic && !LiveLook.Set(classic, "decal-flicker pulse"))
                    { Fail($"cannot switch the look to {(classic ? "Classic" : "Remastered")} for the pulse measurement"); yield break; }
                    if (Math.Abs(game.Speed - speed) > 1e-4) game.SetSpeed(speed);
                    for (int i = 0; i < 45 && !Late(); i++) yield return new WaitForEndOfFrame();
                    yield return PulsePhase(name, speed, fallback, pulseRows, pulses);
                }
            }
            finally
            {
                // review 2026-12-17: the look and the speed go back on every way out — and to the look the run had, which
                // need not be Remastered (the old line always left it Remastered)
                if (LiveLook.Classic != lookBefore) LiveLook.Set(lookBefore, "decal-flicker pulse restore");
                if (Math.Abs(game.Speed - _speed) > 1e-4) game.SetSpeed(_speed); // back to the clip's speed (the owner played ×2)
            }
            File.WriteAllText(Path.Combine(_dir, "pulse.tsv"), string.Join("\n", pulseRows) + "\n");
            Log(pulses.ToString().TrimEnd());

            // the pan and dolly clips, crop following the glyph — and first the still-camera control
            // (B503 lead): the owner pose held for 240 frames, so any glyph-mask pixel that moves over
            // the 8/255 threshold here is not camera motion: it is the glyph's own animation or a
            // depth fight flipping under a fixed view.
            var ownerRows = new StringBuilder();
            ownerRows.AppendLine("clip,frame,update,near,far,crop_px,glyph_px,over_px");
            _expected["still"] = 240;
            _hasPrev = false;
            for (int i = 0; i < 240 && !Late(); i++)
            {
                yield return new WaitForEndOfFrame();
                CaptureOwner("still", i, cam, ownerRows);
            }
            _expected["pan"] = 2 * Mathf.CeilToInt(_seconds * 60f);
            _expected["dolly"] = 2 * Mathf.CeilToInt(_seconds * 60f);
            foreach (var (tag, isPan) in new[] { ("pan", true), ("dolly", false) })
            {
                for (int pass = 0; pass < 2 && !Late(); pass++)
                {
                    int frames = Mathf.CeilToInt(_seconds * 60f);
                    float from = pass == 0 ? -1f : 1f, to = pass == 0 ? 1f : -1f;
                    for (int i = 0; i < frames && !Late(); i++)
                    {
                        float t = Mathf.Lerp(from, to, i / (float)(frames - 1));
                        var rr = Quaternion.Euler(_ownerRot.x, _ownerRot.y + (isPan ? t * _panDeg : 0f), _ownerRot.z);
                        var eye = _eye + rr * Vector3.forward * (isPan ? 0f : t * _dolly);
                        world.CloseUp = (eye, eye + rr * Vector3.forward * 10f);
                        yield return new WaitForEndOfFrame();
                        CaptureOwner(tag, i, cam, ownerRows);
                    }
                }
            }
            world.CloseUp = null;
            File.WriteAllText(Path.Combine(_dir, "owner.tsv"), ownerRows.ToString());
            var (endPx, ew, eh) = GrabFrame();
            if (endPx != null) SaveFrame(endPx, ew, eh, Path.Combine(_dir, "stills", "owner-full-end.jpg"), 90);
        }

        // One pulse window: grab the glyph rect every frame for ~4 s and record teal px, rect mean/max
        // g and frame-to-frame flicker — the pulse's period and fade smoothness come from pulse.tsv.
        private IEnumerator PulsePhase(string name, double speed, (int MinX, int MinY, int MaxX, int MaxY, int Cells) fallback,
            List<string> rows, StringBuilder summary)
        {
            var (px, w, h) = GrabFrame();
            if (px == null) { summary.AppendLine($"{name}: no full frame"); yield break; }
            var reg = GlyphRegion(px, w, h);
            if (reg.Cells < 25) reg = fallback; // never brightened in this look — use the bright identification frame's bbox
            int rx = Math.Max(0, reg.MinX - 8), ry = Math.Max(0, reg.MinY - 8);
            int rw = Math.Min(w - rx, reg.MaxX - reg.MinX + 17), rh = Math.Min(h - ry, reg.MaxY - reg.MinY + 17);
            if (_pulseTex == null || _pulseTex.width != rw || _pulseTex.height != rh)
            {
                if (_pulseTex != null) UnityEngine.Object.Destroy(_pulseTex);
                _pulseTex = new Texture2D(rw, rh, TextureFormat.RGBA32, false);
            }
            var prev = new Color32[rw * rh];
            int frames = Mathf.CeilToInt(_seconds * 80f); // ~4 s at 60 fps: catch at least one full pulse
            int tealMin = int.MaxValue, tealMax = 0, maxGMin = 255, maxGMax = 0;
            int steps4 = 0, steps8 = 0, flickSum = 0, lastMaxG = -1, maxGStep = 0;
            var pulseDir = Path.Combine(_dir, "stills", "pulses");
            Directory.CreateDirectory(pulseDir);
            for (int i = 0; i < frames && !Late(); i++)
            {
                yield return new WaitForEndOfFrame();
                var cur = ReadPixelsRect(rx, ry, rw, rh);
                int teal = 0, gSum = 0, maxG = 0, flick = 0;
                for (int p = 0; p < cur.Length; p++)
                {
                    var c = cur[p];
                    if (IsGlyph(c)) teal++;
                    gSum += c.g;
                    if (c.g > maxG) maxG = c.g;
                    if (i > 0 && RectDiff(c, prev[p]) > DiffThreshold) flick++;
                }
                rows.Add(FormattableString.Invariant($"{name},{i},{speed:0.0},{teal},{gSum / cur.Length},{maxG},{flick}"));
                if (teal < tealMin) tealMin = teal;
                if (teal > tealMax) tealMax = teal;
                if (maxG < maxGMin) maxGMin = maxG;
                if (maxG > maxGMax) maxGMax = maxG;
                if (lastMaxG >= 0)
                {
                    int step = Math.Abs(maxG - lastMaxG);
                    if (step > maxGStep) maxGStep = step;
                    if (step >= 4) steps4++;
                    if (step >= 8) steps8++;
                }
                lastMaxG = maxG;
                flickSum += flick;
                if (i % 60 == 0)
                    File.WriteAllBytes(Path.Combine(pulseDir, $"{name}-{i:0000}.jpg"), TexFrom(cur, rw, rh).EncodeToJPG(90));
                prev = cur;
            }
            summary.AppendLine(FormattableString.Invariant(
                $"{name}: speed x{speed:0.0}, {frames} frames, rect {rw}x{rh}; teal {tealMin}-{tealMax} px; rect max g {maxGMin}-{maxGMax}, biggest frame step {maxGStep}/255, steps>=4 {steps4}, steps>=8 {steps8}, flicker px total {flickSum}"));
        }

        // rect read in the same coordinate space GrabFrame's array uses (ReadPixels bottom-left origin)
        private Color32[] ReadPixelsRect(int x, int y, int w, int h)
        {
            _pulseTex!.ReadPixels(new Rect(x, y, w, h), 0, 0);
            _pulseTex.Apply(false);
            return _pulseTex.GetPixels32();
        }

        private static int RectDiff(Color32 a, Color32 b)
            => Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));

        /// <summary>Third mode: pose the pinned orbit for the frame about to render, and remember where that puts the
        /// camera — the same orbit <c>CameraModes.Third</c> draws — so the capture can tell a frame drawn from anywhere
        /// else (a pin that let go, a sweep that never moved, another mode or camera).</summary>
        private void PosePinned(CameraModes modes, Vector3 pivot, float yaw, float pitch, float zoom)
        {
            float kept = Mathf.Clamp(pitch, -10, 70); // what PlaceOrbitForTest keeps of the pitch
            modes.PlaceOrbitForTest(pivot, yaw, kept);
            _expectedPose = CameraMath.Orbit(pivot, yaw, kept, _boomLength * zoom / _zoom);
        }

        private void CaptureOwner(string tag, int frame, Camera cam, StringBuilder rows)
        {
            if (cam == null || _tex == null || _current == null) return;
            float poseErr = -1f;
            if (_pinnedPose)
            {
                // the frame just rendered: Third the drawn mode, this the camera, and it on the posed orbit
                _posedFrames++;
                poseErr = Vector3.Distance(cam.transform.position, _expectedPose);
                if (CameraModes.Instance is not { Drawn: CameraMode.Third } || Camera.main != cam || !(poseErr <= PoseTolerance)) _offPose++;
            }
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            RenderTexture.active = rt;
            var v = cam.WorldToViewportPoint(_glyphWorld);
            float py = (SystemInfo.graphicsUVStartsAtTop ? 1f - v.y : v.y) * rt.height;
            int x0 = Mathf.Clamp(Mathf.RoundToInt(v.x * rt.width) - CropHalf, 0, rt.width - CropSize);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(py) - CropHalf, 0, rt.height - CropSize);
            _tex.ReadPixels(new Rect(x0, y0, CropSize, CropSize), 0, 0);
            _tex.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            var cur = _tex.GetPixels32();
            int cropDiff = 0, glyphDiff = 0, overDiff = 0, maskPx = 0;
            // the world-space disc at the glyph point (third mode): a camera-independent mask for when
            // there is no bright glow phase to mask from — the disc follows the glyph under camera motion
            float dcx = 0, dcy = 0, da = 0, db = 0;
            if (_discMask)
            {
                var tr = cam.transform;
                dcx = v.x * rt.width; dcy = py;
                float VpY(float vy) => (SystemInfo.graphicsUVStartsAtTop ? 1f - vy : vy) * rt.height;
                da = Mathf.Abs(v.x - cam.WorldToViewportPoint(_glyphWorld + tr.right * DiscRadius).x) * rt.width;
                db = Mathf.Abs(py - VpY(cam.WorldToViewportPoint(_glyphWorld + tr.up * DiscRadius).y));
            }
            if (_hasPrev)
            {
                var prev = _previous!;
                bool[]? over = _overhang;
                int W = _screenW;
                for (int j = 0; j < CropSize; j++)
                {
                    int fy = y0 + j, frow = fy * W + x0;
                    if (fy >= _screenH) continue;
                    for (int i2 = 0; i2 < CropSize; i2++)
                    {
                        int k = j * CropSize + i2;
                        var p = prev[k]; var q = cur[k];
                        // the stored bright-phase mask when we have one (the glow fades; z-fight flicker at
                        // the glyph's pixel positions is the thing to catch), the world-space disc in third
                        // mode, else the live teal test
                        bool mask = _discMask
                            ? InDisc(x0 + i2 + .5f - dcx, y0 + j + .5f - dcy, da, db)
                            : _glyphMask != null ? frow + i2 < _glyphMask.Length && _glyphMask[frow + i2] : (IsGlyph(q) || IsGlyph(p));
                        if (mask) maskPx++;
                        bool d = Math.Abs(p.r - q.r) > DiffThreshold || Math.Abs(p.g - q.g) > DiffThreshold || Math.Abs(p.b - q.b) > DiffThreshold;
                        if (!d) continue;
                        cropDiff++;
                        if (!mask) continue;
                        glyphDiff++;
                        if (over != null && frow + i2 < over.Length && over[frow + i2]) overDiff++;
                    }
                }
            }
            (_previous, _current) = (cur, _previous);
            _hasPrev = true;
            long update = _host?.View.Current?.Update is { } u ? u : -1;
            rows.Append(FormattableString.Invariant(
                $"{tag},{frame},{update},{cam.nearClipPlane:F3},{cam.farClipPlane:F1},{cropDiff},{glyphDiff},{overDiff}"));
            if (_pinnedPose) rows.Append(FormattableString.Invariant($",{poseErr:F2}"));
            rows.AppendLine();
            File.WriteAllBytes(Path.Combine(_dir, "crops", $"{tag}-{frame:0000}.jpg"), _tex.EncodeToJPG(88));
            Summarize(tag, glyphDiff, cam.nearClipPlane);
        }

        /// <summary>Teal glyph pixels, calibrated on BOTH the owner screenshot (bright glow state: glyph
        /// (32,96,64)–(160,192,192), teal spread over the whole room) and the captured warp-state frame
        /// (dim: the diamond decal alone shows at (20,27,35)-ish, whole frame max g 47). Relative test so it
        /// works in both brightness regimes: g above r by 4, b not far below g (the owner's glyph is greener,
        /// ours bluer), b above r by 6. Excludes purple stone (r ≥ g) and blue braziers (g ≪ r).</summary>
        private static bool IsGlyph(Color32 c) => c.g >= 12 && c.g >= c.r + 4 && c.b >= c.g - 40 && c.b >= c.r + 6;

        /// <summary>Inside the glyph disc: an ellipse test in pixels, half-widths from the disc's
        /// camera-right and camera-up projections (a flat approximation — the glyph is small on screen).</summary>
        private static bool InDisc(float dx, float dy, float a, float b)
            => a > 0 && b > 0 && dx * dx / (a * a) + dy * dy / (b * b) <= 1f;

        /// <summary>The glyph's own region: the largest 8-connected cluster of IsGlyph cells on a stride-4 grid
        /// (foliage scatters in many small clusters; the glyph is one big one). Returns its pixel-space mask cells
        /// and bounding box.</summary>
        private (int MinX, int MinY, int MaxX, int MaxY, int Cells) GlyphRegion(Color32[] px, int w, int h)
        {
            const int S = 4;
            int gw = w / S, gh = h / S;
            var grid = new bool[gw * gh];
            for (int gy = 0; gy < gh; gy++) for (int gx = 0; gx < gw; gx++)
                if (IsGlyph(px[(gy * S) * w + gx * S])) grid[gy * gw + gx] = true;
            var seen = new bool[gw * gh];
            int bestSz = 0, bestSeed = -1;
            var stack = new Stack<int>();
            for (int s = 0; s < grid.Length; s++)
            {
                if (!grid[s] || seen[s]) continue;
                int sz = 0; stack.Clear(); stack.Push(s); seen[s] = true;
                while (stack.Count > 0)
                {
                    int i = stack.Pop(); sz++;
                    int ix = i % gw, iy = i / gw;
                    for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = ix + dx, ny = iy + dy;
                        if (nx < 0 || nx >= gw || ny < 0 || ny >= gh) continue;
                        int ni = ny * gw + nx;
                        if (grid[ni] && !seen[ni]) { seen[ni] = true; stack.Push(ni); }
                    }
                }
                if (sz > bestSz) { bestSz = sz; bestSeed = s; }
            }
            if (bestSeed < 0) return (0, 0, 0, 0, 0);
            // second pass over the winning cluster for its bbox
            Array.Clear(seen, 0, seen.Length);
            int mnx = gw, mny = gh, mxx = -1, mxy = -1; stack.Clear(); stack.Push(bestSeed); seen[bestSeed] = true;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int ix = i % gw, iy = i / gw;
                if (ix < mnx) mnx = ix; if (ix > mxx) mxx = ix;
                if (iy < mny) mny = iy; if (iy > mxy) mxy = iy;
                for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = ix + dx, ny = iy + dy;
                    if (nx < 0 || nx >= gw || ny < 0 || ny >= gh) continue;
                    int ni = ny * gw + nx;
                    if (grid[ni] && !seen[ni]) { seen[ni] = true; stack.Push(ni); }
                }
            }
            return (mnx * S, mny * S, (mxx + 1) * S - 1, (mxy + 1) * S - 1, bestSz);
        }

        private static int CountGlyph(Color32[] px, int w, int h)
        {
            int n = 0;
            foreach (var c in px) if (IsGlyph(c)) n++;
            return n;
        }

        private (Color32[]? px, int w, int h) GrabFrame()
        {
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            RenderTexture.active = rt;
            var t = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
            t.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            t.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            var px = t.GetPixels32();
            var size = (t.width, t.height);
            Destroy(t);
            return (px, size.Item1, size.Item2);
        }

        private static Texture2D TexFrom(Color32[] px, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels32(px);
            t.Apply(false);
            return t;
        }

        private static void SaveFrame(Color32[] px, int w, int h, string path, int quality)
        {
            var t = TexFrom(px, w, h);
            File.WriteAllBytes(path, t.EncodeToJPG(quality));
            Destroy(t);
        }

        private void SaveMask(string path, int w, int h, Func<int, int, bool> on)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var black = new Color32(0, 0, 0, 255); var white = new Color32(255, 255, 255, 255);
            var buf = new Color32[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) buf[y * w + x] = on(x, y) ? white : black;
            t.SetPixels32(buf);
            t.Apply(false);
            File.WriteAllBytes(path, t.EncodeToPNG());
            Destroy(t);
        }

        private static Rect ScreenRect(Camera cam, Bounds b, int w, int h)
        {
            Vector2 min = new(float.MaxValue, float.MaxValue), max = new(float.MinValue, float.MinValue);
            var c = b.center; var e = b.extents;
            for (int i = 0; i < 8; i++)
            {
                var corner = c + new Vector3((i & 1) != 0 ? e.x : -e.x, (i & 2) != 0 ? e.y : -e.y, (i & 4) != 0 ? e.z : -e.z);
                var v = cam.WorldToViewportPoint(corner);
                if (v.z <= 0) continue;
                float px = v.x * w, py = (SystemInfo.graphicsUVStartsAtTop ? 1f - v.y : v.y) * h;
                min = Vector2.Min(min, new(px, py)); max = Vector2.Max(max, new(px, py));
            }
            if (max.x < min.x) return Rect.zero;
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>The scene path of a transform ("Parent/Child"), for the identify log.</summary>
        private static string NodePath(Transform t)
        {
            var s = t.name;
            while (t.parent != null) { t = t.parent; s = t.name + "/" + s; }
            return s;
        }

        /// <summary>The boom clip: Third pulled to the tightest zoom and First person, sweeping yaw in a narrow
        /// room. Each frame casts rays from the drawn camera (centre, the frustum corners and edge midpoints, and
        /// straight down) against the room's scenery colliders — the same meshes the boom clamps against — and
        /// records how close the nearest scenery sits against the near plane, and the camera's distance to the
        /// leader's chest. Full frames land in DIR/shots for the before/after pictures.</summary>
        private IEnumerator BoomClip()
        {
            var modes = CameraModes.Instance;
            if (modes == null) { Fail("no camera modes"); yield break; }
            Directory.CreateDirectory(Path.Combine(_dir, "shots"));
            _booms.AppendLine("clip,frame,near,far,cam_to_chest,min_wall,wall_cut,chest_cut");
            yield return BoomSweep(modes, CameraMode.Third);
            yield return BoomSweep(modes, CameraMode.First);
            modes.Ask(CameraMode.Game); // give the room back the game's view
        }

        private IEnumerator BoomSweep(CameraModes modes, CameraMode mode)
        {
            modes.Ask(mode);
            double until = Time.realtimeSinceStartupAsDouble + 30;
            while (!Late() && modes.Drawn != mode && Time.realtimeSinceStartupAsDouble < until) yield return null;
            if (modes.Drawn != mode) { Fail($"{mode} never drew"); yield break; }
            if (mode == CameraMode.Third) modes.Zoom = Cameras.ThirdPersonView.MinZoom; // the tightest boom: the wall-closing case
            for (int i = 0; i < 45 && !Late(); i++) yield return null; // the boom and pivot settle
            _expectedBoom += 2 * Mathf.CeilToInt(_seconds * 60f);
            var cam = Camera.main;
            float yaw0 = cam != null ? cam.transform.eulerAngles.y : 0f;
            const float span = 25f;
            string tag = mode == CameraMode.Third ? "thirdboom" : "first";
            for (int pass = 0; pass < 2 && !Late(); pass++)
            {
                int frames = Mathf.CeilToInt(_seconds * 60f);
                float from = pass == 0 ? yaw0 - span : yaw0 + span, to = pass == 0 ? yaw0 + span : yaw0 - span;
                for (int i = 0; i < frames && !Late(); i++)
                {
                    modes.OrbitYaw = Mathf.Lerp(from, to, i / (float)(frames - 1));
                    yield return new WaitForEndOfFrame();
                    ProbeClip(tag, i, modes, cam);
                }
            }
        }

        private static readonly Vector2[] ProbePoints =
        {
            new(.5f, .5f), new(0f, 0f), new(1f, 0f), new(0f, 1f), new(1f, 1f),
            new(.5f, 0f), new(.5f, 1f), new(0f, .5f), new(1f, .5f),
        };

        private void ProbeClip(string tag, int frame, CameraModes modes, Camera? cam)
        {
            if (cam == null) return;
            float minWall = float.PositiveInfinity;
            var origin = cam.transform.position;
            foreach (var p in ProbePoints)
            {
                var ray = cam.ViewportPointToRay(p);
                if (Physics.Raycast(ray, out var hit, 500f, Cameras.RoomColliders.Mask, QueryTriggerInteraction.Ignore))
                    minWall = Mathf.Min(minWall, hit.distance);
            }
            if (Physics.Raycast(origin, Vector3.down, out var down, 500f, Cameras.RoomColliders.Mask, QueryTriggerInteraction.Ignore))
                minWall = Mathf.Min(minWall, down.distance);
            float chest = Vector3.Distance(origin, modes.LeaderPosition + Vector3.up * (modes.LeaderHeight * .6f));
            float wall = float.IsFinite(minWall) ? minWall : -1f;
            int wallCut = cam.nearClipPlane >= minWall ? 1 : 0, chestCut = cam.nearClipPlane >= chest ? 1 : 0;
            _boomRows++;
            _booms.AppendLine(FormattableString.Invariant(
                $"{tag},{frame},{cam.nearClipPlane:F3},{cam.farClipPlane:F1},{chest:F2},{wall:F2},{wallCut},{chestCut}"));
            if (frame % 45 != 0) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            RenderTexture.active = rt;
            if (_shotTex == null || _shotTex.width != Screen.width || _shotTex.height != Screen.height)
            {
                if (_shotTex != null) Destroy(_shotTex);
                _shotTex = new Texture2D(Screen.width, Screen.height, TextureFormat.RGBA32, false);
            }
            _shotTex.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            _shotTex.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            File.WriteAllBytes(Path.Combine(_dir, "shots", $"{tag}-{frame:0000}.jpg"), _shotTex.EncodeToJPG(90));
        }

        private void Capture(string tag, int frame, string mode, Camera cam)
        {
            if (cam == null || _tex == null || _current == null) return;
            var rt = RenderTexture.GetTemporary(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var before = RenderTexture.active;
            ScreenCapture.CaptureScreenshotIntoRenderTexture(rt);
            RenderTexture.active = rt;
            // the capture's rows can run bottom-up (OpenGL): put the decal point in crop space accordingly
            var v = cam.WorldToViewportPoint(_at);
            float py = (SystemInfo.graphicsUVStartsAtTop ? 1f - v.y : v.y) * rt.height;
            int x0 = Mathf.Clamp(Mathf.RoundToInt(v.x * rt.width) - CropHalf, 0, rt.width - CropSize);
            int y0 = Mathf.Clamp(Mathf.RoundToInt(py) - CropHalf, 0, rt.height - CropSize);
            _tex.ReadPixels(new Rect(x0, y0, CropSize, CropSize), 0, 0);
            _tex.Apply(false);
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(rt);
            _tex.GetPixelData<Color32>(0).CopyTo(_current);
            int diff = _hasPrev ? CountFlicker(_previous, _current) : 0;
            (_previous, _current) = (_current, _previous);
            _hasPrev = true;
            long update = _host?.View.Current?.Update is { } u ? u : -1;
            _rows.AppendLine(FormattableString.Invariant(
                $"{tag},{frame},{update},{mode},{cam.nearClipPlane:F3},{cam.farClipPlane:F1},{CameraModes.Instance?.Drawn},{v.x:F4},{v.y:F4},{v.z:F2},{diff}"));
            if (frame % 20 == 0)
                File.WriteAllBytes(Path.Combine(_dir, "crops", $"{tag}-{frame:0000}.jpg"), _tex.EncodeToJPG(88));
            Summarize(tag, diff, cam.nearClipPlane);
        }

        private static int CountFlicker(Color32[] a, Color32[] b)
        {
            int n = 0;
            for (int i = 0; i < a.Length; i++)
            {
                var p = a[i]; var q = b[i];
                if (Math.Abs(p.r - q.r) > DiffThreshold || Math.Abs(p.g - q.g) > DiffThreshold || Math.Abs(p.b - q.b) > DiffThreshold) n++;
            }
            return n;
        }

        private bool _hasPrev; // the clip's first capture has no previous frame: its diff is 0, never a diff against the zero buffer
        private readonly Dictionary<string, (int Frames, double Sum, int Peak, float NearMin, float NearMax)> _acc = new();
        private readonly Dictionary<string, int> _expected = new(); // flicker clip -> the frame count it asked for
        private int _expectedBoom; // minimum rows across both boom sweeps
        private int _boomRows;

        /// <summary>The probe's verdict rule, shared with its EditMode tests: null when every expected clip counted at
        /// least the frames it asked for, otherwise the first FAIL reason. A clip cut short by the deadline or a
        /// camera-mode wait must never come back as a PASS over 1-frame numbers (B503: the omeg00 before-run did).
        /// <paramref name="countedBoom"/> of <see cref="int.MaxValue"/> means the run took no boom clip.</summary>
        internal static string? ShortClipVerdict(IReadOnlyDictionary<string, int> expected,
            IReadOnlyDictionary<string, int> counted, int countedBoom, int expectedBoom)
        {
            foreach (var kv in expected)
            {
                counted.TryGetValue(kv.Key, out int n);
                if (n < kv.Value) return $"clip {kv.Key} counted {n} of {kv.Value} frames";
            }
            if (countedBoom < expectedBoom) return $"boom recorded {countedBoom} of {expectedBoom} frames";
            return null;
        }

        /// <summary>Review 2026-12-17 (B503): a run that counted no clip at all cannot PASS — a mode that came back
        /// without a FAIL line and without frames is not a measurement.</summary>
        internal static string? NoClipVerdict(int clips) => clips == 0 ? "no clip counted a frame" : null;

        private int _posedFrames, _offPose; // third mode: captured frames, and those not drawn from the posed orbit

        /// <summary>Review 2026-12-17 (B503): the third-person clips PASS only when every captured frame was drawn from
        /// the orbit the probe poses — the camera where the sweep puts it, Third the drawn mode, the same camera.
        /// <paramref name="offPose"/> counts the frames that were not: the pin let the camera drift or be clamped, a
        /// sweep never moved it, the mode was left, another camera drew. A pan that never turned still counts its
        /// frames, so the count rule alone cannot tell it from a real one.</summary>
        internal static string? PinnedPoseVerdict(int captured, int offPose)
            => offPose == 0 ? null : FormattableString.Invariant(
                $"{offPose} of {captured} third-person frames were not drawn from the posed orbit (the pin let the camera drift or be clamped, a sweep did not move it, Third stopped drawing, or another camera drew)");

        private void Summarize(string tag, int diff, float near)
        {
            if (!_acc.TryGetValue(tag, out var a)) a = (0, 0, 0, float.MaxValue, 0);
            _acc[tag] = (a.Frames + 1, a.Sum + diff, Math.Max(a.Peak, diff), Math.Min(a.NearMin, near), Math.Max(a.NearMax, near));
        }

        private void FinishRows()
        {
            _summary.AppendLine("clip,frames,mean_flicker_px,peak_flicker_px,near_min,near_max");
            foreach (var (tag, a) in _acc.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                _summary.AppendLine(FormattableString.Invariant(
                    $"{tag},{a.Frames},{a.Sum / Math.Max(1, a.Frames - 1):F1},{a.Peak},{a.NearMin:F3},{a.NearMax:F3}"));
        }

        /// <summary>A room by the warp argument: a map number, or a room code or level fragment (<c>omeg00</c>) in the
        /// room graph's catalogue.</summary>
        private IEnumerator Room(string arg, Func<bool> late, Action<int> found, Action<string> fail)
        {
            if (int.TryParse(arg, out int map)) { found(map); yield break; }
            var host = GameHost.Instance!;
            if (host.Game is not { } game) { fail("the game is not running"); yield break; }
            string language = host.View.Current is { } snap ? FFXU.Runtime.UI.MessageView.LanguageCode(snap.World.Language) : "us";
            var task = FFXU.Runtime.DebugTools.RoomGraphData.LoadAsync(game, host.GameDirectory ?? Paths.Game, Paths.Data, language);
            while (!task.IsCompleted && !late()) yield return null;
            if (!task.IsCompleted) { fail("timed out"); yield break; }
            FFXU.Runtime.DebugTools.RoomNode? room = null;
            try
            {
                room = task.Result.Model.Rooms.FirstOrDefault(r =>
                    string.Equals(r.Code, arg, StringComparison.OrdinalIgnoreCase)
                    || r.Level.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            catch (Exception e) { fail(e.Message); yield break; }
            if (room == null) { fail($"no field room is named '{arg}'"); yield break; }
            Log($"warp target {arg}: map {room.Map} ({room.Level})");
            found(room.Map);
        }

        private void Fail(string why)
        {
            if (_done) return;
            _done = true;
            try { FinishRows(); File.WriteAllText(Path.Combine(_dir, "counts.tsv"), _rows.ToString()); File.WriteAllText(Path.Combine(_dir, "summary.tsv"), _summary.ToString()); if (_boom) File.WriteAllText(Path.Combine(_dir, "booms.tsv"), _booms.ToString()); }
            catch { /* the folders may not exist yet */ }
            Log($"FAIL ({why})");
            StartCoroutine(QuitSoon(false));
        }

        private static IEnumerator QuitSoon(bool pass)
        {
            yield return new WaitForEndOfFrame();
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
