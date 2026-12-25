// FFXU (lane B572, airship-map-fixes): the owner's reports of 2026-12-20 16:31 on the airship's destination screen.
// (1) The game's own route marks (the yellow ball trail and the red arrow) still showed under our Glass and Minimal
// board: they are held out of the frame while the board holds the game's screen, and kept under "The game's".
// (2) Keys typed into the bug report's box moved the list and picked places under it: every FFXU screen that reads the
// keyboard or a pad for itself goes through one gate in FfxuKeys, which refuses while a text field has the keys or the
// bug report box is up; the game's own input is already held by the box's capture.
// (3) An end of the course off screen (the ship or the place, after the view's hop) hid the whole course: it is drawn
// clipped at the screen's edge with an arrow and the end's name there.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Runtime;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.AirshipMapLooks;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class AirshipFixesB572Tests
    {
        [TearDown]
        public void TearDown()
        {
            GameModelHolds.ClearForTest();
            FfxuKeys.TextFocusOverrideForTest = null;
            FfxuKeys.BugReportUpOverrideForTest = null;
        }

        // ---- (1) the game's route marks ---------------------------------------------------------------------------

        [Test]
        public void AHeldModelIsHiddenUntilItsLastOwnerLetsGo()
        {
            var a = new object();
            var b = new object();
            Assert.That(GameModelHolds.Any, Is.False);
            Assert.That(GameModelHolds.Hidden("f110"), Is.False);

            GameModelHolds.Set(a, true, new[] { "f110", "f176" });
            Assert.That(GameModelHolds.Any, Is.True);
            Assert.That(GameModelHolds.Hidden("f110"), Is.True);
            Assert.That(GameModelHolds.Hidden("f176"), Is.True);
            Assert.That(GameModelHolds.Hidden("f172"), Is.False, "a model nobody holds still draws");
            Assert.That(GameModelHolds.Hidden(null), Is.False);
            Assert.That(GameModelHolds.Hidden(""), Is.False);

            GameModelHolds.Set(b, true, new[] { "f110" });
            GameModelHolds.Set(a, false, null);
            Assert.That(GameModelHolds.Hidden("f110"), Is.True, "b still holds f110");
            Assert.That(GameModelHolds.Hidden("f176"), Is.False, "a let f176 go and nobody else holds it");

            GameModelHolds.Set(b, true, Array.Empty<string>());
            Assert.That(GameModelHolds.Any, Is.False, "an empty hold is no hold");
            Assert.That(GameModelHolds.Hidden("f110"), Is.False);
        }

        [Test]
        public void ANewHoldFromTheSameOwnerReplacesItsOldOne()
        {
            var a = new object();
            GameModelHolds.Set(a, true, new[] { "f110" });
            GameModelHolds.Set(a, true, new[] { "f176" });
            Assert.That(GameModelHolds.Hidden("f110"), Is.False);
            Assert.That(GameModelHolds.Hidden("f176"), Is.True);
        }

        [Test]
        public void TheBoardHoldsTheBallTrailAndTheArrowButNotTheShip()
        {
            var marks = AirshipMapBoardHost.RouteMarkModels;
            Assert.That(marks, Does.Contain("f110"), "the yellow ball trail (17 actors on the NavMap)");
            Assert.That(marks, Does.Contain(AirshipMapArrowProbe.ArrowModel), "the red route arrow");
            Assert.That(AirshipMapArrowProbe.ArrowModel, Is.EqualTo("f176"));
            Assert.That(marks, Does.Not.Contain("f172"), "the airship is not a route mark");
        }

        [Test]
        public void TheMarksAreHiddenUnderGlassAndMinimalAndKeptUnderTheGames()
        {
            // "The game's" look runs the board flow Off: the game's own screen, its own marks
            Assert.That(AirshipMapBoardHost.RouteMarksHidden(BoardPhase.Off), Is.False);
            foreach (BoardPhase phase in Enum.GetValues(typeof(BoardPhase)))
            {
                if (phase == BoardPhase.Off) continue;
                Assert.That(AirshipMapBoardHost.RouteMarksHidden(phase), Is.True, phase.ToString());
            }
            // the rule is the board's own hold of the game's screen, not a second one beside it
            foreach (BoardPhase phase in Enum.GetValues(typeof(BoardPhase)))
                Assert.That(AirshipMapBoardHost.RouteMarksHidden(phase), Is.EqualTo(AirshipMapBoardHost.HoldsGameUi(phase)));
        }

        // ---- (2) the screen key gate ------------------------------------------------------------------------------

        [Test]
        public void TheScreenGateRefusesWhileATextFieldHasTheKeysOrTheBugReportIsUp()
        {
            Assert.That(FfxuKeys.ScreenInputFree(false, false), Is.True);
            Assert.That(FfxuKeys.ScreenInputFree(true, false), Is.False, "a focused text field");
            Assert.That(FfxuKeys.ScreenInputFree(false, true), Is.False, "the bug report box (a cutscene's too)");
            Assert.That(FfxuKeys.ScreenInputFree(true, true), Is.False);

            FfxuKeys.TextFocusOverrideForTest = () => false;
            FfxuKeys.BugReportUpOverrideForTest = () => false;
            Assert.That(FfxuKeys.ScreenInputFree(), Is.True);

            FfxuKeys.TextFocusOverrideForTest = () => true;
            Assert.That(FfxuKeys.ScreenInputFree(), Is.False);
            Assert.That(FfxuKeys.ScreenKeyboard(), Is.Null, "no keyboard for a screen while a text field has the keys");
            Assert.That(FfxuKeys.ScreenPad(), Is.Null);

            FfxuKeys.TextFocusOverrideForTest = () => false;
            FfxuKeys.BugReportUpOverrideForTest = () => true;
            Assert.That(FfxuKeys.ScreenInputFree(), Is.False);
            Assert.That(FfxuKeys.ScreenKeyboard(), Is.Null, "no keyboard for a screen while the bug report is up");
            Assert.That(FfxuKeys.ScreenPad(), Is.Null);
        }

        [Test]
        public void TheGamesOwnInputIsHeldWhileTheBugReportCapturesTheHost()
        {
            // The bug report box captures the host while it is up (BugReports.Begin: host.Capture(this, true)); in a
            // cutscene or event the game's player input is refused all the same, and FFXU's own taps (a skip) go on.
            var (player, taps) = GameInput.Gates(focused: true, captured: true, pcCaptured: false, holdAll: false, ffxuInput: false);
            Assert.That(player, Is.False, "no key typed into the box reaches the game");
            Assert.That(taps, Is.True);
            Assert.That(GameInput.Gates(true, false, false, false, false).Player, Is.True, "with the box shut the keys go through");
        }

        [Test]
        public void TheAirshipScreenReadsItsKeysThroughTheGate()
        {
            string src = File.ReadAllText(Path.Combine(RuntimeDir, "AirshipMap", "Look", "AirshipUiScreen.cs"));
            string body = MethodBody(src, "private void ReadInput(float now)");
            Assert.That(body, Does.Contain("FfxuKeys.ScreenKeyboard()"));
            Assert.That(body, Does.Contain("FfxuKeys.ScreenPad()"));
            Assert.That(body, Does.Contain("FfxuKeys.ScreenInputFree()"), "the mouse waits for the gate too");
            Assert.That(body, Does.Not.Contain("Keyboard.current"));
            Assert.That(body, Does.Not.Contain("Gamepad.current"));
            // Lane B572 (4b): Confirm and Back come from the player's bindings, not a list of their own
            Assert.That(body, Does.Contain("GameInput.ConfirmPressedThisFrame()"));
            Assert.That(body, Does.Contain("GameInput.CancelPressedThisFrame()"));
            Assert.That(body, Does.Not.Contain("cKey"), "C is the game's Confirm by default, read through the bindings");
            Assert.That(body, Does.Not.Contain("buttonSouth"));
            Assert.That(body, Does.Not.Contain("buttonEast"));
        }

        /// <summary>
        /// The census: every Runtime file that still reads <c>Keyboard.current</c> or <c>Gamepad.current</c> itself, and
        /// why it is not a screen that should go through the gate. A new screen reading the devices straight fails here:
        /// read them through <see cref="FfxuKeys.ScreenKeyboard"/> / <see cref="FfxuKeys.ScreenPad"/>, or add it with
        /// its reason.
        /// </summary>
        private static readonly Dictionary<string, string> DirectReaders = new Dictionary<string, string>
        {
            // the gate and the game's input feed themselves
            ["FfxuKeys.cs"] = "the gate; FFXU's hotkeys (HotkeysFree: focus, capture, text focus)",
            ["GameInput.cs"] = "the game's own input feed (Gates: the bug report's capture holds it)",
            ["GameHost.cs"] = "focus-key detection",
            ["BackgroundPower.cs"] = "activity detection only (any key wakes the frame rate)",
            ["Modding/ModRuntime.cs"] = "mods' bound keys (HotkeysFree)",
            // text-field owners read their own keys
            ["Debug/BugReports.cs"] = "the bug report box itself",
            ["Modding/ModTextFields.cs"] = "a mod window's text field: which keys were down before it had them (the gate gives it none)",
            ["UI/NameEntryView.cs"] = "name entry owns its text field (and stands down under the bug report)",
            ["UI/Ui.cs"] = "save screen (BugReports.Active / host capture), save rename's text field, button glyphs",
            // gated by the host capture, HotkeysFree or their own BugReports.Active check
            ["Cameras/CameraModes.cs"] = "own cameras (HotkeysFree)",
            ["UI/PauseView.cs"] = "the Esc menu (BugReports.Active, its own capture)",
            ["UI/Cloister/CloisterView.cs"] = "HotkeysFree",
            ["UI/OptionsPanel.cs"] = "F11 through FullscreenKeyReady (HotkeysFree)",
            ["UI/SkipTutorialButton.cs"] = "PadPressedFree (HotkeysFree)",
            ["UI/Battle/BattleCameraBar.cs"] = "PadPressedFree (HotkeysFree)",
            ["Media/MovieView.cs"] = "PadMovieSkipPressed (HotkeysFree)",
            ["Map/MapView.cs"] = "BugReports.Active",
            ["Operations/OperationsMenu.cs"] = "BugReports.Active",
            ["FpsOverlay.cs"] = "PressedFree (HotkeysFree)",
            // developer tools: each checks BugReports.Active or captures the input while up
            ["Debug/AtelView/AtelView.cs"] = "developer tool (BugReports.Active)",
            ["Debug/Editors/GameEditorWindow.cs"] = "developer tool (BugReports.Active, its own typing check)",
            ["Debug/FrameTelemetryView.cs"] = "developer tool (suppressed under the bug report)",
            ["Debug/Launcher/DebugLauncher.cs"] = "developer tool (BugReports.Active)",
            ["Debug/RoomGraph/RoomGraphView.cs"] = "developer tool (BugReports.Active)",
            ["Debug/StateOverlay.cs"] = "developer tool (BugReports.Active)",
            ["Debug/TestHelper/TestHelper.cs"] = "developer tool (BugReports.Active)",
        };

        [Test]
        public void EveryScreenThatReadsTheDevicesItselfIsListedWithItsReason()
        {
            var found = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in Directory.EnumerateFiles(RuntimeDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(RuntimeDir.Length + 1).Replace('\\', '/');
                string file = Path.GetFileName(path);
                if (rel.StartsWith("SelfTests/", StringComparison.Ordinal) || file.EndsWith("SelfTest.cs", StringComparison.Ordinal))
                    continue; // self-tests drive the devices on purpose
                foreach (string line in File.ReadLines(path))
                {
                    string code = line.Contains("//") ? line.Substring(0, line.IndexOf("//", StringComparison.Ordinal)) : line;
                    if (code.Contains("Keyboard.current") || code.Contains("Gamepad.current")) { found.Add(rel); break; }
                }
            }
            var unlisted = found.Where(f => !DirectReaders.ContainsKey(f)).ToList();
            Assert.That(unlisted, Is.Empty,
                "read the devices through FfxuKeys.ScreenKeyboard()/ScreenPad(), or list the file with its reason: "
                + string.Join(", ", unlisted));
            var stale = DirectReaders.Keys.Where(f => !found.Contains(f)).ToList();
            Assert.That(stale, Is.Empty, "listed but no longer a direct reader: " + string.Join(", ", stale));
            TestContext.Out.WriteLine($"direct readers: {found.Count} (all listed)");
        }

        private static string RuntimeDir => Path.Combine(Application.dataPath, "FFXU", "Runtime");

        /// <summary>The text of a method from its declaration line to its closing brace (brace counting).</summary>
        private static string MethodBody(string src, string declaration)
        {
            int at = src.IndexOf(declaration, StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), declaration);
            int open = src.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}' && --depth == 0) return src.Substring(open, i - open + 1);
            }
            return src.Substring(open);
        }

        // ---- (3) the course to an end off screen ------------------------------------------------------------------

        private static readonly Rect Screen1080 = new Rect(12f, 12f, 1920f - 24f, 1080f - 24f);

        [Test]
        public void TheCourseIsDrawnWhenEitherEndIsOutOfSight()
        {
            // catches: the old rule (both ends in sight or nothing) that hid the course for a far place or ship
            var ship = new Vector2(900f, 500f);
            var place = new Vector2(3400f, -800f);
            Assert.That(AirshipUiCourse.Wanted(true, true, true, false, ship, place, 78f), Is.True, "place off screen");
            Assert.That(AirshipUiCourse.Wanted(true, true, false, true, place, ship, 78f), Is.True, "ship off screen");
            Assert.That(AirshipUiCourse.Wanted(true, true, false, false, place, -place, 78f), Is.True, "both off");
            Assert.That(AirshipUiCourse.Wanted(true, true, true, true, ship, ship + Vector2.one, 78f), Is.False,
                "both in sight and on top of each other: no room for a line");
            Assert.That(AirshipUiCourse.Wanted(true, true, true, true, ship, ship + new Vector2(300f, 0f), 78f), Is.True);
            Assert.That(AirshipUiCourse.Wanted(false, true, false, true, ship, place, 78f), Is.False, "no ship found");
            Assert.That(AirshipUiCourse.Wanted(true, false, true, false, ship, place, 78f), Is.False, "behind the camera");
        }

        [Test]
        public void ACourseToAPlaceOffScreenStopsAtTheEdgeItLeavesBy()
        {
            var a = new Vector2(900f, 600f);
            var b = new Vector2(4200f, 600f);
            var c = AirshipUiCourse.Control(a, b, AirshipUiCourse.Bow);
            Assert.That(AirshipUiCourse.Clip(a, c, b, Screen1080, out float t0, out float t1), Is.True);
            Assert.That(t0, Is.EqualTo(0f), "the ship's end is on screen and keeps its own point");
            Assert.That(t1, Is.GreaterThan(0f).And.LessThan(1f));
            Vector2 edge = AirshipUiCourse.At(a, c, b, t1);
            Assert.That(Screen1080.Contains(edge), Is.True);
            float toEdge = Mathf.Min(Mathf.Min(edge.x - Screen1080.xMin, Screen1080.xMax - edge.x),
                Mathf.Min(edge.y - Screen1080.yMin, Screen1080.yMax - edge.y));
            Assert.That(toEdge, Is.LessThan(0.5f), "the clipped end sits on the screen's edge, not short of it");
            Assert.That(Screen1080.Contains(AirshipUiCourse.At(a, c, b, Mathf.Min(1f, t1 + 0.002f))), Is.False);
        }

        [Test]
        public void ACourseWithBothEndsOffScreenStillShowsTheStretchThatCrossesIt()
        {
            // Besaid to Baaj with the view between them: both ends screens away, the course right across this one
            var a = new Vector2(-2500f, 540f);
            var b = new Vector2(4400f, 540f);
            var c = AirshipUiCourse.Control(a, b, AirshipUiCourse.Bow);
            Assert.That(AirshipUiCourse.Clip(a, c, b, Screen1080, out float t0, out float t1), Is.True);
            Assert.That(t0, Is.GreaterThan(0f));
            Assert.That(t1, Is.LessThan(1f));
            Assert.That(t1, Is.GreaterThan(t0));
            Vector2 p0 = AirshipUiCourse.At(a, c, b, t0), p1 = AirshipUiCourse.At(a, c, b, t1);
            Assert.That(p0.x, Is.LessThan(40f), "enters by the left edge");
            Assert.That(p1.x, Is.GreaterThan(1880f), "leaves by the right edge");
        }

        [Test]
        public void ACourseThatMissesTheScreenIsReportedAsSuch()
        {
            var a = new Vector2(-900f, -900f);
            var b = new Vector2(-200f, -1500f);
            var c = AirshipUiCourse.Control(a, b, AirshipUiCourse.Bow);
            Assert.That(AirshipUiCourse.Clip(a, c, b, Screen1080, out _, out _), Is.False);
            // the edge arrows then point from the middle toward each end, on the screen's edge
            Vector2 mid = Screen1080.center;
            Vector2 e = AirshipUiCourse.Exit(Screen1080, mid, a);
            Assert.That(Screen1080.Contains(e) || Mathf.Abs(e.x - Screen1080.xMin) < 0.01f || Mathf.Abs(e.y - Screen1080.yMin) < 0.01f,
                Is.True);
            Assert.That(Vector2.Dot((e - mid).normalized, (a - mid).normalized), Is.GreaterThan(0.999f));
            Assert.That(AirshipUiCourse.Exit(Screen1080, mid, mid + Vector2.one), Is.EqualTo(mid + Vector2.one),
                "a point on screen is its own exit");
        }

        [Test]
        public void TheScreenDrawsTheCourseToAnEdgeArrowAndNamesTheEnd()
        {
            // a source check: the course's pose no longer asks for both ends in sight, and the edge arrows carry names
            string src = File.ReadAllText(Path.Combine(RuntimeDir, "AirshipMap", "Look", "AirshipUiExtras.cs"));
            Assert.That(src, Does.Not.Contain("s.Clear && _retSeen"), "the old both-ends-in-sight rule");
            Assert.That(src, Does.Contain("AirshipUiCourse.Wanted("));
            Assert.That(src, Does.Contain("AirshipUiCourse.Clip("));
            Assert.That(src, Does.Contain("EdgeArrow("));
            Assert.That(src, Does.Contain("_edgePlace.text = Rows[row].Name"));
        }
        // ---- review of lane B572 ----------------------------------------------------------------------------------

        /// <summary>
        /// The screens the lane moved onto the gate also read keys through GameInput's shared helpers and FfxuKeys'
        /// one-argument readers, which read the devices inside. With the gate only at a screen's own reads, a key typed
        /// into the bug report's box still left the Aeons page (Cancel), confirmed in the Shop, paged the item list or
        /// toggled a mark; the helpers ask the gate now. The core's own airship view reads its mouse through it too.
        /// </summary>
        [Test]
        public void TheSharedKeyReadersAskTheScreenGateToo()
        {
            string gi = File.ReadAllText(Path.Combine(RuntimeDir, "GameInput.cs"));
            Assert.That(gi, Does.Contain("ConfirmPressedThisFrame() => FfxuKeys.ScreenInputFree() && ScanConfirm("));
            Assert.That(gi, Does.Contain("CancelPressedThisFrame() => FfxuKeys.ScreenInputFree() && ScanCancel("));
            Assert.That(MethodBody(gi, "internal static int ReadShoulderPress(bool withhold, bool includeHeld = false)"),
                Does.Contain("if (!FfxuKeys.ScreenInputFree()) return 0;"), "shoulder presses");
            Assert.That(MethodBody(gi, "internal static int ReadPagePress(bool withhold)"),
                Does.Contain("if (!FfxuKeys.ScreenInputFree()) return 0;"), "page presses");
            Assert.That(MethodBody(gi, "internal static UI.FieldMenu.MenuNavDirection ReadHeldDirection()"),
                Does.Contain("if (!FfxuKeys.ScreenInputFree()) return UI.FieldMenu.MenuNavDirection.None;"), "held keys");
            string keys = File.ReadAllText(Path.Combine(RuntimeDir, "FfxuKeys.cs"));
            Assert.That(keys, Does.Contain("internal static bool Pressed(FfxuAction a) => Pressed(ScreenKeyboard(), a);"));
            Assert.That(keys, Does.Contain("internal static bool Held(FfxuAction a) => Held(ScreenKeyboard(), a);"));
            string view = File.ReadAllText(Path.Combine(RuntimeDir, "AirshipMap", "AirshipMapView.cs"));
            Assert.That(MethodBody(view, "void ReadInput()"), Does.Contain("FfxuKeys.ScreenInputFree()"),
                "the core view's mouse waits for the gate too");
        }

        /// <summary>
        /// Review of item 3: the same clip at 4:3 and 21:9 (the lane's tests were 16:9 only). One end off, both ends
        /// off and the edge arrows all land on the screen's boundary, with finite values.
        /// </summary>
        [Test]
        public void TheCourseClipsOnTheScreenBoundaryAtFourThreeAndTwentyOneNine()
        {
            foreach (float aspect in new[] { 4f / 3f, 21f / 9f })
            {
                float w = 1080f * aspect;
                var screen = new Rect(12f, 12f, w - 24f, 1080f - 24f);

                // one end off screen, to the right
                var ship = new Vector2(w * 0.4f, 600f);
                var place = new Vector2(w * 2.2f, 600f);
                Vector2 c = AirshipUiCourse.Control(ship, place, AirshipUiCourse.Bow);
                Assert.That(AirshipUiCourse.Clip(ship, c, place, screen, out float t0, out float t1), Is.True,
                    $"{aspect:0.00}: one end off");
                Assert.That(t0, Is.EqualTo(0f), $"{aspect:0.00}: the ship's end keeps its own point");
                Assert.That(t1, Is.InRange(0.001f, 0.999f), $"{aspect:0.00}: the course stops before the far end");
                Vector2 edge = AirshipUiCourse.At(ship, c, place, t1);
                Assert.That(screen.Contains(edge), Is.True, $"{aspect:0.00}: inside the screen");
                AssertOnBoundary(screen, edge, "one end off");

                // both ends screens away: the course right across this screen. Its bow rises above the screen's top
                // from x = 230 to 1670: 4:3 (x to 1428) sees the first stretch leave over the top edge; 21:9 sees
                // the course come back and leave by the right edge (the last point on screen, not the first exit)
                var a = new Vector2(-2500f, 540f);
                var b = new Vector2(4400f, 540f);
                c = AirshipUiCourse.Control(a, b, AirshipUiCourse.Bow);
                Assert.That(AirshipUiCourse.Clip(a, c, b, screen, out t0, out t1), Is.True, $"{aspect:0.00}: both ends off");
                Assert.That(t0, Is.GreaterThan(0f).And.LessThan(1f));
                Assert.That(t1, Is.GreaterThan(t0).And.LessThan(1f));
                Vector2 p0 = AirshipUiCourse.At(a, c, b, t0), p1 = AirshipUiCourse.At(a, c, b, t1);
                Assert.That(p0.x - screen.xMin, Is.LessThan(0.5f), $"{aspect:0.00}: enters by the left edge ({p0})");
                if (aspect < 1.5f)
                {
                    Assert.That(p1.y - screen.yMin, Is.LessThan(0.5f), $"{aspect:0.00}: leaves over the top edge ({p1})");
                    Assert.That(p1.x, Is.InRange(200f, 260f), $"{aspect:0.00}: where the bow rises past the screen's top");
                }
                else
                {
                    Assert.That(screen.xMax - p1.x, Is.LessThan(0.5f), $"{aspect:0.00}: leaves by the right edge ({p1})");
                }
                AssertOnBoundary(screen, p0, "both ends off");
                AssertOnBoundary(screen, p1, "both ends off");

                // edge arrows: straight up lands over the middle on the top edge; a slant lands on a boundary
                Vector2 mid = screen.center;
                Vector2 up = AirshipUiCourse.Exit(screen, mid, mid + new Vector2(0f, -9000f));
                Assert.That(up.x, Is.EqualTo(mid.x).Within(0.01f), $"{aspect:0.00}: over the middle");
                Assert.That(up.y, Is.EqualTo(screen.yMin).Within(0.01f), $"{aspect:0.00}: on the top edge");
                AssertOnBoundary(screen, AirshipUiCourse.Exit(screen, mid, mid + new Vector2(9000f, -4000f)), "edge arrow");
                AssertOnBoundary(screen, AirshipUiCourse.Exit(screen, mid, mid + new Vector2(-9000f, 4000f)), "edge arrow");
            }
        }

        private static void AssertOnBoundary(Rect screen, Vector2 p, string what)
        {
            Assert.That(float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsInfinity(p.x) || float.IsInfinity(p.y), Is.False,
                what + ": finite");
            float toEdge = Mathf.Min(Mathf.Min(p.x - screen.xMin, screen.xMax - p.x), Mathf.Min(p.y - screen.yMin, screen.yMax - p.y));
            Assert.That(toEdge, Is.LessThan(0.5f), what + $": on the screen's boundary ({p})");
        }
    }
}
