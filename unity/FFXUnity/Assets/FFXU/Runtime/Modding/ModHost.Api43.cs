// FFXU (lane B499, save-editor-3): mod API 43 — the save's equipment and its auto-abilities: read-only ffxu.save.gear()
// and cheat-gated edits in ffxu.cheats (save_set_gear_ability, save_clear_gear_ability, save_set_gear_slots) through
// API 26's queue (ModHost.Api26.cs). The native side owns every rule (native/ffx-unity-core/src/save_editor/gear.rs):
// this file parses Lua arguments, queues typed edits and turns native JSON into Lua tables. Names are the game's.
using System;
using System.Collections.Generic;
using System.Globalization;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 43 (lane B499): the game's name of a gear record. Kept apart from <see cref="IModItemCheats"/> so older
    /// test fakes implementing only that keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModGearNames
    {
        /// <summary>The game's name of the gear <paramref name="record"/> (name | character &lt;&lt; 16 | kana &lt;&lt; 24)
        /// in the player's language, or empty/null when there is none (no game running, no such record): the caller
        /// falls back to the host default. The same lookup <see cref="FfxGame.WeaponName"/> makes.</summary>
        string GearName(long record);
    }

    public sealed partial class ModHost
    {
        private const string SaveGearSlotWhat = "an equipment slot 0..199";
        private const string SaveGearIndexWhat = "an ability slot 1..4";
        private const string SaveGearAbilityWhat = "an auto-ability id 0x8000..0x8fff";
        private const string SaveGearSlotsWhat = "a slot count 1..4";

        /// <summary>Adds API 43 (<c>ffxu.save.gear</c>) to an API 43+ mod's <c>ffxu.save</c> (built by
        /// <see cref="Api26"/>).</summary>
        private void Api43Save(Mod m, Table save)
        {
            save.Set("gear", DynValue.NewCallback((c, a) => SaveReadGear(m), "gear"));
        }

        /// <summary>Adds API 43 (<c>ffxu.cheats.save_set_gear_ability</c>, <c>save_clear_gear_ability</c>,
        /// <c>save_set_gear_slots</c>) to an API 43+ mod's <c>ffxu.cheats</c> (built by
        /// <see cref="Api26Cheats"/>).</summary>
        private void Api43Cheats(Mod m, Table cheats)
        {
            cheats.Set("save_set_gear_ability", DynValue.NewCallback((c, a) => SaveSetGearAbility(m, a), "save_set_gear_ability"));
            cheats.Set("save_clear_gear_ability", DynValue.NewCallback((c, a) => SaveClearGearAbility(m, a), "save_clear_gear_ability"));
            cheats.Set("save_set_gear_slots", DynValue.NewCallback((c, a) => SaveSetGearSlots(m, a), "save_set_gear_slots"));
        }

        // ---- ffxu.save.gear (API 43, read-only, nil when no game is loaded) -------------------------------------------

        /// <summary><c>ffxu.save.gear()</c>: every equipment slot in use, in the game's order, each with its
        /// <c>name_record</c> and the game's <c>name</c>, <c>owner</c>, whether it is armour, <c>equipped_by</c>
        /// (<c>nil</c> none), its ability <c>slots</c> total, how many are <c>used</c> and its four <c>abilities</c>
        /// (empty words are <c>0</c> or <c>0x00ff</c>); <c>valid_ability_ids</c>: the auto-abilities the game's
        /// customize list offers for weapons and for armour (what <c>save_set_gear_ability</c> accepts); and
        /// <c>ability_names</c>: each of those ids (worn or valid) mapped to the game's name of it — auto-ability
        /// ids are <c>0x8000</c>-based kernel text ids, which <c>ffxu.data.item_name</c> does not take.</summary>
        private DynValue SaveReadGear(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("gear", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("capacity", DynValue.NewNumber(SaveGearInt(root, "capacity")));
            tbl.Set("used", DynValue.NewNumber(SaveGearInt(root, "used")));

            var gearTbl = new Table(script);
            if (root["gear"] is JArray gear)
            {
                int n = 0;
                foreach (var row in gear)
                {
                    var r = new Table(script);
                    r.Set("slot", DynValue.NewNumber(SaveGearInt(row, "slot")));
                    r.Set("name_record", DynValue.NewNumber((long)row["name_record"]));
                    long record = (long)row["name_record"];
                    string name = _services is IModGearNames names ? names.GearName(record) : null;
                    r.Set("name", DynValue.NewString(string.IsNullOrEmpty(name)
                        ? $"equipment {SaveGearInt(row, "slot")}" : Clip(name, MaxStringLength)));
                    r.Set("owner", DynValue.NewNumber(SaveGearInt(row, "owner")));
                    r.Set("armor", DynValue.NewBoolean((bool?)row["armor"] == true));
                    r.Set("equipped_by", row["equipped_by"] is { Type: JTokenType.Integer }
                        ? DynValue.NewNumber((int)row["equipped_by"]) : DynValue.Nil);
                    r.Set("slots", DynValue.NewNumber(SaveGearInt(row, "slots")));
                    r.Set("used", DynValue.NewNumber(SaveGearInt(row, "used")));
                    var abilitiesTbl = new Table(script);
                    if (row["abilities"] is JArray abilities)
                        for (int i = 0; i < abilities.Count; i++)
                            abilitiesTbl.Set(i + 1, abilities[i].Type == JTokenType.Integer ? DynValue.NewNumber((int)abilities[i]) : DynValue.Nil);
                    r.Set("abilities", ReadOnly(m, abilitiesTbl, "ffxu.save.gear.gear[" + (n + 1) + "].abilities"));
                    gearTbl.Set(++n, ReadOnly(m, r, "ffxu.save.gear.gear[" + n + "]"));
                }
            }
            tbl.Set("gear", ReadOnly(m, gearTbl, "ffxu.save.gear.gear"));

            var validTbl = new Table(script);
            var ids = new HashSet<int>();
            if (root["valid_ability_ids"] is JObject valid)
            {
                foreach (string kind in new[] { "weapon", "armor" })
                {
                    var idsTbl = new Table(script);
                    if (valid[kind] is JArray list)
                        for (int i = 0; i < list.Count; i++)
                            if (list[i] is { Type: JTokenType.Integer })
                            {
                                idsTbl.Set(i + 1, DynValue.NewNumber((int)list[i]));
                                ids.Add((int)list[i]);
                            }
                    validTbl.Set(kind, ReadOnly(m, idsTbl, "ffxu.save.gear.valid_ability_ids." + kind));
                }
            }
            tbl.Set("valid_ability_ids", ReadOnly(m, validTbl, "ffxu.save.gear.valid_ability_ids"));

            var namesTbl = new Table(script);
            if (root["gear"] is JArray gearRows)
                foreach (var row in gearRows)
                    if (row["abilities"] is JArray abilities)
                        foreach (var ability in abilities)
                            if (ability is { Type: JTokenType.Integer }) ids.Add((int)ability);
            foreach (int id in ids)
            {
                if (id == 0 || id == 0x00ff) continue; // empty words have no name
                namesTbl.Set(id, DynValue.NewString(GearAbilityName(id)));
            }
            tbl.Set("ability_names", ReadOnly(m, namesTbl, "ffxu.save.gear.ability_names"));
            return ReadOnly(m, tbl, "ffxu.save.gear");
        }

        // ---- ffxu.cheats.save_* (API 43, cheat-gated, frame-boundary queued) ------------------------------------------

        private DynValue SaveSetGearAbility(Mod m, CallbackArguments a)
        {
            int slot = SaveWholeNumber(a, 0, 0, 199, SaveGearSlotWhat, "ffxu.cheats.save_set_gear_ability");
            int index = SaveWholeNumber(a, 1, 1, 4, SaveGearIndexWhat, "ffxu.cheats.save_set_gear_ability");
            int ability = SaveWholeNumber(a, 2, 0x8000, 0x8fff, SaveGearAbilityWhat, "ffxu.cheats.save_set_gear_ability");
            var done = OptionalCallback(a, 3, "ffxu.cheats.save_set_gear_ability");
            string what = $"set ability slot {index} of equipment {slot} to {GearAbilityName(ability)}";
            string req = new JObject
            {
                ["op"] = "set_gear_ability",
                ["slot"] = slot,
                ["index"] = index,
                ["ability"] = ability,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveClearGearAbility(Mod m, CallbackArguments a)
        {
            int slot = SaveWholeNumber(a, 0, 0, 199, SaveGearSlotWhat, "ffxu.cheats.save_clear_gear_ability");
            int index = SaveWholeNumber(a, 1, 1, 4, SaveGearIndexWhat, "ffxu.cheats.save_clear_gear_ability");
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_clear_gear_ability");
            string what = $"clear ability slot {index} of equipment {slot}";
            string req = new JObject
            {
                ["op"] = "clear_gear_ability",
                ["slot"] = slot,
                ["index"] = index,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetGearSlots(Mod m, CallbackArguments a)
        {
            int slot = SaveWholeNumber(a, 0, 0, 199, SaveGearSlotWhat, "ffxu.cheats.save_set_gear_slots");
            int slots = SaveWholeNumber(a, 1, 1, 4, SaveGearSlotsWhat, "ffxu.cheats.save_set_gear_slots");
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_gear_slots");
            string what = $"set equipment {slot} to {slots.ToString(CultureInfo.InvariantCulture)} ability slot" +
                (slots == 1 ? "" : "s");
            string req = new JObject
            {
                ["op"] = "set_gear_slots",
                ["slot"] = slot,
                ["slots"] = slots,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        /// <summary>The game's name of auto-ability <paramref name="ability"/> (a <c>0x8000</c>-based a_ability id,
        /// the same text id the customize list reads), or its id as hex when there is none.</summary>
        private string GearAbilityName(int ability)
        {
            string name = ResolveCommandName((uint)ability);
            return name.Length > 0 ? name : $"0x{ability:x4}";
        }

        /// <summary>The toast and log line of an answered API 43 edit.</summary>
        private string SaveGearSummary(JObject result)
        {
            long record = (long?)result["name_record"] ?? -1;
            int slot = (int?)result["slot"] ?? -1;
            string gear = ResolveGearName(record, slot);
            switch ((string)result["op"] ?? "")
            {
                case "set_gear_ability":
                {
                    string ability = GearAbilityName((int?)result["ability_after"] ?? 0);
                    return (bool?)result["changed"] == true ? $"{gear}: {ability} set" : $"{gear}: {ability} stays";
                }
                case "clear_gear_ability":
                {
                    int index = (int?)result["index"] ?? 0;
                    return (bool?)result["changed"] == true
                        ? $"{gear}: ability slot {index} cleared"
                        : $"{gear}: ability slot {index} empty";
                }
                case "set_gear_slots":
                {
                    int after = (int?)result["slots_after"] ?? 0;
                    string slots = $"{after.ToString(CultureInfo.InvariantCulture)} ability slot" + (after == 1 ? "" : "s");
                    return (bool?)result["changed"] == true ? $"{gear}: {slots}" : $"{gear}: stays {slots}";
                }
                default:
                    return "save updated";
            }
        }

        /// <summary>The game's name of the gear <paramref name="record"/> in the player's language (<see
        /// cref="IModGearNames"/>), or <c>equipment {slot}</c> when there is none.</summary>
        private string ResolveGearName(long record, int slot)
        {
            if (_services is IModGearNames names)
            {
                string resolved = names.GearName(record);
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return $"equipment {slot.ToString(CultureInfo.InvariantCulture)}";
        }

        private static int SaveGearInt(JToken token, string name)
        {
            var value = token[name];
            return value != null && value.Type == JTokenType.Integer ? (int)value : 0;
        }
    }
}
