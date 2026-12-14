using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// The battle's standing UI: the turn order bar (<see cref="CtbBar"/>) down the right edge with the battlers'
    /// live avatars (<see cref="BattlePortraits"/>), the party's gauges under it, and the damage numbers. It also
    /// refreshes what the battle views share (<see cref="BattleData"/>) before any of them renders.
    ///
    /// Everything anchored to the screen sits in <see cref="BattleLayout.Container"/>.
    /// </summary>
    internal sealed class BattleHudView
    {
        internal const int FirstMonster = 20;
        private readonly VisualElement _root, _safe, _party, _enemyOd;
        private readonly BattlePortraits _portraits = new();
        private readonly CtbBar _bar;
        /// <summary>Lane B28: the Overdrive mini-games' screens.</summary>
        private readonly OverdriveScreens _overdrive;
        internal OverdriveScreens Overdrive => _overdrive;
        /// <summary>Lane B52: the battle's idle cameras (read only while the toolbar's setting or the trace asks).</summary>
        private readonly BattleCameras _cameras = new();
        internal BattleCameras Cameras => _cameras;
        private readonly BattleCameraBar _cameraBar;
        internal BattleCameraBar CameraBar => _cameraBar;
        private readonly List<Gauge> _gauges = new();
        private readonly List<int> _gaugeActors = new();
        private readonly List<EnemyGauge> _enemyGauges = new();
        private readonly List<int> _enemyGaugeActors = new();
        private int _enemyOdLookRevision = -1;
        /// <summary>
        /// Lane B272: set by <c>FFXU.Modding.ModRuntime</c>; returns true when the bundled <c>encounters</c> mod is
        /// already drawing a floating window (including Overdrive bar) for monster <c>actorIndex</c>, so
        /// <see cref="BattleHudView"/> does not draw a duplicate bar.
        /// </summary>
        internal static System.Func<int, bool> EnemyOverdriveCoveredByMod;

        /// <summary>
        /// The Overdrive gauges as drawn, for the checks: per shown party row its actor, the fill (0..1) and whether it
        /// glows (lane B21).
        /// </summary>
        internal IEnumerable<(int Actor, float Fill, bool Glows)> Overdrives()
        {
            for (int i = 0; i < _gaugeActors.Count && i < _gauges.Count; i++)
                yield return (_gaugeActors[i], _gauges[i].LimitShown, _gauges[i].LimitGlows);
        }

        /// <summary>For the checks (lane B272): enemy Overdrive gauges drawn by the native HUD fallback.</summary>
        internal IEnumerable<(int Actor, float Fill, bool Glows)> EnemyOverdrives()
        {
            for (int i = 0; i < _enemyGaugeActors.Count && i < _enemyGauges.Count; i++)
                yield return (_enemyGaugeActors[i], _enemyGauges[i].LimitShown, _enemyGauges[i].LimitGlows);
        }
        internal int EnemyOverdriveCount => _enemyGaugeActors.Count;
        private readonly List<Pop> _pops = new();
        private readonly List<Renderer> _popRenderers = new();
        private int _popCount;
        private bool _battle;
        internal int VisibleNumbers => _popCount;
        /// <summary>For the checks (lane B330): the speed the game is taken to run at, above 0 (else its own).</summary>
        internal float SpeedForTest;
        /// <summary>For the checks: a live damage number's battler, text, visibility and placed position/box.</summary>
        internal bool PopInfo(int index, out int battler, out string text, out bool shown, out Rect bound, out float left, out float top)
        {
            if ((uint)index >= (uint)_popCount)
            {
                battler = -1; text = ""; shown = false; bound = default; left = top = float.NaN;
                return false;
            }
            var p = _pops[index];
            battler = p.Battler;
            text = p.Label.text ?? "";
            shown = p.Label.style.display.value != DisplayStyle.None;
            bound = p.Label.worldBound;
            left = p.Label.style.left.value.value;
            top = p.Label.style.top.value.value;
            return true;
        }
        /// <summary>For the checks: the bar's rows, the avatars with a picture, and the cells drawn so far.</summary>
        internal CtbBar Bar => _bar;
        internal BattlePortraits Portraits => _portraits;
        internal static BattleHudView Current { get; private set; }
        /// <summary>For the cost check: the bar and its avatars off, and the time and allocations of their code.</summary>
        internal bool BarEnabled = true;
        internal static bool Measure;
        internal static long MeasuredTicks, MeasuredBytes;
        /// <summary>The same time by part: the bar's rows per update, its motion per frame (the avatars count their own).</summary>
        internal static long RenderTicks, TickTicks;

        internal BattleHudView(VisualElement root)
        {
            _root = root;
            Current = this;
            var sheet = Resources.Load<StyleSheet>("ffxu-battle");
            if (sheet != null) root.styleSheets.Add(sheet);
            _safe = BattleLayout.Container(root);
            _bar = new CtbBar(_safe, _portraits, (actor, confirm) => BattleData.Shared.PickTarget?.Invoke(actor, confirm),
                actor => BattleData.Shared.HoverTarget?.Invoke(actor));
            _party = Ui.Panel(_safe, "battle-party");
            _party.AddToClassList("battle-party");
            _party.style.right = BattleLayout.Margin; _party.style.bottom = BattleLayout.Margin;
            Ui.Show(_party, false);
            _enemyOd = Ui.Panel(_safe, "battle-enemy-od");
            _enemyOd.AddToClassList("battle-enemy-od");
            _enemyOd.EnableInClassList("enemy-od-classic", Looks.LiveLook.Classic);
            _enemyOd.style.left = BattleLayout.Margin; _enemyOd.style.top = 44f;
            Ui.Show(_enemyOd, false);
            _overdrive = new OverdriveScreens(_safe);
            _cameraBar = new BattleCameraBar(_safe, _cameras);
        }

        internal void Render(Snapshot s, UiText text)
        {
            var data = BattleData.Shared;
            data.Refresh(text.Game, s, text);
            bool battle = s.World.Battle && !s.Menus.BattleEnd.Open && !s.Menus.EscMenu;
            int count = 0;
            _gaugeActors.Clear();
            if (battle)
            {
                int acting = data.View.ActingActor != BattleView.NoActor ? data.View.ActingActor
                    : s.Menus.BattleWindow != 0 ? s.Menus.BattleCharacter : -1;
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Index >= FirstMonster) continue;
                    if (count == _gauges.Count) _gauges.Add(new Gauge(_party));
                    _gaugeActors.Add(b.Index);
                    _gauges[count++].Show(data.Name(s, text, b.Index), b, b.Index == acting, data.View.Find(b.Index));
                }
            }
            for (int i = count; i < _gauges.Count; i++) Ui.Show(_gauges[i].Root, false);
            Ui.Show(_party, count > 0);
            RenderEnemyOverdrives(s, text, data, battle);

            // the bar takes the edge above the gauges
            float top = BattleLayout.Margin, room = _safe.layout.height - top - BattleLayout.Margin - 12
                - (count > 0 ? float.IsNaN(_party.layout.height) ? 150 : _party.layout.height : 0);
            long ticks = 0, bytes = 0;
            if (Measure) { ticks = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = AllocCounter.TotalBytes(); }
            _bar.Place(top, BattleLayout.Margin);
            _bar.Render(s, text, data, battle && BarEnabled, room);
            if (Measure)
            {
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
                MeasuredTicks += took; RenderTicks += took;
                long allocated = AllocCounter.Since(bytes);
                if (allocated >= 0) { if (MeasuredBytes >= 0) MeasuredBytes += allocated; }
                else MeasuredBytes = -1;
            }
            _overdrive.Render(text.Game, s);
            _cameras.Render(text.Game, s, BattleCameras.Trace || BattleCameraBar.Enabled);
            // the status line ("Stole Grenade!") sits under the top middle too: the toolbar stands back while it shows
            // (read only while the toolbar is on, so with it off nothing more is asked of the game)
            _cameraBar.Render(s, text.Game, BattleCameraBar.Enabled && text.BattleStatus(s).Length != 0);
            if (_battle && !s.World.Battle) _portraits.Clear();
            _battle = s.World.Battle;

            _popCount = 0;
            if (battle)
                foreach (var n in s.Effects.Numbers)
                {
                    if (n.Age < 1 || n.Age >= n.Life) continue;
                    var a = ActorOf(s, n.Battler);
                    if (_popCount == _pops.Count)
                    {
                        var label = Ui.Label(_root, "ui-pop");
                        UiOrder.PlaceUnderBattleModal(label); // over battle HUD, under Scan / Esc menu / toasts / bug report
                        _pops.Add(new Pop(label));
                    }
                    // several over one battler (the damage and "Overkill") stack instead of covering each other
                    int above = 0;
                    for (int i = 0; i < _popCount; i++) if (_pops[i].Battler == n.Battler) above++;
                    _pops[_popCount++].Update(a, n, above);
                }
            for (int i = _popCount; i < _pops.Count; i++) Ui.Show(_pops[i].Label, false);
        }

        /// <summary>Lane B330: FFXU's copies of dropped numbers at most this many; over it, the oldest go first.</summary>
        internal const int MaxLingering = 32;

        /// <summary>For the checks (lane B330): one frame of the numbers' own clock (none before the rule).</summary>
        internal void TickPops(long update, float dt) { }

        /// <summary>For the checks (lane B330): the age drawn this frame of number <paramref name="index"/>, -1 none.</summary>
        internal float PopAge(int index) => (uint)index < (uint)_popCount ? _pops[index].DrawnAge() : -1f;

        /// <summary>For the checks (lane B330): whether number <paramref name="index"/> is still the game's own.</summary>
        internal bool PopLive(int index) => (uint)index < (uint)_popCount;

        /// <summary>For the checks (lane B330): how many numbers number <paramref name="index"/> stacks over, -1 none.</summary>
        internal int PopAbove(int index) => (uint)index < (uint)_popCount ? _pops[index].Above : -1;

        /// <summary>Thresholds above which a battler is treated as a large target (placed on its visible renderer box).</summary>
        internal const float LargeTargetHeight = 60f, LargeTargetSpan = 80f, PopStackStep = 36f;

        /// <summary>The 12 edges of an axis-aligned box, as pairs of corner indices (bit 0 = +x, bit 1 = +y, bit 2 = +z).</summary>
        private static readonly int[] BoxEdges =
        {
            0, 1, 2, 3, 4, 5, 6, 7, // X edges
            0, 2, 1, 3, 4, 6, 5, 7, // Y edges
            0, 4, 1, 5, 2, 6, 3, 7, // Z edges
        };

        /// <summary>
        /// Projects the in-front-of-camera portion of a world <see cref="Bounds"/> into camera viewport space
        /// (<c>[0..1]</c>, bottom-left origin), clipping edges that cross the near plane so huge bosses straddling the
        /// camera still produce a valid box. Returns false only when all 8 corners lie behind the near plane.
        /// </summary>
        internal static bool ViewportBox(UnityEngine.Camera camera, Bounds bounds, out Rect box)
        {
            float near = Mathf.Max(camera.nearClipPlane, 0.01f);
            var camPos = camera.transform.position;
            var camFwd = camera.transform.forward;
            var c = bounds.center;
            var e = bounds.extents;
            Vector3 c0 = c + new Vector3(-e.x, -e.y, -e.z), c1 = c + new Vector3(e.x, -e.y, -e.z);
            Vector3 c2 = c + new Vector3(-e.x, e.y, -e.z), c3 = c + new Vector3(e.x, e.y, -e.z);
            Vector3 c4 = c + new Vector3(-e.x, -e.y, e.z), c5 = c + new Vector3(e.x, -e.y, e.z);
            Vector3 c6 = c + new Vector3(-e.x, e.y, e.z), c7 = c + new Vector3(e.x, e.y, e.z);
            Vector3 Corner(int i) => i switch
            {
                0 => c0, 1 => c1, 2 => c2, 3 => c3,
                4 => c4, 5 => c5, 6 => c6, _ => c7,
            };
            float z0 = Vector3.Dot(c0 - camPos, camFwd), z1 = Vector3.Dot(c1 - camPos, camFwd);
            float z2 = Vector3.Dot(c2 - camPos, camFwd), z3 = Vector3.Dot(c3 - camPos, camFwd);
            float z4 = Vector3.Dot(c4 - camPos, camFwd), z5 = Vector3.Dot(c5 - camPos, camFwd);
            float z6 = Vector3.Dot(c6 - camPos, camFwd), z7 = Vector3.Dot(c7 - camPos, camFwd);
            float Depth(int i) => i switch
            {
                0 => z0, 1 => z1, 2 => z2, 3 => z3,
                4 => z4, 5 => z5, 6 => z6, _ => z7,
            };

            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            bool any = false;
            void Add(Vector3 world)
            {
                var v = camera.WorldToViewportPoint(world);
                if (!float.IsFinite(v.x) || !float.IsFinite(v.y)) return;
                any = true;
                if (v.x < x0) x0 = v.x;
                if (v.x > x1) x1 = v.x;
                if (v.y < y0) y0 = v.y;
                if (v.y > y1) y1 = v.y;
            }
            for (int i = 0; i < 8; i++)
                if (Depth(i) >= near) Add(Corner(i));
            for (int k = 0; k < BoxEdges.Length; k += 2)
            {
                int a = BoxEdges[k], b = BoxEdges[k + 1];
                float za = Depth(a), zb = Depth(b);
                if ((za >= near) == (zb >= near)) continue;
                float t = (near - za) / (zb - za);
                Add(Vector3.Lerp(Corner(a), Corner(b), t));
            }
            if (!any) { box = default; return false; }
            box = Rect.MinMaxRect(x0, y0, x1, y1);
            return true;
        }

        /// <summary>
        /// Computes the panel-space <c>(left, top)</c> position for a damage number so every number the game produces
        /// is visible inside <paramref name="safeRect"/> (with <see cref="BattleLayout.Margin"/> padding):
        /// <list type="bullet">
        /// <item>Normal-sized on-screen targets keep the classic <paramref name="defaultWorld"/> anchor unchanged.</item>
        /// <item>Very large targets (such as Sin's Fin) or targets whose ground point lands off screen / far outside
        /// their rendered body place the number on the visible portion of their renderer screen box.</item>
        /// <item>Targets off screen or behind the camera clamp to the directional edge inside the safe margins rather
        /// than disappearing.</item>
        /// </list>
        /// </summary>
        internal static Vector2 PlaceNumber(
            UnityEngine.Camera camera,
            Vector3 defaultWorld,
            bool hasBounds,
            Bounds worldBounds,
            Vector2 panelSize,
            Rect safeRect,
            float ageRise,
            int above,
            Vector2 labelSize)
        {
            sbyte latch = -1;
            return PlaceNumber(camera, defaultWorld, hasBounds, worldBounds, panelSize, safeRect, ageRise, above, labelSize, ref latch);
        }

        /// <summary>
        /// As above, with <paramref name="latch"/> holding the anchor chosen on a number's first frame (-1 not chosen
        /// yet, 0 its point over the body, 1 its body's screen box), so a number keeps one anchor for its life and never
        /// jumps between the two as the camera moves or the body animates (lane B84 review).
        /// </summary>
        internal static Vector2 PlaceNumber(
            UnityEngine.Camera camera,
            Vector3 defaultWorld,
            bool hasBounds,
            Bounds worldBounds,
            Vector2 panelSize,
            Rect safeRect,
            float ageRise,
            int above,
            Vector2 labelSize,
            ref sbyte latch)
        {
            if (panelSize.x <= 0 || panelSize.y <= 0) return Vector2.zero;
            if (safeRect.width <= 0 || safeRect.height <= 0) safeRect = new Rect(0, 0, panelSize.x, panelSize.y);
            float lw = labelSize.x > 0 && float.IsFinite(labelSize.x) ? labelSize.x : 60f;
            float lh = labelSize.y > 0 && float.IsFinite(labelSize.y) ? labelSize.y : 42f;

            var vpDefault = camera.WorldToViewportPoint(defaultWorld);
            bool defaultBehind = vpDefault.z <= 0 || !float.IsFinite(vpDefault.x) || !float.IsFinite(vpDefault.y);
            bool defaultOffScreen = defaultBehind || vpDefault.x < 0f || vpDefault.x > 1f || vpDefault.y < 0f || vpDefault.y > 1f;

            bool isLarge = hasBounds && (worldBounds.size.y > LargeTargetHeight || worldBounds.size.x > LargeTargetSpan || worldBounds.size.z > LargeTargetSpan);
            bool defaultFarFromBody = hasBounds && (defaultWorld.y < worldBounds.min.y - 10f || defaultWorld.y > worldBounds.max.y + 30f);

            float anchorX, anchorY;
            bool centerX = false;

            // (chosen only once the body's renderers are known, so a first frame before its model shows doesn't fix it)
            if (latch < 0 && hasBounds) latch = (sbyte)(isLarge || defaultOffScreen || defaultFarFromBody ? 1 : 0);
            if (hasBounds && latch == 1)
            {
                if (ViewportBox(camera, worldBounds, out var vpBox))
                {
                    float sx0 = Mathf.Clamp01(safeRect.xMin / panelSize.x);
                    float sx1 = Mathf.Clamp01(safeRect.xMax / panelSize.x);
                    float sy0 = Mathf.Clamp01(1f - safeRect.yMax / panelSize.y);
                    float sy1 = Mathf.Clamp01(1f - safeRect.yMin / panelSize.y);
                    float visX0 = Mathf.Max(vpBox.xMin, sx0), visX1 = Mathf.Min(vpBox.xMax, sx1);
                    float visY0 = Mathf.Max(vpBox.yMin, sy0), visY1 = Mathf.Min(vpBox.yMax, sy1);
                    float vx, vy;
                    if (visX0 <= visX1 && visY0 <= visY1)
                    {
                        vx = (visX0 + visX1) * 0.5f;
                        vy = Mathf.Lerp(visY0, visY1, 0.60f);
                    }
                    else
                    {
                        vx = Mathf.Clamp(vpBox.center.x, sx0, sx1);
                        vy = Mathf.Clamp(vpBox.center.y, sy0, sy1);
                    }
                    anchorX = vx * panelSize.x;
                    anchorY = (1f - vy) * panelSize.y;
                    centerX = true;
                }
                else
                {
                    var edge = BehindCameraViewportEdge(camera, worldBounds.center);
                    anchorX = edge.x * panelSize.x;
                    anchorY = (1f - edge.y) * panelSize.y;
                    centerX = true;
                }
            }
            else if (defaultBehind)
            {
                var edge = BehindCameraViewportEdge(camera, defaultWorld);
                anchorX = edge.x * panelSize.x;
                anchorY = (1f - edge.y) * panelSize.y;
                centerX = true;
            }
            else
            {
                anchorX = vpDefault.x * panelSize.x;
                anchorY = (1f - vpDefault.y) * panelSize.y;
            }

            float left = centerX ? anchorX - lw * 0.5f : anchorX - 20f;
            return ClampToSafe(left, anchorY - ageRise, above, safeRect, lw, lh);
        }

        /// <summary>Fallback placement when a damage number's battler has no 3D actor: maps PS2 512×416 coordinates into the safe area.</summary>
        internal static Vector2 PlaceFallback(int ps2X, int ps2Y, Rect safeRect, float ageRise, int above, Vector2 labelSize)
        {
            float lw = labelSize.x > 0 && float.IsFinite(labelSize.x) ? labelSize.x : 60f;
            float lh = labelSize.y > 0 && float.IsFinite(labelSize.y) ? labelSize.y : 42f;
            float vx = ps2X > 0 || ps2Y > 0 ? Mathf.Clamp01(ps2X / 512f) : 0.5f;
            float vy = ps2X > 0 || ps2Y > 0 ? Mathf.Clamp01(ps2Y / 416f) : 0.45f;
            float left = safeRect.xMin + vx * safeRect.width - lw * 0.5f;
            float top = safeRect.yMin + vy * safeRect.height - ageRise;
            return ClampToSafe(left, top, above, safeRect, lw, lh);
        }

        /// <summary>Maps a world point behind the camera onto the viewport boundary (<c>[0..1]</c>) in its true camera-space direction.</summary>
        private static Vector2 BehindCameraViewportEdge(UnityEngine.Camera camera, Vector3 worldPoint)
        {
            var local = camera.transform.InverseTransformPoint(worldPoint);
            float dx = local.x, dy = local.y;
            float max = Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy));
            if (max < 1e-4f) return new Vector2(0.5f, 0f);
            float scale = 0.5f / max;
            return new Vector2(0.5f + dx * scale, 0.5f + dy * scale);
        }

        /// <summary>Clamps a label's top-left corner inside <paramref name="safeRect"/> with <see cref="BattleLayout.Margin"/> padding, keeping stacked numbers separated.</summary>
        private static Vector2 ClampToSafe(float left, float baseTop, int above, Rect safeRect, float lw, float lh)
        {
            float pad = BattleLayout.Margin;
            float minX = safeRect.xMin + pad;
            float maxX = Mathf.Max(minX, safeRect.xMax - pad - lw);
            float minY = safeRect.yMin + pad;
            float maxY = Mathf.Max(minY, safeRect.yMax - pad - lh);
            float clampedLeft = Mathf.Clamp(left, minX, maxX);
            float clampedBase = Mathf.Clamp(baseTop, minY, maxY);
            float stackOffset = above * PopStackStep;
            float top = clampedBase - stackOffset >= minY
                ? clampedBase - stackOffset
                : Mathf.Min(maxY, minY + stackOffset);
            return new Vector2(clampedLeft, top);
        }

        /// <summary>Every frame: the bar's motion, the request for the avatars due, and the damage numbers over their battlers.</summary>
        internal void Place()
        {
            long ticks = 0, bytes = 0;
            if (Measure) { ticks = System.Diagnostics.Stopwatch.GetTimestamp(); bytes = AllocCounter.TotalBytes(); }
            _bar.Tick(Time.unscaledDeltaTime);
            // a full Overdrive gauge breathes (the class swaps twice a second; USS transitions do the fade)
            PulseGauges((int)(Time.realtimeSinceStartup * 2) % 2 == 0);
            if ((_bar.Rows > 0 || BattleData.Shared.View.List.Window == BattleMenuView.ChangeWindow)
                && GameHost.Instance?.View.Current is { } s)
                _portraits.Request(s, BattleData.Shared.View, Time.realtimeSinceStartupAsDouble);
            else
                _portraits.StopOffscreen();
            if (Measure)
            {
                long took = System.Diagnostics.Stopwatch.GetTimestamp() - ticks;
                MeasuredTicks += took; TickTicks += took;
                long allocated = AllocCounter.Since(bytes);
                if (allocated >= 0) { if (MeasuredBytes >= 0) MeasuredBytes += allocated; }
                else MeasuredBytes = -1;
            }
            _overdrive.Place(GameHost.Instance?.View.Alpha ?? 1f);
            _cameraBar.Place(GameHost.Instance);
        }

        /// <summary>
        /// Lane B146: the damage numbers over their battlers, each frame after <see cref="StateView3D"/> (100) and
        /// <see cref="Cameras.CameraModes"/> (120) have placed the camera and posed the models (<see cref="UiFollowers"/>,
        /// 125): projected with this frame's camera at the body's drawn place, not last frame's camera or the game's update.
        /// </summary>
        internal void PlaceFollowers()
        {
            if (_popCount == 0 || Ui.Camera == null) return;
            var panelSize = new Vector2(_root.layout.width, _root.layout.height);
            if (!(panelSize.x > 0) || !(panelSize.y > 0)) return;
            var safeEl = _safe.parent; // BattleLayout.Container sits in the safe area (Ui.Safe), so no query a frame
            var safeRect = safeEl != null && safeEl.layout.width > 0 && safeEl.layout.height > 0
                ? safeEl.layout
                : SafeArea.Fit(panelSize.x, panelSize.y);
            var world = StateView3D.Instance;
            for (int i = 0; i < _popCount; i++)
            {
                var p = _pops[i];
                // lane B146: blend rising age/fade and re-read the body's drawn place each frame
                p.Follow(GameHost.Instance?.View.Current);
                var labelSize = new Vector2(p.Label.layout.width, p.Label.layout.height);
                Vector2 pos;
                if (p.HasActor)
                {
                    bool hasBounds = false;
                    Bounds bounds = default;
                    if (world != null)
                    {
                        _popRenderers.Clear();
                        if (world.Renderers(p.Slot, _popRenderers))
                        {
                            bounds = _popRenderers[0].bounds;
                            for (int r = 1; r < _popRenderers.Count; r++) bounds.Encapsulate(_popRenderers[r].bounds);
                            hasBounds = true;
                        }
                    }
                    pos = PlaceNumber(Ui.Camera, p.At, hasBounds, bounds, panelSize, safeRect, p.AgeRise, p.Above, labelSize, ref p.Anchor);
                }
                else
                {
                    pos = PlaceFallback(p.Ps2X, p.Ps2Y, safeRect, p.AgeRise, p.Above, labelSize);
                }
                Ui.Show(p.Label, true);
                p.Label.style.left = pos.x;
                p.Label.style.top = pos.y;
            }
        }

        /// <summary>
        /// Lane B14: the Esc menu's glass dims only a little, so while it is open the battle's screen UI (the turn
        /// order, gauges and command window in <see cref="BattleLayout"/>) and the damage numbers, which draw above
        /// the menu, are moved off screen and hidden. A translate, as the menu's own layers: no restyle or rebuild.
        /// </summary>
        internal void PulseGauges(bool bright)
        {
            if (!Shown) return;
            for (int i = 0; i < _gaugeActors.Count && i < _gauges.Count; i++) _gauges[i].Pulse(bright);
            for (int i = 0; i < _enemyGaugeActors.Count && i < _enemyGauges.Count; i++) _enemyGauges[i].Pulse(bright);
        }

        private void RenderEnemyOverdrives(Snapshot s, UiText text, BattleData data, bool battle)
        {
            if (_enemyOdLookRevision != Looks.LiveLook.Revision)
            {
                _enemyOdLookRevision = Looks.LiveLook.Revision;
                _enemyOd.EnableInClassList("enemy-od-classic", Looks.LiveLook.Classic);
            }
            int enemyCount = 0;
            _enemyGaugeActors.Clear();
            if (battle && data.Available && data.View.InBattle)
            {
                var view = data.View;
                int magic = s.Effects.Magic;
                var covered = EnemyOverdriveCoveredByMod;
                for (int i = 0; i < view.BattlerCount; i++)
                {
                    var info = view.Battlers[i];
                    if (!EnemyLimitRules.ShouldShow(info, view.BattleActive, magic)) continue;
                    if (covered != null && covered(info.Index)) continue;
                    if (enemyCount == _enemyGauges.Count) _enemyGauges.Add(new EnemyGauge(_enemyOd));
                    _enemyGaugeActors.Add(info.Index);
                    _enemyGauges[enemyCount++].Show(data.Name(s, text, info.Index), info);
                }
            }
            for (int i = enemyCount; i < _enemyGauges.Count; i++) Ui.Show(_enemyGauges[i].Root, false);
            Ui.Show(_enemyOd, enemyCount > 0);
        }

        /// <summary>Lane B272: test helper to show an enemy overdrive gauge in the native HUD fallback.</summary>
        internal void ShowEnemyGaugeForTest(string name, BattlerInfo info)
        {
            if (_enemyGauges.Count == 0) _enemyGauges.Add(new EnemyGauge(_enemyOd));
            _enemyGaugeActors.Clear();
            _enemyGaugeActors.Add(info.Index);
            _enemyGauges[0].Show(name, info);
            Ui.Show(_enemyOd, true);
        }

        internal bool GaugeBrightForTest(int index) =>
            (uint)index < (uint)_gauges.Count && _gauges[index].LimitBright;

        internal void ShowGaugeForTest(string name, Battler b, BattlerInfo info)
        {
            if (_gauges.Count == 0) _gauges.Add(new Gauge(_party));
            _gaugeActors.Clear();
            _gaugeActors.Add(b.Index);
            _gauges[0].Show(name, b, false, info);
        }

        internal bool Shown => _safe.style.translate.value.x.value == 0;
        internal void Cover(bool covered)
        {
            var at = covered ? new Translate(-100000, 0) : new Translate(0, 0);
            if (_safe.style.translate.value.x.value != at.x.value) _safe.style.translate = at;
            _cameraBar.Cover(covered);
            if (!covered) return;
            for (int i = 0; i < _pops.Count; i++) Ui.Show(_pops[i].Label, false);
        }

        internal void Dispose()
        {
            _cameraBar.Dispose();
            _overdrive.Dispose();
            if (Current == this) Current = null;
        }

        /// <summary>A battler's name as shown anywhere: in the player's language, lettered when fiends share it.</summary>
        internal static string Name(Snapshot s, UiText text, int index) => BattleData.Shared.Name(s, text, index);

        internal static Actor ActorOf(Snapshot s, int index)
        {
            // the battle view knows the battler's own character record; the snapshot's order is the fallback
            if (BattleData.Shared.View.Find(index) is { Slot: >= 0 } b)
                foreach (var a in s.Actors)
                    if (a.Slot == b.Slot) return a;
            int monster = index - FirstMonster;
            foreach (var a in s.Actors)
                if (index < FirstMonster ? a.Kind == 0 && a.Id == index + 1 : a.Kind == 1 && monster-- == 0) return a;
            return null;
        }

        private static VisualElement Box(VisualElement parent, string style)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(style);
            parent.Add(e);
            return e;
        }

        /// <summary>
        /// Lane B94: HP warning tiers for the battle party panel. Thresholds and class names live here so a future
        /// Lua UI config/style API (lane B91+) can expose or override them without touching <see cref="Gauge"/>.
        /// </summary>
        internal enum HpState { Normal, Low, Critical, Ko }
        internal const float LowHpThreshold = 0.5f;
        internal const float CriticalHpThreshold = 0.25f;
        internal const string HpLowClass = "party-hp-low";
        internal const string HpCriticalClass = "party-hp-critical";

        /// <summary>
        /// Classifies a party member's HP for the battle panel: KO wins over everything, 25% or less is Critical
        /// (deeper red-orange), strictly below 50% is Low (orange), and 50% or above is Normal.
        /// </summary>
        internal static HpState ClassifyHp(int hp, int maxHp, bool dead)
        {
            if (dead) return HpState.Ko;
            if (maxHp <= 0 || hp <= 0) return HpState.Critical;
            double ratio = (double)hp / maxHp;
            if (ratio <= CriticalHpThreshold) return HpState.Critical;
            if (ratio < LowHpThreshold) return HpState.Low;
            return HpState.Normal;
        }

        /// <summary>For the checks: each shown party row's actor and its live HP classes.</summary>
        internal IEnumerable<(int Actor, HpState State, bool LowClass, bool CriticalClass, bool KoClass)> HpStates()
        {
            for (int i = 0; i < _gaugeActors.Count && i < _gauges.Count; i++)
            {
                var g = _gauges[i];
                yield return (_gaugeActors[i], g.HpStateShown, g.HasHpLowClass, g.HasHpCriticalClass, g.HasKoClass);
            }
        }

        /// <summary>
        /// A party member's row: the name, HP and MP as numbers over their meters, and the Overdrive gauge (lane B21:
        /// the battle actor's own gauge, <c>+0x5bc</c> of <c>+0x5bd</c>), which glows when it is full.
        /// </summary>
        internal sealed class Gauge
        {
            internal readonly VisualElement Root;
            private readonly Label _name, _hp, _mp;
            private readonly VisualElement _hpStat, _hpFill, _mpFill, _odStat, _odFill;
            private readonly Label _od;
            private int _shownHp = -1, _shownMaxHp = -1, _shownMp = -1, _shownMaxMp = -1, _shownLimit = -1, _shownLimitMax = -1;
            private HpState _hpState;
            private bool _ko, _now, _full;
            /// <summary>The gauge as drawn (for the checks): its fill in 0..1 and whether it glows.</summary>
            internal float LimitShown { get; private set; }
            internal bool LimitGlows => _full;
            internal bool LimitBright => _bright;
            internal HpState HpStateShown => _hpState;
            internal bool HasHpLowClass => _hpStat.ClassListContains(HpLowClass);
            internal bool HasHpCriticalClass => _hpStat.ClassListContains(HpCriticalClass);
            internal bool HasKoClass => Root.ClassListContains("party-ko");
            private bool _bright;

            internal void Pulse(bool bright)
            {
                bright &= _full;
                if (bright != _bright) { _bright = bright; _odStat.EnableInClassList("party-od-bright", bright); }
            }

            internal Gauge(VisualElement parent)
            {
                Root = Box(parent, "party-row");
                _name = Ui.Label(Root, "party-name");
                (_hp, _hpFill) = Stat(Root, "HP", "hp");
                _hpStat = _hp.parent.parent;
                (_mp, _mpFill) = Stat(Root, "MP", "mp");
                (_od, _odFill) = Stat(Root, "OD", "od");
                _odStat = _od.parent.parent;
            }

            private static (Label, VisualElement) Stat(VisualElement parent, string tag, string kind)
            {
                var stat = Box(parent, "party-stat");
                stat.AddToClassList("party-stat-" + kind);
                var head = Box(stat, "party-head");
                Ui.Label(head, "party-tag", tag);
                var value = Ui.Label(head, "party-value");
                value.AddToClassList("party-value-" + kind);
                var fill = Box(Box(stat, "party-meter"), "party-fill");
                fill.AddToClassList("party-fill-" + kind);
                return (value, fill);
            }

            internal void Show(string name, Battler b, bool now, BattlerInfo info)
            {
                Ui.Show(Root, true);
                Ui.Text(_name, name);
                bool hpChanged = b.Hp != _shownHp || b.MaxHp != _shownMaxHp;
                bool koChanged = b.Dead != _ko;
                if (hpChanged)
                {
                    _shownHp = b.Hp; _shownMaxHp = b.MaxHp;
                    float ratio = b.MaxHp <= 0 ? 0 : Mathf.Clamp01((float)b.Hp / b.MaxHp);
                    _hp.text = b.Hp + " / " + b.MaxHp;
                    _hpFill.style.width = Length.Percent(ratio * 100);
                }
                if (b.Mp != _shownMp || b.MaxMp != _shownMaxMp)
                {
                    _shownMp = b.Mp; _shownMaxMp = b.MaxMp;
                    _mp.text = b.Mp + " / " + b.MaxMp;
                    _mpFill.style.width = Length.Percent(b.MaxMp <= 0 ? 0 : Mathf.Clamp01((float)b.Mp / b.MaxMp) * 100);
                }
                int limit = info?.Limit ?? 0, limitMax = info?.LimitMax ?? 0;
                if (limit != _shownLimit || limitMax != _shownLimitMax)
                {
                    _shownLimit = limit; _shownLimitMax = limitMax;
                    Ui.Show(_odStat, limitMax > 0);
                    LimitShown = limitMax <= 0 ? 0 : Mathf.Clamp01((float)limit / limitMax);
                    _odFill.style.width = Length.Percent(LimitShown * 100);
                    bool full = limitMax > 0 && limit >= limitMax;
                    if (full != _full) { _full = full; _odStat.EnableInClassList("party-od-full", full); }
                }
                if (koChanged) { _ko = b.Dead; Root.EnableInClassList("party-ko", _ko); }
                if (hpChanged || koChanged)
                {
                    var hpState = ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                    if (hpState != _hpState)
                    {
                        _hpState = hpState;
                        _hpStat.EnableInClassList(HpLowClass, hpState == HpState.Low);
                        _hpStat.EnableInClassList(HpCriticalClass, hpState == HpState.Critical);
                    }
                }
                if (now != _now) { _now = now; Root.EnableInClassList("party-now", now); }
            }
        }

        /// <summary>
        /// Lane B272: fallback enemy Overdrive gauge in <see cref="BattleHudView"/> when the game's
        /// <c>MsGetChrLimitBarFlag</c> is active and no mod window is already showing it.
        /// </summary>
        private sealed class EnemyGauge
        {
            internal readonly VisualElement Root;
            private readonly Label _name;
            private readonly VisualElement _odStat, _odFill;
            private int _shownLimit = -1, _shownLimitMax = -1;
            private bool _full, _bright;
            internal float LimitShown { get; private set; }
            internal bool LimitGlows => _full;

            internal EnemyGauge(VisualElement parent)
            {
                Root = Box(parent, "enemy-od-row");
                var head = Box(Root, "enemy-od-head");
                _name = Ui.Label(head, "enemy-od-name");
                Ui.Label(head, "party-tag", "OVERDRIVE");
                _odStat = Box(Root, "enemy-od-stat");
                var meter = Box(_odStat, "party-meter");
                _odFill = Box(meter, "party-fill");
                _odFill.AddToClassList("party-fill-od");
            }

            internal void Pulse(bool bright)
            {
                bright &= _full;
                if (bright != _bright) { _bright = bright; _odStat.EnableInClassList("party-od-bright", bright); }
            }

            internal void Show(string name, BattlerInfo info)
            {
                Ui.Show(Root, true);
                Ui.Text(_name, name);
                int limit = info.Limit, limitMax = info.LimitMax;
                if (limit != _shownLimit || limitMax != _shownLimitMax)
                {
                    _shownLimit = limit; _shownLimitMax = limitMax;
                    LimitShown = EnemyLimitRules.Fill(info);
                    _odFill.style.width = Length.Percent(LimitShown * 100f);
                    bool full = info.LimitFull;
                    if (full != _full)
                    {
                        _full = full;
                        Root.EnableInClassList("party-od-full", full);
                        _odStat.EnableInClassList("party-od-full", full);
                        if (!full && _bright) { _bright = false; _odStat.EnableInClassList("party-od-bright", false); }
                    }
                }
            }
        }

        /// <summary>Lane B146: blends a damage number's age between its last two updates so its rise and fade never step at 30 Hz.</summary>
        internal static float BlendedPopAge(int prevAge, int curAge, float alpha, bool cut, bool legacy) =>
            !legacy && !cut && prevAge >= 0 && curAge > prevAge ? Mathf.Lerp(prevAge, curAge, alpha) : curAge;

        private sealed class Pop
        {
            internal readonly Label Label;
            internal Vector3 At;
            internal float AgeRise;
            internal int Battler, Above, Ps2X, Ps2Y;
            internal ushort Slot;
            internal bool HasActor;
            /// <summary>The anchor kept for this number's life (<see cref="PlaceNumber(UnityEngine.Camera, Vector3, bool, Bounds, Vector2, Rect, float, int, Vector2, ref sbyte)"/>).</summary>
            internal sbyte Anchor = -1;
            private int _value = int.MinValue, _word = -1, _digits = -1, _age = -1, _prevAge = -1, _life;
            internal Pop(Label label) => Label = label;
            /// <summary>Lane B146: <see cref="At"/>, <see cref="AgeRise"/> and fade updated for the drawn frame.</summary>
            internal void Follow(Snapshot s)
            {
                if (HasActor && s != null && ActorOf(s, Battler) is { } a)
                    At = (BattlerPoints.Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 14f * Vector3.up;
                var view = GameHost.Instance?.View;
                float age = BlendedPopAge(_prevAge, _age, view?.Alpha ?? 1f, view?.Cut ?? true, BattlerPoints.Legacy);
                AgeRise = age * 1.2f;
                Label.style.opacity = Mathf.Clamp01((_life - age) / 5f);
            }
            /// <summary>For the checks (lane B330): the age drawn this frame, blended as <see cref="Follow"/> draws it.</summary>
            internal float DrawnAge() => BlendedPopAge(_prevAge, _age, GameHost.Instance?.View.Alpha ?? 1f, GameHost.Instance?.View.Cut ?? true, BattlerPoints.Legacy);

            internal void Update(Actor a, BattleNumber n, int above)
            {
                // a pop is reused by list position: another battler, another value or a younger age is a new number
                bool isNew = n.Battler != Battler || n.Value != _value || n.Word != _word || n.Age < _age;
                if (isNew) { Anchor = -1; _prevAge = n.Age; }
                else if (n.Age > _age) _prevAge = _age;
                _age = n.Age;
                _life = n.Life;
                Battler = n.Battler;
                Above = above;
                Ps2X = n.X;
                Ps2Y = n.Y;
                if (n.Value != _value || n.Word != _word || n.Digits != _digits)
                {
                    _value = n.Value; _word = n.Word; _digits = n.Digits;
                    string word = n.Word switch { 0x3a => "MP", 0x3b => "Miss", 0x3c => "Immune", 0x3d => "Overkill", _ => "" };
                    Label.text = n.Digits == 0 ? word : word.Length == 0 ? n.Value.ToString() : $"{n.Value} {word}";
                }
                HasActor = a != null;
                if (a != null)
                {
                    Slot = a.Slot;
                    At = (BattlerPoints.Legacy ? GameStateView.FieldPoint(a.Position) : StateView3D.BodyPoint(a)) + 14f * Vector3.up; // lane R5: where the body is drawn
                }
                AgeRise = n.Age * 1.2f;
                Label.style.opacity = Mathf.Clamp01((n.Life - n.Age) / 5f);
                Label.style.color = n.Colour == 1 ? new Color(.64f, 1f, .69f) : new Color(1f, .93f, .80f);
            }
        }
    }
}
