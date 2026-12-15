// FFXU (lane B375, overhead-badges): mod API version 19 — shared over-head battle badge registry (ffxu.badges)
// and read-only counted-status fields on ffxu.state.battlers[i] (doom_counter, doom_start, status_counters).
using System;
using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        public const int BadgeTextMaxLength = 24;
        private readonly ModBadgeRegistry _badges = new ModBadgeRegistry();

        /// <summary>Lane B375 (API 19): shared over-head battle badge registry (mod + built-in badges).</summary>
        public ModBadgeRegistry Badges => _badges;

        private static readonly DynValue[] CountedStatusKeys = BuildCountedStatusKeys();

        private static DynValue[] BuildCountedStatusKeys()
        {
            var keys = new DynValue[BattleStatuses.Counted.Length];
            for (int i = 0; i < keys.Length; i++)
                keys[i] = DynValue.NewString(BattleStatuses.Counted[i].Id);
            return keys;
        }

        public sealed partial class Mod
        {
            internal readonly List<Table> BattlerCounterTables = new List<Table>();
        }

        private void Api19(Mod m, Table ffxu)
        {
            var script = m.Script;
            var badges = new Table(script);
            badges.Set("set", DynValue.NewCallback((c, a) => BadgeSetCall(m, a), "set"));
            badges.Set("remove", DynValue.NewCallback((c, a) => BadgeRemoveCall(m, a), "remove"));
            badges.Set("clear", DynValue.NewCallback((c, a) => BadgeClearCall(m, a), "clear"));
            ffxu.Set("badges", ReadOnly(m, badges, "ffxu.badges"));
        }

        private void StopApi19(Mod m)
        {
            _badges.ClearMod(m.Id);
            m.BattlerCounterTables.Clear();
        }

        private DynValue BadgeSetCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "badges.set");
            if (a.Count < 3) throw new ScriptRuntimeException("ffxu.badges.set: expected (battler, id, spec)");
            int battler = ParseBadgeBattler(a[0], "ffxu.badges.set");
            string id = ValidateHudId(a.AsType(1, "set", DataType.String).String, "ffxu.badges.set");
            var spec = a.AsType(2, "set", DataType.Table).Table;

            bool exists = _badges.Find(m.Id, battler, id) != null;
            if (!exists && _badges.CountForMod(m.Id) >= ModBadgeRegistry.MaxBadgesPerMod)
                throw new ScriptRuntimeException($"ffxu.badges.set: at most {ModBadgeRegistry.MaxBadgesPerMod} badges per mod");

            string text = Clip(Text(spec, "text", ""), BadgeTextMaxLength).Trim();
            string iconRel = Text(spec, "icon", "");
            string iconPath = "";
            if (iconRel.Length > 0)
            {
                iconPath = ImagePath(m, iconRel, new Where("ffxu.badges.set"));
            }
            if (text.Length == 0 && iconPath.Length == 0)
                throw new ScriptRuntimeException("ffxu.badges.set: spec must specify non-empty 'text' or 'icon'");

            int priority = (int)Clamp(Number(spec, "priority", 0), -1000, 1000);
            uint color = ParseBadgeColor(spec.Get("color"), ModBadge.DefaultTextColor);
            DynValue bgVal = spec.Get("bg");
            if (bgVal.IsNil()) bgVal = spec.Get("background");
            uint bgColor = ParseBadgeColor(bgVal, ModBadge.DefaultBgColor);
            float height = (float)Clamp(Number(spec, "height", iconPath.Length > 0 && text.Length == 0 ? 24 : ModBadge.DefaultHeight), 14, 36);
            bool defaultBare = iconPath.Length > 0 && text.Length == 0;
            bool bare = spec.Get("bare").IsNil() ? defaultBare : spec.Get("bare").CastToBool();
            ModShow show = ParseBadgeShow(spec, m.Manifest.Api);

            _badges.Set(m.Id, battler, id, text, iconPath, priority, color, bgColor, height, bare,
                pulse: false, pulseInit: 0, pulseCount: 0, show: show);
            return DynValue.True;
        }

        private DynValue BadgeRemoveCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "badges.remove");
            if (a.Count < 2) throw new ScriptRuntimeException("ffxu.badges.remove: expected (battler, id)");
            int battler = ParseBadgeBattler(a[0], "ffxu.badges.remove");
            string id = ValidateHudId(a.AsType(1, "remove", DataType.String).String, "ffxu.badges.remove");
            return DynValue.NewBoolean(_badges.Remove(m.Id, battler, id));
        }

        private DynValue BadgeClearCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "badges.clear");
            int battler = -1;
            if (a.Count > 0 && !a[0].IsNil()) battler = ParseBadgeBattler(a[0], "ffxu.badges.clear");
            return DynValue.NewNumber(_badges.ClearMod(m.Id, battler));
        }

        private static int ParseBadgeBattler(DynValue v, string fn)
        {
            if (v.Type != DataType.Number || double.IsNaN(v.Number) || double.IsInfinity(v.Number))
                throw new ScriptRuntimeException($"{fn}: battler must be an integer 0..31");
            int idx = (int)Math.Floor(v.Number);
            if (idx != v.Number || idx < 0 || idx > 31)
                throw new ScriptRuntimeException($"{fn}: battler {v.Number} out of range (0..31)");
            return idx;
        }

        private static uint ParseBadgeColor(DynValue v, uint fallback)
        {
            if (v.IsNil()) return fallback;
            if (v.Type == DataType.Number)
            {
                if (double.IsNaN(v.Number) || double.IsInfinity(v.Number) || v.Number < 0) return fallback;
                return (uint)Math.Min(0xFFFFFF, (long)v.Number) & 0xFFFFFFu;
            }
            if (v.Type != DataType.String) return fallback;
            string s = v.String.Trim();
            if (s.Length == 0) return fallback;
            if (s[0] == '#' && s.Length == 7 && uint.TryParse(s.Substring(1), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out uint hex))
                return hex & 0xFFFFFFu;
            switch (s.ToLowerInvariant())
            {
                case "gold": return 0xF3C787;
                case "teal": return 0x84C8BA;
                case "cyan": return 0x7EF7D6;
                case "crimson": case "red": return 0xFF7A88;
                case "doom": case "purple": return 0xFF7A9C;
                case "amber": case "orange": return 0xFFB86C;
                case "green": return 0x8CE69B;
                case "muted": return 0xA3ADAE;
                case "text": case "white": return 0xF4F5F9;
                default: return fallback;
            }
        }

        private static ModShow ParseBadgeShow(Table spec, int api)
        {
            if (spec.Get("show").IsNil()) return ModShow.Battle;
            return Show(spec, api);
        }

        private static void Battler19(Table t, Table counters, in ModBattler b, in ModBattler was, bool all)
        {
            bool hasDoom = b.HasStatusMask && (b.StatusMask & (1UL << BattleStatuses.BitDoom)) != 0;
            bool hadDoom = was.HasStatusMask && (was.StatusMask & (1UL << BattleStatuses.BitDoom)) != 0;
            int dc = b.HasStatusCounters && hasDoom ? b.DoomCounter : 0;
            int wdc = was.HasStatusCounters && hadDoom ? was.DoomCounter : 0;
            if (all || dc != wdc) t.Set("doom_counter", DynValue.NewNumber(dc));
            int ds = b.HasStatusCounters ? b.DoomStart : 0;
            int wds = was.HasStatusCounters ? was.DoomStart : 0;
            if (all || ds != wds) t.Set("doom_start", DynValue.NewNumber(ds));
            if (counters != null && (all || b.HasStatusCounters != was.HasStatusCounters
                || b.StatusCountersLo != was.StatusCountersLo || b.StatusCountersHi != was.StatusCountersHi))
            {
                for (int k = 0; k < BattleStatuses.Counted.Length; k++)
                {
                    byte raw = b.HasStatusCounters ? b.StatusCounter(k) : (byte)0;
                    byte prev = was.HasStatusCounters ? was.StatusCounter(k) : (byte)0;
                    bool finite = BattleStatuses.IsFiniteCounter(raw);
                    bool wasFinite = BattleStatuses.IsFiniteCounter(prev);
                    if (all || finite != wasFinite || (finite && raw != prev))
                        counters.Set(CountedStatusKeys[k], finite ? DynValue.NewNumber(raw) : DynValue.Nil);
                }
            }
        }
    }
}
