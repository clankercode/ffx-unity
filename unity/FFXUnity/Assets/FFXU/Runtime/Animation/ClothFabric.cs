// FFXU (lane B594, wedding-train-fabric): draped panels that share skin are one sheet of fabric.
#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    internal sealed partial class ClothChainDriver
    {
        // Lane B594 (owner, build 285 hiku05: "yuna's wedding train is kinda like a jellyfish in elasticity and
        // movement"): every draped chain kept its own links' lengths exactly, but the panels swung on their own. The
        // skin between two panels is weighted to both, so the drawn sheet between them stretched to seven times its
        // width walking and closed again (the jelly), and stood twice as wide as authored. Joints of neighbouring draped
        // chains that share skin vertices are kept within FabricStretch of their authored distance after each step:
        // fabric folds and bunches, but it does not stretch.

        private struct Seam
        {
            public int A, Ja, B, Jb;
            /// <summary>The joints' authored distance in chain A's root-parent space.</summary>
            public float Gap;
            public Vector3 Across;
        }

        private Seam[]? _seams;
        private Transform? _fabricRoot;
        private Vector3 _standAt;
        private Quaternion _standRotation;
        private float _standTime;
        private int _supportVersion;
        private bool _canRest, _realFloor, _held, _drawnPending, _pivot;

        // The model root, unlike the hips, does not turn with a breath. A sheet has a bind direction
        // in this frame even when its panels have different animated parents. Use it for ground
        // contact only: the loose upper part must still follow the pose.
        private bool TrackStand(Transform? actorRoot, float dt, bool cut)
        {
            if (actorRoot == null || _ragdollStep || !FabricSeams || !_hasFloor || !FloorEveryPath || !RestFloor
                || (!SlopeFloor && (_drawnNear || _floor.normal.y < LevelNormal)))
            {
                _pivot = _held = _canRest = false;
                return false;
            }
            Vector3 at = actorRoot.position;
            Quaternion facing = actorRoot.rotation;
            bool moved = (at - _standAt).sqrMagnitude > 0.0001f;
            // On level ground the static friction of an extended sheet can trap its middle
            // panel between the legs during a pivot. Carry the resting frame through the yaw,
            // not a translation: walking and running turns must still trail freely.
            bool turned = facing != _standRotation;
            // A repeated draw of the same game instant is not the end of a turn.
            _pivot = !cut && _canRest && !moved && (turned ? _held || _pivot : _pivot && dt <= 1e-6f)
                && _supportVersion == _nearVersion && _floor.normal.y >= LevelNormal && _stairCount == 0;
            if (_pivot && turned)
            {
                Quaternion turn = facing * Quaternion.Inverse(_standRotation);
                foreach (var st in _chains)
                {
                    if (!st.OnSeam || !st.Initialized) continue;
                    for (int i = 0; i < st.LinkCount; i++)
                    {
                        st.CurTip[i] = at + turn * (st.CurTip[i] - at);
                        st.PrevOrigin[i] = at + turn * (st.PrevOrigin[i] - at);
                        st.Vel[i] = turn * st.Vel[i];
                    }
                }
            }
            // The base, drawn mesh or a moving platform may change without a step. Never
            // keep a contact from an earlier floor, and do not re-pose a moving train on a gather.
            if (cut || !_canRest || _supportVersion != _nearVersion
                || moved || turned || (_held && PanelRootMoved()))
            {
                _supportVersion = _nearVersion;
                _standAt = at;
                _standRotation = facing;
                _standTime = 0f;
                _held = false;
            }
            else _standTime += dt;
            _canRest = true;
            return cut && !OnFlight(actorRoot);
        }

        // A pose can move the waist over stationary feet. Measure from capture, not the last
        // frame: even a slow kneel must let go, but a breath can rock the attachment a little.
        private bool PanelRootMoved()
        {
            foreach (var st in _chains)
            {
                if (!st.OnSeam) continue;
                var root = st.Transforms[0];
                if (root == null) return true;
                float tolerance = 0.25f * MeanScale(root);
                if ((root.position - st.HeldRoot).sqrMagnitude > tolerance * tolerance) return true;
            }
            return false;
        }

        // A flight can be inside the broad phase and still be well away from the sheet.
        // Leave the tread solver alone only where the fan would actually meet a flight.
        private bool OnFlight(Transform root)
        {
            if (_stairCount == 0) return false;
            foreach (var st in _chains)
            {
                if (!st.OnSeam || st.Transforms[0] == null) continue;
                Vector3 at = st.Transforms[0].position;
                Vector3 along = _fabricRoot!.TransformDirection(st.FloorLean);
                along.y = 0f;
                along = along.normalized * MeanScale(st.Transforms[0]);
                if (TryStairs(at, at.y, out _)) return true;
                for (int i = 0; i < st.LinkCount; i++)
                {
                    at += along * st.RestLen[i];
                    if (TryStairs(at, at.y + MaxClimb * (at - root.position).magnitude, out _)) return true;
                }
            }
            return false;
        }

        // Follow the authored fan where the sheet turns onto the ground. Projecting a nearly
        // vertical link onto a tilted triangle instead amplifies tiny changes of normal into
        // arbitrary sideways directions. Seams limit stretch, not crossing or compression.
        private void LayPanel(ChainState st, int i, Vector3 o, float len, float scale, ref Vector3 x)
        {
            Vector3 along = _fabricRoot!.TransformDirection(st.FloorLean);
            along.y = 0f;
            if (along.sqrMagnitude < FabricLeanMin * FabricLeanMin) return;
            along.Normalize();
            Vector3 probe = o + along * len;
            OnSlope(st, i, probe, o, len, scale);
            Plane ground = st.Sloped[i] && st.JointFloor[i].normal.y > 0f ? st.JointFloor[i] : _stand;
            float h = ground.GetDistanceToPoint(o) - (FloorClearance + LinkSkinR(st, i)) * scale;
            if (h >= len) return;
            Vector3 normal = ground.normal;
            along.y = -(along.x * normal.x + along.z * normal.z) / normal.y;
            h = Mathf.Max(h, -len);
            x = o + along.normalized * Mathf.Sqrt(len * len - h * h) - normal * h;
            OnFloor(st, i, ref x, o, len, scale, count: false);
        }

        // Static friction is a position constraint, not damping. Remember the resting contacts
        // across breaths instead of accepting a fraction of every tick's slip. A step or turn
        // releases the anchors immediately; after walking allow the sheet time to settle.
        private void CaptureSheet(bool seed)
        {
            if (!seed && (_held || _standTime < GripAfterSeconds)) return;
            bool grounded = true;
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!st.OnSeam) continue;
                if (!_seamStepped![c] || st.Transforms[0] == null) return;
                st.HeldRoot = st.Transforms[0].position;
                st.FirstRest = st.LinkCount;
                Vector3 along = _fabricRoot!.TransformDirection(st.FloorLean);
                along.y = 0f;
                along.Normalize();
                float reach = 0f;
                for (int i = 0; i < st.LinkCount; i++)
                {
                    var bone = st.Transforms[i];
                    var tip = st.Transforms[i + 1];
                    if (bone == null || tip == null) { grounded = false; continue; }
                    Vector3 o = bone.position, t = tip.position;
                    float ws = MeanScale(bone), len = st.RestLen[i] * ws;
                    reach += len;
                    if (seed)
                    {
                        st.PrevOrigin[i] = o;
                        st.Vel[i] = Vector3.zero;
                    }
                    // Never arrest a panel on its way around the body, even if the actor stopped.
                    if (!seed && i + 1 == st.LinkCount && (Vector3.Dot(t - st.Transforms[0].position, along) < 0.5f * reach
                        || (t - st.PrevTip[i]).magnitude > 2f * ws * _stepDt)) return;
                    if ((t - o).y < -0.8f * len || !Supported(st, i, t, o, len, ws))
                        st.FirstRest = st.LinkCount;
                    else if (st.FirstRest == st.LinkCount) st.FirstRest = i;
                    st.Anchors[i] = t;
                }
                if (st.FirstRest + 1 >= st.LinkCount) grounded = false;
            }
            if (!grounded) return;
            // The stretch solve cannot tell a compressed seam from an inverted one. Check
            // corresponding rows (not diagonal stitches) before saving their order.
            foreach (var seam in _seams!)
            {
                if (seam.Ja != seam.Jb || !_seamStepped![seam.A] || !_seamStepped[seam.B]) continue;
                var a = _chains[seam.A];
                var b = _chains[seam.B];
                int i = seam.Ja - 1;
                if (i < a.FirstRest || i < b.FirstRest) continue;
                Vector3 across = _fabricRoot!.TransformDirection(seam.Across);
                across.y = 0f;
                if (Vector3.Dot(across, b.Anchors[i] - a.Anchors[i]) < 0f) return;
            }
            _held = true;
        }

        private bool Supported(ChainState st, int i, Vector3 t, Vector3 o, float len, float ws)
        {
            OnSlope(st, i, t, o, len, ws);
            if (_stairCount > 0 && st.Stairs[i].normal.y > 0f) return false;
            bool climbs = Climbs(st, i, t, o, ws, out float ceiling);
            Plane floor = FloorUnder(st, i, t, ceiling, climbs);
            float gap = floor.GetDistanceToPoint(t) - (FloorClearance + LinkSkinR(st, i)) * ws;
            return gap <= 0.18f * ws;
        }

        internal bool SheetHeld => _held;

        // Check the whole sheet before turning even the first panel. A contact much nearer
        // or further than one link would fold the link back or drag its neighbours along.
        private bool AnchorsInReach()
        {
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!st.OnSeam) continue;
                if (!_seamStepped![c]) return false;
                for (int i = st.FirstRest; i < st.LinkCount; i++)
                {
                    var bone = st.Transforms[i];
                    if (bone == null) return false;
                    float len = _seamLen![c]![i];
                    float distance = (st.Anchors[i] - bone.position).magnitude;
                    if (Mathf.Abs(distance - len) > 0.25f * len) return false;
                }
            }
            return true;
        }

        private void HoldSheet()
        {
            if (!AnchorsInReach())
            {
                _held = false;
                _standTime = 0f;
                return;
            }
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!st.OnSeam || !_seamStepped![c]) continue;
                for (int i = st.FirstRest; i < st.LinkCount; i++)
                {
                    var bone = st.Transforms[i];
                    var tip = st.Transforms[i + 1];
                    if (bone == null || tip == null) continue;
                    Vector3 o = bone.position, t = tip.position;
                    float ws = MeanScale(bone), len = st.RestLen[i] * ws;
                    Vector3 d = st.Anchors[i] - o;
                    if (len < 1e-5f || d.sqrMagnitude < 1e-8f) continue;
                    Vector3 x = o + d.normalized * len;
                    if (_movingNear && !Supported(st, i, x, o, len, ws)) { _held = false; return; }
                    OnFloor(st, i, ref x, o, len, ws, count: false);
                    Quaternion keep = tip.rotation;
                    bone.rotation = Quaternion.FromToRotation(t - o, x - o) * bone.rotation;
                    if (i + 1 < st.LinkCount) tip.rotation = keep;
                    st.CurTip[i] = tip.position;
                    st.PrevOrigin[i] = o;
                    st.Vel[i] = Vector3.zero;
                }
            }
        }

        /// <summary>Per chain: stepped by the physics this tick (only those take part in the seams).</summary>
        private bool[]? _seamStepped;
        /// <summary>Per chain (null for a chain on no seam): its tips before the seams moved them.</summary>
        private Vector3[]?[]? _seamBefore;
        /// <summary>Per chain: each link's length in world units this tick.</summary>
        private float[]?[]? _seamLen;

        /// <summary>Lane B594: the seam pass (off for tests and the before picture: <c>--no-cloth-seams</c>). Not on a
        /// ragdoll.</summary>
        internal static bool FabricSeams = !GameSettings.Flag("no-cloth-seams");

        /// <summary>Lane B594: how far a seam may open past its authored distance (1.1: a tenth; woven cloth gives a
        /// few percent, the rest is the skin's own give between joints).</summary>
        internal const float FabricStretch = 1.1f;

        /// <summary>Lane B594: seam solver passes a tick (each pass moves every seam, then keeps each chain's links at
        /// their length).</summary>
        internal const int FabricSeamPasses = 4;

        /// <summary>Lane B594: a panel of a sheet leans the way it was authored (off: away from the torso axis, as
        /// before; no test switches it yet, a follow-up). Not on a ragdoll.</summary>
        internal static bool FabricAuthoredLean = true;

        /// <summary>Lane B594: a vertex joins two joints in a seam when each carries at least this much of it.</summary>
        internal const float FabricSeamWeight = 0.15f;

        /// <summary>Review B594: the fewest such vertices that make a seam (one stray vertex weighted to two chains, as on
        /// c008's Cloth.0 and Cloth.1, is not a sheet between them).</summary>
        internal const int FabricSeamMinVertices = 3;

        /// <summary>Review B594: the fastest a seam's move is kept as velocity (world units a second at scale 1, as fast as
        /// a ragdoll's link may go).</summary>
        internal const float FabricMaxKick = RagdollMaxLinkSpeed;

        /// <summary>Lane B594: at most this many seam joint pairs a driver.</summary>
        internal const int MaxFabricSeams = 512;

        /// <summary>For tests: the most any seam solve moved a joint this tick (world units).</summary>
        internal float LastSeamMove { get; private set; }

        /// <summary>For tests and the log: seam joint pairs found.</summary>
        internal int FabricSeamCount => _seams?.Length ?? 0;

        /// <summary>Lane B594: the seams solve this tick: found, switched on, and not a ragdoll (a ragdoll's cloth keeps its
        /// own rules, review B594).</summary>
        private bool SeamsThisTick(float stepDt) => _seams != null && FabricSeams && !_ragdollStep && stepDt > 1e-6f;

        /// <summary>Lane B594: the joint pairs of different draped chains that share skin vertices (read once, from the
        /// meshes' bone weights).</summary>
        private void SetFabricSeams(StateView3D.BoneDriver driver)
        {
            if (!_hasDrape) return;
            var jointOf = new Dictionary<Transform, (int Chain, int Joint)>();
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (!st.Spec.DrapeWithGravity || st.LinkCount == 0) continue;
                // the root joint is the body's: a seam moves only the joints below it, so it is left out
                for (int j = 1; j < st.Transforms.Length; j++)
                    if (st.Transforms[j] != null && !jointOf.ContainsKey(st.Transforms[j])) jointOf[st.Transforms[j]] = (c, j);
            }
            if (jointOf.Count == 0) return;
            var pairs = new Dictionary<(int, int, int, int), int>();
            var on = new (int Chain, int Joint)[4];
            foreach (var smr in driver.InstanceRoot.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                var w = mesh.boneWeights;
                var sb = smr.bones;
                if (w.Length == 0 || sb == null) continue;
                var seen = new (int Chain, int Joint)[sb.Length];
                for (int i = 0; i < sb.Length; i++)
                    seen[i] = sb[i] != null && jointOf.TryGetValue(sb[i], out var cj) ? cj : (-1, -1);
                for (int vi = 0; vi < w.Length; vi++)
                {
                    var bw = w[vi];
                    int n = 0;
                    Add(bw.boneIndex0, bw.weight0); Add(bw.boneIndex1, bw.weight1);
                    Add(bw.boneIndex2, bw.weight2); Add(bw.boneIndex3, bw.weight3);
                    for (int x = 0; x < n; x++)
                        for (int y = x + 1; y < n; y++)
                        {
                            if (on[x].Chain == on[y].Chain) continue;
                            var (a, b) = on[x].Chain < on[y].Chain ? (on[x], on[y]) : (on[y], on[x]);
                            var key = (a.Chain, a.Joint, b.Chain, b.Joint);
                            pairs[key] = pairs.TryGetValue(key, out int had) ? had + 1 : 1;
                        }
                    void Add(int bi, float wt)
                    {
                        if (wt < FabricSeamWeight || bi < 0 || bi >= seen.Length || seen[bi].Chain < 0) return;
                        on[n] = seen[bi];
                        n++;
                    }
                }
            }
            if (pairs.Count == 0) return;
            // Review B594: the authored distance from the bind pose (both joints up the rest matrices), not the live pose:
            // a ragdoll's driver is built mid-fall
            var descs = driver.Descs;
            var rest = new Matrix4x4[descs.Length];
            for (int i = 0; i < descs.Length; i++)
            {
                Matrix4x4 local = descs[i].RestMatrix;
                int pi = descs[i].Parent;
                rest[i] = pi >= 0 && pi < i ? rest[pi] * local : local;
            }
            var seams = new List<Seam>(pairs.Count);
            foreach (var kv in pairs)
            {
                if (kv.Value < FabricSeamMinVertices) continue;
                var (a, ja, b, jb) = kv.Key;
                var sa = _chains[a];
                if (!BindJoint(rest, sa, ja, out Vector3 pa) || !BindJoint(rest, _chains[b], jb, out Vector3 pb)) continue;
                Vector3 across = pb - pa;
                // in chain A's root-parent space, as the solve measures it (times that bone's scale)
                int parentA = sa.Spec.Bones.Length > 0 && sa.Spec.Bones[0] >= 0 && sa.Spec.Bones[0] < descs.Length
                    ? descs[sa.Spec.Bones[0]].Parent : -1;
                if (parentA >= 0 && parentA < rest.Length)
                {
                    Matrix4x4 inv = rest[parentA].inverse;
                    pa = inv.MultiplyPoint3x4(pa);
                    pb = inv.MultiplyPoint3x4(pb);
                }
                float gap = (pb - pa).magnitude;
                if (!(gap > 1e-4f) || !float.IsFinite(gap)) continue;
                seams.Add(new Seam { A = a, Ja = ja, B = b, Jb = jb, Gap = gap, Across = across });
            }
            if (seams.Count == 0) return;
            // a fixed order: the same seams solve the same way every run, and the cap keeps the same ones
            seams.Sort((x, y) => x.A != y.A ? x.A.CompareTo(y.A) : x.Ja != y.Ja ? x.Ja.CompareTo(y.Ja)
                : x.B != y.B ? x.B.CompareTo(y.B) : x.Jb.CompareTo(y.Jb));
            if (seams.Count > MaxFabricSeams) seams.RemoveRange(MaxFabricSeams, seams.Count - MaxFabricSeams);
            _fabricRoot = driver.InstanceRoot;
            _seams = seams.ToArray();
            _seamStepped = new bool[_chains.Length];
            _seamBefore = new Vector3[]?[_chains.Length];
            _seamLen = new float[]?[_chains.Length];
            foreach (var s in _seams)
            {
                _chains[s.A].OnSeam = _chains[s.B].OnSeam = true;
                SetAuthoredLean(_chains[s.A]);
                SetAuthoredLean(_chains[s.B]);
                _seamBefore[s.A] ??= new Vector3[_chains[s.A].LinkCount];
                _seamBefore[s.B] ??= new Vector3[_chains[s.B].LinkCount];
                _seamLen[s.A] ??= new float[_chains[s.A].LinkCount];
                _seamLen[s.B] ??= new float[_chains[s.B].LinkCount];
            }
            int onSeam = 0;
            foreach (var st in _chains)
            {
                if (!st.OnSeam) continue;
                onSeam++;
                if (BindJoint(rest, st, 0, out var root) && BindJoint(rest, st, st.LinkCount, out var hem))
                    st.FloorLean = (hem - root).normalized;
            }
            Debug.Log($"ffx cloth seams: {_seams.Length} joint pairs over {onSeam} chains");
        }

        /// <summary>Review B594: chain <paramref name="st"/>'s joint <paramref name="j"/> in the bind pose (the model's
        /// space, from <paramref name="rest"/>'s rest matrices).</summary>
        private static bool BindJoint(Matrix4x4[] rest, ChainState st, int j, out Vector3 at)
        {
            at = Vector3.zero;
            var bones = st.Spec.Bones;
            if (bones.Length == 0) return false;
            if (j < bones.Length)
            {
                int b = bones[j];
                if (b < 0 || b >= rest.Length) return false;
                at = rest[b].GetColumn(3);
                return true;
            }
            int last = bones[bones.Length - 1];
            if (last < 0 || last >= rest.Length) return false;
            at = rest[last].MultiplyPoint3x4(st.Spec.EndOffset);
            return true;
        }

        /// <summary>Lane B594: a panel's authored lean, its root-to-hem line in its root's parent space (zero when it
        /// hangs nearly straight down: that panel leans away from the torso as before).</summary>
        private static void SetAuthoredLean(ChainState st)
        {
            var r = st.RestInRoot;
            if (r.Length < 2) return;
            Vector3 d = r[r.Length - 1] - r[0];
            st.AuthoredLean = d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.zero;
        }

        /// <summary>Lane B594: the horizontal way a panel of a sheet leans this tick: its authored lean, carried by its
        /// root's parent, across the body's up. Leaning each panel away from the torso spread a sheet wider than its
        /// seams let it, so the seams pulled the panels back every update and a panel at the edge crept across whatever
        /// was under it (beside a step's lip a joint went up and down 1.3 units every update, lying still). The
        /// authored shape is the one the seams were measured on, so its lean never asks for more width.</summary>
        private bool AuthoredOutward(ChainState st, out Vector3 outward)
        {
            outward = Vector3.zero;
            if (st.AuthoredLean == Vector3.zero || st.Transforms[0] == null) return false;
            Transform? parent = st.Transforms[0].parent;
            Vector3 d = parent != null ? parent.TransformDirection(st.AuthoredLean) : st.AuthoredLean;
            d -= _bodyUp * Vector3.Dot(d, _bodyUp);
            // a panel hanging (nearly) straight down has no lean of its own
            if (d.sqrMagnitude < FabricLeanMin * FabricLeanMin) return false;
            outward = d.normalized;
            return true;
        }

        /// <summary>Lane B594: the least horizontal share of a panel's authored line that gives it a lean of its own.</summary>
        internal const float FabricLeanMin = 0.1f;

        /// <summary>Lane B594: keeps every seam within <see cref="FabricStretch"/> of its authored distance, each chain's
        /// links at their lengths, and turns the links to where the seams put them. With <paramref name="keepVelocity"/>
        /// (the pass after the physics, not on a cut) the moves become velocity, at most <see cref="FabricMaxKick"/>, so
        /// the next step goes on from the sheet; the passes after the skin and floor rests move positions only, as those
        /// rests do (review B594: else a seam pulling a pushed panel back toward a leg sped it there). Zero allocations.
        /// </summary>
        private void SolveFabricSeams(float dt, bool keepVelocity)
        {
            var seams = _seams!;
            var stepped = _seamStepped!;
            var before = _seamBefore!;
            var lens = _seamLen!;
            for (int c = 0; c < _chains.Length; c++)
            {
                var tips = before[c];
                if (tips == null || !stepped[c]) continue;
                var st = _chains[c];
                var lenC = lens[c]!;
                for (int i = 0; i < st.LinkCount; i++)
                {
                    tips[i] = st.CurTip[i];
                    var bone = st.Transforms[i];
                    float ws = bone != null ? bone.lossyScale.magnitude / Mathf.Sqrt(3f) : 1f;
                    if (ws < 1e-5f || !float.IsFinite(ws)) ws = 1f;
                    lenC[i] = st.RestLen[i] * ws;
                }
            }
            bool moved = false;
            for (int pass = 0; pass < FabricSeamPasses; pass++)
            {
                bool any = false;
                for (int k = 0; k < seams.Length; k++)
                {
                    var s = seams[k];
                    if (!stepped[s.A] || !stepped[s.B]) continue;
                    var a = _chains[s.A];
                    var b = _chains[s.B];
                    Transform? ra = a.Transforms[0] != null ? a.Transforms[0].parent : null;
                    float scale = ra != null ? ra.lossyScale.magnitude / Mathf.Sqrt(3f) : 1f;
                    if (scale < 1e-5f || !float.IsFinite(scale)) scale = 1f;
                    Vector3 pa = a.CurTip[s.Ja - 1], pb = b.CurTip[s.Jb - 1];
                    Vector3 d = pb - pa;
                    float dist = d.magnitude;
                    float most = s.Gap * scale * FabricStretch;
                    if (dist <= most || dist < 1e-6f) continue;
                    Vector3 half = d * (0.5f * (dist - most) / dist);
                    a.CurTip[s.Ja - 1] = pa + half;
                    b.CurTip[s.Jb - 1] = pb - half;
                    any = true;
                }
                if (!any) break;
                moved = true;
                // each chain's links back to their lengths, from the root down: the joints below a moved one follow it
                for (int c = 0; c < _chains.Length; c++)
                {
                    if (before[c] == null || !stepped[c]) continue;
                    var st = _chains[c];
                    var lenC = lens[c]!;
                    Vector3 o = st.Transforms[0]!.position;
                    for (int i = 0; i < st.LinkCount; i++)
                    {
                        Vector3 dir = st.CurTip[i] - o;
                        float m = dir.magnitude;
                        if (m < 1e-6f) { o = st.CurTip[i]; continue; }
                        Vector3 x = o + dir * (lenC[i] / m);
                        // a seam never pulls a joint under the floor
                        if (_hasFloor && FloorEveryPath)
                        {
                            var bone = st.Transforms[i];
                            float ws = bone != null ? bone.lossyScale.magnitude / Mathf.Sqrt(3f) : 1f;
                            if (ws < 1e-5f || !float.IsFinite(ws)) ws = 1f;
                            OnFloor(st, i, ref x, o, lenC[i], ws, count: false);
                        }
                        st.CurTip[i] = x;
                        o = x;
                    }
                }
            }
            if (!moved) return;
            for (int c = 0; c < _chains.Length; c++)
            {
                var tips = before[c];
                if (tips == null || !stepped[c]) continue;
                var st = _chains[c];
                for (int i = 0; i < st.LinkCount; i++)
                {
                    var bone = st.Transforms[i];
                    var tip = st.Transforms[i + 1];
                    if (bone == null || tip == null) continue;
                    if (!IsFinite(st.CurTip[i])) st.CurTip[i] = tips[i];
                    // a link whose own tip stayed may still have been carried by a turn above it: every link is set
                    Vector3 o = bone.position;
                    Vector3 from = tip.position - o, to = st.CurTip[i] - o;
                    if ((tip.position - st.CurTip[i]).sqrMagnitude > 1e-12f && from.sqrMagnitude > 1e-10f
                        && to.sqrMagnitude > 1e-10f)
                        bone.rotation = Quaternion.FromToRotation(from, to) * bone.rotation;
                    Vector3 move = st.CurTip[i] - tips[i];
                    LastSeamMove = Mathf.Max(LastSeamMove, move.magnitude);
                    if (!keepVelocity) continue;
                    float ws = bone.lossyScale.magnitude / Mathf.Sqrt(3f);
                    if (ws < 1e-5f || !float.IsFinite(ws)) ws = 1f;
                    st.Vel[i] += Vector3.ClampMagnitude(move / dt, FabricMaxKick * ws);
                }
            }
        }
    }
}
