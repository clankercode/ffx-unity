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
    /// wall second; FFXU draws at <paramref name="fps"/>. Returns the ticks the effect advanced over 10 s, and the most
    /// it fell behind the game.
    /// </summary>
    private static (double Advanced, double Behind) Run(double ticksAnUpdate, double updatesASecond, double fps, double seconds = 10)
    {
        var clock = new AtOneClock();
        double dt = 1 / fps, gameTicks = 1000, nextUpdate = 0, newest = gameTicks, behind = 0;
        clock.Start(gameTicks);
        for (double t = 0; t < seconds; t += dt)
        {
            while (nextUpdate <= t) { gameTicks += ticksAnUpdate; newest = gameTicks; nextUpdate += 1 / updatesASecond; }
            if (clock.Advance(dt, false, newest)) clock.Took(newest);
            behind = Math.Max(behind, gameTicks - (clock.From + (clock.To - clock.From) * clock.Weight));
        }
        return (clock.Advanced, behind);
    }

    [TestCase(1, 30, 60)]     // x1
    [TestCase(3, 20, 60)]     // x2: about 3 ticks an update, 20 updates a second (lane B27)
    [TestCase(9, 9.3, 60)]    // x4: 9 ticks an update, about 9 updates a second
    [TestCase(9, 9.3, 144)]
    [TestCase(9, 27, 30)]     // x8
    public void TheEffectAdvances30TicksASecondAtEverySpeed(double ticksAnUpdate, double updatesASecond, double fps)
    {
        var (advanced, behind) = Run(ticksAnUpdate, updatesASecond, fps);
        Assert.That(advanced / 10, Is.EqualTo(30).Within(30 * .03), "ticks a wall second");
        // it never runs ahead of the game (it shows only states the game has), and falls at most a few moves behind
        Assert.That(behind, Is.GreaterThanOrEqualTo(-1e-6));
    }

    [Test]
    public void ItNeverRunsAheadOfTheGame()
    {
        // the game slower than 1x (a heavy room): the effect waits at the newest state, it does not invent one
        var (advanced, _) = Run(1, 15, 60);
        Assert.That(advanced / 10, Is.EqualTo(15).Within(.6));
    }

    [Test]
    public void HeldItStandsStill()
    {
        var clock = new AtOneClock();
        clock.Start(100);
        Assert.That(clock.Advance(1 / 60.0, false, 109), Is.True);
        clock.Took(109);
        double phase = clock.Phase, advanced = clock.Advanced;
        for (int i = 0; i < 60; i++) Assert.That(clock.Advance(1 / 60.0, true, 200), Is.False);
        Assert.That(clock.Phase, Is.EqualTo(phase));
        Assert.That(clock.Advanced, Is.EqualTo(advanced));
    }

    [Test]
    public void AMoveTakesItsTicksAt30ASecond()
    {
        var clock = new AtOneClock();
        clock.Start(0);
        Assert.That(clock.Advance(.001, false, 9), Is.True);
        clock.Took(9);
        // 9 ticks at 30 a second: 0.3 s from A to B
        for (int i = 0; i < 17; i++) clock.Advance(1 / 60.0, false, 9);
        Assert.That(clock.Weight, Is.LessThan(1));
        clock.Advance(1 / 60.0, false, 9);
        clock.Advance(1 / 60.0, false, 9);
        Assert.That(clock.Weight, Is.EqualTo(1));
    }

    [Test]
    public void ALongGapIsCappedAtTheMostAnUpdateFolds()
    {
        var clock = new AtOneClock();
        clock.Start(0);
        clock.Advance(.001, false, 500);
        clock.Took(500);
        Assert.That(clock.Span, Is.EqualTo(AtOneClock.MostSpan));
    }
}
