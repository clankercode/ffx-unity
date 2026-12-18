// FFXU (lane B543, flakes-244): running a self-test's steps so that the run always ends with its verdict line.
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B543: a self-test's steps, run so that the run always ends with its verdict. Unity stops a coroutine that
    /// throws without a word: release 244's save-editor check died that way (a read came back without an answer, the
    /// step walked the empty object and threw, and the run waited out its 300 s limit with no FAIL line). Steps started
    /// through <see cref="Start"/> are stepped by <see cref="SelfTestStepper"/>, a nested iterator at a time, inside a
    /// try: a throw is a FAIL line at once, with where it was thrown. Steps that end without a verdict, or that use up
    /// the run's time (whatever they wait on), FAIL too.
    /// <para>
    /// A self-test starts its steps with <c>SelfTestSteps.Start(this, Run(host), seconds, detail =&gt;
    /// Finish(false, detail))</c> and starts no coroutine of its own: one started inside the steps runs outside this,
    /// and a throw in it would still stop it silently. Steps yield an iterator, or what Unity waits on (null, a
    /// <see cref="WaitForEndOfFrame"/>, a <see cref="WaitForSeconds"/>...). <paramref name="fail"/> is called at most
    /// once; it must do nothing once the run has its verdict. Should it throw, the FAIL line is written here all the
    /// same and the player quits with FAIL's code: nothing of this waits on the callback.
    /// </para>
    /// </summary>
    internal static class SelfTestSteps
    {
        /// <summary>How a run ends when its fail callback has thrown: with FAIL's code (a seam for the EditMode tests).</summary>
        internal static Action<int> Quit = SelfTestExit.Quit;

        /// <summary>
        /// Runs <paramref name="steps"/> on <paramref name="host"/>
        /// Runs <paramref name="steps"/> on <paramref name="host"/> for at most <paramref name="seconds"/>: a throw, an
        /// end without a verdict or the time used up goes to <paramref name="fail"/> with a line that says which.
        /// </summary>
        public static void Start(MonoBehaviour host, IEnumerator steps, double seconds, Action<string> fail)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            string time = "the steps used up the run's " + seconds.ToString("0") + " s";
            var verdict = new Verdict(fail);
            if (host == null || !host.isActiveAndEnabled)
            {
                verdict.Fail("the host that would run the steps is not active");
                return;
            }
            host.StartCoroutine(Drive(new SelfTestStepper(steps), until, time, verdict));
            host.StartCoroutine(Watch(until, time, verdict));
        }

        /// <summary>The words of the FAIL line for where <paramref name="e"/> was thrown: its first frame in this project's code.</summary>
        public static string Where(Exception e)
        {
            string trace = e.StackTrace ?? "";
            string first = "";
            foreach (string raw in trace.Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith("at ", StringComparison.Ordinal)) continue;
                if (first.Length == 0) first = line;
                if (line.StartsWith("at FFXU.Runtime.SelfTestStepper.", StringComparison.Ordinal)) continue;
                if (line.StartsWith("at FFXU.", StringComparison.Ordinal)) return line.Length > 240 ? line.Substring(0, 240) : line;
            }
            return first;
        }

        private static IEnumerator Drive(SelfTestStepper stepper, double until, string time, Verdict verdict)
        {
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (!stepper.MoveNext(out object wait, now, until))
                {
                    if (stepper.Thrown != null)
                        verdict.Fail("a step threw " + stepper.Thrown.GetType().Name + ": " + stepper.Thrown.Message
                            + " -- " + Where(stepper.Thrown));
                    else if (stepper.OutOfTime) verdict.Fail(time);
                    else verdict.Fail("the steps ended without a verdict");
                    yield break;
                }
                yield return wait;
            }
        }

        private static IEnumerator Watch(double until, string time, Verdict verdict)
        {
            while (!verdict.Done)
            {
                if (Time.realtimeSinceStartupAsDouble > until) { verdict.Fail(time); yield break; }
                yield return null;
            }
        }

        /// <summary>One FAIL at the very most, for a run whose Finish ignores what comes after its verdict.</summary>
        internal sealed class Verdict
        {
            private readonly Action<string> _fail;
            public bool Done { get; private set; }

            public Verdict(Action<string> fail) { _fail = fail; }

            /// <summary>
            /// Hands <paramref name="detail"/> to the fail callback once. Should the callback throw, the run still says
            /// why it failed and ends: the line is written here and the player quits with FAIL's code.
            /// </summary>
            public void Fail(string detail)
            {
                if (Done) return;
                Done = true;
                try
                {
                    _fail(detail);
                }
                catch (Exception e)
                {
                    Debug.LogError("ffx self-test: FAIL (" + detail + ") -- its fail callback threw "
                        + e.GetType().Name + ": " + e.Message + " -- " + SelfTestSteps.Where(e));
                    Quit(1);
                }
            }
        }
    }

    /// <summary>
    /// Steps a self-test's enumerators the way Unity's coroutines do (a nested iterator is stepped where it is
    /// yielded), but inside a try, so that a throw comes back as <see cref="Thrown"/> instead of ending the coroutine
    /// silently. No Unity call: the EditMode tests step it directly.
    /// </summary>
    internal sealed class SelfTestStepper
    {
        private readonly Stack<IEnumerator> _stack = new Stack<IEnumerator>();

        /// <summary>The exception a step threw, when one did.</summary>
        public Exception Thrown { get; private set; }

        /// <summary>True when the steps ran out (the last one ended) before anyone said PASS or FAIL.</summary>
        public bool Ended { get; private set; }

        /// <summary>True when the steps used up the run's time.</summary>
        public bool OutOfTime { get; private set; }

        public SelfTestStepper(IEnumerator steps)
        {
            if (steps == null) throw new ArgumentNullException(nameof(steps));
            _stack.Push(steps);
        }

        /// <summary>
        /// One step of the steps. True with what Unity is to wait on in <paramref name="wait"/> (null: the next frame);
        /// false when they are over: <see cref="Thrown"/>, <see cref="OutOfTime"/> or <see cref="Ended"/> then says why.
        /// </summary>
        public bool MoveNext(out object wait, double now, double until)
        {
            while (true)
            {
                wait = null;
                if (now > until) { OutOfTime = true; return false; }
                if (_stack.Count == 0) { Ended = true; return false; }
                IEnumerator top = _stack.Peek();
                bool moved;
                try { moved = top.MoveNext(); }
                catch (Exception e) { Thrown = e; return false; }
                if (!moved)
                {
                    _stack.Pop();
                    continue;
                }
                object current = top.Current;
                if (current is IEnumerator nested)
                {
                    _stack.Push(nested);
                    continue;
                }
                wait = current;
                return true;
            }
        }
    }
}
