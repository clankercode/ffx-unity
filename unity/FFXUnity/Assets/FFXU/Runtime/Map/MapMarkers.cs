#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using FFXU.Api;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.RoomMap
{
    public enum MarkerKind : byte { None, Player, Party, Person, Creature, SaveSphere, Chest, Exit, Ping }

    /// <summary>
    /// One thing marked on the map. The game's own markers and any other source's (a multiplayer layer's
    /// players, fiends and pings) are the same thing to the view.
    /// </summary>
    public struct MapMarker
    {
        /// <summary>Where it is, in Unity space (<see cref="AtField"/> takes the game's field space).</summary>
        public Vector3 Position;
        /// <summary>The shape it is drawn with.</summary>
        public MarkerKind Icon;
        public Color32 Colour;
        /// <summary>Its size against the icon's own (1).</summary>
        public float Size;
        /// <summary>Beyond the minimap's edge it stays on the rim with a pointer; otherwise it is not drawn there.</summary>
        public bool Pinned;
        /// <summary>The way it faces (the game's yaw, radians), for icons that point; NaN for none.</summary>
        public float Facing;
        /// <summary>Shown beside it in the room map (null: none). Keep the same string while it does not change.</summary>
        public string? Label;
        /// <summary>Drawing order, low first: 0 exits, 1 people, 2 things to walk to, 3 other sources, 4 the player.</summary>
        public byte Layer;

        /// <summary>A marker of <paramref name="icon"/> with that icon's colour, order and rim behaviour.</summary>
        public static MapMarker Of(MarkerKind icon, Vector3 position) => new()
        {
            Position = position, Icon = icon, Colour = MapMarkers.Colour(icon), Size = 1, Facing = float.NaN,
            Pinned = icon is MarkerKind.Exit or MarkerKind.SaveSphere or MarkerKind.Chest or MarkerKind.Ping,
            Layer = (byte)(icon switch { MarkerKind.Exit => 0, MarkerKind.SaveSphere or MarkerKind.Chest => 2, MarkerKind.Ping => 3, MarkerKind.Player => 4, _ => 1 })
        };

        /// <summary>The same, from a point in the game's field space (y down).</summary>
        public static MapMarker AtField(MarkerKind icon, Vector3 field) => Of(icon, GameStateView.FieldPoint(field));
    }

    /// <summary>The frame's markers. Refilled every frame; it never grows, so filling it allocates nothing.</summary>
    public sealed class MapMarkerList
    {
        private readonly MapMarker[] _items;
        public int Count { get; private set; }
        public MapMarkerList(int capacity) => _items = new MapMarker[capacity];
        public ref readonly MapMarker this[int index] => ref _items[index];
        public void Clear() => Count = 0;
        /// <summary>False when the list is full (the marker is dropped).</summary>
        public bool Add(in MapMarker marker)
        {
            if (Count >= _items.Length) return false;
            _items[Count++] = marker;
            return true;
        }
    }

    /// <summary>
    /// Something that puts markers on the map. Called once a frame while the map shows, on the main thread;
    /// it must not allocate. Register with <see cref="MapMarkers.Register"/>.
    /// </summary>
    public interface IMapMarkerSource
    {
        void Collect(MapMarkerList markers);
    }

    /// <summary>What the map marks, from the game's live state only: nothing is guessed.</summary>
    public static class MapMarkers
    {
        private static readonly List<IMapMarkerSource> Others = new();
        /// <summary>The sources besides the game's own.</summary>
        public static IReadOnlyList<IMapMarkerSource> Sources => Others;
        public static void Register(IMapMarkerSource source) { if (!Others.Contains(source)) Others.Add(source); }
        public static void Unregister(IMapMarkerSource source) => Others.Remove(source);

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
            MarkerKind.Exit => new Color32(255, 200, 104, 255),
            MarkerKind.Ping => new Color32(255, 240, 150, 255),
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
            MarkerKind.Ping => 2.6f,
            _ => 3
        };

        internal static int Shape(MarkerKind kind) => kind switch
        {
            MarkerKind.Player => 1, MarkerKind.SaveSphere => 2, MarkerKind.Chest => 3, MarkerKind.Exit => 4, _ => 0
        };
        internal const int PointerShape = 5, PulseShape = 6;
        /// <summary>The quad's half size over the shape's radius (the shader's PAD).</summary>
        internal const float Pad = 2.2f;

        /// <summary>How a marker is drawn this frame (bits): on the picture, on the minimap's rim, a thing that keeps clear of other things.</summary>
        public const byte Drawn = 1, OnRim = 2, Thing = 4;

        /// <summary>
        /// Moves the things (exits, save spheres, chests, pings) apart on the screen so that none hides another and
        /// none sits under marker <paramref name="keep"/> (the player, which does not move; -1 for none). People
        /// stay where they stand. Things on the same spot part in a fixed direction, so the picture does not
        /// flicker. Allocates nothing.
        /// </summary>
        public static void Spread(Vector2[] at, float[] radius, byte[] how, int count, int keep, float gap)
        {
            bool kept = keep >= 0 && keep < count && (how[keep] & Drawn) != 0;
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i == keep || (how[i] & (Drawn | Thing)) != (Drawn | Thing)) continue;
                    for (int j = i + 1; j < count; j++)
                        if (j != keep && (how[j] & (Drawn | Thing)) == (Drawn | Thing))
                            Part(ref at[i], ref at[j], radius[i] + radius[j] + gap, .5f, i * 7 + j);
                }
                if (!kept) continue;
                for (int i = 0; i < count; i++)
                {
                    if (i == keep || (how[i] & (Drawn | Thing)) != (Drawn | Thing)) continue;
                    var still = at[keep];
                    Part(ref at[i], ref still, radius[i] + radius[keep] + gap, 1, i);
                }
            }
        }

        private static void Part(ref Vector2 a, ref Vector2 b, float apart, float share, int seed)
        {
            var d = a - b;
            float distance = d.magnitude;
            if (distance >= apart) return;
            if (distance < 1e-3f) { float angle = seed * 2.39996f + .6f; d = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)); }
            else d /= distance;
            a += d * ((apart - distance) * share);
            b -= d * ((apart - distance) * (1 - share));
        }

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
