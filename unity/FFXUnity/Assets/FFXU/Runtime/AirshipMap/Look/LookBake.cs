// FFXU (lane B463b, airship-map-design): the looks' bakes and meshes, all made at run time from the LookField.
// Terraces: a stack of cut cards (a shoal card, the coast card, then one card per height band chosen so each band holds
// about the same share of the land). Each card's outline is the zero line of one field f_k = min(H - t_k, -(S - s_k) * G),
// so the card's top (clipped in its shader) and its wall (marching squares here) are cut along the same line.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.AirshipMapLooks
{
    /// <summary>One stack of cards: thresholds and heights in stage units. Index 0 is the shoal, 1 the coast, 2.. the bands.</summary>
    internal sealed class LookTerraces
    {
        /// <summary>How steeply the signed coast distance counts against the height band (field units per stage unit).</summary>
        public const float SignedGain = 0.08f;
        /// <summary>The height threshold that never binds (the shoal and coast cards are cut by the coast alone).</summary>
        public const float NoHeight = -1000f;

        public readonly float[] HeightAt;   // t_k on the field's display height
        public readonly float[] SignedAt;   // s_k on the signed coast distance (stage units, + out at sea)
        public readonly float[] Top;        // y of each card's top
        public int Count => Top.Length;

        public LookTerraces(float[] heightAt, float[] signedAt, float[] top)
        {
            HeightAt = heightAt;
            SignedAt = signedAt;
            Top = top;
        }

        /// <summary>Card k's field at one grid cell: inside where it is at least 0.</summary>
        public float Field(int k, float height, float signed)
            => Mathf.Min(height - HeightAt[k], -(signed - SignedAt[k]) * SignedGain);

        /// <summary>
        /// A stack for <paramref name="field"/>: a shoal card <paramref name="shoalReach"/> out from the coast, the coast card,
        /// then <paramref name="bands"/> cards at the land's height quantiles (each band about the same share of the land).
        /// </summary>
        public static LookTerraces Make(LookField field, int bands, float shoalReach, float shoalTop, float coastTop, float card)
        {
            var t = LandQuantiles(field, bands);
            int count = bands + 2;
            var h = new float[count];
            var s = new float[count];
            var y = new float[count];
            h[0] = NoHeight; s[0] = shoalReach; y[0] = shoalTop;
            h[1] = NoHeight; s[1] = 0f; y[1] = coastTop;
            for (int k = 0; k < bands; k++)
            {
                h[k + 2] = t[k];
                s[k + 2] = 0f;
                y[k + 2] = coastTop + (k + 1) * card;
            }
            return new LookTerraces(h, s, y);
        }

        /// <summary>The <paramref name="bands"/> thresholds that split the land's heights into bands + 1 equal shares,
        /// kept at least a small step apart (a flat island would otherwise stack empty cards).</summary>
        internal static float[] LandQuantiles(LookField field, int bands)
        {
            // a 4096-bin histogram of the land's display heights (0..1): quantiles to 1/4096 without sorting floats
            const int bins = 4096;
            var hist = new int[bins];
            int land = 0;
            for (int i = 0; i < field.Height.Length; i++)
            {
                if (field.Signed[i] >= 0f) continue;
                hist[Mathf.Clamp((int)(field.Height[i] * bins), 0, bins - 1)]++;
                land++;
            }
            var result = new float[bands];
            if (land == 0)
            {
                for (int k = 0; k < bands; k++) result[k] = (k + 1f) / (bands + 1f);
                return result;
            }
            float last = -1f;
            int bin = 0, seen = 0;
            for (int k = 0; k < bands; k++)
            {
                int want = (int)((k + 1L) * land / (bands + 1));
                while (bin < bins - 1 && seen + hist[bin] <= want) seen += hist[bin++];
                float v = Mathf.Max((bin + 0.5f) / bins, last + 0.02f);
                result[k] = v;
                last = v;
            }
            return result;
        }

        /// <summary>The height of the stack's top at every grid cell (0 on open sea).</summary>
        public float[] Heights(LookField field)
        {
            var y = new float[field.N * field.N];
            for (int i = 0; i < y.Length; i++)
            {
                float top = 0f;
                for (int k = 0; k < Count; k++)
                    if (Field(k, field.Height[i], field.Signed[i]) >= 0f) top = Top[k];
                y[i] = top;
            }
            return y;
        }
    }

    internal static class LookBake
    {
        /// <summary>
        /// Soft sun visibility (1 lit, 0 shadowed) over a height grid in stage units, the sun toward
        /// <paramref name="toSun"/>: three rays per cell a few degrees apart (a soft paper shadow), then a light blur.
        /// Cells far out at sea (beyond <paramref name="reach"/> from the coast) are lit without marching.
        /// </summary>
        public static float[] Sun(LookField field, float[] heights, Vector3 toSun, float reach)
        {
            int n = field.N;
            float cell = field.Cell;
            var dir = new Vector2(toSun.x, toSun.z);
            float flat = dir.magnitude;
            var vis = new float[n * n];
            if (flat < 1e-4f)
            {
                for (int i = 0; i < vis.Length; i++) vis[i] = 1f;
                return vis;
            }
            dir /= flat;
            float baseElev = Mathf.Atan2(toSun.y, flat);
            float maxH = 0f;
            for (int i = 0; i < heights.Length; i++) maxH = Mathf.Max(maxH, heights[i]);
            var spread = new[] { -0.06f, 0f, 0.06f }; // radians: the sun's apparent size, softened for paper
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int at = j * n + i;
                if (field.Signed[at] > reach) { vis[at] = 1f; continue; }
                float h0 = heights[at];
                float lit = 0f;
                for (int r = 0; r < spread.Length; r++)
                {
                    float rise = Mathf.Tan(Mathf.Clamp(baseElev + spread[r], 0.05f, 1.5f));
                    float maxRun = (maxH - h0) / rise;
                    bool blocked = false;
                    for (float run = cell * 0.75f; run <= maxRun; run += cell * 0.5f)
                    {
                        float gx = i + dir.x * run / cell, gy = j + dir.y * run / cell;
                        int xi = Mathf.RoundToInt(gx), yi = Mathf.RoundToInt(gy);
                        if (xi < 0 || yi < 0 || xi >= n || yi >= n) break;
                        if (heights[yi * n + xi] > h0 + run * rise + 1e-3f) { blocked = true; break; }
                    }
                    if (!blocked) lit += 1f;
                }
                vis[at] = lit / spread.Length;
            }
            return LookField.Blur(vis, n, 0.9f * n / 512f);
        }

        /// <summary>
        /// Contact shade (1 open, lower in corners): how much higher ground stands within <paramref name="radius"/>
        /// stage units around each cell, per <paramref name="step"/> of rise, so a wall's foot darkens softly.
        /// </summary>
        public static float[] Contact(LookField field, float[] heights, float radius, float step, float strength)
        {
            int n = field.N;
            float cell = field.Cell;
            var ao = new float[n * n];
            const int dirs = 12;
            var rings = new[] { 0.35f, 0.7f, 1f };
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int at = j * n + i;
                if (field.Signed[at] > radius * 2f) { ao[at] = 1f; continue; }
                float h0 = heights[at], occ = 0f, weight = 0f;
                for (int d = 0; d < dirs; d++)
                {
                    float a = d * (Mathf.PI * 2f / dirs);
                    float cx = Mathf.Cos(a), cy = Mathf.Sin(a);
                    for (int r = 0; r < rings.Length; r++)
                    {
                        float run = rings[r] * radius / cell;
                        int xi = Mathf.Clamp(Mathf.RoundToInt(i + cx * run), 0, n - 1);
                        int yi = Mathf.Clamp(Mathf.RoundToInt(j + cy * run), 0, n - 1);
                        float w = 1f - rings[r] * 0.6f;
                        occ += Mathf.Clamp01((heights[yi * n + xi] - h0) / step) * w;
                        weight += w;
                    }
                }
                ao[at] = 1f - strength * occ / Mathf.Max(weight, 1e-4f);
            }
            return LookField.Blur(ao, n, 1.1f * n / 512f);
        }

        /// <summary>
        /// The walls of every card: marching squares on each card's field at 0, each segment stood up from the card below
        /// (<paramref name="floor"/> for the first) to the card's top. uv0 = (distance along the wall in stage units,
        /// 0 at the foot .. 1 at the top), uv1.x = card index. Normals point out of the card.
        /// </summary>
        public static Mesh Walls(LookField field, LookTerraces stack, float floor)
        {
            int n = field.N;
            var verts = new List<Vector3>(1 << 16);
            var norms = new List<Vector3>(1 << 16);
            var uv0 = new List<Vector2>(1 << 16);
            var uv1 = new List<Vector2>(1 << 16);
            var tris = new List<int>(1 << 17);
            var f = new float[n * n];
            for (int k = 0; k < stack.Count; k++)
            {
                for (int i = 0; i < f.Length; i++) f[i] = stack.Field(k, field.Height[i], field.Signed[i]);
                float bottom = k == 0 ? floor : stack.Top[k - 1];
                float top = stack.Top[k];
                float along = 0f;
                MarchingSquares(f, n, (a, b) =>
                {
                    var pa = Grid(a, n);
                    var pb = Grid(b, n);
                    var seg = pb - pa;
                    float len = seg.magnitude;
                    if (len < 1e-5f) return;
                    // out of the card = toward falling f: the side of the segment where f is lower
                    var mid = (a + b) * 0.5f;
                    var normal = new Vector3(seg.y, 0f, -seg.x) / len;
                    float probe = LookField.SampleGrid(f, n, mid.x + normal.x * 0.5f, mid.y + normal.z * 0.5f);
                    if (probe > 0f) normal = -normal;
                    int v = verts.Count;
                    verts.Add(new Vector3(pa.x, bottom, pa.y));
                    verts.Add(new Vector3(pb.x, bottom, pb.y));
                    verts.Add(new Vector3(pb.x, top, pb.y));
                    verts.Add(new Vector3(pa.x, top, pa.y));
                    for (int q = 0; q < 4; q++)
                    {
                        norms.Add(normal);
                        uv1.Add(new Vector2(k, 0f));
                    }
                    uv0.Add(new Vector2(along, 0f));
                    uv0.Add(new Vector2(along + len, 0f));
                    uv0.Add(new Vector2(along + len, 1f));
                    uv0.Add(new Vector2(along, 1f));
                    along += len;
                    tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                    tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
                });
            }
            var mesh = new Mesh { name = "FFXU airship look walls", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            mesh.SetTriangles(tris, 0, true);
            return mesh;
        }

        /// <summary>
        /// The card tops: for each card, the 32-cell tiles of the board its outline touches, as flat quads at the card's
        /// top (uv0 = board uv, uv1.x = card index); the shader cuts the outline. Tiles keep the overdraw near one card.
        /// </summary>
        public static Mesh Tops(LookField field, LookTerraces stack, int tile)
        {
            int n = field.N;
            int tiles = (n + tile - 1) / tile;
            var verts = new List<Vector3>();
            var uv0 = new List<Vector2>();
            var uv1 = new List<Vector2>();
            var tris = new List<int>();
            for (int k = 0; k < stack.Count; k++)
            {
                for (int ty = 0; ty < tiles; ty++)
                for (int tx = 0; tx < tiles; tx++)
                {
                    bool any = false;
                    for (int j = Math.Max(0, ty * tile - 2); j < Math.Min(n, (ty + 1) * tile + 2) && !any; j++)
                    for (int i = Math.Max(0, tx * tile - 2); i < Math.Min(n, (tx + 1) * tile + 2); i++)
                    {
                        int at = j * n + i;
                        if (stack.Field(k, field.Height[at], field.Signed[at]) > -0.02f) { any = true; break; }
                    }
                    if (!any) continue;
                    float u0 = (float)(tx * tile) / n, v0 = (float)(ty * tile) / n;
                    float u1 = Mathf.Min(1f, (float)((tx + 1) * tile) / n), v1 = Mathf.Min(1f, (float)((ty + 1) * tile) / n);
                    int v = verts.Count;
                    float y = stack.Top[k];
                    verts.Add(LookField.Stage(u0, v0, y));
                    verts.Add(LookField.Stage(u1, v0, y));
                    verts.Add(LookField.Stage(u1, v1, y));
                    verts.Add(LookField.Stage(u0, v1, y));
                    uv0.Add(new Vector2(u0, v0)); uv0.Add(new Vector2(u1, v0));
                    uv0.Add(new Vector2(u1, v1)); uv0.Add(new Vector2(u0, v1));
                    for (int q = 0; q < 4; q++) uv1.Add(new Vector2(k, 0f));
                    tris.Add(v); tris.Add(v + 2); tris.Add(v + 1);
                    tris.Add(v); tris.Add(v + 3); tris.Add(v + 2);
                }
            }
            var mesh = new Mesh { name = "FFXU airship look tops", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uv0);
            mesh.SetUVs(1, uv1);
            var up = new Vector3[verts.Count];
            for (int i = 0; i < up.Length; i++) up[i] = Vector3.up;
            mesh.SetNormals(up);
            mesh.SetTriangles(tris, 0, true);
            return mesh;
        }

        /// <summary>A flat rectangle at <paramref name="y"/> over the board's uv rect <paramref name="uv"/>, grown by
        /// <paramref name="margin"/> stage units (uv runs past 0..1 on the margin), facing up.</summary>
        public static Mesh Sheet(float y, float margin)
        {
            float m = margin / LookField.StageSize;
            var mesh = new Mesh { name = "FFXU airship look sheet", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(new List<Vector3>
            {
                LookField.Stage(-m, -m, y), LookField.Stage(1f + m, -m, y),
                LookField.Stage(1f + m, 1f + m, y), LookField.Stage(-m, 1f + m, y),
            });
            mesh.SetUVs(0, new List<Vector2> { new Vector2(-m, -m), new Vector2(1f + m, -m), new Vector2(1f + m, 1f + m), new Vector2(-m, 1f + m) });
            mesh.SetNormals(new List<Vector3> { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0, true);
            return mesh;
        }

        /// <summary>The board's four sides from <paramref name="bottom"/> to <paramref name="top"/>, grown by
        /// <paramref name="margin"/> (uv0 = (distance along the rim in stage units, 0 bottom .. 1 top)). Facing out, or
        /// in toward the board (<paramref name="inward"/>: a frame's inner wall).</summary>
        public static Mesh Rim(float bottom, float top, float margin, bool inward = false)
        {
            float m = margin / LookField.StageSize;
            var c = new[]
            {
                LookField.Stage(-m, -m, 0f), LookField.Stage(1f + m, -m, 0f),
                LookField.Stage(1f + m, 1f + m, 0f), LookField.Stage(-m, 1f + m, 0f),
            };
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float along = 0f;
            for (int s = 0; s < 4; s++)
            {
                Vector3 a = c[s], b = c[(s + 1) % 4];
                // the corners run counter-clockwise seen from above, so up × along points out of the board
                var normal = Vector3.Cross(Vector3.up, b - a).normalized;
                if (inward) normal = -normal;
                float len = (b - a).magnitude;
                int v = verts.Count;
                verts.Add(new Vector3(a.x, bottom, a.z)); verts.Add(new Vector3(b.x, bottom, b.z));
                verts.Add(new Vector3(b.x, top, b.z)); verts.Add(new Vector3(a.x, top, a.z));
                for (int q = 0; q < 4; q++) norms.Add(normal);
                uvs.Add(new Vector2(along, 0f)); uvs.Add(new Vector2(along + len, 0f));
                uvs.Add(new Vector2(along + len, 1f)); uvs.Add(new Vector2(along, 1f));
                along += len;
                // the winding that faces the normal's way (Unity: Cross(b - a, c - a) points at the viewer of a front face)
                if (Vector3.Dot(Vector3.Cross(verts[v + 1] - verts[v], verts[v + 2] - verts[v]), normal) > 0f)
                {
                    tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                    tris.Add(v); tris.Add(v + 2); tris.Add(v + 3);
                }
                else
                {
                    tris.Add(v); tris.Add(v + 2); tris.Add(v + 1);
                    tris.Add(v); tris.Add(v + 3); tris.Add(v + 2);
                }
            }
            var mesh = new Mesh { name = "FFXU airship look rim", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            return mesh;
        }

        /// <summary>A flat frame at <paramref name="y"/> around the board, from <paramref name="inner"/> to
        /// <paramref name="inner"/> + <paramref name="width"/> stage units out from its edge, facing up (uv0 = stage xz).</summary>
        public static Mesh Frame(float y, float inner, float width)
        {
            float h = LookField.StageSize * 0.5f, a = h + inner, b = h + inner + width;
            var verts = new List<Vector3>
            {
                new Vector3(-b, y, -b), new Vector3(b, y, -b), new Vector3(b, y, b), new Vector3(-b, y, b),
                new Vector3(-a, y, -a), new Vector3(a, y, -a), new Vector3(a, y, a), new Vector3(-a, y, a),
            };
            var uvs = new List<Vector2>();
            var norms = new List<Vector3>();
            foreach (var v in verts)
            {
                uvs.Add(new Vector2(v.x, v.z));
                norms.Add(Vector3.up);
            }
            // four trapezoids (outer edge i..i+1, inner edge i+4..i+5), wound to face up
            var tris = new List<int>();
            for (int i = 0; i < 4; i++)
            {
                int o0 = i, o1 = (i + 1) % 4, i0 = i + 4, i1 = (i + 1) % 4 + 4;
                tris.Add(o0); tris.Add(i0); tris.Add(o1);
                tris.Add(o1); tris.Add(i0); tris.Add(i1);
            }
            var mesh = new Mesh { name = "FFXU airship look frame", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            return mesh;
        }

        /// <summary>An upright cylinder from y 0 to <paramref name="height"/> (a pin's needle), normals out, no caps.</summary>
        public static Mesh Cylinder(float radius, float height, int segments)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int s = 0; s <= segments; s++)
            {
                float a = s * Mathf.PI * 2f / segments;
                var n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                verts.Add(n * radius); verts.Add(n * radius + Vector3.up * height);
                norms.Add(n); norms.Add(n);
                uvs.Add(new Vector2((float)s / segments, 0f)); uvs.Add(new Vector2((float)s / segments, 1f));
            }
            for (int s = 0; s < segments; s++)
            {
                int v = s * 2;
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 3);
                tris.Add(v); tris.Add(v + 3); tris.Add(v + 2);
            }
            var mesh = new Mesh { name = "FFXU airship look cylinder", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            FaceOut(mesh);
            return mesh;
        }

        /// <summary>A UV sphere of <paramref name="radius"/> about the origin (a pin's head).</summary>
        public static Mesh Sphere(float radius, int lon, int lat)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            for (int j = 0; j <= lat; j++)
            {
                float t = Mathf.PI * j / lat;
                for (int i = 0; i <= lon; i++)
                {
                    float a = Mathf.PI * 2f * i / lon;
                    var n = new Vector3(Mathf.Sin(t) * Mathf.Cos(a), Mathf.Cos(t), Mathf.Sin(t) * Mathf.Sin(a));
                    verts.Add(n * radius);
                    norms.Add(n);
                    uvs.Add(new Vector2((float)i / lon, (float)j / lat));
                }
            }
            for (int j = 0; j < lat; j++)
            for (int i = 0; i < lon; i++)
            {
                int a = j * (lon + 1) + i, b = a + lon + 1;
                tris.Add(a); tris.Add(b); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
            }
            var mesh = new Mesh { name = "FFXU airship look sphere", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            FaceOut(mesh);
            return mesh;
        }

        /// <summary>Winds every triangle to face along its vertices' normals (Unity's front: clockwise seen from the
        /// front), so a builder need not get each winding right by hand.</summary>
        internal static void FaceOut(Mesh mesh)
        {
            var v = mesh.vertices;
            var n = mesh.normals;
            var t = mesh.triangles;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                Vector3 face = Vector3.Cross(b - a, c - a);
                Vector3 want = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
                // Unity's front face is clockwise seen from the front, where Cross(b - a, c - a) points at the viewer
                if (Vector3.Dot(face, want) < 0f) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
            }
            mesh.triangles = t;
        }

        /// <summary>A <paramref name="cells"/>² grid over the board (uv0 = board uv) at y 0: the relief shaders lift it
        /// from the field texture in the vertex stage.</summary>
        public static Mesh Grid(int cells)
        {
            int side = cells + 1;
            var verts = new Vector3[side * side];
            var uvs = new Vector2[side * side];
            var norms = new Vector3[side * side];
            for (int j = 0; j < side; j++)
            for (int i = 0; i < side; i++)
            {
                float u = (float)i / cells, v = (float)j / cells;
                verts[j * side + i] = LookField.Stage(u, v, 0f);
                uvs[j * side + i] = new Vector2(u, v);
                norms[j * side + i] = Vector3.up;
            }
            var tris = new int[cells * cells * 6];
            int t = 0;
            for (int j = 0; j < cells; j++)
            for (int i = 0; i < cells; i++)
            {
                int a = j * side + i;
                tris[t++] = a; tris[t++] = a + side + 1; tris[t++] = a + 1;
                tris[t++] = a; tris[t++] = a + side; tris[t++] = a + side + 1;
            }
            var mesh = new Mesh { name = "FFXU airship look grid", indexFormat = IndexFormat.UInt32, hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.normals = norms;
            mesh.triangles = tris;
            // the shader lifts the grid: give it room so it is never culled
            mesh.bounds = new Bounds(Vector3.up * 5f, new Vector3(LookField.StageSize, 12f, LookField.StageSize));
            return mesh;
        }

        /// <summary>Stage position of grid coordinates (cell centres at integers).</summary>
        private static Vector2 Grid(Vector2 g, int n)
            => new Vector2(((g.x + 0.5f) / n - 0.5f) * LookField.StageSize, ((g.y + 0.5f) / n - 0.5f) * LookField.StageSize);

        /// <summary>
        /// Marching squares on <paramref name="f"/> at 0 over the cell-centre lattice: each square that the zero line
        /// crosses gives one or two segments (grid coordinates, edge points interpolated linearly). Saddles are split by
        /// the square's centre value. Squares on the grid's rim close outlines that run off the board.
        /// </summary>
        internal static void MarchingSquares(float[] f, int n, Action<Vector2, Vector2> segment)
        {
            for (int j = -1; j < n; j++)
            for (int i = -1; i < n; i++)
            {
                float a = At(f, n, i, j), b = At(f, n, i + 1, j), c = At(f, n, i + 1, j + 1), d = At(f, n, i, j + 1);
                int code = (a >= 0f ? 1 : 0) | (b >= 0f ? 2 : 0) | (c >= 0f ? 4 : 0) | (d >= 0f ? 8 : 0);
                if (code == 0 || code == 15) continue;
                // edge points: bottom (a-b), right (b-c), top (d-c), left (a-d)
                Vector2 eb = new Vector2(i + Cross(a, b), j);
                Vector2 er = new Vector2(i + 1, j + Cross(b, c));
                Vector2 et = new Vector2(i + Cross(d, c), j + 1);
                Vector2 el = new Vector2(i, j + Cross(a, d));
                switch (code)
                {
                    case 1: case 14: segment(el, eb); break;
                    case 2: case 13: segment(eb, er); break;
                    case 3: case 12: segment(el, er); break;
                    case 4: case 11: segment(er, et); break;
                    case 6: case 9: segment(eb, et); break;
                    case 7: case 8: segment(el, et); break;
                    case 5:
                    case 10:
                    {
                        bool centre = (a + b + c + d) * 0.25f >= 0f;
                        if ((code == 5) == centre) { segment(el, et); segment(eb, er); }
                        else { segment(el, eb); segment(er, et); }
                        break;
                    }
                }
            }
        }

        // Outside the grid every card's field is "out", so outlines that reach the rim close there.
        private static float At(float[] f, int n, int i, int j) => i < 0 || j < 0 || i >= n || j >= n ? -1f : f[j * n + i];

        private static float Cross(float a, float b)
        {
            float d = a - b;
            return Mathf.Abs(d) < 1e-6f ? 0.5f : Mathf.Clamp01(a / d);
        }
    }
}
