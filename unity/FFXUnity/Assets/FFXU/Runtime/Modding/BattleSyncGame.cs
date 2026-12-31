// FFXU (lane B611, mp-battle-api): the running game behind a shared battle. Each call is one of FfxGame's.
using System.Text;
using FFXU.Interop;
using FFXU.Modding.Net;
using FFXU.Runtime.UI.Battle;

namespace FFXU.Modding
{
    internal sealed class BattleSyncGame : IBattleSyncGame, IBattleDuelGame
    {
        /// <summary>What of the player's own stays in a borrowed save.</summary>
        private const FfxGame.BattleSyncKeep Keep = FfxGame.BattleSyncKeep.Config | FfxGame.BattleSyncKeep.Names;
        /// <summary>And in one that has both teams of a duel: the settings alone. The names in it are the six duelists'.</summary>
        internal const SaveBorrowKeep DuelKeep = SaveBorrowKeep.Config;

        internal readonly FfxGame Game;
        private byte[] _text = new byte[4096];

        internal BattleSyncGame(FfxGame game) => Game = game;

        public bool Running => Game.IsRunning;
        public bool Arm(bool on, uint rules) => Game.ArmBattleSync(on, rules);
        public void Enforce(bool on) => Game.EnforceBattleSync(on);
        public bool Hold(bool on) => Game.HoldBattleSync(on);
        public bool Go() => Game.GoBattleSync();
        public bool Seat(FfxGame.BattleSyncOwner[] owners) => Game.SeatBattleSync(owners);
        public FfxGame.BattleSyncRefusal Drive(in FfxGame.BattleSyncStart start, byte[] save) => Game.DriveBattle(in start, save, Keep);
        public FfxGame.BattleSyncRefusal Begin(uint label, int firstStrike) => Game.BeginBattleSync(label, firstStrike);
        public FfxGame.BattleSyncReject Submit(uint battle, uint turn, uint actor, uint point, byte[] block, int gil) =>
            Game.SubmitBattleSync(battle, turn, actor, point, block, gil);
        public bool TryStart(out FfxGame.BattleSyncStart start, byte[] save) => Game.TryBattleSyncStart(out start, save);
        public bool TryCommand(ulong seq, out FfxGame.BattleSyncCommand command) => Game.TryBattleSyncCommand(seq, out command);
        public int Events(ulong after, FfxGame.BattleSyncEvent[] buffer, out ulong lost) => Game.ReadBattleSyncEvents(after, buffer, out lost);
        public bool Borrowed => Game.SaveBorrowed;
        public bool Borrow(byte[] save, out string why) => Game.RequestSaveBorrow(save, SaveBorrowKeep.All, out why);
        public void Commanded(int characters) => Game.SaveBorrowCommanded(characters);
        public void ReturnSave() => Game.RequestSaveAbort();
        public uint DataHash() => Game.BattleDataHash();
        public FfxGame.BattleFiendMove[] Fiend(int actor) => Game.ReadBattleFiend(actor);

        // ---- a duel (lane mp-duel-engine)

        public bool BorrowForDuel(byte[] save, out string why) => Game.RequestSaveBorrow(save, DuelKeep, out why);
        public FfxGame.BattleSyncRefusal DriveDuel(in FfxGame.BattleSyncStart start, in FfxGame.BattleDuel duel, byte[] save) =>
            Game.DriveDuel(in start, in duel, save, keepConfig: (DuelKeep & SaveBorrowKeep.Config) != 0);
        public bool TryDuel(out FfxGame.BattleDuelStatus state) => Game.TryDuel(out state);
        public bool ForfeitDuel(FfxGame.DuelLeaver who) => Game.ForfeitDuel(who);

        /// <summary>Also tells the battle's screens (lane mp-duel-battle-ui), who cannot ask the native side for the teams: untold they
        /// show it to both players from team A's side.</summary>
        public BattleDuelState DuelState
        {
            set
            {
                Game.DuelState = value;
                BattleSides.Announce(new DuelSideSnapshot(value.TeamA_Mask, value.TeamB_Mask, value.LocalTeam));
            }
        }

        public PvpFacts DuelFacts()
        {
            var save = new byte[FfxGame.BattleSyncBlock];
            var tables = new byte[FfxGame.DuelTablesBytes];
            return Game.ReadDuelFacts(save, tables) ? new PvpFacts(save, tables) : null;
        }

        public string BorrowEvents()
        {
            int n = Game.TakeSaveBorrowEvents(_text);
            // too small: the events are kept, and asked for again with more room
            while (n == -2 && _text.Length < 1 << 20)
            {
                _text = new byte[_text.Length * 4];
                n = Game.TakeSaveBorrowEvents(_text);
            }
            return n > 0 ? Encoding.UTF8.GetString(_text, 0, n) : null;
        }
    }
}
