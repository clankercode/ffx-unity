// FFXU (lane B43, always-1x): the list and the clock of what plays at 1x whatever the game speed.
using System;
using FFXU.Runtime;
using FFXU.Runtime.Effects;
using NUnit.Framework;

public sealed class AlwaysAtOneTests
{
    [TearDown]
    public void Reset() => AlwaysAtOne.Forced = null;

    [Test]
    public void TheTemplesFlamesAreOnTheList()
    {
        for (int i = 0; i <= 4; i++) Assert.That(AlwaysAtOne.Effect($"bsyt03-fp{i}"), Is.True, $"bsyt03-fp{i}");
        Assert.That(AlwaysAtOne.Effect("bsyt03-fp5"), Is.False);
        Assert.That(AlwaysAtOne.Effect("bsil00-fp15"), Is.False);
        Assert.That(AlwaysAtOne.Effect(null), Is.False);
    }

    [Test]
    public void TheBesaidFallsAreOnTheListByRoomAndProgram()
    {
        Assert.That(AlwaysAtOne.Effect("bsil05_a-fp0"), Is.True);
        Assert.That(AlwaysAtOne.Effect("bsil05-fp16"), Is.True);
        // keyed by room and program: the same program number of another room is not on it
        Assert.That(AlwaysAtOne.Effect("bsil05_a-fp7"), Is.False);
        Assert.That(AlwaysAtOne.Effect("bsil00-fp16"), Is.False);
        Assert.That(AlwaysAtOne.Effect("bsil05-fp17"), Is.False, "the frame-buffer distortion stays with the game");
        Assert.That(AlwaysAtOne.Effect("bsil05-fp46"), Is.False);
    }

    [Test]
    public void EveryEntryHasANameAndTheOwnersReason()
    {
        foreach (var e in AlwaysAtOne.Entries)
        {
            Assert.That(e.Name, Is.Not.Empty);
            Assert.That(e.Why, Does.Contain("owner"), e.Name);
        }
    }

    [Test]
    public void TheSwitchCanBeForced()
    {
        AlwaysAtOne.Forced = false;
        Assert.That(AlwaysAtOne.On, Is.False);
        AlwaysAtOne.Forced = true;
        Assert.That(AlwaysAtOne.On, Is.True);
    }

    /// <summary>
    /// The game hands over a state every <paramref name="ticksAnUpdate"/> ticks, <paramref name="updatesASecond"/> times a
    /// wall second; FFXU draws at <paramref name="fps"/>. Returns the ticks played a wall second, and the most the head
    /// ran ahead of the game (never) and fell behind it.
    /// </summary>
    private static (double Rate, double Ahead, double Behind, int Jumps) Run(double ticksAnUpdate, double updatesASecond, double fps, double seconds = 20)
    {
        var head = new AtOnePlayhead();
        double dt = 1 / fps, game = 1000, nextUpdate = 0, ahead = double.NegativeInfinity, behind = 0;
        head.Start(game);
        for (double t = 0; t < seconds; t += dt)
        {
            while (nextUpdate <= t) { game += ticksAnUpdate; nextUpdate += 1 / updatesASecond; }
            head.Advance(dt, false, game);
            ahead = Math.Max(ahead, head.Head - game);
            behind = Math.Max(behind, game - head.Head);
        }
        return (head.Advanced / seconds, ahead, behind, head.Jumps);
    }

    [TestCase(1, 30, 60)]     // x1 (the head is bypassed there; it still keeps up)
    [TestCase(1.5, 80, 60)]   // x4 in the temple: about 1.5 ticks an update (lane B43's run)
    [TestCase(3, 20, 60)]     // x2 in a battle: about 3 ticks an update (lane B27)
    [TestCase(9, 9.3, 60)]    // x4 in a battle: 9 ticks an update
    [TestCase(9, 9.3, 144)]
    [TestCase(4, 60, 30)]     // x8
    public void TheEffectPlays30TicksASecondAtEverySpeed(double ticksAnUpdate, double updatesASecond, double fps)
    {
        var (rate, ahead, behind, _) = Run(ticksAnUpdate, updatesASecond, fps);
        double gameRate = ticksAnUpdate * updatesASecond;
        Assert.That(rate, Is.EqualTo(Math.Min(30, gameRate)).Within(1.5), "ticks a wall second");
        Assert.That(ahead, Is.LessThanOrEqualTo(1e-6), "never a state the game has not made");
        // it falls behind by at most a stretch and what the game makes while it plays it
        Assert.That(behind, Is.LessThan(AtOnePlayhead.SegmentTicks * Math.Max(gameRate / 30, 1) + 2 * ticksAnUpdate + 2));
    }

    [Test]
    public void AboveOneXItJumpsToTheNewestEveryStretch()
    {
        var (_, _, _, jumps) = Run(1.5, 80, 60);
        // 20 s at 30 ticks a second is 600 ticks of play: a jump each 90
        Assert.That(jumps, Is.InRange(5, 7));
    }

    [Test]
    public void AtOneXItNeverJumps()
    {
        var (_, _, _, jumps) = Run(1, 30, 60);
        Assert.That(jumps, Is.Zero);
    }

    [Test]
    public void SlowerThanOneXItWaitsAtTheNewest()
    {
        var (rate, ahead, _, _) = Run(1, 15, 60);
        Assert.That(rate, Is.EqualTo(15).Within(.6));
        Assert.That(ahead, Is.LessThanOrEqualTo(1e-6));
    }

    [Test]
    public void HeldItStandsStill()
    {
        var head = new AtOnePlayhead();
        head.Start(100);
        head.Advance(.1, false, 200);
        double at = head.Head;
        for (int i = 0; i < 60; i++) head.Advance(1 / 60.0, true, 300);
        Assert.That(head.Head, Is.EqualTo(at));
    }

    [Test]
    public void AJumpCrossFadesOverAFifthOfASecond()
    {
        var head = new AtOnePlayhead();
        head.Start(0);
        int frames = 0;
        while (head.Jumps == 0 && frames++ < 1000) head.Advance(1 / 60.0, false, 400);
        Assert.That(head.Jumps, Is.EqualTo(1));
        Assert.That(head.HeadWeight, Is.LessThan(.1f));
        for (int i = 0; i < 6; i++) head.Advance(1 / 60.0, false, 400);
        Assert.That(head.HeadWeight, Is.InRange(.3f, .7f));
        for (int i = 0; i < 7; i++) head.Advance(1 / 60.0, false, 400);
        Assert.That(head.HeadWeight, Is.EqualTo(1));
    }
    [Test]
    public void TheHeadNeverGoesBackAndAJumpLandsOnTheNewest()
    {
        // the game's pace changes mid-play: x4, then x1, a stall (Esc, a slow-down), then x4 again
        var head = new AtOnePlayhead();
        double game = 500;
        head.Start(game);
        double last = head.Head;
        float weight = 1;
        for (int f = 0; f < 60 * 20; f++)
        {
            double pace = f < 300 ? 4 : f < 600 ? 1 : f < 700 ? 0 : 4;
            game += pace * 30 / 60.0;
            int jumps = head.Jumps;
            bool wasFading = head.Fading;
            head.Advance(1 / 60.0, false, game);
            if (head.Jumps != jumps)
            {
                Assert.That(head.Head, Is.EqualTo(game), "a jump lands on the newest state");
                Assert.That(head.HeadWeight, Is.EqualTo(0f), "and fades in from nothing");
            }
            else
            {
                Assert.That(head.Head, Is.GreaterThanOrEqualTo(last), $"frame {f}: no step back");
                Assert.That(head.Head - last, Is.LessThanOrEqualTo(.5 + 1e-9), $"frame {f}: no burst (30 ticks a second)");
                if (wasFading) Assert.That(head.HeadWeight, Is.GreaterThanOrEqualTo(weight), $"frame {f}: the fade only goes in");
            }
            Assert.That(head.Head, Is.LessThanOrEqualTo(game + 1e-9), "never ahead of the game");
            last = head.Head; weight = head.HeadWeight;
        }
        Assert.That(head.Jumps, Is.GreaterThan(0));
    }

    [Test]
    public void TheOldSideOfAFadeGoesOnPlaying()
    {
        var head = new AtOnePlayhead();
        head.Start(0);
        while (head.Jumps == 0) head.Advance(1 / 60.0, false, 400);
        double old = head.Old;
        head.Advance(1 / 60.0, false, 400);
        Assert.That(head.Old - old, Is.EqualTo(.5).Within(1e-9));
    }

    [Test]
    public void StoppedItDoesNotMove()
    {
        var head = new AtOnePlayhead();
        head.Start(10);
        head.Stop();
        head.Advance(1, false, 100);
        Assert.That(head.Head, Is.EqualTo(10));
        Assert.That(head.HeadWeight, Is.EqualTo(1f));
    }
}
