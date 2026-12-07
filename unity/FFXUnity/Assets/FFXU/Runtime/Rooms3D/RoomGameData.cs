// FFXU (lane R13, rooms-3d): what a painted 2D room's rebuild needs of the level's game data: each 2D scene's fixed
// camera and walk-mesh page. Ported in part from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581),
// godot/src/Remaster/MapGameData.cs (SceneCamera). Copyright (c) the gd-ffx contributors. Licensed under MIT OR
// Apache-2.0 (see THIRD-PARTY-NOTICES.md). Changes for Unity: Newtonsoft reader, Unity space, per-scene pages.
#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    /// <summary>A 2D scene's fixed camera as the map file has it (<c>YNSC</c> block), already in Unity space.</summary>
    public readonly struct SceneCameraData
    {
        public readonly int Scene;
        /// <summary>Eye and target in Unity world units (the block's tenth of field units, times 10).</summary>
        public readonly Vector3 Eye, Target;
        /// <summary>The camera's up, Unity space, unit length (Vector3.up when the block has none).</summary>
        public readonly Vector3 Up;
        /// <summary>The block's field of view (degrees): horizontal over the PS2's 4:3 frame.</summary>
        public readonly float FovDegrees;
        public readonly int YOffset;
        public SceneCameraData(int scene, Vector3 eye, Vector3 target, Vector3 up, float fovDegrees, int yOffset)
        {
            Scene = scene; Eye = eye; Target = target; Up = up; FovDegrees = fovDegrees; YOffset = yOffset;
        }
        /// <summary>Whether the block sets a camera (3D maps mostly have a zeroed one).</summary>
        public bool Sets => FovDegrees > 0 && (Eye - Target).sqrMagnitude > 1e-8f;
        /// <summary>The game's vertical field of view (radians): <c>2 atan(0.75 tan(fov / 2))</c> (rcbgSceneSetMatrix).</summary>
        public float VerticalFov => 2f * Mathf.Atan(.75f * Mathf.Tan(FovDegrees * Mathf.Deg2Rad / 2f));
    }

    /// <summary>One walk-mesh page in Unity space: the walkable triangles only (kinds other than 1 and 14).</summary>
    public sealed class WalkPage
    {
        public int Page;
        public Vector3[] Vertices = Array.Empty<Vector3>();
        /// <summary>Three indices a walkable triangle.</summary>
        public int[] Triangles = Array.Empty<int>();
    }

    /// <summary>
    /// The scene cameras and walk pages of the map file a level's event uses (<c>ffxu_classic_map_game_data</c>),
    /// read from the player's own files at run time (nothing of it is kept).
    /// </summary>
    public sealed class RoomGameData
    {
        public string Level = "";
        public readonly Dictionary<int, SceneCameraData> Cameras = new Dictionary<int, SceneCameraData>();
        public readonly List<WalkPage> Pages = new List<WalkPage>();

        /// <summary>A field-space point in Unity space, the mapping the characters use (field x, y, z: Unity x, -y, z).</summary>
        public static Vector3 Field(float x, float y, float z) => GameStateView.FieldPoint(new Vector3(x, y, z));

        /// <summary>The walk page a 2D scene stands on: page n for scene n (all 24 multi-scene rooms), else the lowest.</summary>
        public WalkPage? PageFor(int scene)
        {
            WalkPage? lowest = null;
            foreach (var p in Pages)
            {
                if (p.Page == scene) return p;
                if (p.Page < 7 && (lowest == null || p.Page < lowest.Page)) lowest = p;
            }
            return lowest;
        }

        /// <summary>
        /// Reads <paramref name="json"/> for map number <paramref name="map"/> (the event with that number, else the
        /// first with a map file). Null for an empty or broken answer.
        /// </summary>
        public static RoomGameData? Parse(string json, int map)
        {
            if (string.IsNullOrEmpty(json)) return null;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }
            var data = new RoomGameData { Level = (string?)root["level"] ?? "" };
            string? wanted = null;
            if (root["events"] is JArray events)
            {
                foreach (var e in events)
                    if (e is JObject o && (int?)o["map"] == map && (string?)o["mapFile"] is string f) { wanted = f; break; }
                if (wanted == null)
                    foreach (var e in events)
                        if (e is JObject o && (string?)o["mapFile"] is string f) { wanted = f; break; }
            }
            if (root["mapFiles"] is not JObject files) return data;
            JToken? file = wanted != null ? files[wanted] : null;
            if (file == null)
                foreach (var p in files.Properties())
                    if (p.Value["cameras"] is JArray any && any.Count > 0) { file = p.Value; break; }
            if (file == null) return data;
            if (file["cameras"] is JArray cameras)
                foreach (var c in cameras)
                {
                    if (Vec(c["eye"]) is not { } eye || Vec(c["target"]) is not { } target) continue;
                    var up = Vec(c["up"]) is { } u && u.sqrMagnitude > 1e-12f ? Field(u.x, u.y, u.z).normalized : Vector3.up;
                    var cam = new SceneCameraData((int?)c["scene"] ?? 0, Field(eye.x, eye.y, eye.z) * 10f,
                        Field(target.x, target.y, target.z) * 10f, up, (float?)c["fov"] ?? 0, (int?)c["yOffset"] ?? 0);
                    if (cam.Sets && !data.Cameras.ContainsKey(cam.Scene)) data.Cameras[cam.Scene] = cam;
                }
            if (file["walkMeshes"] is JArray pages)
                foreach (var page in pages)
                    if (ReadPage(page) is { } w) data.Pages.Add(w);
            return data;
        }

        private static Vector3? Vec(JToken? t)
        {
            if (t is not JArray a || a.Count < 3) return null;
            float x = (float)a[0], y = (float)a[1], z = (float)a[2];
            return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z) ? new Vector3(x, y, z) : (Vector3?)null;
        }

        private static WalkPage? ReadPage(JToken page)
        {
            if (page["vertices"] is not JArray v || page["triangles"] is not JArray t || v.Count < 9 || t.Count < 7) return null;
            int count = v.Count / 3;
            var verts = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float x = (float)v[3 * i], y = (float)v[3 * i + 1], z = (float)v[3 * i + 2];
                if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z)) return null;
                verts[i] = Field(x, y, z);
            }
            var tris = new List<int>(t.Count / 7 * 3);
            for (int i = 0; i + 6 < t.Count; i += 7)
            {
                int kind = (int)(long)t[i + 6] & 0x7f;
                if (kind == 1 || kind == 14) continue; // closed to everyone, closed to the player: not floor
                int a = (int)(long)t[i], b = (int)(long)t[i + 1], c = (int)(long)t[i + 2];
                if ((uint)a >= (uint)count || (uint)b >= (uint)count || (uint)c >= (uint)count) return null;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            return new WalkPage { Page = (int?)page["page"] ?? 7, Vertices = verts, Triangles = tris.ToArray() };
        }
    }
}
