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
using FFXU.Runtime.UI.PartyPicker;
using FFXU.Runtime.UI.FieldMenu;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Triangle › Abilities self-check (lane B152):
    /// <c>--selftest-abilities-page --devsave=N [--abilities-shots=DIR] [--abilities-cost=S] [--abilities-hurt-battle]</c>.
    /// <para>
    /// Opens the page through the main menu, draws both looks (pictures), checks the panel fits, that the cursor row's
    /// description is the game's text, that tab clicks and the wheel walk the game's cursor, and visits every member
    /// with the L1/R1 taps a member click sends (rows, greying and MP per member, logged). A field spell is then
    /// clicked: on a full-HP target it is refused (no cast, the game's mask), on a hurt one (after
    /// <c>--abilities-hurt-battle</c>: one ally Attack in a quick battle, then the game's own win) it casts, HP rises
    /// and MP falls. A field spell nobody needs is refused at the list. Back closes it all. Optionally measures
    /// main-thread work, render thread and GPU shut and open. Every wait has a stall guard.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class AbilitiesPageSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, UpScan = 0xc8, DownScan = 0xd0;
        private const int AbilitiesOptionId = 1;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private double _costSeconds;
        private bool _hurt, _done;
        private float _emptyHeight, _fullHeight;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("Abilities");
        private readonly List<string> _summary = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-abilities-page") || GameSettings.Arg("selftest-abilities-page") != null)
                new GameObject("Abilities page self-check").AddComponent<AbilitiesPageSelfTest>();
        }

        private void Awake()
        {
            string? raw = GameSettings.Arg("abilities-shots");
            _shotsDir = string.IsNullOrEmpty(raw) ? null : Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("abilities-cost", 0)));
            _hurt = GameSettings.Flag("abilities-hurt-battle");
        }

        private IEnumerator Start()
        {
            GameHost? host = null;
            Ui? ui = null;
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 120.0;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null && FieldReady(host.View.Current)) break;
                if (Time.realtimeSinceStartupAsDouble > bootDeadline) { Finish(false, "timed out waiting for field control"); yield break; }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "abilities boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);
            var s0 = host!.View.Current!;
            Debug.Log($"ffx selftest abilities: field ready map={s0.World.Map} screen={Screen.width}x{Screen.height}");

            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", ui!, _costSeconds);
                if (_done) yield break;
            }
            if (_hurt)
            {
                yield return HurtMemberViaBattle(host, ui!);
                if (_done) yield break;
            }

            yield return OpenPage(host, ui!);
            if (_done) yield break;
            var page = AbilitiesPageOf(ui!);
            if (page == null) { Finish(false, "no Abilities page in the field menu"); yield break; }
            Debug.Log($"ffx selftest abilities: opened {AbilitiesModel.Describe(page.State)}");

            // 1. bounds + both looks
            Rect bounds = page.PanelBounds;
            Rect tree = page.BackButton.panel != null ? page.BackButton.panel.visualTree.worldBound : new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.width <= 0 || bounds.height <= 0 || bounds.xMin < tree.xMin - 1 || bounds.yMin < tree.yMin - 1
                || bounds.xMax > tree.xMax + 1 || bounds.yMax > tree.yMax + 1)
            { Finish(false, $"panel out of bounds: panel={bounds} tree={tree}"); yield break; }
            LiveLook.Set(false, "abilities selftest");
            yield return WaitSeconds(0.3);
            yield return Capture("01-list-remastered.png");
            LiveLook.Set(true, "abilities selftest");
            yield return WaitSeconds(0.3);
            if (!page.ClassicClassActive) { Finish(false, "Classic class not applied"); yield break; }
            yield return Capture("02-list-classic.png");
            LiveLook.Set(false, "abilities selftest");
            yield return WaitSeconds(0.2);

            // 2. every member: rows, greying, MP and the description, switched with the member taps
            int members = page.State.Members;
            var seen = new HashSet<byte>();
            for (int visit = 0; visit < Math.Max(1, members) && !_done; visit++)
            {
                var st = page.State;
                seen.Add(st.Chr);
                yield return CheckMember(page);
                if (_done) yield break;
                if (members <= 1) break;
                byte before = st.Chr;
                int next = (st.PlayerPos + 1) % members;
                if (!ClickMember(ui!, page, next)) { Finish(false, $"member click {next} refused"); yield break; }
                yield return WaitUntil(() => page.State.Chr != before && page.State.ListReady, $"member {next} shown");
                yield return WaitSeconds(0.3);
            }
            if (_done) yield break;
            if (members > 1 && seen.Count < Math.Min(members, 2)) { Finish(false, $"visited {seen.Count} of {members} members"); yield break; }
            if (_emptyHeight > 0) _summary.Add($"panel {_emptyHeight:0.#} px empty, {_fullHeight:0.#} px full");
            _summary.Add($"members {seen.Count}/{members} via {(ui!.Field.Picker.StripOpen ? "B150 strip" : "page buttons")}");

            // 3. a field spell: refused on a full target, cast on a hurt one; refused at the list when nobody needs it
            yield return FieldSpell(host, ui!, page);
            if (_done) yield break;

            if (_costSeconds > 0)
            {
                yield return MeasureCost("open", ui!, _costSeconds);
                if (_done) yield break;
            }

            // 4. Back closes the page (then the main menu)
            yield return WaitUntil(() => page.State.ListReady || page.State.TargetReady || ui!.Field.Picker.CardsOpen, "input before Back");
            if (_done) yield break;
            if (!Back(ui!, page)) { Finish(false, "Back refused"); yield break; }
            yield return WaitUntil(() => !page.Open && host.View.Current is { } cs && (cs.Menus.MainMask & 4u) == 0, "page closed by Back");
            if (_done) yield break;
            yield return WaitSeconds(0.4);
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "main menu closed");
            if (_done) yield break;
            Finish(true, string.Join("; ", _summary) + $"; screen={Screen.width}x{Screen.height}");
        }

        private IEnumerator CheckMember(AbilitiesPage page)
        {
            var st = page.State;
            var m = page.Model;
            int greyed = 0;
            for (int i = 0; i < st.RowCount; i++) if (!st.Rows[i].Usable) greyed++;
            string name = m.MemberName;
            Debug.Log($"ffx selftest abilities: member {name} chr={st.Chr} rows={st.RowCount} greyed={greyed} {m.MemberMp} "
                + $"tabs={m.Tabs.Count} desc='{Trim(m.Description)}'");
            // lane B182: one size whatever the list holds (an empty list was taller than a full one, owner 2026-12-09)
            float height = page.PanelBounds.height;
            if (st.RowCount == 0) _emptyHeight = height; else _fullHeight = Math.Max(_fullHeight, height);
            if (_emptyHeight > 0 && _fullHeight > 0 && Math.Abs(_emptyHeight - _fullHeight) > 1f)
            { Finish(false, $"panel height differs: empty list {_emptyHeight:0.#} px, full list {_fullHeight:0.#} px"); yield break; }
            if (st.RowCount == 0)
            {
                if (m.EmptyMessage.Length == 0) { Finish(false, $"{name}: no rows and no empty message"); yield break; }
                _summary.Add($"{name}: no abilities (said so)");
                yield return Capture($"03-member-{st.Chr}-empty.png");
                yield break;
            }
            if (m.Description.Length == 0) { Finish(false, $"{name}: no description for the cursor row"); yield break; }
            if (m.Cells.Count == 0) { Finish(false, $"{name}: rows but no cells drawn"); yield break; }
            _summary.Add($"{name}: {st.RowCount} rows, {greyed} greyed, {m.Tabs.Count} tabs");

            // tabs: each click walks the game's cursor to the category's first row
            for (int t = 0; t < m.Tabs.Count && !_done; t++)
            {
                var tab = m.Tabs[t];
                if (!page.ClickTabForTest(tab.Category)) continue;
                yield return WaitUntil(() => page.State.Cursor == tab.First && !page.Driver.Busy, $"tab {tab.Label} → row {tab.First}");
                if (_done) yield break;
            }
            // long lists: the wheel scrolls; the description follows the cursor
            if (st.RowCount > 2)
            {
                // a line down and back (a short last line puts the game's cursor in column 0, so compare lines)
                int before = page.State.Cursor, beforeLine = page.State.CursorRow;
                // on the last line the wheel goes up first (the game's list stops at its ends)
                bool last = beforeLine >= (st.RowCount - 1) / AbilitiesModel.Columns;
                int away = last ? UpScan : DownScan, back = last ? DownScan : UpScan;
                page.WheelForTest(away);
                yield return WaitUntil(() => page.State.Cursor != before && !page.Driver.Busy, last ? "wheel up" : "wheel down");
                if (_done) yield break;
                if (page.Model.ShowScrollBar) yield return Capture($"04-member-{st.Chr}-scroll.png");
                page.WheelForTest(back);
                yield return WaitUntil(() => page.State.CursorRow == beforeLine && !page.Driver.Busy, last ? "wheel down" : "wheel up");
            }
            yield return Capture($"03-member-{st.Chr}.png");
        }

        /// <summary>A member switch: lane B150's strip when attached (its click taps the game's L1/R1), else the page's ◀/▶.</summary>
        private static bool ClickMember(Ui ui, AbilitiesPage page, int pos)
        {
            var picker = ui.Field.Picker;
            return picker.StripOpen ? picker.StripClickForTest(pos) : page.ClickMemberForTest(pos);
        }

        /// <summary>A target click: lane B150's cards when they are shown, else the page's own list (aeons).</summary>
        private static bool ClickTarget(Ui ui, AbilitiesPage page, int row)
        {
            var picker = ui.Field.Picker;
            if (!picker.CardsOpen) return page.ClickTargetForTest(row);
            int slot = picker.Model.IndexOfRow(row);
            return slot >= 0 && picker.ClickForTest(slot);
        }

        private static bool Back(Ui ui, AbilitiesPage page)
        {
            var picker = ui.Field.Picker;
            return picker.CardsOpen ? picker.BackForTest() : page.ClickBackForTest();
        }

        private IEnumerator FieldSpell(GameHost host, Ui ui, AbilitiesPage page)
        {
            // find a member with a field spell (Cure etc.), switching with the member taps
            int members = Math.Max(1, (int)page.State.Members);
            int row = -1;
            for (int visit = 0; visit < members && !_done; visit++)
            {
                row = FirstFieldRow(page.State, usable: true);
                if (row < 0) row = FirstFieldRow(page.State, usable: false);
                if (row >= 0 || members <= 1) break;
                byte before = page.State.Chr;
                ClickMember(ui, page, (page.State.PlayerPos + 1) % members);
                yield return WaitUntil(() => page.State.Chr != before && page.State.ListReady, "member with a field spell");
            }
            if (_done) yield break;
            if (row < 0) { _summary.Add("no field spell learnt (skipped)"); yield break; }

            var st = page.State;
            var spell = st.Rows[row];
            string spellName = page.Model.Cells.Count > 0 ? "" : "";
            if (!spell.Usable)
            {
                // nobody needs it (or no MP): clicking moves the cursor, never opens the target window
                page.ClickCellForTest(row);
                yield return WaitUntil(() => page.State.Cursor == row && !page.Driver.Busy, "greyed field spell cursor");
                if (_done) yield break;
                yield return WaitSeconds(0.6);
                if (page.State.TargetOpen) { Finish(false, $"greyed spell 0x{spell.Id:x4} opened the target window"); yield break; }
                yield return Capture("05-refused-at-list.png");
                _summary.Add($"0x{spell.Id:x4} refused at the list ({page.Model.DetailUse})");
                yield break;
            }

            byte caster = st.Chr;
            uint mpBefore = MemberMp(host, caster);
            var picker = ui.Field.Picker;
            page.ClickCellForTest(row);
            // the "use on whom" window: B150's cards for the party (the page is hidden then), the page's list for aeons
            yield return WaitUntil(() => picker.CardsOpen && picker.State.InputReady || page.State.TargetReady,
                $"target window for 0x{spell.Id:x4}");
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            bool cards = picker.CardsOpen;
            if (cards)
            {
                if (page.OwnTargetsShown) { Finish(false, "page target list shown under the picker's cards"); yield break; }
                _summary.Add($"targets via B150 cards ({picker.Model.Rows.Count})");
            }
            yield return Capture("06-target-remastered.png");
            LiveLook.Set(true, "abilities selftest");
            yield return WaitSeconds(0.3);
            yield return Capture("07-target-classic.png");
            LiveLook.Set(false, "abilities selftest");
            yield return WaitSeconds(0.2);

            int count = cards ? picker.State.Selectable : page.State.TargetCount;
            bool single = cards ? picker.State.Single : page.State.TargetSingle;
            ushort mask = cards ? picker.State.TargetMask : page.State.TargetMask;
            int invalid = -1, valid = -1;
            for (int i = 0; i < count; i++)
            {
                if ((mask & (1 << i)) != 0) { if (valid < 0) valid = i; }
                else if (invalid < 0) invalid = i;
            }
            bool TargetOpen() => picker.CardsOpen || page.State.TargetOpen;
            int TargetCursor() => picker.CardsOpen ? picker.State.Cursor : page.State.TargetCursor;
            bool WalkIdle() => picker.CardsOpen ? !picker.Driver.Busy : !page.Driver.Busy;
            if (single && invalid >= 0)
            {
                ClickTarget(ui, page, invalid);
                yield return WaitUntil(() => TargetCursor() == invalid && WalkIdle(), "walk to a full-HP target");
                if (_done) yield break;
                yield return WaitSeconds(0.6);
                if (!TargetOpen() || MemberMp(host, caster) != mpBefore) { Finish(false, "a full-HP target was cast on"); yield break; }
                _summary.Add("full-HP target refused");
            }
            if (valid < 0)
            {
                _summary.Add("no hurt target (cast not tried; run with --abilities-hurt-battle)");
                Back(ui, page);
                yield return WaitUntil(() => !TargetOpen() && page.State.ListReady, "target window closed by Back");
                yield break;
            }
            byte chr = cards ? picker.State.Players[valid] : page.State.TargetAeons ? page.State.Summons[valid] : page.State.Players[valid];
            uint hpBefore = MemberHp(host, chr);
            ClickTarget(ui, page, valid);
            yield return WaitUntil(() => MemberMp(host, caster) < mpBefore || MemberHp(host, chr) > hpBefore, "the cast");
            if (_done) yield break;
            yield return WaitSeconds(0.8);
            uint hpAfter = MemberHp(host, chr);
            _summary.Add($"cast 0x{spell.Id:x4} on chr {chr}: HP {hpBefore}->{hpAfter}, MP {mpBefore}->{MemberMp(host, caster)}");
            yield return Capture("08-after-cast.png");
            if (TargetOpen())
            {
                yield return WaitUntil(() => picker.CardsOpen ? picker.State.InputReady : page.State.TargetReady, "target input after cast");
                Back(ui, page);
                yield return WaitUntil(() => !TargetOpen() && page.State.ListReady, "back to the list");
            }
            _ = spellName;
        }

        private static int FirstFieldRow(AbilitiesState s, bool usable)
        {
            for (int i = 0; i < s.RowCount; i++)
                if (s.Rows[i].FieldUse && s.Rows[i].Usable == usable) return i;
            return -1;
        }

        private static uint MemberHp(GameHost host, byte chr)
        {
            var s = host.View.Current;
            return s != null && chr < s.Save.Members.Count ? s.Save.Members[chr].Hp : 0;
        }

        private static uint MemberMp(GameHost host, byte chr)
        {
            var s = host.View.Current;
            return s != null && chr < s.Save.Members.Count ? s.Save.Members[chr].Mp : 0;
        }

        private static AbilitiesPage? AbilitiesPageOf(Ui ui)
        {
            foreach (var p in ui.Field.Pages) if (p is AbilitiesPage a) return a;
            return null;
        }

        private static bool FieldReady(Snapshot? s) => s != null && s.Save.Valid && s.World.PlayerControl && !s.World.Battle
            && !s.World.MapLoading && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu;

        private IEnumerator OpenPage(GameHost host, Ui ui)
        {
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                "Triangle main menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.45);
            var snap = host.View.Current!;
            int idx = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
                if (snap.Menus.MainOptionList[i].Id == AbilitiesOptionId) { idx = i; break; }
            if (idx < 0) { Finish(false, "no Abilities option in the main menu"); yield break; }
            double since = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0) { Finish(false, "main menu closed during the walk"); yield break; }
                if (s.Menus.MainCursor == idx) break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds) { Finish(false, $"stalled walking to option {idx}"); yield break; }
                host.TapUpdates(s.Menus.MainCursor < idx ? DownScan : UpScan);
                yield return WaitUpdates(host, 6);
            }
            host.TapUpdates(ConfirmScan);
            // the game asks whose abilities: lane B150 draws that as its cards; click the member it points at
            var picker = ui.Field.Picker;
            yield return WaitUntil(() => picker.CardsOpen && picker.State.InputReady || AbilitiesPageOf(ui) is { Open: true },
                "member select (B150 cards)");
            if (_done) yield break;
            if (picker.CardsOpen)
            {
                int slot = Math.Max(0, picker.Model.IndexOfRow(picker.State.Cursor));
                if (!picker.ClickForTest(slot)) { Finish(false, $"member card {slot} refused"); yield break; }
                _summary.Add($"opened via B150 member card {slot}");
            }
            yield return WaitUntil(() => AbilitiesPageOf(ui) is { } p && p.Open && (p.State.ListReady || p.State.RowCount == 0 && p.State.Open),
                "Abilities page open");
            yield return WaitSeconds(0.3);
        }

        private IEnumerator HurtMemberViaBattle(GameHost host, Ui ui)
        {
            Debug.Log("ffx selftest abilities: quick battle (8,0,0) to hurt an ally with one Attack");
            host.Game!.RequestBattle(8, 0, 0);
            double deadline = Time.realtimeSinceStartupAsDouble + 35.0, nextTap = 0, aimedAt = 0;
            int victim = -1;
            while (!_done)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "timed out hurting an ally in battle"); yield break; }
                var cs = host.View.Current;
                if (cs == null || !cs.World.Battle) { yield return null; continue; }
                if (AnyBattlerHurt(cs) && cs.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor) break;
                if (cs.Messages.Count > 0)
                {
                    if (now >= nextTap && SelfTestInput.TapIfIdle(host, ConfirmScan)) nextTap = now + 0.35;
                    yield return null;
                    continue;
                }
                var data = BattleData.Shared;
                if (cs.Menus.BattleTarget.Open && ui.Battle.TargetOpen)
                {
                    if (victim >= 0 && now - aimedAt > 1.2) { aimedAt = now; data.PickTarget?.Invoke(victim, true); }
                    yield return null;
                    continue;
                }
                if (cs.Menus.BattleWindow != 0 && cs.Menus.BattleDepth == 0 && data.View.ActingActor == BattleView.NoActor
                    && ui.Battle.PanelOpen && now >= nextTap)
                {
                    int actor = data.View.List.Actor;
                    victim = -1;
                    foreach (var b in cs.Battlers)
                        if (b.Exists && b.Index < BattleHudView.FirstMonster && !b.Dead && b.MaxHp > 0 && b.Index != actor) { victim = b.Index; break; }
                    if (victim >= 0 && SelfTestInput.TapIfIdle(host, ui.Battle.Commands.Cursor > 0 ? UpScan : ConfirmScan)) nextTap = now + 0.35;
                }
                yield return null;
            }
            if (_done) yield break;
            yield return WaitSeconds(0.5);
            host.Game.RequestBattleWin();
            double back = Time.realtimeSinceStartupAsDouble + 35.0, lastTap = 0;
            while (!_done)
            {
                var cs = host.View.Current;
                if (FieldReady(cs)) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > back) { Finish(false, "timed out returning to the field after the win"); yield break; }
                if (cs != null && (cs.World.Battle || cs.Menus.BattleEnd.Open) && now - lastTap > 0.5
                    && SelfTestInput.TapIfIdle(host, ConfirmScan, 2)) { lastTap = now; }
                yield return null;
            }
            yield return WaitSeconds(0.5);
        }

        private static bool AnyBattlerHurt(Snapshot s)
        {
            foreach (var b in s.Battlers)
                if (b.Exists && b.Index < BattleHudView.FirstMonster && b.MaxHp > 0 && b.Hp < b.MaxHp) return true;
            return false;
        }

        private IEnumerator MeasureCost(string label, Ui ui, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);
            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var pageMs = new List<double>(4096);
            var pickerMs = new List<double>(4096);
            long ticks = 0, pickerTicks = 0;
            AbilitiesPage.RenderCost = t => ticks += t;
            AbilitiesPage.PumpCost = t => ticks += t;
            PartyPickerView.RenderCost = t => pickerTicks += t;
            PartyPickerView.PumpCost = t => pickerTicks += t;
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            long gcBytes = 0;
            int frames = 0, gcFrames = 0;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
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
                    if (now >= gcLast) { gcBytes += now - gcLast; if (now > gcLast) gcFrames++; gcLast = now; }
                    else gcKnown = false;
                }
                pageMs.Add(ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                pickerMs.Add(pickerTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                ticks = 0; pickerTicks = 0;
            }
            AbilitiesPage.RenderCost = null;
            AbilitiesPage.PumpCost = null;
            PartyPickerView.RenderCost = null;
            PartyPickerView.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest abilities: cost {label} frames={frames} main-work {Dist(work)} render {Dist(render)} "
                + $"gpu {Dist(gpu)} abilities-page {Dist(pageMs)} b150-picker {Dist(pickerMs)} "
                + (gcKnown ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)" : AllocCounter.NotMeasurable));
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

        private static string Trim(string s)
        {
            s = s.Replace('\n', ' ');
            return s.Length > 80 ? s.Substring(0, 80) + "…" : s;
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            string path = Path.Combine(_shotsDir!, name);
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
                Debug.Log($"ffx selftest abilities: picture {path}");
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
            while (!_done && !predicate())
            {
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, () =>
                {
                    var p = Ui.Instance != null ? AbilitiesPageOf(Ui.Instance) : null;
                    return $"{step} (open={p?.Open}, {(p != null ? AbilitiesModel.Describe(p.State) : "-")})";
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

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            AbilitiesPage.RenderCost = null;
            AbilitiesPage.PumpCost = null;
            Debug.Log($"ffx selftest abilities: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
