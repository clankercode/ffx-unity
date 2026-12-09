// FFXU (lane R13, rooms-3d): the arithmetic of a painted room rebuilt in 3D, pure (tested). After gd-ffx
// (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/Remaster/RebuiltRoom.cs (Unproject, ReadLayers,
// DepthOf). Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0 (see THIRD-PARTY-NOTICES.md).
// Changes for Unity: Unity camera space, the 16:9 window's horizontal scale, every vertex of a layer's own mesh.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    /// <summary>
    /// A 2D scene's fixed camera as a projector: where a PS2 screen pixel at a view distance is in the world, and back.
    /// From the game's camera a point unprojected here lands on the very pixel the flat layer pass draws it at (the
    /// 16:9 window's squeeze and the map's pan included), so a plane through such points draws the layer unchanged.
    /// </summary>
    public readonly struct RoomProjector
    {
        public readonly Vector3 Eye;
        public readonly Quaternion Rotation;
        /// <summary>Half tangents: x per unit of PS2 x ((px - 256) / 256), y per unit of PS2 y.</summary>
        public readonly float TanX, TanY;
        /// <summary>The main camera's clip y above the layers' (<c>1.5 map_pan</c> when squeezed, else 0).</summary>
        public readonly float MapPanY;

        public RoomProjector(Vector3 eye, Quaternion rotation, float tanX, float tanY, float mapPanY)
        {
            Eye = eye; Rotation = rotation; TanX = tanX; TanY = tanY; MapPanY = mapPanY;
        }

        /// <summary>
        /// The projector for <paramref name="camera"/> (its vertical field of view) in a window squeezed or not, with the
        /// map's own pan <paramref name="mapPan"/> (<c>Camera.MapPan</c>). Squeezed rooms keep the PS2's 4:3 camera: x
        /// spans <c>tan(fovY/2) * 4/3</c>; unsqueezed 2D screens fill the 16:9 frame (<c>* 16/9</c>).
        /// </summary>
        public static RoomProjector For(SceneCameraData camera, bool squeezed, float mapPan) =>
            For(camera.Eye, LookAt(camera.Eye, camera.Target, camera.Up), camera.VerticalFov, squeezed, mapPan);

        public static RoomProjector For(Vector3 eye, Quaternion rotation, float fovY, bool squeezed, float mapPan)
        {
            float tanY = Mathf.Tan(fovY / 2f);
            float squeeze = squeezed ? 4f / 3f : 1f;
            return new RoomProjector(eye, rotation, tanY * MapLayers.PaintingAspect / squeeze, tanY, squeezed ? 1.5f * mapPan : 0f);
        }

        /// <summary>A camera at <paramref name="eye"/> looking at <paramref name="target"/> (Unity: +z forward).</summary>
        public static Quaternion LookAt(Vector3 eye, Vector3 target, Vector3 up)
        {
            var forward = target - eye;
            if (forward.sqrMagnitude < 1e-12f) return Quaternion.identity;
            if (up.sqrMagnitude < 1e-12f || Vector3.Cross(forward, up).sqrMagnitude < 1e-12f) up = Vector3.up;
            return Quaternion.LookRotation(forward, up);
        }

        public Vector3 Forward => Rotation * Vector3.forward;

        /// <summary>Where PS2 pixel (<paramref name="px"/>, <paramref name="py"/>) at view distance <paramref name="d"/> is.</summary>
        public Vector3 Unproject(float px, float py, float d)
        {
            float nx = (px - 256f) / 256f, ny = -(py - 224f) / 224f + MapPanY;
            return Eye + Rotation * new Vector3(nx * d * TanX, ny * d * TanY, d);
        }

        /// <summary>The PS2 pixel a world point is drawn at, and its view distance (negative: behind the camera).</summary>
        public Vector2 Project(Vector3 world, out float depth)
        {
            var v = Quaternion.Inverse(Rotation) * (world - Eye);
            depth = v.z;
            if (Mathf.Abs(v.z) < 1e-6f) return new Vector2(float.NaN, float.NaN);
            float nx = v.x / (v.z * TanX), ny = v.y / (v.z * TanY) - MapPanY;
            return new Vector2(256f + 256f * nx, 224f - 224f * ny);
        }

        /// <summary>
        /// The view matrix the projected-layer shader takes (<c>_SceneView</c>): world to the projector's camera space,
        /// looking down -z (as <c>Camera.worldToCameraMatrix</c>).
        /// </summary>
        public Matrix4x4 View => Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(Eye, Rotation, Vector3.one).inverse;

        /// <summary>The shader's <c>_SceneTan</c>.</summary>
        public Vector4 Tan => new Vector4(TanX, TanY, 0, 0);
    }

    /// <summary>A layer's picture on the PS2 screen: its pixel rectangle and the UVs at its corners (separable affine).</summary>
    public readonly struct LayerFit
    {
        public readonly Vector4 Rect, Uv;
        /// <summary>The largest distance (PS2 pixels) between a vertex's UV and the fit's (0 for every quad in the census
        /// but four slightly keystoned ones, at most 0.63).</summary>
        public readonly float Residual;
        public LayerFit(Vector4 rect, Vector4 uv, float residual) { Rect = rect; Uv = uv; Residual = residual; }
        public bool Valid => Rect.z - Rect.x > 1e-3f && Rect.w - Rect.y > 1e-3f;
    }

    /// <summary>The rebuild's arithmetic on a layer mesh (Unity glTF space: x is minus the PS2 pixel x).</summary>
    public static class RoomGeometry
    {
        /// <summary>The PS2 pixel of a layer mesh vertex (glTFast mirrors x on import).</summary>
        public static Vector2 Pixel(Vector3 v) => new Vector2(-v.x, v.y);

        /// <summary>The view distance a layer vertex is drawn at: <c>10 z</c>, inside the far plane (the layer shader's).</summary>
        public static float DepthOf(float z, float farMax) => Mathf.Min(10f * z, farMax);

        /// <summary>
        /// The separable affine fit of a layer's UVs to its pixels (u from x, v from y, least squares) over the mesh's
        /// bounding rectangle: what the projected-layer shader samples by.
        /// </summary>
        public static LayerFit Fit(IReadOnlyList<Vector3> vertices, IReadOnlyList<Vector2> uvs)
        {
            int n = Math.Min(vertices.Count, uvs.Count);
            if (n < 3) return default;
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            double sx = 0, sy = 0, sxx = 0, syy = 0, su = 0, sv = 0, sxu = 0, syv = 0;
            for (int i = 0; i < n; i++)
            {
                var p = Pixel(vertices[i]);
                var uv = uvs[i];
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
                sx += p.x; sy += p.y; sxx += (double)p.x * p.x; syy += (double)p.y * p.y;
                su += uv.x; sv += uv.y; sxu += (double)p.x * uv.x; syv += (double)p.y * uv.y;
            }
            static (double A, double B) Line(int count, double s, double ss, double t, double st)
            {
                double den = count * ss - s * s;
                if (Math.Abs(den) < 1e-9) return (0, t / count);
                double a = (count * st - s * t) / den;
                return (a, (t - a * s) / count);
            }
            var (au, bu) = Line(n, sx, sxx, su, sxu);
            var (av, bv) = Line(n, sy, syy, sv, syv);
            double residual = 0;
            for (int i = 0; i < n; i++)
            {
                var p = Pixel(vertices[i]);
                if (Math.Abs(au) > 1e-12) residual = Math.Max(residual, Math.Abs(au * p.x + bu - uvs[i].x) / Math.Abs(au));
                if (Math.Abs(av) > 1e-12) residual = Math.Max(residual, Math.Abs(av * p.y + bv - uvs[i].y) / Math.Abs(av));
            }
            var rect = new Vector4(minX, minY, maxX, maxY);
            var uvRect = new Vector4((float)(au * minX + bu), (float)(av * minY + bv), (float)(au * maxX + bu), (float)(av * maxY + bv));
            return new LayerFit(rect, uvRect, (float)residual);
        }

        /// <summary>
        /// The plane a layer becomes: each vertex of its own mesh unprojected from the scene's projector at its depth (so
        /// polygons and layers at two depths stay as they are), facing the camera. Writes into the given lists.
        /// </summary>
        public static void Plane(IReadOnlyList<Vector3> vertices, in RoomProjector projector, float farMax,
            List<Vector3> outVertices, List<Vector3> outNormals)
        {
            outVertices.Clear(); outNormals.Clear();
            var toward = -projector.Forward;
            for (int i = 0; i < vertices.Count; i++)
            {
                var p = Pixel(vertices[i]);
                outVertices.Add(projector.Unproject(p.x, p.y, DepthOf(vertices[i].z, farMax)));
                outNormals.Add(toward);
            }
        }

        /// <summary>
        /// A plane's projective UVs: <paramref name="a"/> gets (u d, v d), <paramref name="b"/> gets (d, 0), d the vertex's
        /// view distance; the shader divides per pixel, so the picture is exact from the scene camera (also where a layer's
        /// UVs are not quite affine in its pixels, or a layer sits at two depths).
        /// </summary>
        public static void ProjectiveUvs(IReadOnlyList<Vector3> vertices, IReadOnlyList<Vector2> uvs, float farMax,
            List<Vector2> a, List<Vector2> b)
        {
            a.Clear(); b.Clear();
            for (int i = 0; i < vertices.Count && i < uvs.Count; i++)
            {
                float d = DepthOf(vertices[i].z, farMax);
                a.Add(uvs[i] * d);
                b.Add(new Vector2(d, 0));
            }
        }

        /// <summary>Width (world units) of the full-coverage inner floor skirt around walk-mesh boundary edges (covers character collision inset and bridges NPC island gaps).</summary>
        public const float FloorInnerMargin = 3.5f;
        /// <summary>Total width (world units) of the soft-fading floor skirt around walk-mesh boundary edges (fades smoothly to 0 so shadows never shear off at a hard edge).</summary>
        public const float FloorOuterMargin = 9.0f;
        /// <summary>Alpha at the inner/outer skirt boundary: core + inner skirt (&gt;= this) also write floor depth.</summary>
        public const float FloorInnerAlpha = 0.85f;

        /// <summary>
        /// The floor of a walk page: one triangle each (own vertices, so each keeps its face's normal), normals turned up
        /// (the page's triangles wind either way once field space is mirrored).
        /// </summary>
        public static void Floor(WalkPage page, List<Vector3> outVertices, List<Vector3> outNormals, List<int> outTriangles) =>
            Floor(page, outVertices, outNormals, null, outTriangles);

        /// <summary>
        /// The floor of a walk page with a two-ring mitered boundary skirt (lane B149): core walkable triangles first
        /// (alpha 1), then the <see cref="FloorInnerMargin"/> collar (alpha 1 → <see cref="FloorInnerAlpha"/>), then the
        /// <see cref="FloorOuterMargin"/> soft fade ring (alpha <see cref="FloorInnerAlpha"/> → 0). Emitting core before
        /// skirts lets the floor shadow pass draw each pixel once via stencil without double-darkening overlaps.
        /// </summary>
        public static void Floor(WalkPage page, List<Vector3> outVertices, List<Vector3> outNormals, List<Color>? outColors, List<int> outTriangles)
        {
            outVertices.Clear(); outNormals.Clear(); outColors?.Clear(); outTriangles.Clear();
            var v = page.Vertices;
            var t = page.Triangles;
            bool buildSkirt = outColors != null;
            var validTris = buildSkirt
                ? new List<(Vector3 A, Vector3 B, Vector3 C, Vector3 N, (int, int, int) Ka, (int, int, int) Kb, (int, int, int) Kc)>(t.Length / 3)
                : null;
            var directedEdges = buildSkirt ? new HashSet<((int, int, int), (int, int, int))>() : null;
            static bool IsFiniteVec(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
            static (int, int, int) Quantize(Vector3 p) =>
                (Mathf.RoundToInt(p.x * 100f), Mathf.RoundToInt(p.y * 100f), Mathf.RoundToInt(p.z * 100f));

            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                if (!IsFiniteVec(a) || !IsFiniteVec(b) || !IsFiniteVec(c)) continue;
                var n = Vector3.Cross(b - a, c - a);
                float sq = n.sqrMagnitude;
                if (!(sq >= 1e-12f) || !float.IsFinite(sq)) continue;
                if (n.y < 0) { n = -n; (b, c) = (c, b); }
                n.Normalize();
                if (buildSkirt && n.y >= 1e-4f)
                {
                    var ka = Quantize(a); var kb = Quantize(b); var kc = Quantize(c);
                    validTris!.Add((a, b, c, n, ka, kb, kc));
                    directedEdges!.Add((ka, kb));
                    directedEdges.Add((kb, kc));
                    directedEdges.Add((kc, ka));
                }

                int k = outVertices.Count;
                outVertices.Add(a); outVertices.Add(b); outVertices.Add(c);
                outNormals.Add(n); outNormals.Add(n); outNormals.Add(n);
                if (outColors != null) { outColors.Add(Color.white); outColors.Add(Color.white); outColors.Add(Color.white); }
                outTriangles.Add(k); outTriangles.Add(k + 1); outTriangles.Add(k + 2);
            }
            if (!buildSkirt || validTris!.Count == 0) return;

            // Collect boundary edges (directed half-edges whose reverse is not shared) and accumulate mitered outward directions.
            var boundary = new List<(Vector3 A, Vector3 B, Vector3 N, Vector3 Out, (int, int, int) Ka, (int, int, int) Kb)>();
            var vertexOut = new Dictionary<(int, int, int), Vector3>();
            void TryEdge(Vector3 ea, Vector3 eb, Vector3 opposite, Vector3 n, (int, int, int) ka, (int, int, int) kb)
            {
                if (directedEdges!.Contains((kb, ka))) return;
                var outDir = Vector3.Cross(eb - ea, n);
                float outSq = outDir.sqrMagnitude;
                if (!(outSq >= 1e-12f) || !float.IsFinite(outSq)) return;
                if (Vector3.Dot(outDir, opposite - ea) > 0f) outDir = -outDir;
                outDir.Normalize();
                // Cap skirt slope strictly to |y| <= 0.35 without re-normalizing y back up (steep risers stay flat/dropped).
                if (Mathf.Abs(outDir.y) > 0.35f)
                {
                    float horizSq = outDir.x * outDir.x + outDir.z * outDir.z;
                    if (!(horizSq >= 1e-8f)) return;
                    float horizScale = Mathf.Sqrt((1f - 0.35f * 0.35f) / horizSq);
                    outDir = new Vector3(outDir.x * horizScale, Mathf.Sign(outDir.y) * 0.35f, outDir.z * horizScale);
                }
                boundary.Add((ea, eb, n, outDir, ka, kb));
                vertexOut[ka] = vertexOut.TryGetValue(ka, out var sa) ? sa + outDir : outDir;
                vertexOut[kb] = vertexOut.TryGetValue(kb, out var sb) ? sb + outDir : outDir;
            }

            for (int i = 0; i < validTris.Count; i++)
            {
                var tr = validTris[i];
                TryEdge(tr.A, tr.B, tr.C, tr.N, tr.Ka, tr.Kb);
                TryEdge(tr.B, tr.C, tr.A, tr.N, tr.Kb, tr.Kc);
                TryEdge(tr.C, tr.A, tr.B, tr.N, tr.Kc, tr.Ka);
            }
            if (boundary.Count == 0) return;

            static Vector3 Miter(Dictionary<(int, int, int), Vector3> map, (int, int, int) key, Vector3 edgeOut)
            {
                if (!map.TryGetValue(key, out var sum) || sum.sqrMagnitude < 1e-8f) return edgeOut;
                var dir = sum.normalized;
                float d = Vector3.Dot(dir, edgeOut);
                if (d < 0.25f) return edgeOut;
                float scale = 1f / Mathf.Max(d, 0.67f); // cap miter length at ~1.5x
                return dir * scale;
            }

            var innerColor = new Color(1f, 1f, 1f, FloorInnerAlpha);
            var outerColor = new Color(1f, 1f, 1f, 0f);
            void EmitQuad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 n, Color c0, Color c1)
            {
                int k = outVertices.Count;
                outVertices.Add(p0); outVertices.Add(p1); outVertices.Add(p2); outVertices.Add(p3);
                outNormals.Add(n); outNormals.Add(n); outNormals.Add(n); outNormals.Add(n);
                outColors.Add(c0); outColors.Add(c0); outColors.Add(c1); outColors.Add(c1);
                outTriangles.Add(k); outTriangles.Add(k + 2); outTriangles.Add(k + 1);
                outTriangles.Add(k + 1); outTriangles.Add(k + 2); outTriangles.Add(k + 3);
            }

            // Ring 1 (inner collar, alpha 1 -> FloorInnerAlpha) emitted before Ring 2 (outer fade, FloorInnerAlpha -> 0).
            var innerPts = new (Vector3 Ia, Vector3 Ib, Vector3 Ma, Vector3 Mb)[boundary.Count];
            for (int i = 0; i < boundary.Count; i++)
            {
                var e = boundary[i];
                var ma = Miter(vertexOut, e.Ka, e.Out);
                var mb = Miter(vertexOut, e.Kb, e.Out);
                var ia = e.A + ma * FloorInnerMargin;
                var ib = e.B + mb * FloorInnerMargin;
                innerPts[i] = (ia, ib, ma, mb);
                EmitQuad(e.A, e.B, ia, ib, e.N, Color.white, innerColor);
            }
            for (int i = 0; i < boundary.Count; i++)
            {
                var e = boundary[i];
                var (ia, ib, ma, mb) = innerPts[i];
                var oa = e.A + ma * FloorOuterMargin;
                var ob = e.B + mb * FloorOuterMargin;
                EmitQuad(ia, ib, oa, ob, e.N, innerColor, outerColor);
            }
        }

        /// <summary>
        /// How far the game's live camera is from a scene camera: distance (world units), angle (degrees) and vertical
        /// field of view (degrees). The rebuild draws only while these are within <see cref="Matches"/>.
        /// </summary>
        public static (float Distance, float Angle, float Fov) Difference(Vector3 liveEye, Quaternion liveRotation, float liveFovY,
            in SceneCameraData scene)
        {
            var rotation = RoomProjector.LookAt(scene.Eye, scene.Target, scene.Up);
            return (Vector3.Distance(liveEye, scene.Eye), Quaternion.Angle(liveRotation, rotation),
                Mathf.Abs(liveFovY - scene.VerticalFov) * Mathf.Rad2Deg);
        }

        /// <summary>Within a tenth of a pixel or so at 1080 lines: 0.05 units, 0.02 degrees, 0.02 degrees of field of view.</summary>
        public static bool Matches((float Distance, float Angle, float Fov) d) => d.Distance <= .05f && d.Angle <= .02f && d.Fov <= .02f;
    }
}
