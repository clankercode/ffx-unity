// FFXU (lane mp-duel-engine): the duels of the game behind a shared battle, for the tests. It keeps the native side's rules
// (battle_sync/duel.rs): what a duel's start has to be, that the first word of who is out counts and none does once the duel is
// decided, and that a borrow pays nobody who commanded nobody.
using System;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.UI.Battle;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;
using Stage = FFXU.Interop.FfxGame.DuelStage;

namespace FFXU.Tests
{
    internal sealed partial class BattleSyncFakeGame : IBattleDuelGame
    {
        /// <summary>A native library from before the duels.</summary>
        public bool NoDuels;
        public FfxGame.BattleDuelStatus DuelNow = None;
        /// <summary>The duel that was asked for last, and its start.</summary>
        public FfxGame.BattleDuel Duelled;
        public FfxGame.BattleSyncStart DuelStart;
        /// <summary>The sides, as those who draw the battle get them.</summary>
        public BattleDuelState Sides;
        /// <summary>The tables a team is made with: no node kinds, and gear abilities that do nothing.</summary>
        public readonly byte[] Tables = MakeTables();
        private bool _duel;

        private static readonly FfxGame.BattleDuelStatus None = new FfxGame.BattleDuelStatus { Forfeit = 3 };

        private bool Pays => !_duel || Calls.Any(c => c.StartsWith("commanded ", StringComparison.Ordinal) && c != "commanded 0");

        internal static byte[] MakeTables()
        {
            var tables = new byte[FfxGame.DuelTablesBytes];
            for (byte c = 0; c < FfxGame.DuelCharacters; c++)
            {
                var sums = PvpApplyTests.Sums(c);
                int at = FfxGame.DuelSumsAt + FfxGame.DuelAbilityBytes * c;
                BitConverter.GetBytes(sums.Hp).CopyTo(tables, at);
                BitConverter.GetBytes(sums.Mp).CopyTo(tables, at + 4);
                sums.Stats.CopyTo(tables, at + 8);
            }
            tables[FfxGame.DuelTablesThereAt] = 2;
            return tables;
        }

        public bool BorrowForDuel(byte[] save, out string why)
        {
            bool asked = Borrow(save, out why);
            Calls[Calls.Count - 1] = "borrow duel";
            return asked;
        }

        public Refusal DriveDuel(in FfxGame.BattleSyncStart start, in FfxGame.BattleDuel duel, byte[] save)
        {
            const uint must = BattleStart.Pvp | BattleStart.ParityV1;
            if (NoDuels || (start.Rules & must) != must) { Calls.Add("drive duel"); return Refusal.Rules; }
            if (start.Scene != PvpStart.StageLabel || start.FirstStrike != -1 || start.EncounterA != 0 || start.EncounterB != 0) { Calls.Add("drive duel"); return Refusal.BadStart; }
            var asked = Drive(in start, save);
            Calls[Calls.Count - 1] = "drive duel";
            if (asked != Refusal.None) return asked;
            (Duelled, DuelStart, DuelNow, _duel, _out) = (duel, start, None, true, null);
            _jobs.Enqueue(() => { if (InBattle) DuelNow.Stage = Stage.Loading; });
            return asked;
        }

        public bool TryDuel(out FfxGame.BattleDuelStatus state)
        {
            state = DuelNow;
            return !NoDuels;
        }

        public bool ForfeitDuel(FfxGame.DuelLeaver who)
        {
            Calls.Add("forfeit " + (uint)who);
            BeforeForfeit?.Invoke();
            if (!_duel || _out != null || DuelNow.Result != 0 || DuelNow.Stage == Stage.Over) return false;
            _out = who;
            if (who != FfxGame.DuelLeaver.CalledOff) DuelNow.Forfeit = (uint)who;
            return true;
        }
        private FfxGame.DuelLeaver? _out;
        /// <summary>What the game does by itself between two questions of whoever shares the duel.</summary>
        public Action BeforeForfeit;

        public PvpFacts DuelFacts() => NoDuels ? null : new PvpFacts((byte[])Save.Clone(), Tables);
        public BattleDuelState DuelState
        {
            set
            {
                Sides = value;
                BattleSides.Announce(new DuelSideSnapshot(value.TeamA_Mask, value.TeamB_Mask, value.LocalTeam));
            }
        }

        /// <summary>The duel's battle is loaded. <paramref name="stand"/>: its six are in place.</summary>
        public void DuelLoads(bool stand = true)
        {
            (DuelNow.Stage, DuelNow.Hidden) = (Stage.Fighting, stand ? 1u << 0x14 : 0);
            Loaded();
        }

        /// <summary>The deciding blow: the game has its result, and the battle goes on for some seconds yet.</summary>
        public void DuelDecides(PvpResult result)
        {
            if (DuelNow.Result == 0) DuelNow.Result = (uint)result;
        }

        /// <summary>The duel's battle ends: as it was decided, else with who is out, else as <paramref name="result"/>.</summary>
        public void DuelEnds(PvpResult result = PvpResult.Draw)
        {
            if (_out != null) result = _out == FfxGame.DuelLeaver.TeamA ? PvpResult.AForfeits : _out == FfxGame.DuelLeaver.TeamB ? PvpResult.BForfeits : PvpResult.Draw;
            DuelDecides(result);
            DuelNow.Stage = Stage.Over;
            Over();
        }
    }
}
