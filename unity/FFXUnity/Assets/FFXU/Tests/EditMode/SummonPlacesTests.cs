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
            // the review's case: the Sisters' entrance props s026-s028 (0x301a-c) are kind 3 and drawn at the origin
            Assert.That(SummonPlaces.IsAeonId(0x3002), Is.True);   // Ifrit
            Assert.That(SummonPlaces.IsAeonId(0x3009), Is.True);   // Cindy
            Assert.That(SummonPlaces.IsAeonId(0x300b), Is.True);   // Mindy
            Assert.That(SummonPlaces.IsAeonId(0x301a), Is.False);  // a Sisters' prop
            Assert.That(SummonPlaces.IsAeonId(0x301c), Is.False);
            Assert.That(SummonPlaces.IsAeon(new FFXU.Api.Actor { Kind = 3, Id = 0x301b }), Is.False);
            Assert.That(SummonPlaces.IsAeon(new FFXU.Api.Actor { Kind = 3, Id = 0x300a }), Is.True);
            Assert.That(SummonPlaces.IsAeon(new FFXU.Api.Actor { Kind = 1, Id = 0x300a }), Is.False);
        }

        [Test]
        public void DistancesAreFlat()
        {
            // height (y) never counts: a flying aeon above its spot is still on it
            Assert.That(SummonPlaces.Flat(new Vector3(3f, -500f, 4f), Vector3.zero), Is.EqualTo(5f).Within(1e-4f));
        }
    }
}
