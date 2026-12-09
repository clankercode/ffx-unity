// FFXU (lane B154, blitz-ui): the whole-pool radar drawn beside the game's own blitzball HUD.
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
    /// A top-down view of the whole sphere pool while a blitzball match runs: the player's team in blue, the opponents in
    /// orange, keepers as squares, the ball, and a ring on the holder; over it the score and the half's clock. The game's
    /// own radar shows only the holder's surroundings; this shows where everyone is. It reads the native match record
    /// (<see cref="BlitzState"/>) once per game update and only while the event is a <c>bltz</c> event, so outside a match
    /// it costs one string test a frame and draws nothing. It never takes input (picking off) and never acts.
    /// </summary>
    internal sealed class BlitzRadar
    {
        /// <summary>Field swimmers and keepers by slot: workers 2-6 and 10-14 swim, 7 and 15 keep (the findings' roles).</summary>
        internal static bool Drawn(int slot) => (slot >= 0 && slot <= 5) || (slot >= 8 && slot <= 13);
        internal static bool Keeper(int slot) => slot == 5 || slot == 13;

        private static readonly Color32 Ours = new Color32(96, 176, 255, 255);
        private static readonly Color32 Theirs = new Color32(255, 150, 72, 255);
        private static readonly Color32 BallColour = new Color32(255, 255, 255, 255);
        private static readonly Color32 HolderRing = new Color32(255, 226, 92, 255);
        private static readonly Color32 PoolEdge = new Color32(170, 220, 255, 150);
        private static readonly Color32 PoolFill = new Color32(20, 60, 110, 90);

        private readonly VisualElement _box, _plot;
        private readonly Label _score, _clock;
        private readonly byte[] _buffer = new byte[BlitzState.WireBytes];
        internal readonly BlitzState State = new BlitzState();
        private bool _shown;
        private uint _lastUpdate = uint.MaxValue;
        private int _scoreKey = -1, _clockKey = -1;
        // the pool's extent on the ground plane: the whole sphere from the start, grown if a swimmer goes past it
        internal PoolBounds Bounds;
        // each swimmer's direction of travel, from its moves between game updates
        internal readonly HeadingTracker Headings = new HeadingTracker();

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
            _box = new VisualElement { name = "blitz-radar", pickingMode = PickingMode.Ignore };
            _box.AddToClassList("blitz-radar");
            parent.Add(_box);
            var head = new VisualElement { name = "blitz-radar-head", pickingMode = PickingMode.Ignore };
            head.AddToClassList("blitz-radar-head");
            _box.Add(head);
            _score = Ui.Label(head, "blitz-radar-score");
            _score.enableRichText = true; // each number in its team's colour
            _clock = Ui.Label(head, "blitz-radar-clock");
            _plot = new VisualElement { name = "blitz-radar-plot", pickingMode = PickingMode.Ignore };
            _plot.AddToClassList("blitz-radar-plot");
            _plot.generateVisualContent += Draw;
            // square: its height follows its width
            _plot.RegisterCallback<GeometryChangedEvent>(e =>
            {
                float w = e.newRect.width;
                if (w > 0 && Mathf.Abs(_plot.resolvedStyle.height - w) > 0.5f) _plot.style.height = w;
            });
            _box.Add(_plot);
            Ui.Show(_box, false);
        }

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
                if (State.Active) { State.Clear(); Bounds = default; Headings.Reset(); }
                return;
            }
            if (s.Update != _lastUpdate)
            {
                _lastUpdate = s.Update;
                int n = game.BlitzState(_buffer);
                bool was = State.Active;
                if (n < BlitzState.WireBytes || !State.Decode(_buffer, n)) State.Clear();
                if (!was && State.Active) { Bounds = PoolBounds.WholePool(); Headings.Reset(); }
                if (State.Active)
                {
                    for (int i = 0; i < BlitzState.Slots; i++)
                        if (Drawn(i) && State.HasSlot(i))
                        {
                            Bounds.Grow(State.X[i], State.Z[i]);
                            Headings.Track(i, State.X[i], State.Z[i]);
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
        internal void Cover(bool blocked)
        {
            bool show = State.Active && !blocked && Bounds.Valid;
            if (show != _shown) { _shown = show; Ui.Show(_box, show); }
            bool classic = Looks.LiveLook.Classic;
            if (classic != _classic) { _classic = classic; _box.EnableInClassList("blitz-radar-classic", classic); }
        }

        private bool _classic;

        private void UpdateLabels()
        {
            // the tutorial keeps no score or clock: the radar shows only the pool
            int scoreKey = State.Tutorial ? -1 : State.ScoreA << 8 | State.ScoreB;
            if (scoreKey != _scoreKey)
            {
                _scoreKey = scoreKey;
                _score.text = scoreKey < 0 ? "" : ScoreText(State.ScoreA, State.ScoreB);
                Ui.Show(_score, scoreKey >= 0);
            }
            int left = State.Tutorial ? -1 : State.SecondsLeft;
            if (left != _clockKey)
            {
                _clockKey = left;
                _clock.text = left < 0 ? "" : ClockText(left) + " left";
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
            /// Where (<paramref name="x"/>, <paramref name="z"/>) falls in a square plot of side <paramref name="size"/>:
            /// the bounds' centre in the middle, the larger half-extent (plus a tenth) at the circle's edge, clamped onto
            /// the circle. Seen from above, as the 3D view is (<c>GameStateView.FieldPoint</c>: Unity x = game x, Unity
            /// z = game z, y up): game +x to the right, game +z up the screen (UI y grows down, hence the minus).
            /// </summary>
            internal Vector2 Map(float x, float z, float size)
            {
                float cx = (MinX + MaxX) * 0.5f, cz = (MinZ + MaxZ) * 0.5f;
                float half = Math.Max(Math.Max(MaxX - MinX, MaxZ - MinZ) * 0.525f, 1f);
                var p = new Vector2((x - cx) / half, -(z - cz) / half);
                if (p.sqrMagnitude > 1f) p.Normalize();
                float r = size * 0.5f;
                return new Vector2(r + p.x * (r - 4f), r + p.y * (r - 4f));
            }
        }

        /// <summary>A ground-plane heading (game x, z) as a direction on the plot, the same view from above as <see cref="PoolBounds.Map"/>.</summary>
        internal static Vector2 ScreenHeading(float dx, float dz) => new Vector2(dx, -dz);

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

        private void DrawNow(MeshGenerationContext context)
        {
            var rect = _plot.contentRect;
            float size = Math.Min(rect.width, rect.height);
            if (size <= 8 || !State.Active || !Bounds.Valid) return;
            var p = context.painter2D;
            float r = size * 0.5f;
            p.fillColor = PoolFill;
            p.strokeColor = PoolEdge;
            p.lineWidth = 1.5f;
            p.BeginPath();
            p.Arc(new Vector2(r, r), r - 1f, 0f, 360f);
            p.Fill();
            p.Stroke();
            float dot = Math.Max(3f, size * 0.035f);
            for (int i = 0; i < BlitzState.Slots; i++)
            {
                if (!Drawn(i) || !State.HasSlot(i)) continue;
                var at = Bounds.Map(State.X[i], State.Z[i], size);
                p.fillColor = i < BlitzState.TeamSize ? Ours : Theirs;
                p.BeginPath();
                if (Keeper(i))
                {
                    p.MoveTo(at + new Vector2(-dot, -dot)); p.LineTo(at + new Vector2(dot, -dot));
                    p.LineTo(at + new Vector2(dot, dot)); p.LineTo(at + new Vector2(-dot, dot)); p.ClosePath();
                }
                else p.Arc(at, dot, 0f, 360f);
                p.Fill();
                // which way it is going: a small arrowhead just beyond the dot (screen y follows the pool's -z, as Map)
                if (!Keeper(i) && Headings.Heading(i, out float hx, out float hz))
                {
                    var d = ScreenHeading(hx, hz);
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
                if (i == State.Holder)
                {
                    p.strokeColor = HolderRing;
                    p.lineWidth = 2f;
                    p.BeginPath();
                    p.Arc(at, dot + 3f, 0f, 360f);
                    p.Stroke();
                }
            }
            if (State.HasBall && !State.HolderKnown)
            {
                var ball = Bounds.Map(State.BallX, State.BallZ, size);
                p.fillColor = BallColour;
                p.BeginPath();
                p.Arc(ball, dot * 0.7f, 0f, 360f);
                p.Fill();
            }
        }
    }
}
