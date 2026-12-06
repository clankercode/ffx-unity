using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine.InputSystem;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B111 (pause-info): the Esc menu's place lines, a bug report's folder and files, and its key.</summary>
    public sealed class PauseInfoTests
    {
        // ---- the Esc menu's lines ----------------------------------------------------------------------------------------

        [Test]
        public void ARoomShowsItsAreaItsRoomTheMapAndTheCode()
        {
            var text = PauseInfo.Describe("Kilika - Pilgrimage Road", 65, "/map/klyt/klyt01/", true, false, 3723, "Last saved 3 min ago (quick save Q-12)");
            Assert.That(text.Place, Is.EqualTo("Kilika · Pilgrimage Road · map 65 `klyt01`"), "the first line: the place as the game names it, the map, the room's code");
            Assert.That(text.Info, Is.EqualTo("Play time 1:02:03 · Last saved 3 min ago (quick save Q-12)"), "the second: the play time, the last save");
            Assert.That(text.HasMap, Is.True, "a 3D room has a map");
            Assert.That(PauseInfo.Where("Kilika - Pilgrimage Road", 65, "/map/klyt/klyt01/"), Is.EqualTo("Kilika · Pilgrimage Road · map 65 `klyt01`"));
        }

        [Test]
        public void A2DRoomGetsTheTextOnly()
        {
            var text = PauseInfo.Describe("Besaid - Village", 3, "/2d/bsyd", false, false, 95, "Not saved yet in this session");
            Assert.That(text.Place, Is.EqualTo("Besaid · Village · map 3 `bsyd`"));
            Assert.That(text.Info, Is.EqualTo("Play time 01:35 · Not saved yet in this session"));
            Assert.That(text.HasMap, Is.False, "no map is drawn for a 2D room");
        }

        [Test]
        public void ABattleSaysSoAndKeepsTheRoomButDrawsNoMap()
        {
            var text = PauseInfo.Describe("Kilika - Pilgrimage Road", 65, "/map/klyt/klyt01/", true, true, -1, "");
            Assert.That(text.Place, Is.EqualTo("Battle · Kilika · Pilgrimage Road · map 65 `klyt01`"));
            Assert.That(text.Info, Is.Empty, "an unknown play time and no last save are left out");
            Assert.That(text.HasMap, Is.False);
            Assert.That(PauseInfo.Describe("", 65, "/map/klyt/klyt01/", true, true, 0, "").Place, Is.EqualTo("Battle · map 65 `klyt01`"));
            Assert.That(PauseInfo.Describe(null, -1, null, true, false, -1, "").Place, Is.Empty, "nothing before the game names a place");
            Assert.That(PauseInfo.Describe("", 7, null, true, false, -1, "").Place, Is.EqualTo("map 7"), "a map number stands alone without a name");
        }

        [Test]
        public void ThePlaceNameSplitsWhereTheImportToolSplitsIt()
        {
            Assert.That(PauseInfo.SplitPlace("Besaid - Valley"), Is.EqualTo(("Besaid", "Valley")));
            Assert.That(PauseInfo.SplitPlace("  キーリカ・参道 "), Is.EqualTo(("キーリカ", "参道")));
            Assert.That(PauseInfo.SplitPlace("Zanarkand: Ruins"), Is.EqualTo(("Zanarkand", "Ruins")));
            Assert.That(PauseInfo.SplitPlace("Besaid Island"), Is.EqualTo(("Besaid Island", "")));
            Assert.That(PauseInfo.SplitPlace(" - odd"), Is.EqualTo(("- odd", "")), "a separator at the start splits nothing");
            Assert.That(PauseInfo.PlaceName("Mi'ihen Highroad"), Is.EqualTo("Mi'ihen Highroad"));
            Assert.That(PauseInfo.RoomKey("/map/klyt/klyt01/"), Is.EqualTo("klyt01"));
            Assert.That(PauseInfo.RoomCode(4, null), Is.EqualTo("map 4"));
            Assert.That(PauseInfo.Clock(59), Is.EqualTo("00:59"));
            Assert.That(PauseInfo.Clock(3600), Is.EqualTo("1:00:00"));
            Assert.That(PauseInfo.Clock(24 * 3600), Is.EqualTo("24:00:00"), "24h exact must not drop the hours");
            Assert.That(PauseInfo.Clock(24 * 3600 + 312), Is.EqualTo("24:05:12"), "24h-25h must keep hours when TimeSpan.Hours is 0");
            Assert.That(PauseInfo.Clock(48 * 3600 + 5), Is.EqualTo("48:00:05"));
        }

        [Test]
        public void AReportSaysWhereItsPlaceLineComesFromAndKeepsTheRoomOfItsFrame()
        {
            Assert.That(PauseInfo.Detail("Kilika - Pilgrimage Road", "/map/klyt/klyt01/"),
                Is.EqualTo("the game's place name: \"Kilika - Pilgrimage Road\", level `/map/klyt/klyt01/`"));
            Assert.That(PauseInfo.Detail("", null), Is.EqualTo("the game gives this spot no name"));
            // filed while an event's jump was in flight in a cutscene's room: the game reached the next room before the name came
            var d = new BugReportData { Level = "/map/titl/titl02/", Map = 348 };
            d.PlaceName = PauseInfo.Where("Zanarkand", d.Map, d.Level);
            Assert.That(d.PlaceName, Is.EqualTo("Zanarkand · map 348 `titl02`"), "the key's frame's room, with the name read later");
            Assert.That(d.PlaceName, Does.Contain(PauseInfo.RoomCode(d.Map, d.Level)), "what the self-check of a filed report looks for");
        }

        // ---- a report's folder and files ---------------------------------------------------------------------------------

        private string _root = "";

        [SetUp]
        public void SetUp() => _root = Path.Combine(Path.GetTempPath(), "ffxu-report-" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        [Test]
        public void AReportGetsItsOwnFolderWithEveryFileFromAFakeGameState()
        {
            string save = Path.Combine(_root, "documents", "book", "ffx_003");
            Directory.CreateDirectory(Path.GetDirectoryName(save)!);
            File.WriteAllBytes(save, new byte[8] { 1, 2, 3, 4, 5, 6, 7, 8 });
            File.WriteAllText(save + ".json", "{}");
            var d = new BugReportData
            {
                Time = new DateTime(2026, 12, 6, 19, 12, 0), Text = "  The dock flickers when the camera turns.\n",
                Build = "069 (`a1b2c3d4`, dev)", Look = "Remastered", Mode = "the field (the player has control)",
                PlaceName = "Kilika · Pilgrimage Road · map 65 `klyt01`", PlaceDetail = "the game's place name: \"Kilika - Pilgrimage Road\"",
                Level = "/map/klyt/klyt01/", Leader = "Tidus at (1.0, 2.0, 3.0) in field space, facing 90.0°", Camera = "mode Third",
                Battle = "none", Speed = "1×", Snapshot = "== World ==\nMap: 65\n", QuickSave = "not made: the game allows no save here",
                LastSave = "ffx_003 in the classic book, written 5 min ago (a copy is in last-save/)",
                HasScreenshot = true, HasMap = true,
            };
            d.Settings.Add("UI scale 1.00, render scale 1.00");

            string folder = BugReportFiles.NewFolder(_root, d.Time, d.Level);
            Assert.That(folder, Is.EqualTo(Path.Combine(_root, "reports", "2026-12-06_1912_klyt01")));
            Directory.CreateDirectory(folder);
            Assert.That(BugReportFiles.NewFolder(_root, d.Time, "/map/klyt/klyt01/"), Is.EqualTo(Path.Combine(_root, "reports", "2026-12-06_1912_klyt01_2")),
                "a second report of the same minute gets its own folder");
            Assert.That(BugReportFiles.RoomKey("/2d/Some Room"), Is.EqualTo("someroom"));
            Assert.That(BugReportFiles.RoomKey("../../etc/passwd"), Is.EqualTo("passwd"));
            Assert.That(BugReportFiles.RoomKey("../../../.."), Is.EqualTo("room"));
            Assert.That(BugReportFiles.RoomKey(".."), Is.EqualTo("room"));
            string escaped = BugReportFiles.NewFolder(_root, d.Time, "../../../../outside");
            Assert.That(Path.GetFullPath(escaped), Does.StartWith(Path.GetFullPath(Path.Combine(_root, "reports")) + Path.DirectorySeparatorChar));
            var copies = new List<(string Subfolder, string Path)> { ("last-save", save), ("last-save", save + ".json"), ("last-save", save + ".png") };
            var shot = new byte[] { 137, 80, 78, 71, 13 };
            Assert.That(BugReportFiles.Write(folder, d, copies, shot, null, new byte[] { 137, 80, 78, 71 }), Is.Null);

            Assert.That(File.ReadAllBytes(Path.Combine(folder, "screenshot.png")), Is.EqualTo(shot), "the picture of the frame the box opened in");
            foreach (string file in new[] { "report.md", "snapshot.txt", "map.png", "last-save/ffx_003", "last-save/ffx_003.json" })
                Assert.That(File.Exists(Path.Combine(_root, "reports", "2026-12-06_1912_klyt01", file)), Is.True, file);
            Assert.That(File.Exists(save + ".png"), Is.False, "a copy of a file that is not there is left out, not made");
            Assert.That(File.ReadAllBytes(Path.Combine(folder, "last-save", "ffx_003")), Is.EqualTo(new byte[8] { 1, 2, 3, 4, 5, 6, 7, 8 }), "the same bytes");

            string md = File.ReadAllText(Path.Combine(folder, "report.md"));
            Assert.That(md, Does.StartWith("# FFXU bug report 2026-12-06 19:12\n\n- Place: Kilika · Pilgrimage Road · map 65 `klyt01`\n- Mode: the field"));
            Assert.That(md, Does.Contain("- Build: 069 (`a1b2c3d4`, dev)\n- Look: Remastered\n\n## What is wrong\n\nThe dock flickers when the camera turns.\n"));
            Assert.That(md, Does.Contain("- Leader: Tidus at (1.0, 2.0, 3.0) in field space, facing 90.0°"));
            Assert.That(md, Does.Contain("- Camera: mode Third\n- Battle: none\n- Game speed: 1×"));
            Assert.That(md, Does.Contain("## Settings that matter\n\n- UI scale 1.00, render scale 1.00"));
            Assert.That(md, Does.Contain("- Quick save: not made: the game allows no save here\n- Last save: ffx_003 in the classic book"));
            Assert.That(md, Does.Contain("`screenshot.png`"));
            Assert.That(md, Does.Contain("`last-save/ffx_003.json`"));

            string head = BugReportFiles.Header(md);
            Assert.That(head, Does.Contain("The dock flickers when the camera turns."), "the header carries the report's own text");
            Assert.That(head, Does.Not.Contain("## Where"), "and stops before the details");
            Assert.That(BugReportFiles.Shown(_root, folder), Is.EqualTo("reports/2026-12-06_1912_klyt01"));
        }

        [Test]
        public void WithoutSomeFilesTheReportSaysSoAndStillWritesItsOwn()
        {
            var d = new BugReportData { Time = new DateTime(2026, 12, 6, 23, 59, 0), Text = "" };
            string log = Path.Combine(_root, "Player.log");
            Directory.CreateDirectory(_root);
            File.WriteAllText(log, "first\nsecond\nthird\r\nfourth\n");
            string folder = BugReportFiles.NewFolder(_root, d.Time, "");
            Assert.That(Path.GetFileName(folder), Is.EqualTo("2026-12-06_2359_room"));
            Assert.That(BugReportFiles.Write(folder, d, new List<(string, string)>(), null, log, null), Is.Null);
            string md = File.ReadAllText(Path.Combine(folder, "report.md"));
            Assert.That(md, Does.Contain("(nothing was typed)"));
            Assert.That(md, Does.Contain("no screenshot: the player's capture of the frame did not arrive"));
            string tail = File.ReadAllText(Path.Combine(folder, "player-log-tail.txt"));
            Assert.That(tail, Is.EqualTo("first\nsecond\nthird\nfourth\n".Replace("\r\n", "\n")));
            Assert.That(BugReportFiles.Tail(log, 2, 64 * 1024), Is.EqualTo("third\nfourth\n"));
            Assert.That(BugReportFiles.Tail(Path.Combine(_root, "none.log"), 2, 10), Is.Null);
            Assert.That(File.Exists(Path.Combine(folder, "snapshot.txt")), Is.False);
            Assert.That(md, Does.Contain("no map picture: the room has no map, or its map was not in yet"), "the folder's list says why there is no map");

            // one warning logged over and over is said once, where it first came; the other lines keep their order
            var log2 = new StringBuilder();
            for (int i = 0; i < 120; i++) log2.Append("Light.shadowResolution is compatible only with the Built-In Render Pipeline.\n").Append("ffx: line ").Append(i).Append('\n');
            string once = BugReportFiles.Once(log2.ToString(), 6);
            Assert.That(once.Split('\n').Length, Is.EqualTo(121 + 1), "120 lines and the warning once, then the last newline");
            Assert.That(once, Does.StartWith("Light.shadowResolution is compatible only with the Built-In Render Pipeline. ... 119 more times\nffx: line 0\n"));
            Assert.That(once, Does.EndWith("ffx: line 119\n"));
            Assert.That(BugReportFiles.Once("a\nb\na\nb\na\n", 6), Is.EqualTo("a\nb\na\nb\na\n"), "a line that comes less often is left as it is");

            var battle = new BugReportData { Time = d.Time, MapMissing = "a battle has no room map" };
            string battleFolder = Path.Combine(_root, "battle");
            Assert.That(BugReportFiles.Write(battleFolder, battle, new List<(string, string)>(), null, null, null), Is.Null);
            Assert.That(File.ReadAllText(Path.Combine(battleFolder, "report.md")), Does.Contain("no map picture: a battle has no room map"));
        }

        // ---- the key and the build ---------------------------------------------------------------------------------------

        [Test]
        public void AReportSaysWhenItsScreenshotIsDarkAndADarkReadBackIsToldFromAPicture()
        {
            using var black = new NativeArray<byte>(64 * 64 * 4, Allocator.Temp);
            Assert.That(BugReports.Blank(black), Is.True, "nothing was read back");
            var night = new NativeArray<byte>(64 * 64 * 4, Allocator.Temp);
            try
            {
                for (int i = 0; i < night.Length; i += 4) { night[i] = 3; night[i + 1] = 3; night[i + 2] = 4; night[i + 3] = 255; }
                Assert.That(BugReports.Blank(night), Is.True, "a dark screen");
                for (int i = 0; i < night.Length; i++) night[i] = 40;
                Assert.That(BugReports.Blank(night), Is.False, "a picture");
            }
            finally { night.Dispose(); }

            var d = new BugReportData { Time = new DateTime(2026, 12, 6, 12, 0, 0), ScreenshotBlank = true };
            string folder = Path.Combine(_root, "dark");
            Assert.That(BugReportFiles.Write(folder, d, new List<(string, string)>(), new byte[] { 137, 80, 78, 71 }, null, null), Is.Null);
            string files = File.ReadAllText(Path.Combine(folder, "report.md"));
            Assert.That(files, Does.Contain("`screenshot.png`: all dark"));
            Assert.That(files, Does.Not.Contain("the game as it was in the frame"));
        }

        [Test]
        public void TheBugReportKeyIsAnsweredNotOpenedWhileTheGameHasNoPicture()
        {
            var s = new Snapshot();
            Assert.That(BugReports.NoPicture(s), Is.False, "a room that is in");
            foreach (var (level, mapChange, mapLoading, sceneLoading) in new[] { ("/map/bsil/bsil00/", true, false, false), ("/map/bsil/bsil00/", false, true, false),
                ("/map/bsil/bsil00/", false, false, true), ("/map/titl/titl02/", false, false, false) })
            {
                s.World.Level = level; s.World.MapChange = mapChange; s.World.MapLoading = mapLoading; s.World.SceneLoading = sceneLoading;
                Assert.That(BugReports.NoPicture(s), Is.True, $"{level} change {mapChange} loading {mapLoading} scene {sceneLoading}");
            }
            s.World.Level = "/2d/kami/kami01/";
            Assert.That(BugReports.NoPicture(s), Is.False, "a 2D room is a room");
        }

        [Test]
        public void TheBugReportKeyIsFree()
        {
            var prefs = new UserSettings();
            var info = FfxuKeys.Info(FfxuAction.BugReport);
            Assert.That(info.Default, Is.EqualTo(Key.Insert));
            Assert.That(FfxuKeys.KeyOf(prefs, FfxuAction.BugReport), Is.EqualTo(Key.Insert));
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.BugReport, Key.Insert), Is.Null, "no FFXU action, reserved key or game action holds Insert");
            Assert.That(FfxuKeys.Reserved(Key.Insert), Is.False);
            Assert.That(info.Withheld, Is.True, "the game never gets the key");
            Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, Key.Insert), Is.EqualTo("FFXU: Bug report"), "and nothing else may be bound onto it");
        }

        [Test]
        public void SnapshotDumpResetsLineBudgetPerSection()
        {
            var go = new UnityEngine.GameObject("overlay-test");
            try
            {
                var overlay = go.AddComponent<StateOverlay>();
                var s = new Snapshot();
                for (int i = 0; i < 40; i++) s.Actors.Add(new Actor { Id = (ushort)i, Model = "c001" });
                string dumped = overlay.DumpAll(s, 30);
                Assert.That(dumped, Does.Contain("== Actors =="));
                Assert.That(dumped, Does.Contain("… cut at 30 lines"), "an oversized section is capped at its own limit");
                Assert.That(dumped, Does.Contain("== FreeCamera =="), "later sections are still dumped after an earlier section hits the cap");
                int fc = dumped.IndexOf("== FreeCamera ==", StringComparison.Ordinal);
                Assert.That(dumped.Substring(fc), Does.Contain("Exists:"), "FreeCamera fields are present, not empty");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheBuildIsReadFromTheFileBesideThePlayer()
        {
            var build = BuildInfo.Parse("number 069\ncommit a1b2c3d4\ndirty yes\nplatform linux64\n");
            Assert.That(build, Is.EqualTo(("069", "a1b2c3d4", true)));
            Assert.That(BuildInfo.Parse("number dev\ncommit a1b2c3d4\ndirty no\n"), Is.EqualTo(("dev", "a1b2c3d4", false)));
            Assert.That(BuildInfo.Parse(null), Is.EqualTo(("", "", false)));
        }
    }
}
