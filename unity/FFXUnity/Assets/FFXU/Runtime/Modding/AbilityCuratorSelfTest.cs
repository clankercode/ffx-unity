// FFXU (lane B431, ability-unlearn): live self-check for the bundled Ability Curator on a developer save.
// Triangle › Abilities: the page action on a row the rules allow (both looks), the confirm, the unlearn; a save, a load
// (the game gives the bit back from the Sphere Grid; the kept set takes it away again); an edit refused in battle;
// Esc › Mods: the per-character list in both looks and with cheats off; "Learn again". Saves step stills.
using System;
using System.Collections;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B431 live check:
    /// <c>--selftest-ability-curator --devsave=108 --mods --language=en --assume-focus --mute [--curator-shots=DIR]</c>.
    /// </summary>
    internal sealed class AbilityCuratorSelfTest : MonoBehaviour
    {
        private const string ModId = "ability-curator";
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, UpScan = 0xc8, DownScan = 0xd0;
        private const int AbilitiesOptionId = 1;
        private const double StepSeconds = 12.0;

        private string _folder = "", _bundled = "", _stores = "", _shotsDir = "";
        private bool _done;
        private GameHost _host; // for a FAIL line: what its last read answered
        private SelfTestInput _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-ability-curator") && GameSettings.Arg("selftest-ability-curator") == null) return;
            var test = new GameObject("Ability curator check").AddComponent<AbilityCuratorSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-curator-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-curator-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-curator-stores");
            string shots = GameSettings.Arg("curator-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "curator-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            try { test.Prepare(); }
            catch (Exception e)
            {
                test.Finish(false, "preparing the ability-curator copy: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = test._stores;
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores, _shotsDir })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shotsDir);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            string toml = File.ReadAllText(Path.Combine(src, "mod.toml"));
            if (!toml.Contains("enabled = false")) throw new IOException("ability-curator mod.toml lacks 'enabled = false'");
            string dst = Path.Combine(_bundled, ModId);
            Directory.CreateDirectory(dst);
            File.WriteAllText(Path.Combine(dst, "mod.toml"), toml.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(src, "main.lua"), Path.Combine(dst, "main.lua"));
        }

        private void Start()
        {
            // Lane B543: anything thrown before the steps run would end the check with no verdict line: a FAIL line then.
            try { Begin(); }
            catch (Exception e) { Finish(false, "the check did not start: " + e.GetType().Name + ": " + e.Message); }
        }

        private void Begin()
        {
            if (_done) return;
            _input = new SelfTestInput("AbilityCurator");
            var host = GameHost.Instance;
            _host = host;
            if (host == null) { Finish(false, "no GameHost"); return; }
            SelfTestSteps.Start(this, Run(host), GameSettings.Int("selftest-timeout", 300), detail => Finish(false, detail));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = true;

            // 1. field control, the mod running
            yield return WaitField(host, deadline);
            if (_done) yield break;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (ui == null || mods == null || mods.Host.Find(ModId) is not { Running: true } mod)
            { Finish(false, "ability-curator mod is not running"); yield break; }
            if (mod.AbilityPageAction == null) { Finish(false, "the mod registered no page action"); yield break; }
            Log($"field ready: map={host.View.Current.World.Map}");

            // 2. Triangle › Abilities, a row the rules allow (not a field spell: a click walks the cursor only)
            yield return OpenPage(host, ui);
            if (_done) yield break;
            var page = AbilitiesPageOf(ui);
            if (page == null) { Finish(false, "no Abilities page"); yield break; }
            int chr = page.State.Chr, pick = -1, refusedRow = -1;
            string refusedWhy = "";
            for (int i = 0; i < page.State.RowCount; i++)
            {
                var row = page.State.Rows[i];
                var sel = mods.Host.CheckAbility(chr, row.Id);
                if (sel.Allowed && !row.FieldUse && pick < 0) pick = i;
                if (!sel.Allowed && !row.FieldUse && refusedRow < 0) { refusedRow = i; refusedWhy = sel.Refused; }
            }
            if (pick < 0) { Finish(false, $"no row of chr {chr} may be unlearned ({page.State.RowCount} rows)"); yield break; }
            int cmd = page.State.Rows[pick].Id;
            string name = mods.Host.CheckAbility(chr, cmd).Name;
            Log($"chr={chr} rows={page.State.RowCount} pick row {pick} 0x{cmd:x4} '{name}'; refused row {refusedRow}: {refusedWhy}");

            // a refused row greyed with its reason (review of B431): this member's, else the first member that has one
            int homePos = page.State.PlayerPos;
            if (refusedRow < 0)
            {
                for (int pos = 0; pos < page.State.Members && refusedRow < 0; pos++)
                {
                    if (pos == page.State.PlayerPos) continue;
                    int want = pos;
                    if (!page.ClickMemberForTest(want)) continue;
                    yield return Wait(() => page.State.PlayerPos == want && page.State.ListReady && !page.Driver.Busy, StepSeconds);
                    yield return WaitFrames(6);
                    for (int i = 0; i < page.State.RowCount; i++)
                    {
                        var row = page.State.Rows[i];
                        var sel = mods.Host.CheckAbility(page.State.Chr, row.Id);
                        if (!sel.Allowed && !row.FieldUse) { refusedRow = i; refusedWhy = sel.Refused; break; }
                    }
                    Log($"member pos {want} chr {page.State.Chr}: {page.State.RowCount} rows, refused row {refusedRow}");
                }
            }
            if (refusedRow >= 0)
            {
                page.ClickCellForTest(refusedRow);
                yield return Wait(() => page.State.Cursor == refusedRow && !page.Driver.Busy, StepSeconds);
                yield return WaitFrames(6);
                if (page.ActionButtonForTest.enabledSelf) { Finish(false, "the refused row's action is not greyed"); yield break; }
                Log($"refused row chr {page.State.Chr} row {refusedRow}: button '{page.ActionButtonForTest.text}', hint '{page.HintTextForTest}'");
                if (!page.HintTextForTest.Contains(refusedWhy)) { Finish(false, "the refused row's hint lacks its reason: " + page.HintTextForTest); yield break; }
                yield return Shot("01-page-refused");
            }
            else Log("no member has a refused row on this save");
            if (page.State.PlayerPos != homePos)
            {
                page.ClickMemberForTest(homePos);
                yield return Wait(() => page.State.PlayerPos == homePos && page.State.ListReady && !page.Driver.Busy, StepSeconds);
                yield return WaitFrames(6);
                if (page.State.Chr != chr) { Finish(false, $"could not switch back to chr {chr} ({page.State.Chr})"); yield break; }
                for (int i = 0; i < page.State.RowCount; i++) if (page.State.Rows[i].Id == cmd) { pick = i; break; }
            }
            page.ClickCellForTest(pick);
            yield return Wait(() => page.State.Cursor == pick && !page.Driver.Busy, StepSeconds);
            yield return WaitFrames(6);
            if (page.State.Cursor != pick) { Finish(false, $"cursor did not reach row {pick} ({page.State.Cursor})"); yield break; }
            if (!page.ActionButtonForTest.enabledSelf || !page.ActionButtonForTest.text.Contains(name))
            { Finish(false, $"action not offered: '{page.ActionButtonForTest.text}' enabled={page.ActionButtonForTest.enabledSelf}"); yield break; }
            LiveLook.Set(false, "curator selftest");
            yield return WaitFrames(10);
            yield return Shot("02-page-action-remastered");
            LiveLook.Set(true, "curator selftest");
            yield return WaitFrames(10);
            yield return Shot("03-page-action-classic");
            LiveLook.Set(false, "curator selftest");
            yield return WaitFrames(6);

            // 3. the confirm, then the unlearn (the list loses the row)
            int rowsBefore = page.State.RowCount;
            page.PressActionForTest();
            yield return WaitFrames(4);
            if (!page.ActionArmedForTest) { Finish(false, "first press did not arm the confirm"); yield break; }
            if (Learned(host.Game, chr, cmd) != true) { Finish(false, "the first press changed the bit"); yield break; }
            yield return Shot("04-page-confirm");
            page.PressActionForTest();
            yield return Wait(() => Learned(host.Game, chr, cmd) == false, StepSeconds);
            if (Learned(host.Game, chr, cmd) != false) { Finish(false, "the second press did not unlearn"); yield break; }
            yield return Wait(() => page.State.RowCount == rowsBefore - 1, 5.0);
            yield return WaitFrames(8);
            Log($"unlearned 0x{cmd:x4}: rows {rowsBefore} -> {page.State.RowCount}; grid {GridHas(host.Game, chr, cmd)}; hint '{page.HintTextForTest}'");
            if (page.State.RowCount != rowsBefore - 1) { Finish(false, "the open list did not lose the row"); yield break; }
            yield return Shot("05-page-after-unlearn");
            // cost (review of B431): the process's GC bytes over 120 still frames, page open, then closed in the field
            yield return WaitFrames(30);
            yield return Measure("page open, still");
            yield return ClosePage(host, page);
            if (_done) yield break;
            yield return WaitFrames(30);
            yield return Measure("page closed, field");

            // 4. save, load: the game gives the bit back from the grid; the kept set clears it again
            yield return Wait(() => host.Game.SaveAvailability == 1 && !ui.SaveBusy, 8.0);
            if (host.Game.SaveAvailability != 1 || ui.SaveBusy) { Finish(false, "save not available"); yield break; }
            ui.SaveHere(host.Game);
            if (!ui.SaveBusy) { Finish(false, "SaveHere did not start: " + host.Game.LastError); yield break; }
            yield return Wait(() => !ui.SaveBusy, 15.0);
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry)) { Finish(false, "saved slot not found or LoadSave refused"); yield break; }
            Log("reloading " + entry.Label);
            bool sawRegrant = false;
            double loadSince = Time.realtimeSinceStartupAsDouble;
            while (Time.realtimeSinceStartupAsDouble - loadSince < 40.0)
            {
                if (Learned(host.Game, chr, cmd) == true) sawRegrant = true;
                var s = host.View.Current;
                if (Time.realtimeSinceStartupAsDouble - loadSince > 3.0 && FieldReady(s) && !ui.SaveBusy) break;
                yield return null;
            }
            yield return Wait(() => Learned(host.Game, chr, cmd) == false, StepSeconds);
            if (Learned(host.Game, chr, cmd) != false) { Finish(false, "after save + load the ability came back"); yield break; }
            Log($"after save + load: learned=false (game re-grant seen: {sawRegrant}); kept={Kept(host.Game, chr, cmd)}");

            // 5. Esc › Mods: the list per character, both looks, cheats off
            yield return OpenModsPage(ui);
            if (_done) yield break;
            var mp = ui.Pause.ModsViewForTest;
            string section = "chr-" + chr;
            mp.SetSectionCollapsedForTest(section, false);
            yield return Wait(() => FindRow(mp, name) >= 0, 5.0);
            int listed = FindRow(mp, name);
            if (listed < 0) { Finish(false, $"'{name}' not listed on the Mods page"); yield break; }
            mp.Select(listed, false);
            yield return WaitFrames(8);
            yield return Shot("06-mods-remastered");
            LiveLook.Set(true, "curator selftest");
            yield return WaitFrames(10);
            yield return Shot("07-mods-classic");
            LiveLook.Set(false, "curator selftest");
            UserSettings.Current.AllowCheatMods = false;
            yield return Wait(() => mp.IsSectionLocked(section) && mp.IsSectionCollapsed(section), 5.0);
            if (!mp.IsSectionLocked(section) || !mp.IsSectionCollapsed(section))
            { Finish(false, "cheats off did not lock the character's section"); yield break; }
            yield return WaitFrames(6);
            yield return Shot("08-mods-cheats-off");
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => !mp.IsSectionLocked(section), 5.0);
            mp.SetSectionCollapsedForTest(section, false);
            yield return WaitFrames(6);

            // 6. Learn again
            listed = FindRow(mp, name);
            if (listed < 0 || !mp.ClickButtonForTest(listed, 0)) { Finish(false, $"could not click Learn again (row {listed})"); yield break; }
            bool gridHas = GridHas(host.Game, chr, cmd) == true;
            yield return Wait(() => Kept(host.Game, chr, cmd) == false && (!gridHas || Learned(host.Game, chr, cmd) == true), StepSeconds);
            if (Kept(host.Game, chr, cmd) != false || (gridHas && Learned(host.Game, chr, cmd) != true))
            { Finish(false, $"Learn again: kept={Kept(host.Game, chr, cmd)} learned={Learned(host.Game, chr, cmd)} grid={gridHas}"); yield break; }
            yield return Wait(() => FindRow(mp, name) < 0, 5.0);
            yield return WaitFrames(8);
            yield return Shot("09-mods-learned-again");
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // unlearned again in the field (the page's own action), so the battle has a "Learn again" row to refuse
            string again = mods.Host.RunPageAction(ModId, new AbilityPageSelection(chr, cmd, name, true, ""));
            if (again != null) { Finish(false, "the page action in the field answered: " + again); yield break; }
            yield return Wait(() => Learned(host.Game, chr, cmd) == false && Kept(host.Game, chr, cmd) == true, StepSeconds);
            if (Learned(host.Game, chr, cmd) != false || Kept(host.Game, chr, cmd) != true)
            { Finish(false, $"unlearn again: learned={Learned(host.Game, chr, cmd)} kept={Kept(host.Game, chr, cmd)}"); yield break; }

            // 7. refused in battle (last: FFXU.Modding may not ask for a battle win, so the run ends in the battle)
            if (!host.Game.RequestBattle(57, 0, 1)) { Finish(false, "RequestBattle(57, 0, 1) refused: " + host.Game.LastError); yield break; }
            yield return Wait(() => host.View.Current is { } bs && bs.World.Battle, 20.0);
            if (host.View.Current is not { World: { Battle: true } }) { Finish(false, "no battle started"); yield break; }
            // the battle on screen, not its entry shatter (review of B431): wait for the command menu
            yield return Wait(() => host.View.Current is { } rs && rs.World.Battle && ui.Battle.PanelOpen && rs.Menus.BattleDepth == 0, 30.0);
            Log($"battle ready: panel={ui.Battle.PanelOpen} depth={host.View.Current?.Menus.BattleDepth}");
            bool? learnedBefore = Learned(host.Game, chr, cmd);
            // the player's path in battle (review of B431): Triangle › Abilities can't open, the pickup feed is hidden
            // (Ui.TickPickups), so Esc › Mods › "Learn again" is the edit a player can try; its refusal is the page's note
            yield return OpenModsPage(ui);
            if (_done) yield break;
            mp = ui.Pause.ModsViewForTest;
            mp.SetSectionCollapsedForTest(section, false);
            yield return Wait(() => FindRow(mp, name) >= 0, 5.0);
            listed = FindRow(mp, name);
            if (listed < 0 || !mp.ClickButtonForTest(listed, 0)) { Finish(false, $"in battle: no Learn again row (row {listed})"); yield break; }
            yield return Wait(() => mp.NoteText.Contains("not in battle"), StepSeconds);
            Log($"in battle: Esc › Mods › Learn again -> note '{mp.NoteText}'");
            if (!mp.NoteText.Contains("not in battle") || Learned(host.Game, chr, cmd) != learnedBefore)
            { Finish(false, $"in battle: Learn again not refused on the page: note '{mp.NoteText}' learned={Learned(host.Game, chr, cmd)}"); yield break; }
            yield return WaitFrames(8);
            yield return Shot("10-battle-refused");
            yield return CloseEscMenu(ui);
            if (_done) yield break;
            // and the rule itself, asked directly: an unlearn in battle is refused by the game thread
            string battleAnswer = null;
            long ticket = host.Game.AbilityCuratorApply($"{{\"op\":\"set_ability\",\"chr\":{chr},\"cmd\":{cmd},\"learned\":false}}");
            if (ticket <= 0) battleAnswer = host.Game.LastError;
            else
            {
                double until = Time.realtimeSinceStartupAsDouble + 5.0;
                var state = FfxGame.GrantState.Pending;
                string json = "";
                while (state == FfxGame.GrantState.Pending && Time.realtimeSinceStartupAsDouble < until)
                {
                    state = host.Game.AbilityCuratorResult(ticket, out json);
                    if (state == FfxGame.GrantState.Pending) yield return null;
                }
                battleAnswer = json;
            }
            bool check = host.Game.AbilityCuratorState($"command:{chr}:{cmd}", out string inBattle);
            Log("in battle: apply -> " + battleAnswer + "; row -> " + (check ? inBattle : "-"));
            if (battleAnswer == null || !battleAnswer.Contains("not in battle") || Learned(host.Game, chr, cmd) != learnedBefore)
            { Finish(false, "the edit in battle was not refused as 'not in battle': " + battleAnswer); yield break; }

            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"chr {chr} 0x{cmd:x4} '{name}': page action (greyed on a refused row: {refusedWhy}), confirm, unlearn "
                + $"(rows {rowsBefore}->{rowsBefore - 1}), save+load kept it unlearned (re-grant seen {sawRegrant}), "
                + $"Mods page list + cheats-off lock, learned again (grid {gridHas}), in battle Esc › Mods Learn again and "
                + $"a direct unlearn refused; stills in {_shotsDir}");
        }

        // ---- helpers ------------------------------------------------------------------------------------------------

        private static JObject Row(FfxGame game, int chr, int cmd)
        {
            if (game == null || !game.AbilityCuratorState($"command:{chr}:{cmd}", out string json)) return null;
            try { return JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return null; }
        }

        private static bool? Learned(FfxGame game, int chr, int cmd) => (bool?)Row(game, chr, cmd)?["learned"];
        private static bool? Kept(FfxGame game, int chr, int cmd) => (bool?)Row(game, chr, cmd)?["kept"];
        private static bool? GridHas(FfxGame game, int chr, int cmd) => (bool?)Row(game, chr, cmd)?["grid_has"];

        private static AbilitiesPage AbilitiesPageOf(Ui ui)
        {
            foreach (var p in ui.Field.Pages) if (p is AbilitiesPage a) return a;
            return null;
        }

        private static bool FieldReady(Snapshot s) => s != null && s.Save.Valid && s.World.PlayerControl && !s.World.Battle
            && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu;

        private IEnumerator WaitField(GameHost host, double deadline)
        {
            double since = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "timed out waiting for field control"); yield break; }
                if (host.Started && host.Game != null && FieldReady(host.View.Current))
                {
                    if (since < 0) since = now;
                    if (now - since > 1.0) yield break;
                }
                else since = -1;
                yield return null;
            }
        }

        private IEnumerator OpenPage(GameHost host, Ui ui)
        {
            host.TapUpdates(TriangleScan);
            yield return Wait(() => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0, StepSeconds);
            if (host.View.Current is not { } snap || (snap.Menus.MainMask & 2u) == 0) { Finish(false, "Triangle menu did not open"); yield break; }
            yield return WaitSeconds(0.45);
            snap = host.View.Current;
            int idx = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
                if (snap.Menus.MainOptionList[i].Id == AbilitiesOptionId) { idx = i; break; }
            if (idx < 0) { Finish(false, "no Abilities option"); yield break; }
            double since = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0) { Finish(false, "main menu closed during the walk"); yield break; }
                if (s.Menus.MainCursor == idx) break;
                if (Time.realtimeSinceStartupAsDouble - since > StepSeconds) { Finish(false, "stalled walking to Abilities"); yield break; }
                host.TapUpdates(s.Menus.MainCursor < idx ? DownScan : UpScan);
                yield return WaitUpdates(host, 6);
            }
            host.TapUpdates(ConfirmScan);
            var picker = ui.Field.Picker;
            yield return Wait(() => picker.CardsOpen && picker.State.InputReady || AbilitiesPageOf(ui) is { Open: true }, StepSeconds);
            if (picker.CardsOpen)
            {
                int slot = Math.Max(0, picker.Model.IndexOfRow(picker.State.Cursor));
                if (!picker.ClickForTest(slot)) { Finish(false, $"member card {slot} refused"); yield break; }
            }
            yield return Wait(() => AbilitiesPageOf(ui) is { } p && p.Open && p.State.ListReady, StepSeconds);
            if (AbilitiesPageOf(ui) is not { Open: true }) { Finish(false, "Abilities page did not open"); yield break; }
            yield return WaitSeconds(0.3);
        }

        private IEnumerator ClosePage(GameHost host, AbilitiesPage page)
        {
            page.ClickBackForTest();
            yield return Wait(() => !page.Open, StepSeconds);
            double until = Time.realtimeSinceStartupAsDouble + 8.0;
            while ((host.View.Current?.Menus.MainMask ?? 0) != 0 && Time.realtimeSinceStartupAsDouble < until)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUpdates(host, 8);
            }
            if ((host.View.Current?.Menus.MainMask ?? 0) != 0) Finish(false, "Triangle menu did not close");
            yield return WaitFrames(10);
        }

        private IEnumerator OpenModsPage(Ui ui)
        {
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open the Esc menu"); yield break; }
            for (int i = 0; i < 12 && ui.Pause.Cursor != (int)PauseView.HomeRow.Mods; i++) yield return _input.Tap(Key.UpArrow);
            if (ui.Pause.Cursor != (int)PauseView.HomeRow.Mods) { Finish(false, "Mods row unreachable"); yield break; }
            yield return _input.TapAndWait(Key.Enter, () => ui.Pause.Screen == "Mods", 3.0);
            if (ui.Pause.Screen != "Mods") { Finish(false, "Mods page did not open"); yield break; }
            yield return WaitFrames(6);
        }

        private IEnumerator CloseEscMenu(Ui ui)
        {
            for (int i = 0; i < 6 && ui.Pause.Blocking; i++) yield return _input.Tap(Key.Escape);
            yield return Wait(() => !ui.Pause.Blocking, 3.0);
            if (ui.Pause.Blocking) Finish(false, "Esc menu did not close");
        }

        private static int FindRow(ModActionsView page, string needle)
        {
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains(needle)) return i;
            return -1;
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex == null) yield break;
            var rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(tex.GetPixels32());
            rgb.Apply();
            File.WriteAllBytes(Path.Combine(_shotsDir, name + ".png"), rgb.EncodeToPNG());
            Destroy(tex);
            Destroy(rgb);
            Log("picture " + name);
        }

        private static IEnumerator Measure(string what)
        {
            if (!AllocCounter.Available) { Log("cost " + what + ": no alloc counter"); yield break; }
            const int frames = 120;
            long before = AllocCounter.TotalBytes();
            for (int i = 0; i < frames; i++) yield return null;
            long bytes = AllocCounter.Since(before);
            Log($"cost {what}: {bytes} B over {frames} frames ({bytes / (double)frames:0.#} B/frame, {AllocCounter.SourceName})");
        }

        private static IEnumerator Wait(Func<bool> ready, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double until = Time.realtimeSinceStartupAsDouble + 5.0;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta && Time.realtimeSinceStartupAsDouble < until)
                yield return null;
        }

        private static void Log(string msg) => Debug.Log("ffx selftest ability-curator: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (!ok) detail += SaveEditorRead.Why(_host);
            _input?.Dispose();
            Debug.Log($"ffx selftest ability-curator: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
