// FFXU (lane B543, flakes-244): the driver behind the save-editor self-tests' steps, stepped without Unity.
using System;
using System.Collections;
using System.Collections.Generic;
using FFXU.Runtime;
using NUnit.Framework;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B543: <see cref="SelfTestStepper"/> and <see cref="SelfTestSteps.Where"/>. Release 244's save-editor
    /// check threw inside a wait and Unity stopped its coroutine without a word: the run waited out its 300 s limit
    /// with no FAIL line. The stepper hands a throw back as <see cref="SelfTestStepper.Thrown"/> instead, so the
    /// driver turns it into a FAIL line at once.
    /// </summary>
    public sealed class SaveEditorSelfTestStepsTests
    {
        private const double Far = 1e9;

        private static IEnumerator Throwing()
        {
            yield return null;
            throw new InvalidOperationException("boom");
        }

        private static IEnumerator StepsThatThrow()
        {
            yield return 1;
            yield return Throwing();
            yield break;
        }

        private static bool Ready()
        {
            object[] none = null;
            return none.Length > 0; // release 244's shape: the state a wait polls is not there
        }

        private static IEnumerator WaitThatPolls()
        {
            while (!Ready()) yield return null;
        }

        private static IEnumerator TwoFrames()
        {
            yield return "first";
            yield return "second";
        }

        private static IEnumerator Outer()
        {
            yield return "before";
            yield return TwoFrames();
            yield return "after";
        }

        [Test]
        public void AStepThatThrowsHandsBackTheExceptionAndWhereItWasThrown()
        {
            var stepper = new SelfTestStepper(StepsThatThrow());
            Assert.That(stepper.MoveNext(out object wait, 0, Far), Is.True);
            Assert.That(wait, Is.EqualTo(1), "the step before the throwing one is waited on as usual");
            Assert.That(stepper.MoveNext(out wait, 0, Far), Is.True, "the throwing step's first yield is waited on as usual");
            Assert.That(wait, Is.Null);
            Assert.That(stepper.MoveNext(out wait, 1, Far), Is.False, "the throw ends the steps");
            Assert.That(stepper.Thrown, Is.Not.Null.And.TypeOf<InvalidOperationException>());
            Assert.That(stepper.Thrown.Message, Is.EqualTo("boom"));
            Assert.That(stepper.Ended, Is.False, "the steps did not run out: they threw");
            Assert.That(stepper.OutOfTime, Is.False);
            string where = SelfTestSteps.Where(stepper.Thrown);
            Assert.That(where, Does.StartWith("at FFXU."), where);
            Assert.That(where, Does.Contain("Throwing"), "the step's own frame, not the stepper's: " + where);
        }

        [Test]
        public void AThrowInsideAWaitThatAStepYieldsToIsCaughtToo()
        {
            var stepper = new SelfTestStepper(WaitThatPolls());
            Assert.That(stepper.MoveNext(out _, 0, Far), Is.False);
            Assert.That(stepper.Thrown, Is.Not.Null.And.TypeOf<NullReferenceException>());
            // (the runtime may fold Ready() into the wait's own frame: the line names whichever of the two threw)
            string where = SelfTestSteps.Where(stepper.Thrown);
            Assert.That(where, Does.StartWith("at FFXU.Tests.SaveEditorSelfTestStepsTests"), "the frame that threw (an iterator's frame is named Class+<Iterator>d__N)" + where);
            Assert.That(where, Does.Not.Contain("SelfTestStepper"), "not the stepper's frame: " + where);
        }

        [Test]
        public void WhatAStepYieldsIsHandedToUnityAsIs()
        {
            var stepper = new SelfTestStepper(TwoFrames());
            Assert.That(stepper.MoveNext(out object first, 0, Far), Is.True);
            Assert.That(first, Is.EqualTo("first"));
            Assert.That(stepper.MoveNext(out object second, 1, Far), Is.True);
            Assert.That(second, Is.EqualTo("second"));
            Assert.That(stepper.MoveNext(out object none, 2, Far), Is.False, "the steps ran out");
            Assert.That(none, Is.Null);
            Assert.That(stepper.Ended, Is.True, "an end without a verdict: the driver's FAIL line says so");
            Assert.That(stepper.Thrown, Is.Null);
            Assert.That(stepper.OutOfTime, Is.False);
        }

        [Test]
        public void NestedStepsRunToTheirEndBeforeTheOuterOnesGoOn()
        {
            var stepper = new SelfTestStepper(Outer());
            var seen = new List<object>();
            while (stepper.MoveNext(out object wait, 0, Far)) seen.Add(wait);
            Assert.That(seen, Is.EqualTo(new object[] { "before", "first", "second", "after" }));
            Assert.That(stepper.Ended, Is.True);
        }

        [Test]
        public void StepsThatUsedUpTheRunsTimeAreToldApartFromAnEnd()
        {
            var late = new SelfTestStepper(TwoFrames());
            Assert.That(late.MoveNext(out _, now: 101, until: 100), Is.False);
            Assert.That(late.OutOfTime, Is.True);
            Assert.That(late.Ended, Is.False, "the steps may have gone on");
            Assert.That(late.Thrown, Is.Null);
            var lastMoment = new SelfTestStepper(TwoFrames());
            Assert.That(lastMoment.MoveNext(out object wait, now: 100, until: 100), Is.True, "the run's last moment is inside it");
            Assert.That(wait, Is.EqualTo("first"));
        }

        [Test]
        public void NoStepsIsRefused()
        {
            Assert.That(() => new SelfTestStepper(null), Throws.ArgumentNullException);
        }

        [Test]
        public void WhereNamesTheFirstProjectFrameOfAnyException()
        {
            Exception thrown;
            try { throw new ApplicationException("elsewhere"); }
            catch (Exception e) { thrown = e; }
            string where = SelfTestSteps.Where(thrown);
            Assert.That(where, Does.StartWith("at FFXU.Tests.SaveEditorSelfTestStepsTests."), where);
            Assert.That(SelfTestSteps.Where(new Exception("no trace yet")), Is.EqualTo(""), "nothing to name");
        }
        [TearDown]
        public void TheRunEndsAsInAPlayerAgain() => SelfTestSteps.Quit = SelfTestExit.Quit;

        [Test]
        public void AFailCallbackThatWorksEndsTheRunItself()
        {
            int quits = 0;
            SelfTestSteps.Quit = code => quits += code;
            string said = null;
            var verdict = new SelfTestSteps.Verdict(detail => said = detail);
            verdict.Fail("why");
            Assert.That(said, Is.EqualTo("why"));
            Assert.That(quits, Is.EqualTo(0), "the callback's own Finish quits: nothing from here");
            verdict.Fail("later");
            Assert.That(said, Is.EqualTo("why"), "one verdict a run");
        }

        [Test]
        public void AFailCallbackThatThrowsStillWritesTheFailLineAndEndsTheRun()
        {
            int quits = 0;
            SelfTestSteps.Quit = code => quits += code;
            int calls = 0;
            var verdict = new SelfTestSteps.Verdict(_ => { calls++; throw new InvalidOperationException("callback"); });
            LogAssert.Expect(LogType.Error, new Regex(@"^ffx self-test: FAIL \(a step threw boom\) -- its fail "
                + @"callback threw InvalidOperationException: callback -- at FFXU\.Tests\."));
            Assert.That(() => verdict.Fail("a step threw boom"), Throws.Nothing);
            Assert.That(calls, Is.EqualTo(1), "the callback had its one chance");
            Assert.That(quits, Is.EqualTo(1), "the player quits with FAIL's code");
            Assert.That(verdict.Done, Is.True);
        }

    }
}
