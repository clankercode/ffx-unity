// FFXU (lane B602, mp-world-marks): draws the labels mods stand in the field (ModWorldLabels.cs) as UI elements under the
// game's own UI. An element is styled when its label changes and only moved on the other frames.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Modding
{
    internal sealed class ModWorldLabelsView : IDisposable
    {
        private const float FontSize = 17, IconSize = 16;

        private sealed class Slot
        {
            public readonly VisualElement Root = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
            public readonly WorldIcon Icon = new WorldIcon();
            public readonly Label Text = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            public ModWorldLabel? Of;
            public int Look = -1;
            public bool Shown;
            /// <summary>In the layout: also while it is hidden beside the HUD, so its size stays the real one.</summary>
            public bool Laid;
            /// <summary>The size it was last laid out with (zero before the first time): the one size both the shown and the
            /// hidden label are placed with, so a label at the HUD's edge does not turn on and off.</summary>
            public Vector2 Size;
            public Vector2 At = new Vector2(float.NaN, float.NaN);
            public float Scale = float.NaN;

            public Slot()
            {
                var st = Root.style;
                st.position = Position.Absolute;
                st.left = 0; st.top = 0;
                st.flexDirection = FlexDirection.Row;
                st.alignItems = Align.Center;
                st.paddingLeft = 8; st.paddingRight = 8; st.paddingTop = 2; st.paddingBottom = 2;
                st.backgroundColor = new Color(.015f, .06f, .08f, .55f);
                st.borderTopLeftRadius = 9; st.borderTopRightRadius = 9; st.borderBottomLeftRadius = 9; st.borderBottomRightRadius = 9;
                st.transformOrigin = new TransformOrigin(0, 0);
                st.display = DisplayStyle.None;
                st.visibility = Visibility.Hidden;
                Icon.style.width = IconSize; Icon.style.height = IconSize;
                Root.Add(Icon);
                var tx = Text.style;
                tx.fontSize = FontSize;
                tx.unityFontStyleAndWeight = FontStyle.Bold;
                tx.whiteSpace = WhiteSpace.NoWrap;
                tx.marginLeft = 0; tx.marginRight = 0; tx.marginTop = 0; tx.marginBottom = 0;
                tx.paddingLeft = 0; tx.paddingRight = 0; tx.paddingTop = 0; tx.paddingBottom = 0;
                Root.Add(Text);
            }

            public void Show(bool on)
            {
                if (Shown == on) return;
                Shown = on;
                Root.style.visibility = on ? Visibility.Visible : Visibility.Hidden;
            }

            public void Lay(bool on)
            {
                if (!on) Show(false);
                if (Laid == on) return;
                Laid = on;
                Root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            }

            /// <summary>Free for another label.</summary>
            public void Free()
            {
                Of = null;
                Look = -1;
                Size = Vector2.zero;
                Lay(false);
            }
        }

        private readonly ModHost _host;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly List<HudKeepOut> _keepOuts = new List<HudKeepOut>(16);
        private HudKeepOut[] _keepOutArray = new HudKeepOut[48];
        /// <summary>Where this frame's labels are, so far.</summary>
        private readonly List<Rect> _drawn = new List<Rect>(ModWorldLabelRegistry.MaxPerMod);
        private readonly Func<Vector3, Vector3> _cameraPoint;
        private Camera? _camera;
        private VisualElement? _layer;
        private int _version = -1;
        private float _alpha, _drawnAlpha = -1;
        private float _shownAlpha, _cover; // the last Draw's alpha; the last frame's cover until this one's is known

        public ModWorldLabelsView(ModHost host)
        {
            _host = host;
            _cameraPoint = p => _camera!.WorldToViewportPoint(p);
        }

        internal VisualElement? LayerForTest => _layer;
        /// <summary>The layer's alpha now (0: no label is drawn), for the self-test.</summary>
        internal float Alpha => _alpha;
        internal string[] TextsForTest()
        {
            var texts = new List<string>();
            foreach (var slot in _slots) if (slot.Shown) texts.Add(slot.Text.text);
            return texts.ToArray();
        }

        /// <summary>How many labels the last frame drew.</summary>
        public int ShownLabels { get; private set; }

        /// <summary>One frame in the player: after the camera is placed, with what the game shows now.</summary>
        public void Tick(in ModWorldLabelScene scene, int room, float seconds, ModWindows? windows, ModHudView? hud)
        {
            if (!Attach()) return;
            _camera = Ui.Camera;
            _alpha = _camera == null ? 0 : ModWorldLabelRules.NextAlpha(_alpha, scene, seconds);
            int keep = 0;
            if (_alpha > 0)
            {
                keep = CollectKeepOuts(_layer!, windows, hud);
            }
            Draw(room, _alpha, _cameraPoint, _layer!.layout.size, _keepOutArray, keep);
        }

        /// <summary>How much of the picture is covered this frame (<see cref="ModWorldLabelsCover"/>, after the labels were placed).</summary>
        internal void Cover(float cover)
        {
            _cover = cover;
            Fade();
        }

        private void Fade()
        {
            float now = ModWorldLabelRules.DrawnAlpha(_shownAlpha, _cover);
            if (_layer == null || now == _drawnAlpha) return;
            _drawnAlpha = now;
            _layer.style.opacity = now;
        }

        /// <summary>What a label may not lie on: the game's HUD, the mods' anchored windows and their HUD groups. How many.</summary>
        internal int CollectKeepOuts(VisualElement layer, ModWindows? windows, ModHudView? hud)
        {
            _keepOuts.Clear();
            HudAvoidance.CollectChromeKeepOuts(layer, battle: false, includeMinimap: true, _keepOuts);
            windows?.CollectAnchoredKeepOuts(layer, _keepOuts);
            hud?.CollectDrawnKeepOuts(layer, _keepOuts);
            if (_keepOuts.Count > _keepOutArray.Length) _keepOutArray = new HudKeepOut[_keepOuts.Count * 2];
            for (int i = 0; i < _keepOuts.Count; i++) _keepOutArray[i] = _keepOuts[i];
            return _keepOuts.Count;
        }
        internal HudKeepOut[] KeepOutsForTest => _keepOutArray;

        /// <summary>Puts every label of <paramref name="room"/> over its point (<paramref name="project"/>: the camera's viewport point).</summary>
        internal void Draw(int room, float alpha, Func<Vector3, Vector3> project, Vector2 layer, HudKeepOut[] keepOuts, int keep)
        {
            _layer ??= NewLayer();
            Sync();
            bool any = alpha > 0 && layer.x > 1 && layer.y > 1;
            _shownAlpha = alpha;
            Fade();
            int shown = 0;
            _drawn.Clear();
            for (int i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                if (slot.Of is not { } label || !any || label.Room != room) { slot.Lay(false); continue; }
                Measure(slot);
                if (slot.Look != label.Look) Restyle(slot, label);
                slot.Lay(true);
                var point = project(label.World);
                float scale = ModWorldLabelRules.ScaleAt(point.z) * label.Size;
                // in a live panel its first frame only lays it out (hidden), so it is never placed by a guess
                bool measured = slot.Size.x > 1 || slot.Root.panel == null;
                float clear = slot.Shown ? 0 : ModWorldLabelRules.HudHysteresis;
                if (!ModWorldLabelRules.TryPlace(point, SizeOf(slot, label), scale, layer, keepOuts, keep, out var at, clear)
                    || !measured) { slot.Show(false); continue; }
                at = ModWorldLabelRules.Stacked(at, _drawn);
                if (!ModWorldLabelRules.ClearOfHud(at, keepOuts, keep, clear)) { slot.Show(false); continue; }
                _drawn.Add(at);
                slot.Show(true);
                shown++;
                if (!Near(slot.At, at.position)) { slot.At = at.position; slot.Root.style.translate = new Translate(at.x, at.y); }
                if (!(Mathf.Abs(slot.Scale - scale) < .004f)) { slot.Scale = scale; slot.Root.style.scale = new Scale(new Vector2(scale, scale)); }
            }
            ShownLabels = shown;
        }

        private static bool Near(Vector2 a, Vector2 b) => Mathf.Abs(a.x - b.x) < .1f && Mathf.Abs(a.y - b.y) < .1f;

        /// <summary>Takes the size the last layout gave it. A frame without one (not in the layout then) keeps the size it had.</summary>
        private static void Measure(Slot slot)
        {
            if (!slot.Laid || slot.Look < 0) return;
            float w = slot.Root.layout.width, h = slot.Root.layout.height;
            if (w > 1 && h > 1) slot.Size = new Vector2(w, h);
        }

        /// <summary>Its laid-out size; an estimate where nothing is laid out (a layer without a panel). A label whose text just changed keeps the size of
        /// the text before for that one frame.</summary>
        private static Vector2 SizeOf(Slot slot, ModWorldLabel label)
        {
            return slot.Size.x > 1 ? slot.Size
                : new Vector2(16 + (label.Icon != MarkerKind.None ? IconSize + 6 : 0) + label.Text.Length * FontSize * .55f, FontSize * 1.2f + 4);
        }

        private void Sync()
        {
            if (_version == _host.WorldLabels.Version) return;
            _version = _host.WorldLabels.Version;
            var labels = _host.WorldLabels.Labels;
            while (_slots.Count < labels.Count) { var made = new Slot(); _slots.Add(made); _layer!.Add(made.Root); }
            // a removed label's element goes to the end, so the labels after it keep theirs (and their sizes)
            for (int i = 0, left = _slots.Count; left > 0; left--)
            {
                var slot = _slots[i];
                if (slot.Of is { Removed: false }) { i++; continue; }
                slot.Free();
                _slots.RemoveAt(i);
                _slots.Add(slot);
            }
            for (int i = 0; i < _slots.Count; i++)
            {
                var of = i < labels.Count ? labels[i] : null;
                if (ReferenceEquals(_slots[i].Of, of)) continue;
                _slots[i].Free();
                _slots[i].Of = of;
            }
        }

        private static void Restyle(Slot slot, ModWorldLabel label)
        {
            slot.Look = label.Look;
            var colour = new Color32((byte)(label.Rgb >> 16), (byte)(label.Rgb >> 8), (byte)label.Rgb, 255);
            slot.Text.text = label.Text;
            slot.Text.style.color = (Color)colour;
            slot.Text.style.display = label.Text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            slot.Icon.Set(label.Icon, colour);
            slot.Icon.style.display = label.Icon != MarkerKind.None ? DisplayStyle.Flex : DisplayStyle.None;
            slot.Icon.style.marginRight = label.Text.Length > 0 ? 6 : 0;
        }

        private static VisualElement NewLayer()
        {
            var layer = new VisualElement { name = "mod-world-labels", pickingMode = PickingMode.Ignore };
            var st = layer.style;
            st.position = Position.Absolute;
            st.left = 0; st.top = 0; st.right = 0; st.bottom = 0;
            return layer;
        }

        /// <summary>Under the game's UI in the live document; built again when that document was.</summary>
        private bool Attach()
        {
            if (_layer?.panel != null) return true;
            if (Ui.Instance is not { } ui || ui.GetComponent<UIDocument>() is not { } doc || doc.rootVisualElement is not { } root) return false;
            _layer?.RemoveFromHierarchy();
            _layer = NewLayer();
            _slots.Clear();
            _version = -1;
            _drawnAlpha = -1;
            UiOrder.AddUnderGameUi(root, _layer);
            return true;
        }

        public void Dispose()
        {
            _layer?.RemoveFromHierarchy();
            _layer = null;
            _slots.Clear();
        }

        /// <summary>A label's icon: the map's shapes for the same names, drawn when it changes.</summary>
        private sealed class WorldIcon : VisualElement
        {
            private MarkerKind _kind;
            private Color _colour;

            public WorldIcon()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Paint;
            }

            public void Set(MarkerKind kind, Color colour)
            {
                if (_kind == kind && _colour == colour) return;
                _kind = kind; _colour = colour;
                MarkDirtyRepaint();
            }

            private void Paint(MeshGenerationContext context)
            {
                if (_kind == MarkerKind.None) return;
                var p = context.painter2D;
                var c = contentRect.center;
                float r = Mathf.Min(contentRect.width, contentRect.height) * .5f;
                p.fillColor = _colour;
                p.strokeColor = _colour;
                p.lineWidth = r * .24f;
                Vector2 At(float x, float y) => new Vector2(c.x + x * r, c.y - y * r);
                switch (_kind)
                {
                    case MarkerKind.OtherPlayer: Shape(p, At(0, .95f), At(.75f, -.85f), At(0, -.4f), At(-.75f, -.85f)); break;
                    case MarkerKind.Waypoint:
                        p.BeginPath(); p.Arc(At(0, .3f), r * .6f, 0, 360); p.Fill();
                        Shape(p, At(.55f, .06f), At(0, -.95f), At(-.55f, .06f));
                        break;
                    case MarkerKind.Ping:
                        p.BeginPath(); p.Arc(c, r * .38f, 0, 360); p.Fill();
                        p.BeginPath(); p.Arc(c, r * .82f, 0, 360); p.Stroke();
                        break;
                    case MarkerKind.SaveSphere:
                        p.BeginPath(); p.Arc(c, r * .5f, 0, 360); p.Fill();
                        p.BeginPath(); p.Arc(c, r * .85f, 0, 360); p.Stroke();
                        break;
                    case MarkerKind.Exit: Shape(p, At(0, .9f), At(.9f, 0), At(0, -.9f), At(-.9f, 0)); break;
                    case MarkerKind.Chest: Shape(p, At(-.9f, .65f), At(.9f, .65f), At(.9f, -.65f), At(-.9f, -.65f)); break;
                    case MarkerKind.Primer:
                        Shape(p, At(-.95f, .65f), At(-.08f, .5f), At(-.08f, -.7f), At(-.95f, -.55f));
                        Shape(p, At(.95f, .65f), At(.08f, .5f), At(.08f, -.7f), At(.95f, -.55f));
                        break;
                    default:
                        p.BeginPath();
                        for (int k = 0; k < 10; k++)
                        {
                            float a = Mathf.PI * (.5f + k * .2f), d = (k & 1) == 0 ? .98f : .45f;
                            if (k == 0) p.MoveTo(At(Mathf.Cos(a) * d, Mathf.Sin(a) * d)); else p.LineTo(At(Mathf.Cos(a) * d, Mathf.Sin(a) * d));
                        }
                        p.ClosePath(); p.Fill();
                        break;
                }
            }

            private static void Shape(Painter2D p, Vector2 a, Vector2 b, Vector2 c)
            {
                p.BeginPath(); p.MoveTo(a); p.LineTo(b); p.LineTo(c); p.ClosePath(); p.Fill();
            }

            private static void Shape(Painter2D p, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
            {
                p.BeginPath(); p.MoveTo(a); p.LineTo(b); p.LineTo(c); p.LineTo(d); p.ClosePath(); p.Fill();
            }
        }
    }
}
