// FFXU (API 28, lane B421 mix-tracker): Rikku's Mix data, inventory, cheat-gated full recipe catalog,
// live Mix event dispatch, and draggable/scrollable rich mod window helpers.
using System;
using System.Collections.Generic;
using FFXU.Interop;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 28 (lane B421): Rikku's Mix recipe table, live item inventory counts, and localized item/command names.
    /// Kept apart from <see cref="IModServices"/> so existing test fakes compile unchanged. Main thread only.
    /// </summary>
    public interface IModMix
    {
        /// <summary>The loaded Mix pair -&gt; result table (<c>battle/kernel/prepare.bin</c>), or null when unavailable.</summary>
        MixTableData ReadMixTable();
        /// <summary>Current party item inventory counts keyed by full item ID (<c>0x2000..0x206f</c>), with a change version.</summary>
        bool ReadMixInventory(out ulong version, out IReadOnlyDictionary<int, int> counts);
        /// <summary>Localized runtime item name for <paramref name="itemId"/> (<c>0x2000..0x206f</c>).</summary>
        string ResolveMixItemName(int itemId);
        /// <summary>Localized runtime command name for <paramref name="commandId"/> (e.g. <c>0x308b..0x30ca</c>).</summary>
        string ResolveMixCommandName(int commandId);
        /// <summary>Cache version for localized names (increments when language changes).</summary>
        int MixTextVersion { get; }
    }

    /// <summary>
    /// Pure C# Mix availability and catalog evaluator (shared by API 28 Lua calls and EditMode tests).
    /// Zero game text is stored here; all names come from the caller's runtime resolver.
    /// </summary>
    public static class MixCatalog
    {
        public const int ItemIdBase = 0x2000;
        public const int MaxTopPairs = 8;

        public readonly struct Pair
        {
            public readonly int ItemA, ItemB, CountA, CountB, Stock;
            public readonly bool Available;

            public Pair(int itemA, int itemB, int countA, int countB, int stock, bool available)
            {
                ItemA = itemA; ItemB = itemB; CountA = countA; CountB = countB; Stock = stock; Available = available;
            }
        }

        public sealed class Entry
        {
            public int ResultId;
            public int TotalPairs;
            public int AvailablePairs;
            public bool Available => AvailablePairs > 0;
            public bool HasBest;
            public Pair BestPair;
            public bool HasSample;
            public Pair SamplePair;
            public readonly List<Pair> TopAvailable = new List<Pair>(MaxTopPairs);
        }

        public static int CountOf(IReadOnlyDictionary<int, int> counts, int itemId)
        {
            if (counts == null) return 0;
            return counts.TryGetValue(itemId, out int c) && c > 0 ? c : 0;
        }

        /// <summary>True when <paramref name="counts"/> has enough stock to mix <paramref name="itemA"/> and <paramref name="itemB"/>
        /// (needs 2 when both are the same item, else 1 of each).</summary>
        public static bool CanMake(int itemA, int itemB, IReadOnlyDictionary<int, int> counts) =>
            PairStock(itemA, itemB, counts) > 0;

        /// <summary>How many times <paramref name="itemA"/> + <paramref name="itemB"/> can be mixed from <paramref name="counts"/>.</summary>
        public static int PairStock(int itemA, int itemB, IReadOnlyDictionary<int, int> counts)
        {
            int ca = CountOf(counts, itemA);
            if (itemA == itemB) return ca / 2;
            int cb = CountOf(counts, itemB);
            return ca < cb ? ca : cb;
        }

        private static int CompareAvailablePairs(Pair x, Pair y)
        {
            // Highest usable stock first (keeps rare 1x items safe when an abundant pair exists),
            // then highest combined count, then lowest item IDs (common consumables first).
            int c = y.Stock.CompareTo(x.Stock);
            if (c != 0) return c;
            c = (y.CountA + y.CountB).CompareTo(x.CountA + x.CountB);
            if (c != 0) return c;
            c = x.ItemA.CompareTo(y.ItemA);
            return c != 0 ? c : x.ItemB.CompareTo(y.ItemB);
        }

        /// <summary>Groups every valid pair in <paramref name="table"/> by Mix result command ID and evaluates live availability.</summary>
        public static List<Entry> Build(MixTableData table, IReadOnlyDictionary<int, int> counts)
        {
            var result = new List<Entry>(64);
            if (table == null || table.ItemCount <= 0) return result;
            var byId = new Dictionary<int, Entry>(64);
            var availScratch = new Dictionary<int, List<Pair>>(64);
            int n = table.ItemCount;
            for (int hi = 0; hi < n; hi++)
            {
                int rowBase = hi * (hi + 1) / 2;
                int idHi = ItemIdBase | hi;
                int cntHi = CountOf(counts, idHi);
                for (int lo = 0; lo <= hi; lo++)
                {
                    int idx = rowBase + lo;
                    if ((uint)idx >= (uint)table.Results.Length) break;
                    ushort cmd = table.Results[idx];
                    if (cmd == 0) continue;
                    int idLo = ItemIdBase | lo;
                    int cntLo = lo == hi ? cntHi : CountOf(counts, idLo);
                    int stock = lo == hi ? cntLo / 2 : (cntLo < cntHi ? cntLo : cntHi);
                    bool avail = stock > 0;
                    var pair = new Pair(idLo, idHi, cntLo, cntHi, stock, avail);

                    if (!byId.TryGetValue(cmd, out var entry))
                    {
                        entry = new Entry { ResultId = cmd };
                        byId[cmd] = entry;
                        result.Add(entry);
                    }
                    entry.TotalPairs++;
                    if (!entry.HasSample) { entry.SamplePair = pair; entry.HasSample = true; }
                    if (avail)
                    {
                        entry.AvailablePairs++;
                        if (!availScratch.TryGetValue(cmd, out var list))
                        {
                            list = new List<Pair>(8);
                            availScratch[cmd] = list;
                        }
                        list.Add(pair);
                    }
                }
            }
            result.Sort((a, b) => a.ResultId.CompareTo(b.ResultId));
            for (int i = 0; i < result.Count; i++)
            {
                var entry = result[i];
                if (availScratch.TryGetValue(entry.ResultId, out var list) && list.Count > 0)
                {
                    list.Sort(CompareAvailablePairs);
                    entry.BestPair = list[0];
                    entry.HasBest = true;
                    int take = Math.Min(list.Count, MaxTopPairs);
                    for (int k = 0; k < take; k++) entry.TopAvailable.Add(list[k]);
                }
            }
            return result;
        }

        /// <summary>Lists all pairs producing <paramref name="resultId"/> (available pairs first, sorted by stock).</summary>
        public static List<Pair> PairsFor(MixTableData table, int resultId, IReadOnlyDictionary<int, int> counts)
        {
            var avail = new List<Pair>();
            var rest = new List<Pair>();
            if (table == null || table.ItemCount <= 0 || resultId <= 0) return avail;
            int n = table.ItemCount;
            for (int hi = 0; hi < n; hi++)
            {
                int rowBase = hi * (hi + 1) / 2;
                int idHi = ItemIdBase | hi;
                int cntHi = CountOf(counts, idHi);
                for (int lo = 0; lo <= hi; lo++)
                {
                    int idx = rowBase + lo;
                    if ((uint)idx >= (uint)table.Results.Length) break;
                    if (table.Results[idx] != resultId) continue;
                    int idLo = ItemIdBase | lo;
                    int cntLo = lo == hi ? cntHi : CountOf(counts, idLo);
                    int stock = lo == hi ? cntLo / 2 : (cntLo < cntHi ? cntLo : cntHi);
                    var p = new Pair(idLo, idHi, cntLo, cntHi, stock, stock > 0);
                    if (p.Available) avail.Add(p); else rest.Add(p);
                }
            }
            avail.Sort(CompareAvailablePairs);
            avail.AddRange(rest);
            return avail;
        }
    }

    public sealed partial class ModHost
    {
        public const int MaxTabs = 12, MaxCards = 128, MaxCardChips = 6;

        public sealed partial class Mod
        {
            internal ulong MixInvCachedVersion;
            internal int MixInvCachedTextVersion = -1;
            internal DynValue MixInvCached;
            internal ulong MixCatCachedVersion;
            internal int MixCatCachedTextVersion = -1;
            internal MixTableData MixCatCachedTable;
            internal DynValue MixCatCached;
            internal int MixNamesCachedTextVersion = -1; // API 53 (lane B564): the list ffxu.mix.item_names() keeps
            internal DynValue MixNamesCached;
        }

        private void Api28(Mod m, Table ffxu, Table ui)
        {
            var mix = new Table(m.Script);
            mix.Set("inventory", DynValue.NewCallback((c, a) => MixInventoryOf(m), "inventory"));
            mix.Set("item_name", DynValue.NewCallback((c, a) => MixItemNameOf(m, a), "item_name"));
            mix.Set("command_name", DynValue.NewCallback((c, a) => MixCommandNameOf(m, a), "command_name"));
            mix.Set("catalog", DynValue.NewCallback((c, a) => MixCatalogOf(m), "catalog"));
            mix.Set("pairs_for", DynValue.NewCallback((c, a) => MixPairsForOf(m, a), "pairs_for"));
            if (m.Manifest.Api >= 53) AddApi53(m, mix); // lane B564 (item_names)
            ffxu.Set("mix", ReadOnly(m, mix, "ffxu.mix"));

            ui.Set("scroll", DynValue.NewCallback((c, a) => ScrollItem(m, a), "scroll"));
        }

        private void StopApi28(Mod m)
        {
            m.MixInvCached = null;
            m.MixCatCached = null;
            m.MixCatCachedTable = null;
            m.MixInvCachedVersion = 0;
            m.MixCatCachedVersion = 0;
            m.MixInvCachedTextVersion = -1;
            m.MixCatCachedTextVersion = -1;
            m.MixNamesCached = null;
            m.MixNamesCachedTextVersion = -1;
        }

        /// <summary>Fires API 28 <c>mix_used(ev)</c> to every running API &gt;= 28 mod handling it.</summary>
        public void FireMixUsed(int itemA, int itemB, int result, int actor, string actorName, uint update, double gameTime)
        {
            int index = (int)ModEvent.MixUsed;
            var svc = _services as IModMix;
            string nameA = svc?.ResolveMixItemName(itemA) ?? "";
            string nameB = svc?.ResolveMixItemName(itemB) ?? "";
            string nameRes = svc?.ResolveMixCommandName(result) ?? "";
            string whoName = actorName ?? "";
            for (int i = 0; i < _mods.Count; i++)
            {
                var m = _mods[i];
                var list = m.Handlers[index];
                if (!m.Running || m.Manifest.Api < 28 || list == null || list.Count == 0) continue;
                PushState(m);
                var ev = new Table(m.Script);
                ev.Set("item_a", DynValue.NewNumber(itemA));
                ev.Set("item_a_name", DynValue.NewString(nameA));
                ev.Set("item_b", DynValue.NewNumber(itemB));
                ev.Set("item_b_name", DynValue.NewString(nameB));
                ev.Set("result", DynValue.NewNumber(result));
                ev.Set("result_name", DynValue.NewString(nameRes));
                ev.Set("actor", DynValue.NewNumber(actor));
                ev.Set("actor_name", DynValue.NewString(whoName));
                ev.Set("update", DynValue.NewNumber(update));
                ev.Set("game_time", DynValue.NewNumber(gameTime));
                m.Args1[0] = ReadOnly(m, ev, "mix_used");
                int n = list.Count;
                bool emptied = false; // a slot ffxu.off emptied before this dispatch (from any event's handler)
                for (int h = 0; h < n && m.Running; h++)
                    if (list[h] is { } fn) Invoke(m, fn, m.Args1, EventBudgetMs, "mix_used");
                    else emptied = true;
                DropEmptied(m, list, emptied);
            }
        }

        /// <summary>The player dropped a draggable window at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public void WindowMoved(ModWindow w, float x, float y)
        {
            if (w.Remember) RememberPlace(w.ModId, w.Id, x, y); // lane B422: where the player left it
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || w.OnMove == null) return;
            PushState(m);
            m.Args2[0] = DynValue.NewNumber(Math.Round(x));
            m.Args2[1] = DynValue.NewNumber(Math.Round(y));
            InvokeByPlayer(m, w.OnMove, m.Args2, "on_move");
        }

        /// <summary>Lane B506 (API 50): the player finished resizing a resizable window to (<paramref name="w"/>, <paramref name="h"/>).
        /// The size is kept on the window (the view re-lays it out) and remembered with its place like a drag is;
        /// the elements are the mod's own, so no Lua runs for a resize.</summary>
        public void WindowResized(ModWindow win, float w, float h)
        {
            if (win.Remember) RememberSize(win.ModId, win.Id, w, h);
            win.HasSize = true;
            win.SizeW = w;
            win.SizeH = h;
            win.LayoutDirty = true;
        }

        /// <summary>The player clicked tab <paramref name="tabId"/> on a <see cref="ModItemKind.Tabs"/> item.</summary>
        public void ClickTab(ModWindow w, int index, string tabId)
        {
            if (w.Modern) { Tab66(w, index, tabId); return; }
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || index < 0 || index >= w.Count) return;
            var item = w.Items[index];
            if (item.Kind != ModItemKind.Tabs || item.Handler == null) return;
            PlayerActs(m);
            PushState(m);
            m.Args1[0] = DynValue.NewString(tabId ?? "");
            InvokeByPlayer(m, item.Handler, m.Args1, "on_click");
        }

        /// <summary>The player clicked a <see cref="ModItemKind.Section"/> header.</summary>
        public void ToggleSection(ModWindow w, int index)
        {
            if (w.Modern) { Fold66(w, index); return; }
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || index < 0 || index >= w.Count) return;
            var item = w.Items[index];
            if (item.Kind != ModItemKind.Section || item.Disabled) return; // lane B610: a disabled one tells its mod nothing
            item.Collapsed = !item.Collapsed;
            item.Dirty = true;
            w.Dirty = true;
            if (item.Handler == null) return;
            PlayerActs(m);
            PushState(m);
            m.Args1[0] = DynValue.NewBoolean(item.Collapsed);
            InvokeByPlayer(m, item.Handler, m.Args1, "on_toggle");
        }

        /// <summary>The player clicked row <paramref name="row"/> (1-based) on a <see cref="ModItemKind.Cards"/> item.</summary>
        public void ClickCard(ModWindow w, int index, int row)
        {
            if (w.Modern) { Press66(w, index, row); return; }
            var m = Find(w.ModId);
            if (m == null || !m.Running || !m.Windows.Contains(w) || index < 0 || index >= w.Count) return;
            var item = w.Items[index];
            if (item.Kind != ModItemKind.Cards || row < 1 || row > item.Cards.Count) return;
            if (item.Selected != row) { item.Selected = row; item.Dirty = true; w.Dirty = true; }
            if (item.Handler == null) return;
            PlayerActs(m);
            PushState(m);
            m.Args1[0] = DynValue.NewNumber(row);
            InvokeByPlayer(m, item.Handler, m.Args1, "on_select");
        }

        private DynValue ScrollItem(Mod m, CallbackArguments a)
        {
            UiCall(m, "scroll");
            string windowId = a.AsType(0, "scroll", DataType.String).String;
            string itemId = a.AsType(1, "scroll", DataType.String).String;
            double delta = a.AsType(2, "scroll", DataType.Number).Number;
            if (double.IsNaN(delta) || double.IsInfinity(delta)) delta = 0;
            delta = Clamp(delta, -2000, 2000);
            var w = Find(m, windowId);
            if (w == null) return DynValue.False;
            for (int i = 0; i < w.Count; i++)
            {
                var item = w.Items[i];
                if (item.Id != itemId || item.Kind != ModItemKind.Cards) continue;
                item.ScrollDelta += (float)delta;
                item.ScrollVersion++;
                item.Dirty = true;
                w.Dirty = true;
                return DynValue.True;
            }
            return DynValue.False;
        }

        private DynValue MixInventoryOf(Mod m)
        {
            m.Budget.Charge(32);
            if (_services is not IModMix svc || !svc.ReadMixInventory(out ulong version, out var counts))
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("no game is loaded"));
            int textVer = svc.MixTextVersion;
            if (m.MixInvCached != null && m.MixInvCachedVersion == version && m.MixInvCachedTextVersion == textVer)
                return m.MixInvCached;

            m.Budget.BeginHost();
            try
            {
                var root = new Table(m.Script);
                var map = new Table(m.Script);
                var items = new Table(m.Script);
                var sorted = new List<KeyValuePair<int, int>>(counts.Count);
                foreach (var kv in counts) if (kv.Value > 0) sorted.Add(kv);
                sorted.Sort((a, b) => a.Key.CompareTo(b.Key));
                for (int i = 0; i < sorted.Count; i++)
                {
                    int id = sorted[i].Key, cnt = sorted[i].Value;
                    map.Set(id, DynValue.NewNumber(cnt));
                    var row = new Table(m.Script);
                    row.Set("id", DynValue.NewNumber(id));
                    row.Set("count", DynValue.NewNumber(cnt));
                    row.Set("name", DynValue.NewString(svc.ResolveMixItemName(id) ?? ""));
                    items.Set(i + 1, ReadOnly(m, row, "ffxu.mix.inventory().items"));
                }
                root.Set("version", DynValue.NewNumber(version));
                root.Set("counts", ReadOnly(m, map, "ffxu.mix.inventory().counts"));
                root.Set("items", ReadOnly(m, items, "ffxu.mix.inventory().items"));
                m.MixInvCached = ReadOnly(m, root, "ffxu.mix.inventory()");
                m.MixInvCachedVersion = version;
                m.MixInvCachedTextVersion = textVer;
                return m.MixInvCached;
            }
            finally { m.Budget.EndHost(); }
        }

        private static bool TryValidItemId(double n, out int id)
        {
            id = 0;
            if (double.IsNaN(n) || double.IsInfinity(n) || n < 0 || n > 0x20ff) return false;
            int raw = (int)n;
            if (raw <= 0xff || (raw >= 0x2000 && raw <= 0x20ff)) { id = raw; return true; }
            return false;
        }

        private static bool TryValidCommandId(double n, out int id)
        {
            id = 0;
            if (double.IsNaN(n) || double.IsInfinity(n) || n < 0 || n > 0xffff) return false;
            id = (int)n;
            return true;
        }

        private DynValue MixItemNameOf(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            double n = a.AsType(0, "item_name", DataType.Number).Number;
            if (!TryValidItemId(n, out int id) || _services is not IModMix svc) return DynValue.NewString("");
            return DynValue.NewString(svc.ResolveMixItemName(id) ?? "");
        }

        private DynValue MixCommandNameOf(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(4);
            double n = a.AsType(0, "command_name", DataType.Number).Number;
            if (!TryValidCommandId(n, out int id) || _services is not IModMix svc) return DynValue.NewString("");
            return DynValue.NewString(svc.ResolveMixCommandName(id) ?? "");
        }

        private DynValue PairToLua(Mod m, IModMix svc, in MixCatalog.Pair p, string what)
        {
            string aName = svc.ResolveMixItemName(p.ItemA) ?? "";
            string bName = svc.ResolveMixItemName(p.ItemB) ?? "";
            var t = new Table(m.Script);
            t.Set("a", DynValue.NewNumber(p.ItemA));
            t.Set("a_name", DynValue.NewString(aName));
            t.Set("a_count", DynValue.NewNumber(p.CountA));
            t.Set("a_label", DynValue.NewString($"{aName} ×{p.CountA}"));
            t.Set("b", DynValue.NewNumber(p.ItemB));
            t.Set("b_name", DynValue.NewString(bName));
            t.Set("b_count", DynValue.NewNumber(p.CountB));
            t.Set("b_label", DynValue.NewString($"{bName} ×{p.CountB}"));
            t.Set("available", DynValue.NewBoolean(p.Available));
            return ReadOnly(m, t, what);
        }

        private DynValue MixCatalogOf(Mod m)
        {
            m.Budget.Charge(64);
            string refused = CheatGate(m);
            if (refused != null)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(refused));
            if (_services is not IModMix svc)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("mix data is not available"));
            var table = svc.ReadMixTable();
            if (table == null)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("mix table is not loaded"));
            ulong version = 0;
            IReadOnlyDictionary<int, int> counts = null;
            svc.ReadMixInventory(out version, out counts);
            int textVer = svc.MixTextVersion;
            if (m.MixCatCached != null && m.MixCatCachedVersion == version
                && m.MixCatCachedTextVersion == textVer && ReferenceEquals(m.MixCatCachedTable, table))
                return m.MixCatCached;

            m.Budget.BeginHost();
            try
            {
                var entries = MixCatalog.Build(table, counts);
                var names = new string[entries.Count];
                var order = new int[entries.Count];
                for (int i = 0; i < entries.Count; i++)
                {
                    names[i] = svc.ResolveMixCommandName(entries[i].ResultId) ?? "";
                    order[i] = i;
                }
                Array.Sort(order, (ia, ib) =>
                {
                    int c = string.CompareOrdinal(names[ia], names[ib]);
                    return c != 0 ? c : entries[ia].ResultId.CompareTo(entries[ib].ResultId);
                });
                var arr = new Table(m.Script);
                for (int i = 0; i < order.Length; i++)
                {
                    int idx = order[i];
                    var e = entries[idx];
                    var row = new Table(m.Script);
                    row.Set("result", DynValue.NewNumber(e.ResultId));
                    row.Set("name", DynValue.NewString(names[idx]));
                    row.Set("available", DynValue.NewBoolean(e.Available));
                    row.Set("pair_count", DynValue.NewNumber(e.TotalPairs));
                    row.Set("available_count", DynValue.NewNumber(e.AvailablePairs));
                    if (e.HasBest) row.Set("best_pair", PairToLua(m, svc, e.BestPair, "ffxu.mix.catalog().best_pair"));
                    if (e.HasSample) row.Set("sample_pair", PairToLua(m, svc, e.SamplePair, "ffxu.mix.catalog().sample_pair"));
                    arr.Set(i + 1, ReadOnly(m, row, "ffxu.mix.catalog()"));
                }
                m.MixCatCached = ReadOnly(m, arr, "ffxu.mix.catalog()");
                m.MixCatCachedVersion = version;
                m.MixCatCachedTextVersion = textVer;
                m.MixCatCachedTable = table;
                return m.MixCatCached;
            }
            finally { m.Budget.EndHost(); }
        }

        private DynValue MixPairsForOf(Mod m, CallbackArguments a)
        {
            m.Budget.Charge(64);
            string refused = CheatGate(m);
            if (refused != null)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(refused));
            double rawId = a.AsType(0, "pairs_for", DataType.Number).Number;
            if (_services is not IModMix svc)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("mix data is not available"));
            var table = svc.ReadMixTable();
            if (table == null)
                return DynValue.NewTuple(DynValue.Nil, DynValue.NewString("mix table is not loaded"));
            if (!TryValidCommandId(rawId, out int resultId) || resultId <= 0)
                return ReadOnly(m, new Table(m.Script), "ffxu.mix.pairs_for()");
            svc.ReadMixInventory(out _, out var counts);

            m.Budget.BeginHost();
            try
            {
                var pairs = MixCatalog.PairsFor(table, resultId, counts);
                var arr = new Table(m.Script);
                int limit = Math.Min(pairs.Count, 256);
                for (int i = 0; i < limit; i++)
                    arr.Set(i + 1, PairToLua(m, svc, pairs[i], "ffxu.mix.pairs_for()"));
                return ReadOnly(m, arr, "ffxu.mix.pairs_for()");
            }
            finally { m.Budget.EndHost(); }
        }

        // ---- API 28 rich item parsers (called from ModHost.Api2.ReadItem) ----

        private bool ReadTabsItem(Mod m, ModItem item, Table t, Where where) => ReadTabs(m, item, t.Get(2), where);

        /// <summary>A tabs item's tabs: its second value, or what <c>ffxu.ui.set</c> gives it (lane B610).</summary>
        private bool ReadTabs(Mod m, ModItem item, DynValue tabsVal, Where where)
        {
            if (tabsVal.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: tabs requires a table of tab definitions");
            int n = Math.Min(tabsVal.Table.Length, MaxTabs);
            m.Budget.Charge(n * 8L);
            m.Budget.BeginHost();
            try
            {
                bool changed = n != item.Tabs.Count | LeftOut(ref item.Cut, tabsVal.Table.Length - n);
                for (int i = 0; i < n; i++)
                {
                    var entryVal = tabsVal.Table.Get(i + 1);
                    if (entryVal.Type != DataType.Table)
                        throw new ScriptRuntimeException($"{where.Format()}: tab {i + 1} must be a table");
                    var et = entryVal.Table;
                    var tab = new ModTabEntry
                    {
                        Id = Clip(Text(et, "id", (i + 1).ToString()), 32),
                        Label = Clip(Text(et, "label", ""), 40),
                        Active = et.Get("active").CastToBool(),
                        Disabled = et.Get("disabled").CastToBool(),
                        Color = Color(et, "color", where),
                    };
                    if (i < item.Tabs.Count)
                    {
                        if (!item.Tabs[i].SameAs(tab)) { item.Tabs[i] = tab; changed = true; }
                    }
                    else { item.Tabs.Add(tab); changed = true; }
                }
                if (item.Tabs.Count > n) { item.Tabs.RemoveRange(n, item.Tabs.Count - n); changed = true; }
                return changed;
            }
            finally { m.Budget.EndHost(); }
        }

        private bool ReadCardsItem(Mod m, ModItem item, Table t, Where where)
        {
            bool changed = ReadCards(m, item, t.Get(2), where);
            int mh = (int)Clamp(Number(t, "max_height", 0), 0, 900);
            if (mh != item.MaxHeight) { item.MaxHeight = mh; changed = true; }
            int sel = (int)Clamp(Number(t, "selected", 0), 0, MaxCards);
            if (sel != item.Selected) { item.Selected = sel; changed = true; }
            return changed;
        }

        /// <summary>A cards item's rows: its second value, or what <c>ffxu.ui.set</c> gives it (lane B610).</summary>
        private bool ReadCards(Mod m, ModItem item, DynValue rowsVal, Where where)
        {
            if (rowsVal.Type != DataType.Table)
                throw new ScriptRuntimeException($"{where.Format()}: cards requires a table of card rows");
            int n = Math.Min(rowsVal.Table.Length, MaxCards);
            m.Budget.Charge(n * 8L);
            m.Budget.BeginHost();
            try
            {
                bool changed = n != item.Cards.Count | LeftOut(ref item.Cut, rowsVal.Table.Length - n);
                for (int i = 0; i < n; i++)
                {
                    var rowVal = rowsVal.Table.Get(i + 1);
                    if (rowVal.Type != DataType.Table)
                        throw new ScriptRuntimeException($"{where.Format()}: card {i + 1} must be a table");
                    var rt = rowVal.Table;
                    while (item.Cards.Count <= i) item.Cards.Add(new ModCardRow());
                    var row = item.Cards[i];
                    string badge = Clip(Text(rt, "badge", ""), 8);
                    uint badgeCol = Color(rt, "badge_color", where);
                    uint badgeTxtCol = Color(rt, "badge_text_color", where);
                    string title = Clip(Text(rt, "title", ""), ItemTextLength);
                    string mark = Clip(Text(rt, "mark", ""), 24);
                    uint markCol = Color(rt, "mark_color", where);
                    string sub = Clip(Text(rt, "sub", ""), ItemTextLength);
                    bool muted = rt.Get("muted").CastToBool();
                    bool hl = rt.Get("highlight").CastToBool();
                    if (row.Badge != badge || row.BadgeColor != badgeCol || row.BadgeTextColor != badgeTxtCol
                        || row.Title != title || row.Mark != mark || row.MarkColor != markCol
                        || row.Sub != sub || row.Muted != muted || row.Highlight != hl)
                    {
                        row.Badge = badge; row.BadgeColor = badgeCol; row.BadgeTextColor = badgeTxtCol;
                        row.Title = title; row.Mark = mark; row.MarkColor = markCol;
                        row.Sub = sub; row.Muted = muted; row.Highlight = hl;
                        changed = true;
                    }
                    var chipsVal = rt.Get("chips");
                    int cn = chipsVal.Type == DataType.Table ? Math.Min(chipsVal.Table.Length, MaxCardChips) : 0;
                    if (cn != row.Chips.Count) changed = true;
                    changed |= LeftOut(ref row.CutChips, chipsVal.Type == DataType.Table ? chipsVal.Table.Length - cn : 0);
                    for (int c = 0; c < cn; c++)
                    {
                        var cv = chipsVal.Table.Get(c + 1);
                        ModCardChip chip;
                        if (cv.Type == DataType.Table)
                        {
                            chip = new ModCardChip
                            {
                                Text = Clip(Text(cv.Table, "text", ""), 48),
                                Color = Color(cv.Table, "color", where),
                                Muted = cv.Table.Get("muted").CastToBool(),
                            };
                        }
                        else
                        {
                            chip = new ModCardChip { Text = Clip(cv.ToPrintString(), 48) };
                        }
                        if (c < row.Chips.Count)
                        {
                            if (!row.Chips[c].SameAs(chip)) { row.Chips[c] = chip; changed = true; }
                        }
                        else { row.Chips.Add(chip); changed = true; }
                    }
                    if (row.Chips.Count > cn) { row.Chips.RemoveRange(cn, row.Chips.Count - cn); changed = true; }
                }
                if (item.Cards.Count > n) { item.Cards.RemoveRange(n, item.Cards.Count - n); changed = true; }
                return changed;
            }
            finally { m.Budget.EndHost(); }
        }
    }
}
