// FFXU (lane B211, aeon-pages): mod API version 8: ffxu.menus.extra(), Triangle › Aeons, Customize and the story
// tutorial that opens them, as FFXU's pages read them (the "FXXM" v2 record), read-only.
using FFXU.Runtime.UI.FieldMenu;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        private static readonly string[] ExtraStatNames =
            { "hp", "mp", "strength", "defense", "magic", "magic_defense", "agility", "luck", "evasion", "accuracy" };

        /// <summary>Adds API 8 (<c>ffxu.menus</c>) to an API 8+ mod's sandbox before <c>ffxu</c> is locked.</summary>
        private void Api8(Mod m, Table ffxu)
        {
            var menus = new Table(m.Script);
            menus.Set("extra", DynValue.NewCallback((c, a) => ExtraMenusOf(m), "extra"));
            ffxu.Set("menus", ReadOnly(m, menus, "ffxu.menus"));
        }

        internal static string ExtraFocusName(byte focus) => focus switch
        {
            ExtraMenusState.FocusAeonCommands => "aeon_commands",
            ExtraMenusState.FocusAeonStatus => "aeon_status",
            ExtraMenusState.FocusAeonGrowth => "aeon_abilities",
            ExtraMenusState.FocusAeonStats => "aeon_attributes",
            ExtraMenusState.FocusCustomizeGear => "customize_gear",
            ExtraMenusState.FocusCustomizeList => "customize_abilities",
            ExtraMenusState.FocusAeonList => "aeon_list",
            _ => "other",
        };

        internal static string ExtraSlotName(byte slot) => slot switch
        {
            ExtraMenusState.SlotAeons => "aeons",
            ExtraMenusState.SlotCustomize => "customize",
            ExtraMenusState.SlotTutorial => "tutorial",
            _ => "other",
        };

        /// <summary>nil unless an Aeons, Customize or tutorial page is open, else a read-only table built for this call.</summary>
        private DynValue ExtraMenusOf(Mod m)
        {
            m.Budget.Charge(128);
            var s = _services.ReadExtraMenusState();
            if (s == null || !s.Open) return DynValue.Nil;
            const string what = "ffxu.menus.extra()";
            var t = new Table(m.Script);
            t.Set("slot", DynValue.NewString(ExtraSlotName(s.Slot)));
            t.Set("tutorial", DynValue.NewBoolean(s.Tutorial));
            t.Set("focus", DynValue.NewString(ExtraFocusName(s.Focus)));
            t.Set("update", DynValue.NewNumber(s.Update));
            int cursor = s.Cursor;
            if (cursor >= 0) t.Set("cursor", DynValue.NewNumber(cursor));

            if (s.Aeon != 0xff)
            {
                var a = new Table(m.Script);
                a.Set("id", DynValue.NewNumber(s.Aeon));
                if (s.AeonModel != 0) a.Set("model", DynValue.NewNumber(s.AeonModel));
                // the game refuses Abilities for Yojimbo and the Magus Sisters (their tab is greyed)
                a.Set("can_learn", DynValue.NewBoolean(!ExtraMenusState.CommandRefused(ExtraMenusState.CommandGrowth, s.Aeon)));
                a.Set("stats", ReadOnly(m, ExtraStats(m, s), what + ".aeon.stats"));
                a.Set("commands", ReadOnly(m, Ids(m, s.CommandIds, s.CommandIdCount), what + ".aeon.commands"));
                a.Set("overdrives", ReadOnly(m, Ids(m, s.OverdriveIds, s.OverdriveIdCount), what + ".aeon.overdrives"));
                t.Set("aeon", ReadOnly(m, a, what + ".aeon"));
            }
            if (s.AeonCount > 0)
            {
                var roster = new Table(m.Script);
                int n = System.Math.Min((int)s.AeonCount, s.Roster.Length);
                for (int i = 0; i < n; i++) roster.Set(i + 1, DynValue.NewNumber(s.Roster[i]));
                t.Set("roster", ReadOnly(m, roster, what + ".roster"));
            }
            t.Set("rows", ReadOnly(m, ExtraRows(m, s), what + ".rows"));
            if (s.GearValid)
            {
                var g = Gear(m, s.GearExt, what + ".piece");
                g.Set("id", DynValue.NewNumber(s.GearId));
                g.Set("kind", DynValue.NewString(s.GearKind == 0 ? "weapon" : "armor"));
                t.Set("piece", ReadOnly(m, g, what + ".piece"));
            }
            if (s.DialogPresent)
            {
                var d = new Table(m.Script);
                d.Set("choices", DynValue.NewBoolean(s.DialogChoices));
                if (s.DialogChoices) d.Set("yes", DynValue.NewBoolean(FFXU.Runtime.UI.GameYesNo.Selected(true, s.DialogCursor)));
                t.Set("dialog", ReadOnly(m, d, what + ".dialog"));
            }
            return ReadOnly(m, t, what);
        }

        private Table ExtraStats(Mod m, ExtraMenusState s)
        {
            var stats = new Table(m.Script);
            for (int k = 0; k < ExtraMenusState.Stats; k++)
            {
                var info = s.StatInfo[k];
                var e = new Table(m.Script);
                e.Set("value", DynValue.NewNumber(info.Value));
                if (info.Limit != 0) e.Set("limit", DynValue.NewNumber(info.Limit));
                // grows: the game's GrowMask (the stat the Attributes view lets the aeon raise)
                e.Set("grows", DynValue.NewBoolean((s.GrowMask & (1u << k)) != 0));
                if (info.Known)
                {
                    e.Set("item", DynValue.NewNumber(info.Item));
                    e.Set("need", DynValue.NewNumber(info.Need));
                    e.Set("rise", DynValue.NewNumber(info.Rise));
                    e.Set("owned", DynValue.NewNumber(info.Owned));
                    e.Set("enough", DynValue.NewBoolean(info.Enough));
                }
                stats.Set(ExtraStatNames[k], ReadOnly(m, e, "ffxu.menus.extra().aeon.stats." + ExtraStatNames[k]));
            }
            return stats;
        }

        private static Table Ids(Mod m, ushort[] ids, int count)
        {
            var list = new Table(m.Script);
            int n = System.Math.Min(count, ids.Length);
            for (int i = 0; i < n; i++) list.Set(i + 1, DynValue.NewNumber(ids[i]));
            return list;
        }

        private Table ExtraRows(Mod m, ExtraMenusState s)
        {
            var list = new Table(m.Script);
            int n = 0;
            for (int i = 0; i < s.RowCount; i++)
            {
                var r = s.Rows[i];
                if (r.IsGear)
                {
                    var g = Gear(m, s.RowExt[i], "ffxu.menus.extra().rows[" + (n + 1) + "]");
                    g.Set("index", DynValue.NewNumber(s.RowBase + i));
                    g.Set("id", DynValue.NewNumber(r.Id));
                    g.Set("customizable", DynValue.NewBoolean(!s.RowExt[i].CustomizeRefused));
                    list.Set(++n, ReadOnly(m, g, "ffxu.menus.extra().rows[" + n + "]"));
                    continue;
                }
                if (r.Id == 0 || r.Kind == 0) continue;
                var e = new Table(m.Script);
                e.Set("index", DynValue.NewNumber(s.RowBase + i));
                e.Set("id", DynValue.NewNumber(r.Id));
                e.Set("kind", DynValue.NewNumber(r.Kind));
                e.Set("usable", DynValue.NewBoolean(r.Kind == ExtraMenusRow.GrowLearnable || r.Kind == ExtraMenusRow.KaizouUsable));
                if (r.HasItem)
                {
                    e.Set("item", DynValue.NewNumber(r.Item));
                    e.Set("need", DynValue.NewNumber(r.Need));
                    e.Set("owned", DynValue.NewNumber(s.RowExt[i].Owned));
                }
                list.Set(++n, ReadOnly(m, e, "ffxu.menus.extra().rows[" + n + "]"));
            }
            return list;
        }

        /// <summary>A piece of gear's fields: its abilities (ids, 0-4), slots and wearer.</summary>
        private Table Gear(Mod m, ExtraMenusRowExt e, string what)
        {
            var g = new Table(m.Script);
            var abilities = new Table(m.Script);
            int n = 0;
            for (int i = 0; i < 4; i++)
            {
                ushort a = e.Ability(i);
                if (a != ExtraMenusRowExt.NoAbility && a != 0) abilities.Set(++n, DynValue.NewNumber(a));
            }
            g.Set("abilities", ReadOnly(m, abilities, what + ".abilities"));
            g.Set("slots", DynValue.NewNumber(System.Math.Max((int)e.Slots, n)));
            if (e.EquippedBy != 0xff) g.Set("worn_by", DynValue.NewNumber(e.EquippedBy));
            return g;
        }
    }
}
