#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests.EditMode
{
    public sealed class GameStoppedTests
    {
        [Test]
        public void CleanReason_StripsHostPrefixAndFirstLine()
        {
            Assert.AreEqual(
                "unported address 0x00638f50 (not in ffx.sym)",
                GameStoppedRules.CleanReason("native game stopped: unported address 0x00638f50 (not in ffx.sym)\nsecond line"));
            Assert.AreEqual("unknown reason", GameStoppedRules.CleanReason(""));
            Assert.AreEqual("unknown reason", GameStoppedRules.CleanReason(null));
            Assert.AreEqual(
                "The game stopped: unported address 0x00638f50",
                GameStoppedRules.FormatHeadline("native game stopped: unported address 0x00638f50"));
        }

        [Test]
        public void BuildRelaunchArgs_PreservesPersistentFlagsAndStripsOneShotFlags()
        {
            string[] current =
            {
                "/opt/ffxu/FFXUnity.x86_64",
                "--game-dir=/games/ffx",
                "--documents=/tmp/docs",
                "--look=classic",
                "--devsave=7",
                "--loadpack=/old/save",
                "--loadpack-book=classic",
                "--stop-game-at=3",
                "--selftest-game-stop",
                "--warp=257",
                "--assume-focus",
            };

            string[] loadArgs = GameStoppedRules.BuildRelaunchArgs(current, "/saves/slot1.bin", classicBook: true);
            CollectionAssert.Contains(loadArgs, "--game-dir=/games/ffx");
            CollectionAssert.Contains(loadArgs, "--documents=/tmp/docs");
            CollectionAssert.Contains(loadArgs, "--look=classic");
            CollectionAssert.Contains(loadArgs, "--assume-focus");
            CollectionAssert.Contains(loadArgs, "--loadpack=/saves/slot1.bin");
            CollectionAssert.Contains(loadArgs, "--loadpack-book=classic");
            CollectionAssert.DoesNotContain(loadArgs, "--devsave=7");
            CollectionAssert.DoesNotContain(loadArgs, "--stop-game-at=3");
            CollectionAssert.DoesNotContain(loadArgs, "--selftest-game-stop");
            CollectionAssert.DoesNotContain(loadArgs, "--skip-opening");

            string[] titleArgs = GameStoppedRules.BuildRelaunchArgs(current, null, classicBook: false);
            CollectionAssert.Contains(titleArgs, "--game-dir=/games/ffx");
            CollectionAssert.Contains(titleArgs, "--skip-opening");
            CollectionAssert.DoesNotContain(titleArgs, "--loadpack=/old/save");
            CollectionAssert.DoesNotContain(titleArgs, "--devsave=7");
        }

        [Test]
        public void BuildReport_IncludesHeadlineBuildAndDetails()
        {
            string report = GameStoppedRules.BuildReport("unported address 0x00638f50", "stack line", null, "build 121");
            StringAssert.Contains("The game stopped: unported address 0x00638f50", report);
            StringAssert.Contains("Build: build 121", report);
            StringAssert.Contains("stack line", report);
        }

        [Test]
        public void StoppedView_ShowsHeadlineActionsAndBothLooks()
        {
            var view = new GameStoppedView();
            Assert.IsFalse(view.Open);
            Assert.AreEqual(4, view.ButtonCount);

            view.ShowStopped("native game stopped: unported address 0x00638f50", "outcome: unported", classic: false);
            Assert.IsTrue(view.Open);
            Assert.IsFalse(view.IsClassic);
            Assert.AreEqual("The game stopped: unported address 0x00638f50", view.HeadlineText);
            Assert.IsTrue(view.ClassListContains("game-stopped-modern"));
            Assert.IsFalse(view.ClassListContains("game-stopped-classic"));

            view.SyncLook(true);
            Assert.IsTrue(view.IsClassic);
            Assert.IsTrue(view.ClassListContains("game-stopped-classic"));
            Assert.IsFalse(view.ClassListContains("game-stopped-modern"));

            view.Hide();
            Assert.IsFalse(view.Open);
        }

        [Test]
        public void StoppedView_KeyboardPadAndMouseInvokeAllFourActions()
        {
            var view = new GameStoppedView();
            var fired = new List<string>();
            view.LoadSaveRequested += () => fired.Add("load");
            view.ReturnToTitleRequested += () => fired.Add("title");
            view.CopyReportRequested += () => fired.Add("copy");
            view.QuitRequested += () => fired.Add("quit");

            view.ShowStopped("test stop", "details", classic: false);
            Assert.AreEqual(0, view.Cursor);

            // Confirm on index 0 -> Load a save
            view.HandleInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
            Assert.AreEqual(new[] { "load" }, fired);

            // Down + Confirm -> Return to title
            view.HandleInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
            Assert.AreEqual(1, view.Cursor);
            view.HandleInput(new PauseView.MenuKeys { Confirm = true, AnyKey = true });
            Assert.AreEqual(new[] { "load", "title" }, fired);

            // Pad Down + PlayStation flag -> updates help and moves to Copy report
            view.HandleInput(new PauseView.MenuKeys { Down = true, Pad = 2 }, playStation: true);
            Assert.AreEqual(2, view.Cursor);
            StringAssert.Contains("[×]", view.HelpText);
            view.HandleInput(new PauseView.MenuKeys { Confirm = true, Pad = 4096 }, playStation: true);
            Assert.AreEqual(new[] { "load", "title", "copy" }, fired);

            // Direct mouse click / Activate on Quit
            view.Activate(3);
            Assert.AreEqual(3, view.Cursor);
            Assert.AreEqual(new[] { "load", "title", "copy", "quit" }, fired);

            // Wrap around from 3 -> 0
            view.HandleInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
            Assert.AreEqual(0, view.Cursor);
            StringAssert.Contains("[Enter]", view.HelpText);

            // Status updates cleanly
            view.SetStatus("Report copied to clipboard.");
            Assert.AreEqual("Report copied to clipboard.", view.StatusText);
        }

        [Test]
        public void RelaunchEnvironment_IsTheLaunchNotTheProcessNow()
        {
            var atLaunch = new System.Collections.Hashtable { ["PATH"] = "/usr/bin", ["FFX_GAME_DIR"] = "/games/ffx" };
            string? before = Environment.GetEnvironmentVariable("FFXU_STOP_GAME_AT");
            try
            {
                // --stop-game-at made the host set this in the process: it must not reach the new player
                Environment.SetEnvironmentVariable("FFXU_STOP_GAME_AT", "5");
                var environment = GameStoppedRules.RelaunchEnvironment(atLaunch);
                Assert.IsFalse(environment.ContainsKey("FFXU_STOP_GAME_AT"), "the launch environment has no FFXU_STOP_GAME_AT");
                Assert.AreEqual("/usr/bin", environment["PATH"]);
                Assert.AreEqual("/games/ffx", environment["FFX_GAME_DIR"]);
            }
            finally
            {
                Environment.SetEnvironmentVariable("FFXU_STOP_GAME_AT", before);
            }
        }

        [Test]
        public void TryRelaunch_HandsTheLauncherTheLaunchEnvironment()
        {
            IDictionary? before = GameStoppedRules.LaunchEnvironment;
            string? beforeFlag = Environment.GetEnvironmentVariable("FFXU_STOP_GAME_AT");
            try
            {
                GameStoppedRules.LaunchEnvironment = new System.Collections.Hashtable { ["PATH"] = "/usr/bin" };
                Environment.SetEnvironmentVariable("FFXU_STOP_GAME_AT", "5");
                IDictionary<string, string?>? seen = null;
                var (ok, message) = GameStoppedRules.TryRelaunch(
                    new[] { "--skip-opening" },
                    (exe, args, environment) =>
                    {
                        seen = environment;
                        return (true, "intercepted");
                    });
                Assert.IsTrue(ok, message);
                Assert.IsNotNull(seen);
                Assert.IsFalse(seen!.ContainsKey("FFXU_STOP_GAME_AT"), "the relaunch carries FFXU_STOP_GAME_AT");
                Assert.AreEqual("/usr/bin", seen["PATH"]);

                // Without a launch environment taken (the Editor): this process's, as before
                GameStoppedRules.LaunchEnvironment = null;
                GameStoppedRules.TryRelaunch(new[] { "--skip-opening" }, (exe, args, environment) =>
                {
                    seen = environment;
                    return (true, "intercepted");
                });
                Assert.IsNotNull(seen);
                Assert.AreEqual("5", seen!["FFXU_STOP_GAME_AT"]);
            }
            finally
            {
                GameStoppedRules.LaunchEnvironment = before;
                Environment.SetEnvironmentVariable("FFXU_STOP_GAME_AT", beforeFlag);
            }
        }

        [Test]
        public void BuildRelaunchArgs_NamesTheGameFolderWhenOnlyTheWelcomeDid()
        {
            // The relaunch skips the welcome (--skip-opening and --loadpack make a tool run): GameHost.Start boots
            // such a run only when a game folder is named
            string[] title = GameStoppedRules.BuildRelaunchArgs(new[] { "FFXUnity", "--language=en" }, null, false, "/games/ffx", null);
            StringAssert.Contains("--language=en", string.Join(" ", title));
            CollectionAssert.Contains(title, "--game-dir=/games/ffx");
            CollectionAssert.Contains(title, "--skip-opening");
            string[] load = GameStoppedRules.BuildRelaunchArgs(new[] { "FFXUnity" }, "/saves/slot1.bin", true, "/games/ffx", null);
            CollectionAssert.Contains(load, "--game-dir=/games/ffx");
            CollectionAssert.Contains(load, "--loadpack=/saves/slot1.bin");
            CollectionAssert.Contains(load, "--loadpack-book=classic");

            // Named by an argument or by the environment (every tools/test-box.sh (not published) run): nothing added, nothing repeated
            string[] byArg = GameStoppedRules.BuildRelaunchArgs(new[] { "FFXUnity", "--game-dir=/games/ffx" }, null, false, "/games/ffx", null);
            Assert.AreEqual(1, Count(byArg, "--game-dir="));
            string[] byEnvironment = GameStoppedRules.BuildRelaunchArgs(new[] { "FFXUnity" }, null, false, "/games/ffx", "/games/ffx");
            Assert.AreEqual(0, Count(byEnvironment, "--game-dir="));

            // No folder known (the game never started, a blank variable): none is made up
            Assert.AreEqual(0, Count(GameStoppedRules.BuildRelaunchArgs(new[] { "FFXUnity" }, null, false, null, " "), "--game-dir="));
        }

        private static int Count(string[] args, string prefix)
        {
            int n = 0;
            for (int i = 0; i < args.Length; i++)
                if (args[i].StartsWith(prefix, StringComparison.Ordinal)) n++;
            return n;
        }

        // lane B266: the owner's crash at 16:9 (2026-12-13), shortened here; the headline drew the whole chain
        private const string OwnerReason =
            "native game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos, an import) called from " +
            "op_rot_point_007ea9d0 (0x007ea9d0) <- op_circle_cross_007e6e50 (0x007e6e50) <- opus_camera_limit " +
            "(0x00817590) <- opu_camera (0x008157a0) <- Game_Main (0x0062ee50) <- WinMainCRTStartup (0x009493c1) " +
            "(eip 0x030003fc)";

        [Test]
        public void ShortHeadline_DropsTheCallerChainAndKeepsItInTheReport()
        {
            Assert.AreEqual("The game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos)",
                GameStoppedRules.ShortHeadline(OwnerReason));
            // a chain written only with arrows, and a reason with none
            Assert.AreEqual("a (1)", GameStoppedRules.ShortReason("a (1) <- b (2) <- c (3)"));
            Assert.AreEqual("stopped on purpose (--stop-game-at=3)",
                GameStoppedRules.ShortReason("native game stopped: stopped on purpose (--stop-game-at=3)"));
            // a long reason without a chain is cut to the limit, with an ellipsis
            string longReason = GameStoppedRules.ShortReason(new string('x', 300));
            Assert.AreEqual(GameStoppedRules.HeadlineReasonMax, longReason.Length);
            StringAssert.EndsWith("…", longReason);
            // the report still has every caller
            string report = GameStoppedRules.BuildReport(GameStoppedRules.CleanReason(OwnerReason), "details", null, "b");
            StringAssert.Contains("WinMainCRTStartup (0x009493c1)", report);
            StringAssert.Contains("op_rot_point_007ea9d0", report);
        }

        [Test]
        public void LayoutRule_FindsTheOwnersOverlapAndPassesAFittingLayout()
        {
            var screen = new Rect(0, 0, 1280, 720);
            var panel = new Rect(300, 40, 680, 640);
            // the owner's 16:9 picture: the actions ran past the panel and "Return to title" sat under the key hints
            Rect[] spilled =
            {
                new Rect(328, 560, 624, 44), new Rect(328, 610, 624, 44), new Rect(328, 660, 624, 44),
                new Rect(328, 710, 624, 44),
            };
            var bad = GameStoppedRules.LayoutProblems(screen, panel, new Rect(328, 64, 624, 470),
                new Rect(328, 540, 624, 8), spilled, new Rect(328, 0, 0, 0), new Rect(328, 618, 624, 30));
            Assert.That(bad, Has.Some.Contains("report box"), string.Join("\n", bad));
            Assert.That(bad, Has.Some.Contains("not wholly inside the panel"), string.Join("\n", bad));
            Assert.That(bad, Has.Some.Contains("overlaps key hints"), string.Join("\n", bad));

            Rect[] fitting =
            {
                new Rect(328, 400, 624, 44), new Rect(328, 450, 624, 44), new Rect(328, 500, 624, 44),
                new Rect(328, 550, 624, 44),
            };
            var good = GameStoppedRules.LayoutProblems(screen, panel, new Rect(328, 64, 624, 60),
                new Rect(328, 134, 624, 250), fitting, new Rect(328, 600, 624, 22), new Rect(328, 630, 624, 30));
            Assert.That(good, Is.Empty, string.Join("\n", good));

            // a panel taller than the screen is reported, and an empty status line is allowed
            var off = GameStoppedRules.LayoutProblems(screen, new Rect(300, -20, 680, 760), new Rect(328, 64, 624, 60),
                null, fitting, new Rect(0, 0, 0, 0), new Rect(328, 630, 624, 30));
            Assert.That(off, Has.Some.Contains("runs off the screen"), string.Join("\n", off));
            Assert.That(off, Has.None.Contains("status"), string.Join("\n", off));
        }

        [Test]
        public void StoppedView_ShowsTheShortHeadlineTheWholeReportAndCompactActions()
        {
            var view = new GameStoppedView();
            string report = GameStoppedRules.BuildReport(GameStoppedRules.CleanReason(OwnerReason), "outcome: x", null, "b");
            view.ShowStopped(OwnerReason, report, classic: false);
            Assert.AreEqual("The game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos)", view.HeadlineText);
            StringAssert.Contains("WinMainCRTStartup", view.DetailText);
            Assert.IsNotNull(view.Q<ScrollView>("game-stopped-detail-box"), "the report box scrolls");

            Assert.IsFalse(view.Compact);
            view.SetCompact(true);
            Assert.IsTrue(view.Compact);
            // in the two-by-two grid Left/Right move a column and Up/Down a row
            view.HandleInput(new PauseView.MenuKeys { Right = true, AnyKey = true });
            Assert.AreEqual(1, view.Cursor);
            view.HandleInput(new PauseView.MenuKeys { Left = true, AnyKey = true });
            Assert.AreEqual(0, view.Cursor);
            view.HandleInput(new PauseView.MenuKeys { Down = true, AnyKey = true });
            Assert.AreEqual(2, view.Cursor, "Down from Load a save is Copy report, under it");
            view.HandleInput(new PauseView.MenuKeys { Up = true, AnyKey = true });
            Assert.AreEqual(0, view.Cursor);
            view.ScrollReport(1f); // no layout in EditMode: must not throw
            view.SetCompact(false);
            Assert.IsFalse(view.Compact);
        }

        [Test]
        public void UiOrder_RegistersGameStoppedLayerAsFront()
        {
            Assert.IsTrue(UiOrder.FrontNames.Contains("game-stopped-layer"));
            Assert.AreEqual("Saving is unavailable: the game stopped.", GameStoppedRules.SaveRefusalMessage);
            Assert.AreEqual("The game stopped", GameStoppedRules.StoppedLabel);
        }
    }
}
