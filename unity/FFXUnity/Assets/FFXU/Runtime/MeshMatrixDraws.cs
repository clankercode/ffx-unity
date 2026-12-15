#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B419 (mimic-look): renders extra per-frame character mesh instances pushed through
    /// <c>graphicAddMeshMatrix</c> (<c>0x00639170</c>, drawn by <c>PhyreScene_DrawMeshMatrices</c>)
    /// and tracks off-world characters (<c>ClassCharacter +0x20 != 0</c>, placed in PhyreScene
    /// cluster <c>+0x1234</c> rather than the normal world cluster <c>+0x11e4</c>).
    ///
    /// Omega Ruins Mimics (<c>m251</c>, <c>m252</c>, <c>m253</c>, <c>m256</c>) are off-world
    /// characters whose 24 rigid chest/metal parts are posed every update onto the monster's
    /// animated skeleton by <c>opp_mimic</c> via <c>graphicAddMeshMatrix</c>. Certain battle
    /// weapon effects (<c>magic_0555</c>, <c>magic_0544</c>) also submit extra draws via
    /// <c>graphicAddMeshMatrix(inst, M, -1)</c>.
    ///
    /// Uses a reusable pool of <see cref="MeshFilter"/>/<see cref="MeshRenderer"/> GameObjects
    /// mirroring each source part's mesh, shared materials (Classic/Remastered, fader clones),
    /// property block (status/stone tint, hidden parts), shadows and layer, with zero per-frame
    /// allocations in steady state.
    /// </summary>
    internal sealed class MeshMatrixDraws : IDisposable
    {
        internal readonly struct Entry
        {
            public readonly ushort Slot;
            public readonly short ModelId;
            public readonly StateView3D.Pose Pose;

            public Entry(ushort slot, short modelId, StateView3D.Pose pose)
            {
                Slot = slot;
                ModelId = modelId;
                Pose = pose;
            }
        }

        private sealed class PooledMesh
        {
            public readonly GameObject Go;
            public readonly Transform Transform;
            public readonly MeshFilter Filter;
            public readonly MeshRenderer Renderer;
            public Mesh? LastMesh;
            public readonly List<Material?> LastMats = new(4);

            public PooledMesh(Transform parent, int index)
            {
                Go = new GameObject("MeshMatrix_" + index);
                Transform = Go.transform;
                Transform.SetParent(parent, false);
                Filter = Go.AddComponent<MeshFilter>();
                Renderer = Go.AddComponent<MeshRenderer>();
                Go.SetActive(false);
            }
        }

        private byte[] _buffer = new byte[512];
        private readonly HashSet<ushort> _offWorld = new();
        private List<Entry> _cur = new();
        private List<Entry> _prev = new();
        private long _decoded = -1;
        private uint _curUpdate;
        private bool _consecutive;

        private GameObject? _root;
        private readonly List<PooledMesh> _pool = new();
        private readonly List<(ushort Slot, MeshRenderer Renderer, Mesh Mesh)> _active = new();
        private readonly List<Material> _matScratch = new(4);
        private readonly MaterialPropertyBlock _propBlock = new();
        private int _lastActiveCount;

        internal int EntryCount => _cur.Count;
        internal int OffWorldCount => _offWorld.Count;
        internal int ActiveRendererCount => _active.Count;

        /// <summary>
        /// Reads the off-world slots and mesh-matrix draws of <paramref name="update"/> and the draws of
        /// <paramref name="previousUpdate"/> (the snapshot the frame blends from) once per decoded snapshot. Reuses the
        /// last read update when it is that previous one; otherwise (×2/×4, where the game ran more than one update
        /// between decodes) fetches the exact previous update from the native ring, so the pieces blend over the
        /// same pair of updates as the bodies they belong to (review, B419; as <see cref="ActorStoneLook"/> does).
        /// </summary>
        public void Read(FfxGame game, long decoded, uint update, uint previousUpdate)
        {
            if (decoded == _decoded) return;
            bool canSwap = _decoded >= 0 && previousUpdate == _curUpdate && previousUpdate != update;
            _decoded = decoded;
            if (canSwap)
            {
                var swap = _prev;
                _prev = _cur;
                _cur = swap;
                _consecutive = true;
            }
            else if (previousUpdate != update)
            {
                int prevLength = game.MeshMatricesInto(previousUpdate, ref _buffer);
                Parse(_buffer, prevLength, _offWorld, _prev);
                _consecutive = prevLength > 0;
            }
            else
            {
                _prev.Clear();
                _consecutive = false;
            }
            int length = game.MeshMatricesInto(update, ref _buffer);
            Parse(_buffer, length, _offWorld, _cur);
            _curUpdate = update;
        }

        /// <summary>For EditMode tests: loads current and optional previous encoded MMTX buffers directly.</summary>
        internal void LoadForTest(byte[] currentBytes, int currentLength, byte[]? previousBytes = null, int previousLength = 0)
        {
            _prev.Clear();
            _offWorld.Clear();
            _cur.Clear();
            if (previousBytes != null)
            {
                Parse(previousBytes, previousLength, _offWorld, _prev);
                _consecutive = true;
            }
            else
            {
                _consecutive = false;
            }
            Parse(currentBytes, currentLength, _offWorld, _cur);
        }

        /// <summary>
        /// Converts a row-major 4x4 game matrix passed to <c>graphicAddMeshMatrix</c> (which
        /// <c>PhyreScene_DrawMeshMatrices</c> negates on columns 0 and 1, matching
        /// <c>PhyreScene_setMeshInstanceWorldMatrix</c>) into Unity world space:
        /// <c>Sx * C * M^T * Sx</c> where <c>C = diag(-1,-1,1,1)</c> and <c>Sx = diag(-1,1,1,1)</c>.
        /// Identical to <c>StateView3D.GameRoot(a) * RotateZ(180) * RowMajor(B)</c> when
        /// <c>M = B * (diag(1000) * a.World)</c>.
        /// </summary>
        internal static Matrix4x4 WorldMatrix(float[] m)
        {
            float scale = GameStateView.Scale;
            return new Matrix4x4(
                new Vector4(-m[0], m[1], -m[2], 0f),
                new Vector4(m[4], -m[5], m[6], 0f),
                new Vector4(m[8], -m[9], m[10], 0f),
                new Vector4(m[12] * scale, -m[13] * scale, m[14] * scale, 1f));
        }

        private static Matrix4x4 WorldMatrix(byte[] b, int offset)
        {
            float m0 = BitConverter.ToSingle(b, offset + 0);
            float m1 = BitConverter.ToSingle(b, offset + 4);
            float m2 = BitConverter.ToSingle(b, offset + 8);
            float m4 = BitConverter.ToSingle(b, offset + 16);
            float m5 = BitConverter.ToSingle(b, offset + 20);
            float m6 = BitConverter.ToSingle(b, offset + 24);
            float m8 = BitConverter.ToSingle(b, offset + 32);
            float m9 = BitConverter.ToSingle(b, offset + 36);
            float m10 = BitConverter.ToSingle(b, offset + 40);
            float m12 = BitConverter.ToSingle(b, offset + 48);
            float m13 = BitConverter.ToSingle(b, offset + 52);
            float m14 = BitConverter.ToSingle(b, offset + 56);
            float scale = GameStateView.Scale;
            return new Matrix4x4(
                new Vector4(-m0, m1, -m2, 0f),
                new Vector4(m4, -m5, m6, 0f),
                new Vector4(m8, -m9, m10, 0f),
                new Vector4(m12 * scale, -m13 * scale, m14 * scale, 1f));
        }

        internal static void Parse(byte[]? b, int length, HashSet<ushort> offWorld, List<Entry> entries)
        {
            offWorld.Clear();
            entries.Clear();
            if (b == null || length < 16 || length > b.Length
                || b[0] != (byte)'M' || b[1] != (byte)'M' || b[2] != (byte)'T' || b[3] != (byte)'X')
                return;
            int offCount = BitConverter.ToInt32(b, 8);
            int entryCount = BitConverter.ToInt32(b, 12);
            if (offCount < 0 || entryCount < 0) return;
            int at = 16;
            for (int i = 0; i < offCount && at + 2 <= length; i++, at += 2)
                offWorld.Add(BitConverter.ToUInt16(b, at));
            if ((offCount & 1) != 0) at += 2;
            for (int i = 0; i < entryCount && at + 68 <= length; i++, at += 68)
            {
                ushort slot = BitConverter.ToUInt16(b, at);
                short modelId = BitConverter.ToInt16(b, at + 2);
                var pose = StateView3D.Pose.FromBoneMatrix(WorldMatrix(b, at + 4));
                entries.Add(new Entry(slot, modelId, pose));
            }
        }

        /// <summary>True when <paramref name="slot"/> belongs to PhyreScene's off-world cluster (<c>+0x1234</c>).</summary>
        public bool IsOffWorld(ushort slot) => _offWorld.Count > 0 && _offWorld.Contains(slot);

        /// <summary>Hides all pooled renderers immediately (e.g. when disabled or characters are hidden).</summary>
        public void HideAll()
        {
            _active.Clear();
            for (int i = 0; i < _lastActiveCount && i < _pool.Count; i++)
                if (_pool[i].Go != null && _pool[i].Go.activeSelf) _pool[i].Go.SetActive(false);
            _lastActiveCount = 0;
        }

        /// <summary>Appends every currently active pooled renderer for <paramref name="slot"/> to <paramref name="into"/>.</summary>
        public bool AppendRenderers(ushort slot, List<Renderer> into)
        {
            int before = into.Count;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Slot != slot) continue;
                var r = _active[i].Renderer;
                if (r != null && r.enabled && r.gameObject.activeInHierarchy) into.Add(r);
            }
            return into.Count > before;
        }

        /// <summary>
        /// Review (B419): appends every active pooled renderer for <paramref name="slot"/> with the mesh it draws to
        /// <paramref name="into"/> (the CTB portrait draws them when the slot's base parts are hidden off-world).
        /// </summary>
        public bool AppendRendererMeshes(ushort slot, List<(Renderer Renderer, Mesh Mesh)> into)
        {
            int before = into.Count;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Slot != slot) continue;
                var r = _active[i].Renderer;
                if (r != null && r.enabled && r.gameObject.activeInHierarchy && _active[i].Mesh != null) into.Add((r, _active[i].Mesh));
            }
            return into.Count > before;
        }

        /// <summary>Counts active pooled renderers for <paramref name="slot"/> and computes their combined world bounds.</summary>
        internal bool TryGetSlotBounds(ushort slot, out Bounds bounds, out int count)
        {
            bounds = default;
            count = 0;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].Slot != slot) continue;
                var r = _active[i].Renderer;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (count == 0) bounds = r.bounds;
                else bounds.Encapsulate(r.bounds);
                count++;
            }
            return count > 0;
        }

        /// <summary>
        /// Places pooled renderers for every active <c>graphicAddMeshMatrix</c> entry in the current
        /// update, interpolating smoothly against the previous update when entry identities match.
        /// </summary>
        public void Sync(
            Transform hostParent,
            Func<ushort, (ClassicLibrary.Instance? Instance, bool Active, int Layer)> lookup,
            float alpha,
            bool cut,
            bool hideAll)
        {
            if (hideAll || _cur.Count == 0)
            {
                if (_lastActiveCount > 0 || _active.Count > 0) HideAll();
                return;
            }
            _active.Clear();
            bool canBlend = _consecutive && !cut && _prev.Count == _cur.Count;
            int used = 0;
            for (int i = 0; i < _cur.Count; i++)
            {
                var cur = _cur[i];
                var info = lookup(cur.Slot);
                if (!info.Active || info.Instance == null) continue;
                var pose = cur.Pose;
                if (canBlend && _prev[i].Slot == cur.Slot && _prev[i].ModelId == cur.ModelId)
                    pose = StateView3D.Pose.Interpolate(_prev[i].Pose, pose, alpha);
                if (!pose.Solid) continue;

                var parts = info.Instance.Parts;
                if (cur.ModelId < 0)
                {
                    for (int p = 0; p < parts.Count; p++)
                        EmitPart(hostParent, cur.Slot, parts[p], in pose, info.Layer, ref used);
                }
                else
                {
                    int idx = FindModelPart(parts, cur.ModelId);
                    if (idx >= 0)
                        EmitPart(hostParent, cur.Slot, parts[idx], in pose, info.Layer, ref used);
                }
            }
            for (int i = used; i < _lastActiveCount && i < _pool.Count; i++)
                if (_pool[i].Go != null && _pool[i].Go.activeSelf) _pool[i].Go.SetActive(false);
            _lastActiveCount = used;
        }

        private static int FindModelPart(IReadOnlyList<ClassicLibrary.Part> parts, int modelId)
        {
            if (modelId >= 0 && modelId < parts.Count && parts[modelId].Meta.ModelId == modelId)
                return modelId;
            for (int i = 0; i < parts.Count; i++)
            {
                var p = parts[i];
                if (p.Meta.ModelId == modelId) return i;
                var ids = p.SubmeshModels;
                for (int s = 0; s < ids.Length; s++)
                    if (ids[s] == modelId) return i;
            }
            return -1;
        }

        private void EmitPart(
            Transform hostParent,
            ushort slot,
            ClassicLibrary.Part sourcePart,
            in StateView3D.Pose pose,
            int layer,
            ref int used)
        {
            var srcRenderer = sourcePart.Renderer;
            var mesh = sourcePart.Mesh;
            if (srcRenderer == null || mesh == null) return;

            if (_root == null)
            {
                _root = new GameObject("MeshMatrixDraws");
                _root.transform.SetParent(hostParent, false);
            }
            PooledMesh item;
            if (used < _pool.Count)
            {
                item = _pool[used];
            }
            else
            {
                item = new PooledMesh(_root.transform, _pool.Count);
                _pool.Add(item);
            }
            used++;

            if (!ReferenceEquals(item.LastMesh, mesh))
            {
                item.Filter.sharedMesh = mesh;
                item.LastMesh = mesh;
            }

            _matScratch.Clear();
            srcRenderer.GetSharedMaterials(_matScratch);
            if (!MaterialsMatch(item.LastMats, _matScratch))
            {
                item.Renderer.SetSharedMaterials(_matScratch);
                item.LastMats.Clear();
                for (int m = 0; m < _matScratch.Count; m++) item.LastMats.Add(_matScratch[m]);
            }

            // Mirror per-renderer property block (ActorStoneLook HSV/stone/status tint, HiddenParts).
            if (srcRenderer.HasPropertyBlock())
            {
                srcRenderer.GetPropertyBlock(_propBlock);
                item.Renderer.SetPropertyBlock(_propBlock);
            }
            else if (item.Renderer.HasPropertyBlock())
            {
                item.Renderer.SetPropertyBlock(null);
            }

            if (item.Renderer.shadowCastingMode != srcRenderer.shadowCastingMode)
                item.Renderer.shadowCastingMode = srcRenderer.shadowCastingMode;
            if (item.Renderer.receiveShadows != srcRenderer.receiveShadows)
                item.Renderer.receiveShadows = srcRenderer.receiveShadows;
            if (item.Go.layer != layer)
                item.Go.layer = layer;

            item.Transform.SetPositionAndRotation(pose.Position, pose.Rotation);
            item.Transform.localScale = pose.Scale;
            if (!item.Go.activeSelf) item.Go.SetActive(true);
            if (!item.Renderer.enabled) item.Renderer.enabled = true;
            _active.Add((slot, item.Renderer, mesh));
        }

        private static bool MaterialsMatch(List<Material?> cached, List<Material> current)
        {
            if (cached.Count != current.Count) return false;
            for (int i = 0; i < current.Count; i++)
                if (!ReferenceEquals(cached[i], current[i])) return false;
            return true;
        }

        public void Dispose()
        {
            _active.Clear();
            _pool.Clear();
            _lastActiveCount = 0;
            if (_root != null)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_root);
                else UnityEngine.Object.DestroyImmediate(_root);
                _root = null;
            }
        }
    }
}
