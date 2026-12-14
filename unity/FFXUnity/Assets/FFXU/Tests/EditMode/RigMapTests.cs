// FFXU (lane B166, anim-rig-seam): the rig maps, the seam's classic side against today's readers, the named side.
// Synthetic maps and skeletons only; the census over real maps runs when FFXU_RIG_CENSUS_DIR names a cache's chr folder.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public class RigMapTests
    {
        [TearDown]
        public void TearDown()
        {
            RigMaps.ResetForTest();
            RigSeam.SetIdentityForTest(null);
        }

        // ---- a FORMAT 2 map, written as the importer writes it ----

        private static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static string V(Vector3 v) => $"[{F(v.x)},{F(v.y)},{F(v.z)}]";
        private static string Q(Quaternion q) => $"[{F(q.x)},{F(q.y)},{F(q.z)},{F(q.w)}]";

        /// <summary>A person map over <paramref name="boneCount"/> elements: element i of <paramref name="bones"/> names
        /// bone i; sockets and chains as given. Rest poses are identity rotations at small offsets.</summary>
        internal static string PersonJson(string model, int boneCount, IReadOnlyList<(string Name, int Element)> bones,
            IReadOnlyList<(string Name, int Element, Vector3 Offset)> sockets, IReadOnlyList<(string Name, int[] Elements)> chains,
            int format = RigMap.Format, string kind = "person")
        {
            var sb = new StringBuilder();
            sb.Append("{\"format\":").Append(format).Append(",\"model\":\"").Append(model).Append("\",\"kind\":\"").Append(kind)
              .Append("\",\"source\":\"labelled\",\"inherited_from\":\"\",\"bone_count\":").Append(boneCount)
              .Append(",\"alignment\":{\"rotation\":[0,0,1,0],\"y_down\":true,\"mirror_x\":true,\"space\":\"game\",")
              .Append("\"height\":15.4,\"feet_y\":-0.4,\"hips_height\":10.8},\"bones\":[");
            for (int i = 0; i < bones.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":\"").Append(bones[i].Name).Append("\",\"element\":").Append(bones[i].Element)
                  .Append(",\"rest_position\":").Append(V(new Vector3(0, -i, 0))).Append(",\"rest_rotation\":").Append(Q(Quaternion.identity)).Append('}');
            }
            sb.Append("],\"chains\":[");
            for (int i = 0; i < chains.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":\"").Append(chains[i].Name).Append("\",\"elements\":[").Append(string.Join(",", chains[i].Elements))
                  .Append("],\"joints\":[");
                for (int k = 0; k < chains[i].Elements.Length; k++)
                {
                    if (k > 0) sb.Append(',');
                    sb.Append("{\"element\":").Append(chains[i].Elements[k]).Append(",\"rest_position\":[0,0,0],\"rest_rotation\":[0,0,0,1]}");
                }
                sb.Append("]}");
            }
            sb.Append("],\"sockets\":[");
            for (int i = 0; i < sockets.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":\"").Append(sockets[i].Name).Append("\",\"point\":").Append(i).Append(",\"kind\":1,\"element\":")
                  .Append(sockets[i].Element).Append(",\"offset\":").Append(V(sockets[i].Offset)).Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static readonly string[] PersonNames = CanonicalRig.PersonRequired;

        /// <summary>A full person map on elements 0..16 (the required bones, in order), with sockets on them.</summary>
        internal static string FullPerson(string model, int boneCount = 40, int weaponElement = 30)
        {
            var bones = new List<(string, int)>();
            for (int i = 0; i < PersonNames.Length; i++) bones.Add((PersonNames[i], i));
            var sockets = new List<(string, int, Vector3)>
            {
                (CanonicalRig.SocketHead, 4, new Vector3(0, -0.5f, 0)),
                (CanonicalRig.SocketHips, 0, Vector3.zero),
                (CanonicalRig.HandR, 10, Vector3.zero),
                (CanonicalRig.WeaponR, weaponElement, Vector3.zero),
                (CanonicalRig.FootL, 13, Vector3.zero),
                (CanonicalRig.FootR, 16, Vector3.zero),
            };
            var chains = new List<(string, int[])> { (CanonicalRig.EyelidL, new[] { 20 }), (CanonicalRig.EyelidR, new[] { 21 }) };
            return PersonJson(model, boneCount, bones, sockets, chains);
        }

        /// <summary>For the blink test: a map whose only use is the two eyelid chains.</summary>
        internal static RigMap EyelidMap(string model, int left, int right)
        {
            var bones = new List<(string, int)>();
            for (int i = 0; i < PersonNames.Length; i++) bones.Add((PersonNames[i], i));
            int count = Math.Max(Math.Max(left, right) + 1, PersonNames.Length);
            var json = PersonJson(model, count, bones, Array.Empty<(string, int, Vector3)>(),
                new List<(string, int[])> { (CanonicalRig.EyelidL, new[] { left }), (CanonicalRig.EyelidR, new[] { right }) });
            var map = RigMap.Parse(json, out var error);
            Assert.IsNotNull(map, error);
            return map!;
        }

        // ---- parse and checks ----

        [Test]
        public void ParsesAFormat2PersonMapWithItsBonesChainsAndSockets()
        {
            var map = RigMap.Parse(FullPerson("c900"), out var error);
            Assert.IsNotNull(map, error);
            Assert.AreEqual(RigKind.Person, map!.Kind);
            Assert.AreEqual("c900", map.Model);
            Assert.AreEqual(40, map.BoneCount);
            Assert.AreEqual(10.8f, map.HipsHeight, 1e-5f);
            Assert.IsTrue(map.TryBone(CanonicalRig.Head, out var head));
            Assert.AreEqual(4, head.Element);
            Assert.AreEqual(new[] { 21 }, map.ChainElements(CanonicalRig.EyelidR));
            Assert.AreEqual(CanonicalRig.WeaponR, map.SocketOn(30), "the weapon point first, as the game binds props to it");
            Assert.AreEqual(CanonicalRig.HandR, map.SocketOn(10));
            Assert.AreEqual(CanonicalRig.SocketHead, RigSeam.NameOn(map, 4), "a socket on the element before the bone");
            Assert.AreEqual(CanonicalRig.Spine, RigSeam.NameOn(map, 1), "a bone when no socket hangs there");
            Assert.AreEqual("", RigSeam.NameOn(map, 35));
        }

        [Test]
        public void RefusesMapsThatFailTheirChecks()
        {
            Assert.IsNull(RigMap.Parse(FullPerson("c900").Replace($"\"format\":{RigMap.Format}", "\"format\":1"), out var e1));
            StringAssert.Contains("format 1", e1);
            Assert.IsNull(RigMap.Parse("{not json", out _));
            // an element outside the skeleton
            Assert.IsNull(RigMap.Parse(FullPerson("c900", boneCount: 20, weaponElement: 30), out var e2));
            StringAssert.Contains("outside", e2);
            // a person without its left hand
            var bones = new List<(string, int)>();
            for (int i = 0; i < PersonNames.Length; i++) if (PersonNames[i] != CanonicalRig.LeftHand) bones.Add((PersonNames[i], i));
            Assert.IsNull(RigMap.Parse(PersonJson("c900", 40, bones, Array.Empty<(string, int, Vector3)>(), Array.Empty<(string, int[])>()), out var e3));
            StringAssert.Contains("LeftHand", e3);
            // a creature name on a person, and a socket that is not one
            var wrong = new List<(string, int)>(bones) { (CanonicalRig.LeftHand, 7), ("Limb.L0.0", 30) };
            Assert.IsNull(RigMap.Parse(PersonJson("c900", 40, wrong, Array.Empty<(string, int, Vector3)>(), Array.Empty<(string, int[])>()), out _));
            Assert.IsNull(RigMap.Parse(FullPerson("c900").Replace("\"Weapon.R\"", "\"Sword\""), out _));
            // a creature may name limbs; a prop only its root
            var creature = new List<(string, int)> { ("Root", 0), ("Hips", 1), ("Head", 2), ("Limb.L0.0", 3) };
            Assert.IsNotNull(RigMap.Parse(PersonJson("m900", 8, creature, Array.Empty<(string, int, Vector3)>(),
                new List<(string, int[])> { ("Tail", new[] { 5, 6 }) }, kind: "creature"), out var e4), e4);
            Assert.IsNull(RigMap.Parse(PersonJson("w900", 4, new List<(string, int)> { ("Root", 0), ("Head", 1) },
                Array.Empty<(string, int, Vector3)>(), Array.Empty<(string, int[])>(), kind: "prop"), out _));
        }

        [Test]
        public void ConvertsGameSpaceByMirrorXAndHalfATurnAboutZ()
        {
            // the map's stated rule: unity = K * S * game, S = diag(-1, 1, 1), K = Euler(0, 0, 180)
            var k = Matrix4x4.Rotate(Quaternion.Euler(0, 0, 180));
            var s = Matrix4x4.Scale(new Vector3(-1, 1, 1));
            var p = new Vector3(0.85f, -0.9f, 0.3f);
            var expected = (k * s).MultiplyPoint3x4(p);
            Assert.That(Vector3.Distance(RigMap.UnityPosition(p), expected), Is.LessThan(1e-6f));
            var r = Quaternion.Euler(20, -35, 60);
            var m = k * s * Matrix4x4.Rotate(r) * s;
            Assert.That(Quaternion.Angle(RigMap.UnityRotation(r), m.rotation), Is.LessThan(1e-3f));
            // the global-rotation retarget: a shown rest equal to the game's gives the game's turn back
            var g = Quaternion.Euler(10, 20, 30);
            Assert.That(Quaternion.Angle(RigRetarget.GlobalRotation(g, r, r), g), Is.LessThan(1e-3f));
        }

        [Test]
        public void AModelWithoutAMapKeepsItsClassicPathAndIsLoggedOnce()
        {
            var dir = Path.Combine(Path.GetTempPath(), "ffxu-rig-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var glb = Path.Combine(dir, "c900.glb");
                File.WriteAllBytes(glb, new byte[] { 0 });
                UnityEngine.TestTools.LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("c900 keeps its classic path"));
                Assert.IsNull(RigMaps.For("c900", glb));
                Assert.IsNull(RigMaps.For("c900", glb), "asked again: no second warning");
                Assert.IsNull(RigMaps.For("c901", null), "not imported yet: asked again later, no warning");
                File.WriteAllText(Path.Combine(dir, "c902.rig.json"), FullPerson("c902"));
                Assert.IsNotNull(RigMaps.For("c902", Path.Combine(dir, "c902.glb")));
            }
            finally { Directory.Delete(dir, true); }
        }

        // ---- the classic side returns today's numbers, bit-equal, for every moved reader ----

        private static (ClassicLibrary.Instance Inst, GameObject Root) Skinned(params string[] names)
        {
            var rootGo = new GameObject("rig-seam");
            var mesh = new Mesh();
            var list = new List<Transform>();
            Transform parent = rootGo.transform;
            foreach (var name in names)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent, false);
                t.localPosition = new Vector3(0.1f * list.Count, 1f, -0.05f * list.Count);
                t.localRotation = Quaternion.Euler(3 * list.Count, -7 * list.Count, 2);
                list.Add(t);
                parent = t;
            }
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = list.ToArray();
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, mesh, default, 0, 0));
            return (inst, rootGo);
        }

        private static float[] Game(Vector3 p, Quaternion r)
        {
            var m = Matrix4x4.TRS(p, r, Vector3.one);
            return new[] { m.m00, m.m10, m.m20, 0f, m.m01, m.m11, m.m21, 0f, m.m02, m.m12, m.m22, 0f, m.m03, m.m13, m.m23, 1f };
        }

        private static Actor ActorWith(int elements, float t)
        {
            var a = new Actor { Slot = 3, Id = 7, Model = "c900", Drawn = true, Alpha = 1f };
            var w = Matrix4x4.TRS(new Vector3(4, 0, -2 + t), Quaternion.Euler(0, 30 + 10 * t, 0), Vector3.one * .001f);
            a.World = new[] { w.m00, w.m10, w.m20, 0f, w.m01, w.m11, w.m21, 0f, w.m02, w.m12, w.m22, 0f, w.m03, w.m13, w.m23, 1f };
            for (int i = 0; i < elements; i++)
                a.Bones.Add(new Bone { Matrix = Game(new Vector3(0.3f * i, -2f * i - t, 0.1f * i), Quaternion.Euler(5 * i + t, 11 * i, -3 * i)) });
            return a;
        }

        [Test]
        public void ClassicSeamReturnsTodaysNumbersBitEqual()
        {
            var (inst, rootGo) = Skinned("SkeletonNode_0", "SkeletonNode_1", "Helper", "SkeletonNode_3");
            try
            {
                var view = new ClassicRigView(rootGo) { Instance = inst, Bones = new StateView3D.BoneDriver(inst) };
                IRigView seam = view;
                Assert.IsFalse(seam.Mapped);
                Assert.IsNull(seam.GameMap);
                Assert.IsNull(seam.Bone(CanonicalRig.Head), "classic names nothing: every reader keeps its path");
                Assert.IsFalse(seam.SocketFrame(CanonicalRig.SocketHead, out _, out _));
                Assert.AreEqual(0, seam.ChainNodes(CanonicalRig.EyelidL, new List<Transform>()));

                // ragdoll grips and nearest bone: GameBonePose, blended as drawn
                var before = ActorWith(5, 0f);
                var now = ActorWith(5, 1f);
                for (int e = -1; e <= 5; e++)
                {
                    bool a = StateView3D.GameBonePose(now, before, .37f, e, out var p0, out var r0);
                    bool b = seam.GameElementPose(now, before, .37f, e, out var p1, out var r1);
                    Assert.AreEqual(a, b, $"element {e} posed");
                    Assert.IsTrue(p0 == p1 && r0 == r1 && p0.Equals(p1) && r0.Equals(r1), $"element {e}: bit-equal");
                }

                // the driven bones (ground shadows' sampling): the same list as StateView3D.Skeleton's BoneDriver.List
                var bones0 = new List<Transform>(); var parents0 = new List<int>(); var el0 = new List<int>(); var rests0 = new List<Matrix4x4>();
                view.Bones!.List(bones0, parents0, el0, rests0);
                var bones1 = new List<Transform>(); var parents1 = new List<int>(); var el1 = new List<int>(); var rests1 = new List<Matrix4x4>();
                Assert.IsTrue(seam.Skeleton(bones1, parents1, el1, rests1));
                CollectionAssert.AreEqual(bones0, bones1);
                CollectionAssert.AreEqual(parents0, parents1);
                CollectionAssert.AreEqual(el0, el1);
                CollectionAssert.AreEqual(rests0, rests1);

                // the camera's size and eye: which elements the skin follows (the rule that was CameraModes.SkinnedElements)
                var used = seam.SkinnedElements(5);
                Assert.IsNotNull(used);
                CollectionAssert.AreEqual(new[] { true, true, false, true, false }, used, "Helper has no element; 4 is not skinned");
                var skins = new List<SkinnedMeshRenderer>();
                Assert.AreEqual(1, seam.SkinnedRenderers(skins));

                // without an instance the seam says no model, as StateView3D.Skeleton did
                var empty = new ClassicRigView(rootGo);
                Assert.IsFalse(((IRigView)empty).Skeleton(bones1, parents1, el1, rests1));
            }
            finally { Object.DestroyImmediate(rootGo); }
        }

        /// <summary>
        /// Review of B166: the camera's skinned-element rule exactly as it was before the seam (CameraModes.SkinnedElements
        /// over StateView3D.TryResolveSnapshotElement, d06facf2), copied here so the seam is compared with the old code and
        /// not with itself.
        /// </summary>
        private static bool[]? PreSeamSkinnedElements(GameObject root, StateView3D.BoneDriver? bones, int count)
        {
            var skins = new List<SkinnedMeshRenderer>();
            root.GetComponentsInChildren(true, skins);
            var used = new bool[count];
            int found = 0;
            foreach (var skin in skins)
                foreach (var t in skin.bones)
                {
                    int e = -1;
                    bool ok;
                    if (t != null && bones != null && bones.TryMappedElement(t, out e)) ok = e >= 0;
                    else
                    {
                        const string prefix = "SkeletonNode_";
                        ok = t != null && t.name.StartsWith(prefix, StringComparison.Ordinal)
                            && int.TryParse(t.name.AsSpan(prefix.Length), out e);
                    }
                    if (ok && e >= 0 && e < used.Length && !used[e]) { used[e] = true; found++; }
                }
            return found == 0 ? null : used;
        }

        [Test]
        public void ClassicSeamMatchesThePreSeamReadersOnASwappedDriver()
        {
            // a high-detail model's skeleton retargeted onto the game's: its nodes 0..4 pose the game's 7, 3, (none), 9, 2
            var (inst, rootGo) = Skinned("SkeletonNode_0", "SkeletonNode_1", "SkeletonNode_2", "SkeletonNode_3", "SkeletonNode_4");
            try
            {
                var retarget = new FFXU.Runtime.Looks.ModelDetail.SkeletonRetargetMap("c900", "c901");
                retarget.HighToLowElement[0] = 7;
                retarget.HighToLowElement[1] = 3;
                retarget.HighToLowElement[3] = 9;
                retarget.HighToLowElement[4] = 2;
                var driver = new StateView3D.BoneDriver(inst, retarget);
                var view = new ClassicRigView(rootGo) { Instance = inst, Bones = driver };
                IRigView seam = view;

                // camera size and eye: the elements the drawn skin follows are the retargeted ones, as before the seam
                var used = seam.SkinnedElements(12);
                CollectionAssert.AreEqual(PreSeamSkinnedElements(rootGo, driver, 12), used);
                CollectionAssert.AreEqual(
                    new[] { false, false, true, true, false, false, false, true, false, true, false, false }, used,
                    "the game's 2, 3, 7, 9 (not the node names 0..4; node 2 poses nothing)");

                // ground shadows: the same driven bones and elements as BoneDriver.List gives StateView3D.Skeleton
                var b0 = new List<Transform>(); var p0 = new List<int>(); var e0 = new List<int>(); var r0 = new List<Matrix4x4>();
                driver.List(b0, p0, e0, r0);
                var b1 = new List<Transform>(); var p1 = new List<int>(); var e1 = new List<int>(); var r1 = new List<Matrix4x4>();
                Assert.IsTrue(seam.Skeleton(b1, p1, e1, r1));
                CollectionAssert.AreEqual(b0, b1);
                CollectionAssert.AreEqual(e0, e1);
                CollectionAssert.AreEqual(new[] { 7, 3, -1, 9, 2 }, e1, "the retargeted elements, in skin order");

                // ragdoll grips: the game's own element, never the retargeted one, at GameRoot · half turn · its matrix
                var a = new Actor { Slot = 3, Id = 7, Model = "c900", Drawn = true, Alpha = 1f };
                a.World = Game(new Vector3(4, 0, -2), Quaternion.Euler(0, 30, 0));
                for (int i = 0; i < 10; i++) a.Bones.Add(new Bone { Matrix = Game(new Vector3(0.3f * i, -2f * i, 0.1f * i), Quaternion.Euler(5 * i, 11 * i, -3 * i)) });
                Assert.IsTrue(seam.GameElementPose(a, null, 1f, 3, out var at, out _));
                var m = a.Bones[3].Matrix;
                var expected = StateView3D.GameRoot(a).MultiplyPoint3x4(Quaternion.Euler(0, 0, 180) * new Vector3(-m[12], m[13], m[14]));
                Assert.That(Vector3.Distance(at, expected), Is.LessThan(1e-4f), "element 3 where the game has it");
                Assert.IsTrue(seam.GameElementPose(a, null, 1f, 9, out var at9, out _));
                Assert.That(Vector3.Distance(at9, at), Is.GreaterThan(1e-2f), "element 9 is not element 3");
                Assert.IsFalse(seam.GameElementPose(a, null, 1f, 10, out _, out _), "outside the skeleton");
            }
            finally { Object.DestroyImmediate(rootGo); }
        }

        [Test]
        public void AGripOnAnOffsetSocketKeepsTheGamesPlaceUnderIdentity()
        {
            // the identity seam: the shown model is the game's, its hand node posed where the game has element 10; the game
            // binds the prop to element 10, whose map names Hand.R with a socket offset
            var names = new List<string>();
            for (int i = 0; i < 22; i++) names.Add("SkeletonNode_" + i);
            var (inst, rootGo) = Skinned(names.ToArray());
            try
            {
                var bones = new List<(string, int)>();
                for (int i = 0; i < PersonNames.Length; i++) bones.Add((PersonNames[i], i));
                var offset = new Vector3(0.25f, -0.4f, 0.15f);
                var json = PersonJson("c900", 40, bones,
                    new List<(string, int, Vector3)> { (CanonicalRig.HandR, 10, offset) }, Array.Empty<(string, int[])>());
                var map = RigMap.Parse(json, out var error);
                Assert.IsNotNull(map, error);
                var classic = new ClassicRigView(rootGo) { Instance = inst, Bones = new StateView3D.BoneDriver(inst) };
                var view = RigMappedView.Create(classic, map!, map!, rootGo.transform)!;

                var holder = ActorWith(40, 0.6f);
                Assert.IsTrue(StateView3D.GameBonePose(holder, null, 1f, 10, out var handAt, out var handTurn));
                var hand = rootGo.transform.Find(string.Join("/", names.GetRange(0, 11)))!;
                hand.SetPositionAndRotation(handAt, handTurn);

                var rootAt = handAt + handTurn * new Vector3(0.1f, 0.7f, -0.2f);
                var rootTurn = handTurn * Quaternion.Euler(15, -40, 5);
                Assert.IsTrue(view.ElementFrame(holder, null, 1f, 10, out var shown));
                StateView3D.CarryGrip(handAt, handTurn, shown, rootAt, rootTurn, out var at, out var turn);
                Assert.That(Vector3.Distance(at, rootAt), Is.LessThan(1e-4f), "identity puts the prop where the game has it");
                Assert.That(Quaternion.Angle(turn, rootTurn), Is.LessThan(0.05f));

                // the socket's own frame is the element moved by the offset: a grip carried on it would move the prop
                Assert.IsTrue(((IRigView)view).SocketFrame(CanonicalRig.HandR, out var sAt, out var sTurn));
                StateView3D.CarryGrip(handAt, handTurn, Matrix4x4.TRS(sAt, sTurn, Vector3.one), rootAt, rootTurn, out var wrong, out _);
                Assert.That(Vector3.Distance(wrong, rootAt), Is.EqualTo(offset.magnitude).Within(1e-3f),
                    "the socket frame differs by the offset (the bug the element frame fixes)");
            }
            finally { Object.DestroyImmediate(rootGo); }
        }

        [Test]
        public void ShadowFeetSkipAnUnposedSocketNode()
        {
            // Foot.L hangs on element 30, an attach point no skin follows (never posed); Foot.R on element 16, a skin joint
            var names = new List<string>();
            for (int i = 0; i < 22; i++) names.Add("SkeletonNode_" + i);
            var (inst, rootGo) = Skinned(names.ToArray());
            var attach = new GameObject("SkeletonNode_30").transform;
            attach.SetParent(rootGo.transform.Find(string.Join("/", names.GetRange(0, 14))), false);
            try
            {
                var bones = new List<(string, int)>();
                for (int i = 0; i < PersonNames.Length; i++) bones.Add((PersonNames[i], i));
                var json = PersonJson("c900", 40, bones, new List<(string, int, Vector3)>
                    { (CanonicalRig.FootL, 30, Vector3.zero), (CanonicalRig.FootR, 16, Vector3.zero) }, Array.Empty<(string, int[])>());
                var map = RigMap.Parse(json, out var error)!;
                Assert.IsNotNull(map, error);
                var classic = new ClassicRigView(rootGo) { Instance = inst, Bones = new StateView3D.BoneDriver(inst) };
                var view = RigMappedView.Create(classic, map, map, rootGo.transform)!;
                Assert.AreSame(attach, view.Node(30), "the attach node exists");
                var footL = FFXU.Runtime.Looks.GroundShadowView.Named(view, CanonicalRig.FootL, CanonicalRig.LeftFoot);
                Assert.AreSame(view.Bone(CanonicalRig.LeftFoot), footL, "an unposed socket node gives way to the posed bone");
                Assert.AreNotSame(attach, footL);
                var footR = FFXU.Runtime.Looks.GroundShadowView.Named(view, CanonicalRig.FootR, CanonicalRig.RightFoot);
                Assert.AreEqual("SkeletonNode_16", footR!.name, "a posed socket node is the foot");
                // classic names nothing: the height-band pick runs
                Assert.IsNull(FFXU.Runtime.Looks.GroundShadowView.Named(classic, CanonicalRig.FootL, CanonicalRig.LeftFoot));
            }
            finally { Object.DestroyImmediate(rootGo); }
        }

        // ---- the named side (a replacement, or --rig-seam=identity) ----

        [Test]
        public void MappedViewFindsBonesSocketsAndChainsByName()
        {
            var names = new List<string>();
            for (int i = 0; i < 22; i++) names.Add("SkeletonNode_" + i);
            var (inst, rootGo) = Skinned(names.ToArray());
            var weapon = new GameObject("SkeletonNode_30").transform; // an attach point no skin follows
            weapon.SetParent(rootGo.transform.Find("SkeletonNode_0/SkeletonNode_1/SkeletonNode_2/SkeletonNode_3/SkeletonNode_4/SkeletonNode_5"
                + "/SkeletonNode_6/SkeletonNode_7/SkeletonNode_8/SkeletonNode_9/SkeletonNode_10"), false);
            weapon.localPosition = new Vector3(0, 0.4f, 0);
            try
            {
                var classic = new ClassicRigView(rootGo) { Instance = inst, Bones = new StateView3D.BoneDriver(inst) };
                var map = RigMap.Parse(FullPerson("c900"), out var error)!;
                Assert.IsNotNull(map, error);
                var view = RigMappedView.Create(classic, map, map, rootGo.transform);
                Assert.IsNotNull(view);
                IRigView seam = view!;
                Assert.IsTrue(seam.Mapped);
                Assert.AreEqual("SkeletonNode_4", seam.Bone(CanonicalRig.Head)!.name);
                Assert.AreEqual("SkeletonNode_13", seam.Bone(CanonicalRig.LeftFoot)!.name);
                var lids = new List<Transform>();
                Assert.AreEqual(1, seam.ChainNodes(CanonicalRig.EyelidR, lids));
                Assert.AreEqual("SkeletonNode_21", lids[0].name);

                // a socket: its element's node, moved by its offset in that node's (mirrored) frame
                Assert.IsTrue(seam.SocketFrame(CanonicalRig.SocketHead, out var headAt, out var headTurn));
                var headNode = seam.Bone(CanonicalRig.Head)!;
                Assert.That(Vector3.Distance(headAt, headNode.TransformPoint(new Vector3(0, -0.5f, 0))), Is.LessThan(1e-5f));
                Assert.That(Quaternion.Angle(headTurn, headNode.rotation), Is.LessThan(1e-3f));

                // a prop bound to a posed named element hangs from the shown model's node of that name (gd-ffx's AttachMap)
                var holder = ActorWith(40, 0f);
                var hand = seam.Bone(CanonicalRig.RightHand)!;
                Assert.IsTrue(view!.ElementFrame(holder, null, 1f, 10, out var frame));
                Assert.That(Vector3.Distance(frame.GetColumn(3), hand.position), Is.LessThan(1e-5f));
                // Weapon.R's node is an attach point no skin follows, so the driver never poses it (it would sit at rest
                // under the hand while the game swings the element): it rides its nearest named posed ancestor (Hand.R on
                // 10), at the game's relation to it in this pose
                Assert.IsTrue(view.ElementFrame(holder, null, 1f, 30, out var carried));
                Assert.IsTrue(StateView3D.GameBonePose(holder, null, 1f, 10, out var g10, out var r10));
                Assert.IsTrue(StateView3D.GameBonePose(holder, null, 1f, 30, out var g30, out var r30));
                var expected = Matrix4x4.TRS(hand.position, hand.rotation, Vector3.one)
                    * Matrix4x4.TRS(g10, r10, Vector3.one).inverse * Matrix4x4.TRS(g30, r30, Vector3.one);
                Assert.That(Vector3.Distance(carried.GetColumn(3), expected.GetColumn(3)), Is.LessThan(1e-4f));
                Assert.That(Vector3.Distance(carried.GetColumn(3), weapon.position), Is.GreaterThan(1e-3f), "not the rest node");
                Assert.IsFalse(seam.SocketFrame(CanonicalRig.WeaponR, out _, out _), "an unposed attach node is no socket frame");
                // a socket with an offset: the element's frame is the node's, not the node moved by the offset (a grip
                // measured against the game's element would count the offset twice)
                Assert.IsTrue(view.ElementFrame(holder, null, 1f, 4, out var headElement));
                Assert.That(Vector3.Distance(headElement.GetColumn(3), headNode.position), Is.LessThan(1e-5f));
                // an element nothing names is carried the same way
                Assert.IsTrue(view.ElementFrame(holder, null, 1f, 35, out var via));
                Assert.IsTrue(float.IsFinite(via.m03) && float.IsFinite(via.m13) && float.IsFinite(via.m23));
                // the game's elements stay the game's: ragdolls read the same numbers whatever is shown
                Assert.IsTrue(StateView3D.GameBonePose(holder, null, 1f, 7, out var g0, out var t0));
                Assert.IsTrue(seam.GameElementPose(holder, null, 1f, 7, out var g1, out var t1));
                Assert.IsTrue(g0.Equals(g1) && t0.Equals(t1));

                // a model none of whose map bones exist is refused (it keeps its classic path)
                var bare = new GameObject("bare");
                try { Assert.IsNull(RigMappedView.Create(classic, map, map, bare.transform)); }
                finally { Object.DestroyImmediate(bare); }
            }
            finally { Object.DestroyImmediate(rootGo); }
        }

        [Test]
        public void IdentitySeamIsOffUnlessAsked()
        {
            Assert.IsFalse(RigSeam.Identity, "no --rig-seam on the test command line");
            RigSeam.SetIdentityForTest(true);
            Assert.IsTrue(RigSeam.Identity);
        }

        // ---- the census (spec 2.4): every shipped map loads and passes its checks ----

        [Test]
        public void EveryShippedRigMapLoadsAndPassesItsChecks()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_RIG_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir)) Assert.Ignore("set FFXU_RIG_CENSUS_DIR to a cache's chr folder to count its rig maps");
            var files = Directory.Exists(dir) ? Directory.GetFiles(dir!, "*.rig.json") : Array.Empty<string>();
            if (files.Length == 0) Assert.Ignore($"no rig maps in {dir} (set FFXU_RIG_CENSUS_DIR to a cache's chr folder)");
            int person = 0, creature = 0, prop = 0, people = 0, eyelids = 0;
            var failures = new List<string>();
            foreach (var f in files)
            {
                var map = RigMap.Parse(File.ReadAllText(f), out var error);
                string name = Path.GetFileName(f);
                if (map == null) { failures.Add($"{name}: {error}"); continue; }
                if (!string.Equals(map.Model + ".rig.json", name, StringComparison.OrdinalIgnoreCase)) failures.Add($"{name}: names {map.Model}");
                switch (map.Kind) { case RigKind.Person: person++; break; case RigKind.Creature: creature++; break; default: prop++; break; }
                char c = char.ToLowerInvariant(map.Model[0]);
                if ((c == 'c' || c == 'n') && map.Kind == RigKind.Person) people++;
                if (map.ChainElements(CanonicalRig.EyelidL).Length > 0 || map.ChainElements(CanonicalRig.EyelidR).Length > 0) eyelids++;
            }
            TestContext.WriteLine($"rig census: {files.Length} maps, person {person}, creature {creature}, prop {prop}; "
                + $"party+NPC people {people}; eyelid chains on {eyelids}; failures {failures.Count}");
            Assert.IsEmpty(failures, string.Join("\n", failures));
            // spec 2.4: 856 models with a skeleton; party + NPC 259, every one a person (>= 250 labelled or inherited)
            if (files.Length >= 800)
            {
                Assert.AreEqual(856, files.Length, "models with a skeleton (spec 2.4)");
                Assert.AreEqual(259, people, "party + NPC models, every one a person (spec 2.4: 259)");
                Assert.AreEqual(856, person + creature + prop);
            }
            // every high-detail model that blinks has the eyelid chains its blink names
            foreach (var model in new[] { "c101", "c102", "c103", "c104", "c105", "c106", "c108" })
            {
                var path = Path.Combine(dir, model + ".rig.json");
                if (!File.Exists(path)) continue;
                var map = RigMap.Parse(File.ReadAllText(path), out _)!;
                foreach (var chain in FFXU.Runtime.Looks.ModelDetail.ProceduralBlink.Eyelids(model))
                    Assert.IsNotEmpty(map.ChainElements(chain), $"{model} has no {chain} chain for its blink");
            }
        }
    }
}
