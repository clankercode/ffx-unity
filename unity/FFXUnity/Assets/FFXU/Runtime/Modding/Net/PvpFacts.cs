// FFXU (lane mp-duel-engine): duels, a player's own save and the two tables of their game that the level sync works with, as
// the native side tells them in one go (ffxu_battle_sync_duel_facts), and the team made of them. The save is the player's:
// never log it.
//
// The desktop multiplayer mod builds a player's records the same way (its PvpGame.cs, in the public domain, CC0-1.0 OR
// Unlicense): the sums of the player's own grid, or the game's where the table of node kinds is not loaded.
using System;
using System.Collections.Generic;
using FFXU.Interop;

namespace FFXU.Modding.Net
{
    public sealed class PvpFacts
    {
        private const int KindBytes = 4, GearBytes = 8, Ids = 256;
        private readonly byte[] _tables;

        /// <summary>The player's whole save block as it was when it was read.</summary>
        public byte[] Save { get; }

        /// <param name="save">The live save block. It is kept, not copied.</param>
        /// <param name="tables">The tables as <see cref="FfxGame.ReadDuelFacts"/> gives them. Kept too.</param>
        public PvpFacts(byte[] save, byte[] tables)
        {
            PvpSave.Whole(save);
            if (tables == null || tables.Length != FfxGame.DuelTablesBytes) throw new ArgumentException("the tables have a wrong length");
            (Save, _tables) = (save, tables);
        }

        private bool HasKinds => (_tables[FfxGame.DuelTablesThereAt] & 1) != 0;
        private bool HasGear => (_tables[FfxGame.DuelTablesThereAt] & 2) != 0;
        private ushort U16(int at) => (ushort)(_tables[at] | _tables[at + 1] << 8);

        /// <summary>A kind of sphere grid node, null while the game has not read them.</summary>
        internal NodeKind? Kind(byte id) => HasKinds ? new NodeKind(U16(KindBytes * id), _tables[KindBytes * id + 2]) : (NodeKind?)null;

        /// <summary>An auto-ability by the low 12 bits of its id, null for one there is not.</summary>
        internal GearAbility? Ability(ushort id)
        {
            // the game answers an ID its table does not have with the first record
            int at = FfxGame.DuelGearAt + GearBytes * (id < Ids ? id : 0);
            return HasGear ? new GearAbility(_tables[at], U16(at + 2), U16(at + 4)) : (GearAbility?)null;
        }

        /// <summary>What the player's own grid gives a character, not cut to any bracket.</summary>
        public GridSums Sums(byte chr)
        {
            if (HasKinds) return PvpSync.Sums(Save.AsSpan(PvpSave.Grid, PvpSync.GridBytes), chr, Kind);
            // the game's own sums, made when it loaded the save
            int at = FfxGame.DuelSumsAt + FfxGame.DuelAbilityBytes * chr;
            return new GridSums(BitConverter.ToInt32(_tables, at), BitConverter.ToInt32(_tables, at + 4), _tables.AsSpan(at + 8, PvpSync.StatCount).ToArray());
        }

        /// <summary>The player's team in the order of <paramref name="picks"/>, cut to <paramref name="bracket"/>, or null with
        /// <paramref name="why"/> no battle can be fought with it.</summary>
        public OpponentTeam Team(IReadOnlyList<byte> picks, byte bracket, out string why)
        {
            why = null;
            int seen = 0;
            foreach (byte c in picks)
            {
                if (c > PvpTeams.LastCharacter || (seen & 1 << c) != 0) { why = $"character {c} cannot be picked"; return null; }
                seen |= 1 << c;
            }
            if (!HasGear) { why = "the game has not read its tables yet"; return null; }
            var team = PvpSave.Team(Save, picks, bracket, Sums, Ability);
            why = team.Problem() ?? team.Playable();
            return why == null ? team : null;
        }
    }
}
