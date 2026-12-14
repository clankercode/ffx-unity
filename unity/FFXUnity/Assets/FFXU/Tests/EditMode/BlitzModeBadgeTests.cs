// FFXU (lane B368, blitz-mode-badge): radar movement mode badge, Manual B camera-forward rim cue, and probe gate.
using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.SelfTests;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class BlitzModeBadgeTests
    {
        private static BlitzState ActiveState(byte movement, float cameraYaw = 0f, bool tutorial = false)
        {
            var s = new BlitzState();
            s.Flags = (ushort)(BlitzState.FlagActive | (tutorial ? BlitzState.FlagTutorial : 0));
            s.Movement = movement;
            s.CameraYaw = cameraYaw;
            return s;
        }

        [Test]
        public void ModeTextReturnsCachedLabelsForEachModeAndAllocatesNothing()
        {
            Assert.That(BlitzRadar.ModeText(BlitzState.MovementAuto), Is.EqualTo("Auto"));
            Assert.That(BlitzRadar.ModeText(BlitzState.MovementManualA), Is.EqualTo("Manual A"));
            Assert.That(BlitzRadar.ModeText(BlitzState.MovementManualB), Is.EqualTo("Manual B"));
            Assert.That(BlitzRadar.ModeText(3), Is.EqualTo(""));
            Assert.That(BlitzRadar.ModeText(255), Is.EqualTo(""));

            // Reference identity confirms cached static literals (no per-call string building)
            Assert.That(ReferenceEquals(BlitzRadar.ModeText(0), BlitzRadar.ModeText(0)), Is.True);
            Assert.That(ReferenceEquals(BlitzRadar.ModeText(1), BlitzRadar.ModeText(1)), Is.True);
            Assert.That(ReferenceEquals(BlitzRadar.ModeText(2), BlitzRadar.ModeText(2)), Is.True);

            // Warm up JIT then verify 0 bytes allocated across repeated lookups
            _ = BlitzRadar.ModeText(0);
            _ = BlitzRadar.ModeText(1);
            _ = BlitzRadar.ModeText(2);
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 300; i++)
                _ = BlitzRadar.ModeText((byte)(i % 4));
            long after = GC.GetAllocatedBytesForCurrentThread();
            Assert.That(after - before, Is.EqualTo(0L), "ModeText must allocate 0 bytes");
        }

        [Test]
        public void RadarModeLabelUpdatesPerModeAndHidesInTutorial()
        {
            var root = new VisualElement();
            var radar = new BlitzRadar(root);
            radar.State.Flags = BlitzState.FlagActive;

            radar.State.Movement = BlitzState.MovementAuto;
            radar.RefreshLabelsForTest();
            Assert.That(radar.ModeLabelShownForTest, Is.True);
            Assert.That(radar.ModeLabelTextForTest, Is.EqualTo("Auto"));

            radar.State.Movement = BlitzState.MovementManualA;
            radar.RefreshLabelsForTest();
            Assert.That(radar.ModeLabelShownForTest, Is.True);
            Assert.That(radar.ModeLabelTextForTest, Is.EqualTo("Manual A"));

            radar.State.Movement = BlitzState.MovementManualB;
            radar.RefreshLabelsForTest();
            Assert.That(radar.ModeLabelShownForTest, Is.True);
            Assert.That(radar.ModeLabelTextForTest, Is.EqualTo("Manual B"));

            // Tutorial does not track v215 Movement: hide the mode badge
            radar.State.Flags = BlitzState.FlagActive | BlitzState.FlagTutorial;
            radar.State.Movement = BlitzState.MovementManualB;
            radar.RefreshLabelsForTest();
            Assert.That(radar.ModeLabelShownForTest, Is.False);
            Assert.That(radar.ModeLabelTextForTest, Is.EqualTo(""));

            // Unknown mode value also hides the badge cleanly
            radar.State.Flags = BlitzState.FlagActive;
            radar.State.Movement = 99;
            radar.RefreshLabelsForTest();
            Assert.That(radar.ModeLabelShownForTest, Is.False);
            Assert.That(radar.ModeLabelTextForTest, Is.EqualTo(""));
        }

        [Test]
        public void ManualBCueIsShownOnlyInManualBWithValidCameraYaw()
        {
            Assert.That(BlitzRadar.ShowManualBCue(ActiveState(BlitzState.MovementAuto, 0.5f)), Is.False,
                "Auto must not show Manual B wedge");
            Assert.That(BlitzRadar.ShowManualBCue(ActiveState(BlitzState.MovementManualA, 0.5f)), Is.False,
                "Manual A must not show Manual B wedge");
            Assert.That(BlitzRadar.ShowManualBCue(ActiveState(BlitzState.MovementManualB, 0.5f)), Is.True,
                "Manual B with valid camera yaw must show wedge");
            Assert.That(BlitzRadar.ShowManualBCue(ActiveState(BlitzState.MovementManualB, float.NaN)), Is.False,
                "Manual B without a valid camera yaw must not show wedge");
            Assert.That(BlitzRadar.ShowManualBCue(ActiveState(BlitzState.MovementManualB, 0.5f, tutorial: true)), Is.False,
                "Tutorial must not show Manual B wedge");

            var inactive = ActiveState(BlitzState.MovementManualB, 0.5f);
            inactive.Flags = 0;
            Assert.That(BlitzRadar.ShowManualBCue(inactive), Is.False, "Inactive state must not show wedge");
            Assert.That(BlitzRadar.ShowManualBCue(null), Is.False);
        }

        [Test]
        public void ManualBForwardAngleMatchesUpSteeringDirectionForAnyCameraYawAndAttackAxis()
        {
            var attack1 = BlitzRadar.DefaultAttack; // (0, +1): +z left, +x up
            var swapped = new Vector2(0f, -1f);

            // Cardinal camera yaws with default attack (0, +1):
            // camYaw = 0 (+x) -> radar Up (-90 deg)
            Assert.That(Mathf.DeltaAngle(-90f, BlitzRadar.ManualBForwardAngle(0f, attack1) * Mathf.Rad2Deg),
                Is.EqualTo(0f).Within(0.01f), "camYaw 0 (+x) steers Up on radar (-90 deg)");
            // camYaw = +pi/2 (+z, opponents' goal) -> radar Left (180 deg)
            Assert.That(Mathf.DeltaAngle(180f, BlitzRadar.ManualBForwardAngle(Mathf.PI * 0.5f, attack1) * Mathf.Rad2Deg),
                Is.EqualTo(0f).Within(0.01f), "camYaw +pi/2 (+z) steers Left on radar (180 deg)");
            // camYaw = -pi/2 (-z, our goal) -> radar Right (0 deg)
            Assert.That(Mathf.DeltaAngle(0f, BlitzRadar.ManualBForwardAngle(-Mathf.PI * 0.5f, attack1) * Mathf.Rad2Deg),
                Is.EqualTo(0f).Within(0.01f), "camYaw -pi/2 (-z) steers Right on radar (0 deg)");
            // camYaw = pi (-x) -> radar Down (+90 deg)
            Assert.That(Mathf.DeltaAngle(90f, BlitzRadar.ManualBForwardAngle(Mathf.PI, attack1) * Mathf.Rad2Deg),
                Is.EqualTo(0f).Within(0.01f), "camYaw pi (-x) steers Down on radar (+90 deg)");

            // Owner report lchb08 camera: eye (142.1, -540.8, 371.3), target (52.9, -520.0, 448.9) -> yaw ~139.0 deg
            float ownerYaw = BlitzRadar.CameraFlatYaw(
                new Vector3(142.1f, -540.8f, 371.3f),
                new Vector3(52.9f, -520.0f, 448.9f));
            Assert.That(ownerYaw * Mathf.Rad2Deg, Is.EqualTo(139.0f).Within(0.15f));

            // For any camera yaw and either attack axis, pressing Up (stickDir = 0) sets chr.DIR = camYaw,
            // so ManualBForwardAngle must equal the radar screen angle of HeadingDirection(camYaw).
            float[] yaws = { ownerYaw, -135f * Mathf.Deg2Rad, -58.4f * Mathf.Deg2Rad, 13.7f * Mathf.Deg2Rad, 48.3f * Mathf.Deg2Rad };
            foreach (var attack in new[] { attack1, swapped })
            {
                foreach (float yaw in yaws)
                {
                    Vector2 swimGame = CameraMath.HeadingDirection(yaw);
                    Vector2 swimScreen = BlitzRadar.ScreenHeading(swimGame.x, swimGame.y, attack);
                    float expectedDeg = Mathf.Atan2(swimScreen.y, swimScreen.x) * Mathf.Rad2Deg;
                    float wedgeDeg = BlitzRadar.ManualBForwardAngle(yaw, attack) * Mathf.Rad2Deg;
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(expectedDeg, wedgeDeg)), Is.LessThan(0.01f),
                        $"attack=({attack.x},{attack.y}) camYaw={yaw * Mathf.Rad2Deg:F1}: wedge ({wedgeDeg:F2}) must match Up swim ({expectedDeg:F2})");
                }
            }

            // Degenerate / non-finite camera vectors yield NaN (cue stays hidden)
            Assert.That(float.IsNaN(BlitzRadar.CameraFlatYaw(new Vector3(10f, 0f, 20f), new Vector3(10f, 50f, 20f))), Is.True);
            Assert.That(float.IsNaN(BlitzRadar.ManualBForwardAngle(float.NaN, attack1)), Is.True);
            Assert.That(BlitzRadar.ManualBForwardDir(float.PositiveInfinity, attack1), Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void ManualBForwardAngleMatchesPoolBoundsMapDisplacementInBothAttackDirections()
        {
            var bounds = BlitzRadar.PoolBounds.WholePool();
            const float size = 380f;
            const float step = 40f;
            float[] yawsDeg = { 0f, 35f, 90f, 139.0f, 180f, -135f, -90f, -22.5f };
            Vector2[] attacks = { new Vector2(0f, 1f), new Vector2(0f, -1f) };

            foreach (var attack in attacks)
            {
                foreach (float deg in yawsDeg)
                {
                    float yaw = deg * Mathf.Deg2Rad;
                    // Pressing Up in Manual B swims along (cos(yaw), sin(yaw)) in game (x, z).
                    var p0 = bounds.Map(0f, 0f, size, attack);
                    var p1 = bounds.Map(Mathf.Cos(yaw) * step, Mathf.Sin(yaw) * step, size, attack);
                    var disp = p1 - p0;
                    float mappedDeg = Mathf.Atan2(disp.y, disp.x) * Mathf.Rad2Deg;
                    float wedgeDeg = BlitzRadar.ManualBForwardAngle(yaw, attack) * Mathf.Rad2Deg;
                    Assert.That(Mathf.Abs(Mathf.DeltaAngle(mappedDeg, wedgeDeg)), Is.LessThan(0.05f),
                        $"attack=({attack.x},{attack.y}) camYaw={deg:F1}: wedge ({wedgeDeg:F2}) != PoolBounds.Map step ({mappedDeg:F2})");
                }
            }
        }

        [Test]
        public void DecodeClearsStaleCameraYaw()
        {
            var s = new BlitzState();
            s.Flags = BlitzState.FlagActive;
            s.Movement = BlitzState.MovementManualB;
            s.CameraYaw = 1.25f;
            Assert.That(s.HasCameraYaw, Is.True);

            // Transition to halftime team menus (bltz0200, FlagSetUp): Decode succeeds without a live match camera.
            var buf = new byte[BlitzState.WireBytes];
            buf[0] = (byte)'F'; buf[1] = (byte)'X'; buf[2] = (byte)'B'; buf[3] = (byte)'Z';
            BitConverter.GetBytes(BlitzState.WireVersion).CopyTo(buf, 4);
            BitConverter.GetBytes((ushort)BlitzState.WireBytes).CopyTo(buf, 6);
            BitConverter.GetBytes(BlitzState.FlagSetUp).CopyTo(buf, 12);

            Assert.That(s.Decode(buf, BlitzState.WireBytes), Is.True);
            Assert.That(s.SetUp, Is.True);
            Assert.That(s.Active, Is.False);
            Assert.That(s.HasCameraYaw, Is.False, "Decode must not carry a stale CameraYaw from an earlier match");
        }

        [Test]
        public void ManualAProbeGateEnforcesTwoDegreeTolerance()
        {
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: true, errArrowVsExpected: 0f), Is.True);
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: true, errArrowVsExpected: 2.0f), Is.True);
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: true, errArrowVsExpected: -2.0f), Is.True);
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: true, errArrowVsExpected: 2.05f), Is.False);
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: true, errArrowVsExpected: -2.1f), Is.False);
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: false, errArrowVsExpected: 0f), Is.False);
            Assert.That(BlitzSelfTest.ManualAArrowWithinTolerance(hasArrow: true, errArrowVsExpected: float.NaN), Is.False);
        }

        [Test]
        public void ModeBadgeStyleIsReadableAt720pInBothLooks()
        {
            string ussPath = Path.Combine(Application.dataPath, "FFXU", "Runtime", "UI", "Resources", "ffxu.uss");
            string uss = File.ReadAllText(ussPath);

            string remastered = CssRuleBody(uss, @"(?<=^|\n)\.blitz-radar-mode\s*\{");
            string classic = CssRuleBody(uss, @"(?<=^|\n)\.blitz-radar-classic\s+\.blitz-radar-mode\s*\{");
            Assert.That(remastered, Is.Not.Null, "Missing .blitz-radar-mode rule in ffxu.uss");
            Assert.That(classic, Is.Not.Null, "Missing .blitz-radar-classic .blitz-radar-mode rule in ffxu.uss");

            // At 1280x720 (0.8x panel scale), 14px shrinks to ~11px; require >= 16px so it reads at a glance.
            float fontSize = CssPx(remastered, "font-size");
            Assert.That(fontSize, Is.GreaterThanOrEqualTo(16f),
                $"Mode badge font-size ({fontSize}px) is too small at 1280x720");

            // Both looks need an opaque-enough dark pill backing + bright foreground (>= 7:1 contrast even over white floor glow).
            var remFg = CssColor(remastered, "color");
            var remBg = CssColor(remastered, "background-color");
            Assert.That(remBg.a, Is.GreaterThanOrEqualTo(0.75f),
                "Remastered mode badge needs a dark pill background so bright pool floor glow cannot wash it out");
            Assert.That(ContrastOverWhite(remFg, remBg), Is.GreaterThanOrEqualTo(7.0),
                "Remastered mode badge contrast over bright background must be >= 7:1");

            var clsFg = CssColor(classic, "color");
            var clsBg = CssColor(classic, "background-color");
            Assert.That(clsBg.a, Is.GreaterThanOrEqualTo(0.75f),
                "Classic mode badge needs a dark pill background");
            Assert.That(ContrastOverWhite(clsFg, clsBg), Is.GreaterThanOrEqualTo(7.0),
                "Classic mode badge contrast over bright background must be >= 7:1");
            Assert.That(Regex.IsMatch(classic, @"border-radius\s*:\s*0\b"), Is.True,
                "Classic mode badge must keep square corners (border-radius: 0)");
        }

        private static string CssRuleBody(string uss, string selectorPattern)
        {
            var m = Regex.Match(uss, selectorPattern + @"([^}]*)\}");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static float CssPx(string body, string prop)
        {
            var m = Regex.Match(body, Regex.Escape(prop) + @"\s*:\s*([0-9.]+)px");
            Assert.That(m.Success, Is.True, $"Missing {prop} in rule: {body}");
            return float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        private static Color CssColor(string body, string prop)
        {
            var m = Regex.Match(body, @"(?<![-\w])" + Regex.Escape(prop) + @"\s*:\s*rgba?\(\s*([0-9.]+)\s*,\s*([0-9.]+)\s*,\s*([0-9.]+)(?:\s*,\s*([0-9.]+))?\s*\)");
            Assert.That(m.Success, Is.True, $"Missing {prop} in rule: {body}");
            float r = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 255f;
            float g = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) / 255f;
            float b = float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) / 255f;
            float a = m.Groups[4].Success ? float.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) : 1f;
            return new Color(r, g, b, a);
        }

        private static double RelativeLuminance(float r, float g, float b)
        {
            double Lin(float c) => c <= 0.04045f ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            return 0.2126 * Lin(r) + 0.7152 * Lin(g) + 0.0722 * Lin(b);
        }

        // Worst-case composite: pill over radar box (~0.6 alpha) over pure white floor glow -> conservatively composite pill directly over white.
        private static double ContrastOverWhite(Color fg, Color bg)
        {
            float br = bg.r * bg.a + (1f - bg.a);
            float bgc = bg.g * bg.a + (1f - bg.a);
            float bb = bg.b * bg.a + (1f - bg.a);
            double l1 = RelativeLuminance(fg.r, fg.g, fg.b);
            double l2 = RelativeLuminance(br, bgc, bb);
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }
    }
}
