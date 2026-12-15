using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Saves;
using FFXU.Runtime.Setup;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class LoadingScreenTests
    {
        private static RecentImport Row(long seq, string kind, string name, string state) =>
            new RecentImport { seq = seq, kind = kind, name = name, state = state };

        [Test]
        public void ListsSplitByStateNewestFirst()
        {
            var rows = new[] {
                Row(2, "map", "/map/bsil/bsil02/", "running"),
                Row(3, "map2d", "/map/bsil/bsil02/", "done"),
                Row(4, "chr", "w041", "done"),
                Row(5, "chr", "c001", "asked"),
                Row(6, "chr", "m334", "failed"),
            };
            var lists = LoadingList.Split(rows, 8, 8);
            Assert.That(lists.Loading.Select(r => r.seq), Is.EqualTo(new long[] { 2, 5 }), "in progress first, then the queue");
            Assert.That(lists.Loaded.Select(r => r.seq), Is.EqualTo(new long[] { 6, 4, 3 }));
            Assert.That((lists.MoreLoading, lists.MoreLoaded), Is.EqualTo((0, 0)));
        }

        [Test]
        public void TheQueueFollowsWhatIsInProgressInTheOrderItWillBeRead()
        {
            var rows = new[] {
                Row(1, "texture", "a", "done"), Row(2, "texture", "b", "running"),
                Row(3, "texture", "c", "asked"), Row(4, "texture", "d", "asked"), Row(5, "texture", "e", "asked"),
            };
            var lists = LoadingList.Split(rows, 3, 8);
            Assert.That(lists.Loading.Select(r => r.name), Is.EqualTo(new[] { "b", "c", "d" }));
            Assert.That(lists.MoreLoading, Is.EqualTo(1));
        }

        [Test]
        public void HundredsOfFilesKeepTheNewestAndCountTheRest()
        {
            var rows = Enumerable.Range(1, 300).Select(i => Row(i, "chr", $"m{i:000}", i % 3 == 0 ? "running" : "done")).ToArray();
            var lists = LoadingList.Split(rows, LoadingView.LoadingRoom, LoadingView.LoadedRoom);
            Assert.That(lists.Loading.Count, Is.EqualTo(LoadingView.LoadingRoom));
            Assert.That(lists.Loading[0].seq, Is.EqualTo(300));
            Assert.That(lists.MoreLoading, Is.EqualTo(100 - LoadingView.LoadingRoom));
            Assert.That(lists.Loaded.Count, Is.EqualTo(LoadingView.LoadedRoom));
            Assert.That(lists.MoreLoaded, Is.EqualTo(200 - LoadingView.LoadedRoom));
        }

        [Test]
        public void TheLoadLogListsAFileAskedAgainAnew()
        {
            var log = new LoadLog();
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "asked");
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "done");
            var scope = new WaitScope();
            scope.Begin(log.Rows);
            Assert.That(scope.Includes(log.Rows[0]), Is.False, "finished before the wait");
            log.Note("texture", "PS3Data/map/bsil/bsil06/tex/b.dds", "asked");
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "asked"); // shared with the next map
            Assert.That(log.Rows.Select(r => (r.seq, r.state)), Is.EqualTo(new[] { (2L, "asked"), (3L, "asked") }));
            Assert.That(log.Rows.All(scope.Includes), Is.True, "both asked this wait");
            Assert.That(log.Unfinished("texture", "PS3Data/map/bsil/bsil00/tex/a.dds"), Is.True);
            log.Note("texture", "PS3Data/map/bsil/bsil00/tex/a.dds", "done");
            Assert.That(log.Rows[1].Path, Is.EqualTo("map/bsil/bsil00/tex/a"));
            Assert.That(log.Rows[1].KindLabel, Is.EqualTo("texture"));
        }

        [Test]
        public void AWaitHoldsWhatWasUnfinishedWhenItBeganAndWhatCameAfterNotWhatFinishedBefore()
        {
            // a prefetch (seq 1) still importing, and room models (2, 3) that finished after it, before the wait
            var ring = new[] { Row(1, "map", "/map/bsil/bsil07/", "running"), Row(2, "chr", "c001", "done"), Row(3, "chr", "w041", "done") };
            var scope = new WaitScope();
            scope.Begin(ring);
            ring[0].state = "done"; // finishes during the wait, in place
            var later = Row(4, "map", "/map/bsil/bsil06/", "asked");
            Assert.That(ring.Concat(new[] { later }).Where(scope.Includes).Select(r => r.seq), Is.EqualTo(new long[] { 1, 4 }));
        }

        [Test]
        public void NewestFirstHoldsAcrossTheNativeImportsAndUnitysReads()
        {
            var native = new System.Collections.Generic.List<RecentImport> { Row(7, "map", "/map/bsil/bsil06/", "running") };
            var unity = new System.Collections.Generic.List<RecentImport>();
            var wait = new LoadingWait();
            wait.Begin(native, unity);
            Assert.That(wait.Rows(native, unity).Select(r => r.name), Is.EqualTo(new[] { "/map/bsil/bsil06/" }));
            // Unity reads two textures; then a weapon's native import ends, after them
            unity.Add(Row(1, "texture", "t1", "done"));
            unity.Add(Row(2, "texture", "t2", "done"));
            Assert.That(wait.Rows(native, unity).Select(r => r.name), Is.EqualTo(new[] { "/map/bsil/bsil06/", "t1", "t2" }));
            native.Add(Row(8, "chr", "w041", "done"));
            var lists = LoadingList.Split(wait.Rows(native, unity), 8, 8);
            Assert.That(lists.Loaded.Select(r => r.name), Is.EqualTo(new[] { "w041", "t2", "t1" }), "the newest change first, whatever its source");
            // Unity reads the map's model: listed once, at Unity's state
            unity.Add(Row(3, "map", "/map/bsil/bsil06/", "running"));
            Assert.That(wait.Rows(native, unity).Count(r => r.name == "/map/bsil/bsil06/"), Is.EqualTo(1));
            Assert.That(wait.Rows(native, unity).Last().seq, Is.EqualTo(3));
        }

        [TestCase("--map-shots=/tmp/x")]
        [TestCase("--look-shot=/tmp/x.png")]
        [TestCase("--battle-ui-shots=/tmp/x")]
        [TestCase("--map-bench=/tmp/x.json")]
        [TestCase("--selftest-firstrun")]
        public void PictureRunsNeverShowTheScreen(string flag) =>
            Assert.That(LoadingScreen.IsAutomated(new[] { "FFXUnity", flag }, 0), Is.True);

        [Test]
        public void PlayHasTheScreenAndDeveloperSavesDoNot()
        {
            Assert.That(LoadingScreen.IsAutomated(new[] { "FFXUnity", "--language=en" }, 0), Is.False);
            Assert.That(LoadingScreen.IsAutomated(new[] { "FFXUnity", "--devsave=7" }, 7), Is.True);
        }

        [TestCase(16f / 9, "SetupSeaStill")]
        [TestCase(4f / 3, "SetupSeaStill")]
        [TestCase(16f / 10, "SetupSeaStill")]
        [TestCase(2560f / 1080, "SetupSeaStillWide")]
        [TestCase(3440f / 1440, "SetupSeaStillWide")]
        [TestCase(32f / 9, "SetupSeaStillWide")]
        public void TheWelcomePicksTheStillNearestTheWindowsAspect(float aspect, string still) =>
            Assert.That(SetupSea.StillFor(aspect), Is.EqualTo(still));

        [Test]
        public void TheStillIsCroppedToTheWindowNeverStretched()
        {
            var narrower = SetupSea.Crop(16f / 9, 4f / 3); // a 4:3 window: the middle of the width, full height
            Assert.That(narrower.height, Is.EqualTo(1).Within(1e-6));
            Assert.That(narrower.width, Is.EqualTo(0.75f).Within(1e-6));
            Assert.That(narrower.x, Is.EqualTo(0.125f).Within(1e-6));
            var wider = SetupSea.Crop(840f / 360, 32f / 9); // wider than the still: the middle band, full width
            Assert.That(wider.width, Is.EqualTo(1).Within(1e-6));
            Assert.That(wider.height * (32f / 9), Is.EqualTo(840f / 360).Within(1e-4));
            Assert.That(wider.y + wider.height / 2, Is.EqualTo(0.5f).Within(1e-6));
            Assert.That(SetupSea.Crop(16f / 9, 16f / 9), Is.EqualTo(new UnityEngine.Rect(0, 0, 1, 1)));
        }

        [TestCase("map", "/map/bsil/bsil02/", "map", "map/bsil/bsil02")]
        [TestCase("map2d", "/map/kami/kami01/", "map layers", "map/kami/kami01")]
        [TestCase("chr", "w041", "weapon", "chr/w041")]
        [TestCase("chr", "c001", "character", "chr/c001")]
        [TestCase("chr", "f002", "object", "chr/f002")]
        [TestCase("chr-motions", "c001", "motion", "chr/c001")]
        public void RowsReadAsKindAndGamePath(string kind, string name, string label, string path)
        {
            var row = Row(1, kind, name, "running");
            Assert.That((row.KindLabel, row.Path), Is.EqualTo((label, path)));
        }

        private static Actor Actor(ushort slot, string model, short parent = -1) => new Actor { Slot = slot, Model = model, Parent = parent };

        [Test]
        public void ShowcaseRemembersWeaponsAndObjectsAndPrefersANamedHeldWeapon()
        {
            var memory = new ShowcaseMemory();
            var room = new[] { Actor(0, "c001"), Actor(1, "m334"), Actor(2, "f002"), Actor(3, "w041", 0), Actor(4, "w042", 1) };
            memory.Note(room, member => member == 0 ? "Brotherhood" : "");
            Assert.That(memory.Entries.Select(e => e.Model), Is.EquivalentTo(new[] { "f002", "w041", "w042" }), "people and monsters are not kept");
            Assert.That(memory.Pick(_ => true)!.Name, Is.EqualTo("Brotherhood"), "a named weapon first");
            Assert.That(memory.Pick(model => model != "w041")!.Model, Is.EqualTo("w042"), "then a weapon the library holds");
            Assert.That(memory.Pick(model => model == "f002")!.Model, Is.EqualTo("f002"), "then an object");
            Assert.That(memory.Pick(_ => false), Is.Null, "nothing held: the list alone");
            Assert.That(ShowcaseMemory.Owner(room[4], room), Is.EqualTo(-1), "bound to a monster: no name");
        }

        [Test]
        public void ShowcaseMemoryIsBoundedAndKeepsTheLatestSeen()
        {
            var memory = new ShowcaseMemory();
            for (int i = 0; i < ShowcaseMemory.Kept + 5; i++) memory.Note(new[] { Actor(0, $"f{i:000}") }, _ => "");
            Assert.That(memory.Entries.Count, Is.EqualTo(ShowcaseMemory.Kept));
            Assert.That(memory.Entries.Any(e => e.Model == "f000"), Is.False, "the oldest seen dropped off");
            Assert.That(memory.Pick(_ => true)!.Model, Is.EqualTo($"f{ShowcaseMemory.Kept + 4:000}"), "the latest seen first");
        }

        [Test]
        public void TheSpareSkipsTheModelAlreadyOnScreen()
        {
            var memory = new ShowcaseMemory();
            memory.Note(new[] { Actor(0, "w041", 1), Actor(1, "c002"), Actor(2, "f002") }, _ => "Brotherhood");
            Assert.That(memory.Pick(_ => true, "w041")!.Model, Is.EqualTo("f002"), "the next held model, not the one showing");
            Assert.That(memory.Pick(_ => true)!.Model, Is.EqualTo("w041"), "without a skip, the named weapon");
        }

        [Test]
        public void PickHeldIsPickOverWhatTheLibraryHolds()
        {
            // Lane B378: the loading screen asks every frame, so it hands the memory the library itself and not a
            // lambda over it (a closure on every call). The pick must be the lambda's.
            var memory = new ShowcaseMemory();
            memory.Note(new[] { Actor(0, "w041", 1), Actor(1, "c002"), Actor(2, "f002"), Actor(3, "w042", 1) }, _ => "Brotherhood");
            var held = new HashSet<string> { "w042", "f002" };
            // a library that is only its table of loaded models: nothing here asks the game for anything
            const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var library = (ClassicLibrary)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary));
            var assets = new Dictionary<(string, string), Task<ClassicLibrary.Asset?>>();
            foreach (string model in held)
                assets[("chr", model)] = Task.FromResult<ClassicLibrary.Asset?>(
                    (ClassicLibrary.Asset)FormatterServices.GetUninitializedObject(typeof(ClassicLibrary.Asset)));
            typeof(ClassicLibrary).GetField("_assets", fields)!.SetValue(library, assets);
            foreach (string? except in new string?[] { null, "w042", "f002" })
                Assert.That(memory.PickHeld(library, except), Is.SameAs(memory.Pick(held.Contains, except)),
                    "PickHeld against Pick, skipping " + (except ?? "nothing"));
        }

        [Test]
        public void ARoomWaitsOnlyForCharactersStillComing()
        {
            Assert.That(StateView3D.RevealNow(3, 3, 0, 0, false, false), Is.True, "every placed model is ready: show now");
            Assert.That(StateView3D.RevealNow(0, 0, 0, 0, false, false), Is.True, "nothing placed and the game is done: no slower than today");
            Assert.That(StateView3D.RevealNow(0, 0, 0, 0, true, false), Is.False, "the game is still placing characters: hold the cover");
            Assert.That(StateView3D.RevealNow(4, 2, 1, 1, false, false), Is.False, "one still coming: hold the cover");
            Assert.That(StateView3D.RevealNow(2, 1, 1, 0, false, false), Is.True, "a failed model is not waited on");
            Assert.That(StateView3D.RevealNow(4, 0, 0, 4, true, true), Is.True, "--no-hold shows at once");
        }

        [Test]
        public void BattleEndBackToTheSameFieldRoomNeverWaits()
        {
            const string field = "/map/bsil/bsil00/", arena = "/btlmap/bsil/bsil07_a/";
            var rule = new LoadingWaitRule();

            // Clean field remembered before battle.
            Assert.That(rule.ShouldWait(field, field, true, false, false, false, false), Is.False);
            Assert.That(rule.PreBattleField, Is.EqualTo(field));

            // Entering battle: cold arena import still waits while field is shown.
            Assert.That(rule.ShouldWait(field, arena, true, true, false, false, false), Is.True);
            Assert.That(rule.PreBattleField, Is.EqualTo(field));

            // In battle: arena drawn.
            Assert.That(rule.ShouldWait(arena, arena, true, true, false, false, false), Is.False);
            Assert.That(rule.PreBattleField, Is.EqualTo(field));

            // Battle ends, results screen opens, field restores behind results: never waits.
            Assert.That(rule.ShouldWait(arena, field, true, false, resultsCovering: true, false, false), Is.False,
                "results screen covers the field restore");

            // Even if results closed early (e.g. high speed) or there were no results (flee / cutscene in same room),
            // returning from the battle arena back to the same field room never waits.
            Assert.That(rule.ShouldWait(arena, field, true, false, resultsCovering: false, false, false), Is.False,
                "returning from battle to the same field room never waits");

            // Once the field is shown again, a subsequent real room change DOES wait.
            Assert.That(rule.ShouldWait(field, field, true, false, false, false, false), Is.False);
            Assert.That(rule.ShouldWait(field, "/map/bsvr/bsvr00/", true, false, false, false, false), Is.True,
                "a real room change after the battle still waits");
        }

        [Test]
        public void StoryBattleToDifferentRoomWaitsOnlyAfterResultsClose()
        {
            const string fieldA = "/map/bsil/bsil00/", fieldB = "/map/bsil/bsil02/", arena = "/btlmap/bsil/bsil07_a/";
            var rule = new LoadingWaitRule();
            rule.ShouldWait(fieldA, fieldA, true, false, false, false, false);
            rule.ShouldWait(arena, arena, true, true, false, false, false);

            // While results cover the screen, never show the loading screen on top of results.
            Assert.That(rule.ShouldWait(arena, fieldB, true, false, resultsCovering: true, false, false), Is.False);

            // Once results close (or if no results), moving to a DIFFERENT room IS a real room change.
            Assert.That(rule.ShouldWait(arena, fieldB, true, false, resultsCovering: false, false, false), Is.True);
        }

        [Test]
        public void BattleWithoutPriorFieldIsCoveredByResultsAndGameOverResetsFieldMemory()
        {
            const string arena = "/btlmap/bsil/bsil07_a/", field = "/map/bsil/bsil00/", title = "/map/titl/titl02/";
            var rule = new LoadingWaitRule();

            // Loaded straight into battle (no prior field seen): results screen still suppresses waiting.
            Assert.That(rule.ShouldWait(arena, arena, true, true, false, false, false), Is.False);
            Assert.That(rule.PreBattleField, Is.EqualTo(""));
            Assert.That(rule.ShouldWait(arena, field, true, false, resultsCovering: true, false, false), Is.False);
            Assert.That(rule.ShouldWait(arena, field, true, false, resultsCovering: false, false, false), Is.True,
                "a brand new field room not seen before battle still waits once results close");

            // Game over from a battle after field: title is a different room, and reaching title updates memory.
            rule.ShouldWait(field, field, true, false, false, false, false);
            rule.ShouldWait(arena, arena, true, true, false, false, false);
            Assert.That(rule.ShouldWait(arena, title, true, false, false, false, false), Is.True,
                "game over jumps to title, a different room");
            Assert.That(rule.ShouldWait(title, title, true, false, false, false, false), Is.False);
            Assert.That(rule.PreBattleField, Is.EqualTo(title));
        }

        [Test]
        public void ALongReturnToThePreBattleRoomStillShowsTheScreen()
        {
            const string field = "/map/bsil/bsil00/", arena = "/btlmap/bsil/bsil07_a/";
            var rule = new LoadingWaitRule();
            rule.ShouldWait(field, field, true, false, false, false, false, 0);
            rule.ShouldWait(arena, arena, true, true, false, false, false, 1);
            // the results cover the restore for as long as they are up, however long
            Assert.That(rule.ShouldWait(arena, field, true, false, true, false, false, 2), Is.False);
            Assert.That(rule.ShouldWait(arena, field, true, false, true, false, false, 9), Is.False);
            // closed: the grace counts from here, not from the room change
            Assert.That(rule.ShouldWait(arena, field, true, false, false, false, false, 10), Is.False);
            Assert.That(rule.ShouldWait(arena, field, true, false, false, false, false, 10 + LoadingWaitRule.ReturnGrace * 0.9),
                Is.False, "a short restore after the results close is let off");
            Assert.That(rule.ShouldWait(arena, field, true, false, false, false, false, 10 + LoadingWaitRule.ReturnGrace),
                Is.True, "a restore that runs on (a slow import, a room-load hold) is a wait: no frozen battle frame");
            // shown: the next return gets its own grace
            rule.ShouldWait(field, field, true, false, false, false, false, 12);
            rule.ShouldWait(arena, arena, true, true, false, false, false, 13);
            Assert.That(rule.ShouldWait(arena, field, true, false, false, false, false, 14), Is.False, "flee: no results");
        }

        [Test]
        public void RealRoomChangeSetupAndMovieGuardsStillHold()
        {
            const string a = "/map/bsil/bsil00/", b = "/map/bsvr/bsvr00/";
            var rule = new LoadingWaitRule();
            Assert.That(rule.ShouldWait(a, b, isMapLevel: true, false, false, false, false), Is.True);
            Assert.That(rule.ShouldWait(a, b, isMapLevel: false, false, false, false, false), Is.False);
            Assert.That(rule.ShouldWait(a, b, isMapLevel: true, false, false, setupCovering: true, false), Is.False);
            Assert.That(rule.ShouldWait(a, b, isMapLevel: true, false, false, false, movieCovering: true), Is.False);
        }

        [Test]
        public void GameStoppedClearsShownScreenAndAllHolds()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var go = new GameObject("LoadingScreen GameStopped test");
            var root = new VisualElement();
            try
            {
                var host = go.AddComponent<GameHost>();
                var screen = go.AddComponent<LoadingScreen>();

                typeof(GameHost).GetProperty(nameof(GameHost.Started))!.SetValue(host, true);
                host.View.SetStateForTest(null, new Snapshot { World = new World { Level = "/map/bsil/bsil02/" } }, 1f, 0);
                typeof(LoadingScreen).GetField("_off", flags)!.SetValue(screen, false);
                typeof(LoadingScreen).GetField("_view", flags)!.SetValue(screen, new LoadingView(root));

                // Show the screen via an active load cover leaving a battle/scene (holds capture, LoadCover, LoadDucked).
                LoadCover.Rule.Begin(10.0, immediate: true);
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: true, library: null, now: 10.0, deltaTime: 0.016f);

                Assert.That(screen.Shown, Is.True, "loading screen is shown before GameStopped");
                Assert.That(screen.Waiting, Is.True);
                Assert.That(screen.FullyShown, Is.True);
                Assert.That(screen.Alpha, Is.EqualTo(1f));
                Assert.That(host.Captured, Is.True, "shown loading screen captures host input");
                Assert.That(LoadCover.Rule.Active, Is.True);
                Assert.That(GameAudio.LoadDucked, Is.True);

                // Native game stops mid-load: the loading screen and every hold it owns must clear immediately.
                typeof(GameHost).GetProperty(nameof(GameHost.GameStopped))!.SetValue(host, true);
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: true, library: null, now: 10.1, deltaTime: 0.016f);

                Assert.That(screen.Shown, Is.False, "loading screen must clear on host.GameStopped");
                Assert.That(screen.Waiting, Is.False);
                Assert.That(screen.FullyShown, Is.False);
                Assert.That(screen.Alpha, Is.EqualTo(0f));
                Assert.That(host.Captured, Is.False, "host input capture must be released on GameStopped");
                Assert.That(LoadCover.Rule.Active, Is.False, "LoadCover must be cleared on GameStopped");
                Assert.That(LoadCover.Rule.DuckAudio, Is.False);
                Assert.That(GameAudio.LoadDucked, Is.False, "LoadDucked must be cleared on GameStopped");
                Assert.That(root[0].style.display.value, Is.EqualTo(DisplayStyle.None), "loading screen element is hidden");
            }
            finally
            {
                LoadCover.Fail();
                GameAudio.LoadDucked = false;
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void GameStoppedClearsPlainRoomChangeScreenWithoutLoadCover()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var go = new GameObject("LoadingScreen RoomChange GameStopped test");
            var root = new VisualElement();
            try
            {
                var host = go.AddComponent<GameHost>();
                var screen = go.AddComponent<LoadingScreen>();

                typeof(GameHost).GetProperty(nameof(GameHost.Started))!.SetValue(host, true);
                host.View.SetStateForTest(null, new Snapshot { World = new World { Level = "/map/bsil/bsil02/" } }, 1f, 0);
                typeof(LoadingScreen).GetField("_off", flags)!.SetValue(screen, false);
                typeof(LoadingScreen).GetField("_view", flags)!.SetValue(screen, new LoadingView(root));

                // Plain room change (no LoadCover): wait past Delay and Fade until the screen is fully shown.
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: false, library: null, now: 10.0, deltaTime: 0.016f);
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: false, library: null, now: 10.0 + LoadingView.Delay + 0.1, deltaTime: (float)LoadingView.Fade);

                Assert.That(screen.Shown, Is.True);
                Assert.That(screen.Waiting, Is.True);
                Assert.That(screen.FullyShown, Is.True);
                Assert.That(host.Captured, Is.True);

                typeof(GameHost).GetProperty(nameof(GameHost.GameStopped))!.SetValue(host, true);
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: false, library: null, now: 11.0, deltaTime: 0.016f);

                Assert.That(screen.Shown, Is.False);
                Assert.That(screen.Waiting, Is.False);
                Assert.That(screen.Alpha, Is.EqualTo(0f));
                Assert.That(host.Captured, Is.False);
                Assert.That(root[0].style.display.value, Is.EqualTo(DisplayStyle.None));
            }
            finally
            {
                LoadCover.Fail();
                GameAudio.LoadDucked = false;
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void StoppedHostClearsShownScreenAndCaptureHold()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var go = new GameObject("LoadingScreen StoppedHost test");
            var root = new VisualElement();
            try
            {
                var host = go.AddComponent<GameHost>();
                var screen = go.AddComponent<LoadingScreen>();

                typeof(GameHost).GetProperty(nameof(GameHost.Started))!.SetValue(host, true);
                host.View.SetStateForTest(null, new Snapshot { World = new World { Level = "/map/bsil/bsil02/" } }, 1f, 0);
                typeof(LoadingScreen).GetField("_off", flags)!.SetValue(screen, false);
                typeof(LoadingScreen).GetField("_view", flags)!.SetValue(screen, new LoadingView(root));

                LoadCover.Rule.Begin(20.0, immediate: true);
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: true, library: null, now: 20.0, deltaTime: 0.016f);
                Assert.That(screen.Shown, Is.True);
                Assert.That(host.Captured, Is.True);

                // Host stops (Started = false) while the loading screen is up: screen and capture hold must also clear.
                typeof(GameHost).GetProperty(nameof(GameHost.Started))!.SetValue(host, false);
                screen.Tick(host, hasWorld: true, mapLevel: "/map/bsil/bsil00/", loadHeld: true, library: null, now: 20.1, deltaTime: 0.016f);

                Assert.That(screen.Shown, Is.False);
                Assert.That(screen.Waiting, Is.False);
                Assert.That(screen.Alpha, Is.EqualTo(0f));
                Assert.That(host.Captured, Is.False);
                Assert.That(LoadCover.Rule.Active, Is.False);
                Assert.That(GameAudio.LoadDucked, Is.False);
                Assert.That(root[0].style.display.value, Is.EqualTo(DisplayStyle.None));
            }
            finally
            {
                LoadCover.Fail();
                GameAudio.LoadDucked = false;
                Object.DestroyImmediate(go);
            }
        }
    }
}
