using NUnit.Framework;
using FFXU.Runtime.UI;

namespace FFXU.Tests
{
    /// <summary>The cursor shows in every menu, and in play until the mouse is idle (the owner, 2026-12-04).</summary>
    public sealed class CursorPolicyTests
    {
        [Test]
        public void MenuAlwaysShowsIt()
        {
            double last = 0;
            Assert.That(CursorPolicy.Visible(true, true, false, 100, ref last), Is.True, "a menu shows it however long the mouse was idle");
            Assert.That(last, Is.EqualTo(100));
        }

        [Test]
        public void PlayHidesItAfterTheIdleTime()
        {
            double last = 10;
            Assert.That(CursorPolicy.Visible(false, true, false, 10 + CursorPolicy.HideAfter - 0.1, ref last), Is.True);
            Assert.That(CursorPolicy.Visible(false, true, false, 10 + CursorPolicy.HideAfter, ref last), Is.False);
        }

        [Test]
        public void UsingTheMouseShowsItAgain()
        {
            double last = 0;
            Assert.That(CursorPolicy.Visible(false, true, false, 50, ref last), Is.False);
            Assert.That(CursorPolicy.Visible(false, true, true, 50, ref last), Is.True);
            Assert.That(CursorPolicy.Visible(false, true, false, 51, ref last), Is.True, "the idle count starts from the last use");
        }

        [Test]
        public void LeavingAMenuStartsTheIdleCount()
        {
            double last = 0;
            CursorPolicy.Visible(true, true, false, 30, ref last);
            Assert.That(CursorPolicy.Visible(false, true, false, 31, ref last), Is.True, "no hide the moment a menu closes");
            Assert.That(CursorPolicy.Visible(false, true, false, 30 + CursorPolicy.HideAfter, ref last), Is.False);
        }

        [Test]
        public void AutoHideOffKeepsItShown()
        {
            double last = 0;
            Assert.That(CursorPolicy.Visible(false, false, false, 1000, ref last), Is.True);
        }

        [Test]
        public void AMenuListWithNoRowsIsNotShown()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new MenuList(root, "test", false);
            Assert.That(list.Shown, Is.False, "never presented");
            list.Present(new[] { "One", "Two" }, 0);
            list.Present(System.Array.Empty<string>(), -1);
            Assert.That(list.Shown, Is.False, "rows built, none shown");
        }

        [Test]
        public void AListMovedOffScreenIsNotShown()
        {
            var panel = new UnityEngine.Rect(0, 0, 1920, 1080);
            Assert.That(MenuList.OnScreen(new UnityEngine.Rect(800, 400, 300, 200), panel), Is.True, "on screen");
            Assert.That(MenuList.OnScreen(new UnityEngine.Rect(-100000 + 800, 400, 300, 200), panel), Is.False,
                "the Esc menu's hidden layer (translate -100000)");
            Assert.That(MenuList.OnScreen(new UnityEngine.Rect(800, 400, 0, 0), panel), Is.False, "no size");
        }

        [Test]
        public void HidesAfterTwoToThreeSeconds()
        {
            Assert.That(CursorPolicy.HideAfter, Is.InRange(2.0, 3.0));
        }
    }
}
