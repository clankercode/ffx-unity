// FFXU (lane B328, lua-overkill): mod API version 15 — always-available (raw) and Sensor-gated overkill numbers,
// battle-wide Sensor / NO_OVERKILL flags, per-enemy scanned flag, and missing raw counterparts for gated battler fields
// (raw_mp, raw_max_mp, raw_limit, raw_limit_max).
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        // ---- API 15 State Push (gated to api >= 15; API 1..14 unchanged) --------------------------------------------

        private void PushState15(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            Flag(m, all, ref p.Sensor, s.Sensor, "sensor");
            Flag(m, all, ref p.NoOverkill, s.NoOverkill, "no_overkill");
        }

        private static void Battler15(Table t, in ModBattler b, in ModBattler was, bool all)
        {
            bool hidden = b.Enemy && !b.Revealed, wasHidden = was.Enemy && !was.Revealed;
            if (all || b.Scanned != was.Scanned)
                t.Set("scanned", b.Scanned ? DynValue.True : DynValue.False);

            // Always-available (raw) twins of gated battler numbers (ignore Sensor / limit_bar).
            if (all || b.Mp != was.Mp) t.Set("raw_mp", DynValue.NewNumber(b.Mp));
            if (all || b.MaxMp != was.MaxMp) t.Set("raw_max_mp", DynValue.NewNumber(b.MaxMp));
            if (all || b.Limit != was.Limit) t.Set("raw_limit", DynValue.NewNumber(b.Limit));
            if (all || b.LimitMax != was.LimitMax) t.Set("raw_limit_max", DynValue.NewNumber(b.LimitMax));
            if (all || b.OverkillThreshold != was.OverkillThreshold)
                t.Set("raw_overkill_threshold", DynValue.NewNumber(b.OverkillThreshold));
            if (all || b.OverkillLeft != was.OverkillLeft)
                t.Set("raw_overkill_left", DynValue.NewNumber(b.OverkillLeft));

            // Sensor-gated overkill numbers: nil for an unrevealed enemy, matching hp / max_hp / mp / max_mp.
            if (all || hidden != wasHidden || (!hidden && b.OverkillThreshold != was.OverkillThreshold))
                t.Set("overkill_threshold", hidden ? DynValue.Nil : DynValue.NewNumber(b.OverkillThreshold));
            if (all || hidden != wasHidden || (!hidden && b.OverkillLeft != was.OverkillLeft))
                t.Set("overkill_left", hidden ? DynValue.Nil : DynValue.NewNumber(b.OverkillLeft));
        }
    }
}
