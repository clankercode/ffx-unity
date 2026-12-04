using FFXU.Runtime.Looks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.TestTools.Constraints;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace FFXU.Tests
{
    /// <summary>The looks' reusable parts: the caustics field's arithmetic and clock, and the masked blur's C# path.</summary>
    public sealed class LookTests
    {
        private static float[] Sample(CausticsField field, float time, int n = 24)
        {
            var values = new float[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    values[y * n + x] = field.Evaluate(new Vector2((x + .5f) / n, (y + .5f) / n), time);
            return values;
        }

        [Test]
        public void CausticsAreTheSameForTheSameSeedAndTime()
        {
            var settings = CausticsSettings.Default;
            settings.Seed = 11;
            float[] a = Sample(new CausticsField(settings), 3.25f), b = Sample(new CausticsField(settings), 3.25f);
            Assert.That(a, NUnit.Framework.Is.EqualTo(b), "two fields with one seed and time");
            // a field whose settings were changed and changed back draws as a new one does
            var reused = new CausticsField(settings);
            var other = settings; other.Seed = 12; other.Scale = 3f;
            reused.Settings = other;
            reused.Settings = settings;
            Assert.That(Sample(reused, 3.25f), NUnit.Framework.Is.EqualTo(a), "settings changed and changed back");
        }

        [Test]
        public void CausticsChangeWithTheSeedAndWithTime()
        {
            var settings = CausticsSettings.Default;
            var field = new CausticsField(settings);
            float[] now = Sample(field, 1f), later = Sample(field, 2f);
            settings.Seed++;
            float[] seeded = Sample(new CausticsField(settings), 1f);
            Assert.That(MeanDifference(now, later), NUnit.Framework.Is.GreaterThan(.02f), "a second later");
            Assert.That(MeanDifference(now, seeded), NUnit.Framework.Is.GreaterThan(.02f), "another seed");
        }

        private static float MeanDifference(float[] a, float[] b)
        {
            float sum = 0;
            for (int i = 0; i < a.Length; i++) sum += Mathf.Abs(a[i] - b[i]);
            return sum / a.Length;
        }

        [TestCase(1)]
        [TestCase(7)]
        [TestCase(1234)]
        public void BrightCausticsAreTheMinority(int seed)
        {
            var settings = CausticsSettings.Default;
            settings.Seed = seed;
            var field = new CausticsField(settings);
            int bright = 0, total = 0;
            foreach (float time in new[] { 0f, 5f, 40f })
                foreach (float v in Sample(field, time, 48))
                {
                    Assert.That(v, NUnit.Framework.Is.InRange(0f, 1f));
                    total++;
                    if (v > .5f) bright++;
                }
            float share = (float)bright / total;
            Assert.That(share, NUnit.Framework.Is.InRange(.05f, .4f), "the share of the field brighter than a half");
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(7)]
        [TestCase(99)]
        [TestCase(1234)]
        public void NoTwoWavesShareADirectionOrASpeed(int seed)
        {
            var settings = CausticsSettings.Default;
            settings.Seed = seed;
            var field = new CausticsField(settings);
            for (int i = 0; i < CausticsField.WaveCount; i++)
                for (int j = i + 1; j < CausticsField.WaveCount; j++)
                {
                    Vector4 a = field.Wave(i), b = field.Wave(j);
                    // a wave and its reverse draw the same lines: compare directions as lines (0..90 degrees apart)
                    float between = Vector2.Angle(new Vector2(a.x, a.y), new Vector2(b.x, b.y));
                    between = Mathf.Min(between, 180f - between);
                    Assert.That(between, NUnit.Framework.Is.GreaterThanOrEqualTo(24.9f), $"waves {i} and {j}");
                    Assert.That(Mathf.Abs(a.w), NUnit.Framework.Is.Not.EqualTo(Mathf.Abs(b.w)).Within(1e-5f), $"speeds of waves {i} and {j}");
                }
        }

        [Test]
        public void TheCausticsClockDependsOnElapsedTimeNotOnTheFrameRate()
        {
            var settings = CausticsSettings.Default;
            settings.Speed = .5f;
            var slow = new CausticsField(settings);
            var fast = new CausticsField(settings);
            for (int i = 0; i < 30 * 20; i++) slow.Advance(1.0 / 30);
            for (int i = 0; i < 240 * 20; i++) fast.Advance(1.0 / 240);
            Assert.That(slow.Clock, NUnit.Framework.Is.EqualTo(10f).Within(1e-4f), "20 real seconds at speed 0.5");
            Assert.That(fast.Clock, NUnit.Framework.Is.EqualTo(slow.Clock).Within(1e-4f));
        }

        [Test]
        public void TheCausticsClockWrapsWithoutAJump()
        {
            var field = new CausticsField(CausticsSettings.Default);
            field.SetClock(CausticsField.ClockPeriod + 2.5);
            Assert.That(field.Clock, NUnit.Framework.Is.EqualTo(2.5f).Within(1e-4f));
            field.SetClock(-1);
            Assert.That(field.Clock, NUnit.Framework.Is.EqualTo(CausticsField.ClockPeriod - 1).Within(1e-4f));
            // every wave turns a whole number of times in one period: the field at the wrap is the field at 0
            float[] start = Sample(field, 0f), end = Sample(field, CausticsField.ClockPeriod);
            for (int i = 0; i < start.Length; i++) Assert.That(end[i], NUnit.Framework.Is.EqualTo(start[i]).Within(.02f));
        }

        [Test]
        public void ATileableCausticsFieldRepeatsAtItsEdges()
        {
            var settings = CausticsSettings.Default;
            settings.Tileable = true;
            settings.Aspect = 2f;
            var field = new CausticsField(settings);
            for (int i = 0; i < 16; i++)
            {
                float t = (i + .5f) / 16;
                Assert.That(field.Evaluate(new Vector2(1f, t), 4f), NUnit.Framework.Is.EqualTo(field.Evaluate(new Vector2(0f, t), 4f)).Within(.01f));
                Assert.That(field.Evaluate(new Vector2(t, 1f), 4f), NUnit.Framework.Is.EqualTo(field.Evaluate(new Vector2(t, 0f), 4f)).Within(.01f));
            }
        }

        [Test]
        public void SharperCausticsHaveThinnerFilaments()
        {
            Assert.That(CausticsField.WidthOf(1f), NUnit.Framework.Is.LessThan(CausticsField.WidthOf(.5f)));
            Assert.That(CausticsField.WidthOf(.5f), NUnit.Framework.Is.LessThan(CausticsField.WidthOf(0f)));
            var soft = CausticsSettings.Default; soft.Sharpness = .1f;
            var sharp = CausticsSettings.Default; sharp.Sharpness = .9f;
            float[] thin = Sample(new CausticsField(sharp), 2f, 48), wide = Sample(new CausticsField(soft), 2f, 48);
            Assert.That(Mean(thin), NUnit.Framework.Is.LessThan(Mean(wide)), "the setting reaches the field");
            // the filaments themselves: the share of the field at more than half brightness is the filaments' area
            Assert.That(Share(thin, .5f), NUnit.Framework.Is.LessThan(.5f * Share(wide, .5f)), "much less of the field is bright");
            Assert.That(Share(thin, .5f), NUnit.Framework.Is.GreaterThan(0f), "and the filaments are still there");
        }

        private static float Share(float[] values, float above)
        {
            int n = 0;
            foreach (float v in values) if (v > above) n++;
            return (float)n / values.Length;
        }

        [Test]
        public void TheShaderGetsSmallPhasesHoweverLateTheClock()
        {
            var field = new CausticsField(CausticsSettings.Default);
            var block = new MaterialPropertyBlock();
            foreach (double clock in new[] { 0.0, 3.25, 700.0, 1023.99 })
            {
                field.SetClock(clock);
                field.Apply(block);
                Vector4[] waves = block.GetVectorArray("_CausticsWaves");
                Assert.That(block.GetVector("_CausticsTone").w, NUnit.Framework.Is.EqualTo(0f), "the clock is in the phases");
                for (int i = 0; i < CausticsField.WaveCount; i++)
                {
                    Vector4 wave = field.Wave(i);
                    Assert.That(waves[i].z, NUnit.Framework.Is.InRange(0f, 6.2832f), $"wave {i} at clock {clock}");
                    double whole = wave.z + wave.w * clock;
                    Assert.That(System.Math.Cos(waves[i].z), NUnit.Framework.Is.EqualTo(System.Math.Cos(whole)).Within(1e-4), "the same angle");
                    Assert.That(System.Math.Sin(waves[i].z), NUnit.Framework.Is.EqualTo(System.Math.Sin(whole)).Within(1e-4));
                    Assert.That(waves[i].x, NUnit.Framework.Is.EqualTo(wave.x));
                    Assert.That(waves[i].w, NUnit.Framework.Is.EqualTo(wave.w));
                }
            }
        }

        [Test]
        public void TheCausticsTextureRedrawsWhenItIsDue()
        {
            // forced, or the settings changed: always, whatever the limits say
            Assert.That(CausticsTexture.RedrawDue(true, false, 1f, 0, 5f, 0f), NUnit.Framework.Is.True);
            Assert.That(CausticsTexture.RedrawDue(false, true, 1f, 0, 5f, 0f), NUnit.Framework.Is.True, "a change of settings does not wait for the update rate");
            // no limits: every update
            Assert.That(CausticsTexture.RedrawDue(false, false, 0f, 0, 0f, 0f), NUnit.Framework.Is.True);
            // the update rate: 10 a second
            Assert.That(CausticsTexture.RedrawDue(false, false, 10f, .05, 0f, 99f), NUnit.Framework.Is.False);
            Assert.That(CausticsTexture.RedrawDue(false, false, 10f, .1, 0f, 0f), NUnit.Framework.Is.True);
            // the step: only once the pattern has moved a pixel
            Assert.That(CausticsTexture.RedrawDue(false, false, 0f, 1.0, 1f, .99f), NUnit.Framework.Is.False);
            Assert.That(CausticsTexture.RedrawDue(false, false, 0f, 0, 1f, 1f), NUnit.Framework.Is.True);
            // both: each can hold a redraw back
            Assert.That(CausticsTexture.RedrawDue(false, false, 10f, .05, 1f, 3f), NUnit.Framework.Is.False);
            Assert.That(CausticsTexture.RedrawDue(false, false, 10f, .2, 1f, .5f), NUnit.Framework.Is.False);
            Assert.That(CausticsTexture.RedrawDue(false, false, 10f, .2, 1f, 3f), NUnit.Framework.Is.True);
            // a field that stands still (speed 0) is never redrawn for its motion
            var settings = CausticsSettings.Default; settings.Speed = 0f;
            var still = new CausticsField(settings);
            still.Advance(100);
            Assert.That(CausticsTexture.RedrawDue(false, false, 0f, 100, 1f, still.MovedSince(0) * 432f), NUnit.Framework.Is.False);
        }

        [Test]
        public void ASourceTheDeviceCannotDrawIntoIsBlurredInAPlainFormatOfItsKind()
        {
            Assert.That(MaskedBlur.FallbackFormat(GraphicsFormat.RGBA_DXT1_SRGB), NUnit.Framework.Is.EqualTo(GraphicsFormat.R8G8B8A8_SRGB));
            Assert.That(MaskedBlur.FallbackFormat(GraphicsFormat.R8G8B8_SRGB), NUnit.Framework.Is.EqualTo(GraphicsFormat.R8G8B8A8_SRGB));
            Assert.That(MaskedBlur.FallbackFormat(GraphicsFormat.RGBA_BC7_UNorm), NUnit.Framework.Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));
            Assert.That(MaskedBlur.FallbackFormat(GraphicsFormat.R8G8B8_UNorm), NUnit.Framework.Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));
            Assert.That(MaskedBlur.FallbackFormat(GraphicsFormat.R32G32B32_SFloat), NUnit.Framework.Is.EqualTo(GraphicsFormat.R16G16B16A16_SFloat));
            Assert.That(MaskedBlur.FallbackFormat(GraphicsFormat.None), NUnit.Framework.Is.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));
        }

        private static float Mean(float[] values)
        {
            float sum = 0;
            foreach (float v in values) sum += v;
            return sum / values.Length;
        }

        [Test]
        public void TheLookRoundTripsThroughJson()
        {
            var look = CausticGlassLook.Default;
            look.Caustics.Scale = 3.25f; look.Caustics.Seed = 42; look.Caustics.Tileable = true;
            look.Blur.Polarity = MaskPolarity.BrightIsBlurred;
            look.Blur.MaxRadius = 21.5f; look.Blur.Refraction = 6f; look.Blur.Chromatic = 1.5f;
            look.Blur.Tint = new Color(.8f, .9f, 1f, 1f); look.Blur.MaskScale = new Vector2(1.5f, .75f);
            look.MaskHeight = 360;
            var back = CausticGlassLook.FromJson(look.ToJson(), CausticGlassLook.Default);
            Assert.That(back.Caustics, NUnit.Framework.Is.EqualTo(look.Caustics));
            Assert.That(back.ToJson(), NUnit.Framework.Is.EqualTo(look.ToJson()));
            // a field the text leaves out keeps the fallback's value
            var partial = CausticGlassLook.FromJson("{\"Blur\":{\"MaxRadius\":30}}", look);
            Assert.That(partial.Blur.MaxRadius, NUnit.Framework.Is.EqualTo(30f));
            Assert.That(partial.Blur.Refraction, NUnit.Framework.Is.EqualTo(6f));
            Assert.That(partial.Caustics.Seed, NUnit.Framework.Is.EqualTo(42));
        }

        [Test]
        public void TheFieldSaysHowFarItsPatternHasMoved()
        {
            var settings = CausticsSettings.Default;
            var field = new CausticsField(settings);
            int version = field.Version;
            Assert.That(field.Pace, NUnit.Framework.Is.InRange(.05f, 4f), "field heights a second of its clock");
            // the pattern is at least as fast as its fastest single wave: the beats between waves only add to that
            float single = 0;
            for (int i = 0; i < CausticsField.WaveCount; i++)
            {
                var wave = field.Wave(i);
                single = Mathf.Max(single, Mathf.Abs(wave.w) / new Vector2(wave.x, wave.y).magnitude);
            }
            Assert.That(field.Pace, NUnit.Framework.Is.GreaterThan(single));
            field.SetClock(10);
            Assert.That(field.MovedSince(10), NUnit.Framework.Is.EqualTo(0f));
            Assert.That(field.MovedSince(9), NUnit.Framework.Is.EqualTo(field.Pace).Within(1e-5f));
            Assert.That(field.MovedSince(11), NUnit.Framework.Is.EqualTo(field.Pace).Within(1e-5f));
            // across the clock's wrap, the short way round
            field.SetClock(.5);
            Assert.That(field.MovedSince(CausticsField.ClockPeriod - .5), NUnit.Framework.Is.EqualTo(field.Pace).Within(1e-4f));
            // the clock already carries the settings' speed: a slower field moves less in the same real time
            settings.Speed = .5f;
            var slow = new CausticsField(settings);
            slow.Advance(2); field.SetClock(0); field.Advance(2);
            Assert.That(slow.MovedSince(0), NUnit.Framework.Is.EqualTo(.5f * field.MovedSince(0)).Within(1e-5f));
            // a change of settings is a new version (the texture redraws); the same settings are not
            field.Settings = field.Settings;
            Assert.That(field.Version, NUnit.Framework.Is.EqualTo(version));
            settings.Scale += 1f;
            field.Settings = settings;
            Assert.That(field.Version, NUnit.Framework.Is.EqualTo(version + 1));
        }

        [Test]
        public void TheDefaultLookIsTheOwnersFirstAsk()
        {
            var look = CausticGlassLook.Default;
            Assert.That(look.Blur.Polarity, NUnit.Framework.Is.EqualTo(MaskPolarity.BrightIsSharp));
            Assert.That(look.Blur.MaxRadius, NUnit.Framework.Is.GreaterThan(look.Blur.MinRadius));
            Assert.That(look.Blur.Refraction, NUnit.Framework.Is.EqualTo(0f), "refraction is off by default");
            Assert.That(look.Blur.Chromatic, NUnit.Framework.Is.EqualTo(0f), "the chromatic offset is off by default");
        }

        [TestCase(0f, 0)]
        [TestCase(1f, 1)]
        [TestCase(1.5f, 1)]
        [TestCase(2f, 2)]
        [TestCase(3f, 2)]
        [TestCase(3.1f, 3)]
        [TestCase(12f, 4)]
        [TestCase(13f, 5)]
        [TestCase(96f, 7)]
        public void ThePyramidIsAsDeepAsTheLargestRadiusNeeds(float sigma, int levels)
        {
            Assert.That(MaskedBlur.LevelsFor(sigma, 1920, 1080), NUnit.Framework.Is.EqualTo(levels));
        }

        [Test]
        public void ASmallSourceGetsAShallowPyramid()
        {
            Assert.That(MaskedBlur.LevelsFor(96f, 32, 32), NUnit.Framework.Is.EqualTo(3), "no level under four pixels");
            Assert.That(MaskedBlur.LevelsFor(96f, 4, 4), NUnit.Framework.Is.EqualTo(0));
        }

        [Test]
        public void BlurSettingsScaleWithTheSourcesHeight()
        {
            var settings = MaskedBlurSettings.Default;
            settings.MinRadius = 2f; settings.MaxRadius = 10f; settings.Refraction = 8f;
            settings.Polarity = MaskPolarity.BrightIsBlurred;
            MaskedBlur.Compute(settings, 1920, 1080, true, true, out var full, out int fullLevels);
            MaskedBlur.Compute(settings, 3840, 2160, true, true, out var big, out int bigLevels);
            Assert.That(full.Blur.x, NUnit.Framework.Is.EqualTo(2f));
            Assert.That(full.Blur.y, NUnit.Framework.Is.EqualTo(10f));
            Assert.That(big.Blur.y, NUnit.Framework.Is.EqualTo(20f), "the same share of the picture at 2160 lines");
            Assert.That(bigLevels, NUnit.Framework.Is.EqualTo(fullLevels + 1));
            Assert.That(full.MaskTone.z, NUnit.Framework.Is.EqualTo(1f), "bright = blurred");
            Assert.That(full.MaskTone.w, NUnit.Framework.Is.EqualTo(1f), "a mask is bound");
            Assert.That(full.Optics.x, NUnit.Framework.Is.EqualTo(8f / 1920).Within(1e-7f));
            Assert.That(big.Optics.x, NUnit.Framework.Is.EqualTo(full.Optics.x).Within(1e-7f), "the bend is the same share of the picture");
            // the mask's slope is read over the same distance on the picture at every size: 3 of 1080 lines either way
            Assert.That(full.MaskStep.y, NUnit.Framework.Is.EqualTo(3f / 1080).Within(1e-7f));
            Assert.That(full.MaskStep.x, NUnit.Framework.Is.EqualTo(3f / 1920).Within(1e-7f));
            Assert.That(big.MaskStep, NUnit.Framework.Is.EqualTo(full.MaskStep));
            MaskedBlur.Compute(settings, 1920, 1080, false, false, out var bare, out _);
            Assert.That(bare.MaskTone.w, NUnit.Framework.Is.EqualTo(0f));
            Assert.That(bare.Optics, NUnit.Framework.Is.EqualTo(Vector4.zero), "nothing to bend by without a mask");
        }

        [Test]
        public void AFadedBlurAtZeroLeavesThePictureAlone()
        {
            var settings = MaskedBlurSettings.Default;
            settings.MinRadius = 2f; settings.MaxRadius = 20f; settings.Refraction = 5f; settings.Chromatic = 1f;
            settings.Tint = new Color(.5f, .6f, .7f); settings.Brightness = .8f; settings.Saturation = .5f;
            settings.Light = new Color(.1f, .1f, .1f);
            MaskedBlur.Compute(settings.Faded(0f), 1920, 1080, true, true, out var none, out int levels);
            Assert.That(levels, NUnit.Framework.Is.EqualTo(0), "no pyramid is built");
            Assert.That(none.Blur.x, NUnit.Framework.Is.EqualTo(0f));
            Assert.That(none.Blur.y, NUnit.Framework.Is.EqualTo(0f));
            Assert.That(none.Optics, NUnit.Framework.Is.EqualTo(Vector4.zero));
            Assert.That(none.Tint, NUnit.Framework.Is.EqualTo(new Vector4(1, 1, 1, 1)));
            Assert.That(none.Light, NUnit.Framework.Is.EqualTo(Vector4.zero));
            Assert.That(none.Dither.x, NUnit.Framework.Is.EqualTo(0f), "no dither on an untouched picture");
            var half = settings.Faded(.5f);
            Assert.That(half.MaxRadius, NUnit.Framework.Is.EqualTo(10f));
            // through a fade the pyramid keeps the full look's depth: one set of passes from the first frame to the last
            MaskedBlur.Compute(settings.Faded(1f), 1920, 1080, true, true, out _, out int full);
            foreach (float strength in new[] { .001f, .1f, .5f, .9f })
            {
                MaskedBlur.Compute(settings.Faded(strength), 1920, 1080, true, true, out var faded, out int depth);
                Assert.That(depth, NUnit.Framework.Is.EqualTo(full), $"at strength {strength}");
                Assert.That(faded.Blur.y, NUnit.Framework.Is.EqualTo(20f * strength).Within(1e-5f), "the radius itself still fades");
            }
            // without it, the depth follows the radius
            var shallow = settings; shallow.MaxRadius = 2f; shallow.MinRadius = 0f;
            MaskedBlur.Compute(shallow, 1920, 1080, true, true, out _, out int two);
            Assert.That(two, NUnit.Framework.Is.LessThan(full));
            Assert.That(settings.Faded(1f).MaxRadius, NUnit.Framework.Is.EqualTo(20f));
        }

        /// <summary>
        /// The render-graph tests need a graphics device: a graph cannot make its textures without one. The
        /// project's test run has none (-nographics), so there they are skipped, and the blur's allocation is
        /// measured in the player on the real GPU instead (--look-test with --look-bench, "gc_bytes_per_frame").
        /// </summary>
        private static void RequireGraphicsDevice()
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("The masked blur's render-graph test requires a graphics device.");
        }

        /// <summary>
        /// Records and runs the blur in a render graph of its own, as a renderer does each frame. The graph's
        /// commands go to a buffer that is never sent to the device.
        /// </summary>
        private sealed class GraphRun : System.IDisposable
        {
            private readonly RenderGraph _graph;
            private readonly CommandBuffer _cmd = new CommandBuffer { name = "LookTests" };
            private readonly RTHandle _source, _mask, _destination;
            private readonly Material _material;
            private int _frame;
            public MaskedBlurSettings Settings = MaskedBlurSettings.Default;

            public GraphRun()
            {
                _graph = new RenderGraph("LookTests");
                _source = RTHandles.Alloc(256, 144, colorFormat: GraphicsFormat.R8G8B8A8_SRGB, name: "LookTests source");
                _destination = RTHandles.Alloc(256, 144, colorFormat: GraphicsFormat.R8G8B8A8_SRGB, name: "LookTests destination");
                _mask = RTHandles.Alloc(64, 36, colorFormat: GraphicsFormat.R8_UNorm, name: "LookTests mask");
                _material = new Material(Resources.Load<Shader>("MaskedBlur"));
            }

            public void Begin()
            {
                _cmd.Clear();
                _graph.BeginRecording(new RenderGraphParameters { commandBuffer = _cmd, currentFrameIndex = _frame++ });
            }

            public void Record()
            {
                MaskedBlur.Record(_graph, _graph.ImportTexture(_source), _graph.ImportTexture(_mask), Settings,
                    _graph.ImportTexture(_destination), _material);
            }

            public void End()
            {
                _graph.EndRecordingAndExecute();
                _graph.EndFrame();
            }

            public void Frame() { Begin(); Record(); End(); }

            public void Dispose()
            {
                _graph.Cleanup();
                _cmd.Release();
                _source.Release(); _mask.Release(); _destination.Release();
                Object.DestroyImmediate(_material);
            }
        }

        [Test]
        public void TheLooksShadersAreInResources()
        {
            Assert.That(Resources.Load<Shader>("MaskedBlur"), NUnit.Framework.Is.Not.Null);
            Assert.That(Resources.Load<Shader>("CausticsField"), NUnit.Framework.Is.Not.Null);
        }

        [Test]
        public void RecordingTheBlurDoesNotAllocate()
        {
            RequireGraphicsDevice();
            using var run = new GraphRun();
            run.Settings.MaxRadius = 40f; run.Settings.Refraction = 4f; run.Settings.Chromatic = 1f;
            for (int i = 0; i < 4; i++) run.Frame(); // the graph's pools and the pass data fill
            run.Begin();
            Assert.That(() => run.Record(), Is.Not.AllocatingGCMemory());
            run.End();
        }

        [Test]
        public void AWholeFrameOfTheBlurDoesNotAllocate()
        {
            RequireGraphicsDevice();
            using var run = new GraphRun();
            run.Settings.MaxRadius = 40f;
            for (int i = 0; i < 4; i++) run.Frame();
            Assert.That(() => run.Frame(), Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void ChangingTheBlurEachFrameDoesNotAllocate()
        {
            RequireGraphicsDevice();
            using var run = new GraphRun();
            // as a fade does: other radii, so another number of pyramid levels, from one frame to the next
            var look = MaskedBlurSettings.Default;
            look.MaxRadius = 48f;
            for (int i = 0; i <= 8; i++) { run.Settings = look.Faded(i / 8f); run.Frame(); }
            Assert.That(() =>
            {
                for (int i = 0; i <= 8; i++)
                {
                    run.Settings = look.Faded(i / 8f);
                    run.Begin(); run.Record(); run.End();
                }
            }, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void AdvancingAndApplyingTheCausticsDoesNotAllocate()
        {
            var field = new CausticsField(CausticsSettings.Default);
            var block = new MaterialPropertyBlock();
            var settings = CausticsSettings.Default;
            field.Advance(.016); field.Apply(block); field.Settings = settings;
            Assert.That(() =>
            {
                field.Advance(.016);
                field.Settings = settings;      // unchanged: nothing is rebuilt
                settings.Scale += .01f;
                field.Settings = settings;      // changed: the wave table is rebuilt in place
                field.Apply(block);
                field.Evaluate(new Vector2(.3f, .7f), field.Clock);
            }, Is.Not.AllocatingGCMemory());
        }
    }
}
