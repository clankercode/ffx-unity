// FFXU (lane B544, autobattle-editor-followups): what the host says when it stops a mod, on screen: once, whole, the
// mod named, where nothing covers it.
using System;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // The toast of a stopped mod is its own box over the game (never the pickup feed, which a battle covers): the
        // look toast's shape, six seconds, replaced by the next stop, and never on the free camera's row while that
        // toast holds it.
        [Test]
        public void B544TheHostsStopToastIsSaidWhereNothingCoversIt()
        {
            const string line = "Smarter Autobattle took too long and was stopped; see Mods › Logs";
            var toast = new ModStopToast(new VisualElement());
            Assert.That(toast.Shown, Is.False, "nothing is said before a mod is stopped");
            Assert.That(toast.OffScreen, Is.True);
            Assert.That(toast.Host.ClassListContains("look-toast-host") && toast.Host.ClassListContains("mod-stop-toast-host"), Is.True);
            Assert.That(toast.Box.ClassListContains("look-toast") && toast.Box.ClassListContains("mod-stop-toast"), Is.True);

            toast.Show(line, rowTaken: false, now: 100.0);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.OffScreen, Is.False);
            Assert.That(toast.Text, Is.EqualTo(line), "whole, the mod named first");
            Assert.That(toast.Until, Is.EqualTo(106.0), "six seconds");
            Assert.That(toast.Row, Is.EqualTo(ModStopToast.RowPx), "the free camera's row while that toast is not shown");

            toast.Tick(rowTaken: true, now: 101.0);
            Assert.That(toast.Shown, Is.True);
            Assert.That(toast.Row, Is.EqualTo(ModStopToast.RowUnderPx), "one row under it while that toast holds its own");
            toast.Tick(rowTaken: false, now: 103.0);
            Assert.That(toast.Row, Is.EqualTo(ModStopToast.RowPx));

            toast.Show("Mod other stopped: x", rowTaken: false, now: 104.0);
            Assert.That(toast.Text, Is.EqualTo("Mod other stopped: x"), "the next stop replaces the line");
            Assert.That(toast.Until, Is.EqualTo(110.0), "and starts the time again");
            toast.Tick(false, 109.9);
            Assert.That(toast.Shown, Is.True, "still said just before its time is over");
            toast.Tick(false, 110.0);
            Assert.That(toast.Shown, Is.False, "gone once it is");
            Assert.That(toast.OffScreen, Is.True);
            Assert.That(toast.Text, Is.EqualTo(""));
        }

        // One stop, one notice (the lead, on this lane's first still: the stop was said twice, the pickup feed's row
        // cut with an ellipsis). A stop is said in its own box, whole, and the feed keeps no row for it beside that.
        // Only while there is no box is a stop the feed's row, as it was before; a running mod's toast, and the host's
        // other messages, stay in the feed.
        [Test]
        public void B544AStopIsOneNoticeItsBoxAndNoRowInThePickupFeed()
        {
            const string row = "Smarter Autobattle took too long and was st…";
            const string whole = "Smarter Autobattle took too long and was stopped; see Mods › Logs";
            using (var panel = new ToastPanel())
            {
                var feed = new PickupFeed(panel.Root);
                var toast = new ModStopToast(panel.Root);

                ModStopToast.SayToast(error: true, stopped: true, feed, toast, rowTaken: false, row, whole, now: 100.0);
                Assert.That(toast.Shown, Is.True, "the box says the stop");
                Assert.That(toast.Text, Is.EqualTo(whole), "whole, not the feed's cut row");
                Assert.That(feed.Count, Is.EqualTo(0), "one notice: no row in the pickup feed beside the box");

                ModStopToast.SayToast(error: false, stopped: false, feed, toast, false, "Mod note", "Mod note", 101.0);
                Assert.That(feed.Count, Is.EqualTo(1), "a running mod's toast is the feed's row");
                Assert.That(feed.RowText(0), Does.Contain("Mod note"));
                Assert.That(toast.Text, Is.EqualTo(whole), "and leaves the box alone");

                ModStopToast.SayToast(true, false, feed, toast, false, "Mod refused: x", "Mod refused: x", 104.0);
                Assert.That(feed.Count, Is.EqualTo(2), "the host's message about a running mod is a row too");
                Assert.That(toast.Text, Is.EqualTo(whole));

                ModStopToast.SayToast(true, true, feed, box: null, false, row, whole, 108.0);
                Assert.That(feed.Count, Is.EqualTo(3), "with no box to say it in, a stop is the feed's row: never lost");
                Assert.That(feed.RowText(2), Does.Contain("Smarter Autobattle took"));
            }
        }

        // The sentence fits or wraps, never an ellipsis. In a laid-out panel with the game's sheet and font, a sentence
        // wider than the box may be takes several rows, and every row is inside the box.
        [Test]
        public void B544ALongStopSentenceWrapsInItsBoxAndIsNeverCutWithAnEllipsis()
        {
            const string line = "A mod whose name runs on and on and on and on and on and on and on and on and on and on and on" +
                " and on and on and on and on and on and on and on and on and on and on and on and on and on and on" +
                " took too long and was stopped; see Mods › Logs";
            using (var panel = new ToastPanel()) // 1280 x 720, the game's theme, sheet and font
            {
                var toast = new ModStopToast(panel.Root);
                var text = toast.TextElement;
                toast.Show(line, rowTaken: false, now: 100.0);
                panel.Layout();
                float screen = panel.Root.layout.width;
                Rect box = toast.Box.worldBound, words = text.worldBound;

                // the same words given all the room they ask for, in the look toast's style: how tall one row is and
                // how wide they are before any of them wraps
                var room = new VisualElement();
                room.style.position = Position.Absolute;
                room.style.width = 4000f;
                room.style.height = 200f;
                panel.Root.Add(room);
                var probe = Ui.Label(room, "look-toast-text");
                probe.style.alignSelf = Align.FlexStart;
                probe.text = line;
                panel.Layout();
                float oneRow = probe.layout.height, onOneRow = probe.layout.width;
                Assert.That(oneRow, Is.GreaterThan(0f), "a row of it is laid out");
                Assert.That(onOneRow, Is.GreaterThan(0.9f * screen), "the sentence is longer than the box may be wide");
                int rows = (int)Math.Ceiling(onOneRow / text.layout.width);
                Assert.That(rows, Is.GreaterThanOrEqualTo(2), "so it takes more than one row");
                Assert.That(text.layout.height, Is.GreaterThanOrEqualTo(rows * oneRow - 1f),
                    "a row for every line of it: none is cut away");

                // (a resolved style says its enums plain: no wrapper to open; and it has no overflow to read: a row for
                // every line, above, is what shows that nothing of it is hidden)
                var style = text.resolvedStyle;
                Assert.That(style.whiteSpace, Is.EqualTo(WhiteSpace.Normal), "the stop's sentence wraps");
                Assert.That(style.textOverflow, Is.Not.EqualTo(TextOverflow.Ellipsis), "never cut with an ellipsis");
                Assert.That(box.width, Is.GreaterThan(0f), "the box is laid out");
                Assert.That(box.width, Is.LessThanOrEqualTo(0.9f * screen + 1f), "the box keeps within 90% of the screen");
                Assert.That(words.xMin, Is.GreaterThanOrEqualTo(box.xMin - 0.5f), "the first row starts in the box");
                Assert.That(words.xMax, Is.LessThanOrEqualTo(box.xMax + 0.5f), "no row runs past the box");
                Assert.That(words.yMax, Is.LessThanOrEqualTo(box.yMax + 0.5f), "the last row ends in the box");
            }
        }

        // Review: a stop before the game's Ui has its box (boot: mods load while the Ui is deferred) is held whole
        // for the box, never the feed's cut row, and the box says it when built -- once, whole, fresh-timed. The
        // latest stop wins while held, as the box replaces. A held line is taken once.
        [Test]
        public void B544ReviewAStopBeforeTheBoxExistsIsHeldWholeForIt()
        {
            const string whole = "Boot Mod took too long and was stopped; see Mods › Logs";
            Assert.That(ModStopToast.TakePending(), Is.EqualTo(""), "nothing held at the start");
            ModStopToast.Hold(whole, 50.0);
            Assert.That(ModStopToast.Pending, Is.EqualTo(whole), "the stop is held whole for the box");
            Assert.That(ModStopToast.PendingAt, Is.EqualTo(50.0));
            ModStopToast.Hold("Later Mod stopped: x", 51.0);
            Assert.That(ModStopToast.Pending, Is.EqualTo("Later Mod stopped: x"), "the latest stop wins while held");

            var toast = new ModStopToast(new VisualElement());
            ModStopToast.Hold(whole, 52.0);
            string held = ModStopToast.TakePending();
            toast.Show(held, rowTaken: false, now: 60.0);
            Assert.That(toast.Shown, Is.True, "the built box says the held stop");
            Assert.That(toast.Text, Is.EqualTo(whole), "whole, the mod named first");
            Assert.That(toast.Until, Is.EqualTo(66.0), "a fresh six seconds from when it is said");
            Assert.That(ModStopToast.TakePending(), Is.EqualTo(""), "taken once: never said twice");
        }

        // Review: two stops at once, and the same mod stopping again inside the window: one notice each time, the
        // box replaces and re-times, and the feed never gains a row beside it (SayToast with a box). The next
        // stop names its own mod -- the first stop's line is gone, never queued behind it.
        [Test]
        public void B544ReviewTwoStopsAtOnceAreOneNoticeEach()
        {
            using (var panel = new ToastPanel())
            {
                var feed = new PickupFeed(panel.Root);
                var toast = new ModStopToast(panel.Root);
                ModStopToast.SayToast(true, true, feed, toast, false, "A cut…", "Mod A took too long and was stopped; see Mods › Logs", 100.0);
                ModStopToast.SayToast(true, true, feed, toast, false, "B cut…", "Mod B took too long and was stopped; see Mods › Logs", 100.5);
                Assert.That(feed.Count, Is.EqualTo(0), "no feed row for either stop");
                Assert.That(toast.Text, Does.Contain("Mod B took too long"), "the second stop replaces the first, naming its mod");
                Assert.That(toast.Until, Is.EqualTo(106.5), "and re-times");
                // the same mod again a few seconds later: one notice, fresh time, still no feed row
                ModStopToast.SayToast(true, true, feed, toast, false, "B cut…", "Mod B took too long and was stopped; see Mods › Logs", 103.0);
                Assert.That(feed.Count, Is.EqualTo(0));
                Assert.That(toast.Until, Is.EqualTo(109.0));
            }
        }
    }
}
