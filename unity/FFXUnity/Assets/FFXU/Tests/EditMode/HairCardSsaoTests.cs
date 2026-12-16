// FFXU (lane B438, costume-cloth): the solid core of a two-pass character card (B336) is shaded by SSAO like the
// opaque body beside it. Kimahri's beard (owner report azit03) showed a lighter U on his chin in Remastered: the
// card's opaque core drew after URP's AfterOpaque SSAO and was missing from the depth-normals prepass, so the skin
// round it was darkened and the core painted over the chin was not.
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FFXU.Tests
{
    public sealed class HairCardSsaoTests
    {
        private const string Character = "PS3Data/Shaders/PhyreChrLitShader.fx#00";
        private const string CoreDepthNormals = "FFXU_CardCoreDepthNormals";

        /// <summary>The Opaque pass of Kimahri's beard (c104 material 1): coverage, no AlphaThreshold read.</summary>
        private static MaterialExtras Beard() =>
            GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"MASK\",\"extras\":{\"ffx_effect\":\"" + Character + "\","
                + "\"ffx_switches\":{},\"ffx_parameters\":{\"AlphaThreshold\":[0.3]},\"ffx_passes\":[{\"pass\":\"Opaque\","
                + "\"cull\":\"FRONT\",\"front_ccw\":false,\"depth_write\":true,\"depth_func\":\"LESS_EQUAL\","
                + "\"alpha_to_coverage\":true,\"ps_reads\":[\"MaterialColour\"]}]}}]}").Materials[0];

        private static MaterialExtras Skin() =>
            GltfExtras.Parse("{\"materials\":[{\"alphaMode\":\"OPAQUE\",\"extras\":{\"ffx_effect\":\"" + Character + "\","
                + "\"ffx_switches\":{},\"ffx_parameters\":{},\"ffx_passes\":[{\"pass\":\"Opaque\",\"cull\":\"FRONT\","
                + "\"front_ccw\":false,\"depth_write\":true,\"depth_func\":\"LESS_EQUAL\",\"ps_reads\":[\"MaterialColour\"]}]}}]}")
                .Materials[0];

        [Test]
        public void CardCoresDrawBeforeTheAfterOpaqueSsao()
        {
            // URP's forward SSAO with AfterOpaque darkens the colour buffer at BeforeRenderingTransparents: whatever is
            // drawn later is not shaded. The core must be drawn by then, as the opaque body is.
            Assert.That((int)ClassicPost.CardCoreEvent, Is.LessThan((int)RenderPassEvent.BeforeRenderingTransparents));
            Assert.That((int)ClassicPost.CardCoreEvent, Is.GreaterThanOrEqualTo((int)RenderPassEvent.AfterRenderingOpaques),
                "after the opaque body, so the core's depth test sees the body");
        }

        [Test]
        public void EveryCardShaderPutsItsCoreInTheDepthNormalsPrepass()
        {
            // SSAO reads the prepass's depth and normals: a core absent from them takes the occlusion of the wall or
            // body behind it (B336's wall creases) instead of its own.
            foreach (var name in new[] { "ClassicCharacter", "ClassicCloth" })
            {
                var shader = Resources.Load<Shader>(name);
                Assert.That(shader, Is.Not.Null, name);
                var m = new Material(shader);
                try { Assert.That(m.FindPass(CoreDepthNormals), Is.GreaterThanOrEqualTo(0), name + " has no " + CoreDepthNormals); }
                finally { Object.DestroyImmediate(m); }
            }
        }

        [Test]
        public void TheCorePrepassIsOnExactlyWhenTheCorePassIs()
        {
            var beard = ClassicMaterials.Apply(Beard(), null, 0, true, false, 0, 4);
            var skin = ClassicMaterials.Apply(Skin(), null, 0, true, false, -1, 4);
            var go = new GameObject("card core ssao test");
            var fader = new ActorFader();
            try
            {
                Assert.That(beard.GetShaderPassEnabled(ClassicMaterials.CardCorePassName), Is.True, "the beard is a two-pass card");
                Assert.That(beard.FindPass(CoreDepthNormals), Is.GreaterThanOrEqualTo(0));
                Assert.That(beard.GetShaderPassEnabled(CoreDepthNormals), Is.True, "the beard's core joins the prepass");
                Assert.That(skin.GetShaderPassEnabled(CoreDepthNormals), Is.False, "opaque skin is in URP's own prepass already");

                // a faded character draws no core (B336), so no core in the prepass either
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterials = new[] { beard, skin };
                fader.Apply(go, 0.5f);
                var faded = r.sharedMaterials[0];
                Assert.That(faded, Is.Not.SameAs(beard));
                Assert.That(faded.GetShaderPassEnabled(CoreDepthNormals), Is.False, "a faded card has no core in the prepass");
            }
            finally
            {
                fader.Dispose();
                Object.DestroyImmediate(beard);
                Object.DestroyImmediate(skin);
                Object.DestroyImmediate(go);
            }
        }
    }
}
