// FFXU (lane B26, ops-cameras): the drawn room's own triangles as colliders, so the third-person camera stops in front
// of plants, rocks and overhangs that the walk mesh's walls don't hold (lane B41: when "Scenery in the way" is "Pull the
// camera in"; see-through, the default, uses them only for the self-check).
#nullable enable
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace FFXU.Runtime.Cameras
{
    /// <summary>
    /// The drawn room's meshes as <see cref="MeshCollider"/>s on a layer of their own, only while the third-person
    /// camera needs them: built for a room (the meshes baked off the main thread) and removed when the mode ends,
    /// suspends or the room changes. The layer collides with nothing, so the battles' ragdolls never meet them.
    /// </summary>
    internal sealed class RoomColliders
    {
        /// <summary>The colliders' layer (unnamed in the project; the loading screen's showcase uses 31).</summary>
        internal const int Layer = 30;
        internal const int Mask = 1 << Layer;

        private readonly List<GameObject> _made = new List<GameObject>();
        private string _level = "";
        private Task? _baking;
        private List<(Mesh mesh, Transform at)>? _pending;
        private static bool _layerAlone;

        /// <summary>The colliders in place for the room drawn now.</summary>
        internal bool Ready { get; private set; }
        internal int Count => _made.Count;
        internal int Triangles { get; private set; }

        /// <summary>Keeps the colliders for the room drawn now: starts baking a new room's, places them once baked.</summary>
        internal void Tick(StateView3D? world)
        {
            string level = world != null ? world.MapLevel : "";
            if (level != _level) { Clear(); _level = level; }
            if (world == null || level.Length == 0 || Ready) return;
            if (_baking == null)
            {
                var parts = world.MapParts;
                _pending = new List<(Mesh, Transform)>();
                var ids = new List<int>();
                int triangles = 0;
                for (int i = 0; i < parts.Count; i++)
                {
                    var p = parts[i];
                    // skinned room pieces move; the rest stand still while the room is drawn
                    if (p.Mesh == null || !p.Mesh.isReadable || p.Renderer == null || p.Renderer is SkinnedMeshRenderer) continue;
                    _pending.Add((p.Mesh, p.Renderer.transform));
                    ids.Add(p.Mesh.GetInstanceID());
                    for (int s = 0; s < p.Mesh.subMeshCount; s++) triangles += (int)(p.Mesh.GetIndexCount(s) / 3);
                }
                Triangles = triangles;
                // MeshCollider's default cooking options are Physics.BakeMesh's: the colliders then take the baked data
                var bake = ids.ToArray();
                _baking = FrameWorkers.Run(() => { foreach (int id in bake) Physics.BakeMesh(id, false); });
                return;
            }
            if (!_baking.IsCompleted) return;
            bool baked = _baking.IsCompletedSuccessfully;
            _baking = null;
            if (!baked || _pending == null) { _pending = null; Ready = true; return; }
            if (!_layerAlone)
            {
                for (int l = 0; l < 32; l++) Physics.IgnoreLayerCollision(Layer, l, true);
                _layerAlone = true;
            }
            foreach (var (mesh, at) in _pending)
            {
                if (mesh == null || at == null) continue;
                var go = new GameObject("FFXU camera collider") { layer = Layer, hideFlags = HideFlags.DontSave };
                go.transform.SetParent(at, false);
                go.AddComponent<MeshCollider>().sharedMesh = mesh;
                _made.Add(go);
            }
            _pending = null;
            Physics.SyncTransforms();
            Ready = true;
            Debug.Log($"ffx cameras: {_level}: the room's {Triangles} triangles stand in the third-person camera's way ({_made.Count} colliders)");
        }

        /// <summary>
        /// How far the boom from <paramref name="pivot"/> towards <paramref name="wanted"/> may reach before a sphere of
        /// <paramref name="radius"/> meets the room (both faces of a leaf count); the whole way when nothing is met.
        /// </summary>
        internal float Reach(Vector3 pivot, Vector3 wanted, float radius)
        {
            var d = wanted - pivot;
            float length = d.magnitude;
            if (!Ready || _made.Count == 0 || length < 1e-4f) return length;
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            bool hit = Physics.SphereCast(pivot, radius, d / length, out var at, length, Mask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            return hit ? at.distance : length;
        }

        /// <summary>Whether the room stands on the line between two points (for the self-check).</summary>
        internal bool Blocks(Vector3 from, Vector3 to)
        {
            if (!Ready || _made.Count == 0) return false;
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            bool hit = Physics.Linecast(from, to, Mask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            return hit;
        }

        /// <summary>The room's first point on the line from <paramref name="from"/> to <paramref name="to"/> (for the
        /// self-check: what the see-through fade must open).</summary>
        internal bool FirstHit(Vector3 from, Vector3 to, out Vector3 point)
        {
            point = default;
            if (!Ready || _made.Count == 0) return false;
            bool backfaces = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            bool hit = Physics.Linecast(from, to, out var at, Mask, QueryTriggerInteraction.Ignore);
            Physics.queriesHitBackfaces = backfaces;
            if (hit) point = at.point;
            return hit;
        }

        internal void Clear()
        {
            // B278 review: out of the physics scene at once (Object.Destroy waits for the frame's end, and the ragdolls
            // step PhysX in LateUpdate before it), as the ragdoll rigs leave it
            foreach (var go in _made) if (go != null) { go.SetActive(false); Object.Destroy(go); }
            _made.Clear();
            _pending = null;
            _baking = null; // a bake in flight finishes on its own; its result is not used
            Ready = false;
            _level = "";
        }
    }
}
