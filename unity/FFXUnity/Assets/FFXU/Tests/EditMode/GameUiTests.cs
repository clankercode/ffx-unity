using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class GameUiTests
    {
        [Test]
        public void DialogueStripsControlCodesWithoutLosingExpandedNames()
        {
            var view = MessageView.Layout("{COLOR}Received Potion!\n Save\n Leave{END}", 2, 1);
            Assert.That(view.Body, Is.EqualTo("Received Potion!"));
            Assert.That(view.Options, Is.EqualTo(new[] { "Save", "Leave" }));
            Assert.That(view.Cursor, Is.EqualTo(1));
        }

        [TestCase(1280, 720)]
        [TestCase(3840, 2160)]
        [TestCase(1440, 900)]
        public void DialogueFitsAtTheBottomRightOfTheViewport(int width, int height)
        {
            var at = MessageView.Anchor(new Vector2(width, height), new Vector2(400, 120), 512, 448);
            Assert.That(at.x + 400, Is.LessThan(width));
            Assert.That(at.y + 120, Is.LessThan(height));
            Assert.That(at.y, Is.GreaterThan(height * 0.7f));
        }

        [Test]
        public void PointerNeverConfirmsUntilTheGameCursorArrives()
        {
            var action = new CursorIntent();
            action.Set(2, true);
            Assert.That(action.Next(0), Is.EqualTo(0xd0));
            Assert.That(action.Next(1), Is.EqualTo(0xd0));
            Assert.That(action.Next(2), Is.EqualTo(0x1c));
            Assert.That(action.Next(2), Is.Zero);
        }
    }
}
