// FFXU (lane grant-ap-spheres): mod API 16 — collapsible sections (ffxu.menu.section), inline button rows
// (ffxu.menu.row), section assignment on ffxu.menu.action, and inventory item grants (ffxu.cheats.grant_item).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>
    /// API 16: item-grant cheat operations for <c>ffxu.cheats.grant_item</c>. Kept apart from <see cref="IModCheats"/>
    /// so older test fakes implementing only <see cref="IModCheats"/> keep compiling unchanged. Main thread only.
    /// </summary>
    public interface IModItemCheats
    {
        /// <summary>Queues item grants (<paramref name="itemIds"/> in <c>0x2000..0x206f</c>, <paramref name="amounts"/>
        /// in <c>1..99</c>). Returns a ticket (&gt; 0), or 0 with <paramref name="error"/>.</summary>
        long GrantItems(uint[] itemIds, uint[] amounts, out string error);
        /// <summary>The ticket's answer: 0 pending, 1 done (<paramref name="json"/> is the native result), -1 unknown.</summary>
        int GrantItemsResult(long ticket, out string json);
        /// <summary>Display name for item <paramref name="itemId"/>, or empty/null to fall back to the host default.</summary>
        string ItemName(uint itemId);
    }

    /// <summary>One collapsible section a mod added with <c>ffxu.menu.section</c> (API 16).</summary>
    public sealed class ModMenuSection
    {
        public string Id = "", Label = "", Description = "";
        public bool Collapsed;
        /// <summary>
        /// Lane B415: the mod marked the section <c>cheats = true</c> (its rows run cheats only). While Settings ›
        /// Mods › "Allow cheat mods" is off, the loader hands the page this section locked: collapsed, greyed, and
        /// not to expand. Sections a mod leaves unmarked never lock, whatever the mod's manifest says.
        /// </summary>
        public bool RequiresCheats;
    }

    /// <summary>One inline button inside a <see cref="ModMenuAction"/> added with <c>ffxu.menu.row</c> (API 16).</summary>
    public sealed class ModMenuButton
    {
        public string Id = "", Label = "", Description = "";
        internal DynValue Fn;
    }

    public sealed partial class ModHost
    {
        /// <summary>API 16 menu organization limits.</summary>
        public const int MaxSections = 16, MaxButtonsPerRow = 8, ButtonLabelLength = 32;
        /// <summary>API 16 item-grant bounds (matching native <c>cheats.rs</c>).</summary>
        public const uint GrantItemMin = 0x2000, GrantItemMax = 0x206f, GrantItemMaxAmount = 99;
        public const int MaxGrantItems = 16;

        private static readonly Dictionary<string, uint> KnownItemNames = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
        {
            { "power_sphere", 0x2046 },
            { "power sphere", 0x2046 },
            { "mana_sphere", 0x2047 },
            { "mana sphere", 0x2047 },
            { "speed_sphere", 0x2048 },
            { "speed sphere", 0x2048 },
            { "ability_sphere", 0x2049 },
            { "ability sphere", 0x2049 },
            { "fortune_sphere", 0x204a },
            { "fortune sphere", 0x204a },
        };

        private static readonly Dictionary<uint, string> FallbackItemNames = new Dictionary<uint, string>
        {
            { 0x2046, "Power Sphere" },
            { 0x2047, "Mana Sphere" },
            { 0x2048, "Speed Sphere" },
            { 0x2049, "Ability Sphere" },
            { 0x204a, "Fortune Sphere" },
        };

        private void Api16Menu(Mod m, Table menu)
        {
            menu.Set("section", DynValue.NewCallback((c, a) => MenuSection(m, a), "section"));
            menu.Set("row", DynValue.NewCallback((c, a) => MenuRow(m, a), "row"));
        }

        private void Api16Cheats(Mod m, Table cheats)
        {
            cheats.Set("grant_item", DynValue.NewCallback((c, a) => GrantItem(m, a), "grant_item"));
        }

        // ---- ffxu.menu (API 16): sections & button rows -------------------------------------------------------------

        private DynValue MenuSection(Mod m, CallbackArguments a)
        {
            string id = a.AsType(0, "section", DataType.String).String;
            string label = a.AsType(1, "section", DataType.String).String;
            if (id.Length == 0 || id.Length > ActionIdLength)
                throw new ScriptRuntimeException($"ffxu.menu.section: the id must be 1 to {ActionIdLength} characters");
            if (label.Trim().Length == 0)
                throw new ScriptRuntimeException("ffxu.menu.section: the label is empty");
            bool collapsed = false, requiresCheats = false;
            string description = "";
            if (a.Count > 2 && !a[2].IsNil())
            {
                if (a[2].Type == DataType.String)
                {
                    description = a[2].String;
                }
                else if (a[2].Type == DataType.Table)
                {
                    var opts = a[2].Table;
                    var col = opts.Get("collapsed");
                    if (!col.IsNil())
                    {
                        if (col.Type != DataType.Boolean)
                            throw new ScriptRuntimeException("ffxu.menu.section: opts.collapsed must be a boolean");
                        collapsed = col.Boolean;
                    }
                    var desc = opts.Get("description");
                    if (!desc.IsNil())
                    {
                        if (desc.Type != DataType.String)
                            throw new ScriptRuntimeException("ffxu.menu.section: opts.description must be a string");
                        description = desc.String;
                    }
                    // lane B415: cheats = true marks a section whose rows are cheats; Esc › Mods keeps it collapsed and
                    // greyed while "Allow cheat mods" is off. An older build ignores the key (nothing locks there)
                    var ch = opts.Get("cheats");
                    if (!ch.IsNil())
                    {
                        if (ch.Type != DataType.Boolean)
                            throw new ScriptRuntimeException("ffxu.menu.section: opts.cheats must be a boolean");
                        requiresCheats = ch.Boolean;
                    }
                }
                else
                {
                    throw new ScriptRuntimeException("ffxu.menu.section: opts must be a table or description string");
                }
            }
            label = Clip(OneLine(label), ActionLabelLength);
            description = Clip(OneLine(description), ActionDescriptionLength);
            foreach (var old in m.MenuSections)
                if (old.Id == id)
                {
                    old.Label = label; old.Description = description; old.Collapsed = collapsed;
                    old.RequiresCheats = requiresCheats;
                    ActionsVersion++;
                    return DynValue.True;
                }
            if (m.MenuSections.Count >= MaxSections)
                throw new ScriptRuntimeException($"ffxu.menu.section: a mod may add {MaxSections} sections at most");
            m.MenuSections.Add(new ModMenuSection
            {
                Id = id, Label = label, Description = description, Collapsed = collapsed, RequiresCheats = requiresCheats,
            });
            ActionsVersion++;
            return DynValue.True;
        }

        private DynValue MenuRow(Mod m, CallbackArguments a)
        {
            string id = a.AsType(0, "row", DataType.String).String;
            string label = a.AsType(1, "row", DataType.String).String;
            if (a.Count < 3 || a[2].Type != DataType.Table)
                throw new ScriptRuntimeException("ffxu.menu.row: buttons must be a non-empty array table");
            if (id.Length == 0 || id.Length > ActionIdLength)
                throw new ScriptRuntimeException($"ffxu.menu.row: the id must be 1 to {ActionIdLength} characters");
            if (label.Trim().Length == 0)
                throw new ScriptRuntimeException("ffxu.menu.row: the label is empty");

            string description = "", sectionId = "";
            if (a.Count > 3 && !a[3].IsNil())
            {
                if (a[3].Type == DataType.String) description = a[3].String;
                else if (a[3].Type == DataType.Table) ReadMenuEntryOpts(a[3].Table, "ffxu.menu.row", out description, out sectionId);
                else throw new ScriptRuntimeException("ffxu.menu.row: opts must be a table or description string");
            }

            var btnTable = a[2].Table;
            int count = btnTable.Length;
            if (count < 1 || count > MaxButtonsPerRow)
                throw new ScriptRuntimeException($"ffxu.menu.row: a row must have 1 to {MaxButtonsPerRow} buttons");

            var parsed = new List<ModMenuButton>(count);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 1; i <= count; i++)
            {
                var entry = btnTable.Get(i);
                if (entry.Type != DataType.Table)
                    throw new ScriptRuntimeException($"ffxu.menu.row: button {i} must be a table");
                var t = entry.Table;
                var bIdVal = t.Get("id");
                string bId;
                if (bIdVal.IsNil()) bId = i.ToString(CultureInfo.InvariantCulture);
                else if (bIdVal.Type == DataType.String) bId = bIdVal.String;
                else throw new ScriptRuntimeException($"ffxu.menu.row: button {i} id must be a string");
                if (bId.Length == 0 || bId.Length > ActionIdLength)
                    throw new ScriptRuntimeException($"ffxu.menu.row: button {i} id must be 1 to {ActionIdLength} characters");
                if (!seenIds.Add(bId))
                    throw new ScriptRuntimeException($"ffxu.menu.row: duplicate button id '{bId}'");

                var bLabelVal = t.Get("label");
                if (bLabelVal.Type != DataType.String || bLabelVal.String.Trim().Length == 0)
                    throw new ScriptRuntimeException($"ffxu.menu.row: button {i} label must be a non-empty string");
                string bLabel = Clip(OneLine(bLabelVal.String), ButtonLabelLength);

                var bFn = t.Get("fn");
                if (bFn.Type != DataType.Function && bFn.Type != DataType.ClrFunction)
                    throw new ScriptRuntimeException($"ffxu.menu.row: button {i} fn must be a function");

                var bDescVal = t.Get("description");
                string bDesc = "";
                if (!bDescVal.IsNil())
                {
                    if (bDescVal.Type != DataType.String)
                        throw new ScriptRuntimeException($"ffxu.menu.row: button {i} description must be a string");
                    bDesc = Clip(OneLine(bDescVal.String), ActionDescriptionLength);
                }
                parsed.Add(new ModMenuButton { Id = bId, Label = bLabel, Description = bDesc, Fn = bFn });
            }

            label = Clip(OneLine(label), ActionLabelLength);
            description = Clip(OneLine(description), ActionDescriptionLength);
            foreach (var old in m.MenuActions)
                if (old.Id == id)
                {
                    old.Label = label; old.Description = description; old.SectionId = sectionId; old.Fn = null;
                    old.Buttons.Clear();
                    old.Buttons.AddRange(parsed);
                    ActionsVersion++;
                    return DynValue.True;
                }
            if (m.MenuActions.Count >= MaxActions)
                throw new ScriptRuntimeException($"ffxu.menu.row: a mod may add {MaxActions} actions at most");
            var created = new ModMenuAction { Id = id, Label = label, Description = description, SectionId = sectionId };
            created.Buttons.AddRange(parsed);
            m.MenuActions.Add(created);
            ActionsVersion++;
            return DynValue.True;
        }

        private static void ReadMenuEntryOpts(Table opts, string fnName, out string description, out string sectionId)
        {
            description = "";
            sectionId = "";
            var desc = opts.Get("description");
            if (!desc.IsNil())
            {
                if (desc.Type != DataType.String)
                    throw new ScriptRuntimeException($"{fnName}: opts.description must be a string");
                description = desc.String;
            }
            var sec = opts.Get("section");
            if (!sec.IsNil())
            {
                if (sec.Type != DataType.String)
                    throw new ScriptRuntimeException($"{fnName}: opts.section must be a string");
                if (sec.String.Length > ActionIdLength)
                    throw new ScriptRuntimeException($"{fnName}: opts.section must be at most {ActionIdLength} characters");
                sectionId = sec.String;
            }
        }

        /// <summary>
        /// Runs button <paramref name="buttonId"/> of mod <paramref name="modId"/>'s button row
        /// <paramref name="actionId"/> under the event budget. Null when it ran, else why not.
        /// </summary>
        public string RunActionButton(string modId, string actionId, string buttonId)
        {
            var m = Find(modId);
            if (m == null || !m.Running) return "the mod is not running";
            ModMenuAction action = null;
            foreach (var x in m.MenuActions) if (x.Id == actionId) { action = x; break; }
            if (action == null) return "the mod no longer has that action";
            ModMenuButton button = null;
            foreach (var b in action.Buttons) if (b.Id == buttonId) { button = b; break; }
            if (button == null) return "the mod no longer has that button";
            m.LastRefusal = null;
            PushState(m);
            Invoke(m, button.Fn, m.Args0, EventBudgetMs, $"menu action '{actionId}:{buttonId}'");
            return m.Running ? null : m.Error;
        }

        // ---- ffxu.cheats.grant_item (API 16) ------------------------------------------------------------------------

        private DynValue GrantItem(Mod m, CallbackArguments a)
        {
            ParseItemGrantArgs(a, out uint[] itemIds, out uint[] amounts, out DynValue done);
            string what = ItemGrantText(itemIds, amounts);
            string refused = CheatGate(m);
            if (refused == null && _services is not IModItemCheats) refused = CheatsMissing;
            if (refused == null)
            {
                int waiting = 0;
                foreach (var g in _grants) if (g.Mod == m) waiting++;
                if (waiting >= MaxPendingGrants) refused = $"{MaxPendingGrants} grants are already waiting for the game";
            }
            long ticket = 0;
            if (refused == null)
            {
                ticket = ((IModItemCheats)_services).GrantItems(itemIds, amounts, out string error);
                if (ticket <= 0) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                return Answer(refused);
            }
            _grants.Add(new PendingGrant { Mod = m, Ticket = ticket, Done = done.IsNil() ? null : done, IsItems = true });
            return DynValue.True;
        }

        private static void ParseItemGrantArgs(CallbackArguments a, out uint[] itemIds, out uint[] amounts, out DynValue done)
        {
            if (a.Count < 1)
                throw new ScriptRuntimeException("ffxu.cheats.grant_item: expected (item, amount[, done]) or (items, amount[, done])");
            var first = a[0];
            if (first.Type == DataType.Table)
            {
                var tbl = first.Table;
                int n = tbl.Length;
                if (n < 1 || n > MaxGrantItems)
                    throw new ScriptRuntimeException($"ffxu.cheats.grant_item: items table must contain 1 to {MaxGrantItems} entries");
                bool sharedAmount = a.Count > 1 && a[1].Type == DataType.Number;
                uint shared = sharedAmount ? ItemAmount(a[1]) : 0;
                done = sharedAmount ? (a.Count > 2 ? a[2] : DynValue.Nil) : (a.Count > 1 ? a[1] : DynValue.Nil);
                if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                    throw new ScriptRuntimeException("ffxu.cheats.grant_item: the callback must be a function");
                itemIds = new uint[n];
                amounts = new uint[n];
                for (int i = 0; i < n; i++)
                {
                    var entry = tbl.Get(i + 1);
                    if (sharedAmount)
                    {
                        itemIds[i] = ResolveItemId(entry);
                        amounts[i] = shared;
                    }
                    else
                    {
                        if (entry.Type != DataType.Table)
                            throw new ScriptRuntimeException("ffxu.cheats.grant_item: pass a shared amount or {item, amount} pairs");
                        var pair = entry.Table;
                        var idVal = !pair.Get("item").IsNil() ? pair.Get("item") : pair.Get(1);
                        var amtVal = !pair.Get("amount").IsNil() ? pair.Get("amount") : pair.Get(2);
                        itemIds[i] = ResolveItemId(idVal);
                        amounts[i] = ItemAmount(amtVal);
                    }
                }
                return;
            }
            uint id = ResolveItemId(first);
            uint amt = ItemAmount(a.Count > 1 ? a[1] : DynValue.Nil);
            done = a.Count > 2 ? a[2] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.cheats.grant_item: the third argument must be a function (called with the result)");
            itemIds = new[] { id };
            amounts = new[] { amt };
        }

        private static uint ResolveItemId(DynValue v)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (n >= GrantItemMin && n <= GrantItemMax && Math.Floor(n) == n) return (uint)n;
            }
            if (v.Type == DataType.String && KnownItemNames.TryGetValue(v.String.Trim(), out uint id)) return id;
            throw new ScriptRuntimeException($"ffxu.cheats.grant_item: item must be 0x{GrantItemMin:x4}..0x{GrantItemMax:x4} or a known sphere name");
        }

        private static uint ItemAmount(DynValue v)
        {
            if (v.Type == DataType.Number)
            {
                double n = v.Number;
                if (n >= 1 && n <= GrantItemMaxAmount && Math.Floor(n) == n) return (uint)n;
            }
            throw new ScriptRuntimeException($"ffxu.cheats.grant_item: the amount must be a whole number 1 to {GrantItemMaxAmount}");
        }

        private string ItemName(uint itemId)
        {
            if (_services is IModItemCheats cheats)
            {
                string resolved = cheats.ItemName(itemId);
                if (!string.IsNullOrEmpty(resolved)) return resolved;
            }
            return FallbackItemNames.TryGetValue(itemId, out string fallback) ? fallback : $"item 0x{itemId:x4}";
        }

        private string ItemGrantText(uint[] itemIds, uint[] amounts)
        {
            if (itemIds.Length == 1)
                return $"grant {amounts[0]} {ItemName(itemIds[0])}";
            var b = new StringBuilder("grant ");
            for (int i = 0; i < itemIds.Length; i++)
            {
                if (i > 0) b.Append(", ");
                b.Append(amounts[i]).Append(' ').Append(ItemName(itemIds[i]));
            }
            return b.ToString();
        }

        private void AnsweredItems(PendingGrant g, string json)
        {
            var m = g.Mod;
            JObject result = null;
            try { if (json != null) result = JObject.Parse(json); }
            catch (Newtonsoft.Json.JsonException) { result = null; }
            bool ok = result != null && (bool?)result["ok"] == true;
            string error = result == null ? DroppedRequest : (string)result["error"] ?? "";
            string summary = ok ? ItemsSummary(result, compact: false) : "refused: " + error;
            string toastSummary = ok ? ItemsSummary(result, compact: true) : null;
            _services.Log(m.Id, "cheat grant item: " + summary, !ok);
            AnswerToast(m, ok, toastSummary, error);
            if (g.Done == null || !m.Running) return;
            var t = new Table(m.Script);
            t.Set("ok", DynValue.NewBoolean(ok));
            if (!ok) t.Set("error", DynValue.NewString(error));
            var items = new Table(m.Script);
            if (result?["items"] is JArray rows)
            {
                int n = 0;
                foreach (var row in rows)
                {
                    var r = new Table(m.Script);
                    uint id = (uint)((int?)row["item"] ?? 0);
                    r.Set("item", DynValue.NewNumber(id));
                    r.Set("name", DynValue.NewString(ItemName(id)));
                    if (row["error"] != null) r.Set("error", DynValue.NewString((string)row["error"]));
                    foreach (var key in ItemResultKeys)
                        if (row[key] != null) r.Set(key, DynValue.NewNumber((double)row[key]));
                    items.Set(++n, DynValue.NewTable(r));
                }
            }
            t.Set("items", DynValue.NewTable(items));
            m.Args1[0] = DynValue.NewTable(t);
            PushState(m);
            Invoke(m, g.Done, m.Args1, EventBudgetMs, "grant_item callback");
        }

        private static readonly string[] ItemResultKeys = { "asked", "added", "dropped", "count_before", "count_after" };

        private string ItemsSummary(JObject result, bool compact)
        {
            var b = new StringBuilder();
            if (result["items"] is JArray rows)
            {
                bool multiCompact = compact && rows.Count > 1;
                foreach (var row in rows)
                {
                    if (b.Length > 0) b.Append(multiCompact ? ", " : "; ");
                    uint id = (uint)((int?)row["item"] ?? 0);
                    b.Append(ItemName(id));
                    if (row["error"] != null) { b.Append(": ").Append((string)row["error"]); continue; }
                    int before = (int?)row["count_before"] ?? 0;
                    int after = (int?)row["count_after"] ?? 0;
                    int added = (int?)row["added"] ?? 0;
                    int dropped = (int?)row["dropped"] ?? 0;
                    if (added == 0 && after >= (int)GrantItemMaxAmount)
                    {
                        b.Append(multiCompact ? $" {after}" : $" already at {after}");
                        continue;
                    }
                    if (multiCompact)
                    {
                        b.Append(" →").Append(after).Append(" (+").Append(added).Append(')');
                    }
                    else
                    {
                        b.Append(' ').Append(before).Append(" → ").Append(after).Append(" (+").Append(added);
                        if (dropped > 0) b.Append(", ").Append(dropped).Append(" past 99 dropped");
                        b.Append(')');
                    }
                }
            }
            return b.ToString();
        }
    }
}
