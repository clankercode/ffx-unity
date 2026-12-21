#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Battle.Ragdolls
{
    /// <summary>
    /// What a bone carries of a model's skin: the weighted sum of its points and of their squares, in the model's
    /// rest space. Sums of bones add, so a group of bones has a centre and a spread without a second pass.
    /// </summary>
    internal struct SkinMoment
    {
        public float W;
        public Vector3 S;
        public float XX, YY, ZZ, XY, XZ, YZ;

        public void Add(Vector3 p, float w)
        {
            W += w; S += p * w;
            XX += w * p.x * p.x; YY += w * p.y * p.y; ZZ += w * p.z * p.z;
            XY += w * p.x * p.y; XZ += w * p.x * p.z; YZ += w * p.y * p.z;
        }

        public void Add(in SkinMoment o)
        {
            W += o.W; S += o.S;
            XX += o.XX; YY += o.YY; ZZ += o.ZZ; XY += o.XY; XZ += o.XZ; YZ += o.YZ;
        }
    }

    /// <summary>How a body hangs on its parent.</summary>
    internal enum RagdollJoint
    {
        /// <summary>The first body: nothing holds it.</summary>
        Root,
        /// <summary>The trunk (a body that carries two or more others, and what joins such bodies): stiff.</summary>
        Trunk,
        /// <summary>The first body of a limb (an upper arm, a thigh, a tail's first link): swings wide.</summary>
        LimbRoot,
        /// <summary>Further along a limb (a forearm, a shin): bends less far and barely twists.</summary>
        LimbMiddle,
        /// <summary>A last body that hangs straight off the trunk (a head): nods and turns a little.</summary>
        End,
    }

    /// <summary>
    /// A ragdoll's bodies, made from a model's own skeleton and skin with no per-model data (lane R5). Bones are
    /// grouped into bodies by how much of the skin each carries: bones at their parent's place join it, the first
    /// body grows until it carries real weight, and then the lightest group joins its parent until every body
    /// carries at least <see cref="Options.MinShare"/> of the skin and there are at most
    /// <see cref="Options.MaxBodies"/> (lane B425: a light group with an end below it takes the end in instead, and an
    /// end beside a heavier sibling joins its parent, so a knee or elbow helper never turns a thigh or upper arm into
    /// a stiff trunk; cloth carries no weight, <see cref="AccumulateSkin"/>; lane B589: an only-child end beside its
    /// parent, such as a high-detail face bone off the skull, joins the parent). Each body gets a capsule fitted to its part of the skin, and a joint to its
    /// parent whose limits follow from where it sits in the tree.
    /// </summary>
    internal sealed class RagdollPlan
    {
        internal sealed class Options
        {
            public int MaxBodies = 15;
            public float MinShare = .02f;
            /// <summary>Bones nearer their parent than this share of the model's size are one joint.</summary>
            public float SamePlace = .01f;
            /// <summary>Lane B425: an end within this share of the model's size of a heavier sibling is a helper bone.</summary>
            public float Beside = .05f;
            /// <summary>Lane B589: an end that is its parent's only child and starts beside the parent joins it (false: the
            /// plan before B589, for the census's unchanged-standard-models check).</summary>
            public bool OnlyChildJoins = true;
        }

        internal struct Body
        {
            /// <summary>The bone the body moves (the group's first); the group's other bones ride on it.</summary>
            public int Lead;
            /// <summary>Its parent body, -1 for the first.</summary>
            public int Parent;
            public int Children;
            /// <summary>Its share of the skin, 0..1.</summary>
            public float Share;
            /// <summary>The bone of the group that carries most of its skin: the capsule is fixed to it.</summary>
            public int Fit;
            /// <summary>The capsule in the fit bone's rest space: its middle, its long axis, its radius and whole length.</summary>
            public Vector3 Centre, Axis;
            public float Radius, Height;
            public RagdollJoint Joint;
            /// <summary>How far it swings off its rest direction and twists about it, in degrees.</summary>
            public float Swing, Twist;
        }

        public Body[] Bodies = Array.Empty<Body>();
        /// <summary>For each bone, the body it belongs to.</summary>
        public int[] BodyOf = Array.Empty<int>();
        /// <summary>The model's size: the longest side of its skin's box at rest.</summary>
        public float Size;

        /// <summary>
        /// The plan for a skeleton of <paramref name="parent"/> links (a parent comes before its children; -1 none),
        /// the bones' places in the skin's space (model from bone, as the skin was bound: <see cref="Measure"/>), and
        /// what each bone carries of the skin in that space.
        /// </summary>
        public static RagdollPlan Build(int[] parent, Matrix4x4[] rest, SkinMoment[] skin, float size, Options? options = null)
        {
            options ??= new Options();
            int n = parent.Length;
            var plan = new RagdollPlan { Size = size, BodyOf = new int[n] };
            if (n == 0) return plan;
            float total = 0;
            for (int i = 0; i < n; i++) total += skin[i].W;
            if (total <= 0) total = 1;
            var head = new int[n];
            var mass = new float[n];
            for (int i = 0; i < n; i++) { head[i] = i; mass[i] = skin[i].W; }
            int Find(int i) { while (head[i] != i) i = head[i]; return i; }
            void Merge(int c) { int p = Find(parent[c]); head[c] = p; mass[p] += mass[c]; mass[c] = 0; }

            // bones at their parent's place are one joint
            float near = options.SamePlace * size;
            for (int i = n - 1; i >= 0; i--)
                if (parent[i] >= 0 && (Place(rest[i]) - Place(rest[parent[i]])).magnitude < near) Merge(i);
            // a first body without weight takes its heaviest branch, until it carries some
            var below = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (parent[i] >= 0 || head[i] != i) continue;
                while (mass[i] < options.MinShare * total)
                {
                    Array.Clear(below, 0, n);
                    for (int k = n - 1; k >= 0; k--)
                    {
                        below[k] += skin[k].W;
                        if (parent[k] >= 0) below[parent[k]] += below[k];
                    }
                    int best = -1;
                    for (int k = 0; k < n; k++)
                        if (head[k] == k && k != i && parent[k] >= 0 && Find(parent[k]) == i && (best < 0 || below[k] > below[best])) best = k;
                    if (best < 0) break;
                    Merge(best);
                }
            }
            // a group's child groups that carry none of their own (the ends of the tree)
            bool IsGroup(int k) => head[k] == k && parent[k] >= 0;
            bool HasChildGroup(int g)
            {
                for (int k = 0; k < n; k++)
                    if (k != g && IsGroup(k) && Find(parent[k]) == g) return true;
                return false;
            }
            int HeaviestEnd(int g)
            {
                int best = -1;
                for (int k = 0; k < n; k++)
                    if (k != g && IsGroup(k) && Find(parent[k]) == g && !HasChildGroup(k) && (best < 0 || mass[k] > mass[best])) best = k;
                return best;
            }
            // the lightest group joins its parent while it is too light, or there are too many. Lane B425: a light
            // group that carries some skin and has an end below it (a knee bone and the shin's skin bone hung off it)
            // takes that end in instead, so a limb's middle stays its own body and its parent keeps one child (a
            // joint that bends) rather than gaining the end as a second child (the stiff trunk joint).
            while (true)
            {
                int count = 0, lightest = -1;
                for (int i = 0; i < n; i++)
                {
                    if (head[i] != i) continue;
                    count++;
                    if (parent[i] >= 0 && (lightest < 0 || mass[i] < mass[lightest])) lightest = i;
                }
                if (lightest < 0 || mass[lightest] >= options.MinShare * total && count <= options.MaxBodies) break;
                int end = mass[lightest] > 0 ? HeaviestEnd(lightest) : -1;
                Merge(end >= 0 ? end : lightest);
            }
            // Lane B425: an end lighter than a sibling it sits beside (a kneecap or elbow helper bone next to the
            // shin's own) is a helper, not a limb: it joins its parent, so the parent bends at that one joint
            float beside = options.Beside * size;
            for (bool changed = true; changed;)
            {
                changed = false;
                for (int g = 0; g < n && !changed; g++)
                {
                    if (!IsGroup(g) || HasChildGroup(g)) continue;
                    int over = Find(parent[g]);
                    for (int o = 0; o < n; o++)
                    {
                        if (o == g || !IsGroup(o) || Find(parent[o]) != over || mass[o] <= mass[g]) continue;
                        if ((Place(rest[g]) - Place(rest[o])).magnitude >= beside) continue;
                        Merge(g); changed = true;
                        break;
                    }
                }
            }
            // Lane B589: an end that is its parent group's only child and starts beside the parent's own first bone (a
            // high-detail face bone hung off the skull, whose hair, eyes and lashes stay on the skull) is part of that
            // body, not a limb: as its own body it turned the skull into a limb root and swung away from the hair
            // (one pass, children after their parents: a parent that just took its end in is not visited again, so the
            // rule never climbs a chain of short bodies)
            if (options.OnlyChildJoins)
                for (int g = 0; g < n; g++)
                {
                    if (!IsGroup(g) || HasChildGroup(g)) continue;
                    int over = Find(parent[g]);
                    if ((Place(rest[g]) - Place(rest[over])).magnitude >= beside) continue;
                    bool alone = true;
                    for (int o = 0; o < n && alone; o++)
                        if (o != g && IsGroup(o) && Find(parent[o]) == over) alone = false;
                    if (alone) Merge(g);
                }

            var index = new int[n];
            var leads = new List<int>();
            for (int i = 0; i < n; i++)
                if (head[i] == i) { index[i] = leads.Count; leads.Add(i); }
            for (int i = 0; i < n; i++) plan.BodyOf[i] = index[Find(i)];
            var sums = new SkinMoment[leads.Count];
            var fit = new int[leads.Count];
            for (int b = 0; b < fit.Length; b++) fit[b] = leads[b];
            for (int i = 0; i < n; i++)
            {
                int b = plan.BodyOf[i];
                sums[b].Add(skin[i]);
                if (skin[i].W > skin[fit[b]].W) fit[b] = i;
            }
            plan.Bodies = new Body[leads.Count];
            for (int b = 0; b < leads.Count; b++)
            {
                int lead = leads[b];
                ref var body = ref plan.Bodies[b];
                body.Lead = lead; body.Fit = fit[b];
                body.Parent = parent[lead] < 0 ? -1 : plan.BodyOf[parent[lead]];
                body.Share = sums[b].W / total;
                Fit(sums[b], rest[fit[b]].inverse, size, ref body);
            }
            for (int b = 0; b < plan.Bodies.Length; b++)
                if (plan.Bodies[b].Parent >= 0) plan.Bodies[plan.Bodies[b].Parent].Children++;
            for (int b = 0; b < plan.Bodies.Length; b++)
            {
                ref var body = ref plan.Bodies[b];
                if (body.Parent < 0) { body.Joint = RagdollJoint.Root; continue; }
                var over = plan.Bodies[body.Parent];
                bool trunkAbove = over.Parent < 0 || over.Joint == RagdollJoint.Trunk;
                body.Joint = body.Children >= 2 ? RagdollJoint.Trunk
                    : !trunkAbove ? RagdollJoint.LimbMiddle
                    : body.Children == 0 ? RagdollJoint.End : RagdollJoint.LimbRoot;
                (body.Swing, body.Twist) = body.Joint switch
                {
                    RagdollJoint.Trunk => (18f, 12f),
                    // about the bind pose: an arm held out there must still hang down
                    RagdollJoint.LimbRoot => (85f, 30f),
                    RagdollJoint.LimbMiddle => (60f, 10f),
                    _ => (35f, 25f),
                };
            }
            return plan;
        }

        private static Vector3 Place(in Matrix4x4 m) => new(m.m03, m.m13, m.m23);

        /// <summary>A capsule about a group's skin: along its longest spread, as long and as thick as the spread says.</summary>
        private static void Fit(in SkinMoment m, Matrix4x4 toBone, float size, ref Body body)
        {
            float least = .03f * size, most = .2f * size;
            if (m.W <= 0)
            {
                body.Centre = Vector3.zero; body.Axis = Vector3.up; body.Radius = least; body.Height = 2 * least;
                return;
            }
            Vector3 mean = m.S / m.W;
            float xx = m.XX / m.W - mean.x * mean.x, yy = m.YY / m.W - mean.y * mean.y, zz = m.ZZ / m.W - mean.z * mean.z;
            float xy = m.XY / m.W - mean.x * mean.y, xz = m.XZ / m.W - mean.x * mean.z, yz = m.YZ / m.W - mean.y * mean.z;
            // the direction of the longest spread: a few rounds of multiplying by the spread itself
            var axis = new Vector3(1, .9f, .8f).normalized;
            for (int k = 0; k < 24; k++)
            {
                var next = new Vector3(xx * axis.x + xy * axis.y + xz * axis.z, xy * axis.x + yy * axis.y + yz * axis.z, xz * axis.x + yz * axis.y + zz * axis.z);
                float length = next.magnitude;
                if (length < 1e-12f) break;
                axis = next / length;
            }
            float along = xx * axis.x * axis.x + yy * axis.y * axis.y + zz * axis.z * axis.z
                + 2 * (xy * axis.x * axis.y + xz * axis.x * axis.z + yz * axis.y * axis.z);
            float across = Mathf.Max(0, xx + yy + zz - along);
            // a tube's skin: its points lie a radius from the axis, and spread a twelfth of the length squared along it
            float radius = Mathf.Clamp(.85f * Mathf.Sqrt(across), least, most);
            float height = Mathf.Clamp(Mathf.Sqrt(12 * Mathf.Max(0, along)), 2 * radius, .6f * size);
            body.Centre = toBone.MultiplyPoint3x4(mean);
            var local = toBone.MultiplyVector(axis);
            float scale = local.magnitude;
            body.Axis = scale > 1e-6f ? local / scale : Vector3.up;
            body.Radius = radius * scale; body.Height = height * scale;
        }

        // ---- reading a model ------------------------------------------------------------------------------------

        private static readonly List<Vector3> Vertices = new(8192);
        private static readonly List<BoneWeight> Weights = new(8192);
        private static readonly List<Matrix4x4> Binds = new(160);
        private static readonly List<int> Indices = new(32768);
        private static readonly List<SkinnedMeshRenderer> Skins = new(8);
        private static float[] _area = new float[8192];
        private static bool[] _drawn = new bool[8192];

        /// <summary>
        /// Lane B173: measures a character's skin through <see cref="Animation.IRigView"/> (its shown skinned renderers
        /// and instance root), so replacements (such as <c>StandInHumanoid</c>) build their ragdoll plan from their own
        /// skeleton and skin while Classic gives bit-identical results. Review B173: a non-replacement rig measures its
        /// model's stored meshes (<see cref="ClassicLibrary.Part.Mesh"/>), never the renderers' current ones, which
        /// smooth hands or cloth draping may have swapped in (the plan would then depend on timing).
        /// </summary>
        public static bool Measure(Animation.IRigView rig, List<Transform> bones, List<int> parents, List<Matrix4x4> rests,
            Matrix4x4[] bind, SkinMoment[] into, out float size, ClassicLibrary.Instance? classicModel = null)
        {
            size = 0;
            if (!rig.IsReplacement)
            {
                var stored = classicModel ?? (rig as Animation.ClassicRigView)?.Instance;
                if (stored != null) return Measure(stored, bones, parents, rests, bind, into, out size);
            }
            if (rig.RootTransform is not { } root) return false;
            Skins.Clear();
            rig.SkinnedRenderers(Skins);
            try
            {
                return MeasureSkins(root, Skins, bones, parents, rests, bind, into, out size);
            }
            finally
            {
                Skins.Clear();
            }
        }

        /// <summary>
        /// What each of <paramref name="bones"/> carries of a model's skin (by the skin's area, so a dense head of hair
        /// weighs no more than its size), in the model root's space with the skin as bound (the mesh as stored), and
        /// each bone's place there in that pose (<paramref name="bind"/>, root from bone; a bone without a bind matrix
        /// of its own gets its parent's and its rest matrix, <paramref name="parents"/> and <paramref name="rests"/>).
        /// False when no mesh of the model can be read. Allocates (once per model).
        /// </summary>
        public static bool Measure(ClassicLibrary.Instance model, List<Transform> bones, List<int> parents, List<Matrix4x4> rests,
            Matrix4x4[] bind, SkinMoment[] into, out float size)
        {
            size = 0;
            Array.Clear(into, 0, into.Length);
            var known = new bool[bones.Count];
            var number = new Dictionary<Transform, int>(bones.Count);
            for (int i = 0; i < bones.Count; i++) number[bones[i]] = i;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            var root = model.Root.transform;
            foreach (var part in model.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer skin || part.Mesh == null || !part.Mesh.isReadable) continue;
                any |= AccumulateSkin(root, skin, part.Mesh, number, known, bind, into, ref min, ref max, part.ClothSubmeshes);
            }
            return FinalizeMeasure(bones, parents, rests, known, bind, any, min, max, out size);
        }

        private static bool MeasureSkins(Transform root, List<SkinnedMeshRenderer> skins, List<Transform> bones, List<int> parents,
            List<Matrix4x4> rests, Matrix4x4[] bind, SkinMoment[] into, out float size)
        {
            size = 0;
            Array.Clear(into, 0, into.Length);
            var known = new bool[bones.Count];
            var number = new Dictionary<Transform, int>(bones.Count);
            for (int i = 0; i < bones.Count; i++) number[bones[i]] = i;
            Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
            bool any = false;
            for (int s = 0; s < skins.Count; s++)
            {
                var skin = skins[s];
                if (skin == null || skin.sharedMesh is not { isReadable: true } mesh) continue;
                any |= AccumulateSkin(root, skin, mesh, number, known, bind, into, ref min, ref max);
            }
            return FinalizeMeasure(bones, parents, rests, known, bind, any, min, max, out size);
        }

        /// <summary>
        /// Lane B425: <paramref name="cloth"/> marks the mesh's cloth submeshes (ribbons, coat tails, skirts:
        /// <see cref="ClassicLibrary.Part.ClothSubmeshes"/>). They carry no weight, so no body is made for a cloth bone
        /// and no capsule grows round cloth (a stiff ribbon under a lying body held it off the floor), but they still
        /// count in the model's size, so every other measure stays as it was.
        /// </summary>
        internal static bool AccumulateSkin(Transform root, SkinnedMeshRenderer skin, Mesh mesh, Dictionary<Transform, int> number,
            bool[] known, Matrix4x4[] bind, SkinMoment[] into, ref Vector3 min, ref Vector3 max, bool[]? cloth = null)
        {
            // the skin's space carried to the model root's (each mesh may hang elsewhere under it)
            var toRoot = root.worldToLocalMatrix * skin.transform.localToWorldMatrix;
            mesh.GetVertices(Vertices); mesh.GetBoneWeights(Weights); mesh.GetBindposes(Binds);
            var joints = skin.bones;
            if (Weights.Count != Vertices.Count || Binds.Count == 0 || joints.Length < Binds.Count) return false;
            if (_area.Length < Vertices.Count)
            {
                _area = new float[Mathf.NextPowerOfTwo(Vertices.Count)];
                _drawn = new bool[_area.Length];
            }
            Array.Clear(_area, 0, Vertices.Count);
            Array.Clear(_drawn, 0, Vertices.Count);
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                bool isCloth = cloth != null && sub < cloth.Length && cloth[sub];
                mesh.GetIndices(Indices, sub);
                for (int t = 0; t + 2 < Indices.Count; t += 3)
                {
                    int a = Indices[t], b = Indices[t + 1], c = Indices[t + 2];
                    float third = Vector3.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]).magnitude / 6;
                    if (third <= 0) continue;
                    _drawn[a] = _drawn[b] = _drawn[c] = true;
                    if (isCloth) continue;
                    _area[a] += third; _area[b] += third; _area[c] += third;
                }
            }
            var bone = new int[Binds.Count];
            for (int j = 0; j < Binds.Count; j++)
            {
                bone[j] = joints[j] != null && number.TryGetValue(joints[j], out int i) ? i : -1;
                if (bone[j] >= 0 && !known[bone[j]]) { bind[bone[j]] = toRoot * Binds[j].inverse; known[bone[j]] = true; }
            }
            for (int v = 0; v < Vertices.Count; v++)
            {
                if (!_drawn[v]) continue;
                float area = _area[v];
                var w = Weights[v];
                var p = toRoot.MultiplyPoint3x4(Vertices[v]);
                if (float.IsNaN(p.x + p.y + p.z) || float.IsInfinity(p.x + p.y + p.z)) continue;
                min = Vector3.Min(min, p); max = Vector3.Max(max, p);
                if (area <= 0) continue;
                Carry(into, bone, w.boneIndex0, w.weight0 * area, p);
                Carry(into, bone, w.boneIndex1, w.weight1 * area, p);
                Carry(into, bone, w.boneIndex2, w.weight2 * area, p);
                Carry(into, bone, w.boneIndex3, w.weight3 * area, p);
            }
            return true;
        }

        private static bool FinalizeMeasure(List<Transform> bones, List<int> parents, List<Matrix4x4> rests,
            bool[] known, Matrix4x4[] bind, bool any, Vector3 min, Vector3 max, out float size)
        {
            size = 0;
            // a bone the skin does not name (the nodes above the skeleton) sits where its parent and rest matrix put it
            for (int i = 0; i < bones.Count; i++)
                if (!known[i]) bind[i] = (parents[i] >= 0 ? bind[parents[i]] : Matrix4x4.identity) * rests[i];
            if (!any || float.IsInfinity(min.x)) return false;
            var box = max - min;
            size = Mathf.Max(box.x, Mathf.Max(box.y, box.z));
            return size > 1e-4f;
        }

        private static void Carry(SkinMoment[] into, int[] bone, int joint, float w, Vector3 p)
        {
            if (w <= 0 || (uint)joint >= (uint)bone.Length || bone[joint] < 0) return;
            into[bone[joint]].Add(p, w);
        }
    }
}
