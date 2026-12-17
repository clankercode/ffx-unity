// FFXU (lane B516, magic-urn-helper): mod API 46, the Magic Urn battles' live pick and outcome.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        // ---- ffxu.state.magic_urn, API 46 ---------------------------------------------------------------

        /// <summary>
        /// The Magic Urn battles' shared pick and outcome (<see cref="ModState.MagicUrnKnown"/> and its numbers), copied
        /// into the mod's read-only table only where a value changed: an update that changes nothing does no work.
        /// </summary>
        private void PushState46(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (!all && p.MagicUrnKnown == s.MagicUrnKnown && p.MagicUrnScene == s.MagicUrnScene
                && p.MagicUrnPick == s.MagicUrnPick && p.MagicUrnOutcome == s.MagicUrnOutcome
                && p.MagicUrnHitMask == s.MagicUrnHitMask)
                return;
            p.MagicUrnKnown = s.MagicUrnKnown;
            p.MagicUrnScene = s.MagicUrnScene;
            p.MagicUrnPick = s.MagicUrnPick;
            p.MagicUrnOutcome = s.MagicUrnOutcome;
            p.MagicUrnHitMask = s.MagicUrnHitMask;
            m.MagicUrn.Set("known", DynValue.NewBoolean(s.MagicUrnKnown));
            m.MagicUrn.Set("scene", DynValue.NewNumber(s.MagicUrnScene));
            m.MagicUrn.Set("pick", DynValue.NewNumber(s.MagicUrnPick));
            m.MagicUrn.Set("outcome", DynValue.NewNumber(s.MagicUrnOutcome));
            m.MagicUrn.Set("hit_mask", DynValue.NewNumber(s.MagicUrnHitMask));
        }
    }
}
