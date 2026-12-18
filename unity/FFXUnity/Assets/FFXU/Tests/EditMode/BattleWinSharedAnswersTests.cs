// FFXU (lane B545): the game's request answers are read once a frame for every caller (RequestAnswers), so two
// callers each get their own, and no caller reads the queue for itself any more (a census test reads every source).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime;
using FFXU.Runtime.DebugTools;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    public sealed class BattleWinSharedAnswersTests
    {
        [SetUp]
        public void StartClean() => RequestAnswers.Clear();

        [TearDown]
        public void EndClean() => RequestAnswers.Clear();

        [Test]
        public void TwoCallersEachGetTheirOwnAnswersAndTheQueueIsReadOnceAFrame()
        {
            // The native queue empties when read (lane B456): a caller that read it for itself took the answers
            // another was waiting for. Now the first caller of a frame reads for all of them.
            int reads = 0;
            string[] waiting = { "battle win: battle 3 ended", "developer save 7 written" };
            string[] Pump()
            {
                reads++;
                var answers = waiting;
                waiting = Array.Empty<string>();
                return answers;
            }
            var shortcut = new List<string>();
            var host = new List<string>();
            RequestAnswers.Add(answers => { foreach (string a in answers) if (BattleWinShortcut.IsWinAnswer(a)) shortcut.Add(a); });
            RequestAnswers.Add(host.AddRange);

            Assert.That(RequestAnswers.Pump(Pump, 100), Is.EqualTo(new[] { "battle win: battle 3 ended", "developer save 7 written" }));
            Assert.That(reads, Is.EqualTo(1), "one read for every listener");
            Assert.That(RequestAnswers.Pump(Pump, 100), Is.Empty, "a second caller in the same frame does not read again");
            Assert.That(reads, Is.EqualTo(1));
            Assert.That(shortcut, Is.EqualTo(new[] { "battle win: battle 3 ended" }), "the --battle-win shortcut keeps its own answer only");
            Assert.That(host, Is.EqualTo(new[] { "battle win: battle 3 ended", "developer save 7 written" }),
                "the host's read did not take the shortcut's answer from it");

            waiting = new[] { "developer save 7 written" };
            Assert.That(RequestAnswers.Pump(Pump, 101), Is.EqualTo(new[] { "developer save 7 written" }), "the next frame is read again");
            Assert.That(reads, Is.EqualTo(2));
            Assert.That(shortcut.Count, Is.EqualTo(1), "the host's answer is not the shortcut's");
            Assert.That(host.Count, Is.EqualTo(3));
        }

        [Test]
        public void NobodyWaitingMeansNoRead()
        {
            int reads = 0;
            string[] Pump() { reads++; return new[] { "battle win: battle 3 ended" }; }
            Assert.That(RequestAnswers.Wanted, Is.False);
            Assert.That(RequestAnswers.Pump(Pump, 1), Is.Empty);
            Assert.That(reads, Is.Zero, "nobody waits for answers: the queue is not read");

            Action<string[]> gone = _ => { };
            RequestAnswers.Add(gone);
            RequestAnswers.Remove(gone);
            Assert.That(RequestAnswers.Wanted, Is.False, "the last listener gone: nobody waits");
            RequestAnswers.Pump(Pump, 2);
            Assert.That(reads, Is.Zero);
        }

        [Test]
        public void AListenerThatLeftWhileTheBatchWasHandedOutIsNotCalled()
        {
            int late = 0, kept = 0;
            Action<string[]> onLate = _ => late++;
            RequestAnswers.Add(_ => RequestAnswers.Remove(onLate));
            RequestAnswers.Add(_ => kept++);
            RequestAnswers.Add(onLate);
            RequestAnswers.Pump(() => new[] { "battle: started" }, 1);
            Assert.That(late, Is.Zero, "not called after it left while the batch was handed out");
            Assert.That(kept, Is.EqualTo(1));
            RequestAnswers.Pump(() => new[] { "battle: started" }, 2);
            Assert.That(late, Is.Zero);
            Assert.That(kept, Is.EqualTo(2));
        }

        [Test]
        public void AListenerThatThrowsIsLoggedAndTheOthersStillGetTheBatch()
        {
            int after = 0;
            RequestAnswers.Add(_ => throw new InvalidOperationException("listener-boom"));
            RequestAnswers.Add(_ => after++);
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Assert.That(RequestAnswers.Pump(() => new[] { "battle: started" }, 1), Is.EqualTo(new[] { "battle: started" }));
            }
            finally { LogAssert.ignoreFailingMessages = false; }
            Assert.That(after, Is.EqualTo(1), "the listeners after it still get the batch");
        }

        [Test]
        public void EachCallerKnowsTheAnswersOfItsOwnRequest()
        {
            // Review B545: answers carry no request id, so they are known by their kind — a refusal included: its
            // text after "err " is the request's own reason, and only a caller waiting on that kind takes it.
            const string win = "battle win: battle 3 ended";
            Assert.That(BattleWinShortcut.IsWinAnswer(win), Is.True);
            Assert.That(BattleWinShortcut.IsWinAnswer("err battle win refused: not in a battle"), Is.True, "its own refusal");
            Assert.That(BattleWinShortcut.IsWinAnswer("err developer saves need a dev build"), Is.False, "another kind's refusal is not this request's failure");
            Assert.That(BattleWinShortcut.IsWinAnswer("battle field 3 group 0 formation 0 started at frame 10 (asked 1 times)"), Is.False);
            Assert.That(BattleWinShortcut.IsWinAnswer("developer save 7 written"), Is.False);

            Assert.That(StateOverlay.OwnAnswer("developer save 7 written", winAsked: false), Is.True);
            Assert.That(StateOverlay.OwnAnswer("battle leave: left", winAsked: false), Is.True);
            Assert.That(StateOverlay.OwnAnswer(win, winAsked: false), Is.False, "the shortcut's answer is not the panel's");
            Assert.That(StateOverlay.OwnAnswer(win, winAsked: true), Is.True, "the panel's own Win this battle button");
            Assert.That(StateOverlay.OwnAnswer("err developer save 7 could not be read", winAsked: false, devSaveAsked: true), Is.True, "the panel's own save refusal");
            Assert.That(StateOverlay.OwnAnswer("err battle win refused: not in a battle", winAsked: false, devSaveAsked: true), Is.False, "a save wait is not settled by a win refusal");
            Assert.That(StateOverlay.OwnAnswer("err a battle is running", winAsked: false, battleAsked: true), Is.True, "the panel's own battle refusal");
            Assert.That(StateOverlay.OwnAnswer("err cannot warp while paused or during a movie", winAsked: false, battleAsked: true), Is.False, "a battle wait is not settled by a warp refusal");
        }

        [Test]
        public void AKindedListenerIsHandedOnlyItsOwnAnswers()
        {
            var wins = new List<string>();
            var warps = new List<string>();
            RequestAnswers.Add(wins.AddRange, BattleWinShortcut.WinKinds);
            RequestAnswers.Add(warps.AddRange, RoomGraphView.JumpKinds);
            string[] batch =
            {
                "battle win: battle 3 ended", "err cannot warp while paused or during a movie",
                "err battle win refused: battle is not active (status 2)", "developer save 7 written",
            };
            Assert.That(RequestAnswers.Pump(() => batch, 1), Is.EqualTo(batch), "the read itself is whole");
            Assert.That(wins, Is.EqualTo(new[] { batch[0], batch[2] }), "the win listener keeps its kind, refusals included");
            Assert.That(warps, Is.EqualTo(new[] { batch[1] }), "the warp listener keeps its kind, and no other's refusal");
        }

        [Test]
        public void TheCallersReadTheQueueOnlyThroughTheDrain()
        {
            foreach (string file in new[] { "FFXU/Runtime/GameHost.cs", "FFXU/Runtime/Debug/BattleWinShortcut.cs", "FFXU/Runtime/Debug/StateOverlay.cs" })
            {
                string source = File.ReadAllText(Path.Combine(UnityEngine.Application.dataPath, file));
                Assert.That(source, Does.Not.Contain("RequestResults()"), file + ": nobody drains the queue for itself");
                Assert.That(source, Does.Contain("RequestAnswers.Pump(game.RequestResults, Time.frameCount)"), file + ": the shared drain is pumped");
            }
        }

        [Test]
        public void ATakeReadsNowAndStillHandsTheBatchToEveryListener()
        {
            var theirs = new List<string>();
            Action<string[]> listener = a => theirs.AddRange(a);
            RequestAnswers.Add(listener);
            int reads = 0;
            string[] queue = { "first" };
            Func<string[]> drain = () => { reads++; var batch = queue; queue = new string[0]; return batch; };

            Assert.That(RequestAnswers.Pump(drain, 10), Is.EqualTo(new[] { "first" }));
            Assert.That(RequestAnswers.Pump(drain, 10), Is.Empty, "the frame was read already");

            queue = new[] { "second" };
            Assert.That(RequestAnswers.Take(drain), Is.EqualTo(new[] { "second" }), "a take reads in the same frame");
            Assert.That(reads, Is.EqualTo(2));
            Assert.That(theirs, Is.EqualTo(new[] { "first", "second" }), "the listener lost nothing");

            RequestAnswers.Remove(listener);
            queue = new[] { "third" };
            Assert.That(RequestAnswers.Take(drain), Is.EqualTo(new[] { "third" }), "with nobody listening: the plain read");
            Assert.That(RequestAnswers.Take(drain), Is.Empty, "and nothing left in the queue");
            Assert.That(reads, Is.EqualTo(4));
        }

        [Test]
        public void NothingInTheGameReadsTheQueueForItself()
        {
            // A call with brackets is a read; the bracket-less name handed to Pump or Take is the queue itself.
            var read = new Regex(@"\.\s*RequestResults\s*\(\s*\)");
            string runtime = Path.Combine(UnityEngine.Application.dataPath, "FFXU/Runtime");
            int files = 0;
            foreach (string file in Directory.EnumerateFiles(runtime, "*.cs", SearchOption.AllDirectories))
            {
                files++;
                string source = File.ReadAllText(file);
                Assert.That(read.IsMatch(source), Is.False,
                    file + ": the game's answer queue is read only through RequestAnswers (Pump, or Take on a self-test's own schedule)");
            }
            Assert.That(files, Is.GreaterThan(200), "the census saw the game's sources");
        }
    }
}
