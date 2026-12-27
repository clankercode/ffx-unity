#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B37: how a fiend's or an aeon's avatar is framed. The party keep their head-bone framing
    /// (<see cref="BattlePortraits"/>); everyone else gets one of these, decided once per model from its shape.
    /// </summary>
    internal enum PortraitMode
    {
        /// <summary>Decide from the shape (the default).</summary>
        Auto,
        /// <summary>Head and shoulders, as the party: a body that stands taller than it is long, its head on top.</summary>
        Humanoid,
        /// <summary>The head and the front of the body: a long body with its head at one end (wolves, serpents, birds).</summary>
        Quadruped,
        /// <summary>Most of the body with breathing room at the top (~84% height fill, keeping the upper silhouette and outline inside the disc).</summary>
        Midpoint,
        /// <summary>All of the body: sparse or blocky fiends (the elementals, whose parts float apart).</summary>
        FrameAll,
        /// <summary>For the checks (<c>--portrait-mode=legacy</c>): lane B28's framing, as before B37.</summary>
        Legacy,
    }

    /// <summary>What <see cref="PortraitFraming.Classify"/> reads off a body: all in the units of the points.</summary>
    internal struct PortraitShape
    {
        /// <summary>Feet to top; the longest horizontal extent; across it.</summary>
        public float Height, Length, Width;
        /// <summary>Where the head point is: along the long axis (0..1, either end), and up the body (0 feet, 1 top).</summary>
        public float HeadAlong, HeadUp;
        /// <summary>
        /// The drawn parts' own boxes' volume over the whole body's box (low: small parts floating apart, an elemental's
        /// orbs; one skinned mesh, or parts that overlap, give 1 or more).
        /// </summary>
        public float Solid;
        public int Points;
        /// <summary>How near an end of the long axis the head is (0 the middle, 1 an end).</summary>
        public float HeadAtEnd => Mathf.Abs(HeadAlong - .5f) * 2;
        public override string ToString() => FormattableString.Invariant(
            $"height {Height:F1}, length {Length:F1}, width {Width:F1}, head {HeadAlong:F2} along and {HeadUp:F2} up, solid {Solid:F2}, {Points} points");
    }

    /// <summary>
    /// Lane B37: a fiend's or an aeon's body as points, sampled once from its drawn parts' vertices (up to
    /// <see cref="Most"/>, spread evenly). A skinned vertex goes with the bone that weighs most on it, in that bone's
    /// space as bound; a rigid part's with the part. <see cref="Pose"/> places them as the body stands now, each
    /// transform read once a frame (not once a point). <see cref="Rest"/> gives them as the skin was bound (its bind
    /// pose, the model's rest), which is the same whatever pose the body was first seen in: the framing mode is read
    /// off that, so a fiend first seen mid-attack, mid-spawn or mid-bob gets the same mode every battle. A body with
    /// no skin (rigid parts only) has no bind pose: its rest is the pose it was sampled in (<see cref="RestIsBound"/> false).
    /// </summary>
    internal sealed class PortraitBody
    {
        /// <summary>The most points a body is framed by.</summary>
        internal const int Most = 192;
        private readonly Vector3[] _local, _rest;
        private readonly int[] _space;
        private readonly Transform?[] _spaces;
        private readonly Matrix4x4[] _restOf, _now;
        private readonly bool[] _live;
        private readonly Transform? _headBone;
        private readonly Matrix4x4 _headRest;
        internal int Count => _local.Length;
        /// <summary>How many transforms the points hang on (each read once a frame).</summary>
        internal int Spaces => _spaces.Length;
        /// <summary>Every point came from a skin: <see cref="Rest"/> is the bind pose, not a pose seen in play.</summary>
        internal bool RestIsBound { get; }
        /// <summary>The drawn parts' own boxes' volume over the body's box, at rest (<see cref="PortraitShape.Solid"/>).</summary>
        internal float RestSolid { get; }

        private PortraitBody(Vector3[] local, Vector3[] rest, int[] space, Transform?[] spaces, Matrix4x4[] restOf, bool bound, float solid,
            Transform? headBone, Matrix4x4 headRest)
        {
            _local = local; _rest = rest; _space = space; _spaces = spaces; _restOf = restOf; RestIsBound = bound; RestSolid = solid;
            _now = new Matrix4x4[spaces.Length]; _live = new bool[spaces.Length];
            _headBone = headBone; _headRest = headRest;
        }

        private static readonly List<Vector3> Vertices = new();
        private static readonly List<BoneWeight> Weights = new();
        private static readonly List<Matrix4x4> Binds = new();
        private static readonly List<SkinnedMeshRenderer> Skins = new();

        /// <summary>
        /// Lane B173: samples a body through <see cref="Animation.IRigView"/> (its shown skinned renderers and canonical
        /// <c>Head</c>/<c>Neck</c> bone, never matching <c>"SkeletonNode_"</c> strings). Falls back to
        /// <paramref name="model"/>'s parts for rigid-only models or unmapped Classic rigs.
        /// </summary>
        internal static PortraitBody? Sample(ClassicLibrary.Instance model, Animation.IRigView? rig, int most = Most)
        {
            if (rig == null || !rig.Mapped)
            {
                Animation.RigReadAudit.NotePortraitBody(mapped: false);
                return Sample(model, (string?)null, most);
            }
            Animation.RigReadAudit.NotePortraitBody(mapped: true);
            Transform? headTransform = rig.PosedSocketNode(Animation.CanonicalRig.SocketHead, Animation.CanonicalRig.Head)
                ?? rig.Bone(Animation.CanonicalRig.Head)
                ?? rig.Bone(Animation.CanonicalRig.Neck);
            Skins.Clear();
            rig.SkinnedRenderers(Skins);
            try
            {
                int total = 0;
                for (int i = 0; i < Skins.Count; i++)
                {
                    var s = Skins[i];
                    if (s != null && s.enabled && s.sharedMesh is { isReadable: true } m) total += m.vertexCount;
                }
                if (total == 0) return Sample(model, (string?)null, most);
                return SampleSkinned(Skins, total, headTransform, most);
            }
            finally
            {
                Skins.Clear();
            }
        }

        private static PortraitBody? SampleSkinned(List<SkinnedMeshRenderer> skins, int total, Transform? headTransform, int most)
        {
            if (total == 0 || most <= 0) return null;
            var local = new List<Vector3>(most);
            var rest = new List<Vector3>(most);
            var space = new List<int>(most);
            var spaces = new List<Transform?>();
            var restOf = new List<Matrix4x4>();
            var index = new Dictionary<Transform, int>();
            bool anyBox = false;
            Transform? head = null;
            var headRest = Matrix4x4.identity;
            Bounds whole = default;
            float parts = 0;
            float step = Mathf.Max(1f, total / (float)most), next = 0;
            int seen = 0;
            for (int si = 0; si < skins.Count; si++)
            {
                var skin = skins[si];
                if (skin == null || !skin.enabled || skin.sharedMesh is not { isReadable: true } mesh) continue;
                mesh.GetVertices(Vertices);
                mesh.GetBoneWeights(Weights);
                mesh.GetBindposes(Binds);
                var bones = skin.bones;
                if (Weights.Count != Vertices.Count || Binds.Count == 0) continue;
                var at = skin.transform.localToWorldMatrix;
                var box = Carry(at, mesh.bounds);
                if (anyBox) whole.Encapsulate(box); else { whole = box; anyBox = true; }
                parts += box.size.x * box.size.y * box.size.z;
                if (headTransform != null && head == null)
                    for (int k = 0; k < bones.Length && k < Binds.Count; k++)
                        if (ReferenceEquals(bones[k], headTransform) && Binds[k] != Matrix4x4.identity)
                        { head = bones[k]; headRest = at * Binds[k].inverse; break; }
                for (int v = 0; v < Vertices.Count && local.Count < most; v++, seen++)
                {
                    if (seen < next) continue;
                    next += step;
                    var p = Vertices[v];
                    var w = Weights[v];
                    int b = w.boneIndex0; float weight = w.weight0;
                    if (w.weight1 > weight) { b = w.boneIndex1; weight = w.weight1; }
                    if (w.weight2 > weight) { b = w.boneIndex2; weight = w.weight2; }
                    if (w.weight3 > weight) { b = w.boneIndex3; weight = w.weight3; }
                    if (b < 0 || b >= bones.Length || b >= Binds.Count || bones[b] == null) continue;
                    Transform t = bones[b];
                    Vector3 l = Binds[b].MultiplyPoint3x4(p);
                    Matrix4x4 into = at * Binds[b].inverse;
                    Vector3 r = at.MultiplyPoint3x4(p);
                    if (!Finite(l) || !Finite(r)) continue;
                    if (!index.TryGetValue(t, out int s)) { s = spaces.Count; index.Add(t, s); spaces.Add(t); restOf.Add(into); }
                    local.Add(l); rest.Add(r); space.Add(s);
                }
            }
            Vertices.Clear(); Weights.Clear(); Binds.Clear();
            if (local.Count == 0) return null;
            float volume = Mathf.Max(whole.size.x * whole.size.y * whole.size.z, 1e-6f);
            return new PortraitBody(local.ToArray(), rest.ToArray(), space.ToArray(), spaces.ToArray(), restOf.ToArray(), true,
                parts / volume, head, headRest);
        }

        /// <summary>
        /// The body's points (null when no drawn part's mesh can be read). <paramref name="headElement"/> is the game
        /// element of the bone the head point hangs on (&lt; 0: none), matched against both <c>SkeletonNode_N</c> and
        /// numbered copies such as <c>SkeletonNode2_N</c> without allocating a bone-name string.
        /// </summary>
        internal static PortraitBody? Sample(ClassicLibrary.Instance model, int headElement, int most = Most) =>
            Sample(model, headBone: null, headElement: headElement, most: most);

        /// <summary>
        /// The body's points (null when no drawn part's mesh can be read). <paramref name="headBone"/> names the bone the
        /// game's head point hangs on (its point table's), to carry that point to the rest pose (<see cref="RestOf"/>).
        /// </summary>
        internal static PortraitBody? Sample(ClassicLibrary.Instance model, string? headBone = null, int most = Most)
        {
            int headElement = StateView3D.BoneDriver.TryParseSkeletonElement(headBone, out int parsed) ? parsed : -1;
            return Sample(model, headBone, headElement, most);
        }

        private static PortraitBody? Sample(ClassicLibrary.Instance model, string? headBone, int headElement, int most)
        {
            int total = 0;
            foreach (var part in model.Parts)
                if (Readable(part)) total += part.Mesh.vertexCount;
            if (total == 0 || most <= 0) return null;
            var local = new List<Vector3>(most);
            var rest = new List<Vector3>(most);
            var space = new List<int>(most);
            var spaces = new List<Transform?>();
            var restOf = new List<Matrix4x4>();
            var index = new Dictionary<Transform, int>();
            bool bound = true, anyBox = false;
            Transform? head = null;
            bool headIsPrimary = false;
            var headRest = Matrix4x4.identity;
            Bounds whole = default;
            float parts = 0;
            float step = Mathf.Max(1f, total / (float)most), next = 0;
            int seen = 0;
            foreach (var part in model.Parts)
            {
                if (!Readable(part)) continue;
                var mesh = part.Mesh;
                var skin = part.Renderer as SkinnedMeshRenderer;
                Transform[]? bones = null;
                mesh.GetVertices(Vertices);
                if (skin != null)
                {
                    mesh.GetBoneWeights(Weights); mesh.GetBindposes(Binds);
                    bones = skin.bones;
                    if (Weights.Count != Vertices.Count || Binds.Count == 0) bones = null;
                }
                // where the part is at rest: a skin's vertices are its bind pose in the renderer's space
                var at = part.Renderer.transform.localToWorldMatrix;
                var box = skin != null ? Carry(at, mesh.bounds) : part.Renderer.bounds;
                if (skin == null) bound = false;
                if (anyBox) whole.Encapsulate(box); else { whole = box; anyBox = true; }
                parts += box.size.x * box.size.y * box.size.z;
                // the head point's bone as bound (a joint no vertex uses keeps the identity there, which says nothing:
                // then the bone of the point nearest the head stands in, RestOf)
                if (bones != null && (headBone != null || headElement >= 0) && !headIsPrimary)
                {
                    for (int k = 0; k < bones.Length && k < Binds.Count; k++)
                    {
                        if (bones[k] == null || Binds[k] == Matrix4x4.identity) continue;
                        bool matched = false, primary = false;
                        if (headElement >= 0 && StateView3D.BoneDriver.TryParseSkeletonElement(bones[k].name, out int elem, out bool isPrimary) && elem == headElement)
                        {
                            matched = true;
                            primary = isPrimary;
                        }
                        else if (headBone != null && bones[k].name == headBone)
                        {
                            matched = true;
                            primary = true;
                        }
                        if (!matched) continue;
                        if (head == null || (primary && !headIsPrimary))
                        {
                            head = bones[k];
                            headRest = at * Binds[k].inverse;
                            headIsPrimary = primary;
                            if (primary) break;
                        }
                    }
                }
                for (int v = 0; v < Vertices.Count && local.Count < most; v++, seen++)
                {
                    if (seen < next) continue;
                    next += step;
                    var p = Vertices[v];
                    Transform t = part.Renderer.transform;
                    var into = at;
                    var l = p;
                    if (skin != null)
                    {
                        if (bones == null) continue;
                        var w = Weights[v];
                        int b = w.boneIndex0; float weight = w.weight0;
                        if (w.weight1 > weight) { b = w.boneIndex1; weight = w.weight1; }
                        if (w.weight2 > weight) { b = w.boneIndex2; weight = w.weight2; }
                        if (w.weight3 > weight) b = w.boneIndex3;
                        if (b < 0 || b >= bones.Length || b >= Binds.Count || bones[b] == null) continue;
                        t = bones[b];
                        l = Binds[b].MultiplyPoint3x4(p);
                        into = at * Binds[b].inverse;
                    }
                    var r = at.MultiplyPoint3x4(p);
                    if (!Finite(l) || !Finite(r)) continue;
                    if (!index.TryGetValue(t, out int s)) { s = spaces.Count; index.Add(t, s); spaces.Add(t); restOf.Add(into); }
                    local.Add(l); rest.Add(r); space.Add(s);
                }
            }
            Vertices.Clear(); Weights.Clear(); Binds.Clear();
            if (local.Count == 0) return null;
            float volume = Mathf.Max(whole.size.x * whole.size.y * whole.size.z, 1e-6f);
            return new PortraitBody(local.ToArray(), rest.ToArray(), space.ToArray(), spaces.ToArray(), restOf.ToArray(), bound,
                parts / volume, head, headRest);
        }

        private static bool Readable(ClassicLibrary.Part part) =>
            part.Renderer != null && part.Renderer.enabled && part.Mesh != null && part.Mesh.isReadable;

        private static bool Finite(Vector3 p) => !float.IsNaN(p.x + p.y + p.z) && !float.IsInfinity(p.x + p.y + p.z);

        /// <summary>A box carried by a matrix (the box round its eight corners).</summary>
        private static Bounds Carry(Matrix4x4 m, Bounds b)
        {
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            for (int k = 0; k < 8; k++)
            {
                var c = m.MultiplyPoint3x4(new Vector3((k & 1) == 0 ? b.min.x : b.max.x, (k & 2) == 0 ? b.min.y : b.max.y, (k & 4) == 0 ? b.min.z : b.max.z));
                lo = Vector3.Min(lo, c); hi = Vector3.Max(hi, c);
            }
            return new Bounds((lo + hi) * .5f, hi - lo);
        }

        /// <summary>
        /// The points as the body stands now, into <paramref name="into"/> (its length at least <see cref="Count"/>); a
        /// point whose transform is gone or not drawn is left out. Each transform is read once. No allocation.
        /// </summary>
        internal int Pose(Vector3[] into)
        {
            for (int s = 0; s < _spaces.Length; s++)
            {
                var t = _spaces[s];
                _live[s] = t != null && t.gameObject.activeInHierarchy;
                if (_live[s]) _now[s] = t!.localToWorldMatrix;
            }
            int n = 0;
            for (int i = 0; i < _local.Length && n < into.Length; i++)
            {
                int s = _space[i];
                if (_live[s]) into[n++] = _now[s].MultiplyPoint3x4(_local[i]);
            }
            return n;
        }

        /// <summary>The points at rest (as bound), into <paramref name="into"/>, in the world as the body stood when sampled.</summary>
        internal int Rest(Vector3[] into)
        {
            int n = Mathf.Min(_rest.Length, into.Length);
            Array.Copy(_rest, into, n);
            return n;
        }

        /// <summary>
        /// The body's shape at rest (<see cref="PortraitFraming.Measure"/>), with the game's head point as it stands now
        /// (<paramref name="posedHead"/>) carried there; <paramref name="scratch"/> holds at least <see cref="Count"/> points.
        /// </summary>
        internal PortraitShape RestShape(Vector3 posedHead, Vector3[] scratch) =>
            PortraitFraming.Measure(scratch, Rest(scratch), RestOf(posedHead), RestSolid);

        /// <summary>
        /// A point on the body as it stands now (the game's head point) carried to the rest pose with the bone it hangs
        /// on: the head bone when <see cref="Sample"/> found it, else the transform of the body's point nearest to it.
        /// </summary>
        internal Vector3 RestOf(Vector3 posed)
        {
            if (_headBone != null) return _headRest.MultiplyPoint3x4(_headBone.worldToLocalMatrix.MultiplyPoint3x4(posed));
            int best = -1;
            float near = float.PositiveInfinity;
            for (int i = 0; i < _local.Length; i++)
            {
                var t = _spaces[_space[i]];
                if (t == null) continue;
                float d = (t.localToWorldMatrix.MultiplyPoint3x4(_local[i]) - posed).sqrMagnitude;
                if (d < near) { near = d; best = i; }
            }
            if (best < 0) return posed;
            int s = _space[best];
            return _restOf[s].MultiplyPoint3x4(_spaces[s]!.worldToLocalMatrix.MultiplyPoint3x4(posed));
        }
    }

    internal static class PortraitFraming
    {
        /// <summary>The picture's field of view (degrees), as <see cref="BattlePortraits"/> draws it.</summary>
        internal const float Fov = 22f;

        /// <summary>
        /// Models whose shape alone frames them badly, by their file (<c>m209</c>). Shape decides for the rest.
        /// </summary>
        internal static readonly Dictionary<string, PortraitMode> ByModel = new()
        {
            // the Larva: a round body whose head point floats above it (the owner's picture, 2026-12-05)
            ["m209"] = PortraitMode.Midpoint,
            // the elementals: a column of orbs with two arms circling it
            ["m080"] = PortraitMode.FrameAll,
            // figures bound with their arms out (a T or A pose), as wide as they are tall at rest with the head point on
            // top: by their box alone the same as a round body with its head point above it (a Larva, a flan), which is
            // midpoint. The owner, 2026-12-05: Kimahri as a foe (Besaid, bsil04_00) had the top third of his picture empty.
            ["m112"] = PortraitMode.Humanoid,
            // Biran and Yenke Ronso (Mt. Gagazet, mtgz01_10), bound the same way
            ["m134"] = PortraitMode.Humanoid,
            ["m135"] = PortraitMode.Humanoid,
        };

        /// <summary>The mode forced for the checks (<c>--portrait-mode=humanoid|quadruped|midpoint|frame-all|legacy</c>), else Auto.</summary>
        internal static PortraitMode Forced(string? arg) => Parse(arg) ?? PortraitMode.Auto;

        internal static PortraitMode? Parse(string? s) => s?.ToLowerInvariant() switch
        {
            "humanoid" => PortraitMode.Humanoid,
            "quadruped" => PortraitMode.Quadruped,
            "midpoint" => PortraitMode.Midpoint,
            "frame-all" or "frameall" or "all" => PortraitMode.FrameAll,
            "legacy" => PortraitMode.Legacy,
            "auto" => PortraitMode.Auto,
            _ => null,
        };

        internal static string Name(PortraitMode m) => m switch
        {
            PortraitMode.Humanoid => "humanoid",
            PortraitMode.Quadruped => "quadruped",
            PortraitMode.Midpoint => "midpoint",
            PortraitMode.FrameAll => "frame-all",
            PortraitMode.Legacy => "legacy",
            _ => "auto",
        };

        /// <summary>
        /// Lane B353: outer reach (in multiples of the median radial distance from the coordinate-wise median) that must
        /// be exceeded before outlier pruning runs. Normal winged, tailed, limbed and floating-orb bodies (Valefor,
        /// Bahamut, Ixion, Mindy, Shiva, Ifrit, Gold Element) stay within this reach and take the O(n) fast path
        /// untouched, preserving B37's framing modes and silhouettes. Models with genuine far-reaching appendages
        /// (Anima's chains at 3.5–7.1×, long whips, protruding lances/props, attached effects) exceed it and run the
        /// density filter.
        /// </summary>
        internal const float CoreTriggerScale = 4.0f;
        /// <summary>
        /// Lane B353: inner radius (in multiples of the median radial distance from the coordinate-wise median) always
        /// kept in a body's core once <see cref="CoreTriggerScale"/> triggers outlier pruning.
        /// </summary>
        internal const float CoreKeepScale = 2.2f;
        /// <summary>Lane B353: neighbourhood radius (in multiples of median radial distance) used to measure local density for points beyond <see cref="CoreKeepScale"/>.</summary>
        internal const float CoreDensityRadius = 1.4f;
        /// <summary>Lane B353: minimum local-density share (of the body's 85th-percentile density) required for a point beyond <see cref="CoreKeepScale"/> to stay in the core.</summary>
        internal const float CoreMinDensityShare = 0.25f;

        internal static int CoreCalls;

        /// <summary>
        /// Lane B353: copies the core points of <paramref name="points"/>[0..<paramref name="count"/>] into
        /// <paramref name="into"/>, dropping thin far-reaching parts (chains, long cloth, weapons, tails, attached
        /// effects) when the model has points reaching past <see cref="CoreTriggerScale"/> times the median radial
        /// distance from the coordinate-wise median. Once triggered, points within <see cref="CoreKeepScale"/> stay
        /// unconditionally and points beyond stay only when their local point density within
        /// <see cref="CoreDensityRadius"/> times the median radius is at least <see cref="CoreMinDensityShare"/> of
        /// the body's 85th-percentile density. Compact bodies, winged/tailed silhouettes and floating orbs take the O(n)
        /// fast path untouched. No allocation after scratch warm-up.
        /// </summary>
        internal static int Core(Vector3[] points, int count, Vector3[] into, out Vector3 median)
        {
            CoreCalls++;
            median = Vector3.zero;
            if (count <= 0) return 0;
            Grow(count);
            int finite = 0;
            for (int i = 0; i < count; i++)
            {
                var p = points[i];
                if (!float.IsFinite(p.x + p.y + p.z)) continue;
                _finite[finite] = p;
                _sorted[finite] = p.x;
                finite++;
            }
            if (finite == 0) return 0;
            float mx = MedianInPlace(_sorted, finite);
            for (int i = 0; i < finite; i++) _sorted[i] = _finite[i].y;
            float my = MedianInPlace(_sorted, finite);
            for (int i = 0; i < finite; i++) _sorted[i] = _finite[i].z;
            float mz = MedianInPlace(_sorted, finite);
            median = new Vector3(mx, my, mz);
            if (!float.IsFinite(mx + my + mz) || finite < 8)
            {
                Array.Copy(_finite, into, finite);
                return finite;
            }
            float maxSq = 0f;
            for (int i = 0; i < finite; i++)
            {
                var p = _finite[i];
                float dx = p.x - mx, dy = p.y - my, dz = p.z - mz;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (!float.IsFinite(d2)) d2 = float.PositiveInfinity;
                _distSq[i] = d2;
                _sorted[i] = d2;
                if (float.IsFinite(d2) && d2 > maxSq) maxSq = d2;
            }
            float medSq = Select(_sorted, 0, finite - 1, finite >> 1);
            if (!float.IsFinite(medSq) || !(medSq > 1e-8f))
            {
                Array.Copy(_finite, into, finite);
                return finite;
            }
            float triggerSq = (CoreTriggerScale * CoreTriggerScale) * medSq;
            if (!float.IsFinite(triggerSq) || maxSq <= triggerSq)
            {
                Array.Copy(_finite, into, finite);
                return finite;
            }
            float keepSq = (CoreKeepScale * CoreKeepScale) * medSq;
            if (!float.IsFinite(keepSq))
            {
                Array.Copy(_finite, into, finite);
                return finite;
            }
            float neighSq = (CoreDensityRadius * CoreDensityRadius) * medSq;
            for (int i = 0; i < finite; i++) _density[i] = 1f;
            for (int i = 0; i < finite; i++)
            {
                float xi = _finite[i].x, yi = _finite[i].y, zi = _finite[i].z;
                for (int j = i + 1; j < finite; j++)
                {
                    float dx = xi - _finite[j].x, dy = yi - _finite[j].y, dz = zi - _finite[j].z;
                    if (dx * dx + dy * dy + dz * dz <= neighSq)
                    {
                        _density[i] += 1f;
                        _density[j] += 1f;
                    }
                }
            }
            Array.Copy(_density, _sorted, finite);
            int refIdx = Mathf.Clamp(Mathf.FloorToInt(0.85f * (finite - 1)), 0, finite - 1);
            float minDensity = CoreMinDensityShare * Select(_sorted, 0, finite - 1, refIdx);
            int kept = 0;
            for (int i = 0; i < finite; i++)
                if (float.IsFinite(_distSq[i]) && (_distSq[i] <= keepSq || _density[i] >= minDensity)) kept++;
            if (kept < 8)
            {
                Array.Copy(_finite, into, finite);
                return finite;
            }
            int outCount = 0;
            for (int i = 0; i < finite; i++)
                if (float.IsFinite(_distSq[i]) && (_distSq[i] <= keepSq || _density[i] >= minDensity)) into[outCount++] = _finite[i];
            return outCount;
        }

        /// <summary>Mean of <paramref name="points"/>[0..<paramref name="count"/>] (zero when empty).</summary>
        internal static Vector3 MeanPoint(Vector3[] points, int count)
        {
            if (count <= 0) return Vector3.zero;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < count; i++) sum += points[i];
            return sum / count;
        }

        /// <summary>Lane B353: mean of the body's core points (unaffected by asymmetric far outliers).</summary>
        internal static Vector3 CoreCentre(Vector3[] points, int count)
        {
            if (count <= 0) return Vector3.zero;
            Grow(count);
            int n = Core(points, count, _core, out _);
            return MeanPoint(_core, n);
        }

        private static float MedianInPlace(float[] v, int n)
        {
            int hi = n >> 1, lo = (n - 1) >> 1;
            float a = Select(v, 0, n - 1, lo);
            return hi == lo ? a : .5f * (a + Select(v, lo, n - 1, hi));
        }

        /// <summary>
        /// A body's shape from its core points (<paramref name="count"/> of <paramref name="points"/>, world space, y up),
        /// the game's head point and <see cref="PortraitShape.Solid"/> (<paramref name="solid"/>). The long axis is the
        /// core points' main horizontal direction (bodies stand at any angle).
        /// </summary>
        internal static PortraitShape Measure(Vector3[] points, int count, Vector3 head, float solid = 1)
        {
            var s = new PortraitShape { Points = count, Solid = solid };
            if (count == 0) return s;
            Grow(count);
            int coreCount = Core(points, count, _core, out _);
            s.Points = coreCount;
            if (coreCount == 0) return s;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            double mx = 0, mz = 0;
            for (int i = 0; i < coreCount; i++)
            {
                var p = _core[i];
                minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
                mx += p.x; mz += p.z;
            }
            mx /= coreCount; mz /= coreCount;
            double xx = 0, xz = 0, zz = 0;
            for (int i = 0; i < coreCount; i++)
            {
                double dx = _core[i].x - mx, dz = _core[i].z - mz;
                xx += dx * dx; xz += dx * dz; zz += dz * dz;
            }
            // the main axis of the horizontal spread (a 2×2 covariance's first eigenvector)
            double angle = .5 * Math.Atan2(2 * xz, xx - zz);
            var along = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
            var across = new Vector2(-along.y, along.x);
            float lo = float.PositiveInfinity, hi = float.NegativeInfinity, wlo = float.PositiveInfinity, whi = float.NegativeInfinity;
            for (int i = 0; i < coreCount; i++)
            {
                float a = (float)((_core[i].x - mx) * along.x + (_core[i].z - mz) * along.y);
                float c = (float)((_core[i].x - mx) * across.x + (_core[i].z - mz) * across.y);
                lo = Mathf.Min(lo, a); hi = Mathf.Max(hi, a); wlo = Mathf.Min(wlo, c); whi = Mathf.Max(whi, c);
            }
            s.Height = maxY - minY; s.Length = hi - lo; s.Width = whi - wlo;
            float h = (float)((head.x - mx) * along.x + (head.z - mz) * along.y);
            s.HeadAlong = s.Length > 1e-4f ? Mathf.Clamp01((h - lo) / s.Length) : .5f;
            s.HeadUp = s.Height > 1e-4f ? (head.y - minY) / s.Height : 1;
            return s;
        }

        /// <summary>
        /// The mean of shapes read over several frames. The long axis may point either way from one frame to the next, so
        /// the head's place along it is averaged as its distance from the middle (<see cref="PortraitShape.HeadAtEnd"/>).
        /// </summary>
        internal static PortraitShape Mean(IReadOnlyList<PortraitShape> shapes)
        {
            var m = new PortraitShape { Points = int.MaxValue };
            if (shapes.Count == 0) return default;
            float end = 0;
            foreach (var s in shapes)
            {
                m.Height += s.Height; m.Length += s.Length; m.Width += s.Width; m.HeadUp += s.HeadUp; m.Solid += s.Solid;
                end += s.HeadAtEnd;
                m.Points = Math.Min(m.Points, s.Points);
            }
            float n = shapes.Count;
            m.Height /= n; m.Length /= n; m.Width /= n; m.HeadUp /= n; m.Solid /= n;
            m.HeadAlong = .5f + .5f * end / n;
            return m;
        }

        /// <summary>Below this <see cref="PortraitShape.Solid"/> a body's parts float apart (an elemental): all of it is framed.</summary>
        internal const float Sparse = .15f;

        /// <summary>The mode for a body's shape (<see cref="ByModel"/> comes first, in <see cref="BattlePortraits"/>).</summary>
        internal static PortraitMode Classify(in PortraitShape s)
        {
            if (s.Points < 8 || !(s.Height > 1e-3f)) return PortraitMode.FrameAll;
            if (s.Solid < Sparse) return PortraitMode.FrameAll;
            float flat = Mathf.Max(s.Length, s.Width);
            // stands tall with its head on top; a curve whose tip is the head point (Geneaux's tentacles: the point off at one
            // end of a long reach) is not a figure with shoulders, and is shown whole
            if (s.Height >= 1.25f * flat && s.HeadUp >= .70f)
                return s.HeadAtEnd >= .60f && s.Length >= .60f * s.Height ? PortraitMode.FrameAll : PortraitMode.Humanoid;
            // long, with its head towards one end. As measured: a Condor's head is .42 of the way to an end, a Dingo's .64,
            // Melusine's .82; a broad shell with its face on one side (Sinspawn Geneaux) .32, Buer and Geosgaeno 0
            if (s.Length >= 1.15f * s.Height && s.HeadAtEnd >= .40f) return PortraitMode.Quadruped;
            return PortraitMode.Midpoint;
        }

        // scratch for the fit, pre-sized above Posed's 320-point rigid-box ceiling (0 B/frame)
        private static float[] _u = new float[512], _v = new float[512], _su = new float[512], _sv = new float[512];
        private static float[] _d = new float[512], _distSq = new float[512], _density = new float[512];
        private static Vector3[] _core = new Vector3[512], _finite = new Vector3[512];

        /// <summary>
        /// The picture of <paramref name="mode"/>'s part of a body seen along <paramref name="direction"/> (from the
        /// body towards the camera): its centre and radius (the half-width the picture shows at the centre's depth),
        /// so that what the mode frames fills the disc and is centred in it. Thin far-reaching outliers (chains, long
        /// cloth, weapons, tails, attached effects) are first dropped via <see cref="Core"/> so they never set the
        /// extent or bounds. The core points are then fit as seen from far (each way between two percentiles of the
        /// mode's part), and once more through the camera's perspective at that distance. False with no points.
        /// </summary>
        internal static bool Fit(PortraitMode mode, Vector3[] points, int count, Vector3 head, Vector3 direction,
            out Vector3 centre, out float radius)
        {
            centre = head; radius = 0;
            if (count == 0 || !(direction.sqrMagnitude > 1e-8f)) return false;
            Grow(count);
            int coreCount = Core(points, count, _core, out _);
            return FitCore(mode, _core, coreCount, head, direction, out centre, out radius);
        }

        /// <summary>
        /// Fits <paramref name="mode"/> on already-filtered core points (<paramref name="core"/>[0..<paramref name="coreCount"/>])
        /// without re-running <see cref="Core"/>, so callers that also need the core centre (quadruped yaw) and internal
        /// <see cref="PortraitMode.FrameAll"/> fallbacks never duplicate the outlier pass.
        /// </summary>
        internal static bool FitCore(PortraitMode mode, Vector3[] core, int coreCount, Vector3 head, Vector3 direction,
            out Vector3 centre, out float radius)
        {
            centre = head; radius = 0;
            if (coreCount <= 0 || !(direction.sqrMagnitude > 1e-8f)) return false;
            Grow(coreCount);
            var d = direction.normalized;
            var right = Vector3.Cross(Vector3.up, d);
            if (right.sqrMagnitude < 1e-6f) right = Vector3.Cross(Vector3.forward, d);
            right.Normalize();
            var up = Vector3.Cross(d, right);

            // the part the mode frames, measured on the outlier-trimmed core
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity, extent = 0;
            Vector3 lo = core[0], hi = core[0];
            for (int i = 0; i < coreCount; i++)
            {
                var pt = core[i];
                minY = Mathf.Min(minY, pt.y); maxY = Mathf.Max(maxY, pt.y);
                lo = Vector3.Min(lo, pt); hi = Vector3.Max(hi, pt);
            }
            extent = Mathf.Max(hi.x - lo.x, Mathf.Max(hi.y - lo.y, hi.z - lo.z));
            float below = Mathf.Max(head.y - minY, 1e-3f);
            int n = 0;
            float depth = 0;
            for (int i = 0; i < coreCount; i++)
            {
                var p = core[i];
                bool take = mode switch
                {
                    // head and shoulders: the top of the body near the head, down to about two fifths of its height
                    PortraitMode.Humanoid => p.y >= head.y - .42f * below && Flat(p - head) <= .45f * below,
                    // the head and the front: within about half the body's length of the head
                    PortraitMode.Quadruped => (p - head).magnitude <= .55f * extent,
                    _ => true,
                };
                if (!take) continue;
                var q = p - head;
                _u[n] = Vector3.Dot(q, right); _v[n] = Vector3.Dot(q, up); _d[n] = Vector3.Dot(q, d);
                depth += _d[n]; n++;
            }
            // a head part with too few of the body's points: all of it rather than a dot
            if (n < 6)
            {
                if (mode == PortraitMode.FrameAll) return false;
                return FitCore(PortraitMode.FrameAll, core, coreCount, head, direction, out centre, out radius);
            }
            depth /= n;
            // lane B108: Midpoint keeps the outer silhouette (2% trim, 99th-percentile top kept) with ~16% breathing room
            // (<=84% height/width fill) so round/shell bosses like Sinspawn Geneaux show their top outline instead of
            // filling 100% of the disc; --old-midpoint-framing restores B37's middle-80% crop for before/after checks.
            bool newMidpoint = mode == PortraitMode.Midpoint && !LegacyMidpoint;
            float cut = mode == PortraitMode.Midpoint ? (LegacyMidpoint ? .10f : MidpointCut)
                : mode == PortraitMode.FrameAll ? .01f : .03f;
            // the head stays in the picture: always for a head mode, and for the others when the point is on the body (a
            // flan's face at its top; the Larva's point floats above it); a quadruped's with room for the snout ahead of it
            var inside = new Bounds(.5f * (lo + hi), hi - lo);
            inside.Expand(.04f * extent);
            bool withHead = mode == PortraitMode.Humanoid || mode == PortraitMode.Quadruped || inside.Contains(head);
            float room = mode == PortraitMode.Quadruped ? HeadRoom * extent : 0;
            Range(_u, n, cut, withHead ? 0 : float.NaN, room, out float u0, out float u1);
            Range(_v, n, cut, withHead ? 0 : float.NaN, room, out float v0, out float v1);
            if (newMidpoint)
            {
                Range(_v, n, .01f, float.NaN, 0, out _, out float vTop);
                if (vTop > v1) v1 = vTop;
            }
            float pad = mode == PortraitMode.Midpoint ? (LegacyMidpoint ? 1.02f : 1f / MidpointMaxFill) : 1.06f;
            radius = .5f * Mathf.Max(u1 - u0, v1 - v0) * pad;
            // never a speck: at least a tenth of the body
            radius = Mathf.Max(radius, .10f * extent, 1e-3f);
            centre = head + right * (.5f * (u0 + u1)) + up * (.5f * (v0 + v1)) + d * depth;

            // once more through the perspective from where the camera then stands: a near part looks larger
            float tan = Mathf.Tan(Fov * .5f * Mathf.Deg2Rad), distance = radius / tan;
            var eye = centre + d * distance;
            int m = 0;
            for (int i = 0; i < n; i++)
            {
                // the point back in space: head + u right + v up + d depth
                var p = head + right * _u[i] + up * _v[i] + d * _d[i];
                float z = Vector3.Dot(eye - p, d);
                if (z <= 1e-3f) continue;
                var q = p - eye;
                // where it lands in the picture, -1..1 across
                _su[m] = Vector3.Dot(q, right) / (z * tan); _sv[m] = Vector3.Dot(q, up) / (z * tan); m++;
            }
            if (m < 6) return true;
            float hx = float.NaN, hy = float.NaN, hroom = 0;
            if (withHead)
            {
                var q = head - eye;
                float z = Vector3.Dot(eye - head, d);
                if (z > 1e-3f) { hx = Vector3.Dot(q, right) / (z * tan); hy = Vector3.Dot(q, up) / (z * tan); hroom = room / (z * tan); }
            }
            Range(_su, m, cut, hx, hroom, out float x0, out float x1);
            Range(_sv, m, cut, hy, hroom, out float y0, out float y1);
            if (newMidpoint)
            {
                Range(_sv, m, .01f, float.NaN, 0, out _, out float yTop);
                if (yTop > y1) y1 = yTop;
            }
            float scale = .5f * Mathf.Max(x1 - x0, y1 - y0) * pad;
            if (!(scale > 1e-4f)) return true;
            // shift by the picture's own offset (at the centre's depth one unit across is the radius), then scale
            centre += right * (.5f * (x0 + x1) * radius) + up * (.5f * (y0 + y1) * radius);
            radius = Mathf.Max(radius * scale, .10f * extent, 1e-3f);
            return float.IsFinite(centre.x + centre.y + centre.z + radius);
        }

        /// <summary>The room kept round a quadruped's head point (its skull's back on a wolf), as a share of the body: the snout.</summary>
        internal const float HeadRoom = .12f;
        /// <summary>
        /// Lane B108: maximum share of the avatar height/width a <see cref="PortraitMode.Midpoint"/> body fills (0.84 ->
        /// ~16% total breathing room so big round bosses like Sinspawn Geneaux show their top silhouette and outline).
        /// </summary>
        internal const float MidpointMaxFill = .84f;
        /// <summary>Lane B108: percentile trim for <see cref="PortraitMode.Midpoint"/> (trims stray tips without cropping the shell).</summary>
        internal const float MidpointCut = .02f;
        /// <summary>For before/after checks (<c>--old-midpoint-framing</c>): restores B37's tight middle-80% framing.</summary>
        internal static bool LegacyMidpoint = GameSettings.Flag("old-midpoint-framing");

        private static float Flat(Vector3 v) => Mathf.Sqrt(v.x * v.x + v.z * v.z);

        private static void Grow(int count)
        {
            if (_u.Length >= count && _sorted.Length >= count) return;
            int size = Mathf.NextPowerOfTwo(count);
            if (_u.Length < size)
            {
                _u = new float[size]; _v = new float[size]; _su = new float[size]; _sv = new float[size];
                _d = new float[size]; _distSq = new float[size]; _density = new float[size];
                _core = new Vector3[size]; _finite = new Vector3[size];
            }
            if (_sorted.Length < size) _sorted = new float[size];
        }

        private static float[] _sorted = new float[512];

        /// <summary>
        /// The range of the first <paramref name="n"/> values between the <paramref name="cut"/> and 1 − cut
        /// percentiles, widened to hold <paramref name="keep"/> (NaN: nothing to keep) and no room round it (the other <c>Range</c> takes one).
        /// </summary>
        internal static void Range(float[] values, int n, float cut, float keep, out float lo, out float hi) =>
            Range(values, n, cut, keep, 0, out lo, out hi);

        internal static void Range(float[] values, int n, float cut, float keep, float room, out float lo, out float hi)
        {
            if (_sorted.Length < n) _sorted = new float[Mathf.NextPowerOfTwo(n)];
            Array.Copy(values, _sorted, n);
            int a = Mathf.Clamp(Mathf.FloorToInt(cut * (n - 1)), 0, n - 1), b = Mathf.Clamp(Mathf.CeilToInt((1 - cut) * (n - 1)), 0, n - 1);
            // the two order statistics by selection (linear on average), not a sort: the low one first, then the high one
            // among the values above it
            lo = Select(_sorted, 0, n - 1, a);
            hi = Select(_sorted, a, n - 1, b);
            if (!float.IsNaN(keep)) { lo = Mathf.Min(lo, keep - room); hi = Mathf.Max(hi, keep + room); }
        }

        /// <summary>The <paramref name="k"/>th smallest of <paramref name="v"/>[left..right] (Hoare's selection, in place).</summary>
        internal static float Select(float[] v, int left, int right, int k)
        {
            while (left < right)
            {
                float pivot = v[(left + right) >> 1];
                int i = left, j = right;
                while (i <= j)
                {
                    while (v[i] < pivot) i++;
                    while (v[j] > pivot) j--;
                    if (i <= j) { (v[i], v[j]) = (v[j], v[i]); i++; j--; }
                }
                if (k <= j) right = j;
                else if (k >= i) left = i;
                else break;
            }
            return v[k];
        }
    }
}
