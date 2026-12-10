// FFXU (lane B213, selftest-fixes): the multipart check's scripted-battle rule.
using FFXU.Api;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class MultipartBattleSelfTestTests
    {
        private static Snapshot Battle(bool talking = true)
        {
            var s = new Snapshot { World = new World { Battle = true } };
            // A battle's dialogue: open, waiting for Confirm, no cursor (not a choice).
            if (talking) s.Messages.Add(new Message { Window = 0, State = 2, Mode = 0x10, Choice = -1, Text = new byte[] { 0x50, 0x51 } });
            return s;
        }

        [Test]
        public void ScriptedDialogueHoldsTheMenuOnlyWhenTheWorldIsDrawnAndTheMenuIsClosed()
        {
            // The battle's world is drawn, the command menu is not open and a message window is: the game talks
            // instead of letting the player choose.
            Assert.That(MultipartBattleSelfTest.ScriptedDialogueHoldsTheMenu(Battle(), commandMenuOpen: false, worldReady: true), Is.True);
            // The command menu is open (the dialogue is beside it, an ordinary battle's banter): not scripted-only.
            Assert.That(MultipartBattleSelfTest.ScriptedDialogueHoldsTheMenu(Battle(), commandMenuOpen: true, worldReady: true), Is.False);
            // No dialogue: the battle is still loading its intro, nothing to read.
            Assert.That(MultipartBattleSelfTest.ScriptedDialogueHoldsTheMenu(Battle(talking: false), commandMenuOpen: false, worldReady: true), Is.False);
            // The world is not drawn yet (the battle map is loading): no menu is expected.
            Assert.That(MultipartBattleSelfTest.ScriptedDialogueHoldsTheMenu(Battle(), commandMenuOpen: false, worldReady: false), Is.False);
        }

        [Test]
        public void TheScriptedSkipWaitsFiveSeconds()
        {
            // Short of the check's 45 s "never reached the menu" limit and its overall timeout, long enough for a
            // line of dialogue to close by itself.
            Assert.That(MultipartBattleSelfTest.ScriptedDialogueSeconds, Is.EqualTo(5.0));
        }
    }
}
