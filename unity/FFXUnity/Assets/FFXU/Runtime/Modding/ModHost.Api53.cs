// FFXU (lane B564, autorun-item-stop): mod API 53 — `ffxu.mix.item_names()`: every named item of the game's
// item table (0x2000..0x206f), sorted for a picker: by the name in lower case, then by id. One call where a
// mod would read `ffxu.mix.item_name` once per item. That loop was the bundled Auto-run Until picker's first
// draw: 112 reads inside one 4 ms event call, each charging the mod for the host's work behind its name, and
// on a loaded box the call ran past its budget — which stops the whole mod. Here the names are read and
// sorted on FFXU's own time (ModBudget's host credit, lane B396) and the list is kept per language.
using System;
using System.Collections.Generic;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The game's item table as <c>ffxu.mix</c> names its items: <see cref="MixCatalog.ItemIdBase"/> to 0x206f.</summary>
        public const int MixItemLast = 0x206f;

        /// <summary>Adds API 53 (<c>ffxu.mix.item_names</c>) to an API 53+ mod's <c>ffxu.mix</c> (built by <see cref="Api28"/>).</summary>
        private void AddApi53(Mod m, Table mix)
        {
            mix.Set("item_names", DynValue.NewCallback((c, a) => MixItemNamesOf(m), "item_names"));
        }

        /// <summary><c>ffxu.mix.item_names()</c>: a read-only array of <c>{ id, name, lower }</c>, every named item of the
        /// game's item table by name (lower case, then id); empty with no game loaded. One call costs the mod a small
        /// charge: the names are read, sorted and wrapped on FFXU's own time (<see cref="ModBudget.BeginHost"/>), and
        /// the list is the same Lua table until the game's language changes. An empty list is not kept: it is read
        /// again next time.</summary>
        private DynValue MixItemNamesOf(Mod m)
        {
            m.Budget.Charge(32);
            var svc = _services as IModMix;
            int textVer = svc != null ? svc.MixTextVersion : 0;
            if (m.MixNamesCached != null && m.MixNamesCachedTextVersion == textVer) return m.MixNamesCached;
            m.Budget.BeginHost();
            try
            {
                var rows = new List<MixNameRow>(MixItemLast - MixCatalog.ItemIdBase + 1);
                if (svc != null)
                    for (int id = MixCatalog.ItemIdBase; id <= MixItemLast; id++)
                    {
                        string name = svc.ResolveMixItemName(id);
                        if (string.IsNullOrEmpty(name)) continue;
                        rows.Add(new MixNameRow { Id = id, Name = name, Lower = name.ToLowerInvariant() });
                    }
                rows.Sort(CompareMixNames);

                var list = new Table(m.Script);
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = new Table(m.Script);
                    row.Set("id", DynValue.NewNumber(rows[i].Id));
                    row.Set("name", DynValue.NewString(rows[i].Name));
                    row.Set("lower", DynValue.NewString(rows[i].Lower));
                    list.Set(i + 1, ReadOnly(m, row, "ffxu.mix.item_names()[" + (i + 1) + "]"));
                }
                DynValue result = ReadOnly(m, list, "ffxu.mix.item_names()");
                // An empty list (no game loaded yet) is not kept: it is read again next time.
                if (rows.Count > 0)
                {
                    m.MixNamesCached = result;
                    m.MixNamesCachedTextVersion = textVer;
                }
                return result;
            }
            finally { m.Budget.EndHost(); }
        }

        private struct MixNameRow { public int Id; public string Name, Lower; }

        private static int CompareMixNames(MixNameRow a, MixNameRow b)
        {
            int c = string.CompareOrdinal(a.Lower, b.Lower);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        }
    }
}
