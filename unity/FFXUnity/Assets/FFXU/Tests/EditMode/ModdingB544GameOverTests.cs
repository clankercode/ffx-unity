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

        // Review: the title-map half alone cannot tell a loss from a flee, a won battle's return, or a load's
        // title return -- each lands off-battle, and the title is where a run starts. The watch gates that half on
        // this battle's code 11, so only a battle that really was lost fails, at once (code 11) or at the title
        // after it. A flee (battle, code 3, field/title), a won battle (results: in battle, code 3), and a second
        // battle after a Reset are each their own case. The battle id is the --battle string as asked.
        [Test]
        public void B544ReviewOnlyAWatchThatSawCode11FailsAtTheTitle()
        {
            const string battle = "88,0,12";
            const string line = "game over in battle 88,0,12 (devsave 7): the party lost it, so nothing more can be checked";
            var w = new SelfTestGameOver.Watch();
            // a flee: in battle at code 3 (leaving), then the title -- never code 11
            w.Note(true, 3);
            Assert.That(w.Line(false, 1, SelfTestGameOver.TitleMap, battle, "7"), Is.Null, "a flee back at the title is no game over");
            Assert.That(w.Lost, Is.False);
            // a won battle: results are in battle at code 3, then the field -- never code 11, never the title loss
            Assert.That(w.Line(true, 3, 0x5b, battle, "7"), Is.Null, "the results screen is no game over");
            Assert.That(w.Line(false, 1, 0x5b, battle, "7"), Is.Null, "a won battle's field is no game over");
            // a real loss: code 11 in battle fails at once, and the title after it too
            w.Note(true, SelfTestGameOver.LoadCode);
            Assert.That(w.Lost, Is.True);
            Assert.That(w.Line(true, SelfTestGameOver.LoadCode, 0x5b, battle, "7"), Is.EqualTo(line), "code 11 fails at once, battle named");
            Assert.That(w.Line(false, 1, SelfTestGameOver.TitleMap, battle, "7"), Is.EqualTo(line), "the title after a seen loss fails");
            Assert.That(w.Line(false, 1, 0x5b, battle, "7"), Is.Null, "off the title map the post-loss half stays null");
            // a fresh battle (loadmid's second) does not inherit the first's loss
            w.Reset();
            Assert.That(w.Lost, Is.False);
            Assert.That(w.Line(false, 1, SelfTestGameOver.TitleMap, battle, "7"), Is.Null, "after Reset the title is no loss");
        }
    }
}
