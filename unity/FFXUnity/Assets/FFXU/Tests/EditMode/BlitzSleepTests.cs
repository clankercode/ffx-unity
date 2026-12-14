// FFXU (lane B362, blitz-sleep-marker): the record's sleep block and the radar's darkened marker.
using System;
using FFXU.Interop;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class BlitzSleepTests
    {
        private const int Status = 800, Ticks = 816;

        /// <summary>A v3 record of a match with every swimmer placed, with <paramref name="asleep"/> asleep.</summary>
        private static byte[] Record(params (int slot, ushort ticks)[] asleep)
        {
            var b = new byte[BlitzState.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'Z';
            BitConverter.GetBytes(BlitzState.WireVersion).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)BlitzState.WireBytes).CopyTo(b, 6);
            BitConverter.GetBytes((ushort)BlitzState.FlagActive).CopyTo(b, 12);
            b[15] = 2;
            BitConverter.GetBytes((ushort)0x3f3f).CopyTo(b, 44);
            for (int s = 0; s < BlitzState.Slots; s++)
                BitConverter.GetBytes(100f * s).CopyTo(b, 60 + 12 * s);
            foreach (var (slot, ticks) in asleep)
            {
                b[Status + slot] = BlitzState.StatusAsleep;
                BitConverter.GetBytes(ticks).CopyTo(b, Ticks + 2 * slot);
            }
            return b;
        }

        /// <summary>The marker the radar draws for <paramref name="slot"/>'s swimmer of the decoded state.</summary>
        private static Color32 Colour(BlitzState s, int slot) =>
            BlitzRadar.MarkerColour(BlitzRadar.IsOurs(slot, s.Tutorial, false), s.Asleep(slot));

        /// <summary>WCAG's relative luminance of an sRGB colour.</summary>
        private static double Light(Color32 c)
        {
            static double Ch(byte v)
            {
                double x = v / 255.0;
                return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Ch(c.r) + 0.7152 * Ch(c.g) + 0.0722 * Ch(c.b);
        }

        private static double Contrast(Color32 a, Color32 b) =>
            (Math.Max(Light(a), Light(b)) + 0.05) / (Math.Min(Light(a), Light(b)) + 0.05);

        [Test]
        public void TheSleepBlockDecodesEachSwimmersStatusAndTicks()
        {
            var s = new BlitzState();
            Assert.That(BlitzState.WireVersion, Is.EqualTo(3));
            Assert.That(BlitzState.WireBytes, Is.EqualTo(848), "the native side asserts the same (abi/blitz.rs)");
            Assert.That(FfxGame.BlitzRecordBytes, Is.EqualTo(BlitzState.WireBytes),
                "Interop and Runtime agree on v3 size");
            Assert.That(Ticks + sizeof(ushort) * BlitzState.Slots, Is.EqualTo(BlitzState.WireBytes),
                "the block ends the record");
            Assert.That(s.Decode(Record((1, 800), (9, 1)), BlitzState.WireBytes), Is.True);
            Assert.That(s.Asleep(1), Is.True, "put to sleep this tick");
            Assert.That(s.Asleep(9), Is.True, "his last tick is still asleep");
            Assert.That(((int)s.Status[1], (int)s.Sleep[1]), Is.EqualTo(((int)BlitzState.StatusAsleep, 800)));
            Assert.That(((int)s.Status[9], (int)s.Sleep[9]), Is.EqualTo(((int)BlitzState.StatusAsleep, 1)));
            for (int slot = 0; slot < BlitzState.Slots; slot++)
                if (slot != 1 && slot != 9)
                    Assert.That(((int)s.Status[slot], (int)s.Sleep[slot]), Is.EqualTo((0, 0)),
                        "slot " + slot + " stays awake");
            Assert.That(s.Asleep(-1) || s.Asleep(BlitzState.Slots), Is.False, "no such swimmer is asleep");
            var old = Record();
            BitConverter.GetBytes((ushort)2).CopyTo(old, 4);
            BitConverter.GetBytes((ushort)800).CopyTo(old, 6);
            Assert.That(s.Decode(old, 800), Is.False,
                "a v2 record (an older native library) is refused, not read as awake");
            Assert.That((s.Active, s.Asleep(1)), Is.EqualTo((false, false)), "and the state is cleared");
            Assert.That(s.Decode(Record((1, 800)), BlitzState.WireBytes), Is.True);
            Assert.That(s.Decode(old, BlitzState.WireBytes), Is.False,
                "a v2 header in an 848-byte buffer is also refused");
            Assert.That((s.Active, s.Asleep(1)), Is.EqualTo((false, false)));
        }

        [Test]
        public void ASleepingSwimmersMarkerIsHisTeamColourDarkenedAndStillReadable()
        {
            foreach (bool ours in new[] { true, false })
            {
                string team = ours ? "ours" : "theirs";
                Color32 awake = BlitzRadar.MarkerColour(ours, false), asleep = BlitzRadar.MarkerColour(ours, true);
                var blue = new Color32(96, 176, 255, 255);
                var orange = new Color32(255, 150, 72, 255);
                Assert.That(awake, Is.EqualTo(ours ? blue : orange), team + ": an awake marker keeps its colour");
                // every channel at the dim share: darker, the same hue
                Assert.That((float)asleep.r, Is.InRange(awake.r * 0.6f, awake.r * 0.7f), team);
                Assert.That((float)asleep.g, Is.InRange(awake.g * 0.6f, awake.g * 0.7f), team);
                Assert.That((float)asleep.b, Is.InRange(awake.b * 0.6f, awake.b * 0.7f), team);
                Assert.That(Light(asleep), Is.LessThan(Light(awake) * 0.45), team + ": about a third of the light");
                Assert.That(asleep.a, Is.EqualTo(awake.a), team);
                // still readable: against the pool (its fill over a black scene, the darkest it gets)
                var f = BlitzRadar.PoolFill;
                var pool = new Color32((byte)(f.r * f.a / 255), (byte)(f.g * f.a / 255), (byte)(f.b * f.a / 255), 255);
                Assert.That(Contrast(asleep, pool), Is.GreaterThanOrEqualTo(3.0), team + ": readable against the pool");
                // the hue keeps the teams apart where they are both asleep
                Assert.That(asleep.b > asleep.r, Is.EqualTo(ours), team + ": blue is ours, orange theirs");
            }
            Assert.That(BlitzRadar.AsleepShade, Is.EqualTo(0.65f));
        }

        [Test]
        public void WakingRestoresTheMarker()
        {
            var s = new BlitzState();
            var asleep = Record((4, 800), (12, 300));
            Assert.That(s.Decode(asleep, asleep.Length), Is.True);
            Assert.That(Colour(s, 4), Is.EqualTo(BlitzRadar.MarkerColour(true, true)), "a swimmer of ours");
            Assert.That(Colour(s, 12), Is.EqualTo(BlitzRadar.MarkerColour(false, true)), "one of theirs");
            Assert.That(Colour(s, 5), Is.EqualTo(BlitzRadar.MarkerColour(true, false)),
                "his awake neighbour never changed");
            Assert.That(Colour(s, 4), Is.Not.EqualTo(Colour(s, 5)), "and is told from him");
            // the ticks run out: the next update's record has him awake again
            var awake = Record();
            Assert.That(s.Decode(awake, awake.Length), Is.True);
            Assert.That((s.Asleep(4), s.Asleep(12), (int)s.Sleep[4], (int)s.Status[12]),
                Is.EqualTo((false, false, 0, 0)));
            Assert.That(Colour(s, 4), Is.EqualTo(BlitzRadar.MarkerColour(true, false)));
            Assert.That(Colour(s, 12), Is.EqualTo(BlitzRadar.MarkerColour(false, false)));
            // a match that ends leaves nothing asleep either
            s.Clear();
            Assert.That((s.Asleep(4), (int)s.Sleep[12], (int)s.Status[4]), Is.EqualTo((false, 0, 0)));
        }

        [Test]
        public void SleepDrillWaitsForVisibleMatchWithSpreadOutSwimmers()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(Record(), BlitzState.WireBytes), Is.True);
            s.HalfLength = 300;
            // Pre-kickoff: every field swimmer stacked at (0,0) while fading — not ready for screenshots
            for (int i = 0; i < BlitzState.Slots; i++) { s.X[i] = 0f; s.Z[i] = 0f; }
            s.Z[5] = -580f; s.Z[13] = 580f;
            Assert.That(BlitzSelfTest.SleepDrillReady(s, radarShown: true, fading: true), Is.False,
                "must not fire during fade-in");
            Assert.That(BlitzSelfTest.SleepDrillReady(s, radarShown: true, fading: false), Is.False,
                "must not fire while field swimmers are stacked at origin");

            // Spread field swimmers out across the pool
            float[] xs = { -250f, 250f, 0f, -200f, 200f, 0f };
            float[] zs = { 120f, 120f, -40f, -280f, -280f, -580f };
            for (int i = 0; i < 6; i++)
            {
                s.X[i] = xs[i]; s.Z[i] = zs[i];
                s.X[8 + i] = -xs[i]; s.Z[8 + i] = -zs[i];
            }
            s.HalfLength = 0;
            Assert.That(BlitzSelfTest.SleepDrillReady(s, radarShown: true, fading: false), Is.False,
                "must wait until the match script has initialized half length");
            s.HalfLength = 300;
            Assert.That(BlitzSelfTest.SleepDrillReady(s, radarShown: false, fading: false), Is.False,
                "must wait until the radar itself is shown");
            Assert.That(BlitzSelfTest.SleepDrillReady(s, radarShown: true, fading: false), Is.True,
                "visible match with spread-out swimmers is ready");
        }

        [Test]
        public void SleepDrillVerifiesMarkersRestoreAfterWaking()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(Record((1, 800), (9, 800)), BlitzState.WireBytes), Is.True);
            Assert.That(BlitzSelfTest.SleepAfterWrong(s, false, Array.Empty<int>()), Is.Not.Empty,
                "a swimmer still asleep after clearing AsleepForTest must fail the drill");
            Assert.That(s.Decode(Record(), BlitzState.WireBytes), Is.True);
            Assert.That(BlitzSelfTest.SleepAfterWrong(s, false, Array.Empty<int>()), Is.Empty,
                "all awake after clearing AsleepForTest passes");
        }

        [Test]
        public void SleepDrillPicksNonHolderSwimmersFromBothTeamsAndAKeeper()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(Record(), BlitzState.WireBytes), Is.True);
            s.Holder = 0; // slot 0 holds the ball (yellow ring)
            float[] xs = { -250f, 250f, 0f, -200f, 200f, 0f };
            float[] zs = { 120f, 120f, -40f, -280f, -280f, -580f };
            for (int i = 0; i < 6; i++)
            {
                s.X[i] = xs[i]; s.Z[i] = zs[i];
                s.X[8 + i] = -xs[i]; s.Z[8 + i] = -zs[i];
            }
            int[] picked = BlitzSelfTest.PickSleepDrillSlots(s);
            Assert.That(picked.Length, Is.EqualTo(3));
            Assert.That(picked, Has.No.Member(0), "avoid the ball holder so the yellow ring does not obscure the dot");
            Assert.That(picked, Has.Some.InRange(0, 4), "one field swimmer of ours");
            Assert.That(picked, Has.Some.InRange(8, 12), "one field swimmer of theirs");
            Assert.That(picked, Has.Member(5), "a keeper square");
        }

        [Test]
        public void DecodeAndMarkerColourAllocateNothing()
        {
            var s = new BlitzState();
            var rec = Record((1, 800), (9, 400));
            // Warm up JIT
            Assert.That(s.Decode(rec, rec.Length), Is.True);
            _ = BlitzRadar.MarkerColour(true, s.Asleep(1));
            _ = BlitzRadar.MarkerColour(false, s.Asleep(9));

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int n = 0; n < 100; n++)
            {
                s.Decode(rec, rec.Length);
                for (int i = 0; i < BlitzState.Slots; i++)
                    _ = BlitzRadar.MarkerColour(i < BlitzState.TeamSize, s.Asleep(i));
            }
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L), "in-place decode and marker colour must allocate 0 bytes");
        }

        [Test]
        public void ExhibitionKeySelectsExhibitionAndOpponentInSetupMenu()
        {
            // Disabled when team < 0
            Assert.That(BlitzSelfTest.ExhibitionKey(0, 0, 7, -1), Is.EqualTo(0));
            // Stadium menu (msg 0/1): move down to row 2 (Exhibition), confirm on row 2
            Assert.That(BlitzSelfTest.ExhibitionKey(0, 0, 7, 2), Is.EqualTo(0xd0), "Down toward Exhibition");
            Assert.That(BlitzSelfTest.ExhibitionKey(1, 2, 7, 2), Is.EqualTo(0x1c), "Confirm on Exhibition");
            Assert.That(BlitzSelfTest.ExhibitionKey(1, 4, 7, 2), Is.EqualTo(0xc8), "Up toward Exhibition");
            // Opponent list (msg 8): move to team 2 (Al Bhed Psyches), confirm on team 2
            Assert.That(BlitzSelfTest.ExhibitionKey(8, 0, 5, 2), Is.EqualTo(0xd0), "Down toward Al Bhed Psyches");
            Assert.That(BlitzSelfTest.ExhibitionKey(8, 2, 5, 2), Is.EqualTo(0x1c), "Confirm on Al Bhed Psyches");
            // Unrelated menu message stays untouched
            Assert.That(BlitzSelfTest.ExhibitionKey(20, 0, 7, 2), Is.EqualTo(0));
        }
    }
}
