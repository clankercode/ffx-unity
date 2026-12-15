#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lanes B339/B372: keeps single-sided skinned submeshes drawing with the right face winding whenever skinning
    /// space has negative determinant (whether from a mirrored actor root such as Gemini B / Sin's Right Fin /
    /// Penance's Left Arm, a mirrored bone, or a negative bindpose). Unity skins vertices by
    /// <c>bone.localToWorldMatrix * bindpose</c> and draws <see cref="SkinnedMeshRenderer"/> with an unscaled
    /// positive-determinant object matrix (never engaging <c>oddNegativeScale</c> hardware cull inversion), so any
    /// negative skinned world determinant must flip single-sided <c>_Cull</c> (<c>Back &lt;-&gt; Front</c>).
    /// Zero per-frame allocations in steady state.
    /// </summary>
    internal sealed class SkinMirrorCull : IDisposable
    {
        private static readonly int CullId = Shader.PropertyToID("_Cull");
        private static readonly int ActorAlphaId = Shader.PropertyToID("_ActorAlpha");

        /// <summary>Bumped whenever any <see cref="SkinMirrorCull"/> swaps a renderer's <c>sharedMaterials</c>.</summary>
        internal static int MaterialRevision { get; private set; }
        /// <summary>Bumped whenever this instance swaps a renderer's <c>sharedMaterials</c>.</summary>
        internal int LocalRevision { get; private set; }

        private sealed class Entry
        {
            public readonly SkinnedMeshRenderer Renderer;
            public Mesh? LastMesh;
            public Transform?[] Bones = Array.Empty<Transform?>();
            public int[] SubmeshBone = Array.Empty<int>();
            public float[] BindDetSign = Array.Empty<float>();
            public Material?[] OrigMats = Array.Empty<Material?>();
            public Material?[] FlippedMats = Array.Empty<Material?>();
            public Material?[] AppliedMats = Array.Empty<Material?>();
            public bool[] AppliedFlipped = Array.Empty<bool>();
            public bool[] HasFadeDepthPass = Array.Empty<bool>();
            public bool[] AppliedDepthOn = Array.Empty<bool>();
            public Texture?[] AppliedDepthTex = Array.Empty<Texture?>();

            public Entry(SkinnedMeshRenderer renderer) { Renderer = renderer; }
        }

        private readonly List<Entry> _entries = new();
        private readonly List<Material> _matBuf = new();
        private readonly List<int> _triBuf = new();
        private readonly List<BoneWeight> _weightBuf = new();
        private readonly List<Matrix4x4> _bindBuf = new();
        private ClassicLibrary.Instance? _checkedInstance;
        private int _checkedMeshSwaps = -1;
        private bool _hasSkinnedRenderer;
        private bool _hasStaticMirror;
        private bool _anyFlipped;

        /// <summary>For tests/diagnostics: number of full per-renderer sync passes executed (0 on the unmirrored fast path).</summary>
        internal int FullSyncCount { get; private set; }

        internal static float MatrixDet3x3(in Matrix4x4 m) =>
            Vector3.Dot(Vector3.Cross((Vector3)m.GetColumn(0), (Vector3)m.GetColumn(1)), (Vector3)m.GetColumn(2));

        /// <summary>
        /// Lane B372: true iff a skinned submesh's world-space triangle winding is reversed and requires flipping
        /// single-sided <c>_Cull</c> (<c>Back &lt;-&gt; Front</c>). Unity never applies hardware
        /// <c>oddNegativeScale</c> cull inversion to a <see cref="SkinnedMeshRenderer"/> because scale is baked into
        /// skinning matrices and stripped from <c>unity_ObjectToWorld</c>, so the flip depends solely on
        /// <c>det(boneLocalToWorld) * bindposeDetSign &lt; 0</c>.
        /// </summary>
        internal static bool NeedsCullFlip(in Matrix4x4 boneLocalToWorld, float bindposeDetSign)
        {
            float boneDet = MatrixDet3x3(in boneLocalToWorld);
            if (!float.IsFinite(boneDet) || Mathf.Abs(boneDet) < 1e-12f)
                return false;
            float skinnedSign = (boneDet < 0f ? -1f : 1f) * (bindposeDetSign < 0f ? -1f : 1f);
            return skinnedSign < 0f;
        }

        /// <summary>
        /// Compatibility overload: <paramref name="drawLocalToWorld"/> is intentionally ignored because Unity strips
        /// scale from <see cref="SkinnedMeshRenderer"/> draw transforms and never flips hardware culling for them.
        /// </summary>
        internal static bool NeedsCullFlip(in Matrix4x4 drawLocalToWorld, in Matrix4x4 boneLocalToWorld, float bindposeDetSign) =>
            NeedsCullFlip(in boneLocalToWorld, bindposeDetSign);

        internal static CullMode FlippedCull(CullMode original)
        {
            if (original == CullMode.Back) return CullMode.Front;
            if (original == CullMode.Front) return CullMode.Back;
            return original;
        }

        internal void Sync(ClassicLibrary.Instance? model, ActorFader? fader = null, bool maybeBoneMirrored = true)
        {
            if (model == null) return;
            if (!ReferenceEquals(_checkedInstance, model) || _checkedMeshSwaps != ClassicLibrary.MeshSwaps)
                InspectInstance(model);
            if (!_hasSkinnedRenderer && !_anyFlipped) return;
            // Lane B372: actor root scale lives above model.Root (e.g. StateView3D's ActorNode.Root) and can change
            // per frame. Reading model.Root.localToWorldMatrix once avoids any per-frame parent-chain hierarchy walk,
            // allocates 0 B, and handles double-mirrored ancestors with exact combined parity.
            bool rootMirrored = model.Root != null && MatrixDet3x3(model.Root.transform.localToWorldMatrix) < 0f;
            // O(1) early-out: when no root/ancestor, bone, bindpose, or static hierarchy node is mirrored and nothing is
            // currently flipped, skip all renderer/material/matrix work completely.
            if (!maybeBoneMirrored && !rootMirrored && !_hasStaticMirror && !_anyFlipped) return;

            FullSyncCount++;
            bool fadeDepthOn = fader != null && fader.DepthOn;
            Texture? fadeDepthTex = fader?.DepthTexture;
            var parts = model.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var r = parts[i].Renderer;
                if (r is SkinnedMeshRenderer skin && skin != null && skin.enabled)
                    SyncRenderer(skin, fadeDepthOn, fadeDepthTex, fader);
            }
            bool anyFlipped = false;
            for (int i = 0; i < _entries.Count && !anyFlipped; i++)
            {
                var af = _entries[i].AppliedFlipped;
                for (int s = 0; s < af.Length; s++)
                    if (af[s]) { anyFlipped = true; break; }
            }
            _anyFlipped = anyFlipped;
        }

        private void InspectInstance(ClassicLibrary.Instance model)
        {
            _checkedInstance = model;
            _checkedMeshSwaps = ClassicLibrary.MeshSwaps;
            _hasSkinnedRenderer = false;
            _hasStaticMirror = false;
            Transform? modelRoot = model.Root != null ? model.Root.transform : null;
            var parts = model.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i].Renderer is not SkinnedMeshRenderer skin || skin == null) continue;
                _hasSkinnedRenderer = true;
                var mesh = skin.sharedMesh;
                if (mesh != null)
                {
                    _bindBuf.Clear();
                    mesh.GetBindposes(_bindBuf);
                    for (int b = 0; b < _bindBuf.Count; b++)
                    {
                        float d = MatrixDet3x3(_bindBuf[b]);
                        if (float.IsFinite(d) && d < 0f) { _hasStaticMirror = true; return; }
                    }
                }
                if (HasNegativeLocalScaleToRoot(skin.transform, modelRoot)
                    || (skin.rootBone != null && HasNegativeLocalScaleToRoot(skin.rootBone, modelRoot)))
                {
                    _hasStaticMirror = true;
                    return;
                }
                var bones = skin.bones;
                if (bones != null)
                {
                    for (int b = 0; b < bones.Length; b++)
                    {
                        if (HasNegativeLocalScaleToRoot(bones[b], modelRoot))
                        {
                            _hasStaticMirror = true;
                            return;
                        }
                    }
                }
            }
        }

        private static bool HasNegativeLocalScaleToRoot(Transform? t, Transform? stopAt)
        {
            while (t != null && t != stopAt)
            {
                Vector3 s = t.localScale;
                if (s.x * s.y * s.z < 0f) return true;
                t = t.parent;
            }
            return false;
        }

        internal void SyncRenderer(SkinnedMeshRenderer skin, bool fadeDepthOn = false, Texture? fadeDepthTex = null, ActorFader? fader = null)
        {
            if (skin == null) return;
            var mesh = skin.sharedMesh;
            if (mesh == null) return;

            Entry? entry = null;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (ReferenceEquals(_entries[i].Renderer, skin)) { entry = _entries[i]; break; }
            }
            if (entry == null)
            {
                entry = new Entry(skin);
                _entries.Add(entry);
            }

            if (!ReferenceEquals(entry.LastMesh, mesh))
                RebuildMeshCache(entry, skin, mesh, fader);

            int subCount = entry.SubmeshBone.Length;
            if (subCount == 0 || entry.Bones.Length == 0) return;

            _matBuf.Clear();
            skin.GetSharedMaterials(_matBuf);
            int matCount = _matBuf.Count;
            if (matCount == 0) return;

            if (entry.OrigMats.Length != matCount)
            {
                DestroyFlipped(entry);
                entry.OrigMats = new Material?[matCount];
                entry.FlippedMats = new Material?[matCount];
                entry.AppliedMats = new Material?[matCount];
                entry.AppliedFlipped = new bool[matCount];
                entry.HasFadeDepthPass = new bool[matCount];
                entry.AppliedDepthOn = new bool[matCount];
                entry.AppliedDepthTex = new Texture?[matCount];
                for (int s = 0; s < matCount; s++)
                {
                    var m = _matBuf[s];
                    entry.OrigMats[s] = m;
                    entry.AppliedMats[s] = m;
                    entry.HasFadeDepthPass[s] = m != null && m.FindPass(ActorFadeDepth.PassName) >= 0;
                }
            }

            bool dirty = false;
            int checkCount = Mathf.Min(matCount, subCount);
            for (int s = 0; s < matCount; s++)
            {
                var cur = _matBuf[s];
                // Detect external material replacement (look switch, ActorFader, etc.).
                if (!ReferenceEquals(cur, entry.AppliedMats[s]))
                {
                    if (entry.FlippedMats[s] != null)
                    {
                        DestroyMaterial(entry.FlippedMats[s]!);
                        entry.FlippedMats[s] = null;
                    }
                    entry.OrigMats[s] = cur;
                    entry.AppliedMats[s] = cur;
                    entry.AppliedFlipped[s] = false;
                    entry.HasFadeDepthPass[s] = cur != null && cur.FindPass(ActorFadeDepth.PassName) >= 0;
                    entry.AppliedDepthOn[s] = false;
                    entry.AppliedDepthTex[s] = null;
                }

                bool wantFlip = false;
                if (s < checkCount)
                {
                    int boneIdx = entry.SubmeshBone[s];
                    Transform? bone = boneIdx >= 0 && boneIdx < entry.Bones.Length ? entry.Bones[boneIdx] : null;
                    if (bone != null)
                        wantFlip = NeedsCullFlip(bone.localToWorldMatrix, entry.BindDetSign[s]);
                }

                if (wantFlip != entry.AppliedFlipped[s])
                {
                    dirty = true;
                }
                else if (wantFlip && entry.OrigMats[s] is { } orig && entry.FlippedMats[s] is { } flipped)
                {
                    // Keep ActorFader opacity and fade-depth state live on flipped clones with zero allocations.
                    SyncFadeProperties(orig, flipped, entry.HasFadeDepthPass[s], fadeDepthOn, fadeDepthTex,
                        ref entry.AppliedDepthOn[s], ref entry.AppliedDepthTex[s], forceDepth: false);
                }
            }

            if (!dirty) return;

            for (int s = 0; s < matCount; s++)
            {
                bool wantFlip = false;
                if (s < checkCount)
                {
                    int boneIdx = entry.SubmeshBone[s];
                    Transform? bone = boneIdx >= 0 && boneIdx < entry.Bones.Length ? entry.Bones[boneIdx] : null;
                    if (bone != null)
                        wantFlip = NeedsCullFlip(bone.localToWorldMatrix, entry.BindDetSign[s]);
                }

                entry.AppliedFlipped[s] = wantFlip;
                var orig = entry.OrigMats[s];
                if (!wantFlip || orig == null || !orig.HasProperty(CullId))
                {
                    entry.AppliedMats[s] = orig;
                    fader?.SyncDepthMaterial(skin, s, orig);
                    continue;
                }

                var origCull = (CullMode)Mathf.RoundToInt(orig.GetFloat(CullId));
                var flippedCull = FlippedCull(origCull);
                if (flippedCull == origCull)
                {
                    entry.AppliedMats[s] = orig;
                    fader?.SyncDepthMaterial(skin, s, orig);
                    continue;
                }

                if (entry.FlippedMats[s] == null)
                {
                    var clone = new Material(orig)
                    {
                        name = orig.name + " (MirrorCull)",
                        hideFlags = HideFlags.HideAndDontSave,
                    };
                    clone.SetFloat(CullId, (float)flippedCull);
                    SyncFadeProperties(orig, clone, entry.HasFadeDepthPass[s], fadeDepthOn, fadeDepthTex,
                        ref entry.AppliedDepthOn[s], ref entry.AppliedDepthTex[s], forceDepth: fadeDepthOn || fadeDepthTex != null);
                    entry.FlippedMats[s] = clone;
                }
                else
                {
                    entry.FlippedMats[s]!.SetFloat(CullId, (float)flippedCull);
                    SyncFadeProperties(orig, entry.FlippedMats[s]!, entry.HasFadeDepthPass[s], fadeDepthOn, fadeDepthTex,
                        ref entry.AppliedDepthOn[s], ref entry.AppliedDepthTex[s], forceDepth: false);
                }
                entry.AppliedMats[s] = entry.FlippedMats[s];
                fader?.SyncDepthMaterial(skin, s, entry.FlippedMats[s]);
            }

            skin.sharedMaterials = entry.AppliedMats;
            LocalRevision++;
            MaterialRevision++;
        }

        private static void SyncFadeProperties(Material orig, Material flipped, bool hasFadeDepthPass,
            bool fadeDepthOn, Texture? fadeDepthTex, ref bool appliedDepthOn, ref Texture? appliedDepthTex, bool forceDepth)
        {
            if (orig.HasProperty(ActorAlphaId))
            {
                float alpha = orig.GetFloat(ActorAlphaId);
                if (flipped.GetFloat(ActorAlphaId) != alpha)
                    flipped.SetFloat(ActorAlphaId, alpha);
            }
            if (hasFadeDepthPass)
            {
                if (forceDepth || appliedDepthOn != fadeDepthOn)
                {
                    appliedDepthOn = fadeDepthOn;
                    flipped.SetFloat(ActorFadeDepth.OnId, fadeDepthOn ? 1f : 0f);
                }
                if ((forceDepth && fadeDepthTex != null) || !ReferenceEquals(appliedDepthTex, fadeDepthTex))
                {
                    appliedDepthTex = fadeDepthTex;
                    flipped.SetTexture(ActorFadeDepth.DepthId, fadeDepthTex);
                }
            }
        }

        private void RebuildMeshCache(Entry entry, SkinnedMeshRenderer skin, Mesh mesh, ActorFader? fader = null)
        {
            RestoreAndDestroy(entry, fader);
            entry.LastMesh = mesh;
            entry.Bones = skin.bones ?? Array.Empty<Transform?>();

            int subCount = mesh.subMeshCount;
            entry.SubmeshBone = new int[subCount];
            entry.BindDetSign = new float[subCount];
            entry.OrigMats = Array.Empty<Material?>();
            entry.FlippedMats = Array.Empty<Material?>();
            entry.AppliedMats = Array.Empty<Material?>();
            entry.AppliedFlipped = Array.Empty<bool>();
            entry.HasFadeDepthPass = Array.Empty<bool>();
            entry.AppliedDepthOn = Array.Empty<bool>();
            entry.AppliedDepthTex = Array.Empty<Texture?>();

            _weightBuf.Clear();
            mesh.GetBoneWeights(_weightBuf);
            _bindBuf.Clear();
            mesh.GetBindposes(_bindBuf);

            for (int s = 0; s < subCount; s++)
            {
                int boneIdx = 0;
                if (_weightBuf.Count > 0 && mesh.isReadable)
                {
                    _triBuf.Clear();
                    mesh.GetTriangles(_triBuf, s, false);
                    for (int t = 0; t < _triBuf.Count; t++)
                    {
                        int vi = _triBuf[t];
                        if ((uint)vi >= (uint)_weightBuf.Count) continue;
                        var bw = _weightBuf[vi];
                        if (bw.weight0 > 0f) { boneIdx = bw.boneIndex0; break; }
                    }
                }
                else if (_weightBuf.Count > 0)
                {
                    boneIdx = _weightBuf[0].boneIndex0;
                }

                entry.SubmeshBone[s] = boneIdx;
                float bindSign = 1f;
                if (boneIdx >= 0 && boneIdx < _bindBuf.Count)
                {
                    float d = MatrixDet3x3(_bindBuf[boneIdx]);
                    if (float.IsFinite(d) && d < 0f) bindSign = -1f;
                }
                entry.BindDetSign[s] = bindSign;
            }
        }

        private void RestoreAndDestroy(Entry entry, ActorFader? fader = null)
        {
            if (entry.Renderer != null && entry.OrigMats.Length > 0)
            {
                _matBuf.Clear();
                entry.Renderer.GetSharedMaterials(_matBuf);
                bool anyOurs = false;
                if (_matBuf.Count == entry.OrigMats.Length)
                {
                    for (int s = 0; s < entry.OrigMats.Length; s++)
                    {
                        if (entry.FlippedMats[s] != null && ReferenceEquals(_matBuf[s], entry.FlippedMats[s]))
                        {
                            anyOurs = true;
                            entry.AppliedMats[s] = entry.OrigMats[s];
                            fader?.SyncDepthMaterial(entry.Renderer, s, entry.OrigMats[s]);
                        }
                        else
                        {
                            entry.AppliedMats[s] = _matBuf[s];
                        }
                    }
                    if (anyOurs)
                    {
                        entry.Renderer.sharedMaterials = entry.AppliedMats;
                        LocalRevision++;
                        MaterialRevision++;
                    }
                }
            }
            DestroyFlipped(entry);
            for (int s = 0; s < entry.AppliedFlipped.Length; s++)
            {
                entry.AppliedFlipped[s] = false;
                entry.AppliedDepthOn[s] = false;
                entry.AppliedDepthTex[s] = null;
            }
        }

        /// <summary>
        /// Restores original materials on every tracked renderer and destroys flipped clones without discarding the
        /// cached bone/submesh tables. Called before <see cref="ActorFader"/> captures or restores materials so the
        /// fader never captures a <see cref="SkinMirrorCull"/> clone as its original.
        /// </summary>
        internal void Restore(ActorFader? fader = null)
        {
            for (int i = 0; i < _entries.Count; i++)
                RestoreAndDestroy(_entries[i], fader);
            _anyFlipped = false;
        }

        private static void DestroyFlipped(Entry entry)
        {
            for (int s = 0; s < entry.FlippedMats.Length; s++)
            {
                if (entry.FlippedMats[s] != null)
                {
                    DestroyMaterial(entry.FlippedMats[s]!);
                    entry.FlippedMats[s] = null;
                }
            }
        }

        private static void DestroyMaterial(Material m)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(m);
            else UnityEngine.Object.DestroyImmediate(m);
        }

        public void Dispose()
        {
            for (int i = 0; i < _entries.Count; i++)
                RestoreAndDestroy(_entries[i]);
            _entries.Clear();
            _matBuf.Clear();
            _triBuf.Clear();
            _weightBuf.Clear();
            _bindBuf.Clear();
            _checkedInstance = null;
            _checkedMeshSwaps = -1;
            _hasSkinnedRenderer = false;
            _hasStaticMirror = false;
            _anyFlipped = false;
        }
    }
}
