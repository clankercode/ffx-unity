// FFXU (lane B576, battle-leftovers): the pose check's summon-place rule.
using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class SummonPlacesTests
    {
        // Sanctuary Keeper (stage 68): the party's spots near (1176, -1120), the aeon spots near (1206, -1142)
        private static readonly Vector3 Party = new(1176f, -30f, -1120f);

        [Test]
        public void AeonsOnTheStagesSpotsAreNearTheParty()
        {
            var sisters = new List<Vector3> { new(1206f, -30f, -1142f), new(1230f, -30f, -1100f), new(1150f, -30f, -1180f) };
            Assert.That(SummonPlaces.AllNear(sisters, Party), Is.True);
        }

        [Test]
        public void AnAeonAtTheStagesOriginIsAway()
        {
            // the bug (report mtgz08): the Sisters' places past the stage's seven aeon spots read as the origin
            var sisters = new List<Vector3> { new(0f, 0f, 0f), new(0f, 0f, 0f), new(0f, 0f, 0f) };
            Assert.That(SummonPlaces.Flat(sisters[0], Party), Is.GreaterThan(1500f));
            Assert.That(SummonPlaces.AllNear(sisters, Party), Is.False);
            // one away is enough
            var one = new List<Vector3> { new(1206f, -30f, -1142f), new(0f, 0f, 0f) };
            Assert.That(SummonPlaces.AllNear(one, Party), Is.False);
        }

        [Test]
        public void OneAeonAwayIsSeenAtOnce()
        {
            // the place check runs on every report: one aeon off the stage is enough, none drawn is not "away"
            var one = new List<Vector3> { new(1206f, -30f, -1142f), new(0f, 0f, 0f) };
            Assert.That(SummonPlaces.AnyAway(one, Party), Is.True);
            Assert.That(SummonPlaces.AnyAway(new List<Vector3> { new(1206f, -30f, -1142f) }, Party), Is.False);
            Assert.That(SummonPlaces.AnyAway(new List<Vector3>(), Party), Is.False);
        }

        [Test]
        public void NoAeonIsNotAPass()
        {
            Assert.That(SummonPlaces.AllNear(new List<Vector3>(), Party), Is.False);
        }

        [Test]
        public void OnlyAeonBodiesCountNotSummonProps()
        {
            // the review's case: the Sisters' entrance pieces s026-s028 (0x301a-c) are kind 3 and drawn at the origin.
            // The ten bodies are the models the game keeps under chr/sum for the aeons, s001-s004 and s006-s011 (s005
            // and s012 are not there); s013-s031 are the other summon models, any summon's pieces among them
            int[] bodies = { 0x3001, 0x3002, 0x3003, 0x3004, 0x3006, 0x3007, 0x3008, 0x3009, 0x300a, 0x300b };
            int[] others = { 0x3000, 0x3005, 0x300c, 0x300d, 0x3012, 0x3018, 0x301a, 0x301b, 0x301c, 0x3026, 0x3031 };
            foreach (int id in bodies) Assert.That(SummonPlaces.IsAeonId(id), Is.True, $"0x{id:x}");
            foreach (int id in others) Assert.That(SummonPlaces.IsAeonId(id), Is.False, $"0x{id:x}");
            Assert.That(SummonPlaces.IsAeon(new FFXU.Api.Actor { Kind = 3, Id = 0x301b }), Is.False);
            Assert.That(SummonPlaces.IsAeon(new FFXU.Api.Actor { Kind = 3, Id = 0x300a }), Is.True);
            Assert.That(SummonPlaces.IsAeon(new FFXU.Api.Actor { Kind = 1, Id = 0x300a }), Is.False);
        }

        // a kind-3 actor as the snapshot lists it: the Drawn rule wants the flag, no hide byte, alpha and a matrix
        // that is not all zero
        private static FFXU.Api.Actor Summon(int id, Vector3 at, bool drawn = true) => new()
        {
            Kind = 3, Id = (ushort)id, Model = "s0" + (id & 0xfff).ToString("00"), Position = at, Drawn = drawn, Alpha = 1f,
            Hidden = drawn ? (byte)0 : (byte)1,
            World = new float[] { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 },
        };

        private static FFXU.Api.Snapshot Field(params FFXU.Api.Actor[] actors)
        {
            var s = new FFXU.Api.Snapshot();
            s.Actors.AddRange(actors);
            return s;
        }

        [Test]
        public void APropAtTheOriginIsNotAwayABodyIs()
        {
            var origin = new Vector3(0f, 0f, 0f);
            // the Sisters' entrance: pieces drawn at the stage's origin and no body yet. The first check counted
            // them and failed a good build
            var props = Field(Summon(0x301a, origin), Summon(0x301b, origin), Summon(0x300d, origin));
            string text = SummonPlaces.AeonPlaces(props, Party, out bool near, out bool away);
            Assert.That(away, Is.False, text);
            Assert.That(near, Is.False, "no aeon body drawn is not a pass");
            // one body at the origin: the bug (report mtgz08), seen at once
            var bug = Field(Summon(0x3009, new Vector3(1206f, -30f, -1142f)), Summon(0x301b, origin), Summon(0x300a, origin));
            SummonPlaces.AeonPlaces(bug, Party, out near, out away);
            Assert.That(away, Is.True);
            Assert.That(near, Is.False);
            // a body listed but not drawn does not count
            SummonPlaces.AeonPlaces(Field(Summon(0x3009, origin, drawn: false)), Party, out near, out away);
            Assert.That(away, Is.False);
        }

        [Test]
        public void AnyAeonDrawnNeedsABodyNotAProp()
        {
            // the Sisters hide and show in turn: one hidden Sister with another drawn is not "none drawn"
            var s = Field(Summon(0x3009, Vector3.zero, drawn: false), Summon(0x300a, Vector3.zero));
            Assert.That(SummonPlaces.AnyAeonDrawn(s), Is.True);
            s.Actors[1].Hidden = 1;
            Assert.That(SummonPlaces.AnyAeonDrawn(s), Is.False);
            // a drawn piece (the Sisters' entrance shows them at the origin) is not a body
            s.Actors.Add(Summon(0x301b, Vector3.zero));
            Assert.That(SummonPlaces.AnyAeonDrawn(s), Is.False);
            Assert.That(SummonPlaces.AnyAeonDrawn(Field()), Is.False);
        }

        [Test]
        public void GoneNeedsSixtyUpdatesWithNoBodyDrawn()
        {
            var gone = new SummonPlaces.Gone();
            // hidden from update 1000: not gone on the 59th update, gone on the 60th
            for (uint u = 1000; u < 1000 + SummonPlaces.GoneUpdates; u++) Assert.That(gone.Step(true, u), Is.False, $"update {u}");
            Assert.That(gone.Step(true, 1000 + SummonPlaces.GoneUpdates), Is.True);
            // the Sisters in a fight: a one-update hide (round 9's false FAIL), a show, then the exit: the count starts again
            gone = new SummonPlaces.Gone();
            Assert.That(gone.Step(true, 5000), Is.False);
            Assert.That(gone.Step(false, 5001), Is.False);
            for (uint u = 5002; u < 5062; u++) Assert.That(gone.Step(true, u), Is.False, $"update {u}");
            Assert.That(gone.Step(true, 5062), Is.True);
            // a body drawn in the middle restarts the count
            gone = new SummonPlaces.Gone();
            for (uint u = 1000; u < 1050; u++) Assert.That(gone.Step(true, u), Is.False, $"update {u}");
            Assert.That(gone.Step(false, 1050), Is.False);
            Assert.That(gone.Step(true, 1051), Is.False);
            Assert.That(gone.Step(true, 1110), Is.False, "59 updates after the restart");
            Assert.That(gone.Step(true, 1111), Is.True);
        }

        [Test]
        public void TheListRowDecidesTheBattlers()
        {
            // --pose-summon-aeon=N: row N of the list is battler 8+N only on a save with every aeon before it, as
            // the list shows the aeons a save owns. So the check takes the battlers from the confirmed row's own id
            Assert.That(SummonPlaces.BattlersOf(9), Is.EqualTo(new[] { 9 }));                // Ifrit
            Assert.That(SummonPlaces.BattlersOf(14), Is.EqualTo(new[] { 14 }));              // Anima
            Assert.That(SummonPlaces.BattlersOf(0x30ff), Is.EqualTo(new[] { 15, 16, 17 })); // the Sisters' row
            Assert.That(SummonPlaces.BattlersOf(-1), Is.Empty);
            Assert.That(SummonPlaces.BattlersOf(7), Is.Empty);
            Assert.That(SummonPlaces.BattlersOf(0x3126), Is.Empty);                         // a command (Fight!)
            // on the field: the Sisters pass their row, a single aeon's row does not (a lost Down press)
            var sisters = new FFXU.Api.Snapshot();
            foreach (byte i in new byte[] { 0, 1, 2, 15, 16, 17 }) sisters.Battlers.Add(new FFXU.Api.Battler { Index = i, Exists = true });
            Assert.That(SummonPlaces.AeonBattlers(sisters, SummonPlaces.BattlersOf(0x30ff), out bool found), Is.EqualTo("15 16 17"));
            Assert.That(found, Is.True);
            SummonPlaces.AeonBattlers(sisters, SummonPlaces.BattlersOf(9), out found);
            Assert.That(found, Is.False);
            // a battler that is not on the field does not count
            var left = new FFXU.Api.Snapshot();
            left.Battlers.Add(new FFXU.Api.Battler { Index = 9 });
            Assert.That(SummonPlaces.AeonBattlers(left, SummonPlaces.BattlersOf(9), out found), Is.EqualTo("none"));
            Assert.That(found, Is.False);
        }

        [Test]
        public void DistancesAreFlat()
        {
            // height (y) never counts: a flying aeon above its spot is still on it
            Assert.That(SummonPlaces.Flat(new Vector3(3f, -500f, 4f), Vector3.zero), Is.EqualTo(5f).Within(1e-4f));
        }
    }
}
