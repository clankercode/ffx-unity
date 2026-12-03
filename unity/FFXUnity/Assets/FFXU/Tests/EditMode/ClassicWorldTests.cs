using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    public sealed class ClassicWorldTests
    {
        [Test]
        public void ExtraValuesKeepMeshOrderAndMaterialSwitchKeys()
        {
            var extras = GltfExtras.Parse("{\"meshes\":[{}, {\"extras\":{\"ffx_obj_id\":42}}], \"materials\":[{\"extras\":{\"ffx_switches\":{\"UV_SCROLL\":0}}}]}");
            Assert.That(extras.Meshes.Length, Is.EqualTo(2));
            Assert.That(extras.Meshes[1].ObjId, Is.EqualTo(42L));
            Assert.That(extras.Materials[0].Switches, Does.Contain("UV_SCROLL"));
        }

        [Test]
        public void ReversedFrontCullAndPremultipliedBlendUsePassState()
        {
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_passes\":[{\"pass\":\"TransparentNoMSAA\",\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":false,\"blend\":{\"src\":\"ONE\",\"dst\":\"INV_SRC_ALPHA\"}}]}}]}");
            var state = ClassicMaterials.StateOf(extras.Materials[0], false);
            Assert.That(state.Cull, Is.EqualTo(CullMode.Back));
            Assert.That(state.Dst, Is.EqualTo(BlendMode.OneMinusSrcAlpha));
            Assert.That(state.Write, Is.False);
        }

        [Test]
        public void FrameStatisticsDropTheOldestSampleAndUseNearestRank()
        {
            var stats = new FrameStats(3);
            stats.Add(.090f); stats.Add(.010f); stats.Add(.020f); stats.Add(.030f);
            Assert.That(stats.Count, Is.EqualTo(3));
            Assert.That(stats.Mean, Is.EqualTo(20).Within(.001));
            Assert.That(stats.P50, Is.EqualTo(20).Within(.001));
            Assert.That(stats.P99, Is.EqualTo(30).Within(.001));
            Assert.That(stats.Max, Is.EqualTo(30).Within(.001));
            Assert.That(stats.Fps, Is.EqualTo(50).Within(.001));
        }

        [Test]
        public void RefractionRetainsTheMapDepthTest()
        {
            var extras = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PhyReWaterShader\",\"ffx_switches\":{\"REFRACTION_ENABLED\":1},\"ffx_passes\":[{\"pass\":\"postTransparent\",\"depth_func\":\"LESS_EQUAL\",\"depth_write\":false}]}}]}");
            var material = ClassicMaterials.Apply(extras.Materials[0], null, 0, false, false);
            try
            {
                Assert.That(material.GetFloat("_ZTest"), Is.EqualTo((float)CompareFunction.LessEqual));
                Assert.That(material.GetFloat("_ZWrite"), Is.EqualTo(0));
                Assert.That(material.renderQueue, Is.GreaterThan((int)RenderQueue.Transparent));
            }
            finally { Object.DestroyImmediate(material); }
        }

        [Test]
        public void SplittingBonePoseRemovesParentRotationAndTranslation()
        {
            var parent = Matrix4x4.TRS(new Vector3(8, 1, 0), Quaternion.Euler(0, 0, 90), Vector3.one);
            var global = Matrix4x4.Translate(new Vector3(8, 3, 0));
            var local = StateView3D.SplitPose(parent, global);
            Assert.That(Vector3.Distance(local.GetColumn(3), new Vector3(2, 0, 0)), Is.LessThan(1e-5f));
        }
    }
}
