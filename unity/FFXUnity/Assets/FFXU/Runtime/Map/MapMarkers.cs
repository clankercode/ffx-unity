#nullable enable
using System;
using System.Runtime.InteropServices;
using FFXU.Api;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.RoomMap
{
    public enum MarkerKind : byte { None, Player, Party, Person, Creature, SaveSphere, Chest, Exit }

    /// <summary>What the map marks, from the game's live state only: nothing is guessed.</summary>
    public static class MapMarkers
    {
        /// <summary>
        /// A character's marker from its kind (0 party, 1 monster, 2 NPC, 3 aeon, 5 object) and model. Of the
        /// objects only two are marked: the save sphere (<c>f001</c> on every map) and the treasure chests
        /// (<c>f002</c> and the Al Bhed <c>f170</c>, the only two models the game's scripts give the chest's
        /// open stand to). Weapons, props and skeletons are not marked.
        /// </summary>
        public static MarkerKind Classify(byte kind, string model, bool player)
        {
            if (player) return MarkerKind.Player;
            switch (kind)
            {
                case 0: return MarkerKind.Party;
                case 2: return MarkerKind.Person;
                case 1: case 3: return MarkerKind.Creature;
                case 5: return model == "f001" ? MarkerKind.SaveSphere : model == "f002" || model == "f170" ? MarkerKind.Chest : MarkerKind.None;
                default: return MarkerKind.None;
            }
        }

        /// <summary>
        /// Whether the character is in the room: not hidden by an event, an effect or a battle, not faded out and
        /// not parked at zero size. The distance cull (hidden bits 8 and 0x20) does not count: the map shows the
        /// people the game's camera cannot see.
        /// </summary>
        public static bool Present(Actor a) => (a.Hidden & ~0x28) == 0 && a.Alpha > 0 && !GameStateView.ZeroSize(a.World);

        /// <summary>The ground direction a character faces (the game's yaw turns from +x towards +z).</summary>
        public static Vector3 Facing(float yaw) => new(Mathf.Cos(yaw), 0, Mathf.Sin(yaw));

        public static Color32 Colour(MarkerKind kind) => kind switch
        {
            MarkerKind.Player => new Color32(255, 214, 122, 255),
            MarkerKind.Party => new Color32(126, 232, 196, 255),
            MarkerKind.Person => new Color32(214, 233, 240, 255),
            MarkerKind.Creature => new Color32(255, 150, 120, 255),
            MarkerKind.SaveSphere => new Color32(104, 200, 255, 255),
            MarkerKind.Chest => new Color32(240, 176, 74, 255),
            MarkerKind.Exit => new Color32(190, 255, 214, 255),
            _ => new Color32(255, 255, 255, 255)
        };

        /// <summary>The marker's radius in the UI's units.</summary>
        public static float Radius(MarkerKind kind) => kind switch
        {
            MarkerKind.Player => 6.6f,
            MarkerKind.Party => 3.6f,
            MarkerKind.Person => 2.7f,
            MarkerKind.Creature => 3.1f,
            MarkerKind.SaveSphere => 4.6f,
            MarkerKind.Chest => 4.2f,
            MarkerKind.Exit => 4.4f,
            _ => 3
        };

        internal static int Shape(MarkerKind kind) => kind switch
        {
            MarkerKind.Player => 1, MarkerKind.SaveSphere => 2, MarkerKind.Chest => 3, MarkerKind.Exit => 4, _ => 0
        };
        internal const int PointerShape = 5, PulseShape = 6;
        /// <summary>The quad's half size over the shape's radius (the shader's PAD).</summary>
        internal const float Pad = 2.2f;

        /// <summary>
        /// Where a marker goes in a round frame of <paramref name="radius"/> pixels: itself when inside, else
        /// (only with <paramref name="pin"/>) on the rim towards it, fading with its distance beyond the rim.
        /// </summary>
        public static bool PlaceInCircle(Vector2 at, float radius, float inset, bool pin, out Vector2 placed, out float alpha, out bool pinned)
        {
            float limit = Mathf.Max(radius - inset, 1), distance = at.magnitude;
            placed = at; alpha = 1; pinned = false;
            if (distance <= limit) return true;
            if (!pin) return false;
            pinned = true;
            placed = at / distance * limit;
            alpha = Mathf.Clamp01(1 - (distance - limit) / (radius * 2.5f));
            alpha = .35f + .65f * alpha;
            return true;
        }
    }

    /// <summary>The frame's markers as one mesh of quads, refilled each frame without allocating.</summary>
    internal sealed class MarkerMesh : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex { public Vector3 Position; public Color32 Colour; public Vector4 Uv, Data; }
        public const int Capacity = 192;
        private NativeArray<Vertex> _vertices = new(Capacity * 4, Allocator.Persistent);
        public readonly Mesh Mesh = new() { name = "Map markers", hideFlags = HideFlags.HideAndDontSave };
        public int Count { get; private set; }
        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        public MarkerMesh()
        {
            Mesh.MarkDynamic();
            Mesh.SetVertexBufferParams(Capacity * 4,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4));
            var indices = new ushort[Capacity * 6];
            for (int q = 0; q < Capacity; q++)
            {
                int i = q * 6, v = q * 4;
                indices[i] = (ushort)v; indices[i + 1] = (ushort)(v + 1); indices[i + 2] = (ushort)(v + 2);
                indices[i + 3] = (ushort)v; indices[i + 4] = (ushort)(v + 2); indices[i + 5] = (ushort)(v + 3);
            }
            Mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            Mesh.SetIndexBufferData(indices, 0, 0, indices.Length, Quiet);
            Mesh.subMeshCount = 1;
            Mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
        }

        public void Clear() => Count = 0;

        /// <summary>
        /// One marker: its centre in pixels from the picture's centre, the way its top points (a unit vector),
        /// its shape and radius in pixels.
        /// </summary>
        public void Add(Vector2 centre, Vector2 up, int shape, float radius, Color32 colour, float variant = 0, float pulse = 0)
        {
            if (Count >= Capacity) return;
            float half = radius * MapMarkers.Pad;
            var right = new Vector2(up.y, -up.x) * half;
            up *= half;
            var data = new Vector4(shape, radius, variant, pulse);
            int v = Count++ * 4;
            _vertices[v] = new Vertex { Position = centre - right - up, Colour = colour, Uv = new Vector4(-1, -1), Data = data };
            _vertices[v + 1] = new Vertex { Position = centre + right - up, Colour = colour, Uv = new Vector4(1, -1), Data = data };
            _vertices[v + 2] = new Vertex { Position = centre + right + up, Colour = colour, Uv = new Vector4(1, 1), Data = data };
            _vertices[v + 3] = new Vertex { Position = centre - right + up, Colour = colour, Uv = new Vector4(-1, 1), Data = data };
        }

        public void Upload()
        {
            if (Count > 0) Mesh.SetVertexBufferData(_vertices, 0, 0, Count * 4, 0, Quiet);
            Mesh.SetSubMesh(0, new SubMeshDescriptor(0, Count * 6) { firstVertex = 0, vertexCount = Count * 4 }, Quiet);
        }

        public void Dispose()
        {
            if (_vertices.IsCreated) _vertices.Dispose();
            UnityEngine.Object.Destroy(Mesh);
        }
    }
}
