// FFXU (lane B507, x2-yuna): draped cloth's own skin kept out of the legs.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    internal sealed partial class ClothChainDriver
    {
        // Lane B507: the leg capsules keep each chain's joints out of the legs, but the cloth drawn between them is not a
        // joint. FFX-2 Yuna's hem is skinned to the ends of two back panels (Cloth.3's 107 and Cloth.5's 120): each panel's
        // end passes its own side of the shin, so the shin goes between them and through the hem (0.93 of the shin's
        // radius walking). Rikku's side panel (152) is wider than its joint's capsule, so its far edge cuts the thigh
        // (0.92). Every joint was outside; only the skin was in. So after the chains are solved, a sample of each drape
        // chain's skinned vertices is skinned on the CPU and any that is deeper in a thigh or shin than it was authored is
        // pushed out by turning the chain link that carries it.

        private sealed class SkinBone
        {
            public Transform T = null!;
            public Matrix4x4 Bind;
            public Matrix4x4 Now;
            /// <summary>The colliding chain and the link (a joint with a tip) that turning moves this bone's skin; -1 none.</summary>
            public int Chain = -1, Link = -1;
            /// <summary>The entry that carries this link's push (the first bone entry with the same chain and link).</summary>
            public int Key = -1;
            public Vector3 Push, PushAt;
            public float PushLen;
            /// <summary>Lane B585: the height of the floor this link's tip rests on, this pass (-inf for none).</summary>
            public float FloorY;
            /// <summary>Lane B616: that floor's plane: on a slope it is higher under skin further up.</summary>
            public Plane Floor;
            /// <summary>Lane B585 (draw lift): this bone's index in its chain's <see cref="ChainState.Transforms"/>, -1 for
            /// a bone that is no chain joint (the body's).</summary>
            public int Joint = -1;
            /// <summary>Lane B585 (draw lift): how far up this joint must be drawn for the skin it carries (world).</summary>
            public float Lift;
        }

        private struct SkinSample
        {
            public Vector3 V;
            public int B0, B1, B2, B3;
            public float W0, W1, W2, W3;
            /// <summary>The share of a leg radius the vertex may lie inside the leg (as deep as it was authored).</summary>
            public float Inside;
            /// <summary>Lane B616: the ground last found under this sample on a slope, where it was then, and the gather.</summary>
            public Plane Ground;
            public Vector3 GroundAt;
            public int GroundGather;
        }

        private SkinBone[]? _skinBones;
        private SkinSample[]? _skinSamples;
        /// <summary>Skin bones that are chain links, by link index (top of each chain first).</summary>
        private int[]? _skinOrder;
        /// <summary>Lane B577: each chain's link entries (the <see cref="SkinBone.Key"/> of link l), -1 for none.</summary>
        private int[][]? _skinLinkKeys;
        private bool[]? _skinStepped;
        /// <summary>Leg skin radii in mesh units: left thigh, left shin, right thigh, right shin.</summary>
        private readonly float[] _legSkinR = new float[4];

        /// <summary>Lane B507: at most this many skin samples per driver (spread over the cloth).</summary>
        internal const int MaxSkinSamples = 768;
        /// <summary>Lane B507: samples are kept at least this share of the shin's skin radius apart.</summary>
        internal const float SkinSampleSpacing = 0.25f;
        /// <summary>Lane B507: a vertex is a chain's cloth when at least this much of its weight is on the chain.</summary>
        internal const float SkinChainWeight = 0.5f;
        private const float SkinMargin = 0.03f;
        private const float SkinMaxTurnDeg = 60f;
        private const int SkinPasses = 4;
        /// <summary>Review B507: a link pushes only skin at least this share of its reach (pivot to chain tip) from its
        /// pivot. Nearer, a small push needs a large turn that swings the whole chain (Auron's coat strip on another
        /// member's motions, whose first link has no length: 30-123 degrees a pass, 62 side flips a minute walking).</summary>
        internal static float SkinMinLever = 0.2f;

        /// <summary>Lane B577: a push its own link has no leverage for goes to the nearest levered link above (off only in
        /// the test that shows the fault without it).</summary>
        internal static bool SkinLeverUp = true;

        /// <summary>Lane B507: the skin pass (off only in tests that show the fault without it).</summary>
        internal static bool SkinLegs = true;

        /// <summary>For tests: skin samples taken (0: none, the pass is off).</summary>
        internal int SkinSampleCount => _skinSamples?.Length ?? 0;
        /// <summary>For tests and the census: link turns the skin pass made in the last tick.</summary>
        internal int LastSkinPushes { get; private set; }
        /// <summary>Lane B585: skin samples more than <see cref="SkinUnderReport"/> under the floor in the last tick, with
        /// the skin floor only reporting (the joint rule's capsule radius should leave none).</summary>
        internal int LastSkinUnderFloor { get; private set; }
        /// <summary>Lane B585: the skin floor turns links (true only in the test that shows the two rules fighting). The
        /// joints carry the cloth's thickness (<see cref="ChainState.SkinR"/>) instead; the skin floor only counts.</summary>
        internal static bool SkinFloorTurns = false;
        /// <summary>Review B585: count <see cref="LastSkinUnderFloor"/> (tests and <c>--cloth-floor-trace</c>). With the skin
        /// floor only reporting, the count was its only work: a floor search for every skin sample and every link, four
        /// passes a tick, 4.4 ms of the cloth's 15.5 at hiku19 (wedding Yuna) for a number nothing in the game reads.</summary>
        internal static bool SkinUnderCount = GameSettings.Flag("cloth-floor-trace");
        /// <summary>Review B585, for tests: floor searches the skin pass made in the last tick.</summary>
        internal int LastSkinFloorQueries { get; private set; }
        /// <summary>Lane B585: how far under the floor a skin sample counts, in units of the cloth's scale.</summary>
        internal const float SkinUnderReport = 0.02f;

        /// <summary>The leg skin radius of each segment: the 90th percentile of the distance from the bone of the
        /// vertices mostly (0.6+) skinned to it, in mesh units.</summary>
        private static float LegSkinRadius(List<float> d)
        {
            if (d.Count == 0) return 0f;
            FFXU.Runtime.Effects.FloatSort.Sort(d);
            return d[Mathf.Clamp(Mathf.CeilToInt(0.9f * d.Count) - 1, 0, d.Count - 1)];
        }

        private void SetSkinSamples(StateView3D.BoneDriver driver)
        {
            if (!_hasDrape || _leftUpperLeg == null || _leftLowerLeg == null || _leftFoot == null
                || _rightUpperLeg == null || _rightLowerLeg == null || _rightFoot == null) return;
            var chainOf = new Dictionary<Transform, (int Chain, int Link)>();
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!Collides(st.Spec) || st.LinkCount == 0) continue;
                for (int j = 0; j < st.Spec.Bones.Length && j < st.Transforms.Length; j++)
                {
                    var t = st.Transforms[j];
                    // A bone's skin lies about its own joint, so turning its own link barely moves it: the link above
                    // (its parent's, turning about the parent joint) carries the bone and its skin with leverage. The
                    // root bone has only its own.
                    int link = j > 0 ? j - 1 : 0;
                    if (t != null && link >= 0 && !chainOf.ContainsKey(t)) chainOf[t] = (c, link);
                }
            }
            if (chainOf.Count == 0) return;
            Transform[] legA = { _leftUpperLeg, _leftLowerLeg, _rightUpperLeg, _rightLowerLeg };
            Transform[] legB = { _leftLowerLeg, _leftFoot, _rightLowerLeg, _rightFoot };

            var bones = new List<SkinBone>();
            var samples = new List<SkinSample>();
            var legDist = new[] { new List<float>(), new List<float>(), new List<float>(), new List<float>() };
            var renderers = driver.InstanceRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var meshData = new List<(SkinnedMeshRenderer R, Vector3[] V, BoneWeight[] W, int[] Entry, Vector3[] LegA, Vector3[] LegB)>();
            foreach (var smr in renderers)
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var w = mesh.boneWeights;
                var binds = mesh.bindposes;
                var sb = smr.bones;
                if (w.Length == 0 || binds.Length != sb.Length) continue;
                var v = mesh.vertices;
                // The leg bones' bind places in mesh space (the skin's rest pose).
                var a = new Vector3[4];
                var b = new Vector3[4];
                bool legs = true;
                for (int k = 0; k < 4 && legs; k++)
                {
                    int ia = Array.IndexOf(sb, legA[k]), ib = Array.IndexOf(sb, legB[k]);
                    if (ia < 0 || ib < 0) { legs = false; break; }
                    a[k] = binds[ia].inverse.GetColumn(3);
                    b[k] = binds[ib].inverse.GetColumn(3);
                }
                if (!legs) continue;
                var entry = new int[sb.Length];
                for (int i = 0; i < sb.Length; i++) entry[i] = -1;
                var legBone = new int[4];
                for (int k = 0; k < 4; k++) legBone[k] = Array.IndexOf(sb, legA[k]);
                for (int vi = 0; vi < v.Length && vi < w.Length; vi++)
                    for (int k = 0; k < 4; k++)
                        if (WeightOn(w[vi], legBone[k]) >= 0.6f) legDist[k].Add(DistToSegment(v[vi], a[k], b[k]));
                meshData.Add((smr, v, w, entry, a, b));
            }
            foreach (var md in meshData) MeasureSkinRadii(md.R, md.V, md.W);
            for (int k = 0; k < 4; k++) _legSkinR[k] = LegSkinRadius(legDist[k]);
            if (_legSkinR[0] <= 0f || _legSkinR[1] <= 0f || _legSkinR[2] <= 0f || _legSkinR[3] <= 0f) return;
            float spacing = SkinSampleSpacing * Mathf.Min(_legSkinR[1], _legSkinR[3]);
            var taken = new HashSet<(int, int, int)>();

            foreach (var (smr, v, w, entry, a, b) in meshData)
            {
                var sb = smr.bones;
                var binds = smr.sharedMesh.bindposes;
                int Entry(int bi)
                {
                    if (bi < 0 || bi >= sb.Length || sb[bi] == null) return -1;
                    if (entry[bi] >= 0) return entry[bi];
                    var e = new SkinBone { T = sb[bi], Bind = binds[bi] };
                    if (chainOf.TryGetValue(sb[bi], out var cl))
                    {
                        e.Chain = cl.Chain; e.Link = cl.Link;
                        e.Joint = Array.IndexOf(_chains[cl.Chain].Transforms, sb[bi]);
                    }
                    bones.Add(e);
                    return entry[bi] = bones.Count - 1;
                }
                for (int vi = 0; vi < v.Length && vi < w.Length; vi++)
                {
                    var bw = w[vi];
                    float on = 0f;
                    on += OnChain(bw.boneIndex0, bw.weight0); on += OnChain(bw.boneIndex1, bw.weight1);
                    on += OnChain(bw.boneIndex2, bw.weight2); on += OnChain(bw.boneIndex3, bw.weight3);
                    if (on < SkinChainWeight) continue;
                    var cell = (Mathf.FloorToInt(v[vi].x / spacing), Mathf.FloorToInt(v[vi].y / spacing), Mathf.FloorToInt(v[vi].z / spacing));
                    if (!taken.Add(cell)) continue;
                    float inside = 0f;
                    for (int k = 0; k < 4; k++)
                        inside = Mathf.Max(inside, (_legSkinR[k] - DistToSegment(v[vi], a[k], b[k])) / _legSkinR[k]);
                    // Authored deep inside a leg (a belt end round the thigh): not cloth the legs move through.
                    if (inside > 0.9f) continue;
                    samples.Add(new SkinSample
                    {
                        V = v[vi], Inside = inside,
                        B0 = bw.weight0 > 0f ? Entry(bw.boneIndex0) : -1, W0 = bw.weight0,
                        B1 = bw.weight1 > 0f ? Entry(bw.boneIndex1) : -1, W1 = bw.weight1,
                        B2 = bw.weight2 > 0f ? Entry(bw.boneIndex2) : -1, W2 = bw.weight2,
                        B3 = bw.weight3 > 0f ? Entry(bw.boneIndex3) : -1, W3 = bw.weight3,
                    });
                }
                float OnChain(int bi, float weight) =>
                    weight > 0f && bi >= 0 && bi < sb.Length && sb[bi] != null && chainOf.ContainsKey(sb[bi]) ? weight : 0f;
            }
            if (samples.Count == 0) return;
            if (samples.Count > MaxSkinSamples)
            {
                // Spread the cap over the whole cloth.
                var kept = new List<SkinSample>(MaxSkinSamples);
                for (int i = 0; i < MaxSkinSamples; i++) kept.Add(samples[(int)((long)i * samples.Count / MaxSkinSamples)]);
                samples = kept;
            }
            _skinBones = bones.ToArray();
            _skinSamples = samples.ToArray();
            _skinStepped = new bool[_chains.Length];
            var order = new List<int>();
            var keyOf = new Dictionary<(int, int), int>();
            for (int e = 0; e < _skinBones.Length; e++)
            {
                var sb = _skinBones[e];
                if (sb.Chain < 0) continue;
                if (!keyOf.TryGetValue((sb.Chain, sb.Link), out int key)) { key = e; keyOf[(sb.Chain, sb.Link)] = e; order.Add(e); }
                sb.Key = key;
            }
            // Lane B577: every link above a sampled one gets an entry too, so a push its own link has no leverage for can
            // go to the nearest link up the chain that has (LeveredKey).
            var linkKeys = new int[_chains.Length][];
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                linkKeys[c] = new int[st.LinkCount];
                for (int l = 0; l < st.LinkCount; l++) linkKeys[c][l] = -1;
            }
            int deepest(int c) { int d = -1; foreach (var kv in keyOf) if (kv.Key.Item1 == c) d = Math.Max(d, kv.Key.Item2); return d; }
            var extra = new List<SkinBone>(_skinBones);
            for (int c = 0; c < _chains.Length; c++)
            {
                int d = deepest(c);
                for (int l = 0; l <= d && l < linkKeys[c].Length; l++)
                {
                    if (!keyOf.TryGetValue((c, l), out int key))
                    {
                        var link = _chains[c].Transforms[l];
                        if (link == null) continue;
                        key = extra.Count;
                        extra.Add(new SkinBone { T = link, Bind = Matrix4x4.identity, Chain = c, Link = l, Key = key });
                        keyOf[(c, l)] = key;
                        order.Add(key);
                    }
                    linkKeys[c][l] = key;
                }
            }
            _skinBones = extra.ToArray();
            _skinLinkKeys = linkKeys;
            var sorted = _skinBones;
            order.Sort((x, y) => sorted[x].Link.CompareTo(sorted[y].Link));
            _skinOrder = order.ToArray();
            Debug.Log(FormattableString.Invariant(
                $"ffx cloth skin: {_skinSamples.Length} samples on {_skinOrder.Length} links; leg skin radii {_legSkinR[0]:F2} {_legSkinR[1]:F2} {_legSkinR[2]:F2} {_legSkinR[3]:F2}"));
        }

        /// <summary>
        /// Lane B585: each chain joint's skin radius (<see cref="ChainState.SkinR"/>), once, from the bind pose: the cloth
        /// mostly (0.5+) skinned to the joint, in the joint's own frame, off the line to its child. A panel's skin spreads
        /// across the sheet (its width) and through it (its thickness, both faces); the radius is the furthest the skin sits
        /// through the sheet (the narrower spread across the line). The width is left out: a panel lying flat has its width
        /// along the floor, and counting it would float the train by half a panel.
        /// </summary>
        private void MeasureSkinRadii(SkinnedMeshRenderer smr, Vector3[] v, BoneWeight[] w)
        {
            var sb = smr.bones;
            var binds = smr.sharedMesh.bindposes;
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!Collides(st.Spec) || st.LinkCount == 0) continue;
                for (int j = 0; j < st.Transforms.Length; j++)
                {
                    var t = st.Transforms[j];
                    int bi = t != null ? Array.IndexOf(sb, t) : -1;
                    if (bi < 0) continue;
                    var bind = binds[bi];
                    // the line to the child in the joint's frame: the child's bind place, else the authored rest direction
                    // (the last joint: on from its parent)
                    Vector3 dir;
                    int ci = j + 1 < st.Transforms.Length && st.Transforms[j + 1] != null ? Array.IndexOf(sb, st.Transforms[j + 1]) : -1;
                    int pi = j > 0 && st.Transforms[j - 1] != null ? Array.IndexOf(sb, st.Transforms[j - 1]) : -1;
                    if (ci >= 0) dir = bind.MultiplyPoint3x4(binds[ci].inverse.GetColumn(3));
                    else if (j < st.LinkCount) dir = st.RestLocalDir[j];
                    else if (pi >= 0) dir = -bind.MultiplyPoint3x4(binds[pi].inverse.GetColumn(3));
                    else continue;
                    if (dir.sqrMagnitude < 1e-10f) continue;
                    dir.Normalize();
                    Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                    Vector3 q = Vector3.Cross(dir, u);
                    // the spread across the line: 2x2 covariance in (u, q); its narrower axis is through the sheet
                    double suu = 0, sqq = 0, suq = 0;
                    int n = 0;
                    for (int vi = 0; vi < v.Length && vi < w.Length; vi++)
                    {
                        if (WeightOn(w[vi], bi) < 0.5f) continue;
                        Vector3 o = bind.MultiplyPoint3x4(v[vi]);
                        float a = Vector3.Dot(o, u), b = Vector3.Dot(o, q);
                        suu += a * a; sqq += b * b; suq += a * b; n++;
                    }
                    if (n == 0) continue;
                    // eigenvector of the smaller eigenvalue of [[suu, suq], [suq, sqq]]
                    double tr = suu + sqq, det = suu * sqq - suq * suq;
                    double lmin = tr * 0.5 - Math.Sqrt(Math.Max(0.0, tr * tr * 0.25 - det));
                    Vector2 e = Math.Abs(suq) > 1e-12 ? new Vector2((float)suq, (float)(lmin - suu)) : (suu <= sqq ? Vector2.right : Vector2.up);
                    e = e.sqrMagnitude > 1e-20f ? e.normalized : Vector2.right;
                    Vector3 thin = u * e.x + q * e.y;
                    float r = 0f;
                    for (int vi = 0; vi < v.Length && vi < w.Length; vi++)
                    {
                        if (WeightOn(w[vi], bi) < 0.5f) continue;
                        r = Mathf.Max(r, Mathf.Abs(Vector3.Dot(bind.MultiplyPoint3x4(v[vi]), thin)));
                    }
                    // bone-local units at the joint; the cap keeps a stray vertex from lifting a link off its floor by more
                    // than half its length
                    float lastLen = st.RestLen[st.LinkCount - 1];
                    float cap = 0.5f * (j < st.LinkCount ? st.RestLen[j] : lastLen);
                    st.SkinR[j] = Mathf.Max(st.SkinR[j], Mathf.Min(r, cap));
                    if (j == st.LinkCount)
                    {
                        // the last joint: how far its cloth goes on past it, along the line (at most a link's length)
                        float along = 0f;
                        for (int vi = 0; vi < v.Length && vi < w.Length; vi++)
                            if (WeightOn(w[vi], bi) >= 0.5f) along = Mathf.Max(along, Vector3.Dot(bind.MultiplyPoint3x4(v[vi]), dir));
                        st.SkinReach = Mathf.Max(st.SkinReach, Mathf.Min(along, lastLen));
                    }
                }
            }
        }

        private static float WeightOn(BoneWeight w, int bone)
        {
            if (bone < 0) return 0f;
            float s = 0f;
            if (w.boneIndex0 == bone) s += w.weight0;
            if (w.boneIndex1 == bone) s += w.weight1;
            if (w.boneIndex2 == bone) s += w.weight2;
            if (w.boneIndex3 == bone) s += w.weight3;
            return s;
        }

        /// <summary>Lane B507: pushes sampled cloth skin out of the thighs and shins by turning the links that carry it.
        /// Runs after the chains are stepped; no allocation.</summary>
        private void CollideSkin()
        {
            LastSkinPushes = 0;
            LastSkinUnderFloor = 0;
            LastSkinFloorQueries = 0;
            var bones = _skinBones;
            var samples = _skinSamples;
            var stepped = _skinStepped;
            if (bones == null || samples == null || stepped == null) return;
            // Review B585: with the skin floor only reporting, its floor searches run only when the report is asked for
            bool floor = _hasFloor && FloorEveryPath && SkinFloor && (SkinFloorTurns || SkinUnderCount);
            for (int pass = 0; pass < SkinPasses; pass++)
            {
                // the tip floors cap only a turning skin floor (SkinCeiling); the report searches each sample's own
                bool tips = floor && SkinFloorTurns;
                for (int e = 0; e < bones.Length; e++)
                {
                    var sb = bones[e];
                    sb.Now = sb.T != null ? sb.T.localToWorldMatrix * sb.Bind : Matrix4x4.identity;
                    sb.PushLen = 0f;
                    if (tips) { sb.FloorY = LinkFloorY(sb, out sb.Floor); LastSkinFloorQueries++; }
                }
                // Leg segments in world space (the body was read at the start of the tick and the chains do not move it).
                bool any = false;
                for (int s = 0; s < samples.Length; s++)
                {
                    ref var sm = ref samples[s];
                    if (sm.B0 < 0) continue;
                    Vector3 p = Skin(bones, ref sm, sm.B0, sm.W0) + Skin(bones, ref sm, sm.B1, sm.W1)
                        + Skin(bones, ref sm, sm.B2, sm.W2) + Skin(bones, ref sm, sm.B3, sm.W3);
                    float scale = ((Vector3)bones[sm.B0].Now.GetColumn(0)).magnitude;
                    float need = 0f;
                    Vector3 normal = Vector3.zero;
                    LegNeed(p, _pLUpper, _pLLower, _legSkinR[0] * scale, sm.Inside, ref need, ref normal);
                    LegNeed(p, _pLLower, _pLFoot, _legSkinR[1] * scale, sm.Inside, ref need, ref normal);
                    LegNeed(p, _pRUpper, _pRLower, _legSkinR[2] * scale, sm.Inside, ref need, ref normal);
                    LegNeed(p, _pRLower, _pRFoot, _legSkinR[3] * scale, sm.Inside, ref need, ref normal);
                    // Lane B585: the cloth drawn between the joints rests on the floor too (the hem between two panels'
                    // ends sagged under the plating while every joint was on it)
                    if (floor)
                    {
                        if (SkinFloorTurns) { FloorNeed(p, scale, SkinCeiling(bones, ref sm, p, scale), ref need, ref normal); LastSkinFloorQueries++; }
                        else if (pass == 0) { CountUnderFloor(p, scale); LastSkinFloorQueries++; }
                    }
                    if (need <= 0f) continue;
                    // Each chain's highest link among the vertex's bones carries the others with it: turn that one.
                    float movable = 0f;
                    int top0 = -1, top1 = -1;
                    Top(bones, stepped, sm.B0, sm.W0, ref movable, ref top0, ref top1);
                    Top(bones, stepped, sm.B1, sm.W1, ref movable, ref top0, ref top1);
                    Top(bones, stepped, sm.B2, sm.W2, ref movable, ref top0, ref top1);
                    Top(bones, stepped, sm.B3, sm.W3, ref movable, ref top0, ref top1);
                    if (movable < 0.05f) continue;
                    Vector3 d = normal * Mathf.Min(need / movable, 2f * need + 1e-4f);
                    float dl = d.magnitude;
                    if (top0 >= 0) top0 = LeveredKey(bones, top0, p);
                    if (top1 >= 0) top1 = LeveredKey(bones, top1, p);
                    if (top0 >= 0 && dl > bones[top0].PushLen)
                    { bones[top0].Push = d; bones[top0].PushLen = dl; bones[top0].PushAt = p; any = true; }
                    if (top1 >= 0 && top1 != top0 && dl > bones[top1].PushLen)
                    { bones[top1].Push = d; bones[top1].PushLen = dl; bones[top1].PushAt = p; any = true; }
                }
                if (!any) return;
                // Lowest links first: a link's turn about its own origin, then its parent's turn carrying it, compose
                // exactly; the other way round the child's origin has moved under its push.
                for (int e = _skinOrder!.Length - 1; e >= 0; e--)
                {
                    var sb = bones[_skinOrder[e]];
                    if (sb.PushLen <= 0f) continue;
                    var st = _chains[sb.Chain];
                    var link = st.Transforms[sb.Link];
                    if (link == null) continue;
                    Vector3 o = link.position;
                    Vector3 from = sb.PushAt - o;
                    if (from.sqrMagnitude < 1e-8f) continue;
                    Quaternion q = Quaternion.FromToRotation(from, from + sb.Push);
                    float ang = Quaternion.Angle(Quaternion.identity, q);
                    if (ang > SkinMaxTurnDeg) q = Quaternion.Slerp(Quaternion.identity, q, SkinMaxTurnDeg / ang);
                    link.rotation = q * link.rotation;
                    // The chain's own state turns with it, so the next step starts from where the cloth was put.
                    for (int i = sb.Link; i < st.LinkCount; i++)
                    {
                        st.CurTip[i] = o + q * (st.CurTip[i] - o);
                        st.PrevTip[i] = o + q * (st.PrevTip[i] - o);
                    }
                    LastSkinPushes++;
                }
            }
        }

        /// <summary>Review B507: whether turning <paramref name="sb"/>'s link can move skin at <paramref name="p"/>
        /// without swinging the rest of the chain much further than the skin: the skin must lie at least
        /// <see cref="SkinMinLever"/> of the link's reach (its pivot to the chain's tip) from the pivot.</summary>
        private bool Levered(SkinBone sb, Vector3 p)
        {
            var st = _chains[sb.Chain];
            var link = st.Transforms[sb.Link];
            if (link == null || st.LinkCount == 0) return false;
            Vector3 o = link.position;
            float reach = (st.CurTip[st.LinkCount - 1] - o).magnitude;
            return (p - o).sqrMagnitude >= SkinMinLever * SkinMinLever * reach * reach;
        }

        /// <summary>
        /// Lane B577: the link that pushes skin at <paramref name="p"/> for <paramref name="key"/>'s chain: that link if it
        /// has leverage on the skin (<see cref="Levered"/>), else the nearest link above it in the chain that has; -1 if
        /// none has. The wedding dress (c121) hangs on 7-link panels and the shin walks into a seam one link below link
        /// 1's pivot: under a fifth of the chain's reach, so link 1 could not push it and nothing did (0.959 of a leg
        /// radius in, walking). Link 0 turns the panel from the waist and moves that skin with leverage.
        /// </summary>
        private int LeveredKey(SkinBone[] bones, int key, Vector3 p)
        {
            var sb = bones[key];
            var keys = _skinLinkKeys;
            if (!SkinLeverUp || keys == null || sb.Chain < 0 || sb.Chain >= keys.Length) return Levered(sb, p) ? key : -1;
            var chain = keys[sb.Chain];
            for (int l = Math.Min(sb.Link, chain.Length - 1); l >= 0; l--)
            {
                int k = chain[l];
                if (k >= 0 && Levered(bones[k], p)) return k;
            }
            return -1;
        }

        private static Vector3 Skin(SkinBone[] bones, ref SkinSample sm, int b, float w) =>
            b >= 0 && w > 0f ? w * bones[b].Now.MultiplyPoint3x4(sm.V) : Vector3.zero;

        /// <summary>The way out of a leg segment and how far, for the deepest segment the point is in past its authored
        /// depth.</summary>
        private static void LegNeed(Vector3 p, Vector3 a, Vector3 b, float r, float inside, ref float need, ref Vector3 normal)
        {
            if (r <= 0f) return;
            Vector3 c = ClosestOnSegment(p, a, b);
            Vector3 off = p - c;
            float dist = off.magnitude;
            float allowed = r * (1f - Mathf.Max(inside, 0f) + SkinMargin);
            if (dist >= allowed) return;
            float n = allowed - dist;
            if (n <= need) return;
            if (dist < 1e-5f) return;
            need = n;
            normal = off / dist;
        }

        /// <summary>Lane B585: the height of the floor under <paramref name="sb"/>'s link tip, found as the joint rule finds
        /// it (<see cref="OnFloor"/>: no higher than the joint the link hangs from); -inf if the bone is no chain link.</summary>
        private float LinkFloorY(SkinBone sb, out Plane plane)
        {
            plane = default;
            if (sb.Chain < 0 || sb.Link < 0) return float.NegativeInfinity;
            var st = _chains[sb.Chain];
            if (sb.Link + 1 >= st.Transforms.Length) return float.NegativeInfinity;
            var pivot = st.Transforms[sb.Link];
            var tip = st.Transforms[sb.Link + 1];
            if (pivot == null || tip == null) return float.NegativeInfinity;
            Vector3 t = tip.position;
            // null chain: the height alone is wanted (ties are within TieHeight), and the joint rule's tie hint stays its own
            Vector3 o = pivot.position;
            float ceiling = o.y;
            bool climbs = false;
            if (_slopedNear)
            {
                float ws = pivot.lossyScale.magnitude / Mathf.Sqrt(3f);
                OnSlope(st, sb.Link, t, o, (t - o).magnitude, ws);
                climbs = Climbs(st, sb.Link, t, o, ws, out ceiling);
            }
            plane = FloorUnder(null, 0, t, ceiling, climbs);
            Vector3 n = plane.normal;
            return n.y > 1e-4f ? -(plane.distance + n.x * t.x + n.z * t.z) / n.y : float.NegativeInfinity;
        }

        /// <summary>
        /// Lane B585: the highest floor a skin sample may rest on: the floor its carrying links' tips rest on (the joint
        /// rule's floor), plus <see cref="SkinStepTolerance"/>. One rule for the joints and the skin between them: where the floor under
        /// the skin is higher than under the joints that carry it (a plating rib, a step's edge), the skin is at a riser,
        /// not on a floor, and the floor pass leaves it alone. Live hiku19 (after the drawn floor): the skin pass took any
        /// floor within StepUp (1.5) over the sample, turned whole panels up onto the plating's raised strips, gravity
        /// dropped them back, and the train lying still took a new splayed shape every frame. Unbounded (the sample's
        /// StepUp) when no chain link carries the sample.
        /// </summary>
        private float SkinCeiling(SkinBone[] bones, ref SkinSample sm, Vector3 p, float scale)
        {
            float top = float.NegativeInfinity;
            bool any = false;
            TipFloor(bones, sm.B0, sm.W0, p, ref top, ref any);
            TipFloor(bones, sm.B1, sm.W1, p, ref top, ref any);
            TipFloor(bones, sm.B2, sm.W2, p, ref top, ref any);
            TipFloor(bones, sm.B3, sm.W3, p, ref top, ref any);
            if (!any) return p.y + Rooms3D.WalkFloor.StepUp;
            return top + SkinStepTolerance * scale;
        }

        // Lane B585 census (--cloth-floor-trace): for every joint the floor rule tested, how far the floor under its
        // footprint rises over the point under its tip, in units of the cloth's scale (the EditMode train's units),
        // bucketed, logged every 600 frames. 0 is a flat floor; a rib or a step's edge under the footprint shows as its
        // height.
        private static readonly float[] TraceEdges = { 0.02f, 0.05f, 0.1f, 0.2f, 0.4f, 0.8f };
        private static readonly int[] TraceCounts = new int[7];
        private static float _traceMax;
        private static int _traceSamples, _traceFrame = -1, _traceFrames;

        private static void TraceRise(float rise)
        {
            if (!float.IsFinite(rise)) return;
            rise = Mathf.Max(0f, rise);
            int b = 0;
            while (b < TraceEdges.Length && rise >= TraceEdges[b]) b++;
            TraceCounts[b]++;
            _traceSamples++;
            if (rise > _traceMax) _traceMax = rise;
            if (Time.frameCount != _traceFrame)
            {
                _traceFrame = Time.frameCount;
                if (++_traceFrames % 600 == 0)
                    Debug.Log(FormattableString.Invariant(
                        $"ffx cloth floor census: {_traceSamples} joint tests, rise max {_traceMax:F3}; <0.02 {TraceCounts[0]}, <0.05 {TraceCounts[1]}, <0.1 {TraceCounts[2]}, <0.2 {TraceCounts[3]}, <0.4 {TraceCounts[4]}, <0.8 {TraceCounts[5]}, >=0.8 {TraceCounts[6]}"));
            }
        }

        /// <summary>Lane B585: how far the floor under skin may rise over its joints' floor and still be the floor it
        /// rests on (a plate seam, a slope across the panel), in mesh units scaled like the clearance.</summary>
        internal const float SkinStepTolerance = 0.1f;

        private void TipFloor(SkinBone[] bones, int b, float w, Vector3 p, ref float top, ref bool any)
        {
            if (b < 0 || w <= 0f) return;
            var sb = bones[b];
            if (float.IsNaN(sb.FloorY))
            {
                // Lane B585 (round 3 cost, draw lift): the link's tip floor, found once for all its entries
                var key = sb.Key >= 0 ? bones[sb.Key] : sb;
                if (float.IsNaN(key.FloorY)) key.FloorY = LinkFloorY(key, out key.Floor);
                sb.FloorY = key.FloorY;
                sb.Floor = key.Floor;
            }
            // a link with no floor under its tip (none found) holds nothing: it does not cap the sample
            if (sb.Chain < 0 || sb.Link < 0 || float.IsNegativeInfinity(sb.FloorY)) return;
            any = true;
            if (sb.FloorY > top) top = sb.FloorY;
            // Lane B616: skin further up a slope than the tips that carry it is over the same floor, higher
            if (_slopedNear && _chains[sb.Chain].Sloped[sb.Link] && sb.Floor.normal.y < LevelNormal) top = Mathf.Max(top, HeightAt(sb.Floor, p));
        }

        private void CountUnderFloor(Vector3 p, float scale)
        {
            float dRoot = _floor.GetDistanceToPoint(p);
            if (dRoot >= 0f && dRoot >= _nearTopAboveRoot) return;
            _stand = _floor;
            _carry = false;
            Plane plane = FloorUnder(null, 0, p, p.y + Rooms3D.WalkFloor.StepUp);
            if (plane.GetDistanceToPoint(p) < -SkinUnderReport * scale) LastSkinUnderFloor++;
        }

        /// <summary>Lane B585: how far up a skin sample at <paramref name="p"/> must go to sit
        /// <see cref="FloorClearance"/> above the floor under it, if further than the legs' need. Only a floor no higher
        /// than <paramref name="ceiling"/> (<see cref="SkinCeiling"/>) is under it.</summary>
        private void FloorNeed(Vector3 p, float scale, float ceiling, ref float need, ref Vector3 normal)
        {
            float clear = FloorClearance * scale;
            float dRoot = _floor.GetDistanceToPoint(p);
            if (dRoot >= clear && dRoot >= _nearTopAboveRoot + clear) return;
            _stand = _floor;
            _carry = false;
            Plane plane = FloorUnder(null, 0, p, Mathf.Min(ceiling, p.y + Rooms3D.WalkFloor.StepUp));
            float n = clear - plane.GetDistanceToPoint(p);
            if (n <= need) return;
            need = n;
            normal = plane.normal;
        }

        private static void Top(SkinBone[] bones, bool[] stepped, int b, float w, ref float movable, ref int top0, ref int top1)
        {
            if (b < 0 || w <= 0f) return;
            var sb = bones[b];
            if (sb.Chain < 0 || !stepped[sb.Chain]) return;
            movable += w;
            ref int slot = ref top0;
            if (top0 >= 0 && bones[top0].Chain != sb.Chain)
            {
                if (top1 >= 0 && bones[top1].Chain != sb.Chain) return; // a third chain: two are enough
                slot = ref top1;
            }
            if (slot < 0 || sb.Link < bones[slot].Link) slot = sb.Key;
        }
        /// <summary>Lane B585 (lead, follow-up 1): the drawn cloth is lifted onto the floor after the joint rule, for the
        /// picture only (<c>--no-cloth-draw-lift</c> and the tests that show the fault turn it off).</summary>
        internal static bool DrawLift = !GameSettings.Flag("no-cloth-draw-lift");
        /// <summary>Lane B585: the most a joint is lifted for drawing, in units of the cloth's scale. Skin further under
        /// the floor than this is a joint the floor rule lost, not cloth between joints; the lift does not hide it.</summary>
        internal const float DrawLiftMax = 0.5f;
        /// <summary>Lane B585: the largest drawing lift of a joint in the last tick (world units).</summary>
        internal float LastDrawLift { get; private set; }
        /// <summary>Lane B585: the deepest skin sample under its floor before the drawing lift, in the last tick (world).</summary>
        internal float LastDrawUnder { get; private set; }

        /// <summary>
        /// Lane B585 (lead, follow-up 1: plates cut through the train between joints that rest on them). After the joint
        /// rule, every skin sample is skinned on the CPU and its floor found as the skin floor finds it (the floor under the
        /// sample no higher than its carrying links' tip floors plus <see cref="SkinStepTolerance"/>, <see cref="SkinCeiling"/>:
        /// a sample beside a plate it is not over is never put on it). A sample under that floor plus the clearance raises the
        /// chain joints it is skinned to, straight up, by what it lacks over its weight on them; each joint is drawn at the
        /// largest raise its samples ask. Only the transforms move, after the tick: the chain's own state (CurTip, PrevTip)
        /// is untouched, and the next tick puts the joints back before anything reads them (<see cref="UnliftForDraw"/>).
        /// No allocation.
        /// </summary>
        /// <remarks>Lane B616: by a slope a lift is taken at once and let go over <see cref="LiftLetGoSeconds"/> of game time
        /// (<paramref name="dt"/>): a sample over uneven triangles meets its ground one update and not the next, and the
        /// drawn joint went up and down 0.1 while the train lay still.</remarks>
        private void LiftForDraw(float dt, bool cut)
        {
            var bones = _skinBones;
            var samples = _skinSamples;
            if (bones == null || samples == null) return;
            for (int e = 0; e < bones.Length; e++)
            {
                var sb = bones[e];
                sb.Now = sb.T != null ? sb.T.localToWorldMatrix * sb.Bind : Matrix4x4.identity;
                // Lane B585 (round 3 cost): found when a sample first asks (TipFloor), once per link: this tick's
                // transforms, which do not move until every sample is read
                sb.FloorY = float.NaN;
                sb.Lift = 0f;
            }
            bool any = false;
            float under = 0f;
            for (int s = 0; s < samples.Length; s++)
            {
                ref var sm = ref samples[s];
                if (sm.B0 < 0) continue;
                Vector3 p = Skin(bones, ref sm, sm.B0, sm.W0) + Skin(bones, ref sm, sm.B1, sm.W1)
                    + Skin(bones, ref sm, sm.B2, sm.W2) + Skin(bones, ref sm, sm.B3, sm.W3);
                float scale = ((Vector3)bones[sm.B0].Now.GetColumn(0)).magnitude;
                float clear = FloorClearance * scale;
                float dRoot = _floor.GetDistanceToPoint(p);
                bool slope = _slopeLinks > 0 && (SlopedBone(bones, sm.B0) || SlopedBone(bones, sm.B1)
                    || SlopedBone(bones, sm.B2) || SlopedBone(bones, sm.B3));
                if (!slope && dRoot >= clear && dRoot >= _nearTopAboveRoot + clear) continue;
                float ceiling = Mathf.Min(SkinCeiling(bones, ref sm, p, scale), p.y + Rooms3D.WalkFloor.StepUp);
                // Lane B585 (round 3 cost): a floor found is never above the ceiling, and where none is found the root's
                // plane stands in; a sample at the clearance over both needs no lift and reports no depth: no search
                // Lane B616: on a slope the ground between two joints may rise over both their floors, as far as the lift goes
                // (twice it: a sheet between joints 4 to 6 units apart hangs up to 0.9 through ground that rises 0.8)
                float mostLift = (slope ? 2f : 1f) * DrawLiftMax * scale, over = slope ? mostLift : 0f;
                if (p.y >= ceiling + clear + over && (slope || p.y >= HeightAt(_floor, p) + clear)) continue;
                Plane plane;
                var carrier = bones[sm.B0];
                if (_slopedNear && carrier.Chain >= 0 && carrier.Link >= 0) TakeStand(_chains[carrier.Chain], carrier.Link);
                else { _stand = _floor; _carry = false; }
                if (!slope)
                {
                    plane = FloorUnder(null, 0, p, ceiling);
                    if (StandsOver(plane, p, ceiling)) continue;
                }
                // the ground under a sample that lies still is the ground it was
                else if (sm.GroundGather == _nearGather && !_movingNear
                    && (p - sm.GroundAt).sqrMagnitude < GroundStill * GroundStill * scale * scale) plane = sm.Ground;
                else
                {
                    plane = FloorUnder(null, 0, p, Mathf.Max(ceiling, p.y + over), true);
                    // a level floor higher than the joints' is a ledge, not the ground between them (SkinCeiling)
                    if (plane.normal.y >= LevelNormal && HeightAt(plane, p) > ceiling) plane = FloorUnder(null, 0, p, ceiling, true);
                    // no ground under it at all: remembered as none (its height is -inf)
                    if (StandsOver(plane, p, ceiling)) plane = default;
                    sm.GroundGather = _nearGather;
                    sm.GroundAt = p;
                    sm.Ground = plane;
                }
                float h = HeightAt(plane, p);
                if (!float.IsFinite(h)) continue;
                if (h - p.y > under) under = h - p.y;
                float need = Mathf.Min(h + clear - p.y, mostLift);
                if (need <= 0f) continue;
                float onChain = JointWeight(bones, sm.B0, sm.W0) + JointWeight(bones, sm.B1, sm.W1)
                    + JointWeight(bones, sm.B2, sm.W2) + JointWeight(bones, sm.B3, sm.W3);
                if (onChain < 0.05f) continue;
                float lift = Mathf.Min(need / onChain, mostLift);
                Raise(bones, sm.B0, sm.W0, lift);
                Raise(bones, sm.B1, sm.W1, lift);
                Raise(bones, sm.B2, sm.W2, lift);
                Raise(bones, sm.B3, sm.W3, lift);
                any = true;
            }
            LastDrawUnder = under;
            if (!any && !(_slopeLinks > 0 && _liftHeld)) { _liftHeld = false; return; }
            // each chain joint's wanted lift; -1: no skin on it, it goes with its parent
            for (int c = 0; c < _chains.Length; c++) System.Array.Fill(_chains[c].Lift, -1f);
            for (int e = 0; e < bones.Length; e++)
            {
                var sb = bones[e];
                if (sb.Joint < 0 || sb.Chain < 0) continue;
                var lifts = _chains[sb.Chain].Lift;
                if (sb.Lift > lifts[sb.Joint]) lifts[sb.Joint] = sb.Lift;
            }
            if (_slopeLinks > 0) HoldLifts(dt, cut);
            float most = 0f;
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                var lifts = st.Lift;
                bool chainAny = false;
                for (int j = 0; j < lifts.Length; j++) if (lifts[j] > 0f) { chainAny = true; break; }
                if (!chainAny) continue;
                var ts = st.Transforms;
                for (int j = 0; j < ts.Length; j++) if (ts[j] != null) st.LiftY0[j] = ts[j].position.y;
                for (int j = 0; j < ts.Length; j++)
                {
                    var t = ts[j];
                    st.LiftMoved[j] = false;
                    if (t == null) continue;
                    // how far its lifted ancestors have carried it already
                    Vector3 at = t.position;
                    float carried = at.y - st.LiftY0[j];
                    float want = lifts[j] < 0f ? carried : lifts[j];
                    float delta = want - carried;
                    if (Mathf.Abs(delta) < 1e-6f) continue;
                    st.LiftFrom[j] = t.localPosition;
                    t.position = new Vector3(at.x, at.y + delta, at.z);
                    st.LiftTo[j] = t.localPosition;
                    st.LiftMoved[j] = true;
                    st.Lifted = true;
                    if (want > most) most = want;
                }
            }
            LastDrawLift = most;
            if (most > 0f && !_inLiftedList) { _inLiftedList = true; LiftedDrivers.Add(this); }
        }

        /// <summary>Lane B585 (lead: frames with no tick, readers between lift and restore, a driver dropped mid-run):
        /// every driver whose joints are lifted for drawing. <see cref="UnliftAll"/> takes them all off at the start of
        /// the next world frame, before the game's pose, the ragdolls or the cloth read or write a joint, whether or not
        /// the driver is ticked again (Classic look, a pooled or culled actor, a driver replaced or dropped).</summary>
        private static readonly System.Collections.Generic.List<ClothChainDriver> LiftedDrivers = new(8);
        private bool _inLiftedList;

        /// <summary>Lane B585: puts back every drawing lift still on (<see cref="LiftForDraw"/>). Called first in each world
        /// frame (StateView3D.LateUpdateCore), so the lift lasts from the cloth tick to the end of that frame's drawing and
        /// nothing in the next frame sees it. No allocation.</summary>
        internal static void UnliftAll()
        {
            for (int i = 0; i < LiftedDrivers.Count; i++)
            {
                var d = LiftedDrivers[i];
                d._inLiftedList = false;
                d.UnliftForDraw();
            }
            LiftedDrivers.Clear();
        }

        /// <summary>Lane B585 (for tests): how many drivers have a drawing lift on.</summary>
        internal static int LiftedDriverCount => LiftedDrivers.Count;

        private static float JointWeight(SkinBone[] bones, int b, float w) =>
            b >= 0 && w > 0f && bones[b].Joint >= 0 ? w : 0f;

        private static void Raise(SkinBone[] bones, int b, float w, float lift)
        {
            if (b < 0 || w <= 0f) return;
            var sb = bones[b];
            if (sb.Joint >= 0 && lift > sb.Lift) sb.Lift = lift;
        }

        /// <summary>Lane B585: takes last frame's drawing lift off (<see cref="LiftForDraw"/>): each lifted joint goes back
        /// to where the tick left it, unless something has posed it since. Called first in every tick, by <see cref="UnliftAll"/>
        /// at the start of each world frame, by <see cref="Reset"/>, and by the owner before it replaces the driver.</summary>
        internal void UnliftForDraw()
        {
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!st.Lifted) continue;
                st.Lifted = false;
                var ts = st.Transforms;
                for (int j = 0; j < ts.Length; j++)
                {
                    if (!st.LiftMoved[j]) continue;
                    st.LiftMoved[j] = false;
                    var t = ts[j];
                    if (t != null && (t.localPosition - st.LiftTo[j]).sqrMagnitude < 1e-12f) t.localPosition = st.LiftFrom[j];
                }
            }
        }
    }
}
