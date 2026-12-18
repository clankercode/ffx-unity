// FFXU (lane B457, save-editor-4): live self-check for mod API 36 and the bundled save-editor mod's slice 4 section on
// a developer save: the Items / Key Items / Primers window over the field (an item's count +1, -1, +1; an item the
// player lacks added, then removed; a key item held; a story key item's release refused once, then confirmed; a
// primer toggled with the Primer Helper's own window following), then saved in game, reloaded from that save and
// checked. Saves step stills for the lead.
using System;
using System.Collections;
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
    /// Lane B457 live check:
    /// <c>--selftest-save-editor-lists --devsave=108 --mods --language=en --assume-focus --mute
    /// [--save-editor-lists-shots=DIR]</c>.
    /// </summary>
    internal sealed class SaveEditorListsSelfTest : MonoBehaviour
    {
        private const string ModId = "save-editor", HelperId = "primer-helper", HelperWindow = "primer-helper";
        private const string WindowId = "save-editor-lists";
        private const int PrimerFirst = 0xa004, PrimerLast = 0xa01d;

        private string _folder = "", _bundled = "", _shotsDir = "";
        private bool _done;
        private GameHost _host; // for a FAIL line: what its last read answered
        private SelfTestInput _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-save-editor-lists") && GameSettings.Arg("selftest-save-editor-lists") == null) return;
            var test = new GameObject("Save editor lists check").AddComponent<SaveEditorListsSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-save-editor-lists-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-save-editor-lists-bundled");
            string shots = GameSettings.Arg("save-editor-lists-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "save-editor-lists-shots")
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
            // Only the two bundled mods this check needs: the save editor (switched on) and the Primer Helper.
            foreach (string id in new[] { ModId, HelperId })
            {
                string src = Path.Combine(Application.streamingAssetsPath, "mods", id);
                if (!Directory.Exists(src)) throw new IOException("missing bundled mod folder " + src);
                CopyDir(src, Path.Combine(_bundled, id));
            }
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
            _input = new SelfTestInput("SaveEditorLists");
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

            // 1. Field control on the developer save; both mods running.
            yield return WaitFieldReady(host, deadline);
            if (_done) yield break;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (ui == null || mods == null || mods.Host.Find(ModId) is not { Running: true }
                || mods.Host.Find(HelperId) is not { Running: true })
            {
                Finish(false, $"mods not running: save-editor='{mods?.Host.Find(ModId)?.Error}' primer-helper='{mods?.Host.Find(HelperId)?.Error}'");
                yield break;
            }
            var lua = mods.Host;
            Log($"field ready: map={host.View.Current.World.Map} level={host.View.Current.World.Level}");

            JObject items0 = null;
            yield return SaveEditorRead.Reading(host, "items", 3.0, json => items0 = json);
            if (items0 == null) { Finish(false, "the items did not read"); yield break; }
            JToken heldItem = null;
            foreach (var h in items0["held"] ?? SaveEditorRead.None)
            {
                int count = (int?)h["count"] ?? 0;
                if (count >= 1 && count < 98) { heldItem = h; break; }
            }
            int missingId = -1;
            foreach (var id in items0["ids"] ?? SaveEditorRead.None)
            {
                if (!InBag(items0, (int)id)) { missingId = (int)id; break; }
            }
            if (heldItem == null || missingId < 0 || (int?)items0["free"] <= 0)
            {
                Finish(false, $"the save's bag does not allow the item steps (held={heldItem}, missing={missingId}, free={items0["free"]})");
                yield break;
            }
            int heldId = (int)heldItem["item"], heldBefore = (int)heldItem["count"];
            Log($"items before: {items0["used"]}/{items0["capacity"]} slots used; first held 0x{heldId:x4} x{heldBefore} '{mods.ItemName((uint)heldId)}';"
                + $" first missing 0x{missingId:x4} '{mods.ItemName((uint)missingId)}'");

            // 2. Esc › Mods: the new section is collapsed and greyed while cheat mods are off, open once they are on.
            yield return OpenModsPage(ui);
            if (_done) yield break;
            var page = ui.Pause.ModsViewForTest;
            // Two mods are bundled here, so the Mods page lists them first (one mod opens its actions at once).
            if (!page.IsRichActions)
            {
                int modRow = FindRow(page, "Save Editor");
                if (modRow < 0) { Finish(false, "the Save Editor mod is not on the Mods page"); yield break; }
                page.Select(modRow, true);
                yield return Wait(() => page.IsRichActions, 3.0);
                yield return WaitFrames(4);
            }
            if (page.IsSectionLocked("items-key-primers") != true || page.IsSectionCollapsed("items-key-primers") != true)
            { Finish(false, "the Items, Key Items & Primers section is not locked while cheat mods are off"); yield break; }
            yield return Shot("01-mods-cheats-off");
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => !page.IsSectionLocked("items-key-primers") && !page.IsSectionCollapsed("items-key-primers"), 5.0);
            if (page.IsSectionLocked("items-key-primers") || page.IsSectionCollapsed("items-key-primers"))
            { Finish(false, "the Items, Key Items & Primers section did not unlock"); yield break; }
            yield return WaitFrames(6);
            int listsRow = FindRow(page, "Items · Key Items · Primers");
            yield return Shot("02-mods-cheats-on");
            if (listsRow >= 0) page.ScrollForTest.ScrollToIfChild(page.RowElementForTest(listsRow));
            yield return WaitFrames(6);
            if (listsRow < 0 || !page.ClickButtonForTest(listsRow, 0))
            { Finish(false, $"the Items button of the lists row did not take the click (row={listsRow}, rows={page.RowCount})"); yield break; }
            yield return WaitFrames(3);
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // 3. The window over the field: 112 cards in bag order, three tabs, six steps (the draw is a task, a slice a frame).
            yield return Wait(() => mods.Window(ModId, WindowId) != null, 8.0);
            var win = mods.Window(ModId, WindowId);
            if (win == null || win.Title != "Save Editor" || win.Items.Count != 5)
            { Finish(false, $"the lists window is wrong: {(win == null ? "none" : "'" + win.Title + "' items=" + win.Items.Count)}"); yield break; }
            yield return WaitFrames(8);
            yield return Shot("03-items-window");
            int tabIdx = KindIndex(win, ModItemKind.Tabs, 0), listIdx = KindIndex(win, ModItemKind.Cards, 0), stepIdx = KindIndex(win, ModItemKind.Tabs, 1);
            var allIds = Read(host, "items")["ids"] as JArray; // none while the read is not yet
            int all = allIds != null ? allIds.Count : -1;
            int cards = win.Items[listIdx].Cards.Count;
            Log($"items window: {cards} cards ({all} ids), tabs={win.Items[tabIdx].Tabs.Count}, steps={win.Items[stepIdx].Tabs.Count}");
            if (cards != all || all != 112 || win.Items[tabIdx].Tabs.Count != 3 || win.Items[stepIdx].Tabs.Count != 6)
            { Finish(false, $"the items tab is incomplete: cards={cards} of {all}"); yield break; }

            // 4. Count +1, -1, +1 of a held item: each press is one edit through the game's own item rules.
            for (int step = 0; step < 3; step++)
            {
                string stepId = step == 1 ? "-1" : "+1";
                int expect = heldBefore + (step == 1 ? 0 : 1);
                lua.ClickCard(win, listIdx, RowOfItem(Read(host, "items"), heldId));
                lua.ClickTab(win, stepIdx, stepId);
                yield return Wait(() => CountOf(Read(host, "items"), heldId) == expect, 6.0);
                int now = CountOf(Read(host, "items"), heldId);
                Log($"item 0x{heldId:x4}: {stepId} -> x{now}");
                if (now != expect) { Finish(false, $"item count {stepId}: got x{now}, expected x{expect}"); yield break; }
                yield return WaitCard(win, listIdx, RowOfItem(Read(host, "items"), heldId), "x" + expect);
            }
            yield return Shot("04-items-count");

            // 5. Add an item the player lacks, then remove it the way the game does.
            lua.ClickCard(win, listIdx, RowOfItem(Read(host, "items"), missingId));
            lua.ClickTab(win, stepIdx, "+1");
            yield return Wait(() => CountOf(Read(host, "items"), missingId) == 1, 6.0);
            int added = CountOf(Read(host, "items"), missingId);
            yield return WaitCard(win, listIdx, RowOfItem(Read(host, "items"), missingId), "x1");
            yield return Shot("05-item-added");
            Log($"item 0x{missingId:x4}: +1 -> x{added}");
            if (added != 1) { Finish(false, $"adding item 0x{missingId:x4}: got x{added}"); yield break; }
            lua.ClickCard(win, listIdx, RowOfItem(Read(host, "items"), missingId));
            lua.ClickTab(win, stepIdx, "0");
            yield return Wait(() => CountOf(Read(host, "items"), missingId) == 0, 6.0);
            int removed = CountOf(Read(host, "items"), missingId);
            yield return WaitCard(win, listIdx, RowOfItem(Read(host, "items"), missingId), "-");
            Log($"item 0x{missingId:x4}: 0 -> x{removed}");
            if (removed != 0) { Finish(false, $"removing item 0x{missingId:x4}: still x{removed}"); yield break; }

            // 6. Key items: a plain one is held in one press; a story one is refused once, released on the second.
            lua.ClickTab(win, tabIdx, "key_items");
            yield return WaitTab(win, tabIdx, 1);
            yield return Shot("06-key-items");
            JObject keys = null;
            yield return SaveEditorRead.Reading(host, "key_items", 3.0, json => keys = json);
            if (keys == null) { Finish(false, "the key items did not read"); yield break; }
            int storyId = -1, plainId = -1;
            bool storyHeld0 = false;
            foreach (var k in keys["items"] ?? SaveEditorRead.None)
            {
                int id = (int)k["id"];
                if (IsPrimer(id) || string.IsNullOrEmpty(mods.ItemName((uint)id))) continue;
                bool story = (bool?)k["story"] == true, held = (bool?)k["held"] == true;
                if (story && storyId < 0) { storyId = id; storyHeld0 = held; }
                if (!story && !held && plainId < 0) plainId = id;
            }
            int plainRow = RowOfKey(mods, keys, plainId);
            int storyRow = RowOfKey(mods, keys, storyId);
            if (plainRow < 1 || storyRow < 1 || plainRow - 1 >= win.Items[listIdx].Cards.Count
                || win.Items[listIdx].Cards[plainRow - 1].Title != mods.ItemName((uint)plainId))
            {
                Finish(false, $"key item cards do not match the game's names: cards={win.Items[listIdx].Cards.Count},"
                    + $" plain row {plainRow} = 0x{plainId:x4}, story row {storyRow} = 0x{storyId:x4},"
                    + $" title '{(plainRow > 0 && plainRow <= win.Items[listIdx].Cards.Count ? win.Items[listIdx].Cards[plainRow - 1].Title : "?")}'"
                    + $" game '{mods.ItemName((uint)plainId)}'");
                yield break;
            }
            Log($"key items: {win.Items[listIdx].Cards.Count} cards; plain 0x{plainId:x4} '{mods.ItemName((uint)plainId)}' row {plainRow};"
                + $" story 0x{storyId:x4} '{mods.ItemName((uint)storyId)}' row {storyRow}, held={storyHeld0}");
            lua.ClickCard(win, listIdx, plainRow);
            yield return Wait(() => KeyHeld(host, plainId) == true, 6.0);
            if (KeyHeld(host, plainId) != true) { Finish(false, $"key item 0x{plainId:x4} was not held"); yield break; }
            yield return WaitCard(win, listIdx, plainRow, "Held");
            if (KeyHeld(host, storyId) != true)
            {
                lua.ClickCard(win, listIdx, storyRow);
                yield return Wait(() => KeyHeld(host, storyId) == true, 6.0);
                if (KeyHeld(host, storyId) != true) { Finish(false, $"story key item 0x{storyId:x4} was not held"); yield break; }
                yield return WaitCard(win, listIdx, storyRow, "Held");
            }
            yield return Shot("07-key-story-held");
            lua.ClickCard(win, listIdx, storyRow);
            yield return WaitSeconds(1.5);
            bool? afterFirst = KeyHeld(host, storyId);
            yield return WaitFrames(4);
            yield return Shot("08-key-story-press-once");
            lua.ClickCard(win, listIdx, storyRow);
            yield return Wait(() => KeyHeld(host, storyId) == false, 6.0);
            yield return WaitCard(win, listIdx, storyRow, "-");
            bool? afterSecond = KeyHeld(host, storyId);
            Log($"story key item 0x{storyId:x4}: after one press held={afterFirst}, after two held={afterSecond}");
            if (afterFirst != true || afterSecond != false)
            { Finish(false, $"a story key item's release: after one press held={afterFirst}, after two held={afterSecond}"); yield break; }
            yield return WaitFrames(3);
            if (storyHeld0)
            {
                lua.ClickCard(win, listIdx, storyRow);
                yield return Wait(() => KeyHeld(host, storyId) == true, 6.0);
            }

            // 7. Primers: the Primer Helper's own window follows the toggle at once.
            lua.ClickTab(win, tabIdx, "primers");
            yield return WaitTab(win, tabIdx, 2);
            string helperError = lua.RunAction(HelperId, "toggle-window");
            yield return Wait(() => mods.Window(HelperId, HelperWindow) != null, 5.0);
            var helper = mods.Window(HelperId, HelperWindow);
            if (helper == null) { Finish(false, "the Primer Helper window did not open: " + helperError); yield break; }
            yield return WaitFrames(8);
            int known0 = HelperCount(helper.Title);
            JObject primers = null;
            yield return SaveEditorRead.Reading(host, "primers", 3.0, json => primers = json);
            if (primers == null) { Finish(false, "the primers did not read"); yield break; }
            int primerN = -1;
            bool learn = true;
            foreach (var p in primers["primers"] ?? SaveEditorRead.None)
                if ((bool?)p["known"] != true) { primerN = (int)p["n"]; break; }
            if (primerN < 0)
            {
                learn = false;
                foreach (var p in primers["primers"] ?? SaveEditorRead.None)
                    if ((bool?)p["known"] == true) { primerN = (int)p["n"]; break; }
            }
            if (primerN < 1 || primerN > win.Items[listIdx].Cards.Count || known0 < 0)
            { Finish(false, $"no primer to toggle (n={primerN}, cards={win.Items[listIdx].Cards.Count}) or helper title unreadable '{helper.Title}'"); yield break; }
            Log($"primers: {win.Items[listIdx].Cards.Count} cards, {primers["known_count"]} known; helper window '{helper.Title}';"
                + $" primer {primerN} known={PrimersKnown(host, primerN)}: {(learn ? "learn" : "forget")}");
            yield return Shot("09-primers-before");
            lua.ClickCard(win, listIdx, primerN);
            yield return Wait(() => PrimersKnown(host, primerN) == learn, 6.0);
            yield return WaitCard(win, listIdx, primerN, learn ? "Known" : "-");
            yield return Wait(() => HelperCount(mods.Window(HelperId, HelperWindow)?.Title) == known0 + (learn ? 1 : -1), 6.0);
            yield return WaitFrames(8);
            int known1 = HelperCount(mods.Window(HelperId, HelperWindow)?.Title);
            Log($"primer {primerN}: known={PrimersKnown(host, primerN)}; helper window now '{mods.Window(HelperId, HelperWindow)?.Title}'");
            if (PrimersKnown(host, primerN) != learn || known1 != known0 + (learn ? 1 : -1))
            { Finish(false, $"the Primer Helper did not follow: known={PrimersKnown(host, primerN)}, helper count {known0} -> {known1}"); yield break; }
            yield return Shot("10-primer-helper-follows");

            // 8. Save in game, reload that save: the count, both key items and the primer stay.
            yield return Wait(() => host.Game.SaveAvailability == 1 && !ui.SaveBusy, 8.0);
            if (host.Game.SaveAvailability != 1 || ui.SaveBusy)
            { Finish(false, $"save not available (avail={host.Game.SaveAvailability}, busy={ui.SaveBusy})"); yield break; }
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
            JObject itemsEnd = null;
            yield return SaveEditorRead.Reading(host, "items", 5.0, json => itemsEnd = json);
            if (itemsEnd == null) { Finish(false, "the items did not read after save+reload"); yield break; }
            int countEnd = CountOf(itemsEnd, heldId), missingEnd = CountOf(itemsEnd, missingId);
            bool? plainEnd = KeyHeld(host, plainId), storyEnd = KeyHeld(host, storyId), primerEnd = PrimersKnown(host, primerN);
            Log($"after save+reload: item 0x{heldId:x4} x{countEnd} (was x{heldBefore}), 0x{missingId:x4} x{missingEnd},"
                + $" key item 0x{plainId:x4} held={plainEnd}, story key item 0x{storyId:x4} held={storyEnd} (was {storyHeld0}),"
                + $" primer {primerN} known={primerEnd}");
            if (countEnd != heldBefore + 1 || missingEnd != 0 || plainEnd != true || storyEnd != storyHeld0 || primerEnd != learn)
            { Finish(false, "the edits did not persist after save+reload"); yield break; }
            yield return WaitFrames(12);
            yield return Shot("11-after-reload");
            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, "items +1/-1, add and remove, key items with the second press, a primer with the Primer Helper following, save+reload");
        }

        private static bool IsPrimer(int id) => id >= PrimerFirst && id <= PrimerLast;

        /// <summary>A save-editor section as JSON: empty while the read is not yet (<see cref="SaveEditorRead"/>; a FAIL line says why).</summary>
        private static JObject Read(GameHost host, string section) => SaveEditorRead.Section(host, section) ?? new JObject();

        private static int CountOf(JObject items, int id)
        {
            foreach (var h in items["held"] ?? SaveEditorRead.None)
                if ((int?)h["item"] == id) return (int?)h["count"] ?? 0;
            return 0;
        }

        private static bool InBag(JObject items, int id)
        {
            foreach (var h in items["held"] ?? SaveEditorRead.None)
                if ((int?)h["item"] == id) return true;
            return false;
        }

        /// <summary>The window's row of item <paramref name="id"/>: the bag in slot order, then the other ids in id order.</summary>
        private static int RowOfItem(JObject items, int id)
        {
            int n = 0;
            foreach (var h in items["held"] ?? SaveEditorRead.None)
            {
                n++;
                if ((int?)h["item"] == id) return n;
            }
            foreach (var t in items["ids"] ?? SaveEditorRead.None)
            {
                if (InBag(items, (int)t)) continue;
                n++;
                if ((int)t == id) return n;
            }
            return -1;
        }

        private static bool? KeyHeld(GameHost host, int id)
        {
            foreach (var k in Read(host, "key_items")["items"] ?? SaveEditorRead.None)
                if ((int?)k["id"] == id) return (bool?)k["held"];
            return null;
        }

        /// <summary>The window's row of key item <paramref name="id"/>: id order without the primers and nameless records.</summary>
        private static int RowOfKey(ModRuntime mods, JObject keys, int id)
        {
            int n = 0;
            foreach (var k in keys["items"] ?? SaveEditorRead.None)
            {
                int value = (int)k["id"];
                if (IsPrimer(value) || string.IsNullOrEmpty(mods.ItemName((uint)value))) continue;
                n++;
                if (value == id) return n;
            }
            return -1;
        }

        private static bool? PrimersKnown(GameHost host, int n)
        {
            foreach (var p in Read(host, "primers")["primers"] ?? SaveEditorRead.None)
                if ((int?)p["n"] == n) return (bool?)p["known"];
            return null;
        }

        /// <summary>The known count in the Primer Helper window's title, "Al Bhed Primers (N/26)", or -1.</summary>
        private static int HelperCount(string title)
        {
            var match = System.Text.RegularExpressions.Regex.Match(title ?? "", @"(\d+)\s*/\s*26");
            return match.Success ? int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
        }

        /// <summary>Waits until the window's redraw (a task, a slice a frame) shows the new state.</summary>
        private static IEnumerator WaitCard(ModWindow w, int listIdx, int row, string badge)
        {
            yield return Wait(() => row >= 1 && listIdx < w.Items.Count && w.Items[listIdx].Kind == ModItemKind.Cards
                && row - 1 < w.Items[listIdx].Cards.Count && w.Items[listIdx].Cards[row - 1].Badge == badge, 8.0);
            yield return WaitFrames(2);
        }

        private static IEnumerator WaitTab(ModWindow w, int tabIdx, int active)
        {
            yield return Wait(() => tabIdx < w.Items.Count && w.Items[tabIdx].Kind == ModItemKind.Tabs
                && w.Items[tabIdx].Tabs.Count == 3 && w.Items[tabIdx].Tabs[active].Active, 8.0);
            yield return WaitFrames(2);
        }

        private static int KindIndex(ModWindow w, ModItemKind kind, int nth)
        {
            int seen = 0;
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == kind && seen++ == nth) return i;
            return -1;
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

        private static IEnumerator WaitSeconds(double seconds) => Wait(() => false, seconds);

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static void Log(string msg) => Debug.Log("ffx selftest save-editor-lists: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (!ok) detail += SaveEditorRead.Why(_host);
            _input?.Dispose();
            Debug.Log($"ffx selftest save-editor-lists: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
