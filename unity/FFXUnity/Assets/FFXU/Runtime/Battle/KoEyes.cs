// FFXU (lane B462, underwater-fixes): which drawn characters are knocked out, for their closed eyes.
#nullable enable
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B462: the party members the game counts out in battle, by the actor slot they are drawn in (the eye rules:
    /// <see cref="Looks.ModelDetail.ProceduralBlink.Shut"/> for models with lids, the closed-eye frame through
    /// <see cref="CharacterTextureAnimations"/> for the game's own models). The same test as the KO bodies' (dead, or a
    /// self-test's simulated KO), so the eyes shut whether or not ragdolls are on. No allocation.
    /// The Classic look keeps the game's own eyes (as it keeps the game's own KO poses): no one is shut there.
    /// </summary>
    internal static class KoEyes
    {
        /// <summary>Fills <paramref name="slots"/> with the knocked-out party members' actor slots (empty out of battle).</summary>
        public static void Slots(Snapshot? s, HashSet<ushort> slots)
        {
            slots.Clear();
            if (s == null || !s.World.Battle || Looks.LiveLook.Classic) return;
            foreach (var b in s.Battlers)
            {
                if (b.Index >= UI.BattleHudView.FirstMonster) continue;
                bool ko = b.Dead || b.Index < 32 && (Battle.Ragdolls.RagdollDirector.SimulatedKo & 1u << b.Index) != 0;
                if (ko && UI.BattleHudView.ActorOf(s, b.Index) is { Kind: 0 } a) slots.Add(a.Slot);
            }
        }
    }
}
