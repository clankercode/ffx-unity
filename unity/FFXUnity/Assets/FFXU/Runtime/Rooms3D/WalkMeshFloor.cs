// FFXU (lane B577, cloth-round): the base walk floor for cloth in every room. B514 gave cloth the floor of a rebuilt 2D
// room only; the owner, in maca01 (report 2026-12-18_0206): "good progress on making it interact with the ground! (we
// should do this for all walkable surfaces)". This reads the room's walk mesh (the floor the game stands its actors on:
// 3D rooms, ledges, stairs), its open triangles in world space, on a frame worker once per room and map, and publishes it
// as WalkFloor's base floor; a rebuilt 2D room's own floor still wins while it draws. Nothing in battle (no walk mesh
// there), and nothing runs while no character wears draped cloth (StateView3D ticks it from its replacement-cloth pass).
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime.Rooms3D
{
    internal static class WalkMeshFloor
    {
        private static readonly object Owner = new object();
        private static string _level = "";
        private static int _map = int.MinValue;
        private static Task<Vector3[]?>? _task;
        private static CancellationTokenSource? _cts;
        internal static bool Reading => _task != null;

        /// <summary>Open walk triangles published for the current room (0 while reading or with none).</summary>
        internal static int Triangles { get; private set; }

        /// <summary>
        /// Once a frame while draped cloth is shown: starts reading a new room's walk mesh, publishes it when read, and
        /// withdraws it in battle, on the title, or when the room changes.
        /// </summary>
        internal static void Tick(string level, int map, bool battle)
        {
            if (WalkFloor.Off || battle || string.IsNullOrEmpty(level)) { Clear(); return; }
            if (level != _level || map != _map)
            {
                Clear();
                _level = level;
                _map = map;
                if (GameHost.Instance?.Game is not { } game) return;
                _cts = new CancellationTokenSource();
                _task = Read(game, level, map, _cts.Token);
            }
            if (_task is { IsCompleted: true } done)
            {
                _task = null;
                var tris = done.Status == TaskStatus.RanToCompletion ? done.Result : null;
                if (tris != null && tris.Length >= 3)
                {
                    Triangles = tris.Length / 3;
                    WalkFloor.SetBase(Owner, tris, tris.Length);
                }
            }
        }

        /// <summary>Withdraws the floor and forgets the room (battle, title, tests).</summary>
        internal static void Clear()
        {
            _cts?.Cancel();
            _cts = null;
            _task = null;
            _level = "";
            _map = int.MinValue;
            Triangles = 0;
            WalkFloor.ClearBase(Owner);
        }

        // A method of its own so the lambda's closure is made only when a room is first seen (lane B378).
        private static Task<Vector3[]?> Read(FfxGame game, string level, int map, CancellationToken ct) =>
            FrameWorkers.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var data = RoomMap.MapData.Parse(game.ClassicMapGameData(level), map);
                return data?.Walk != null ? OpenTriangles(data.Walk) : null;
            }, ct);

        /// <summary>The walk mesh's open triangles (kinds 1 and 14 keep the player out and are left out) in world space,
        /// three corners each, as the actors stand on them (<see cref="RoomMap.MapData.World"/>).</summary>
        internal static Vector3[] OpenTriangles(RoomMap.WalkMesh walk)
        {
            var v = walk.Vertices;
            var t = walk.Triangles;
            var list = new List<Vector3>(walk.TriangleCount * 3);
            for (int i = 0; i < walk.TriangleCount; i++)
            {
                if (walk.Blocked(i)) continue;
                int a = t[i * 7] * 3, b = t[i * 7 + 1] * 3, c = t[i * 7 + 2] * 3;
                if (a < 0 || b < 0 || c < 0 || a + 2 >= v.Length || b + 2 >= v.Length || c + 2 >= v.Length) continue;
                Vector3 pa = RoomMap.MapData.World(v[a], v[a + 1], v[a + 2]);
                Vector3 pb = RoomMap.MapData.World(v[b], v[b + 1], v[b + 2]);
                Vector3 pc = RoomMap.MapData.World(v[c], v[c + 1], v[c + 2]);
                if (!Finite(pa) || !Finite(pb) || !Finite(pc)) continue;
                list.Add(pa); list.Add(pb); list.Add(pc);
            }
            return list.ToArray();
        }

        private static bool Finite(Vector3 p) => !(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z)
            || float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z));
    }
}
