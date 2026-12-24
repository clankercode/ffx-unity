// FFXU (lane mp-figures-polish): one figure's name tag as UI elements: the plate with the name, and the line from a plate
// that moved up down to its figure's head. A tag that is not seen stays in the layout: an element taken out of it has no
// size, and without its size a tag could only be placed a frame after its figure came.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.Field
{
    internal sealed class RemoteFigureLabel
    {
        // rich text off: a name is another player's text and is drawn letter by letter
        private readonly Label _plate = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
        private readonly VisualElement _line = new VisualElement { pickingMode = PickingMode.Ignore };
        // what the elements were last given: a style is written only when it changes
        private string _text = "";
        private Color32 _color;
        private float _alpha = -1f, _length = -1f;
        private Vector2 _at = new Vector2(float.NaN, 0f), _lineAt = new Vector2(float.NaN, 0f);
        private bool _lined;

        /// <summary>The plate is drawn (as far as its opacity lets it).</summary>
        public bool Seen { get; private set; }

        /// <summary>The plate as it was last laid out, seen or not; no size (or NaN) before the first layout.</summary>
        public Vector2 Size => _plate.layout.size;

        /// <summary>A tag in <paramref name="layer"/>, not seen until <see cref="See"/>.</summary>
        public RemoteFigureLabel(VisualElement layer)
        {
            var st = _plate.style;
            st.position = Position.Absolute;
            st.left = 0; st.top = 0;
            st.fontSize = 18;
            st.whiteSpace = WhiteSpace.NoWrap;
            st.marginLeft = st.marginRight = st.marginTop = st.marginBottom = 0;
            st.paddingLeft = st.paddingRight = 7; st.paddingTop = st.paddingBottom = 1;
            // a dark plate: a pale name on sand or sky could not be read by its outline alone
            // the panel blends in linear light: at 0.72 red on sunlit sand had a contrast of 1.3, at 0.94 one of 3.6
            st.backgroundColor = new Color(0.02f, 0.04f, 0.08f, 0.94f);
            st.borderTopLeftRadius = st.borderTopRightRadius = st.borderBottomLeftRadius = st.borderBottomRightRadius = 4;
            st.visibility = Visibility.Hidden;
            layer.Add(_plate);
            // under every plate: it passes behind the tags between its own and the head
            var ln = _line.style;
            ln.position = Position.Absolute;
            ln.left = 0; ln.top = 0; ln.width = 1; ln.height = 1;
            ln.transformOrigin = new TransformOrigin(0, 0, 0);
            ln.display = DisplayStyle.None;
            layer.Insert(0, _line);
        }

        public void Look(string name, Color32 color)
        {
            if (!string.Equals(_text, name, StringComparison.Ordinal)) _plate.text = _text = name;
            if (color.r == _color.r && color.g == _color.g && color.b == _color.b && color.a == _color.a) return;
            _color = color;
            _plate.style.color = (Color)color;
            _line.style.backgroundColor = (Color)color;
        }

        /// <summary>Shows or hides the plate; a hidden one keeps its size and loses its line.</summary>
        public void See(bool seen)
        {
            if (!seen) HideLine();
            if (Seen == seen) return;
            Seen = seen;
            _plate.style.visibility = seen ? Visibility.Visible : Visibility.Hidden;
        }

        public void Fade(float alpha)
        {
            if (alpha > 0.995f) alpha = 1f;
            if (alpha == _alpha) return;
            _alpha = alpha;
            _plate.style.opacity = _line.style.opacity = alpha;
        }

        /// <summary>Puts the plate's upper left corner at <paramref name="at"/>.</summary>
        public void Place(Vector2 at)
        {
            if (at == _at) return;
            _at = at;
            _plate.style.translate = new Translate(at.x, at.y);
        }

        /// <summary>The line, from <paramref name="at"/> down by <paramref name="length"/>.</summary>
        public void ShowLine(Vector2 at, float length)
        {
            if (at != _lineAt) { _lineAt = at; _line.style.translate = new Translate(at.x, at.y); }
            if (length != _length) { _length = length; _line.style.scale = new Scale(new Vector3(1f, length, 1f)); }
            if (_lined) return;
            _lined = true;
            _line.style.display = DisplayStyle.Flex;
        }

        public void HideLine()
        {
            if (!_lined) return;
            _lined = false;
            _line.style.display = DisplayStyle.None;
        }

        public void Remove()
        {
            _plate.RemoveFromHierarchy();
            _line.RemoveFromHierarchy();
        }
    }
}
