using NUnit.Framework;
using FFXU.Runtime;
using FFXU.Runtime.Setup;

namespace FFXU.Tests
{
    public sealed class SelfEndingFlagsTests
    {
        [Test]
        public void AllSelfEndingConsumersShareBootsList()
        {
            foreach (string flag in Boot.SelfEndingFlags)
            {
                string[] args = { "player", flag + "=value" };
                Assert.That(Boot.IsSelfEnding(args), Is.True, flag);
                Assert.That(FpsHud.IsAutomated(args), Is.True, flag);
                Assert.That(GameHost.IsToolRun(args), Is.True, flag);
                Assert.That(SetupDiscovery.AutomatedRun(args), Is.True, flag);
            }
        }

        [Test]
        public void FirstRunIsSelfEndingButKeepsTheSetupFlow()
        {
            string[] args = { "player", "--selftest-firstrun" };
            Assert.That(Boot.IsSelfEnding(args), Is.True);
            Assert.That(FpsHud.IsAutomated(args), Is.True);
            Assert.That(SetupDiscovery.AutomatedRun(args), Is.True);
            Assert.That(GameHost.IsToolRun(args), Is.False, "GameHost's one documented exception");
        }

        [Test]
        public void OrdinaryPlayerFlagsAreNotSelfEnding()
        {
            string[] args = { "player", "--fps", "--devsave=7" };
            Assert.That(Boot.IsSelfEnding(args), Is.False);
            Assert.That(FpsHud.IsAutomated(args), Is.False);
            Assert.That(GameHost.IsToolRun(args), Is.False);
            Assert.That(SetupDiscovery.AutomatedRun(args), Is.False);
        }
    }
}