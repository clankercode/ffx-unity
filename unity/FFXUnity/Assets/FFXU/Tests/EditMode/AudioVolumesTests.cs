// FFXU (lane B470, audio-volumes): every slider and mute reaches the sounds it names, also while the game is held
// (the Esc menu, Settings). The native side scales each bus in FFXU's own mix (native buses::level_census, platform
// tests); these cover the replacement tracks, which Unity plays.
#nullable enable
using System.IO;
using FFXU.Interop;
using FFXU.Runtime.Media;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AudioVolumesTests
    {
        [Test]
        public void PlayerLevelsReplaceTheGameLevelsForEachKind()
        {
            var levels = new[] { 1f, 1f, 1f }; // AudioKind: music, sfx, voice
            AudioReplacementView.PlayerLevels(new[] { 80, 0, 40, 25 }, levels); // AudioVolume: master, music, voice, sfx
            Assert.That(levels[(int)AudioKind.Music], Is.EqualTo(0f));
            Assert.That(levels[(int)AudioKind.Voice], Is.EqualTo(0.4f).Within(1e-6));
            Assert.That(levels[(int)AudioKind.Sfx], Is.EqualTo(0.25f).Within(1e-6));
        }

        [Test]
        public void UnsetPlayerLevelsKeepTheGameLevels()
        {
            var levels = new[] { 0.5f, 0.6f, 0.7f };
            AudioReplacementView.PlayerLevels(new[] { -1, -1, -1, -1 }, levels);
            Assert.That(levels, Is.EqualTo(new[] { 0.5f, 0.6f, 0.7f }));
            AudioReplacementView.PlayerLevels(System.Array.Empty<int>(), levels);
            Assert.That(levels, Is.EqualTo(new[] { 0.5f, 0.6f, 0.7f }));
        }

        /// <summary>The class B470 fixes: a level change waited for the game's next update, and the Esc menu holds the
        /// game. The settings path tells the replacement view at once, and the view applies it before its update gate.</summary>
        [Test]
        public void ALevelChangeIsAppliedWithoutAGameUpdate()
        {
            string runtime = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            string options = File.ReadAllText(Path.Combine(runtime, "UI", "OptionsPanel.cs"));
            int apply = options.IndexOf("internal static void ApplyGameVolumes", System.StringComparison.Ordinal);
            Assert.That(apply, Is.GreaterThan(0));
            int end = options.IndexOf("\n        }", apply, System.StringComparison.Ordinal);
            Assert.That(options.Substring(apply, end - apply), Does.Contain("AudioReplacementView.LevelsChanged()"));

            string view = File.ReadAllText(Path.Combine(runtime, "Media", "AudioReplacementView.cs"));
            int changed = view.IndexOf("if (_levelsChanged)", System.StringComparison.Ordinal);
            int gate = view.IndexOf("if (tick == _update) return;", System.StringComparison.Ordinal);
            Assert.That(changed, Is.GreaterThan(0), "the view checks for a level change");
            Assert.That(gate, Is.GreaterThan(changed), "the level change is applied before the game-update gate");
        }

        /// <summary>B470 review: the live check takes <c>--battle=F,G,N</c> and asks for that battle itself (the flag
        /// alone starts nothing), so the sliders are checked on battle music too; anything else is refused, not ignored.</summary>
        [Test]
        public void TheLiveCheckReadsTheBattleItAsksFor()
        {
            Assert.That(FFXU.Runtime.SelfTests.AudioVolumesTest.ParseBattle("34,0,0"), Is.EqualTo((34, 0, 0)));
            Assert.That(FFXU.Runtime.SelfTests.AudioVolumesTest.ParseBattle(" 8, 0 ,4 "), Is.EqualTo((8, 0, 4)));
            Assert.That(FFXU.Runtime.SelfTests.AudioVolumesTest.ParseBattle(null), Is.Null);
            Assert.That(FFXU.Runtime.SelfTests.AudioVolumesTest.ParseBattle("34,0"), Is.Null);
            Assert.That(FFXU.Runtime.SelfTests.AudioVolumesTest.ParseBattle("a,0,0"), Is.Null);
            Assert.That(FFXU.Runtime.SelfTests.AudioVolumesTest.ParseBattle("-1,0,0"), Is.Null);
        }
    }
}
