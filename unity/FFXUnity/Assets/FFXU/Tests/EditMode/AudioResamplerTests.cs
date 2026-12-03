using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class AudioResamplerTests
    {
        /// <summary>A 48 kHz source whose left channel counts frames (0, 1, 2, ...) and right is its negative.</summary>
        private sealed class Ramp
        {
            public long Next;
            public int Real(float[] stereo, int frames)
            {
                for (int i = 0; i < frames; i++, Next++)
                {
                    stereo[2 * i] = Next;
                    stereo[2 * i + 1] = -Next;
                }
                return frames;
            }
        }

        [TestCase(44100)]
        [TestCase(96000)]
        [TestCase(22050)]
        [TestCase(8000)]
        public void PullsExactlyTheSourceTheOutputCoversAndInterpolatesLinearly(int outputRate)
        {
            var ramp = new Ramp();
            var resampler = new AudioResampler(48000, outputRate);
            double step = 48000.0 / outputRate;
            var block = new float[2 * 1500]; // more than one chunk
            long written = 0;
            for (int b = 0; b < 40; b++)
            {
                resampler.Fill(ramp.Real, block, 2);
                for (int i = 0; i < 1500; i++, written++)
                {
                    double expected = written * step;
                    Assert.AreEqual(expected, block[2 * i], 0.1, $"left at output frame {written}");
                    Assert.AreEqual(-expected, block[2 * i + 1], 0.1, $"right at output frame {written}");
                }
            }
            // The queue does not drift: what was pulled is what the output spans, plus at most two held frames.
            double spanned = written * step;
            Assert.That(ramp.Next, Is.InRange((long)spanned, (long)spanned + 2));
        }

        [Test]
        public void SurroundAndMonoOutputsGetTheFrontPairAndTheAverage()
        {
            var ramp = new Ramp();
            var six = new float[6 * 4];
            new AudioResampler(48000, 48000).Fill(ramp.Real, six, 6);
            for (int f = 0; f < 4; f++)
            {
                Assert.AreEqual(f, six[6 * f]);
                Assert.AreEqual(-f, six[6 * f + 1]);
                for (int c = 2; c < 6; c++) Assert.AreEqual(0f, six[6 * f + c]);
            }
            var mono = new float[4];
            new AudioResampler(48000, 48000).Fill(Constant, mono, 1);
            CollectionAssert.AreEqual(new float[] { 0.75f, 0.75f, 0.75f, 0.75f }, mono);
        }

        private static int Constant(float[] stereo, int frames)
        {
            for (int i = 0; i < frames; i++) { stereo[2 * i] = 1f; stereo[2 * i + 1] = 0.5f; }
            return frames;
        }
    }
}
