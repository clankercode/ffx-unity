using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Lane B30: which game states show the field menu's backdrop, and its fade.</summary>
    public sealed class FieldMenuBackdropTests
    {
        private static Snapshot Field()
        {
            var s = new Snapshot { Save = new Save { Valid = true } };
            s.World.PlayerControl = true;
            return s;
        }

        [TestCase(0x2u, TestName = "the main menu")]
        [TestCase(0x3u, TestName = "the main menu and its window")]
        [TestCase(0x8u, TestName = "Items")]
        [TestCase(0x4u, TestName = "Abilities")]
        [TestCase(0x10u, TestName = "Equipment")]
        [TestCase(0x400u, TestName = "Configuration")]
        [TestCase(0x200000u, TestName = "Overdrive")]
        public void TheBackdropShowsBehindTheFieldMenu(uint mask)
        {
            var s = Field();
            s.Menus.MainMask = mask;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false), Is.True);
        }

        [TestCase(0x1000u, TestName = "the weapon shop")]
        [TestCase(0x2000u, TestName = "the item shop")]
        [TestCase(0x4000u, TestName = "name entry")]
        [TestCase(0x20000u, TestName = "the battle results")]
        [TestCase(0x80000u, TestName = "the sphere grid's board")]
        [TestCase(0x400000u, TestName = "menu mode 0x800000's slot")]
        [TestCase(0x8000u, TestName = "the game's save menu")]
        [TestCase(0x10000u, TestName = "the game's load menu")]
        [TestCase(0x4001u, TestName = "name entry beside the main window's slot")]
        [TestCase(0x1002u, TestName = "a shop beside a field menu bit")]
        [TestCase(0x8002u, TestName = "the save menu over the main menu")]
        [TestCase(0x80002u, TestName = "the sphere grid's board over the main menu")]
        [TestCase(0u, TestName = "no menu")]
        public void TheBackdropStaysOffOtherScreens(uint mask)
        {
            var s = Field();
            s.Menus.MainMask = mask;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: false), Is.False);
        }

        [Test]
        public void TheClassicLookKeepsThePlainMenu()
        {
            var s = Field();
            s.Menus.MainMask = 0x2;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: true, escOpen: false), Is.False);
        }

        [Test]
        public void TheEscMenuTakesTheBackdropOver()
        {
            var s = Field();
            s.Menus.MainMask = 0x2;
            Assert.That(FieldMenuBackdrop.Shows(s, classic: false, escOpen: true), Is.False, "one backdrop, not two stacked");
        }

        [Test]
        public void NoBackdropWithoutAFieldToBlur()
        {
            var battle = Field();
            battle.Menus.MainMask = 0x2;
            battle.World.Battle = true;
            Assert.That(FieldMenuBackdrop.Shows(battle, false, false), Is.False, "the battle's menus are not the field menu");

            var save = Field();
            save.Menus.MainMask = 0x2;
            save.Menus.SaveState = 1;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.False, "a save screen");
            save.Menus.SaveState = 0x15;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.False, "the Al Bhed sphere's save merge");
            save.Menus.SaveState = 0xa;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.True, "the save machine's idle value after a save");
            save.Menus.SaveState = 0x14;
            Assert.That(FieldMenuBackdrop.Shows(save, false, false), Is.True, "the sphere merge's end state is play");

            var grid = Field();
            grid.Menus.MainMask = 0x2;
            grid.SphereGrid.Open = true;
            Assert.That(FieldMenuBackdrop.Shows(grid, false, false), Is.False, "the sphere grid's board");

            var gameMenu = Field();
            gameMenu.Menus.MainMask = 0x2;
            gameMenu.Menus.EscMenu = true;
            Assert.That(FieldMenuBackdrop.Shows(gameMenu, false, false), Is.False, "the game's own Esc menu");

            var noSave = Field();
            noSave.Save.Valid = false;
            noSave.Menus.MainMask = 0x2;
            Assert.That(FieldMenuBackdrop.Shows(noSave, false, false), Is.False, "no field menu without a game in play");
        }

        [Test]
        public void ABackdropThatStartsCutsTheOtherBackdropsGlass()
        {
            // the Esc menu closed back onto the field menu: its glass eases out while the field's starts
            var esc = new PcMenuBackdrop(new UnityEngine.UIElements.VisualElement());
            var field = new PcMenuBackdrop(new UnityEngine.UIElements.VisualElement());
            try
            {
                esc.EaseOutForTest(.8f);
                field.Start();
                Assert.That(esc.GlassFade, Is.EqualTo(0f), "one glass at a time, not two stacked for the fade");
                Assert.That(esc.GlassTarget, Is.EqualTo(0f));
                field.Stop();
                // and the other way: the Esc menu opened just after the field menu closed
                field.EaseOutForTest(.5f);
                esc.Start();
                Assert.That(field.GlassFade, Is.EqualTo(0f));
                esc.Stop();
                // a menu reopened while its own glass eases out keeps it (its open starts again from the still)
                esc.EaseOutForTest(.5f);
                esc.Start();
                Assert.That(esc.GlassFade, Is.EqualTo(.5f));
                esc.Stop();
            }
            finally { esc.Dispose(); field.Dispose(); }
        }

        [Test]
        public void TheFieldBackdropFadesLikeTheEscMenus()
        {
            Assert.That(PcMenuBackdrop.FadeSeconds, Is.EqualTo(.2f));
            foreach (float rate in new[] { 30f, 60f, 144f })
            {
                float open = 0f;
                int frames = 0;
                while (open < 1f && frames < 1000)
                {
                    open = PcMenuBackdrop.Step(open, PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: true, live: false), 1f / rate);
                    frames++;
                }
                Assert.That(frames / rate, Is.EqualTo(.2f).Within(1.01f / rate), "opening at " + rate + " frames a second");
                float close = open;
                frames = 0;
                while (close > 0f && frames < 1000)
                {
                    close = PcMenuBackdrop.Step(close, PcMenuBackdrop.FadeTarget(MenuBackground.Glass, started: false, live: false), 1f / rate);
                    frames++;
                }
                Assert.That(frames / rate, Is.EqualTo(.2f).Within(1.01f / rate), "and closing");
            }
            Assert.That(PcMenuBackdrop.Ease(0f), Is.EqualTo(0f));
            Assert.That(PcMenuBackdrop.Ease(1f), Is.EqualTo(1f));
            Assert.That(PcMenuBackdrop.Ease(.5f), Is.EqualTo(.5f));
        }
    }
}