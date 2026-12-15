using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B16 (pickup-toasts): the toast feed, the core's claim layout and the setting's overrides.</summary>
    public sealed class PickupFeedTests
    {
        private static PickupFeed Feed() => new PickupFeed(new VisualElement());

        [Test]
        public void RowsSayTheCountAndGil()
        {
            Assert.That(PickupFeed.Text(2, "Potion", 2), Is.EqualTo("Potion ×2"));
            Assert.That(PickupFeed.Text(2, "Potion", 1), Is.EqualTo("Potion"));
            Assert.That(PickupFeed.Text(0, "", 1000), Is.EqualTo("1,000 gil"));
            Assert.That(PickupFeed.Text(10, "Al Bhed Primer", 1), Is.EqualTo("Al Bhed Primer"));
            Assert.That(PickupFeed.Text(5, "Rod of Wisdom", 1), Is.EqualTo("Rod of Wisdom"));
        }

        [Test]
        public void IdenticalPickupsWithinASecondMerge()
        {
            var feed = Feed();
            feed.Add(2, 0x2000, 2, "Potion", 10);
            feed.Add(2, 0x2000, 2, "Potion", 10.8);
            Assert.That(feed.Count, Is.EqualTo(1));
            Assert.That(feed.RowText(0), Is.EqualTo("Potion ×4"));
            feed.Add(2, 0x2000, 1, "Potion", 12.5); // more than a second after the last merge
            Assert.That(feed.Count, Is.EqualTo(2));
            feed.Add(5, 0x48, 1, "Rod", 12.6);
            feed.Add(5, 0x48, 1, "Rod", 12.7); // two pieces of equipment are two rows
            Assert.That(feed.Count, Is.EqualTo(4));
        }

        [Test]
        public void DifferentToastsWithinASecondAreTwoRows()
        {
            // lane B396: mod toasts all come as id 0 of their kind; two different messages close together (a mod
            // stopped for its budget, then another mod's refusal) are two rows, never one row with the first's words
            var feed = Feed();
            feed.Add(10, 0, 1, "Slow Poke took too long", 20);
            feed.Add(10, 0, 1, "Primer Helper: cheats are off", 20.4);
            Assert.That(feed.Count, Is.EqualTo(2));
            Assert.That(feed.RowText(0), Is.EqualTo("Slow Poke took too long"));
            Assert.That(feed.RowText(1), Is.EqualTo("Primer Helper: cheats are off"));
            feed.Add(1, 0, 1, "Mod A: saved", 21);
            feed.Add(1, 0, 1, "Mod A: saved", 21.3); // the same words again still merge
            Assert.That(feed.Count, Is.EqualTo(3));
            Assert.That(feed.RowText(2), Is.EqualTo("Mod A: saved"));
        }

        [Test]
        public void AtMostFourRowsNewestAtTheBottom()
        {
            var feed = Feed();
            for (uint i = 0; i < 6; i++) feed.Add(2, 0x2000 + i, 1, "Item " + i, 1 + 2 * i);
            Assert.That(feed.Count, Is.EqualTo(PickupFeed.MaxRows));
            Assert.That(feed.RowText(0), Is.EqualTo("Item 2"));
            Assert.That(feed.RowText(3), Is.EqualTo("Item 5"));
        }

        [Test]
        public void RowsStayThreeSecondsKeyItemsLonger()
        {
            var feed = Feed();
            feed.Add(2, 0x2000, 1, "Potion", 0);
            feed.Add(10, 0xa025, 1, "Primer", 0);
            feed.Render(PickupFeed.Stay - 0.01);
            Assert.That(feed.Count, Is.EqualTo(2));
            feed.Render(PickupFeed.Stay + 0.01);
            Assert.That(feed.Count, Is.EqualTo(1));
            Assert.That(feed[0].Kind, Is.EqualTo(10));
            feed.Render(PickupFeed.KeyStay + 0.01);
            Assert.That(feed.Count, Is.EqualTo(0));
        }

        [Test]
        public void ACoveredFeedKeepsItsRowsTime()
        {
            var feed = Feed();
            feed.Add(2, 0x2000, 1, "Potion", 0);
            feed.Cover(true, 1);
            feed.Render(30); // a long menu: nothing is dropped while covered
            Assert.That(feed.Count, Is.EqualTo(1));
            feed.Cover(false, 31); // the 2 s it had left start again
            feed.Render(31 + PickupFeed.Stay - 1 - 0.01);
            Assert.That(feed.Count, Is.EqualTo(1));
            feed.Render(31 + PickupFeed.Stay - 1 + 0.01);
            Assert.That(feed.Count, Is.EqualTo(0));
        }

        [Test]
        public void APickupUnderCoverGetsItsFullTimeAfter()
        {
            var feed = Feed();
            feed.Cover(true, 10);
            feed.Add(2, 0x2000, 1, "Potion", 25); // arrives during a fight
            feed.Cover(false, 40);
            Assert.That(feed[0].Shown, Is.EqualTo(40).Within(1e-9));
            feed.Render(40 + PickupFeed.Stay - 0.01);
            Assert.That(feed.Count, Is.EqualTo(1));
        }

        [Test]
        public void TheCoresClaimsParse()
        {
            var bytes = new byte[2 * 24];
            for (int k = 0; k < 2; k++)
            {
                int o = 24 * k;
                System.BitConverter.GetBytes(500u + (uint)k).CopyTo(bytes, o);
                bytes[o + 4] = 2; bytes[o + 5] = 1; bytes[o + 6] = 1; bytes[o + 7] = 3;
                System.BitConverter.GetBytes(0x200au).CopyTo(bytes, o + 8);
                System.BitConverter.GetBytes(2u).CopyTo(bytes, o + 12);
                System.BitConverter.GetBytes((ushort)9).CopyTo(bytes, o + 16);
                bytes[o + 20] = 0x50; bytes[o + 21] = 0x51; bytes[o + 22] = 0x52;
            }
            var claims = new List<PickupClaim>();
            FfxGame.ParsePickups(bytes, claims);
            Assert.That(claims, Has.Count.EqualTo(2));
            Assert.That(claims[1].Update, Is.EqualTo(501));
            Assert.That((claims[0].Kind, claims[0].Window, claims[0].Toast, claims[0].Full), Is.EqualTo(((byte)2, (byte)1, true, false)));
            Assert.That((claims[0].Id, claims[0].Count, claims[0].Treasure), Is.EqualTo((0x200au, 2u, (ushort)9)));
            Assert.That(claims[0].Name, Is.EqualTo(new byte[] { 0x50, 0x51, 0x52 }));
            claims.Clear();
            FfxGame.ParsePickups(new byte[30], claims); // a cut-off second claim is dropped
            Assert.That(claims, Has.Count.EqualTo(1));
        }

        [Test]
        public void ClassicLookKeepsTheGamesWindowUnlessAsked()
        {
            Assert.That(PickupToasts.Override(null, false), Is.Null);
            Assert.That(PickupToasts.Override(null, true), Is.False);
            Assert.That(PickupToasts.Override("toast", true), Is.True);
            Assert.That(PickupToasts.Override("classic", false), Is.False);
        }

        [Test]
        public void TheDefaultIsTheToast() => Assert.That(new Runtime.UserSettings().ClassicPickups, Is.False);

        [Test]
        public void FeedSitsCentredInLowerMiddle()
        {
            var root = new VisualElement();
            var feed = new PickupFeed(root);
            var box = root.Q<VisualElement>("pickup-feed");
            Assert.That(box, Is.Not.Null);
            Assert.That(box.style.left.value, Is.EqualTo(Length.Percent(50)));
            Assert.That(box.style.bottom.value, Is.EqualTo(Length.Percent(20)));
            Assert.That(box.style.translate.value, Is.EqualTo(new Translate(Length.Percent(-50), 17)));
            Assert.That(box.style.alignItems.value, Is.EqualTo(Align.Center));
            feed.Add(2, 0x2000, 1, "Potion", 0);
            feed.Render(0);
            var row = box[0];
            Assert.That(row.style.translate.value, Is.EqualTo(new Translate(0, 12)));
            feed.Render(PickupFeed.SlideIn);
            Assert.That(row.style.translate.value, Is.EqualTo(new Translate(0, 0)));
        }

        /// <summary>
        /// A row's words are one line, at most <see cref="PickupFeed.TextMaxWidth"/> wide, and a longer text ends in
        /// an ellipsis on screen. The host cuts a mod's refusal toast to that (lane B370), and it is the last guard
        /// for a toast a mod writes itself.
        /// </summary>
        [Test]
        public void ARowsWordsAreOneLineAndEndInAnEllipsis()
        {
            var root = new VisualElement();
            var feed = new PickupFeed(root);
            feed.Add(1, 0x2000, 1, "Potion", 0);
            feed.Render(0);
            var words = root.Q<VisualElement>("pickup-feed")[0][1];
            Assert.That(words, Is.InstanceOf<Label>());
            Assert.That(words.style.whiteSpace.value, Is.EqualTo(WhiteSpace.NoWrap));
            Assert.That(words.style.maxWidth.value, Is.EqualTo(new Length(PickupFeed.TextMaxWidth, LengthUnit.Pixel)));
            Assert.That(words.style.overflow.value, Is.EqualTo(Overflow.Hidden));
            Assert.That(words.style.textOverflow.value, Is.EqualTo(TextOverflow.Ellipsis));
        }
    }
}
