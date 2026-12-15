// FFXU (lane B374, yojimbo-pay): the battle gil entry (Pay, Bribe, Spare Change) is walked to the amount the player
// set and never confirmed at 0 (the game takes 0 as a dismissal).
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

public sealed class GilEntryTests
{
    /// <summary>A Pay window as the game opens it: amount 0, cursor on the ones, <paramref name="places"/> digits.</summary>
    private static GilEntry Pay(int most, int places, int amount = 0, int digit = 0) => new GilEntry
    {
        Window = GilEntry.WindowPay, Command = 0x3122, Places = places, Digit = digit,
        Owned = most, Most = most, Amount = amount, Remaining = most - amount,
    };

    /// <summary>Taps the planner's keys into the game's own rules until it confirms (or 200 taps pass).</summary>
    private static (GilEntry state, List<int> taps, bool confirmed) Walk(GilEntry e, int target)
    {
        var taps = new List<int>();
        for (int i = 0; i < 200; i++)
        {
            int scan = e.Next(target);
            if (scan == 0) return (e, taps, false);
            taps.Add(scan);
            if (scan == GilEntry.Confirm) return (e, taps, true);
            e = e.Apply(scan);
        }
        return (e, taps, false);
    }

    [TestCase(1)]
    [TestCase(12)]
    [TestCase(52340)]
    [TestCase(98765)]
    [TestCase(123456)]
    public void TheAmountSentIsTheAmountShown(int target)
    {
        var (state, taps, confirmed) = Walk(Pay(123456, 6), target);
        Assert.IsTrue(confirmed, $"no confirm for {target}: {string.Join(",", taps)}");
        // the game takes what it holds when Confirm arrives: that must be what the panel showed as the target
        Assert.AreEqual(target, state.Amount);
    }

    [Test]
    public void OneIsConfirmUpConfirm_NotAZero()
    {
        var (_, taps, _) = Walk(Pay(5000, 4), 1);
        CollectionAssert.AreEqual(new[] { GilEntry.Up, GilEntry.Confirm }, taps);
    }

    [Test]
    public void TwelveWalksTheShorterWayAndFixesTheHighestPlaceFirst()
    {
        var (state, taps, _) = Walk(Pay(5000, 4), 12);
        // tens first (one Left), then back to the ones
        CollectionAssert.AreEqual(new[] { GilEntry.Left, GilEntry.Up, GilEntry.Right, GilEntry.Up, GilEntry.Up, GilEntry.Confirm }, taps);
        Assert.AreEqual(12, state.Amount);
    }

    [Test]
    public void TheMostTheWindowTakesIsReachedAndOverAskIsHeld()
    {
        var (state, _, confirmed) = Walk(Pay(4321, 4), 99999);
        Assert.IsTrue(confirmed);
        Assert.AreEqual(4321, state.Amount);
    }

    [Test]
    public void AStrayConfirmAtZeroIsNotSent()
    {
        var open = Pay(10000, 5);
        Assert.IsFalse(open.Confirmable, "0 gil dismisses Yojimbo");
        Assert.IsTrue(GilEntry.WithholdConfirm(true, open), "a confirm on the open entry at 0 must be held back");
        Assert.AreEqual(0, open.Next(0), "asking for 0 sends nothing");
        // a 1 in the entry: the player's confirm goes through
        var one = open.Apply(GilEntry.Up);
        Assert.AreEqual(1, one.Amount);
        Assert.IsTrue(one.Confirmable);
        Assert.IsFalse(GilEntry.WithholdConfirm(true, one));
        // no entry open: nothing is held
        Assert.IsFalse(GilEntry.WithholdConfirm(false, open));
    }

    [Test]
    public void TheWalkNeverConfirmsWhileTheGameHoldsZero()
    {
        for (int target = 0; target <= 120; target++)
        {
            var e = Pay(100, 3);
            for (int i = 0; i < 60; i++)
            {
                int scan = e.Next(target);
                if (scan == 0) break;
                if (scan == GilEntry.Confirm) { Assert.Greater(e.Amount, 0, $"target {target}"); break; }
                e = e.Apply(scan);
            }
        }
    }

    [Test]
    public void AnUnreadableStateIsHeldAndSendsNothing()
    {
        var bad = Pay(100, 3, digit: 5);
        Assert.IsFalse(bad.Valid);
        Assert.AreEqual(0, bad.Next(50));
        Assert.IsTrue(GilEntry.WithholdConfirm(true, bad));
        Assert.IsFalse(GilEntry.TryRead(new int[3], out _));
        Assert.IsTrue(GilEntry.TryRead(new[] { 0x16, 0x3122, 5, 1, 900, 900, 120, 780 }, out var read));
        Assert.AreEqual(120, read.Amount);
        Assert.AreEqual(5, read.Places);
    }

    [Test]
    public void ArrowsOnADigitStepTheTargetByThatPlace()
    {
        var e = Pay(5000, 4, amount: 120, digit: 1);
        Assert.AreEqual(1120, e.StepTarget(120, 3, +1));
        Assert.AreEqual(20, e.StepTarget(120, 2, -1));
        Assert.AreEqual(20, e.StepTarget(120, 2, -2), "one step whatever the size");
        Assert.AreEqual(5000, e.StepTarget(4500, 3, +1), "held to the most");
        Assert.AreEqual(0, e.StepTarget(5, 1, -1), "held to 0");
    }

    [Test]
    public void TheDigitsShownAreTheGameAmountsHighestFirst()
    {
        var e = Pay(99999, 5, amount: 4021);
        System.Span<int> d = stackalloc int[5];
        e.Digits(d);
        CollectionAssert.AreEqual(new[] { 0, 4, 0, 2, 1 }, d.ToArray());
    }
}
