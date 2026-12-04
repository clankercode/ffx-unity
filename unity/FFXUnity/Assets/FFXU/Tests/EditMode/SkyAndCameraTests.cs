using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class SkyAndCameraTests
    {
        [Test]
        public void CameraFarClipPreservesFieldAndWideFarPlanesForZanarkandSkyDomes()
        {
            Assert.That(StateView3D.CameraFarClip(65536f), Is.EqualTo(65536f));
            Assert.That(StateView3D.CameraFarClip(131072f), Is.EqualTo(131072f));
            Assert.That(StateView3D.CameraFarClip(10f), Is.EqualTo(100f));
            Assert.That(StateView3D.CameraFarClip(500000f), Is.EqualTo(200000f));
            Assert.That(StateView3D.CameraFarClip(float.NaN), Is.EqualTo(65536f));
            Assert.That(StateView3D.CameraFarClip(float.PositiveInfinity), Is.EqualTo(65536f));
        }

        [Test]
        public void EffectiveRenderOrderAddsRuntimeClassForDobjKindOne()
        {
            Assert.That(ClassicMaterials.EffectiveRenderOrder(0, 1), Is.EqualTo(100_000_000L));
            Assert.That(ClassicMaterials.EffectiveRenderOrder(2000, 1), Is.EqualTo(100_002_000L));
            Assert.That(ClassicMaterials.EffectiveRenderOrder(100_002_000L, 1), Is.EqualTo(100_002_000L));
            Assert.That(ClassicMaterials.EffectiveRenderOrder(28, 0), Is.EqualTo(28L));
        }

        [Test]
        public void RenderQueuePreservesDobjClassLowOrderAndThousandsSubOrder()
        {
            // Fixed queues for layers, opaque, and post-transparent.
            Assert.That(ClassicMaterials.RenderQueue(0, layer: true, post: false, blend: true), Is.EqualTo(2510));
            Assert.That(ClassicMaterials.RenderQueue(0, layer: false, post: false, blend: false), Is.EqualTo(2000));
            Assert.That(ClassicMaterials.RenderQueue(2033, layer: false, post: true, blend: true), Is.EqualTo(3800));

            // znkd09 sky domes (DobjKind == 1, ro 0 < 1000 < 2000), all before non-sky transparents (3100+).
            int znkd09_0 = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(0, 1), false, false, true);
            int znkd09_1000 = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(1000, 1), false, false, true);
            int znkd09_2000 = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(2000, 1), false, false, true);
            int normal_0 = ClassicMaterials.RenderQueue(0, false, false, true);
            Assert.That(znkd09_0, Is.LessThan(znkd09_1000));
            Assert.That(znkd09_1000, Is.LessThan(znkd09_2000));
            Assert.That(znkd09_2000, Is.LessThan(normal_0));

            // znkd14 sky + cloud layers (DobjKind == 1, ro 0 < 1 < 2 — previously collapsed by / 3).
            int znkd14_0 = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(0, 1), false, false, true);
            int znkd14_1 = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(1, 1), false, false, true);
            int znkd14_2 = ClassicMaterials.RenderQueue(ClassicMaterials.EffectiveRenderOrder(2, 1), false, false, true);
            Assert.That(znkd14_0, Is.LessThan(znkd14_1));
            Assert.That(znkd14_1, Is.LessThan(znkd14_2));
            Assert.That(znkd14_2, Is.LessThan(normal_0));

            // mtgz01 thousands field: 6 < 2006 < 3006 < 7006 < 7.
            int mtgz_6 = ClassicMaterials.RenderQueue(6, false, false, true);
            int mtgz_2006 = ClassicMaterials.RenderQueue(2006, false, false, true);
            int mtgz_3006 = ClassicMaterials.RenderQueue(3006, false, false, true);
            int mtgz_7006 = ClassicMaterials.RenderQueue(7006, false, false, true);
            int mtgz_7 = ClassicMaterials.RenderQueue(7, false, false, true);
            Assert.That(mtgz_6, Is.LessThan(mtgz_2006));
            Assert.That(mtgz_2006, Is.LessThan(mtgz_3006));
            Assert.That(mtgz_3006, Is.LessThan(mtgz_7006));
            Assert.That(mtgz_7006, Is.LessThan(mtgz_7));

            // High render orders (up to 117 across all maps) remain strictly below post-transparent (3800).
            int high_117 = ClassicMaterials.RenderQueue(117, false, false, true);
            Assert.That(high_117, Is.GreaterThan(ClassicMaterials.RenderQueue(49, false, false, true)));
            Assert.That(high_117, Is.LessThan(3800));
        }
    }
}
