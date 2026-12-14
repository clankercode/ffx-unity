// FFXU (review of lane B351, sins-speed): the player flag that reaches the native speed-up chain's A/B switch.
// A player can't be given environment variables through tools/test-box.sh (not published), so the "before" of B351's A/B
// (the game's own Sg_CanSpeedUp answer kept above x1) needs a command-line flag.
#nullable enable
using System.Linq;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class SpeedUpFlagsTests
    {
        private static string[] Env(params string[] args) =>
            GameSettings.SpeedUpEnv(new[] { "FFXUnity.x86_64" }.Concat(args).ToArray())
                .Select(p => p.Name + "=" + p.Value).ToArray();

        [Test]
        public void NoFlagFoldsTheTicksAboveX1()
        {
            Assert.That(Env(), Is.Empty);
            Assert.That(Env("--devsave=109", "--speed=2", "--no-fast-load"), Is.Empty);
        }

        [Test]
        public void SpeedUpRefusalsKeepsTheGamesAnswer()
        {
            Assert.That(Env("--speed-up-refusals"), Is.EqualTo(new[] { "FFXU_SPEED_UP_REFUSALS=1" }));
        }

        [Test]
        public void LookAlikeFlagsDoNothing()
        {
            Assert.That(Env("--speed-up-refusal", "--speed-up-refusals=0", "-speed-up-refusals", "--speed-up"), Is.Empty);
        }
    }
}
