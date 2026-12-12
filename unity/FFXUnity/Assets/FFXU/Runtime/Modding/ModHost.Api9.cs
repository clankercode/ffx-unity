// FFXU (lane B248, thunder-plains): mod API 9, the Thunder Plains' lightning dodges.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        // ---- ffxu.state.lightning, API 9 --------------------------------------------------------------------------

        /// <summary>
        /// The counters as the game's own event scripts keep them (<see cref="ModState.LightningKnown"/> and its
        /// numbers), copied into the mod's read-only table only where a value changed: an update that changes no
        /// counter does no work.
        /// </summary>
        private void PushState9(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (!all && p.LightningKnown == s.LightningKnown && p.LightningStrikes == s.LightningStrikes
                && p.LightningDodged == s.LightningDodged && p.LightningBest == s.LightningBest && p.LightningStreak == s.LightningStreak)
                return;
            p.LightningKnown = s.LightningKnown;
            p.LightningStrikes = s.LightningStrikes;
            p.LightningDodged = s.LightningDodged;
            p.LightningBest = s.LightningBest;
            p.LightningStreak = s.LightningStreak;
            m.Lightning.Set("known", DynValue.NewBoolean(s.LightningKnown));
            m.Lightning.Set("strikes", DynValue.NewNumber(s.LightningStrikes));
            m.Lightning.Set("dodged", DynValue.NewNumber(s.LightningDodged));
            m.Lightning.Set("best", DynValue.NewNumber(s.LightningBest));
            m.Lightning.Set("streak", DynValue.NewNumber(s.LightningStreak));
        }
    }
}
