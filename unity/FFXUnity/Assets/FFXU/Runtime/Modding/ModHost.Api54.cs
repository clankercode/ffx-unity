// FFXU (lane B580, endgame-battle-ui): mod API 54 — `ffxu.cheats.clear_eternal_autolife([done])`, the final
// battle's Auto-Life option. The Yu Yevon battle grants the party an eternal Auto-Life (actor byte +0x3b,
// set by the game's MsSetEternalRelife; while set, statuses-2 +0x616 bit 0x200 stays set). This cheat
// clears both on the party's actors in battle only, through ffxu_clear_party_eternal_autolife
// (native/ffx-unity-core/src/abi/actor_hsv.rs). Auto-Life from the spell, gear or an auto-ability keeps
// its bit: only the script's eternal grant goes. The bundled no-auto-life mod holds the option (off by
// default, the base game); it calls this each update while the Yu Yevon battle is up, so the clear is a
// queued no-op once nothing holds the grant — no toast, no log line per call.
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>
    /// API 54 (lane B580): clearing the battle's eternal Auto-Life grant for
    /// <c>ffxu.cheats.clear_eternal_autolife</c>. Kept apart from <see cref="IModCheats"/> so a host
    /// without it (the older tests' fakes) simply has no such cheat. Main thread only.
    /// </summary>
    public interface IModAutoLife
    {
        /// <summary>Queues clearing the party's eternal Auto-Life on the game thread at the next frame
        /// boundary. True when queued; <paramref name="error"/> says why not (no game, not in battle).</summary>
        bool ClearPartyEternalAutolife(out string error);
    }

    public sealed partial class ModHost
    {
        private void Api54Cheats(Mod m, Table cheats)
        {
            cheats.Set("clear_eternal_autolife", DynValue.NewCallback((c, a) => ClearEternalAutolife(m, a), "clear_eternal_autolife"));
        }

        /// <summary>
        /// <c>ffxu.cheats.clear_eternal_autolife([done])</c>: clears the party's eternal Auto-Life grant
        /// (the final battle's script-set <c>+0x3b</c> and its statuses-2 bit) in battle only. Returns
        /// <c>true</c> (queued) or <c>false, reason</c> under the usual cheat gate; any refusal is one log
        /// line and one toast, as for the other cheats — the bundled mod asks every update, so a queued
        /// clear stays silent (no toast, no log) and <paramref name="done"/>'s table reports only whether
        /// the game thread took it.
        /// </summary>
        private DynValue ClearEternalAutolife(Mod m, CallbackArguments a)
        {
            var done = a.Count > 0 ? a[0] : DynValue.Nil;
            if (!done.IsNil() && done.Type != DataType.Function && done.Type != DataType.ClrFunction)
                throw new ScriptRuntimeException("ffxu.cheats.clear_eternal_autolife: the argument must be a function (called with the result)");
            const string what = "clear the party's eternal Auto-Life";
            string refused = CheatGate(m);
            if (refused == null && _services is not IModAutoLife)
                refused = "clearing eternal Auto-Life is not available in this FFXU";
            bool queued = false;
            if (refused == null)
            {
                queued = ((IModAutoLife)_services).ClearPartyEternalAutolife(out string error);
                if (!queued) refused = string.IsNullOrEmpty(error) ? "the game refused" : error;
            }
            if (refused != null)
            {
                RefuseCheat(m, what, refused);
                if (!done.IsNil())
                {
                    var t = new Table(m.Script);
                    t.Set("ok", DynValue.NewBoolean(false));
                    t.Set("error", DynValue.NewString(refused));
                    m.Args1[0] = DynValue.NewTable(t);
                    PushState(m);
                    Invoke(m, done, m.Args1, EventBudgetMs, "clear_eternal_autolife callback");
                }
                return Answer(refused);
            }
            if (!done.IsNil())
            {
                var t = new Table(m.Script);
                t.Set("ok", DynValue.NewBoolean(true));
                m.Args1[0] = DynValue.NewTable(t);
                PushState(m);
                Invoke(m, done, m.Args1, EventBudgetMs, "clear_eternal_autolife callback");
            }
            return DynValue.True;
        }
    }
}
