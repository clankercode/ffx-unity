#nullable enable
namespace FFXU.Interop
{
    /// <summary>
    /// Lane mp-duel-engine: the sides of a duel, for whoever draws or reads a battle. Three party members fight three others,
    /// so an actor's slot no longer says whose side it is on. The shared battle writes it (<c>SharedBattle.Duel</c>); the
    /// running game has the same one (<see cref="FfxGame.DuelState"/>) for code that knows no mods. Main thread only.
    /// </summary>
    public sealed class BattleDuelState
    {
        /// <summary>The first slot of the monsters.</summary>
        public const int FirstMonster = 0x14;
        public const int TeamA = 0, TeamB = 1, NoTeam = -1;

        /// <summary>The duel's number on the wire.</summary>
        public uint Id { get; }
        /// <summary>The characters of the challenger's team (A) and of the accepter's (B), a bit for each slot, 0 to 6.</summary>
        public byte TeamA_Mask { get; }
        public byte TeamB_Mask { get; }
        /// <summary>This player's team, or <see cref="NoTeam"/>.</summary>
        public int LocalTeam { get; }

        /// <summary>The duel's battle loads or runs. It stays so when the sharing ends first: it is a battle of six to its end.</summary>
        public bool Active { get; internal set; }
        /// <summary>How it ended, <c>FFXU_DUEL_*</c>: 0 not yet (or <see cref="CalledOff"/>), 1 A won, 2 B won, 3 a draw, 4 A gave up,
        /// 5 B gave up.</summary>
        public uint Result { get; internal set; }
        /// <summary>It is over and nobody won or lost: the fight had not begun.</summary>
        public bool CalledOff { get; internal set; }
        public bool Decided => CalledOff || Result != 0;
        /// <summary>The team that won, or <see cref="NoTeam"/>.</summary>
        public int Winner => Result == 1 || Result == 5 ? TeamA : Result == 2 || Result == 4 ? TeamB : NoTeam;

        public BattleDuelState(uint id, byte teamA, byte teamB, int localTeam)
        {
            (Id, TeamA_Mask, TeamB_Mask, LocalTeam) = (id, teamA, teamB, localTeam);
        }

        /// <summary>The team of the actor in <paramref name="slot"/>, or <see cref="NoTeam"/> (the stage's hidden monster too).</summary>
        public int TeamOf(int slot) => In(TeamA_Mask, slot) ? TeamA : In(TeamB_Mask, slot) ? TeamB : NoTeam;

        /// <summary>Whether <paramref name="slot"/> is a foe of <paramref name="actingSlot"/>. In a duel: of the other team. When none is
        /// <see cref="Active"/>: one is a monster and the other is not.</summary>
        public bool IsFoe(int slot, int actingSlot)
        {
            if (!Active) return slot >= FirstMonster != actingSlot >= FirstMonster;
            int its = TeamOf(slot), mine = TeamOf(actingSlot);
            return its != NoTeam && mine != NoTeam && its != mine;
        }

        /// <summary>Whether <paramref name="slot"/> is a foe of whoever looks at this screen: of team A for one who only watches.</summary>
        public bool IsFoeOfViewer(int slot)
        {
            if (!Active) return slot >= FirstMonster;
            int its = TeamOf(slot);
            return its != NoTeam && its != (LocalTeam == NoTeam ? TeamA : LocalTeam);
        }

        private static bool In(byte mask, int slot) => slot >= 0 && slot < 7 && (mask >> slot & 1) != 0;
    }
}
