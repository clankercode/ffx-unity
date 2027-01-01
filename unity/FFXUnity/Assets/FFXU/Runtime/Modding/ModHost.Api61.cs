// FFXU (lane B611, mp-battle-api): mod API 61 — `ffxu.battle_sync`, a battle this game shares with other players' games.
// A guest in one plays on the host's save, so it has a key of its own (`shared_battle = true` in mod.toml) on top of the
// network's two (`net = true`, and the player's Settings › Mods › "Allow network mods"). One mod at a time holds the
// battle, and however that mod goes the sharing ends with it.
using System;
using FFXU.Interop;
using MoonSharp.Interpreter;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace FFXU.Modding
{
    /// <summary>What API 61 asks of the runtime. A services object without it has no shared battles. Main thread only.</summary>
    public interface IModBattleSync
    {
        /// <summary>What of FFXU itself changes battles now (a booster, file mods, the enemy editor), or null.</summary>
        string BattleChanger();
        /// <summary>The game as a shared battle needs it, or null while none runs.</summary>
        IBattleSyncGame BattleGame { get; }
    }

    public sealed partial class ModHost
    {
        public const string BattleMissing = "shared battles are not available here";
        public const string BattleNotHeld = "this mod does not hold the shared battle";

        /// <summary>The mod that holds the battle, and the last one that did: a guest's save can outlast it, and what is said
        /// about it is said for that mod.</summary>
        private Mod _battleOwner, _battleLast;
        private readonly SharedBattle _battle = new SharedBattle();
        /// <summary>The battle (for the runtime and the tests).</summary>
        internal SharedBattle Battle => _battle;
        private IBattleSyncGame BattleGame => (_services as IModBattleSync)?.BattleGame;

        /// <summary>The mod that holds the shared battle, or null.</summary>
        public string BattleOwner => _battleOwner?.Id;

        /// <summary>Why <paramref name="m"/> may not share battles now, or null: the gate it has in common with API 63
        /// (<see cref="SharedBattleRefusal"/>), and a runtime that has them.</summary>
        internal string BattleRefusal(Mod m) =>
            SharedBattleRefusal(m) ?? (_services is IModBattleSync ? null : BattleMissing);

        /// <summary>The same for a call only the owner may make.</summary>
        private string BattleOwnerRefusal(Mod m) =>
            BattleRefusal(m) ?? (ReferenceEquals(_battleOwner, m) ? null : BattleNotHeld);

        /// <summary>
        /// What else changes battles here, named, or null. The other games of a shared battle would not have it, and
        /// the battles would come apart. A mod that plays the auto-battle is none: it steps aside
        /// (<see cref="SyncAutoBattleAside"/>).
        /// </summary>
        internal string BattleConflict()
        {
            foreach (var m in _mods)
                if (m.FileOverrides.Count > 0) return $"the mod {m.Name} replaces game files";
            return (_services as IModBattleSync)?.BattleChanger();
        }

        /// <summary>
        /// The file mods or the enemy editor's files in use, from the native summary (<c>ffxu_file_mods_summary</c>), or
        /// null. Which of their files matter to a battle is not known there, so any counts. The live files of Lua mods are
        /// in its count too: ask <see cref="BattleConflict"/>, which names those first.
        /// </summary>
        internal static string FileModConflict(string summary)
        {
            if (string.IsNullOrEmpty(summary)) return null;
            try
            {
                var all = JObject.Parse(summary);
                if ((bool?)all["enabled"] == true && all["mods"] is JArray { Count: > 0 } mods)
                {
                    string first = (string)mods[0]["name"] ?? (string)mods[0]["id"] ?? "?";
                    return mods.Count == 1 ? $"the file mod {first} replaces game files" : $"the file mod {first} and {mods.Count - 1} more replace game files";
                }
                int live = (int?)all["live_overrides"] ?? 0;
                return live > 0 ? $"the enemy editor's changes are in use ({live} files)" : null;
            }
            catch (Exception e) when (e is JsonException || e is InvalidCastException || e is ArgumentException || e is FormatException || e is OverflowException)
            {
                return null;
            }
        }

        public const string BattleNoLink = "the mod has no open link (ffxu.net.connect)";
        public const string BattleSharing = "Not during a shared multiplayer battle.";
        /// <summary>The most events one <c>poll</c> gives.</summary>
        public const int BattlePollEvents = 64;
        private const int WireSeats = Net.BattleStart.SeatCount;

        private void BattleNotice(string text)
        {
            if (_battleLast is { } m) Toast(m, ModToast(m.Name, text), true, text);
        }

        /// <summary>Whether a mod has armed the shared battles: nothing else may change battles then.</summary>
        internal bool BattleArmed => _battle.Role != SharedBattle.Roles.None;

        /// <summary>Adds API 61 (<c>ffxu.battle_sync</c>) to an API 61+ mod's <c>ffxu</c>.</summary>
        private void Api61(Mod m, Table ffxu)
        {
            var bs = new Table(m.Script);
            void Call(string name, int cost, Func<CallbackArguments, DynValue> run) =>
                bs.Set(name, DynValue.NewCallback((c, a) => { m.Budget.Charge(cost); return run(a); }, name));
            // a call only the owner may make; one that answers with a value (gives) says no with nil, why
            void Own(string name, int cost, Func<CallbackArguments, IBattleSyncGame, DynValue> run, bool gives = false) => Call(name, cost, a =>
            {
                var game = BattleGame;
                string refused = BattleOwnerRefusal(m) ?? (game is { Running: true } ? null : SharedBattle.NoGame);
                return refused == null ? run(a, game) : gives ? NilWith(refused) : Answer(refused);
            });
            Call("supported", 16, a => BattleSupported(m));
            Call("acquire", 8, a => Answer(BattleAcquire(m)));
            Call("release", 8, a => Answer(BattleRelease(m)));
            Own("arm", 32, (a, game) => Answer(BattleArm(m, a, game)));
            Own("set_seats", 32, (a, game) => Answer(_battle.Seat(game, BattleOwners(a.AsType(0, "set_seats", DataType.Table).Table))));
            Own("start_message", 64, (a, game) => BattleStartMessage(m, a.AsType(0, "start_message", DataType.Table).Table, game), gives: true);
            Call("read_start", 64, a =>
            {
                var s = BattleBody(m, a, "read_start", out string why);
                return s != null ? BattleStartTable(m, s) : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));
            });
            Own("apply_start", 64, (a, game) =>
            {
                var s = BattleBody(m, a, "apply_start", out string why);
                return Answer(s != null ? BattleConflict() ?? _battle.Apply(s, _clock()) : why);
            });
            Own("begin", 32, (a, game) => Answer(BattleBegin(a, game)));
            Own("go", 8, (a, game) => Answer(_battle.Go(game, BattleWhole(a, 0, "go", uint.MaxValue))));
            Own("command", 16, (a, game) =>
            {
                string text = a.AsType(2, "command", DataType.String).String;
                byte[] block = text.Length == FfxGame.BattleSyncCommandBlock ? Net.NetBytes.From(text) : null;
                if (block == null) return Answer($"a command has {FfxGame.BattleSyncCommandBlock} bytes, not {text.Length}");
                var gil = a.AsType(3, "command", DataType.Number, true);
                if (!gil.IsNil() && !(gil.Number >= 0 && gil.Number <= SaveBorrow.MaxGil && Math.Floor(gil.Number) == gil.Number)) return Answer("the gil is out of range");
                return Answer(BattleGive(a, "command", 4, game, block, gil.IsNil() ? 0 : (int)gil.Number));
            });
            Own("plain", 16, (a, game) => Answer(BattleGive(a, "plain", 2, game, null, 0)));
            // these two answer with a value, so a refusal is nil, why
            void Fiend(string name, Func<CallbackArguments, int, FfxGame.BattleFiendMove[], DynValue> run) => Call(name, 64, a =>
            {
                string refused = BattleOwnerRefusal(m);
                int actor = refused == null ? (int)BattleWhole(a, 0, name, 255) : 0;
                var game = BattleGame;
                var moves = refused == null && SharedBattle.IsFiend(actor) && game is { Running: true } ? game.Fiend(actor) : null;
                return moves != null ? run(a, actor, moves) : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(refused ?? SharedBattle.NoFiend));
            });
            Fiend("fiend", (a, actor, moves) => BattleFiend(m, actor, moves));
            Fiend("fiend_command", (a, actor, moves) =>
            {
                int id = (int)BattleWhole(a, 1, "fiend_command", 0xFFFF);
                byte[] block = SharedBattle.FiendCommand(moves, actor, id, BattleTargets(m, a.Count > 2 ? a[2] : DynValue.Nil), out string why);
                return block != null ? DynValue.NewString(Net.NetBytes.Text(block)) : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));
            });
            Call("poll", 8, a => BattlePoll(m, a.AsType(0, "poll", DataType.Number, true)));
            Call("status", 32, a => BattleStatus(m));
            Own("abort", 16, (a, game) => Answer(BattleAbort(game, Clip(a.AsType(0, "abort", DataType.String, true) is { Type: DataType.String } why ? NetLine(why.String) : "the mod ended it", 200))));
            if (m.Manifest.Api >= 64) Api64Battle(m, bs); // lane mp-overdrive: overdrive_result
            if (m.Manifest.Api >= DuelApi) DuelBattle(m, bs); // lane mp-duel-engine
            ffxu.Set("battle_sync", ReadOnly(m, bs, "ffxu.battle_sync"));
        }

        private static uint BattleWhole(CallbackArguments a, int at, string call, uint most)
        {
            double v = a.AsType(at, call, DataType.Number).Number;
            if (v >= 0 && v <= most && Math.Floor(v) == v) return (uint)v;
            throw new ScriptRuntimeException($"ffxu.battle_sync.{call}: argument {at + 1} must be a whole number 0..{most}");
        }

        /// <summary>The last argument, at <paramref name="last"/>, is <c>{ own = true, point = 2 }</c>, each if it is so.</summary>
        private string BattleGive(CallbackArguments a, string call, int last, IBattleSyncGame game, byte[] block, int gil)
        {
            bool own = false;
            uint point = 0;
            if (a.AsType(last, call, DataType.Table, true) is { Type: DataType.Table } options)
                foreach (var pair in options.Table.Pairs)
                    switch (pair.Key.Type == DataType.String ? pair.Key.String : "?")
                    {
                        case "own" when pair.Value.Type == DataType.Boolean: own = pair.Value.Boolean; break;
                        case "point" when pair.Value.Type == DataType.Number && pair.Value.Number >= 1 && pair.Value.Number <= SharedBattle.TurnsAhead
                                          && Math.Floor(pair.Value.Number) == pair.Value.Number:
                            point = (uint)pair.Value.Number;
                            break;
                        default: throw new ScriptRuntimeException($"ffxu.battle_sync.{call}: takes own (true or false) and point (1..{SharedBattle.TurnsAhead})");
                    }
            return _battle.Command(game, BattleWhole(a, 0, call, uint.MaxValue), (int)BattleWhole(a, 1, call, 255), point, block, gil, own);
        }

        /// <summary>
        /// <c>bs.begin(label [, first_strike])</c>: a battle of this game's own. A mod calls it for what another player did (a
        /// fiend touched them), so this player may be in the middle of anything: that is refused here, where FFXU's own menus,
        /// movies and loading screen are known, and again natively, now and when the battle is about to begin.
        /// </summary>
        private string BattleBegin(CallbackArguments a, IBattleSyncGame game)
        {
            double label = a.Count > 0 && a[0].Type == DataType.Number ? a[0].Number
                : throw new ScriptRuntimeException("ffxu.battle_sync.begin: takes a battle's label and who strikes first");
            var first = a.Count > 1 ? a[1] : DynValue.Nil;
            int strike = first.IsNil() ? -1 : Array.IndexOf(BattleStrikes, first.Type == DataType.String ? first.String : null) + 1;
            if (strike == 0) throw new ScriptRuntimeException("ffxu.battle_sync.begin: first_strike must be \"party\", \"fiends\" or nil");
            if (!BattleArmed) return SharedBattle.NotArmed;
            if (PlayerBusy() is { } busy) return busy;
            // a host's battle would wait for a Start that start_message then refuses; a guest's own is nobody else's
            if (_battle.Role == SharedBattle.Roles.Host && BattleConflict() is { } conflict) return conflict;
            // the label may be another player's word: one that is none is no error of the mod's
            if (!(label >= 0 && label <= uint.MaxValue) || Math.Floor(label) != label) return SharedBattle.UnknownBattle;
            return _battle.Begin(game, (uint)label, strike);
        }

        private DynValue BattleSupported(Mod m)
        {
            var t = new Table(m.Script);
            t.Set("parity1", DynValue.True);
            t.Set("parity2", DynValue.True); // lane B612
            t.Set("hash_no_cues", DynValue.True);
            t.Set("fiend_seats", DynValue.True);
            t.Set("overdrives", DynValue.True); // lane mp-overdrive (API 64)
            t.Set("duel_auto_life", DynValue.True); // lane mp-duel-hud-and-autolife: the block's flag 0x80
            // for FFXU players to compare: other tables, another battle. Nil before the game has read them.
            uint hash = BattleHash();
            if (hash != 0) t.Set("data_hash", DynValue.NewNumber(hash));
            return ReadOnly(m, t, "battle_sync.supported()");
        }

        // the digest, the game it is of, and the host's Version then
        private uint _battleHash;
        private IBattleSyncGame _battleHashOf;
        private int _battleHashAt;

        /// <summary>
        /// The digest of the running game's battle tables, 0 before it has read them. It reads five whole tables, so it is kept
        /// once it is there: for this game, and until a mod is loaded or stopped or changes its files
        /// (<see cref="ForgetBattleHash"/>). The game itself reads the tables once, before its first update.
        /// </summary>
        private uint BattleHash()
        {
            var game = BattleGame is { Running: true } running ? running : null;
            if (!ReferenceEquals(game, _battleHashOf) || _battleHashAt != Version) ForgetBattleHash();
            (_battleHashOf, _battleHashAt) = (game, Version);
            return _battleHash != 0 || game == null ? _battleHash : _battleHash = game.DataHash();
        }

        /// <summary>The game's files may be others now.</summary>
        private void ForgetBattleHash() => _battleHash = 0;

        private string BattleArm(Mod m, CallbackArguments a, IBattleSyncGame game)
        {
            var role = a.AsType(0, "arm", DataType.String, true);
            if (role.IsNil())
            {
                if (BattleArmed) _battle.End(game, "the mod let it go");
                SyncAutoBattleAside();
                return null;
            }
            if (role.String != "host" && role.String != "guest") throw new ScriptRuntimeException("ffxu.battle_sync.arm: role must be \"host\", \"guest\" or nil");
            uint rules = a.Count > 1 && !a[1].IsNil() ? BattleWhole(a, 1, "arm", 255) : 0;
            if (!InSession(m)) return BattleNoLink;
            string refused = BattleConflict() ?? _battle.Arm(game, role.String == "host" ? SharedBattle.Roles.Host : SharedBattle.Roles.Guest, rules);
            if (refused == null) _battleSession = m.NetLink.Info.Session;
            SyncAutoBattleAside(); // refused or not: a game that does not arm again is armed no more
            return refused;
        }

        /// <summary>The session of the owner's link the battles are shared in: with a new one the others are gone.</summary>
        private int _battleSession;
        /// <summary>The mod's link is up, or only broken for a moment (it resumes).</summary>
        private static bool InSession(Mod m) => m.NetLink is { Over: false, State: not Net.NetState.Connecting };

        /// <summary>The owners from <c>{ [slot] = "local" | "remote" | "ai" | "host" }</c>. A slot left out is "ai", and one the
        /// game has no menu point for (the wire names 31) is read and left out.</summary>
        private static FfxGame.BattleSyncOwner[] BattleOwners(Table t)
        {
            var owners = new FfxGame.BattleSyncOwner[FfxGame.BattleSyncSeats];
            foreach (var pair in t.Pairs)
            {
                int slot = BattleSlot(pair.Key, "set_seats");
                var owner = pair.Value.Type != DataType.String ? (FfxGame.BattleSyncOwner?)null : pair.Value.String switch
                {
                    "ai" => FfxGame.BattleSyncOwner.Game,
                    "local" => FfxGame.BattleSyncOwner.Local,
                    "remote" => FfxGame.BattleSyncOwner.Remote,
                    "host" => FfxGame.BattleSyncOwner.Host,
                    _ => null,
                };
                if (owner == null) throw new ScriptRuntimeException("ffxu.battle_sync.set_seats: a seat must be \"local\", \"remote\", \"ai\" or \"host\"");
                if (SharedBattle.HasSeat(slot)) owners[slot] = owner.Value;
            }
            return owners;
        }

        private static int BattleSlot(DynValue key, string call)
        {
            if (key.Type == DataType.Number && key.Number >= 0 && key.Number < WireSeats && Math.Floor(key.Number) == key.Number) return (int)key.Number;
            throw new ScriptRuntimeException($"ffxu.battle_sync.{call}: a seat's key must be an actor slot 0..{WireSeats - 1}");
        }

        private DynValue BattleStartMessage(Mod m, Table plan, IBattleSyncGame game)
        {
            uint battle = 0, flags = 0;
            var seats = new uint[WireSeats];
            uint Whole(DynValue v, uint most, string what) =>
                v.Type == DataType.Number && v.Number >= 0 && v.Number <= most && Math.Floor(v.Number) == v.Number ? (uint)v.Number
                    : throw new ScriptRuntimeException($"ffxu.battle_sync.start_message: {what} must be a whole number 0..{most}");
            foreach (var pair in plan.Pairs)
                switch (pair.Key.Type == DataType.String ? pair.Key.String : "?")
                {
                    case "battle": battle = Whole(pair.Value, uint.MaxValue, "battle"); break;
                    case "flags": flags = Whole(pair.Value, 255, "flags"); break;
                    case "seats":
                        if (pair.Value.Type != DataType.Table) throw new ScriptRuntimeException("ffxu.battle_sync.start_message: seats must be a table");
                        foreach (var seat in pair.Value.Table.Pairs) seats[BattleSlot(seat.Key, "start_message")] = Whole(seat.Value, uint.MaxValue, "a seat's player");
                        break;
                    default: throw new ScriptRuntimeException("ffxu.battle_sync.start_message: takes battle, flags and seats");
                }
            // asked again: the player may have switched a file mod on since the arm
            if (BattleConflict() is { } conflict) return DynValue.NewTuple(DynValue.Nil, DynValue.NewString(conflict));
            m.Budget.BeginHost(); // packing the save is the host's work
            try
            {
                byte[] body = _battle.StartMessage(game, battle, (byte)flags, seats, out string why);
                return body != null ? DynValue.NewString(Net.NetBytes.Text(body)) : DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));
            }
            finally { m.Budget.EndHost(); }
        }

        /// <summary>The Start in a message another player sent, or null with why.</summary>
        private static Net.BattleStart BattleBody(Mod m, CallbackArguments a, string call, out string why)
        {
            string text = a.AsType(0, call, DataType.String).String;
            if (text.Length > Net.StartCodec.MaxBody) { why = "the battle start is too long"; return null; }
            m.Budget.Charge(text.Length >> 4);
            m.Budget.BeginHost(); // unpacking the save is the host's work
            try
            {
                byte[] body = Net.NetBytes.From(text);
                if (body == null) { why = "it is no battle start"; return null; }
                return Net.StartCodec.Read(body, out why);
            }
            finally { m.Budget.EndHost(); }
        }

        /// <summary>What a mod may know of a start: never the save nor the random numbers.</summary>
        private DynValue BattleStartTable(Mod m, Net.BattleStart s)
        {
            var t = new Table(m.Script);
            t.Set("battle", DynValue.NewNumber(s.Battle));
            t.Set("label", DynValue.NewNumber(s.Label));
            t.Set("map", DynValue.NewNumber(s.Label >> 16));
            t.Set("formation", DynValue.NewNumber(s.Label & 0xFFFF));
            t.Set("flags", DynValue.NewNumber(s.Flags));
            t.Set("rules", DynValue.NewNumber(s.Rules));
            t.Set("first_strike", BattleStrike(s.FirstStrike));
            string why = SharedBattle.Unplayable(s);
            t.Set("playable", DynValue.NewBoolean(why == null));
            if (why != null) t.Set("why", DynValue.NewString(why));
            var seats = new Table(m.Script);
            for (int i = 0; i < s.Seats.Length; i++) SetSlot(seats, i, s.Seats[i]);
            t.Set("seats", ReadOnly(m, seats, "battle start seats"));
            if (m.Manifest.Api >= DuelApi) DuelStart(m, t, s); // lane mp-duel-engine
            return ReadOnly(m, t, "battle start");
        }

        /// <summary><c>t[slot] = value</c> as Lua reads it: <c>Table.Set(int)</c> puts the key 0 where no script finds it.</summary>
        private static void SetSlot(Table t, int slot, double value) => t.Set(DynValue.NewNumber(slot), DynValue.NewNumber(value));

        private static readonly string[] BattleScopeNames = { "one", "group", "side", "self", "none" };

        private DynValue BattleFiend(Mod m, int actor, FfxGame.BattleFiendMove[] moves)
        {
            DynValue Slots(uint bits)
            {
                var t = new Table(m.Script);
                int n = 0;
                for (int i = 0; i < FfxGame.BattleSyncSeats; i++) if ((bits >> i & 1) != 0) t.Set(++n, DynValue.NewNumber(i));
                m.Budget.Charge(n);
                return DynValue.NewTable(t);
            }
            var list = new Table(m.Script);
            uint reach = 0;
            for (int k = 0; k < moves.Length; k++)
            {
                var move = moves[k];
                var t = new Table(m.Script);
                t.Set("id", DynValue.NewNumber(move.Id));
                t.Set("name", DynValue.NewString(ResolveCommandName((uint)move.Id)));
                t.Set("mp", DynValue.NewNumber(move.Mp));
                t.Set("usable", DynValue.NewBoolean(move.Usable));
                t.Set("scope", DynValue.NewString((uint)move.Scope < BattleScopeNames.Length ? BattleScopeNames[(int)move.Scope] : "none"));
                var choices = new Table(m.Script);
                for (int c = 0; c < move.Targets.Length; c++)
                {
                    choices.Set(c + 1, Slots(move.Targets[c]));
                    if (move.Usable) reach |= move.Targets[c];
                }
                t.Set("targets", DynValue.NewTable(choices));
                list.Set(k + 1, DynValue.NewTable(t));
            }
            var fiend = new Table(m.Script);
            fiend.Set("actor", DynValue.NewNumber(actor));
            fiend.Set("moves", DynValue.NewTable(list));
            fiend.Set("targets", Slots(reach));
            return DynValue.NewTable(fiend);
        }

        /// <summary>A slot, a list of slots, or nil: as bits.</summary>
        private static uint BattleTargets(Mod m, DynValue v)
        {
            uint Bit(DynValue slot) => slot.Type == DataType.Number && Math.Floor(slot.Number) == slot.Number && slot.Number >= 0 && slot.Number < WireSeats
                && SharedBattle.HasSeat((int)slot.Number) ? 1u << (int)slot.Number
                : throw new ScriptRuntimeException("ffxu.battle_sync.fiend_command: targets must be an actor slot or a list of them");
            if (v.IsNil()) return 0;
            if (v.Type != DataType.Table) return Bit(v);
            uint bits = 0;
            foreach (var pair in v.Table.Pairs) { m.Budget.Charge(1); bits |= Bit(pair.Value); }
            return bits;
        }

        /// <summary>Who strikes first, as Lua says it: the game's 1 and 2.</summary>
        private static readonly string[] BattleStrikes = { "party", "fiends" };
        private static DynValue BattleStrike(int strike) =>
            strike >= 1 && strike <= BattleStrikes.Length ? DynValue.NewString(BattleStrikes[strike - 1]) : DynValue.Nil;

        private DynValue BattlePoll(Mod m, DynValue most)
        {
            if (!most.IsNil() && !(most.Number >= 1)) throw new ScriptRuntimeException("ffxu.battle_sync.poll: max must be 1 or more");
            int max = most.IsNil() ? BattlePollEvents : (int)Math.Min(most.Number, BattlePollEvents), n = 0;
            var list = new Table(m.Script);
            if (!ReferenceEquals(_battleOwner, m)) return DynValue.NewTable(list);
            while (n < max && _battle.TryTake(out var e))
            {
                m.Budget.Charge(8);
                list.Set(++n, DynValue.NewTable(BattleEventTable(m, e)));
            }
            return DynValue.NewTable(list);
        }

        private static Table BattleEventTable(Mod m, SharedBattleEvent e)
        {
            var t = new Table(m.Script);
            void Number(string name, double v) => t.Set(name, DynValue.NewNumber(v));
            void Text(string name, string v) => t.Set(name, DynValue.NewString(v ?? ""));
            Text("kind", e.Kind);
            Number("battle", e.Battle);
            switch (e.Kind)
            {
                case "starting":
                    Number("label", e.Label);
                    Number("rules", e.Rules);
                    t.Set("first_strike", BattleStrike(e.FirstStrike));
                    break;
                case "menu":
                    Number("turn", e.Turn);
                    Number("actor", e.Actor);
                    Number("point", e.Point);
                    Text("seat", e.Text);
                    break;
                case "local":
                    Number("turn", e.Turn);
                    Number("actor", e.Actor);
                    Number("point", e.Point);
                    Text("block", Net.NetBytes.Text(e.Block));
                    Number("gil", e.Gil);
                    break;
                case "unfit":
                    Number("turn", e.Turn);
                    Number("actor", e.Actor);
                    Number("point", e.Point);
                    Text("why", e.Text);
                    break;
                case "turn":
                    Number("turn", e.Turn);
                    Number("actor", e.Actor);
                    Number("hash", e.Hash);
                    break;
                case "ended":
                    Text("result", e.Text);
                    Number("turn", e.Turn);
                    Number("hash", e.Hash);
                    Number("save_hash", e.SaveHash);
                    break;
                case "restored":
                    Text("exit", e.Text);
                    var spoils = new Table(m.Script);
                    spoils.Set("gil", DynValue.NewNumber(e.Spoils.Gil));
                    var items = new Table(m.Script);
                    foreach (var item in e.Spoils.Items) items.Set(item.Key, DynValue.NewNumber(item.Value));
                    spoils.Set("items", DynValue.NewTable(items));
                    var ap = new Table(m.Script);
                    for (int i = 0; i < e.Spoils.Ap.Length; i++) if (e.Spoils.Ap[i] != 0) SetSlot(ap, i, e.Spoils.Ap[i]);
                    spoils.Set("ap", DynValue.NewTable(ap));
                    t.Set("spoils", DynValue.NewTable(spoils));
                    break;
                case "duel":
                    Number("turn", e.Turn);
                    DuelEnd(t, e.Duel);
                    t.Set("tell", DynValue.NewBoolean(e.Tell));
                    break;
                case "fault":
                case "refused":
                    Text("why", e.Text);
                    break;
            }
            return t;
        }

        private static readonly string[] BattlePhaseNames = { "off", "armed", "asked", "loading", "loaded", "running" };

        private DynValue BattleStatus(Mod m)
        {
            var t = new Table(m.Script);
            if (_battleOwner != null) t.Set("owner", DynValue.NewString(_battleOwner.Id));
            if (BattleArmed) t.Set("role", DynValue.NewString(_battle.Role == SharedBattle.Roles.Host ? "host" : "guest"));
            t.Set("phase", DynValue.NewString(BattlePhaseNames[(int)_battle.Phase]));
            t.Set("battle", DynValue.NewNumber(_battle.Battle));
            t.Set("turn", DynValue.NewNumber(_battle.Turn));
            t.Set("actor", DynValue.NewNumber(_battle.Actor));
            t.Set("hash", DynValue.NewNumber(_battle.Hash));
            t.Set("borrowed", DynValue.NewBoolean(BattleGame is { Running: true, Borrowed: true }));
            if (!BattleArmed && BattleConflict() is { } conflict) t.Set("conflict", DynValue.NewString(conflict));
            return DynValue.NewTable(t);
        }

        private string BattleAcquire(Mod m)
        {
            string refused = BattleRefusal(m);
            if (refused != null) return refused;
            if (_battleOwner != null && !ReferenceEquals(_battleOwner, m)) return "the shared battle is held by " + _battleOwner.Id;
            _battleOwner = _battleLast = m;
            return null;
        }

        private string BattleRelease(Mod m)
        {
            if (!ReferenceEquals(_battleOwner, m)) return BattleNotHeld;
            BattleLetGo();
            return null;
        }

        /// <summary>The owner is none any more, and nothing is shared.</summary>
        private void BattleLetGo()
        {
            _battle.End(BattleGame, null);
            _battle.Forget();
            _battleOwner = null;
            SyncAutoBattleAside();
        }

        /// <summary>The battle goes on alone. The role stays, unless the game does not arm again.</summary>
        private string BattleAbort(IBattleSyncGame game, string why)
        {
            string refused = _battle.Abort(game, why);
            SyncAutoBattleAside();
            return refused;
        }

        /// <summary>
        /// Every frame, the paused ones too. The sharing ends with what it hangs on: the player's switch, and the link to the
        /// other players.
        /// </summary>
        public void PollBattle()
        {
            if (_battleOwner != null)
            {
                if (BattleRefusal(_battleOwner) != null) BattleLetGo();
                else if (BattleArmed && (!InSession(_battleOwner) || _battleOwner.NetLink.Info.Session != _battleSession)) _battle.End(BattleGame, "the link to the other players is gone");
            }
            if (!_battle.Idle) _battle.Tick(BattleGame, _clock());
            SyncAutoBattleAside();
            TellAutoBattleAside();
        }

        /// <summary>The player leaves the shared battle (the Esc menu) and plays it on alone. False when none is shared.</summary>
        internal bool LeaveBattle() => BattleGame is { Running: true } game && BattleAbort(game, "the player left the shared battle") == null;

        /// <summary>The mod stops, for whatever reason: a battle it holds is let go of.</summary>
        private void StopApi61(Mod m)
        {
            if (ReferenceEquals(_battleOwner, m)) BattleLetGo();
        }
    }
}
