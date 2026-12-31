// FFXU (lane B611, mp-battle-api): one battle shared with other players' games, from the asking to the guest's own save
// coming back. It knows no mod and no network: ModHost.Api61.cs gives it to the one mod that holds the battle, and ends it
// whenever that mod, its link or the player goes. What must happen inside a game update is native (docs/multiplayer-battle-tap.md,
// docs/multiplayer-save-borrow.md); this is the order of the calls around it.
using System;
using System.Collections.Generic;
using FFXU.Interop;
using FFXU.Modding.Net;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Owner = FFXU.Interop.FfxGame.BattleSyncOwner;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;
using Reject = FFXU.Interop.FfxGame.BattleSyncReject;
using TapEvent = FFXU.Interop.FfxGame.BattleSyncEvent;

namespace FFXU.Modding
{
    /// <summary>What a shared battle asks of the game: <see cref="FfxGame"/>'s calls, so that tests can play one without it.
    /// Main thread only.</summary>
    public interface IBattleSyncGame
    {
        bool Running { get; }
        bool Arm(bool on, uint rules);
        /// <summary>×1, no pause and no Supercharge while a battle is shared.</summary>
        void Enforce(bool on);
        bool Hold(bool on);
        bool Go();
        bool Seat(Owner[] owners);
        Refusal Drive(in FfxGame.BattleSyncStart start, byte[] save);
        /// <summary>A battle of this game's own, by its label (map &lt;&lt; 16 | formation). <paramref name="firstStrike"/>: 1 the
        /// party, 2 the monsters, -1 as the game rolls it.</summary>
        Refusal Begin(uint label, int firstStrike);
        /// <summary><paramref name="point"/>: which of the actor's menu points in that turn, from 1.</summary>
        Reject Submit(uint battle, uint turn, uint actor, uint point, byte[] block, int gil);
        bool TryStart(out FfxGame.BattleSyncStart start, byte[] save);
        bool TryCommand(ulong seq, out FfxGame.BattleSyncCommand command);
        int Events(ulong after, TapEvent[] buffer, out ulong lost);
        /// <summary>The live save is another player's.</summary>
        bool Borrowed { get; }
        /// <summary>Asks for <paramref name="save"/> as the live save. The answer comes in <see cref="BorrowEvents"/>.</summary>
        bool Borrow(byte[] save, out string why);
        void Commanded(int characters);
        void ReturnSave();
        /// <summary>What happened to the borrowed save since the last call (a JSON array), or null.</summary>
        string BorrowEvents();
        /// <summary>The digest of the battle tables in memory, 0 before they are read.</summary>
        uint DataHash();
        /// <summary>What the monster in that slot can do now, or null when none fights there.</summary>
        FfxGame.BattleFiendMove[] Fiend(int actor);
    }

    /// <summary>One thing that happened, for the mod's <c>poll</c>.</summary>
    public sealed class SharedBattleEvent
    {
        public string Kind = "", Text = "";
        public uint Battle, Label, Rules, Turn, Actor, Point, Hash;
        /// <summary>Of the save the battle left, 0 for none (<c>ended</c>).</summary>
        public uint SaveHash;
        public int FirstStrike, Gil;
        /// <summary>A command's bytes (<c>local</c>).</summary>
        public byte[] Block;
        /// <summary>What the player takes home (<c>restored</c>).</summary>
        public SaveSpoils Spoils;
        /// <summary>A duel's sides and how it ended, and whether the other game has yet to be told (<c>duel</c>); the sides of the
        /// duel that is shared no more (<c>fault</c>).</summary>
        public BattleDuelState Duel;
        public bool Tell;
    }

    public sealed partial class SharedBattle
    {
        public enum Roles { None, Host, Guest }
        /// <summary>Asked: a guest waits for its save to be borrowed and for the game to take the battle. Loaded: it waits for Go.</summary>
        public enum Phases { Off, Armed, Asked, Loading, Loaded, Running }

        /// <summary>The rules this game can play a battle by. The others change the battle itself (late members, pursuers, a
        /// full party, a duel).</summary>
        public const byte KnownRules = ArmRules | BattleStart.NoGameOver;
        /// <summary>What a host may choose. NoGameOver is the story's word, which the game itself adds.</summary>
        public const byte ArmRules = BattleStart.ParityV1 | BattleStart.ParityV2 | BattleStart.HashNoCues;
        public const byte KnownFlags = BattleStart.Random | BattleStart.Scripted | BattleStart.FiendTouch | BattleStart.TakeTurns;
        /// <summary>How long a guest's start may wait for its moment (a room that loads, an open menu), as the protocol has it.</summary>
        public const double StartSeconds = 12;
        /// <summary>How far ahead of the battle a command may be: a game further behind is lost anyway.</summary>
        public const uint TurnsAhead = 64;
        /// <summary>The events that wait for a mod that does not poll.</summary>
        public const int MostEvents = 1024;
        /// <summary>How long a battle waits for Go before it is played alone, counted from its start (a guest's: from when it was
        /// handed over). For a mod that forgot. The protocol has 120 s, which the mod counts itself, and it tells the others; its
        /// clock stands still for up to 60 s for each player whose link is quiet, and while the host changes (lib/turns.lua). So
        /// this one has to be well behind it: 300 s leave room for two quiet players, and a minute more.</summary>
        public const double BarrierSeconds = 300;
        private const double RetrySeconds = 0.25;
        private const int Members = 7;
        internal const string NoBattle = "no shared battle runs", NotArmed = "nothing is armed", NoGame = "the game is not running",
            UnknownBattle = "this game does not know that battle";

        private readonly Queue<SharedBattleEvent> _events = new Queue<SharedBattleEvent>();
        private readonly TapEvent[] _taps = new TapEvent[64];
        private readonly Owner[] _seats = new Owner[FfxGame.BattleSyncSeats];
        private readonly SaveBorrowState _save = new SaveBorrowState();
        private bool _seated;
        private ulong _seen;
        private uint _native, _digest;
        // a guest's start on its way
        private BattleStart _start;
        private double _deadline, _next, _startedAt;
        private bool _asked, _lent, _driven, _go;
        private string _why;
        /// <summary>The borrows asked for and not answered yet, each by its battle's number: an answer is the oldest one's.
        /// A start that was given up and the next one can both wait here.</summary>
        private readonly Queue<uint> _borrows = new Queue<uint>();
        /// <summary>A borrow was granted and its end not told yet, and the battle it was for.</summary>
        private bool _held;
        private uint _heldFor;
        /// <summary>The battle on that borrow is over: the game gives the save back by itself once the results are closed, with
        /// what was won.</summary>
        private bool _over;
        private bool Watching => _borrows.Count > 0 || _held;

        public Roles Role { get; private set; }
        public Phases Phase { get; private set; }
        /// <summary>The battle's number among the players, 0 while a host has not named it.</summary>
        public uint Battle { get; private set; }
        public uint Turn { get; private set; }
        public uint Actor { get; private set; }
        public uint Hash { get; private set; }
        public byte Rules { get; private set; }
        /// <summary>A battle is shared, or on its way.</summary>
        public bool Shared => Phase >= Phases.Asked;
        /// <summary>Nothing to watch: no call into the game is needed.</summary>
        public bool Idle => Role == Roles.None && !Watching;
        /// <summary>What the player should hear ("Saving is off ..."), once each.</summary>
        public Action<string> Notice;

        public bool TryTake(out SharedBattleEvent e) => _events.TryDequeue(out e);

        private bool _mute;
        /// <summary>The mod that held the battle is gone: what is still to come is nobody's, until the next arm.</summary>
        public void Forget() { _events.Clear(); _mute = true; }

        // ---- the mod's calls: null when done, else why not ----

        public string Arm(IBattleSyncGame game, Roles role, uint rules)
        {
            if (game is not { Running: true }) return NoGame;
            if (Shared) return "a shared battle runs";
            _resume = null;
            if ((rules & ~(uint)ArmRules) != 0) return $"this game does not play by the rules 0x{rules & ~(uint)ArmRules:x2}";
            // the monsters' own stream starts from the seed that ParityV1 puts back: no Start has the one alone
            if ((rules & BattleStart.ParityV2) != 0) rules |= BattleStart.ParityV1;
            // armed already: only a disarm takes the hold off, and lets a battle go that is held and not read yet
            if (Role != Roles.None) game.Arm(false, 0);
            // what the tap saw before is nobody's business here
            while (game.Events(_seen, _taps, out _) is int n && n > 0) _seen = _taps[n - 1].Seq;
            _mute = _begun = false;
            Role = role;
            Rules = (byte)rules;
            if (!ArmGame(game)) { End(game, null); return "the game cannot share battles"; }
            Phase = Phases.Armed;
            return null;
        }

        /// <summary>
        /// Begins a battle of this game's own by its label. A host's is shared as any other of its own; a guest's is the
        /// player's alone. The game looks again when it is about to begin: what came in between is a <c>refused</c> event.
        /// </summary>
        public string Begin(IBattleSyncGame game, uint label, int firstStrike)
        {
            if (Role == Roles.None) return NotArmed;
            if (Shared) return "a shared battle runs";
            var refusal = game.Begin(label, firstStrike);
            if (refusal != Refusal.None) return Say(refusal);
            _begun = true;
            return null;
        }
        /// <summary>A battle that was begun here has not started yet.</summary>
        private bool _begun;

        private bool ArmGame(IBattleSyncGame game)
        {
            if (!game.Arm(true, Rules)) return false;
            game.Enforce(true);
            return game.Hold(Role == Roles.Host) && (!_seated || game.Seat(_seats));
        }

        /// <summary>Whether a tapped actor slot has a seat, and whether it is a monster's.</summary>
        public static bool HasSeat(int slot) => slot >= 0 && slot <= 0x11 || IsFiend(slot);
        public static bool IsFiend(int slot) => slot >= 0x14 && slot < FfxGame.BattleSyncSeats;

        public string Seat(IBattleSyncGame game, Owner[] owners)
        {
            if (Role == Roles.None) return NotArmed;
            if (_duel != null) return "a duel's seats stay as they are";
            if (!game.Seat(owners)) return "the game refused the seats";
            Array.Copy(owners, _seats, _seats.Length);
            _seated = true;
            if (Role == Roles.Guest && Phase >= Phases.Loading) game.Commanded(OwnMembers());
            return null;
        }

        public Owner SeatOf(int slot) => HasSeat(slot) ? _seats[slot] : Owner.Game;

        private int OwnMembers()
        {
            int mask = 0;
            for (int i = 0; i < Members; i++) if (_seats[i] == Owner.Local) mask |= 1 << i;
            return mask;
        }

        /// <summary>A host's: the Start of the battle that waits, as the number <paramref name="battle"/>. Null with why.</summary>
        public byte[] StartMessage(IBattleSyncGame game, uint battle, byte flags, uint[] seats, out string why)
        {
            why = Role != Roles.Host ? "only a host has a start to send" : Phase != Phases.Loading && Phase != Phases.Loaded ? "no battle waits to be shared"
                : battle == 0 ? "the battle needs a number" : (flags & ~KnownFlags) != 0 ? $"this game does not play with the flags 0x{flags & ~KnownFlags:x2}" : null;
            if (why != null) return null;
            var save = new byte[BattleStart.SaveSize];
            if (!game.TryStart(out var from, save) || from.Battle != _native) { why = "the battle's start is gone"; return null; }
            var s = new BattleStart { Battle = battle, Label = from.Scene, Flags = flags, FirstStrike = from.FirstStrike, Rules = (byte)from.Rules,
                Rnd = from.Rnd, Rnd2 = from.Rnd2, RandFixed = (ushort)from.RandFixed, Save = save, A = (byte)from.EncounterA, B = (byte)from.EncounterB };
            Array.Copy(from.Brnd, s.Brnd, s.Brnd.Length);
            Array.Copy(seats, s.Seats, s.Seats.Length);
            byte[] body = StartCodec.Write(s, out why);
            if (body != null) Battle = battle;
            return body;
        }

        /// <summary>Why this game cannot play <paramref name="s"/>, or null.</summary>
        /// <param name="s">The start.</param>
        /// <param name="agreed">It is the duel this player agreed to (<see cref="PlayDuel"/>). Any other duel is none to play: its
        /// save would have a stranger's word for what is in it.</param>
        public static string Unplayable(BattleStart s, bool agreed = false)
        {
            int known = agreed ? KnownRules | BattleStart.Pvp : KnownRules;
            if ((s.Rules & ~known) != 0) return $"this game does not play by the rules 0x{s.Rules & ~known:x2}";
            if ((s.Flags & BattleStart.AwayTakeover) != 0) return "this game does not take over for players who are away";
            return s.Late.Count > 0 ? "this game does not play battles that members join later" : null;
        }

        /// <summary>A guest's: takes <paramref name="s"/> to play it as soon as the game can. Its save is borrowed first, always:
        /// no battle is asked for before the game said that the player's own is kept.</summary>
        public string Apply(BattleStart s, double now)
        {
            if (Role != Roles.Guest) return "only a guest applies a start";
            if (Shared) return "a shared battle runs";
            if (!_seated) return "say who plays whom first (set_seats)";
            if (Unplayable(s, ReferenceEquals(s, _duel?.Start)) is { } why) return why;
            _start = s;
            _digest = SeedDigest(s);
            _asked = _lent = _driven = _go = false;
            _why = null;
            _next = _startedAt = now;
            _deadline = now + StartSeconds;
            (Battle, Turn, Actor, Hash) = (s.Battle, 0, 0, 0);
            Phase = Phases.Asked;
            return null;
        }

        /// <summary>Lets the battle begin; <paramref name="battle"/> 0: whichever waits.</summary>
        public string Go(IBattleSyncGame game, uint battle)
        {
            if (!Shared) return NoBattle;
            if (battle != 0 && battle != Battle) return "another battle is shared";
            const string again = "it was let go already";
            if (Phase == Phases.Asked && !_driven)
            {
                if (_go) return again;
                _go = true; // it follows the battle's asking
                return null;
            }
            if (Phase == Phases.Running || !game.Go()) return again;
            _go = true;
            return null;
        }

        /// <summary>
        /// Gives the command for an actor's turn; a null <paramref name="block"/> leaves the choice to the game.
        /// <paramref name="own"/>: it is this player's own word. Without it an actor of this player's is refused, since the
        /// word came from another game. <paramref name="point"/>: which of the actor's menu points in that turn (a Switch out
        /// and in again makes a second one), 0 for the first without a command. The first command for each wins.
        /// </summary>
        public string Command(IBattleSyncGame game, uint turn, int actor, uint point, byte[] block, int gil, bool own)
        {
            if (Phase < Phases.Loading) return NoBattle;
            if (!HasSeat(actor)) return $"no actor has the slot {actor}";
            if (block != null && BadCommand(actor, block, gil) is { } bad) return bad;
            var seat = _seats[actor];
            if (seat == Owner.Game) return "the actor has no other player";
            if (seat == Owner.Local != own) return own ? "the actor is not this player's" : "the actor is this player's";
            if (turn == 0 || turn > (ulong)Turn + TurnsAhead) return TooFar;
            if (turn < Turn) return Late;
            if (point == 0) do point++; while (_given.Contains((turn, actor, point)));
            else if (_given.Contains((turn, actor, point))) return Taken;
            string why = game.Submit(_native, turn, (uint)actor, point, block, gil) switch
            {
                Reject.None => null,
                Reject.NoBattle => NoBattle,
                Reject.Late => Late,
                Reject.Duplicate => Taken,
                Reject.Far => TooFar,
                Reject.Full => Full,
                _ => "the game refused the command",
            };
            if (why == null) _given.Add((turn, actor, point));
            return why;
        }

        private const string Late = "that turn is over", Taken = "that menu point has its command",
            TooFar = "the turn is too far ahead", Full = "too many commands wait";
        /// <summary>The menu points that have their command, from here or from the others.</summary>
        private readonly HashSet<(uint Turn, int Actor, uint Point)> _given = new HashSet<(uint, int, uint)>();

        private void NewTurn(in TapEvent e)
        {
            (Turn, Actor, Hash) = (e.TurnNumber, e.A, e.B);
            uint now = Turn;
            _given.RemoveWhere(p => p.Turn < now);
        }

        /// <summary>
        /// What is wrong with a command's bytes, whoever sent them, or null: <c>[0]</c> the actor, <c>[3]</c> how many entries
        /// (at most 3), each 16 bytes from 8: the command, what was picked in its window (0xFF nothing; 0 in a monster's), then
        /// at 8 the targets, a bit for each slot. What needs the battle (whether the actor has the command, who is there) the
        /// game's side has to check.
        /// </summary>
        public static string BadCommand(int actor, byte[] block, int gil)
        {
            if (block.Length != FfxGame.BattleSyncCommandBlock) return $"a command has {FfxGame.BattleSyncCommandBlock} bytes, not {block.Length}";
            if (block[0] != actor) return "the command is another actor's";
            if (block[3] > 3) return "the command has too many entries";
            if (gil < 0 || gil > SaveBorrow.MaxGil) return "the gil is out of range";
            for (int k = 0; k < block[3]; k++)
            {
                int at = 8 + 16 * k, id = Id(block, at), picked = Id(block, at + 2);
                if (!IsCommand(actor, id) && !(k > 0 && IsItem(actor, id))) return $"the actor has no command 0x{id:x4}";
                if (picked != 0xFF && !(IsFiend(actor) ? picked == 0 : IsPick(actor, picked))) return $"nobody can pick 0x{picked:x4}";
                if ((BitConverter.ToUInt32(block, at + 8) & ~TargetBits) != 0) return "a target is no actor";
            }
            return null;
        }

        private static int Id(byte[] block, int at) => block[at] | block[at + 1] << 8;

        /// <summary>
        /// The command for a monster's move <paramref name="id"/> at <paramref name="targets"/> (a bit for each slot): one of
        /// the move's choices, a single slot of a choice, or 0 where there is only one. Null with why.
        /// </summary>
        public static byte[] FiendCommand(FfxGame.BattleFiendMove[] moves, int actor, int id, uint targets, out string why)
        {
            why = null;
            var move = moves == null ? null : Array.Find(moves, m => m.Id == id);
            if (moves == null) why = NoFiend;
            else if (move == null) why = $"the monster has no move 0x{id:x4}";
            else if (!move.Usable) why = "the move cannot be used now";
            if (why != null) return null;
            uint hit = 0;
            bool found = false;
            foreach (uint choice in move.Targets)
            {
                bool one = targets != 0 && (targets & (targets - 1)) == 0 && (choice & targets) != 0;
                if (choice != targets && !one && !(targets == 0 && move.Targets.Length == 1)) continue;
                hit = choice;
                found = true;
                break;
            }
            if (!found) { why = targets == 0 ? "the move needs a target" : "the move cannot be given those targets"; return null; }
            var block = new byte[FfxGame.BattleSyncCommandBlock];
            (block[0], block[3], block[8], block[9]) = ((byte)actor, 1, (byte)id, (byte)(id >> 8));
            for (int i = 0; i < 4; i++) block[16 + i] = (byte)(hit >> 8 * i);
            return block;
        }

        internal const string NoFiend = "no monster fights in that slot";

        /// <summary>The slots with a seat, as bits.</summary>
        internal const uint TargetBits = 0x0FF3FFFF;

        // each only as far as the game's own table goes: past its end it would read something else
        private static bool IsCommand(int actor, int id) =>
            id >= 0x3000 && id < 0x3140 || IsFiend(actor) && (id >= 0x4000 && id < 0x412C || id >= 0x6000 && id < 0x60F7);
        private static bool IsItem(int actor, int id) => !IsFiend(actor) && id >= SaveBorrow.FirstItem && id <= SaveBorrow.LastItem;
        /// <summary>What a command's window lists: a character or an aeon, an item, a command, a weapon or an armor.</summary>
        private static bool IsPick(int actor, int id) =>
            id >= 0 && id <= 0x11 || IsItem(actor, id) || IsCommand(actor, id) || id >= 0x5000 && id < 0x5000 + 200;

        /// <summary>The battle is shared no more and goes on alone; the role stays, for the next one.</summary>
        public string Abort(IBattleSyncGame game, string why)
        {
            if (!Shared) return NoBattle;
            Drop(game, why);
            return null;
        }

        /// <summary>
        /// Everything ends here, whatever state it is in: every actor is this player's or its own mind's again, a battle that
        /// waits begins, and a guest gets its own save back once the battle is over (with its win, if it was over before).
        /// Harmless at any time.
        /// </summary>
        public void End(IBattleSyncGame game, string why)
        {
            bool shared = Shared;
            uint battle = Battle;
            var duel = OutOfDuel(game);
            _resume = null;
            if (game != null)
            {
                game.Arm(false, 0);
                game.Enforce(false);
                ReturnSave(game);
            }
            Role = Roles.None;
            _seated = false;
            Array.Clear(_seats, 0, _seats.Length);
            Clear(Phases.Off);
            if (shared) Push(new SharedBattleEvent { Kind = "fault", Battle = battle, Text = why ?? "the mod let it go", Duel = duel });
        }

        private void Drop(IBattleSyncGame game, string why)
        {
            uint battle = Battle;
            var duel = OutOfDuel(game);
            game.Arm(false, 0);
            ReturnSave(game);
            Clear(Phases.Armed);
            Push(new SharedBattleEvent { Kind = "fault", Battle = battle, Text = why, Duel = duel });
            // armed anew the battle that goes on is no shared one
            if (!ArmGame(game)) End(game, null);
        }

        /// <summary>Asks for the guest's own save. Not once the battle on it is over: that would cost what was won. A borrow
        /// that has no answer yet is asked back too, the next battle's then: the two are served in their order.</summary>
        private void ReturnSave(IBattleSyncGame game)
        {
            if (_borrows.Count > 0 || !_over && (_held || game.Borrowed)) game.ReturnSave();
        }

        private void Clear(Phases phase)
        {
            Phase = phase;
            _duel = null;
            _start = null;
            _native = Battle = 0;
            _asked = _lent = _driven = _go = _begun = false;
            _given.Clear();
        }

        // ---- every frame ----

        public void Tick(IBattleSyncGame game, double now)
        {
            if (Idle) return;
            if (game is not { Running: true })
            {
                _borrows.Clear(); // the native side's memory is gone, and the borrow with it
                _held = _over = false;
                if (Duel != null) Duel.Active = false; // also of a duel that was shared no more
                End(null, "the game stopped");
                return;
            }
            if (Watching) ReadBorrow(game, now);
            WatchDuel(game);
            if (Role == Roles.None) return;
            if (Phase == Phases.Asked) Ask(game, now);
            ReadTap(game, now);
            if (Phase == Phases.Loaded && !_go && now >= _startedAt + BarrierSeconds) Drop(game, "nobody let the battle begin");
            if (_events.Count >= MostEvents) End(game, "the mod does not read its events");
        }

        /// <summary>A guest's start, one step further: the save borrowed, and only then the battle.</summary>
        private void Ask(IBattleSyncGame game, double now)
        {
            if (now >= _deadline) { Drop(game, "the battle could not start in time: " + (_why ?? "the game did not answer")); return; }
            if (_driven || now < _next) return;
            if (!_lent)
            {
                if (_asked) return; // the answer is on its way
                _asked = Lend(game, out string refused);
                if (_asked) _borrows.Enqueue(Battle);
                else Drop(game, refused ?? "the save could not be borrowed");
                return;
            }
            if (!game.Borrowed) return; // it went back: the event that says why is on its way
            // whoever commanded somebody takes home what was won, and nothing is won in a duel
            if (_duel == null) game.Commanded(OwnMembers());
            var s = _start;
            var refusal = Ask(game, new FfxGame.BattleSyncStart { Scene = s.Label, FirstStrike = s.FirstStrike, EncounterA = s.A, EncounterB = s.B, Rules = s.Rules,
                Brnd = s.Brnd, Rnd = s.Rnd, Rnd2 = s.Rnd2, RandFixed = s.RandFixed });
            if (refusal != Refusal.None) { Refused(game, refusal, now); return; }
            _driven = true;
            if (_go) game.Go();
        }

        private void Refused(IBattleSyncGame game, Refusal why, double now)
        {
            _why = Say(why);
            _driven = false;
            _next = now + RetrySeconds;
            if (why == Refusal.NotBorrowed) _asked = _lent = false;
            else if (why != Refusal.Busy && why != Refusal.Locked && why != Refusal.InBattle) Drop(game, _why);
        }

        private static string Say(Refusal why) => why switch
        {
            Refusal.NoGame => NoGame,
            Refusal.Disarmed => "sharing is switched off",
            Refusal.BadStart => "the battle's start is wrong",
            Refusal.Rules => "this game does not play by its rules",
            Refusal.InBattle => "a battle runs",
            Refusal.Locked => "the game takes no battle now",
            Refusal.Busy => "a room change, a menu or a movie is in the way",
            Refusal.Pending => "another battle is on its way",
            Refusal.Game => UnknownBattle,
            Refusal.Replaced => "the game started something else instead",
            Refusal.NotBorrowed => "the player's own save is not kept",
            Refusal.NoControl => "the player is in a talk or a cutscene",
            _ => "the game refused it",
        };

        internal static string Say(FfxGame.BattleSyncUnfit why) => why switch
        {
            FfxGame.BattleSyncUnfit.Shape => "no menu makes such a command",
            FfxGame.BattleSyncUnfit.Command => "the actor does not have it now",
            FfxGame.BattleSyncUnfit.Cost => "the actor cannot pay for it now",
            FfxGame.BattleSyncUnfit.Argument => "what it uses is not to be had",
            FfxGame.BattleSyncUnfit.Target => "it cannot have those targets now",
            FfxGame.BattleSyncUnfit.Gil => "it cannot take that gil",
            _ => "the actor cannot do it now",
        };

        private void ReadBorrow(IBattleSyncGame game, double now)
        {
            string json = game.BorrowEvents();
            if (json == null) return;
            JArray all;
            try { all = JArray.Parse(json); }
            catch (JsonException) { return; }
            foreach (var e in all)
            {
                if (!_save.Take("[" + e.ToString(Formatting.None) + "]")) continue;
                switch ((string)e["kind"])
                {
                    case "borrowed":
                        (_held, _over) = (true, false);
                        if (_borrows.Count > 0) _heldFor = _borrows.Dequeue();
                        if (Mine) _lent = true;
                        break;
                    case "not_borrowed":
                        if (_borrows.Count > 0) _borrows.Dequeue();
                        if (!Mine) break;
                        _why = _save.NotBorrowed;
                        _asked = false;
                        _next = now + RetrySeconds;
                        break;
                    case "refused":
                        if (!string.IsNullOrEmpty(_save.Refusal)) Notice?.Invoke(_save.Refusal);
                        break;
                    case "restored":
                        _held = _over = false;
                        Push(new SharedBattleEvent { Kind = "restored", Battle = _heldFor, Text = _save.LastExit ?? "", Spoils = _save.LastSpoils });
                        if (Mine && _lent) Drop(game, "the player's own save went back first (" + _save.LastExit + ")");
                        break;
                }
            }
        }

        /// <summary>The newest answer is about the start that waits: no later question is open.</summary>
        private bool Mine => Phase == Phases.Asked && _asked && _borrows.Count == 0;

        private void ReadTap(IBattleSyncGame game, double now)
        {
            // more than the ring holds never come in one frame
            for (int round = 0; round < 16 && Role != Roles.None; round++)
            {
                int n = game.Events(_seen, _taps, out ulong lost);
                if (lost > 0) { End(game, "this game fell too far behind"); return; }
                for (int i = 0; i < n && Role != Roles.None; i++)
                {
                    _seen = _taps[i].Seq;
                    Take(game, _taps[i], now);
                }
                if (n < _taps.Length) return;
            }
        }

        private void Take(IBattleSyncGame game, in TapEvent e, double now)
        {
            if (_duel != null) ReadDuelsEnd(game, in e);
            if (e.Kind == TapEvent.Refused)
            {
                if (Phase == Phases.Asked && _driven) Refused(game, (Refusal)e.A, now);
                // one that a disarm took back is not the one that waits now: all that disarms here forgets it
                else if (_begun && e.A != (uint)Refusal.Disarmed)
                {
                    _begun = false;
                    Push(new SharedBattleEvent { Kind = "refused", Text = Say((Refusal)e.A) });
                }
                return;
            }
            if (e.Kind == TapEvent.Start)
            {
                _begun = false;
                // a guest's own battles are its own: only the one with the host's seed is shared
                if (Role == Roles.Guest ? Phase != Phases.Asked || !_driven || e.C != _digest || e.A != _start.Label : Phase != Phases.Armed) return;
                _native = e.Battle;
                Phase = Phases.Loading;
                (Turn, Actor, Hash) = (0, 0, 0);
                uint rules = Role == Roles.Guest ? _start.Rules : game.TryStart(out var from, null) ? from.Rules : Rules;
                _start = null;
                if (Role == Roles.Host) _startedAt = now;
                Push(new SharedBattleEvent { Kind = "starting", Battle = Battle, Label = e.A, FirstStrike = (int)e.B, Rules = rules });
                return;
            }
            if (Phase < Phases.Loading || e.Battle != _native) return;
            switch (e.Kind)
            {
                case TapEvent.Ready:
                    Phase = Phases.Loaded;
                    Push(new SharedBattleEvent { Kind = "loaded", Battle = Battle });
                    if (_duel != null) DuelLoaded(game);
                    break;
                case TapEvent.Began:
                    Phase = Phases.Running;
                    // something else let it go: the others are not there yet, and its random numbers are not theirs
                    if (e.C != 0) Drop(game, "the battle began before Go");
                    else Push(new SharedBattleEvent { Kind = "began", Battle = Battle });
                    break;
                case TapEvent.Turn:
                    NewTurn(in e);
                    Push(new SharedBattleEvent { Kind = "turn", Battle = Battle, Turn = Turn, Actor = Actor, Hash = Hash });
                    break;
                case TapEvent.Point:
                    Push(new SharedBattleEvent { Kind = "menu", Battle = Battle, Turn = e.TurnNumber, Actor = e.A, Point = e.MenuPoint,
                        Text = Word((Owner)e.B) });
                    break;
                case TapEvent.Command:
                    // what the player chose in the menu here; what came from the others they know
                    if (e.B == 1 || e.C != 1 || !HasSeat((int)e.A)) break;
                    _given.Add((e.TurnNumber, (int)e.A, e.MenuPoint));
                    if (e.B == 0 && game.TryCommand(e.Seq, out var c))
                        Push(new SharedBattleEvent { Kind = "local", Battle = Battle, Turn = c.TurnNumber, Actor = c.Actor, Point = c.MenuPoint,
                            Block = c.Block, Gil = c.Gil });
                    break;
                case TapEvent.Unfit:
                    // every game finds the same here, and each gives the plain command itself: a word from the host could
                    // come before another game is at this point, and be lost
                    var plain = game.Submit(_native, e.TurnNumber, e.A, e.MenuPoint, null, 0);
                    Push(new SharedBattleEvent { Kind = "unfit", Battle = Battle, Turn = e.TurnNumber, Actor = e.A, Point = e.MenuPoint,
                        Text = Say((FfxGame.BattleSyncUnfit)e.B) });
                    // without one the turn would wait for ever
                    if (plain == Reject.Full || plain == Reject.Bad) Drop(game, Full);
                    break;
                case TapEvent.End:
                    // not one the game threw away (another battle started over it, say): the borrow is not done with
                    _over = _held && (e.A == TapEvent.Victory || e.A == TapEvent.Escape || e.A == TapEvent.Defeat);
                    Over(ResultName(e.A), e.MenuPoint);
                    break;
                case TapEvent.Abandoned:
                    Over("left");
                    break;
            }
        }

        private void Over(string result, uint saveHash = 0)
        {
            Push(new SharedBattleEvent { Kind = "ended", Battle = Battle, Text = result, Turn = Turn, Hash = Hash, SaveHash = saveHash });
            Clear(Phases.Armed);
        }

        private static string ResultName(uint result) => result switch
        {
            TapEvent.Victory => "victory",
            TapEvent.Escape => "escape",
            TapEvent.Defeat => "defeat",
            TapEvent.Aborted => "aborted",
            _ => "unknown",
        };

        /// <summary>A seat's word in Lua.</summary>
        public static string Word(Owner owner) => owner switch
        {
            Owner.Local => "local",
            Owner.Remote => "remote",
            Owner.Host => "host",
            _ => "ai",
        };

        private void Push(SharedBattleEvent e)
        {
            // the player is told even when no mod is left to say it
            if (e.Kind == "fault") Notice?.Invoke((e.Duel != null ? "The duel is over: " : "You play this battle alone now: ") + e.Text);
            if (!_mute) _events.Enqueue(e);
        }

        /// <summary>FNV-1a 32 of the seed's 282 bytes, as the tap tells it with a battle's start.</summary>
        internal static uint SeedDigest(BattleStart s)
        {
            uint h = 0x811C9DC5;
            void Add(uint v, int bytes) { for (int i = 0; i < bytes; i++) h = unchecked((h ^ (byte)(v >> 8 * i)) * 0x01000193); }
            foreach (uint w in s.Brnd) Add(w, 4);
            Add(s.Rnd, 4);
            Add(s.Rnd2, 4);
            Add(s.RandFixed, 2);
            return h;
        }
    }
}
