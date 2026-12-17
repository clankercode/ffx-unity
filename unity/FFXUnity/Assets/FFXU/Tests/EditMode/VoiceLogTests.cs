// FFXU (lane B510, voice-line-missing): the voice-cue log's flags and how it names a cue and a line.
#nullable enable
using System.Linq;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class VoiceLogTests
    {
        private static string[] Args(params string[] args) =>
            new[] { "FFXUnity.x86_64" }.Concat(args).ToArray();

        private static string[] Env(params string[] args) =>
            GameSettings.VoiceLogEnv(Args(args)).Select(p => p.Name + "=" + p.Value).ToArray();

        [Test]
        public void VoiceLogSetsTheNativeNotesOnlyWithTheFlag()
        {
            Assert.That(Env(), Is.Empty);
            Assert.That(Env("--mute", "--mute-pull", "--devsave=22"), Is.Empty);
            Assert.That(Env("--voice-log"), Is.EqualTo(new[]
            {
                "FFX_AUDIO_LOG=1", "FFXU_FMOD_TRACE=1", "FFX_HOST_NOTES=1", "FFXU_VOICE_LOG=1",
            }));
        }

        [Test]
        public void MutePullIsItsOwnFlag()
        {
            Assert.That(GameSettings.PullsMutedMix(Args()), Is.False);
            Assert.That(GameSettings.PullsMutedMix(Args("--mute")), Is.False);
            Assert.That(GameSettings.PullsMutedMix(Args("--mute-pull")), Is.True);
            Assert.That(GameSettings.PullsMutedMix(Args("--mute", "--mute-pull", "--voice-log")), Is.True);
        }

        [Test]
        public void DescribeNamesTheVoiceCommands()
        {
            // eight words per event: kind, action, command, id, two arguments, one spare, replaced
            Assert.That(VoiceLog.Describe(new[] { 2, 1, 0x10, unchecked((int)0x310c9492), 0, 0, 0, 0 }, 0),
                Is.EqualTo("read id=0x310c9492"));
            Assert.That(VoiceLog.Describe(new[] { 2, 1, 0x0f, 7, 63, 127, 0, 0 }, 0),
                Is.EqualTo("start id=0x00000007 pan=63 vol=127"));
            Assert.That(VoiceLog.Describe(new[] { 2, 1, 0x0a, 7, 0, 0, 0, 0 }, 0), Is.EqualTo("stop id=0x00000007"));
            // a music event is not a voice cue, and the eight words have to fit
            Assert.That(VoiceLog.Describe(new[] { 0, 1, 0x17, 7, 0, 0, 0, 0 }, 0), Is.Null);
            Assert.That(VoiceLog.Describe(new[] { 2, 1, 0x0f, 7, 63, 127, 0, 0 }, 1), Is.Null);
            Assert.That(VoiceLog.Describe(new[] { 2, 1, 0x0f, 7, 63, 127, 0, 0 }, -1), Is.Null);
        }

        [Test]
        public void LineNamesTheSpeakerAndKeepsTheFirstPage()
        {
            string text = "Lulu" + MessageView.SpeakerMark + "Well? Let's go!{01}A second page, never shown";
            Assert.That(VoiceLog.Line(text), Is.EqualTo("Lulu | Well? Let's go!"));
        }

        [Test]
        public void LineWithoutASpeakerMarkTakesTheFirstLineAsTheSpeaker()
        {
            Assert.That(VoiceLog.Line("Tidus\nThe easy way!\nHow else?"), Is.EqualTo("Tidus | The easy way! How else?"));
        }

        [Test]
        public void FirstLineStopsAtTheLineBreakThePageAnd160Characters()
        {
            Assert.That(VoiceLog.FirstLine("Figures.{01}next page"), Is.EqualTo("Figures."));
            Assert.That(VoiceLog.FirstLine("One line\r\nAnother"), Is.EqualTo("One line"));
            Assert.That(VoiceLog.FirstLine(new string('x', 200)), Has.Length.EqualTo(160));
        }

        [Test]
        public void LevelIsTheMixRmsNeverNegative()
        {
            Assert.That(VoiceLog.Level(-1, reset: false), Is.EqualTo(" mix=0.0000"));
            Assert.That(VoiceLog.Level(0.25f, reset: false), Is.EqualTo(" mix=0.2500"));
        }
    }
}
