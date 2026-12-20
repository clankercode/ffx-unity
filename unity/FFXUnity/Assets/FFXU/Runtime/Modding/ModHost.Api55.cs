// FFXU (lane B575, audit-small-fixes): mod API 55 — `ffxu.mods.enabled(id)`: whether another mod is on, as the
// player's switch says (the Mods page's). No mod could ask that before, so a bundled rule that must stand back
// while another mod runs had no way to know. The first is Smarter Autobattle's default profile: it runs from
// the Magic Urn fights (the game's own Flee) unless the Magic Urn helper mod is on, since a player who turned
// that helper on chose to fight them. (API 54 is lane B580's, endgame-battle-ui: ffxu.cheats.clear_eternal_autolife.)
using System;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    public sealed partial class ModHost
    {
        /// <summary>The longest mod id <c>ffxu.mods.enabled</c> takes: longer ones are no mod's, and are refused unread.</summary>
        private const int ModIdMax = 64;

        /// <summary>Adds API 55 (<c>ffxu.mods.enabled</c>) to an API 55+ mod's <c>ffxu</c>.</summary>
        private void Api55(Mod m, Table ffxu)
        {
            var mods = new Table(m.Script);
            mods.Set("enabled", DynValue.NewCallback((c, a) =>
            {
                string id = a.AsType(0, "enabled", DataType.String).String;
                if (id.Length == 0 || id.Length > ModIdMax)
                    throw new ScriptRuntimeException("ffxu.mods.enabled: a mod id, 1.." + ModIdMax + " characters");
                return DynValue.NewBoolean(Find(id)?.Enabled == true);
            }, "enabled"));
            ffxu.Set("mods", ReadOnly(m, mods, "ffxu.mods"));
        }
    }
}
