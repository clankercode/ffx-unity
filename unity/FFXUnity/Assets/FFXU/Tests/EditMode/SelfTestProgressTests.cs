using NUnit.Framework;
using FFXU.Runtime;

namespace FFXU.Tests
{
    public sealed class SelfTestProgressTests
    {
        [Test]
        public void MovingStepAndMotionRestartTheWindow()
        {
            var progress = new SelfTestProgress("moving", 5);
            Assert.That(progress.Check(0, 1, 0, "the menu"), Is.False);
            Assert.That(progress.Check(4.9, 1, 0, "the menu"), Is.False);
            Assert.That(progress.Check(5.0, 2, 0, "the menu"), Is.False, "a step change is progress");
            Assert.That(progress.Check(9.9, 2, 1, "the menu"), Is.False, "motion is progress");
            Assert.That(progress.Check(14.89, 2, 1, "the menu"), Is.False);
            Assert.That(progress.Check(14.9, 2, 1, "the menu"), Is.True);
        }

        [Test]
        public void StallNamesTheStepAndWait()
        {
            var progress = new SelfTestProgress("stalled", 5);
            Assert.That(progress.Check(10, 4, 0, "the target window"), Is.False);
            Assert.That(progress.Check(15, 4, 0, "the target window"), Is.True);
            Assert.That(progress.Stalled, Is.True);
            Assert.That(progress.Step, Is.EqualTo("4"));
            Assert.That(progress.Waiting, Is.EqualTo("the target window"));
            Assert.That(progress.Message, Does.Contain("stalled"));
            Assert.That(progress.Message, Does.Contain("step 4"));
            Assert.That(progress.Message, Does.Contain("the target window"));
        }

        [Test]
        public void ALongWaitStepUsesItsOwnLimit()
        {
            var progress = new SelfTestProgress("long-wait", 5);
            Assert.That(progress.Check(0, 1, 0, 30, "the room load"), Is.False);
            Assert.That(progress.Check(5, 1, 0, 30, "the room load"), Is.False);
            Assert.That(progress.Check(29.9, 1, 0, 30, "the room load"), Is.False);
            Assert.That(progress.Check(30, 1, 0, 30, "the room load"), Is.True);
            Assert.That(progress.Message, Does.Contain("30 s"));
            Assert.That(progress.Message, Does.Contain("the room load"));
        }

        [Test]
        public void APerStepElapsedClockKeepsItsOwnLimit()
        {
            var progress = new SelfTestProgress("step-clock", 5);
            Assert.That(progress.CheckElapsed(4.9, 7, 8, "the save write"), Is.False);
            Assert.That(progress.CheckElapsed(8, 7, 8, "the save write"), Is.True);
            Assert.That(progress.Message, Does.Contain("step 7"));
            Assert.That(progress.Message, Does.Contain("the save write"));
        }

        [Test]
        public void StallFiresBeforeTheOverallTimeoutWhichRemainsTheLastResort()
        {
            const double overallTimeout = 100;
            var progress = new SelfTestProgress("timeout-last", 5);
            double started = 0;
            bool stalled = false;
            double now = 0;
            for (; now <= overallTimeout; now += 1)
            {
                stalled = progress.Check(now, 1, 0, "a condition that never comes");
                if (stalled) break;
            }

            Assert.That(stalled, Is.True);
            Assert.That(now, Is.EqualTo(5).Within(1e-9), "the stall rule fails the test first");
            Assert.That(now < started + overallTimeout, Is.True, "the overall timeout remains available to every test");
        }

        [Test]
        public void ARoomLoadHoldIsNotAStallButAHangAfterItIs()
        {
            // Lane B95's room-load hold parks the game update for up to 15 s; a test whose motion is the game update
            // must not fail inside it, and must still fail once the hold has let go and nothing moves.
            bool held = true;
            var progress = new SelfTestProgress("held", 5) { Held = () => held };
            Assert.That(progress.Check(0, "field", 100, "the room"), Is.False);
            Assert.That(progress.Check(5, "field", 100, "the room"), Is.False, "held at the limit: the window restarts");
            Assert.That(progress.Check(14.9, "field", 100, () => "the room"), Is.False, "still held (the lazy-wait form)");
            held = false;
            Assert.That(progress.Check(19.8, "field", 100, "the room"), Is.False, "the restarted window runs from 14.9 s");
            Assert.That(progress.Check(20.0, "field", 100, "the room"), Is.True);
            Assert.That(progress.Message, Does.Contain("step field"));
        }

        [Test]
        public void ALoadThatNeverEndsStillFails()
        {
            var progress = new SelfTestProgress("stuck-load", 5) { Held = () => true };
            double now = 0;
            bool stalled = false;
            for (; now <= 200 && !stalled; now += 0.5) stalled = progress.Check(now, "field", 7, "the room");
            Assert.That(stalled, Is.True, "a hold excuses at most MaxHeldSeconds");
            Assert.That(now, Is.LessThanOrEqualTo(SelfTestProgress.MaxHeldSeconds + 5 + 1));
            Assert.That(now, Is.GreaterThanOrEqualTo(SelfTestProgress.MaxHeldSeconds));
        }

        [Test]
        public void TheDefaultHoldProbeIsFalseWithoutAWorld()
        {
            var progress = new SelfTestProgress("no-world", 5);
            Assert.That(progress.Check(0, 1, 0, "x"), Is.False);
            Assert.That(progress.Check(5, 1, 0, "x"), Is.True, "no StateView3D in EditMode: no hold, the plain rule");
        }

        [TestCase(null, 5.0)]
        [TestCase("", 5.0)]
        [TestCase("0", 5.0)]
        [TestCase("-1", 5.0)]
        [TestCase("nonsense", 5.0)]
        [TestCase("2.5", 2.5)]
        public void ParsesTheStallFlag(string? raw, double expected)
        {
            Assert.That(SelfTestProgress.ParseStallSeconds(raw), Is.EqualTo(expected).Within(1e-9));
        }

        [Test]
        public void BenchBattleRespectsExplicitDevSaveAndFieldMapBattles()
        {
            Assert.That(BenchTest.ResolveDevSave("battle", 0), Is.EqualTo(7));
            Assert.That(BenchTest.ResolveDevSave("battle", 9), Is.EqualTo(9));
            Assert.That(BenchTest.ResolveDevSave("luca", 9), Is.EqualTo(22));
            Assert.That(BenchTest.ResolveDevSave("field", 52), Is.EqualTo(52));

            Assert.That(BenchTest.ResolveWantMap("battle", explicitDevsave: false, benchMap: -1), Is.EqualTo(70));
            Assert.That(BenchTest.ResolveWantMap("battle", explicitDevsave: true, benchMap: -1), Is.EqualTo(-1));
            Assert.That(BenchTest.ResolveWantMap("battle", explicitDevsave: true, benchMap: 282), Is.EqualTo(282));

            // Echuilles (9,1,0) fights on a /map/ level (/map/slik/slik11/), not /btlmap/.
            Assert.That(BenchTest.IsBattleSceneReady(
                battleRequested: true, inBattle: true, mapChange: false, mapLoading: false, sceneLoading: false,
                loadHolding: false, worldMapLevel: "/map/slik/slik11/", stateLevel: "/map/slik/slik11/",
                modelsPending: 0, posedModels: 6), Is.True);
            // Still loading or map mismatch is not ready.
            Assert.That(BenchTest.IsBattleSceneReady(
                battleRequested: true, inBattle: true, mapChange: true, mapLoading: false, sceneLoading: false,
                loadHolding: false, worldMapLevel: "/map/slik/slik11/", stateLevel: "/map/slik/slik11/",
                modelsPending: 0, posedModels: 6), Is.False);
            Assert.That(BenchTest.IsBattleSceneReady(
                battleRequested: true, inBattle: true, mapChange: false, mapLoading: false, sceneLoading: false,
                loadHolding: false, worldMapLevel: "/map/bsil/bsil00/", stateLevel: "/map/slik/slik11/",
                modelsPending: 0, posedModels: 6), Is.False);
        }

        [Test]
        public void WaitsForPlayerOnlyWhileAWindowWaitsForAPress()
        {
            static FFXU.Api.Snapshot With(params FFXU.Api.Message[] messages)
            {
                var s = new FFXU.Api.Snapshot();
                s.Messages.AddRange(messages);
                return s;
            }
            Assert.That(SelfTestProgress.WaitsForPlayer(With()), Is.False, "a cutscene with no window plays on");
            Assert.That(SelfTestProgress.WaitsForPlayer(With(new FFXU.Api.Message { State = 2, Mode = 0, Choice = -1 })),
                Is.False, "a window that closes by itself (no waiting bit) plays on");
            Assert.That(SelfTestProgress.WaitsForPlayer(With(new FFXU.Api.Message { State = 1, Mode = 0x10, Choice = -1 })),
                Is.False, "still opening");
            Assert.That(SelfTestProgress.WaitsForPlayer(With(new FFXU.Api.Message { State = 2, Mode = 0x10, Choice = -1 })), Is.True);
            Assert.That(SelfTestProgress.WaitsForPlayer(With(new FFXU.Api.Message { State = 2, Mode = 0x02, Choice = -1 })), Is.True);
            Assert.That(SelfTestProgress.WaitsForPlayer(With(new FFXU.Api.Message { State = 2, Mode = 0, Choice = 0 })), Is.True);
        }

        [Test]
        public void IdentifiesTitleAndOpeningMaps()
        {
            Assert.That(SelfTestProgress.IsTitleOrOpeningMap(0x17), Is.True);
            Assert.That(SelfTestProgress.IsTitleOrOpeningMap(0x15c), Is.True);
            Assert.That(SelfTestProgress.IsTitleOrOpeningMap(0x15d), Is.True);
            Assert.That(SelfTestProgress.IsTitleOrOpeningMap(70), Is.False);
            Assert.That(SelfTestProgress.IsTitleOrOpeningMap(267), Is.False);
        }

        [Test]
        public void SavePhaseAllowsClassicCacheOnly()
        {
            Assert.That(SaveTest.HasUnexpectedDataEntries(System.Array.Empty<string>()), Is.False);
            Assert.That(SaveTest.HasUnexpectedDataEntries(new[] { "/tmp/.scratch/run/data/classic" }), Is.False);
            Assert.That(SaveTest.HasUnexpectedDataEntries(new[] { "/tmp/.scratch/run/data/classic/" }), Is.False);
            Assert.That(SaveTest.HasUnexpectedDataEntries(new[] { "/tmp/.scratch/run/data/classic", "/tmp/.scratch/run/data/.save-selftest" }), Is.True);
            Assert.That(SaveTest.HasUnexpectedDataEntries(new[] { "/tmp/.scratch/run/data/documents" }), Is.True);
            Assert.That(SaveTest.HasUnexpectedDataEntries(new[] { "/tmp/.scratch/run/data/settings.json" }), Is.True);
        }
    }
}