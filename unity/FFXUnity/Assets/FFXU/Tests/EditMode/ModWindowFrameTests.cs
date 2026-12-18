// FFXU (lane B291, capture-helper): a padded mod window lays its contents out from the left edge (the default
// stretch). With align-items Auto, UI Toolkit placed them flex-end, so a window wider than its contents (min-width
// 160, or a set width) drew them against its right edge. EditMode has no panel to lay out in, so this checks the
// style the frame sets.
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class ModWindowFrameTests
    {
        [TestCase(0f)]
        [TestCase(230f)]
        public void PaddedWindowLeavesAlignItemsAtTheDefaultStretch(float width)
        {
            var root = new VisualElement();
            root.style.alignItems = new StyleEnum<Align>(StyleKeyword.Auto); // what an older frame left behind
            ModWindowFrame.Apply(root, bare: false, width);
            var align = root.style.alignItems;
            Assert.That(align.keyword, Is.Not.EqualTo(StyleKeyword.Auto),
                "Auto puts a narrow window's contents flush against its right edge");
            Assert.That(align.keyword == StyleKeyword.Null || align.value == Align.Stretch, Is.True,
                $"padded windows stretch their rows from the left (got {align.keyword}/{align.value})");
            Assert.That(root.ClassListContains("ui-panel"), Is.True);
        }

        // B464 sent back: stacked mod windows were see-through. Every framed style, in both looks, must be
        // opaque, or the text of the window behind reads through the one in front. Bare windows have no frame
        // and stay clear.
        [Test]
        public void FramedWindowsAreOpaqueInBothLooks()
        {
            foreach (bool classic in new[] { false, true })
            foreach (var style in new[] { ModWindowStyle.Default, ModWindowStyle.Blitz })
            {
                var root = new VisualElement();
                ModWindowFrame.Apply(root, bare: false, 0f, style, classic);
                Assert.That(root.style.backgroundColor.value.a, Is.EqualTo(1f),
                    $"{style}, classic={classic}: a framed window must not let the window behind show through");
            }

            var bare = new VisualElement();
            ModWindowFrame.Apply(bare, bare: true, 0f);
            Assert.That(bare.style.backgroundColor.value.a, Is.EqualTo(0f), "a bare window has no frame to make opaque");
        }

        [Test]
        public void BareWindowCentresItsContentsAndSwitchingBackToPaddedUnsetsIt()
        {
            var root = new VisualElement();
            ModWindowFrame.Apply(root, bare: true, 0f);
            Assert.That(root.style.alignItems.value, Is.EqualTo(Align.Center));
            Assert.That(root.ClassListContains("ui-panel"), Is.False);
            ModWindowFrame.Apply(root, bare: false, 0f);
            Assert.That(root.style.alignItems.keyword, Is.EqualTo(StyleKeyword.Null));
            Assert.That(root.style.minWidth.value.value, Is.EqualTo(160f));
        }

        // review B291: in a window the label and value fill (the encounters mod's "Gold Element" HP bar), the bar's head
        // drew them touching; the value keeps a gap from the label, as a row's value does.
        [Test]
        public void BarHeadKeepsAGapBetweenLabelAndValue()
        {
            var head = ModWindowFrame.BarHead(new Label("Gold Element"), new Label("1200 / 1200"));
            Assert.That(head.childCount, Is.EqualTo(2), "label, then value");
            Assert.That(head.style.justifyContent.value, Is.EqualTo(Justify.SpaceBetween));
            Assert.That(head[1].style.marginLeft.value.value, Is.GreaterThanOrEqualTo(8f),
                "the value keeps a gap from the label");
        }
    }
}
