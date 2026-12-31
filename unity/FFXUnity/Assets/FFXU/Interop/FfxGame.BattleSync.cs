#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane B603 (mp-battle-tap): the battle tap (native/include/ffx_unity_core.h, ffxu_battle_sync_*;
    // docs/multiplayer-battle-tap.md). It watches the battles this game plays and never changes them.
    // Lane B606 (mp-battle-drive): starting and playing a battle another game started. Nothing of it acts while the tap
    // is disarmed.
    public sealed partial class FfxGame
    {
        /// <summary>The save block's bytes in a tapped battle's start.</summary>
        public const int BattleSyncBlock = 0x68C0;

        /// <summary>A tapped battle's start: <c>ffxu_battle_start</c> (324 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncStart
        {
            public uint Battle, Update;
            /// <summary>The label: map &lt;&lt; 16 | formation.</summary>
            public uint Scene;
            /// <summary>-1 none forced, 1 the party, 2 the monsters.</summary>
            public int FirstStrike;
            public uint EncounterA, EncounterB, Rules, SeedDigest, BlockDigest, BlockLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 68)]
            public uint[] Brnd;
            public uint Rnd, Rnd2, RandFixed;
        }

        /// <summary>Where the tap stands: <c>ffxu_battle_sync_state</c> (28 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncState
        {
            public uint Armed, Running, Battle, Turn, Actor, Hash, Update;
        }

        /// <summary>One event of the tap: <c>ffxu_battle_event</c> (40 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncEvent
        {
            public const uint Start = 1, Turn = 2, Menu = 3, End = 4;
            /// <summary>Lane B606: a driven start that became no battle; the load barrier; a turn that needs a command;
            /// a command chosen here or given to the game.</summary>
            public const uint Refused = 5, Ready = 6, Began = 7, Point = 8, Command = 9;
            /// <summary>Lane B606: this game asked to leave a battle while it was held at the load barrier, for a load say:
            /// it is no shared battle any more.</summary>
            public const uint Abandoned = 10;
            /// <summary>Lane B606: a queued command the actor could not have been given; it was not used.</summary>
            public const uint Unfit = 11;
            public const uint Unknown = 0, Victory = 1, Escape = 2, Defeat = 3, Aborted = 4;

            public ulong Seq;
            public uint Kind, Battle, Update, TurnNumber;
            /// <summary>Start: scene, first strike (int), seed digest. Turn: actor, hash. Menu: actor.
            /// End: result, the game's end kind, 1 for a game over. Refused: a <see cref="BattleSyncRefusal"/>. Began: the
            /// seed's digest, 1 restored, 1 before any Go. Point: actor, its <see cref="BattleSyncOwner"/>. Command: actor,
            /// where from (see <see cref="BattleSyncCommand.From"/>), 1 when the game took it. Unfit: actor, a
            /// <see cref="BattleSyncUnfit"/>.</summary>
            public uint A, B, C;
            /// <summary>Point, Command and Unfit: how often the actor came to a menu point in this turn, from 1. End: the
            /// save hash, 0 for none (<c>ffx_unity_core.h</c> says what it covers). Else 0.</summary>
            public uint MenuPoint;
        }

        /// <summary>The bytes of one command, the actor in the first.</summary>
        public const int BattleSyncCommandBlock = 0x48;

        /// <summary>The actor slots with a seat: party and aeons 0 to 0x11, monsters 0x14 to 0x1b.</summary>
        public const int BattleSyncSeats = 0x1C;

        /// <summary>One command: <c>ffxu_battle_command</c> (112 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct BattleSyncCommand
        {
            /// <summary>Its Command event's number.</summary>
            public ulong Seq;
            public uint Battle, TurnNumber;
            /// <summary>Its menu point's number for the turn and actor, from 1; 0 in a battle that is not shared.</summary>
            public uint MenuPoint;
            public uint Actor;
            public int Gil;
            /// <summary>0 chosen in this game's menu, 1 from the queue, 2 the plain command for a monster's turn that
            /// nobody has any more.</summary>
            public uint From;
            public uint Taken;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = BattleSyncCommandBlock)]
            public byte[] Block;
        }

        /// <summary>Who chooses for an actor in a shared battle.</summary>
        public enum BattleSyncOwner : byte
        {
            /// <summary>As without a seat.</summary>
            Game = 0,
            /// <summary>This game's player.</summary>
            Local = 1,
            /// <summary>Another game's player.</summary>
            Remote = 2,
            /// <summary>Nobody is left for it: the host decides.</summary>
            Host = 3,
        }

        /// <summary>What of the player's own a driven battle's save block does not replace.</summary>
        [Flags]
        public enum BattleSyncKeep : uint
        {
            None = 0,
            /// <summary>The live config word, but not its sphere grid kind.</summary>
            Config = 1,
            /// <summary>The names the player gave.</summary>
            Names = 2,
        }

        /// <summary>Why a battle was not started: <c>FFXU_BATTLE_REFUSED_*</c>.</summary>
        public enum BattleSyncRefusal
        {
            /// <summary>Accepted.</summary>
            None = 0,
            NoGame = 1,
            Disarmed = 2,
            BadStart = 3,
            Rules = 4,
            InBattle = 5,
            Locked = 6,
            Busy = 7,
            Pending = 8,
            Game = 9,
            Replaced = 10,
            /// <summary>The player's own save is not kept: <see cref="FfxGame.SaveBorrowed"/> has to be true first.</summary>
            NotBorrowed = 11,
            /// <summary>The player is in a talk, a cutscene or an event's effect (<see cref="BeginBattleSync"/> only).</summary>
            NoControl = 12,
        }

        /// <summary>Why a command was not queued: <c>FFXU_BATTLE_COMMAND_*</c>.</summary>
        public enum BattleSyncReject
        {
            /// <summary>Queued.</summary>
            None = 0,
            /// <summary>No shared battle runs, or another one.</summary>
            NoBattle = 1,
            Bad = 2,
            /// <summary>Its menu point is over.</summary>
            Late = 3,
            /// <summary>Too many wait for turns to come; never for the running one.</summary>
            Full = 4,
            /// <summary>One waits for this menu point already, and this is not the plain one behind another.</summary>
            Duplicate = 5,
            /// <summary>More than 64 turns or menu points ahead.</summary>
            Far = 6,
        }

        /// <summary>Why a queued command was not used at its menu point: <c>FFXU_BATTLE_UNFIT_*</c>.</summary>
        public enum BattleSyncUnfit
        {
            /// <summary>Bytes the menu never sets, or another number of entries than the command has.</summary>
            Shape = 1,
            /// <summary>Not a command of this actor's now.</summary>
            Command = 2,
            /// <summary>Not enough MP or overdrive, or silenced.</summary>
            Cost = 3,
            /// <summary>The item, character, aeon or weapon is not to be had.</summary>
            Argument = 4,
            /// <summary>Targets the command cannot be given now.</summary>
            Target = 5,
            /// <summary>Gil for a command that takes none, or too much.</summary>
            Gil = 6,
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_arm(IntPtr g, int on, uint rules);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_start(IntPtr g, out BattleSyncStart start, [Out] byte[]? block, uint blockCap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_status(IntPtr g, out BattleSyncState state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_events(IntPtr g, ulong after, [Out] BattleSyncEvent[] events, uint max, out ulong lost);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_drive_start(IntPtr g, in BattleSyncStart start, [In] byte[]? block, uint blockLen, uint keep);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_hold(IntPtr g, int on);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_go(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_seats(IntPtr g, [In] BattleSyncOwner[] owners, uint count);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_submit(IntPtr g, uint battle, uint turn, uint actor, uint point, [In] byte[]? block, uint blockLen,
            int gil);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_battle_sync_command(IntPtr g, ulong seq, out BattleSyncCommand command);

        private bool _noBattleSync;

        /// <summary>
        /// Taps every battle that starts from now on, under the protocol's Start rules byte, or stops doing so. False
        /// without a game, for rules the tap cannot hash (Pvp 0x20, ParityV2 0x02 without ParityV1 0x01), or with an
        /// older native library.
        /// </summary>
        public bool ArmBattleSync(bool on, uint rules = 0)
        {
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_arm(_game, on ? 1 : 0, rules) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>
        /// The newest tapped battle's start, and its save block when <paramref name="block"/> holds
        /// <see cref="BattleSyncBlock"/> bytes. False before the first. The block is a player's save: never log it.
        /// </summary>
        public bool TryBattleSyncStart(out BattleSyncStart start, byte[]? block = null)
        {
            start = default;
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_start(_game, out start, block, (uint)(block?.Length ?? 0)) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>Whether the tap is armed and a tapped battle runs, and that battle's newest accepted turn.</summary>
        public BattleSyncState BattleSync()
        {
            if (_game == IntPtr.Zero || _noBattleSync) return default;
            try { return ffxu_battle_sync_status(_game, out BattleSyncState state) == 1 ? state : default; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return default; }
        }

        /// <summary>
        /// Copies the tap's events after <paramref name="after"/> (a <c>Seq</c>, 0 for all) into the caller's buffer,
        /// oldest first; <paramref name="lost"/> counts those the native ring no longer has. Returns how many.
        /// </summary>
        public int ReadBattleSyncEvents(ulong after, BattleSyncEvent[] buffer, out ulong lost)
        {
            lost = 0;
            if (_game == IntPtr.Zero || _noBattleSync || buffer == null || buffer.Length == 0) return 0;
            try { return Math.Max(0, ffxu_battle_sync_events(_game, after, buffer, (uint)buffer.Length, out lost)); }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return 0; }
        }

        /// <summary>
        /// Starts the battle <paramref name="start"/> describes at the next frame boundary, on the host's save block
        /// (<see cref="BattleSyncBlock"/> bytes; null plays on the live one). The live block is written over and not kept
        /// here, so without a borrow (<see cref="RequestSaveBorrow"/>, then wait for <see cref="SaveBorrowed"/>) the
        /// battle is refused at that boundary. An accepted start can still fail, which a Refused event tells. The battle then waits,
        /// loaded, for <see cref="GoBattleSync"/>.
        /// </summary>
        public BattleSyncRefusal DriveBattle(in BattleSyncStart start, byte[]? block, BattleSyncKeep keep = BattleSyncKeep.None)
        {
            if (_game == IntPtr.Zero || _noBattleSync) return BattleSyncRefusal.NoGame;
            // the marshaller refuses an array of another length by an exception
            if (start.Brnd == null || start.Brnd.Length != 68) return BattleSyncRefusal.BadStart;
            try
            {
                return (BattleSyncRefusal)ffxu_battle_sync_drive_start(_game, in start, block, (uint)(block?.Length ?? 0), (uint)keep);
            }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return BattleSyncRefusal.NoGame; }
        }

        /// <summary>
        /// Whether the battles this game starts itself wait at the load barrier too, from the next one on. False while the
        /// tap is disarmed.
        /// </summary>
        public bool HoldBattleSync(bool on)
        {
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_hold(_game, on ? 1 : 0) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>
        /// Lets the battle at the load barrier begin; it may come before the battle is loaded. False without such a
        /// battle, or the second time.
        /// </summary>
        public bool GoBattleSync()
        {
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_go(_game) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>
        /// Sets who chooses for each actor (<see cref="BattleSyncSeats"/> of them) in shared battles. False, and nothing
        /// changed, for another count or while the tap is disarmed.
        /// </summary>
        public bool SeatBattleSync(BattleSyncOwner[] owners)
        {
            if (_game == IntPtr.Zero || _noBattleSync || owners == null) return false;
            try { return ffxu_battle_sync_seats(_game, owners, (uint)owners.Length) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }

        /// <summary>
        /// Queues a command for <paramref name="actor"/>'s menu point number <paramref name="point"/> (from 1, a Point
        /// event's <c>MenuPoint</c>) in <paramref name="turn"/> of the running shared battle:
        /// <see cref="BattleSyncCommandBlock"/> bytes, or null for the plain command, which leaves the choice to the game.
        /// One the actor could not have been given then is not used, which an Unfit event tells, and the turn waits on.
        /// The plain command may be queued behind another one, and is used only if that one is not.
        /// Who may send it is the caller's to check.
        /// </summary>
        public BattleSyncReject SubmitBattleSync(uint battle, uint turn, uint actor, uint point, byte[]? block, int gil = 0)
        {
            if (_game == IntPtr.Zero || _noBattleSync) return BattleSyncReject.NoBattle;
            try
            {
                return (BattleSyncReject)ffxu_battle_sync_submit(
                    _game, battle, turn, actor, point, block, (uint)(block?.Length ?? 0), gil);
            }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return BattleSyncReject.NoBattle; }
        }

        /// <summary>The command a Command event tells of, by its <c>Seq</c>; the newest 256 are kept.</summary>
        public bool TryBattleSyncCommand(ulong seq, out BattleSyncCommand command)
        {
            command = default;
            if (_game == IntPtr.Zero || _noBattleSync) return false;
            try { return ffxu_battle_sync_command(_game, seq, out command) == 1; }
            catch (EntryPointNotFoundException) { _noBattleSync = true; return false; }
        }
    }
}
