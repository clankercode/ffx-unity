// FFXU (lane B611, mp-battle-api): the game behind a shared battle, for the tests. It keeps the native side's rules that
// the order of the calls hangs on: requests are served at the next update and in their order, a battle of another player
// needs a borrowed save, and a borrowed save goes back only when no battle runs and its results are closed.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using Newtonsoft.Json.Linq;
using Owner = FFXU.Interop.FfxGame.BattleSyncOwner;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;
using Reject = FFXU.Interop.FfxGame.BattleSyncReject;
using TapEvent = FFXU.Interop.FfxGame.BattleSyncEvent;

namespace FFXU.Tests
{
    internal sealed partial class BattleSyncFakeGame : IBattleSyncGame
    {
        /// <summary>Every call that asks for something, in order.</summary>
        public readonly List<string> Calls = new List<string>();
        public bool Running { get; set; } = true;
        /// <summary>The live save block, and the player's own for comparing.</summary>
        public byte[] Save = Block(1);
        public readonly byte[] Own = Block(1);
        public bool Armed, Enforced, Held, InBattle, AtBarrier, ArmRefused;
        public uint Rules;
        public Owner[] Seats = new Owner[FfxGame.BattleSyncSeats];
        /// <summary>Answers for the next calls, then the usual one again.</summary>
        public readonly Queue<string> BorrowRefusals = new Queue<string>();
        public readonly Queue<Refusal> DriveRefusals = new Queue<Refusal>(), LateRefusals = new Queue<Refusal>(), BeginRefusals = new Queue<Refusal>();
        /// <summary>The one battle this game knows by its label, and the battles of its own it was asked to begin.</summary>
        public const uint KnownLabel = 0x00460004;
        public readonly List<(uint Label, int Strike)> Begun = new List<(uint, int)>();
        public Reject SubmitAnswer;
        public readonly List<(uint Turn, uint Actor, uint Point, byte[] Block, int Gil)> Submitted = new List<(uint, uint, uint, byte[], int)>();
        /// <summary>Battles asked for without a borrow: none, ever.</summary>
        public int Unborrowed;
        public uint Hash = 0x1234;
        public ulong Lost;
        /// <summary>The running battle is a shared one: seats count, and turns wait.</summary>
        public bool Shared => _shared;

        private readonly Queue<Action> _jobs = new Queue<Action>();
        private readonly List<TapEvent> _taps = new List<TapEvent>();
        private readonly Dictionary<ulong, FfxGame.BattleSyncCommand> _commands = new Dictionary<ulong, FfxGame.BattleSyncCommand>();
        private readonly JArray _told = new JArray();
        private FfxGame.BattleSyncStart _start;
        private byte[] _kept, _startSave;
        private bool _returning, _go, _shared, _tapped;
        /// <summary>How the battle on the borrowed save ended, while its results are open.</summary>
        private string _exit;
        private uint _battle, _turn;
        private int _disarms;
        /// <summary>What the monsters can do.</summary>
        public readonly Dictionary<int, FfxGame.BattleFiendMove[]> Fiends = new Dictionary<int, FfxGame.BattleFiendMove[]>();

        public static byte[] Block(int seed)
        {
            var b = new byte[FfxGame.BattleSyncBlock];
            for (int i = 0; i < b.Length; i++) b[i] = (byte)(seed * 31 + i * 7 % 251);
            return b;
        }

        // ---- the game's own time -------------------------------------------------------------------------------------

        /// <summary>One update: what was asked for is served.</summary>
        public void Step()
        {
            for (int n = _jobs.Count; n > 0; n--) _jobs.Dequeue()();
            if (_returning && !InBattle && !Results) GiveBack("abort");
        }

        /// <summary>The results screen of the battle is open: the borrowed save stays until it is closed.</summary>
        public bool Results { get; private set; }
        /// <summary>Set: an ask for the save that comes after the battle's end costs what was won. The native side does not do
        /// that; with this a test sees whether one was sent at all.</summary>
        public bool LateReturnCosts;
        /// <summary>How the last borrow ended: "win" is the one that pays.</summary>
        public string LastExit { get; private set; }

        private void GiveBack(string exit)
        {
            (_returning, Results, _exit) = (false, false, null);
            if (_kept == null) return;
            LastExit = exit;
            Save = _kept;
            _kept = null;
            _told.Add(JObject.Parse("{\"kind\":\"restored\",\"exit\":\"" + exit + "\",\"spoils\":" + (exit == "win" && Pays ? "{\"gil\":120,\"items\":[[8192,2]],\"ap\":[[0,12],[1,34]]}" : "{}") + "}"));
        }

        private void Tell(uint kind, uint a = 0, uint b = 0, uint c = 0, uint point = 0) =>
            _taps.Add(new TapEvent { Seq = (ulong)_taps.Count + 1, Kind = kind, Battle = _battle, TurnNumber = _turn, A = a, B = b, C = c, MenuPoint = point });

        /// <summary>A battle of this game's own (a random one, say).</summary>
        public void OwnBattle(uint scene = 0x00460005, uint rules = 1, int strike = -1)
        {
            var s = new FfxGame.BattleSyncStart { Scene = scene, FirstStrike = strike, EncounterA = 1, EncounterB = 3, Rules = rules, Brnd = new uint[68], Rnd = 5, Rnd2 = 6, RandFixed = 7 };
            for (uint i = 0; i < 68; i++) s.Brnd[i] = i * 3;
            Begin(s, (byte[])Save.Clone(), Held);
        }

        private void Begin(FfxGame.BattleSyncStart s, byte[] save, bool held)
        {
            _battle++;
            _turn = 0;
            s.Battle = _battle;
            (_start, _startSave) = (s, save);
            (InBattle, _shared) = (true, held);
            if (!(_tapped = Armed)) return;
            Tell(TapEvent.Start, s.Scene, (uint)s.FirstStrike, Digest(s));
            AtBarrier = held;
        }

        public void Loaded()
        {
            if (_shared) Tell(TapEvent.Ready);
            if (_go || !_shared) Began();
        }

        private void Began(uint early = 0)
        {
            AtBarrier = _go = false;
            Tell(TapEvent.Began, 0, 1, early);
        }
        public void BeginsEarly() => Began(1);

        public void Turn(uint actor, uint hash) { _turn++; _points.Clear(); Tell(TapEvent.Turn, actor, hash); }
        public void Point(uint actor) { _points[actor] = At(actor, 0) + 1; Tell(TapEvent.Point, actor, (uint)Seats[actor], 0, _points[actor]); }
        private readonly Dictionary<uint, uint> _points = new Dictionary<uint, uint>();
        private uint At(uint actor, uint none) => _points.TryGetValue(actor, out uint n) ? n : none;
        /// <summary>The command that waits for this menu point is none the actor could have been given now.</summary>
        public void Unfit(uint actor, FfxGame.BattleSyncUnfit why) => Tell(TapEvent.Unfit, actor, (uint)why, 0, At(actor, 1));
        /// <summary>The player here chooses for an actor.</summary>
        public void Choose(uint actor, byte[] block, int gil = 0)
        {
            Tell(TapEvent.Command, actor, 0, 1, At(actor, 1));
            ulong seq = (ulong)_taps.Count;
            _commands[seq] = new FfxGame.BattleSyncCommand { Seq = seq, Battle = _battle, TurnNumber = _turn, MenuPoint = At(actor, 1), Actor = actor, Gil = gil, Taken = 1, Block = block };
        }

        /// <summary>Of the save its battles leave, as an End event has it.</summary>
        public uint SaveHash = 0x9BB2809F;

        /// <summary>The battle is over. <paramref name="results"/>: its results screen stays open until <see cref="CloseResults"/>.</summary>
        public void Over(uint result = TapEvent.Victory, string exit = "win", bool results = false)
        {
            (InBattle, AtBarrier, _go, _shared) = (false, false, false, false);
            if (_tapped) Tell(TapEvent.End, result, point: SaveHash);
            _tapped = false;
            if (_kept == null) return;
            _exit = _returning ? "abort" : exit;
            Results = results;
            if (!results) GiveBack(_exit);
        }

        public void CloseResults() => GiveBack(_exit);

        /// <summary>A load or the title: the game leaves the battle, and the player's own save is back at once.</summary>
        public void Leave(string exit)
        {
            bool held = AtBarrier;
            (InBattle, AtBarrier, _go, _shared) = (false, false, false, false);
            _jobs.Clear();
            if (_tapped) Tell(held ? TapEvent.Abandoned : TapEvent.End, held ? 0u : TapEvent.Aborted);
            _tapped = false;
            GiveBack(exit);
        }

        /// <summary>The save writers' guard says something to the player.</summary>
        public void SaveRefused(string text) => _told.Add(new JObject { ["kind"] = "refused", ["writer"] = "quick save", ["text"] = text });

        private static uint Digest(in FfxGame.BattleSyncStart s)
        {
            var b = new Modding.Net.BattleStart { Rnd = s.Rnd, Rnd2 = s.Rnd2, RandFixed = (ushort)s.RandFixed };
            Array.Copy(s.Brnd, b.Brnd, 68);
            return SharedBattle.SeedDigest(b);
        }

        // ---- the calls -----------------------------------------------------------------------------------------------

        public bool Arm(bool on, uint rules)
        {
            Calls.Add(on ? "arm " + rules : "arm off");
            if (on && ArmRefused) return false;
            Armed = on;
            Rules = rules;
            if (on) return true;
            _disarms++;
            (Held, Seats) = (false, new Owner[FfxGame.BattleSyncSeats]);
            if (AtBarrier) (AtBarrier, _go) = (false, false);
            if (_tapped) Tell(TapEvent.End, TapEvent.Unknown);
            _shared = _tapped = false;
            return true;
        }

        public void Enforce(bool on) { Calls.Add(on ? "enforce" : "enforce off"); Enforced = on; }
        public bool Hold(bool on) { Calls.Add(on ? "hold" : "hold off"); Held = on && Armed; return Armed; }

        public bool Go()
        {
            Calls.Add("go");
            if (_go || !AtBarrier && _jobs.Count == 0) return false;
            _go = true;
            if (AtBarrier && _taps.Last().Kind == TapEvent.Ready) Began();
            return true;
        }

        public bool Seat(Owner[] owners)
        {
            Calls.Add("seats");
            if (Armed) Seats = (Owner[])owners.Clone();
            return Armed;
        }

        public Refusal Drive(in FfxGame.BattleSyncStart start, byte[] save)
        {
            Calls.Add("drive");
            if (!Armed) return Refusal.Disarmed;
            if (!Borrowed) Unborrowed++;
            if (DriveRefusals.Count > 0) return DriveRefusals.Dequeue();
            var s = start;
            var block = (byte[])save.Clone();
            int armed = _disarms;
            _jobs.Enqueue(() =>
            {
                if (!Armed || armed != _disarms) return; // a disarm takes back what was asked for
                if (LateRefusals.Count > 0) { Tell(TapEvent.Refused, (uint)LateRefusals.Dequeue()); return; }
                if (!Borrowed) { Tell(TapEvent.Refused, (uint)Refusal.NotBorrowed); return; }
                Save = block;
                Begin(s, block, true);
            });
            return Refusal.None;
        }

        public Refusal Begin(uint label, int firstStrike)
        {
            Calls.Add("begin");
            if (!Armed) return Refusal.Disarmed;
            if (InBattle) return Refusal.InBattle;
            if (BeginRefusals.Count > 0) return BeginRefusals.Dequeue();
            if (label != KnownLabel) return Refusal.Game;
            Begun.Add((label, firstStrike));
            int armed = _disarms;
            _jobs.Enqueue(() =>
            {
                if (!Armed || armed != _disarms) return;
                if (LateRefusals.Count > 0) { Tell(TapEvent.Refused, (uint)LateRefusals.Dequeue()); return; }
                OwnBattle(label, Rules, firstStrike);
            });
            return Refusal.None;
        }

        public Reject Submit(uint battle, uint turn, uint actor, uint point, byte[] block, int gil)
        {
            Calls.Add("submit");
            if (battle != _battle || !InBattle) return Reject.NoBattle;
            if (SubmitAnswer == Reject.None) Submitted.Add((turn, actor, point, block, gil));
            return SubmitAnswer;
        }

        public bool TryStart(out FfxGame.BattleSyncStart start, byte[] save)
        {
            start = _start;
            if (_battle == 0) return false;
            if (save != null) _startSave.CopyTo(save, 0);
            return true;
        }

        public bool TryCommand(ulong seq, out FfxGame.BattleSyncCommand command) => _commands.TryGetValue(seq, out command);

        public int Events(ulong after, TapEvent[] buffer, out ulong lost)
        {
            lost = Lost;
            int n = 0;
            for (int i = (int)after; i < _taps.Count && n < buffer.Length; i++) buffer[n++] = _taps[i];
            return n;
        }

        public bool Borrowed => _kept != null;

        public bool Borrow(byte[] save, out string why)
        {
            Calls.Add("borrow");
            why = null;
            var host = (byte[])save.Clone();
            _jobs.Enqueue(() =>
            {
                if (BorrowRefusals.Count > 0 || InBattle || Results)
                {
                    _told.Add(new JObject { ["kind"] = "not_borrowed", ["text"] = InBattle ? "a battle runs" : Results ? "the last shared battle is not over yet" : BorrowRefusals.Dequeue() });
                    return;
                }
                _kept ??= Save;
                Save = host;
                _told.Add(new JObject { ["kind"] = "borrowed" });
            });
            return true;
        }

        public void Commanded(int characters) => Calls.Add("commanded " + characters);
        public void ReturnSave()
        {
            Calls.Add("return");
            _jobs.Enqueue(() =>
            {
                // after the battle's end it changes nothing: the save goes back by itself, with what was won
                if (_kept == null || _exit != null && !LateReturnCosts) return;
                _returning = true;
                if (_exit != null) _exit = "abort";
            });
        }

        public string BorrowEvents()
        {
            if (_told.Count == 0) return null;
            string text = _told.ToString();
            _told.Clear();
            return text;
        }

        /// <summary>How often the tables were digested.</summary>
        public int Hashed;
        public uint DataHash() { Hashed++; return Hash; }
        public FfxGame.BattleFiendMove[] Fiend(int actor) => Fiends.TryGetValue(actor, out var moves) ? moves : null;
    }
}
