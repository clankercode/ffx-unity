// FFXU (lane B168, anim-retarget): an original stand-in humanoid made in code (spec 2026-12-07 §7), built as gd-ffx's
// StandInHumanoid (upstream/gd-ffx/godot/src/Characters/StandInHumanoid.cs, MIT OR Apache-2.0). No game data.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>
    /// A test replacement for lanes 4-8 until the content-pack loader exists: a skinned humanoid as a glTF would bring
    /// it (y up, facing +z, metres, 1.8 tall, a T pose), with the canonical bone names (spec §4.1) and its own
    /// proportions (longer legs, a shorter torso than the party's), plus unmapped helpers (a head top, fingers, toe ends
    /// and a three-bone ponytail) that keep their rest. Two materials on the classic character shader, so the game's
    /// lights, fog and fades reach it in either look.
    /// </summary>
    internal static class StandInHumanoid
    {
        /// <summary>Game units per metre (<c>RagdollDirector.UnitsPerMetre</c>): the stand-in's alignment scale.</summary>
        public const float UnitsPerMetre = 10f;
        /// <summary>The stand-in's height in metres.</summary>
        public const float Height = 1.8f;

        private readonly struct BoneDef
        {
            public readonly string Name;
            public readonly int Parent;
            public readonly Vector3 At;
            public BoneDef(string name, int parent, Vector3 at) { Name = name; Parent = parent; At = at; }
        }

        private static List<BoneDef> Bones()
        {
            var b = new List<BoneDef>();
            int Add(string name, int parent, float x, float y, float z) { b.Add(new BoneDef(name, parent, new Vector3(x, y, z))); return b.Count - 1; }
            int hips = Add(CanonicalRig.Hips, -1, 0, 1.00f, 0);
            int spine = Add(CanonicalRig.Spine, hips, 0, 1.12f, -0.01f);
            int chest = Add(CanonicalRig.Chest, spine, 0, 1.30f, 0);
            int neck = Add(CanonicalRig.Neck, chest, 0, 1.49f, 0);
            int head = Add(CanonicalRig.Head, neck, 0, 1.58f, 0.01f);
            Add("HeadTop", head, 0, 1.80f, 0.01f);
            Add(CanonicalRig.Jaw, head, 0, 1.57f, 0.04f);
            int t1 = Add("Tail_1", head, 0, 1.68f, -0.10f);
            int t2 = Add("Tail_2", t1, 0, 1.56f, -0.15f);
            int t3 = Add("Tail_3", t2, 0, 1.44f, -0.18f);
            Add("Tail_End", t3, 0, 1.34f, -0.19f);
            // facing +z in Unity's left-handed space: the character's right is +x
            foreach (var (side, sx) in new[] { ("Left", -1f), ("Right", 1f) })
            {
                int sh = Add(side + "Shoulder", chest, 0.035f * sx, 1.44f, 0.01f);
                int up = Add(side + "UpperArm", sh, 0.17f * sx, 1.44f, -0.01f);
                int low = Add(side + "LowerArm", up, 0.45f * sx, 1.44f, -0.02f);
                int hand = Add(side + "Hand", low, 0.71f * sx, 1.44f, 0);
                Add(side + "Fingers", hand, 0.81f * sx, 1.44f, 0.005f);
                int thigh = Add(side + "UpperLeg", hips, 0.10f * sx, 0.96f, 0);
                int calf = Add(side + "LowerLeg", thigh, 0.10f * sx, 0.52f, 0.01f);
                int foot = Add(side + "Foot", calf, 0.10f * sx, 0.085f, -0.01f);
                int toe = Add(side + "Toes", foot, 0.10f * sx, 0.02f, 0.12f);
                Add(side + "ToeEnd", toe, 0.10f * sx, 0.02f, 0.20f);
            }
            return b;
        }

        /// <summary>
        /// Builds the stand-in under <paramref name="parent"/>: its root at the node's origin turned to face the game's way
        /// (half a turn about y) and scaled to game units. Returns the instance (one skinned part) and its root.
        /// </summary>
        public static ClassicLibrary.Instance Build(Transform parent)
        {
            var defs = Bones();
            var root = new GameObject("StandInHumanoid");
            root.transform.SetParent(parent, false);
            var bones = new Transform[defs.Count];
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                var t = new GameObject(d.Name).transform;
                t.SetParent(d.Parent >= 0 ? bones[d.Parent] : root.transform, false);
                t.localPosition = d.Parent >= 0 ? d.At - defs[d.Parent].At : d.At;
                bones[i] = t;
            }
            int B(string name) { for (int i = 0; i < defs.Count; i++) if (defs[i].Name == name) return i; throw new ArgumentException(name); }

            var go = new GameObject("Body");
            go.transform.SetParent(root.transform, false);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            // review (B168): one mesh and one pair of materials for every stand-in, made once. A copy per build was never
            // destroyed when the pool trimmed a node or a room changed (Destroy(root) frees no Mesh or Material).
            if (_mesh == null)
            {
                _mesh = BuildMesh(defs);
                var bind = new Matrix4x4[bones.Length];
                for (int i = 0; i < bones.Length; i++) bind[i] = bones[i].worldToLocalMatrix * go.transform.localToWorldMatrix;
                _mesh.bindposes = bind;
            }
            if (_materials == null || _materials[0] == null || _materials[1] == null)
                _materials = new[] { Material(new Color(0.30f, 0.42f, 0.55f)), Material(new Color(0.86f, 0.70f, 0.58f)) };
            var mesh = _mesh;
            smr.sharedMesh = mesh;
            smr.bones = bones;
            smr.rootBone = bones[B("Hips")];
            smr.localBounds = new Bounds(Vector3.zero, Vector3.one * 2.4f);
            smr.sharedMaterials = _materials;

            // as a glTF comes in: then turned and scaled into the game's character space (spec §4.2's alignment)
            root.transform.localRotation = Alignment;
            root.transform.localScale = Vector3.one * UnitsPerMetre;
            var inst = new ClassicLibrary.Instance(root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0));
            return inst;
        }

        private static Mesh? _mesh;
        private static Material[]? _materials;

        /// <summary>A fresh copy of the stand-in's mesh in its own space (lane B174's winding test; the caller destroys it).</summary>
        internal static Mesh MeshForCheck() => BuildMesh(Bones());

        /// <summary>The stand-in's skinned mesh in its own (glTF-like) space: capsule limbs, a head and a ponytail.</summary>
        private static Mesh BuildMesh(List<BoneDef> defs)
        {
            int B(string name) { for (int i = 0; i < defs.Count; i++) if (defs[i].Name == name) return i; throw new ArgumentException(name); }
            Vector3 P(string name) => defs[B(name)].At;
            var body = new Parts();
            var skin = new Parts();
            body.Tube(P("Hips") + new Vector3(0, -0.06f, 0), P("Spine"), 0.13f, 0.125f, B("Hips"), B("Spine"));
            body.Tube(P("Spine"), P("Chest"), 0.125f, 0.14f, B("Spine"), B("Chest"));
            body.Tube(P("Chest"), P("Neck") + new Vector3(0, -0.03f, 0), 0.145f, 0.08f, B("Chest"), B("Chest"));
            skin.Tube(P("Neck") + new Vector3(0, -0.03f, 0), P("Head"), 0.05f, 0.05f, B("Neck"), B("Neck"));
            foreach (var s in new[] { "Left", "Right" })
            {
                body.Tube(P(s + "Shoulder"), P(s + "UpperArm"), 0.055f, 0.06f, B(s + "Shoulder"), B(s + "Shoulder"));
                body.Tube(P(s + "UpperArm"), P(s + "LowerArm"), 0.055f, 0.045f, B(s + "UpperArm"), B(s + "LowerArm"));
                skin.Tube(P(s + "LowerArm"), P(s + "Hand"), 0.042f, 0.032f, B(s + "LowerArm"), B(s + "Hand"));
                skin.Tube(P(s + "Hand"), P(s + "Fingers"), 0.036f, 0.022f, B(s + "Hand"), B(s + "Hand"));
                body.Tube(P(s + "UpperLeg") + new Vector3(0, 0.04f, 0), P(s + "LowerLeg"), 0.08f, 0.058f, B(s + "UpperLeg"), B(s + "LowerLeg"));
                body.Tube(P(s + "LowerLeg"), P(s + "Foot"), 0.058f, 0.042f, B(s + "LowerLeg"), B(s + "Foot"));
                body.Tube(P(s + "Foot") + new Vector3(0, -0.03f, -0.04f), P(s + "ToeEnd"), 0.048f, 0.03f, B(s + "Foot"), B(s + "Toes"));
            }
            skin.Sphere(P("Head") + new Vector3(0, 0.085f, 0.01f), new Vector3(0.095f, 0.115f, 0.105f), B("Head"), 18, 12);
            skin.Sphere(P("Jaw") + new Vector3(0, -0.03f, 0.03f), new Vector3(0.06f, 0.04f, 0.06f), B("Jaw"), 12, 8);
            body.Sphere(P("Head") + new Vector3(0, 0.12f, -0.01f), new Vector3(0.102f, 0.085f, 0.112f), B("Head"), 18, 8);
            body.Tube(P("Tail_1"), P("Tail_2"), 0.035f, 0.032f, B("Tail_1"), B("Tail_2"));
            body.Tube(P("Tail_2"), P("Tail_3"), 0.032f, 0.025f, B("Tail_2"), B("Tail_3"));
            body.Tube(P("Tail_3"), P("Tail_End"), 0.025f, 0.008f, B("Tail_3"), B("Tail_3"));
            return Parts.Mesh(body, skin);
        }

        /// <summary>The model's space (facing +z) to the game's character space (facing -z): half a turn about y.</summary>
        public static readonly Quaternion Alignment = Quaternion.Euler(0f, 180f, 0f);

        private static Material Material(Color colour)
        {
            var shader = Resources.Load<Shader>("ClassicCharacter");
            if (shader == null) throw new InvalidOperationException("Missing classic shader: Character");
            var m = new Material(shader) { name = "StandIn" };
            m.SetVector("_MaterialColour", new Vector4(colour.r, colour.g, colour.b, 1f));
            m.SetVector("_VertexColour", Vector4.one);
            m.SetFloat("_AlphaThreshold", 0f);
            m.SetFloat(ClassicMaterials.CardCoreCutId, ClassicMaterials.CardCoreDisabled);
            m.SetShaderPassEnabled(ClassicMaterials.CardCorePassName, false);
            return m;
        }

        /// <summary>The canonical person bone each of <paramref name="bones"/> is named for (null: a helper).</summary>
        public static string?[] CanonicalNames(IReadOnlyList<Transform> bones)
        {
            var names = new string?[bones.Count];
            for (int i = 0; i < bones.Count; i++)
                names[i] = bones[i] != null && CanonicalRig.IsBone(RigKind.Person, bones[i].name) ? bones[i].name : null;
            return names;
        }

        // ---- the dev switch ----

        private static string[]? _models;
        private static bool _all;

        /// <summary>
        /// <c>--anim-standin=&lt;model&gt;[,&lt;model&gt;...]</c> or <c>all</c>: those game models are shown as the stand-in,
        /// in either look (no menu row yet).
        /// </summary>
        public static bool Wants(string gameModel)
        {
            Load();
            if (gameModel.Length == 0) return false;
            if (_all) return gameModel.StartsWith("c", StringComparison.OrdinalIgnoreCase) || gameModel.StartsWith("n", StringComparison.OrdinalIgnoreCase);
            foreach (var m in _models) if (string.Equals(m.Trim(), gameModel, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Whether the switch names any model (review: held props then go to the stand-in's hands).</summary>
        public static bool Active { get { Load(); return _all || _models!.Length > 0; } }

        private static void Load()
        {
            if (_models != null) return;
            var arg = GameSettings.Arg("anim-standin") ?? "";
            _all = string.Equals(arg, "all", StringComparison.OrdinalIgnoreCase);
            _models = arg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary><c>--anim-standin-hips=height</c>: the Hips scaled by total height instead of leg length (the §8 comparison).</summary>
        public static HipsScaling HipsMode =>
            string.Equals(GameSettings.Arg("anim-standin-hips"), "height", StringComparison.OrdinalIgnoreCase) ? HipsScaling.Height : HipsScaling.LegLength;

        internal static void SetForTest(string? arg)
        {
            _models = arg == null ? null : arg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            _all = string.Equals(arg, "all", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Skinned geometry being made: positions, normals, two bones a vertex, triangles.</summary>
        private sealed class Parts
        {
            public readonly List<Vector3> V = new List<Vector3>(), N = new List<Vector3>();
            public readonly List<BoneWeight> W = new List<BoneWeight>();
            public readonly List<int> I = new List<int>();

            private void Vertex(Vector3 v, Vector3 n, int b0, int b1, float w1)
            {
                V.Add(v); N.Add(n.normalized);
                W.Add(new BoneWeight { boneIndex0 = b0, weight0 = 1f - w1, boneIndex1 = b1, weight1 = w1 });
            }

            /// <summary>A tube from a to b, its weight going from bone ba to bb over the last third.</summary>
            public void Tube(Vector3 a, Vector3 b, float ra, float rb, int ba, int bb, int sides = 12, int rings = 6)
            {
                var axis = (b - a).normalized;
                var side = Mathf.Abs(Vector3.Dot(axis, Vector3.forward)) > 0.9f ? Vector3.right : Vector3.forward;
                var u = Vector3.Cross(axis, side).normalized;
                var w = Vector3.Cross(axis, u).normalized;
                int start = V.Count;
                for (int r = 0; r <= rings; r++)
                {
                    float t = r / (float)rings;
                    var c = Vector3.Lerp(a, b, t);
                    float rad = Mathf.Lerp(ra, rb, t);
                    float wb = ba == bb ? 0 : Mathf.Clamp01((t - 0.66f) / 0.34f) * 0.5f;
                    for (int s = 0; s <= sides; s++)
                    {
                        float ang = s / (float)sides * Mathf.PI * 2f;
                        var dir = u * Mathf.Cos(ang) + w * Mathf.Sin(ang);
                        Vertex(c + dir * rad, dir, ba, bb, wb);
                    }
                }
                for (int r = 0; r < rings; r++)
                    for (int s = 0; s < sides; s++)
                    {
                        int i0 = start + r * (sides + 1) + s, i1 = i0 + 1, i2 = i0 + sides + 1, i3 = i2 + 1;
                        I.Add(i0); I.Add(i1); I.Add(i2); I.Add(i1); I.Add(i3); I.Add(i2);
                    }
                // lane B174: both ends closed (a fan facing out along the axis), so no limb end shows a hole into its
                // inside and every tube is a closed solid
                Cap(a, -axis, u, w, ra, ba, ba, 0, sides, reverse: true);
                Cap(b, axis, u, w, rb, ba, bb, EndWeight(ba, bb), sides, reverse: false);
            }

            /// <summary>The far ring's weight on bone bb (the tube's blend reaches half at its end).</summary>
            private static float EndWeight(int ba, int bb) => ba == bb ? 0 : 0.5f;

            /// <summary>A flat disc closing a tube end at c, facing <paramref name="normal"/>.</summary>
            private void Cap(Vector3 c, Vector3 normal, Vector3 u, Vector3 w, float radius, int b0, int b1, float w1, int sides, bool reverse)
            {
                int centre = V.Count;
                Vertex(c, normal, b0, b1, w1);
                for (int s = 0; s <= sides; s++)
                {
                    float ang = s / (float)sides * Mathf.PI * 2f;
                    Vertex(c + (u * Mathf.Cos(ang) + w * Mathf.Sin(ang)) * radius, normal, b0, b1, w1);
                }
                for (int s = 0; s < sides; s++)
                {
                    int r0 = centre + 1 + s, r1 = r0 + 1;
                    if (reverse) { I.Add(centre); I.Add(r1); I.Add(r0); }
                    else { I.Add(centre); I.Add(r0); I.Add(r1); }
                }
            }

            /// <summary>An ellipsoid around c on one bone.</summary>
            public void Sphere(Vector3 c, Vector3 r, int bone, int sides, int rings)
            {
                int start = V.Count;
                for (int i = 0; i <= rings; i++)
                {
                    float phi = i / (float)rings * Mathf.PI;
                    for (int s = 0; s <= sides; s++)
                    {
                        float th = s / (float)sides * Mathf.PI * 2f;
                        var n = new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th));
                        Vertex(c + Vector3.Scale(n, r), n, bone, bone, 0);
                    }
                }
                // lane B174 (owner bug 2026-12-09, hollow heads): wound outward like the tubes. It was (i0, i2, i1), front
                // faces inward, so the default Cull Back drew only the far inside wall.
                for (int i = 0; i < rings; i++)
                    for (int s = 0; s < sides; s++)
                    {
                        int i0 = start + i * (sides + 1) + s, i1 = i0 + 1, i2 = i0 + sides + 1, i3 = i2 + 1;
                        I.Add(i0); I.Add(i1); I.Add(i2); I.Add(i1); I.Add(i3); I.Add(i2);
                    }
            }

            /// <summary>One mesh of the given parts, a submesh each.</summary>
            public static Mesh Mesh(params Parts[] parts)
            {
                var mesh = new Mesh { name = "StandInHumanoid" };
                var v = new List<Vector3>(); var n = new List<Vector3>(); var w = new List<BoneWeight>();
                var subs = new List<int[]>();
                foreach (var p in parts)
                {
                    int o = v.Count;
                    v.AddRange(p.V); n.AddRange(p.N); w.AddRange(p.W);
                    var idx = new int[p.I.Count];
                    for (int i = 0; i < idx.Length; i++) idx[i] = p.I[i] + o;
                    subs.Add(idx);
                }
                mesh.SetVertices(v);
                mesh.SetNormals(n);
                mesh.boneWeights = w.ToArray();
                mesh.subMeshCount = subs.Count;
                for (int i = 0; i < subs.Count; i++) mesh.SetTriangles(subs[i], i);
                mesh.RecalculateBounds();
                return mesh;
            }
        }
    }
}
