// FFXU (lane B586, airship-glass-mouse): unit tests for wheel list scrolling + pointer highlight, game cursor
// sound gating (SE 1), non-overlapping label placement and slow rotation, shared PanelSortOrder and higher-panel
// click blocking, and 50% world-map idle globe rotation.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using FFXU.Runtime.AirshipMap;
using FFXU.Runtime.AirshipMapLooks;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    public sealed class AirshipGlassMouseB586Tests
    {
        [TearDown]
        public void TearDown()
        {
            AirshipUiScreen.HigherPanelHitOverrideForTest = null;
            AirshipUiScreen.ExternalCoversOverrideForTest = null;
            AirshipUiCursorSound.ResetForTest();
        }

        /// <summary>Ends a screen a test made, with the panel it made for itself. Outside play mode Unity never tells the
        /// screen it is destroyed (it was never awake), so destroying its object alone kept the whole panel for the run.</summary>
        internal static void Close(AirshipUiScreen screen)
        {
            var panel = screen.GetComponent<UIDocument>().panelSettings;
            UnityEngine.Object.DestroyImmediate(screen.gameObject);
            UnityEngine.Object.DestroyImmediate(panel);
        }

        // ---- 1. Wheel scrolls Top, selection follows pointer -------------------------------------------------------

        [Test]
        public void WheelChangesTopAndNotIndexExceptThroughRowUnderPointer()
        {
            var c = new AirshipUiCursor(24, 14);
            c.Hover(3);
            Assert.That(c.Index, Is.EqualTo(3));
            Assert.That(c.Top, Is.EqualTo(0));

            Assert.That(c.Wheel(2), Is.True);
            Assert.That(c.Top, Is.EqualTo(2), "wheel scrolls the list view");
            Assert.That(c.Index, Is.EqualTo(3), "wheel alone never moves Index");

            Assert.That(c.Wheel(-1), Is.True);
            Assert.That(c.Top, Is.EqualTo(1));
            Assert.That(c.Index, Is.EqualTo(3));

            // Pointer resting at visual slot 3 now sees row Top + 3 = 4
            Assert.That(c.Hover(c.Top + 3), Is.True);
            Assert.That(c.Index, Is.EqualTo(4), "selection updates through Hover to the row under the pointer");
            Assert.That(c.Top, Is.EqualTo(1));

            // Wheel stops cleanly at ends
            Assert.That(c.Wheel(-5), Is.True);
            Assert.That(c.Top, Is.EqualTo(0));
            Assert.That(c.Wheel(-1), Is.False);
            Assert.That(c.Wheel(100), Is.True);
            Assert.That(c.Top, Is.EqualTo(10));
            Assert.That(c.Wheel(1), Is.False);
        }

        [Test]
        public void ScreenWheelOverListHighlightsRowUnderPointerAndSmallMoveHoldsIt()
        {
            foreach (var take in new[] { AirshipUiTake.Glass, AirshipUiTake.Readout })
            {
                var screen = AirshipUiScreen.Create(take);
                try
                {
                    screen.ReadDevices = false;
                    float clock = 10f;
                    screen.Clock = () => clock;

                    // Pointer outside list: wheel scrolls Top, Index stays put.
                    screen.PointerMove(new Vector2(1200f, 500f));
                    int idxBefore = screen.Cursor.Index;
                    screen.Wheel(2);
                    Assert.That(screen.Cursor.Top, Is.EqualTo(2), take + ": Top scrolled");
                    Assert.That(screen.Cursor.Index, Is.EqualTo(idxBefore), take + ": Index unchanged when pointer is off list");

                    // Reset to top, hover visible row 3, then wheel down 2 notches.
                    screen.Wheel(-2);
                    Vector2 row3 = screen.RowCentre(3);
                    screen.PointerMove(row3 + new Vector2(0f, -20f));
                    screen.PointerMove(row3);
                    Assert.That(screen.Cursor.Index, Is.EqualTo(3), take + ": hovered row 3");
                    Assert.That(screen.Cursor.Top, Is.EqualTo(0));

                    screen.Wheel(2);
                    Assert.That(screen.Cursor.Top, Is.EqualTo(2), take + ": list scrolled down 2");
                    Assert.That(screen.Cursor.Index, Is.EqualTo(5), take + ": row now under pointer (3 + 2) is highlighted");

                    // A tiny mouse movement right after scrolling (even before smooth scroll finishes) must NOT reset to row 3.
                    screen.PointerMove(row3 + new Vector2(2f, 1f));
                    Assert.That(screen.Cursor.Index, Is.EqualTo(5), take + ": small mouse move keeps the scrolled-to row");
                }
                finally
                {
                    Close(screen);
                }
            }
        }

        // ---- 2. Cursor sound gate: one sound per row change, no burst ---------------------------------------------

        [Test]
        public void CursorSoundPlaysOncePerRowChangeAndNeverBurstsInOneFrame()
        {
            Assert.That(AirshipUiCursorSound.CursorSeId, Is.EqualTo(1), "matches FFX SndPlayClick(1) / B476 CURSOR_SE");

            var gate = new AirshipUiCursorSoundGate();
            gate.Snap(0);

            // Same row: silent.
            Assert.That(gate.ShouldPlay(0, frame: 10, now: 1.00f), Is.False, "no sound for unchanged row");

            // New row on a new frame: plays once.
            Assert.That(gate.ShouldPlay(1, frame: 11, now: 1.05f), Is.True, "row 0 -> 1 plays");

            // Fast wheel spin hitting another row on the SAME frame: suppressed.
            Assert.That(gate.ShouldPlay(2, frame: 11, now: 1.05f), Is.False, "at most one sound per frame");

            // Next frame, same row (2): silent (row 2 was already recorded).
            Assert.That(gate.ShouldPlay(2, frame: 12, now: 1.12f), Is.False, "unchanged row stays silent");

            // Next frame too soon (< MinInterval): burst suppressed.
            Assert.That(gate.ShouldPlay(3, frame: 12, now: 1.07f), Is.False, "sub-MinInterval burst suppressed");

            // Held-key repeat interval (85 ms >= MinInterval): plays cleanly on each step.
            Assert.That(gate.ShouldPlay(4, frame: 17, now: 1.05f + AirshipUiRepeat.Interval), Is.True,
                "normal repeat cadence plays");
            Assert.That(gate.ShouldPlay(5, frame: 22, now: 1.05f + 2f * AirshipUiRepeat.Interval), Is.True);
        }

        // ---- 3. Non-overlapping label placement & slow rotation ---------------------------------------------------

        [Test]
        public void LabelPlacementNeverOverlapsPanelsExternalWindowsMarksOrOtherLabels()
        {
            var screen = new Rect(12f, 12f, 1896f, 1056f);
            // Realistic obstacles: left list panel, bottom-right readout, top-right chip, plugin window and bug report.
            var fixedAvoid = new[]
            {
                new Rect(40f, 38f, 420f, 760f),       // destination list
                new Rect(1382f, 874f, 494f, 164f),    // readout card
                new Rect(1628f, 36f, 252f, 54f),      // look chip
                new Rect(1500f, 110f, 360f, 180f),    // plugin window (Monster Arena)
                new Rect(1420f, 730f, 440f, 120f),    // Completionist card
                new Rect(660f, 280f, 600f, 420f),     // bug report box
            };

            // 22 places across the open map, including a dense 10-place cluster in one 24x24 area where at most a
            // subset can fit at once so the rest rotate in turns across epochs.
            var points = new[]
            {
                // dense 10-place cluster (cannot all fit around one point simultaneously)
                new Vector2(880f, 150f), new Vector2(884f, 152f), new Vector2(888f, 154f),
                new Vector2(892f, 156f), new Vector2(896f, 158f), new Vector2(882f, 160f),
                new Vector2(886f, 162f), new Vector2(890f, 164f), new Vector2(894f, 166f),
                new Vector2(898f, 168f),
                // open places spread across the rest of Spira
                new Vector2(1150f, 160f), new Vector2(1290f, 220f), new Vector2(1380f, 340f),
                new Vector2(1320f, 480f), new Vector2(1350f, 520f), new Vector2(1310f, 560f),
                new Vector2(1280f, 600f), new Vector2(1250f, 640f),
                new Vector2(740f, 820f), new Vector2(880f, 860f), new Vector2(1020f, 880f),
                new Vector2(1160f, 760f),
            };
            var items = new LabelPlanItem[points.Length];
            for (int i = 0; i < points.Length; i++)
            {
                items[i] = new LabelPlanItem
                {
                    Clear = true,
                    At = points[i],
                    Size = new Vector2(148f, 32f),
                    Home = new LabelPose(45f + (i * 37) % 360, 56f, i % 2 == 0 ? 1 : -1),
                    CurrentPose = AirshipUiLabels.None,
                    Priority = 2,
                };
            }

            var planner = new AirshipUiLabelPlanner();
            var output = new LabelPlanOut[items.Length];
            var everShown = new bool[items.Length];
            int maxShownAtOnce = 0;

            for (int epoch = 0; epoch < 6; epoch++)
            {
                planner.Plan(items, items.Length, screen, fixedAvoid, fixedAvoid.Length, epoch, output);
                var placed = new List<(int idx, Rect plate)>();
                for (int i = 0; i < items.Length; i++)
                {
                    items[i].WasShown = output[i].WantShown;
                    items[i].CurrentPose = output[i].WantShown ? output[i].WantPose : AirshipUiLabels.None;
                    if (!output[i].WantShown) continue;
                    everShown[i] = true;
                    Rect plate = AirshipUiLabels.PoseOf(output[i].WantPose, items[i].Home).Plate(items[i].At, items[i].Size);
                    Assert.That(plate.xMin, Is.GreaterThanOrEqualTo(screen.xMin - 0.5f), $"epoch {epoch} item {i} inside left");
                    Assert.That(plate.yMin, Is.GreaterThanOrEqualTo(screen.yMin - 0.5f), $"epoch {epoch} item {i} inside top");
                    Assert.That(plate.xMax, Is.LessThanOrEqualTo(screen.xMax + 0.5f), $"epoch {epoch} item {i} inside right");
                    Assert.That(plate.yMax, Is.LessThanOrEqualTo(screen.yMax + 0.5f), $"epoch {epoch} item {i} inside bottom");
                    for (int f = 0; f < fixedAvoid.Length; f++)
                        Assert.That(plate.Overlaps(fixedAvoid[f]), Is.False,
                            $"epoch {epoch} item {i} plate {plate} overlaps fixed obstacle {f} {fixedAvoid[f]}");
                    for (int m = 0; m < items.Length; m++)
                    {
                        if (m == i) continue;
                        var markRect = new Rect(items[m].At.x - 10f, items[m].At.y - 10f, 20f, 20f);
                        Assert.That(plate.Overlaps(markRect), Is.False,
                            $"epoch {epoch} item {i} plate {plate} covers mark {m}");
                    }
                    foreach (var other in placed)
                        Assert.That(plate.Overlaps(other.plate), Is.False,
                            $"epoch {epoch} item {i} and item {other.idx} overlap");
                    placed.Add((i, plate));
                }
                maxShownAtOnce = Math.Max(maxShownAtOnce, placed.Count);
            }

            Assert.That(maxShownAtOnce, Is.GreaterThan(6), "shows many non-overlapping place labels at once");
            int totalRotated = 0;
            for (int i = 0; i < everShown.Length; i++) if (everShown[i]) totalRotated++;
            Assert.That(totalRotated, Is.GreaterThan(maxShownAtOnce),
                "crowded clusters rotate so more places get turns across epochs than fit in one frame");
        }

        [Test]
        public void CrowdedClusterRotatesFairlyWhileIsolatedPlaceStaysSteadyAndHoverWins()
        {
            var screen = new Rect(12f, 12f, 1896f, 1056f);
            // Narrow horizontal corridor [680..960, 495..555] (height 60 px: fits only ONE 140x32 plate with Margin=6),
            // plus wide open space on the right for an isolated mark at (1500, 500).
            var fixedAvoid = new[]
            {
                new Rect(0f, 0f, 680f, 1080f),
                new Rect(960f, 0f, 240f, 1080f),
                new Rect(680f, 0f, 280f, 495f),
                new Rect(680f, 555f, 280f, 525f),
            };
            var items = new[]
            {
                // Cluster of 2 competing for the exact same 60 px-tall corridor [680..960, 495..555]
                new LabelPlanItem { Clear = true, At = new Vector2(730f, 525f), Size = new Vector2(140f, 32f), Home = new LabelPose(0f, 44f, 1), CurrentPose = AirshipUiLabels.None, Priority = 2 },
                new LabelPlanItem { Clear = true, At = new Vector2(734f, 525f), Size = new Vector2(140f, 32f), Home = new LabelPose(0f, 44f, 1), CurrentPose = AirshipUiLabels.None, Priority = 2 },
                // Isolated mark with plenty of open space
                new LabelPlanItem { Clear = true, At = new Vector2(1500f, 500f), Size = new Vector2(140f, 32f), Home = new LabelPose(45f, 64f, 1), CurrentPose = AirshipUiLabels.None, Priority = 2 },
            };

            var planner = new AirshipUiLabelPlanner();
            var output = new LabelPlanOut[3];

            // Epoch 0: item 0 wins the cluster, item 1 is blocked, item 2 (isolated) is shown.
            planner.Plan(items, 3, screen, fixedAvoid, fixedAvoid.Length, epoch: 0, output);
            Assert.That(output[0].WantShown, Is.True, "epoch 0: cluster member 0 shown");
            Assert.That(output[1].WantShown, Is.False, "epoch 0: cluster member 1 blocked (no overlap)");
            Assert.That(output[2].WantShown, Is.True, "epoch 0: isolated place shown");

            // Epoch 1: blocked member 1 takes its turn, member 0 yields, isolated item 2 stays shown.
            for (int i = 0; i < 3; i++) { items[i].WasShown = output[i].WantShown; items[i].CurrentPose = output[i].WantPose; }
            planner.Plan(items, 3, screen, fixedAvoid, fixedAvoid.Length, epoch: 1, output);
            Assert.That(output[1].WantShown, Is.True, "epoch 1: blocked cluster member 1 gets its turn");
            Assert.That(output[0].WantShown, Is.False, "epoch 1: member 0 yields");
            Assert.That(output[2].WantShown, Is.True, "epoch 1: isolated place stays steady");

            // Hovering member 0 mid-epoch (Priority 0) immediately wins the slot back.
            items[0].Priority = 0;
            for (int i = 0; i < 3; i++) { items[i].WasShown = output[i].WantShown; items[i].CurrentPose = output[i].WantPose; }
            planner.Plan(items, 3, screen, fixedAvoid, fixedAvoid.Length, epoch: 1, output);
            Assert.That(output[0].WantShown, Is.True, "hovered mark immediately gets its name tag");
            Assert.That(output[1].WantShown, Is.False, "displaced neighbour yields so they never overlap");
        }

        // ---- 4. Shared PanelSortOrder & higher-panel click blocking -----------------------------------------------

        [Test]
        public void PanelSortOrderPlacesAirshipScreenBelowPluginWindowsBugReportAndFpsHud()
        {
            Assert.That(AirshipUiScreen.PanelOrder, Is.EqualTo(PanelSortOrder.AirshipScreen));
            Assert.That(PanelSortOrder.AirshipScreen, Is.LessThan(PanelSortOrder.ModPanels), "under ModPanels");
            Assert.That(PanelSortOrder.ModPanels, Is.LessThan(PanelSortOrder.GameUi), "ModPanels under GameUi");
            Assert.That(PanelSortOrder.AirshipScreen, Is.LessThan(PanelSortOrder.GameUi),
                "under ModWindows, toasts, Esc menu and bug report");
            Assert.That(PanelSortOrder.GameUi, Is.LessThan(PanelSortOrder.SkipTutorial));
            Assert.That(PanelSortOrder.SkipTutorial, Is.LessThan(PanelSortOrder.FpsHud));
            Assert.That(PanelSortOrder.FpsHud, Is.LessThan(PanelSortOrder.FpsOverlay));
            Assert.That(PanelSortOrder.FpsOverlay, Is.LessThan(PanelSortOrder.DevOverlay));
            Assert.That(PanelSortOrder.DevOverlay, Is.LessThan(PanelSortOrder.LoadingScreen));
            Assert.That(PanelSortOrder.LoadingScreen, Is.LessThan(PanelSortOrder.SetupFlow));
            Assert.That(PanelSortOrder.SetupFlow, Is.LessThan(PanelSortOrder.SavePagePreview));
        }

        [Test]
        public void EveryRuntimePanelUsesSharedPanelSortOrderInsteadOfMagicNumbers()
        {
            string runtimeDir = Path.Combine(Application.dataPath, "FFXU", "Runtime");
            var literal = new Regex(@"\bsortingOrder\s*=\s*-?\d+", RegexOptions.Compiled);
            var offenders = new List<string>();
            foreach (string path in Directory.EnumerateFiles(runtimeDir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = path.Substring(runtimeDir.Length + 1).Replace('\\', '/');
                string file = Path.GetFileName(path);
                if (rel.StartsWith("SelfTests/", StringComparison.Ordinal) || file.EndsWith("SelfTest.cs", StringComparison.Ordinal))
                    continue;
                string text = File.ReadAllText(path);
                if (literal.IsMatch(text)) offenders.Add(rel);
            }
            Assert.That(offenders, Is.Empty,
                "every runtime PanelSettings.sortingOrder must come from PanelSortOrder, not a literal: "
                + string.Join(", ", offenders));
        }

        [Test]
        public void PluginWindowOverListTakesClicksHoversAndWheel()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            try
            {
                screen.ReadDevices = false;
                Vector2 row4 = screen.RowCentre(4);
                bool backed = false;
                screen.BackedOut += () => backed = true;

                // Simulate a plugin window sitting over row4.
                AirshipUiScreen.HigherPanelHitOverrideForTest = _ => true;
                bool handled = screen.HandleMouseInput(row4, leftPressed: true, backPressed: true, scrollY: -120f);
                Assert.That(handled, Is.False, "higher panel claims the pointer");
                Assert.That(screen.Cursor.Index, Is.EqualTo(0), "list row under plugin window was not hovered/selected");
                Assert.That(screen.Cursor.Chosen, Is.EqualTo(-1), "click did not pass through plugin window");
                Assert.That(screen.Cursor.Top, Is.EqualTo(0), "wheel did not scroll list behind plugin window");
                Assert.That(backed, Is.False, "right/back click did not close screen behind plugin window");

                // Once the pointer leaves the plugin window, mouse input reaches the list again.
                AirshipUiScreen.HigherPanelHitOverrideForTest = _ => false;
                Assert.That(screen.HandleMouseInput(row4, leftPressed: false, backPressed: false, scrollY: -120f), Is.True);
                Assert.That(screen.Cursor.Top, Is.EqualTo(1), "wheel scrolls once unobstructed");
            }
            finally
            {
                Close(screen);
            }
        }

        // ---- 5. World map idle globe rotation slowed to 50% -------------------------------------------------------

        [Test]
        public void WorldMapOrbitSlowsToHalfSpeedBothWaysWithoutChangingHeightOrRadius()
        {
            Assert.That(AirshipUiCameraHop.OrbitSpeedScale, Is.EqualTo(0.5f).Within(1e-5f));

            var pivot = new Vector3(40f, 0f, -40f);
            float radius = 40.27f, height = 59.45f;

            foreach (float stepDeg in new[] { 1f, -1f })
            {
                bool hasLast = false;
                float lastYaw = 0f, counterYaw = 0f;
                float startAngle = 60f;
                Vector3 drawnPos = default;
                Quaternion drawnRot = default;

                for (int step = 0; step <= 40; step++)
                {
                    float a = startAngle + step * stepDeg;
                    float rad = a * Mathf.Deg2Rad;
                    var rawPos = new Vector3(pivot.x + Mathf.Sin(rad) * radius, height, pivot.z + Mathf.Cos(rad) * radius);
                    var rawRot = Quaternion.LookRotation(new Vector3(pivot.x, -5f, pivot.z) - rawPos, Vector3.up);
                    AirshipHopMath.StepSlowOrbit(rawPos, rawRot, pivot, AirshipUiCameraHop.OrbitSpeedScale, active: true,
                        ref hasLast, ref lastYaw, ref counterYaw, out drawnPos, out drawnRot);
                }

                float drawnAngle = Mathf.Atan2(drawnPos.x - pivot.x, drawnPos.z - pivot.z) * Mathf.Rad2Deg;
                float expectedAngle = startAngle + 40f * stepDeg * 0.5f;
                Assert.That(Mathf.DeltaAngle(expectedAngle, drawnAngle), Is.EqualTo(0f).Within(0.05f),
                    $"step {stepDeg}: 40 deg raw orbit must become 20 deg drawn orbit");
                Assert.That(drawnPos.y, Is.EqualTo(height).Within(1e-3f), "height unchanged");
                float drawnRadius = new Vector2(drawnPos.x - pivot.x, drawnPos.z - pivot.z).magnitude;
                Assert.That(drawnRadius, Is.EqualTo(radius).Within(1e-3f), "orbit radius unchanged");
                // Camera still aims directly at the orbit target (40, -5, -40).
                Vector3 toTarget = (new Vector3(pivot.x, -5f, pivot.z) - drawnPos).normalized;
                Assert.That(Vector3.Dot(drawnRot * Vector3.forward, toTarget), Is.GreaterThan(0.9999f),
                    "camera keeps looking straight at the globe centre");
            }
        }

        [Test]
        public void OrbitSlowCounterYawEasesBackToZeroAfterReleaseSoGameLookIsUntouched()
        {
            var go = new GameObject("TestAirshipHopOrbitRelease");
            try
            {
                var hop = go.AddComponent<AirshipUiCameraHop>();
                var pivot = new Vector3(40f, 0f, -40f);
                float radius = 40f, height = 59f;
                float now = 1f;
                hop.Advance(now);
                hop.SetOrbitSlow(true);

                Vector3 rawPos = default;
                Quaternion rawRot = Quaternion.identity;
                for (int step = 0; step <= 40; step++)
                {
                    now += 1f / 60f;
                    hop.Advance(now);
                    float rad = (20f + step * 1f) * Mathf.Deg2Rad;
                    rawPos = new Vector3(pivot.x + Mathf.Sin(rad) * radius, height, pivot.z + Mathf.Cos(rad) * radius);
                    rawRot = Quaternion.LookRotation(new Vector3(pivot.x, -5f, pivot.z) - rawPos, Vector3.up);
                    hop.ApplySlowOrbit(rawPos, rawRot, pivot, out _, out _);
                }

                Assert.That(Mathf.Abs(hop.OrbitCounterYaw), Is.GreaterThan(15f),
                    "accumulated ~20 deg counter-yaw while Glass/Minimal was open");

                // Same-frame look switch (Release followed immediately by SetOrbitSlow(true)) keeps counter-yaw continuous.
                float yawBeforeSwitch = hop.OrbitCounterYaw;
                hop.Release();
                hop.SetOrbitSlow(true);
                now += 1f / 60f;
                hop.Advance(now);
                Assert.That(hop.OrbitCounterYaw, Is.EqualTo(yawBeforeSwitch).Within(1e-3f),
                    "Glass <-> Minimal switch preserves orbit continuity");

                // Closing Glass/Minimal (Release without reopening) must ease counter-yaw back to 0 so the game's own
                // look and its 2D overlay arrows stay aligned with the 3D globe.
                hop.Release();
                for (int i = 0; i < 180; i++)
                {
                    now += 1f / 60f;
                    hop.Advance(now);
                }

                bool applied = hop.ApplySlowOrbit(rawPos, rawRot, pivot, out var drawnPos, out var drawnRot);
                Assert.That(hop.OrbitAtRest, Is.True, "orbit counter-yaw settles back to rest after Release");
                Assert.That(applied, Is.False, "once settled, game camera pose is untouched");
                Assert.That(Vector3.Distance(drawnPos, rawPos), Is.LessThan(1e-4f));
                Assert.That(Quaternion.Angle(drawnRot, rawRot), Is.LessThan(1e-3f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void ExternalCoverCollectionSkipsHiddenToastHostsAndClosedBugReportAndFindsVisibleOnes()
        {
            const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var owner = ScriptableObject.CreateInstance<PanelSettings>();
            try
            {
                var uiAsm = typeof(VisualElement).Assembly;
                var panelType = uiAsm.GetType("UnityEngine.UIElements.Panel")!;
                var panel = panelType.GetMethod("CreateEditorPanel", Any, null, new[] { typeof(ScriptableObject) }, null)!
                    .Invoke(null, new object[] { owner })!;
                var basePanelType = panel.GetType();
                var phaseType = uiAsm.GetType("UnityEngine.UIElements.VisualTreeUpdatePhase")!;
                var updater = basePanelType.GetField("m_VisualTreeUpdater", Any)!.GetValue(panel)!;
                var updatePhase = updater.GetType().GetMethod("UpdateVisualTreePhase", Any, null, new[] { phaseType }, null)!;
                var phaseStyles = Enum.Parse(phaseType, "Styles");
                var phaseLayout = Enum.Parse(phaseType, "Layout");
                var phaseTransform = Enum.Parse(phaseType, "TransformClip");
                var root = (VisualElement)basePanelType.GetProperty("visualTree", Any)!.GetValue(panel)!;
                root.style.width = 1280f;
                root.style.height = 720f;

                void StepLayout()
                {
                    for (int i = 0; i < 3; i++)
                    {
                        updatePhase.Invoke(updater, new[] { phaseStyles });
                        updatePhase.Invoke(updater, new[] { phaseLayout });
                        updatePhase.Invoke(updater, new[] { phaseTransform });
                    }
                }

                // save-notice-safe with a full-width transparent look-toast-host whose toast box is translated off-screen
                var noticeLayer = new VisualElement { name = "save-notice-safe", pickingMode = PickingMode.Ignore };
                noticeLayer.style.position = Position.Absolute;
                noticeLayer.style.left = noticeLayer.style.top = noticeLayer.style.right = noticeLayer.style.bottom = 0f;
                var toastHost = new VisualElement { name = "look-toast-host", pickingMode = PickingMode.Ignore };
                toastHost.style.position = Position.Absolute;
                toastHost.style.left = 0f; toastHost.style.right = 0f; toastHost.style.top = 28f; toastHost.style.height = 36f;
                var toastBox = new VisualElement { name = "look-toast", pickingMode = PickingMode.Ignore };
                toastBox.style.width = 300f; toastBox.style.height = 36f;
                toastBox.style.backgroundColor = new Color(0.05f, 0.14f, 0.18f, 0.92f);
                toastBox.style.translate = new Translate(-100000f, 0f);
                toastHost.Add(toastBox);
                noticeLayer.Add(toastHost);
                root.Add(noticeLayer);

                // pc-report-layer translated off-screen when closed (OptionsPanel.Move)
                var reportLayer = new VisualElement { name = "pc-report-layer", pickingMode = PickingMode.Ignore };
                reportLayer.style.position = Position.Absolute;
                reportLayer.style.left = reportLayer.style.top = reportLayer.style.right = reportLayer.style.bottom = 0f;
                reportLayer.style.translate = new Translate(-100000f, 0f);
                var reportBox = new VisualElement { name = "pc-report", pickingMode = PickingMode.Position };
                reportBox.style.width = 540f; reportBox.style.height = 280f;
                reportBox.style.backgroundColor = new Color(0.08f, 0.2f, 0.26f, 0.96f);
                reportLayer.Add(reportBox);
                root.Add(reportLayer);

                // ui-safe -> pickup-feed (initially hidden)
                var uiSafe = new VisualElement { name = SafeArea.Name, pickingMode = PickingMode.Ignore };
                uiSafe.style.position = Position.Absolute;
                uiSafe.style.left = uiSafe.style.top = uiSafe.style.right = uiSafe.style.bottom = 0f;
                var pickupFeed = new VisualElement { name = "pickup-feed", pickingMode = PickingMode.Ignore };
                pickupFeed.style.position = Position.Absolute;
                pickupFeed.style.left = 440f; pickupFeed.style.top = 560f; pickupFeed.style.width = 400f; pickupFeed.style.height = 36f;
                pickupFeed.style.display = DisplayStyle.None;
                var pickupRow = new VisualElement { pickingMode = PickingMode.Ignore };
                pickupRow.style.width = 360f; pickupRow.style.height = 34f;
                pickupRow.style.backgroundColor = new Color(0.04f, 0.1f, 0.15f, 0.88f);
                pickupFeed.Add(pickupRow);
                uiSafe.Add(pickupFeed);
                root.Add(uiSafe);

                StepLayout();
                var covers = new List<Rect>(8);
                AirshipUiScreen.CollectExternalFrom(root, 1280f, 720f, 1.5f, 1.5f, covers);
                Assert.That(covers, Is.Empty,
                    "hidden look-toast-host, closed off-screen pc-report-layer and hidden pickup-feed must add 0 covers");

                // Show toast, bug report and pickup feed: all three tight boxes are collected in 1080p panel units.
                toastBox.style.translate = new Translate(0f, 0f);
                reportLayer.style.translate = new Translate(0f, 0f);
                pickupFeed.style.display = DisplayStyle.Flex;
                StepLayout();
                covers.Clear();
                AirshipUiScreen.CollectExternalFrom(root, 1280f, 720f, 1.5f, 1.5f, covers);
                Assert.That(covers.Count, Is.EqualTo(3), "visible toast, open bug report and active pickup toast collected");
                Assert.That(covers[0].width, Is.EqualTo(450f).Within(2f), "tight toast width (300 * 1.5), not full screen");
                Assert.That(covers[1].width, Is.EqualTo(810f).Within(2f), "tight bug report box width (540 * 1.5)");
                Assert.That(covers[2].width, Is.EqualTo(540f).Within(2f), "active pickup row width (360 * 1.5)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(owner);
            }
        }

        [Test]
        public void LabelFadeReversalResumesVisibilityAndNeverOverlapsMidSwap()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            try
            {
                screen.ReadDevices = false;
                float now = 10f;
                screen.Clock = () => now;
                var size = new Vector2(140f, 32f);
                // Place marks 0 and 1 at the same anchor so pose 0 (45 deg right) collides between them,
                // while pose 1 (135 deg left) is disjoint.
                screen.ConfigureMarkForLabelTest(0, new Vector2(900f, 500f), size);
                screen.ConfigureMarkForLabelTest(1, new Vector2(900f, 500f), size);

                // 1. Fade mark 0 in to full visibility at pose 0.
                screen.ApplyLabelPlanForTest(0, wantShown: true, wantPose: 0, priority: 2, hoverActive: false, now);
                screen.PoseForTest(now);
                // High-FPS re-plan 0.001s later (while LabelVis <= 0.02): must not stall/restart the fade-in.
                now += 0.001f;
                screen.ApplyLabelPlanForTest(0, wantShown: true, wantPose: 0, priority: 2, hoverActive: false, now);
                screen.PoseForTest(now);
                now += 0.50f;
                screen.PoseForTest(now);
                Assert.That(screen.MarkLabelOpacity(0), Is.EqualTo(1f).Within(1e-3f), "mark 0 reached full opacity");

                // 2. Start fading mark 0 out (e.g. brief hover elsewhere), then reverse mid-fade (> 0.02).
                screen.ApplyLabelPlanForTest(0, wantShown: false, wantPose: AirshipUiLabels.None, priority: 2, hoverActive: true, now);
                now += 0.03f;
                screen.PoseForTest(now);
                Assert.That(screen.MarkLabelOpacity(0), Is.GreaterThan(0.1f).And.LessThan(0.95f), "mark 0 is mid-fade-out");

                screen.ApplyLabelPlanForTest(0, wantShown: true, wantPose: 0, priority: 2, hoverActive: false, now);
                now += 0.50f;
                screen.PoseForTest(now);
                Assert.That(screen.MarkLabelOpacity(0), Is.EqualTo(1f).Within(1e-3f),
                    "reversing fade-out mid-flight must return mark 0 to opacity 1 (never stuck invisible)");

                // 3. Mark 0 swaps from pose 0 -> pose 1 while mark 1 tries to claim pose 0:
                // mark 1 must wait while mark 0 is still > 0.02 at pose 0 so the two never overlap mid-swap.
                screen.ApplyLabelPlanForTest(0, wantShown: true, wantPose: 1, priority: 2, hoverActive: false, now);
                screen.ApplyLabelPlanForTest(1, wantShown: true, wantPose: 0, priority: 2, hoverActive: false, now);
                now += 0.04f; // mark 0 still fading out at pose 0 (~0.8 opacity)
                screen.PoseForTest(now);
                Assert.That(screen.MarkLabelOpacity(0), Is.GreaterThan(0.2f), "mark 0 still visible at old pose 0");
                Assert.That(screen.MarkLabelOpacity(1), Is.LessThanOrEqualTo(0.02f),
                    "mark 1 must not fade in at pose 0 while mark 0 is still vacating pose 0");

                // Once mark 0 crosses midpoint (opacity 0 at old pose 0 -> switches to pose 1), mark 1 fades in cleanly.
                for (int i = 0; i < 60; i++)
                {
                    now += 1f / 60f;
                    screen.PoseForTest(now);
                }
                Assert.That(screen.MarkLabelOpacity(0), Is.EqualTo(1f).Within(1e-3f), "mark 0 settled at pose 1");
                Assert.That(screen.MarkLabelOpacity(1), Is.EqualTo(1f).Within(1e-3f), "mark 1 settled at pose 0");
            }
            finally
            {
                Close(screen);
            }
        }

        [Test]
        public void PlannerAndSoundGateHandleEmptyAndNonFiniteInputsSafely()
        {
            var planner = new AirshipUiLabelPlanner();
            var emptyIn = Array.Empty<LabelPlanItem>();
            var emptyOut = Array.Empty<LabelPlanOut>();
            var screen = new Rect(12f, 12f, 1896f, 1056f);
            Assert.That(planner.Plan(emptyIn, 0, screen, Array.Empty<Rect>(), 0, epoch: 0, emptyOut), Is.False);

            var items = new[]
            {
                new LabelPlanItem { Clear = true, At = new Vector2(float.NaN, 500f), Size = new Vector2(120f, 30f), Home = new LabelPose(45f, 52f, 1), CurrentPose = AirshipUiLabels.None, Priority = 2 },
                new LabelPlanItem { Clear = true, At = new Vector2(900f, 500f), Size = new Vector2(120f, 30f), Home = new LabelPose(45f, 52f, 1), CurrentPose = AirshipUiLabels.None, Priority = 2 },
            };
            var output = new LabelPlanOut[2];
            planner.Plan(items, 2, screen, Array.Empty<Rect>(), 0, epoch: 0, output);
            Assert.That(output[0].WantShown, Is.False, "NaN anchor is safely skipped");
            Assert.That(output[1].WantShown, Is.True, "valid sibling is still placed cleanly");

            var gate = new AirshipUiCursorSoundGate();
            gate.Snap(0);
            Assert.That(gate.ShouldPlay(1, frame: 5, now: float.NaN), Is.False, "NaN clock rejected");
            Assert.That(gate.ShouldPlay(1, frame: 6, now: float.PositiveInfinity), Is.False, "Infinity clock rejected");
            Assert.That(gate.ShouldPlay(1, frame: 7, now: 1.0f), Is.True, "valid move plays after rejected non-finite clocks");
        }

        [Test]
        public void EveryUniqueDestinationHasAMapMarkInBothGlassAndMinimal()
        {
            foreach (var take in new[] { AirshipUiTake.Glass, AirshipUiTake.Readout })
            {
                var screen = AirshipUiScreen.Create(take);
                try
                {
                    Assert.That(screen.MapMarkCount, Is.GreaterThan(screen.Places.Length),
                        take + ": story destinations also carry interactive marks and name tags");
                    for (int i = 0; i < screen.Rows.Length; i++)
                    {
                        if (!screen.Rows[i].HasUv) continue;
                        Assert.That(screen.MarkIndexOfRow(i), Is.GreaterThanOrEqualTo(0),
                            $"{take}: row {i} ({screen.Rows[i].Name}) has a map mark");
                    }
                }
                finally
                {
                    Close(screen);
                }
            }
        }
    }

    /// <summary>AMF-3: a list click during the scroll ease hits the name under the pointer, not the row scrolling in.</summary>
    public sealed class AirshipUiScrollClickTests
    {
        [Test]
        public void AClickDuringTheScrollEaseHitsTheDrawnRow()
        {
            var screen = AirshipUiScreen.Create(AirshipUiTake.Glass);
            try
            {
                screen.ReadDevices = false;
                float clock = 10f;
                screen.Clock = () => clock;
                Vector2 row3 = screen.RowCentre(3);
                screen.PointerMove(row3 + new Vector2(0f, -20f));
                screen.PointerMove(row3);
                Assert.That(screen.Cursor.Index, Is.EqualTo(3));

                screen.Wheel(2);
                Assert.That(screen.Cursor.Top, Is.EqualTo(2));
                Assert.That(screen.Cursor.Index, Is.EqualTo(5), "the wheel still highlights the row scrolling under the pointer");

                typeof(AirshipUiScreen).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(screen, null);
                clock += 0.01f;
                screen.Click(row3);
                Assert.That(screen.Cursor.Chosen, Is.EqualTo(3), "the click chooses the name still under the pointer");
                Assert.That(screen.Cursor.Index, Is.EqualTo(3));
            }
            finally
            {
                AirshipGlassMouseB586Tests.Close(screen);
            }
        }
    }
}
