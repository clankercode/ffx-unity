// FFXU (lane B463b round 2, airship-map-design): the airship screen's camera move (the owner's pick, take A: "So that
// it like hops around more. You know, it spins, which is quite dynamic"). The game's own camera keeps its own pose and
// orbit; over it the screen's cursor moves the view: as the keys step through the list the view glides toward the row's
// place, rising a little as it travels and settling as it lands; a chosen place is flown in on with a short turn about
// it. A place chosen with the pointer on the map stays under the pointer while the world swings and grows around it.
// Nothing is written to the game: once a frame, after StateView3D (100) has put the game's camera on the drawn camera
// and before the camera modes (120), the offset is put on afresh from the game's pose, never on last frame's.
#nullable enable
using System;
using FFXU.Api;
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>The move's geometry and easing, pure (the EditMode tests).</summary>
    internal static class AirshipHopMath
    {
        /// <summary>
        /// The camera pose for a hop. <paramref name="ray"/> is the camera's ray through the screen point the hop holds
        /// its place at (the anchor), meeting the board (y = 0) at a point <c>under</c>. The camera is moved level so the
        /// ray meets the board <paramref name="pull"/> (0..1) of the way from <c>under</c> to <paramref name="target"/>,
        /// turned <paramref name="spin"/> degrees about the upright through that point and brought <paramref name="zoom"/>
        /// of its distance in along the ray (negative: backed off). Each step keeps the point where the ray meets the
        /// board on the anchor, so at a pull of 1 the target stays on the anchor however the view turns and closes in.
        /// False (the pose unchanged) when the ray never meets the board in front of the camera.
        /// </summary>
        internal static bool Pose(Vector3 camPos, Quaternion camRot, Vector3 ray, Vector3 target, float pull, float zoom,
            float spin, out Vector3 pos, out Quaternion rot)
        {
            pos = camPos;
            rot = camRot;
            if (!(ray.y < -1e-4f) || !(camPos.y > 0f) || !IsFinite(target)) return false;
            float t = -camPos.y / ray.y;
            Vector3 under = camPos + ray * t;
            Vector3 aim = under + new Vector3(target.x - under.x, 0f, target.z - under.z) * pull;
            aim.y = 0f;
            Vector3 moved = camPos + (aim - under);
            var turn = Quaternion.AngleAxis(spin, Vector3.up);
            Vector3 p = aim + turn * (moved - aim);
            Vector3 dir = turn * ray;
            pos = p + dir * (t * Mathf.Clamp(zoom, -0.6f, 0.9f));
            rot = turn * camRot;
            return true;
        }

        /// <summary>The world direction of the camera's ray through viewport point <paramref name="viewport"/> (0..1), from
        /// its rotation and projection (the projection may be shifted or squeezed: it is inverted, not assumed).</summary>
        internal static Vector3 Ray(Quaternion camRot, Matrix4x4 projection, Vector2 viewport)
        {
            var inv = projection.inverse;
            Vector4 h = inv * new Vector4(viewport.x * 2f - 1f, viewport.y * 2f - 1f, 1f, 1f);
            if (Mathf.Abs(h.w) < 1e-12f) return camRot * Vector3.forward;
            var c = new Vector3(h.x / h.w, h.y / h.w, h.z / h.w);
            // the view space looks down -z (StateView3D.WorldToCameraOf)
            return (camRot * new Vector3(c.x, c.y, -c.z)).normalized;
        }

        /// <summary>
        /// One step of a critically damped spring toward <paramref name="target"/> (the exact solution, so any step
        /// length is stable). A retarget midway keeps the value and its speed: the view never jerks when the keys step
        /// on before it has landed.
        /// </summary>
        internal static void Spring(ref float value, ref float velocity, float target, float omega, float dt)
        {
            if (!(dt > 0f)) return;
            float x = value - target;
            float e = Mathf.Exp(-omega * dt);
            float k = (velocity + omega * x) * dt;
            value = target + (x + k) * e;
            velocity = (velocity - omega * k) * e;
        }

        /// <summary>
        /// Where a spring at <paramref name="value"/> moving at <paramref name="velocity"/> comes to rest when it is let
        /// coast (<see cref="Spring"/> toward it keeps the speed it has and eases to a stop there, with no turn back).
        /// </summary>
        internal static float RestOf(float value, float velocity, float omega) =>
            omega > 0f ? value + velocity / omega : value;

        /// <summary>
        /// Lane B586: slows the game's continuous world-map orbit around the vertical axis through
        /// <paramref name="pivot"/> to <paramref name="speedScale"/> (0.5 = 50%). Tracks the raw camera's horizontal
        /// angle around <paramref name="pivot"/> and accumulates a counter-rotation of
        /// <c>-(1 - speedScale) * deltaYaw</c> while <paramref name="active"/> is true, ignoring camera cuts (&gt;= 30°).
        /// Applies the counter-rotation rigidly around the vertical axis so height, radius and pitch stay exact.
        /// </summary>
        internal static void StepSlowOrbit(
            Vector3 rawPos,
            Quaternion rawRot,
            Vector3 pivot,
            float speedScale,
            bool active,
            ref bool hasLastYaw,
            ref float lastRawYaw,
            ref float counterYaw,
            out Vector3 pos,
            out Quaternion rot)
        {
            float dx = rawPos.x - pivot.x, dz = rawPos.z - pivot.z;
            if (dx * dx + dz * dz > 1e-4f)
            {
                float rawYaw = Mathf.Atan2(dx, dz) * Mathf.Rad2Deg;
                if (!hasLastYaw)
                {
                    hasLastYaw = true;
                    lastRawYaw = rawYaw;
                }
                else
                {
                    float delta = Mathf.DeltaAngle(lastRawYaw, rawYaw);
                    lastRawYaw = rawYaw;
                    if (active && Mathf.Abs(delta) < 30f)
                    {
                        counterYaw = Mathf.Repeat(counterYaw - (1f - speedScale) * delta + 180f, 360f) - 180f;
                    }
                }
            }
            if (Mathf.Abs(counterYaw) < 1e-4f)
            {
                pos = rawPos;
                rot = rawRot;
                return;
            }
            var turn = Quaternion.AngleAxis(counterYaw, Vector3.up);
            var flatPivot = new Vector3(pivot.x, 0f, pivot.z);
            pos = flatPivot + turn * (rawPos - flatPivot);
            rot = turn * rawRot;
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }

    /// <summary>
    /// Lane B615 (the owner: "it's hard to select a location with the mouse when the map is spinning"): how fast the
    /// globe turns, as a share of the game's own orbit. The mouse moving over the map eases it from the idle speed
    /// (<see cref="AirshipUiCameraHop.OrbitSpeedScale"/>) nearly to a stop. It stays there while the pointer rests on a
    /// place, and for <see cref="HoldSeconds"/> after the last move, then eases back. Only the speed changes, never the
    /// angle, so no change of speed can jump the view.
    /// </summary>
    internal struct AirshipOrbitPace
    {
        /// <summary>The slowed speed: a tenth of the idle one. The globe still creeps, so it never looks frozen.</summary>
        internal const float Slow = 0.05f;
        /// <summary>How long the slow speed lasts after the pointer's last move over the map, or on a place.</summary>
        internal const float HoldSeconds = 10f;
        // rad/s of a critically damped spring: slowed in well under a second, back to idle over about three
        private const float SlowOmega = 7f, ResumeOmega = 2f;

        // 0 the idle speed, 1 the slowed one
        private float _slowed, _velocity;
        private float _hold;
        // the hold came from the mouse and no key has moved the cursor since: resting on a place renews it
        private bool _pointing;

        internal readonly float Scale =>
            AirshipUiCameraHop.OrbitSpeedScale + (Slow - AirshipUiCameraHop.OrbitSpeedScale) * _slowed;

        /// <summary>The pointer is over the map this frame. A move starts the hold; resting <paramref name="onPlace"/>
        /// only keeps one going, so a place drifting under a mouse nobody touches does not slow the globe.</summary>
        internal void Point(bool moved, bool onPlace)
        {
            if (moved) _pointing = true;
            else if (!onPlace || !_pointing) return;
            _hold = HoldSeconds;
        }

        /// <summary>The keys or the pad moved the cursor: a hold runs out from here, wherever the pointer was left.</summary>
        internal void KeysMove() => _pointing = false;

        /// <summary>At once to the idle speed (the screen shut).</summary>
        internal void Rest() => this = default;

        internal void Step(float dt)
        {
            if (_hold > 0f) _hold -= dt;
            bool slow = _hold > 0f;
            if (!slow)
            {
                _pointing = false;
                if (_slowed == 0f) return;
            }
            AirshipHopMath.Spring(ref _slowed, ref _velocity, slow ? 1f : 0f, slow ? SlowOmega : ResumeOmega, dt);
            if (!slow && Mathf.Abs(_slowed) < 1e-3f && Mathf.Abs(_velocity) < 1e-2f) _slowed = _velocity = 0f;
        }
    }

    /// <summary>
    /// The hop on the drawn camera. The screen aims it (<see cref="Aim"/>, <see cref="Release"/>); each frame it keeps the
    /// game's pose (<see cref="RawPos"/>, <see cref="RawRot"/>), steps its springs on the screen's clock and puts the
    /// offset on. While the game's camera is not drawn (a close-up, an own camera mode), off the NavMap room, or at rest,
    /// nothing is put on.
    /// </summary>
    [DefaultExecutionOrder(110)]
    internal sealed class AirshipUiCameraHop : MonoBehaviour
    {
        internal static AirshipUiCameraHop? Instance { get; private set; }

        /// <summary>The hop, made on first use and kept for the run (one small component; at rest it does nothing).</summary>
        internal static AirshipUiCameraHop Ensure()
        {
            if (Instance != null) return Instance;
            var go = new GameObject("Airship UI camera hop");
            if (Application.isPlaying) DontDestroyOnLoad(go);
            return go.AddComponent<AirshipUiCameraHop>();
        }

        /// <summary>The view moves with the airship screen's cursor; --airship-ui-camera=off keeps the game's own view.</summary>
        internal static bool Enabled =>
            !string.Equals(GameSettings.Arg("airship-ui-camera")?.Trim(), "off", StringComparison.OrdinalIgnoreCase);

        /// <summary>The screen's clock (a self-test steps it); unscaled real time when null.</summary>
        public Func<float>? Clock;
        private float Now => Clock?.Invoke() ?? Time.unscaledTime;

        // how fast each part settles (rad/s of a critically damped spring: about 6.6/omega seconds to 1%)
        internal const float TravelOmega = 6.5f, CloseOmega = 5.5f, SpinOmega = 4.5f, LiftOmega = 7f;
        /// <summary>Lane B586: world-map idle globe rotation speed while Glass/Minimal is shown (50% of the game's).</summary>
        internal const float OrbitSpeedScale = 0.5f;
        /// <summary>How far the view backs off while it travels between places (a share of its distance), at a uv
        /// distance of <see cref="LiftFar"/> or more still to go.</summary>
        internal const float Lift = 0.12f, LiftFar = 0.2f;

        private struct Part
        {
            public float Value, Velocity, Target;
            public void Step(float omega, float dt) => AirshipHopMath.Spring(ref Value, ref Velocity, Target, omega, dt);
            public void Snap(float v) { Value = Target = v; Velocity = 0f; }
            public void Coast(float omega) => Target = AirshipHopMath.RestOf(Value, Velocity, omega);
            public bool Settled => Mathf.Abs(Value - Target) < 1e-4f && Mathf.Abs(Velocity) < 1e-3f;
        }

        // the place held (board uv), the screen point it is held at (panel units), and how far the view goes there
        private Part _u, _v, _ax, _ay, _pull, _zoom, _spin, _lift;
        private bool _aimed, _held;
        private bool _orbitSlowActive, _hasLastOrbitYaw;
        private float _lastOrbitYaw, _orbitCounterYaw, _orbitCounterVel;
        private float _lastNow = float.NaN;

        private AirshipOrbitPace _pace;

        /// <summary>The globe's speed now, as a share of the game's own orbit.</summary>
        internal float OrbitScale => _pace.Scale;

        /// <summary>The angle the globe is drawn at (degrees): the game's orbit and the counter-rotation on it.</summary>
        internal float OrbitDrawnYaw => _lastOrbitYaw + _orbitCounterYaw;

        /// <summary>The game's own angle for it (degrees).</summary>
        internal float OrbitRawYaw => _lastOrbitYaw;

        /// <inheritdoc cref="AirshipOrbitPace.Point"/>
        internal void PointOverMap(bool moved, bool onPlace) => _pace.Point(moved, onPlace);

        /// <inheritdoc cref="AirshipOrbitPace.KeysMove"/>
        internal void KeysMove() => _pace.KeysMove();

        /// <summary>Current counter-rotation applied to slow the idle globe orbit (degrees; 0 when at rest).</summary>
        internal float OrbitCounterYaw => _orbitCounterYaw;

        /// <summary>The game's pose for the drawn camera as StateView3D left it on the last frame it ran (before the
        /// offset).</summary>
        internal bool HasRaw { get; private set; }
        internal Vector3 RawPos { get; private set; }
        internal Quaternion RawRot { get; private set; } = Quaternion.identity;
        /// <summary>Frames the offset was put on (the self-test's check that the view moved).</summary>
        internal int Applied { get; private set; }

        private Vector3 _appliedPos;
        private Quaternion _appliedRot;
        private bool _applied;

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Holds board point <paramref name="uv"/> at screen point <paramref name="anchor"/> (panel units at 1080 lines):
        /// <paramref name="pull"/> of the way there, <paramref name="zoom"/> in and <paramref name="spin"/> degrees round.
        /// The first aim after a rest puts the point and the anchor in place at once (the view still eases in from the
        /// game's own); later ones glide them.
        /// </summary>
        internal void Aim(Vector2 uv, Vector2 anchor, float pull, float zoom, float spin)
        {
            if (!_aimed)
            {
                _u.Snap(uv.x);
                _v.Snap(uv.y);
                _ax.Snap(anchor.x);
                _ay.Snap(anchor.y);
            }
            _u.Target = uv.x;
            _v.Target = uv.y;
            _ax.Target = anchor.x;
            _ay.Target = anchor.y;
            _pull.Target = pull;
            _zoom.Target = zoom;
            _spin.Target = spin;
            _aimed = true;
            _held = false;
        }

        /// <summary>
        /// The view eases to a stop where it is going now (a pointer came to rest on something: what it points at stays
        /// under it, give or take the last few pixels of the glide). The next <see cref="Aim"/> or <see cref="Release"/>
        /// moves it again.
        /// </summary>
        internal void Hold()
        {
            if (!_aimed) return;
            _u.Coast(TravelOmega);
            _v.Coast(TravelOmega);
            _ax.Coast(TravelOmega);
            _ay.Coast(TravelOmega);
            _pull.Coast(CloseOmega);
            _zoom.Coast(CloseOmega);
            _spin.Coast(SpinOmega);
            _lift.Coast(LiftOmega);
            _held = true;
        }

        /// <summary>Turns the slowed globe orbit (<see cref="AirshipOrbitPace"/>) on or off with our Glass/Minimal screen.</summary>
        internal void SetOrbitSlow(bool active)
        {
            _orbitSlowActive = active;
            if (active) _orbitCounterVel = 0f;
        }

        /// <summary>The hop eases off (a choice was let go); the globe keeps the angle and the speed it has.</summary>
        internal void LetGo()
        {
            _pull.Target = 0f;
            _zoom.Target = 0f;
            _spin.Target = 0f;
            _held = false;
        }

        /// <summary>Back to the game's own view, eased (the screen closed).</summary>
        internal void Release()
        {
            LetGo();
            _orbitSlowActive = false;
        }

        /// <summary>At once to the game's own view (the room changed, a self-test's fresh start).</summary>
        internal void Rest()
        {
            _pull.Snap(0f);
            _zoom.Snap(0f);
            _spin.Snap(0f);
            _lift.Snap(0f);
            _aimed = false;
            _held = false;
            _orbitSlowActive = false;
            _hasLastOrbitYaw = false;
            _orbitCounterYaw = 0f;
            _orbitCounterVel = 0f;
            _pace.Rest();
        }

        /// <summary>Every part at its target (the view holds still over the game's camera).</summary>
        internal bool Settled => _u.Settled && _v.Settled && _ax.Settled && _ay.Settled && _pull.Settled && _zoom.Settled
            && _spin.Settled && _lift.Settled;

        /// <summary>Nothing to put on for the hop itself: released and settled, or never aimed.</summary>
        internal bool AtRest => !_aimed || (_pull.Target == 0f && _zoom.Target == 0f && _spin.Target == 0f && Settled);

        /// <summary>True when neither the hop nor the slowed-orbit counter-rotation has any offset to apply.</summary>
        internal bool OrbitAtRest => !_orbitSlowActive && Mathf.Abs(_orbitCounterYaw) < 1e-4f && Mathf.Abs(_orbitCounterVel) < 1e-3f;

        /// <summary>The springs to <paramref name="now"/> on the screen's clock (the step is capped: a stall does not
        /// fling the view).</summary>
        internal void Advance(float now)
        {
            float dt = float.IsNaN(_lastNow) ? 0f : Mathf.Clamp(now - _lastNow, 0f, 0.1f);
            _lastNow = now;
            if (dt <= 0f) return;
            // a held view keeps the lift it coasts to (dropping it would zoom the view under a resting pointer)
            if (!_held)
            {
                float far = new Vector2(_u.Target - _u.Value, _v.Target - _v.Value).magnitude;
                _lift.Target = _aimed && _pull.Target > 0f ? Lift * Mathf.Clamp01(far / LiftFar) : 0f;
            }
            _u.Step(TravelOmega, dt);
            _v.Step(TravelOmega, dt);
            _ax.Step(TravelOmega, dt);
            _ay.Step(TravelOmega, dt);
            _pull.Step(CloseOmega, dt);
            _zoom.Step(CloseOmega, dt);
            _spin.Step(SpinOmega, dt);
            _lift.Step(LiftOmega, dt);
            // here, not in Release: a look switch releases and takes the view again within a frame, at the same speed
            if (_orbitSlowActive) _pace.Step(dt);
            else _pace.Rest();
            // When our screen closes (Release), ease the orbit counter-rotation back to 0 so the game's own look and
            // its 2D map overlay arrows line up with the 3D globe again instead of keeping a permanent yaw offset.
            if (!_orbitSlowActive && (Mathf.Abs(_orbitCounterYaw) > 0f || Mathf.Abs(_orbitCounterVel) > 0f))
            {
                AirshipHopMath.Spring(ref _orbitCounterYaw, ref _orbitCounterVel, 0f, SpinOmega, dt);
                if (Mathf.Abs(_orbitCounterYaw) < 1e-3f && Mathf.Abs(_orbitCounterVel) < 1e-2f)
                {
                    _orbitCounterYaw = 0f;
                    _orbitCounterVel = 0f;
                }
            }
        }

        /// <summary>Steps the idle-orbit slowdown against <paramref name="rawPos"/>/<paramref name="rawRot"/> around
        /// <paramref name="pivot"/>. Returns false when no counter-rotation is applied (game camera untouched).</summary>
        internal bool ApplySlowOrbit(Vector3 rawPos, Quaternion rawRot, Vector3 pivot, out Vector3 pos, out Quaternion rot)
        {
            AirshipHopMath.StepSlowOrbit(rawPos, rawRot, pivot, _pace.Scale, _orbitSlowActive,
                ref _hasLastOrbitYaw, ref _lastOrbitYaw, ref _orbitCounterYaw, out pos, out rot);
            return Mathf.Abs(_orbitCounterYaw) >= 1e-4f;
        }

        /// <summary>
        /// The drawn camera's pose for the game's pose (<paramref name="rawPos"/>, <paramref name="rawRot"/>,
        /// <paramref name="projection"/>, viewport <paramref name="rect"/>) on a panel of <paramref name="panel"/>
        /// units; false when no offset applies.
        /// </summary>
        internal bool Pose(Vector3 rawPos, Quaternion rawRot, Matrix4x4 projection, Rect rect, Vector2 panel,
            out Vector3 pos, out Quaternion rot)
        {
            pos = rawPos;
            rot = rawRot;
            if (AtRest || !(panel.x > 0f) || !(panel.y > 0f) || !(rect.width > 0f) || !(rect.height > 0f)) return false;
            float pull = _pull.Value, zoom = _zoom.Value - _lift.Value, spin = _spin.Value;
            if (Mathf.Abs(pull) < 1e-5f && Mathf.Abs(zoom) < 1e-5f && Mathf.Abs(spin) < 1e-4f) return false;
            var vp = new Vector2((_ax.Value / panel.x - rect.x) / rect.width, (1f - _ay.Value / panel.y - rect.y) / rect.height);
            Vector3 ray = AirshipHopMath.Ray(rawRot, projection, vp);
            float size = AirshipMapMath.BoardSize;
            var target = new Vector3(_u.Value * size, 0f, _v.Value * size - size);
            return AirshipHopMath.Pose(rawPos, rawRot, ray, target, pull, zoom, spin, out pos, out rot);
        }

        /// <summary>The hop may move the drawn camera now: the game's camera is drawn and the NavMap room is settled.</summary>
        internal static bool Allowed(Snapshot? s) => StateView3D.IsGameCameraActive && s != null
            && s.World.Map == AirshipMapData.NavMapRoom && !s.World.MapChange && !s.World.SceneLoading;

        private static Vector2 PanelSize => new Vector2(1080f * Screen.width / Mathf.Max(1, Screen.height), 1080f);

        private void LateUpdate()
        {
            Advance(Now);
            var cam = StateView3D.ClassicCamera;
            if (cam == null) { HasRaw = false; _applied = false; return; }
            var t = cam.transform;
            // StateView3D poses the camera on every frame it has the game's camera; on a frame it did not, the camera
            // still stands where the offset put it, and the game's pose is the one kept
            if (!(_applied && t.position == _appliedPos && t.rotation == _appliedRot))
            {
                RawPos = t.position;
                RawRot = t.rotation;
            }
            HasRaw = true;
            _applied = false;
            var s = GameHost.Instance?.View.Current;
            // off the NavMap room the board's points mean nothing: no ease from them into another room's camera
            if (s != null && s.World.Map != AirshipMapData.NavMapRoom) { if (_aimed || _hasLastOrbitYaw || _orbitCounterYaw != 0f) Rest(); return; }
            if (!Allowed(s)) return;
            Vector3 pivot = s != null && s.Camera.Valid
                ? GameStateView.FieldPoint(s.Camera.Target)
                : new Vector3(AirshipMapMath.BoardSize * 0.5f, 0f, -AirshipMapMath.BoardSize * 0.5f);
            bool orbited = ApplySlowOrbit(RawPos, RawRot, pivot, out var basePos, out var baseRot);
            Rect rect = cam.targetTexture != null ? new Rect(0f, 0f, 1f, 1f) : cam.rect;
            bool hopped = Pose(basePos, baseRot, cam.projectionMatrix, rect, PanelSize, out var pos, out var rot);
            if (!hopped && !orbited) return;
            if (!hopped) { pos = basePos; rot = baseRot; }
            t.SetPositionAndRotation(pos, rot);
            _appliedPos = t.position;
            _appliedRot = t.rotation;
            _applied = true;
            Applied++;
        }
    }
}
