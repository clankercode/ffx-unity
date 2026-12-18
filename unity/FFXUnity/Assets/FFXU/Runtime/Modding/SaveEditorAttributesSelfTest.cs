// FFXU (lane B484, save-editor-2): live self-check for mod API 39 and the bundled save-editor mod's slice 2 section on
// a developer save: the Attributes / Abilities / Overdrive window over the field (Strength +1 and back, HP -1 and back,
// max HP raised, an aeon's page, an ability taught, forgotten and taught again, the Overdrive modes), then saved in
// game, reloaded from that save and checked. Saves step stills for the lead.
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B484 live check:
    /// <c>--selftest-save-editor-attributes --devsave=108 --mods --language=en --assume-focus --mute
    /// [--save-editor-attributes-shots=DIR]</c>.
    /// </summary>
    internal sealed class SaveEditorAttributesSelfTest : MonoBehaviour
    {
        private const string ModId = "save-editor";
        private const string WindowId = "save-editor-attributes";
        private const int Chr = 0; // Tidus
        private const int Aeon = 8; // Valefor

        private string _folder = "", _bundled = "", _shotsDir = "";
        private bool _done;
        private GameHost _host; // for a FAIL line: what its last read answered
        private SelfTestInput _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-save-editor-attributes") && GameSettings.Arg("selftest-save-editor-attributes") == null) return;
            var test = new GameObject("Save editor attributes check").AddComponent<SaveEditorAttributesSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-save-editor-attributes-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-save-editor-attributes-bundled");
            string shots = GameSettings.Arg("save-editor-attributes-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "selftest-save-editor-attributes-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            try { test.Prepare(); }
            catch (Exception e)
            {
                test.Finish(false, "preparing the mod copies: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
        }

        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, _shotsDir })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shotsDir);
            // Only the bundled mod this check needs: the save editor, switched on.
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
            CopyDir(src, Path.Combine(_bundled, ModId));
            string tomlPath = Path.Combine(_bundled, ModId, "mod.toml");
            string toml = File.ReadAllText(tomlPath);
            if (!toml.Contains("enabled = false")) throw new IOException("save-editor mod.toml lacks 'enabled = false'");
            File.WriteAllText(tomlPath, toml.Replace("enabled = false", "enabled = true"));
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
            foreach (var dir in Directory.GetDirectories(src))
                CopyDir(dir, Path.Combine(dst, Path.GetFileName(dir)));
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
            _input = new SelfTestInput("SaveEditorAttributes");
            // developer saves only: the steps need one loaded at boot
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=N: the steps run on a developer save"); return; }
            var host = GameHost.Instance;
            _host = host;
            if (host == null) { Finish(false, "no GameHost"); return; }
            SelfTestSteps.Start(this, Run(host), GameSettings.Int("selftest-timeout", 240), detail => Finish(false, detail));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;

            // 1. Field control on the developer save; the save editor running.
            yield return WaitFieldReady(host, deadline);
            if (_done) yield break;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (ui == null || mods == null || mods.Host.Find(ModId) is not { Running: true })
            {
                Finish(false, $"mods not running: save-editor='{mods?.Host.Find(ModId)?.Error}'");
                yield break;
            }
            var lua = mods.Host;
            Log($"field ready: map={host.View.Current.World.Map} level={host.View.Current.World.Level}");

            JObject s0 = null;
            yield return SaveEditorRead.Reading(host, "stats:" + Chr, 3.0, json => s0 = json);
            if (s0 == null) { Finish(false, "the stats of character " + Chr + " did not read"); yield break; }
            int str0 = (int?)s0["base_strength"] ?? -1, strMin = (int?)s0["min_strength"] ?? -1;
            int hp0 = (int?)s0["hp"] ?? -1, hpMax0 = (int?)s0["max_hp"] ?? -1;
            int mhp0 = (int?)s0["base_max_hp"] ?? -1, mhpLimit = (int?)s0["limit_max_hp"] ?? -1;
            if (str0 <= strMin || str0 >= 255 || hp0 < 2 || mhp0 < 0 || mhp0 + 100 + (hpMax0 - mhp0) >= mhpLimit)
            {
                Finish(false, $"the save's Tidus does not allow the steps (base Strength {str0} of at least {strMin}, HP {hp0},"
                    + $" base max HP {mhp0} worn {hpMax0} of {mhpLimit})");
                yield break;
            }
            JObject ab0 = null;
            yield return SaveEditorRead.Reading(host, "abilities:" + Chr, 3.0, json => ab0 = json);
            if (ab0 == null) { Finish(false, "the abilities of character " + Chr + " did not read"); yield break; }
            // An ability of Tidus's pages that is his to learn, and to let go again once learned: not learned, not one
            // he starts with and not one the sphere grid teaches (those stay: the game adds them back at every load),
            // on a page where another one is learned (the last one on a page stays). Since lane B490 a developer save
            // at boot is the game's own record, where all Tidus has learned came from the grid: nothing learned can be
            // forgotten, so the steps teach one first. Before that lane the boot's records had the grid teach nothing,
            // and every grid-taught ability looked forgettable. The page and the row it is on; the counters stop at
            // the match (the first live run of this step read the last row of the last page for an ability on page 1).
            int forgetCmd = -1, forgetTab = 0, forgetRow = 0;
            int pageNo = 0, rowNo = 0;
            foreach (var tab in ab0["tabs"] ?? SaveEditorRead.None)
            {
                pageNo++;
                rowNo = 0;
                foreach (var a in tab["abilities"] ?? SaveEditorRead.None)
                {
                    rowNo++;
                    if (forgetCmd < 0 && (bool?)a["learned"] == false && (bool?)a["starting"] == false
                        && (bool?)a["grid"] == false && ((int?)tab["learned"] ?? 0) >= 1)
                    {
                        forgetCmd = (int)a["cmd"];
                        forgetTab = pageNo;
                        forgetRow = rowNo;
                    }
                }
            }
            if (forgetCmd < 0) { Finish(false, "no ability of Tidus's pages is his to learn and let go again on this save"); yield break; }
            Log($"Tidus before: HP {hp0}/{hpMax0}, Strength (before gear) {str0}, base max HP {mhp0}; the ability to teach, forget and teach again is 0x{forgetCmd:x4}"
                + $" '{mods.ItemName((uint)forgetCmd)}' (page {forgetTab}, row {forgetRow})");

            // 2. Esc › Mods: the new section is collapsed and greyed while cheat mods are off, open once they are on.
            yield return OpenModsPage(ui);
            if (_done) yield break;
            var page = ui.Pause.ModsViewForTest;
            if (!page.IsRichActions)
            {
                int modRow = FindRow(page, "Save Editor");
                if (modRow < 0) { Finish(false, "the Save Editor mod is not on the Mods page"); yield break; }
                page.Select(modRow, true);
                yield return Wait(() => page.IsRichActions, 3.0);
                yield return WaitFrames(4);
            }
            if (page.IsSectionLocked("attributes") != true || page.IsSectionCollapsed("attributes") != true)
            { Finish(false, "the Party & Aeons: Attributes section is not locked while cheat mods are off"); yield break; }
            yield return Shot("01-mods-cheats-off");
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => !page.IsSectionLocked("attributes") && !page.IsSectionCollapsed("attributes"), 5.0);
            if (page.IsSectionLocked("attributes") || page.IsSectionCollapsed("attributes"))
            { Finish(false, "the Party & Aeons: Attributes section did not unlock"); yield break; }
            yield return WaitFrames(6);
            int attrRow = FindRow(page, "Attributes · Abilities · Overdrive");
            yield return Shot("02-mods-cheats-on");
            if (attrRow >= 0) page.ScrollForTest.ScrollToIfChild(page.RowElementForTest(attrRow));
            yield return WaitFrames(6);
            if (attrRow < 0 || !page.ClickButtonForTest(attrRow, 0))
            { Finish(false, $"the Attributes button did not take the click (row={attrRow}, rows={page.RowCount})"); yield break; }
            yield return WaitFrames(3);
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // 3. The window over the field: strips pick the character and the value (the draw is a task, a slice a frame).
            yield return Wait(() => mods.Window(ModId, WindowId) != null, 8.0);
            var win = mods.Window(ModId, WindowId);
            if (win == null || win.Title != "Save Editor")
            { Finish(false, $"the attributes window is wrong: {(win == null ? "none" : "'" + win.Title + "'")}"); yield break; }
            yield return WaitFrames(8);
            yield return Shot("03-attributes-window");
            if (Strip(win, "strength") < 0 || Strip(win, "hp") < 0 || Strip(win, "max_hp") < 0 || Strip(win, "c" + Aeon) < 0)
            { Finish(false, $"the Attributes view lacks a strip ({win.Items.Count} items)"); yield break; }
            Log($"attributes window: {win.Items.Count} items, HP row '{Row(win, "value")}', {win.Items[Strip(win, "c0")].Tabs.Count} party tabs");

            // 4. Strength +1, then back: two edits through the game's own MsSetSaveParam; the window follows each answer.
            lua.ClickTab(win, Strip(win, "strength"), "strength");
            yield return Wait(() => Row(win, "value") == Comma(str0), 6.0);
            lua.ClickTab(win, Strip(win, "strength:+1"), "strength:+1");
            yield return Wait(() => Base(host, "strength") == str0 + 1, 6.0);
            int str1 = Base(host, "strength");
            yield return Wait(() => Row(win, "value") == Comma(str0 + 1), 8.0);
            yield return Shot("04-strength-plus-one");
            Log($"Tidus Strength (before gear): {str0} -> {str1}; the window shows '{Row(win, "value")}'");
            if (str1 != str0 + 1) { Finish(false, $"Strength +1: got {str1}, expected {str0 + 1}"); yield break; }
            // the edit moved Strength only: HP and the maximum are as they were (a developer save at boot is the game's own
            // record: lane B490 rebuilds the sphere grid's totals the frame the save is copied in; while they were missing,
            // the first live run of this check found a Strength edit bringing Tidus's HP down)
            if (Hp(host) != hp0 || MaxHp(host) != hpMax0)
            { Finish(false, $"the Strength edit moved HP: {hp0}/{hpMax0} -> {Hp(host)}/{MaxHp(host)}"); yield break; }
            Log($"after Strength +1: HP {Hp(host)}/{MaxHp(host)} (was {hp0}/{hpMax0}), Strength as the game holds it {(int?)Stats(host, Chr)["strength"]}");
            lua.ClickTab(win, Strip(win, "strength:-1"), "strength:-1");
            yield return Wait(() => Base(host, "strength") == str0, 6.0);
            if (Base(host, "strength") != str0) { Finish(false, $"Strength -1: still {Base(host, "strength")}"); yield break; }

            // 5. HP -1 and back; max HP +100 stays (it is what the reload must find).
            lua.ClickTab(win, Strip(win, "hp"), "hp");
            yield return Wait(() => Row(win, "value") == Comma(hp0) + " of " + Comma(hpMax0), 6.0);
            lua.ClickTab(win, Strip(win, "hp:-1"), "hp:-1");
            yield return Wait(() => Hp(host) == hp0 - 1, 6.0);
            yield return Wait(() => Row(win, "value") == Comma(hp0 - 1) + " of " + Comma(hpMax0), 6.0); // the window has redrawn
            int hp1 = Hp(host);
            lua.ClickTab(win, Strip(win, "hp:+1"), "hp:+1");
            yield return Wait(() => Hp(host) == hp0, 6.0);
            yield return Wait(() => Row(win, "value") == Comma(hp0) + " of " + Comma(hpMax0), 6.0);
            Log($"Tidus HP: {hp0} -> {hp1} -> {Hp(host)}");
            if (hp1 != hp0 - 1 || Hp(host) != hp0) { Finish(false, $"HP -1/+1: {hp0} -> {hp1} -> {Hp(host)}"); yield break; }
            lua.ClickTab(win, Strip(win, "max_hp"), "max_hp");
            yield return Wait(() => Row(win, "value") == Comma(mhp0), 6.0);
            lua.ClickTab(win, Strip(win, "max_hp:+100"), "max_hp:+100");
            yield return Wait(() => Base(host, "max_hp") == mhp0 + 100, 6.0);
            int mhp1 = Base(host, "max_hp");
            yield return Wait(() => Row(win, "value") == Comma(mhp0 + 100), 8.0);
            yield return Shot("05-max-hp-raised");
            Log($"Tidus max HP (before gear): {mhp0} -> {mhp1}, as the game holds it {MaxHp(host)} (was {hpMax0})");
            if (MaxHp(host) <= hpMax0) { Finish(false, $"the maximum did not rise: {hpMax0} -> {MaxHp(host)}"); yield break; }
            if (mhp1 != mhp0 + 100) { Finish(false, $"max HP +100: got {mhp1}, expected {mhp0 + 100}"); yield break; }

            // 6. An aeon's page: its own values, no AP strip; then back to Tidus. The value chosen for Tidus (max HP)
            // stays chosen on the aeon's page, so HP is picked again before its row is read (the first live run of
            // this step read the max HP row).
            var v = Stats(host, Aeon);
            string vBase = Comma((int?)v["base_max_hp"] ?? -1);
            string vRow = Comma((int?)v["hp"] ?? -1) + " of " + Comma((int?)v["max_hp"] ?? -1);
            lua.ClickTab(win, Strip(win, "c" + Aeon), "c" + Aeon);
            yield return Wait(() => Strip(win, "ap") < 0 && Row(win, "value") == vBase, 8.0); // the aeon's page, drawn
            lua.ClickTab(win, Strip(win, "hp"), "hp");
            yield return Wait(() => Row(win, "value") == vRow, 8.0);
            yield return WaitFrames(4);
            yield return Shot("06-aeon-valefor");
            string vShown = Row(win, "value");
            Log($"aeon page: '{(string)v["name"]}' HP row '{vShown}' (expected '{vRow}'), max HP (before gear) '{vBase}',"
                + $" AP strip present: {Strip(win, "ap") >= 0}");
            if (vShown != vRow || Strip(win, "ap") >= 0 || Strip(win, "kills") < 0)
            {
                Finish(false, $"the aeon's page is wrong: HP row '{vShown}', expected '{vRow}'; AP strip {(Strip(win, "ap") >= 0 ? "present" : "absent")},"
                    + $" kills strip {(Strip(win, "kills") >= 0 ? "present" : "absent")}");
                yield break;
            }
            lua.ClickTab(win, Strip(win, "c" + Chr), "c" + Chr);
            string tRow = Comma(Hp(host)) + " of " + Comma(MaxHp(host)); // HP is the value chosen now
            yield return Wait(() => Strip(win, "ap") >= 0 && Row(win, "value") == tRow, 8.0);

            // 7. Abilities: the game's pages in the game's names; teach one, forget it, and teach it again. What is
            // learned here came from the grid and stays, so the one the steps let go is one they taught first.
            string openError = lua.RunActionButton(ModId, "attributes", "abilities");
            yield return Wait(() => CardsIndex(win) >= 0, 8.0);
            int cards = CardsIndex(win);
            if (cards < 0) { Finish(false, "the Abilities view has no cards: " + openError); yield break; }
            string ability = mods.ItemName((uint)forgetCmd);
            if (forgetTab > 1)
            {
                lua.ClickTab(win, Strip(win, forgetTab.ToString(CultureInfo.InvariantCulture)), forgetTab.ToString(CultureInfo.InvariantCulture));
                yield return Wait(() => ShowsCard(win, forgetRow, ability), 8.0); // the page's cards: the draw is a task
                cards = CardsIndex(win);
            }
            if (!ShowsCard(win, forgetRow, ability))
            {
                Finish(false, $"the ability cards do not match the game's names: cards={(cards < 0 ? 0 : win.Items[cards].Cards.Count)},"
                    + $" row {forgetRow} = 0x{forgetCmd:x4},"
                    + $" title '{(cards >= 0 && forgetRow <= win.Items[cards].Cards.Count ? win.Items[cards].Cards[forgetRow - 1].Title : "?")}' game '{ability}'");
                yield break;
            }
            yield return Shot("07-abilities");
            lua.ClickCard(win, cards, forgetRow);
            yield return Wait(() => Learned(host, forgetCmd) == true, 6.0);
            if (Learned(host, forgetCmd) != true) { Finish(false, $"ability 0x{forgetCmd:x4} was not taught"); yield break; }
            yield return WaitCard(win, cards, forgetRow, "Learned");
            bool? canForget = CanForget(host, forgetCmd);
            Log($"ability '{ability}' (0x{forgetCmd:x4}): taught -> learned={Learned(host, forgetCmd)}; the game lets it go: {canForget}");
            // The game keeps an Overdrive and a starting ability; neither is on these pages unlearned, and the first
            // would be left taught here, so it is named if the game's data ever has one.
            if (canForget != true) { Finish(false, $"the game keeps the taught ability 0x{forgetCmd:x4}: {KeptBecause(host, forgetCmd)}"); yield break; }
            lua.ClickCard(win, cards, forgetRow);
            yield return Wait(() => Learned(host, forgetCmd) == false, 6.0);
            yield return WaitCard(win, cards, forgetRow, "-");
            yield return Shot("08-ability-forgotten");
            Log($"ability '{ability}': forgotten -> learned={Learned(host, forgetCmd)}");
            if (Learned(host, forgetCmd) != false) { Finish(false, $"ability 0x{forgetCmd:x4} was not forgotten"); yield break; }
            lua.ClickCard(win, cards, forgetRow);
            yield return Wait(() => Learned(host, forgetCmd) == true, 6.0);
            yield return WaitCard(win, cards, forgetRow, "Learned");
            yield return Shot("09-ability-learned-again");
            Log($"ability '{ability}': learned again -> learned={Learned(host, forgetCmd)}");
            if (Learned(host, forgetCmd) != true) { Finish(false, $"ability 0x{forgetCmd:x4} was not learned again"); yield break; }

            // 8. The Overdrive view: every mode, the one in use marked.
            openError = lua.RunActionButton(ModId, "attributes", "overdrive");
            yield return Wait(() => Strip(win, "use") >= 0 && CardsIndex(win) >= 0, 8.0); // the Abilities view has cards too
            cards = CardsIndex(win);
            if (cards < 0 || Strip(win, "use") < 0) { Finish(false, "the Overdrive view has no cards: " + openError); yield break; }
            yield return WaitFrames(4);
            yield return Shot("10-overdrive");
            int inUse = 0;
            foreach (var c in win.Items[cards].Cards) if (c.Badge == "In use") inUse++;
            int modes = win.Items[cards].Cards.Count;
            Log($"overdrive view: {modes} modes, {inUse} in use");
            if (modes != 17 || inUse != 1) { Finish(false, $"the Overdrive view is wrong: {modes} modes, {inUse} in use"); yield break; }

            // 9. Save in game, reload that save: Strength and HP are back, the maximum and the ability are as left.
            yield return Wait(() => host.Game.SaveAvailability == 1 && !ui.SaveBusy, 8.0);
            if (host.Game.SaveAvailability != 1 || ui.SaveBusy)
            { Finish(false, $"save not available (avail={host.Game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
            // What the game holds when the save is made: it must hold the same after the load.
            int strHeld = Held(host, "strength"), maxHeld = MaxHp(host), hpHeld = Hp(host);
            ui.SaveHere(host.Game);
            if (!ui.SaveBusy) { Finish(false, "SaveHere did not start: " + host.Game.LastError); yield break; }
            yield return Wait(() => !ui.SaveBusy, 15.0);
            if (ui.SaveBusy) { Finish(false, "SaveHere timed out"); yield break; }
            var entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry)) { Finish(false, "saved slot not found or LoadSave refused"); yield break; }
            Log("reloading saved game: " + entry.Label + " (" + entry.File + ")");
            yield return Wait(() => !Free(host, ui), 10.0);
            yield return WaitFieldReady(host, deadline);
            if (_done) yield break;
            // The game's own record keeps its values before gear across the load (the bonus is what the edit wrote, and
            // the load's MsSetSaveParamAll works the same out of it). A developer save at boot is the game's own record
            // too since lane B490: the frame the developers' loader copies the save block in, the menus' path's rebuild of
            // the sphere grid's totals (g_BtlAbilityMap) runs, so the window reads Strength 55 and base max HP 4,420 on
            // devsave 108 from the start, as an in-game load leaves them (before that lane 15 and 520, the bonus
            // alone; the save file stores a maximum of 4,520, 100 over its bonus and grid, which the game's own
            // load gives as 4,420 too). So here what is checked is what the game holds, and that the value before
            // gear is still at least what was left (the check was written while the boot values were the bonus
            // alone); section 10 edits the game's own record a second time.
            int strEnd = Held(host, "strength"), hpEnd = Hp(host), mhpEnd = Base(host, "max_hp"), maxEnd = MaxHp(host);
            bool? abEnd = Learned(host, forgetCmd);
            Log($"after save+reload: Strength {strEnd} as the game holds it (was {strHeld}; before gear {Base(host, "strength")}, was {str0}),"
                + $" HP {hpEnd}/{maxEnd} (was {hpHeld}/{maxHeld}), max HP before gear {mhpEnd} (left {mhp0 + 100}), ability '{ability}' learned={abEnd}");
            if (strEnd != strHeld || maxEnd != maxHeld || hpEnd != Math.Min(hpHeld, maxEnd) || mhpEnd < mhp0 + 100 || abEnd != true)
            {
                Finish(false, $"the edits did not persist after save+reload: Strength {strHeld} -> {strEnd}, max HP {maxHeld} -> {maxEnd}, HP {hpHeld} -> {hpEnd},"
                    + $" max HP before gear {mhp0 + 100} -> {mhpEnd}, ability learned {abEnd}");
                yield break;
            }
            // The window stays open across the load (a mod window is the mod's) and shows the loaded values: back to
            // the Attributes view, where HP is the value chosen.
            string endRow = Comma(hpEnd) + " of " + Comma(maxEnd);
            win = mods.Window(ModId, WindowId);
            int statsTab = win != null ? Strip(win, "stats") : -1;
            if (statsTab >= 0) lua.ClickTab(win, statsTab, "stats");
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "value") == endRow, 10.0);
            win = mods.Window(ModId, WindowId);
            string shown = win != null ? Row(win, "value") : "no window";
            Log($"the window after the reload: HP '{shown}' (expected '{endRow}')");
            if (shown != endRow) { Finish(false, $"the window does not show the loaded values: HP '{shown}', expected '{endRow}'"); yield break; }
            yield return WaitFrames(12);
            yield return Shot("11-after-reload");

            // 10. The record is the game's own (the load rebuilt the sphere grid's totals and ran the game's routine for
            // everyone, as the boot load already had since lane B490). An edit on it keeps exactly what was left across a
            // second save and load: Strength +1 before gear, and everything as the game holds it.
            int strB = Base(host, "strength"), mhpB = Base(host, "max_hp");
            win = mods.Window(ModId, WindowId);
            if (win == null) { Finish(false, "the window did not stay open across the load"); yield break; }
            lua.ClickTab(win, Strip(win, "c0"), "c0");
            lua.ClickTab(win, Strip(win, "strength"), "strength");
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "value") == Comma(strB), 6.0);
            lua.ClickTab(win, Strip(win, "strength:+1"), "strength:+1");
            yield return Wait(() => Base(host, "strength") == strB + 1, 6.0);
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "value") == Comma(strB + 1), 8.0);
            if (Base(host, "strength") != strB + 1) { Finish(false, $"Strength +1 after the reload: got {Base(host, "strength")}, expected {strB + 1}"); yield break; }
            int strHeld2 = Held(host, "strength"), hpHeld2 = Hp(host), maxHeld2 = MaxHp(host);
            Log($"the game's own record: Strength (before gear) {strB} -> {Base(host, "strength")}, as held {strHeld2}, HP {hpHeld2}/{maxHeld2}, base max HP {mhpB}");
            yield return Wait(() => host.Game.SaveAvailability == 1 && !ui.SaveBusy, 8.0);
            if (host.Game.SaveAvailability != 1 || ui.SaveBusy)
            { Finish(false, $"save not available (avail={host.Game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
            ui.SaveHere(host.Game);
            if (!ui.SaveBusy) { Finish(false, "SaveHere did not start: " + host.Game.LastError); yield break; }
            yield return Wait(() => !ui.SaveBusy, 15.0);
            if (ui.SaveBusy) { Finish(false, "SaveHere timed out"); yield break; }
            entry = ui.SaveLibrary.Read().Find(e => !e.Stock);
            if (entry == null || !ui.LoadSave(entry)) { Finish(false, "saved slot not found or LoadSave refused"); yield break; }
            Log("reloading the game's own record: " + entry.Label + " (" + entry.File + ")");
            yield return Wait(() => !Free(host, ui), 10.0);
            yield return WaitFieldReady(host, deadline);
            if (_done) yield break;
            int strEnd2 = Base(host, "strength"), heldEnd2 = Held(host, "strength"), mhpEnd2 = Base(host, "max_hp");
            int maxEnd2 = MaxHp(host), hpEnd2 = Hp(host);
            Log($"after the second save+reload: Strength (before gear) {strEnd2} (asked {strB + 1}), as held {heldEnd2} (was {strHeld2}),"
                + $" HP {hpEnd2}/{maxEnd2} (was {hpHeld2}/{maxHeld2}), base max HP {mhpEnd2} (was {mhpB})");
            if (strEnd2 != strB + 1 || heldEnd2 != strHeld2 || mhpEnd2 != mhpB || maxEnd2 != maxHeld2 || hpEnd2 != Math.Min(hpHeld2, maxEnd2))
            {
                Finish(false, $"an edit on the game's own record did not survive save+reload: Strength (before gear) {strB + 1} -> {strEnd2},"
                    + $" as held {strHeld2} -> {heldEnd2}, base max HP {mhpB} -> {mhpEnd2}, max HP {maxHeld2} -> {maxEnd2}, HP {hpHeld2} -> {hpEnd2}");
                yield break;
            }
            yield return WaitFrames(12);
            yield return Shot("12-second-reload");
            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, "Strength +1/-1, HP -1/+1, max HP +100, an aeon's page, an ability taught, forgotten and taught again, the Overdrive modes, save+reload, an edit on the reloaded record kept");
        }

        private static JObject Stats(GameHost host, int chr) => Read(host, "stats:" + chr.ToString(CultureInfo.InvariantCulture));

        private static JObject Abilities(GameHost host, int chr) => Read(host, "abilities:" + chr.ToString(CultureInfo.InvariantCulture));

        /// <summary>A save-editor section as JSON: empty while the read is not yet (<see cref="SaveEditorRead"/>; a FAIL line says why).</summary>
        private static JObject Read(GameHost host, string section) => SaveEditorRead.Section(host, section) ?? new JObject();

        private static int Base(GameHost host, string stat) => (int?)Stats(host, Chr)["base_" + stat] ?? -1;

        private static int Hp(GameHost host) => (int?)Stats(host, Chr)["hp"] ?? -1;

        private static int MaxHp(GameHost host) => (int?)Stats(host, Chr)["max_hp"] ?? -1;

        /// <summary>A stat as the game holds it, with what is worn.</summary>
        private static int Held(GameHost host, string stat) => (int?)Stats(host, Chr)[stat] ?? -1;

        private static bool? Learned(GameHost host, int cmd)
        {
            foreach (var tab in Abilities(host, Chr)["tabs"] ?? SaveEditorRead.None)
                foreach (var a in tab["abilities"] ?? SaveEditorRead.None)
                    if ((int?)a["cmd"] == cmd) return (bool?)a["learned"];
            return null;
        }

        /// <summary>Whether the game lets a learned ability go, null when the ability is not on Tidus's pages.</summary>
        private static bool? CanForget(GameHost host, int cmd)
        {
            var flag = RowOf(host, cmd)?["can_forget"];
            return flag != null && flag.Type != JTokenType.Null ? (bool?)flag : null;
        }

        /// <summary>Why the game keeps a learned ability; null when it lets it go or the ability is not on Tidus's pages.</summary>
        private static string KeptBecause(GameHost host, int cmd) => (string)RowOf(host, cmd)?["refuse"];

        private static JToken RowOf(GameHost host, int cmd)
        {
            foreach (var tab in Abilities(host, Chr)["tabs"] ?? SaveEditorRead.None)
                foreach (var a in tab["abilities"] ?? SaveEditorRead.None)
                    if ((int?)a["cmd"] == cmd) return a;
            return null;
        }

        private static string Comma(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

        private static int Strip(ModWindow w, string tabId)
        {
            for (int i = 0; i < w.Items.Count; i++)
            {
                if (w.Items[i].Kind != ModItemKind.Tabs) continue;
                foreach (var t in w.Items[i].Tabs) if (t.Id == tabId) return i;
            }
            return -1;
        }

        private static int CardsIndex(ModWindow w)
        {
            for (int i = 0; i < w.Items.Count; i++) if (w.Items[i].Kind == ModItemKind.Cards) return i;
            return -1;
        }

        /// <summary>True once the window's cards hold row <paramref name="row"/> (1-based) with that title (a draw is a task).</summary>
        private static bool ShowsCard(ModWindow w, int row, string title)
        {
            int c = CardsIndex(w);
            return c >= 0 && row >= 1 && row - 1 < w.Items[c].Cards.Count && w.Items[c].Cards[row - 1].Title == title;
        }

        private static string Row(ModWindow w, string id)
        {
            foreach (var item in w.Items) if (item.Kind == ModItemKind.Row && item.Id == id) return item.Value;
            return "";
        }

        /// <summary>Waits until the window's redraw (a task, a slice a frame) shows the new state.</summary>
        private static IEnumerator WaitCard(ModWindow w, int listIdx, int row, string badge)
        {
            yield return Wait(() => listIdx < w.Items.Count && w.Items[listIdx].Kind == ModItemKind.Cards
                && row >= 1 && row - 1 < w.Items[listIdx].Cards.Count && w.Items[listIdx].Cards[row - 1].Badge == badge, 8.0);
            yield return WaitFrames(2);
        }

        private static bool Free(GameHost host, Ui ui)
        {
            var s = host.View.Current;
            return s != null && s.Save.Valid && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading
                && !s.World.MapChange && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu && !ui.SaveBusy;
        }

        private IEnumerator WaitFieldReady(GameHost host, double deadline)
        {
            double since = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, $"timed out waiting for field ready (cur={host.View.Current?.World.Map})"); yield break; }
                var ui = Ui.Instance;
                if (Free(host, ui) && !ui.Pause.Blocking)
                {
                    if (since < 0) since = now;
                    if (now - since > 1.0) break;
                }
                else since = -1;
                yield return null;
            }
        }

        private IEnumerator OpenModsPage(Ui ui)
        {
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open Esc menu"); yield break; }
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
            yield return WaitFrames(6);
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
            if (tex != null)
            {
                File.WriteAllBytes(Path.Combine(_shotsDir, name + ".png"), tex.EncodeToPNG());
                Destroy(tex);
            }
        }

        private static IEnumerator Wait(Func<bool> ready, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static void Log(string msg) => Debug.Log("ffx selftest save-editor-attributes: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (!ok) detail += SaveEditorRead.Why(_host);
            _input?.Dispose();
            Debug.Log($"ffx selftest save-editor-attributes: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
