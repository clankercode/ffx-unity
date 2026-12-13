// FFXU lane B298 (model-looks): a clip-posed model (the aeon page, the summon card) puts its rigid parts at their base
// elements. Bahamut's wheel is a rigid part on an element of his back; the idle posed only the skin's bones, so the wheel
// kept the file's rest at his root (his feet).
#nullable enable
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AeonIdleRigidTests
    {
        private static Transform Node(string name, Transform parent, Vector3 at)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = at;
            return t;
        }

        private static void Key(float[] v, int frame, int bones, int bone, Vector3 p, Quaternion r)
        {
            int o = (frame * bones + bone) * ReserveIdle.Clip.Stride;
            v[o] = p.x; v[o + 1] = p.y; v[o + 2] = p.z;
            v[o + 3] = r.x; v[o + 4] = r.y; v[o + 5] = r.z; v[o + 6] = r.w;
            v[o + 7] = 1f; v[o + 8] = 1f; v[o + 9] = 1f;
        }

        /// <summary>
        /// A mixed model: a skin bound to elements 0-1, a skeleton node 2 (the back) no skin binds, and a rigid part
        /// (model 1, base element 2). The idle clip lifts element 1 by 2 and puts element 2 at 0.5 above it, turned
        /// 90° about z. After <c>Play</c> the rigid part sits on element 2 (2.5 up, turned), not at the root. Before
        /// the fix this failed: <c>Play</c> posed only the skin's bones and the part stayed at its rest (the origin).
        /// </summary>
        [Test]
        public void ClipPosedRigidPartFollowsItsBaseElement()
        {
            var root = new GameObject("s005").transform;
            var mesh = new Mesh();
            try
            {
                var e0 = Node("SkeletonNode_0", root, Vector3.zero);
                var e1 = Node("SkeletonNode_1", e0, Vector3.zero);
                Node("SkeletonNode_2", e1, Vector3.zero);
                var skinGo = new GameObject("MeshNode0Shape");
                skinGo.transform.SetParent(root, false);
                var skin = skinGo.AddComponent<SkinnedMeshRenderer>();
                skin.bones = new[] { e0, e1 };
                var wheelHolder = Node("MeshNode1", root, Vector3.zero);
                var wheel = Node("MeshNode1Shape", wheelHolder, Vector3.zero);
                var wheelRenderer = wheel.gameObject.AddComponent<MeshRenderer>();

                var inst = new ClassicLibrary.Instance(root.gameObject);
                inst.Parts.Add(new ClassicLibrary.Part(skin, mesh, MeshExtras.OfModel(0), 0, 0));
                inst.Parts.Add(new ClassicLibrary.Part(wheelRenderer, mesh, MeshExtras.OfModel(1), 1, 0));

                const int bones = 3;
                var v = new float[2 * bones * ReserveIdle.Clip.Stride];
                var turn = Quaternion.Euler(0f, 0f, 90f);
                for (int f = 0; f < 2; f++)
                {
                    Key(v, f, bones, 0, Vector3.zero, Quaternion.identity);
                    Key(v, f, bones, 1, new Vector3(0f, 2f, 0f), Quaternion.identity);
                    Key(v, f, bones, 2, new Vector3(0f, 0.5f, 0f), turn);
                }
                var clip = new ReserveIdle.Clip(2, bones, 1f, v);

                var driver = new StateView3D.BoneDriver(inst);
                Assert.That(driver.RigidCount, Is.EqualTo(1));
                driver.AttachClipBases(new ushort[] { 0, 2 });
                Assert.That(driver.HasClipBases, Is.True);
                driver.Play(clip, 0.25f);

                var want = root.TransformPoint(new Vector3(0f, 2.5f, 0f));
                Assert.That(Vector3.Distance(wheel.position, want), Is.LessThan(1e-4f),
                    "the wheel sits on its base element after the idle pose, not at the model's root");
                Assert.That(Quaternion.Angle(wheel.rotation, root.rotation * turn), Is.LessThan(0.01f),
                    "the wheel takes its base element's turn");

                // without a base table nothing is placed (no bases read: the rest stays, as before)
                driver.AttachClipBases(null);
                Assert.That(driver.HasClipBases, Is.False);

                // review (B298): a base element with no skeleton node is skipped (resolved once, not looked up per
                // frame): the part keeps where it was and nothing throws
                wheel.localPosition = new Vector3(0f, -1f, 0f);
                var held = wheel.position;
                driver.AttachClipBases(new ushort[] { 0, 7 });
                Assert.That(driver.Play(clip, 0.5f), Is.EqualTo(2), "only the two skin bones are posed");
                Assert.That(Vector3.Distance(wheel.position, held), Is.LessThan(1e-4f), "a part without a base node stays put");
            }
            finally
            {
                Object.DestroyImmediate(root.gameObject);
                Object.DestroyImmediate(mesh);
            }
        }
    }
}
