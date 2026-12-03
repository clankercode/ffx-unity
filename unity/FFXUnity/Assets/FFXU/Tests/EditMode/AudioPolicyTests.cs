using NUnit.Framework;
using FFXU.Runtime;

namespace FFXU.Tests
{
    public sealed class AudioPolicyTests
    {
        private static (bool muted, string reason) Decide(bool batch, bool nullDevice, params string[] flags)
        {
            var args = new string[flags.Length + 1];
            args[0] = "player";
            flags.CopyTo(args, 1);
            return AudioPolicy.Decide(args, batch, nullDevice);
        }

        [Test]
        public void ANormalRunPlays()
        {
            Assert.That(Decide(false, false), Is.EqualTo((false, "default")));
            Assert.That(Decide(false, false, "--devsave=7", "--language=en"), Is.EqualTo((false, "default")));
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void BatchModeOrTheNullDeviceIsHeadless(bool batch, bool nullDevice)
        {
            Assert.That(Decide(batch, nullDevice), Is.EqualTo((true, "headless")));
        }

        [TestCase("--selftest")]
        [TestCase("--selftest-movie")]
        [TestCase("--bench=besaid")]
        [TestCase("--shot=view.png")]
        [TestCase("--ux-shots=dir")]
        [TestCase("--world-frame-times=dir")]
        public void SelfEndingRunsAreHeadless(string flag)
        {
            Assert.That(Decide(false, false, flag), Is.EqualTo((true, "headless")));
        }

        [TestCase("--audio")]
        [TestCase("--unmute")]
        public void AudioTurnsAHeadlessRunOn(string flag)
        {
            Assert.That(Decide(true, true, "--selftest-audio", flag), Is.EqualTo((false, "--audio")));
        }

        [Test]
        public void MuteWinsEverywhere()
        {
            Assert.That(Decide(false, false, "--mute"), Is.EqualTo((true, "--mute")));
            Assert.That(Decide(true, false, "--audio", "--mute"), Is.EqualTo((true, "--mute")));
        }

        [Test]
        public void OnlyWholeFlagsCount()
        {
            // "--audio-log" or a value that merely contains a flag does not turn sound on or off
            Assert.That(Decide(true, false, "--audio-log"), Is.EqualTo((true, "headless")));
            Assert.That(Decide(false, false, "--data-dir=--mute"), Is.EqualTo((false, "default")));
        }
    }
}
