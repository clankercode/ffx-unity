// FFXU (lane B160, battle-fixes): the spike census's rules.
#nullable enable
using FFXU.Runtime.SelfTests;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class SpikeCensusTests
    {
        [Test]
        public void ABoneThatJumpsOutAndBackIsASpike()
        {
            var a = new Vector3(0, 1, 0);
            var c = new Vector3(0.1f, 1, 0);
            Assert.IsTrue(SpikeCensus.IsSpike(a, new Vector3(0, 9, 0), c, 2f), "out and back");
            Assert.IsFalse(SpikeCensus.IsSpike(a, new Vector3(0.05f, 1.02f, 0), c, 2f), "a smooth step");
        }

        [Test]
        public void AFastButSteadyMoveIsNoSpike()
        {
            // a swing: big steps, each frame on the way (the jump is no more than twice the step)
            Assert.IsFalse(SpikeCensus.IsSpike(new Vector3(0, 0, 0), new Vector3(5, 1, 0), new Vector3(10, 0, 0), 2f));
        }

        [Test]
        public void AMirrorOrCollapseForOneUpdateIsAFlip()
        {
            Assert.IsTrue(SpikeCensus.Flips(1f, -1f, 1f), "mirrored for an update");
            Assert.IsTrue(SpikeCensus.Flips(1f, 0f, 1f), "collapsed for an update");
            Assert.IsFalse(SpikeCensus.Flips(1f, 1f, 1f), "steady");
            Assert.IsFalse(SpikeCensus.Flips(0f, 0f, 1f), "a hidden bone shown");
            Assert.IsFalse(SpikeCensus.Flips(1f, 0f, 0f), "a bone hidden");
        }

        [Test]
        public void ABoneThatSpinsInPlaceMovesItsProbe()
        {
            // the census's turn rule: a point off the bone along its axes; a half-turn for one frame swings it through
            Vector3 place = Vector3.zero, off = Vector3.one * 2f;
            var before = place + off;
            var spun = place + Quaternion.Euler(0, 180, 0) * off;
            Assert.IsTrue(SpikeCensus.IsSpike(before, spun, before, 1f), "spun for one frame");
            Assert.IsFalse(SpikeCensus.IsSpike(place, place, place, 1f), "the bone's own place never moved");
        }

        // review (B160): a sample reuses its working arrays (grown only), so the census allocates nothing per frame
        [Test]
        public void TheWorkingArraysAreReusedNotMadeEachSample()
        {
            var census = new SpikeCensus();
            census.Scratch(40);
            var first = census.ScratchArray;
            census.Scratch(40);
            census.Scratch(12);
            Assert.AreSame(first, census.ScratchArray, "the same arrays for the same or a smaller skeleton");
            census.Scratch(64);
            Assert.AreEqual(64, census.ScratchArray.Length, "grown for a larger one");
            var grown = census.ScratchArray;
            census.Scratch(40);
            Assert.AreSame(grown, census.ScratchArray, "and never shrunk again");
        }
    }
}
