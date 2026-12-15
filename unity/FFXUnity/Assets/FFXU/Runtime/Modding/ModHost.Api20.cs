// FFXU (lane B375, overhead-badges): mod API version 20 — shared over-head battle badge registry (ffxu.badges)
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
        public const int BadgeIdMaxLength = 48;
        private readonly ModBadgeRegistry _badges = new ModBadgeRegistry();

        /// <summary>Lane B375 (API 20): shared over-head battle badge registry (mod + built-in badges).</summary>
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

        private void Api20(Mod m, Table ffxu)
        {
            var script = m.Script;
            var badges = new Table(script);
            badges.Set("set", DynValue.NewCallback((c, a) => BadgeSetCall(m, a), "set"));
            badges.Set("remove", DynValue.NewCallback((c, a) => BadgeRemoveCall(m, a), "remove"));
            badges.Set("clear", DynValue.NewCallback((c, a) => BadgeClearCall(m, a), "clear"));
            ffxu.Set("badges", ReadOnly(m, badges, "ffxu.badges"));
        }

        private void StopApi20(Mod m)
        {
            _badges.ClearMod(m.Id);
            m.BattlerCounterTables.Clear();
        }

        private DynValue BadgeSetCall(Mod m, CallbackArguments a)
        {
            UiCall(m, "badges.set");
            if (a.Count < 3) throw new ScriptRuntimeException("ffxu.badges.set: expected (battler, id, spec)");
            int battler = ParseBadgeBattler(a[0], "ffxu.badges.set");
            string id = ValidateBadgeId(a.AsType(1, "set", DataType.String).String, "ffxu.badges.set");
            var spec = a.AsType(2, "set", DataType.Table).Table;

            bool exists = _badges.Find(m.Id, battler, id) != null;
            if (!exists)
            {
                if (_badges.CountForMod(m.Id) >= ModBadgeRegistry.MaxBadgesPerMod)
                    throw new ScriptRuntimeException($"ffxu.badges.set: at most {ModBadgeRegistry.MaxBadgesPerMod} badges per mod");
                if (_badges.CountForModOnBattler(m.Id, battler) >= ModBadgeRegistry.MaxBadgesPerModPerBattler)
                    throw new ScriptRuntimeException($"ffxu.badges.set: at most {ModBadgeRegistry.MaxBadgesPerModPerBattler} badges per battler per mod");
                if (_badges.CountModBadgesOnBattler(battler) >= ModBadgeRegistry.MaxModBadgesPerBattler)
                    throw new ScriptRuntimeException($"ffxu.badges.set: at most {ModBadgeRegistry.MaxModBadgesPerBattler} mod badges per battler");
            }

            DynValue textVal = spec.Get("text");
            if (!textVal.IsNil() && textVal.Type != DataType.String && textVal.Type != DataType.Number)
                throw new ScriptRuntimeException("ffxu.badges.set: 'text' must be a string or number");
            string text = textVal.IsNil() ? "" : Clip(textVal.ToPrintString(), BadgeTextMaxLength).Trim();

            DynValue iconVal = spec.Get("icon");
            if (!iconVal.IsNil() && iconVal.Type != DataType.String)
                throw new ScriptRuntimeException("ffxu.badges.set: 'icon' must be a string path");
            string iconRel = iconVal.IsNil() ? "" : iconVal.String;
            string iconPath = "";
            if (iconRel.Length > 0)
            {
                iconPath = ImagePath(m, iconRel, new Where("ffxu.badges.set"));
            }
            if (text.Length == 0 && iconPath.Length == 0)
                throw new ScriptRuntimeException("ffxu.badges.set: spec must specify non-empty 'text' or 'icon'");

            double rawPriority = Number(spec, "priority", 0);
            if (double.IsInfinity(rawPriority))
                throw new ScriptRuntimeException("ffxu.badges.set: 'priority' must be a finite number");
            int priority = (int)Clamp(rawPriority, -1000, 1000);
            uint color = ParseBadgeColor(spec.Get("color"), ModBadge.DefaultTextColor, "color");
            DynValue bgVal = spec.Get("bg");
            string bgKey = "bg";
            if (bgVal.IsNil()) { bgVal = spec.Get("background"); bgKey = "background"; }
            uint bgColor = ParseBadgeColor(bgVal, ModBadge.DefaultBgColor, bgKey);
            double rawHeight = Number(spec, "height", iconPath.Length > 0 && text.Length == 0 ? 24 : ModBadge.DefaultHeight);
            if (double.IsInfinity(rawHeight))
                throw new ScriptRuntimeException("ffxu.badges.set: 'height' must be a finite number");
            float height = (float)Clamp(rawHeight, 14, 36);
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
            string id = ValidateBadgeId(a.AsType(1, "remove", DataType.String).String, "ffxu.badges.remove");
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

        private static string ValidateBadgeId(string id, string fn)
        {
            if (string.IsNullOrEmpty(id) || id.Length > BadgeIdMaxLength)
                throw new ScriptRuntimeException($"{fn}: id must be 1 to {BadgeIdMaxLength} letters, digits, '_' or '-'");
            for (int i = 0; i < id.Length; i++)
            {
                char c = id[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
                if (!ok)
                    throw new ScriptRuntimeException($"{fn}: id '{id}' must contain only letters, digits, '_' or '-'");
            }
            return id;
        }

        private static uint ParseBadgeColor(DynValue v, uint fallback, string field)
        {
            if (v.IsNil()) return fallback;
            if (v.Type == DataType.Number)
            {
                if (double.IsNaN(v.Number) || double.IsInfinity(v.Number) || v.Number < 0 || v.Number > 0xFFFFFF)
                    throw new ScriptRuntimeException($"ffxu.badges.set: '{field}' number must be in 0..0xFFFFFF");
                return (uint)v.Number & 0xFFFFFFu;
            }
            if (v.Type != DataType.String)
                throw new ScriptRuntimeException($"ffxu.badges.set: '{field}' must be a color string or 0xRRGGBB number");
            string s = v.String.Trim();
            if (s.Length == 0)
                throw new ScriptRuntimeException($"ffxu.badges.set: '{field}' cannot be empty");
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
            }
            if (ModColors.TryParse(s, out uint rgba)) return rgba >> 8;
            throw new ScriptRuntimeException($"ffxu.badges.set: unknown {field} '{s}'");
        }

        private static ModShow ParseBadgeShow(Table spec, int api)
        {
            if (spec.Get("show").IsNil()) return ModShow.Battle;
            return Show(spec, api);
        }

        private static void Battler20(Table t, Table counters, in ModBattler b, in ModBattler was, bool all)
        {
            bool hasDoom = b.HasStatusMask && (b.StatusMask & (1UL << BattleStatuses.BitDoom)) != 0;
            bool hadDoom = was.HasStatusMask && (was.StatusMask & (1UL << BattleStatuses.BitDoom)) != 0;
            int dc = b.HasStatusCounters && hasDoom ? b.DoomCounter : 0;
            int wdc = was.HasStatusCounters && hadDoom ? was.DoomCounter : 0;
            if (all || dc != wdc) t.Set("doom_counter", DynValue.NewNumber(dc));
            int ds = b.HasStatusCounters && hasDoom ? b.DoomStart : 0;
            int wds = was.HasStatusCounters && hadDoom ? was.DoomStart : 0;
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
