// FFXU (lane B425, ko-body): the battle camera pulls back or widens, within limits, to keep a KO'd fighter's body in frame.
#nullable enable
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
    /// little as keeps every part of every lying body inside the frame, at most <see cref="MostBack"/> body sizes back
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
        /// <summary>How far inside the frame's edges a body is kept, as a share of the frame's width (or height).</summary>
        internal const float Margin = .08f;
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

        private static readonly Vector3[] Points = new Vector3[64];

        /// <summary>
        /// Whether the battle's idle cameras must be read for the framing (the HUD reads them only when someone asks):
        /// the setting is on and a body lies.
        /// </summary>
        internal static bool WantsCameras => Enabled && LyingBodies();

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
        internal static void Apply(Camera camera, Snapshot s, float dt, bool gameMode, bool closeUp)
        {
            bool on = Enabled && s.World.Battle;
            int count = on ? Gather() : 0;
            var cameras = count > 0 ? UI.BattleHudView.Current?.Cameras : null;
            bool own = cameras != null && OwnShot(s.World.Battle, gameMode, closeUp, cameras.Valid, cameras.InBattle, cameras.Showing,
                cameras.Moving, cameras.Pending, UI.Battle.BattleData.Shared.View.ActingActor != UI.Battle.BattleView.NoActor);
            float needBack = 0, needWider = 1;
            bool reachable = true;
            if (own)
            {
                var m = camera.projectionMatrix;
                reachable = Fit(camera.transform.position, camera.transform.rotation, m.m00, m.m02, m.m11, m.m12, camera.nearClipPlane,
                    Points, count, MostBack * BodySize(), WiderLimit(camera.fieldOfView), out needBack, out needWider);
                if (needBack > 0 || needWider > 1) FramesNeeded++;
            }
            NeedBack = needBack; NeedWider = needWider; Reachable = reachable;
            if (!own)
            {
                // the game moved its camera (or nothing lies): let go at once, unless its idle shot still shows unchanged
                bool stillShot = cameras != null && cameras.Valid && cameras.Showing >= 0 && !cameras.Moving;
                if (!stillShot || !on) { Back = 0; Wider = 1; }
            }
            float rate = needBack >= Back && needWider >= Wider ? EaseIn : EaseOut;
            float t = 1 - Mathf.Exp(-rate * Mathf.Max(0, dt));
            Back = Mathf.Lerp(Back, needBack, t);
            Wider = Mathf.Lerp(Wider, needWider, t);
            if (Back < 1e-3f && Wider < 1 + 1e-4f) { Back = 0; Wider = 1; }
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

        /// <summary>Forgets the framing (a new battle, the setting off, tests).</summary>
        internal static void Reset() { Back = 0; Wider = 1; Adjusting = false; NeedBack = 0; NeedWider = 1; Reachable = true; }

        /// <summary>How many times wider the tangent may grow from a view of <paramref name="fovDegrees"/>.</summary>
        internal static float WiderLimit(float fovDegrees)
        {
            float to = Mathf.Min(fovDegrees + MostWiden, Mathf.Max(fovDegrees, WidestFov));
            float from = Mathf.Tan(fovDegrees * .5f * Mathf.Deg2Rad);
            return from > 1e-4f ? Mathf.Max(1, Mathf.Tan(to * .5f * Mathf.Deg2Rad) / from) : 1;
        }

        private static float BodySize()
        {
            float size = 18;
            if (RagdollDirector.Instance is not { } director) return size;
            var bodies = director.Bodies;
            for (int i = 0; i < bodies.Count; i++)
                if (bodies[i].Limp && bodies[i].Rig is { } rig) return rig.Size;
            return size;
        }

        /// <summary>Every part of every lying body, and its reach (a capsule's ends), into <see cref="Points"/>.</summary>
        private static int Gather()
        {
            if (RagdollDirector.Instance is not { } director) return 0;
            int n = 0;
            var bodies = director.Bodies;
            for (int i = 0; i < bodies.Count; i++)
            {
                if (!bodies[i].Limp || bodies[i].Rig is not { } rig || rig.Broken != null) continue;
                foreach (var part in rig.Parts)
                {
                    if (part.Body == null || n + 2 > Points.Length) continue;
                    var c = part.Capsule;
                    var along = part.Body.rotation * Vector3.up * Mathf.Max(0, c.height * .5f);
                    var at = part.Body.position;
                    Points[n++] = at + along;
                    Points[n++] = at - along;
                }
            }
            return n;
        }

        /// <summary>
        /// The least the camera at <paramref name="eye"/> turned <paramref name="turn"/> must step back (along its own view)
        /// and then widen to see every one of <paramref name="points"/> inside the frame, <see cref="Margin"/> in from its
        /// edges. The projection is given by its terms (<c>m00</c>, <c>m02</c>, <c>m11</c>, <c>m12</c> of a Unity
        /// off-centre frustum, so the game's shift is kept); widening divides <c>m00</c> and <c>m11</c> by
        /// <paramref name="wider"/>. Back first, up to <paramref name="mostBack"/>; then wider, up to
        /// <paramref name="mostWider"/>. False when even both limits leave a point out (the limits are returned then).
        /// 0 and 1 when every point is in frame already. No allocation.
        /// </summary>
        internal static bool Fit(Vector3 eye, Quaternion turn, float m00, float m02, float m11, float m12, float near,
            Vector3[] points, int count, float mostBack, float mostWider, out float back, out float wider)
        {
            back = 0; wider = 1;
            if (count <= 0 || m00 <= 0 || m11 <= 0) return true;
            float needAt1 = Needed(eye, turn, m00, m02, m11, m12, near, points, count, 1);
            if (needAt1 <= 0) return true;
            if (needAt1 <= mostBack) { back = needAt1; return true; }
            back = mostBack;
            if (mostWider <= 1 || Needed(eye, turn, m00, m02, m11, m12, near, points, count, mostWider) > mostBack)
            {
                wider = Mathf.Max(1, mostWider);
                return false;
            }
            // the least widening that needs no more than the most step back (what is needed falls as the view widens)
            float lo = 1, hi = mostWider;
            for (int k = 0; k < 24; k++)
            {
                float mid = .5f * (lo + hi);
                if (Needed(eye, turn, m00, m02, m11, m12, near, points, count, mid) <= mostBack) hi = mid; else lo = mid;
            }
            wider = hi;
            // with the view that wide, step back only as far as still needed
            back = Mathf.Max(0, Needed(eye, turn, m00, m02, m11, m12, near, points, count, wider));
            return true;
        }

        /// <summary>How far back the camera must step for every point to be in frame with the view <paramref name="wider"/> times wider.</summary>
        private static float Needed(Vector3 eye, Quaternion turn, float m00, float m02, float m11, float m12, float near,
            Vector3[] points, int count, float wider)
        {
            var into = Quaternion.Inverse(turn);
            float edge = 1 - 2 * Margin;
            float most = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                var local = into * (points[i] - eye);
                float depth = local.z;
                // a Unity frustum: the view space looks down -z, so at depth d in front of the eye (the camera's turned
                // space, +z ahead) ndc x = m00 x / d - m02 (and y with m11, m12)
                float needX = DepthFor(local.x, m00 / wider, -m02, edge);
                float needY = DepthFor(local.y, m11 / wider, -m12, edge);
                float need = Mathf.Max(Mathf.Max(needX, needY), near * 2) - depth;
                if (need > most) most = need;
            }
            return most;
        }

        /// <summary>The depth at which a point <paramref name="off"/> to the side comes inside <c>±edge</c> of the frame.</summary>
        private static float DepthFor(float off, float scale, float centre, float edge)
        {
            if (off == 0) return 0;
            // ndc = scale * off / depth + centre must lie in [-edge, edge]
            float room = off > 0 ? edge - centre : edge + centre;
            if (room <= 1e-4f) return float.MaxValue / 4;
            return scale * Mathf.Abs(off) / room;
        }
    }
}
