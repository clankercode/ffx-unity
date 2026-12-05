// FFXU (lane B34, focus-audio): Master and Background applied to the game's mix.
using System;
using NUnit.Framework;
using FFXU.Runtime;
using FFXU.Runtime.UI;

namespace FFXU.Tests
{
    public sealed class FocusAudioTests
    {
        private static UserSettings Settings(float master, float background, bool muteMaster = false, bool muteBackground = false) =>
            new UserSettings { Master = master, Background = background, MuteMaster = muteMaster, MuteBackground = muteBackground };

        [Test]
        public void FocusedKeepsMasterOnly()
        {
            Assert.That(OptionsPanel.OutputGain(Settings(0.406f, 0.135f), true), Is.EqualTo(0.406f).Within(1e-6f));
            Assert.That(OptionsPanel.OutputGain(Settings(1, 0), true), Is.EqualTo(1f));
        }

        [Test]
        public void UnfocusedKeepsTheBackgroundShareOfMaster()
        {
            // the owner's levels: about 5% of full scale while another window has the focus
            Assert.That(OptionsPanel.OutputGain(Settings(0.406f, 0.135f), false), Is.EqualTo(0.406f * 0.135f).Within(1e-6f));
            Assert.That(OptionsPanel.OutputGain(Settings(0.406f, 1), false), Is.EqualTo(0.406f).Within(1e-6f));
            Assert.That(OptionsPanel.OutputGain(Settings(0.406f, 0), false), Is.EqualTo(0f));
        }

        [Test]
        public void MutesSilenceTheirShare()
        {
            Assert.That(OptionsPanel.OutputGain(Settings(0.8f, 0.5f, muteMaster: true), true), Is.EqualTo(0f));
            Assert.That(OptionsPanel.OutputGain(Settings(0.8f, 0.5f, muteMaster: true), false), Is.EqualTo(0f));
            Assert.That(OptionsPanel.OutputGain(Settings(0.8f, 0.5f, muteBackground: true), false), Is.EqualTo(0f));
            Assert.That(OptionsPanel.OutputGain(Settings(0.8f, 0.5f, muteBackground: true), true), Is.EqualTo(0.8f).Within(1e-6f), "Background's mute only acts unfocused");
        }

        [Test]
        public void GameAudioGainIsClampedAndNeverNaN()
        {
            float before = GameAudio.Gain;
            try
            {
                GameAudio.Gain = 2; Assert.That(GameAudio.Gain, Is.EqualTo(1f));
                GameAudio.Gain = -1; Assert.That(GameAudio.Gain, Is.EqualTo(0f));
                GameAudio.Gain = float.NaN; Assert.That(GameAudio.Gain, Is.EqualTo(1f));
                GameAudio.Gain = 0.25f; Assert.That(GameAudio.Gain, Is.EqualTo(0.25f));
            }
            finally { GameAudio.Gain = before; }
        }

        private static float[] Ones(int frames, int channels)
        {
            var data = new float[frames * channels];
            for (int i = 0; i < data.Length; i++) data[i] = 1;
            return data;
        }

        [Test]
        public void AHeldGainScalesEverySample()
        {
            var ramp = new GainRamp(0.25f);
            var data = Ones(256, 2);
            ramp.Apply(data, 2, 0.25f, 48000);
            Assert.That(data, Has.All.EqualTo(0.25f));
        }

        [TestCase(48000, 2)]
        [TestCase(44100, 6)]
        public void TheEaseReachesItsTargetInATenthOfASecondAndStaysThere(int rate, int channels)
        {
            var ramp = new GainRamp(1);
            int block = 1024, frames = 0;
            float target = 0.406f * 0.135f, last = 1;
            while (ramp.Current != target)
            {
                var data = Ones(block, channels);
                ramp.Apply(data, channels, target, rate);
                for (int f = 0; f < block; f++)
                {
                    float g = data[f * channels];
                    for (int c = 1; c < channels; c++) Assert.That(data[f * channels + c], Is.EqualTo(g), "every channel of a frame alike");
                    Assert.That(last - g, Is.LessThanOrEqualTo(1.0f / (float)(GainRamp.Seconds * rate) + 1e-6f), "no step larger than the ease's");
                    Assert.That(g, Is.GreaterThanOrEqualTo(target));
                    last = g;
                }
                frames += block;
                Assert.That(frames, Is.LessThan(rate), "reached within a second");
            }
            // a full-range move takes Seconds; this one is shorter
            Assert.That(frames, Is.LessThanOrEqualTo((int)Math.Ceiling(GainRamp.Seconds * rate) + block));
            var held = Ones(block, channels);
            ramp.Apply(held, channels, target, rate);
            Assert.That(held, Has.All.EqualTo(target));
        }

        [Test]
        public void TheEaseRisesBackWhenFocusReturns()
        {
            var ramp = new GainRamp(0.05f);
            var data = Ones(4800, 2); // 0.1 s at 48 kHz: the whole range
            ramp.Apply(data, 2, 0.406f, 48000);
            Assert.That(ramp.Current, Is.EqualTo(0.406f));
            Assert.That(data[0], Is.GreaterThan(0.05f).And.LessThan(0.06f));
            Assert.That(data[data.Length - 1], Is.EqualTo(0.406f));
        }
    }
}
