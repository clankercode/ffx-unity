// FFXU (lane B425, ko-body): the battle camera pulls back or widens, within limits, to keep a KO'd fighter's body in frame.
#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Battle.Ragdolls;
using UnityEngine;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// Lane B425 (owner, build 198: "when a party member has been KO'd and their ragdoll is no longer visible on screen,
    /// the camera should pull back a bit (within limits) to keep the body visible"). While a ragdoll lies and the battle
    /// shows one of its idle shots (the camera FFXU names and may pick, <see cref="UI.Battle.BattleCameras"/>: standing
    /// still at a shot's place, no action playing), the drawn camera steps back along its own view and then widens, as
    /// little as keeps every part of every lying body inside the frame and clear of the HUD, a margin in from every edge
    /// (<see cref="MarginFor"/>), at most <see cref="MostBack"/> body sizes back
    /// and <see cref="MostWiden"/> degrees wider. It eases in and out; the moment the game moves its camera (an action,
    /// a script's camera, a summon) the framing lets go of it at once, so a game camera is never fought. Only the drawn
    /// camera changes: nothing is written to the game. Setting "Keep KO'd fighters in view" (Game page, on by default);
    /// <c>--ko-framing=on|off</c> for a run.
    /// </summary>
    internal static class KoFraming
    {
        /// <summary>The farthest the camera steps back, in body sizes (a fighter is about 18 units, so about 5 m).</summary>
        internal const float MostBack = 3f;
        /// <summary>The most the vertical field of view widens, in degrees, and the widest it may become.</summary>
        internal const float MostWiden = 15f, WidestFov = 75f;
        /// <summary>
        /// How far inside the frame's edges, and the HUD panels' edges, a body is kept: a share of the lying body's own
        /// size, in world units across the view (<see cref="MarginFor"/>). Lane B441 (owner, build 204: the framing
        /// "is pulling back too much ... a lot of room around the character bodies"): a share of the frame asked for
        /// a wide pull-back beside a panel; an eighth of a body is a modest margin at every distance.
        /// </summary>
        internal const float MarginShare = 1f / 8f;
        /// <summary>A fighter's size when none lies to measure it (about 18 units, the step-back limit's unit too).</summary>
        internal const float UsualSize = 18f;
        /// <summary>The margin for a body of <paramref name="size"/> units: an eighth of it.</summary>
        internal static float MarginFor(float size) => Mathf.Max(0, size) * MarginShare;
        /// <summary>How fast the framing follows what it needs, and lets go while the shot still shows (1/s).</summary>
        internal const float EaseIn = 3f, EaseOut = 6f;

        /// <summary>This run's <c>--ko-framing=on|off</c>; null: the saved setting counts.</summary>
        internal static readonly bool? Forced = GameSettings.Arg("ko-framing") is { } arg ? UserSettings.Switch(arg, true) : (bool?)null;
        internal static bool Enabled => Forced ?? UserSettings.Current.KoFraming;

        /// <summary>The framing moves the drawn camera this frame (effects that need the game's own camera fall back).</summary>
        internal static bool Adjusting { get; private set; }
        /// <summary>What it does now: how far back (units) and how many times wider the tangent of the half view is.</summary>
        internal static float Back { get; private set; }
        internal static float Wider { get; private set; } = 1f;
        /// <summary>What the bodies need from the game's camera this frame (0 and 1: in frame as it is); false when the limits are not enough.</summary>
        internal static float NeedBack { get; private set; }
        internal static float NeedWider { get; private set; } = 1f;
        internal static bool Reachable { get; private set; } = true;
        /// <summary>For the checks: frames the framing moved the camera, and frames a body was out of the game camera's frame.</summary>
        internal static int FramesAdjusted, FramesNeeded;
        /// <summary>The battle's own idle shot showed on the last frame (the framing may move it).</summary>
        internal static bool OwnShotNow { get; private set; }

        /// <summary>
        /// Two capsule ends a part: room for a whole party of three lying with <see cref="RagdollPlan.Options.MaxBodies"/>
        /// parts each; grown (once, not each frame) if more ever lie, so no body's parts are left out of the framing.
        /// </summary>
        internal static Vector3[] Points { get; private set; } = new Vector3[96];
        /// <summary>
        /// The frame's covered corners: the battle HUD's panels anchored to the bottom (command menu, its tabs and help
        /// line, the party's HP panel), each as (side -1 left / +1 right, its inner edge's x, its top's y) in the
        /// camera's normalised device coordinates (-1..1). A body under one counts as out of view (lane B425: build 198's
        /// KO'd Yuna and Lulu lay whole inside the frame, under the command menu).
        /// </summary>
        private static readonly Vector3[] Covers = new Vector3[8];
        private static readonly List<UI.HudKeepOut> KeepOuts = new(16);

        /// <summary>
        /// Whether the battle's idle cameras must be read for the framing (the HUD reads them only when someone asks):
        /// the setting is on and a body lies, or the framing still eases back from one.
        /// </summary>
        internal static bool WantsCameras => Enabled && (Adjusting || LyingBodies());

        private static bool LyingBodies()
        {
            if (RagdollDirector.Instance is not { } director) return false;
            var bodies = director.Bodies;
            for (int i = 0; i < bodies.Count; i++) if (bodies[i].Limp) return true;
            return false;
        }

        /// <summary>
        /// The game's idle shot shows and nothing moves it: FFXU's own camera, the only one the framing may move. The
        /// battle's camera record names the shot the live eye stands at (-1: an action's, a script's, or not learned yet).
        /// </summary>
        internal static bool OwnShot(bool battle, bool gameMode, bool closeUp, bool recordValid, bool inBattle, int showing, bool moving,
            bool pending, bool acting) =>
            battle && gameMode && !closeUp && recordValid && inBattle && showing >= 0 && !moving && !pending && !acting;

        /// <summary>
        /// Once a frame, after <see cref="StateView3D"/> has set the game's camera on <paramref name="camera"/>: moves it
        /// back and widens it as the lying bodies need (eased), or gives it back. No allocation.
        /// </summary>
        internal static void Apply(Camera camera, Snapshot s, float dt, bool gameMode, bool closeUp, bool cut = false)
        {
            // lane B462: back to the game's camera from an own mode, or a cut: the framing is put where it is needed at
            // once (no ease from the other camera's pose), and while an own camera draws it does nothing
            bool snap = cut || gameMode && !_wasGameMode;
            _wasGameMode = gameMode;
            if (!gameMode) { Back = 0; Wider = 1; Adjusting = false; }
            bool on = Enabled && s.World.Battle;
            int count = on ? Gather() : 0;
            // the cameras are read while a body lies, and while the framing still lets go of the shot (the last body just
            // got up or was swapped out: it eases back rather than jumping)
            var cameras = on && (count > 0 || Adjusting) ? UI.BattleHudView.Current?.Cameras : null;
            bool own = cameras != null && OwnShot(s.World.Battle, gameMode, closeUp, cameras.Valid, cameras.InBattle, cameras.Showing,
                cameras.Moving, cameras.Pending, UI.Battle.BattleData.Shared.View.ActingActor != UI.Battle.BattleView.NoActor);
            float needBack = 0, needWider = 1;
            bool reachable = true;
            OwnShotNow = own;
            if (own && count > 0)
            {
                var m = camera.projectionMatrix;
                int covers = GatherCovers(camera, Covers);
                float size = BodySize();
                reachable = Fit(camera.transform.position, camera.transform.rotation, m.m00, m.m02, m.m11, m.m12, camera.nearClipPlane,
                    Points, count, Covers, covers, MarginFor(size), MostBack * size, WiderLimit(camera.fieldOfView), out needBack, out needWider);
                if (needBack > 0 || needWider > 1) FramesNeeded++;
            }
            NeedBack = needBack; NeedWider = needWider; Reachable = reachable;
            if (!own)
            {
                // the game moved its camera (or nothing lies): let go at once, unless its idle shot still shows unchanged
                bool stillShot = cameras != null && cameras.Valid && cameras.Showing >= 0 && !cameras.Moving;
                if (!stillShot || !on) { Back = 0; Wider = 1; }
            }
            (Back, Wider) = Step(Back, Wider, needBack, needWider, dt, snap);
            Adjusting = Back > 0 || Wider > 1;
            if (!Adjusting) return;
            FramesAdjusted++;
            var tr = camera.transform;
            tr.position -= tr.forward * Back;
            // the field of view first (setting it may reset the projection), then the game's own frustum widened
            var p = camera.projectionMatrix;
            camera.fieldOfView = 2 * Mathf.Atan(Mathf.Tan(camera.fieldOfView * .5f * Mathf.Deg2Rad) * Wider) * Mathf.Rad2Deg;
            p.m00 /= Wider; p.m11 /= Wider;
            camera.projectionMatrix = p;
        }

        /// <summary>
        /// One frame of the framing: eased toward what the bodies need (<see cref="EaseIn"/> while it grows,
        /// <see cref="EaseOut"/> while it lets go), or put there at once when <paramref name="snap"/> (lane B462: a
        /// camera-mode switch or a cut, so nothing eases from another camera's pose). Pure.
        /// </summary>
        internal static (float Back, float Wider) Step(float back, float wider, float needBack, float needWider, float dt, bool snap)
        {
            if (snap) { back = needBack; wider = needWider; }
            else
            {
                float rate = needBack >= back && needWider >= wider ? EaseIn : EaseOut;
                float t = 1 - Mathf.Exp(-rate * Mathf.Max(0, dt));
                back = Mathf.Lerp(back, needBack, t);
                wider = Mathf.Lerp(wider, needWider, t);
            }
            if (back < 1e-3f && wider < 1 + 1e-4f) { back = 0; wider = 1; }
            return (back, wider);
        }

        /// <summary>The game's camera drew the last frame (lane B462: the first frame back from an own mode snaps).</summary>
        private static bool _wasGameMode = true;

        /// <summary>For the checks: the framing as it stands after <paramref name="back"/> and <paramref name="wider"/> were eased to.</summary>
        internal static void SetForTest(float back, float wider) { Back = back; Wider = wider; Adjusting = back > 0 || wider > 1; _wasGameMode = true; }

        /// <summary>Forgets the framing (a new battle, the setting off, tests).</summary>
        internal static void Reset() { Back = 0; Wider = 1; Adjusting = false; _wasGameMode = true; NeedBack = 0; NeedWider = 1; Reachable = true; OwnShotNow = false; }

        /// <summary>
        /// The bottom-anchored battle HUD panels now shown, as covered corners of <paramref name="camera"/>'s frame (see
        /// <see cref="Covers"/>) into <paramref name="into"/>; returns how many. No allocation.
        /// </summary>
        internal static int GatherCovers(Camera camera, Vector3[] into)
        {
            KeepOuts.Clear();
            var tree = UI.BattleHudView.Current?.Root?.panel?.visualTree;
            if (tree == null) return 0;
            var whole = tree.worldBound;
            if (whole.width <= 1 || whole.height <= 1) return 0;
            UI.BattleHudView.CollectKeepOuts(tree, KeepOuts);
            var view = camera.rect;
            if (view.width <= 1e-3f || view.height <= 1e-3f) return 0;
            int n = 0;
            for (int i = 0; i < KeepOuts.Count && n < into.Length; i++)
            {
                var k = KeepOuts[i];
                if (k.Dir != UI.HudAvoidDir.Up || !k.IsValid) continue;
                // the panel's corners: a share of the whole screen (y up), then of the camera's view, then -1..1
                float x0 = ((k.Bounds.xMin - whole.xMin) / whole.width - view.x) / view.width * 2 - 1;
                float x1 = ((k.Bounds.xMax - whole.xMin) / whole.width - view.x) / view.width * 2 - 1;
                float top = ((1 - (k.Bounds.yMin - whole.yMin) / whole.height) - view.y) / view.height * 2 - 1;
                if (top <= -1 || x1 <= -1 || x0 >= 1) continue;
                float side = x0 + x1 < 0 ? -1 : 1;
                into[n++] = new Vector3(side, side < 0 ? x1 : x0, top);
            }
            return n;
        }

        /// <summary>Whether a point at <paramref name="ndc"/> (-1..1) lies under one of <paramref name="count"/> covered corners.</summary>
        internal static bool Covered(Vector2 ndc, Vector3[] covers, int count)
        {
            for (int i = 0; i < count; i++)
            {
                var c = covers[i];
                bool across = c.x < 0 ? ndc.x < c.y : ndc.x > c.y;
                if (across && ndc.y < c.z) return true;
            }
            return false;
        }

        /// <summary>How many times wider the tangent may grow from a view of <paramref name="fovDegrees"/>.</summary>
        internal static float WiderLimit(float fovDegrees)
        {
            float to = Mathf.Min(fovDegrees + MostWiden, Mathf.Max(fovDegrees, WidestFov));
            float from = Mathf.Tan(fovDegrees * .5f * Mathf.Deg2Rad);
            return from > 1e-4f ? Mathf.Max(1, Mathf.Tan(to * .5f * Mathf.Deg2Rad) / from) : 1;
        }

        private static float BodySize()
        {
            float size = UsualSize;
            if (RagdollDirector.Instance is not { } director) return size;
            var bodies = director.Bodies;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Limp && bodies[i].Rig is { } rig) return rig.Size;
            return size;
        }

        private static int Gather() => RagdollDirector.Instance is { } director ? Gather(director.Bodies) : 0;

        /// <summary>Every part of every lying body in <paramref name="bodies"/>, and its reach (a capsule's ends), into <see cref="Points"/>.</summary>
        internal static int Gather(IReadOnlyList<RagdollBody> bodies)
        {
            int n = 0;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!bodies[i].Limp || bodies[i].Rig is not { } rig || rig.Broken != null) continue;
                for (int b = 0; b < rig.Parts.Length; b++)
                {
                    var part = rig.Parts[b];
                    if (part.Body == null) continue;
                    if (n + 2 > Points.Length) { var more = Points; System.Array.Resize(ref more, more.Length * 2); Points = more; }
                    var c = part.Capsule;
                    // lane B488: as drawn (a body asleep and swaying is drawn moved from where its bodies sleep)
                    rig.Drawn(b, out var at, out var turn);
                    var along = turn * Vector3.up * Mathf.Max(0, c.height * .5f);
                    Points[n++] = at + along;
                    Points[n++] = at - along;
                }
            }
            return n;
        }

        /// <summary>
        /// The least the camera at <paramref name="eye"/> turned <paramref name="turn"/> must step back (along its own view)
        /// and then widen to see every one of <paramref name="points"/> inside the frame and clear of the covered corners
        /// <paramref name="covers"/>, <paramref name="margin"/> (world units across the view: <see cref="MarginFor"/>) in
        /// from every edge. The projection is given by its terms (<c>m00</c>, <c>m02</c>, <c>m11</c>, <c>m12</c> of a Unity
        /// off-centre frustum, so the game's shift is kept); widening divides <c>m00</c> and <c>m11</c> by
        /// <paramref name="wider"/>. Back first, up to <paramref name="mostBack"/>; then wider, up to
        /// <paramref name="mostWider"/>. False when even both limits leave a point out (the limits are returned then).
        /// 0 and 1 when every point is in frame already. No allocation.
        /// </summary>
        internal static bool Fit(Vector3 eye, Quaternion turn, float m00, float m02, float m11, float m12, float near,
            Vector3[] points, int count, Vector3[]? covers, int coverCount, float margin, float mostBack, float mostWider, out float back, out float wider)
        {
            back = 0; wider = 1;
            if (count <= 0 || m00 <= 0 || m11 <= 0) return true;
            float needAt1 = Needed(eye, turn, m00, m02, m11, m12, near, points, count, covers, coverCount, margin, 1);
            if (needAt1 <= 0) return true;
            if (needAt1 <= mostBack) { back = needAt1; return true; }
            back = mostBack;
            if (mostWider <= 1 || Needed(eye, turn, m00, m02, m11, m12, near, points, count, covers, coverCount, margin, mostWider) > mostBack)
            {
                wider = Mathf.Max(1, mostWider);
                return false;
            }
            // the least widening that needs no more than the most step back (what is needed falls as the view widens)
            float lo = 1, hi = mostWider;
            for (int k = 0; k < 24; k++)
            {
                float mid = .5f * (lo + hi);
                if (Needed(eye, turn, m00, m02, m11, m12, near, points, count, covers, coverCount, margin, mid) <= mostBack) hi = mid; else lo = mid;
            }
            wider = hi;
            // with the view that wide, step back only as far as still needed
            back = Mathf.Max(0, Needed(eye, turn, m00, m02, m11, m12, near, points, count, covers, coverCount, margin, wider));
            return true;
        }

        /// <summary><see cref="Fit"/> as the battle frames it when a fighter of the usual size lies (for the checks).</summary>
        internal static bool Fit(Vector3 eye, Quaternion turn, float m00, float m02, float m11, float m12, float near,
            Vector3[] points, int count, Vector3[]? covers, int coverCount, float mostBack, float mostWider, out float back, out float wider) =>
            Fit(eye, turn, m00, m02, m11, m12, near, points, count, covers, coverCount, MarginFor(UsualSize), mostBack, mostWider,
                out back, out wider);

        /// <summary>
        /// How far back the camera must step for every point to be in frame, and out from under every covered corner, each
        /// <paramref name="margin"/> in from the edge, with the view <paramref name="wider"/> times wider (at or below 0: in
        /// frame as it is; very large: no step back is enough).
        /// </summary>
        private static float Needed(Vector3 eye, Quaternion turn, float m00, float m02, float m11, float m12, float near,
            Vector3[] points, int count, Vector3[]? covers, int coverCount, float margin, float wider)
        {
            var into = Quaternion.Inverse(turn);
            float most = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                var local = into * (points[i] - eye);
                // a Unity frustum: the view space looks down -z, so at depth d in front of the eye (the camera's turned
                // space, +z ahead) ndc x = m00 x / d - m02 (and y with m11, m12)
                float needX = DepthFor(local.x, m00 / wider, -m02, margin);
                float needY = DepthFor(local.y, m11 / wider, -m12, margin);
                float need = Mathf.Max(Mathf.Max(needX, needY), near * 2) - local.z;
                if (need > most) most = need;
            }
            if (covers == null || coverCount <= 0 || count <= 0) return most;
            // then out from under the covered corners: stepping back only ever adds, so each pass either moves a point past
            // a corner for good (it heads for the centre, past the corner's far side) or ends
            float back = Mathf.Max(0, most);
            bool moved = false;
            for (int pass = 0; pass <= count * coverCount; pass++)
            {
                bool again = false;
                for (int i = 0; i < count; i++)
                {
                    var local = into * (points[i] - eye);
                    float d = local.z + back;
                    if (d <= near) continue;
                    for (int c = 0; c < coverCount; c++)
                    {
                        float clear = ClearOf(covers[c], d, m00 / wider * local.x, -m02, m11 / wider * local.y, -m12,
                            m00 / wider * margin, m11 / wider * margin);
                        if (clear <= d) continue;
                        if (clear >= float.MaxValue / 8) return float.MaxValue / 4;
                        back = clear - local.z + 1e-3f; d = clear + 1e-3f; again = moved = true;
                    }
                }
                if (!again) break;
            }
            return moved ? back : most;
        }

        /// <summary>
        /// The depth a point (at <paramref name="depth"/> now; ndc x = <paramref name="cx"/> + <paramref name="ux"/>/d, y
        /// likewise) must reach to leave the covered corner <paramref name="cover"/> a margin clear stepping back, the
        /// margin being <paramref name="mx"/> and <paramref name="my"/> ndc at depth 1 (it shrinks as the camera steps
        /// back: a margin in world units); 0 when it is not under it at this depth.
        /// </summary>
        private static float ClearOf(Vector3 cover, float depth, float ux, float cx, float uy, float cy, float mx, float my)
        {
            // in t = 1/d each edge is a straight line: under the corner while k*(c + (u - m) t) < k*edge across, and
            // while (cy + (uy - my) t) is below its top
            float k = -cover.x;
            if (!Under(k * cx, k * ux - mx, k * cover.y, out float lo1, out float hi1)) return 0;
            if (!Under(cy, uy - my, cover.z, out float lo2, out float hi2)) return 0;
            float lo = Mathf.Max(lo1, lo2), hi = Mathf.Min(hi1, hi2), t = 1 / depth;
            if (hi <= lo || t <= lo || t >= hi) return 0;
            return lo > 1e-6f ? 1 / lo : float.MaxValue / 4;
        }

        /// <summary>The t &gt; 0 where <c>a + b t &lt; e</c>: from <paramref name="lo"/> to <paramref name="hi"/>; false: none.</summary>
        private static bool Under(float a, float b, float e, out float lo, out float hi)
        {
            lo = 0; hi = float.PositiveInfinity;
            if (b > 0) hi = (e - a) / b;
            else if (b < 0) lo = Mathf.Max(0, (e - a) / b);
            else if (a >= e) return false;
            return hi > lo;
        }

        /// <summary>
        /// The depth at which a point <paramref name="off"/> to the side (or above or below) comes in from the frame's edge
        /// on its side, <paramref name="margin"/> world units (so the point a margin further out is at the edge).
        /// </summary>
        private static float DepthFor(float off, float scale, float centre, float margin)
        {
            // ndc = scale * (off + the margin toward the edge) / depth + centre must lie within [-1, 1]
            float room = off > 0 ? 1 - centre : 1 + centre;
            if (room <= 1e-4f) return float.MaxValue / 4;
            return scale * (Mathf.Abs(off) + margin) / room;
        }
    }
}
