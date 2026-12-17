// FFXU (lane B527, sin-water-load-flash): a room's first drawn frames must already show its effect
// textures. sins00's water is an FXDR effect texture (fp/tex/trxtex_*), so a capture built while that
// texture has not loaded must name it as unresolved instead of silently drawing the water late.
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class SinWaterFirstFramesTests
    {
        [Test]
        public void ACaptureBuiltBeforeItsEffectTextureLoadsNamesTheTexture()
        {
            var view = new EffectDrawView();
            var c = view.Capture;
            c.Draws.Add(new EffectDrawView.Draw
            {
                Texture = "fp/tex/trxtex_0",
                Flags = 8, // textured
                First = 0,
                Vertices = 4,
                IndexFirst = 0,
                IndexCount = 6,
                Pass = EffectDrawView.PassMain,
                BlendAt = -1,
            });
            c.Positions[0] = new Vector3(0, 0, 1);
            c.Positions[1] = new Vector3(1, 0, 1);
            c.Positions[2] = new Vector3(0, 1, 1);
            c.Positions[3] = new Vector3(1, 1, 1);
            for (int i = 0; i < 4; i++)
            {
                c.Colours[i] = Color.white;
                c.Uvs[i] = new Vector2(i & 1, (i >> 1) & 1);
            }
            c.Indices[0] = 0; c.Indices[1] = 2; c.Indices[2] = 1;
            c.Indices[3] = 1; c.Indices[4] = 2; c.Indices[5] = 3;
            c.VertexCount = 4;
            c.IndexCount = 6;
            try
            {
                // no texture handed over and no fetcher: the draw cannot be drawn on this first build
                view.BuildForTest("/map/sins/sins00/", new uint[] { 0 }, null);
                Assert.That(view.Shown.Textured, Is.EqualTo(0), "the water draw is not drawn before its texture");
                Assert.That(view.PendingTextureLoads(), Does.Contain("fp/tex/trxtex_0"),
                    "the first-frames check must name a texture that was never loaded, not only one in flight");
            }
            finally
            {
                view.DisposeForTest();
            }
        }

        [Test]
        public void AnimatedWaterFramesShareOneSequenceFamily()
        {
            Assert.That(EffectDrawView.TextureSequenceKey("fp/tex/D3D11/trxtex_3_128_128.dds.phyre"),
                Is.EqualTo(EffectDrawView.TextureSequenceKey("fp/tex/D3D11/trxtex_31_128_128.dds.phyre")));
            Assert.That(EffectDrawView.TextureSequenceKey("fp/tex/D3D11/trxtex_3_128_128.dds.phyre"),
                Is.EqualTo("fp/tex/D3D11/trxtex_#_128_128.dds.phyre"));
            Assert.That(EffectDrawView.TextureSequenceKey("fp/tex/plain.dds.phyre"), Is.EqualTo(""));
            Assert.That(EffectDrawView.TextureSequenceKey(""), Is.EqualTo(""));
        }

        [Test]
        public void AFailedSynchronousDecodeIsNotRetriedForever()
        {
            var view = new EffectDrawView();
            try
            {
                // a texture that cannot be decoded (no game here, so TextureNow can never succeed) is
                // remembered after its first attempt instead of being re-asked every capture
                Assert.That(view.TryImmediateTextureForTest("fp/tex/trxtex_9"), Is.False);
                Assert.That(view.TryImmediateTextureForTest("fp/tex/trxtex_9"), Is.False);
                Assert.That(view.ImmediateAttemptsForTest("fp/tex/trxtex_9"), Is.EqualTo(1));
            }
            finally
            {
                view.DisposeForTest();
            }
        }

        [Test]
        public void DecodingTwiceInOneFrameCannotDoubleTheBudget()
        {
            // the 12 ms synchronous decode budget is per drawn frame, not per call site: a frame that
            // warms sequences and then builds a capture shares one deadline
            var view = new EffectDrawView();
            try
            {
                Assert.That(view.FrameDecodeDeadline(1.0), Is.EqualTo(view.FrameDecodeDeadline(1.5)));
                Assert.That(view.FrameDecodeDeadline(1.0), Is.EqualTo(1.0 + EffectDrawView.SyncDecodeBudgetSeconds));
            }
            finally { view.DisposeForTest(); }
        }

        [Test]
        public void FamilyWarmingIsBoundedAndStopsAtTheDeadline()
        {
            var view = new EffectDrawView();
            try
            {
                for (int i = 0; i < 200; i++)
                    view.NoteTextureFrameForTest($"fp/tex/trxtex_{i}_128_128.dds.phyre");
                // an already-expired deadline warms nothing, however large the noted family has grown
var warmed = view.WarmMissingTextureSequencesForTest(0.0);
                Assert.That(warmed, Is.EqualTo(0));
                // and the noted family itself is capped: frames past the cap are not kept to warm
                Assert.That(view.FamilyMemberCountForTest("fp/tex/trxtex_#_128_128.dds.phyre"),
                    Is.LessThanOrEqualTo(EffectDrawView.MaxFamilyFrames));
            }
            finally
            {
                view.DisposeForTest();
            }
        }

        [Test]
        public void NotingFramesKeepsEachFrameOnce()
        {
            var view = new EffectDrawView();
            try
            {
                Assert.That(view.NoteTextureFrameForTest("fp/tex/trxtex_3_128_128.dds.phyre"), Is.True);
                Assert.That(view.NoteTextureFrameForTest("fp/tex/trxtex_3_128_128.dds.phyre"), Is.True);
                Assert.That(view.NoteTextureFrameForTest("fp/tex/trxtex_4_128_128.dds.phyre"), Is.True);
                Assert.That(view.NoteTextureFrameForTest("fp/tex/plain.dds.phyre"), Is.False);
            }
            finally
            {
                view.DisposeForTest();
            }
        }
    }
}
