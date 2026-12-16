#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// A round avatar: one slot of the portraits' texture drawn as a disc (a triangle fan, so no mask or stencil is
    /// needed and the bar's avatars batch together). Draws nothing until the slot has a picture. The picture itself
    /// changes every frame in the texture; the disc is built again only when its slot or the picture's size changes.
    /// </summary>
    internal sealed class PortraitElement : VisualElement
    {
        private const int Segments = 28;
        private static readonly Vector2[] Rim = MakeRim();
        private readonly BattlePortraits _portraits;
        private int _cell = -1, _size;
        private bool _ready;

        private static Vector2[] MakeRim()
        {
            var rim = new Vector2[Segments];
            for (int i = 0; i < Segments; i++)
            {
                float angle = i * 2 * Mathf.PI / Segments;
                rim[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            }
            return rim;
        }

        internal PortraitElement(BattlePortraits portraits)
        {
            _portraits = portraits;
            pickingMode = PickingMode.Ignore;
            AddToClassList("ctb-portrait");
            generateVisualContent += Generate;
        }

        /// <summary>Shows <paramref name="cell"/> (-1 none); true when its picture is there.</summary>
        internal bool Show(int cell)
        {
            bool ready = _portraits.Ready(cell);
            int size = _portraits.Size(cell);
            if (cell == _cell && ready == _ready && size == _size) return ready;
            _cell = cell; _ready = ready; _size = size;
            LivePicture.Watch(this, ready ? _portraits.Texture : null); // lane B471: through the one door
            MarkDirtyRepaint();
            return ready;
        }

        private void Generate(MeshGenerationContext context)
        {
            if (!_ready || !LivePicture.Live(_portraits.Texture)) return; // lane B471: through the one door
            var rect = contentRect;
            if (rect.width < 1 || rect.height < 1) return;
            var cell = _portraits.Uv(_cell);
            var mesh = context.Allocate(Segments + 1, Segments * 3, _portraits.Texture);
            Vector2 centre = rect.center, half = rect.size * .5f;
            var tint = new Color32(255, 255, 255, 255);
            // the element's y runs down, the texture's v up
            Vector2 Uv(Vector2 unit) => new Vector2(
                cell.x + cell.width * (.5f + .5f * unit.x), cell.y + cell.height * (.5f - .5f * unit.y));
            mesh.SetNextVertex(new Vertex { position = new Vector3(centre.x, centre.y, Vertex.nearZ), tint = tint, uv = Uv(Vector2.zero) });
            for (int i = 0; i < Segments; i++)
                mesh.SetNextVertex(new Vertex
                {
                    position = new Vector3(centre.x + half.x * Rim[i].x, centre.y + half.y * Rim[i].y, Vertex.nearZ),
                    tint = tint, uv = Uv(Rim[i])
                });
            for (int i = 0; i < Segments; i++)
            {
                mesh.SetNextIndex(0);
                mesh.SetNextIndex((ushort)(1 + i));
                mesh.SetNextIndex((ushort)(1 + (i + 1) % Segments));
            }
        }
    }
}
