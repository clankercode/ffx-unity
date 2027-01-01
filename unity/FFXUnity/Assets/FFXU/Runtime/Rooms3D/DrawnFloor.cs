// FFXU (lane B585, wedding-train-floor): the drawn floor of the 3D room on screen, for cloth to rest on. Owner report
// hiku19 (Airship bridge, build 277): the wedding train "flickering a lot and clips into the ground a lot". B577 gave
// cloth the room's walk mesh in every room; in a 3D room the walk mesh is the game's movement surface, not what is
// drawn, and the Airship's floor plating stands above it. The train rested under the plating, so only the parts over
// its lower channels showed, and which parts showed changed as she turned. This reads the room's own floor: the opaque
// triangles of its 3D map that face up (RagdollFloor's rules: no sky shell, no water, glass, decals or alpha-cut
// leaves), off the main thread once a room, and publishes them beside the walk mesh (WalkFloor.SetDrawn); a point's
// floor is the highest of the two under it. Moving pieces (room animations) are followed (FloorTris.Refresh).
#nullable enable
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.Looks.Foliage;
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    internal static class DrawnFloor
    {
        private static readonly object Owner = new object();
        private static object? _parts;
        private static int _partsCount;
        private static Task<FloorTris?>? _task;
        private static CancellationTokenSource? _cts;
        internal static bool Reading => _task != null;
        private static List<FoliageMeshCopy>? _copies;
        // a read still running when its room went away: its snapshots are released on the main thread when it ends
        private static readonly List<(Task Task, List<FoliageMeshCopy> Copies)> Draining = new();
        private static FloorTris? _floor;
        private static readonly List<Material> Mats = new();

        /// <summary>The drawn floor for cloth (off with <c>--no-drawn-floor</c>, the before picture).</summary>
        internal static bool Off => _off ??= GameSettings.Flag("no-drawn-floor");
        private static bool? _off;

        /// <summary>Drawn floor triangles published for the room (0 while reading or with none).</summary>
        internal static int Triangles => _floor?.Triangles ?? 0;

        /// <summary>Lane B585: an upward triangle's normal is at least this steep (RagdollFloor's rule).</summary>
        internal const float MinUpwardNormalY = 0.65f;

        /// <summary>
        /// Once a frame while draped cloth is shown: starts reading a new map's floor, publishes it when read, follows its
        /// moving pieces, and withdraws it in battle, without a 3D map, or when the map changes.
        /// </summary>
        internal static void Tick(IReadOnlyList<ClassicLibrary.Part> parts, bool battle)
        {
            Drain();
            if (WalkFloor.Off || Off || battle || parts.Count == 0) { Clear(); return; }
            // a map's part list is read again when it changes (another map, or parts that came in later)
            if (!ReferenceEquals(parts, _parts) || parts.Count != _partsCount)
            {
                Clear();
                _parts = parts;
                _partsCount = parts.Count;
                Start(parts);
            }
            if (_task is { IsCompleted: true } done)
            {
                _task = null;
                Release(_copies);
                _copies = null;
                _cts = null;
                var floor = done.Status == TaskStatus.RanToCompletion ? done.Result : null;
                if (floor != null && floor.Triangles > 0)
                {
                    _floor = floor;
                    floor.Refresh();
                    WalkFloor.SetDrawn(Owner, floor);
                    Debug.Log($"ffx cloth floor: the drawn floor is {floor.Triangles} triangle(s) in {floor.Pieces.Length} piece(s)");
                }
            }
            if (_floor != null && _floor.Refresh()) WalkFloor.DrawnMoved(Owner);
        }

        /// <summary>Withdraws the floor and forgets the map (battle, title, tests).</summary>
        internal static void Clear()
        {
            if (_task != null && _copies != null)
            {
                _cts?.Cancel();
                Draining.Add((_task, _copies));
            }
            else Release(_copies);
            _task = null;
            _copies = null;
            _cts = null;
            _parts = null;
            _partsCount = 0;
            _floor = null;
            WalkFloor.ClearDrawn(Owner);
        }

        private static void Drain()
        {
            for (int i = Draining.Count - 1; i >= 0; i--)
            {
                if (!Draining[i].Task.IsCompleted) continue;
                Release(Draining[i].Copies);
                Draining.RemoveAt(i);
            }
        }

        private static void Release(List<FoliageMeshCopy>? copies)
        {
            if (copies == null) return;
            foreach (var c in copies) c.Release();
        }

        private struct Source
        {
            public FoliageMeshCopy Copy;
            public bool[] Subs;
            public FloorTris.Piece Piece;
            public bool Flip;
        }

        private static void Start(IReadOnlyList<ClassicLibrary.Part> parts)
        {
            var copies = new List<FoliageMeshCopy>();
            var sources = Collect(parts, copies);
            if (sources.Length == 0) { Release(copies); return; }
            _copies = copies;
            _cts = new CancellationTokenSource();
            _task = Read(sources, _cts.Token);
        }

        /// <summary>Main thread: the map's parts that can be floor (not the sky shell, not skinned, with an opaque
        /// triangle submesh), each with its mesh snapshot taken (in <paramref name="copies"/>, to release).</summary>
        private static Source[] Collect(IReadOnlyList<ClassicLibrary.Part> parts, List<FoliageMeshCopy> copies)
        {
            var sources = new List<Source>();
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                // the sky shell, and skinned pieces (they bend; the pieces that stand still are the floor)
                if (p.Meta.DobjKind == 1 || p.Mesh == null || !p.Mesh.isReadable) continue;
                if (p.Renderer is not MeshRenderer mr) continue;
                Mats.Clear();
                mr.GetSharedMaterials(Mats);
                var subs = new bool[p.Mesh.subMeshCount];
                bool any = false;
                for (int s = 0; s < subs.Length; s++)
                {
                    subs[s] = p.Mesh.GetTopology(s) == MeshTopology.Triangles
                        && Battle.Ragdolls.RagdollFloor.IsOpaqueFloorMaterial(Mats, s);
                    any |= subs[s];
                }
                if (!any) continue;
                var copy = new FoliageMeshCopy();
                if (!copy.Take(p.Mesh)) continue;
                copies.Add(copy);
                var m = mr.transform.localToWorldMatrix;
                sources.Add(new Source
                {
                    Copy = copy, Subs = subs, Flip = m.determinant < 0f,
                    Piece = new FloorTris.Piece { T = mr.transform, R = mr, At = m },
                });
            }
            Mats.Clear();
            return sources.ToArray();
        }

        // A method of its own so the lambda's closure is made only when a map is first seen (lane B378).
        private static Task<FloorTris?> Read(Source[] sources, CancellationToken ct) =>
            FrameWorkers.Run<FloorTris?>(() => Build(sources, ct), ct);

        /// <summary>Any thread: reads the snapshots and keeps each piece's upward triangles.</summary>
        private static FloorTris Build(Source[] sources, CancellationToken ct)
        {
            var pieces = new FloorTris.Piece[sources.Length];
            var local = new List<Vector3>();
            for (int i = 0; i < sources.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var src = sources[i];
                src.Copy.Read();
                local.Clear();
                Upward(src.Copy, src.Subs, src.Piece.At, src.Flip, local);
                src.Piece.Local = local.ToArray();
                pieces[i] = src.Piece;
            }
            return new FloorTris(pieces);
        }

        /// <summary>For tests: the drawn floor of <paramref name="parts"/>, read at once on this thread.</summary>
        internal static FloorTris BuildNow(IReadOnlyList<ClassicLibrary.Part> parts)
        {
            var copies = new List<FoliageMeshCopy>();
            try { return Build(Collect(parts, copies), CancellationToken.None); }
            finally { Release(copies); }
        }

        /// <summary>The triangles of <paramref name="subs"/> that face up in the world (<see cref="MinUpwardNormalY"/>),
        /// in the mesh's own space. The face's side is the vertex normals' where there are any, else its winding (turned
        /// over by a mirroring matrix).</summary>
        internal static void Upward(FoliageMeshCopy mesh, bool[] subs, Matrix4x4 l2w, bool flip, List<Vector3> into)
        {
            var v = mesh.Vertices;
            var nrm = mesh.Normals;
            bool hasNorm = nrm.Length == v.Length;
            var normalMatrix = hasNorm ? l2w.inverse.transpose : Matrix4x4.identity;
            for (int s = 0; s < mesh.SubmeshTris.Length && s < subs.Length; s++)
            {
                if (!subs[s]) continue;
                var tris = mesh.SubmeshTris[s];
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if ((uint)i0 >= (uint)v.Length || (uint)i1 >= (uint)v.Length || (uint)i2 >= (uint)v.Length) continue;
                    Vector3 a = l2w.MultiplyPoint3x4(v[i0]), b = l2w.MultiplyPoint3x4(v[i1]), c = l2w.MultiplyPoint3x4(v[i2]);
                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    float len = cross.magnitude;
                    if (len < 1e-5f || !float.IsFinite(len)) continue;
                    Vector3 n = cross / len;
                    if (hasNorm)
                    {
                        Vector3 vn = normalMatrix.MultiplyVector(nrm[i0] + nrm[i1] + nrm[i2]);
                        if (vn.sqrMagnitude > 1e-10f) { if (Vector3.Dot(vn, n) < 0f) n = -n; }
                        else if (flip) n = -n;
                    }
                    else if (flip) n = -n;
                    if (n.y <= MinUpwardNormalY) continue;
                    into.Add(v[i0]);
                    into.Add(v[i1]);
                    into.Add(v[i2]);
                }
            }
        }

        internal static void ResetForTest()
        {
            Clear();
            _off = null;
        }
    }
}
