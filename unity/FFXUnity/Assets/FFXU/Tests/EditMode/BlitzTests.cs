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
            BitConverter.GetBytes(BlitzState.WireVersion).CopyTo(b, 4);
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
            var version = Record(); version[4] = 1; // a v1 record (lane B167) is refused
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
            float span = 100f - BlitzRadar.PlotInset;
            // everything maps inside the circle, far points onto its edge (default attack +z: +z left, -z right, +x up)
            var farLeft = b.Map(0f, 10000f, 200f);
            Assert.That(farLeft.x, Is.EqualTo(100f - span).Within(0.01f));
            Assert.That(farLeft.y, Is.EqualTo(100f).Within(0.01f));
            var farUp = b.Map(10000f, 0f, 200f);
            Assert.That(farUp.x, Is.EqualTo(100f).Within(0.01f));
            Assert.That(farUp.y, Is.EqualTo(100f - span).Within(0.01f));
            var corner = b.Map(100f, 50f, 200f);
            Assert.That((corner - centre).magnitude, Is.LessThanOrEqualTo(span + 0.01f));
        }

        [Test]
        public void EverySwimmerGetsAHeadingFromItsMovesAndKeepsItWhileStill()
        {
            var h = new BlitzRadar.HeadingTracker();
            h.Track(0, 0f, 0f);
            Assert.That(h.Heading(0, out _, out _), Is.False, "no heading before it moves");
            h.Track(0, 30f, 40f);
            Assert.That(h.Heading(0, out float dx, out float dz), Is.True);
            Assert.That(dx, Is.EqualTo(0.6f).Within(1e-4f));
            Assert.That(dz, Is.EqualTo(0.8f).Within(1e-4f));
            // a menu pauses the match: no move, the heading stays
            h.Track(0, 30f, 40f);
            h.Track(0, 30.5f, 40f);
            Assert.That(h.Heading(0, out dx, out dz) && dx > 0.59f && dz > 0.79f, Is.True);
            // turns back
            h.Track(0, 30f, 10f);
            Assert.That(h.Heading(0, out dx, out dz) && dz < -0.99f, Is.True);
            h.Reset();
            Assert.That(h.Heading(0, out _, out _), Is.False, "a new match starts without headings");
            h.Track(99, 1f, 1f); // out of range: ignored
            Assert.That(h.Heading(99, out _, out _), Is.False);
        }

        [Test]
        public void TheRadarShowsTheWholePoolFromTheStart()
        {
            var b = BlitzRadar.PoolBounds.WholePool();
            Assert.That(b.Valid, Is.True);
            // both keepers (z ±580) sit inside the circle along the horizontal left/right goal axis
            var oppGoal = b.Map(0f, 580f, 200f);
            var ourGoal = b.Map(0f, -580f, 200f);
            Assert.That(oppGoal.x, Is.GreaterThan(BlitzRadar.PlotInset).And.LessThan(20f), "opponents' goal near left edge");
            Assert.That(ourGoal.x, Is.GreaterThan(180f).And.LessThan(200f - BlitzRadar.PlotInset), "our goal near right edge");
            Assert.That(oppGoal.y, Is.EqualTo(100f).Within(0.01f));
            Assert.That(ourGoal.y, Is.EqualTo(100f).Within(0.01f));
            Assert.That((oppGoal + ourGoal) * 0.5f, Is.EqualTo(new UnityEngine.Vector2(100f, 100f)));
        }

        /// <summary>
        /// The radar is the pool seen from above as the 3D view shows it (not mirrored), turned so our attack direction
        /// points left and our own goal sits on the right. The 3D world puts game (x, y, z) at Unity (x, -y, z)
        /// (<c>GameStateView.FieldPoint</c>); a camera looking down with Unity up = (attack.y, 0, -attack.x) has
        /// opponents' goal on its left and ours on its right, with zero mirroring.
        /// </summary>
        [Test]
        public void TheRadarIsThePoolSeenFromAboveAsTheWorldIsDrawn()
        {
            var b = BlitzRadar.PoolBounds.WholePool();
            var attacks = new[]
            {
                new UnityEngine.Vector2(0f, 1f),    // 1st half / default (+z attack -> left)
                new UnityEngine.Vector2(0f, -1f),   // swapped ends / Team B (-z attack -> left)
                new UnityEngine.Vector2(1f, 0f),    // rotated 90 deg (+x attack -> left)
                new UnityEngine.Vector2(0.6f, 0.8f),// arbitrary angle
            };
            foreach (var attack in attacks)
            {
                var centre = b.Map(0f, 0f, 200f, attack);
                var opp = b.Map(attack.x * 580f, attack.y * 580f, 200f, attack);
                var ours = b.Map(-attack.x * 580f, -attack.y * 580f, 200f, attack);
                Assert.That(opp.x, Is.LessThan(centre.x - 70f), $"attack {attack}: opponents' goal left");
                Assert.That(opp.y, Is.EqualTo(centre.y).Within(0.01f), $"attack {attack}: opponents' goal centred vertically");
                Assert.That(ours.x, Is.GreaterThan(centre.x + 70f), $"attack {attack}: our goal right");
                Assert.That(ours.y, Is.EqualTo(centre.y).Within(0.01f), $"attack {attack}: our goal centred vertically");

                // verify exact non-mirrored top-down Unity camera orientation
                var camUp = new UnityEngine.Vector3(attack.y, 0f, -attack.x);
                var down = UnityEngine.Quaternion.LookRotation(UnityEngine.Vector3.down, camUp);
                var inv = UnityEngine.Quaternion.Inverse(down);
                foreach (var pt in new[] { new UnityEngine.Vector3(300f, 0f, 0f), new UnityEngine.Vector3(0f, 0f, 300f), new UnityEngine.Vector3(180f, 0f, 240f) })
                {
                    var plotted = b.Map(pt.x, pt.z, 200f, attack) - centre;
                    var cam = inv * FFXU.Runtime.GameStateView.FieldPoint(pt);
                    // camera space: +x right, +y up; plot space: +x right, +y down
                    var expectedDir = new UnityEngine.Vector2(cam.x, -cam.y).normalized;
                    Assert.That(UnityEngine.Vector2.Dot(plotted.normalized, expectedDir), Is.GreaterThan(0.999f),
                        $"attack {attack}, pt {pt}: non-mirrored top-down camera match");
                }

                // heading arrow points exactly where Map moves the swimmer
                var step = b.Map(30f, 40f, 200f, attack) - centre;
                var h = BlitzRadar.ScreenHeading(0.6f, 0.8f, attack);
                Assert.That(UnityEngine.Vector2.Dot(step.normalized, h.normalized), Is.GreaterThan(0.999f),
                    $"attack {attack}: heading matches Map");
            }
        }

        private static BlitzState MatchWithKeepers(
            float ourX, float ourZ, float theirX, float theirZ,
            bool tutorial = false, ushort? slotMaskOverride = null)
        {
            var s = new BlitzState
            {
                Flags = (ushort)(BlitzState.FlagActive | BlitzState.FlagBall | (tutorial ? BlitzState.FlagTutorial : 0)),
                SlotMask = slotMaskOverride ?? (ushort)(tutorial ? 0x003f : 0x3f3f),
            };
            s.X[5] = ourX; s.Z[5] = ourZ;
            s.X[13] = theirX; s.Z[13] = theirZ;
            return s;
        }

        [Test]
        public void BothHalvesBothTeamsAndTutorialPutOpponentsGoalLeftAndOursRight()
        {
            var bounds = BlitzRadar.PoolBounds.WholePool();
            const float size = 300f;

            // 1. First half (bltz0000/bltz0002): our keeper slot 5 at (0, -580), opponents' keeper slot 13 at (0, +580)
            var firstHalf = MatchWithKeepers(0f, -580f, 0f, 580f);
            var a1 = BlitzRadar.ResolveAttack(firstHalf, BlitzRadar.DefaultAttack, playerIsTeamB: false);
            Assert.That(a1.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(a1.y, Is.EqualTo(1f).Within(1e-4f));
            var opp1 = bounds.Map(firstHalf.X[13], firstHalf.Z[13], size, a1);
            var our1 = bounds.Map(firstHalf.X[5], firstHalf.Z[5], size, a1);
            Assert.That(opp1.x, Is.LessThan(30f), "1st half: opponents' goal on left edge");
            Assert.That(our1.x, Is.GreaterThan(size - 30f), "1st half: our goal on right edge");
            Assert.That(BlitzRadar.ScreenHeading(0f, 1f, a1).x, Is.LessThan(-0.99f), "1st half: attacking +z points left");

            // 2. Second half with swapped ends: our keeper slot 5 at (0, +580), opponents' keeper slot 13 at (0, -580)
            var secondHalfSwapped = MatchWithKeepers(0f, 580f, 0f, -580f);
            var a2 = BlitzRadar.ResolveAttack(secondHalfSwapped, a1, playerIsTeamB: false);
            Assert.That(a2.x, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(a2.y, Is.EqualTo(-1f).Within(1e-4f));
            var opp2 = bounds.Map(secondHalfSwapped.X[13], secondHalfSwapped.Z[13], size, a2);
            var our2 = bounds.Map(secondHalfSwapped.X[5], secondHalfSwapped.Z[5], size, a2);
            Assert.That(opp2.x, Is.LessThan(30f), "2nd half (swapped): opponents' goal still on left edge");
            Assert.That(our2.x, Is.GreaterThan(size - 30f), "2nd half (swapped): our goal still on right edge");
            Assert.That(BlitzRadar.ScreenHeading(0f, -1f, a2).x, Is.LessThan(-0.99f), "2nd half (swapped): attacking -z points left");

            // 3. Player controls Team B (slots 8-15, keeper 13 at +580; opponents Team A, keeper 5 at -580)
            var teamB1 = BlitzRadar.ResolveAttack(firstHalf, BlitzRadar.DefaultAttack, playerIsTeamB: true);
            Assert.That(teamB1.y, Is.EqualTo(-1f).Within(1e-4f));
            Assert.That(bounds.Map(firstHalf.X[5], firstHalf.Z[5], size, teamB1).x, Is.LessThan(30f), "Team B 1st half: opponents (slot 5) left");
            Assert.That(bounds.Map(firstHalf.X[13], firstHalf.Z[13], size, teamB1).x, Is.GreaterThan(size - 30f), "Team B 1st half: ours (slot 13) right");
            Assert.That(BlitzRadar.IsOurs(13, false, playerIsTeamB: true), Is.True);
            Assert.That(BlitzRadar.IsOurs(5, false, playerIsTeamB: true), Is.False);
            // Team B after half-time swap (slot 13 at -580, slot 5 at +580)
            var teamB2 = BlitzRadar.ResolveAttack(secondHalfSwapped, teamB1, playerIsTeamB: true);
            Assert.That(teamB2.y, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(bounds.Map(secondHalfSwapped.X[5], secondHalfSwapped.Z[5], size, teamB2).x, Is.LessThan(30f), "Team B 2nd half: opponents (slot 5) left");
            Assert.That(bounds.Map(secondHalfSwapped.X[13], secondHalfSwapped.Z[13], size, teamB2).x, Is.GreaterThan(size - 30f), "Team B 2nd half: ours (slot 13) right");

            // 4. Tutorial (bltz0005): only slots 0..5 exist; slot 5 (worker 7) is the target keeper at (0, +580)
            var tutorial = MatchWithKeepers(0f, 580f, 0f, 0f, tutorial: true);
            var aTut = BlitzRadar.ResolveAttack(tutorial, BlitzRadar.DefaultAttack);
            Assert.That(aTut.y, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(bounds.Map(tutorial.X[5], tutorial.Z[5], size, aTut).x, Is.LessThan(30f), "tutorial: target keeper on left edge");
            Assert.That(BlitzRadar.IsOurs(0, tutorial: true), Is.True);
            Assert.That(BlitzRadar.IsOurs(5, tutorial: true), Is.False, "tutorial slot 5 is the target keeper");
        }

        [Test]
        public void KickOffOriginAndGoalTransientsKeepTheValidOrientation()
        {
            var bounds = BlitzRadar.PoolBounds.WholePool();
            const float size = 300f;

            // At init tick 0 both keepers sit at (0, 0, 0) before CT_0013_setPosition places them at z ±580
            var initZero = MatchWithKeepers(0f, 0f, 0f, 0f);
            var a0 = BlitzRadar.ResolveAttack(initZero, BlitzRadar.DefaultAttack);
            Assert.That(a0, Is.EqualTo(BlitzRadar.DefaultAttack), "init at origin keeps default attack (+z)");

            // During a goal, ball arrives in the opponents' net (0, +580) while keepers stay at their goals
            var goal = MatchWithKeepers(0f, -580f, 0f, 580f);
            goal.Holder = 0xff;
            goal.BallX = 0f; goal.BallZ = 580f;
            var aGoal = BlitzRadar.ResolveAttack(goal, a0);
            var ballPt = bounds.Map(goal.BallX, goal.BallZ, size, aGoal);
            Assert.That(ballPt.x, Is.LessThan(30f), "ball scored in opponents' goal plots at left edge");

            // One keeper briefly missing from SlotMask still resolves cleanly from the other keeper
            var onlyTheirs = MatchWithKeepers(0f, 0f, 0f, -580f, slotMaskOverride: (ushort)(1 << 13));
            Assert.That(BlitzRadar.ResolveAttack(onlyTheirs, BlitzRadar.DefaultAttack).y, Is.EqualTo(-1f).Within(1e-4f));
            var onlyOurs = MatchWithKeepers(0f, 580f, 0f, 0f, slotMaskOverride: (ushort)(1 << 5));
            Assert.That(BlitzRadar.ResolveAttack(onlyOurs, BlitzRadar.DefaultAttack).y, Is.EqualTo(-1f).Within(1e-4f));

            // Both keepers briefly missing keeps the previous orientation without snapping
            var none = MatchWithKeepers(0f, 0f, 0f, 0f, slotMaskOverride: 0);
            var kept = new UnityEngine.Vector2(0f, -1f);
            Assert.That(BlitzRadar.ResolveAttack(none, kept), Is.EqualTo(kept));
        }

        [Test]
        public void AKeeperOffHisLineDoesNotTiltThePlot()
        {
            // review: the keepers come out of their goals to block a shot; the goals stay on the z axis, so the plot must
            // stay square to it (opponents' goal straight left, ours straight right), in both halves and for either team
            var cases = new[]
            {
                (our: new UnityEngine.Vector2(-300f, -200f), their: new UnityEngine.Vector2(0f, 580f), teamB: false, z: 1f),
                (our: new UnityEngine.Vector2(0f, -580f), their: new UnityEngine.Vector2(350f, 250f), teamB: false, z: 1f),
                (our: new UnityEngine.Vector2(250f, 300f), their: new UnityEngine.Vector2(-200f, -580f), teamB: false, z: -1f),
                (our: new UnityEngine.Vector2(-300f, -200f), their: new UnityEngine.Vector2(0f, 580f), teamB: true, z: -1f),
            };
            foreach (var c in cases)
            {
                var s = MatchWithKeepers(c.our.x, c.our.y, c.their.x, c.their.y);
                var a = BlitzRadar.ResolveAttack(s, BlitzRadar.DefaultAttack, c.teamB);
                Assert.That(a.x, Is.EqualTo(0f), $"no tilt for {c}");
                Assert.That(a.y, Is.EqualTo(c.z), $"attack sign for {c}");
            }
            Assert.That(BlitzRadar.SnapToAxis(new UnityEngine.Vector2(0.9f, -0.2f)), Is.EqualTo(new UnityEngine.Vector2(1f, 0f)));
        }

        [Test]
        public void BiggerRadarClearsStatBoxesAndClockAtEveryAspectRatio()
        {
            var panels = new[]
            {
                new UnityEngine.Vector2(1280f, 720f),  // 16:9 (720p, 1080p, 1440p)
                new UnityEngine.Vector2(1280f, 960f),  // 4:3 (1440x1080)
                new UnityEngine.Vector2(1707f, 720f),  // 21:9 (2560x1080)
            };
            foreach (var panel in panels)
            {
                var r = BlitzRadar.ComputeLayout(panel);
                var frame = FFXU.Runtime.UI.MessageView.DesignFrame(panel);
                float stat5Bottom = frame.y + frame.height * 0.336f; // 5th stat row ends at ~242/720
                float timeTop = frame.y + frame.height * 0.775f;     // TIME dark bar starts at ~558/720
                Assert.That(r.width, Is.EqualTo(r.height).Within(0.01f), $"{panel}: square box");
                Assert.That(r.width, Is.GreaterThanOrEqualTo(300f).And.LessThanOrEqualTo(BlitzRadar.MaxBoxSize),
                    $"{panel}: ~1.5x bigger than old 230 pt box");
                Assert.That(r.x, Is.GreaterThanOrEqualTo(0f));
                Assert.That(r.xMax, Is.LessThanOrEqualTo(panel.x - 10f), $"{panel}: inside right edge");
                Assert.That(r.y, Is.GreaterThanOrEqualTo(stat5Bottom), $"{panel}: clears 5 top-right stat rows");
                Assert.That(r.yMax, Is.LessThanOrEqualTo(timeTop), $"{panel}: clears bottom-right TIME/score box");
            }
            // Super-ultrawide (32:9, clear of 16:9 HUD horizontally) grows all the way up to MaxBoxSize (400 px)
            var wide = BlitzRadar.ComputeLayout(new UnityEngine.Vector2(2560f, 720f));
            Assert.That(wide.width, Is.EqualTo(BlitzRadar.MaxBoxSize).Within(0.01f));
        }

        /// <summary>
        /// Review: the radar gives way to the Esc menu on the frame it opens, with no new game update (the menu holds the
        /// game; before, only <c>Render</c> on a new update applied it, so the radar stayed up under the menu).
        /// </summary>
        [Test]
        public void TheRadarHidesUnderAMenuWithoutAGameUpdate()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var radar = new BlitzRadar(root);
            Assert.That(radar.State.Decode(Record(), BlitzState.WireBytes), Is.True);
            radar.Bounds = BlitzRadar.PoolBounds.WholePool();
            radar.Cover(false);
            Assert.That(radar.Shown, Is.True);
            Assert.That(radar.Box.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex));
            radar.Cover(true);
            Assert.That(radar.Shown, Is.False, "the Esc menu opened while the game is held");
            Assert.That(radar.Box.style.display.value, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.None));
            radar.Cover(false);
            Assert.That(radar.Shown, Is.True, "back when the menu closes");
            radar.State.Clear();
            radar.Cover(false);
            Assert.That(radar.Shown, Is.False, "no match: never shown");
        }

        [Test]
        public void TheWireRecordIs848BytesWithTheV2BlockAfterTheStatRows()
        {
            // lane B180: the native side asserts the size (abi/blitz.rs; 848 since lane B362's v3); v1's 384 bytes end
            // with the stat rows
            Assert.That(BlitzState.WireBytes, Is.EqualTo(848));
            Assert.That(256 + sizeof(short) * BlitzState.Stats * BlitzState.Slots, Is.EqualTo(384),
                "the stat rows (i16[4][16] at 256) end where v2's block starts");
            Assert.That(524 + sizeof(short) * BlitzState.SetupStats * BlitzState.Slots, Is.EqualTo(780), "set-up stats end at the windows");
            var s = new BlitzState();
            var shortRecord = new byte[BlitzState.WireBytes - 1];
            Array.Copy(Record(), shortRecord, shortRecord.Length);
            Assert.That(s.Decode(shortRecord, shortRecord.Length), Is.False, "a record one byte short is refused");
            var b = Record();
            Assert.That(s.Decode(b, BlitzState.WireBytes), Is.True);
            Assert.That(BitConverter.ToUInt16(b, 6), Is.EqualTo((ushort)BlitzState.WireBytes), "the record says its own size");
        }

        /// <summary>
        /// A v2 record with the pass menu, facings, techniques, the team menus' block and the windows.
        /// </summary>
        private static byte[] RecordV2()
        {
            var b = Record();
            BitConverter.GetBytes((ushort)(BlitzState.FlagActive | BlitzState.FlagMenu | BlitzState.FlagPassMenu
                | BlitzState.FlagActionMenu)).CopyTo(b, 12);
            b[14] = 1; // our holder
            b[384] = 3; b[385] = 2; b[386] = 0; b[387] = 2; b[388] = 3; b[389] = 4;
            b[390] = 3; b[391] = 1;
            BitConverter.GetBytes((ushort)0x0009).CopyTo(b, 392); // slots 0 and 3
            BitConverter.GetBytes(1.5f).CopyTo(b, 396);
            BitConverter.GetBytes(-0.25f).CopyTo(b, 396 + 12);
            BitConverter.GetBytes((short)119).CopyTo(b, 460);
            BitConverter.GetBytes((short)3).CopyTo(b, 462);
            BitConverter.GetBytes((short)10).CopyTo(b, 464);
            // Jecht Shot 140 (shot, not affordable), Sphere Shot 110 (shot, affordable), a pass tech 50 (affordable)
            b[468] = 3; b[469] = BlitzState.TechShoot; BitConverter.GetBytes((short)140).CopyTo(b, 470);
            b[472] = 1; b[473] = BlitzState.TechShoot | BlitzState.TechAffordable; BitConverter.GetBytes((short)110).CopyTo(b, 474);
            b[476] = 15; b[477] = BlitzState.TechPass | BlitzState.TechAffordable; BitConverter.GetBytes((short)50).CopyTo(b, 478);
            b[488] = 2;
            for (int s = 0; s < BlitzState.Slots; s++) { b[492 + s] = (byte)(s + 10); b[508 + s] = (byte)(s < 6 ? 8 + s : 0xff); }
            for (int k = 0; k < BlitzState.SetupStats; k++)
                for (int s = 0; s < BlitzState.Slots; s++)
                    BitConverter.GetBytes((short)(k * 100 + s)).CopyTo(b, 524 + 2 * (k * BlitzState.Slots + s));
            for (int w = 0; w < BlitzState.Windows; w++) b[780 + w] = 0xff;
            b[780] = 42; b[783] = 39;
            return b;
        }

        [Test]
        public void TheV2BlockDecodesThePassTargetFacingsTechniquesAndTheTeamMenus()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(RecordV2(), BlitzState.WireBytes), Is.True);
            Assert.That(s.PassMenu && s.ActionMenu && !s.SetUp, Is.True);
            Assert.That((s.PassTarget, s.PassCursor), Is.EqualTo(((byte)3, (sbyte)2)));
            Assert.That(s.PassCandidates, Is.EqualTo(new byte[] { 0, 2, 3, 4 }));
            Assert.That(s.HasYaw(0) && s.HasYaw(3) && !s.HasYaw(1) && !s.HasYaw(16), Is.True);
            Assert.That(s.Yaw[0], Is.EqualTo(1.5f));
            Assert.That(s.Yaw[3], Is.EqualTo(-0.25f));
            Assert.That((s.HolderHp, s.PassBase, s.ShootBase, s.Barred), Is.EqualTo(((short)119, (short)3, (short)10, (byte)1)));
            Assert.That(s.TechCount, Is.EqualTo(3));
            Assert.That(s.TechId[0], Is.EqualTo(3));
            Assert.That(s.TechCost[0], Is.EqualTo(140));
            Assert.That(s.TechFlags[0] & BlitzState.TechAffordable, Is.EqualTo(0), "Jecht Shot at 140 HP with 119: greyed");
            Assert.That(s.TechFlags[1] & BlitzState.TechAffordable, Is.Not.EqualTo(0));
            Assert.That(s.Marker, Is.EqualTo(2));
            Assert.That(s.Player[5], Is.EqualTo(15));
            Assert.That(s.Mark[0], Is.EqualTo(8));
            Assert.That(s.Mark[7], Is.EqualTo(0xff));
            Assert.That(s.SetupOf(BlitzState.SetupStat.EN, 9), Is.EqualTo(209));
            Assert.That(s.SetupOf(BlitzState.SetupStat.CA, 15), Is.EqualTo(715));
            Assert.That(s.SetupOf(BlitzState.SetupStat.HP, 16), Is.EqualTo(0), "out of range reads 0");
            Assert.That(s.MessageIn(0), Is.EqualTo(42));
            Assert.That(s.MessageIn(1), Is.EqualTo(-1));
            Assert.That(s.MessageIn(3), Is.EqualTo(39));
            Assert.That(s.MessageIn(8), Is.EqualTo(-1));
            s.Clear();
            Assert.That((s.PassTarget, s.Marker, s.YawMask, s.TechCount), Is.EqualTo(((byte)0xff, (byte)0xff, (ushort)0, (byte)0)));
            Assert.That(s.MessageIn(0), Is.EqualTo(-1));
        }

        [Test]
        public void TheArrowsFollowTheGamesFacingAndTurnSmoothly()
        {
            var f = new BlitzRadar.FacingSmoother();
            Assert.That(f.Heading(0, out _, out _), Is.False, "no facing before the game gives one");
            f.Track(0, 0f);
            Assert.That(f.Heading(0, out float dx, out float dz) && dx > 0.999f && Math.Abs(dz) < 1e-4f, Is.True,
                "the first facing is shown at once: heading (cos, sin) on (x, z)");
            // a turn in place (the passer turning to his mate): the arrow follows without the swimmer moving
            f.Track(0, (float)Math.PI / 2f);
            Assert.That(f.Step(1f / 120f), Is.True, "still turning");
            float mid = f.Shown(0);
            Assert.That(mid, Is.GreaterThan(0.1f).And.LessThan((float)Math.PI / 2f), "part of the way after one frame");
            for (int i = 0; i < 60; i++) f.Step(1f / 120f);
            Assert.That(f.Shown(0), Is.EqualTo((float)Math.PI / 2f).Within(1e-3f), "on the game's facing within half a second");
            Assert.That(f.Step(1f / 120f), Is.False, "settled: no more frames drawn for it");
            // the short way round: from just under +pi to just over -pi is a small turn, not a full circle
            f.Track(1, 3.1f);
            f.Track(1, -3.1f);
            f.Step(1f / 120f);
            float d = Math.Abs(UnityEngine.Mathf.DeltaAngle(3.1f * UnityEngine.Mathf.Rad2Deg, f.Shown(1) * UnityEngine.Mathf.Rad2Deg));
            Assert.That(d, Is.LessThan(5f), "it turned the short way");
            f.Track(2, float.NaN);
            Assert.That(f.Heading(2, out _, out _), Is.False, "a bad angle is ignored");
            f.Forget(0);
            Assert.That(f.Heading(0, out _, out _), Is.False);
            f.Reset();
            Assert.That(f.Heading(1, out _, out _), Is.False);
        }

        [Test]
        public void TheRadarPrefersTheGamesFacingAndRingsThePassTarget()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var radar = new BlitzRadar(root);
            Assert.That(radar.State.Decode(RecordV2(), BlitzState.WireBytes), Is.True);
            // slot 3 faces -0.25 rad by the game; its moves (here none) would give no heading
            radar.Facings.Track(3, radar.State.Yaw[3]);
            Assert.That(radar.Heading(3, out float dx, out float dz), Is.True);
            Assert.That(dx, Is.EqualTo((float)Math.Cos(-0.25)).Within(1e-4f));
            Assert.That(dz, Is.EqualTo((float)Math.Sin(-0.25)).Within(1e-4f));
            // a slot without the game's facing falls back to its moves
            radar.Headings.Track(2, 0f, 0f);
            radar.Headings.Track(2, 0f, 10f);
            Assert.That(radar.Heading(2, out dx, out dz) && dz > 0.99f, Is.True);
            Assert.That(radar.PassRingSlot, Is.EqualTo(3), "the mate the game's pass cursor is on");
            var b = RecordV2();
            BitConverter.GetBytes((ushort)(BlitzState.FlagActive | BlitzState.FlagMenu)).CopyTo(b, 12);
            Assert.That(radar.State.Decode(b, BlitzState.WireBytes), Is.True);
            Assert.That(radar.PassRingSlot, Is.EqualTo(-1), "no ring once the pass menu is shut");
            b = RecordV2(); b[384] = 1; // the holder himself: never ringed as a target
            Assert.That(radar.State.Decode(b, BlitzState.WireBytes), Is.True);
            Assert.That(radar.PassRingSlot, Is.EqualTo(-1));
        }

        [Test]
        public void TheTechniqueCardShowsOnlyForOurHoldersPlayMenu()
        {
            var s = new BlitzState();
            Assert.That(s.Decode(RecordV2(), BlitzState.WireBytes), Is.True);
            Assert.That(BlitzCards.TechCardWanted(s), Is.True);
            var b = RecordV2(); b[14] = 9; // their holder
            s.Decode(b, BlitzState.WireBytes);
            Assert.That(BlitzCards.TechCardWanted(s), Is.False);
            b = RecordV2();
            BitConverter.GetBytes((ushort)(BlitzState.FlagActive | BlitzState.FlagMenu)).CopyTo(b, 12);
            s.Decode(b, BlitzState.WireBytes);
            Assert.That(BlitzCards.TechCardWanted(s), Is.False, "no Action Commands up");
            Assert.That(BlitzCards.Edge(3), Does.Contain("+3"));
            Assert.That(BlitzCards.Edge(-2), Does.Contain("-2"));
            Assert.That(BlitzCards.Edge(0), Does.Contain("±0"));
        }

        [Test]
        public void HoverMovesTheGamesCursorOnlyInTheTeamMenus()
        {
            Assert.That(FFXU.Runtime.UI.MessageView.HoverPicks("bl/bltz0200"), Is.True, "team menus: no clock");
            Assert.That(FFXU.Runtime.UI.MessageView.HoverPicks("bl/bltz0000"), Is.False, "a match: its menu runs on a timer");
            Assert.That(FFXU.Runtime.UI.MessageView.HoverPicks("bl/bltz0002"), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.HoverPicks("bsil/bsil0300"), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.HoverPicks(null), Is.True);
        }

        /// <summary>A window that lays 3 x 3 rows in columns plus two rows under them, marks in column order.</summary>
        private const string GridText =
            "{09:30}{10:30}A0{07:67}{10:33}B0{07:8e}{10:36}C0\n"
            + "{10:31}A1{07:67}{10:34}B1{07:8e}{10:37}C1\n"
            + "{10:32}A2{07:67}{10:35}B2{07:8e}{10:38}C2\n"
            + "{07:8e}{10:39}Drop\n{07:8e}{10:3a}Next{07:ac}";

        [Test]
        public void ARowListInColumnsKeepsEveryRowAndTheCursor()
        {
            // lane B180 (owner 2026-12-09 19:06): the marks came out of order, so the rows fell back to the last lines
            // (fewer than the rows) and the window lost every row and its cursor
            var view = FFXU.Runtime.UI.MessageView.Layout(GridText, 11, 4);
            Assert.That(view.Cursor, Is.EqualTo(4));
            Assert.That(view.Options.Length, Is.EqualTo(11));
            Assert.That(view.Options[0], Is.EqualTo("A0"));
            Assert.That(view.Options[3], Is.EqualTo("B0"));
            Assert.That(view.Options[4], Is.EqualTo("B1"), "the cursor's row is the game's row 4");
            Assert.That(view.Options[8], Is.EqualTo("C2"));
            Assert.That(view.Options[9], Is.EqualTo("Drop"));
            Assert.That(view.Options[10], Does.StartWith("Next"));
            foreach (var row in view.Options) Assert.That(row, Does.Not.Contain("<pos="), "the next column's pen move is not in a row");
            var cells = FFXU.Runtime.UI.MessageView.RowCells(GridText, 11);
            Assert.That(cells, Is.Not.Null);
            Assert.That(cells![0], Is.EqualTo((0, 0)));
            Assert.That(cells[4], Is.EqualTo((1, (0x67 - 0x40) * 4)));
            Assert.That(cells[8], Is.EqualTo((2, (0x8e - 0x40) * 4)));
            Assert.That(cells[10], Is.EqualTo((4, (0x8e - 0x40) * 4)));
            var rects = FFXU.Runtime.UI.MessageView.CellRects(cells, 2.5f, 30f);
            Assert.That(rects![4].x, Is.EqualTo((0x67 - 0x40) * 4 * 2.5f).Within(0.01f));
            Assert.That(rects[4].y, Is.EqualTo(30f));
            Assert.That(rects[0].width, Is.EqualTo((0x67 - 0x40) * 4 * 2.5f).Within(0.01f));
            for (int i = 0; i < rects.Length; i++)
                for (int j = i + 1; j < rects.Length; j++)
                    Assert.That(rects[i].Overlaps(rects[j]), Is.False, $"cells {i} and {j} overlap");
        }

        [Test]
        public void APlainListKeepsItsLayoutAndOrderedMarks()
        {
            const string text = "{09:30}Title\n{10:30}One\n{10:31}Two\n{10:32}Back";
            var view = FFXU.Runtime.UI.MessageView.Layout(text, 3, 1);
            Assert.That(view.Body, Is.EqualTo("Title"));
            Assert.That(view.Options, Is.EqualTo(new[] { "One", "Two", "Back" }));
            Assert.That(view.Lines, Is.Null, "every line is a row");
            Assert.That(FFXU.Runtime.UI.MessageView.RowCells(text, 3), Is.Null, "one column: no cells");
            // a mark twice: not the game's rows, the last lines are
            var twice = FFXU.Runtime.UI.MessageView.Layout("{10:30}a\n{10:30}b\nc", 2, 0);
            Assert.That(twice.Options, Is.EqualTo(new[] { "{10:30}b", "c" }).Or.Length.EqualTo(2));
        }

        [Test]
        public void UnmarkedLinesAmongTheRowsAreShownInPlaceNeverRunTogether()
        {
            // lane B180 (owner 2026-12-10 00:39): Assign Positions lists the players already placed (grey, no row mark)
            // between the ones to pick; each ran into the row above it, drawn over the next row in its fixed height
            const string text = "{09:30}{0a:42}Head{03}{0a:41}{10:30}P0\n{10:31}P1\n{10:32}P2\n{10:33}P3\n"
                + "{0a:42}Placed1{0a:41}\n{10:34}P4\n{0a:42}Placed2{0a:41}";
            var view = FFXU.Runtime.UI.MessageView.Layout(text, 5, 4);
            Assert.That(view.Options.Length, Is.EqualTo(5));
            Assert.That(FFXU.Runtime.UI.MessageView.Clean(view.Options[3]), Is.EqualTo("P3"), "a row is its own line only");
            Assert.That(FFXU.Runtime.UI.MessageView.Clean(view.Options[4]), Is.EqualTo("P4"));
            Assert.That(view.Cursor, Is.EqualTo(4));
            var lines = view.Lines;
            Assert.That(lines, Is.Not.Null);
            Assert.That(lines!.Row, Is.EqualTo(new[] { 0, 1, 2, 3, -1, 4, -1 }), "the placed players sit where the game lists them");
            Assert.That(lines.Text[4], Does.Contain("Placed1").And.Not.Contain("P4"), "its own line, in the game's grey");
            Assert.That(lines.Text[6], Does.Contain("Placed2").And.Not.Contain("P3"), "its own line, in the game's grey");
            Assert.That(lines.LineOf(4), Is.EqualTo(5), "the game's row 4 is drawn on line 5");
            Assert.That(lines.LineOf(-1), Is.EqualTo(-1));
            // marks past the game's rows (shown, never picked) are lines of their own too
            var more = FFXU.Runtime.UI.MessageView.Layout("{10:30}A\n{10:31}B\n{10:32}C", 2, 0);
            Assert.That(more.Options, Is.EqualTo(new[] { "A", "B" }));
            Assert.That(more.Lines, Is.Not.Null);
            Assert.That(more.Lines!.Row, Is.EqualTo(new[] { 0, 1, -1 }));
        }

        [Test]
        public void ARunOfPlacedPlayersEndsItsColourBeforeTheNextRow()
        {
            // lane B299 (owner 2026-12-13 22:21, "jumal and jassu should not be marked as selected"): Assign Positions
            // draws the placed players in grey ({0a:42}, the game's dimmed name: lane B376 put FFXU's colours to the
            // game's) and puts the colour back ({0a:41}) alone on the line before the next row's mark; that line has
            // nothing to read, and skipping it left the next players to pick grey too
            const string text = "{09:30}{0a:42}Placed0\n{0a:41}{10:30}Free0\n{0a:42}Placed1\n{0a:42}Placed2\n{0a:41}"
                + "{10:31}Free1\n{0a:42}Placed3\n{0a:41}{10:32}Free2";
            var view = FFXU.Runtime.UI.MessageView.Layout(text, 3, 1);
            Assert.That(view.Lines!.Row, Is.EqualTo(new[] { 0, -1, -1, 1, -1, 2 }));
            string grey = "<color=#8c8c8c>";
            Assert.That(view.Body, Does.Contain(grey + "Placed0"));
            foreach (var free in new[] { 0, 1, 2 })
                Assert.That(view.Options[free], Does.Not.Contain("<color="), "a player to pick is drawn white: " + free);
            Assert.That(view.Lines.Text[1], Does.Contain(grey + "Placed1"));
            Assert.That(view.Lines.Text[2], Does.Contain(grey + "Placed2"));
            Assert.That(view.Lines.Text[4], Does.Contain(grey + "Placed3"));
            Assert.That(view.Lines.Text[3], Is.SameAs(view.Options[1]), "a row shown is the row the game walks");
        }

        [Test]
        public void APlacedPlayerBeforeTheFirstRowStartsInTheRowsColumn()
        {
            // lane B180 (owner 2026-12-10 00:39, "names not aligned once selected"): Assign Positions takes the row mark
            // off a player once placed; the first placed is then the window's body, which began at the window's edge
            // while the rows' names began after their cursor cell
            const string text = "{09:30}{0a:42}Placed0\n{0a:41}{10:30}P0\n{10:31}P1\n{0a:42}Placed1{0a:41}\n{10:32}P2";
            var view = FFXU.Runtime.UI.MessageView.Layout(text, 3, 0);
            Assert.That(FFXU.Runtime.UI.MessageView.Clean(view.Body), Does.Contain("Placed0"), "the first placed is the body");
            Assert.That(view.Lines!.Row, Is.EqualTo(new[] { 0, 1, -1, 2 }), "the next placed are lines among the rows");
            // a blitz window at the game's pitch with a one-column list: its body in the rows' text column
            Assert.That(FFXU.Runtime.UI.MessageView.BodyAtRowText(true, 3, false), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.BodyAtRowText(false, 3, false), Is.False, "FFXU's own windows keep theirs");
            Assert.That(FFXU.Runtime.UI.MessageView.BodyAtRowText(true, 0, false), Is.False, "no rows: no cursor column");
            Assert.That(FFXU.Runtime.UI.MessageView.BodyAtRowText(true, 30, true), Is.False, "a grid places its own cells");
            // the indent is the rows' measured text start, or the row style's until they are laid out
            Assert.That(FFXU.Runtime.UI.MessageView.BodyIndent(41f), Is.EqualTo(41f));
            Assert.That(FFXU.Runtime.UI.MessageView.BodyIndent(float.NaN), Is.EqualTo(FFXU.Runtime.UI.MessageView.RowTextIndent));
            Assert.That(FFXU.Runtime.UI.MessageView.BodyIndent(0f), Is.EqualTo(FFXU.Runtime.UI.MessageView.RowTextIndent));
            Assert.That(FFXU.Runtime.UI.MessageView.BodyIndent(1000f), Is.EqualTo(FFXU.Runtime.UI.MessageView.RowTextIndent));
            // the fallback is the stylesheet's own row edge, padding and cursor cell
            string uss = System.IO.File.ReadAllText(System.IO.Path.Combine(UnityEngine.Application.dataPath,
                "FFXU/Runtime/UI/Resources/ffxu.uss"));
            Assert.That(UssPx(uss, ".ui-row {", "border-left-width"), Is.EqualTo(FFXU.Runtime.UI.MessageView.UiRowEdge));
            Assert.That(UssPx(uss, ".ui-row {", "padding-left"), Is.EqualTo(FFXU.Runtime.UI.MessageView.UiRowPadding));
            Assert.That(UssPx(uss, ".ui-cursor {", "min-width"), Is.EqualTo(FFXU.Runtime.UI.MessageView.UiCursorWidth));
        }

        private static float UssPx(string uss, string rule, string property)
        {
            int at = uss.IndexOf(rule, System.StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), rule);
            int end = uss.IndexOf('}', at);
            int p = uss.IndexOf(property + ":", at, end - at, System.StringComparison.Ordinal);
            Assert.That(p, Is.GreaterThanOrEqualTo(0), rule + " " + property);
            int v = p + property.Length + 1, px = uss.IndexOf("px", v, System.StringComparison.Ordinal);
            return float.Parse(uss.Substring(v, px - v).Trim(), System.Globalization.CultureInfo.InvariantCulture);
        }

        [Test]
        public void APickOnAShownLineWalksTheGamesRowNotTheLine()
        {
            var root = new UnityEngine.UIElements.VisualElement();
            var list = new FFXU.Runtime.UI.MenuList(root, "rows", false);
            list.GameRows = new[] { 0, 1, -1, 2 };
            list.AbsoluteCursor = 0;
            list.Present(new[] { "a", "b", "placed", "c" }, 0, 0, new[] { true, true, false, true }, null);
            list.Select(3, false);
            Assert.That(list.Pending, Is.EqualTo(2), "the fourth line is the game's third row");
            list.Select(2, false);
            Assert.That(list.Pending, Is.EqualTo(2), "a shown-only line picks nothing");
            Assert.That(list.RowActive(2), Is.False);
        }

        [Test]
        public void BlankTrailingLinesAfterRowMarksDoNotEmitSpuriousRowLines()
        {
            // review: 19 EN cloister/dialogue windows and 46 JP menus put {09:30} or full-width spaces on a new line
            // before the next {10:3x}; that blank tail must not trigger RowLines or disable SetCells on a grid
            var cloister = FFXU.Runtime.UI.MessageView.Layout("{09:30}{10:30}Touch glyph.\n{09:30}{10:31}Cancel.", 2, 0);
            Assert.That(cloister.Options, Is.EqualTo(new[] { "Touch glyph.", "Cancel." }));
            Assert.That(cloister.Lines, Is.Null, "blank control-code tail is not an extra display line");

            var jpMenu = FFXU.Runtime.UI.MessageView.Layout("{09:30}Head\n\u3000\u3000{10:30}A\n\u3000\u3000{10:31}B", 2, 0);
            Assert.That(jpMenu.Options, Is.EqualTo(new[] { "A", "B" }));
            Assert.That(jpMenu.Lines, Is.Null, "full-width spaces before next mark are not an extra line");

            var jpGrid = FFXU.Runtime.UI.MessageView.Layout(
                "{09:30}Wait\n\u3000\u3000{10:30}End\n\u3000\u3000{10:31}01\u3000{10:33}03\n\u3000\u3000{10:32}02\u3000{10:34}04", 5, 0);
            Assert.That(jpGrid.Lines, Is.Null, "a grid with full-width-space line indents keeps Lines null for SetCells");
            Assert.That(jpGrid.Options.Length, Is.EqualTo(5));

            // Save Sphere: greyed disabled line between Save and Cancel IS a real display-only line
            var save = FFXU.Runtime.UI.MessageView.Layout(
                "{09:30}{10:30}Save\n{0a:52}Play blitzball{0a:41}\n{10:31}Cancel", 2, 0);
            Assert.That(save.Options, Is.EqualTo(new[] { "Save", "Cancel" }));
            Assert.That(save.Lines, Is.Not.Null);
            Assert.That(save.Lines!.Row, Is.EqualTo(new[] { 0, -1, 1 }));
        }

        [Test]
        public void BlitzCardsPlaceMarkClearOfChoiceWindowAndFollowClassicLook()
        {
            // lane B299: the "Mark:" (Tech Copy) comparison card sits in the bottom-right quadrant of the game's frame at
            // 16:9, 4:3 and 21:9, for a small card (50% Interface scale) and the widest one (its max-width at 150%)
            foreach (var panel in new[]
            {
                new UnityEngine.Vector2(1280f, 720f), new UnityEngine.Vector2(960f, 720f),
                new UnityEngine.Vector2(1680f, 720f),
            })
            {
                var frame = FFXU.Runtime.UI.MessageView.DesignFrame(panel);
                var setMark = BlitzCards.SetupOrigin(panel, markMode: false);
                Assert.That(setMark.x, Is.GreaterThanOrEqualTo(frame.x + frame.width * 0.58f),
                    $"{panel}: Set Mark card sits in empty right half");
                // the card as drawn (about 250x230 at 100%, measured live) at 50% and 100%, and its widest (max-width
                // 420) and a tall one: the small ones keep to the quadrant, the large ones by its corner in the frame
                foreach (var card in new[]
                {
                    new UnityEngine.Vector2(125f, 115f), new UnityEngine.Vector2(250f, 230f),
                    new UnityEngine.Vector2(420f, 345f),
                })
                {
                    var box = BlitzCards.SetupRect(panel, markMode: true, card);
                    Assert.That(box.xMin, Is.GreaterThanOrEqualTo(frame.center.x),
                        $"{panel} {card}: Mark card in the right half, clear of the player list and help text");
                    if (card.y <= 230f)
                        Assert.That(box.yMin, Is.GreaterThanOrEqualTo(frame.center.y),
                            $"{panel} {card}: Mark card in the bottom half, clear of the Mark: choice window");
                    Assert.That(box.xMax, Is.LessThanOrEqualTo(frame.xMax), $"{panel} {card}: inside the frame");
                    Assert.That(box.yMax, Is.LessThanOrEqualTo(frame.yMax), $"{panel} {card}: inside the frame");
                    Assert.That(frame.xMax - box.xMax, Is.LessThan(frame.width * 0.05f),
                        $"{panel} {card}: Mark card by the frame's right edge");
                    Assert.That(frame.yMax - box.yMax, Is.LessThan(frame.height * 0.05f),
                        $"{panel} {card}: Mark card by the frame's bottom edge");
                }
            }

            var root = new UnityEngine.UIElements.VisualElement();
            var cards = new BlitzCards(root);
            try
            {
                // the live card is pinned by its bottom-right corner, so its own (scaled) size grows it up and left
                var at = new UnityEngine.Vector2(1280f, 720f);
                cards.Place(at);
                cards.SetMarkModeForTest(true);
                var corner = BlitzCards.SetupOrigin(at, markMode: true);
                Assert.That(cards.SetupBox.style.right.value.value, Is.EqualTo(at.x - corner.x).Within(0.01f));
                Assert.That(cards.SetupBox.style.bottom.value.value, Is.EqualTo(at.y - corner.y).Within(0.01f));
                Assert.That(cards.SetupBox.style.left.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
                Assert.That(cards.SetupBox.style.top.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
                cards.SetMarkModeForTest(false);
                Assert.That(cards.SetupBox.style.right.keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Auto));
                Assert.That(cards.SetupBox.style.left.value.value,
                    Is.EqualTo(BlitzCards.SetupOrigin(at, markMode: false).x).Within(0.01f));
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                cards.Cover(false);
                Assert.That(cards.TechBox.ClassListContains("blitz-card-classic"), Is.True);
                Assert.That(cards.SetupBox.ClassListContains("blitz-card-classic"), Is.True);
                FFXU.Runtime.Looks.LiveLook.Set(false, "test");
                cards.Cover(false);
                Assert.That(cards.TechBox.ClassListContains("blitz-card-classic"), Is.False);
                Assert.That(cards.SetupBox.ClassListContains("blitz-card-classic"), Is.False);
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
            }

            // non-pass/non-shoot techs (tackle/passive, flags == 0) are omitted from the Action Commands tech card
            var state = new BlitzState();
            state.Flags = BlitzState.FlagActive | BlitzState.FlagActionMenu;
            state.Holder = 0; state.HolderHp = 119; state.TechCount = 3;
            state.TechId[0] = 3; state.TechFlags[0] = BlitzState.TechShoot; state.TechCost[0] = 140;
            state.TechId[1] = 23; state.TechFlags[1] = 0; state.TechCost[1] = 30; // Tackle: not pass/shoot
            state.TechId[2] = 14; state.TechFlags[2] = BlitzState.TechPass | BlitzState.TechAffordable; state.TechCost[2] = 50;
            cards.RenderTechs(state, null);
            Assert.That(cards.TechText, Does.Contain("#3").And.Contain("Shoot").And.Contain("| 140 HP (off)"));
            Assert.That(cards.TechText, Does.Contain("#14").And.Contain("Pass").And.Contain("| 50 HP"));
            Assert.That(cards.TechText, Does.Not.Contain("#23"), "tackle/passive techs are not shown on pass/shoot card");

            // only non-pass/non-shoot techs equipped -> None equipped
            state.TechCount = 1;
            state.TechId[0] = 23; state.TechFlags[0] = 0; state.TechCost[0] = 30;
            cards.RenderTechs(state, null);
            Assert.That(cards.TechText, Does.Contain("None equipped"));
        }

        [Test]
        public void TheRadarTextIsTheScoreAndTheClock()
        {
            Assert.That(BlitzRadar.ScoreText(2, 1), Is.EqualTo("<color=#60B0FF>2</color> – <color=#FF9648>1</color>"));
            Assert.That(BlitzRadar.ClockText(125), Is.EqualTo("2:05"));
            Assert.That(BlitzRadar.ClockText(0), Is.EqualTo("0:00"));
        }
    }

    /// <summary>
    /// Lane B154: windows the game draws without a plate (its TO window kinds 1 and 2), for every room.
    /// </summary>
    public sealed class MessageViewBareTests
    {
        private static FFXU.Interop.MessageWindowFrame Frame(short kind, bool known = true) =>
            new FFXU.Interop.MessageWindowFrame { Known = known, Kind = kind, State = 2, Openness = 1 };

        [Test]
        public void TheGamesPlatelessKindsAreDrawnBareOutsideBattle()
        {
            // MsgSetStyle(w, 1): the blitzball names and log, the examine prompt, the movie subtitles
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, Frame(1), 0), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, Frame(2), 0), Is.True);
            // kind 0 (a menu plate) and the sliding kinds 3-9 keep their panel
            foreach (short k in new short[] { 0, 3, 4, 5, 9, 10 })
                Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, Frame(k), 0), Is.False, "kind " + k);
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(true, Frame(1), 0), Is.True, "lane B184: battle subtitles lose the plate too");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(true, Frame(0), 0), Is.False, "battle kind 0 boxes keep theirs");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, Frame(1), 3), Is.False, "rows to pick keep their panel");
            Assert.That(FFXU.Runtime.UI.MessageView.IsBare(false, Frame(1, known: false), 0), Is.False, "no frame read: as before");
        }

        [Test]
        public void BareWindowsShownTogetherDoNotOverlap()
        {
            // two names placed on rows 20 px apart, each 30 px tall (the text is taller than the game's rows)
            var boxes = new[]
            {
                new UnityEngine.Rect(1000, 60, 120, 30),
                new UnityEngine.Rect(1010, 40, 120, 30),
                new UnityEngine.Rect(100, 45, 120, 30), // elsewhere on the screen: not moved
            };
            var tops = FFXU.Runtime.UI.MessageView.Separate(boxes, 720f);
            Assert.That(tops[1], Is.EqualTo(40f), "the upper one stays");
            Assert.That(tops[0], Is.EqualTo(72f).Within(0.01f), "the lower one moves below it");
            Assert.That(tops[2], Is.EqualTo(45f));
            // at the bottom edge, a clash moves above instead of off the view
            var low = new[] { new UnityEngine.Rect(0, 680, 100, 30), new UnityEngine.Rect(0, 690, 100, 30) };
            var lowTops = FFXU.Runtime.UI.MessageView.Separate(low, 720f);
            Assert.That(lowTops[0], Is.EqualTo(680f));
            Assert.That(lowTops[1] + 30f, Is.LessThanOrEqualTo(680f));
        }
    
        [Test]
        public void BareBandFadesToNothingAtEveryEdge()
        {
            float mid = FFXU.Runtime.UI.MessageView.BandAlpha(0.5f, 0.5f);
            Assert.That(mid, Is.EqualTo(1f).Within(1e-4f), "solid across the middle");
            foreach (var (u, v) in new[] { (0f, 0.5f), (1f, 0.5f), (0.5f, 0f), (0.5f, 1f), (0f, 0f), (1f, 1f) })
                Assert.That(FFXU.Runtime.UI.MessageView.BandAlpha(u, v), Is.EqualTo(0f).Within(1e-4f), $"edge {u},{v}");
            float prev = 0;
            for (int i = 0; i <= 25; i++)
            {
                float a = FFXU.Runtime.UI.MessageView.BandAlpha(i / 50f, 0.5f);
                Assert.That(a, Is.GreaterThanOrEqualTo(prev - 1e-5f), "rises monotonically toward the middle");
                prev = a;
            }
        }

        [Test]
        public void BareBandFallOffStaysOutsideTheText()
        {
            // the feather is a fixed size (9-sliced) and shorter than the band's reach past the text: no glyph on it
            Assert.That((float)FFXU.Runtime.UI.MessageView.BandFeather,
                Is.LessThanOrEqualTo(FFXU.Runtime.UI.MessageView.BandOutsetX));
            Assert.That((float)FFXU.Runtime.UI.MessageView.BandFeather,
                Is.LessThanOrEqualTo(FFXU.Runtime.UI.MessageView.BandOutsetY));
            Assert.That(2 * FFXU.Runtime.UI.MessageView.BandFeather, Is.LessThan(FFXU.Runtime.UI.MessageView.BandTextureSize));
            float inner = (FFXU.Runtime.UI.MessageView.BandFeather + 0.5f) / FFXU.Runtime.UI.MessageView.BandTextureSize;
            Assert.That(FFXU.Runtime.UI.MessageView.BandAlpha(inner, 0.5f), Is.EqualTo(1f).Within(1e-4f), "solid past the feather");
            Assert.That(FFXU.Runtime.UI.MessageView.BandAlpha(0.5f, inner), Is.EqualTo(1f).Within(1e-4f));
        }

        [Test]
        public void BareBandBlendsInLinearToTheApprovedSrgbDarkening()
        {
            // linear colour: a texture alpha a keeps 1 - a of the light; the approved look keeps (1 - 0.72)^2.2 at the middle
            float mid = FFXU.Runtime.UI.MessageView.BandBlendAlpha(0.5f, 0.5f);
            Assert.That(1f - mid, Is.EqualTo(UnityEngine.Mathf.Pow(1f - FFXU.Runtime.UI.MessageView.BandPeak, 2.2f)).Within(1e-4f));
            Assert.That(mid, Is.GreaterThan(0.93f).And.LessThan(0.95f));
            Assert.That(FFXU.Runtime.UI.MessageView.BandBlendAlpha(0f, 0.5f), Is.EqualTo(0f).Within(1e-4f), "no edge");
        }

        [Test]
        public void SubtitleBackgroundIsOffByDefaultAndTheSameInBothLooks()
        {
            // lane B184 (owner, 2026-12-09): subtitles are clear text with nothing behind them, unless the player turns
            // Settings › Interface › "Subtitle background" on. Lane B216 (owner, 2026-12-10: "the subtitles for classic
            // view should be the same as those for remastered view"): the setting is the whole rule, in both looks
            Assert.That(new FFXU.Runtime.UserSettings().SubtitleBackground, Is.False, "off by default");
            Assert.That(FFXU.Runtime.UI.MessageView.BandRule(setting: false), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.BandRule(setting: true), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.ParseSwitch("ON"), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.ParseSwitch("off"), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.ParseSwitch("maybe"), Is.Null);
            Assert.That(FFXU.Runtime.UI.MessageView.ParseSwitch(null), Is.Null);
        }

        [Test]
        public void ABareLineHasNoBandByDefaultInBothLooks()
        {
            bool savedBackground = FFXU.Runtime.UserSettings.Current.SubtitleBackground; // review of B184: restored
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = false;
                host = new UnityEngine.GameObject("Subtitle band default test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("line", 256, 448, bare: true);
                Assert.That(view.BandShownForTest(15), Is.False, "Remastered, setting off: no band");
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = true;
                view.SyncBands();
                Assert.That(view.BandShownForTest(15), Is.True, "the setting brings it back at once");
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = false;
                view.SyncBands();
                Assert.That(view.BandShownForTest(15), Is.False, "and takes it away at once");
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                Assert.That(view.BandShownForTest(15), Is.False, "Classic, setting off: no band either");
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = true;
                view.SyncBands();
                Assert.That(view.BandShownForTest(15), Is.True, "lane B216: the setting brings the band to Classic too");
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = false;
                view.SyncBands();
                Assert.That(view.BandShownForTest(15), Is.False);
            }
            finally
            {
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = savedBackground;
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void TheHeavyStyleIsEveryBareLineInBothLooks()
        {
            // lane B200: bare lines are bold with the stroke outside; lane B216: in both looks (it was Remastered's
            // only). Windows with a plate are not.
            Assert.That(FFXU.Runtime.UI.MessageView.HeavyStyle(bare: true), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.HeavyStyle(bare: false), Is.False);
        }

        [Test]
        public void ABareLineDrawsItsFillOverTheStrokeInBothLooks()
        {
            bool savedBackground = FFXU.Runtime.UserSettings.Current.SubtitleBackground;
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = false;
                host = new UnityEngine.GameObject("Subtitle heavy style test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("Kimahri never fail again.", 256, 448, bare: true);
                Assert.That(view.HeavyForTest(15, out string fill), Is.True, "Remastered bare line: heavy style");
                Assert.That(fill, Does.Contain("Kimahri never fail again."), "the fill carries the body's text");
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                Assert.That(view.HeavyForTest(15, out fill), Is.True, "lane B216: Classic draws the same, at once");
                Assert.That(fill, Does.Contain("Kimahri never fail again."), "with the same fill");
                FFXU.Runtime.Looks.LiveLook.Set(false, "test");
                Assert.That(view.HeavyForTest(15, out _), Is.True, "back to Remastered: the same");
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = true;
                view.SyncBands();
                Assert.That(view.HeavyForTest(15, out _), Is.True, "the band setting keeps the heavy text");
                view.ShowForTest("A window with a plate.", 256, 448, bare: false);
                Assert.That(view.HeavyForTest(15, out _), Is.False, "a window with a plate: plain text, no fill");
            }
            finally
            {
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = savedBackground;
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void HeavyStrokeLayerStripsMarkTagsOnlyInBothLooks()
        {
            // review of lane B200: button <mark> tags outlined on the dark stroke layer turned into an opaque grey slab
            string plain = "Kimahri <color=#ff8be0>Peyd</color> never fail.";
            Assert.That(FFXU.Runtime.UI.MessageView.StripMarks(plain), Is.SameAs(plain), "no allocation when no mark tag");
            string marked = "Press <mark=#2bb6c966 padding=\"4,4,1,1\"><color=#ffe085><b><u>5</u></b></color></mark>"
                + " to confirm.";
            Assert.That(FFXU.Runtime.UI.MessageView.StripMarks(marked),
                Is.EqualTo("Press <color=#ffe085><b><u>5</u></b></color> to confirm."));

            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                host = new UnityEngine.GameObject("Subtitle mark strip test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("Press {0b:20} to confirm.", 256, 448, bare: true);
                Assert.That(view.HeavyForTest(15, out string fill), Is.True);
                // lane B403: a button is a glyph run (no mark tag: its badge is an element behind the text), and the
                // heavy fill carries the run's colour
                Assert.That(fill, Does.Contain("<color=" + FFXU.Runtime.UI.Text.KeyRunText.Remastered + "><b>S"
                    + FFXU.Runtime.UI.Text.KeyRunText.Unbold),
                    "fill keeps the button's glyph run");
                Assert.That(view.BodyTextForTest(15), Does.Contain("<b>S</b>"), "the stroke keeps the bold glyph");
                Assert.That(view.BodyTextForTest(15), Does.Not.Contain("<mark="), "nothing marked to outline");
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                Assert.That(view.HeavyForTest(15, out fill), Is.True, "lane B216: Classic draws the same two layers");
                Assert.That(view.BodyTextForTest(15), Does.Not.Contain("<mark="), "the stroke without a mark");
                view.ShowForTest("Press {0b:20} to confirm.", 256, 448, bare: true);
                Assert.That(view.HeavyForTest(15, out fill), Is.True);
                Assert.That(fill, Does.Contain("<color=" + FFXU.Runtime.UI.Text.KeyRunText.Classic + "><b>S"
                    + FFXU.Runtime.UI.Text.KeyRunText.Unbold),
                    "the fill with the Classic run");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void AReusedMessageWindowUpdatesTheSubtitleFontInBothLooks()
        {
            // review of lane B200: SyncStyle must re-apply the font when Bare toggles between plated (Regular) and bare
            // (the subtitle face) on a reused window. Lane B216: a bare line takes Lato Bold in both looks.
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            UnityEngine.TextCore.Text.FontAsset semi = null, bold = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: true, pinned: false);
                host = new UnityEngine.GameObject("Bare font test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                semi = UnityEngine.ScriptableObject.CreateInstance<UnityEngine.TextCore.Text.FontAsset>();
                bold = UnityEngine.ScriptableObject.CreateInstance<UnityEngine.TextCore.Text.FontAsset>();
                var semiDef = new UnityEngine.UIElements.StyleFontDefinition(UnityEngine.UIElements.FontDefinition.FromSDFFont(semi));
                var boldDef = new UnityEngine.UIElements.StyleFontDefinition(UnityEngine.UIElements.FontDefinition.FromSDFFont(bold));
                ui.SetSubtitleFontsForTest(semiDef, boldDef);
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);

                view.ShowForTest("Plated first.", 256, 448, bare: false);
                Assert.That(view.BodyFontForTest(15).keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Null), "plated: inherit Regular");

                view.ShowForTest("Bare in Classic.", 256, 448, bare: true);
                Assert.That(view.BodyFontForTest(15).value.fontAsset, Is.SameAs(bold), "Classic bare: Lato Bold");

                view.ShowForTest("Plated again.", 256, 448, bare: false);
                Assert.That(view.BodyFontForTest(15).keyword, Is.EqualTo(UnityEngine.UIElements.StyleKeyword.Null), "back to plated: Regular");

                view.ShowForTest("Bare again.", 256, 448, bare: true);
                FFXU.Runtime.Looks.LiveLook.Set(false, "test");
                Assert.That(view.BodyFontForTest(15).value.fontAsset, Is.SameAs(bold), "F7 to Remastered, bare: Lato Bold");
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                Assert.That(view.BodyFontForTest(15).value.fontAsset, Is.SameAs(bold), "F7 to Classic, bare: the same Lato Bold");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
                TextCoreTestFonts.Destroy(semi);
                TextCoreTestFonts.Destroy(bold);
            }
        }

        [Test]
        public void FillSharesBodyWrapperAndHidesWithEmptyBody()
        {
            // review of lane B200: Body and Fill live in one wrapper (BodyWrap) so Yoga stretches Fill in the same pass
            // with no GeometryChangedEvent lag, and empty body hides both layers together
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                host = new UnityEngine.GameObject("Fill wrapper test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("Kimahri never fail again.", 256, 448, bare: true);
                Assert.That(view.FillWrappedForTest(15, out bool shown), Is.True, "Body and Fill share BodyWrap");
                Assert.That(shown, Is.True, "non-empty body shows wrapper");
                view.ShowForTest("", 256, 448, bare: true);
                Assert.That(view.FillWrappedForTest(15, out shown), Is.True);
                Assert.That(shown, Is.False, "empty body hides wrapper (both stroke and fill)");
            }
            finally
            {
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CjkSubtitleFallbacksBuildWhenEitherSubtitleFaceExists()
        {
            // review of lane B200: Lato Bold must still receive CJK bold fallbacks if Lato Semibold is absent
            Assert.That(FFXU.Runtime.UI.Ui.NeedsSubtitleFallbacks(hasSemibold: false, hasBold: false), Is.False);
            Assert.That(FFXU.Runtime.UI.Ui.NeedsSubtitleFallbacks(hasSemibold: true, hasBold: false), Is.True);
            Assert.That(FFXU.Runtime.UI.Ui.NeedsSubtitleFallbacks(hasSemibold: false, hasBold: true), Is.True);
            Assert.That(FFXU.Runtime.UI.Ui.NeedsSubtitleFallbacks(hasSemibold: true, hasBold: true), Is.True);
        }

        [Test]
        public void TheBareMessageStyleBandAndGapAreTheSameInBothLooks()
        {
            // lane B216 (the owner, 2026-12-10: "the subtitles for classic view should be the same as those for
            // remastered view"): a bare line's style, band and name gap follow the window kind and the "Subtitle
            // background" setting, never the look. Before it Classic drew B184's semibold, outlined and shadowed text
            // without the band and without B167's name gap.
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(true, 3), Is.EqualTo(FFXU.Runtime.UI.MessageView.BareNameGapPoints));
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(true, 2), Is.EqualTo(FFXU.Runtime.UI.MessageView.BareNameGapPoints));
            bool savedBackground = FFXU.Runtime.UserSettings.Current.SubtitleBackground; // review of B184: restored
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                host = new UnityEngine.GameObject("Bare line in both looks test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("Kimahri never fail again.", 256, 448, bare: true);
                foreach (bool setting in new[] { false, true })
                {
                    string first = null;
                    foreach (bool classic in new[] { false, true })
                    {
                        FFXU.Runtime.UserSettings.Current.SubtitleBackground = setting;
                        FFXU.Runtime.Looks.LiveLook.Set(classic, "test");
                        view.SyncBands();
                        string line = view.BareStyleForTest();
                        string look = classic ? "look classic" : "look remastered";
                        Assert.That(line, Does.StartWith(look + " name-gap 6 | 15 heavy yes"), $"{look}, band {setting}");
                        Assert.That(line, Does.Contain(setting ? " band yes " : " band no "), $"{look}, band {setting}");
                        string withoutLook = line.Replace(look, "look");
                        if (first == null) first = withoutLook;
                        Assert.That(withoutLook, Is.EqualTo(first), $"{look}, band {setting}: the same line as in the other look");
                    }
                }
                // a window with a plate keeps its plain text in both looks
                view.ShowForTest("A window with a plate.", 256, 448, bare: false);
                foreach (bool classic in new[] { false, true })
                {
                    FFXU.Runtime.Looks.LiveLook.Set(classic, "test");
                    Assert.That(view.BareStyleForTest(), Is.EqualTo((classic ? "look classic" : "look remastered")
                        + " name-gap 6"), "no bare window is drawn");
                    Assert.That(view.HeavyForTest(15, out _), Is.False, "a window with a plate: plain text, no fill");
                }
            }
            finally
            {
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = savedBackground;
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void AMessageLineIsTheSameInBothLooksThroughF7() => SameLineInBothLooksThroughF7();

        /// <summary>
        /// The same frames counted while another thread of the editor allocates all the while: only this thread's
        /// allocations count. Read through the process-wide counter alone, these 240 frames came to 223,744 B beside
        /// such a thread (lane B367), which is how the test above failed twice with 1440 B of the finalizer thread.
        /// </summary>
        [Test]
        public void AMessageLineIsTheSameWhileAnotherThreadAllocates()
        {
            bool stop = false;
            long made = 0;
            object sink = null;
            var other = new System.Threading.Thread(() =>
            {
                while (!System.Threading.Volatile.Read(ref stop)) { sink = new byte[16]; made++; }
                GC.KeepAlive(sink);
            }) { IsBackground = true, Name = "allocating beside the message line" };
            other.Start();
            try { SameLineInBothLooksThroughF7(); }
            finally { System.Threading.Volatile.Write(ref stop, true); other.Join(); }
            Assert.That(made, Is.GreaterThan(1000), "the other thread allocated while the frames were counted");
        }

        private static void SameLineInBothLooksThroughF7()
        {
            // F7 while the game is paused (or a self-test holds it): no window update runs. Lane B216: the line has
            // nothing to restyle, so it is the same at once in both looks (the view no longer listens to the look),
            // and frames with the line up allocate nothing in either look
            long before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
            if (before < 0) Assert.Ignore(FFXU.Runtime.Allocation.AllocCounter.NotMeasurable);
            bool savedBackground = FFXU.Runtime.UserSettings.Current.SubtitleBackground; // review of B184: restored
            UnityEngine.GameObject host = null;
            FFXU.Runtime.UI.MessageView view = null;
            try
            {
                FFXU.Runtime.Looks.LiveLook.ResetForTest(classic: false, pinned: false);
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = true;
                host = new UnityEngine.GameObject("Message line look test");
                var ui = host.AddComponent<FFXU.Runtime.UI.Ui>();
                view = new FFXU.Runtime.UI.MessageView(new UnityEngine.UIElements.VisualElement(), ui);
                view.ShowForTest("line", 256, 448, bare: true);
                Assert.That(view.BandShownForTest(15), Is.True, "Remastered: band under the bare line");
                string remastered = view.BareStyleForTest();
                Assert.That(remastered, Does.StartWith("look remastered name-gap 6 | 15 heavy yes").And.Contain(" band yes "));
                FFXU.Runtime.Looks.LiveLook.Set(true, "test");
                Assert.That(view.BandShownForTest(15), Is.True, "Classic at once: the same band");
                Assert.That(view.BareStyleForTest(), Is.EqualTo(remastered.Replace("look remastered", "look classic")),
                    "the same line at once, but for the look's name");
                FFXU.Runtime.Looks.LiveLook.Set(false, "test");
                Assert.That(view.BareStyleForTest(), Is.EqualTo(remastered), "back to Remastered at once: the same");
                // frames with the line up: nothing allocated per frame, in either look
                foreach (bool classic in new[] { false, true, false })
                {
                    FFXU.Runtime.Looks.LiveLook.Set(classic, "test");
                    for (int i = 0; i < 4; i++) view.Tick(1f / 60f); // warm
                    // lane B367: the counter is the whole editor's in batch tests, so the window is read through
                    // Allocations.LeastBytes: what other threads allocate meanwhile is not this thread's
                    long frames = Allocations.LeastBytes(() =>
                    {
                        long at = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                        for (int i = 0; i < 240; i++) view.Tick(1f / 60f);
                        return FFXU.Runtime.Allocation.AllocCounter.Since(at);
                    });
                    Assert.That(frames, Is.EqualTo(0L), $"{(classic ? "Classic" : "Remastered")}: 240 frames with the line up");
                }
                // the counter is live in this test: a planted allocation is seen
                before = FFXU.Runtime.Allocation.AllocCounter.TotalBytes();
                byte[] planted = new byte[65536];
                Assert.That(planted.Length, Is.EqualTo(65536));
                Assert.That(FFXU.Runtime.Allocation.AllocCounter.Since(before), Is.GreaterThanOrEqualTo(65536L));
            }
            finally
            {
                FFXU.Runtime.UserSettings.Current.SubtitleBackground = savedBackground;
                FFXU.Runtime.Looks.LiveLook.ForgetForTest();
                if (host != null) UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void SeparatedNameTagFollowsItsAnchorThroughAResize()
        {
            // two name tags 4 px apart at 4:3 are pushed apart; the window is then resized to 16:9 while the game is
            // held (no window update): each tag must move with its anchor, not stay at the 4:3 height
            var view43 = new UnityEngine.Vector2(1280, 960);
            var view169 = new UnityEngine.Vector2(1280, 720);
            var size = new UnityEngine.Vector2(90, 40);
            var a43 = FFXU.Runtime.UI.MessageView.AnchorPoint(view43, size, 362, 19, 0);
            var b43 = FFXU.Runtime.UI.MessageView.AnchorPoint(view43, size, 362, 23, 0);
            var tops = FFXU.Runtime.UI.MessageView.Separate(new[]
            {
                new UnityEngine.Rect(a43, size), new UnityEngine.Rect(b43, size),
            }, view43.y);
            float shiftA = FFXU.Runtime.UI.MessageView.SeparationShift(a43.y, tops[0]);
            float shiftB = FFXU.Runtime.UI.MessageView.SeparationShift(b43.y, tops[1]);
            Assert.That(float.IsNaN(shiftA) && float.IsNaN(shiftB), Is.False, "the tags overlapped and were moved");
            var a169 = FFXU.Runtime.UI.MessageView.AnchorPoint(view169, size, 362, 19, 0);
            var b169 = FFXU.Runtime.UI.MessageView.AnchorPoint(view169, size, 362, 23, 0);
            float topA = a169.y + (float.IsNaN(shiftA) ? 0 : shiftA);
            float topB = b169.y + (float.IsNaN(shiftB) ? 0 : shiftB);
            Assert.That(a169.y, Is.LessThan(a43.y - 100), "16:9 anchors the tag higher than 4:3 (its stat row moved up)");
            Assert.That(UnityEngine.Mathf.Abs(topA - a169.y), Is.LessThan(size.y + 4), "tag A stays by its 16:9 anchor");
            Assert.That(UnityEngine.Mathf.Abs(topB - b169.y), Is.LessThan(size.y + 4), "tag B stays by its 16:9 anchor");
            Assert.That(UnityEngine.Mathf.Abs(topA - topB), Is.GreaterThanOrEqualTo(size.y), "and still apart");
            Assert.That(float.IsNaN(FFXU.Runtime.UI.MessageView.SeparationShift(100, float.NaN)), "NaN: back to the anchor");
            Assert.That(float.IsNaN(FFXU.Runtime.UI.MessageView.SeparationShift(100, 100.01f)), "no move: no shift");
        }

        private static readonly UnityEngine.Vector2[] Views =
        {
            new UnityEngine.Vector2(1280, 720),  // 16:9
            new UnityEngine.Vector2(1280, 960),  // 4:3 (the panel at 1440x1080)
            new UnityEngine.Vector2(1707, 720),  // 21:9 (2560x1080)
            new UnityEngine.Vector2(1280, 720),  // 1440p is 16:9: the same panel
        };

        [Test]
        public void ResultsScoresSitInTheGamesColumnPastTheTeamNames()
        {
            // lane B167, bltz0201 msg 9 (EN): "{07:45}{12:31}{07:68}{12:37} - {12:38}  {07:82}{12:32}": the pen goes to
            // x = arg * 4 - 0x100 PS2 units. In UI points those columns were 2.5x too close (20, 160, 264 px), so the
            // scores (at 160) drew inside "ルカ・ゴワーズ" (7 glyphs of ~22 px from 20). In the game's units through the
            // 16:9 frame: 50, 400 and 660 points at 1280 wide.
            string text = "{07:45}ルカ・ゴワーズ{07:68}2 - 0  {07:82}ルカ・ゴワーズ";
            foreach (var view in Views)
            {
                float scale = FFXU.Runtime.UI.MessageView.PenScale(view);
                var frame = FFXU.Runtime.UI.MessageView.DesignFrame(view);
                Assert.That(scale, Is.EqualTo(frame.width / 512f).Within(1e-4f), $"{view}: the 2D frame's width");
                var body = FFXU.Runtime.UI.MessageView.Layout(text, 0, -1, scale).Body;
                float first = Pos(body, 0), score = Pos(body, 1), second = Pos(body, 2);
                Assert.That(first, Is.EqualTo(20 * scale).Within(0.06f));
                Assert.That(score, Is.EqualTo(160 * scale).Within(0.06f));
                Assert.That(second, Is.EqualTo(264 * scale).Within(0.06f));
                // the name (7 full-width glyphs, at most 22 points each in FFXU's text) ends before the score's column
                Assert.That(first + 7 * 22f, Is.LessThan(score), $"{view}: score clear of the first team name");
            }
            Assert.That(FFXU.Runtime.UI.MessageView.PenScale(new UnityEngine.Vector2(1280, 720)), Is.EqualTo(2.5f).Within(1e-4f));
            // the space code ({07:e1..ef}) is in the same units
            Assert.That(FFXU.Runtime.UI.MessageView.Layout("a{07:e4}b", 0, -1, 2.5f).Body, Does.Contain("<space=10px>"));
            // the old one-argument call keeps the 16:9 reference scale
            Assert.That(FFXU.Runtime.UI.MessageView.Layout(text, 0, -1).Body, Does.Contain("<pos=400px>"));
        }

        [Test]
        public void AColumnWindowMayBeAsWideAsTheGamesFrame()
        {
            // review of lane B167: the scout list (36 ordinary rooms and bltz0200 #13) puts its last name at {07:88},
            // 288 units, and its window ends at {07:a4}, 400 units: 1000 points at 1280x720 in the game's units. The
            // 68% every window kept (870 points) wrapped a long last name ("Ronso Fangs") onto a line of its own.
            string scout = "{09:30}{12:31}{07:64}{12:3b}{07:88}{12:45}\n{12:3a}{07:64}{12:44}{07:88}{12:4e}{07:a4}";
            Assert.That(FFXU.Runtime.UI.MessageView.PenReach(scout), Is.EqualTo(400));
            Assert.That(FFXU.Runtime.UI.MessageView.PenReach("Save current game?{07:49}{10:30}Yes"), Is.EqualTo(36));
            Assert.That(FFXU.Runtime.UI.MessageView.PenReach("a{07:e4}b {07:31}{07:32}"), Is.EqualTo(-1), "steps, not columns");
            Assert.That(FFXU.Runtime.UI.MessageView.PenReach(""), Is.EqualTo(-1));
            foreach (var view in Views)
            {
                float max = FFXU.Runtime.UI.MessageView.ColumnMaxWidth(400, view);
                float need = 400 * FFXU.Runtime.UI.MessageView.PenScale(view);
                Assert.That(max, Is.GreaterThanOrEqualTo(need), $"{view}: the window's 400 units fit");
                Assert.That(max, Is.GreaterThanOrEqualTo(view.x * FFXU.Runtime.UI.MessageView.DefaultMaxShare - 0.01f));
                Assert.That(max, Is.LessThanOrEqualTo(view.x - 2 * FFXU.Runtime.UI.MessageView.EdgeMargin + 0.01f),
                    $"{view}: inside the view");
            }
            Assert.That(float.IsNaN(FFXU.Runtime.UI.MessageView.ColumnMaxWidth(-1, new UnityEngine.Vector2(1280, 720))),
                "a window without columns keeps the 68%");
        }

        private static float Pos(string body, int n)
        {
            int at = -1;
            for (int i = 0; i <= n; i++) at = body.IndexOf("<pos=", at + 1, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), $"pos tag {n} in {body}");
            int end = body.IndexOf("px>", at, StringComparison.Ordinal);
            return float.Parse(body.Substring(at + 5, end - at - 5), System.Globalization.CultureInfo.InvariantCulture);
        }

        [Test]
        public void HalftimeRowsAndBodyLinesFollowTheGamesLinePitch()
        {
            // lane B167: the game draws its window text 16 PS2 rows a line; its 2D columns beside the half-time menu
            // (LF..KP, the Lv / stat rows) use the same pitch. FFXU's rows were ~49 points and its lines ~32.
            foreach (var view in Views)
            {
                var frame = FFXU.Runtime.UI.MessageView.DesignFrame(view);
                float pitch = FFXU.Runtime.UI.MessageView.GameLinePitch(view);
                Assert.That(pitch, Is.EqualTo(16f * frame.height / 416f).Within(1e-3f), $"{view}");
                // the n-th row of a window sits n pitches below its first, as the game's n-th 2D row
                for (int n = 0; n < 7; n++)
                    Assert.That(n * pitch, Is.EqualTo(n * 16f * frame.height / 416f).Within(1e-3f));
            }
            Assert.That(FFXU.Runtime.UI.MessageView.GameLinePitch(new UnityEngine.Vector2(1280, 720)), Is.EqualTo(27.69f).Within(0.01f));
            // which windows: blitzball windows of more than one line (the menus, the position list, the log); a name tag
            // (one line) keeps FFXU's line box; nothing outside blitzball changes
            Assert.That(FFXU.Runtime.UI.MessageView.UsesGamePitch(true, "Positions\nLF\nRF", 0), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.UsesGamePitch(true, "Set Techs", 7), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.UsesGamePitch(true, "", 2), Is.True);
            Assert.That(FFXU.Runtime.UI.MessageView.UsesGamePitch(true, "グラーブ", 0), Is.False);
            Assert.That(FFXU.Runtime.UI.MessageView.UsesGamePitch(false, "a\nb\nc", 3), Is.False);
            // the line tag is invariant-culture digits
            Assert.That(FFXU.Runtime.UI.MessageView.PitchLineTag(27.6923f), Is.EqualTo("<line-height=27.7px>"));
            // the frame padding by window kind (0x00c59ed8): style 1 (the half-time windows) 12 rows above and below
            Assert.That(FFXU.Runtime.UI.MessageView.GamePaddingRows(1), Is.EqualTo(new UnityEngine.Vector2Int(12, 12)));
            Assert.That(FFXU.Runtime.UI.MessageView.GamePaddingRows(3), Is.EqualTo(UnityEngine.Vector2Int.zero));
            var pad = FFXU.Runtime.UI.MessageView.GameVerticalPadding(1, new UnityEngine.Vector2(1280, 720), bare: true);
            Assert.That(pad.x, Is.EqualTo(12f * 720f / 416f).Within(1e-3f));
        }

        [Test]
        public void PitchedBodyLinesSitInTheMiddleOfTheirBandsAtEveryInterfaceScale()
        {
            // lane B299 (the owner 22:19/22:21 at 70%): a pitched body line's text is centred in its pitch band like a
            // row's and the game's own labels beside it, whatever the font's size (Interface scale 50..150%) and the view
            foreach (var view in new[] { new UnityEngine.Vector2(1280f, 720f), new UnityEngine.Vector2(2820f, 1364f) })
            {
                float pitch = FFXU.Runtime.UI.MessageView.GameLinePitch(view);
                foreach (float scale in new[] { 0.5f, 0.7f, 1f, 1.5f })
                {
                    // the body font's line box: 22 UI units x the panel's 0.8 x setting, about 1.2 em
                    float lineHeight = 22f * 0.8f * scale * 1.2f * view.y / 720f * 0.8f;
                    float shift = FFXU.Runtime.UI.MessageView.PitchedLineOffset(pitch, lineHeight);
                    for (int k = 0; k < 6; k++)
                    {
                        float centre = k * pitch + shift + System.Math.Min(lineHeight, pitch) * 0.5f;
                        if (lineHeight <= pitch)
                            Assert.That(centre, Is.EqualTo((k + 0.5f) * pitch).Within(0.01f),
                                $"{view} at {scale:P0}: line {k} in the middle of its band");
                    }
                    Assert.That(shift, Is.GreaterThanOrEqualTo(0f));
                }
            }
            Assert.That(FFXU.Runtime.UI.MessageView.PitchedLineOffset(27.7f, 21.7f), Is.EqualTo(3f).Within(1e-4f));
            Assert.That(FFXU.Runtime.UI.MessageView.PitchedLineOffset(27.7f, 40f), Is.EqualTo(0f), "a line over the pitch");
            Assert.That(FFXU.Runtime.UI.MessageView.PitchedLineOffset(float.NaN, 20f), Is.EqualTo(0f), "not pitched");
            Assert.That(FFXU.Runtime.UI.MessageView.PitchedLineOffset(27.7f, float.NaN), Is.EqualTo(0f), "not measured");
        }

        [Test]
        public void HalftimeWindowRowsTakeTheGamesPitchInTheView()
        {
            // the rows of a pitched window (MessageView sets RowHeight to GameLinePitch): every row, also ones added later
            var list = new FFXU.Runtime.UI.MenuList(new UnityEngine.UIElements.VisualElement(), "t", false);
            list.Present(new[] { "a", "b", "c" }, 0);
            list.RowHeight = 27.69f;
            Assert.That(list.RowHeight, Is.EqualTo(27.69f).Within(1e-4f));
            list.Present(new[] { "a", "b", "c", "d" }, 0);
            Assert.That(list.RowHeightForTest(3), Is.EqualTo(27.69f).Within(1e-3f), "a row added later takes it too");
            list.RowHeight = float.NaN;
            Assert.That(float.IsNaN(list.RowHeightForTest(0)), Is.True, "back to the style's own height");
        }

        [Test]
        public void BareRightAnchoredNameKeepsAGapInBothLooks()
        {
            // lane B167: "グラーブ" (anchor 3, bottom-right on the point just left of its stat row) touched the first HP digit
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(true, 3), Is.GreaterThan(0f), "a gap");
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(true, 2), Is.GreaterThan(0f));
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(false, 3), Is.EqualTo(0f), "a plated window: no change");
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(true, 0), Is.EqualTo(0f), "left-anchored: no change");
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGap(true, 4), Is.EqualTo(0f));
            // sideways only: small against the tag's height, so it stays on its row
            Assert.That(FFXU.Runtime.UI.MessageView.BareNameGapPoints, Is.LessThan(FFXU.Runtime.UI.MessageView.GameLinePitch(
                new UnityEngine.Vector2(1280, 720)) / 2f));
        }

        [Test]
        public void TalkListParsesWorkersAndPointsAndSkipsBadOnes()
        {
            var t = FFXU.Runtime.SelfTests.BlitzSelfTest.ParseTalks("72:33, 124:5,bad,-1:3,9:,72@-102.4;-3.96;-6.46,7@1;2,8@a;b;c");
            Assert.That(t.Count, Is.EqualTo(3));
            Assert.That((t[0].Map, t[0].Worker, t[0].IsPoint), Is.EqualTo((72, 33, false)));
            Assert.That((t[1].Map, t[1].Worker), Is.EqualTo((124, 5)));
            Assert.That(t[2].IsPoint, Is.True);
            Assert.That(t[2].Map, Is.EqualTo(72));
            Assert.That(t[2].Game.x, Is.EqualTo(-102.4f).Within(1e-4f));
            Assert.That(t[2].Game.z, Is.EqualTo(-6.46f).Within(1e-4f));
            Assert.That(t[2].ToString(), Is.EqualTo("72@-102.4;-4.0;-6.5"));
            Assert.That(FFXU.Runtime.SelfTests.BlitzSelfTest.ParseTalks(null), Is.Empty);
        }

        // lane B283: --blitz-mark-all walks the half-time Set Mark list so player row p marks opponent row p
        [Test]
        public void MarkAllWalkMarksOpponentRowPForEachPlayerRowP()
        {
            const int down = 0xd0, up = 0xc8, confirm = 0x1c, players = 6;
            var walk = FFXU.Runtime.SelfTests.BlitzSelfTest.MarkAllWalk.Start;
            var marks = new int[players];
            for (int i = 0; i < players; i++) marks[i] = -1;
            int cursor = 3, open = -1, finishes = 0; // the Set Mark list opens on a middle row; open: the player's Mark list
            for (int tap = 0; tap < 200 && !walk.Done; tap++)
            {
                bool inMarks = open >= 0;
                int key = walk.Step(inMarks ? players + 1 : -1, inMarks ? cursor : 0, inMarks ? -1 : players + 1,
                    inMarks ? 0 : cursor, out int marked, out bool finished);
                if (finished) finishes++;
                if (key == down) cursor++;
                else if (key == up) cursor--;
                else if (key == confirm && inMarks)
                {
                    Assert.That(marked, Is.EqualTo(open), "the log names the player row just marked");
                    marks[open] = cursor;
                    cursor = open;
                    open = -1;
                }
                else if (key == confirm) { open = cursor; cursor = 5; } // the Mark list opens on its own row
                else Assert.That(walk.Done, Is.True, "0 only once every player is marked");
                Assert.That(cursor, Is.InRange(0, players));
            }
            Assert.That(walk.Done, Is.True);
            Assert.That(finishes, Is.EqualTo(1));
            for (int p = 0; p < players; p++) Assert.That(marks[p], Is.EqualTo(p), $"player row {p}");
            Assert.That(walk.Step(players + 1, 0, -1, 0, out _, out _), Is.EqualTo(0), "a finished walk leaves the lists alone");
        }
    }
}
