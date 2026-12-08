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
        // the pool's extent on the ground plane, grown from what the swimmers reach (reset at each match)
        internal PoolBounds Bounds;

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
                if (State.Active) { State.Clear(); Bounds = default; }
                return;
            }
            if (s.Update != _lastUpdate)
            {
                _lastUpdate = s.Update;
                int n = game.BlitzState(_buffer);
                bool was = State.Active;
                if (n < BlitzState.WireBytes || !State.Decode(_buffer, n)) State.Clear();
                if (!was && State.Active) Bounds = default;
                if (State.Active)
                {
                    for (int i = 0; i < BlitzState.Slots; i++)
                        if (Drawn(i) && State.HasSlot(i)) Bounds.Grow(State.X[i], State.Z[i]);
                    UpdateLabels();
                    _plot.MarkDirtyRepaint();
                }
            }
            bool show = State.Active && !blocked && Bounds.Valid;
            if (show != _shown) { _shown = show; Ui.Show(_box, show); }
            _box.EnableInClassList("blitz-radar-classic", Looks.LiveLook.Classic);
        }

        private void UpdateLabels()
        {
            int scoreKey = State.ScoreA << 8 | State.ScoreB;
            if (scoreKey != _scoreKey)
            {
                _scoreKey = scoreKey;
                _score.text = ScoreText(State.ScoreA, State.ScoreB);
            }
            int left = State.SecondsLeft;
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
            /// the circle.
            /// </summary>
            internal Vector2 Map(float x, float z, float size)
            {
                float cx = (MinX + MaxX) * 0.5f, cz = (MinZ + MaxZ) * 0.5f;
                float half = Math.Max(Math.Max(MaxX - MinX, MaxZ - MinZ) * 0.55f, 1f);
                var p = new Vector2((x - cx) / half, (z - cz) / half);
                if (p.sqrMagnitude > 1f) p.Normalize();
                float r = size * 0.5f;
                return new Vector2(r + p.x * (r - 4f), r + p.y * (r - 4f));
            }
        }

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
