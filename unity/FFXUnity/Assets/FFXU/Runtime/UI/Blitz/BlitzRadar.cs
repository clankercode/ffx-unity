// FFXU (lane B154, blitz-ui; lane B175, blitz-radar-2): the whole-pool radar drawn beside the game's own blitzball HUD.
#nullable enable
using System;
using System.Globalization;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Blitz
{
    /// <summary>
    /// A top-down view of the whole sphere pool while a blitzball match runs: rotated so the opponents' goal is always on
    /// the left edge and ours on the right, with coloured goal bars on both edges, the player's team in blue, the opponents
    /// in orange, keepers as squares, heading arrows, the ball, and a ring on the holder; a swimmer the game has
    /// asleep keeps his marker, darkened (lane B362); over the top corners sit the
    /// score and the half's clock. The game's own radar shows only the holder's surroundings; this shows where everyone
    /// is. It reads the native match record (<see cref="BlitzState"/>) once per game update and only while the event is a
    /// <c>bltz</c> event, so outside a match it costs one string test a frame and draws nothing. It never takes input
    /// (picking off) and never acts.
    /// </summary>
    internal sealed class BlitzRadar
    {
        /// <summary>Field swimmers and keepers by slot: workers 2-6 and 10-14 swim, 7 and 15 keep (the findings' roles).</summary>
        internal static bool Drawn(int slot) => (slot >= 0 && slot <= 5) || (slot >= 8 && slot <= 13);
        internal static bool Keeper(int slot) => slot == 5 || slot == 13;

        /// <summary>Our keeper slot (5 when controlling Team A, 13 when controlling Team B).</summary>
        internal static int OurKeeperSlot(bool playerIsTeamB = false) => playerIsTeamB ? 13 : 5;
        /// <summary>Opponents' keeper slot (13 when controlling Team A, 5 when controlling Team B).</summary>
        internal static int TheirKeeperSlot(bool playerIsTeamB = false) => playerIsTeamB ? 5 : 13;

        /// <summary>
        /// Whether <paramref name="slot"/> belongs to the player's team. In the Luca tutorial (<c>bltz0005</c>), slots 0-4
        /// are our swimmers and slot 5 (worker 7 at z +580, yaw 3pi/2) is the target keeper we shoot at.
        /// </summary>
        internal static bool IsOurs(int slot, bool tutorial, bool playerIsTeamB = false)
        {
            if (tutorial) return !Keeper(slot) && slot < BlitzState.TeamSize;
            return playerIsTeamB ? slot >= BlitzState.TeamSize : slot < BlitzState.TeamSize;
        }

        /// <summary>
        /// Default ground-plane attack direction (from our goal toward the opponents' goal): game +z, matching
        /// <c>bltz0000</c>/<c>bltz0002</c> (worker 7 at z -580, worker 15 at z +580), <c>bltz0005</c> (target keeper
        /// worker 7 at z +580), and the game's own guide-map rotation (<c>AtelGetGuideMapAngEx</c> = +pi/2).
        /// </summary>
        internal static readonly Vector2 DefaultAttack = new Vector2(0f, 1f);
        /// <summary>Minimum separation (in game units) between keepers or from the origin to accept a goal axis.</summary>
        internal const float MinGoalSpan = 10f;
        /// <summary>Inset from the plot's square edge to the pool circle rim, leaving room for the goal bars.</summary>
        internal const float PlotInset = 5.5f;
        /// <summary>Half-angle (radians) of each goal bar along the pool rim (~16 deg, 32 deg total mouth).</summary>
        internal const float GoalBarHalfArc = 0.28f;

        // Layout constants (lane B175): ~1.5x old radar (target 27% width, max 400 px), clamped inside the vertical
        // safe band between the top-right stat rows (up to 5 rows ending at ~33.6% of the 16:9 frame) and the
        // bottom-right TIME/score box (starting at ~77.6% of the 16:9 frame).
        internal const float TargetWidthShare = 0.27f;
        internal const float MinBoxSize = 200f;
        internal const float MaxBoxSize = 400f;
        internal const float RightMarginShare = 0.015f;
        internal const float SafeBandTopShare = 0.340f;
        internal const float SafeBandBottomShare = 0.770f;

        private static readonly Color32 Ours = new Color32(96, 176, 255, 255);
        private static readonly Color32 Theirs = new Color32(255, 150, 72, 255);
        private static readonly Color32 BallColour = new Color32(255, 255, 255, 255);
        private static readonly Color32 HolderRing = new Color32(255, 226, 92, 255);
        /// <summary>Lane B180: the swimmer the game's pass cursor is on, while "Pass to:" is open.</summary>
        private static readonly Color32 PassRing = new Color32(120, 255, 170, 255);
        private static readonly Color32 PoolEdge = new Color32(170, 220, 255, 150);
        internal static readonly Color32 PoolFill = new Color32(20, 60, 110, 90);
        /// <summary>Lane B368: faint inner rim wedge and pointer tick showing Manual B's camera-forward "Up" direction.</summary>
        private static readonly Color32 ManualBWedgeFill = new Color32(220, 240, 255, 48);
        private static readonly Color32 ManualBTickFill = new Color32(232, 246, 255, 195);
        /// <summary>Half-angle (radians) of the Manual B camera-forward rim wedge (~14 deg, ~28 deg total).</summary>
        internal const float ManualBWedgeHalfArc = 0.24f;
        // Lane B368: cached mode badge strings (0 Auto, 1 Manual A, 2 Manual B) — zero per-frame allocation.
        private static readonly string[] ModeLabels = { "Auto", "Manual A", "Manual B" };

        /// <summary>Lane B368: cached display label for <see cref="BlitzState.Movement"/>, empty for unknown values.</summary>
        internal static string ModeText(byte movement) =>
            movement < ModeLabels.Length ? ModeLabels[movement] : "";

        /// <summary>
        /// Lane B368: camera ground-plane forward yaw (radians, <c>atan2(target.z - eye.z, target.x - eye.x)</c>,
        /// matching <c>Sg_CameraGetYaw</c> and <see cref="BlitzState.Yaw"/>), or <c>float.NaN</c> when degenerate.
        /// </summary>
        internal static float CameraFlatYaw(Vector3 eye, Vector3 target)
        {
            float dx = target.x - eye.x, dz = target.z - eye.z;
            if (dx * dx + dz * dz < 1e-6f || float.IsNaN(dx + dz) || float.IsInfinity(dx + dz)) return float.NaN;
            return Mathf.Atan2(dz, dx);
        }

        /// <summary>
        /// Lane B368: whether the Manual B camera-forward rim cue is drawn (only in Manual B, not the tutorial,
        /// with a finite camera yaw).
        /// </summary>
        internal static bool ShowManualBCue(BlitzState? state) =>
            state != null && state.Active && !state.Tutorial && state.Movement == BlitzState.MovementManualB && state.HasCameraYaw;

        /// <summary>
        /// Lane B368: unit direction on the radar plot (UIElements space: +x right, +y down) where pressing Up steers
        /// in Manual B for a given game camera yaw (radians) and pool attack axis.
        /// </summary>
        internal static Vector2 ManualBForwardDir(float cameraYaw, Vector2 attack)
        {
            if (float.IsNaN(cameraYaw) || float.IsInfinity(cameraYaw)) return Vector2.zero;
            var h = FFXU.Runtime.Cameras.CameraMath.HeadingDirection(cameraYaw);
            return ScreenHeading(h.x, h.y, attack);
        }

        /// <summary>
        /// Lane B368: Manual B's "Up" rim angle in UIElements screen space (radians, <c>atan2(screenY, screenX)</c>:
        /// right = 0, down = +pi/2, left = pi, up = -pi/2), or <c>float.NaN</c> when <paramref name="cameraYaw"/> is not finite.
        /// </summary>
        internal static float ManualBForwardAngle(float cameraYaw, Vector2 attack)
        {
            var d = ManualBForwardDir(cameraYaw, attack);
            return d.sqrMagnitude > 1e-8f ? Mathf.Atan2(d.y, d.x) : float.NaN;
        }

        /// <summary>
        /// A sleeping swimmer's marker (lane B362): his team's colour at this share of its channels, the same dot or
        /// square and heading arrow. Darker than an awake marker (about a third of its light) and still readable on
        /// the pool (3.6:1 or better in both team colours); the same in both looks, as the team colours are.
        /// </summary>
        internal const float AsleepShade = 0.65f;

        /// <summary>
        /// The fill of a swimmer's marker, his heading arrow included: <see cref="Ours"/> for a swimmer of ours (slots
        /// 0-7), <see cref="Theirs"/> for one of theirs (8-15), dimmed while the game has him asleep
        /// (<see cref="BlitzState.Asleep"/>).
        /// </summary>
        internal static Color32 MarkerColour(bool ours, bool asleep)
        {
            var c = ours ? Ours : Theirs;
            if (!asleep) return c;
            return new Color32((byte)(c.r * AsleepShade), (byte)(c.g * AsleepShade), (byte)(c.b * AsleepShade), c.a);
        }

        private readonly VisualElement _parent, _box, _plot;
        private readonly Label _score, _clock, _mode;
        private readonly byte[] _buffer = new byte[BlitzState.WireBytes];
        private readonly byte[] _scorersBuffer = new byte[BlitzScorers.WireBytes];
        private readonly byte[] _techMenuBuffer = new byte[BlitzTechMenuState.WireBytes];
        internal readonly BlitzState State = new BlitzState();
        internal readonly BlitzScorers Scorers = new BlitzScorers();
        internal readonly BlitzTechMenuState TechMenu = new BlitzTechMenuState();
        private bool _shown;
        private uint _lastUpdate = uint.MaxValue;
        private int _scoreKey = -1, _clockKey = -1, _modeKey = -1;
        private Vector2 _layoutParentSize;
        // the pool's extent on the ground plane: the whole sphere from the start, grown if a swimmer goes past it
        internal PoolBounds Bounds;
        // unit vector on the ground plane (game X/Z) from our goal toward the opponents' goal; mapped to plot left (-x)
        internal Vector2 Attack = DefaultAttack;
        // whether the player controls Team B (slots 8-15); single-player FFX hard-wires Team A (slots 0-7)
        internal bool PlayerIsTeamB;

        /// <summary>
        /// Lane B362, self-tests: slots the radar draws as asleep whatever the game says (the direct-state drill, so a
        /// run needn't land a sleep tech): their status and ticks are written into FFXU's own copy of the record before
        /// it is decoded, never into the game's memory. Null otherwise.
        /// </summary>
        internal int[]? AsleepForTest;
        /// <summary>
        /// Lane B389 review, self-tests: mutates FFXU's local copy of the Set Techs wire record before decoding (e.g.
        /// to render a 5-slot player layout live), never writing guest memory. Null otherwise.
        /// </summary>
        internal Action<byte[]>? TechMenuOverrideForTest;
        // each swimmer's direction of travel, from its moves between game updates (when the game's facing is unknown)
        internal readonly HeadingTracker Headings = new HeadingTracker();
        // lane B180: each swimmer's facing as the game holds it, turned smoothly between updates
        internal readonly FacingSmoother Facings = new FacingSmoother();

        /// <summary>
        /// Lane B180: each swimmer's arrow from the game's own facing (its actor yaw, read every update), turned toward
        /// it a little every drawn frame so the arrow never steps at the game's 30 Hz and never lags it by more than a
        /// few frames. Before, the arrows came from the moves between updates (<see cref="HeadingTracker"/>): a swimmer
        /// who turned in place (the kickoff line-up, a passer turning to his mate) kept the old arrow until he swam.
        /// </summary>
        internal sealed class FacingSmoother
        {
            /// <summary>The share of the remaining turn closed each second (exponential: ~95% in 0.1 s).</summary>
            internal const float Rate = 30f;
            /// <summary>Below this (radians) the arrow sits on the game's facing and no more frames are drawn for it.</summary>
            internal const float Settled = 0.002f;
            private readonly float[] _target = new float[BlitzState.Slots], _shown = new float[BlitzState.Slots];
            private readonly bool[] _has = new bool[BlitzState.Slots];

            internal void Reset() => Array.Clear(_has, 0, _has.Length);

            /// <summary>The game's facing this update; the first one is shown at once (no swing in from nowhere).</summary>
            internal void Track(int slot, float yaw)
            {
                if ((uint)slot >= BlitzState.Slots || float.IsNaN(yaw) || float.IsInfinity(yaw)) return;
                _target[slot] = yaw;
                if (!_has[slot]) { _shown[slot] = yaw; _has[slot] = true; }
            }

            internal void Forget(int slot) { if ((uint)slot < BlitzState.Slots) _has[slot] = false; }

            /// <summary>Turns every arrow toward its facing by <paramref name="dt"/> seconds; true while one still moves.</summary>
            internal bool Step(float dt)
            {
                if (!(dt > 0f)) return false;
                float k = 1f - (float)Math.Exp(-Rate * Math.Min(dt, 0.25f));
                bool moving = false;
                for (int i = 0; i < BlitzState.Slots; i++)
                {
                    if (!_has[i]) continue;
                    float d = Mathf.DeltaAngle(_shown[i] * Mathf.Rad2Deg, _target[i] * Mathf.Rad2Deg) * Mathf.Deg2Rad;
                    if (Math.Abs(d) < Settled) { if (_shown[i] != _target[i]) { _shown[i] = _target[i]; moving = true; } continue; }
                    _shown[i] += d * k;
                    moving = true;
                }
                return moving;
            }

            /// <summary>The drawn facing as a ground-plane unit heading (game x, z), false when the game gave none.</summary>
            internal bool Heading(int slot, out float dx, out float dz)
            {
                bool has = (uint)slot < BlitzState.Slots && _has[slot];
                var h = has ? FFXU.Runtime.Cameras.CameraMath.HeadingDirection(_shown[slot]) : Vector2.zero;
                dx = h.x; dz = h.y;
                return has;
            }

            internal float Shown(int slot) => (uint)slot < BlitzState.Slots ? _shown[slot] : 0f;
        }

        /// <summary>
        /// Which way each swimmer is going: the direction of its last move on the ground plane (X/Z) of at least
        /// <see cref="MinStep"/> units. A swimmer holding still (the game pauses everyone while a menu is up) keeps the
        /// heading it had, so the arrows don't flicker away at each play menu.
        /// </summary>
        internal sealed class HeadingTracker
        {
            internal const float MinStep = 2f;
            private readonly float[] _lastX = new float[BlitzState.Slots], _lastZ = new float[BlitzState.Slots];
            private readonly float[] _dirX = new float[BlitzState.Slots], _dirZ = new float[BlitzState.Slots];
            private readonly bool[] _seen = new bool[BlitzState.Slots], _has = new bool[BlitzState.Slots];

            internal void Reset()
            {
                Array.Clear(_seen, 0, _seen.Length);
                Array.Clear(_has, 0, _has.Length);
            }

            internal void Track(int slot, float x, float z)
            {
                if ((uint)slot >= BlitzState.Slots || float.IsNaN(x + z) || float.IsInfinity(x + z)) return;
                if (_seen[slot])
                {
                    float dx = x - _lastX[slot], dz = z - _lastZ[slot];
                    float len = (float)Math.Sqrt(dx * dx + dz * dz);
                    if (len < MinStep) return; // still: keep the heading and the point it is measured from
                    _dirX[slot] = dx / len; _dirZ[slot] = dz / len; _has[slot] = true;
                }
                _lastX[slot] = x; _lastZ[slot] = z; _seen[slot] = true;
            }

            /// <summary>The unit heading on the ground plane, false until the swimmer has moved.</summary>
            internal bool Heading(int slot, out float dx, out float dz)
            {
                bool has = (uint)slot < BlitzState.Slots && _has[slot];
                dx = has ? _dirX[slot] : 0f; dz = has ? _dirZ[slot] : 0f;
                return has;
            }
        }

        internal BlitzRadar(VisualElement parent)
        {
            _parent = parent;
            _box = new VisualElement { name = "blitz-radar", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("blitz-radar");
            parent.Add(_box);
            _plot = new VisualElement { name = "blitz-radar-plot", pickingMode = PickingMode.Ignore };
            _plot.AddToClassList("blitz-radar-plot");
            _plot.generateVisualContent += Draw;
            _box.Add(_plot);
            // score & clock sit in the empty top corners above the circle so the full vertical gap goes to the pool
            var head = new VisualElement { name = "blitz-radar-head", pickingMode = PickingMode.Ignore };
            head.AddToClassList("blitz-radar-head");
            _box.Add(head);
            _score = Ui.Label(head, "blitz-radar-score");
            _score.enableRichText = true; // each number in its team's colour
            _clock = Ui.Label(head, "blitz-radar-clock");
            // lane B368: movement mode badge in the empty bottom-left corner outside the pool circle
            var foot = new VisualElement { name = "blitz-radar-foot", pickingMode = PickingMode.Ignore };
            foot.AddToClassList("blitz-radar-foot");
            _box.Add(foot);
            _mode = Ui.Label(foot, "blitz-radar-mode");
            Ui.Show(_mode, false);
            _parent.RegisterCallback<GeometryChangedEvent>(e => ApplyLayout(e.newRect.size));
            Ui.Show(_box, false);
        }

        internal string ModeLabelTextForTest => _mode.text;
        internal bool ModeLabelShownForTest => _mode.style.display != DisplayStyle.None;
        internal void RefreshLabelsForTest() => UpdateLabels();

        /// <summary>The self-test's cost hook: Stopwatch ticks spent in <see cref="Render"/> and the plot's drawing.</summary>
        internal static Action<long>? RenderCost;

        internal bool Shown => _shown;

        /// <summary>For the checks: how many swimmers the radar has a place for this update.</summary>
        internal int PlayersForTest()
        {
            if (!State.Active) return 0;
            int n = 0;
            for (int i = 0; i < BlitzState.Slots; i++) if (Drawn(i) && State.HasSlot(i)) n++;
            return n;
        }
        internal VisualElement Box => _box;

        /// <summary>
        /// Places the square radar box (~1.5x larger: target 27% of the panel width, max 400 px) on the right side,
        /// clamped inside the vertical band between the top-right stat boxes and bottom-right TIME/score box of the
        /// 16:9 game HUD frame so it stays clear of both at 16:9, 21:9, 4:3 and 1440p.
        /// </summary>
        internal static Rect ComputeLayout(Vector2 panelSize)
        {
            if (!(panelSize.x > 0f) || !(panelSize.y > 0f) || float.IsNaN(panelSize.x + panelSize.y))
                return new Rect(0f, 0f, MinBoxSize, MinBoxSize);
            var frame = MessageView.DesignFrame(panelSize);
            float margin = Mathf.Max(12f, panelSize.x * RightMarginShare);
            float target = Mathf.Clamp(panelSize.x * TargetWidthShare, MinBoxSize, MaxBoxSize);
            float rightEdge = panelSize.x - margin;
            bool clearOfGameHud = rightEdge - target >= frame.xMax + 8f;
            float side, top;
            if (clearOfGameHud)
            {
                side = Mathf.Min(target, Mathf.Max(MinBoxSize, panelSize.y - 2f * margin));
                top = (panelSize.y - side) * 0.5f;
            }
            else
            {
                float bandTop = frame.y + frame.height * SafeBandTopShare;
                float bandBottom = frame.y + frame.height * SafeBandBottomShare;
                float bandHeight = Mathf.Max(120f, bandBottom - bandTop);
                side = Mathf.Min(target, bandHeight);
                top = bandTop + (bandHeight - side) * 0.5f;
            }
            float left = Mathf.Max(margin, rightEdge - side);
            return new Rect(left, top, side, side);
        }

        private void ApplyLayout(Vector2 panelSize)
        {
            if (!(panelSize.x > 0f) || !(panelSize.y > 0f)) return;
            if (Mathf.Abs(panelSize.x - _layoutParentSize.x) < 0.5f
                && Mathf.Abs(panelSize.y - _layoutParentSize.y) < 0.5f) return;
            _layoutParentSize = panelSize;
            var rect = ComputeLayout(panelSize);
            _box.style.right = StyleKeyword.Auto;
            _box.style.left = rect.x;
            _box.style.top = rect.y;
            _box.style.width = rect.width;
            _box.style.height = rect.height;
            _plot.MarkDirtyRepaint();
        }

        /// <summary>
        /// Ground-plane unit attack vector (from our goal toward the opponents' goal) derived from the keepers' own
        /// positions in <paramref name="state"/>: slots 5 and 13 in a full match (swapped automatically if teams swap
        /// ends at halftime or if <paramref name="playerIsTeamB"/> is true), and target keeper slot 5 in the tutorial.
        /// Keeps <paramref name="fallback"/> when keepers are not yet placed (e.g. at origin during init). The result is
        /// snapped to the nearest pool axis (the goals sit on the game's z axis, x = 0, in every <c>bltz</c> script), so a
        /// keeper who swims out of his goal to block a shot never tilts the plot.
        /// </summary>
        internal static Vector2 ResolveAttack(BlitzState state, Vector2 fallback, bool playerIsTeamB = false) =>
            SnapToAxis(ResolveRawAttack(state, fallback, playerIsTeamB));

        /// <summary>The nearest of game +x, -x, +z, -z to <paramref name="a"/> (a unit vector).</summary>
        internal static Vector2 SnapToAxis(Vector2 a) =>
            Math.Abs(a.x) > Math.Abs(a.y)
                ? new Vector2(a.x < 0f ? -1f : 1f, 0f)
                : new Vector2(0f, a.y < 0f ? -1f : 1f);

        private static Vector2 ResolveRawAttack(BlitzState state, Vector2 fallback, bool playerIsTeamB)
        {
            var safeFallback = NormalizeAttack(fallback);
            if (state == null || !state.Active) return safeFallback;
            if (state.Tutorial)
            {
                if (state.HasSlot(5) && TryUnit(state.X[5], state.Z[5], MinGoalSpan, out var tut)) return tut;
                return safeFallback;
            }
            int ourK = OurKeeperSlot(playerIsTeamB);
            int theirK = TheirKeeperSlot(playerIsTeamB);
            bool hasOur = state.HasSlot(ourK) && IsFinite(state.X[ourK], state.Z[ourK]);
            bool hasTheir = state.HasSlot(theirK) && IsFinite(state.X[theirK], state.Z[theirK]);
            if (hasOur && hasTheir)
            {
                if (TryUnit(state.X[theirK] - state.X[ourK], state.Z[theirK] - state.Z[ourK], MinGoalSpan, out var both))
                    return both;
                return safeFallback;
            }
            if (hasTheir && TryUnit(state.X[theirK], state.Z[theirK], MinGoalSpan, out var fromTheir))
                return fromTheir;
            if (hasOur && TryUnit(-state.X[ourK], -state.Z[ourK], MinGoalSpan, out var fromOur))
                return fromOur;
            return safeFallback;
        }

        private static bool IsFinite(float x, float z) => !float.IsNaN(x + z) && !float.IsInfinity(x + z);

        private static bool TryUnit(float dx, float dz, float minLength, out Vector2 unit)
        {
            if (!IsFinite(dx, dz)) { unit = DefaultAttack; return false; }
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < minLength) { unit = DefaultAttack; return false; }
            unit = new Vector2(dx / len, dz / len);
            return true;
        }

        private static Vector2 NormalizeAttack(Vector2 attack) =>
            TryUnit(attack.x, attack.y, 1e-5f, out var unit) ? unit : DefaultAttack;

        /// <summary>Once per new game update (<see cref="Ui"/>'s render pass).</summary>
        internal void Render(Snapshot s, FfxGame game, bool blocked)
        {
            if (RenderCost is { } cost)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                RenderNow(s, game, blocked);
                cost(System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            }
            else RenderNow(s, game, blocked);
        }

        private void RenderNow(Snapshot s, FfxGame game, bool blocked)
        {
            bool match = !s.World.Battle && MessageView.IsBlitzEvent(s.World.Event);
            if (!match)
            {
                if (_shown) { _shown = false; Ui.Show(_box, false); }
                if (State.Active || State.SetUp || Scorers.Active || TechMenu.Active)
                {
                    State.Clear(); Scorers.Clear(); TechMenu.Clear(); Bounds = default; Attack = DefaultAttack; Headings.Reset(); Facings.Reset();
                }
                return;
            }
            if (s.Update != _lastUpdate)
            {
                _lastUpdate = s.Update;
                int n = game.BlitzState(_buffer);
                // lane B362: the self-test's drill writes sleep into our copy of the record, never the game's
                if (AsleepForTest is { Length: > 0 } drill && n >= BlitzState.WireBytes)
                    foreach (int slot in drill)
                        if ((uint)slot < BlitzState.Slots)
                        {
                            _buffer[800 + slot] = BlitzState.StatusAsleep;
                            _buffer[816 + 2 * slot] = 0x20; _buffer[817 + 2 * slot] = 0x03; // 800 ticks
                        }
                bool was = State.Active;
                if (n < BlitzState.WireBytes || !State.Decode(_buffer, n)) State.Clear();
                int sn = game.BlitzScorers(_scorersBuffer);
                if (sn < BlitzScorers.WireBytes || !Scorers.Decode(_scorersBuffer, sn)) Scorers.Clear();
                int tn = game.BlitzTechMenu(_techMenuBuffer);
                if (TechMenuOverrideForTest != null && tn >= BlitzTechMenuState.WireBytes)
                    TechMenuOverrideForTest(_techMenuBuffer);
                if (tn < BlitzTechMenuState.WireBytes || !TechMenu.Decode(_techMenuBuffer, tn)) TechMenu.Clear();
                if (!was && State.Active) { Bounds = PoolBounds.WholePool(); Attack = DefaultAttack; Headings.Reset(); Facings.Reset(); }
                if (State.Active)
                {
                    State.CameraYaw = CameraFlatYaw(s.Camera.Eye, s.Camera.Target);
                    Attack = ResolveAttack(State, Attack, PlayerIsTeamB);
                    for (int i = 0; i < BlitzState.Slots; i++)
                        if (Drawn(i) && State.HasSlot(i))
                        {
                            Bounds.Grow(State.X[i], State.Z[i]);
                            Headings.Track(i, State.X[i], State.Z[i]);
                            if (State.HasYaw(i)) Facings.Track(i, State.Yaw[i]); else Facings.Forget(i);
                        }
                    UpdateLabels();
                    _plot.MarkDirtyRepaint();
                }
            }
            Cover(blocked);
        }

        /// <summary>
        /// Shown or hidden for the frame, and the look's class: each frame, not only on a new game update. The Esc menu
        /// holds the game, so a radar left to the next update stayed up under the menu (and kept the old look after F7).
        /// </summary>
        internal void Cover(bool blocked) => Cover(blocked, Time.unscaledDeltaTime);

        internal void Cover(bool blocked, float dt)
        {
            bool show = State.Active && !blocked && Bounds.Valid;
            if (show) ApplyLayout(_parent.layout.size);
            if (show != _shown) { _shown = show; Ui.Show(_box, show); }
            // lane B180: the arrows turn toward the game's facing every drawn frame, not only on a game update
            if (show && Facings.Step(dt)) _plot.MarkDirtyRepaint();
            bool classic = Looks.LiveLook.Classic;
            if (classic != _classic) { _classic = classic; _box.EnableInClassList("blitz-radar-classic", classic); }
        }

        private bool _classic;

        private void UpdateLabels()
        {
            // the tutorial keeps no score or clock: the radar shows only the pool
            int ours = PlayerIsTeamB ? State.ScoreB : State.ScoreA;
            int theirs = PlayerIsTeamB ? State.ScoreA : State.ScoreB;
            int scoreKey = State.Tutorial ? -1 : ours << 8 | theirs;
            if (scoreKey != _scoreKey)
            {
                _scoreKey = scoreKey;
                _score.text = scoreKey < 0 ? "" : ScoreText(ours, theirs);
                Ui.Show(_score, scoreKey >= 0);
            }
            int left = State.Tutorial ? -1 : State.SecondsLeft;
            if (left != _clockKey)
            {
                _clockKey = left;
                _clock.text = left < 0 ? "" : ClockText(left) + " left";
            }
            int modeKey = State.Tutorial || State.Movement >= ModeLabels.Length ? -1 : State.Movement;
            if (modeKey != _modeKey)
            {
                _modeKey = modeKey;
                _mode.text = modeKey < 0 ? "" : ModeLabels[modeKey];
                Ui.Show(_mode, modeKey >= 0);
            }
        }

        /// <summary>The score with each number in its team's radar colour, so its order can't mislead.</summary>
        internal static string ScoreText(int ours, int theirs) =>
            "<color=#60B0FF>" + ours.ToString(CultureInfo.InvariantCulture) + "</color> – <color=#FF9648>"
            + theirs.ToString(CultureInfo.InvariantCulture) + "</color>";

        internal static string ClockText(int secondsLeft) =>
            (secondsLeft / 60).ToString(CultureInfo.InvariantCulture) + ":" + (secondsLeft % 60).ToString("00", CultureInfo.InvariantCulture);

        /// <summary>The pool's ground-plane extent, grown from the swimmers' positions.</summary>
        internal struct PoolBounds
        {
            internal float MinX, MaxX, MinZ, MaxZ;
            internal bool Valid;

            /// <summary>
            /// The sphere pool's ground-plane extent: the keepers float at z ±580 (run 3, every match), the swimmers
            /// stay inside a circle of that radius, so the radar shows the whole pool from the first update.
            /// </summary>
            internal const float PoolRadius = 600f;
            internal static PoolBounds WholePool() => new PoolBounds
            {
                MinX = -PoolRadius, MaxX = PoolRadius, MinZ = -PoolRadius, MaxZ = PoolRadius, Valid = true,
            };

            internal void Grow(float x, float z)
            {
                if (float.IsNaN(x) || float.IsNaN(z) || float.IsInfinity(x) || float.IsInfinity(z)) return;
                if (!Valid) { MinX = MaxX = x; MinZ = MaxZ = z; Valid = true; return; }
                MinX = Math.Min(MinX, x); MaxX = Math.Max(MaxX, x);
                MinZ = Math.Min(MinZ, z); MaxZ = Math.Max(MaxZ, z);
            }

            /// <summary>
            /// Where (<paramref name="x"/>, <paramref name="z"/>) falls in a square plot of side <paramref name="size"/>
            /// rotated so <paramref name="attack"/> (from our goal to the opponents' goal) points left (-x) and our goal
            /// sits on the right (+x), preserving the non-mirrored top-down view (<c>GameStateView.FieldPoint</c>: Unity
            /// x = game x, Unity z = game z, y up). With <see cref="DefaultAttack"/> (0, +1), game +z maps left, -z maps
            /// right, +x maps up, and -x maps down (a +90 deg CCW turn from north-up, matching the game's guide map).
            /// </summary>
            internal Vector2 Map(float x, float z, float size, Vector2 attack)
            {
                var a = NormalizeAttack(attack);
                float cx = (MinX + MaxX) * 0.5f, cz = (MinZ + MaxZ) * 0.5f;
                float half = Math.Max(Math.Max(MaxX - MinX, MaxZ - MinZ) * 0.525f, 1f);
                float dx = (x - cx) / half, dz = (z - cz) / half;
                var p = new Vector2(-(dx * a.x + dz * a.y), -(dx * a.y - dz * a.x));
                if (p.sqrMagnitude > 1f) p.Normalize();
                float r = size * 0.5f;
                float span = Math.Max(1f, r - PlotInset);
                return new Vector2(r + p.x * span, r + p.y * span);
            }

            internal Vector2 Map(float x, float z, float size) => Map(x, z, size, DefaultAttack);
        }

        /// <summary>
        /// A ground-plane heading (game x, z) as a direction on the plot under <paramref name="attack"/>, the exact same
        /// non-mirrored top-down rotation as <see cref="PoolBounds.Map(float, float, float, Vector2)"/>.
        /// </summary>
        internal static Vector2 ScreenHeading(float dx, float dz, Vector2 attack)
        {
            var a = NormalizeAttack(attack);
            return new Vector2(-(dx * a.x + dz * a.y), -(dx * a.y - dz * a.x));
        }

        internal static Vector2 ScreenHeading(float dx, float dz) => ScreenHeading(dx, dz, DefaultAttack);

        private void Draw(MeshGenerationContext context)
        {
            if (RenderCost is { } cost)
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                DrawNow(context);
                cost(System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            }
            else DrawNow(context);
        }

        private static void DrawGoalBar(Painter2D p, Vector2 center, float poolR, float size, float midAngle, Color32 colour)
        {
            const int steps = 10;
            float thick = Math.Max(3.5f, size * 0.015f);
            float innerR = Math.Max(1f, poolR - 0.5f);
            float outerR = poolR + thick;
            float a0 = midAngle - GoalBarHalfArc;
            float a1 = midAngle + GoalBarHalfArc;
            p.fillColor = colour;
            p.BeginPath();
            for (int i = 0; i <= steps; i++)
            {
                float a = a0 + (a1 - a0) * (i / (float)steps);
                var pt = new Vector2(center.x + Mathf.Cos(a) * outerR, center.y + Mathf.Sin(a) * outerR);
                if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
            }
            for (int i = steps; i >= 0; i--)
            {
                float a = a0 + (a1 - a0) * (i / (float)steps);
                p.LineTo(new Vector2(center.x + Mathf.Cos(a) * innerR, center.y + Mathf.Sin(a) * innerR));
            }
            p.ClosePath();
            p.Fill();
        }

        /// <summary>
        /// Lane B180: the arrow's heading: the game's own facing (smoothed) when the record has it, else the swimmer's
        /// last move.
        /// </summary>
        internal bool Heading(int slot, out float dx, out float dz) =>
            Facings.Heading(slot, out dx, out dz) || Headings.Heading(slot, out dx, out dz);

        /// <summary>For the checks: the slot ringed as the pass target, -1 none.</summary>
        internal int PassRingSlot =>
            State.Active && State.PassMenu && State.PassTarget < BlitzState.Slots && Drawn(State.PassTarget)
            && State.HasSlot(State.PassTarget) && State.PassTarget != State.Holder ? State.PassTarget : -1;

        private static void DrawManualBCue(Painter2D p, Vector2 center, float poolR, float size, float midAngle)
        {
            const int steps = 8;
            float innerR = Math.Max(1f, poolR * 0.84f);
            float a0 = midAngle - ManualBWedgeHalfArc;
            float a1 = midAngle + ManualBWedgeHalfArc;
            p.fillColor = ManualBWedgeFill;
            p.BeginPath();
            for (int i = 0; i <= steps; i++)
            {
                float a = a0 + (a1 - a0) * (i / (float)steps);
                var pt = new Vector2(center.x + Mathf.Cos(a) * poolR, center.y + Mathf.Sin(a) * poolR);
                if (i == 0) p.MoveTo(pt); else p.LineTo(pt);
            }
            for (int i = steps; i >= 0; i--)
            {
                float a = a0 + (a1 - a0) * (i / (float)steps);
                p.LineTo(new Vector2(center.x + Mathf.Cos(a) * innerR, center.y + Mathf.Sin(a) * innerR));
            }
            p.ClosePath();
            p.Fill();

            // Small crisp pointer tick on the rim at the exact camera-forward angle
            var dir = new Vector2(Mathf.Cos(midAngle), Mathf.Sin(midAngle));
            var perp = new Vector2(-dir.y, dir.x);
            float outLen = Math.Min(PlotInset - 1f, Math.Max(3.5f, size * 0.015f));
            float inLen = Math.Max(4.5f, size * 0.018f);
            float halfW = Math.Max(3.5f, size * 0.014f);
            var tip = center + dir * (poolR + outLen);
            var root = center + dir * Math.Max(1f, poolR - inLen);
            p.fillColor = ManualBTickFill;
            p.BeginPath();
            p.MoveTo(tip);
            p.LineTo(root + perp * halfW);
            p.LineTo(root - perp * halfW);
            p.ClosePath();
            p.Fill();
        }

        private void DrawNow(MeshGenerationContext context)
        {
            var rect = _plot.contentRect;
            float size = Math.Min(rect.width, rect.height);
            if (size <= 8 || !State.Active || !Bounds.Valid) return;
            var p = context.painter2D;
            float r = size * 0.5f;
            float poolR = Math.Max(1f, r - PlotInset);
            var center = new Vector2(r, r);
            p.fillColor = PoolFill;
            p.strokeColor = PoolEdge;
            p.lineWidth = Math.Max(1.5f, size * 0.006f);
            p.BeginPath();
            p.Arc(center, poolR, 0f, 360f);
            p.Fill();
            p.Stroke();
            // goal markers along the rim: opponents' goal (score here) on the left edge, ours on the right edge
            DrawGoalBar(p, center, poolR, size, Mathf.PI, Theirs);
            DrawGoalBar(p, center, poolR, size, 0f, Ours);
            // lane B368: in Manual B only, show which way "Up" steers right now on the rim (under the dots)
            if (ShowManualBCue(State))
            {
                float cueAngle = ManualBForwardAngle(State.CameraYaw, Attack);
                if (!float.IsNaN(cueAngle)) DrawManualBCue(p, center, poolR, size, cueAngle);
            }

            float dot = Math.Max(3.5f, size * 0.036f);
            var attack = Attack;
            for (int i = 0; i < BlitzState.Slots; i++)
            {
                if (!Drawn(i) || !State.HasSlot(i)) continue;
                var at = Bounds.Map(State.X[i], State.Z[i], size, attack);
                // lane B362: a swimmer the game has asleep keeps his marker, darkened, until he wakes
                p.fillColor = MarkerColour(IsOurs(i, State.Tutorial, PlayerIsTeamB), State.Asleep(i));
                p.BeginPath();
                if (Keeper(i))
                {
                    p.MoveTo(at + new Vector2(-dot, -dot)); p.LineTo(at + new Vector2(dot, -dot));
                    p.LineTo(at + new Vector2(dot, dot)); p.LineTo(at + new Vector2(-dot, dot)); p.ClosePath();
                }
                else p.Arc(at, dot, 0f, 360f);
                p.Fill();
                // which way it is going: a small arrowhead just beyond the dot, turned with the pool
                if (!Keeper(i) && Heading(i, out float hx, out float hz))
                {
                    var d = ScreenHeading(hx, hz, attack);
                    var n = new Vector2(-d.y, d.x);
                    var tip = at + d * (dot * 2.4f);
                    var root = at + d * (dot * 1.15f);
                    p.BeginPath();
                    p.MoveTo(tip);
                    p.LineTo(root + n * (dot * 0.75f));
                    p.LineTo(root - n * (dot * 0.75f));
                    p.ClosePath();
                    p.Fill();
                }
                if (State.PassMenu && i == State.PassTarget && i != State.Holder)
                {
                    // lane B180: the mate the game's pass cursor is on, a double ring in its own colour
                    float w = Math.Max(2f, dot * 0.26f);
                    p.strokeColor = PassRing;
                    p.lineWidth = w;
                    p.BeginPath();
                    p.Arc(at, dot + Math.Max(3f, dot * 0.34f), 0f, 360f);
                    p.Stroke();
                    p.lineWidth = Math.Max(1f, w * 0.6f);
                    p.BeginPath();
                    p.Arc(at, dot + Math.Max(3f, dot * 0.34f) + w * 2.2f, 0f, 360f);
                    p.Stroke();
                }
                if (i == State.Holder)
                {
                    p.strokeColor = HolderRing;
                    p.lineWidth = Math.Max(2f, dot * 0.24f);
                    p.BeginPath();
                    p.Arc(at, dot + Math.Max(3f, dot * 0.34f), 0f, 360f);
                    p.Stroke();
                }
            }
            if (State.HasBall && !State.HolderKnown)
            {
                var ball = Bounds.Map(State.BallX, State.BallZ, size, attack);
                p.fillColor = BallColour;
                p.BeginPath();
                p.Arc(ball, dot * 0.72f, 0f, 360f);
                p.Fill();
            }
        }
    }
}
