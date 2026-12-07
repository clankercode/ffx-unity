// FFXU (lane R13, rooms-3d): the dressing hook (design 7.5): content gives a painted room's layer its own mesh.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    /// <summary>
    /// Meshes registered by a room's key (<c>kami01</c>), 2D scene and layer, as gd-ffx's <c>ffx_layer = "scene:layer"</c>
    /// metadata does: a rebuilt room draws the registered mesh in place of that layer's plane, with the layer's picture
    /// projected onto it from the scene's fixed camera (so from the game's camera it still looks like the painting, and
    /// from anywhere else it has the mesh's shape). Meshes are in world space (the room's: the walk mesh's units). A room
    /// already built keeps what it was built with; the next visit takes the new registration.
    /// </summary>
    public static class RoomDressing
    {
        private readonly struct Entry
        {
            public readonly Mesh Mesh;
            public readonly string Owner;
            public Entry(Mesh mesh, string owner) { Mesh = mesh; Owner = owner; }
        }

        private static readonly Dictionary<string, Entry> Meshes = new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>Goes up on every change (a test or view can see that the registry moved).</summary>
        public static int Revision { get; private set; }

        /// <summary>The key a layer is registered by: <c>"kami01:0:5"</c>.</summary>
        public static string Key(string room, int scene, int layer) =>
            $"{Looks.ShadowRule.Key(room).ToLowerInvariant()}:{scene}:{layer}";

        /// <summary>
        /// Gives layer (<paramref name="scene"/>, <paramref name="layer"/>) of <paramref name="room"/> (a level or its key)
        /// the mesh <paramref name="mesh"/>; <paramref name="owner"/> names who did (a mod's id) so it can take them back.
        /// A later registration for the same layer replaces an earlier one. Null clears it.
        /// </summary>
        public static void Register(string room, int scene, int layer, Mesh? mesh, string owner = "")
        {
            if (string.IsNullOrEmpty(room) || scene < 0 || layer < 0) return;
            string key = Key(room, scene, layer);
            if (mesh == null) { if (Meshes.Remove(key)) Revision++; return; }
            Meshes[key] = new Entry(mesh, owner ?? "");
            Revision++;
        }

        /// <summary>Takes back everything <paramref name="owner"/> registered (a mod turned off or reloaded).</summary>
        public static int Clear(string owner)
        {
            var gone = new List<string>();
            foreach (var kv in Meshes) if (kv.Value.Owner == owner) gone.Add(kv.Key);
            foreach (var k in gone) Meshes.Remove(k);
            if (gone.Count > 0) Revision++;
            return gone.Count;
        }

        /// <summary>Removes every registration (tests).</summary>
        internal static void ClearAll() { Meshes.Clear(); Revision++; }

        /// <summary>The mesh registered for the layer, or null.</summary>
        public static Mesh? Find(string room, int scene, int layer) =>
            Meshes.TryGetValue(Key(room, scene, layer), out var e) && e.Mesh != null ? e.Mesh : null;

        public static int Count => Meshes.Count;
    }
}
