// FFXU (lane B154, blitz-ui): the match record parser and the radar's mapping.
using System;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class BlitzTests
    {
        private static byte[] Record()
        {
            var b = new byte[BlitzState.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'Z';
            BitConverter.GetBytes((ushort)1).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)BlitzState.WireBytes).CopyTo(b, 6);
            BitConverter.GetBytes(4242u).CopyTo(b, 8);
            BitConverter.GetBytes((ushort)(BlitzState.FlagActive | BlitzState.FlagMenu | BlitzState.FlagBall)).CopyTo(b, 12);
            b[14] = 9; b[15] = 2; b[16] = 1; b[17] = 0; b[18] = 0; b[19] = 2;
            BitConverter.GetBytes(186).CopyTo(b, 20); // TIME 03:06
            BitConverter.GetBytes(300).CopyTo(b, 24); // a 5-minute half
            b[28] = 0; b[29] = 1; b[30] = 0xff;
            BitConverter.GetBytes(55).CopyTo(b, 32);
            BitConverter.GetBytes(-7).CopyTo(b, 36);
            BitConverter.GetBytes(12).CopyTo(b, 40);
            BitConverter.GetBytes((ushort)0xfffb).CopyTo(b, 44); // slot 2 missing
            BitConverter.GetBytes(1.5f).CopyTo(b, 48);
            BitConverter.GetBytes(-2f).CopyTo(b, 52);
            BitConverter.GetBytes(3f).CopyTo(b, 56);
            for (int s = 0; s < BlitzState.Slots; s++)
            {
                BitConverter.GetBytes(10f * s).CopyTo(b, 60 + 12 * s);
                BitConverter.GetBytes(-1f).CopyTo(b, 64 + 12 * s);
                BitConverter.GetBytes(-5f * s).CopyTo(b, 68 + 12 * s);
            }
            for (int i = 0; i < BlitzState.Stats * BlitzState.Slots; i++)
                BitConverter.GetBytes((short)(100 + i)).CopyTo(b, 256 + 2 * i);
            return b;
        }

        [Test]
        public void TheMatchRecordDecodesEveryField()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(Record(), BlitzState.WireBytes), Is.True);
            Assert.That(s.Update, Is.EqualTo(4242u));
            Assert.That(s.Active && s.MenuUp && s.HasBall, Is.True);
            Assert.That(s.Holder, Is.EqualTo(9));
            Assert.That(s.HolderKnown, Is.True);
            Assert.That(s.HolderIsOurs, Is.False, "slot 9 is an opponent");
            Assert.That(s.ScoreA, Is.EqualTo(1));
            Assert.That(s.ScoreB, Is.EqualTo(0));
            Assert.That(s.Met, Is.EqualTo(2));
            Assert.That(s.SecondsLeft, Is.EqualTo(114), "the clock counts seconds: 300 - 186");
            Assert.That((s.Breakthrough, s.Action, s.PassTo), Is.EqualTo(((sbyte)0, (sbyte)1, (sbyte)-1)));
            Assert.That((s.AimX, s.AimY, s.Keeper), Is.EqualTo((55, -7, 12)));
            Assert.That(s.HasSlot(1), Is.True);
            Assert.That(s.HasSlot(2), Is.False);
            Assert.That(s.HasSlot(16), Is.False);
            Assert.That(s.X[15], Is.EqualTo(150f));
            Assert.That(s.Z[15], Is.EqualTo(-75f));
            Assert.That(s.BallZ, Is.EqualTo(3f));
            Assert.That(s.StatOf(1, 3), Is.EqualTo(100 + 16 + 3));
            Assert.That(s.StatOf(4, 0), Is.EqualTo(0), "out of range reads 0");
        }

        [Test]
        public void ABadRecordClearsTheState()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(Record(), BlitzState.WireBytes), Is.True);
            var bad = Record(); bad[3] = (byte)'M';
            Assert.That(s.Decode(bad, BlitzState.WireBytes), Is.False);
            Assert.That(s.Active, Is.False);
            Assert.That(s.Holder, Is.EqualTo(0xff));
            Assert.That(s.Decode(Record(), 100), Is.False, "short");
            var version = Record(); version[4] = 2;
            Assert.That(s.Decode(version, BlitzState.WireBytes), Is.False, "another version");
            Assert.That(s.SecondsLeft, Is.EqualTo(-1));
        }

        [Test]
        public void TheRadarShowsSwimmersAndKeepersAndKeepsThemOnThePool()
        {
            // workers 2-6 and 10-14 swim, 7 and 15 keep: slots 0-5 and 8-13; 6, 7, 14 and 15 aren't players
            Assert.That(BlitzRadar.Drawn(0) && BlitzRadar.Drawn(5) && BlitzRadar.Drawn(8) && BlitzRadar.Drawn(13), Is.True);
            Assert.That(BlitzRadar.Drawn(6) || BlitzRadar.Drawn(7) || BlitzRadar.Drawn(14) || BlitzRadar.Drawn(15), Is.False);
            Assert.That(BlitzRadar.Keeper(5) && BlitzRadar.Keeper(13), Is.True);
            Assert.That(BlitzRadar.Keeper(4), Is.False);

            var b = new BlitzRadar.PoolBounds();
            Assert.That(b.Valid, Is.False);
            b.Grow(float.NaN, 0f);
            Assert.That(b.Valid, Is.False, "a NaN position doesn't start the bounds");
            b.Grow(-100f, -50f);
            b.Grow(100f, 50f);
            var centre = b.Map(0f, 0f, 200f);
            Assert.That(centre.x, Is.EqualTo(100f).Within(0.01f));
            Assert.That(centre.y, Is.EqualTo(100f).Within(0.01f));
            // everything maps inside the circle, far points onto its edge
            var far = b.Map(10000f, 0f, 200f);
            Assert.That(far.x, Is.EqualTo(196f).Within(0.01f));
            Assert.That(far.y, Is.EqualTo(100f).Within(0.01f));
            var corner = b.Map(100f, 50f, 200f);
            Assert.That((corner - centre).magnitude, Is.LessThanOrEqualTo(96.01f));
        }

        [Test]
        public void TheRadarTextIsTheScoreAndTheClock()
        {
            Assert.That(BlitzRadar.ScoreText(2, 1), Is.EqualTo("<color=#60B0FF>2</color> – <color=#FF9648>1</color>"));
            Assert.That(BlitzRadar.ClockText(125), Is.EqualTo("2:05"));
            Assert.That(BlitzRadar.ClockText(0), Is.EqualTo("0:00"));
        }
    }
}
