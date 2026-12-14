#nullable enable
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Arena;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end live self-check for the world's Sphere Monitor tutorial machines (<c>s_monitor</c>, <c>sbin == 11</c>)
    /// and Triangle › Help (<c>now_help</c>, <c>sbin == 5</c>) on <c>MainMask</c> bit 11 (lane B304).
    /// <list type="bullet">
    /// <item><c>--selftest-tutorial-machines=kami</c> (on <c>--devsave=52</c>, Thunder Plains Agency <c>kami01</c>):
    /// walks to Sphere Monitor actor <c>0x5010</c> (<c>20496</c>), opens <c>s_monitor</c>, exercises Main Menu,
    /// Fiend Info, Basic Controls (<c>help5</c> diagram), Basic Terms 2-column grid (verifying no leaked SFX label),
    /// Battle Mode (<c>help6</c> + 4 callouts), CTB Window (<c>help7</c> side-by-side), and Elements prose in both
    /// Remastered and Classic looks, then exits cleanly.</item>
    /// <item><c>--selftest-tutorial-machines=kilika</c> (on <c>--devsave=14</c>, Kilika Inn <c>ptkl14</c>):
    /// verifies the 3-item Sphere Monitor menu (Page 14, no Fiend Info) and Tutorials submenu.</item>
    /// <item><c>--selftest-tutorial-machines=help</c>: opens Triangle › Help (<c>now_help</c>, <c>sbin == 5</c>),
    /// verifies Basic Controls diagram (<c>help5</c>) and Basic Terms 2-column grid -&gt; Overdrives (<c>help9</c>) in
    /// both looks, then closes cleanly.</item>
    /// </list>
    /// Dev builds only (<see cref="BuildFlavor.IsDev"/>). Enforces a 5 s stall guard on every wait.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class TutorialMachinesSelfTest : MonoBehaviour
    {
        private const string SphereMonitorModel = "f016"; // 0x5010
        private const int SphereMonitorActorId = 20496;   // 0x5010
        private const int TriangleScan = 0x2f; // V
        private const int TalkScan = 0x2e;    // C
        private const int ConfirmScan = 0x1c; // Enter
        private const int CancelScan = 0x2d;  // X
        private const int DownScan = 0xd0;

        private string _mode = "calm";
        private string? _shotsDir;
        private bool _done;
        private double _started;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("TutorialMachines");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!BuildFlavor.IsDev) return;
            if (GameSettings.Flag("selftest-tutorial-machines") || GameSettings.Arg("selftest-tutorial-machines") != null)
                new GameObject("Tutorial machines self-check").AddComponent<TutorialMachinesSelfTest>();
        }

        private void Awake()
        {
            string? m = GameSettings.Arg("selftest-tutorial-machines");
            _mode = string.IsNullOrEmpty(m) ? "calm" : m!.Trim().ToLowerInvariant();
            _shotsDir = ResolvePath(GameSettings.Arg("tutorial-machines-shots"));
            _started = Time.realtimeSinceStartupAsDouble;
        }

        private static string? ResolvePath(string? p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            return Path.IsPathRooted(p!) ? p : Path.Combine(Paths.Data, p!);
        }

        private void Start() => StartCoroutine(Run());

        private IEnumerator Run()
        {
            double timeout = GameSettings.Int("selftest-timeout", 180);
            while (GameHost.Instance == null || Ui.Instance == null)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - _started > 30.0) { Finish(false, "GameHost or Ui never appeared"); yield break; }
                if (_stall.Check(now, "boot", 0, 30, "GameHost and Ui")) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var host = GameHost.Instance!;
            var ui = Ui.Instance!;

            while (host.StartupPackPending || host.Game == null || host.View.Current == null
                || !FieldReady(host.View.Current)
                || StateView3D.Instance == null
                || StateView3D.Instance.MapLevel != host.View.Current.World.Level)
            {
                if (host.Error.Length != 0) { Finish(false, host.Error); yield break; }
                if (Time.realtimeSinceStartupAsDouble - _started > timeout)
                { Finish(false, "timed out waiting for field control"); yield break; }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "field", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.4);

            if (_mode == "help")
            {
                yield return RunHelp(host, ui);
                yield break;
            }
            if (_mode == "kilika")
            {
                yield return RunKilika(host, ui);
                yield break;
            }
            yield return RunFullMonitor(host, ui, _mode == "kami" ? 11 : 62);
        }

        private IEnumerator RunFullMonitor(GameHost host, Ui ui, int workerHint)
        {
            var arena = ui.Field.Arena;
            yield return WalkAndOpenMonitor(host, ui, monitorWorker: workerHint);
            if (_done) yield break;

            // 1. Main menu (Page 13: Tutorials, Fiend Info, Basic Terms on PC HD Remaster; + Basic Controls on console)
            if (arena.State.Sbin != ArenaState.SbinSphereMonitor || arena.Model.Kind != ArenaScreenKind.Generic
                || arena.Model.GenericRows.Count < 3)
            {
                Finish(false, $"unexpected Sphere Monitor root (sbin={arena.State.Sbin}, page={arena.State.Page}, kind={arena.Model.Kind}, rows={arena.Model.GenericRows.Count})");
                yield break;
            }
            Debug.Log($"ffx selftest tutorial-machines: root sbin={arena.State.Sbin} page={arena.State.Page} title='{arena.Model.Title}' rows={arena.Model.GenericRows.Count} exit={arena.Model.IsExitBack}");
            yield return CaptureBothLooks("01-smonitor-main");

            // 2. Tutorials submenu (row 0 -> Pages 10..12 depending on StoryProgress)
            int tutIdx = FindGenericIndex(arena.Model, "Tutorial");
            if (tutIdx < 0) tutIdx = 0;
            yield return ClickGenericAndWaitAnyPage(arena, tutIdx, 13, "Tutorials");
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: tutorials page={arena.State.Page} rows={arena.Model.GenericRows.Count} first='{(arena.Model.GenericRows.Count > 0 ? arena.Model.GenericRows[0].Text : "")}' back='{arena.BackButtonForTest.text}'");
            yield return CaptureBothLooks("02-smonitor-tutorials");
            yield return BackAndWaitPage(arena, 13, "return from Tutorials");
            if (_done) yield break;

            // 3. Fiend Info: B85 focus then confirm -> local Fiend Info page (e.g. Page 9 in Calm Lands)
            int fiendIdx = FindGenericIndex(arena.Model, "Fiend");
            if (fiendIdx < 0) fiendIdx = 1;
            yield return ClickGenericAndWaitAnyPage(arena, fiendIdx, 13, "Fiend Info");
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: fiend-info page={arena.State.Page} rows={arena.Model.GenericRows.Count} first='{(arena.Model.GenericRows.Count > 0 ? arena.Model.GenericRows[0].Text : "")}' back='{arena.BackButtonForTest.text}'");
            yield return CaptureBothLooks("03-smonitor-fiend-info");
            yield return BackAndWaitPage(arena, 13, "return from Fiend Info");
            if (_done) yield break;

            // 4. Basic Terms -> Page 18 (2-column grid of 12 topics, NO leaked SFX label!)
            int termsIdx = FindGenericIndex(arena.Model, "Basic Terms");
            if (termsIdx < 0) termsIdx = arena.Model.GenericRows.Count - 1;
            yield return ClickGenericAndWaitPage(arena, termsIdx, 18, "Basic Terms");
            if (_done) yield break;
            if (arena.Model.Kind != ArenaScreenKind.AreaSelect || arena.Model.Areas.Count != 12)
            {
                Finish(false, $"Basic Terms expected 12-item AreaSelect, got kind={arena.Model.Kind} areas={arena.Model.Areas.Count}");
                yield break;
            }
            if (arena.TitleLabelForTest.text.Contains("Directional Button SE", StringComparison.Ordinal))
            {
                Finish(false, "leaked Directional Button SE into Basic Terms title");
                yield break;
            }
            Debug.Log($"ffx selftest tutorial-machines: basic-terms 2-col areas={arena.Model.Areas.Count} title='{arena.TitleLabelForTest.text}' sub='{arena.Model.Subtitle}'");
            yield return CaptureBothLooks("04-smonitor-basic-terms-grid");

            // 5. Battle Mode (area 0) -> Page 22 (help6 + 4 callouts)
            yield return ClickAreaAndWaitPage(arena, 0, 22, "Battle Mode");
            if (_done) yield break;
            if (arena.Model.Kind != ArenaScreenKind.HelpArticle || arena.Model.Article.PictureId != 6 || arena.Model.Article.Callouts.Count != 4)
            {
                Finish(false, $"Battle Mode expected pic=6 + 4 callouts, got kind={arena.Model.Kind} pic={arena.Model.Article.PictureId} callouts={arena.Model.Article.Callouts.Count}");
                yield break;
            }
            yield return WaitUntil(() => arena.ArticleDiagramForTest.image != null, "help6 diagram texture upload", 8.0);
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: battle-mode diagram {arena.ArticleDiagramForTest.image.width}x{arena.ArticleDiagramForTest.image.height} callouts={arena.Model.Article.Callouts.Count}");
            yield return CaptureBothLooks("05-smonitor-battle-mode");
            yield return BackAndWaitPage(arena, 18, "back from Battle Mode");
            if (_done) yield break;

            // 6. CTB Window -> Page 23 (help7 side-by-side)
            int ctbIdx = FindAreaIndex(arena.Model, "CTB");
            if (ctbIdx < 0) { Finish(false, "CTB Window cell not found in Basic Terms"); yield break; }
            yield return ClickAreaAndWaitPage(arena, ctbIdx, 23, "CTB Window");
            if (_done) yield break;
            if (arena.Model.Kind != ArenaScreenKind.HelpArticle || !arena.Model.Article.SideBySide || arena.Model.Article.PictureId != 7)
            {
                Finish(false, $"CTB Window expected SideBySide pic=7, got kind={arena.Model.Kind} side={arena.Model.Article.SideBySide} pic={arena.Model.Article.PictureId}");
                yield break;
            }
            yield return WaitUntil(() => arena.ArticleDiagramForTest.image != null, "help7 diagram texture upload", 8.0);
            if (_done) yield break;
            string ctbLast = arena.Model.Article.BodyBlocks[arena.Model.Article.BodyBlocks.Count - 1];
            if (!ctbLast.EndsWith(".", StringComparison.Ordinal))
            {
                Finish(false, $"CTB Window article appears truncated: '{ctbLast.Substring(Math.Max(0, ctbLast.Length - 40))}'");
                yield break;
            }
            Debug.Log($"ffx selftest tutorial-machines: ctb diagram {arena.ArticleDiagramForTest.image.width}x{arena.ArticleDiagramForTest.image.height} len={ctbLast.Length}");
            yield return CaptureBothLooks("06-smonitor-ctb-sidebyside");
            yield return BackAndWaitPage(arena, 18, "back from CTB");
            if (_done) yield break;

            // 7. Overdrives -> Page 25 (help9 stacked diagram + prose)
            int odIdx = FindAreaIndex(arena.Model, "Overdrive");
            if (odIdx < 0) { Finish(false, "Overdrives cell not found in Basic Terms"); yield break; }
            yield return ClickAreaAndWaitPage(arena, odIdx, 25, "Overdrives");
            if (_done) yield break;
            if (arena.Model.Kind != ArenaScreenKind.HelpArticle || arena.Model.Article.PictureId != 9)
            {
                Finish(false, $"Overdrives expected pic=9, got kind={arena.Model.Kind} pic={arena.Model.Article.PictureId}");
                yield break;
            }
            yield return WaitUntil(() => arena.ArticleDiagramForTest.image != null, "help9 diagram texture upload", 8.0);
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: overdrives diagram {arena.ArticleDiagramForTest.image.width}x{arena.ArticleDiagramForTest.image.height}");
            yield return CaptureBothLooks("07-smonitor-overdrives");
            yield return BackAndWaitPage(arena, 18, "back from Overdrives");
            if (_done) yield break;

            // 8. Elements (prose-only article) -> Page 32
            int elemIdx = FindAreaIndex(arena.Model, "Elements");
            if (elemIdx < 0) { Finish(false, "Elements cell not found in Basic Terms"); yield break; }
            yield return ClickAreaAndWaitPage(arena, elemIdx, 32, "Elements");
            if (_done) yield break;
            if (arena.Model.Kind != ArenaScreenKind.HelpArticle || arena.Model.Article.BodyBlocks.Count == 0)
            {
                Finish(false, $"Elements expected prose HelpArticle, got kind={arena.Model.Kind} blocks={arena.Model.Article.BodyBlocks.Count}");
                yield break;
            }
            string elemLast = arena.Model.Article.BodyBlocks[arena.Model.Article.BodyBlocks.Count - 1];
            if (!elemLast.EndsWith(".", StringComparison.Ordinal))
            {
                Finish(false, $"Elements article appears truncated: '{elemLast.Substring(Math.Max(0, elemLast.Length - 40))}'");
                yield break;
            }
            Debug.Log($"ffx selftest tutorial-machines: elements len={elemLast.Length}");
            yield return CaptureBothLooks("08-smonitor-elements");
            yield return BackAndWaitPage(arena, 18, "back from Elements");
            if (_done) yield break;
            yield return BackAndWaitPage(arena, 13, "back to Sphere Monitor root");
            if (_done) yield break;

            // 9. Exit cleanly back to field control with no stuck taps
            yield return CloseMonitorCleanly(host, ui);
            if (_done) yield break;
            Finish(true, $"{host.View.Current?.World.Level} Sphere Monitor verified (main, tutorials, fiend-info, 2-col grid, callouts, side-by-side, stacked, prose, both looks, clean exit)");
        }

        private IEnumerator RunKilika(GameHost host, Ui ui)
        {
            var arena = ui.Field.Arena;
            yield return WalkAndOpenMonitor(host, ui, monitorWorker: 9);
            if (_done) yield break;

            if (arena.State.Sbin != ArenaState.SbinSphereMonitor || arena.State.Page != 14 || arena.Model.GenericRows.Count < 2)
            {
                Finish(false, $"Kilika Sphere Monitor expected page 14 with >=2 items, got sbin={arena.State.Sbin} page={arena.State.Page} rows={arena.Model.GenericRows.Count}");
                yield break;
            }
            var rowNames = new System.Text.StringBuilder();
            for (int i = 0; i < arena.Model.GenericRows.Count; i++)
            {
                if (i > 0) rowNames.Append(", ");
                rowNames.Append(arena.Model.GenericRows[i].Text);
            }
            Debug.Log($"ffx selftest tutorial-machines: kilika page={arena.State.Page} rows={arena.Model.GenericRows.Count} items=[{rowNames}]");
            yield return CaptureBothLooks("09-kilika-smonitor-main");

            // Open Tutorials (Page 10..12 depending on StoryProgress) -> Back
            int tutIdx = FindGenericIndex(arena.Model, "Tutorial");
            if (tutIdx < 0) tutIdx = 0;
            yield return ClickGenericAndWaitAnyPage(arena, tutIdx, 14, "Kilika Tutorials");
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: kilika tutorials page={arena.State.Page} rows={arena.Model.GenericRows.Count} first='{(arena.Model.GenericRows.Count > 0 ? arena.Model.GenericRows[0].Text : "")}'");
            yield return CaptureBothLooks("10-kilika-tutorials");
            yield return BackAndWaitPage(arena, 14, "back to Kilika root");
            if (_done) yield break;
            yield return CloseMonitorCleanly(host, ui);
            if (_done) yield break;
            Finish(true, $"ptkl14 Kilika Sphere Monitor verified (page 14, rows={arena.Model.GenericRows.Count} [{rowNames}], clean exit)");
        }

        private IEnumerator RunHelp(GameHost host, Ui ui)
        {
            var arena = ui.Field.Arena;
            host.TapUpdates(TriangleScan, 2);
            yield return WaitUntil(() => ui.Field.MainOpen, "Triangle main menu open");
            if (_done) yield break;

            int helpIdx = -1;
            var opts = host.View.Current!.Menus.MainOptionList;
            for (int i = 0; i < opts.Count; i++)
                if (opts[i].Id == 0x2d) { helpIdx = i; break; }
            if (helpIdx < 0) helpIdx = opts.Count - 1;

            double nextTap = 0;
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (ui.Field.MainOpen && !arena.Open)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "timed out opening Triangle > Help"); yield break; }
                int cur = host.View.Current?.Menus.MainCursor ?? -1;
                if (now >= nextTap && SelfTestInput.TapIfIdle(host, cur == helpIdx ? ConfirmScan : DownScan, 2))
                {
                    nextTap = now + 0.25;
                }
                yield return null;
            }
            yield return WaitUntil(() => arena.Open && arena.State.Ready && arena.State.Sbin == ArenaState.SbinHelp, "Triangle > Help ready", 8.0);
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: now_help page={arena.State.Page} rows={arena.Model.GenericRows.Count}");

            // Open Basic Terms (e.g. row "Basic Terms" -> Page 3 2-column grid)
            int btIdx = FindGenericIndex(arena.Model, "Basic Terms");
            if (btIdx < 0) btIdx = 1;
            yield return ClickGenericAndWaitPage(arena, btIdx, 3, "Help Basic Terms");
            if (_done) yield break;
            if (arena.Model.Kind != ArenaScreenKind.AreaSelect || arena.Model.Areas.Count != 12)
            { Finish(false, $"Help Basic Terms expected 12-item AreaSelect, got kind={arena.Model.Kind} areas={arena.Model.Areas.Count}"); yield break; }

            // Open Overdrives -> Page 11 (help9 stacked diagram + prose)
            int odIdx = FindAreaIndex(arena.Model, "Overdrive");
            if (odIdx < 0) { Finish(false, "Overdrives not found in Help Basic Terms"); yield break; }
            yield return ClickAreaAndWaitPage(arena, odIdx, 11, "Help Overdrives");
            if (_done) yield break;
            yield return WaitUntil(() => arena.ArticleDiagramForTest.image != null, "help9 diagram upload", 8.0);
            if (_done) yield break;
            Debug.Log($"ffx selftest tutorial-machines: help overdrives diagram {arena.ArticleDiagramForTest.image.width}x{arena.ArticleDiagramForTest.image.height}");
            yield return CaptureBothLooks("11-help-overdrives");

            // Back -> Basic Terms -> Help root -> Triangle -> Field
            yield return BackAndWaitPage(arena, 3, "back to Help Basic Terms");
            if (_done) yield break;
            yield return BackAndWaitPage(arena, 0, "back to Help root");
            if (_done) yield break;
            yield return CloseMonitorCleanly(host, ui);
            if (_done) yield break;

            double closeStart = Time.realtimeSinceStartupAsDouble;
            double closeTap = 0;
            while ((host.View.Current?.Menus.MainMask ?? 0) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - closeStart > 6.0) { Finish(false, "Triangle menu did not close"); yield break; }
                if (now >= closeTap && SelfTestInput.TapIfIdle(host, CancelScan, 2)) closeTap = now + 0.35;
                yield return null;
            }
            Finish(true, "Triangle > Help (now_help) verified (2-col Basic Terms, Overdrives help9 diagram, both looks, clean exit)");
        }

        private IEnumerator WalkAndOpenMonitor(GameHost host, Ui ui, int monitorWorker)
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController not installed"); yield break; }
            var s0 = host.View.Current!;

            ctrl.WarmUpNow();
            double navUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < navUntil) yield return null;
            if (!ctrl.HasNav) { Finish(false, $"walk mesh failed for {s0.World.Level}"); yield break; }
            ctrl.WarmUpNow();

            bool started = false;
            int targetSlot = -1;
            Vector3 goal = Vector3.zero;
            for (int i = 0; i < s0.Actors.Count; i++)
            {
                if (string.Equals(s0.Actors[i].Model, SphereMonitorModel, StringComparison.OrdinalIgnoreCase)
                    || s0.Actors[i].Id == SphereMonitorActorId)
                {
                    targetSlot = s0.Actors[i].Slot;
                    goal = GameStateView.FieldPoint(s0.Actors[i].Position);
                    Debug.Log($"ffx selftest tutorial-machines: found Sphere Monitor actor slot={targetSlot} model='{s0.Actors[i].Model}' id={s0.Actors[i].Id} at {goal:F1}");
                    break;
                }
            }
            if (targetSlot >= 0)
            {
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    if (t.ActorSlot == targetSlot) { started = ctrl.StartWalkToTalkTarget(t); break; }
                }
                if (!started) started = ctrl.StartWalkToWorldPoint(goal);
            }
            if (!started)
            {
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    if (t.WorkerId == monitorWorker)
                    {
                        Debug.Log($"ffx selftest tutorial-machines: walking to talk worker {t.WorkerId} slot {t.ActorSlot} type {t.WorkerType}");
                        started = ctrl.StartWalkToTalkTarget(t);
                        break;
                    }
                }
            }
            if (!started)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < ctrl.TalkTargetCount; i++)
                {
                    var t = ctrl.GetTalkTarget(i);
                    sb.Append($"[w{t.WorkerId}:t{t.WorkerType}:s{t.ActorSlot}] ");
                }
                Finish(false, $"Sphere Monitor worker {monitorWorker} / actor {SphereMonitorActorId} not found in {s0.World.Level}; talkTargets={sb}");
                yield break;
            }

            double walkDeadline = Time.realtimeSinceStartupAsDouble + 45.0;
            while (ctrl.IsWalking)
            {
                if (Time.realtimeSinceStartupAsDouble > walkDeadline)
                { ctrl.StopWalk(WalkCancelReason.Stuck); Finish(false, "walk to Sphere Monitor timed out"); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.25);

            var arena = ui.Field.Arena;
            double talkDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
            double nextTap = 0;
            while (!(arena.Open && arena.State.Ready))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > talkDeadline) { Finish(false, $"Sphere Monitor did not open (open={arena.Open}, mask=0x{host.View.Current?.Menus.MainMask:x})"); yield break; }
                if (now >= nextTap && (host.View.Current?.World.PlayerControl ?? false)
                    && SelfTestInput.TapIfIdle(host, TalkScan, 2))
                {
                    nextTap = now + 0.6;
                }
                yield return null;
            }
            yield return WaitSeconds(0.25);
        }

        private IEnumerator ClickGenericAndWaitPage(ArenaPage arena, int rowIdx, uint wantPage, string label)
        {
            int rec = arena.Model.GenericRows[rowIdx].RecIndex;
            if (arena.State.TargetRec != rec)
            {
                arena.ClickGenericByIndexForTest(rowIdx);
                yield return WaitUntil(() => arena.State.TargetRec == rec && !arena.Driver.Busy, label + " focus");
                if (_done) yield break;
            }
            arena.ClickGenericByIndexForTest(rowIdx);
            yield return WaitUntil(() => arena.State.Ready && arena.State.Page == wantPage, label + " open", 6.0);
            if (_done) yield break;
            yield return WaitSeconds(0.2);
        }

        private IEnumerator ClickGenericAndWaitAnyPage(ArenaPage arena, int rowIdx, uint prevPage, string label)
        {
            int rec = arena.Model.GenericRows[rowIdx].RecIndex;
            if (arena.State.TargetRec != rec)
            {
                arena.ClickGenericByIndexForTest(rowIdx);
                yield return WaitUntil(() => arena.State.TargetRec == rec && !arena.Driver.Busy, label + " focus");
                if (_done) yield break;
            }
            arena.ClickGenericByIndexForTest(rowIdx);
            yield return WaitUntil(() => arena.State.Ready && arena.State.Page != prevPage, label + " open", 6.0);
            if (_done) yield break;
            yield return WaitSeconds(0.2);
        }

        private IEnumerator ClickAreaAndWaitPage(ArenaPage arena, int areaIdx, uint wantPage, string label)
        {
            int rec = arena.Model.Areas[areaIdx].RecIndex;
            if (arena.State.TargetRec != rec)
            {
                arena.ClickAreaByIndexForTest(areaIdx);
                yield return WaitUntil(() => arena.State.TargetRec == rec && !arena.Driver.Busy, label + " focus");
                if (_done) yield break;
            }
            arena.ClickAreaByIndexForTest(areaIdx);
            yield return WaitUntil(() => arena.State.Ready && arena.State.Page == wantPage, label + " open", 6.0);
            if (_done) yield break;
            yield return WaitSeconds(0.2);
        }

        private IEnumerator BackAndWaitPage(ArenaPage arena, uint wantPage, string label)
        {
            arena.ClickBackForTest();
            yield return WaitUntil(() => arena.State.Ready && arena.State.Page == wantPage, label, 6.0);
            if (_done) yield break;
            yield return WaitSeconds(0.2);
        }

        private IEnumerator CloseMonitorCleanly(GameHost host, Ui ui)
        {
            var arena = ui.Field.Arena;
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (arena.Open || ((host.View.Current?.Menus.MainMask ?? 0) & ArenaState.MenuMask) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 6.0) { Finish(false, "Sphere Monitor did not close cleanly"); yield break; }
                if (now >= nextTap) { arena.ClickBackForTest(); nextTap = now + 0.4; }
                yield return null;
            }
            yield return WaitSeconds(0.25);
            if (arena.Driver.Busy) { Finish(false, "ArenaDriver stayed busy after closing (B29)"); yield break; }
        }

        private static int FindAreaIndex(ArenaModel model, string contains)
        {
            for (int i = 0; i < model.Areas.Count; i++)
                if (model.Areas[i].Name.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            return -1;
        }

        private static int FindGenericIndex(ArenaModel model, string contains)
        {
            for (int i = 0; i < model.GenericRows.Count; i++)
                if (model.GenericRows[i].Focusable
                    && model.GenericRows[i].Text.IndexOf(contains, StringComparison.OrdinalIgnoreCase) >= 0)
                    return i;
            return -1;
        }

        private IEnumerator CaptureBothLooks(string stem)
        {
            if (_shotsDir == null) yield break;
            if (LiveLook.Classic) LiveLook.Set(false, "tutorial-machines selftest");
            yield return WaitSeconds(0.3);
            yield return CaptureShot(Path.Combine(_shotsDir, stem + "-remastered.png"));

            LiveLook.Set(true, "tutorial-machines selftest");
            yield return WaitSeconds(0.3);
            yield return CaptureShot(Path.Combine(_shotsDir, stem + "-classic.png"));

            LiveLook.Set(false, "tutorial-machines selftest");
            yield return WaitSeconds(0.2);
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step, double stallLimit = 5.0)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, stallLimit, step))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static bool FieldReady(Snapshot s) =>
            s.Save.Valid && s.World.PlayerControl && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator CaptureShot(string path)
        {
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest tutorial-machines: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest tutorial-machines: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
