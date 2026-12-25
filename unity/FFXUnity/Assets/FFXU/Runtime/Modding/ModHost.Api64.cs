// FFXU (lane mp-overdrive): mod API 64 — `ffxu.overdrive_sync`, the Overdrives of a battle shared with other players.
// The player who commands Tidus, Auron, Wakka or Lulu plays the mini-game; every other game holds the Overdrive, with
// nothing to press, until that player's result is applied. One mod at a time holds this, and however it goes, what is
// held goes with it: the native side lets go of it at once, and by itself when nobody speaks to it for 10 s.
using System;
using FFXU.Interop;
using MoonSharp.Interpreter;

namespace FFXU.Modding
{
    /// <summary>The running game as the Overdrive sync needs it: each call is one of FfxGame's.</summary>
    public interface IOverdriveSyncGame
    {
        bool Running { get; }
        bool Arm(bool on, uint timeoutMs);
        bool Actors(uint mask);
        void Heartbeat();
        bool State(out FfxGame.OverdriveSyncState state);
        bool Event(ulong after, out FfxGame.OverdriveSyncEvent one, out ulong lost);
        FfxGame.OverdriveInjected Limit(uint battle, in OverdriveLimit l);
        FfxGame.OverdriveInjected Reel(uint battle, in OverdriveReel r);
    }

    /// <summary>What API 64 asks of the runtime. A services object without it syncs nothing.</summary>
    public interface IModOverdrives
    {
        /// <summary>The game, or null while none runs.</summary>
        IOverdriveSyncGame OverdriveGame { get; }
    }

    internal sealed class OverdriveSyncGame : IOverdriveSyncGame
    {
        internal readonly FfxGame Game;
        internal OverdriveSyncGame(FfxGame game) => Game = game;

        public bool Running => Game.IsRunning;
        public bool Arm(bool on, uint timeoutMs) => Game.ArmOverdriveSync(on, timeoutMs);
        public bool Actors(uint mask) => Game.SetOverdriveRole(FfxGame.OverdriveRole.Seats) && Game.SetOverdriveActors(mask);
        public void Heartbeat() => Game.OverdriveHeartbeat();
        public bool State(out FfxGame.OverdriveSyncState state) => Game.TryOverdriveSync(out state);
        public bool Event(ulong after, out FfxGame.OverdriveSyncEvent one, out ulong lost) => Game.TryOverdriveEvent(after, out one, out lost);
        public FfxGame.OverdriveInjected Limit(uint battle, in OverdriveLimit l) => Game.InjectLimit(battle, l.Chr, l.Seq, l.Count, l.X, l.Y);
        public FfxGame.OverdriveInjected Reel(uint battle, in OverdriveReel r) =>
            Game.InjectReel(battle, OverdriveSyncCodec.Wakka, r.Seq, r.Symbols, r.Time, r.Start, r.Brnd);
    }

    public sealed partial class ModHost
    {
        public const string OverdriveMissing = "shared battles are not available here";
        public const string OverdriveNoGame = "the game is not running";
        public const string OverdriveNotHeld = "this mod does not hold the overdrives";
        public const string OverdriveNoBattle = "that battle is not shared here";

        /// <summary>
        /// Why <paramref name="m"/> may not sync Overdrives now, or null: the gate of every call that changes battles for
        /// players together (<see cref="SharedBattleRefusal"/>), and a runtime that has them.
        /// </summary>
        internal string OverdriveRefusal(Mod m) =>
            SharedBattleRefusal(m) ?? (_services is IModOverdrives ? null : OverdriveMissing);

        public sealed partial class Mod
        {
            /// <summary>API 64: why the mod no longer holds the Overdrives, until its next <c>poll</c>.</summary>
            internal string OverdrivesLost;
        }

        /// <summary>The most events one <c>poll</c> gives: what the native side keeps.</summary>
        public const int OverdrivePollEvents = 32;
        private const int OverdriveCharacters = 7;

        private Mod _overdriveOwner;
        /// <summary>The last event the owner was given.</summary>
        private ulong _overdriveSeen;
        private uint _overdriveTimeout;
        /// <summary>The native battles the mod named, with the room's number: the newest, and the one before (its last events
        /// may still be waiting).</summary>
        private (uint Native, uint Room)? _overdriveBattle, _overdriveBattleBefore;

        private IOverdriveSyncGame OverdriveGame => (_services as IModOverdrives)?.OverdriveGame is { Running: true } game ? game : null;

        /// <summary>The mod that holds the Overdrives, or null.</summary>
        public string OverdriveOwner => _overdriveOwner?.Id;

        private string OverdriveOwnerRefusal(Mod m) =>
            OverdriveRefusal(m) ?? (ReferenceEquals(_overdriveOwner, m) ? null : OverdriveNotHeld);

        /// <summary>Adds API 64 (<c>ffxu.overdrive_sync</c>) to an API 64+ mod's <c>ffxu</c>.</summary>
        private void Api64(Mod m, Table ffxu)
        {
            var od = new Table(m.Script);
            void Call(string name, int cost, Func<CallbackArguments, DynValue> run) =>
                od.Set(name, DynValue.NewCallback((c, a) => { m.Budget.Charge(cost); return run(a); }, name));
            // these answer with a value, so a refusal is nil, why
            void Value(string name, int cost, Func<CallbackArguments, DynValue> run) =>
                Call(name, cost, a => OverdriveRefusal(m) is { } refused ? OverdriveNone(refused) : run(a));

            Call("arm", 32, a => Answer(OverdriveArm(m, a.AsType(0, "arm", DataType.Table).Table)));
            Call("disarm", 8, a =>
            {
                if (!ReferenceEquals(_overdriveOwner, m)) return Answer(OverdriveRefusal(m) ?? OverdriveNotHeld);
                OverdriveLetGo(null);
                return DynValue.True;
            });
            Call("apply_result", 32, a => Answer(OverdriveApply(m, a.AsType(0, "apply_result", DataType.String).String)));
            Call("poll", 8, a => OverdrivePoll(m, a.AsType(0, "poll", DataType.Number, true)));
            Call("status", 16, a => OverdriveStatus(m));
            Value("encode_limit", 16, a =>
            {
                var t = a.AsType(0, "encode_limit", DataType.Table).Table;
                var limit = new OverdriveLimit
                {
                    Battle = (uint)OverdriveWhole(t, "encode_limit", "battle", 0, uint.MaxValue), Chr = (byte)OverdriveWhole(t, "encode_limit", "chr", 0, 255),
                    Seq = (int)OverdriveWhole(t, "encode_limit", "seq", int.MinValue, int.MaxValue),
                    Count = (int)OverdriveWhole(t, "encode_limit", "count", int.MinValue, int.MaxValue),
                    X = (float)OverdriveNumber(t, "encode_limit", "x"), Y = (float)OverdriveNumber(t, "encode_limit", "y"),
                };
                return OverdriveBody(OverdriveSyncCodec.Write(limit, out string why), why);
            });
            Value("encode_reel", 96, a =>
            {
                var t = a.AsType(0, "encode_reel", DataType.Table).Table;
                if (OverdriveWhole(t, "encode_reel", "chr", 0, 255) != OverdriveSyncCodec.Wakka) return OverdriveNone("chr must be 4 (Wakka)");
                var reel = new OverdriveReel
                {
                    Battle = (uint)OverdriveWhole(t, "encode_reel", "battle", 0, uint.MaxValue),
                    Seq = (int)OverdriveWhole(t, "encode_reel", "seq", int.MinValue, int.MaxValue),
                    Time = (float)OverdriveNumber(t, "encode_reel", "time"), Start = (float)OverdriveNumber(t, "encode_reel", "start"),
                    Symbols = Array.ConvertAll(OverdriveList(t, "symbols", OverdriveSyncCodec.Symbols, 255), v => (byte)v),
                    Brnd = OverdriveList(t, "brnd", OverdriveSyncCodec.Words, uint.MaxValue),
                };
                return OverdriveBody(OverdriveSyncCodec.Write(reel, out string why), why);
            });
            Value("decode_limit", 16, a =>
            {
                byte[] body = OverdriveBytes(a.AsType(0, "decode_limit", DataType.String).String);
                if (!OverdriveSyncCodec.TryRead(body, out OverdriveLimit l, out string why)) return OverdriveNone(why);
                var t = OverdriveHead(m, l.Battle, l.Chr, l.Seq);
                t.Set("count", DynValue.NewNumber(l.Count));
                t.Set("x", DynValue.NewNumber(l.X));
                t.Set("y", DynValue.NewNumber(l.Y));
                return DynValue.NewTable(t);
            });
            Value("decode_reel", 96, a =>
            {
                byte[] body = OverdriveBytes(a.AsType(0, "decode_reel", DataType.String).String);
                if (!OverdriveSyncCodec.TryRead(body, out OverdriveReel r, out string why)) return OverdriveNone(why);
                var t = OverdriveHead(m, r.Battle, OverdriveSyncCodec.Wakka, r.Seq);
                var symbols = new Table(m.Script);
                for (int i = 0; i < r.Symbols.Length; i++) symbols.Set(i + 1, DynValue.NewNumber(r.Symbols[i]));
                var words = new Table(m.Script);
                for (int i = 0; i < r.Brnd.Length; i++) words.Set(i + 1, DynValue.NewNumber(r.Brnd[i]));
                t.Set("symbols", DynValue.NewTable(symbols));
                t.Set("time", DynValue.NewNumber(r.Time));
                t.Set("start", DynValue.NewNumber(r.Start));
                t.Set("brnd", DynValue.NewTable(words));
                return DynValue.NewTable(t);
            });
            ffxu.Set("overdrive_sync", ReadOnly(m, od, "ffxu.overdrive_sync"));
        }

        /// <summary>Adds API 64's call to the <c>ffxu.battle_sync</c> table before it is sealed: <c>overdrive_result(body)</c> is
        /// <c>ffxu.overdrive_sync.apply_result(body)</c>.</summary>
        private void Api64Battle(Mod m, Table bs) => bs.Set("overdrive_result", DynValue.NewCallback((c, a) =>
        {
            m.Budget.Charge(32);
            return Answer(OverdriveApply(m, a.AsType(0, "overdrive_result", DataType.String).String));
        }, "overdrive_result"));

        // ---- arguments and answers ------------------------------------------------------------------------------------

        private static DynValue OverdriveNone(string why) => DynValue.NewTuple(DynValue.Nil, DynValue.NewString(why));

        private static DynValue OverdriveBody(byte[] body, string why) =>
            body != null ? DynValue.NewString(Net.NetBytes.Text(body)) : OverdriveNone(why);

        /// <summary>The bytes of a message, or null for one that can be none of these.</summary>
        private static byte[] OverdriveBytes(string text) => text.Length <= OverdriveSyncCodec.ReelBytes ? Net.NetBytes.From(text) : null;

        private static double OverdriveNumber(Table t, string call, string name) =>
            t.Get(name) is { Type: DataType.Number } v ? v.Number : throw new ScriptRuntimeException($"ffxu.overdrive_sync.{call}: {name} must be a number");

        private static double OverdriveWhole(Table t, string call, string name, double least, double most)
        {
            double v = OverdriveNumber(t, call, name);
            return v >= least && v <= most && Math.Floor(v) == v ? v
                : throw new ScriptRuntimeException($"ffxu.overdrive_sync.{call}: {name} must be a whole number {least:F0}..{most:F0}");
        }

        private static uint[] OverdriveList(Table t, string name, int length, uint most)
        {
            var list = new uint[length];
            if (t.Get(name) is not { Type: DataType.Table } v || v.Table.Length != length)
                throw new ScriptRuntimeException($"ffxu.overdrive_sync.encode_reel: {name} must be a list of {length} numbers");
            for (int i = 0; i < length; i++)
                list[i] = v.Table.Get(i + 1) is { Type: DataType.Number } n && n.Number >= 0 && n.Number <= most && Math.Floor(n.Number) == n.Number ? (uint)n.Number
                    : throw new ScriptRuntimeException($"ffxu.overdrive_sync.encode_reel: {name}[{i + 1}] must be a whole number 0..{most}");
            return list;
        }

        private static Table OverdriveHead(Mod m, uint? battle, uint chr, int seq)
        {
            var t = new Table(m.Script);
            if (battle is { } b) t.Set("battle", DynValue.NewNumber(b));
            t.Set("chr", DynValue.NewNumber(chr));
            t.Set("seq", DynValue.NewNumber(seq));
            return t;
        }

        // ---- the sync -------------------------------------------------------------------------------------------------

        private string OverdriveArm(Mod m, Table options)
        {
            uint mask = 0, timeout = 0;
            uint? room = null;
            bool seats = false;
            foreach (var pair in options.Pairs)
                switch (pair.Key.Type == DataType.String ? pair.Key.String : "?")
                {
                    case "actors" when pair.Value.Type == DataType.Table:
                        seats = true;
                        foreach (var actor in pair.Value.Table.Pairs)
                        {
                            double v = actor.Value.Type == DataType.Number ? actor.Value.Number : -1;
                            if (!(v >= 0 && v < OverdriveCharacters && Math.Floor(v) == v)) throw new ScriptRuntimeException("ffxu.overdrive_sync.arm: actors must be a list of characters 0..6");
                            mask |= 1u << (int)v;
                        }
                        break;
                    case "battle": room = (uint)OverdriveWhole(options, "arm", "battle", 0, uint.MaxValue); break;
                    case "timeout":
                        double seconds = OverdriveNumber(options, "arm", "timeout");
                        if (!(seconds >= 1 && seconds <= 600)) return "the timeout must be 1 to 600 seconds";
                        timeout = (uint)(seconds * 1000);
                        break;
                    default: throw new ScriptRuntimeException("ffxu.overdrive_sync.arm: takes actors (a list), battle and timeout");
                }
            if (!seats) throw new ScriptRuntimeException("ffxu.overdrive_sync.arm: needs actors, the characters played here (a list, empty for none)");
            return OverdriveRefusal(m) ?? OverdriveArm(m, mask, room, timeout);
        }

        /// <summary>
        /// <paramref name="m"/> holds the Overdrives, with <paramref name="mask"/> the characters played here and
        /// <paramref name="room"/> the room's number for the battle that runs synced, else for the next one.
        /// </summary>
        private string OverdriveArm(Mod m, uint mask, uint? room, uint timeout)
        {
            if (_overdriveOwner != null && !ReferenceEquals(_overdriveOwner, m)) return "the overdrives are held by " + _overdriveOwner.Id;
            if (OverdriveGame is not { } game || !game.State(out var s)) return OverdriveNoGame;
            // the seats first: a window may open as soon as it is armed
            if (!game.Actors(mask)) return OverdriveMissing;
            bool again = _overdriveOwner != null && s.Armed != 0 && _overdriveTimeout == timeout;
            if (!again && !game.Arm(true, timeout)) return OverdriveMissing;
            if (_overdriveOwner == null) { _overdriveSeen = s.Events; m.OverdrivesLost = null; }
            _overdriveOwner = m;
            _overdriveTimeout = timeout;
            if (room is { } number)
            {
                uint native = s.Running != 0 ? s.Battle : unchecked(s.Battle + 1);
                if (_overdriveBattle is { } last && last.Native != native) _overdriveBattleBefore = last;
                _overdriveBattle = (native, number);
            }
            return null;
        }

        /// <summary>The room's number for a native battle, or null when the mod named none.</summary>
        private uint? OverdriveRoom(uint native) =>
            _overdriveBattle is { } b && b.Native == native ? b.Room : _overdriveBattleBefore is { } a && a.Native == native ? a.Room : (uint?)null;

        /// <summary>A Limit or Reel another player sent, for <c>apply_result</c> (and API 61's <c>bs.overdrive_result</c>).</summary>
        internal string OverdriveApply(Mod m, string text)
        {
            string refused = OverdriveOwnerRefusal(m);
            if (refused != null) return refused;
            byte[] body = OverdriveBytes(text);
            string why;
            OverdriveLimit limit = default;
            OverdriveReel reel = default;
            bool reels = body is { Length: > 0 } && body[0] == OverdriveSyncCodec.ReelKind;
            if (reels ? !OverdriveSyncCodec.TryRead(body, out reel, out why) : !OverdriveSyncCodec.TryRead(body, out limit, out why)) return why;
            if (_overdriveBattle is not { } battle || battle.Room != (reels ? reel.Battle : limit.Battle)) return OverdriveNoBattle;
            if (OverdriveGame is not { } game) return OverdriveNoGame;
            return (reels ? game.Reel(battle.Native, reel) : game.Limit(battle.Native, limit)) switch
            {
                FfxGame.OverdriveInjected.Taken => null,
                FfxGame.OverdriveInjected.NotNow => OverdriveNoBattle,
                FfxGame.OverdriveInjected.NotRemote => "this game plays that character itself",
                FfxGame.OverdriveInjected.Late => "that overdrive has its result",
                FfxGame.OverdriveInjected.TooEarly => "that overdrive is too far ahead of this game",
                _ => "no overdrive gives that, or it is for other reels than the ones here",
            };
        }

        private static readonly string[] OverdriveFromNames = { "", "player", "owner", "timeout", "release", "handover" };

        private DynValue OverdrivePoll(Mod m, DynValue most)
        {
            if (!most.IsNil() && !(most.Number >= 1)) throw new ScriptRuntimeException("ffxu.overdrive_sync.poll: max must be 1 or more");
            int max = most.IsNil() ? OverdrivePollEvents : (int)Math.Min(most.Number, OverdrivePollEvents), n = 0;
            var list = new Table(m.Script);
            if (m.OverdrivesLost is { } lost)
            {
                m.OverdrivesLost = null;
                var off = new Table(m.Script);
                off.Set("kind", DynValue.NewString("overdrive_off"));
                off.Set("why", DynValue.NewString(lost));
                list.Set(++n, DynValue.NewTable(off));
            }
            if (!ReferenceEquals(_overdriveOwner, m) || OverdriveGame is not { } game || !game.State(out var s)) return DynValue.NewTable(list);
            while (n < max && (uint)_overdriveSeen != s.Events && game.Event(_overdriveSeen, out var e, out _))
            {
                m.Budget.Charge(16);
                _overdriveSeen = e.Id;
                list.Set(++n, DynValue.NewTable(OverdriveEventTable(m, e)));
            }
            return DynValue.NewTable(list);
        }

        /// <summary>An event as a mod sees it: <c>overdrive_open</c> or <c>overdrive_result</c>.</summary>
        internal Table OverdriveEventTable(Mod m, in FfxGame.OverdriveSyncEvent e)
        {
            uint? room = OverdriveRoom(e.Battle);
            var t = OverdriveHead(m, room, e.Chr, e.Seq);
            bool result = e.Kind == FfxGame.OverdriveSyncEvent.Result;
            t.Set("kind", DynValue.NewString(result ? "overdrive_result" : "overdrive_open"));
            t.Set("remote", DynValue.NewBoolean(e.Remote != 0));
            if (!result) return t;
            bool send = e.From is FfxGame.OverdriveSyncEvent.FromPlayer or FfxGame.OverdriveSyncEvent.FromHandover;
            t.Set("from", DynValue.NewString(e.From < OverdriveFromNames.Length ? OverdriveFromNames[e.From] : ""));
            t.Set("count", DynValue.NewNumber(e.Count));
            t.Set("x", DynValue.NewNumber(e.X));
            t.Set("y", DynValue.NewNumber(e.Y));
            t.Set("send", DynValue.NewBoolean(send));
            if (!send || room is not { } battle) return t;
            string why;
            byte[] body = e.Chr == OverdriveSyncCodec.Wakka
                ? OverdriveSyncCodec.Write(new OverdriveReel { Battle = battle, Seq = e.Seq, Symbols = e.Symbols, Time = e.X, Start = e.Y, Brnd = e.Brnd }, out why)
                : OverdriveSyncCodec.Write(new OverdriveLimit { Battle = battle, Chr = (byte)e.Chr, Seq = e.Seq, Count = e.Count, X = e.X, Y = e.Y }, out why);
            if (body != null) t.Set("body", DynValue.NewString(Net.NetBytes.Text(body)));
            else t.Set("why", DynValue.NewString(why));
            return t;
        }

        private DynValue OverdriveStatus(Mod m)
        {
            var t = new Table(m.Script);
            bool armed = false;
            if (_overdriveOwner != null)
            {
                t.Set("owner", DynValue.NewString(_overdriveOwner.Id));
                if (OverdriveGame is { } game && game.State(out var s))
                {
                    armed = s.Armed != 0;
                    t.Set("queued", DynValue.NewNumber(s.Queued));
                    if (s.Running != 0 && OverdriveRoom(s.Battle) is { } battle) t.Set("battle", DynValue.NewNumber(battle));
                    if (s.Chr >= 0)
                    {
                        t.Set("chr", DynValue.NewNumber(s.Chr));
                        t.Set("seq", DynValue.NewNumber(s.Seq));
                        t.Set("remote", DynValue.NewBoolean(s.Remote != 0));
                        t.Set("open", DynValue.NewNumber(s.OpenMs / 1000.0));
                    }
                }
            }
            t.Set("armed", DynValue.NewBoolean(armed));
            return DynValue.NewTable(t);
        }

        /// <summary>The owner is none any more, and nothing is held. <paramref name="why"/> is told to the mod; null when it
        /// knows.</summary>
        private void OverdriveLetGo(string why)
        {
            _overdriveOwner.OverdrivesLost = why;
            _overdriveOwner = null;
            _overdriveBattle = _overdriveBattleBefore = null;
            (_services as IModOverdrives)?.OverdriveGame?.Arm(false, 0);
        }

        /// <summary>
        /// Every frame, the paused ones too: says that the Overdrives are still wanted, since the native side lets go of
        /// what nobody speaks for. The player's switch going off ends it, and so does the native side by itself.
        /// </summary>
        public void PollOverdrives()
        {
            if (_overdriveOwner is not { } m) return;
            if (OverdriveRefusal(m) is { } refused) OverdriveLetGo(refused);
            else if (OverdriveGame is not { } game || !game.State(out var s)) OverdriveLetGo(OverdriveNoGame);
            else if (s.Armed == 0) OverdriveLetGo("the game let go of the overdrives");
            else game.Heartbeat();
        }

        /// <summary>The mod stops, for whatever reason: what it holds is let go of.</summary>
        private void StopApi64(Mod m)
        {
            if (ReferenceEquals(_overdriveOwner, m)) OverdriveLetGo(null);
        }
    }
}
