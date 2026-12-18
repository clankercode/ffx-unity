// FFXU (lane B518, save-editor-5): live self-check for mod API 47 and the bundled save-editor mod's slice 5 section on
// a developer save after blitzball is unlocked: the Blitzball: Players & Techs window over the field (the Aurochs first,
// Tidus's card, level +10 with its tech slots raised the game's way, a tech learned, equipped in slot 2), then saved in
// game, reloaded from that save and checked: the level, slots, learned and equipped edits are still there. Saves step
// stills for the lead.
using System;
using System.Collections;
using System.Collections.Generic;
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
    /// Lane B518 live check:
    /// <c>--selftest-save-editor-blitz --devsave=108 --mods --language=en --assume-focus --mute
    /// [--save-editor-blitz-shots=DIR]</c>.
    /// </summary>
    internal sealed class SaveEditorBlitzSelfTest : MonoBehaviour
    {
        private const string ModId = "save-editor";
        private const string WindowId = "save-editor-blitzball";
        private const int Player = 0; // Tidus on the Aurochs (team 5)

        private string _folder = "", _bundled = "", _shotsDir = "";
        private bool _done;
        private GameHost _host; // for a FAIL line: what its last read answered
        private SelfTestInput _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-save-editor-blitz") && GameSettings.Arg("selftest-save-editor-blitz") == null) return;
            var test = new GameObject("Save editor blitz check").AddComponent<SaveEditorBlitzSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-save-editor-blitz-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-save-editor-blitz-bundled");
            string shots = GameSettings.Arg("save-editor-blitz-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "selftest-save-editor-blitz-shots")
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
            _input = new SelfTestInput("SaveEditorBlitz");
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
            JObject b0 = null;
            yield return SaveEditorRead.Reading(host, "blitzball", 3.0, json => b0 = json);
            if (b0 == null) { Finish(false, "the blitzball table did not read"); yield break; }
            var p0 = PlayerById(b0, Player);
            if (p0 == null) { Finish(false, "the save has no blitzball player 0 in its table (is blitzball unlocked on this developer save?)"); yield break; }
            int lvl0 = (int?)p0["level"] ?? -1;
            int slots0 = (int?)p0["slots"] ?? -1;
            var learned0 = Ids(p0["learned"]);
            if (lvl0 < 1 || lvl0 > 89 || learned0.Count == 0)
            {
                Finish(false, $"the save's player {Player} does not allow the steps (level {lvl0}, {learned0.Count} learned)");
                yield break;
            }
            int tech = 0;
            for (int t = 1; t <= 60; t++) if (!learned0.Contains(t)) { tech = t; break; }
            if (tech == 0) { Finish(false, $"player {Player} has learned every tech"); yield break; }
            string playerName = mods.ResolveBlitzPlayerName(Player);
            string techName = mods.ResolveBlitzTechName(tech);
            if (string.IsNullOrEmpty(techName))
            {
                Finish(false, $"the game has no name for blitzball tech {tech}");
                yield break;
            }
            Log($"field ready: map={host.View.Current.World.Map} level={host.View.Current.World.Level}; player {Player} '{playerName}'"
                + $" Lv {lvl0} slots {slots0} equipped [{string.Join(",", Ids(p0["equipped"]))}] learned [{string.Join(",", learned0)}];"
                + $" the tech to learn and equip is {tech} '{techName}'");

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
            if (page.IsSectionLocked("blitzball") != true || page.IsSectionCollapsed("blitzball") != true)
            { Finish(false, "the Blitzball section is not locked while cheat mods are off"); yield break; }
            yield return Shot("01-mods-cheats-off");
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => !page.IsSectionLocked("blitzball") && !page.IsSectionCollapsed("blitzball"), 5.0);
            if (page.IsSectionLocked("blitzball") || page.IsSectionCollapsed("blitzball"))
            { Finish(false, "the Blitzball section did not unlock"); yield break; }
            yield return WaitFrames(6);
            int blitzRow = FindRow(page, "Blitzball · Players & Techs");
            yield return Shot("02-mods-cheats-on");
            if (blitzRow >= 0) page.ScrollForTest.ScrollToIfChild(page.RowElementForTest(blitzRow));
            yield return WaitFrames(6);
            if (blitzRow < 0 || !page.ClickButtonForTest(blitzRow, 0))
            { Finish(false, $"the Blitzball button did not take the click (row={blitzRow}, rows={page.RowCount})"); yield break; }
            yield return WaitFrames(3);
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // 3. The window over the field: the Aurochs first, each player's card, then the picked player's row.
            yield return Wait(() => mods.Window(ModId, WindowId) != null, 8.0);
            var win = mods.Window(ModId, WindowId);
            if (win == null || win.Title != "Save Editor")
            { Finish(false, $"the blitzball window is wrong: {(win == null ? "none" : "'" + win.Title + "'")}"); yield break; }
            string levelRow0 = lvl0.ToString(CultureInfo.InvariantCulture) + " (slots " + slots0.ToString(CultureInfo.InvariantCulture) + "/5)";
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "level") == levelRow0, 10.0);
            win = mods.Window(ModId, WindowId);
            if (win == null || Row(win, "level") != levelRow0)
            {
                Finish(false, $"the blitzball window did not show player {Player}: level row '{(win == null ? "no window" : Row(win, "level"))}', expected '{levelRow0}'");
                yield break;
            }
            yield return WaitFrames(8);
            yield return Shot("03-blitzball-window");
            int cards = CardsById(win, "techs");
            int playersIdx = CardsById(win, "players");
            if (cards < 0 || playersIdx < 0)
            { Finish(false, $"the blitzball window lacks its player or tech cards ({win.Items.Count} items)"); yield break; }
            Log($"blitzball window: {win.Items.Count} items, level row '{Row(win, "level")}', equipped row '{Row(win, "equipped")}',"
                + $" {win.Items[playersIdx].Cards.Count} Aurochs cards, {win.Items[cards].Cards.Count} tech cards");

            // 4. Level +10: the level and the tech slot count the game's way (from the level, as after a match).
            int plus10 = Strip(win, "+10");
            if (plus10 < 0) { Finish(false, "the blitzball window has no +10 level step"); yield break; }
            lua.ClickTab(win, plus10, "+10");
            int lvl1 = Math.Min(99, lvl0 + 10);
            yield return Wait(() => ((int?)PlayerById(Blitz(host), Player)?["level"] ?? -1) == lvl1, 6.0);
            var p1 = PlayerById(Blitz(host), Player);
            int lvlRead = (int?)p1?["level"] ?? -1;
            int slots1 = (int?)p1?["slots"] ?? -1;
            int slotsByLevel = (int?)p1?["slots_by_level"] ?? -1;
            string levelRow1 = lvlRead.ToString(CultureInfo.InvariantCulture) + " (slots " + slots1.ToString(CultureInfo.InvariantCulture) + "/5)";
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "level") == levelRow1, 8.0);
            yield return Shot("04-level-raised");
            Log($"level: {lvl0} -> {lvlRead} (asked {lvl1}); slots {slots0} -> {slots1}, from the level {slotsByLevel}; the window shows '{Row(win, "level")}'");
            if (lvlRead != lvl1 || slots1 != slotsByLevel)
            {
                Finish(false, $"the level edit is wrong: level {lvl0} -> {lvlRead} (expected {lvl1}), slots {slots0} -> {slots1} (expected {slotsByLevel})");
                yield break;
            }

            // 5. Learn the tech: one click on its card in Learn / Forget.
            if (CardsById(win, "techs") < 0) { Finish(false, "the Learn / Forget view has no tech cards"); yield break; }
            cards = CardsById(win, "techs");
            if (cards < 0 || win.Items[cards].Cards.Count < tech || win.Items[cards].Cards[tech - 1].Title != techName)
            {
                Finish(false, $"tech card {tech} is not '{techName}': '{(cards >= 0 && tech <= win.Items[cards].Cards.Count ? win.Items[cards].Cards[tech - 1].Title : "?")}'");
                yield break;
            }
            string badgeBefore = win.Items[cards].Cards[tech - 1].Badge;
            lua.ClickCard(win, cards, tech);
            yield return Wait(() => Ids(PlayerById(Blitz(host), Player)?["learned"]).Contains(tech), 6.0);
            if (!Ids(PlayerById(Blitz(host), Player)?["learned"]).Contains(tech))
            { Finish(false, $"tech {tech} '{techName}' was not learned (was {badgeBefore})"); yield break; }
            yield return WaitCard(win, cards, tech, "Learned");
            yield return Shot("05-tech-learned");
            Log($"tech {tech} '{techName}': '{badgeBefore}' -> learned={Ids(PlayerById(Blitz(host), Player)?["learned"]).Contains(tech)}");

            // 6. Equip it in slot 2: the Equipped view's slot tabs, then its card.
            int eqTab = Strip(win, "equipped");
            if (eqTab < 0) { Finish(false, "the blitzball window has no Equipped view tab"); yield break; }
            lua.ClickTab(win, eqTab, "equipped");
            yield return Wait(() => mods.Window(ModId, WindowId) != null && CardsById(mods.Window(ModId, WindowId), "equip") >= 0, 8.0);
            win = mods.Window(ModId, WindowId);
            int slotTab = Strip(win, "s1");
            if (slotTab < 0) { Finish(false, "the Equipped view has no slot 2 tab"); yield break; }
            lua.ClickTab(win, slotTab, "s1");
            yield return Wait(() => RowHost(win, "s1"), 6.0); // the slot 2 tab active after the redraw
            win = mods.Window(ModId, WindowId);
            int equipIdx = CardsById(win, "equip");
            int equipRow = -1;
            if (equipIdx >= 0)
                for (int i = 0; i < win.Items[equipIdx].Cards.Count; i++)
                    if (win.Items[equipIdx].Cards[i].Title == techName) { equipRow = i + 1; break; }
            if (equipRow < 0)
            {
                Finish(false, $"the Equipped view has no card for '{techName}' ({win.Items.Count} items, equip cards {(equipIdx < 0 ? 0 : win.Items[equipIdx].Cards.Count)})");
                yield break;
            }
            lua.ClickCard(win, equipIdx, equipRow);
            yield return Wait(() => Equipped(PlayerById(Blitz(host), Player), 1) == tech, 6.0);
            int eqAfter = Equipped(PlayerById(Blitz(host), Player), 1);
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "equipped").Contains(techName), 8.0);
            yield return Shot("06-equipped");
            Log($"equipped slot 2: tech {eqAfter} (asked {tech} '{techName}'); equipped row '{Row(win, "equipped")}'");
            if (eqAfter != tech)
            {
                // put the single step back for the save, so the reload checks one edit of each kind
                lua.ClickCard(win, CardsById(win, "equip"), equipRow);
                yield return Wait(() => Equipped(PlayerById(Blitz(host), Player), 1) == tech, 6.0);
            }
            if (Equipped(PlayerById(Blitz(host), Player), 1) != tech)
            {
                Finish(false, $"equip in slot 2: got {Equipped(PlayerById(Blitz(host), Player), 1)}, expected {tech}");
                yield break;
            }

            // 7. Save in game, reload that save: the level, slots, learned tech and equipped slot are as left.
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
            var pEnd = PlayerById(Blitz(host), Player);
            int lvlEnd = (int?)pEnd?["level"] ?? -1;
            int slotsEnd = (int?)pEnd?["slots"] ?? -1;
            var learnedEnd = Ids(pEnd?["learned"]);
            var equippedEnd = Ids(pEnd?["equipped"]);
            string levelRowEnd = lvlEnd.ToString(CultureInfo.InvariantCulture) + " (slots " + slotsEnd.ToString(CultureInfo.InvariantCulture) + "/5)";
            Log($"after save+reload: level {lvlEnd} (left {lvl1}), slots {slotsEnd} (left {slots1}), learned [{string.Join(",", learnedEnd)}]"
                + $" (tech {tech} learned: {learnedEnd.Contains(tech)}), equipped [{string.Join(",", equippedEnd)}] (slot 2: {Equipped(pEnd, 1)})");
            if (lvlEnd != lvl1 || slotsEnd != slots1 || !learnedEnd.Contains(tech) || Equipped(pEnd, 1) != tech)
            {
                Finish(false, $"the blitzball edits did not persist after save+reload: level {lvl1} -> {lvlEnd}, slots {slots1} -> {slotsEnd},"
                    + $" tech {tech} learned {learnedEnd.Contains(tech)}, equipped slot 2 {tech} -> {Equipped(pEnd, 1)}");
                yield break;
            }
            // The window stays open across the load (a mod window is the mod's) and shows the loaded values.
            win = mods.Window(ModId, WindowId);
            if (win != null && Strip(win, "learn") >= 0) lua.ClickTab(win, Strip(win, "learn"), "learn");
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Row(mods.Window(ModId, WindowId), "level") == levelRowEnd, 10.0);
            win = mods.Window(ModId, WindowId);
            string shown = win != null ? Row(win, "level") : "no window";
            Log($"the window after the reload: level '{shown}' (expected '{levelRowEnd}'), equipped '{Row(win, "equipped")}'");
            if (shown != levelRowEnd) { Finish(false, $"the window does not show the loaded values: level '{shown}', expected '{levelRowEnd}'"); yield break; }
            yield return WaitFrames(12);
            yield return Shot("07-after-reload");
            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"level +10 with its slots ({slots0} -> {slots1}), tech {tech} learned and equipped in slot 2, save+reload kept all of it");
        }

        /// <summary>A save-editor section as JSON: empty while the read is not yet (<see cref="SaveEditorRead"/>; a FAIL line says why).</summary>
        private static JObject Read(GameHost host, string section) => SaveEditorRead.Section(host, section) ?? new JObject();

        private static JObject Blitz(GameHost host) => Read(host, "blitzball");

        private static JObject PlayerById(JObject blitz, int id)
        {
            if (blitz["teams"] is JArray teams)
                foreach (var team in teams)
                    foreach (var p in team["players"] ?? new JArray())
                        if ((int?)p["player"] == id) return (JObject)p;
            foreach (var p in blitz["free_agents"] ?? new JArray())
                if ((int?)p["player"] == id) return (JObject)p;
            return null;
        }

        private static List<int> Ids(JToken array)
        {
            var list = new List<int>();
            if (array is JArray a) foreach (var v in a) list.Add((int)v);
            return list;
        }

        /// <summary>Equipped slot <paramref name="slot"/> (0-based) as the save holds it; 0 for empty or no player.</summary>
        private static int Equipped(JObject player, int slot)
        {
            var eq = player?["equipped"] as JArray;
            return eq != null && slot < eq.Count ? (int)eq[slot] : 0;
        }

        private static bool RowHost(ModWindow w, string tabId)
        {
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Tabs)
                    foreach (var t in w.Items[i].Tabs) if (t.Id == tabId && t.Active) return true;
            return false;
        }

        private static int Strip(ModWindow w, string tabId)
        {
            for (int i = 0; i < w.Items.Count; i++)
            {
                if (w.Items[i].Kind != ModItemKind.Tabs) continue;
                foreach (var t in w.Items[i].Tabs) if (t.Id == tabId) return i;
            }
            return -1;
        }

        private static int CardsById(ModWindow w, string id)
        {
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Cards && w.Items[i].Id == id) return i;
            return -1;
        }

        /// <summary>True once the window's cards hold row <paramref name="row"/> (1-based) with that badge (a draw is a task).</summary>
        private static bool ShowsBadge(ModWindow w, int listIdx, int row, string badge)
        {
            return listIdx >= 0 && listIdx < w.Items.Count && w.Items[listIdx].Kind == ModItemKind.Cards
                && row >= 1 && row - 1 < w.Items[listIdx].Cards.Count && w.Items[listIdx].Cards[row - 1].Badge == badge;
        }

        private static string Row(ModWindow w, string id)
        {
            foreach (var item in w.Items) if (item.Kind == ModItemKind.Row && item.Id == id) return item.Value ?? "";
            return "";
        }

        /// <summary>Waits until the window's redraw (a task, a slice a frame) shows the new state.</summary>
        private static IEnumerator WaitCard(ModWindow w, int listIdx, int row, string badge)
        {
            yield return Wait(() => ShowsBadge(w, listIdx, row, badge), 8.0);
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

        private static void Log(string msg) => Debug.Log("ffx selftest save-editor-blitz: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (!ok) detail += SaveEditorRead.Why(_host);
            _input?.Dispose();
            Debug.Log($"ffx selftest save-editor-blitz: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
