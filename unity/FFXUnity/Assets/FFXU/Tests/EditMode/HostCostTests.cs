// FFXU (lane B456, skip-selftest-flakes): the host-cost self-check asks for a battle from a field the player stands in.
#nullable enable
using System;
using System.IO;
using FFXU.Api;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class HostCostTests
    {
        private static Snapshot Field(bool battle = false, bool control = true, bool mapChange = false, bool sceneLoading = false,
            bool mapLoading = false) => new()
        {
            World = new World
            {
                Map = 70, Battle = battle, PlayerControl = control, MapChange = mapChange, SceneLoading = sceneLoading,
                MapLoading = mapLoading,
            },
        };

        [Test]
        public void ABattleFlagThatHasJustFallenIsNotAFieldToAskFrom()
        {
            // The fault (lane B456): the plan's next battle was asked for the frame the battle flag fell. The game was
            // still returning from its last battle there (no control yet, the map still loading, its view not in), and
            // the request was never answered: 7b@1,7b@2,7b@4 stalled for 60 s at its third entry, at ×4 as at ×1.
            Assert.That(HostCostTest.FieldBack(Field(control: false), viewCurrent: true, saveScreen: 0), Is.False, "no control yet");
            Assert.That(HostCostTest.FieldBack(Field(mapLoading: true), true, 0), Is.False, "the map still loads");
            Assert.That(HostCostTest.FieldBack(Field(control: false, mapLoading: true), false, 0), Is.False,
                "the frame the harness used to ask on");
        }

        [Test]
        public void TheFieldIsBackWithControlNoLoadsAClosedSaveScreenAndTheViewIn()
        {
            Assert.That(HostCostTest.FieldBack(Field(), true, 0), Is.True, "the field the player stands in");
            Assert.That(HostCostTest.FieldBack(Field(battle: true), true, 0), Is.False, "a battle runs");
            Assert.That(HostCostTest.FieldBack(Field(control: false), true, 0), Is.False, "a scene holds the control");
            Assert.That(HostCostTest.FieldBack(Field(mapChange: true), true, 0), Is.False, "a map change");
            Assert.That(HostCostTest.FieldBack(Field(sceneLoading: true), true, 0), Is.False, "a scene load");
            Assert.That(HostCostTest.FieldBack(Field(mapLoading: true), true, 0), Is.False, "a map load");
            Assert.That(HostCostTest.FieldBack(Field(), true, 1), Is.False, "the game's save screen is up");
            Assert.That(HostCostTest.FieldBack(Field(), true, 2), Is.False, "or its load screen");
            Assert.That(HostCostTest.FieldBack(Field(), false, 0), Is.False, "the view still waits for models, or shows another level");
        }

        [Test]
        public void TheGamesRefusalOfABattleIsReadFromItsAnswers()
        {
            // The wait for a battle ends when the game thread says it refused the request or gave the battle up (600
            // updates): in updates, on the game thread, whatever the frame rate; the harness never counts frames.
            const string givenUp = "err no battle after 600 updates (asked 1 times)";
            Assert.That(HostCostTest.Refused(Array.Empty<string>()), Is.EqualTo(""), "nothing answered yet");
            Assert.That(HostCostTest.Refused(new[] { "battle field 3 group 0 formation 0 started at frame 4660 (asked 1 times)" }),
                Is.EqualTo(""), "the battle started");
            Assert.That(HostCostTest.Refused(new[]
            {
                "battle field 3 group 0 formation 0 started at frame 4660 (asked 1 times)", givenUp,
            }), Is.EqualTo(givenUp), "a refusal among the answers");
            Assert.That(HostCostTest.Refused(new[] { "err a battle is running" }), Is.EqualTo("err a battle is running"));
        }

        [Test]
        public void OnlyTheBattleWaitReadsTheGamesAnswers()
        {
            // B456 review: the game thread's answer queue empties when read. The trace line read it too, every 2 s, so an
            // "err no battle after 600 updates" that came in between went to the log only, and the wait sat out its
            // 60 s ("never started") instead of failing at once with the game's reason. Two reads in the harness: the
            // clear before the request and the wait's own; nothing else may take an answer. Lane B545: both go
            // through the shared drain (RequestAnswers.Take), so what they bring reaches the other callers as well;
            // the queue itself is not read here (BattleWinSharedAnswersTests reads every source file for one that does).
            string source = File.ReadAllText(Path.Combine(UnityEngine.Application.dataPath,
                "FFXU/Runtime/SelfTests/HostCostTest.cs"));
            int reads = 0;
            for (int at = source.IndexOf("RequestAnswers.Take(", StringComparison.Ordinal); at >= 0;
                 at = source.IndexOf("RequestAnswers.Take(", at + 1, StringComparison.Ordinal))
                reads++;
            Assert.That(reads, Is.EqualTo(2), "the clear before the request and the battle wait's read, each through the shared drain");
            Assert.That(source, Does.Not.Contain("RequestResults()"), "nobody in the harness reads the queue itself");
            int line = source.IndexOf("private static string WaitLine(", StringComparison.Ordinal);
            Assert.That(line, Is.GreaterThan(0));
            int end = source.IndexOf("return line.ToString();", line, StringComparison.Ordinal);
            Assert.That(source.Substring(line, end - line), Does.Not.Contain("RequestResults"),
                "the trace line shows the answers the wait read, never reads them itself");
        }

        [Test]
        public void TheHarnessAsksForTheBattleOnlyOnceTheFieldIsBack()
        {
            // The rule in the harness itself: the wait for the field comes before the request.
            string source = File.ReadAllText(Path.Combine(UnityEngine.Application.dataPath,
                "FFXU/Runtime/SelfTests/HostCostTest.cs"));
            int wait = source.IndexOf("FieldBack(f, ViewCurrent(f)", StringComparison.Ordinal);
            int ask = source.IndexOf("game.RequestBattle(field, group, formation)", StringComparison.Ordinal);
            Assert.That(wait, Is.GreaterThan(0), "the harness waits for the field");
            Assert.That(ask, Is.GreaterThan(wait), "and asks for the battle after that wait");
        }
    }
}
