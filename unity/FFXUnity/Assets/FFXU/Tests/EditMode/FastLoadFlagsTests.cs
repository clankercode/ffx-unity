// FFXU (review of lane B206, load-stalls): the player flags that reach the native load-stall hooks' switches.
#nullable enable
using System.Linq;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class FastLoadFlagsTests
    {
        private static string[] Env(params string[] args) =>
            GameSettings.FastLoadEnv(new[] { "FFXUnity.x86_64" }.Concat(args).ToArray())
                .Select(p => p.Name + "=" + p.Value).ToArray();

        [Test]
        public void NoFlagsLeaveTheHooksOnWithoutVerify()
        {
            Assert.That(Env(), Is.Empty);
            Assert.That(Env("--devsave=73", "--no-fast-paths"), Is.Empty);
        }

        [Test]
        public void NoFastLoadTurnsTheHooksOff()
        {
            Assert.That(Env("--no-fast-load"), Is.EqualTo(new[] { "FFXU_FAST_LOAD=0" }));
        }

        [Test]
        public void FastLoadVerifyTurnsTheCheckOn()
        {
            Assert.That(Env("--fast-load-verify"), Is.EqualTo(new[] { "FFXU_FAST_LOAD_VERIFY=1" }));
        }

        [Test]
        public void BothFlagsSetBoth()
        {
            Assert.That(Env("--fast-load-verify", "--no-fast-load"),
                Is.EquivalentTo(new[] { "FFXU_FAST_LOAD=0", "FFXU_FAST_LOAD_VERIFY=1" }));
        }

        [Test]
        public void LookAlikeFlagsDoNothing()
        {
            Assert.That(Env("--no-fast-loads", "--no-fast-load=1", "-no-fast-load", "--fast-load"), Is.Empty);
        }
    }
}
