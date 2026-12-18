// FFXU (lane B544, autobattle-editor-followups): how a self-test ends whose battle is lost: at once, with the battle
// named, in the log's words.
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // The game's own word is taken for it (its load code is 11 while a battle's game over runs), then the title it
        // is back at; a battle that goes on and a field after a load are each their own case. The title is also where
        // a run starts, so the caller asks only after it asked for its battle (the self-test keeps that to itself).
        [Test]
        public void B544AGameOverIsTheFailLineOfALostBattleAndNothingElse()
        {
            const string battle = "88,0,12", lost = ": the party lost it, so nothing more can be checked";
            const string line = "game over in battle 88,0,12 (devsave 7)" + lost;
            Assert.That(SelfTestGameOver.Line(true, SelfTestGameOver.LoadCode, 0x5b, battle, "7"), Is.EqualTo(line),
                "the game over as it runs, the battle named");
            Assert.That(SelfTestGameOver.Line(false, 0, SelfTestGameOver.TitleMap, battle, "7"), Is.EqualTo(line),
                "back at the title once it is over");
            Assert.That(SelfTestGameOver.Line(true, SelfTestGameOver.LoadCode, 0x5b, battle, ""),
                Is.EqualTo("game over in battle 88,0,12" + lost), "no save named");
            foreach (int code in new[] { 0, 1, 3, 7, 10, 12 })
            {
                Assert.That(SelfTestGameOver.Line(true, code, 0x5b, battle, "7"), Is.Null,
                    "a battle that goes on (load code " + code + ")");
                Assert.That(SelfTestGameOver.Line(false, code, 0x5b, battle, "7"), Is.Null,
                    "the field after a load is no game over (load code " + code + ")");
            }
        }
    }
}
