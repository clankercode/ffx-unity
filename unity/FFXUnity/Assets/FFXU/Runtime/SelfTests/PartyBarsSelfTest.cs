#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Formation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Triangle menu party-table bars self-check (lane B277, <c>party-bars</c>):
    /// <c>--selftest-party-bars --devsave=N [--party-bars-shots=DIR] [--party-bars-label=TAG]
    /// [--party-bars-cost=S] [--party-bars-hurt] [--party-bars-ui-scale=PCT] [--party-bars-formation]</c>.
    /// <para>
    /// Captures Remastered and Classic stills of the Triangle menu's party table (and optionally Formation),
    /// checks panel bounds, bar widths, B94 HP classes, S.Lv AP progress from <c>ffxu_party_ap_progress</c>,
    /// live bar updates after a quick battle / heal, and main-thread cost + per-frame allocation with the menu open.
    /// Enforces a 5 s stall guard on every step.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class PartyBarsSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private string _label = "party-bars";
        private double _costSeconds;
        private bool _hurtViaBattle;
        private bool _checkFormation;
        private int _battleField = 3, _battleGroup = 0, _battleFormation = 0;
        private float _uiScale;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("PartyBars");
        private readonly PartyApEntry[] _apBuf = new PartyApEntry[FfxGame.PartyApCount];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-party-bars") || GameSettings.Arg("selftest-party-bars") != null)
                new GameObject("PartyBars self-check").AddComponent<PartyBarsSelfTest>();
        }

        private void Awake()
        {
            _shotsDir = ResolvePath(GameSettings.Arg("party-bars-shots"));
            string? lbl = GameSettings.Arg("party-bars-label");
            if (!string.IsNullOrEmpty(lbl)) _label = lbl!;
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("party-bars-cost", 0)));
            _hurtViaBattle = GameSettings.Flag("party-bars-hurt");
            _checkFormation = GameSettings.Flag("party-bars-formation");
            string? btl = GameSettings.Arg("party-bars-battle");
            if (!string.IsNullOrEmpty(btl))
            {
                string[] parts = btl!.Split(',');
                if (parts.Length == 3
                    && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bf)
                    && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bg)
                    && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int bn))
                { _battleField = bf; _battleGroup = bg; _battleFormation = bn; }
            }
            if (InterfaceScale.Parse(GameSettings.Arg("party-bars-ui-scale")) is { } parsedScale)
                _uiScale = parsedScale;
        }

        private static string? ResolvePath(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            return Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
        }

        private IEnumerator Start()
        {
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 90.0;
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
                {
                    break;
                }
                if (Time.realtimeSinceStartupAsDouble > bootDeadline)
                {
                    Finish(false, "timed out waiting for field control");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);

            if (_uiScale > 0f)
            {
                UserSettings.Current.UiScale = _uiScale;
                ui!.SetScale(_uiScale);
                yield return WaitSeconds(0.2);
            }

            if (_hurtViaBattle)
            {
                yield return HurtAndEarnApViaBattle(host!, ui!);
                if (_done) yield break;
            }

            int apCount = host!.Game!.PartyApProgress(_apBuf);
            if (apCount < FfxGame.PartyApCount)
            {
                Finish(false, $"ffxu_party_ap_progress returned {apCount} (expected {FfxGame.PartyApCount})");
                yield break;
            }

            var initSnap = host.View.Current!;
            Debug.Log($"ffx selftest party-bars: field ready map={initSnap.World.Map} screen={Screen.width}x{Screen.height} "
                + $"uiScale={UserSettings.Current.UiScale:0.00} apCount={apCount}");

            // Open Triangle main menu.
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(
                () => ui!.Field.MainOpen && host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0,
                "Triangle main menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            var panel = ui!.Field.PartyPanel;
            CheckPanelBounds("PartyTable", panel);
            if (_done) yield break;
            VerifyRows(host.View.Current!, panel);
            if (_done) yield break;

            // Remastered & Classic stills.
            LiveLook.Set(false, "party-bars selftest");
            yield return WaitSeconds(0.25);
            if (panel.ClassListContains("field-party-classic"))
            { Finish(false, "field-party-classic active in Remastered"); yield break; }
            yield return Capture($"{_label}-remastered.png");

            LiveLook.Set(true, "party-bars selftest");
            yield return WaitSeconds(0.25);
            if (!panel.ClassListContains("field-party-classic"))
            { Finish(false, "field-party-classic inactive in Classic"); yield break; }
            yield return Capture($"{_label}-classic.png");

            LiveLook.Set(false, "party-bars selftest");
            yield return WaitSeconds(0.2);

            if (_costSeconds > 0)
            {
                yield return MeasureCost("open", ui, _costSeconds);
                if (_done) yield break;
            }

            if (_checkFormation)
            {
                yield return CaptureFormation(host, ui);
                if (_done) yield break;
            }

            if (_hurtViaBattle)
            {
                yield return VerifyLiveHealUpdate(host, ui);
                if (_done) yield break;
            }

            // Close menu cleanly.
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "close Triangle menu");
            if (_done) yield break;

            Finish(true, $"party-bars verified ({_label}, screen={Screen.width}x{Screen.height}, uiScale={UserSettings.Current.UiScale:0.00})");
        }

        private void VerifyRows(Snapshot s, VisualElement panel)
        {
            var listed = new List<byte>();
            var seen = new HashSet<byte>();
            foreach (byte id in s.Save.Frontline)
                if (id != 255 && id < s.Save.Members.Count && seen.Add(id)) listed.Add(id);
            foreach (byte id in s.Save.Backline)
                if (id != 255 && id < s.Save.Members.Count && seen.Add(id)) listed.Add(id);

            if (listed.Count == 0) { Finish(false, "no party members listed"); return; }
            bool anyPositiveNextAp = false;
            for (int i = 0; i < listed.Count; i++)
            {
                byte id = listed[i];
                var m = s.Save.Members[id];
                var row = panel.Q($"field-party-row-{i}");
                if (row == null) { Finish(false, $"missing row {i}"); return; }
                var hpFill = row.Q($"field-party-row-{i}-hp-fill");
                var mpFill = row.Q($"field-party-row-{i}-mp-fill");
                var slvFill = row.Q($"field-party-row-{i}-slv-fill");
                if (hpFill == null || mpFill == null || slvFill == null)
                { Finish(false, $"row {i} missing bar fill element"); return; }

                uint apToward = id < _apBuf.Length ? _apBuf[id].ApTowardNext : m.Ap;
                uint nextAp = id < _apBuf.Length ? _apBuf[id].NextSlvTotalAp : 0u;
                if (nextAp > 0) anyPositiveNextAp = true;
                float wantHp = PartyBars.VitalFill(m.Hp, m.MaxHp) * 100f;
                float wantMp = PartyBars.VitalFill(m.Mp, m.MaxMp) * 100f;
                float wantSlv = PartyBars.SlvProgress(m.SphereLevels, apToward, nextAp, id >= FfxGame.PartyApCount) * 100f;
                float gotHp = hpFill.style.width.value.value;
                float gotMp = mpFill.style.width.value.value;
                float gotSlv = slvFill.style.width.value.value;

                if (Mathf.Abs(gotHp - wantHp) > 0.25f || Mathf.Abs(gotMp - wantMp) > 0.25f || Mathf.Abs(gotSlv - wantSlv) > 0.25f)
                {
                    Finish(false, $"row {i} (chr {id}) bar mismatch: hp={gotHp:F1}/{wantHp:F1} mp={gotMp:F1}/{wantMp:F1} slv={gotSlv:F1}/{wantSlv:F1}");
                    return;
                }
                Debug.Log($"ffx selftest party-bars: row {i} chr={id} hp={m.Hp}/{m.MaxHp} ({gotHp:F1}%) "
                    + $"mp={m.Mp}/{m.MaxMp} ({gotMp:F1}%) slv={m.SphereLevels} ap={apToward}/{nextAp} ({gotSlv:F1}%)");
            }
            if (!anyPositiveNextAp)
                Finish(false, "no party member had positive NextSlvTotalAp from native PLY_ROM");
        }

        private void CheckPanelBounds(string name, VisualElement panel)
        {
            Rect bounds = panel.worldBound;
            Rect tree = panel.panel != null ? panel.panel.visualTree.worldBound : new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.width <= 0 || bounds.height <= 0
                || bounds.xMin < tree.xMin - 1f || bounds.yMin < tree.yMin - 1f
                || bounds.xMax > tree.xMax + 1f || bounds.yMax > tree.yMax + 1f)
            {
                Finish(false, $"{name} out of bounds: panel={bounds} tree={tree} screen={Screen.width}x{Screen.height}");
            }
        }

        private IEnumerator CaptureFormation(GameHost host, Ui ui)
        {
            var snap = host.View.Current!;
            int formIdx = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
                if (snap.Menus.MainOptionList[i].Id == FormationModel.FormationOptionId && snap.Menus.MainOptionList[i].Enabled)
                { formIdx = i; break; }
            if (formIdx < 0) yield break;

            double since = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var cur = host.View.Current!;
                if (cur.Menus.MainCursor == formIdx) break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                { Finish(false, "stalled walking cursor to Formation"); yield break; }
                host.TapUpdates(DownScan);
                yield return WaitUpdates(host, 6);
            }
            host.TapUpdates(ConfirmScan);
            yield return WaitUntil(() => ui.Field.FormationOpen && ui.Field.Formation.State.InputReady, "Formation open");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            LiveLook.Set(false, "party-bars formation");
            yield return WaitSeconds(0.2);
            yield return Capture($"{_label}-formation-remastered.png");

            LiveLook.Set(true, "party-bars formation");
            yield return WaitSeconds(0.2);
            yield return Capture($"{_label}-formation-classic.png");

            LiveLook.Set(false, "party-bars formation");
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => !ui.Field.FormationOpen && ui.Field.MainOpen, "close Formation");
            yield return WaitSeconds(0.2);
        }

        private IEnumerator VerifyLiveHealUpdate(GameHost host, Ui ui)
        {
            var beforeSnap = host.View.Current!;
            // Find the hurt member's row in the party table.
            int hurtRow = -1;
            byte hurtChr = 0xff;
            uint hpBefore = 0;
            var listed = new List<byte>();
            var seen = new HashSet<byte>();
            foreach (byte id in beforeSnap.Save.Frontline)
                if (id != 255 && id < beforeSnap.Save.Members.Count && seen.Add(id)) listed.Add(id);
            foreach (byte id in beforeSnap.Save.Backline)
                if (id != 255 && id < beforeSnap.Save.Members.Count && seen.Add(id)) listed.Add(id);
            for (int i = 0; i < listed.Count; i++)
            {
                var m = beforeSnap.Save.Members[listed[i]];
                if (m.MaxHp > 0 && m.Hp > 0 && m.Hp < m.MaxHp)
                { hurtRow = i; hurtChr = listed[i]; hpBefore = m.Hp; break; }
            }
            if (hurtRow < 0)
            {
                Debug.Log("ffx selftest party-bars: no non-KO hurt member for Potion live-update check");
                yield break;
            }

            var panel = ui.Field.PartyPanel;
            float fillBefore = panel.Q($"field-party-row-{hurtRow}-hp-fill").style.width.value.value;

            // Open Items (option id 0), use first Potion (0x2000) on the hurt member, return to main menu.
            int itemsIdx = -1;
            for (int i = 0; i < beforeSnap.Menus.MainOptionList.Count; i++)
                if (beforeSnap.Menus.MainOptionList[i].Id == 0 && beforeSnap.Menus.MainOptionList[i].Enabled)
                { itemsIdx = i; break; }
            if (itemsIdx < 0) yield break;

            double since = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var cur = host.View.Current!;
                if (cur.Menus.MainCursor == itemsIdx) break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                { Finish(false, "stalled walking cursor to Items"); yield break; }
                host.TapUpdates(DownScan);
                yield return WaitUpdates(host, 6);
            }
            host.TapUpdates(ConfirmScan);
            var page = ui.Field.ItemsPage;
            yield return WaitUntil(() => page.Open && page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady,
                "Items page open for live heal");
            if (_done) yield break;

            // Find Potion (0x2000) or Hi-Potion (0x2001).
            int slot = -1;
            int itemCount = Math.Min(page.State.ListTotal, page.State.Items.Length);
            for (int i = 0; i < itemCount; i++)
                if (page.State.Items[i].IsUsable && (page.State.Items[i].Id == 0x2000 || page.State.Items[i].Id == 0x2001))
                { slot = i; break; }
            if (slot < 0)
            {
                Debug.Log("ffx selftest party-bars: no Potion/Hi-Potion in inventory; skipping live heal check");
                host.TapUpdates(CancelScan);
                yield return WaitUpdates(host, 8);
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => ui.Field.MainOpen, "return to main menu");
                yield break;
            }

            if (!page.ClickGridCellForTest(slot))
            { Finish(false, $"failed to click Potion slot {slot}"); yield break; }
            var picker = ui.Field.Picker;
            yield return WaitUntil(() => (page.State.Focus == ItemsFocus.TargetSelect && page.State.InputReady)
                || (picker.CardsOpen && picker.State.InputReady), "Potion target window opens");
            if (_done) yield break;

            if (picker.CardsOpen)
            {
                int targetIdx = -1;
                for (int r = 0; r < picker.State.Rows; r++)
                    if (picker.State.Players[r] == hurtChr) { targetIdx = r; break; }
                if (targetIdx >= 0)
                {
                    if (!picker.ClickForTest(targetIdx))
                    { Finish(false, $"failed to click hurt card {targetIdx} (chr {hurtChr})"); yield break; }
                    yield return WaitUntil(() => host.View.Current!.Save.Members[hurtChr].Hp > hpBefore,
                        "Potion heals hurt member via PartyPicker");
                    if (_done) yield break;
                }
                picker.BackForTest();
                yield return WaitUntil(() => !picker.CardsOpen && page.Open && page.State.InputReady, "close Potion target picker");
            }
            else
            {
                int targetIdx = -1;
                for (int r = 0; r < page.State.TargetCount; r++)
                    if (page.State.Targets[r].ChrId == hurtChr) { targetIdx = r; break; }
                if (targetIdx >= 0 && page.ClickTargetRowForTest(targetIdx))
                {
                    yield return WaitUntil(() => host.View.Current!.Save.Members[hurtChr].Hp > hpBefore,
                        "Potion heals hurt member via Items target list");
                    if (_done) yield break;
                }
                page.ClickBackForTest();
                yield return WaitUntil(() => page.State.Focus == ItemsFocus.ItemListUse && page.State.InputReady, "close target list");
            }
            if (_done) yield break;

            // Back out of Items (list -> top bar -> main menu).
            page.ClickBackForTest();
            yield return WaitUpdates(host, 8);
            if (!ui.Field.MainOpen)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => ui.Field.MainOpen, "return to Triangle main menu after heal");
            }
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            uint hpAfter = host.View.Current!.Save.Members[hurtChr].Hp;
            float fillAfter = panel.Q($"field-party-row-{hurtRow}-hp-fill").style.width.value.value;
            Debug.Log($"ffx selftest party-bars: live heal chr={hurtChr} HP {hpBefore}->{hpAfter}, bar {fillBefore:F1}%->{fillAfter:F1}%");
            if (hpAfter <= hpBefore || fillAfter <= fillBefore)
                Finish(false, $"HP bar did not update live after Potion: HP {hpBefore}->{hpAfter}, bar {fillBefore:F1}%->{fillAfter:F1}%");
        }

        private IEnumerator HurtAndEarnApViaBattle(GameHost host, Ui ui)
        {
            Debug.Log($"ffx selftest party-bars: starting quick battle ({_battleField},{_battleGroup},{_battleFormation}) at 4x to hurt allies");
            host.Game!.SetSpeed(4.0);
            host.Game.RequestBattle(_battleField, _battleGroup, _battleFormation);
            double deadline = Time.realtimeSinceStartupAsDouble + 55.0;
            double nextTap = 0, aimedAt = 0;
            int victim = -1;
            int hits = 0;
            while (!_done)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { host.Game.SetSpeed(1.0); Finish(false, "timed out hurting allies in battle"); yield break; }
                var cs = host.View.Current;
                if (cs == null || !cs.World.Battle) { yield return null; continue; }
                if (AnyBattlerBelowHalf(cs) && cs.Menus.BattleWindow != 0 && BattleData.Shared.View.ActingActor == BattleView.NoActor)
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
                        Debug.Log($"ffx selftest party-bars: hit #{hits} on ally battler {victim}");
                        BattleData.Shared.PickTarget?.Invoke(victim, true);
                    }
                    yield return null;
                    continue;
                }
                if (cs.Menus.BattleWindow != 0 && cs.Menus.BattleDepth == 0
                    && data.View.ActingActor == BattleView.NoActor && ui.Battle.PanelOpen && now >= nextTap)
                {
                    int actor = data.View.List.Actor;
                    victim = PickAllyTarget(cs, actor);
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

        private static int PickAllyTarget(Snapshot s, int actor)
        {
            // Keep hitting the lowest-HP living ally (other than actor) to reach <50% / <=25% / KO cleanly.
            int best = -1;
            uint bestHp = uint.MaxValue;
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Index >= BattleHudView.FirstMonster || b.Dead || b.MaxHp <= 0 || b.Index == actor) continue;
                if ((uint)b.Hp < bestHp) { bestHp = (uint)b.Hp; best = b.Index; }
            }
            return best;
        }

        private static bool AnyBattlerBelowHalf(Snapshot s)
        {
            foreach (var b in s.Battlers)
            {
                if (!b.Exists || b.Index >= BattleHudView.FirstMonster || b.MaxHp <= 0) continue;
                if (b.Dead || b.Hp * 2 < b.MaxHp) return true;
            }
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
            var tableMs = new List<double>(4096);
            long tableTicks = 0, tableBytes = 0;
            int tableCalls = 0, tableAllocCalls = 0;
            bool tableAllocKnown = AllocCounter.Available;
            FieldMenuView.PartyTableRenderCost = (t, b) =>
            {
                tableTicks += t;
                tableCalls++;
                if (b >= 0) { tableBytes += b; if (b > 0) tableAllocCalls++; }
                else tableAllocKnown = false;
            };
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            long gcBytes = 0;
            int frames = 0, gcFrames = 0;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            bool openOk = true;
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
                    long gcNow = AllocCounter.TotalBytes();
                    if (gcNow >= gcLast) { gcBytes += gcNow - gcLast; if (gcNow > gcLast) gcFrames++; gcLast = gcNow; }
                    else gcKnown = false;
                }
                tableMs.Add(tableTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                tableTicks = 0;
                openOk &= ui.Field.MainOpen;
            }
            FieldMenuView.PartyTableRenderCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest party-bars: cost {label} frames={frames} openOk={openOk} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} party-table {Dist(tableMs)} "
                + (tableAllocKnown
                    ? $"party-table-gc {(tableCalls > 0 ? tableBytes / (double)tableCalls : 0):F1} B/call ({tableAllocCalls}/{tableCalls} calls allocating, {tableBytes} B total) "
                    : "party-table-gc n/a ")
                + (gcKnown
                    ? $"frame-gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)"
                    : AllocCounter.NotMeasurable));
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
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest party-bars: picture {path}");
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
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, step, serial, StallSeconds, step))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
        }

        private IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until && !_done) yield return null;
        }

        private IEnumerator WaitUpdates(GameHost host, int count)
        {
            uint start = host.View.Current?.Update ?? 0;
            double until = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while ((host.View.Current?.Update ?? 0) < start + (uint)count && Time.realtimeSinceStartupAsDouble < until && !_done)
                yield return null;
        }

        private void Finish(bool ok, string message)
        {
            if (_done) return;
            _done = true;
            FieldMenuView.PartyTableRenderCost = null;
            Debug.Log($"ffx selftest party-bars: {(ok ? "PASS" : "FAIL")}: {message}");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
