// FFXU (lane B544, autobattle-editor-followups): what the host says when it stops a mod, on screen: whole, the mod
// named, where nothing covers it.
using FFXU.Runtime.UI;
using NUnit.Framework;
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
    }
}
