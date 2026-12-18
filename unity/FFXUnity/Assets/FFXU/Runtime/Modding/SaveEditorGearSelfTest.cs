// FFXU (lane B499, save-editor-3): live self-check for mod API 43 and the bundled save-editor mod's slice 3 section on
// a developer save: the Equipment window over the field (the gear list, Tidus's equipped weapon's ability slots), a
// a valid weapon auto-ability set into a free slot of it (the first the native rules let in; weapon abilities do not
// move field stats, so the check is the set itself, the game's stat rebuild staying sound, and save+reload). Saves step
// stills for the lead.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B499 live check:
    /// <c>--selftest-save-editor-gear --devsave=108 --mods --language=en --assume-focus --mute
    /// [--save-editor-gear-shots=DIR] [--save-editor-gear-look=classic]</c>.
    /// </summary>
    internal sealed class SaveEditorGearSelfTest : MonoBehaviour
    {
        private const string ModId = "save-editor";
        private const string WindowId = "save-editor-gear";
        private const int Chr = 0; // Tidus

        private string _folder = "", _bundled = "", _shotsDir = "";
        private bool _classic; // --save-editor-gear-look=classic: the whole run in the Classic look
        private string _prefix = ""; // shot filename prefix: "cla-" in the Classic look
        private bool _done;
        private GameHost _host; // for a FAIL line: what its last read answered
        private SelfTestInput _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-save-editor-gear") && GameSettings.Arg("selftest-save-editor-gear") == null) return;
            var test = new GameObject("Save editor gear check").AddComponent<SaveEditorGearSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-save-editor-gear-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-save-editor-gear-bundled");
            string shots = GameSettings.Arg("save-editor-gear-shots");
            test._shotsDir = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "save-editor-gear-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            test._classic = GameSettings.Arg("save-editor-gear-look") == "classic";
            test._prefix = test._classic ? "cla-" : "";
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
            _input = new SelfTestInput("SaveEditorGear");
            // developer saves only: the steps need one loaded at boot
            if (GameSettings.Arg("devsave") == null) { Finish(false, "pass --devsave=N: the steps run on a developer save"); return; }
            var host = GameHost.Instance;
            _host = host;
            if (host == null) { Finish(false, "no GameHost"); return; }
            SelfTestSteps.Start(this, Run(host), GameSettings.Int("selftest-timeout", 420), detail => Finish(false, detail));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 420);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;

            // 1. Field control on the developer save; the save editor running.
            yield return WaitFieldReady(host, deadline);
            if (_done) yield break;
            var ui = Ui.Instance;
            var mods = ModRuntime.Instance;
            if (ui == null || mods == null || mods.Host.Find(ModId) is not { Running: true })
            { Finish(false, $"mods not running: save-editor='{mods?.Host.Find(ModId)?.Error}'"); yield break; }
            var lua = mods.Host;
            Log($"field ready: map={host.View.Current.World.Map} level={host.View.Current.World.Level}");
            if (_classic)
            {
                LiveLook.Set(true, "save-editor-gear");
                yield return WaitFrames(12);
                Log($"look switched to {LiveLook.Label} for this run (--save-editor-gear-look=classic)");
            }

            JObject gear0 = null;
            yield return SaveEditorRead.Reading(host, "gear", 3.0, json => gear0 = json);
            if (gear0 == null) { Finish(false, "the gear did not read"); yield break; }
            JObject weapon = EquippedWeapon(gear0);
            if (weapon == null)
            { Finish(false, $"no weapon worn by character {Chr}: {gear0["used"]} pieces in use"); yield break; }
            int slot = (int)weapon["slot"], slots0 = (int)weapon["slots"], used0 = (int)weapon["used"];
            long record0 = (long)weapon["name_record"];
            var worn = new List<int>();
            foreach (var a in weapon["abilities"] ?? SaveEditorRead.None)
                if (a.Type == JTokenType.Integer && !Empty((int)a)) worn.Add((int)a);
            string weaponName = WeaponName(host, record0, slot);
            Log($"gear before: {gear0["used"]} of {gear0["capacity"]} slots in use; Tidus's weapon is slot {slot}"
                + $" '{weaponName}' (record {record0}), {used0}/{slots0} ability slots used:"
                + Names(mods, worn));

            JObject s0 = null;
            yield return SaveEditorRead.Reading(host, "stats:" + Chr, 3.0, json => s0 = json);
            if (s0 == null) { Finish(false, "the stats of character " + Chr + " did not read"); yield break; }
            int str0 = (int?)s0["strength"] ?? -1, max0 = (int?)s0["max_hp"] ?? -1, hp0 = (int?)s0["hp"] ?? -1;
            Log($"Tidus before: HP {hp0}/{max0}, Strength (with gear) {str0}");
            if (str0 < 0 || max0 < 0 || hp0 < 1)
            { Finish(false, "Tidus's held stats are unreadable on this save"); yield break; }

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
            if (page.IsSectionLocked("gear") != true || page.IsSectionCollapsed("gear") != true)
            { Finish(false, "the Equipment & Auto-Abilities section is not locked while cheat mods are off"); yield break; }
            yield return Shot("01-mods-cheats-off");
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => !page.IsSectionLocked("gear") && !page.IsSectionCollapsed("gear"), 5.0);
            if (page.IsSectionLocked("gear") || page.IsSectionCollapsed("gear"))
            { Finish(false, "the Equipment & Auto-Abilities section did not unlock"); yield break; }
            yield return WaitFrames(6);
            int gearRow = FindRowExact(page, "Equipment");
            yield return Shot("02-mods-cheats-on");
            if (gearRow >= 0) page.ScrollForTest.ScrollToIfChild(page.RowElementForTest(gearRow));
            yield return WaitFrames(6);
            if (gearRow < 0 || !page.ClickButtonForTest(gearRow, 0))
            { Finish(false, $"the Gear button did not take the click (row={gearRow}, rows={page.RowCount})"); yield break; }
            yield return WaitFrames(3);
            yield return CloseEscMenu(ui);
            if (_done) yield break;

            // 3. The gear list over the field: one card per piece in use (the draw is a task, a slice a frame).
            yield return Wait(() => mods.Window(ModId, WindowId) != null && Cards(mods.Window(ModId, WindowId)) >= 0, 8.0);
            var win = mods.Window(ModId, WindowId);
            if (win == null || win.Title != "Save Editor")
            { Finish(false, $"the gear window is wrong: {(win == null ? "none" : "'" + win.Title + "'")}"); yield break; }
            yield return WaitFrames(8);
            int listCards = Cards(win);
            int listCount = listCards >= 0 ? win.Items[listCards].Cards.Count : 0;
            int usedNow = (int?)Gear(host)["used"] ?? -1;
            Log($"gear list: {listCount} cards for {usedNow} pieces in use");
            if (listCount != usedNow || usedNow < 1)
            { Finish(false, $"the gear list does not match the save: {listCount} cards, {usedNow} in use"); yield break; }
            int listRow = RowOf(host, slot);
            yield return Shot("03-gear-list");

            // 4. The edit view: Tidus's weapon with its ability-slot tabs and the game's valid weapon abilities.
            lua.ClickCard(win, listCards, listRow);
            yield return Wait(() => mods.Window(ModId, WindowId) != null && SlotTabs(mods.Window(ModId, WindowId)) >= 0, 8.0);
            win = mods.Window(ModId, WindowId);
            if (win == null || SlotTabs(win) < 0)
            { Finish(false, "the weapon's edit view did not open"); yield break; }
            yield return WaitFrames(8);
            yield return Shot("04-gear-edit");
            var g1 = Gear(host);
            weapon = RowOf(g1, slot);
            if (weapon == null || (int)weapon["slots"] != slots0 || (int)weapon["used"] != used0)
            { Finish(false, $"the edit view's piece is not the one clicked: slots {(int?)weapon?["slots"]} of {slots0}, used {(int?)weapon?["used"]} of {used0}"); yield break; }
            int abilitiesCards = AbilitiesCards(win);
            var valid = ValidList(g1, weapon);
            if (abilitiesCards < 0 || valid.Count < 1 || win.Items[abilitiesCards].Cards.Count != valid.Count)
            { Finish(false, $"the valid weapon abilities are not on the cards: cards={(abilitiesCards < 0 ? 0 : win.Items[abilitiesCards].Cards.Count)}," +
                $" valid={valid.Count}"); yield break; }

            // 5. A free ability slot: the first empty one, or a raised slot count, or (full) one worn ability replaced.
            int index = FreeSlot(weapon);
            bool raised = false, replaced = false;
            int replacedAbility = 0;
            if (index <= 0 && slots0 < 4)
            {
                lua.ClickTab(win, CountTabs(win), (slots0 + 1).ToString(CultureInfo.InvariantCulture));
                yield return Wait(() => (int?)RowOf(Gear(host), slot)?["slots"] == slots0 + 1, 6.0);
                raised = true;
                if ((int?)RowOf(Gear(host), slot)?["slots"] != slots0 + 1)
                { Finish(false, $"the slot count did not rise {slots0} -> {slots0 + 1}"); yield break; }
                Log($"slot count raised {slots0} -> {slots0 + 1} (all {used0} were filled)");
                index = FreeSlot(RowOf(Gear(host), slot));
            }
            if (index <= 0)
            {
                index = slots0;
                replacedAbility = (int)weapon["abilities"][slots0 - 1];
                lua.ClickTab(win, SlotTabs(win), index.ToString(CultureInfo.InvariantCulture));
                // The stale-press fix (B499): the gear handlers act on the slot their widgets were drawn for, and
                // the redraw syncs a slice a frame. Wait for the drawn "Ability slot N" row before clicking.
                yield return Wait(() => DrawnSlotRow(mods.Window(ModId, WindowId), index) >= 0, 6.0);
                win = mods.Window(ModId, WindowId);
                if (win == null || DrawnSlotRow(win, index) < 0)
                { Finish(false, $"the edit view did not redraw for ability slot {index}"); yield break; }
                int clear = ClearButton(win);
                if (clear < 0) { Finish(false, "the edit view has no Clear button"); yield break; }
                lua.Click(win, clear);
                yield return Wait(() => SlotEmpty(Gear(host), slot, index) && (int?)RowOf(Gear(host), slot)?["used"] == used0 - 1, 6.0);
                replaced = true;
                if (!SlotEmpty(Gear(host), slot, index))
                { Finish(false, $"ability slot {index} did not clear for the check"); yield break; }
                Log($"ability slot {index} cleared ({AbilityName(mods, replacedAbility)}) to make room: the check puts the new one there");
            }
            lua.ClickTab(win, SlotTabs(win), index.ToString(CultureInfo.InvariantCulture));
            yield return WaitFrames(2);
            Log($"the free ability slot is {index} of {RowOf(Gear(host), slot)?["slots"]}");

            // 5b. Report pictures between the edit view and the set: the valid-ability cards, the slot-count
            // tab, and the Clear refusal toast (Clear on the already-empty slot answers "ability slot N empty"
            // and changes nothing). The count probe goes up and, when it moved for the shot, back down again.
            yield return WaitFrames(6);
            if (AbilitiesCards(win) < 0 || win.Items[AbilitiesCards(win)].Cards.Count < 1)
            { Finish(false, "the valid-ability card list is empty for the shot"); yield break; }
            yield return Shot("04b-ability-cards");
            int countTarget = slots0 < 4 ? slots0 + 1 : slots0;
            lua.ClickTab(win, CountTabs(win), countTarget.ToString(CultureInfo.InvariantCulture));
            yield return Wait(() => (int?)RowOf(Gear(host), slot)?["slots"] == countTarget, 6.0);
            if ((int?)RowOf(Gear(host), slot)?["slots"] != countTarget)
            { Finish(false, $"the slot count did not reach {countTarget} for the shot"); yield break; }
            yield return WaitFrames(8);
            yield return Shot("04c-slot-count");
            if (!raised && countTarget != slots0)
            {
                lua.ClickTab(win, CountTabs(win), slots0.ToString(CultureInfo.InvariantCulture));
                yield return Wait(() => (int?)RowOf(Gear(host), slot)?["slots"] == slots0, 6.0);
                if ((int?)RowOf(Gear(host), slot)?["slots"] != slots0)
                { Finish(false, $"the slot count did not go back to {slots0} after the shot"); yield break; }
            }
            lua.ClickTab(win, SlotTabs(win), index.ToString(CultureInfo.InvariantCulture));
            yield return Wait(() => DrawnSlotRow(mods.Window(ModId, WindowId), index) >= 0, 6.0);
            win = mods.Window(ModId, WindowId);
            if (win == null || DrawnSlotRow(win, index) < 0)
            { Finish(false, $"the edit view did not redraw for ability slot {index} (refusal toast)"); yield break; }
            int clearToast = ClearButton(win);
            if (clearToast < 0) { Finish(false, "the edit view has no Clear button for the refusal toast"); yield break; }
            lua.Click(win, clearToast);
            // The Clear cheat edit is queued; its refusal answer ("ability slot N empty") and toast land a few
            // frames later, so wait for the mod's last-toast text instead of a fixed frame count. The feed's
            // newest row then rises over 0.18 s (PickupFeed.SlideIn: alpha from 0 and the slot's height with
            // it), so hold past the rise before the still — earlier the row was caught transparent with a
            // zero-height slot and the shot showed only the previous toast.
            yield return Wait(() => lua.ToastWhole(ModId).Contains("empty"), 6.0);
            if (!lua.ToastWhole(ModId).Contains("empty"))
            { Finish(false, $"the Clear refusal toast never arrived (last toast: '{lua.ToastWhole(ModId)}')"); yield break; }
            double roseAt = Time.realtimeSinceStartupAsDouble;
            yield return Wait(() => Time.realtimeSinceStartupAsDouble - roseAt >= 0.30, 2.0);
            yield return Shot("04d-refusal-toast");

            // 6. Candidates: the game's valid weapon abilities that are not already worn, the stat ones (+, %) first;
            // set the first that the native rules let into the free slot. No weapon ability moves field stats, so the
            // acceptance test is the set itself plus the wearer's stats staying sound after save+reload.
            var candidates = new List<int>();
            foreach (int id in valid)
                if (!worn.Contains(id) && (AbilityName(mods, id).Contains("+") || AbilityName(mods, id).Contains("%"))) candidates.Add(id);
            foreach (int id in valid)
                if (!worn.Contains(id) && !candidates.Contains(id)) candidates.Add(id);
            if (candidates.Count < 1) { Finish(false, "every valid weapon ability is already on the weapon"); yield break; }
            int ability = 0;
            foreach (int id in candidates)
            {
                int cards = AbilitiesCards(win);
                int cardRow = CardRow(win, cards, AbilityName(mods, id));
                if (cardRow < 0) { Finish(false, $"the valid card for 0x{id:x4} is not on the window"); yield break; }
                lua.ClickCard(win, cards, cardRow);
                yield return Wait(() => AbilityAt(Gear(host), slot, index) == id
                    && (int?)RowOf(Gear(host), slot)?["used"] == used0 - (replaced ? 1 : 0) + 1, 8.0);
                if (AbilityAt(Gear(host), slot, index) != id)
                {
                    Log($"0x{id:x4} '{AbilityName(mods, id)}' did not take slot {index} (the native rules refused); next candidate");
                    continue;
                }
                ability = id;
                break;
            }
            if (ability == 0)
            { Finish(false, $"none of {candidates.Count} valid weapon abilities took ability slot {index}"); yield break; }
            yield return WaitFrames(8);
            yield return Shot("05-ability-set");
            var s1 = Stats(host, Chr);
            int strHeld = (int?)s1["strength"] ?? -1, maxHeld = (int?)s1["max_hp"] ?? -1, hpHeld = (int?)s1["hp"] ?? -1;
            if (strHeld < 0 || maxHeld < 0 || hpHeld < 1)
            { Finish(false, "Tidus's held stats are unreadable after the edit"); yield break; }
            Log($"'{AbilityName(mods, ability)}' (0x{ability:x4}) set in slot {index} of '{weaponName}';"
                + $" Tidus's stats as the game holds them: HP {hpHeld}/{maxHeld}, Strength {strHeld}");

            // 7. Save in game, reload that save: the ability and the wearer's stats are as left.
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
            var g2 = Gear(host);
            var end = RowOf(g2, slot);
            var s2 = Stats(host, Chr);
            int strEnd = (int?)s2["strength"] ?? -1, maxEnd = (int?)s2["max_hp"] ?? -1, hpEnd = (int?)s2["hp"] ?? -1;
            int? endWord = AbilityAt(g2, slot, index);
            bool abilityEnd = endWord == ability;
            Log($"after save+reload: '{weaponName}' slot {index} holds 0x{endWord:x4} (set 0x{ability:x4}),"
                + $" {end?["used"]}/{end?["slots"]} ability slots used"
                + $"{(raised ? $" (raised from {slots0})" : "")}, record {(long?)end?["name_record"]} (was {record0});"
                + $" Tidus HP {hpEnd}/{maxEnd} (was {hpHeld}/{maxHeld}), Strength {strEnd} (was {strHeld})");
            if (!abilityEnd || (long?)end?["name_record"] != record0 || strEnd != strHeld || maxEnd != maxHeld || hpEnd != hpHeld)
            { Finish(false, "the gear edit did not persist after save+reload with the wearer's stats"); yield break; }
            yield return WaitFrames(12);
            yield return Shot("06-after-reload");

            // 8. If the check replaced a worn ability, put it back the same way (one more live set through the window).
            if (replaced)
            {
                win = mods.Window(ModId, WindowId);
                if (win != null && SlotTabs(win) >= 0)
                {
                    lua.ClickTab(win, SlotTabs(win), index.ToString(CultureInfo.InvariantCulture));
                    yield return Wait(() => DrawnSlotRow(mods.Window(ModId, WindowId), index) >= 0, 6.0);
                    win = mods.Window(ModId, WindowId);
                    if (win == null || DrawnSlotRow(win, index) < 0)
                    { Finish(false, "the edit view did not redraw for the put-back"); yield break; }
                    int cards = AbilitiesCards(win);
                    int cardRow = CardRow(win, cards, AbilityName(mods, replacedAbility));
                    if (cardRow >= 0)
                    {
                        lua.ClickCard(win, cards, cardRow);
                        yield return Wait(() => AbilityAt(Gear(host), slot, index) == replacedAbility, 8.0);
                        Log($"worn 0x{replacedAbility:x4} '{AbilityName(mods, replacedAbility)}' put back in slot {index}");
                        if (AbilityAt(Gear(host), slot, index) != replacedAbility)
                        { Finish(false, $"0x{replacedAbility:x4} was not put back"); yield break; }
                    }
                }
            }
            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"'{AbilityName(mods, ability)}' (0x{ability:x4}) set in ability slot {index} of Tidus's '{weaponName}'"
                + (replaced ? $" (replaced '{AbilityName(mods, replacedAbility)}' in place)" : (raised ? $" (slot count raised {slots0} -> {slots0 + 1})" : ""))
                + ": save+reload kept it with the wearer's stats");
        }

        // ---- reads and lookups ----------------------------------------------------------------------------------------------------

        /// <summary>The save editor's gear section as JSON: empty while the read is not yet.</summary>
        private static JObject Gear(GameHost host) => Read(host, "gear");

        private static JObject Stats(GameHost host, int chr) => Read(host, "stats:" + chr.ToString(CultureInfo.InvariantCulture));

        /// <summary>A save-editor section as JSON: empty while the read is not yet (<see cref="SaveEditorRead"/>; a FAIL line says why).</summary>
        private static JObject Read(GameHost host, string section) => SaveEditorRead.Section(host, section) ?? new JObject();

        /// <summary>The gear row of equipment slot <paramref name="slot"/> in a gear section, or null.</summary>
        private static JObject RowOf(JObject gear, int slot)
        {
            if (gear?["gear"] is not JArray rows) return null;
            foreach (var r in rows)
                if ((int?)r["slot"] == slot && r.Type == JTokenType.Object) return (JObject)r;
            return null;
        }

        /// <summary>The weapon worn by character <paramref name="chr"/> in a gear section, or null.</summary>
        private static JObject EquippedWeapon(JObject gear)
        {
            if (gear?["gear"] is not JArray rows) return null;
            foreach (var r in rows)
                if ((bool?)r["armor"] == false && (int?)r["equipped_by"] == Chr && r.Type == JTokenType.Object) return (JObject)r;
            return null;
        }

        private static bool Empty(int word) => word == 0 || word == 0x00ff;

        /// <summary>The word in ability slot <paramref name="index"/> (1-based) of a gear row, or null.</summary>
        private static int? AbilityAt(JObject gear, int slot, int index)
        {
            var word = RowOf(gear, slot)?["abilities"]?[index - 1];
            return word != null && word.Type == JTokenType.Integer ? (int)word : (int?)null;
        }

        /// <summary>The first empty ability slot (1-based) of a gear row, or 0 when every slot holds an ability.</summary>
        private static int FreeSlot(JObject row)
        {
            var abilities = row?["abilities"] as JArray;
            if (abilities == null) return 0;
            int total = (int?)row["slots"] ?? 0;
            for (int i = 0; i < total && i < abilities.Count; i++)
                if (abilities[i].Type == JTokenType.Integer && Empty((int)abilities[i])) return i + 1;
            return 0;
        }

        private static bool SlotEmpty(JObject gear, int slot, int index)
        {
            var word = AbilityAt(gear, slot, index);
            return word == null || Empty((int)word);
        }

        /// <summary>The game's valid auto-abilities for a gear row's type, in the game's order.</summary>
        private static List<int> ValidList(JObject gear, JObject row)
        {
            var ids = new List<int>();
            var arr = gear?["valid_ability_ids"]?[(bool?)row["armor"] == true ? "armor" : "weapon"] as JArray;
            if (arr != null)
                foreach (var v in arr)
                    if (v.Type == JTokenType.Integer) ids.Add((int)v);
            return ids;
        }

        /// <summary>The auto-ability's name as the mod shows it: the command-name resolver (the same one
        /// Api43's ability_names map and toasts use), or hex — item_name does not take 0x8000-based ids.</summary>
        private static string AbilityName(ModRuntime mods, int id)
        {
            string name = mods.ResolveCommandName(id);
            return string.IsNullOrEmpty(name) ? $"0x{id:x4}" : name;
        }

        private static string Names(ModRuntime mods, List<int> ids)
        {
            var parts = new List<string>();
            foreach (int id in ids) parts.Add($"0x{id:x4} '{AbilityName(mods, id)}'");
            return parts.Count > 0 ? string.Join(", ", parts) : "none";
        }

        private static string WeaponName(GameHost host, long record, int slot)
        {
            string raw = host.Game.WeaponName(record, "en");
            raw = string.IsNullOrEmpty(raw) ? null : MessageView.Clean(raw).Trim();
            return string.IsNullOrEmpty(raw) ? $"equipment {slot}" : raw;
        }

        /// <summary>The gear list card row (1-based) of equipment slot <paramref name="slot"/>.</summary>
        private static int RowOf(GameHost host, int slot)
        {
            var rows = Gear(host)["gear"] as JArray;
            if (rows == null) return -1;
            for (int i = 0; i < rows.Count; i++)
                if ((int?)rows[i]["slot"] == slot) return i + 1;
            return -1;
        }

        // ---- the mod window -------------------------------------------------------------------------------------------------------

        /// <summary>The index of the window's cards strip, or -1.</summary>
        private static int Cards(ModWindow w)
        {
            for (int i = 0; i < w.Items.Count; i++) if (w.Items[i].Kind == ModItemKind.Cards) return i;
            return -1;
        }

        /// <summary>The edit view's ability-slot tabs (the first tabs strip), or -1 (the list view has none).</summary>
        private static int SlotTabs(ModWindow w)
        {
            for (int i = 0; i < w.Items.Count; i++) if (w.Items[i].Kind == ModItemKind.Tabs) return i;
            return -1;
        }

        /// <summary>The edit view's highlighted "Ability slot N" row, or -1. The redraw after a slot-tab pick syncs
        /// a slice a frame, so waiting for this row is waiting for the edit view drawn for that slot (the B499
        /// stale-press fix makes every gear handler act on the slot its widgets were drawn for).</summary>
        private static int DrawnSlotRow(ModWindow w, int index)
        {
            if (w == null) return -1;
            string label = "Ability slot " + index.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Row && w.Items[i].Text == label) return i;
            return -1;
        }

        /// <summary>The edit view's slot-count tabs (the second tabs strip), or -1.</summary>
        private static int CountTabs(ModWindow w)
        {
            int seen = 0;
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Tabs && seen++ == 1) return i;
            return -1;
        }

        /// <summary>The edit view's valid-abilities cards, or -1. The edit view rebuilds the window's items, so its
        /// only cards strip is the valid-abilities one (the list view's strip is gone while the edit view shows).</summary>
        private static int AbilitiesCards(ModWindow w)
        {
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Cards) return i;
            return -1;
        }

        /// <summary>The index of the "Clear this slot" button in the edit view, or -1.</summary>
        private static int ClearButton(ModWindow w)
        {
            for (int i = 0; i < w.Items.Count; i++)
                if (w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text != null && w.Items[i].Text.Contains("Clear")) return i;
            return -1;
        }

        /// <summary>The 1-based row of the card with that title, or -1.</summary>
        private static int CardRow(ModWindow w, int cards, string title)
        {
            if (cards < 0 || cards >= w.Items.Count) return -1;
            var list = w.Items[cards].Cards;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Title == title) return i + 1;
            return -1;
        }

        // ---- field, menu and shell ------------------------------------------------------------------------------------------------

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

        /// <summary>The row whose text is exactly <paramref name="text"/>: the gear action row, not its section header.</summary>
        private static int FindRowExact(ModActionsView page, string text)
        {
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i) == text) return i;
            return -1;
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null)
            {
                File.WriteAllBytes(Path.Combine(_shotsDir, _prefix + name + ".png"), tex.EncodeToPNG());
                Destroy(tex);
            }
        }

        private static IEnumerator Wait(Func<bool> ready, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!ready() && Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static void Log(string msg) => Debug.Log("ffx selftest save-editor-gear: " + msg);

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (!ok) detail += SaveEditorRead.Why(_host);
            _input?.Dispose();
            Debug.Log($"ffx selftest save-editor-gear: {(ok ? "PASS" : "FAIL")} ({detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
