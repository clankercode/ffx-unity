// FFXU (lane B472, gray-damage-ghost): the trace behind --trace-numbers.
using UnityEngine;

namespace FFXU.Modding
{
    /// <summary>
    /// Lane B472: <c>--trace-numbers</c> writes the damage path to the player log, to find where a number came from:
    /// the game's damage numbers (<c>numbers</c>), the <c>damage</c> events they raise for the mods, the battler rows
    /// the mods see (<c>rows</c>) and every float a mod asks for (<c>float</c>). <c>bu</c> is the game update's
    /// distance from the battle's first one, <c>du</c> the game updates this frame ran. Numbers and rows are written
    /// for each of the first <see cref="BattleStartUpdates"/> updates of a battle, then every 4th while any number
    /// is on screen; <c>last</c> is the last in-battle line, written when the battle ends. Off: no string is built.
    /// </summary>
    internal static class DamageTrace
    {
        public static readonly bool On = FFXU.Runtime.GameSettings.Flag("trace-numbers");
        public const int BattleStartUpdates = 60;

        public static void Log(string line)
        {
            if (On) Debug.Log("ffx trace: " + line);
        }
    }
}
