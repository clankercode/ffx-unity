// FFXU (lane B600, mp-figures): the pose playout on a fake clock.
#nullable enable
using System;
using FFXU.Runtime.Field;
using NUnit.Framework;
using UnityEngine;

public sealed class RemoteFigurePlayoutTests
{
    private const double Step = 1000.0 / 15.0;

    private static RemotePose At(double t, float x, float z = 0f, float gait = 30f, float speed = 45f, float facing = 0f,
        float y = 0f, int room = 43) =>
        new RemotePose { T = t, Room = room, X = x, Y = y, Z = z, Facing = facing, Speed = speed, Gait = gait };

    private static void Push(RemoteFigurePlayout p, in RemotePose pose, double now) =>
        Assert.That(p.Push(pose, now, out string why), Is.True, why);

    private static RemoteFigureState Sample(RemoteFigurePlayout p, double now)
    {
        Assert.That(p.Sample(now, out var s), Is.True);
        return s;
    }

    [Test]
    public void NothingIsDrawnBeforeTheFirstPose()
    {
        var p = new RemoteFigurePlayout();
        Assert.That(p.Sample(1000, out _), Is.False);
    }

    [Test]
    public void ASteadyWalkIsDrawnSteadilyAHundredMillisecondsBehind()
    {
        // 45 units a second for four seconds, drawn at 144 frames a second
        var p = new RemoteFigurePlayout();
        int sent = 0;
        float last = float.NaN;
        double frame = 1000.0 / 144.0;
        for (int f = 0; f < 576; f++)
        {
            double now = f * frame;
            while (sent * Step <= now) { Push(p, At(sent * Step, (float)(sent * Step * 0.045)), sent * Step); sent++; }
            var s = Sample(p, now);
            if (now > 200)
            {
                Assert.That(s.Position.x, Is.EqualTo((float)((now - 100) * 0.045)).Within(0.02f), "time " + now);
                Assert.That(s.Position.x - last, Is.EqualTo((float)(frame * 0.045)).Within(0.01f), "an even step each frame");
                Assert.That(s.Extrapolated, Is.False);
                Assert.That(s.Snapped, Is.False);
            }
            last = s.Position.x;
        }
    }

    [Test]
    public void ASendersOwnClockOnlyShiftsTime()
    {
        var a = new RemoteFigurePlayout();
        var b = new RemoteFigurePlayout();
        for (int i = 0; i < 20; i++)
        {
            Push(a, At(i * Step, i * 3f), i * Step);
            Push(b, At(i * Step + 5_000_000, i * 3f), i * Step);
        }
        for (double now = 19 * Step; now < 19 * Step + 60; now += 7)
            Assert.That(Sample(b, now).Position.x, Is.EqualTo(Sample(a, now).Position.x).Within(0.01f));
    }

    [Test]
    public void AStopEndsWhereItStoppedWithoutOvershoot()
    {
        var p = new RemoteFigurePlayout();
        int i = 0;
        for (; i < 10; i++) Push(p, At(i * Step, i * 3f), i * Step);
        float end = 9 * 3f;
        for (; i < 13; i++) Push(p, At(i * Step, end, gait: 0f, speed: 0f), i * Step);
        double from = 12 * Step;
        for (double now = from; now < from + 2000; now += 5)
        {
            var s = Sample(p, now);
            Assert.That(s.Position.x, Is.LessThanOrEqualTo(end + 1e-3f), "time " + now);
            Assert.That(s.Extrapolated, Is.False, "a standing figure is never carried on");
        }
        Assert.That(Sample(p, from + 2005).Position.x, Is.EqualTo(end));
        Assert.That(Sample(p, from + 2010).Gait, Is.EqualTo(0f));
    }

    [Test]
    public void AJumpOverSixtyUnitsSnapsAndOneOfSixtyDoesNot()
    {
        foreach (var (jump, snaps) in new[] { (60f, false), (61f, true) })
        {
            var p = new RemoteFigurePlayout();
            Push(p, At(0, 0f), 0);
            Push(p, At(Step, 0f), Step);
            Push(p, At(2 * Step, jump), 2 * Step);
            Push(p, At(3 * Step, jump), 3 * Step);
            int between = 0, snapped = 0;
            for (double now = 100; now < 100 + 3 * Step; now += 4)
            {
                var s = Sample(p, now);
                if (s.Position.x > 0.01f && s.Position.x < jump - 0.01f) between++;
                if (s.Snapped && now > 100) snapped++;
            }
            Assert.That(between, snaps ? Is.EqualTo(0) : Is.GreaterThan(5), "jump " + jump);
            Assert.That(snapped, Is.EqualTo(snaps ? 1 : 0), "told once, jump " + jump);
        }
    }

    [Test]
    public void LateRepeatedAndSwappedPacketsDrawTheSamePath()
    {
        var clean = new RemoteFigurePlayout();
        var messy = new RemoteFigurePlayout();
        for (int i = 0; i < 16; i++) Push(clean, At(i * Step, i * i * 0.2f, i), i * Step);
        for (int i = 0; i < 16; i += 2)
        {
            double now = i * Step;
            Push(messy, At((i + 1) * Step, (i + 1) * (i + 1) * 0.2f, i + 1), now + Step); // the later one first
            Push(messy, At(i * Step, i * i * 0.2f, i), now + Step);
            Push(messy, At(i * Step, i * i * 0.2f, i), now + Step); // the same packet twice
        }
        Assert.That(messy.Count, Is.EqualTo(clean.Count));
        for (double now = 15 * Step; now < 15 * Step + 90; now += 3)
        {
            var a = Sample(clean, now);
            var b = Sample(messy, now);
            Assert.That(Vector3.Distance(a.Position, b.Position), Is.LessThan(0.01f));
        }
    }

    [Test]
    public void TheDrawnMomentNeverGoesBack()
    {
        // arrivals with 0 to 90 ms of delay, changing all the time
        var p = new RemoteFigurePlayout();
        var random = new System.Random(600);
        int sent = 0;
        var arrive = new double[200];
        for (int i = 0; i < arrive.Length; i++) arrive[i] = i * Step + random.NextDouble() * 90;
        float last = float.NegativeInfinity;
        for (double now = 200; now < 190 * Step; now += 1000.0 / 60.0)
        {
            while (arrive[sent] <= now) { Push(p, At(sent * Step, (float)(sent * Step * 0.045)), arrive[sent]); sent++; }
            float x = Sample(p, now).Position.x;
            Assert.That(x, Is.GreaterThanOrEqualTo(last - 1e-3f), "time " + now);
            last = x;
        }
    }

    [Test]
    public void ATwoSecondGapCarriesOnForAQuarterSecondThenStandsThenGoesOn()
    {
        var p = new RemoteFigurePlayout();
        for (int i = 0; i <= 10; i++) Push(p, At(i * Step, i * 3f), i * Step);
        double end = 10 * Step;
        for (double t = 100; t < end; t += 16) Sample(p, t);
        var s = Sample(p, end + 100 + 200);
        Assert.That(s.Extrapolated, Is.True);
        Assert.That(s.Position.x, Is.EqualTo(30f + 200f * 0.045f).Within(0.3f));
        for (double t = end + 300; t < end + 1990; t += 16)
        {
            s = Sample(p, t);
            Assert.That(s.Position.x, Is.LessThanOrEqualTo(30f + 250f * 0.045f + 0.01f));
        }
        Assert.That(s.Gait, Is.EqualTo(0f), "no news: it stands");
        Assert.That(s.Speed, Is.EqualTo(0f));
        // the player had walked on: 2 s later the poses come again, 90 units on
        for (int i = 0; i < 6; i++)
        {
            double t = end + 2000 + i * Step;
            Push(p, At(t, 120f + i * 3f), t);
            for (double f = 0; f < Step; f += 16) s = Sample(p, t + f);
        }
        Assert.That(s.Position.x, Is.InRange(120f, 140f), "it is where the player is");
    }

    [TestCase(66.0)]
    [TestCase(10.0)]
    [TestCase(1.0)]
    [TestCase(0.1)]
    [TestCase(1e-9)]
    public void PosesStampedCloseTogetherNeverThrowTheFigure(double gap)
    {
        // a runner at 40 units a second whose last two packets arrived in a bunch, so their stamps are too close
        var p = new RemoteFigurePlayout();
        const float speed = 40f;
        double t = 0;
        float x = 0f;
        for (int i = 0; i < 10; i++) { t = i * Step; x = i * (float)Step * speed / 1000f; Push(p, At(t, x, speed: speed), t); }
        x += (float)Step * speed / 1000f;
        t += gap;
        Push(p, At(t, x, speed: speed), t);
        float last = float.NegativeInfinity;
        for (double now = t; now < t + 1000; now += 4)
        {
            var s = Sample(p, now);
            Assert.That(s.Position.x, Is.LessThanOrEqualTo(x + speed * 0.25f + 0.01f), "time " + (now - t));
            Assert.That(s.Position.x, Is.GreaterThanOrEqualTo(last - 0.01f), "never back, time " + (now - t));
            Assert.That(s.Position.z, Is.EqualTo(0f).Within(0.01f));
            last = s.Position.x;
        }
    }

    [Test]
    public void PastTheNewestPoseTheFigureGoesAlongItsFacingAtItsOwnSpeed()
    {
        var p = new RemoteFigurePlayout();
        Push(p, At(0, 0f), 0);
        Push(p, At(Step, 3f, facing: Mathf.PI / 2f, speed: 40f), Step); // it has just turned to +z
        Sample(p, Step + 100);
        var s = Sample(p, Step + 200);
        Assert.That(s.Extrapolated, Is.True);
        Assert.That(s.Position.x, Is.EqualTo(3f).Within(0.01f));
        Assert.That(s.Position.z, Is.EqualTo(4f).Within(0.05f));
    }

    /// <summary>
    /// A runner at 40 units a second along x, drawn at 60 frames a second. The packet at one second and those behind it come
    /// <paramref name="late"/> ms late, and from it on the player does what <paramref name="then"/> says. Gives the longest
    /// step in one frame, the frames that snapped, and the last sample 100 ms after the late packet came.
    /// </summary>
    private static (float Step, float Turn, int Snaps, RemoteFigureState After) LatePacket(double late, Func<double, RemotePose> then)
    {
        var p = new RemoteFigurePlayout();
        const double at = 15 * Step, frame = 1000.0 / 60.0;
        int sent = 0, snaps = 0;
        float step = 0f, turn = 0f;
        RemoteFigureState last = default, after = default;
        bool told = false;
        for (double now = 0; now < 2000; now += frame)
        {
            while (sent * Step + (sent >= 15 ? Math.Max(0, late - (sent - 15) * Step) : 0) <= now)
            {
                double t = sent * Step;
                Push(p, t < at - 1e-6 ? At(t, (float)(t * 0.04), speed: 40f) : then(t - at), now);
                sent++;
            }
            var s = Sample(p, now);
            if (now > 200)
            {
                step = Mathf.Max(step, Vector3.Distance(s.Position, last.Position));
                turn = Mathf.Max(turn, Mathf.Abs(RemoteFigurePlayout.Turn(last.Facing, s.Facing)));
                if (s.Snapped) snaps++;
            }
            if (!told && now >= at + late + 100 + frame) { told = true; after = s; }
            last = s;
        }
        return (step, turn, snaps, after);
    }

    [TestCase(150)]
    [TestCase(200)]
    [TestCase(300)]
    public void AStopThatIsToldLateIsEasedBackNotJumped(double late)
    {
        // an even step is 0.67; without the ease the frame the stop came in went 2.7, 4.7 and 8.7 units back
        var (step, _, snaps, after) = LatePacket(late, t => At(15 * Step + t, 40f, gait: 0f, speed: 0f));
        Assert.That(step, Is.LessThan(late < 250 ? 1.4f : 2.7f), "the longest step in one frame");
        Assert.That(snaps, Is.Zero);
        Assert.That(after.Position.x, Is.EqualTo(40f).Within(0.01f), "100 ms later it is where the player stopped");
    }

    [TestCase(5000, false)]
    [TestCase(10000, false)]
    [TestCase(5000, true)]
    public void AFigureNotDrawnForAWhileComesBackAtItsTruePlace(double pause, bool runs)
    {
        // last drawn carried on past its newest pose, at x = 47; then a menu, a battle or the mod hides it: no samples
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 15; i++) Push(p, At(i * Step, (float)(i * Step * 0.04), speed: 40f), i * Step);
        double now = 14 * Step;
        RemoteFigureState s = default;
        for (; now < 14 * Step + 340; now += 10) s = Sample(p, now);
        Assert.That(s.Extrapolated, Is.True);
        Assert.That(s.Position.x, Is.GreaterThan(45f));

        // the player is 57 units from there by now (no teleport), standing or running along z
        now += pause;
        double from = now - 6 * Step;
        for (int i = 0; i <= 6; i++)
        {
            double t = from + i * Step;
            Push(p, At(t, -10f, runs ? (float)((t - from) * 0.04) : 0f, gait: runs ? 30f : 0f, speed: runs ? 40f : 0f,
                facing: runs ? Mathf.PI / 2f : 0f), t);
        }
        for (int i = 0; i < 10; i++, now += 10)
        {
            s = Sample(p, now);
            Assert.That(s.Position.x, Is.EqualTo(-10f).Within(1e-3f), "sample " + i);
            Assert.That(s.Position.z, Is.EqualTo(runs ? (float)((now - 100 - from) * 0.04) : 0f).Within(0.02f), "sample " + i);
            Assert.That(s.Facing, Is.EqualTo(runs ? Mathf.PI / 2f : 0f).Within(1e-3f), "sample " + i);
        }
    }

    [Test]
    public void ATurnThatIsToldLateIsEasedInPlaceAndFacing()
    {
        // round to +z at the late packet; without the ease 7 units and a quarter turn in one frame
        var (step, turn, snaps, after) = LatePacket(200,
            t => At(15 * Step + t, 40f, (float)(t * 0.04), speed: 40f, facing: Mathf.PI / 2f));
        Assert.That(step, Is.LessThan(2.5f), "the longest step in one frame");
        Assert.That(turn * Mathf.Rad2Deg, Is.LessThan(35f), "the most it turned in one frame");
        Assert.That(snaps, Is.Zero);
        Assert.That(after.Position.x, Is.EqualTo(40f).Within(0.05f), "100 ms later it is on the player's way");
        Assert.That(after.Facing, Is.EqualTo(Mathf.PI / 2f).Within(1e-3f));
    }

    [TestCase(150)]
    [TestCase(250)]
    public void AStraightRunStaysEvenThroughALatePacket(double late)
    {
        var (step, _, snaps, _) = LatePacket(late, t => At(15 * Step + t, 40f + (float)(t * 0.04), speed: 40f));
        Assert.That(step, Is.LessThan(0.7f), "the guess was right: no step to make good");
        Assert.That(snaps, Is.Zero);
    }

    [TestCase(-70f, 43, TestName = "ATeleportToldLateSnaps(over 60 units)")]
    [TestCase(-52f, 43, TestName = "ATeleportToldLateSnaps(52 units from its last pose, over 60 from where it is drawn)")]
    [TestCase(-10f, 44, TestName = "ATeleportToldLateSnaps(another room)")]
    public void ATeleportToldLateSnaps(float jump, int room)
    {
        // the runner's last pose is at x = 37.3; it is drawn up to 10 units further when the late packet comes
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 15; i++) Push(p, At(i * Step, (float)(i * Step * 0.04), speed: 40f), i * Step);
        double now = 14 * Step;
        for (; now < 14 * Step + 340; now += 10) Sample(p, now);
        float place = (float)(14 * Step * 0.04) + jump;
        Push(p, At(15 * Step, place, gait: 0f, speed: 0f, room: room), now);
        var s = Sample(p, now);
        Assert.That(s.Snapped, Is.True);
        Assert.That(s.Position.x, Is.EqualTo(place).Within(1e-3f), "there at once");
        for (int i = 0; i < 20; i++)
        {
            s = Sample(p, now += 10);
            Assert.That(s.Snapped, Is.False, "told once");
            Assert.That(s.Position.x, Is.EqualTo(place).Within(1e-3f), "and nothing is let go after it");
        }
    }

    [Test]
    public void AFigureIsNeverCarriedOutOfTheValidRange()
    {
        var p = new RemoteFigurePlayout();
        Push(p, At(0, 99_999f, speed: 2000f), 0);
        Sample(p, 100);
        for (double now = 110; now < 500; now += 10)
            Assert.That(Sample(p, now).Position.x, Is.EqualTo(99_999f), "the pose itself, not a place past the limit");
    }

    [Test]
    public void ANewerPoseOfTheSameMillisecondReplacesTheHeldOne()
    {
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 6; i++) Push(p, At(i * Step, i * 3f), i * Step);
        double t = 5 * Step;
        Push(p, At(t, 15f, gait: 0f, speed: 0f), t); // it stopped within the same millisecond
        Assert.That(p.Count, Is.EqualTo(6));
        Assert.That(p.Newest.Gait, Is.EqualTo(0f));
        for (double now = t; now < t + 600; now += 5)
            Assert.That(Sample(p, now).Position.x, Is.LessThanOrEqualTo(15f + 1e-3f), "it does not run on");
        Push(p, At(t, 2f, room: 44), t + 1); // it left the room in that millisecond
        Assert.That((p.Count, p.Newest.Room), Is.EqualTo((1, 44)));
    }

    [Test]
    public void WithoutAGaitStandToRunNeverPassesThroughWalk()
    {
        var p = new RemoteFigurePlayout();
        Push(p, At(0, 0f, gait: -1f, speed: 0f), 0);
        Push(p, At(Step, 0f, gait: -1f, speed: 0f), Step);
        Push(p, At(2 * Step, 2.6f, gait: -1f, speed: 40f), 2 * Step);
        Push(p, At(3 * Step, 5.2f, gait: -1f, speed: 40f), 3 * Step);
        var moves = new System.Collections.Generic.List<FFXU.Runtime.WalkModel.Move>();
        for (double now = 100; now < 100 + 3 * Step; now += 2)
        {
            var move = RemoteFigures.MoveFor(Sample(p, now));
            if (moves.Count == 0 || moves[moves.Count - 1] != move) moves.Add(move);
        }
        Assert.That(moves, Is.EqualTo(new[] { FFXU.Runtime.WalkModel.Move.Stand, FFXU.Runtime.WalkModel.Move.Run }));
    }

    [Test]
    public void AStandingFigureIsNotCarriedOn()
    {
        var p = new RemoteFigurePlayout();
        Push(p, At(0, 0f, gait: 0f, speed: 45f), 0);
        Push(p, At(Step, 3f, gait: 0f, speed: 45f), Step);
        var s = Sample(p, Step + 100 + 200);
        Assert.That(s.Extrapolated, Is.False);
        Assert.That(s.Position.x, Is.EqualTo(3f));
    }

    [Test]
    public void TangentsAreCappedSoASharpTurnStaysNearItsPath()
    {
        // fast along x, then a tiny step: an uncapped tangent would loop far out
        var p = new RemoteFigurePlayout();
        Push(p, At(0, 0f), 0);
        Push(p, At(Step, 50f), Step);
        Push(p, At(2 * Step, 50.5f), 2 * Step);
        Push(p, At(3 * Step, 100f), 3 * Step);
        for (double now = Step + 100; now <= 2 * Step + 100; now += 1)
        {
            float x = Sample(p, now).Position.x;
            Assert.That(x, Is.InRange(50f - 0.4f, 50.5f + 0.4f));
        }
    }

    [Test]
    public void HeightIsLinearAndTheFacingTurnsTheShortWay()
    {
        var p = new RemoteFigurePlayout();
        Push(p, At(0, 0f, y: 0f, facing: 3f), 0);
        Push(p, At(100, 4f, y: 10f, facing: -3f), 100);
        Sample(p, 100);
        var s = Sample(p, 125); // 100 ms behind: a quarter of the way from the first pose to the second
        Assert.That(s.Position.y, Is.EqualTo(2.5f).Within(0.01f));
        float short_ = 2f * Mathf.PI - 6f;
        Assert.That(s.Facing, Is.EqualTo(3f + short_ * 0.25f).Within(0.001f));
    }

    [Test]
    public void AnotherRoomOrAClockThatStartedOverBeginsAgain()
    {
        var p = new RemoteFigurePlayout();
        Push(p, At(1000, 0f), 1000);
        Push(p, At(1066, 1f), 1066);
        Push(p, At(1132, 500f, room: 44), 1132);
        Assert.That(p.Count, Is.EqualTo(1));
        Assert.That(p.Newest.Room, Is.EqualTo(44));
        Push(p, At(1100, 2f, room: 43), 1140); // late, from the room it left
        Assert.That(p.Newest.Room, Is.EqualTo(44));
        Push(p, At(900_000, 5f, room: 44), 1200);
        Push(p, At(10, 7f, room: 44), 1300);
        Assert.That(p.Count, Is.EqualTo(1), "the sender started over");
        Assert.That(p.Newest.X, Is.EqualTo(7f));
    }

    [TestCase(1500)]
    [TestCase(3000)]
    [TestCase(4900)]
    public void AClockThatStepsBackStopsTheFigureForAMomentOnly(double back)
    {
        // the player walks on at 45 units a second; the sender's clock is put back after two seconds
        var p = new RemoteFigurePlayout();
        int sent = 0;
        for (double now = 0; now < 4000; now += 5)
        {
            while (sent * Step <= now)
            {
                double t = sent * Step;
                Push(p, At(20_000 + t - (t >= 2000 ? back : 0), (float)(t * 0.045)), t);
                sent++;
            }
            var s = Sample(p, now);
            if (now > 2000 + 4 * Step + 110) Assert.That(s.Position.x, Is.EqualTo((float)((now - 100) * 0.045)).Within(0.1f), "time " + now);
        }
    }

    [Test]
    public void AClockThatStepsBackWithANewRoomIsNotTakenForALatePose()
    {
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 15; i++) Push(p, At(20_000 + i * Step, i), i * Step);
        for (int i = 15; i < 20; i++) Push(p, At(17_000 + i * Step, i, room: 44), i * Step);
        Assert.That(p.Newest.Room, Is.EqualTo(44));
    }

    [Test]
    public void OldPacketsThatComeAgainDoNotStartItOver()
    {
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 30; i++) Push(p, At(i * Step, i), i * Step);
        for (int n = 0; n < 8; n++) Push(p, At(3 * Step, 3f), 30 * Step); // one packet, eight times
        for (int i = 0; i < 3; i++) Push(p, At(i * Step, i), 30 * Step); // three stragglers, then a new one, then more
        Push(p, At(30 * Step, 30f), 30 * Step);
        for (int i = 3; i < 6; i++) Push(p, At(i * Step, i), 30 * Step);
        Assert.That(p.Count, Is.EqualTo(31));
        Assert.That(p.Newest.X, Is.EqualTo(30f));
    }

    [TestCase(0)]
    [TestCase(40)]
    public void AfterALongStandTheTurnAndTheFirstStepAreSpreadOverFrames(double late)
    {
        // a standing player sends one pose a second; then it turns a quarter round and walks at 45 units a second
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 4; i++) Push(p, At(i * 1000, 0f, gait: 0f, speed: 0f), i * 1000);
        double begin = 3900;
        int sent = 0;
        float facing = 0f, z = 0f, turn = 0f, step = 0f, back = 0f;
        const double frame = 1000.0 / 60.0;
        for (double now = 3000; now < 5000; now += frame)
        {
            while (begin + sent * Step + late <= now)
            {
                double t = begin + sent * Step;
                Push(p, At(t, 0f, (float)((t - begin + 33) * 0.045), facing: Mathf.PI / 2f), now);
                sent++;
            }
            var s = Sample(p, now);
            turn = Mathf.Max(turn, Mathf.Abs(s.Facing - facing));
            step = Mathf.Max(step, Mathf.Abs(s.Position.z - z));
            back = Mathf.Min(back, s.Position.z - z);
            facing = s.Facing; z = s.Position.z;
        }
        Assert.That(facing, Is.EqualTo(Mathf.PI / 2f).Within(1e-4f), "it got there");
        Assert.That(turn * Mathf.Rad2Deg, Is.LessThan(35f), "the most it turned in one frame");
        Assert.That(step, Is.LessThan(2f * 0.045f * (float)frame), "the longest step in one frame: at most twice an even one");
        Assert.That(back, Is.GreaterThan(-1e-3f), "never backward");
    }

    [Test]
    public void TheRingHoldsThirtyTwoAndDropsTheOldest()
    {
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 40; i++) Push(p, At(i * Step, i), i * Step);
        Assert.That(p.Count, Is.EqualTo(RemoteFigurePlayout.Capacity));
        Push(p, At(0, 777f), 40 * Step); // older than the ring: dropped
        Push(p, At(20.5 * Step, 20.5f), 40 * Step); // late but inside: takes its place
        Assert.That(p.Count, Is.EqualTo(RemoteFigurePlayout.Capacity));
        Assert.That(p.Newest.X, Is.EqualTo(39f));
    }

    [Test]
    public void PosesOutsideTheLimitsAreRefusedWithTheReason()
    {
        void Refused(RemotePose pose, string word)
        {
            var p = new RemoteFigurePlayout();
            Assert.That(p.Push(pose, 0, out string why), Is.False, word);
            Assert.That(why, Does.Contain(word));
            Assert.That(p.Count, Is.EqualTo(0));
        }
        Refused(At(double.NaN, 0f), "t must");
        Refused(At(0, 0f, room: -1), "room");
        Refused(At(0, 0f, room: 70000), "room");
        Refused(At(0, 100001f), "x, y and z");
        Refused(At(0, 0f, y: float.NaN), "x, y and z");
        Refused(At(0, 0f, z: float.NegativeInfinity), "x, y and z");
        Refused(At(0, 0f, facing: 12.6f), "facing");
        Refused(At(0, 0f, speed: -1f), "speed");
        Refused(At(0, 0f, speed: 2001f), "speed");
        Refused(At(0, 0f, gait: -0.5f), "gait");
        Refused(At(0, 0f, gait: 201f), "gait");
        Refused(At(0, 0f, gait: float.NaN), "gait");
        var ok = new RemoteFigurePlayout();
        Push(ok, At(0, -1e5f, 1e5f, gait: -1f, speed: 2000f, facing: -12.5f), 0);
        Push(ok, At(1, -1e5f, 1e5f, gait: 200f, speed: 0f), 0);
    }

    [Test]
    public void PushAndSampleAllocateNothing()
    {
        var p = new RemoteFigurePlayout();
        for (int i = 0; i < 40; i++) { p.Push(At(i * Step, i), i * Step, out _); p.Sample(i * Step, out _); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 40; i < 400; i++) { p.Push(At(i * Step, i), i * Step, out _); p.Sample(i * Step, out _); }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.EqualTo(0));
    }
}
