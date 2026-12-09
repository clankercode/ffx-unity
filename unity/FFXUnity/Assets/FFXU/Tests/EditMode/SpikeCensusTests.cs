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

        // lane B191: a blend between a bone and its mirror image collapses it on the way (+ to - through 0)
        [Test]
        public void ACollapseBetweenTwoSizesIsADipWhateverTheSigns()
        {
            Assert.IsTrue(SpikeCensus.Dips(9e-5f, 4e-8f, 5e-4f), "the Ipiria's element 107: a 2000x drop for a frame");
            Assert.IsTrue(SpikeCensus.Dips(1f, 0.001f, -1f), "half way between a bone and its mirror image");
            Assert.IsFalse(SpikeCensus.Dips(1f, 0.6f, 0.9f), "a bone that shrinks a little");
            Assert.IsFalse(SpikeCensus.Dips(0f, 0f, 1f), "a hidden bone shown");
            Assert.IsFalse(SpikeCensus.Dips(1f, float.NaN, 1f), "an unreadable frame");
        }

        [Test]
        public void AHandSwitchIsASignChangeBetweenTwoSolidMatrices()
        {
            Assert.IsTrue(SpikeCensus.SwitchesHand(1f, -1f));
            Assert.IsTrue(SpikeCensus.SwitchesHand(-2e-5f, 3e-5f), "small bones too");
            Assert.IsFalse(SpikeCensus.SwitchesHand(1f, 2f), "same hand");
            Assert.IsFalse(SpikeCensus.SwitchesHand(0f, -1f), "a hidden bone shown mirrored");
        }

        // lane B191: a drawn fault on an element the game itself shows at size 0 is the game's, counted apart
        // review: jumps, turns, and scale explosions are never excused as game-hidden
        [Test]
        public void AFaultOnAGameHiddenElementIsCountedApart()
        {
            Assert.IsTrue(SpikeCensus.GameHidden(0f, 0.015f), "hidden before");
            Assert.IsTrue(SpikeCensus.GameHidden(-0.015f, 4e-9f), "hidden after");
            Assert.IsFalse(SpikeCensus.GameHidden(-0.015f, 0.015f), "a mirror switch is blending's own");
            Assert.IsFalse(SpikeCensus.GameHidden(1f, 1f));
            Assert.IsTrue(SpikeCensus.IsGameCollapsedFault(isFlip: true, drawnDet: 1e-9f, gameDetA: 0f, gameDetB: -0.00146f), "genuine 1-frame hidden collapse");
            Assert.IsFalse(SpikeCensus.IsGameCollapsedFault(isFlip: false, drawnDet: 1e-9f, gameDetA: 3.91e-9f, gameDetB: -0.00146f), "position jump or turn is never game-hidden");
            Assert.IsFalse(SpikeCensus.IsGameCollapsedFault(isFlip: true, drawnDet: 0.04f, gameDetA: -1.42e-9f, gameDetB: -0.00146f), "scale explosion is never game-hidden");
        }

        // lane B191: a census battle that loads no monster model (Sin 82-0-x, Calm Lands 93-22-x) is skipped, not failed
        // review: only after >30 updates; 0 updates with 0 models must FAIL so startup stalls cannot hide as SKIP
        [Test]
        public void ABattleWithoutAMonsterModelIsSkippedNotFailed()
        {
            Assert.AreEqual("SKIP", SpikeCensus.Verdict(0, 181), "Calm Lands 93-22-1: 181 updates, no monster model");
            Assert.AreEqual("FAIL", SpikeCensus.Verdict(0, 0), "0 updates cannot be skipped");
            Assert.AreEqual("FAIL", SpikeCensus.Verdict(0, 30), "too few updates to judge");
            Assert.AreEqual("PASS", SpikeCensus.Verdict(1, 31));
            Assert.AreEqual("FAIL", SpikeCensus.Verdict(1, 30), "Sin 82-0-1: a model but too few updates to judge");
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
