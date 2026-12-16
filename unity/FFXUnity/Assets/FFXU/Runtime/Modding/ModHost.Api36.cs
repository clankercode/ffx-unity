// FFXU (lane B457, save-editor-4): mod API 36 — the save block's items, key items and Al Bhed Primers: read-only
// lists in ffxu.save (items, key_items, primers), cheat-gated edits in ffxu.cheats (save_set_item_count,
// save_set_key_item, save_set_primer) through API 26's queue (ModHost.Api26.cs), and the game's key item names in
// ffxu.data.key_item_name. The native side owns every rule (native/ffx-unity-core/src/save_editor/items.rs):
// this file parses Lua arguments, queues typed edits and turns native JSON into Lua tables.
using System;
using System.Globalization;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private const int SaveItemFirst = 0x2000, SaveItemLast = 0x206f, SaveItemCountMax = 99;
        private const int SaveKeyItemFirst = 0xa000, SaveKeyItemLast = 0xa07f;
        private const int SavePrimerFirst = 1, SavePrimerLast = 26;

        /// <summary>Native refusal of <c>save_set_item_count</c> when the bag is full and lacks the item.</summary>
        public const string SaveItemsFull = "the inventory is full";

        /// <summary>Native refusal of <c>save_set_key_item</c>: releasing a key item a shipped script asks for needs
        /// a second press (<c>confirm = true</c>).</summary>
        public const string SaveKeyItemConfirm = "a key item the game checks for: press again to confirm";

        private static readonly string[] SavePrimerNumerals =
        {
            "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV", "XVI", "XVII",
            "XVIII", "XIX", "XX", "XXI", "XXII", "XXIII", "XXIV", "XXV", "XXVI",
        };

        /// <summary>Adds API 36 (<c>ffxu.save.items</c>, <c>key_items</c>, <c>primers</c>) to an API 36+ mod's
        /// <c>ffxu.save</c> (built by <see cref="Api26"/>).</summary>
        private void Api36Save(Mod m, Table save)
        {
            save.Set("items", DynValue.NewCallback((c, a) => SaveReadItems(m), "items"));
            save.Set("key_items", DynValue.NewCallback((c, a) => SaveReadKeyItems(m), "key_items"));
            save.Set("primers", DynValue.NewCallback((c, a) => SaveReadPrimers(m), "primers"));
        }

        /// <summary>Adds API 36 (<c>ffxu.cheats.save_set_item_count</c>, <c>save_set_key_item</c>,
        /// <c>save_set_primer</c>) to an API 36+ mod's <c>ffxu.cheats</c> (built by <see cref="Api26Cheats"/>).</summary>
        private void Api36Cheats(Mod m, Table cheats)
        {
            cheats.Set("save_set_item_count", DynValue.NewCallback((c, a) => SaveSetItemCount(m, a), "save_set_item_count"));
            cheats.Set("save_set_key_item", DynValue.NewCallback((c, a) => SaveSetKeyItem(m, a), "save_set_key_item"));
            cheats.Set("save_set_primer", DynValue.NewCallback((c, a) => SaveSetPrimer(m, a), "save_set_primer"));
        }

        // ---- ffxu.save (API 36, read-only, nil when no game is loaded) ----------------------------------------------

        private DynValue SaveReadItems(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("items", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("capacity", DynValue.NewNumber(Int(root, "capacity")));
            tbl.Set("used", DynValue.NewNumber(Int(root, "used")));
            tbl.Set("free", DynValue.NewNumber(Int(root, "free")));
            tbl.Set("first_free", root["first_free"] != null && root["first_free"].Type == JTokenType.Integer
                ? DynValue.NewNumber((int)root["first_free"]) : DynValue.Nil);

            var heldTbl = new Table(script);
            if (root["held"] is JArray held)
            {
                int n = 0;
                foreach (var row in held)
                {
                    var r = new Table(script);
                    r.Set("slot", DynValue.NewNumber(Int(row, "slot")));
                    r.Set("item", DynValue.NewNumber(Int(row, "item")));
                    r.Set("count", DynValue.NewNumber(Int(row, "count")));
                    heldTbl.Set(++n, ReadOnly(m, r, "ffxu.save.items.held[" + n + "]"));
                }
            }
            tbl.Set("held", ReadOnly(m, heldTbl, "ffxu.save.items.held"));

            var idsTbl = new Table(script);
            if (root["ids"] is JArray ids)
            {
                for (int i = 0; i < ids.Count; i++)
                    idsTbl.Set(i + 1, ids[i].Type == JTokenType.Integer ? DynValue.NewNumber((int)ids[i]) : DynValue.Nil);
            }
            tbl.Set("ids", ReadOnly(m, idsTbl, "ffxu.save.items.ids"));
            return ReadOnly(m, tbl, "ffxu.save.items");
        }

        private DynValue SaveReadKeyItems(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("key_items", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("total", DynValue.NewNumber(Int(root, "total")));
            tbl.Set("held", DynValue.NewNumber(Int(root, "held")));

            var itemsTbl = new Table(script);
            if (root["items"] is JArray items)
            {
                int n = 0;
                foreach (var row in items)
                {
                    var r = new Table(script);
                    r.Set("id", DynValue.NewNumber(Int(row, "id")));
                    r.Set("held", DynValue.NewBoolean(Flag(row, "held")));
                    r.Set("story", DynValue.NewBoolean(Flag(row, "story")));
                    itemsTbl.Set(++n, ReadOnly(m, r, "ffxu.save.key_items.items[" + n + "]"));
                }
            }
            tbl.Set("items", ReadOnly(m, itemsTbl, "ffxu.save.key_items.items"));
            return ReadOnly(m, tbl, "ffxu.save.key_items");
        }

        private DynValue SaveReadPrimers(Mod m)
        {
            if (_services is not IModSaveEditor svc || !svc.SaveEditorState("primers", out string json) || string.IsNullOrEmpty(json))
                return DynValue.Nil;
            JObject root;
            try { root = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { return DynValue.Nil; }

            var script = m.Script;
            var tbl = new Table(script);
            tbl.Set("known_mask", DynValue.NewNumber(Int(root, "known_mask")));
            tbl.Set("known_count", DynValue.NewNumber(Int(root, "known_count")));
            tbl.Set("counter", DynValue.NewNumber(Int(root, "counter")));

            var listTbl = new Table(script);
            if (root["primers"] is JArray list)
            {
                int n = 0;
                foreach (var row in list)
                {
                    var r = new Table(script);
                    r.Set("n", DynValue.NewNumber(Int(row, "n")));
                    r.Set("item", DynValue.NewNumber(Int(row, "item")));
                    r.Set("known", DynValue.NewBoolean(Flag(row, "known")));
                    r.Set("held", DynValue.NewBoolean(Flag(row, "held")));
                    listTbl.Set(++n, ReadOnly(m, r, "ffxu.save.primers.primers[" + n + "]"));
                }
            }
            tbl.Set("primers", ReadOnly(m, listTbl, "ffxu.save.primers.primers"));
            return ReadOnly(m, tbl, "ffxu.save.primers");
        }

        private static double Int(JToken token, string name)
        {
            var value = token[name];
            return value != null && value.Type == JTokenType.Integer ? (int)value : 0;
        }

        private static bool Flag(JToken token, string name) => token[name]?.Type == JTokenType.Boolean && (bool)token[name];

        // ---- ffxu.cheats.save_* (API 36, cheat-gated, frame-boundary queued) ----------------------------------------

        private DynValue SaveSetItemCount(Mod m, CallbackArguments a)
        {
            int item = SaveWholeNumber(a, 0, SaveItemFirst, SaveItemLast, "an item id (0x2000..0x206f)", "ffxu.cheats.save_set_item_count");
            int count = SaveWholeNumber(a, 1, 0, SaveItemCountMax, "a whole number 0..99 (count)", "ffxu.cheats.save_set_item_count");
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_item_count");
            string name = ItemName((uint)item);
            string what = $"set {name} count to {count.ToString(CultureInfo.InvariantCulture)}";
            string req = new JObject
            {
                ["op"] = "set_item_count",
                ["item"] = item,
                ["count"] = count,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetKeyItem(Mod m, CallbackArguments a)
        {
            int item = SaveWholeNumber(a, 0, SaveKeyItemFirst, SaveKeyItemLast, "a key item id (0xa000 on)", "ffxu.cheats.save_set_key_item");
            if (a.Count < 2 || a[1].Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_key_item: second argument must be a boolean (held)");
            bool held = a[1].Boolean;
            // (item, held, done) and (item, held, confirm, done) are both accepted.
            var third = a.Count > 2 ? a[2] : DynValue.Nil;
            bool confirm = third.Type == DataType.Boolean && third.Boolean;
            var done = OptionalCallback(a, third.Type == DataType.Boolean ? 3 : 2, "ffxu.cheats.save_set_key_item");
            string name = KeyItemName((uint)item);
            string what = held ? $"hold key item {name}" : $"release key item {name}";
            string req = new JObject
            {
                ["op"] = "set_key_item",
                ["item"] = item,
                ["held"] = held,
                ["confirm"] = confirm,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private DynValue SaveSetPrimer(Mod m, CallbackArguments a)
        {
            int n = SaveWholeNumber(a, 0, SavePrimerFirst, SavePrimerLast, "a primer number 1..26", "ffxu.cheats.save_set_primer");
            if (a.Count < 2 || a[1].Type != DataType.Boolean)
                throw new ScriptRuntimeException("ffxu.cheats.save_set_primer: second argument must be a boolean (known)");
            bool known = a[1].Boolean;
            var done = OptionalCallback(a, 2, "ffxu.cheats.save_set_primer");
            string what = known ? $"learn Al Bhed Primer {SavePrimerNumerals[n - 1]}" : $"forget Al Bhed Primer {SavePrimerNumerals[n - 1]}";
            string req = new JObject
            {
                ["op"] = "set_primer",
                ["n"] = n,
                ["known"] = known,
            }.ToString(Newtonsoft.Json.Formatting.None);
            return QueueSaveEdit(m, req, what, done);
        }

        private static int SaveWholeNumber(CallbackArguments a, int index, int min, int max, string what, string fn)
        {
            var v = a.Count > index ? a[index] : DynValue.Nil;
            if (v.Type != DataType.Number || Math.Floor(v.Number) != v.Number || v.Number < min || v.Number > max)
                throw new ScriptRuntimeException($"{fn}: argument {index + 1} must be {what}");
            return (int)v.Number;
        }

        /// <summary>The toast and log line of an answered API 36 edit.</summary>
        private string SaveListsSummary(JObject result)
        {
            switch ((string)result["op"] ?? "")
            {
                case "set_item_count":
                {
                    string name = ItemName((uint)((int?)result["item"] ?? 0));
                    int before = (int?)result["count_before"] ?? 0;
                    int after = (int?)result["count_after"] ?? 0;
                    if ((bool?)result["added"] == true) return $"{name} ×{after} added";
                    if ((bool?)result["removed"] == true) return $"{name} removed";
                    return (bool?)result["changed"] == true ? $"{name} ×{before} → ×{after}" : $"{name} stays ×{after}";
                }
                case "set_key_item":
                {
                    string name = KeyItemName((uint)((int?)result["item"] ?? 0));
                    return (bool?)result["held_after"] == true ? $"{name} held" : $"{name} released";
                }
                case "set_primer":
                {
                    int n = (int?)result["n"] ?? 0;
                    string numeral = n >= 1 && n <= SavePrimerNumerals.Length
                        ? SavePrimerNumerals[n - 1] : n.ToString(CultureInfo.InvariantCulture);
                    return (bool?)result["known_after"] == true ? $"Primer {numeral} learned" : $"Primer {numeral} forgotten";
                }
                default:
                    return "save updated";
            }
        }

        /// <summary>The game's name of key item <paramref name="id"/> in the player's language (blank catalogue
        /// records have none): the same lookup <c>ffxu.data.key_item_name</c> makes.</summary>
        private string KeyItemName(uint id)
        {
            if (_services is IModItemCheats cheats)
            {
                string resolved = cheats.ItemName(id);
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return $"key item 0x{id:x4}";
        }

        // ---- ffxu.data.key_item_name (API 36, read-only, not cheat-gated) -------------------------------------------

        /// <summary>Adds API 36 (<c>ffxu.data.key_item_name</c>) to an API 36+ mod's <c>ffxu.data</c> (built by
        /// <see cref="Api3"/>).</summary>
        private void Api36Data(Mod m, Table data)
        {
            data.Set("key_item_name", DynValue.NewCallback((c, a) => DataKeyItemName(m, a), "key_item_name"));
        }

        /// <summary><c>ffxu.data.key_item_name(id)</c>: the game's name of key item <paramref name="id"/>
        /// (<c>0xa000</c> + the kernel key item table index) in the player's language; or <c>nil, reason</c> while no
        /// game is loaded, for an id outside the key items, or for a blank catalogue record. Reads the game's text,
        /// nothing of the save.</summary>
        private DynValue DataKeyItemName(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(ItemNameReadSteps);
            var v = a[0];
            if (v.Type != DataType.Number || Math.Floor(v.Number) != v.Number || v.Number < SaveKeyItemFirst || v.Number > SaveKeyItemLast)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString($"key item must be 0x{SaveKeyItemFirst:x4}..0x{SaveKeyItemLast:x4}"));
            uint id = (uint)v.Number;
            string name = _services is IModItemCheats cheats ? cheats.ItemName(id) : null;
            if (string.IsNullOrEmpty(name))
                return DynValue.NewTuple(DynValue.Nil,
                    DynValue.NewString($"no name for key item 0x{id:x4}: no game is loaded, or it has no such key item"));
            return DynValue.NewString(Clip(name, MaxStringLength));
        }
    }
}
