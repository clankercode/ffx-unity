using System;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B163: game speed ×1 while a timed mini-game runs (<see cref="MinigameSpeed"/>). A fake game takes each speed
    /// the rule sets; the saved setting is never part of it.
    /// </summary>
    public sealed class MinigameSpeedTests
    {
        private sealed class Fake
        {
            public readonly MinigameSpeed Rule = new MinigameSpeed();
            public double Speed = 1;
            public double Now;
            public MinigameSpeed.Action Frame(int reason, double dt = 1.0 / 60)
            {
                Now += dt;
                var a = Rule.Tick(reason, Speed, Now, out double target);
                if (a != MinigameSpeed.Action.None) Speed = target;
                return a;
            }
            public void Quiet(double seconds)
            {
                for (double t = 0; t < seconds; t += 0.1) Frame(0, 0.1);
            }
        }

        [Test]
        public void TheJechtShotAtX2DropsToX1AndTheSpeedComesBack()
        {
            var g = new Fake { Speed = 2 };
            Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(1));
            Assert.AreEqual(1, g.Speed);
            Assert.AreEqual(2, g.Rule.Saved);
            for (int i = 0; i < 300; i++) Assert.AreEqual(MinigameSpeed.Action.None, g.Frame(1));
            Assert.AreEqual(1, g.Speed, "held at x1 while it runs");
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(2, g.Speed, "the player's x2 comes back");
            Assert.IsFalse(g.Rule.Held);
        }

        [Test]
        public void ABriefGapBetweenAttemptsKeepsX1()
        {
            var g = new Fake { Speed = 4 };
            g.Frame(1);
            g.Quiet(MinigameSpeed.ReleaseSeconds - 0.5);
            Assert.AreEqual(1, g.Speed, "not back yet");
            g.Frame(1);
            g.Quiet(MinigameSpeed.ReleaseSeconds - 0.5);
            Assert.AreEqual(1, g.Speed, "the gap restarted with the second attempt");
            g.Quiet(1);
            Assert.AreEqual(4, g.Speed);
        }

        [Test]
        public void SpeedsAtOrBelowX1AreLeftAlone()
        {
            foreach (double s in new[] { 0.25, 0.5, 1.0 })
            {
                var g = new Fake { Speed = s };
                Assert.AreEqual(MinigameSpeed.Action.None, g.Frame(2));
                Assert.AreEqual(s, g.Speed);
                g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
                Assert.AreEqual(s, g.Speed);
                Assert.IsFalse(g.Rule.Held);
            }
        }

        [Test]
        public void ASpeedThePlayerChoseDuringTheMinigameIsKept()
        {
            var g = new Fake { Speed = 2 };
            g.Frame(3);
            g.Speed = 1.5; // the player pressed a speed key during the match
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(1.5, g.Speed, "never overwritten with the old speed");
            Assert.IsFalse(g.Rule.Held);
        }

        [Test]
        public void ResetForgetsTheHoldWithoutRestoring()
        {
            var g = new Fake { Speed = 8 };
            g.Frame(4);
            g.Rule.Reset();
            g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(1, g.Speed);
            g.Speed = 8;
            Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(4), "a new hold starts fresh");
        }

        [Test]
        public void DropsToOneAndRestoresNewSpeeds3x12xAnd16x()
        {
            foreach (double speed in new[] { 3.0, 12.0, 16.0 })
            {
                var g = new Fake { Speed = speed };
                Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(1), $"x{speed} drops on raw-pad minigame");
                Assert.AreEqual(1.0, g.Speed);
                g.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
                Assert.AreEqual(speed, g.Speed, $"x{speed} restores after quiet release");
                Assert.AreEqual("Game speed ×" + UserSettings.SpeedNumber(speed),
                    UserSettings.SpeedNotices[UserSettings.SpeedIndex(g.Speed)]);
            }
        }

        [Test]
        public void ReasonsHaveNames()
        {
            Assert.AreEqual("a raw-pad loop", MinigameSpeed.ReasonName(1));
            Assert.AreEqual("an Overdrive window", MinigameSpeed.ReasonName(2));
            Assert.AreEqual("a booster map", MinigameSpeed.ReasonName(3));
            Assert.AreEqual("booster magic", MinigameSpeed.ReasonName(4));
            Assert.AreEqual("a game clock", MinigameSpeed.ReasonName(5));
            Assert.AreEqual("a blitzball match", MinigameSpeed.ReasonName(6));
            Assert.AreEqual("a challenge loop", MinigameSpeed.ReasonName(7));
            Assert.AreEqual("a patrol", MinigameSpeed.ReasonName(8));
            Assert.AreEqual("the conveyor", MinigameSpeed.ReasonName(9));
            Assert.AreEqual("the lightning dodge", MinigameSpeed.ReasonName(10));
            Assert.AreEqual("none", MinigameSpeed.ReasonName(0));
        }

        // Lane B248 (thunder-plains): the owner, 2026-12-11: the lightning dodge dropped the speed to x1; it is a setting
        // now, off by default. The rule itself is native/ffx-unity-core/src/minigame.rs (reason 10 by the event's name).
        [Test]
        public void TheLightningDodgeKeepsThePlayersSpeedUnlessItsSettingIsOn()
        {
            Assert.AreEqual(0, MinigameSpeed.Effective(10, false), "off: the dodge's reason is no hold");
            Assert.AreEqual(10, MinigameSpeed.Effective(10, true), "on: the dodge holds like the other mini-games");
            for (int r = 0; r <= 12; r++)
            {
                if (r == 10) continue;
                Assert.AreEqual(r, MinigameSpeed.Effective(r, false), "reason " + r + " is the game's own marker");
                Assert.AreEqual(r, MinigameSpeed.Effective(r, true), "reason " + r + " is the game's own marker");
            }

            var off = new Fake { Speed = 2 };
            for (int i = 0; i < 300; i++) Assert.AreEqual(MinigameSpeed.Action.None, off.Frame(MinigameSpeed.Effective(10, false)));
            Assert.AreEqual(2, off.Speed, "the dodge never dropped the player's x2");
            Assert.IsFalse(off.Rule.Held);

            var on = new Fake { Speed = 2 };
            Assert.AreEqual(MinigameSpeed.Action.Drop, on.Frame(MinigameSpeed.Effective(10, true)));
            Assert.AreEqual(1, on.Speed);
            Assert.AreEqual(10, on.Rule.Reason);
            on.Quiet(MinigameSpeed.ReleaseSeconds + 0.2);
            Assert.AreEqual(2, on.Speed, "on: the speed comes back as after any mini-game");

            // the Jecht Shot is not the dodge: its raw-pad loop still holds with the setting off
            var shot = new Fake { Speed = 2 };
            Assert.AreEqual(MinigameSpeed.Action.Drop, shot.Frame(MinigameSpeed.Effective(1, false)));
            Assert.AreEqual(1, shot.Speed);
        }

        [Test]
        public void LightningDodgeSettingDefaultsOffPersistsAndTakesTheCommandLine()
        {
            var defaults = new UserSettings();
            Assert.IsFalse(defaults.LightningDodgeAtOne, "the dodge keeps the player's speed by default");
            Assert.IsTrue(defaults.WithOverrides(n => n == "lightning-dodge-1x" ? "on" : null, _ => false).LightningDodgeAtOne,
                "--lightning-dodge-1x=on");
            var saved = new UserSettings { LightningDodgeAtOne = true };
            Assert.IsFalse(saved.WithOverrides(n => n == "lightning-dodge-1x" ? "off" : null, _ => false).LightningDodgeAtOne,
                "--lightning-dodge-1x=off overrides the saved setting");
            Assert.IsTrue(saved.WithOverrides(n => n == "lightning-dodge-1x" ? "bogus" : null, _ => false).LightningDodgeAtOne,
                "an unknown value keeps the saved setting");
            Assert.IsTrue(saved.WithOverrides(n => n == "lightning-dodge-1x" ? "1" : null, _ => false).LightningDodgeAtOne);
            string dir = Path.Combine(Path.GetTempPath(), "ffxu-lightning-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                saved.Save(dir);
                Assert.IsTrue(UserSettings.Load(dir).LightningDodgeAtOne, "the choice persists through Save/Load");
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void GamePageHasALightningDodgeRowThatToggles()
        {
            bool savedBefore = UserSettings.Current.LightningDodgeAtOne;
            GameObject host = null;
            try
            {
                UserSettings.Current.LightningDodgeAtOne = false;
                host = new GameObject("Lightning dodge options test");
                var ui = host.AddComponent<Ui>();
                var view = new PauseView(new VisualElement(), ui);
                view.OpenForTest();
                var options = view.Options;
                options.Show(null, null);
                options.SetCategory(OptionsPanel.GamePage);

                Assert.IsTrue(options.TryRowTextForTest(OptionsPanel.GamePage, "Lightning dodge", out string initial),
                    "Settings › Game has the Lightning dodge row");
                StringAssert.Contains("Player's speed", initial);
                Assert.IsTrue(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Lightning dodge", 1));
                Assert.IsTrue(UserSettings.Current.LightningDodgeAtOne, "stepping switches the setting on");
                Assert.IsTrue(options.TryRowTextForTest(OptionsPanel.GamePage, "Lightning dodge", out string on));
                StringAssert.Contains("x1", on);
                Assert.IsTrue(options.FocusAndStepRowForTest(OptionsPanel.GamePage, "Lightning dodge", 1));
                Assert.IsFalse(UserSettings.Current.LightningDodgeAtOne, "stepping again switches it back off");
            }
            finally
            {
                UserSettings.Current.LightningDodgeAtOne = savedBefore;
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        // ---- lane B418 (pause-menu-polish): the game's menus at x1 ----

        [Test]
        public void TheTriangleMenuAtX3RunsAtX1AndGivesX3BackOnClose()
        {
            var g = new Fake { Speed = 3 };
            int menu = MinigameSpeed.MenuReasonOf(0x2, battle: false); // the owner's report 2208: MainMask 2 at x3
            Assert.AreEqual(MinigameSpeed.MenuReason, menu);
            Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(menu));
            Assert.AreEqual(1, g.Speed, "x1 while the menu is open");
            for (int i = 0; i < 120; i++) g.Frame(menu);
            Assert.AreEqual(1, g.Speed);
            g.Quiet(MinigameSpeed.MenuReleaseSeconds + 0.15);
            Assert.AreEqual(3, g.Speed, "the player's x3 comes back soon after the menu closes");
            Assert.Less(MinigameSpeed.MenuReleaseSeconds, 0.5, "a menu gives the speed back quickly");
            Assert.IsFalse(MinigameSpeed.Announced(MinigameSpeed.MenuReason), "no notice for a menu");
            Assert.IsTrue(MinigameSpeed.Announced(1));
        }

        [Test]
        public void TheMenusHeldAtX1AreTheOnesWhereSpeedIsUseless()
        {
            foreach (uint held in new uint[] { 0x2, 0x400, 0x1000, 0x2000, 0x4000, 0x8000, 0x10000 })
                Assert.AreEqual(MinigameSpeed.MenuReason, MinigameSpeed.MenuReasonOf(held, false), $"0x{held:x} is held");
            foreach (uint kept in new uint[] { 0, 0x20000, 0x80000, 0x400000 })
                Assert.AreEqual(0, MinigameSpeed.MenuReasonOf(kept, false), $"0x{kept:x} keeps the player's speed");
            Assert.AreEqual(0, MinigameSpeed.MenuReasonOf(0x2, battle: true), "never in a battle");
        }

        [Test]
        public void EveryHeldMenuGivesTheSpeedBackOnEveryWayOut()
        {
            // Triangle, config, the two shops, name entry, save and load (review of B418, the lead's list)
            foreach (uint menu in new uint[] { 0x2, 0x400, 0x1000, 0x2000, 0x4000, 0x8000, 0x10000 })
            {
                // closed: back after the short release
                var g = new Fake { Speed = 3 };
                Assert.AreEqual(MinigameSpeed.Action.Drop, g.Frame(MinigameSpeed.MenuReasonOf(menu, false)), $"0x{menu:x} drops");
                Assert.AreEqual(1, g.Speed);
                g.Quiet(MinigameSpeed.MenuReleaseSeconds + 0.15);
                Assert.AreEqual(3, g.Speed, $"0x{menu:x} closed: x3 back");

                // handed to another held menu (Triangle -> save menu): x1 throughout, x3 once at the end
                g = new Fake { Speed = 3 };
                g.Frame(MinigameSpeed.MenuReasonOf(0x2, false));
                for (int i = 0; i < 30; i++) g.Frame(MinigameSpeed.MenuReasonOf(menu, false));
                Assert.AreEqual(1, g.Speed, $"Triangle then 0x{menu:x}: still x1");
                g.Quiet(MinigameSpeed.MenuReleaseSeconds + 0.15);
                Assert.AreEqual(3, g.Speed, $"Triangle then 0x{menu:x} closed: x3 back");

                // a battle starts with the menu's bit still set: never held in a battle, so the speed comes back
                g = new Fake { Speed = 3 };
                g.Frame(MinigameSpeed.MenuReasonOf(menu, false));
                for (int i = 0; i < 60; i++) g.Frame(MinigameSpeed.MenuReasonOf(menu, battle: true));
                Assert.AreEqual(3, g.Speed, $"0x{menu:x} into a battle: x3 back, never stuck at x1");
            }
        }

        [Test]
        public void ASlotThatKeepsTheSpeedWinsOverTheMainMenuBit()
        {
            // the sphere grid opens and closes with 0x80002 (board slot over the main menu, FieldMenuBackdropTests):
            // Move & Sweep must not drop to x1 for those frames and come back 0.3 s later
            foreach (uint kept in new uint[] { 0x20000, 0x80000, 0x400000 })
                Assert.AreEqual(0, MinigameSpeed.MenuReasonOf(kept | 0x2, false), $"0x{kept | 0x2:x} keeps the player's speed");
        }

        [Test]
        public void AMenuChangeOfSpeedIsThePlayersToKeep()
        {
            var g = new Fake { Speed = 2 };
            g.Frame(MinigameSpeed.MenuReason);
            g.Speed = 4; // chose x4 while the menu was open
            g.Quiet(1);
            Assert.AreEqual(4, g.Speed, "never overwrites the player's own choice");
        }

        [Test]
        public void AMiniGameAfterAMenuKeepsTheMiniGamesLongRelease()
        {
            var g = new Fake { Speed = 2 };
            g.Frame(MinigameSpeed.MenuReason);
            g.Frame(1); // a raw-pad loop straight after the menu: one hold, its reason now the mini-game's
            Assert.AreEqual(1, g.Rule.Reason);
            g.Quiet(MinigameSpeed.MenuReleaseSeconds + 0.2);
            Assert.AreEqual(1, g.Speed, "the mini-game's gap rule, not the menu's");
            g.Quiet(MinigameSpeed.ReleaseSeconds);
            Assert.AreEqual(2, g.Speed);
        }
    }
}
