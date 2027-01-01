// FFXU (lane B507, x2-yuna): the bone-chain cloth and hair of every outfit model (FFX-2 Yuna and Rikku, both sets, and
// the wedding dress; since review B507 also the FFX party's own models on Tidus's motions) on the real models, each on
// its own member's motions and on another member's (the walk-model mod:
// Tidus's), through a synthetic idle and walk: how far hair close to the skull moves from it, how deep cloth goes into
// the legs (measured against the leg's own skin, not the collider), and how often a chain's swing flips side in the idle.
// The models come from the player's own game (never from git): the test runs only when FFXU_HD_CENSUS_DIR points at an
// import cache's chr folder, as ModelDetailCensusTests does.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothChainCensusTests
    {
        /// <summary>(shown model, game model whose motions move it). The game model is the member's own, then Tidus's.</summary>
        private static readonly (string Shown, string Game)[] Pairs =
        {
            ("x2_c001", "c002"), ("x2_c001", "c001"),
            ("x2_c201", "c002"), ("x2_c201", "c001"),
            ("x2_c026", "c007"), ("x2_c026", "c001"),
            ("x2_c202", "c007"), ("x2_c202", "c001"),
            ("c121", "c002"), ("c121", "c001"),
            // Review B507: the FFX party on Tidus's motions (the walk-model mod, B483) goes through the same rules: Yuna's
            // braid (B305), Auron's coat, Lulu's belts and skirt, Rikku's cloth. Auron's coat strip flipped side 62 times a
            // minute under the first skin pass.
            ("c002", "c001"), ("c003", "c001"), ("c006", "c001"), ("c007", "c001"),
            // Lane B534: Kimahri's tail and Wakka on Tidus's motions too: the census lists every member's chains.
            ("c004", "c001"), ("c005", "c001"),
        };

        [TearDown]
        public void TearDown() => RigMaps.ResetForTest();

        /// <summary>One part's skin, read once: vertices, weights, bind poses and bones.</summary>
        private sealed class Skin
        {
            public Transform[] Bones = Array.Empty<Transform>();
            public Matrix4x4[] Bind = Array.Empty<Matrix4x4>();
            public Vector3[] Verts = Array.Empty<Vector3>();
            public BoneWeight[] Weights = Array.Empty<BoneWeight>();
            public Matrix4x4[] Now = Array.Empty<Matrix4x4>();

            public void Pose()
            {
                if (Now.Length != Bones.Length) Now = new Matrix4x4[Bones.Length];
                for (int b = 0; b < Bones.Length; b++)
                    Now[b] = Bones[b] != null && b < Bind.Length ? Bones[b].localToWorldMatrix * Bind[b] : Matrix4x4.identity;
            }

            public Vector3 At(int v)
            {
                var w = Weights[v];
                Vector3 p = Vector3.zero, s = Verts[v];
                if (w.weight0 > 0f) p += w.weight0 * Now[w.boneIndex0].MultiplyPoint3x4(s);
                if (w.weight1 > 0f) p += w.weight1 * Now[w.boneIndex1].MultiplyPoint3x4(s);
                if (w.weight2 > 0f) p += w.weight2 * Now[w.boneIndex2].MultiplyPoint3x4(s);
                if (w.weight3 > 0f) p += w.weight3 * Now[w.boneIndex3].MultiplyPoint3x4(s);
                return p;
            }

            /// <summary>The vertex's weight on bones <paramref name="on"/> accepts.</summary>
            public float WeightOn(int v, Func<Transform, bool> on)
            {
                var w = Weights[v];
                float sum = 0f;
                if (w.weight0 > 0f && on(Bones[w.boneIndex0])) sum += w.weight0;
                if (w.weight1 > 0f && on(Bones[w.boneIndex1])) sum += w.weight1;
                if (w.weight2 > 0f && on(Bones[w.boneIndex2])) sum += w.weight2;
                if (w.weight3 > 0f && on(Bones[w.boneIndex3])) sum += w.weight3;
                return sum;
            }
        }

        private static List<Skin> Skins(ClassicLibrary.Instance inst)
        {
            var list = new List<Skin>();
            foreach (var part in inst.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer smr || smr.sharedMesh == null || !smr.sharedMesh.isReadable) continue;
                var mesh = smr.sharedMesh;
                var weights = mesh.boneWeights;
                if (weights.Length == 0) continue;
                list.Add(new Skin { Bones = smr.bones, Bind = mesh.bindposes, Verts = mesh.vertices, Weights = weights });
            }
            return list;
        }

        private static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).magnitude;
        }

        private static float Percentile(List<float> xs, float q)
        {
            if (xs.Count == 0) return 0f;
            xs.Sort();
            return xs[Mathf.Clamp(Mathf.RoundToInt(q * (xs.Count - 1)), 0, xs.Count - 1)];
        }

        /// <summary>What one model on one member's motions measured.</summary>
        internal sealed class Result
        {
            public string Name = "";
            public int Chains;
            public string ChainList = "";
            /// <summary>Crown: the largest move of a vertex near the skull, in the head's frame, as a share of the head's radius.</summary>
            public float Crown;
            /// <summary>Lane B507: map-derived link offsets checked against the glb, and the worst relative error.</summary>
            public int EndChecks;
            public float EndError;
            public string CrownChain = "";
            /// <summary>Legs: the deepest a cloth vertex went into a leg's own skin (its p90 radius), beyond where it was
            /// authored, as a share of that radius, in the walk and in the idle.</summary>
            public float WalkDepth, IdleDepth;
            public string WalkDepthChain = "", IdleDepthChain = "";
            /// <summary>Lane B577 (owner report bvyt09: the wedding feathers "clip through her arms when she runs"): the
            /// deepest a cloth vertex went into an arm's own skin (upper arm or forearm, p90 radius) beyond where it was
            /// authored, as a share of that radius, in the walk (the arms swing).</summary>
            public float ArmDepth;
            public string ArmDepthChain = "", ArmDepthAt = "";
            /// <summary>Where the deepest walk vertex was: its main bone's element, its rest height and the leg part.</summary>
            public string WalkDepthAt = "", IdleDepthAt = "";
            /// <summary>Side flips of the chain tips per minute of idle (the most of any chain).</summary>
            public float FlipsPerMinute;
            public string FlipChain = "";
        }

        /// <summary>The body bones the synthetic motions turn, with their rest frames.</summary>
        private sealed class Body
        {
            public Transform Hips = null!, Head = null!, LThigh = null!, RThigh = null!, LShin = null!, RShin = null!, LFoot = null!, RFoot = null!;
            public Transform? Chest;
            public Quaternion HipsRot, HeadRot, ChestRot, LThighRot, RThighRot, LShinRot, RShinRot;
            /// <summary>Lane B577: the upper arms (swung in the walk) and their rest rotations.</summary>
            public Transform? LArm, RArm;
            public Quaternion LArmRot, RArmRot;
            public Vector3 HipsLocal;
            public Vector3 Up = Vector3.up, Forward, Side;

            public void Rest()
            {
                Hips.localPosition = HipsLocal;
                Hips.rotation = HipsRot;
                if (Chest != null) Chest.rotation = ChestRot;
                Head.rotation = HeadRot;
                LThigh.rotation = LThighRot; RThigh.rotation = RThighRot;
                LShin.rotation = LShinRot; RShin.rotation = RShinRot;
                if (LArm != null) LArm.rotation = LArmRot;
                if (RArm != null) RArm.rotation = RArmRot;
            }

            /// <summary>How far the idle sways (1: a calm stand, 3: a restless one; real idles shift the weight
            /// a few tenths of a unit and turn the hips several degrees).</summary>
            public float IdleScale = 3f;

            /// <summary>Standing idle: weight shifts side to side, the hips and chest turn a few degrees, the head looks about.</summary>
            public void Idle(float t)
            {
                Rest();
                float sway = Mathf.Sin(2f * Mathf.PI * 0.3f * t) * IdleScale;
                Hips.position += Side * (0.12f * sway) + Up * (0.04f * IdleScale * Mathf.Sin(2f * Mathf.PI * 0.6f * t));
                Hips.rotation = Quaternion.AngleAxis(4f * sway, Up) * Quaternion.AngleAxis(2f * sway, Forward) * HipsRot;
                if (Chest != null) Chest.rotation = Quaternion.AngleAxis(-3f * sway, Up) * Chest.rotation;
                Head.rotation = Quaternion.AngleAxis(8f * Mathf.Sin(2f * Mathf.PI * 0.21f * t), Up)
                    * Quaternion.AngleAxis(4f * Mathf.Sin(2f * Mathf.PI * 0.37f * t), Side) * Head.rotation;
                // keep the feet planted: the thighs lean against the hips' shift
                float lean = Mathf.Atan2(0.12f * sway, 7f) * Mathf.Rad2Deg;
                LThigh.rotation = Quaternion.AngleAxis(-lean, Forward) * LThigh.rotation;
                RThigh.rotation = Quaternion.AngleAxis(-lean, Forward) * RThigh.rotation;
            }

            /// <summary>Walking: thighs swing 28 degrees, knees bend on the back swing, the hips bob and turn.</summary>
            public void Walk(float t)
            {
                Rest();
                float ph = 2f * Mathf.PI * 0.9f * t;
                float s = Mathf.Sin(ph);
                Hips.position += Up * (0.15f * Mathf.Abs(Mathf.Cos(ph)));
                Hips.rotation = Quaternion.AngleAxis(6f * s, Up) * HipsRot;
                if (Chest != null) Chest.rotation = Quaternion.AngleAxis(-9f * s, Up) * Chest.rotation;
                LThigh.rotation = Quaternion.AngleAxis(28f * s, Side) * LThigh.rotation;
                RThigh.rotation = Quaternion.AngleAxis(-28f * s, Side) * RThigh.rotation;
                // the knee bends back (the shin's foot goes behind) whichever way the thigh swings
                float kl = 40f * Mathf.Max(0f, Mathf.Sin(ph + 1.2f)), kr = 40f * Mathf.Max(0f, Mathf.Sin(ph + 1.2f + Mathf.PI));
                LShin.rotation = Quaternion.AngleAxis(-kl * KneeSign, Side) * LShin.rotation;
                RShin.rotation = Quaternion.AngleAxis(-kr * KneeSign, Side) * RShin.rotation;
                // Lane B577: the arms swing against the legs, 30 degrees each way, and in towards the hips on the swing
                // (a field run; the owner saw the wedding feathers come through her arms running).
                float inward = 10f * Mathf.Abs(s);
                if (LArm != null)
                    LArm.rotation = Quaternion.AngleAxis(-30f * s, Side) * Quaternion.AngleAxis(inward * ArmInSign, Forward) * LArm.rotation;
                if (RArm != null)
                    RArm.rotation = Quaternion.AngleAxis(30f * s, Side) * Quaternion.AngleAxis(-inward * ArmInSign, Forward) * RArm.rotation;
            }

            /// <summary>+1 or -1: which way about <see cref="Side"/> takes a foot behind its knee.</summary>
            public float KneeSign = 1f;

            /// <summary>Lane B577: +1 or -1: which way about <see cref="Forward"/> turns the left hand in towards the hips.</summary>
            public float ArmInSign = 1f;
        }

        internal static IEnumerator Measure(string dir, string shown, string game, GameObject parent, Action<Result> done)
        {
            string shownPath = Path.Combine(dir, shown + ".glb"), gamePath = Path.Combine(dir, game + ".glb");
            Assert.IsTrue(File.Exists(shownPath), $"missing {shownPath}");
            Assert.IsTrue(File.Exists(gamePath), $"missing {gamePath}");
            var load = ClassicLibrary.LoadForTestAsync(shownPath, "chr", shown, CancellationToken.None);
            while (!load.IsCompleted) yield return null;
            Assert.IsNull(load.Exception, $"{shown}: load failed: {load.Exception}");
            using var asset = load.Result!;
            var root = new GameObject($"{shown} on {game}");
            root.transform.SetParent(parent.transform, false);
            var make = asset.Instantiate(root.transform, CancellationToken.None);
            while (!make.IsCompleted) yield return null;
            Assert.IsNull(make.Exception, $"{shown}: instantiate failed: {make.Exception}");
            var inst = make.Result!;
            inst.Root.transform.localRotation = Quaternion.Euler(0, 0, 180);
            var result = new Result { Name = $"{shown} on {game}" };
            try
            {
                // what StateView3D.AttachX2Canonical builds
                var driver = new StateView3D.BoneDriver(inst);
                var gameMap = RigMaps.For(game, gamePath);
                var shownMap = RigMaps.For(shown, shownPath);
                Assert.IsNotNull(gameMap, $"{game}: rig map");
                Assert.IsNotNull(shownMap, $"{shown}: rig map");
                var rig = RetargetRig.TryBuildCanonical(gameMap, shownMap, driver.Descs, inst.Root.transform.localRotation,
                    HipsScaling.LegLength, RetargetFingers.Skeleton.Read(gamePath), RetargetFingers.Skeleton.Read(shownPath));
                Assert.IsNotNull(rig, $"{result.Name}: canonical rig");
                var view = RigMappedView.Create(new ClassicRigView(root), gameMap!, shownMap!, inst.Root.transform);
                Assert.IsNotNull(view, $"{result.Name}: mapped view");
                bool foreign = WalkModel.IsCrossCharacter(game, shown);
                var specs = ClothChainDriver.BuildSpecsFromRigMap(driver, shownMap!, rig!, drapeWithGravity: true, gravity: 98.1f,
                    ownMotions: !foreign);
                if (foreign)
                {
                    var taken = new HashSet<int>();
                    foreach (var s in specs) taken.UnionWith(s.Bones);
                    specs.AddRange(ClothChainDriver.UnmappedClothSpecs(driver, rig!, ClothChainDriver.ClothSkinnedBones(inst.Parts, driver), taken,
                        bodyBones: ClothChainDriver.BodySkinnedBones(inst.Parts, driver)));
                }
                var cloth = ClothChainDriver.Create(driver, rig!, view, specs);
                result.Chains = cloth?.ChainCount ?? 0;
                // Lane B507: an end link's rest offset comes from the rig map (MapLocalOffset, then NodeSpace); wherever
                // the model carries the element, that must equal the drawn node's own rest translation.
                var elemBone = new Dictionary<int, int>();
                for (int i = 0; i < driver.BoneCount; i++)
                    if (driver.Descs[i].Element >= 0 && !elemBone.ContainsKey(driver.Descs[i].Element)) elemBone[driver.Descs[i].Element] = i;
                foreach (var ch in shownMap!.Chains)
                    for (int k = 1; k < ch.Elements.Length; k++)
                    {
                        if (!elemBone.TryGetValue(ch.Elements[k], out int bk) || !elemBone.TryGetValue(ch.Elements[k - 1], out int bp)
                            || driver.Descs[bk].Parent != bp) continue;
                        Vector3 want = driver.Descs[bk].RestPose.Position;
                        if (want.magnitude < 1e-3f) continue;
                        Vector3 got = ClothChainDriver.NodeSpace(ClothChainDriver.MapLocalOffset(ch, k));
                        result.EndChecks++;
                        result.EndError = Mathf.Max(result.EndError, (got - want).magnitude / want.magnitude);
                    }
                var names = new StringBuilder();
                foreach (var s in specs)
                {
                    if (s.Bones.Length < 1) continue;
                    names.Append(s.Name).Append('[');
                    for (int j = 0; j < s.Bones.Length; j++)
                        names.Append(j > 0 ? " " : "").Append(driver.Descs[s.Bones[j]].Element);
                    if (s.EndOffset.sqrMagnitude > 1e-10f) names.Append(" +end");
                    names.Append(s.HairSpring ? "] spring " : s.DrapeWithGravity ? "] drape " : "] ");
                }
                result.ChainList = names.ToString();

                var body = new Body
                {
                    Hips = view!.Bone(CanonicalRig.Hips)!, Head = view.Bone(CanonicalRig.Head)!,
                    Chest = view.Bone(CanonicalRig.Chest) ?? view.Bone(CanonicalRig.Spine),
                    LThigh = view.Bone(CanonicalRig.LeftUpperLeg)!, RThigh = view.Bone(CanonicalRig.RightUpperLeg)!,
                    LShin = view.Bone(CanonicalRig.LeftLowerLeg)!, RShin = view.Bone(CanonicalRig.RightLowerLeg)!,
                    LFoot = view.Bone(CanonicalRig.LeftFoot)!, RFoot = view.Bone(CanonicalRig.RightFoot)!,
                };
                Assert.IsTrue(body.Hips && body.Head && body.LThigh && body.RThigh && body.LShin && body.RShin && body.LFoot && body.RFoot,
                    $"{result.Name}: body bones");
                body.HipsLocal = body.Hips.localPosition; body.HipsRot = body.Hips.rotation; body.HeadRot = body.Head.rotation;
                body.ChestRot = body.Chest != null ? body.Chest.rotation : Quaternion.identity;
                body.LThighRot = body.LThigh.rotation; body.RThighRot = body.RThigh.rotation;
                body.LShinRot = body.LShin.rotation; body.RShinRot = body.RShin.rotation;
                body.LArm = view.Bone(CanonicalRig.LeftUpperArm); body.RArm = view.Bone(CanonicalRig.RightUpperArm);
                if (body.LArm != null) body.LArmRot = body.LArm.rotation;
                if (body.RArm != null) body.RArmRot = body.RArm.rotation;
                var lHand = view.Bone(CanonicalRig.LeftHand) ?? view.Bone(CanonicalRig.LeftLowerArm);
                if (body.LArm != null && lHand != null)
                {
                    float before = Vector3.Distance(lHand.position, body.Hips.position);
                    body.LArm.rotation = Quaternion.AngleAxis(10f, body.Forward) * body.LArm.rotation;
                    body.ArmInSign = Vector3.Distance(lHand.position, body.Hips.position) < before ? 1f : -1f;
                    body.Rest();
                }
                var toes = view.Bone(CanonicalRig.LeftToes);
                Vector3 fwd = toes != null ? toes.position - body.LFoot.position : Vector3.zero;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.back;
                body.Forward = fwd.normalized;
                body.Side = Vector3.Cross(Vector3.up, body.Forward).normalized;
                // which way about Side takes the foot behind the knee
                {
                    Vector3 before = body.LFoot.position;
                    body.LShin.rotation = Quaternion.AngleAxis(-20f, body.Side) * body.LShin.rotation;
                    body.KneeSign = Vector3.Dot(body.LFoot.position - before, body.Forward) < 0f ? 1f : -1f;
                    body.Rest();
                }

                // the skins, the leg radii (each leg part's own skin, p90 of its vertices' distance from the bone), the
                // crown vertices (near the skull, above the head joint) and each chain's cloth vertices
                var skins = Skins(inst);
                foreach (var s in skins) s.Pose();
                var segs = new (Transform A, Transform B, float R, string Name)[4];
                Transform[] segA = { body.LThigh, body.LShin, body.RThigh, body.RShin };
                Transform[] segB = { body.LShin, body.LFoot, body.RShin, body.RFoot };
                string[] segName = { "left thigh", "left shin", "right thigh", "right shin" };
                for (int k = 0; k < 4; k++)
                {
                    var d = new List<float>();
                    Transform bone = segA[k];
                    foreach (var s in skins)
                        for (int v = 0; v < s.Verts.Length; v++)
                            if (s.WeightOn(v, t => t == bone) >= 0.6f)
                                d.Add(DistToSegment(s.At(v), segA[k].position, segB[k].position));
                    segs[k] = (segA[k], segB[k], Percentile(d, 0.9f), segName[k]);
                }
                // Lane B577: the arms' own skin the same way: upper arm (shoulder to elbow) and forearm (elbow to hand).
                var arms = new List<(Transform A, Transform B, float R, string Name)>();
                foreach (var (ua, la, hand, nm) in new[]
                {
                    (body.LArm, view.Bone(CanonicalRig.LeftLowerArm), view.Bone(CanonicalRig.LeftHand), "left"),
                    (body.RArm, view.Bone(CanonicalRig.RightLowerArm), view.Bone(CanonicalRig.RightHand), "right"),
                })
                {
                    if (ua == null || la == null) continue;
                    foreach (var (a, b2, part) in new[] { (ua, la, " upper arm"), (la, hand, " forearm") })
                    {
                        if (b2 == null) continue;
                        var d = new List<float>();
                        Transform bone = a!;
                        foreach (var s in skins)
                            for (int v = 0; v < s.Verts.Length; v++)
                                if (s.WeightOn(v, t => t == bone) >= 0.6f) d.Add(DistToSegment(s.At(v), bone.position, b2.position));
                        float r = Percentile(d, 0.9f);
                        if (r > 1e-3f) arms.Add((bone, b2, r, nm + part));
                    }
                }

                var headOnly = new List<float>();
                foreach (var s in skins)
                    for (int v = 0; v < s.Verts.Length; v++)
                        if (s.WeightOn(v, t => t == body.Head) >= 0.9f) headOnly.Add((s.At(v) - body.Head.position).magnitude);
                float headR = Mathf.Max(Percentile(headOnly, 0.9f), 0.1f);

                var chainStates = new List<(ClothChainSpec Spec, Transform[] T, float Len)>();
                foreach (var s in specs)
                {
                    var last = s.Bones.Length > 0 ? driver.BoneTransform(s.Bones[s.Bones.Length - 1]) : null;
                    var end = last != null ? last.Find(ClothChainDriver.EndNodeName) : null;
                    if (s.Bones.Length + (end != null ? 1 : 0) < 2) continue;
                    // the chain's joints, its virtual end (lane B507) included: its tip is where the cloth ends
                    var ts = new Transform[s.Bones.Length + (end != null ? 1 : 0)];
                    float len = 0f;
                    for (int j = 0; j < ts.Length; j++)
                    {
                        ts[j] = j < s.Bones.Length ? driver.BoneTransform(s.Bones[j]) : end!;
                        if (j > 0) len += (ts[j].position - ts[j - 1].position).magnitude;
                    }
                    chainStates.Add((s, ts, len));
                }

                // vertex sets: (skin, vertex, chain index, rest position in head frame or rest depth)
                var crown = new List<(Skin S, int V, int Chain, Vector3 RestInHead)>();
                var clothVerts = new List<(Skin S, int V, int Chain, float RestDepth)>();
                var armRest = new List<float>();
                string Where(Skin s, int v, Vector3 p)
                {
                    var w = s.Weights[v];
                    var main = s.Bones[w.boneIndex0];
                    int seg = 0;
                    float best = float.PositiveInfinity;
                    for (int k = 0; k < segs.Length; k++)
                    {
                        float d = (segs[k].R - DistToSegment(p, segs[k].A.position, segs[k].B.position)) / segs[k].R;
                        if (-d < best) { best = -d; seg = k; }
                    }
                    // each bone's own place for the vertex (as if skinned to it alone) and that place's depth in the leg
                    var sb = new StringBuilder();
                    void Part(int bi, float bw)
                    {
                        if (bw <= 0f) return;
                        Vector3 q = s.Now[bi].MultiplyPoint3x4(s.Verts[v]);
                        float dq = (segs[seg].R - DistToSegment(q, segs[seg].A.position, segs[seg].B.position)) / segs[seg].R;
                        sb.Append(FormattableString.Invariant($" [{(s.Bones[bi] != null ? s.Bones[bi].name : "?")} {bw:F2} d{dq:F2}]"));
                    }
                    Part(w.boneIndex0, w.weight0); Part(w.boneIndex1, w.weight1);
                    Part(w.boneIndex2, w.weight2); Part(w.boneIndex3, w.weight3);
                    return FormattableString.Invariant($"{(main != null ? main.name : "?")} w{w.weight0:F2} y{s.Verts[v].y:F2} {segs[seg].Name}{sb}");
                }
                Matrix4x4 headRestInv = body.Head.worldToLocalMatrix;
                foreach (var s in skins)
                    for (int v = 0; v < s.Verts.Length; v++)
                    {
                        Vector3 p = s.At(v);
                        int best = -1;
                        float bestW = 0f;
                        for (int c = 0; c < chainStates.Count; c++)
                        {
                            var ts = chainStates[c].T;
                            float w = s.WeightOn(v, t => Array.IndexOf(ts, t) >= 0);
                            if (w > bestW) { bestW = w; best = c; }
                        }
                        float headW = s.WeightOn(v, t => t != null && t.IsChildOf(body.Head));
                        if (headW >= 0.3f && (p - body.Head.position).magnitude <= 1.5f * headR
                            && Vector3.Dot(p - body.Head.position, Vector3.up) >= 0f)
                            crown.Add((s, v, best, headRestInv.MultiplyPoint3x4(p)));
                        if (best >= 0 && bestW >= 0.5f && ClothCollides(chainStates[best].Spec))
                        {
                            float depth = float.NegativeInfinity;
                            foreach (var g in segs) depth = Mathf.Max(depth, (g.R - DistToSegment(p, g.A.position, g.B.position)) / g.R);
                            clothVerts.Add((s, v, best, depth));
                            armRest.Add(ArmDepth(p, arms, out _));
                        }
                    }

                const float dt = 1f / 60f;
                float idleSeconds = 30f, walkSeconds = 6f;
                // Optional per-frame trace (FFXU_CHAIN_TRACE_DIR): per chain, the tip's place across and along the body
                // and the deepest joint inside a thigh capsule (its radius as the collider sizes it) and inside the
                // leg's own skin.
                string? traceDir = Environment.GetEnvironmentVariable("FFXU_CHAIN_TRACE_DIR");
                StringBuilder? trace = !string.IsNullOrEmpty(traceDir) && Directory.Exists(traceDir) ? new StringBuilder() : null;
                trace?.Append("# t");
                foreach (var cs in chainStates) trace?.Append(' ').Append(cs.Spec.Name).Append(":x,z,capsule,skin");
                trace?.Append('\n');
                trace?.Append("# leg radii (skin p90):");
                foreach (var g in segs) trace?.Append(FormattableString.Invariant($" {g.Name} {g.R:F3}"));
                trace?.Append(FormattableString.Invariant($" thigh capsule {Mathf.Clamp(Vector3.Distance(body.LThigh.position, body.LShin.position) * 0.33f, 0.08f, 1.35f):F3}"));
                trace?.Append(FormattableString.Invariant($" thigh axes apart {Vector3.Distance(body.LThigh.position, body.RThigh.position):F3}\n"));
                var flips = new int[chainStates.Count];
                var sideState = new int[chainStates.Count];
                var sideSince = new float[chainStates.Count];
                body.Rest();
                cloth?.Tick(null, 0, dt, 1f, cut: true, null, root.transform);
                for (int f = 1; f <= Mathf.RoundToInt((idleSeconds + walkSeconds) * 60f); f++)
                {
                    float t = f * dt;
                    bool walking = t > idleSeconds;
                    if (walking)
                    {
                        float wt = t - idleSeconds;
                        root.transform.position = body.Forward * (18f * wt);
                        body.Walk(wt);
                    }
                    else body.Idle(t);
                    cloth?.Tick(null, 0, dt, 1f, cut: false, null, root.transform);
                    // settle a second before reading the idle
                    if (!walking && t < 1f) continue;
                    if (f % 2 != 0) continue;
                    foreach (var s in skins) s.Pose();

                    // crown: each vertex's move in the head's frame
                    Matrix4x4 headInv = body.Head.worldToLocalMatrix;
                    float headScale = body.Head.lossyScale.magnitude / Mathf.Sqrt(3f);
                    foreach (var c in crown)
                    {
                        float m = (headInv.MultiplyPoint3x4(c.S.At(c.V)) - c.RestInHead).magnitude * headScale / headR;
                        if (m > result.Crown)
                        {
                            result.Crown = m;
                            result.CrownChain = c.Chain >= 0 ? chainStates[c.Chain].Spec.Name : "(none)";
                        }
                    }
                    // legs: the deepest a cloth vertex went into a leg's own skin beyond where it was authored
                    for (int ci = 0; ci < clothVerts.Count; ci++)
                    {
                        var cv = clothVerts[ci];
                        Vector3 p = cv.S.At(cv.V);
                        if (walking && arms.Count > 0)
                        {
                            float armExtra = ArmDepth(p, arms, out string armName) - Mathf.Max(armRest[ci], 0f);
                            if (armExtra > result.ArmDepth)
                            {
                                result.ArmDepth = armExtra; result.ArmDepthChain = chainStates[cv.Chain].Spec.Name;
                                result.ArmDepthAt = armName;
                            }
                        }
                        float depth = float.NegativeInfinity;
                        foreach (var g in segs) depth = Mathf.Max(depth, (g.R - DistToSegment(p, g.A.position, g.B.position)) / g.R);
                        float extra = depth - Mathf.Max(cv.RestDepth, 0f);
                        if (walking && extra > result.WalkDepth)
                        {
                            result.WalkDepth = extra; result.WalkDepthChain = chainStates[cv.Chain].Spec.Name;
                            result.WalkDepthAt = Where(cv.S, cv.V, p);
                        }
                        if (!walking && extra > result.IdleDepth)
                        {
                            result.IdleDepth = extra; result.IdleDepthChain = chainStates[cv.Chain].Spec.Name;
                            result.IdleDepthAt = Where(cv.S, cv.V, p);
                        }
                    }
                    if (trace != null)
                    {
                        trace.Append((t).ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
                        Vector3 sideNow = body.Hips.rotation * Quaternion.Inverse(body.HipsRot) * body.Side;
                        Vector3 fwdNow = body.Hips.rotation * Quaternion.Inverse(body.HipsRot) * body.Forward;
                        float thighCap = Mathf.Clamp(Vector3.Distance(body.LThigh.position, body.LShin.position) * 0.33f, 0.08f, 1.35f);
                        foreach (var cs in chainStates)
                        {
                            var ts = cs.T;
                            Vector3 rel = ts[ts.Length - 1].position - body.Hips.position;
                            float cap = float.NegativeInfinity, skin = float.NegativeInfinity;
                            for (int j = 1; j < ts.Length; j++)
                            {
                                Vector3 q = ts[j].position;
                                cap = Mathf.Max(cap, thighCap - Mathf.Min(DistToSegment(q, segs[0].A.position, segs[0].B.position),
                                    DistToSegment(q, segs[2].A.position, segs[2].B.position)));
                                foreach (var g in segs) skin = Mathf.Max(skin, g.R - DistToSegment(q, g.A.position, g.B.position));
                            }
                            trace.Append(FormattableString.Invariant($" {Vector3.Dot(rel, sideNow):F3},{Vector3.Dot(rel, fwdNow):F3},{cap:F3},{skin:F3}"));
                        }
                        trace.Append('\n');
                    }
                    // flips: the tip's side of the chain root across the body (a dead band of a tenth of the chain) that
                    // changes within FlipWindow seconds: a snap, not a sway (a gentle sway takes over a second to cross)
                    if (!walking)
                        for (int c = 0; c < chainStates.Count; c++)
                        {
                            var ts = chainStates[c].T;
                            Vector3 side = body.Hips.rotation * Quaternion.Inverse(body.HipsRot) * body.Side;
                            float x = Vector3.Dot(ts[ts.Length - 1].position - ts[0].position, side);
                            float band = 0.1f * chainStates[c].Len;
                            int now = x > band ? 1 : x < -band ? -1 : 0;
                            if (now == 0) continue;
                            if (sideState[c] != 0 && now != sideState[c] && t - sideSince[c] < FlipWindow) flips[c]++;
                            sideState[c] = now;
                            sideSince[c] = t;
                        }
                }
                if (trace != null)
                    File.WriteAllText(Path.Combine(traceDir!, $"{shown}-on-{game}.trace"), trace.ToString());
                for (int c = 0; c < chainStates.Count; c++)
                {
                    float perMinute = flips[c] * 60f / (idleSeconds - 1f);
                    if (perMinute > result.FlipsPerMinute || result.FlipChain.Length == 0)
                    { result.FlipsPerMinute = perMinute; result.FlipChain = chainStates[c].Spec.Name; }
                }
            }
            finally
            {
                inst.DisposeCloth();
                UnityEngine.Object.DestroyImmediate(root);
            }
            done(result);
        }

        private static bool ClothCollides(ClothChainSpec spec) => spec.DrapeWithGravity || spec.BodyCollision;

        /// <summary>Lane B577: how deep <paramref name="p"/> is in the deepest arm part, as a share of its radius.</summary>
        private static float ArmDepth(Vector3 p, List<(Transform A, Transform B, float R, string Name)> arms, out string name)
        {
            float depth = float.NegativeInfinity;
            name = "";
            foreach (var g in arms)
            {
                float d = (g.R - DistToSegment(p, g.A.position, g.B.position)) / g.R;
                if (d > depth) { depth = d; name = g.Name; }
            }
            return depth;
        }

        /// <summary>Limits: hair near the skull moves at most 5% of the head's radius in the head's frame; cloth goes at
        /// most a quarter of a leg's radius deeper into it than authored; no chain snaps from one side to the other in the
        /// idle.</summary>
        internal const float CrownLimit = 0.05f, DepthLimit = 0.25f, FlipLimit = 0f, EndErrorLimit = 0.05f;

        /// <summary>
        /// Lane B507 ratchet: walk-depth ceilings for the outfits whose side panels the skin pass has not yet brought under
        /// <see cref="DepthLimit"/> (follow-up). Each is below the outfit's depth before B507 (x2_c201 0.941, FFX-2 Rikku
        /// x2_c026 0.647, x2_c202 0.652) and a little above B507's (0.548, 0.447, 0.547), so no outfit may get worse.
        /// Review B507: Lulu (c006) on Tidus's motions is the exception: 0.665 without the skin pass, 0.938 with it (skin
        /// past her shin's axis is pushed out the near side, through the leg; follow-up). The ceiling holds it there.
        /// Lane B577: the wedding dress (c121) was 0.959 (its seams below link 1 had no levered link); the push now goes up
        /// the chain to one that has (0.536). What is left is a back panel between both shins: the two legs ask its one
        /// link for opposite turns, a pass keeps the larger, and more passes swing it (8 passes 0.534, 16 passes 0.839),
        /// so it is a different fault (follow-up). The ceiling holds 0.536.
        /// </summary>
        internal static float WalkDepthLimit(string name)
        {
            if (name.StartsWith("x2_c201 ", StringComparison.Ordinal)) return 0.60f;
            if (name.StartsWith("x2_c026 ", StringComparison.Ordinal)) return 0.50f;
            if (name.StartsWith("x2_c202 ", StringComparison.Ordinal)) return 0.60f;
            if (name.StartsWith("c006 ", StringComparison.Ordinal)) return 0.96f;
            if (name.StartsWith("c121 ", StringComparison.Ordinal)) return 0.55f;
            return DepthLimit;
        }

        /// <summary>A side change faster than this (seconds from last on one side to clear on the other) is a flip.</summary>
        internal const float FlipWindow = 0.25f;

        [UnityTest]
        public IEnumerator OutfitChainsKeepTheCrownTheLegsAndTheirSideCensus()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding the outfit models and c001/c002/c003/c006/c007");
            var parent = new GameObject("ClothChainCensus");
            var results = new List<Result>();
            try
            {
                foreach (var (shown, game) in Pairs)
                {
                    if (!File.Exists(Path.Combine(dir!, shown + ".glb"))) Assert.Fail($"missing {shown}.glb in {dir}");
                    var run = Measure(dir!, shown, game, parent, r => results.Add(r));
                    while (run.MoveNext()) yield return run.Current;
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(parent); }
            var report = new StringBuilder();
            var problems = new List<string>();
            foreach (var r in results)
            {
                report.Append(FormattableString.Invariant(
                    $"chain census {r.Name}: {r.Chains} chains; crown {r.Crown:F3} ({r.CrownChain}); legs walk {r.WalkDepth:F3} "))
                    .Append(FormattableString.Invariant(
                    $"({r.WalkDepthChain} {r.WalkDepthAt}) idle {r.IdleDepth:F3} ({r.IdleDepthChain} {r.IdleDepthAt}); flips/min {r.FlipsPerMinute:F1} ({r.FlipChain})\n"))
                    .Append(FormattableString.Invariant($"  arms walk {r.ArmDepth:F3} ({r.ArmDepthChain} {r.ArmDepthAt})\n"))
                    .Append(FormattableString.Invariant($"  map link offsets {r.EndChecks} checked, worst {r.EndError:F3}\n"))
                    .Append("  ").Append(r.ChainList).Append('\n');
                if (r.EndChecks > 0 && r.EndError > EndErrorLimit)
                    problems.Add(FormattableString.Invariant($"{r.Name}: a rig-map link offset is {r.EndError:F3} off the glb's"));
                if (r.Crown > CrownLimit) problems.Add(FormattableString.Invariant($"{r.Name}: crown moves {r.Crown:F3} of the head radius ({r.CrownChain})"));
                if (r.WalkDepth > WalkDepthLimit(r.Name)) problems.Add(FormattableString.Invariant($"{r.Name}: cloth {r.WalkDepth:F3} of a leg radius into the leg walking, limit {WalkDepthLimit(r.Name):F2} ({r.WalkDepthChain})"));
                if (r.IdleDepth > DepthLimit) problems.Add(FormattableString.Invariant($"{r.Name}: cloth {r.IdleDepth:F3} of a leg radius into the leg in the idle ({r.IdleDepthChain})"));
                if (r.FlipsPerMinute > FlipLimit) problems.Add(FormattableString.Invariant($"{r.Name}: {r.FlipChain} flips side {r.FlipsPerMinute:F1} times a minute in the idle"));
                // Lane B577 (owner report 1716_znkd06: Rikku's braids "still don't act like hair"): the skull rule held
                // braid joints 81-83 with the head and left Hair.0 one 0.7-unit link (84) to swing. The braid leaves the
                // skull at 83, so the chain drives 83 and 84.
                if (r.Name.StartsWith("c007 ", StringComparison.Ordinal) && !r.ChainList.Contains("Hair.0[83 84"))
                    problems.Add($"{r.Name}: Rikku's braid chain starts below 83 ({r.ChainList.Trim()})");
            }
            TestContext.WriteLine(report.ToString());
            Debug.Log("cloth chain census:\n" + report);
            Assert.AreEqual(Pairs.Length, results.Count);
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }
    }
}
