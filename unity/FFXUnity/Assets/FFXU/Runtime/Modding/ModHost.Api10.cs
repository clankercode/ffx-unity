// FFXU (lane B270, ronso-hint): mod API 10, Kimahri's Ronso Rage state and per-enemy Lancet commands.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        // ---- ffxu.state.kimahri, API 10 ----------------------------------------------------------------------------

        /// <summary>
        /// Kimahri's party/battle status and learnt Ronso Rages (<see cref="ModState.KimahriJoined"/>,
        /// <see cref="ModState.KimahriInBattle"/>, <see cref="ModState.KimahriRages"/>), copied into the mod's
        /// read-only tables only where a value changed.
        /// </summary>
        private void PushState10(Mod m, bool all)
        {
            var s = _state;
            var p = m.Pushed;
            if (all || p.KimahriJoined != s.KimahriJoined)
            {
                p.KimahriJoined = s.KimahriJoined;
                m.Kimahri.Set("joined", DynValue.NewBoolean(s.KimahriJoined));
            }
            if (all || p.KimahriInBattle != s.KimahriInBattle)
            {
                p.KimahriInBattle = s.KimahriInBattle;
                m.Kimahri.Set("in_battle", DynValue.NewBoolean(s.KimahriInBattle));
            }
            bool ragesChanged = all || p.KimahriRages.Count != s.KimahriRages.Count;
            if (!ragesChanged)
            {
                for (int i = 0; i < s.KimahriRages.Count; i++)
                {
                    if (p.KimahriRages[i] != s.KimahriRages[i]) { ragesChanged = true; break; }
                }
            }
            if (!ragesChanged) return;
            for (int i = 0; i < s.KimahriRages.Count; i++)
            {
                int cmd = s.KimahriRages[i];
                if (i < p.KimahriRages.Count) p.KimahriRages[i] = cmd;
                else p.KimahriRages.Add(cmd);
                m.KimahriRages.Set(i + 1, DynValue.NewNumber(cmd));
            }
            while (p.KimahriRages.Count > s.KimahriRages.Count)
            {
                int last = p.KimahriRages.Count - 1;
                m.KimahriRages.Remove(last + 1);
                p.KimahriRages.RemoveAt(last);
            }
        }
    }
}
