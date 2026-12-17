#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Formation;
using FFXU.Runtime.UI.PartyPicker;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// The party picker's self-check (lane B150):
    /// <c>--selftest-party-picker --devsave=N [--party=HEX] [--picker-shots=DIR] [--picker-cost=S] [--picker-cycles=N] [--picker-garments[=MODELS]] [--picker-models]</c>
    /// (<c>--picker-garments</c>, lane B247: logs each staged model's cloth as the picker draws it;
    /// <c>--picker-closeup=MODEL</c> with <c>--picker-shots</c>: that member's cell drawn close on the hips;
    /// <c>--picker-yaw=DEG</c> with <c>--picker-shots</c>: every cell's camera turned DEG degrees more about its figure, 180 from
    /// behind; <c>--picker-models</c> also checks that every figure is sized by one rule, feet to head, and none is clipped).
    /// <para>
    /// From field control it opens the Triangle menu and, for every option that asks for a member (Abilities,
    /// Equipment, Status, Overdrive, Sphere Grid), checks the picker's cards (one per row the game draws, the game's
    /// cursor marked, refused rows greyed, a posed 3D model each), moves the game's cursor with the keyboard, then clicks
    /// a member (the driver walks the cursor and confirms) and checks the page shows that member. On Status it checks the
    /// member strip and switches member with a strip click (the game's L1/R1). It checks the picker's Back, Items › Use's
    /// "use on whom" window (a click on a member), 20 opens and closes that grow nothing, the first open's main-thread
    /// work, and nothing posed or drawn while shut; with <c>--picker-cost</c>, the frame cost shut and open. Pictures in
    /// both looks, two frames apart, with <c>--picker-shots</c>. Every step fails after 5 s without progress.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class PartyPickerSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, UpScan = 0xc8, DownScan = 0xd0;
        private const double StallSeconds = 5.0;
        // the main menu's option ids (TkMenuMainOpenOption)
        private const int ItemsId = 0, AbilitiesId = 1, EquipmentId = 2, SphereGridId = 3, StatusId = 4, OverdriveId = 15;

        private string? _shotsDir, _partyHex;
        private double _costSeconds;
        private int _cycles;
        private bool _done;
        private int _waitSerial, _shot;
        private readonly SelfTestProgress _stall = new("Party picker");
        private readonly List<string> _passed = new();
        private string? _garmentModels;
        private string? _closeUp;
        private float _yaw;
        private bool _hurtViaBattle, _allCards, _x2Toggle;
        private int _battleField = 3, _battleGroup = 0, _battleFormation = 0;
        private readonly List<Effects.GarmentAudit.Surface> _surfaces = new();
        private bool _models;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-party-picker") || GameSettings.Arg("selftest-party-picker") != null)
                new GameObject("Party picker self-check").AddComponent<PartyPickerSelfTest>();
        }

        private void Awake()
        {
            var raw = GameSettings.Arg("picker-shots");
            _shotsDir = string.IsNullOrEmpty(raw) ? null : Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
            _partyHex = GameSettings.Arg("party");
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("picker-cost", 0)));
            _cycles = Math.Clamp(GameSettings.Int("picker-cycles", 20), 0, 100);
            // lane B247: --picker-garments[=MODELS] logs each staged model's cloth as the picker draws it
            _garmentModels = GameSettings.Flag("picker-garments") ? "all" : GameSettings.Arg("picker-garments");
            _closeUp = GameSettings.Arg("picker-closeup");
            // review (B511): --picker-yaw=DEG turns every cell's camera about its figure in the pictures (180: from behind)
            _yaw = float.TryParse(GameSettings.Arg("picker-yaw"), NumberStyles.Float, CultureInfo.InvariantCulture, out float yaw) ? yaw : 0f;
            _models = GameSettings.Flag("picker-models");
            _hurtViaBattle = GameSettings.Flag("picker-hurt");
            _allCards = GameSettings.Flag("picker-all-cards");
            _x2Toggle = GameSettings.Flag("picker-x2-toggle");
            string? btl = GameSettings.Arg("picker-battle");
            if (!string.IsNullOrEmpty(btl))
            {
                string[] parts = btl!.Split(',');
                if (parts.Length == 3
                    && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bf)
                    && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bg)
                    && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bn))
                { _battleField = bf; _battleGroup = bg; _battleFormation = bn; }
            }
        }

        private IEnumerator Start()
        {
            var bootMain = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var bootWait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var bootFrames = new List<double>(2048);
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                if (bootMain.Valid && bootMain.Count > 0)
                    bootFrames.Add(Math.Max(0, bootMain.LastValue - (bootWait.Valid ? bootWait.LastValue : 0)) * 1e-6);
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null && host.View.Current is { } s
                    && s.Save.Valid && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu)
                    break;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { bootMain.Dispose(); bootWait.Dispose(); Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            var roomFrames = new List<double>(1024);
            double roomEnd = Time.realtimeSinceStartupAsDouble + 1.5;
            while (Time.realtimeSinceStartupAsDouble < roomEnd)
            {
                yield return null;
                if (bootMain.Valid && bootMain.Count > 0)
                    roomFrames.Add(Math.Max(0, bootMain.LastValue - (bootWait.Valid ? bootWait.LastValue : 0)) * 1e-6);
            }
            bootMain.Dispose();
            bootWait.Dispose();
            Debug.Log($"ffx selftest picker: boot main-work {DistMax(bootFrames)}; first-room main-work {DistMax(roomFrames)}");
            if (!string.IsNullOrEmpty(_partyHex))
            {
                if (!TryHex8(_partyHex!, out var bytes) || !host!.Game!.SetBattleParty(bytes))
                { Finish(false, $"--party={_partyHex} refused"); yield break; }
                yield return WaitUpdates(host, 6);
            }
            if (_hurtViaBattle)
            {
                yield return HurtTwoMembersViaBattle(host!, ui!);
                if (_done) yield break;
            }
            var picker = ui!.Field.Picker;
            var stage = picker.Stage;
            Debug.Log($"ffx selftest picker: field ready map={host!.View.Current!.World.Map} screen={Screen.width}x{Screen.height}");

            // shut: nothing posed, drawn or held
            long poses0 = stage.Poses, draws0 = stage.Draws;
            yield return WaitSeconds(1.0);
            if (stage.Poses != poses0 || stage.Draws != draws0 || stage.Atlas != null || stage.Open)
            { Finish(false, $"work while shut: poses +{stage.Poses - poses0} draws +{stage.Draws - draws0} atlas={stage.Atlas != null}"); yield break; }
            if (_costSeconds > 0) { yield return MeasureCost("shut", _costSeconds); if (_done) yield break; }

            // the Triangle menu; its option list prefetches the members' models
            host.TapUpdates(TriangleScan);
            yield return MeasureTriangleOpen(host);
            if (_done) yield break;
            yield return WaitSeconds(0.4);
            // lane B250 review: the Triangle menu alone (party table and option list, no picker cards)
            if (_costSeconds > 0) { yield return MeasureCost("triangle", _costSeconds); if (_done) yield break; }

            // 1. Status: the first open (main-thread work), cards, keyboard, mouse, pictures, the strip, Back
            yield return OpenSelect(host, StatusId, measureFirst: true);
            if (_done) yield break;
            yield return CheckCards(picker, "Status");
            if (_done) yield break;
            if (_x2Toggle)
            {
                yield return VerifyLiveX2Toggle(host!, picker);
                if (_done) yield break;
                picker.BackForTest();
                yield return WaitUntil(() => picker.State.Mode == PickerMode.None, "Back closes x2-toggle picker");
                if (_done) yield break;
                host!.TapUpdates(CancelScan);
                yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "Triangle menu closes");
                if (_done) yield break;
                Finish(true, $"live X2 toggle verified while picker open ({_rows} rows, zero leaks)");
                yield break;
            }
            if (_allCards)
            {
                yield return CaptureAllHighlights(host!, picker);
                if (_done) yield break;
                picker.BackForTest();
                yield return WaitUntil(() => picker.State.Mode == PickerMode.None, "Back closes all-cards picker");
                if (_done) yield break;
                host!.TapUpdates(CancelScan);
                yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "Triangle menu closes");
                if (_done) yield break;
                Finish(true, $"all-cards highlights captured ({_rows} rows, both looks)");
                yield break;
            }
            yield return Pictures(picker, "status-select");
            if (_done) yield break;
            if (_hurtViaBattle)
            {
                VerifyHurtHpClasses(picker);
                if (_done) yield break;
                picker.BackForTest();
                yield return WaitUntil(() => picker.State.Mode == PickerMode.None, "Back closes hurt picker");
                if (_done) yield break;
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "Triangle menu closes");
                if (_done) yield break;
                Finish(true, $"hurt picker verified (low + critical HP classes, both looks)");
                yield break;
            }
            yield return KeyboardMove(host, picker);
            if (_done) yield break;
            // the picker's Back is the game's cancel: the option list again
            if (!picker.BackForTest()) { Finish(false, "Back refused in the member select"); yield break; }
            yield return WaitUntil(() => picker.Mode == PickerMode.None && host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0
                && (cs.Menus.MainMask & (1u << 6)) == 0 && picker.State.Mode == PickerMode.None, "Back closes the member select");
            if (_done) yield break;
            _passed.Add("Back");
            yield return WaitSeconds(0.3);

            yield return OpenSelect(host, StatusId, measureFirst: false);
            if (_done) yield break;
            int target = PickTarget(picker);
            yield return ClickAndOpenPage(host, picker, target, 6, "Status");
            if (_done) yield break;
            yield return StripSwitch(host, picker);
            if (_done) yield break;
            yield return LeavePage(host, picker, 6);
            if (_done) yield break;

            // 2. the other member sections: a click opens each with the clicked member
            foreach (var (id, bit, name) in new[] { (AbilitiesId, 2, "Abilities"), (EquipmentId, 4, "Equipment"), (OverdriveId, 21, "Overdrive"), (SphereGridId, 19, "Sphere Grid") })
            {
                if (!HasOption(host, id)) { Debug.Log($"ffx selftest picker: {name} not offered, skipped"); continue; }
                yield return OpenSelect(host, id, measureFirst: false);
                if (_done) yield break;
                yield return CheckCards(picker, name);
                if (_done) yield break;
                if (id == AbilitiesId) { yield return Pictures(picker, "abilities-select"); if (_done) yield break; }
                yield return ClickAndOpenPage(host, picker, PickTarget(picker), bit, name);
                if (_done) yield break;
                yield return LeavePage(host, picker, bit);
                if (_done) yield break;
            }

            // 3. Items › Use: the "use on whom" window
            yield return ItemsUse(host, picker);
            if (_done) yield break;

            // 4. opens and closes grow nothing
            if (_cycles > 0)
            {
                yield return Cycles(host, picker);
                if (_done) yield break;
            }

            // 5. the open cost
            if (_costSeconds > 0)
            {
                yield return OpenSelect(host, StatusId, measureFirst: false);
                if (_done) yield break;
                yield return MeasureCost("open", _costSeconds);
                if (_done) yield break;
                picker.BackForTest();
                yield return WaitUntil(() => picker.State.Mode == PickerMode.None, "close after cost");
                if (_done) yield break;
            }

            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "Triangle menu closes");
            if (_done) yield break;
            yield return WaitSeconds(0.5);
            long poses1 = stage.Poses, draws1 = stage.Draws;
            yield return WaitSeconds(1.0);
            if (stage.Poses != poses1 || stage.Draws != draws1 || stage.Atlas != null)
            { Finish(false, $"work after closing: poses +{stage.Poses - poses1} draws +{stage.Draws - draws1}"); yield break; }
            Finish(true, $"rows={_rows} screen={Screen.width}x{Screen.height} checked: {string.Join(", ", _passed)}");
        }

        private int _rows;
        private double _firstOpenWorst = -1;

        private static bool HasOption(GameHost host, int id)
        {
            if (host.View.Current is not { } s) return false;
            foreach (var o in s.Menus.MainOptionList) if (o.Id == id && o.Enabled) return true;
            return false;
        }

        private IEnumerator OpenSelect(GameHost host, int optionId, bool measureFirst)
        {
            var s = host.View.Current!;
            int index = -1;
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
                if (s.Menus.MainOptionList[i].Id == optionId && s.Menus.MainOptionList[i].Enabled) { index = i; break; }
            if (index < 0) { Finish(false, $"option {optionId} not offered"); yield break; }
            yield return WalkMainCursor(host, index);
            if (_done) yield break;
            var picker = Ui.Instance!.Field.Picker;
            Unity.Profiling.ProfilerRecorder main = default, wait = default;
            if (measureFirst)
            {
                main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
                wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            }
            long own = 0, draw0 = PartyPickerStage.DrawTicks, stage0 = PartyPickerStage.StageTicks;
            long show0 = PartyPickerView.ShowTicks, present0 = PartyPickerView.PresentTicks, tick0 = PartyPickerStage.TickTicks;
            int staged0 = picker.Stage.LiveInstances;
            bool gcKnown = measureFirst && AllocCounter.Available;
            long gc0 = gcKnown ? AllocCounter.TotalBytes() : 0;
            if (measureFirst) { PartyPickerView.RenderCost = t => own += t; PartyPickerView.PumpCost = t => own += t; }
            host.TapUpdates(ConfirmScan);
            int serial = ++_waitSerial;
            double worst = 0, worstOwn = 0, ownMax = 0, sum = 0;
            int framesAfter = -1, frames = 0;
            var spikes = measureFirst ? new List<(int idx, double ms, double own, bool open, int ready, long draws, long fb)>(32) : null;
            while (true)
            {
                long ownBefore = own + PartyPickerStage.DrawTicks;
                yield return null;
                bool open = picker.CardsOpen && picker.State.Mode == PickerMode.Select && picker.State.InputReady;
                if (measureFirst && main.Valid && main.Count > 0)
                {
                    // the recorder's last value is the frame before this one; the picker's own time is this frame's
                    // C# work (Render + Pump), so the worst frame and the picker's worst are logged side by side
                    double frame = Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6;
                    double mine = (own + PartyPickerStage.DrawTicks - ownBefore) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    sum += frame;
                    ownMax = Math.Max(ownMax, mine);
                    if (frame > worst) { worst = frame; worstOwn = mine; }
                    spikes!.Add((frames, frame, mine, open, CountReady(picker), picker.Stage.Draws, picker.Stage.FallbackDraws));
                    frames++;
                }
                // the first open counts until every member is posed and drawn, and a few frames past it
                if (open && framesAfter < 0 && AllReady(picker)) framesAfter = 0;
                if (framesAfter >= 0 && ++framesAfter > 10) break;
                if (open && !measureFirst) break;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, $"open option {optionId}", serial,
                    () => $"option {optionId}: picker {picker.Mode} game {picker.State.Mode} rows {picker.State.Rows} ready {CountReady(picker)}"))
                { Finish(false, _stall.Message); yield break; }
            }
            if (measureFirst)
            {
                main.Dispose(); wait.Dispose();
                PartyPickerView.RenderCost = null; PartyPickerView.PumpCost = null;
                _firstOpenWorst = worst;
                spikes!.Sort((a, b) => b.ms.CompareTo(a.ms));
                string top = "";
                for (int k = 0; k < Math.Min(3, spikes.Count); k++)
                {
                    var sp = spikes[k];
                    top += string.Format(CultureInfo.InvariantCulture, " [f{0}:{1:F2}ms own={2:F2} open={3} rdy={4} dr={5} fb={6}]",
                        sp.idx, sp.ms, sp.own, sp.open ? 1 : 0, sp.ready, sp.draws, sp.fb);
                }
                long gc = gcKnown ? AllocCounter.Since(gc0) : -1;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "ffx selftest picker: first open: worst main-thread work {0:F2} ms (mean {19:F2} ms) over {1} frames (all {2} members posed and drawn), {20}; "
                    + "the picker's own work {3:F2} ms at most in a frame (that frame's worst {4:F2} ms: picker {5:F2}); "
                    + "staging {6:F2} ms in all for {7} models already staged before the open of {8}; draw recording {9:F2} ms in all; "
                    + "stage draws {10} (fallback {11}){12}; in all: show {13:F2} present {14:F2} tick {15:F2} ms; members readied while shut {16} (warmDraws {17}); top3:{18}",
                    worst, frames, picker.Model.Rows.Count, ownMax, worst, worstOwn,
                    (PartyPickerStage.StageTicks - stage0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
                    staged0, picker.Model.Rows.Count,
                    (PartyPickerStage.DrawTicks - draw0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency,
                    picker.Stage.Draws, picker.Stage.FallbackDraws,
                    PartyPickerStage.Suppress ? " [--no-picker-3d]" : "",
                    Ms(PartyPickerView.ShowTicks - show0), Ms(PartyPickerView.PresentTicks - present0), Ms(PartyPickerStage.TickTicks - tick0),
                    picker.Stage.WarmPoses, picker.Stage.WarmDraws, top,
                    frames > 0 ? sum / frames : 0,
                    gc >= 0 ? $"gc {gc} B in all" : AllocCounter.NotMeasurable));
            }
        }

        private static double Ms(long ticks) => ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;

        private static bool AllReady(PartyPickerView picker)
        {
            for (int i = 0; i < picker.Model.Rows.Count; i++)
                if (picker.Model.Rows[i].Model.Length > 0 && !picker.Stage.Ready(i)) return false;
            return picker.Model.Rows.Count > 0;
        }

        private static int CountReady(PartyPickerView picker)
        {
            int n = 0;
            for (int i = 0; i < picker.Model.Rows.Count; i++) if (picker.Stage.Ready(i)) n++;
            return n;
        }

        private IEnumerator CheckCards(PartyPickerView picker, string name)
        {
            yield return WaitUntil(() => AllReady(picker), $"{name}: every member posed");
            if (_done) yield break;
            var st = picker.State;
            var m = picker.Model;
            _rows = st.Rows;
            if (m.Rows.Count != st.Rows) { Finish(false, $"{name}: {m.Rows.Count} cards for {st.Rows} rows"); yield break; }
            int cursors = 0;
            for (int i = 0; i < m.Rows.Count; i++)
            {
                var r = m.Rows[i];
                if (r.IsCursor) cursors++;
                if (r.Greyed != (i >= st.Selectable)) { Finish(false, $"{name}: row {i} greyed={r.Greyed}, selectable {st.Selectable}"); yield break; }
                if (r.Model.Length == 0) { Finish(false, $"{name}: row {i} (chr {r.Character}) has no model"); yield break; }
                if (r.IsCursor != (picker.Stage.MarkOf(i) == PartyPickerStage.Mark.Cursor)) { Finish(false, $"{name}: row {i} outline does not follow the cursor"); yield break; }
                var card = picker.CardElement(i);
                if (card == null || card.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.None || card.worldBound.width < 40)
                { Finish(false, $"{name}: card {i} not laid out ({card?.worldBound})"); yield break; }
                if (r.Greyed && picker.ClickForTest(i)) { Finish(false, $"{name}: greyed row {i} took a click"); yield break; }
            }
            if (cursors != 1) { Finish(false, $"{name}: {cursors} cursor cards"); yield break; }
            if (Ui.Instance is { MenuUpForTest: false }) { Finish(false, $"{name}: MenuUp is false while the picker cards are open"); yield break; }
            var bounds = picker.PanelBounds;
            var tree = picker.BackButton.panel?.visualTree.worldBound ?? new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.xMin < tree.xMin - 1 || bounds.yMin < tree.yMin - 1 || bounds.xMax > tree.xMax + 1 || bounds.yMax > tree.yMax + 1)
            { Finish(false, $"{name}: panel {bounds} outside {tree}"); yield break; }
            // the idle moves (poses each frame) unless the game is paused
            long p0 = picker.Stage.Poses;
            yield return WaitSeconds(0.3);
            if (picker.Stage.Poses == p0) { Finish(false, $"{name}: members not posed while open"); yield break; }
            Debug.Log($"ffx selftest picker: {name}: {m.Rows.Count} cards, selectable {st.Selectable}, cursor {st.Cursor}, "
                + $"gearReady {picker.Stage.ReadyGearCount}, models [{string.Join(" ", ModelsOf(m))}]");
            // lane B480: each figure's feet-to-head height beside the all-bones span it used to be sized by
            Debug.Log($"ffx selftest picker: {name}: fit [{picker.Stage.FitReport()}]");
            // lane B511: --picker-models logs what each figure shows beside the field's characters
            if (_models)
            {
                Debug.Log($"ffx picker models: {name}: world [{StateView3D.Instance?.HiddenPartsReport()}]");
                Debug.Log($"ffx picker models: {name}: stage [{picker.Stage.ModelsReport()}]");
                // review (B511): the census is a check: every figure cuts what its character has hidden in the field
                string differ = picker.Stage.PartsCensus(StateView3D.Instance, out int figures, out int agree, out int onMenuRule);
                Debug.Log($"ffx picker models: {name}: census {figures} figures, {agree} agree, {onMenuRule} on the menu rule"
                    + (differ.Length > 0 ? ";" + differ : ""));
                if (agree != figures)
                { Finish(false, $"{name}: {figures - agree} of {figures} figures cut other parts than the field:{differ}"); yield break; }
                // review (B511): every figure is sized by one rule, feet to head by its own fit: none over 1.3x the median height,
                // none with its feet or head outside its cell. (--picker-closeup is a check's hips framing and is left out.)
                string frames = picker.Stage.FrameCensus(out int framed, out int sized, out int whole, out int shared, out string misframed);
                Debug.Log($"ffx picker models: {name}: frame {framed} figures, {shared} on the party's one camera distance, "
                    + $"{sized} within x{PartyPickerStage.MaxFitOverMedian:0.0} of the median height, {whole} whole in their cells [{frames}]"
                    + (misframed.Length > 0 ? "; " + misframed : ""));
                if (sized != framed || whole != framed || shared != framed)
                {
                    Finish(false, $"{name}: {framed - shared} of {framed} figures not on the party's one camera distance, "
                        + $"{framed - sized} over x{PartyPickerStage.MaxFitOverMedian:0.0} the median height and "
                        + $"{framed - whole} clipped by their cells:{misframed}");
                    yield break;
                }
            }
            if (_garmentModels != null) Garments(picker.Stage, name);
            _passed.Add($"{name} cards");
        }

        /// <summary>
        /// Lane B247 (<c>--picker-garments[=MODELS]</c>): each staged model's cloth surfaces as the picker draws them. The
        /// picker gives them no cloth driver, so each is drawn by its own skin (<see cref="GarmentAudit"/>).
        /// </summary>
        private void Garments(PartyPickerStage stage, string page)
        {
            stage.Staged((model, instance) =>
            {
                if (instance.Cloth.Count == 0) return;
                if (_garmentModels is not ("" or "all") && !$",{_garmentModels},".Contains($",{model},", StringComparison.OrdinalIgnoreCase)) return;
                _surfaces.Clear();
                Effects.GarmentAudit.Measure(instance, instance.Cloth, null, 1f, _surfaces);
                foreach (var f in _surfaces) Debug.Log($"ffx selftest picker: garments {page} {model}: " + Effects.GarmentAudit.Describe(f));
            });
        }

        private static IEnumerable<string> ModelsOf(PartyPickerModel m)
        {
            foreach (var r in m.Rows)
            {
                string gear = r.WeaponModel.Length > 0 || r.ArmourModel.Length > 0
                    ? $"({r.WeaponModel}/{r.ArmourModel})" : "";
                yield return $"{r.Name}:{r.Model}{gear}";
            }
        }

        private IEnumerator KeyboardMove(GameHost host, PartyPickerView picker)
        {
            int from = picker.State.Cursor;
            // a tap can land while the look switch (pictures) settles: re-tap until the game's cursor moves
            double retap = 0;
            yield return WaitUntil(() =>
            {
                if (picker.State.InputReady && picker.State.Cursor != from) return true;
                double t = Time.realtimeSinceStartupAsDouble;
                if (picker.State.InputReady && t >= retap && SelfTestInput.TapIfIdle(host, DownScan))
                {
                    if (retap > 0 && host.View.Current is { } rs)
                        Debug.Log($"ffx selftest picker: re-tap Down: update {rs.Update} game time {rs.GameTime:F2} picker update "
                            + $"{picker.State.Update} cursor {picker.State.Cursor} paused {rs.World.Paused} native paused {host.Game?.IsPaused}");
                    retap = t + 0.6;
                }
                return false;
            }, "keyboard moves the cursor");
            if (_done) yield break;
            int moved = picker.State.Cursor;
            yield return WaitUpdates(host, 2);
            int markRow = -1;
            for (int i = 0; i < picker.Model.Rows.Count; i++) if (picker.Model.Rows[i].IsCursor) markRow = picker.Model.Rows[i].Row;
            if (markRow != moved) { Finish(false, $"cursor card {markRow} after the game's cursor moved to {moved}"); yield break; }
            host.TapUpdates(UpScan);
            yield return WaitUntil(() => picker.State.InputReady && picker.State.Cursor == from, "keyboard moves it back");
            if (_done) yield break;
            _passed.Add("keyboard (game scans)");

            // the same through real devices: arrows (both Up/Down and Left/Right) and D-pad (Up/Down and Left/Right)
            _input ??= new SelfTestInput("FFXU virtual picker keyboard", "FFXU virtual picker pad");
            yield return DeviceMove(picker, "keyboard (up/down)", () => _input.Tap(Key.DownArrow, SelfTestInput.GameHoldSeconds),
                () => _input.Tap(Key.UpArrow, SelfTestInput.GameHoldSeconds));
            if (_done) yield break;
            yield return DeviceMove(picker, "keyboard (left/right)", () => _input.Tap(Key.RightArrow, SelfTestInput.GameHoldSeconds),
                () => _input.Tap(Key.LeftArrow, SelfTestInput.GameHoldSeconds));
            if (_done) yield break;
            _input.EnsurePad();
            yield return WaitSeconds(0.2);
            yield return DeviceMove(picker, "pad (up/down)", () => _input.TapPad(GamepadButton.DpadDown, SelfTestInput.GameHoldSeconds),
                () => _input.TapPad(GamepadButton.DpadUp, SelfTestInput.GameHoldSeconds));
            if (_done) yield break;
            yield return DeviceMove(picker, "pad (left/right)", () => _input.TapPad(GamepadButton.DpadRight, SelfTestInput.GameHoldSeconds),
                () => _input.TapPad(GamepadButton.DpadLeft, SelfTestInput.GameHoldSeconds));
            if (_done) yield break;
            _input.RemovePad();
        }

        private SelfTestInput? _input;

        private static int CountDevices<T>() where T : InputDevice
        {
            int n = 0;
            foreach (var d in InputSystem.devices) if (d is T) n++;
            return n;
        }

        private IEnumerator DeviceMove(PartyPickerView picker, string what, Func<IEnumerator> down, Func<IEnumerator> up)
        {
            int from = picker.State.Cursor;
            yield return WaitUntil(() => picker.State.InputReady, $"{what}: input ready");
            if (_done) yield break;
            // a device tap can be lost when another device becomes current between the press and the game's poll (the
            // game reads Keyboard.current / the current pad): log what the game saw and tap again, up to three times
            for (int attempt = 0; attempt < 3 && picker.State.Cursor == from; attempt++)
            {
                int sent0 = GameInput.PressesSent[DownScan];
                yield return down();
                double until = Time.realtimeSinceStartupAsDouble + 1.0;
                while (picker.State.Cursor == from && Time.realtimeSinceStartupAsDouble < until) yield return null;
                if (picker.State.Cursor == from)
                    Debug.Log($"ffx selftest picker: {what} tap {attempt + 1} not seen: Down presses sent {GameInput.PressesSent[DownScan] - sent0}, "
                        + $"current keyboard {Keyboard.current?.name ?? "none"}, current pad {Gamepad.current?.name ?? "none"}, "
                        + $"keyboards {CountDevices<Keyboard>()}, pads {CountDevices<Gamepad>()}, game {picker.State.Mode} ready {picker.State.InputReady}");
            }
            yield return WaitUntil(() => picker.State.InputReady && picker.State.Cursor != from, $"{what} moves the cursor");
            if (_done) yield break;
            int moved = picker.State.Cursor;
            yield return null;
            int markRow = -1;
            for (int i = 0; i < picker.Model.Rows.Count; i++) if (picker.Model.Rows[i].IsCursor) markRow = picker.Model.Rows[i].Row;
            if (markRow != moved) { Finish(false, $"{what}: cursor card {markRow} after the game's cursor moved to {moved}"); yield break; }
            yield return up();
            yield return WaitUntil(() => picker.State.InputReady && picker.State.Cursor == from, $"{what} moves it back");
            if (_done) yield break;
            _passed.Add(what);
        }

        private static int PickTarget(PartyPickerView picker)
        {
            var st = picker.State;
            // the farthest selectable row from the cursor: the walk takes taps, maybe across the wrap
            int best = -1, far = -1;
            for (int r = 0; r < st.Selectable; r++)
            {
                int d = PartyPickerDriver.Distance(st.Cursor, r, st.Rows);
                if (r != st.Cursor && d > far) { far = d; best = r; }
            }
            return best >= 0 ? best : Math.Max(0, st.Cursor);
        }

        private IEnumerator ClickAndOpenPage(GameHost host, PartyPickerView picker, int row, int bit, string name)
        {
            int idx = picker.Model.IndexOfRow(row);
            byte chr = idx >= 0 ? picker.Model.Rows[idx].Character : (byte)0xff;
            if (!picker.ClickForTest(idx)) { Finish(false, $"{name}: click on row {row} refused"); yield break; }
            yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << bit)) != 0, $"{name}: click opens the page");
            if (_done) yield break;
            yield return WaitUpdates(host, 4);
            var s = host.View.Current!;
            if (s.Menus.CurrentPlayer != chr) { Finish(false, $"{name}: page shows chr {s.Menus.CurrentPlayer}, clicked {chr} (row {row})"); yield break; }
            Debug.Log($"ffx selftest picker: {name}: click on row {row} opened the page for chr {chr}");
            _passed.Add($"{name} click");
        }

        private IEnumerator StripSwitch(GameHost host, PartyPickerView picker)
        {
            yield return WaitUntil(() => picker.StripOpen && picker.State.Mode == PickerMode.Page, "Status: the member strip shows");
            if (_done) yield break;
            yield return WaitUntil(() => AllReady(picker), "strip members posed");
            if (_done) yield break;
            yield return Pictures(picker, "status-strip");
            if (_done) yield break;
            var st = picker.State;
            if (st.Selectable < 2) { _passed.Add("strip (1 member)"); yield break; }
            int to = (st.Cursor + st.Selectable - 1) % st.Selectable; // one back: an L1
            byte chr = st.Players[to];
            if (!picker.StripClickForTest(to)) { Finish(false, $"strip click on row {to} refused"); yield break; }
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.CurrentPlayer == chr && picker.State.Cursor == to,
                $"strip switches to row {to} (L1/R1)");
            if (_done) yield break;
            yield return null;
            int toCell = picker.Model.IndexOfRow(to);
            if (toCell < 0 || picker.Stage.MarkOf(toCell) != PartyPickerStage.Mark.Cursor)
            { Finish(false, $"strip outline mark did not follow switch to row {to} (cell {toCell}, mark {picker.Stage.MarkOf(toCell)})"); yield break; }
            for (int i = 0; i < picker.Model.Rows.Count; i++)
                if (i != toCell && picker.Stage.MarkOf(i) != PartyPickerStage.Mark.None)
                { Finish(false, $"strip left stale outline mark on cell {i} ({picker.Stage.MarkOf(i)})"); yield break; }
            Debug.Log($"ffx selftest picker: strip switched to row {to} (chr {chr}) with the game's L1/R1");
            _passed.Add("strip L1/R1");
        }

        private IEnumerator LeavePage(GameHost host, PartyPickerView picker, int bit)
        {
            int serial = ++_waitSerial;
            double next = 0;
            // the Sphere Grid leaves through its quit question (the grid's confirm panel 0xb: Yes is row 0; Cancel opens
            // it, a second Cancel only moves its cursor to No): read the panel and answer Yes
            bool grid = bit == 19;
            var gridPanel = grid ? new SphereGridPanel() : null;
            var gridRecord = grid ? new byte[SphereGridPanel.Bytes] : null;
            while (host.View.Current is { } cs && ((cs.Menus.MainMask & (1u << bit)) != 0 || (cs.Menus.MainMask & 2u) == 0))
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= next)
                {
                    int scan = CancelScan;
                    if (grid && host.Game != null)
                    {
                        int n = host.Game.SphereGridPanel(gridRecord!);
                        if (n >= SphereGridPanel.Bytes && gridPanel!.Parse(gridRecord!, n) && gridPanel.Open
                            && gridPanel.Panel == SphereGridPanel.ConfirmPanel && gridPanel.Handler != 0)
                            scan = gridPanel.Cursor == 0 ? ConfirmScan : UpScan;
                    }
                    if (SelfTestInput.TapIfIdle(host, scan))
                        next = now + (grid ? 0.6 : 0.4);
                }
                if (_stall.Check(now, $"leave page bit {bit}", serial, "back to the option list")) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitUntil(() => picker.State.Mode == PickerMode.None && host.View.Current!.Menus.MainMask == 2u, "option list again");
            yield return WaitSeconds(0.3);
        }

        private IEnumerator ItemsUse(GameHost host, PartyPickerView picker)
        {
            if (!HasOption(host, ItemsId)) { Debug.Log("ffx selftest picker: Items not offered, skipped"); yield break; }
            var s = host.View.Current!;
            int index = -1;
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++) if (s.Menus.MainOptionList[i].Id == ItemsId) index = i;
            yield return WalkMainCursor(host, index);
            if (_done) yield break;
            host.TapUpdates(ConfirmScan);
            yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 3)) != 0, "Items opens");
            if (_done) yield break;
            // Use, then the first item: a curative (Potion) opens the "use on whom" window
            double until = Time.realtimeSinceStartupAsDouble + 4;
            while (Time.realtimeSinceStartupAsDouble < until && picker.State.Mode != PickerMode.Target)
            {
                yield return WaitSeconds(0.45);
                if (picker.State.Mode != PickerMode.Target) SelfTestInput.TapIfIdle(host, ConfirmScan);
            }
            if (picker.State.Mode != PickerMode.Target)
            {
                Debug.Log("ffx selftest picker: Items › Use: the first item opens no target window; skipped");
                yield return LeaveItems(host);
                yield break;
            }
            yield return WaitUntil(() => picker.CardsOpen && picker.State.InputReady && AllReady(picker), "use on whom: cards");
            if (_done) yield break;
            if (Ui.Instance?.Field is { AnyPageOpen: true }) { Finish(false, "use on whom: underlying field page stayed open behind Target cards"); yield break; }
            if (Ui.Instance is { MenuUpForTest: false }) { Finish(false, "use on whom: MenuUp is false while Target cards are open"); yield break; }
            yield return Pictures(picker, "use-on-whom");
            if (_done) yield break;
            var st = picker.State;
            bool all = !st.Single;
            int row = -1;
            for (int r = 0; r < st.Selectable; r++) if (st.CanChoose(r) && r != st.Cursor) { row = r; break; }
            if (all || row < 0)
            {
                Debug.Log($"ffx selftest picker: use on whom: all={all} mask=0x{st.TargetMask:x} cursor={st.Cursor}");
                _passed.Add("use on whom (shown)");
            }
            else
            {
                int idx = picker.Model.IndexOfRow(row);
                if (!picker.ClickForTest(idx)) { Finish(false, $"use on whom: click on row {row} refused"); yield break; }
                // the walk reaches the row (the confirm uses the item; the window stays or closes, as the game decides)
                uint startUpdate = host.View.Current!.Update;
                yield return WaitUntil(() => picker.State.Cursor == row || picker.State.Mode != PickerMode.Target
                    || (!picker.Driver.Busy && unchecked(host.View.Current!.Update - startUpdate) > 30), $"use on whom: cursor walks to row {row}");
                if (_done) yield break;
                Debug.Log($"ffx selftest picker: use on whom: click walked to row {row} and confirmed (mode now {picker.State.Mode})");
                _passed.Add("use on whom click");
            }
            if (picker.State.Mode == PickerMode.Target)
            {
                yield return WaitUntil(() => !picker.Driver.Busy, "use on whom: driver idle");
                if (_done) yield break;
                yield return WaitSeconds(1.1);
                if (!picker.BackForTest()) { Finish(false, "use on whom: Back refused"); yield break; }
                yield return WaitUntil(() => picker.State.Mode != PickerMode.Target, "use on whom: Back closes the window");
                if (_done) yield break;
            }
            yield return LeaveItems(host);
        }

        private IEnumerator LeaveItems(GameHost host)
        {
            int serial = ++_waitSerial;
            double next = 0;
            while (host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 3)) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= next && SelfTestInput.TapIfIdle(host, CancelScan)) next = now + 0.4;
                if (_stall.Check(now, "leave Items", serial, "Items closes")) { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.3);
        }

        private IEnumerator Cycles(GameHost host, PartyPickerView picker)
        {
            var stage = picker.Stage;
            int kept0 = stage.KeptCount, live0 = stage.LiveInstances;
            int rts0 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int gos0 = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            long mem0 = GC.GetTotalMemory(true);
            for (int i = 0; i < _cycles; i++)
            {
                yield return OpenSelect(host, StatusId, measureFirst: false);
                if (_done) yield break;
                yield return WaitUntil(() => AllReady(picker), $"cycle {i}: posed");
                if (_done) yield break;
                yield return WaitUpdates(host, 3);
                if (!picker.BackForTest()) { Finish(false, $"cycle {i}: Back refused"); yield break; }
                yield return WaitUntil(() => picker.State.Mode == PickerMode.None && host.View.Current!.Menus.MainMask == 2u
                    && !stage.Open, $"cycle {i}: closed");
                if (_done) yield break;
                yield return WaitUpdates(host, 6);
            }
            yield return WaitSeconds(0.3);
            int rts1 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int gos1 = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            long mem1 = GC.GetTotalMemory(true);
            string line = $"{_cycles} opens/closes: kept models {kept0}->{stage.KeptCount}, live {live0}->{stage.LiveInstances}, "
                + $"render textures {rts0}->{rts1}, game objects {gos0}->{gos1}, managed {mem0 / 1024} KB->{mem1 / 1024} KB";
            Debug.Log("ffx selftest picker: " + line);
            if (stage.KeptCount > kept0 || stage.LiveInstances > live0 || rts1 > rts0 || gos1 > gos0)
            { Finish(false, "grew over the cycles: " + line); yield break; }
            _passed.Add($"{_cycles} cycles");
        }

        private IEnumerator VerifyLiveX2Toggle(GameHost host, PartyPickerView picker)
        {
            var stage = picker.Stage;
            int rows = picker.Model.Rows.Count;
            bool HasModel(string name)
            {
                bool found = false;
                stage.Staged((m, _) => { if (string.Equals(m, name, StringComparison.OrdinalIgnoreCase)) found = true; });
                return found;
            }
            bool AllReady()
            {
                for (int i = 0; i < rows; i++) if (!stage.Ready(i)) return false;
                return true;
            }
            // Start with FFX-2 OFF -> toggle ON -> OFF -> ON -> OFF while picker stays open; verify swap, pose updates, no leaks.
            Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("", "", true);
            yield return WaitUntil(() => AllReady() && HasModel("c002") && HasModel("c007"), "FFX-2 OFF ready");
            if (_done) yield break;
            if (!string.IsNullOrEmpty(_shotsDir)) yield return Capture("toggle-01-ffx-off.png");

            // Warm both variants once so baseline RT/GO counts include both cached pool entries, then cycle twice and assert no growth.
            Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("x2_c001", "x2_c026", true);
            yield return WaitUntil(() => AllReady() && HasModel("x2_c001") && HasModel("x2_c026"), "FFX-2 ON ready");
            if (_done) yield break;
            long posesOn0 = stage.Poses;
            yield return WaitSeconds(0.25);
            if (stage.Poses <= posesOn0) { Finish(false, "live X2 toggle ON: poses did not advance"); yield break; }
            if (!string.IsNullOrEmpty(_shotsDir)) yield return Capture("toggle-02-x2-on.png");

            int rts0 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int gos0 = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            int kept0 = stage.KeptCount, live0 = stage.LiveInstances;

            for (int cycle = 0; cycle < 3; cycle++)
            {
                Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("", "", true);
                yield return WaitUntil(() => AllReady() && HasModel("c002") && HasModel("c007"), $"toggle cycle {cycle} OFF");
                if (_done) yield break;
                long pOff = stage.Poses;
                yield return WaitSeconds(0.15);
                if (stage.Poses <= pOff) { Finish(false, $"toggle cycle {cycle} OFF: stale pose"); yield break; }

                Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest("x2_c001", "x2_c026", true);
                yield return WaitUntil(() => AllReady() && HasModel("x2_c001") && HasModel("x2_c026"), $"toggle cycle {cycle} ON");
                if (_done) yield break;
                long pOn = stage.Poses;
                yield return WaitSeconds(0.15);
                if (stage.Poses <= pOn) { Finish(false, $"toggle cycle {cycle} ON: stale pose"); yield break; }
            }

            int rts1 = Resources.FindObjectsOfTypeAll<RenderTexture>().Length;
            int gos1 = Resources.FindObjectsOfTypeAll<GameObject>().Length;
            Looks.ModelDetail.ModelDetailSettings.OverrideX2ForTest(null, null, null);
            string summary = $"live X2 toggle (3 cycles): kept {kept0}->{stage.KeptCount}, live {live0}->{stage.LiveInstances}, rts {rts0}->{rts1}, gos {gos0}->{gos1}";
            Debug.Log("ffx selftest picker: " + summary);
            if (stage.KeptCount > kept0 || stage.LiveInstances > live0 || rts1 > rts0 || gos1 > gos0)
                Finish(false, "leaked during live X2 toggle: " + summary);
        }

        private IEnumerator CaptureAllHighlights(GameHost host, PartyPickerView picker)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            picker.Stage.CloseUpForTest = _closeUp;
            PartyPickerStage.CellExtraYawForTest = _yaw;
            int count = picker.Model.Rows.Count;
            picker.Stage.CellExtent(0, out float tMin, out float tMax, out float tShift, out int tVer);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest picker: cell0 extent pMin={0:F3} pMax={1:F3} camShift={2:F3} ver={3} panel={4:F0}x{5:F0} card0={6:F0}x{7:F0} cell={8}x{9} atlas={10}x{11}",
                tMin, tMax, tShift, tVer, picker.PanelBounds.width, picker.PanelBounds.height,
                picker.CardElement(0)?.worldBound.width ?? 0f, picker.CardElement(0)?.worldBound.height ?? 0f,
                picker.Stage.CellWidth, picker.Stage.CellHeight,
                picker.Stage.Atlas != null ? picker.Stage.Atlas.width : 0,
                picker.Stage.Atlas != null ? picker.Stage.Atlas.height : 0));
            bool saved = LiveLook.Classic;
            foreach (bool classic in new[] { false, true })
            {
                LiveLook.Set(classic, "party picker all-cards");
                string look = classic ? "classic" : "remastered";
                yield return WaitSeconds(0.35);
                for (int r = 0; r < count; r++)
                {
                    if (picker.State.Cursor != r)
                    {
                        int step = PartyPickerDriver.Step(picker.State.Cursor, r, picker.State.Rows);
                        if (step != 0) while (!SelfTestInput.TapIfIdle(host, step)) yield return null;
                        yield return WaitUntil(() => picker.State.InputReady && picker.State.Cursor == r, $"walk cursor to {r}");
                        if (_done) yield break;
                        yield return WaitSeconds(0.28);
                    }
                    string who = picker.Model.Rows[r].Name.ToLowerInvariant();
                    yield return Capture($"{++_shot:00}-hi-{r}-{who}-{look}.png");
                }
                // Return cursor to slot 0 (Tidus) and test mouse hover over slot 1 (Wakka)
                if (count >= 2)
                {
                    int guard = 0;
                    while (picker.State.Cursor != 0 && guard++ < count + 2)
                    {
                        int before = picker.State.Cursor;
                        int step = PartyPickerDriver.Step(before, 0, picker.State.Rows);
                        if (step != 0) while (!SelfTestInput.TapIfIdle(host, step)) yield return null;
                        yield return WaitUntil(() => picker.State.InputReady && picker.State.Cursor != before, "walk cursor toward 0");
                        if (_done) yield break;
                    }
                    yield return WaitUntil(() => picker.State.InputReady && picker.State.Cursor == 0, "cursor at 0 for hover check");
                    if (_done) yield break;
                    yield return WaitSeconds(0.28);
                    picker.HoverForTest(1, true);
                    yield return WaitSeconds(0.28);
                    yield return Capture($"{++_shot:00}-hover-1-over-0-{look}.png");
                    picker.HoverForTest(1, false);
                    yield return WaitSeconds(0.2);
                }
            }
            LiveLook.Set(saved, "party picker all-cards");
            yield return WaitSeconds(0.2);
        }

        private IEnumerator Pictures(PartyPickerView picker, string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            // lane B247: --picker-closeup=MODEL draws that member's cell close on the hips in the pictures
            picker.Stage.CloseUpForTest = _closeUp;
            PartyPickerStage.CellExtraYawForTest = _yaw;
            bool saved = LiveLook.Classic;
            foreach (bool classic in new[] { false, true })
            {
                LiveLook.Set(classic, "party picker selftest");
                yield return WaitSeconds(0.35);
                string look = classic ? "classic" : "remastered";
                yield return Capture($"{++_shot:00}-{name}-{look}-a.png");
                yield return null;
                yield return null;
                yield return Capture($"{_shot:00}-{name}-{look}-b.png");
            }
            LiveLook.Set(saved, "party picker selftest");
            yield return WaitSeconds(0.2);
        }

        private IEnumerator WalkMainCursor(GameHost host, int target)
        {
            int serial = ++_waitSerial;
            while (true)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0) { Finish(false, "main menu closed during cursor walk"); yield break; }
                if (s.Menus.MainCursor == target) yield break;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, $"main cursor to {target}", serial, $"at {s.Menus.MainCursor}"))
                { Finish(false, _stall.Message); yield break; }
                int scan = FormationDriver.Step(s.Menus.MainCursor, target, s.Menus.MainOptionList.Count);
                host.TapUpdates(scan == 0 ? DownScan : scan);
                yield return WaitUpdates(host, 6);
            }
        }

        /// <summary>
        /// Lane B250 review: the Triangle menu's open, from the tap to the menu up plus the 30 frames after it (the
        /// party table's first fill): main-thread work per frame (minus present waits) and the bytes allocated.
        /// </summary>
        private IEnumerator MeasureTriangleOpen(GameHost host)
        {
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            bool gcKnown = AllocCounter.Available;
            long gc0 = AllocCounter.TotalBytes();
            double t0 = Time.realtimeSinceStartupAsDouble, upAt = -1, worst = 0, sum = 0;
            int frames = 0, after = 0, worstFrame = 0;
            while (!_done && after < 30 && Time.realtimeSinceStartupAsDouble - t0 < 20)
            {
                yield return null;
                frames++;
                double w = main.Valid && main.Count > 0 ? Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6 : 0;
                sum += w;
                if (w > worst) { worst = w; worstFrame = frames; }
                if (upAt < 0 && host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0)
                    upAt = Time.realtimeSinceStartupAsDouble;
                if (upAt >= 0) after++;
            }
            long gc = gcKnown ? AllocCounter.TotalBytes() - gc0 : -1;
            main.Dispose(); wait.Dispose();
            if (upAt < 0) { Finish(false, "Triangle menu open: not up in 20 s"); yield break; }
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "ffx selftest picker: triangle open: menu up {0:F1} ms after the tap ({1} frames in all), main-work worst {2:F2} ms "
                + "(frame {3}) mean {4:F2} ms, {5}", (upAt - t0) * 1000, frames, worst, worstFrame, frames > 0 ? sum / frames : 0,
                gc >= 0 ? $"gc {gc} B in all" : AllocCounter.NotMeasurable));
        }

        private IEnumerator MeasureCost(string label, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);
            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var own = new List<double>(4096);
            long ticks = 0;
            PartyPickerView.OwnAllocBytes = 0;
            PartyPickerView.RenderCost = t => ticks += t;
            PartyPickerView.PumpCost = t => ticks += t;
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            int frames = 0;
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            PartyPickerView.OwnAllocBytes = 0;
            while (Time.realtimeSinceStartupAsDouble < until && !_done)
            {
                yield return null;
                frames++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long now = AllocCounter.TotalBytes();
                    if (now >= gcLast) { gcBytes += now - gcLast; gcLast = now; } else gcKnown = false;
                }
                own.Add(ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                ticks = 0;
            }
            long ownGc = PartyPickerView.OwnAllocBytes;
            PartyPickerView.RenderCost = null;
            PartyPickerView.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            double fDiv = frames > 0 ? frames : 1.0;
            Debug.Log($"ffx selftest picker: cost {label} frames={frames} main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} "
                + $"picker {Dist(own)} " + (gcKnown ? $"gc {gcBytes / fDiv:F0} B/frame (picker-own {ownGc / fDiv:F1} B/frame)" : AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})", sum / v.Count, At(.95), At(.99), v.Count);
        }

        private static string DistMax(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} max {3:F4} ms (n={4})",
                sum / v.Count, At(.95), At(.99), v[v.Count - 1], v.Count);
        }

        private IEnumerator Capture(string name)
        {
            string path = Path.Combine(_shotsDir!, name);
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(_shotsDir!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest picker: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, () =>
                {
                    var p = Ui.Instance?.Field?.Picker;
                    var h = GameHost.Instance;
                    return p == null ? step : $"{step} (picker {p.Mode}, game {p.State.Mode} rows {p.State.Rows} cursor {p.State.Cursor} "
                        + $"ready {p.State.InputReady} busy {p.Driver.Busy}; down sent {GameInput.PressesSent[DownScan]} "
                        + $"up sent {GameInput.PressesSent[UpScan]}; update {h?.View.Current?.Update}; "
                        + $"mask 0x{h?.View.Current?.Menus.MainMask:x}; {h?.InputState()})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private IEnumerator HurtTwoMembersViaBattle(GameHost host, Ui ui)
        {
            Debug.Log($"ffx selftest picker: starting quick battle ({_battleField},{_battleGroup},{_battleFormation}) at 4x to get one <50% and one <=25% member");
            host.Game!.SetSpeed(4.0);
            host.Game.RequestBattle(_battleField, _battleGroup, _battleFormation);
            double deadline = Time.realtimeSinceStartupAsDouble + 75.0;
            double nextTap = 0, aimedAt = 0;
            int victim = -1;
            int hits = 0;
            while (!_done)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { host.Game.SetSpeed(1.0); Finish(false, "timed out hurting two allies in battle"); yield break; }
                var cs = host.View.Current;
                if (cs == null || !cs.World.Battle) { yield return null; continue; }
                if (HasLowAndCriticalAllies(cs) && cs.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
                    break;
                if (cs.Messages.Count > 0)
                {
                    if (now >= nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan)) nextTap = now + 0.15;
                    yield return null;
                    continue;
                }
                var data = BattleData.Shared;
                if (cs.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
                {
                    if (victim >= 0 && now - aimedAt > 0.35)
                    {
                        aimedAt = now;
                        hits++;
                        Debug.Log($"ffx selftest picker: hit #{hits} on ally battler {victim}");
                        BattleData.Shared.PickTarget?.Invoke(victim, true);
                    }
                    yield return null;
                    continue;
                }
                if (cs.Menus.BattleWindow != 0 && cs.Menus.BattleDepth == 0
                    && data.View.ActingActor == BattleView.NoActor && ui.Battle.PanelOpen && now >= nextTap)
                {
                    int actor = data.View.List.Actor;
                    victim = PickHurtAllyTarget(cs, actor);
                    if (victim >= 0 && SelfTestInput.TapIfIdle(host, ui.Battle.Commands.Cursor > 0 ? UpScan : ConfirmScan))
                    {
                        nextTap = now + 0.15;
                    }
                }
                yield return null;
            }
            if (_done) { host.Game.SetSpeed(1.0); yield break; }
            yield return WaitSeconds(0.25);
            host.Game.RequestBattleWin();
            double returnDeadline = Time.realtimeSinceStartupAsDouble + 35.0;
            double lastTap = 0;
            while (!_done)
            {
                var cs = host.View.Current;
                if (cs != null && !cs.World.Battle && cs.World.PlayerControl
                    && !cs.World.MapLoading && !cs.World.Fading && cs.Menus.MainMask == 0)
                    break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > returnDeadline) { host.Game.SetSpeed(1.0); Finish(false, "timed out returning to field after battle"); yield break; }
                if (cs != null && (cs.World.Battle || cs.Menus.BattleEnd.Open) && now - lastTap > 0.2
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2))
                {
                    lastTap = now;
                }
                yield return null;
            }
            host.Game.SetSpeed(1.0);
            yield return WaitSeconds(0.4);
        }

        private static bool HasLowAndCriticalAllies(Snapshot s)
        {
            bool hasLow = false, hasCrit = false;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Index >= BattleHudView.FirstMonster || b.Dead || b.MaxHp <= 0) continue;
                var st = BattleHudView.ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                if (st == BattleHudView.HpState.Low) hasLow = true;
                else if (st == BattleHudView.HpState.Critical) hasCrit = true;
            }
            return hasLow && hasCrit;
        }

        private static int PickHurtAllyTarget(Snapshot s, int actor)
        {
            bool hasCrit = false, hasLow = false;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Index >= BattleHudView.FirstMonster || b.Dead || b.MaxHp <= 0) continue;
                var st = BattleHudView.ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                if (st == BattleHudView.HpState.Critical) hasCrit = true;
                else if (st == BattleHudView.HpState.Low) hasLow = true;
            }
            int best = -1;
            double bestRatio = double.MaxValue;
            if (!hasCrit)
            {
                // Push an already-hurt (Low) or lowest-ratio non-Critical ally down into <=25% (prefer highest MaxHp if tied).
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Index >= BattleHudView.FirstMonster || b.Dead || b.MaxHp <= 0 || b.Index == actor) continue;
                    var st = BattleHudView.ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                    if (st == BattleHudView.HpState.Critical) continue;
                    double r = (double)b.Hp / b.MaxHp;
                    if (r < bestRatio) { bestRatio = r; best = b.Index; }
                }
            }
            else if (!hasLow)
            {
                // Push a Normal (>=50%) ally down into 26-49% (Low).
                foreach (var b in s.Battlers)
                {
                    if (!b.Exists || b.Index >= BattleHudView.FirstMonster || b.Dead || b.MaxHp <= 0 || b.Index == actor) continue;
                    var st = BattleHudView.ClassifyHp(b.Hp, b.MaxHp, b.Dead);
                    if (st != BattleHudView.HpState.Normal) continue;
                    double r = (double)b.Hp / b.MaxHp;
                    if (r < bestRatio) { bestRatio = r; best = b.Index; }
                }
            }
            if (best < 0)
            {
                // Fallback: pick any living non-actor ally so the actor can pass their turn without deadlocking.
                foreach (var b in s.Battlers)
                    if (b.Exists && b.Index < BattleHudView.FirstMonster && !b.Dead && b.MaxHp > 0 && b.Index != actor)
                        return b.Index;
            }
            return best;
        }

        private void VerifyHurtHpClasses(PartyPickerView picker)
        {
            int lowCount = 0, critCount = 0;
            for (int i = 0; i < picker.Model.Rows.Count; i++)
            {
                var r = picker.Model.Rows[i];
                var card = picker.CardElement(i);
                var bar = card?.Q(className: "picker-hp-bar");
                var lbl = card?.Q<UnityEngine.UIElements.Label>(className: "picker-hp");
                var expect = PartyBars.ClassifyHp(r.Hp, r.MaxHp, r.Ko);
                bool barLow = bar != null && bar.ClassListContains(PartyPickerView.HpLowClass);
                bool barCrit = bar != null && bar.ClassListContains(PartyPickerView.HpCriticalClass);
                bool barKo = bar != null && bar.ClassListContains(PartyPickerView.HpKoClass);
                bool lblLow = lbl != null && lbl.ClassListContains(PartyPickerView.HpLowClass);
                bool lblCrit = lbl != null && lbl.ClassListContains(PartyPickerView.HpCriticalClass);
                bool lblKo = lbl != null && lbl.ClassListContains(PartyPickerView.HpKoClass);
                Debug.Log($"ffx selftest picker: hurt card {i} {r.Name} hp={r.Hp}/{r.MaxHp} state={expect} "
                    + $"bar(low={barLow},crit={barCrit},ko={barKo}) lbl(low={lblLow},crit={lblCrit},ko={lblKo})");
                if (barLow != (expect == BattleHudView.HpState.Low) || barCrit != (expect == BattleHudView.HpState.Critical)
                    || barKo != (expect == BattleHudView.HpState.Ko) || lblLow != barLow || lblCrit != barCrit || lblKo != barKo)
                {
                    Finish(false, $"hurt card {i} ({r.Name} {r.Hp}/{r.MaxHp}) class mismatch for {expect}");
                    return;
                }
                if (expect == BattleHudView.HpState.Low) lowCount++;
                else if (expect == BattleHudView.HpState.Critical) critCount++;
            }
            if (lowCount == 0 || critCount == 0)
                Finish(false, $"expected both Low (<50%) and Critical (<=25%) members in picker, got low={lowCount} crit={critCount}");
        }

        private static bool TryHex8(string hex, out byte[] bytes)
        {
            bytes = new byte[8];
            string clean = hex.Trim();
            if (clean.Length != 16) return false;
            for (int i = 0; i < 8; i++)
                if (!byte.TryParse(clean.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i])) return false;
            return true;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            _input?.Dispose();
            _input = null;
            PartyPickerView.RenderCost = null;
            PartyPickerView.PumpCost = null;
            if (_firstOpenWorst >= 0) why += string.Format(CultureInfo.InvariantCulture, "; first open worst {0:F2} ms", _firstOpenWorst);
            Debug.Log($"ffx selftest picker: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
