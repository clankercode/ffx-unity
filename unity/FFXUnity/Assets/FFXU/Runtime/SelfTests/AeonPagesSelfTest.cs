// FFXU (lane B211, aeon-pages): the live check of the styled Triangle › Aeons and Customize pages.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-aeon-pages --devsave=N [--aeon-shots=DIR] [--aeon-cost=S] [--customize-id=N] [--aeon-need=aeons,customize]</c>
    /// (lane B211). From the field it opens Triangle › Aeons, checks the panel's bounds and both looks, clicks every aeon
    /// in the roster (the game's L1/R1) and logs what the tile shows (the posed model or the initial), checks that hover
    /// only highlights, opens Attributes and Abilities by their tabs, hovers a row (its cost), steps the list with the
    /// wheel and the game's own Down key, clicks a stat the aeon can grow and answers the game's yes/no with No, then
    /// leaves with Back. Then Customize: a gear row's click opens its abilities (cost card, B80 compare pane), a usable
    /// ability's click is answered No and the piece must be unchanged, and Back. After the menu is shut the game's save
    /// must hold the stats the page drew for every aeon. <c>--aeon-cost=S</c> measures S seconds shut and S open (the
    /// pages' own ticks must be 0 shut). Every step fails after 5 s without progress.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class AeonPagesSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, DownScan = 0xd0;
        private const int AeonsId = 5, CustomizeIdDefault = 7;
        private const int AeonsBit = ExtraMenusState.SlotAeons, CustomizeBit = ExtraMenusState.SlotCustomize;
        private const double StallSeconds = 5.0;
        private const string Tag = "ffx selftest aeon-pages: ";

        private string? _shotsDir;
        private double _costSeconds;
        private int _customizeId;
        private bool _needAeons, _needCustomize;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("AeonPages");
        // the stats the page drew per aeon (save member index → the stat card's ten strings)
        private readonly Dictionary<int, string[]> _drawn = new();
        private readonly List<string> _notes = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-aeon-pages") || GameSettings.Arg("selftest-aeon-pages") != null)
                new GameObject("AeonPages self-check").AddComponent<AeonPagesSelfTest>();
        }

        private void Awake()
        {
            string? raw = GameSettings.Arg("aeon-shots");
            _shotsDir = string.IsNullOrEmpty(raw) ? null : Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("aeon-cost", 0)));
            _customizeId = GameSettings.Int("customize-id", CustomizeIdDefault);
            string need = GameSettings.Arg("aeon-need") ?? "";
            _needAeons = need.IndexOf("aeons", StringComparison.OrdinalIgnoreCase) >= 0;
            _needCustomize = need.IndexOf("customize", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private IEnumerator Start()
        {
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu)
                    break;
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);
            var first = host!.View.Current!;
            Debug.Log(Tag + $"field ready map={first.World.Map} story={first.World.Story} screen={Screen.width}x{Screen.height} "
                + $"look={(LiveLook.Classic ? "classic" : "remastered")}");
            bool savedClassic = LiveLook.Classic;

            // Lane B392: wait for background startup aeon preload (unless disabled) and log its boot/memory cost.
            if (!GameSettings.Flag("no-aeon-preload"))
            {
                double preloadDeadline = Time.realtimeSinceStartupAsDouble + 45.0;
                while (!AeonModelCache.PreloadDone && Time.realtimeSinceStartupAsDouble < preloadDeadline)
                    yield return null;
                Debug.Log(Tag + string.Format(CultureInfo.InvariantCulture,
                    "aeon-preload done={0} ready={1}/{2} failed={3} time={4:F2}s alloc=+{5:F1}MB gfx=+{6:F1}MB managed=+{7:F1}MB max-tick={8:F2}ms total-main={9:F1}ms yielded={10}",
                    AeonModelCache.PreloadDone, AeonModelCache.ReadyCount, AeonModelCache.AllModels.Length,
                    AeonModelCache.FailedCount, AeonModelCache.PreloadSeconds,
                    AeonModelCache.PreloadAllocatedBytes / (1024.0 * 1024.0),
                    AeonModelCache.PreloadGfxBytes / (1024.0 * 1024.0),
                    AeonModelCache.PreloadManagedBytes / (1024.0 * 1024.0),
                    AeonModelCache.MaxTickMs, AeonModelCache.TotalMainMs, AeonModelCache.YieldedTicks));
                if (!AeonModelCache.PreloadDone)
                { Finish(false, $"aeon preload did not finish in 45 s ({AeonModelCache.ReadyCount}/{AeonModelCache.AllModels.Length})"); yield break; }
            }

            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", ui!, _costSeconds);
                if (_done) yield break;
            }

            // the Triangle menu and its options
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0
                && cs.Menus.MainOptionList.Count > 0, "Triangle menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.4);
            LogOptions(host.View.Current!, ui!);

            bool aeonsDone = false, customizeDone = false;
            int aeonsRow = GameSettings.Flag("aeon-skip-aeons") ? -1 : FindOption(host.View.Current!, ui!, AeonsId, null);
            if (aeonsRow >= 0)
            {
                yield return OpenSection(host, ui!, aeonsRow, AeonsBit, () => ui!.Field.Aeons.Open
                    && ui.Field.Aeons.State.Open && ui.Field.Aeons.State.Slot == ExtraMenusState.SlotAeons, "Aeons");
                if (_done) yield break;
                yield return CheckAeons(host, ui!, aeonsRow);
                if (_done) yield break;
                aeonsDone = true;
            }
            else if (_needAeons) { Finish(false, "no enabled Aeons option in the Triangle menu"); yield break; }
            else _notes.Add("no Aeons option (no aeon yet)");

            int customizeRow = FindOption(host.View.Current!, ui!, _customizeId, "Custom");
            if (customizeRow >= 0)
            {
                yield return OpenSection(host, ui!, customizeRow, CustomizeBit, () => ui!.Field.Customize.Open
                    && ui.Field.Customize.State.Open && ui.Field.Customize.State.Slot == ExtraMenusState.SlotCustomize, "Customize");
                if (_done) yield break;
                yield return CheckCustomize(host, ui!);
                if (_done) yield break;
                customizeDone = true;
            }
            else if (_needCustomize) { Finish(false, "no enabled Customize option in the Triangle menu"); yield break; }
            else _notes.Add("no Customize option");

            if (!aeonsDone && !customizeDone) { Finish(false, "neither Aeons nor Customize could be opened"); yield break; }

            // shut the Triangle menu as the player does
            double closeDeadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (host.View.Current is { } cs2 && cs2.Menus.MainMask != 0 && Time.realtimeSinceStartupAsDouble < closeDeadline)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUpdates(host, 10);
            }
            if (host.View.Current is { } end && end.Menus.MainMask != 0)
            { Finish(false, $"the Triangle menu stayed open (mask 0x{end.Menus.MainMask:x})"); yield break; }
            yield return WaitUpdates(host, 6);
            if (ui!.Field.Aeons.Open || ui.Field.Customize.Open) { Finish(false, "a styled page stayed open after the menu shut"); yield break; }

            // the game's save after the menu: the stats as drawn
            var after = host.View.Current!;
            int checkedAeons = 0;
            foreach (var kv in _drawn)
            {
                if (kv.Key >= after.Save.Members.Count) { Finish(false, $"aeon {kv.Key} is not in the save"); yield break; }
                var m = after.Save.Members[kv.Key];
                string? bad = ReadBack(kv.Value, m);
                if (bad != null) { Finish(false, $"aeon {kv.Key} reads back unlike the page: {bad}"); yield break; }
                checkedAeons++;
            }

            if (aeonsDone && GameSettings.Flag("aeons-review-parity"))
            {
                yield return RunReviewParity(host, ui!, aeonsRow);
                if (_done) yield break;
            }

            LiveLook.Set(savedClassic, "aeon pages selftest restore");
            Finish(true, $"aeons={_drawn.Count} readback={checkedAeons} customize={customizeDone} "
                + (_notes.Count > 0 ? "notes: " + string.Join("; ", _notes) : ""));
        }

        // ---- Aeons ----

        private IEnumerator CheckAeons(GameHost host, Ui ui, int aeonsRow)
        {
            var page = ui.Field.Aeons;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus != 0, "Aeons page settles");
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            CheckBounds("Aeons", page);
            if (_done) yield break;
            var st = page.State;
            Debug.Log(Tag + $"aeons open focus={st.Focus} aeons={st.AeonCount} pos={st.AeonPos} tabs={page.Model.TabCount} "
                + $"tutorial={st.Tutorial} | {page.Summary}");
            yield return Looks(page, "aeons");
            if (_done) yield break;

            // every aeon in the roster, by a click on its row (the game's L1/R1)
            int count = st.AeonCount;
            if (count <= 0) { Finish(false, "the Aeons page lists no aeon"); yield break; }

            // Lane B392: fast-scroll through every aeon (2 full laps via Down) and verify 0 placeholder-letter frames.
            if (count > 1 && !st.Tutorial && AeonModelCache.PreloadDone)
            {
                int letterFrames = 0, loadingFrames = 0, totalFrames = 0, steps = 0;
                int laps = Math.Min(count * 2, 20);
                for (int i = 0; i < laps; i++)
                {
                    int before = page.State.AeonPos;
                    double stepBy = Time.realtimeSinceStartupAsDouble + 2.0;
                    while (!SelfTestInput.TapIfIdle(host, DownScan) && Time.realtimeSinceStartupAsDouble < stepBy)
                    {
                        totalFrames++;
                        if (page.TileKind == "initial") letterFrames++;
                        else if (page.TileKind == "loading") loadingFrames++;
                        yield return null;
                    }
                    while (page.State.AeonPos == before && Time.realtimeSinceStartupAsDouble < stepBy)
                    {
                        totalFrames++;
                        if (page.TileKind == "initial") letterFrames++;
                        else if (page.TileKind == "loading") loadingFrames++;
                        yield return null;
                    }
                    if (page.State.AeonPos != before) steps++;
                    // Check the frame immediately after the aeon changed as well.
                    for (int f = 0; f < 2; f++)
                    {
                        totalFrames++;
                        if (page.TileKind == "initial") letterFrames++;
                        else if (page.TileKind == "loading") loadingFrames++;
                        yield return null;
                    }
                }
                Debug.Log(Tag + $"fast-scroll: steps={steps}/{laps} frames={totalFrames} letter-frames={letterFrames} loading-frames={loadingFrames}");
                if (steps < count) { Finish(false, $"fast-scroll moved only {steps}/{laps} steps"); yield break; }
                if (letterFrames > 0 || loadingFrames > 0)
                { Finish(false, $"fast-scroll showed {letterFrames} letter frame(s) and {loadingFrames} loading frame(s) after preload"); yield break; }
            }

            int start = page.State.AeonPos;
            for (int k = 0; k < count; k++)
            {
                int pos = (start + k) % count;
                if (page.State.AeonPos != pos)
                {
                    page.ClickRowForTest(pos);
                    yield return WaitUntil(() => page.State.AeonPos == pos && !page.Driver.Busy, $"aeon click to {pos}");
                    if (_done) yield break;
                }
                yield return WaitTile(page, $"aeon {pos}");
                if (_done) yield break;
                RecordAeon(page, pos);
                if (_done) yield break;
                yield return Capture($"aeon-{pos:00}-{Safe(page.Model.AeonName)}.png");
            }

            // hover highlights only
            int hover = (page.State.AeonPos + 1) % count;
            if (count > 1)
            {
                int before = page.State.AeonPos;
                uint ctrl = page.State.Ctrl;
                page.SetHover(hover);
                yield return WaitUpdates(host, 8);
                // the highlight comes with the page's next rebuild: wait for it (a slow frame is not a failure)
                double hoverBy = Time.realtimeSinceStartupAsDouble + StallSeconds;
                bool lit = RosterLit(page, hover);
                while (!lit && Time.realtimeSinceStartupAsDouble < hoverBy)
                {
                    if (page.HoverForTest != hover) page.SetHover(hover);
                    yield return null;
                    lit = RosterLit(page, hover);
                }
                if (page.State.AeonPos != before || page.Driver.Busy) { Finish(false, $"hover moved the game (pos {before} -> {page.State.AeonPos})"); yield break; }
                if (!lit)
                {
                    Finish(false, $"hover did not highlight roster row {hover} (page hover {page.HoverForTest}, "
                        + $"dialog {page.State.DialogPresent}, roster {page.Model.Roster.Count})");
                    yield break;
                }
                page.ClearHover(hover);
                Debug.Log(Tag + $"hover row {hover}: highlighted, game pos stays {before} (ctrl 0x{ctrl:x})");
            }

            // the views by their tabs: Attributes, then Yojimbo/refused Abilities (if present), then Abilities
            int stats = TabOf(page, ExtraMenusState.CommandStats), growth = TabOf(page, ExtraMenusState.CommandGrowth);
            if (stats >= 0)
            {
                yield return OpenView(page, stats, ExtraMenusState.FocusAeonStats, "Attributes");
                if (_done) yield break;
                yield return CheckStatsView(host, page);
                if (_done) yield break;
                // Lane B392: mouse-only prev/next aeon button inside Attributes switches aeon and stays on Attributes
                if (count > 1 && !page.State.Tutorial)
                {
                    int beforePos = page.State.AeonPos;
                    page.StepAeonForTest(+1);
                    yield return WaitDriven(page, () => page.State.AeonPos != beforePos
                        && page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "Attributes next-aeon button");
                    if (_done) yield break;
                    Debug.Log(Tag + $"Attributes next-aeon button: pos {beforePos} -> {page.State.AeonPos} ('{page.Model.AeonName}') stayed in Attributes");
                }
            }
            else _notes.Add("no Attributes tab");

            // Lane B392: check Yojimbo / Magus Sisters' reachable Abilities tab if any non-learning aeon is in the roster.
            int refusedPos = -1;
            for (int i = 0; i < page.State.AeonCount; i++)
                if (ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, page.State.Roster[i])) { refusedPos = i; break; }
            if (growth >= 0 && refusedPos >= 0 && !page.State.Tutorial)
            {
                if (page.State.AeonPos != refusedPos || page.State.Focus != ExtraMenusState.FocusAeonList)
                {
                    page.ClickAeonForTest(refusedPos);
                    yield return WaitDriven(page, () => page.State.AeonPos == refusedPos
                        && page.State.Focus == ExtraMenusState.FocusAeonList && !page.Driver.Busy, $"aeon click to refused {refusedPos}");
                    if (_done) yield break;
                }
                page.ClickTabForTest(growth);
                yield return WaitUntil(() => page.RefusedAbilitiesShown && !page.Driver.Busy, "Yojimbo Abilities tab reachable");
                if (_done) yield break;
                yield return WaitSeconds(0.25);
                if (page.Model.EmptyMessage.IndexOf("can't learn abilities", StringComparison.OrdinalIgnoreCase) < 0)
                { Finish(false, $"Yojimbo Abilities message unexpected: '{page.Model.EmptyMessage}'"); yield break; }
                Debug.Log(Tag + $"Yojimbo/refused Abilities view ('{page.Model.AeonName}'): '{page.Model.EmptyMessage}'");
                yield return Looks(page, "yojimbo-abilities");
                if (_done) yield break;
                // Back leaves cleanly to Roster (still open, not exiting Aeons).
                page.BackForTest();
                yield return WaitUntil(() => !page.RefusedAbilitiesShown && page.Open
                    && page.State.Focus == ExtraMenusState.FocusAeonList && !page.Driver.Busy, "Yojimbo Abilities Back to roster");
                if (_done) yield break;
                Debug.Log(Tag + "Yojimbo/refused Abilities: 1 Back returned cleanly to Roster");
            }

            if (growth >= 0 && page.Model.TabRefused[growth])
            {
                int learner = -1;
                for (int i = 0; i < page.State.AeonCount; i++)
                    if (!ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, page.State.Roster[i])) { learner = i; break; }
                if (learner < 0) { _notes.Add("no aeon here can learn abilities"); growth = -1; }
                else
                {
                    page.ClickAeonForTest(learner);
                    yield return WaitUntil(() => page.State.AeonPos == learner && !page.Driver.Busy, $"aeon click to {learner}");
                    if (_done) yield break;
                }
            }
            if (growth >= 0)
            {
                yield return OpenView(page, growth, ExtraMenusState.FocusAeonGrowth, "Abilities");
                if (_done) yield break;
                yield return CheckListView(host, page, "abilities");
                if (_done) yield break;
                if (_costSeconds > 0)
                {
                    yield return MeasureCost("open", ui, _costSeconds);
                    if (_done) yield break;
                }
            }
            else _notes.Add("no Abilities tab");

            // lane B373 (owner report 2251): fast Abilities <-> Attributes clicks send nothing the game is not waiting for.
            // The story tutorial drives the Aeons steps itself, so there the storm would say nothing about the driver.
            if (page.State.Tutorial && growth >= 0 && stats >= 0 && !page.Model.TabRefused[growth])
                _notes.Add("the tutorial drives the Aeons steps: no tab storm");
            else if (growth >= 0 && stats >= 0 && !page.Model.TabRefused[growth])
            {
                yield return TabStorm(host, page, growth, stats, 20, 12);
                if (_done) yield break;
            }

            // Lane B392: one-Back from Roster leaves Aeons (mouse Back button): first back out of any open view to Roster.
            if (page.State.Focus is ExtraMenusState.FocusAeonGrowth or ExtraMenusState.FocusAeonStats)
            {
                page.BackForTest();
                yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList && !page.Driver.Busy, "Back from view to Roster");
                if (_done) yield break;
            }
            page.BackForTest();
            yield return WaitUntil(() => !page.Open, "Mouse 1-Back leaves Aeons from Roster");
            if (_done) yield break;
            Debug.Log(Tag + $"Aeons closed by 1 mouse Back from Roster; menu mask 0x{host.View.Current?.Menus.MainMask:x}");
            yield return WaitSeconds(0.3);

            // Lane B392: keyboard-only and gamepad-only live verification (tabs, roster, 1-Back leaves).
            if (!st.Tutorial && count > 1 && growth >= 0 && stats >= 0)
            {
                yield return CheckDeviceOnlyRuns(host, ui, aeonsRow);
                if (_done) yield break;
            }
        }

        private IEnumerator CheckDeviceOnlyRuns(GameHost host, Ui ui, int aeonsRow)
        {
            var page = ui.Field.Aeons;
            using var input = new SelfTestInput("aeons-kb", "aeons-pad");

            // 1. Keyboard-only: reopen Aeons, Right -> Abilities (or Yojimbo), Right -> Attributes, Right -> Status, Down -> next aeon, X (1-Back) -> leaves!
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open
                && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (keyboard)");
            if (_done) yield break;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusAeonList, "Aeons keyboard settles");
            if (_done) yield break;

            int kbBeforePos = page.State.AeonPos;
            yield return input.Tap(Key.DownArrow, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.AeonPos != kbBeforePos, "keyboard Down changes aeon");
            if (_done) yield break;

            yield return input.Tap(Key.RightArrow);
            yield return WaitUntil(() => (page.State.Focus == ExtraMenusState.FocusAeonGrowth || page.RefusedAbilitiesShown) && !page.Driver.Busy,
                "keyboard Right opens Abilities");
            if (_done) yield break;

            yield return input.Tap(Key.RightArrow);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy,
                "keyboard Right opens Attributes");
            if (_done) yield break;

            yield return input.Tap(Key.RightArrow);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList && !page.RefusedAbilitiesShown && !page.Driver.Busy,
                "keyboard Right returns to Status/Roster");
            if (_done) yield break;

            yield return input.Tap(Key.X);
            yield return WaitUntil(() => !page.Open, "keyboard 1-Back (X) leaves Aeons");
            if (_done) yield break;
            Debug.Log(Tag + "keyboard-only PASS: Down aeon, Right tabs (Abilities -> Attributes -> Status), 1-Back (X) leaves");
            yield return WaitSeconds(0.3);

            // 2. Gamepad-only: reopen Aeons, DpadRight -> Abilities, DpadRight -> Attributes, DpadRight -> Status, DpadDown -> next aeon, East (1-Back) -> leaves!
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open
                && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (gamepad)");
            if (_done) yield break;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusAeonList, "Aeons gamepad settles");
            if (_done) yield break;

            int padBeforePos = page.State.AeonPos;
            yield return input.TapPad(GamepadButton.DpadDown, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.AeonPos != padBeforePos, "gamepad DpadDown changes aeon");
            if (_done) yield break;

            yield return input.TapPad(GamepadButton.DpadRight);
            yield return WaitUntil(() => (page.State.Focus == ExtraMenusState.FocusAeonGrowth || page.RefusedAbilitiesShown) && !page.Driver.Busy,
                "gamepad DpadRight opens Abilities");
            if (_done) yield break;

            yield return input.TapPad(GamepadButton.DpadRight);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy,
                "gamepad DpadRight opens Attributes");
            if (_done) yield break;

            yield return input.TapPad(GamepadButton.DpadRight);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList && !page.RefusedAbilitiesShown && !page.Driver.Busy,
                "gamepad DpadRight returns to Status/Roster");
            if (_done) yield break;

            yield return input.TapPad(GamepadButton.East);
            yield return WaitUntil(() => !page.Open, "gamepad 1-Back (East) leaves Aeons");
            if (_done) yield break;
            Debug.Log(Tag + "gamepad-only PASS: DpadDown aeon, DpadRight tabs (Abilities -> Attributes -> Status), 1-Back (East) leaves");
            yield return WaitSeconds(0.3);
        }

        // ---- review parity walk (--aeons-review-parity): teach ability + raise stat per device, Magus Sisters, x4 double-Back, F7 + reload ----

        private IEnumerator RunReviewParity(GameHost host, Ui ui, int aeonsRow)
        {
            var page = ui.Field.Aeons;
            using var input = new SelfTestInput("review-kb", "review-pad");

            // 1. Magus Sisters (Cindy refused Abilities + Mindy Status) in both looks
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open
                && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (review)");
            if (_done) yield break;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusAeonList, "review open settles");
            if (_done) yield break;
            int growth = TabOf(page, ExtraMenusState.CommandGrowth);
            int stats = TabOf(page, ExtraMenusState.CommandStats);
            int status = TabOf(page, ExtraMenusState.CommandStatus);

            int cindyPos = FindAeonPos(page.State, 15);
            if (cindyPos >= 0 && growth >= 0)
            {
                page.ClickAeonForTest(cindyPos);
                yield return WaitDriven(page, () => page.State.AeonPos == cindyPos && !page.Driver.Busy, "review click Cindy");
                if (_done) yield break;
                page.ClickTabForTest(growth);
                yield return WaitUntil(() => page.RefusedAbilitiesShown && !page.Driver.Busy, "Cindy Abilities refused view");
                if (_done) yield break;
                if (page.Model.EmptyMessage.IndexOf("can't learn abilities", StringComparison.OrdinalIgnoreCase) < 0)
                { Finish(false, $"Cindy Abilities message unexpected: '{page.Model.EmptyMessage}'"); yield break; }
                yield return Looks(page, "magus-cindy-abilities");
                if (_done) yield break;
                page.BackForTest();
                yield return WaitUntil(() => !page.RefusedAbilitiesShown && page.Open && page.State.Focus == ExtraMenusState.FocusAeonList, "Cindy Back to roster");
                if (_done) yield break;
                Debug.Log(Tag + $"review: Magus Sisters Cindy refused Abilities PASS ('{page.Model.AeonName}')");
            }
            int mindyPos = FindAeonPos(page.State, 17);
            if (mindyPos >= 0)
            {
                page.ClickAeonForTest(mindyPos);
                yield return WaitDriven(page, () => page.State.AeonPos == mindyPos && !page.Driver.Busy, "review click Mindy");
                if (_done) yield break;
                yield return Looks(page, "magus-mindy-status");
                if (_done) yield break;
            }

            // 2. Mouse-only: teach an ability, flip aeon staying in Abilities, raise a stat, flip aeon staying in Attributes, Status, 1-Back leaves
            page.ClickAeonForTest(0); // Valefor
            yield return WaitDriven(page, () => page.State.AeonPos == 0 && !page.Driver.Busy, "mouse select Valefor");
            if (_done) yield break;
            page.ClickTabForTest(growth);
            yield return WaitDriven(page, () => page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "mouse open Abilities");
            if (_done) yield break;
            int mouseAbRow = FindLearnableRow(page);
            if (mouseAbRow < 0) { Finish(false, "mouse: no learnable ability found on Valefor"); yield break; }
            string mouseAbName = RowName(page, mouseAbRow);
            page.ClickRowForTest(mouseAbRow);
            yield return WaitUntil(() => page.State.DialogPresent && page.DialogShown && !page.Driver.Busy, "mouse teach Yes/No");
            if (_done) yield break;
            page.AnswerForTest(true);
            yield return WaitUntil(() => page.State.DialogPresent && !page.State.DialogChoices && page.DialogShown && !page.Driver.Busy, "mouse teach OK notice");
            if (_done) yield break;
            page.AnswerForTest(true);
            yield return WaitUntil(() => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "mouse teach done");
            if (_done) yield break;
            if (!IsRowLearnt(page, mouseAbRow)) { Finish(false, $"mouse: ability '{mouseAbName}' not marked Learnt after teaching"); yield break; }
            int beforeMouseAbAeon = page.State.AeonPos;
            page.StepAeonForTest(+1);
            yield return WaitDriven(page, () => page.State.AeonPos != beforeMouseAbAeon && page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "mouse next-aeon in Abilities");
            if (_done) yield break;
            page.ClickTabForTest(stats);
            yield return WaitDriven(page, () => page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "mouse open Attributes");
            if (_done) yield break;
            int mouseStat = FindAffordableStat(page.State);
            if (mouseStat < 0) { Finish(false, "mouse: no affordable stat found"); yield break; }
            uint mouseStatBefore = page.State.StatInfo[mouseStat].Value;
            page.ClickRowForTest(mouseStat);
            yield return WaitUntil(() => page.State.DialogPresent && page.DialogShown && !page.Driver.Busy, "mouse stat Yes/No");
            if (_done) yield break;
            page.AnswerForTest(true);
            yield return WaitUntil(() => page.State.DialogPresent && !page.State.DialogChoices && page.DialogShown && !page.Driver.Busy, "mouse stat OK notice");
            if (_done) yield break;
            page.AnswerForTest(true);
            yield return WaitUntil(() => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "mouse stat done");
            if (_done) yield break;
            if (page.State.StatInfo[mouseStat].Value <= mouseStatBefore)
            { Finish(false, $"mouse: stat {mouseStat} did not increase ({mouseStatBefore} -> {page.State.StatInfo[mouseStat].Value})"); yield break; }
            uint mouseStatAfter = page.State.StatInfo[mouseStat].Value;
            page.ClickTabForTest(status);
            yield return WaitDriven(page, () => page.State.Focus == ExtraMenusState.FocusAeonList && !page.Driver.Busy, "mouse return to Status");
            if (_done) yield break;
            page.BackForTest();
            yield return WaitUntil(() => !page.Open, "mouse 1-Back leaves");
            if (_done) yield break;
            Debug.Log(Tag + $"review mouse-only PASS: taught '{mouseAbName}', raised stat[{mouseStat}] {mouseStatBefore}->{mouseStatAfter}, next-aeon in Abilities, 1-Back leaves");
            yield return WaitSeconds(0.25);

            // 3. Keyboard-only: reopen, Right -> Abilities, D (R1) flips aeon staying in Abilities, teach ability, Right -> Attributes, S (L1) flips aeon, raise stat, Right -> Status, X (1-Back) leaves
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (review kb)");
            if (_done) yield break;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusAeonList, "review kb settles");
            if (_done) yield break;
            yield return input.Tap(Key.RightArrow);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "kb Right -> Abilities");
            if (_done) yield break;
            int kbAbBeforePos = page.State.AeonPos;
            yield return input.Tap(Key.D);
            yield return WaitUntil(() => page.State.AeonPos != kbAbBeforePos && page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "kb D (R1) flips aeon in Abilities");
            if (_done) yield break;
            int kbAbRow = FindLearnableRow(page);
            if (kbAbRow < 0) { Finish(false, "kb: no learnable ability found"); yield break; }
            string kbAbName = RowName(page, kbAbRow);
            yield return MoveListCursor(input, page, kbAbRow, usePad: false, "kb ability cursor");
            if (_done) yield break;
            yield return input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && page.State.DialogChoices && page.DialogShown, "kb teach Yes/No");
            if (_done) yield break;
            yield return input.Tap(Key.UpArrow, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogCursor == 0, "kb Yes cursor");
            if (_done) yield break;
            yield return input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && !page.State.DialogChoices && page.DialogShown, "kb teach OK notice");
            if (_done) yield break;
            yield return input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusAeonGrowth, "kb teach done");
            if (_done) yield break;
            if (!IsRowLearnt(page, kbAbRow)) { Finish(false, $"kb: ability '{kbAbName}' not marked Learnt"); yield break; }
            yield return input.Tap(Key.RightArrow);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "kb Right -> Attributes");
            if (_done) yield break;
            int kbStatBeforePos = page.State.AeonPos;
            yield return input.Tap(Key.S);
            yield return WaitUntil(() => page.State.AeonPos != kbStatBeforePos && page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "kb S (L1) flips aeon in Attributes");
            if (_done) yield break;
            int kbStat = FindAffordableStat(page.State);
            if (kbStat < 0) { Finish(false, "kb: no affordable stat found"); yield break; }
            uint kbStatBefore = page.State.StatInfo[kbStat].Value;
            yield return MoveListCursor(input, page, kbStat, usePad: false, "kb stat cursor");
            if (_done) yield break;
            yield return input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && page.State.DialogChoices && page.DialogShown, "kb stat Yes/No");
            if (_done) yield break;
            yield return input.Tap(Key.UpArrow, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogCursor == 0, "kb stat Yes cursor");
            if (_done) yield break;
            yield return input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && !page.State.DialogChoices && page.DialogShown, "kb stat OK notice");
            if (_done) yield break;
            yield return input.Tap(Key.Enter, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusAeonStats, "kb stat done");
            if (_done) yield break;
            if (page.State.StatInfo[kbStat].Value <= kbStatBefore)
            { Finish(false, $"kb: stat {kbStat} did not increase ({kbStatBefore} -> {page.State.StatInfo[kbStat].Value})"); yield break; }
            uint kbStatAfter = page.State.StatInfo[kbStat].Value;
            yield return input.Tap(Key.RightArrow);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList && !page.Driver.Busy, "kb Right -> Status");
            if (_done) yield break;
            yield return input.Tap(Key.X);
            yield return WaitUntil(() => !page.Open, "kb 1-Back (X) leaves");
            if (_done) yield break;
            Debug.Log(Tag + $"review keyboard-only PASS: D/S aeon switch in sub-views, taught '{kbAbName}', raised stat[{kbStat}] {kbStatBefore}->{kbStatAfter}, 1-Back leaves");
            yield return WaitSeconds(0.25);

            // 4. Gamepad-only: reopen, DpadRight -> Abilities, R1 flips aeon staying in Abilities, teach ability, DpadRight -> Attributes, L1 flips aeon, raise stat, DpadRight -> Status, East (1-Back) leaves
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (review pad)");
            if (_done) yield break;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusAeonList, "review pad settles");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.DpadRight);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "pad DpadRight -> Abilities");
            if (_done) yield break;
            int padAbBeforePos = page.State.AeonPos;
            yield return input.TapPad(GamepadButton.RightShoulder);
            yield return WaitUntil(() => page.State.AeonPos != padAbBeforePos && page.State.Focus == ExtraMenusState.FocusAeonGrowth && !page.Driver.Busy, "pad R1 flips aeon in Abilities");
            if (_done) yield break;
            int padAbRow = FindLearnableRow(page);
            if (padAbRow < 0) { Finish(false, "pad: no learnable ability found"); yield break; }
            string padAbName = RowName(page, padAbRow);
            yield return MoveListCursor(input, page, padAbRow, usePad: true, "pad ability cursor");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && page.State.DialogChoices && page.DialogShown, "pad teach Yes/No");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.DpadUp, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogCursor == 0, "pad Yes cursor");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && !page.State.DialogChoices && page.DialogShown, "pad teach OK notice");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusAeonGrowth, "pad teach done");
            if (_done) yield break;
            if (!IsRowLearnt(page, padAbRow)) { Finish(false, $"pad: ability '{padAbName}' not marked Learnt"); yield break; }
            yield return input.TapPad(GamepadButton.DpadRight);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "pad DpadRight -> Attributes");
            if (_done) yield break;
            int padStatBeforePos = page.State.AeonPos;
            yield return input.TapPad(GamepadButton.LeftShoulder);
            yield return WaitUntil(() => page.State.AeonPos != padStatBeforePos && page.State.Focus == ExtraMenusState.FocusAeonStats && !page.Driver.Busy, "pad L1 flips aeon in Attributes");
            if (_done) yield break;
            int padStat = FindAffordableStat(page.State);
            if (padStat < 0) { Finish(false, "pad: no affordable stat found"); yield break; }
            uint padStatBefore = page.State.StatInfo[padStat].Value;
            yield return MoveListCursor(input, page, padStat, usePad: true, "pad stat cursor");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && page.State.DialogChoices && page.DialogShown, "pad stat Yes/No");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.DpadUp, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogCursor == 0, "pad stat Yes cursor");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => page.State.DialogPresent && !page.State.DialogChoices && page.DialogShown, "pad stat OK notice");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return WaitUntil(() => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusAeonStats, "pad stat done");
            if (_done) yield break;
            if (page.State.StatInfo[padStat].Value <= padStatBefore)
            { Finish(false, $"pad: stat {padStat} did not increase ({padStatBefore} -> {page.State.StatInfo[padStat].Value})"); yield break; }
            uint padStatAfter = page.State.StatInfo[padStat].Value;
            yield return input.TapPad(GamepadButton.DpadRight);
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList && !page.Driver.Busy, "pad DpadRight -> Status");
            if (_done) yield break;
            yield return input.TapPad(GamepadButton.East);
            yield return WaitUntil(() => !page.Open, "pad 1-Back (East) leaves");
            if (_done) yield break;
            Debug.Log(Tag + $"review gamepad-only PASS: R1/L1 aeon switch in sub-views, taught '{padAbName}', raised stat[{padStat}] {padStatBefore}->{padStatAfter}, 1-Back leaves");
            yield return WaitSeconds(0.25);

            // 5. x4 game speed + fast double-press Back -> exits Aeons cleanly into Main Menu (never closes Main Menu, never leaves page drawn)
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (x4 double-Back)");
            if (_done) yield break;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusAeonList, "x4 open settles");
            if (_done) yield break;
            host.Game!.SetSpeed(4.0);
            try
            {
                yield return input.Tap(Key.X, holdSeconds: 0.04);
                yield return WaitSeconds(0.03);
                yield return input.Tap(Key.X, holdSeconds: 0.04);
                yield return WaitUntil(() => !page.Open, "x4 fast double-Back leaves Aeons");
                if (_done) yield break;
                yield return WaitSeconds(0.25);
                uint maskAfter = host.View.Current?.Menus.MainMask ?? 0;
                if ((maskAfter & (1u << AeonsBit)) != 0 || page.Open)
                { Finish(false, $"x4 double-Back left Aeons active (mask=0x{maskAfter:x}, open={page.Open})"); yield break; }
                if ((maskAfter & 2u) == 0)
                { Finish(false, $"x4 double-Back leaked into Main Menu and closed it (mask=0x{maskAfter:x})"); yield break; }
                Debug.Log(Tag + $"review x4 double-Back PASS: Aeons closed cleanly into Main Menu (mask=0x{maskAfter:x})");
            }
            finally
            {
                host.Game!.SetSpeed(1.0);
            }

            // 6. F7 look switches (closed & open) + room reload survival (AeonModelCache stays 10/10, 0 letter frames)
            LiveLook.Set(true, "review F7 while closed");
            yield return WaitSeconds(0.15);
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (after F7)");
            if (_done) yield break;
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList, "after F7 settles");
            if (_done) yield break;
            if (AeonModelCache.ReadyCount != AeonModelCache.AllModels.Length || page.TileKind != "model")
            { Finish(false, $"F7 closed survival failed: ready={AeonModelCache.ReadyCount} tile={page.TileKind}"); yield break; }
            LiveLook.Set(false, "review F7 while open");
            yield return WaitSeconds(0.15);
            if (page.TileKind != "model") { Finish(false, $"F7 open survival failed: tile={page.TileKind}"); yield break; }
            yield return input.Tap(Key.X);
            yield return WaitUntil(() => !page.Open, "close Aeons before reload");
            if (_done) yield break;
            // Close Triangle menu, trigger full room reload via devsave 109, verify preload survives with 0 letter frames.
            double closeBy = Time.realtimeSinceStartupAsDouble + 8.0;
            while (host.View.Current is { } cs && cs.Menus.MainMask != 0 && Time.realtimeSinceStartupAsDouble < closeBy)
            {
                SelfTestInput.TapIfIdle(host, CancelScan);
                yield return WaitUpdates(host, 10);
            }
            if (!host.Game!.RequestDevSave(109)) { Finish(false, "review reload devsave 109 refused"); yield break; }
            yield return WaitSeconds(1.0);
            yield return WaitUntil(() => host.View.Current is { } rs && rs.Save.Valid && rs.World.PlayerControl
                && !rs.World.MapLoading && !rs.World.MapChange && !rs.World.Fading && rs.Menus.MainMask == 0, "review reload field control");
            if (_done) yield break;
            if (AeonModelCache.ReadyCount != AeonModelCache.AllModels.Length)
            { Finish(false, $"preload did not survive room reload: ready={AeonModelCache.ReadyCount}/{AeonModelCache.AllModels.Length}"); yield break; }
            yield return OpenSection(host, ui, aeonsRow, AeonsBit, () => page.Open && page.State.Open && page.State.Slot == ExtraMenusState.SlotAeons, "Aeons (after reload)");
            if (_done) yield break;
            yield return WaitUntil(() => page.State.Focus == ExtraMenusState.FocusAeonList, "after reload settles");
            if (_done) yield break;
            if (page.TileKind != "model") { Finish(false, $"after reload tile={page.TileKind}, expected model"); yield break; }
            Debug.Log(Tag + $"review F7+reload survival PASS: ready={AeonModelCache.ReadyCount}/{AeonModelCache.AllModels.Length} tile={page.TileKind}");
        }

        private static int FindAeonPos(ExtraMenusState st, byte aeonId)
        {
            for (int i = 0; i < st.AeonCount && i < st.Roster.Length; i++)
                if (st.Roster[i] == aeonId) return i;
            return -1;
        }

        private static int FindLearnableRow(AeonsPage page)
        {
            foreach (var r in page.Model.Rows)
                if (r.Enabled && !r.Short) return r.GameIndex;
            return -1;
        }

        private static string RowName(AeonsPage page, int gameIndex)
        {
            foreach (var r in page.Model.Rows)
                if (r.GameIndex == gameIndex) return r.Name;
            return $"#{gameIndex}";
        }

        private static bool IsRowLearnt(AeonsPage page, int gameIndex)
        {
            foreach (var r in page.Model.Rows)
                if (r.GameIndex == gameIndex) return string.Equals(r.Badge, "Learnt", StringComparison.Ordinal);
            return false;
        }

        private static int FindAffordableStat(ExtraMenusState st)
        {
            for (int k = 0; k < ExtraMenusState.Stats; k++)
                if ((st.GrowMask & (1u << k)) != 0 && st.StatInfo[k].Enough) return k;
            return -1;
        }

        private IEnumerator MoveListCursor(SelfTestInput input, AeonsPage page, int targetGameIndex, bool usePad, string step)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 12.0;
            while (page.Model.ListCursor != targetGameIndex && Time.realtimeSinceStartupAsDouble < deadline)
            {
                int cur = page.Model.ListCursor;
                bool down = cur < targetGameIndex;
                if (usePad) yield return input.TapPad(down ? GamepadButton.DpadDown : GamepadButton.DpadUp, SelfTestInput.GameHoldSeconds);
                else yield return input.Tap(down ? Key.DownArrow : Key.UpArrow, SelfTestInput.GameHoldSeconds);
                double stepBy = Time.realtimeSinceStartupAsDouble + 1.5;
                while (page.Model.ListCursor == cur && Time.realtimeSinceStartupAsDouble < stepBy) yield return null;
            }
            if (page.Model.ListCursor != targetGameIndex)
                Finish(false, $"{step}: cursor {page.Model.ListCursor} did not reach {targetGameIndex}");
        }

        /// <summary>
        /// Lane B373: <paramref name="clicks"/> tab clicks, alternating two views, one every <paramref name="every"/>
        /// frames (faster than the game's window moves). Logs every tap the driver sends with the control state it
        /// read, and every change of the game's place. Fails on a tap at a state the game does not wait at, a pick in a
        /// list (any state after one, or the game's yes/no or notice window up: <see cref="PickFault"/>), or Aeons
        /// closing under the clicks.
        /// </summary>
        private IEnumerator TabStorm(GameHost host, AeonsPage page, int tabA, int tabB, int clicks, int every)
        {
            int taps = 0, strays = 0;
            var tapLog = new System.Text.StringBuilder();
            page.ScanSentForTest = (scan, ctrl) =>
            {
                taps++;
                bool waits = GameWaits(ctrl) && !(scan == ExtraMenusDriver.ScanCancel && ctrl == 6);
                if (!waits) strays++;
                tapLog.Append($"0x{scan:x2}@0x{ctrl:x}{(waits ? "" : "!")} ");
            };
            string bad = "";
            uint lastCtrl = uint.MaxValue;
            var places = new System.Text.StringBuilder();
            try
            {
                int frame = 0, sent = 0;
                double deadline = Time.realtimeSinceStartupAsDouble + 60.0;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    if (sent < clicks && frame % every == 0)
                    {
                        page.ClickTabForTest(sent % 2 == 0 ? tabA : tabB);
                        sent++;
                    }
                    frame++;
                    yield return null;
                    var st = page.State;
                    if (!page.Open || !st.Open || ((host.View.Current?.Menus.MainMask ?? 0) & (1u << AeonsBit)) == 0)
                    { bad = "Aeons closed under the clicks (back to the main menu)"; break; }
                    bad = PickFault(st.Ctrl, st.DialogPresent, st.DialogChoices) ?? "";
                    if (bad.Length > 0) break;
                    if (st.Ctrl != lastCtrl)
                    {
                        lastCtrl = st.Ctrl;
                        places.Append($"0x{st.Ctrl:x}/{page.Situation.Where} ");
                    }
                    if (sent >= clicks && !page.Driver.Busy && GameWaits(st.Ctrl) && frame > clicks * every + 30) break;
                }
                if (bad.Length == 0 && page.Driver.Busy) bad = "the driver never settled after the clicks";
            }
            finally { page.ScanSentForTest = null; }
            Debug.Log(Tag + $"tab storm: {clicks} clicks every {every} frames, {taps} taps, {strays} stray; "
                + $"taps (scan@ctrl, ! = not a wait): {tapLog}");
            Debug.Log(Tag + $"tab storm places (ctrl/where): {places}");
            if (bad.Length > 0) { Finish(false, "tab storm: " + bad); yield break; }
            if (strays > 0) { Finish(false, $"tab storm: {strays} tap(s) at a state the game does not wait at: {tapLog}"); yield break; }
            yield return WaitSeconds(0.3);
            yield return Capture("tab-storm-end.png");
        }

        /// <summary>TkMenuCtrlSummon's waits (tk.rs): the tab bar 6, the roster 0xd, the views 0xf/0x12/0x1a and the
        /// yes/no or notice windows. Kept here, apart from the driver's own list, so the check can judge the driver.</summary>
        private static bool GameWaits(uint ctrl) => ctrl is 6 or 0xd or 0xf or 0x12 or 0x1a
            or 0x14 or 0x15 or 0x17 or 0x1c or 0x1d or 0x1f;

        /// <summary>
        /// The control states TkMenuCtrlSummon is in after a Confirm on a list row (tk.rs): 0x13-0x17 an ability's
        /// yes/no, notice and result, 0x1b-0x1f a stat's. 0x13 and 0x1b last one game update, so at ×2/×3 the read
        /// once a frame sees only what follows them: the yes/no 0x15/0x1d or the notice 0x14/0x1c.
        /// </summary>
        internal static bool AfterPick(uint ctrl) => ctrl is >= 0x13 and <= 0x17 or >= 0x1b and <= 0x1f;

        /// <summary>
        /// The storm's fault in the frame it reads <paramref name="ctrl"/> (null: none). A tab click never answers a
        /// list row, so a state after a pick, or the game's yes/no or notice window up, means a Confirm got through.
        /// </summary>
        internal static string? PickFault(uint ctrl, bool dialog, bool choices)
        {
            if (AfterPick(ctrl))
                return $"a pick in a list reached the game (ctrl 0x{ctrl:x}{(ctrl == 0x1c ? ", the 'not enough' notice" : "")})";
            if (dialog) return $"the game's {(choices ? "yes/no" : "notice")} is up with the game at 0x{ctrl:x}: a pick in a list reached the game";
            return null;
        }

        private void RecordAeon(AeonsPage page, int pos)
        {
            var m = page.Model;
            var st = page.State;
            if (st.Aeon == 0xff) { Finish(false, $"aeon {pos}: the record names no aeon"); return; }
            var copy = new string[ExtraMenusState.Stats];
            Array.Copy(m.StatValues, copy, copy.Length);
            _drawn[st.Aeon] = copy;
            string model = page.Preview != null ? page.Preview.ModelName : "";
            Debug.Log(Tag + $"aeon pos={pos} id={st.Aeon} name='{m.AeonName}' tile={page.TileKind} model={model} "
                + $"modelId=0x{st.AeonModel:x4} stats=[{string.Join(", ", m.StatValues)}] commands={m.Commands.Count} "
                + $"overdrives={m.Overdrives.Count} gauge={m.OverdriveGauge} grow=0x{st.GrowMask:x3}");
            if (m.AeonName.Length == 0 || m.AeonName.StartsWith("#", StringComparison.Ordinal))
                Finish(false, $"aeon {pos} has no name ('{m.AeonName}')");
        }

        private IEnumerator WaitTile(AeonsPage page, string step)
        {
            // the posed model (or its fallback, the aeon's initial) within 10 s
            double deadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (page.TileKind == "model") break;
                if (page.Preview != null && page.Preview.Failed) break;
                if (page.State.AeonModel == 0 && page.TileKind == "initial") break;
                yield return null;
            }
            if (page.TileKind.Length == 0) Finish(false, $"{step}: the model tile is empty");
            else if (page.TileKind != "model") _notes.Add($"{step} drew its initial (model 0x{page.State.AeonModel:x4})");
        }

        private IEnumerator OpenView(AeonsPage page, int tab, byte focus, string name)
        {
            page.ClickTabForTest(tab);
            yield return WaitDriven(page, () => page.State.Focus == focus && !page.Driver.Busy, $"{name} tab click");
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            Debug.Log(Tag + $"{name} open rows={page.Model.Rows.Count} cursor={page.Model.ListCursor} | {page.Summary}");
            yield return Looks(page, name.ToLowerInvariant());
        }

        private IEnumerator CheckStatsView(GameHost host, AeonsPage page)
        {
            var st = page.State;
            // the greyed stats are the ones the game's GrowMask leaves out
            int grows = 0;
            for (int k = 0; k < ExtraMenusState.Stats; k++) if ((st.GrowMask & (1u << k)) != 0) grows++;
            Debug.Log(Tag + $"attributes grow={grows}/{ExtraMenusState.Stats} mask=0x{st.GrowMask:x3}");
            yield return CheckListView(host, page, "attributes");
            if (_done) yield break;

            // a click on a stat the aeon can grow: the game asks; answer No and nothing changes
            int target = -1;
            for (int k = 0; k < ExtraMenusState.Stats; k++)
                if ((st.GrowMask & (1u << k)) != 0 && st.StatInfo[k].Enough) { target = k; break; }
            if (target < 0) { _notes.Add("no stat the party can afford to grow: the yes/no is not tried"); yield break; }
            uint value = st.StatInfo[target].Value;
            page.ClickRowForTest(target);
            double deadline = Time.realtimeSinceStartupAsDouble + 6.0;
            while (!page.State.DialogPresent && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
            if (!page.State.DialogPresent)
            {
                if (page.State.StatInfo[target].Value != value) { Finish(false, $"stat {target} grew without the game asking"); yield break; }
                _notes.Add($"stat {target}: no yes/no came");
                yield break;
            }
            yield return WaitUntil(() => page.DialogShown && !page.Driver.Busy, "the yes/no drawn");
            if (_done) yield break;
            Debug.Log(Tag + $"stat {target} yes/no: choices={page.State.DialogChoices} cursor={page.State.DialogCursor}");
            yield return Looks(page, "attributes-yesno");
            if (_done) yield break;
            page.AnswerForTest(false);
            yield return WaitUntil(() => !page.State.DialogPresent && !page.Driver.Busy, "answer No");
            if (_done) yield break;
            yield return WaitUpdates(host, 10);
            if (page.State.StatInfo[target].Value != value)
            { Finish(false, $"stat {target} changed after No ({value} -> {page.State.StatInfo[target].Value})"); yield break; }
            Debug.Log(Tag + $"stat {target} unchanged after No ({value})");
        }

        /// <summary>The open view's list: hover shows a row's cost without moving the game, the wheel and Down step it.</summary>
        private IEnumerator CheckListView(GameHost host, AeonsPage page, string name)
        {
            var m = page.Model;
            if (m.Rows.Count == 0) { _notes.Add($"{name}: no rows"); yield break; }
            int cursor = m.ListCursor;
            int hover = -1;
            foreach (var r in m.Rows) if (r.GameIndex != cursor) { hover = r.GameIndex; break; }
            if (hover >= 0)
            {
                page.SetHover(hover);
                yield return WaitUpdates(host, 6);
                if (page.Model.ListCursor != cursor || page.Driver.Busy) { Finish(false, $"{name}: hover moved the game's cursor"); yield break; }
                Debug.Log(Tag + $"{name}: hover row {hover} cost='{page.Model.CostTitle}' '{page.Model.CostLine}' "
                    + $"'{page.Model.CostHave}' short={page.Model.CostShort}");
                yield return Capture($"{name}-hover.png");
                page.ClearHover(hover);
            }
            var list = page.List;
            if (list.Window.CanScroll)
            {
                int before = list.Scroll >= 0 ? list.Scroll : list.Window.FirstLine;
                list.Step(1);
                yield return null;
                if (list.Scroll == before) { Finish(false, $"{name}: the wheel did not scroll"); yield break; }
                list.Step(-1);
                yield return null;
                Debug.Log(Tag + $"{name}: wheel scrolled {before} -> {before + 1} and back");
            }
            // the game's own Down key while the page is up
            if (m.Rows.Count > 1)
            {
                int was = page.Model.ListCursor;
                yield return TapUntil(host, DownScan, () => page.Model.ListCursor != was, $"{name}: the game's Down moves its cursor");
                if (_done) yield break;
                Debug.Log(Tag + $"{name}: the game's Down moved the drawn cursor {was} -> {page.Model.ListCursor}");
                yield return TapUntil(host, 0xc8, () => page.Model.ListCursor == was, $"{name}: the game's Up moves it back");
            }
        }

        private static int TabOf(AeonsPage page, byte kind)
        {
            var m = page.Model;
            for (int i = 0; i < m.TabCount; i++) if (m.TabKinds[i] == kind) return i;
            return -1;
        }

        // ---- Customize ----

        private IEnumerator CheckCustomize(GameHost host, Ui ui)
        {
            var page = ui.Field.Customize;
            yield return WaitUntil(() => !page.Driver.Busy && page.State.Focus == ExtraMenusState.FocusCustomizeGear, "Customize settles");
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            CheckBounds("Customize", page);
            if (_done) yield break;
            var m = page.Model;
            Debug.Log(Tag + $"customize open gear={m.Gear.Count} cursor={m.GearCursor} tutorial={page.State.Tutorial} | {page.Summary}");
            yield return Looks(page, "customize");
            if (_done) yield break;
            if (m.Gear.Count == 0) { _notes.Add("customize: no gear rows"); yield return BackOut(host, page, ui, "Customize"); yield break; }
            int names = 0, owners = 0, equippedCount = 0, priced = 0;
            foreach (var r in m.Gear)
            {
                if (r.Name.Length > 0 && !r.Name.StartsWith("Gear #", StringComparison.Ordinal)) names++;
                if (!string.IsNullOrEmpty(r.Badge)) owners++;
                if (r.Equipped) equippedCount++;
                if (!string.IsNullOrEmpty(r.Price)) priced++;
            }
            Debug.Log(Tag + $"customize gear-info: total={m.Gear.Count} names={names} owners={owners} equipped={equippedCount} priced={priced} cardWearer='{m.PieceWearer}' cardEq={m.PieceEquipped} cardPrice='{m.PiecePrice}'");
            if (names == 0) { Finish(false, "customize: no gear row has a name"); yield break; }
            if (owners < m.Gear.Count) { Finish(false, $"customize: only {owners}/{m.Gear.Count} gear rows named their character"); yield break; }
            if (priced == 0) { Finish(false, "customize: no gear row has a sell price"); yield break; }

            // hover a piece: highlight only
            int cursor = m.GearCursor;
            int hover = -1;
            foreach (var r in m.Gear) if (r.GameIndex != cursor) { hover = r.GameIndex; break; }
            if (hover >= 0)
            {
                page.SetHover(hover);
                yield return WaitUpdates(host, 6);
                if (page.Model.GearCursor != cursor || page.Driver.Busy) { Finish(false, "customize: hover moved the game's cursor"); yield break; }
                page.ClearHover(hover);
            }

            // the piece's slots fill the column the gear list isn't in, and are as tall as the list's column
            Rect board = page.Board.worldBound;
            float listH = page.GearList.Root.parent?.worldBound.height ?? 0f;
            Debug.Log(Tag + $"piece '{m.PieceName}' ({m.PieceKind}) {m.PieceSlots} slots, '{m.PieceStatus}': "
                + $"card {board.width:F0}x{board.height:F0} px, the gear list's column {listH:F0} px, {page.GearList.Window.VisibleLines} rows");
            if (page.Board.parent == page.GearList.Root.parent)
            { Finish(false, "customize: the piece's slots share the gear list's column"); yield break; }
            if (listH > 0f && board.height < listH - 2f)
            { Finish(false, $"customize: the slots card ({board.height:F0} px) is shorter than the gear list's column ({listH:F0} px)"); yield break; }

            // a piece the game won't customise: greyed, and its click brings the game's own notice, answered No
            int refused = -1, pick = -1;
            var flagsLine = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(8, (int)page.State.RowCount); i++)
            {
                var e = page.State.RowExt[i];
                flagsLine.Append($" {page.State.RowBase + i}:f{e.GearFlags:x}/s{e.Slots}{(e.CustomizeRefused ? "R" : "")}");
            }
            Debug.Log(Tag + "gear flags/slots:" + flagsLine);
            foreach (var r in m.Gear)
            {
                if (r.Greyed && refused < 0) refused = r.GameIndex;
                if (!r.Greyed && pick < 0) pick = r.GameIndex;
            }
            if (refused >= 0)
            {
                // the pointer's tap on the greyed row itself when the list shows it (the seam only when it doesn't)
                if (TapShownRow(page.GearList, refused)) Debug.Log(Tag + $"refused piece {refused}: tapped through the row's own pointer handlers");
                else page.ClickRowForTest(refused);
                yield return WaitDriven(page, () => page.State.DialogPresent && page.DialogShown && !page.Driver.Busy, $"refused gear click {refused}");
                if (_done) yield break;
                Debug.Log(Tag + $"refused piece {refused}: the game's notice (choices={page.State.DialogChoices})");
                yield return Looks(page, "customize-refused");
                if (_done) yield break;
                page.AnswerForTest(false);
                yield return WaitDriven(page, () => !page.State.DialogPresent && page.State.Focus == ExtraMenusState.FocusCustomizeGear && !page.Driver.Busy, "refused notice answered");
                if (_done) yield break;
            }
            else _notes.Add("customize: every piece here can be customised");
            if (pick < 0) { Finish(false, "customize: no piece the game would customise"); yield break; }

            // click a piece the game customises: its abilities
            page.ClickRowForTest(pick);
            yield return WaitDriven(page, () => page.State.Focus == ExtraMenusState.FocusCustomizeList && !page.Driver.Busy, $"gear click {pick}");
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            m = page.Model;
            var pieceBefore = page.State.GearExt;
            string piece = m.PieceName;
            Debug.Log(Tag + $"piece '{piece}' cells=[{string.Join(", ", m.PieceCells)}] abilities={m.Abilities.Count} | {page.Summary}");
            if (!page.State.GearValid || piece.Length == 0) { Finish(false, "customize: the chosen piece is not drawn"); yield break; }

            // the card sits beside the abilities now, as tall as their column
            float abilitiesH = page.AbilityList.Root.parent?.worldBound.height ?? 0f;
            Debug.Log(Tag + $"slots card beside the abilities: {page.Board.worldBound.width:F0}x{page.Board.worldBound.height:F0} px, "
                + $"their column {abilitiesH:F0} px");
            if (page.Board.parent != page.GearList.Root.parent)
            { Finish(false, "customize: the slots card is not beside the abilities"); yield break; }
            if (abilitiesH > 0f && page.Board.worldBound.height < abilitiesH - 2f)
            { Finish(false, "customize: the slots card is shorter than the column beside it"); yield break; }

            // hover an ability: its cost and the compare pane
            int usable = -1;
            foreach (var r in m.Abilities) if (r.Enabled && r.GameIndex != m.ListCursor) { usable = r.GameIndex; break; }
            int hoverAb = usable >= 0 ? usable : m.Abilities.Count > 0 ? m.Abilities[0].GameIndex : -1;
            if (hoverAb >= 0)
            {
                int was = page.Model.ListCursor;
                page.SetHover(hoverAb);
                yield return WaitUpdates(host, 6);
                if (page.Model.ListCursor != was) { Finish(false, "customize: hover moved the ability cursor"); yield break; }
                Debug.Log(Tag + $"ability hover {hoverAb}: cost='{page.Model.CostLine}' have='{page.Model.CostHave}' "
                    + $"compare={page.CompareShown} '{page.Model.CompareWornName}' -> '{page.Model.CompareSelectedName}'");
                CheckCompareNames(page);
                if (_done) yield break;
                yield return Looks(page, "customize-abilities");
                if (_done) yield break;
                page.ClearHover(hoverAb);
            }
            if (page.AbilityList.Window.CanScroll)
            {
                int before = page.AbilityList.Scroll >= 0 ? page.AbilityList.Scroll : page.AbilityList.Window.FirstLine;
                page.AbilityList.Step(1);
                yield return null;
                if (page.AbilityList.Scroll == before) { Finish(false, "customize: the wheel did not scroll"); yield break; }
                page.AbilityList.Step(-1);
            }
            if (_costSeconds > 0 && !_drawnCostOpen)
            {
                _drawnCostOpen = true;
                yield return MeasureCost("open-customize", ui, _costSeconds);
                if (_done) yield break;
            }

            // a usable ability's click: the game asks; No leaves the piece as it was
            int enough = -1;
            foreach (var r in page.Model.Abilities) if (r.Enabled && !r.Short) { enough = r.GameIndex; break; }
            if (enough >= 0)
            {
                page.ClickRowForTest(enough);
                double deadline = Time.realtimeSinceStartupAsDouble + 6.0;
                while (!page.State.DialogPresent && Time.realtimeSinceStartupAsDouble < deadline) yield return null;
                if (page.State.DialogPresent)
                {
                    yield return WaitUntil(() => page.DialogShown && !page.Driver.Busy, "customize yes/no drawn");
                    if (_done) yield break;
                    yield return Looks(page, "customize-yesno");
                    if (_done) yield break;
                    page.AnswerForTest(false);
                    yield return WaitUntil(() => !page.State.DialogPresent && !page.Driver.Busy, "customize No");
                    if (_done) yield break;
                    yield return WaitUpdates(host, 10);
                }
                else _notes.Add("customize: no yes/no came for a usable ability");
                if (!SameGear(pieceBefore, page.State.GearExt))
                { Finish(false, $"customize: '{piece}' changed after No"); yield break; }
                Debug.Log(Tag + $"piece '{piece}' unchanged after No");
            }
            else _notes.Add($"customize: nothing the party can add to '{piece}'");

            yield return BackOut(host, page, ui, "Customize");
        }

        private bool _drawnCostOpen;

        /// <summary>The compare's two names, once laid out: as tall as each other and neither cut short.</summary>
        private void CheckCompareNames(CustomizePage page)
        {
            var names = page.CompareNames.Query<Label>(className: "equip-cmp-name").ToList();
            if (!page.CompareShown || names.Count != 2) { _notes.Add("customize: no compare names drawn to measure"); return; }
            float[] height = { names[0].resolvedStyle.height, names[1].resolvedStyle.height };
            Debug.Log(Tag + $"compare names: '{names[0].text}' {names[0].worldBound.width:F0}x{height[0]:F0} px, "
                + $"'{names[1].text}' {names[1].worldBound.width:F0}x{height[1]:F0} px, "
                + $"cut short {names[0].isElided}/{names[1].isElided}");
            if (names[0].isElided || names[1].isElided)
                Finish(false, $"the compare name is cut short: '{(names[1].isElided ? names[1].text : names[0].text)}'");
            else if (Math.Abs(height[0] - height[1]) > 0.5f)
                Finish(false, $"the compare names are not level: {height[0]:F1} and {height[1]:F1} px");
        }

        /// <summary>
        /// A tap on a row the list shows, through the row's own pointer handlers (the mouse's click goes through the same
        /// gate); false if the list doesn't show the row.
        /// </summary>
        private static bool TapShownRow(ExtraRowList list, int gameIndex)
        {
            for (int i = 0; i < list.VisibleCount; i++)
            {
                if (list.RowGameIndex(i) != gameIndex) continue;
                var element = list.RowElement(i);
                var at = element.worldBound.center;
                var touch = new Touch { fingerId = 7, phase = UnityEngine.TouchPhase.Began, tapCount = 1, position = at, rawPosition = at };
                using (var down = PointerDownEvent.GetPooled(touch, default)) { down.target = element; element.SendEvent(down); }
                touch.phase = UnityEngine.TouchPhase.Ended;
                using (var up = PointerUpEvent.GetPooled(touch, default)) { up.target = element; element.SendEvent(up); }
                return true;
            }
            return false;
        }

        private static bool SameGear(in ExtraMenusRowExt a, in ExtraMenusRowExt b) =>
            a.A0 == b.A0 && a.A1 == b.A1 && a.A2 == b.A2 && a.A3 == b.A3 && a.Slots == b.Slots;

        // ---- shared steps ----

        private IEnumerator OpenSection(GameHost host, Ui ui, int row, int bit, Func<bool> open, string name)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0)
                {
                    // a section left with Back can leave the Triangle menu shut too: open it again, unless a Triangle
                    // press is still in flight (it opens the menu by itself; a second one queued behind it would shut it)
                    SelfTestInput.TapIfIdle(host, TriangleScan);
                    yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0
                        && cs.Menus.MainOptionList.Count > 0, "Triangle menu again");
                    if (_done) yield break;
                    yield return WaitSeconds(0.4);
                    continue;
                }
                if (s.Menus.MainCursor == row) break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds) { Finish(false, $"the Triangle cursor never reached {name}"); yield break; }
                int scan = ItemsDriver.StepVerticalWrap(s.Menus.MainCursor, row, s.Menus.MainOptionList.Count);
                host.TapUpdates(scan == 0 ? DownScan : scan);
                yield return WaitUpdates(host, 6);
            }
            if (_done) yield break;
            yield return WaitUpdates(host, 6);
            host.TapUpdates(ConfirmScan);
            double start = Time.realtimeSinceStartupAsDouble, last = start;
            while (!_done && ((host.View.Current?.Menus.MainMask ?? 0) & (1u << bit)) == 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > StallSeconds * 2) { Finish(false, $"{name} never opened (mask 0x{host.View.Current?.Menus.MainMask:x})"); yield break; }
                if (now - last > 1.5 && SelfTestInput.TapIfIdle(host, ConfirmScan)) last = now;
                yield return null;
            }
            yield return WaitUntil(open, $"{name} page open");
            if (_done) yield break;
            if (!ui.MenuUpForTest) Finish(false, $"MenuUpForTest false with {name} open");
        }

        private IEnumerator BackOut(GameHost host, ExtraStyledPage page, Ui ui, string name)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + 12.0;
            int backs = 0;
            while (page.Open && Time.realtimeSinceStartupAsDouble < deadline)
            {
                if (!page.Driver.Busy && page.State.Open)
                {
                    page.BackForTest();
                    backs++;
                }
                yield return WaitUpdates(host, 10);
            }
            if (page.Open) { Finish(false, $"{name}: Back never closed the page ({backs} Backs, focus {page.State.Focus})"); yield break; }
            Debug.Log(Tag + $"{name} closed by {backs} Back(s); menu mask 0x{host.View.Current?.Menus.MainMask:x}");
            yield return WaitSeconds(0.3);
        }

        private IEnumerator Looks(ExtraStyledPage page, string what)
        {
            LiveLook.Set(false, "aeon pages selftest");
            yield return WaitSeconds(0.25);
            if (page.ClassicClassActive) { Finish(false, $"{what}: Classic class in the Remastered look"); yield break; }
            yield return Capture($"{what}-remastered.png");
            LiveLook.Set(true, "aeon pages selftest");
            yield return WaitSeconds(0.25);
            if (!page.ClassicClassActive) { Finish(false, $"{what}: no Classic class in the Classic look"); yield break; }
            yield return Capture($"{what}-classic.png");
            LiveLook.Set(false, "aeon pages selftest");
            yield return WaitSeconds(0.15);
        }

        private void CheckBounds(string name, ExtraStyledPage page)
        {
            Rect b = page.PanelBounds;
            Rect tree = page.BackButton.panel != null ? page.BackButton.panel.visualTree.worldBound : new Rect(0, 0, Screen.width, Screen.height);
            Debug.Log(Tag + $"{name} panel={b} tree={tree}");
            if (b.width <= 0 || b.height <= 0 || b.xMin < tree.xMin - 1f || b.yMin < tree.yMin - 1f
                || b.xMax > tree.xMax + 1f || b.yMax > tree.yMax + 1f)
                Finish(false, $"{name} panel out of bounds: {b} in {tree}");
        }

        private void LogOptions(Snapshot s, Ui ui)
        {
            var parts = new List<string>();
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
            {
                var o = s.Menus.MainOptionList[i];
                parts.Add($"{i}:{o.Id}{(o.Enabled ? "" : "(off)")}='{OptionName(o, ui)}'");
            }
            Debug.Log(Tag + "Triangle options " + string.Join(" ", parts));
        }

        private static string OptionName(MenuOption o, Ui ui) => o.Name.Length > 0 ? ui.GameText.Raw(o.Name) : ui.GameText.Kernel(o.Id);

        /// <summary>The enabled option by its name (English runs) or else by its id.</summary>
        private static int FindOption(Snapshot s, Ui ui, int id, string? name)
        {
            int byId = -1;
            for (int i = 0; i < s.Menus.MainOptionList.Count; i++)
            {
                var o = s.Menus.MainOptionList[i];
                if (!o.Enabled) continue;
                if (name != null && OptionName(o, ui).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0) return i;
                if (o.Id == id) byId = i;
            }
            return byId;
        }

        /// <summary>The stat card's strings against the save's member (null when they agree).</summary>
        internal static string? ReadBack(string[] drawn, PartyMember m)
        {
            if (drawn[0] != $"{m.Hp}/{m.MaxHp}") return $"HP drawn {drawn[0]}, save {m.Hp}/{m.MaxHp}";
            if (drawn[1] != $"{m.Mp}/{m.MaxMp}") return $"MP drawn {drawn[1]}, save {m.Mp}/{m.MaxMp}";
            for (int k = 2; k < ExtraMenusState.Stats && k - 2 < m.Stats.Length; k++)
            {
                string want = m.Stats[k - 2].ToString(CultureInfo.InvariantCulture);
                if (drawn[k] != want) return $"stat {k} drawn {drawn[k]}, save {want}";
            }
            return null;
        }

        private static string Safe(string s)
        {
            var c = new char[Math.Min(s.Length, 24)];
            for (int i = 0; i < c.Length; i++) c[i] = char.IsLetterOrDigit(s[i]) && s[i] < 128 ? char.ToLowerInvariant(s[i]) : '_';
            return c.Length > 0 ? new string(c) : "x";
        }

        // ---- cost, pictures, waits ----

        private IEnumerator MeasureCost(string label, Ui ui, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);
            var main = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 4);
            var wait = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time", 4);
            long pageTicks = 0, calls = 0, pageBytes = 0, pageAllocCalls = 0;
            bool pageBytesKnown = true;
            ExtraStyledPage.RenderCost = (t, bytes) =>
            {
                pageTicks += t; calls++;
                if (bytes < 0) pageBytesKnown = false;
                else { pageBytes += bytes; if (bytes > 0) pageAllocCalls++; }
            };
            ExtraStyledPage.PumpCost = t => { pageTicks += t; calls++; };
            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var pageMs = new List<double>(4096);
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            int frames = 0;
            bool shut = label == "shut";
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < end && !_done)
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
                pageMs.Add(pageTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                pageTicks = 0;
            }
            ExtraStyledPage.RenderCost = null;
            ExtraStyledPage.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log(Tag + $"cost {label} frames={frames} page-calls={calls} main-work {Dist(work)} render {Dist(render)} "
                + $"gpu {Dist(gpu)} pages {Dist(pageMs)} "
                + (gcKnown ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame" : AllocCounter.NotMeasurable)
                + (calls > 0
                    ? $" pages-gc {(pageBytesKnown && frames > 0 ? pageBytes / (double)frames : -1):F0} B/frame over {calls} calls ({pageAllocCalls} with bytes)"
                    : " pages-gc n/a (no calls)"));
            if (shut && calls != 0) Finish(false, $"the styled pages ran {calls} times while shut");
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(.95), At(.99), v.Count);
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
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
                Debug.Log(Tag + $"picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        /// <summary>
        /// <see cref="WaitUntil"/> for a click the driver walks: logs each change of the game's place, cursors and the
        /// driver's taps, so a stalled click shows where the game stopped and what was sent.
        /// </summary>
        private IEnumerator WaitDriven(ExtraStyledPage page, Func<bool> done, string step)
        {
            string last = "";
            return WaitUntil(() =>
            {
                var s = page.Situation;
                string now = $"{s.Where} tab {s.TabCursor}/{s.TabCount} list {s.ListCursor}/{s.ListCount} ready={s.Ready} "
                    + $"busy={page.Driver.Busy} ctrl=0x{s.Ctrl:x}";
                if (page.Driver.LastScan != 0) now += $" tap 0x{page.Driver.LastScan:x2}";
                if (now != last) { Debug.Log(Tag + $"{step}: {now}"); last = now; }
                return done();
            }, step);
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!_done && !predicate())
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, () =>
                {
                    var f = Ui.Instance?.Field;
                    var a = f?.Aeons.State;
                    var c = f?.Customize.State;
                    return $"{step} (aeons open={f?.Aeons.Open} focus={a?.Focus} busy={f?.Aeons.Driver.Busy}; "
                        + $"customize open={f?.Customize.Open} focus={c?.Focus} busy={f?.Customize.Driver.Busy})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        /// <summary>The game's own key, tapped again every 12 updates until it takes (a tap during a window's move is
        /// dropped by the game, as a player's would be); the stall rule ends it.</summary>
        private IEnumerator TapUntil(GameHost host, int scan, Func<bool> done, string step)
        {
            int serial = ++_waitSerial;
            while (!_done && !done())
            {
                SelfTestInput.TapIfIdle(host, scan);
                yield return WaitUpdates(host, 12);
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, step)) { Finish(false, _stall.Message); yield break; }
            }
        }

        private static bool RosterLit(AeonsPage page, int gameIndex)
        {
            foreach (var r in page.Model.Roster) if (r.GameIndex == gameIndex) return r.Hovered;
            return false;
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

        private void Finish(bool pass, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log(Tag + (pass ? "PASS " : "FAIL ") + detail);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
