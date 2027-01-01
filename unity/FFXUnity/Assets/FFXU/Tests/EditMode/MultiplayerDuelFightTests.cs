// FFXU (lane mp-duel-flow-and-open): duels in the bundled multiplayer mod, from the Challenge button to the player's own save back.
// Two or three whole mods over a scripted relay; behind each the real SharedBattle and its duel calls (mod API 73) over a made-up
// game, whose saves are two players'. A player who has no FFXU is played by the C# wire code, a port of the desktop mod's own.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine.UIElements;
using static FFXU.Tests.MultiplayerCoopTests;

namespace FFXU.Tests
{
    public sealed class MultiplayerDuelFightTests
    {
        private const string Mod = "multiplayer";
        private const byte Wander = 4, Coop = 1, Fiends = 2;
        private const uint Everyone = 0xFFFFFFFF;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-fight-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { try { MultiplayerModLoads.Unload(); } finally { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } }

        // ---- the games -------------------------------------------------------------------------------------------------------

        /// <summary>The game's Overdrives: what the mod asked for, and events the test makes up.</summary>
        private sealed class Overdrives : IOverdriveSyncGame
        {
            public readonly List<string> Calls = new List<string>();
            private readonly List<FfxGame.OverdriveSyncEvent> _told = new List<FfxGame.OverdriveSyncEvent>();
            public FfxGame.OverdriveSyncState Now = new FfxGame.OverdriveSyncState { Chr = -1 };
            public uint Actors_;
            public bool Running => true;
            public bool Arm(bool on, uint timeoutMs) { Now.Armed = on ? 1u : 0; if (!on) Now.Running = 0; Calls.Add(on ? "arm" : "disarm"); return true; }
            public bool Actors(uint mask) { Actors_ = mask; return true; }
            public void Heartbeat() { }
            public bool State(out FfxGame.OverdriveSyncState state) { state = Now; return true; }
            public bool Event(ulong after, out FfxGame.OverdriveSyncEvent one, out ulong lost)
            {
                lost = 0;
                foreach (var e in _told) if (e.Id > after) { one = e; return true; }
                one = default;
                return false;
            }
            public FfxGame.OverdriveInjected Limit(uint battle, in OverdriveLimit l) { Calls.Add($"limit {l.Chr} {l.Seq} {l.Count} {l.X}"); return FfxGame.OverdriveInjected.Taken; }
            public FfxGame.OverdriveInjected Reel(uint battle, in OverdriveReel r) { Calls.Add($"reel {r.Seq} {r.Time}"); return FfxGame.OverdriveInjected.Taken; }
            public void Begins() { Now.Battle++; Now.Running = 1; }
            public void Tell(FfxGame.OverdriveSyncEvent e)
            {
                e.Id = (ulong)_told.Count + 1;
                e.Battle = Now.Battle;
                e.Symbols ??= new byte[12];
                e.Brnd ??= new uint[68];
                _told.Add(e);
                Now.Events = (uint)e.Id;
            }
        }

        private sealed class Services : ModNetServices, IModServices, IModBattleSync, IModOverdrives
        {
            public readonly List<string> Toasts = new List<string>();
            void IModServices.Toast(string modId, string text, bool error) { if (!text.StartsWith("Multiplayer keys:", StringComparison.Ordinal)) Toasts.Add(text); }
            public readonly BattleSyncFakeGame Game = new BattleSyncFakeGame();
            public readonly Overdrives Scores = new Overdrives();
            public string Changer;
            public string BattleChanger() => Changer;
            public IBattleSyncGame BattleGame => Game;
            public IOverdriveSyncGame OverdriveGame => Scores;
        }

        /// <summary>One player: the whole mod, its link without a socket, and the game.</summary>
        private sealed class Player : IDisposable
        {
            public readonly uint Id;
            public readonly string Name;
            public readonly Services Services = new Services();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1, SceneBits = 0, HasLeader = true, LeaderModel = "c001", LeaderKey = 1 };
            public readonly ModHost Host;
            public readonly Queue<byte[]> Coming = new Queue<byte[]>();
            public readonly byte[] Own;
            public NetLink Link;
            public int Read;
            /// <summary>Nothing of the relay's arrives; the game's loop stands still.</summary>
            public bool Deaf, Frozen;
            /// <summary>The most steps a frame took, of any of the mod's handlers.</summary>
            public long Most;
            private double _now;
            private long _heardMs;

            public Player(string dir, string main, string stores, uint id, string name, double now)
            {
                (Id, Name, _now) = (id, name, now);
                Services.Game.Save = PvpApplyTests.Save((int)id);
                Own = (byte[])Services.Game.Save.Clone();
                Host = new ModHost(Services, State, x => x == Mod, () => _now / 1000) { StoreFolder = Path.Combine(stores, name), MonotonicMs = () => _now };
                Host.NetOpen = (address, hello) => Link = new NetLink(Dialer, hello, () => 1000 + (long)_now, () => 0.5, false);
                MultiplayerModLoads.Load(Host, dir, main);
                Assert.That(Host.RunAction(Mod, "window"), Is.Null);
            }

            public BattleSyncFakeGame Game => Services.Game;
            public ModHost.Mod It => Host.Find(Mod);
            public string Log => string.Join("\n", Services.Logs);
            public string Lua(string expression) => It.Script.DoString("local v, why = " + expression + " if v == false and why then return 'no: ' .. tostring(why) end return tostring(v)").String;
            public void Do(string code) => It.Script.DoString(code);
            public string Phase => Lua("X.duels and X.duels.duel and X.duels.duel.phase");
            public bool Fighting => Lua("X.duel_fight.on ~= nil") == "true";

            public ModWindow Window(string id) => It.OpenWindows.FirstOrDefault(w => w.Id == id);
            public string Text(string window) => Window(window) is { } w ? w.Title + "\n" + string.Join("\n", w.Items.Take(w.Count).Select(x => x.Kind == ModItemKind.Table
                ? string.Join(" ", x.Columns.Select(c => c.Label)) + "\n" + string.Join("\n", x.Table.Select(row => string.Join(" ", row.Cells.Select(c => c.Text)))) : (x.Text + " | " + x.Value).TrimEnd(' ', '|'))) : "";
            public ModItem Item(string window, string id) => Window(window)?.Items.Take(Window(window).Count).FirstOrDefault(x => x.Id == id);
            public void Press(string window, string id)
            {
                var w = Window(window);
                Assert.That(w, Is.Not.Null, Name + " has no window " + window + "\n" + Log);
                for (int i = 0; i < w.Count; i++)
                    if (w.Items[i].Id == id)
                    {
                        Assert.That(w.Items[i].Dim, Is.False, Name + ": " + id + " cannot be pressed in\n" + Text(window));
                        Host.Click(w, i);
                        return;
                    }
                Assert.Fail(Name + ": no " + id + " in\n" + Text(window));
            }
            public void Connect()
            {
                var w = Window("lobby");
                Host.Click(w, Enumerable.Range(0, w.Count).First(i => w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text == "Connect"));
            }

            public void Frame(double now)
            {
                double ms = now - _now;
                _now = now;
                State.Update++;
                if (Link != null && now - _heardMs >= 1000)
                {
                    _heardMs = (long)now;
                    if (Link.State == NetState.Up && !Deaf) Dialer.Say(Link, FakeRelay.Body(0x94, w => w.Write((byte)0)));
                }
                while (!Deaf && Link != null && Coming.Count > 0) Dialer.Say(Link, Coming.Dequeue());
                Link?.Pump();
                if (Frozen) return;
                Game.Step();
                State.SceneBits = Game.InBattle ? ModScene.Battle : 0;
                State.Battle = Game.InBattle;
                Host.BeginFrame();
                Host.PollNet();
                Host.PollBattle();
                Host.PollOverdrives();
                Most = Math.Max(Most, ModFrames.Fire(Host, It, ms / 1000));
                Assert.That(It.Running, Is.True, Name + ": " + It.Error);
                Link?.Pump();
            }

            /// <summary>What it has sent on a channel, whole payloads.</summary>
            public List<byte[]> Sent(byte channel) => Dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 6 && b[1] == channel).Select(b => b.Skip(11).ToArray()).ToList();
            /// <summary>caps and caps2 of its last Pose.</summary>
            public (int Caps, int Caps2) Claims { get { var pose = Sent(1).Last(); return (pose[35], pose[39]); } }

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        // ---- the room ----------------------------------------------------------------------------------------------------------

        /// <summary>Tidus (9) and Yuna (7), Wakka (12) with a third game; a relay that hands every message on in one order, the same for
        /// all, and to its sender too when it is for everyone.</summary>
        private sealed class Room : IDisposable
        {
            public readonly List<Player> Players = new List<Player>();
            public readonly List<(uint From, byte Channel, uint Target, byte[] Payload)> Log = new List<(uint, byte, uint, byte[])>();
            public double Now = 1000;
            public uint Host = 12;
            public byte Mode = Wander;
            /// <summary>Hears all that is relayed: a player without FFXU, played by the test.</summary>
            public Action<uint, byte, byte[]> Other;
            private readonly Dictionary<uint, string> _names = new Dictionary<uint, string>();
            private readonly string _settings;
            private ulong _seq;

            public Room(string dir, int count = 2, byte mode = Wander, uint host = 7, string settings = "{}", params (uint Id, string Name)[] others)
            {
                (Mode, Host, _settings) = (mode, host, settings);
                string main = MultiplayerModLoads.Main + "\nX, ROOM, BATTLE, LENDER, APP = extras, room, battle, lender, app\n";
                foreach (var (id, name) in new (uint, string)[] { (9, "Tidus"), (7, "Yuna"), (12, "Wakka") }.Take(count)) Players.Add(new Player(dir, main, Path.Combine(dir, "stores"), id, name, Now));
                foreach (var p in Players) _names[p.Id] = p.Name;
                foreach (var (id, name) in others) _names[id] = name;
                Frame(250);
                foreach (var p in Players) p.Connect();
                Frame();
                foreach (var p in Players) p.Dialer.Welcome(p.Link, p.Id);
                Frame();
                var members = _names.Select(n => new FakeRelay.Member(n.Key, n.Value)).ToArray();
                foreach (var p in Players)
                {
                    p.Coming.Enqueue(FakeRelay.RoomJoined("BCDF", "Besaid", Mode, 8, Host, p.Id, _settings, members));
                    p.Coming.Enqueue(FakeRelay.ReplayDone(0));
                }
                Frames(100);
            }

            public Player this[string name] => Players.First(p => p.Name == name);

            public void ToAll(byte[] body, uint but = 0) { foreach (var p in Players) if (p.Id != but) p.Coming.Enqueue(body); }

            public void Relay(uint from, uint target, byte channel, byte[] payload, byte flags = 0)
            {
                Log.Add((from, channel, target, payload));
                byte[] body = FakeRelay.Relayed(from, channel, flags, ++_seq, payload);
                BitConverter.GetBytes((ulong)Now).CopyTo(body, 15);
                foreach (var p in Players) if (target == 0 ? p.Id != from : target == Everyone || target == p.Id) p.Coming.Enqueue(body);
            }

            public void Leaves(uint id) => ToAll(FakeRelay.MemberLeft(id, 0), id);

            public void Frame(double ms = 16)
            {
                Now += ms;
                foreach (var p in Players) p.Frame(Now);
                foreach (var p in Players)
                {
                    if (p.Link == null) continue;
                    var written = p.Dialer.All.SelectMany(c => c.Written).ToList();
                    foreach (byte[] b in written.Skip(p.Read))
                        if (b[0] == 0x06)
                        {
                            byte[] payload = b.Skip(11).ToArray();
                            Relay(p.Id, BitConverter.ToUInt32(b, 2), b[1], payload, b[6]);
                            Other?.Invoke(p.Id, b[1], payload);
                        }
                        else if (b[0] == 0x05)
                        {
                            p.Coming.Enqueue(FakeRelay.RoomLeft(0));
                            Leaves(p.Id);
                        }
                    p.Read = written.Count;
                }
            }
            public void Frames(int count, double ms = 16) { for (int i = 0; i < count; i++) Frame(ms); }
            public void Until(Func<bool> so, string what, int most = 1500, double ms = 16)
            {
                for (int i = 0; i < most; i++) { if (so()) return; Frame(ms); }
                Assert.Fail("never: " + what + "\n" + string.Join("\n", Players.Select(p => p.Name + ": " + p.Phase + "\n  " + string.Join("\n  ", p.Services.Logs.Skip(Math.Max(0, p.Services.Logs.Count - 14))))));
            }

            // ---- a duel, by the buttons ----

            /// <summary>Tidus challenges Yuna by the button beside her name, and she says yes.</summary>
            public void Agree(string from = "Tidus", string to = "Yuna")
            {
                Until(() => this[from].Item("duels", "challenge_" + this[to].Id) is { Dim: false }, "a Challenge button beside " + to);
                this[from].Press("duels", "challenge_" + this[to].Id);
                Until(() => this[to].Item("duel", "accept") != null, "a card for " + to);
                this[to].Press("duel", "accept");
                Until(() => this[from].Phase == "draft" && this[to].Phase == "draft", "the draft");
            }

            /// <summary>One pick by its button, once it is this player's turn and the card says so.</summary>
            public void Pick(string who, int chr)
            {
                Until(() => this[who].Lua("X.duels.duel ~= nil and X.duels.duel.phase == 'draft' and X.duels.ORDER[X.duels.duel.draft.seq + 1] == X.duels.duel.mine and X.duels.duel.picked ~= X.duels.duel.draft.seq") == "true"
                    && this[who].Item("duel", "pick_" + chr) is { Dim: false }, who + "'s turn for " + chr);
                this[who].Press("duel", "pick_" + chr);
            }

            /// <summary>What a window says, once it is drawn: a card is drawn anew five times a second.</summary>
            public void Says(string who, string window, params string[] words)
            {
                for (int i = 0; i < 40 && !words.All(this[who].Text(window).Contains); i++) Frame();
                foreach (string word in words) Assert.That(this[who].Text(window), Does.Contain(word), who);
            }

            /// <summary>The six picks, each by its button: A 0 3 4, B 1 2 5.</summary>
            public void Draft(string a = "Tidus", string b = "Yuna")
            {
                int chr = 0;
                foreach (string who in new[] { a, b, b, a, a, b })
                {
                    Pick(who, chr++);
                }
                Until(() => this[a].Phase == "preview" && this[b].Phase == "preview", "both teams");
            }

            public void Ready(params string[] who)
            {
                foreach (string name in who.Length == 0 ? new[] { "Tidus", "Yuna" } : who)
                {
                    Until(() => this[name].Item("duel", "fight") is { Dim: false }, name + "'s Fight button");
                    this[name].Press("duel", "fight");
                }
            }

            /// <summary>Both say yes, the Start is out, and both games have asked for the battle.</summary>
            public void Load()
            {
                Ready();
                Until(() => Players.Take(2).All(p => p.Game.AtBarrier), "both games load the duel");
            }

            public void Fight()
            {
                Agree();
                Draft();
                Load();
                foreach (var p in Players.Take(2)) { p.Services.Scores.Begins(); p.Game.DuelLoads(); }
                Until(() => Players.Take(2).All(p => p.Phase == "fighting" && !p.Game.AtBarrier), "Go");
            }

            /// <summary>A turn of an actor on both games, with the same hash: the game counts it, opens the menu, and its player picks an attack.</summary>
            public void Turn(uint actor, uint hash, string who, uint? otherHash = null)
            {
                foreach (var p in Players.Take(2)) p.Game.Turn(actor, p.Name == "Yuna" && otherHash is { } other ? other : hash);
                Frames(3);
                foreach (var p in Players.Take(2)) p.Game.Point(actor);
                Frames(3);
                this[who].Game.Choose(actor, AttackBlock((byte)actor));
                Frames(4);
            }

            public void Ends(PvpResult result = PvpResult.Draw)
            {
                foreach (var p in Players.Take(2)) if (p.Game.InBattle) p.Game.DuelEnds(result);
                Until(() => Players.Take(2).All(p => !p.Fighting), "both are home");
                foreach (var p in Players.Take(2)) Home(p);
            }

            public static void Home(Player p)
            {
                Assert.That(p.Game.Save, Is.EqualTo(p.Own), p.Name + "'s own save is back as it was");
                Assert.That(p.Game.Unborrowed, Is.EqualTo(0));
                Assert.That(p.Game.Borrowed, Is.False);
            }

            public List<(uint From, uint Target, byte[] Payload)> Of(byte kind) => Log.Where(m => m.Channel == 3 && m.Payload[0] == kind).Select(m => (m.From, m.Target, m.Payload)).ToList();

            public void Dispose() { foreach (var p in Players) p.Dispose(); }
        }

        // ---- the whole way ---------------------------------------------------------------------------------------------------------

        [Test]
        public void ADuelIsFoughtFromTheChallengeButtonToTheOwnSaveBack([Values(false, true)] bool shared)
        {
            using var r = shared ? new Room(_dir, mode: Coop, host: 9) : new Room(_dir);
            r.Until(() => r.Players.All(p => (p.Claims.Caps & 0x46) == 0x46), "both Poses claim duels and the parity rules");
            Assert.That(r.Players.All(p => p.Game.Armed), Is.EqualTo(shared), "a room of shared battles is armed for those");
            r.Agree();
            r.Draft();
            foreach (var p in r.Players)
            {
                r.Says(p.Name, "duel", "Before the duel: Tidus vs Yuna", "Synced to S.Lv 50", "Your team", (p.Name == "Tidus" ? "Yuna" : "Tidus") + "'s team", "Acc", "The duel starts once you both say yes.");
            }
            r.Load();

            // the one Start: the challenger's, to the others, with the rules that both can play
            var start = StartCodec.Read(r.Of(1).Single().Payload, out string why);
            Assert.That(start, Is.Not.Null, why);
            Assert.That((r.Of(1).Single().From, r.Of(1).Single().Target, start.Label, start.Flags, start.Rules), Is.EqualTo((9u, 0u, 0x01A90005u, BattleStart.Scripted, (byte)0xA3)));
            Assert.That(start.Seats.Take(8), Is.EqualTo(new uint[] { 9, 7, 7, 9, 9, 7, 0, 0 }), "who was not picked has no seat");
            Assert.That(start.Battle >> 16, Is.EqualTo(9u), "the challenger's number is in it");
            Assert.That(start.Opponent.Flags, Is.EqualTo(OpponentBlock.AutoLife), "both FFXUs know it");
            Assert.That(r.Players.Select(p => p.Game.Duelled.Flags), Is.All.EqualTo(FfxGame.DuelAutoLife), "and both games play by it");
            foreach (var p in r.Players)
            {
                Assert.That(p.Game.Calls, Does.Contain("borrow duel").And.Contain("drive duel"), p.Name);
                Assert.That(p.Services.Scores.Actors_, Is.EqualTo(p.Name == "Tidus" ? 0b0011001u : 0b0100110u), p.Name + "'s Overdrives");
                r.Says(p.Name, "duel_fight", "Loading the battle");
            }
            Assert.That(r.Of(3), Is.Empty, "no Go before both have loaded");
            r["Tidus"].Services.Scores.Begins();
            r["Tidus"].Game.DuelLoads();
            r.Frames(60);
            Assert.That(r.Of(3), Is.Empty, "nor when only one has");
            r.Says("Tidus", "duel_fight", "Waiting for Yuna");
            r["Yuna"].Services.Scores.Begins();
            r["Yuna"].Game.DuelLoads();
            r.Until(() => r.Players.All(p => p.Phase == "fighting"), "Go");
            Assert.That((r.Of(3).Single().From, r.Of(3).Single().Target), Is.EqualTo((9u, Everyone)), "the challenger's Go, and its own copy counts too");
            Assert.That(r.Of(2).Select(m => m.From), Is.EquivalentTo(new uint[] { 9, 7 }));

            r.Turn(0, 0x100, "Tidus");
            r.Turn(1, 0x101, "Yuna");
            Assert.That(r["Yuna"].Game.Submitted.Select(s => (s.Turn, s.Actor)), Is.EqualTo(new[] { (1u, 0u) }), "Tidus' command, for its turn");
            Assert.That(r["Tidus"].Game.Submitted.Select(s => (s.Turn, s.Actor)), Is.EqualTo(new[] { (2u, 1u) }));
            r.Says("Tidus", "duel_fight", "in step, turn 2");
            Assert.That(r.Of(4).Count, Is.EqualTo(2));

            // the deciding blow, some seconds before the battle is over
            foreach (var p in r.Players) p.Game.DuelDecides(PvpResult.AWins);
            r.Frames(5);
            foreach (var p in r.Players)
            {
                Assert.That((p.Phase, p.Fighting, p.Game.InBattle), Is.EqualTo(("nil", true, true)), p.Name + ": the battle goes on to its end");
                r.Says(p.Name, "duel_fight", p.Name == "Tidus" ? "You win the duel" : "Tidus wins the duel");
                Assert.That(p.Window("duel"), Is.Null, "no card over the battle");
            }
            r.Ends(PvpResult.AWins);
            r.Frames(20);
            Assert.That(r.Of(7), Is.Empty, "a duel has no End");
            Assert.That(r.Of(9), Is.Empty, "and nobody dropped out");
            foreach (var p in r.Players)
            {
                Assert.That(p.Text("duel"), Does.Contain(p.Name == "Tidus" ? "You win the duel" : "Tidus wins the duel").And.Contain("nothing won, nothing lost"));
                Assert.That(p.Window("duel_fight"), Is.Null);
                Assert.That(p.Log, Does.Contain("over (").And.Contain("2 hashes compared, 2 equal"));
                Assert.That(p.Log, Does.Not.Contain("DESYNC").And.Not.Contain("not taken"));
            }
            Assert.That(r.Players.All(p => p.Game.Armed), Is.EqualTo(shared), "armed as it was before");
            r["Tidus"].Press("duel", "close");
            r.Frames(20);
            Assert.That(r["Tidus"].Window("duel"), Is.Null);
            foreach (var p in r.Players) TestContext.Out.WriteLine($"{p.Name}: the core took {p.Most} steps at most");
        }

        [Test]
        public void ASecondDuelComesRightAfterTheFirstAndTheOtherWayRound()
        {
            using var r = new Room(_dir);
            r.Fight();
            r.Turn(0, 0x100, "Tidus");
            r.Ends(PvpResult.BWins);
            r.Frames(30);
            r.Agree("Yuna", "Tidus");
            r.Draft("Yuna", "Tidus");
            r.Load();
            foreach (var p in r.Players) { p.Services.Scores.Begins(); p.Game.DuelLoads(); }
            r.Until(() => r.Players.All(p => p.Phase == "fighting"), "Go");
            r.Ends(PvpResult.AWins);
            r.Frames(10);
            Assert.That(r.Of(1).Select(m => m.From), Is.EqualTo(new uint[] { 9, 7 }));
            Assert.That(r["Yuna"].Text("duel"), Does.Contain("You win the duel"));
        }

        [Test]
        public void TheBracketAndTheSwitchAreKeptAndGoWithTheChallenge()
        {
            using var r = new Room(_dir);
            r.Until(() => r["Tidus"].Item("duels", "bracket") != null, "the duels' window");
            r["Tidus"].Do("X.duel_ui.bracket = '30'");
            r.Agree();
            var challenge = DuelWire.Read(r.Log.First(m => m.Channel == 9).Payload, out _);
            Assert.That((challenge.Kind, challenge.Bracket, challenge.To, challenge.Flags), Is.EqualTo((DuelKind.Challenge, (byte)30, 7u, DuelMessage.RecordsV2)));
            Assert.That(r["Yuna"].Lua("X.duels.duel.bracket"), Is.EqualTo("30"));
            r["Yuna"].Press("duel", "out");
            r.Until(() => r["Tidus"].Text("duel").Contains("Yuna called the duel off"), "why it is over");
            r.Says("Yuna", "duel", "You backed out");
            // who takes no duels says so in the Pose, and cannot be asked
            r["Yuna"].Do("X.duels.duels_off = true");
            r.Until(() => r["Tidus"].Text("duels").Contains("Yuna isn't taking duels right now"), "the reason beside the button");
            Assert.That(r["Tidus"].Item("duels", "challenge_7").Dim, Is.True);
            Assert.That(r["Yuna"].Claims.Caps & 0xC0, Is.EqualTo(0xC0));
        }

        // ---- ways out --------------------------------------------------------------------------------------------------------------

        [Test]
        public void GivingUpLosesTheFightInBothGames([Values("Tidus", "Yuna")] string who)
        {
            using var r = new Room(_dir);
            r.Fight();
            r.Turn(0, 0x100, "Tidus");
            r[who].Press("duel_fight", "forfeit");
            r.Frames(20);
            Assert.That(r[who].Item("duel_fight", "forfeit").Text, Is.EqualTo("Press again to give up"));
            Assert.That(r.Of(9), Is.Empty, "one press gives nothing up");
            r[who].Press("duel_fight", "forfeit");
            r.Until(() => r.Players.All(p => p.Phase == "nil"), "decided");
            Assert.That(r.Of(9).Select(m => (m.From, m.Target, BitConverter.ToUInt32(m.Payload, 5))), Is.EqualTo(new[] { (r[who].Id, Everyone, 1u) }), "the other game is told, once");
            r.Ends();
            r.Frames(20);
            string other = who == "Tidus" ? "Yuna" : "Tidus";
            Assert.That(r[who].Text("duel"), Does.Contain("You forfeit. " + other + " wins the duel"));
            Assert.That(r[other].Text("duel"), Does.Contain(who + " forfeits. You win the duel"));
            foreach (var p in r.Players) Assert.That(p.Game.Calls, Has.Some.EqualTo("forfeit " + (who == "Tidus" ? 0 : 1)), p.Name);
        }

        /// <summary>The room: a Leave press in the fight loses it, and the LeaveRoom waits until the others have heard so.</summary>
        [Test]
        public void LeavingTheRoomLosesTheFightAndGivesTheSaveBack([Values("Tidus", "Yuna")] string who)
        {
            using var r = new Room(_dir);
            r.Fight();
            var lobby = r[who].Window("lobby");
            r[who].Host.Click(lobby, Enumerable.Range(0, lobby.Count).First(i => lobby.Items[i].Text == "Leave the room"));
            string other = who == "Tidus" ? "Yuna" : "Tidus";
            r.Until(() => r[other].Phase == "nil" && r[who].Lua("ROOM.code") == "nil", "out of the room, and told");
            Assert.That(r.Of(9).Select(m => m.From), Is.EqualTo(new[] { r[who].Id }));
            r.Says(who, "duel_fight", "You left the duel: " + other + " wins it");
            r.Frames(100, 100); // (the battle goes on to its end, for longer than a card stays that says why there is no duel)
            r.Ends();
            r.Frames(20);
            Assert.That(r[who].Text("duel"), Does.Contain("You left the duel: " + other + " wins it").And.Contain("nothing won, nothing lost"));
            Assert.That(r[other].Text("duel"), Does.Contain(who + " forfeits. You win the duel").Or.Contain(who + " left. You win the duel"));
        }

        /// <summary>Whose game goes down in the fight has lost it; before Go there is no fight.</summary>
        [Test]
        public void AnOpponentWhoIsGoneLosesTheFightOrThereIsNone([Values(true, false)] bool fighting)
        {
            using var r = new Room(_dir);
            if (fighting) r.Fight(); else { r.Agree(); r.Draft(); r.Load(); }
            var tidus = r["Tidus"];
            r["Yuna"].Frozen = true;
            r.Leaves(7);
            r.Until(() => tidus.Phase == "nil", "it is over");
            Assert.That(tidus.Game.Calls, Has.Some.EqualTo(fighting ? "forfeit 1" : "forfeit 2"));
            tidus.Game.DuelEnds();
            r.Until(() => !tidus.Fighting, "home");
            Room.Home(tidus);
            r.Frames(20);
            Assert.That(tidus.Text("duel"), Does.Contain(fighting ? "Yuna left. You win the duel" : "Yuna's game could not start the duel"));
        }

        /// <summary>Nothing at all comes of the other player for twice the time of a turn: that is told to everybody, and the relay's order
        /// decides, in both games alike.</summary>
        [Test]
        public void AnOpponentWhoFallsSilentLoses()
        {
            using var r = new Room(_dir, settings: "{\"turn_timeout_s\":10}");
            r.Fight();
            r["Yuna"].Frozen = true;
            r.Until(() => r.Of(9).Count > 0, "the silence is reported", 1500);
            Assert.That((r.Of(9).Single().From, BitConverter.ToUInt32(r.Of(9).Single().Payload, 5)), Is.EqualTo((9u, 11u)));
            r.Until(() => r["Tidus"].Phase == "nil", "decided");
            r["Yuna"].Frozen = false;
            r.Until(() => r["Yuna"].Phase == "nil", "she hears it when her game goes on");
            r.Ends();
            r.Frames(20);
            Assert.That(r["Tidus"].Text("duel"), Does.Contain("Yuna forfeits. You win the duel"));
            Assert.That(r["Yuna"].Text("duel"), Does.Contain("You forfeit. Tidus wins the duel"));
        }

        /// <summary>The link breaks for good in the fight: this player is out of it, and has the own save back.</summary>
        [Test]
        public void ALostLinkGivesTheSaveBack()
        {
            using var r = new Room(_dir);
            r.Fight();
            var yuna = r["Yuna"];
            yuna.Do("APP.disconnect()");
            r.Leaves(7);
            r.Until(() => r.Players.All(p => p.Phase == "nil"), "over in both");
            r.Says("Yuna", "duel_fight", "The room is gone, and the duel is lost: Tidus wins it");
            r.Frames(100, 100);
            r.Ends();
            r.Frames(20);
            Assert.That(r["Tidus"].Text("duel"), Does.Contain("Yuna left. You win the duel"));
            Assert.That(yuna.Text("duel"), Does.Contain("The room is gone, and the duel is lost: Tidus wins it"));
            r.Frames(200, 100);
            Assert.That(yuna.It.OpenWindows.Select(w => w.Id), Has.None.EqualTo("duel").And.None.EqualTo("duel_fight").And.None.EqualTo("duels"));
        }

        /// <summary>The other game never loads: before Go everybody goes home, and nobody has won.</summary>
        [Test]
        public void AGameThatNeverLoadsCallsTheDuelOff()
        {
            using var r = new Room(_dir);
            r.Agree();
            r.Draft();
            r.Load();
            r["Tidus"].Services.Scores.Begins();
            r["Tidus"].Game.DuelLoads();
            r.Until(() => r.Players.All(p => p.Phase == "nil"), "given up after two minutes", 1600, 100);
            Assert.That(r.Of(3), Is.Empty);
            Assert.That(r.Of(9).Select(m => m.From), Has.Some.EqualTo(9u));
            r.Ends();
            r.Frames(20);
            foreach (var p in r.Players) Assert.That(p.Text("duel"), Does.Contain("could not start").Or.Empty, p.Name);
        }

        // ---- turns, and what may go wrong in them -------------------------------------------------------------------------------------

        [Test]
        public void WhoLetsTheTimeRunOutActsOnInstinctInBothGames()
        {
            using var r = new Room(_dir, settings: "{\"turn_timeout_s\":5}");
            r.Fight();
            foreach (var p in r.Players) { p.Game.Turn(0, 0x100); p.Game.Point(0); }
            r.Frames(20);
            Assert.That(r["Yuna"].Text("duel_fight"), Does.Contain("Tidus's turn: Tidus"));
            Assert.That(r["Tidus"].Text("duel_fight"), Does.Contain("Your turn: Tidus").And.Contain("Time | 5 s"));
            r.Until(() => r.Of(4).Count > 0, "the instinct", 500);
            Assert.That(r.Of(4).Single().Payload.Skip(10).Take(0x48), Is.EqualTo(PlainBlock(0)));
            r.Frames(5);
            Assert.That(r["Yuna"].Game.Submitted.Single().Block, Is.EqualTo(PlainBlock(0)));
            Assert.That(r["Tidus"].Game.Submitted.Single().Block, Is.Null, "its own game chooses");
            r.Ends();
        }

        [Test]
        public void GamesThatPartSaySoOnceAndPlayOn()
        {
            using var r = new Room(_dir);
            r.Fight();
            r.Turn(0, 0x100, "Tidus");
            r.Turn(1, 0x101, "Yuna", otherHash: 0x999);
            r.Turn(2, 0x102, "Yuna", otherHash: 0x99A);
            foreach (var p in r.Players)
            {
                r.Says(p.Name, "duel_fight", "out of step since turn 2");
                Assert.That(p.Services.Toasts.Count(x => x.StartsWith("Out of step", StringComparison.Ordinal)), Is.EqualTo(1));
            }
            r.Ends(PvpResult.AWins);
        }

        /// <summary>The opponent sends all the relay lets them (300 messages a second) in the draft and in the fight: no handler comes near its
        /// budget, and who floods the battle is reported as silent, which loses them the duel in both games alike.</summary>
        [Test]
        public void AFloodOfTheOpponentsStopsNobody([Values("duel messages", "hashes", "reels", "commands", "hashes and duel messages")] string what, [Values(10, 60)] int fps)
        {
            using var r = new Room(_dir);
            r.Agree();
            byte[] hello = DuelWire.Write(new DuelMessage { Kind = DuelKind.Pick, Id = 9, Seq = 0, Chr = 1 }, out _);
            void Flood(double seconds, Func<int, byte[]> one, byte channel, Func<bool> until)
            {
                double due = 0;
                for (int frame = 0, n = 0; frame < seconds * fps && !until(); frame++)
                {
                    for (due += 300.0 / fps; due >= 1; due--, n++) if (what != "hashes and duel messages" || n % 2 == 0) r.Relay(7, Everyone, channel, one(n)); else r.Relay(7, Everyone, 9, hello);
                    r.Frame(1000.0 / fps);
                }
            }
            if (what == "duel messages")
            {
                Flood(5, i => hello, 9, () => false);
                r.Until(() => r["Tidus"].Phase is "draft" or "records" or "preview" or "nil", "the draft stands or is over");
            }
            else
            {
                r.Draft();
                r.Load();
                foreach (var p in r.Players) { p.Services.Scores.Begins(); p.Game.DuelLoads(); }
                r.Until(() => r.Players.All(p => p.Phase == "fighting"), "Go");
                uint battle = BitConverter.ToUInt32(r.Of(1).Single().Payload, 1);
                Flood(20, i => what.StartsWith("hashes", StringComparison.Ordinal) ? Bytes(w => { w.Write((byte)4); w.Write(battle); w.Write((uint)(1 + i)); w.Write((uint)i); })
                    : what == "reels" ? MultiplayerOverdriveTests.Reel(1 + i % 9, MultiplayerOverdriveTests.Spin(i % 4), time: i, battle: battle)
                    : Cmd(battle, (uint)(1 + i % 60), 1, AttackBlock(1)), 3, () => r["Tidus"].Phase == "nil");
                r.Until(() => r.Players.All(p => p.Phase == "nil"), "decided in both games");
                TestContext.Out.WriteLine($"{what}, {fps} fps: most steps {r["Tidus"].Most}");
                Assert.That(r.Of(9).Where(m => m.From == 9).Select(m => BitConverter.ToUInt32(m.Payload, 5)), Is.EqualTo(new[] { 11u }));
                r.Ends();
                r.Frames(20);
                Assert.That(r["Tidus"].Text("duel"), Does.Contain("Yuna forfeits. You win the duel"));
            }
            Assert.That(r["Tidus"].Most, Is.LessThan(18000));
        }

        /// <summary>The same before Go, while both games load, from either side. A Dropped 11 counts for nothing then, so the report waits
        /// for Go; and the one word that the fight still needs of the flooder (the accepter's Ready, the challenger's Go) is heard
        /// through the flood. So there is a fight, and the flooder loses it at once, in both games.</summary>
        [Test]
        public void AFloodBeforeGoLosesTheDuelInBothGames([Values("Yuna", "Tidus")] string flooder, [Values("hashes", "duel messages", "both")] string what,
            [Values(false, true)] bool afterReady)
        {
            int fps = afterReady == (flooder == "Yuna") ? 10 : 60;
            using var r = new Room(_dir);
            r.Agree();
            r.Draft();
            r.Load();
            string victim = flooder == "Yuna" ? "Tidus" : "Yuna";
            uint battle = BitConverter.ToUInt32(r.Of(1).Single().Payload, 1);
            byte[] hello = DuelWire.Write(new DuelMessage { Kind = DuelKind.Pick, Id = 9, Seq = 0, Chr = 1 }, out _);
            double due = 0;
            int sent = 0;
            // (to the other alone: a game's own flood that came back would be its own trouble)
            void Flood(double seconds, Func<bool> until)
            {
                for (int frame = 0; frame < seconds * fps && !until(); frame++)
                {
                    for (due += 300.0 / fps; due >= 1; due--, sent++)
                    {
                        bool hash = what == "hashes" || what == "both" && sent % 2 == 0;
                        r.Relay(r[flooder].Id, r[victim].Id, hash ? (byte)3 : (byte)9, hash ? Small(5, battle, (uint)(1 + sent), (uint)sent) : hello);
                    }
                    r.Frame(1000.0 / fps);
                }
            }
            void Loads(string who) { r[who].Services.Scores.Begins(); r[who].Game.DuelLoads(); }
            if (afterReady)
            {
                Loads(flooder);
                r.Until(() => r.Of(2).Any(m => m.From == r[flooder].Id), "the flooder's Ready");
            }
            foreach (var p in r.Players) p.Most = 0;
            Flood(3, () => false);
            Assert.That(r.Players.Select(p => p.Phase), Is.All.EqualTo("loading"), "nobody has lost anything before Go");
            Assert.That(r.Of(9), Is.Empty, "and a report would be wasted");
            foreach (var p in r.Players) if (p.Name != flooder || !afterReady) Loads(p.Name);
            string after = what == "duel messages" ? "fighting" : "nil"; // (those are bounded by themselves: the fight goes on)
            Flood(20, () => r.Players.All(p => p.Phase == after));
            Assert.That(r.Players.Select(p => p.Phase), Is.All.EqualTo(after), "the same in both games");
            TestContext.Out.WriteLine($"{flooder}, {what}, {fps} fps: {sent} messages, most steps {r[victim].Most}");
            Assert.That(r.Of(3).Select(m => m.From), Is.EqualTo(new[] { 9u }), "one Go, the challenger's");
            if (what == "duel messages") Assert.That(r.Of(9), Is.Empty);
            else
            {
                Assert.That(r.Of(9).Where(m => m.From == r[victim].Id).Select(m => BitConverter.ToUInt32(m.Payload, 5)), Is.EqualTo(new[] { 11u }), "one report, after Go");
                int lost = flooder == "Tidus" ? 0 : 1;
                foreach (var p in r.Players) Assert.That(p.Game.Calls.Where(c => c.StartsWith("forfeit", StringComparison.Ordinal)), Is.EqualTo(new[] { "forfeit " + lost }), p.Name);
                r.Ends();
                r.Frames(20);
                Assert.That(r[victim].Text("duel"), Does.Contain(flooder + " forfeits. You win the duel"));
                Assert.That(r[flooder].Text("duel"), Does.Contain("You forfeit. " + victim + " wins the duel"));
            }
            Assert.That(r[victim].Most, Is.LessThan(18000));
        }

        /// <summary>So much comes at once, after the other game stood still, that the two's box is full: the word that the fight waits for is kept
        /// all the same, and who sent all that loses.</summary>
        [Test]
        public void TheWordTheFightWaitsForIsNotLostInAFullBox([Values("Yuna", "Tidus")] string flooder)
        {
            using var r = new Room(_dir);
            r.Agree();
            r.Draft();
            r.Load();
            string victim = flooder == "Yuna" ? "Tidus" : "Yuna";
            byte[] hello = DuelWire.Write(new DuelMessage { Kind = DuelKind.Pick, Id = 9, Seq = 0, Chr = 1 }, out _);
            uint battle = BitConverter.ToUInt32(r.Of(1).Single().Payload, 1);
            void Say(int count) { for (int i = 0; i < count; i++) r.Relay(r[flooder].Id, r[victim].Id, 9, hello); }
            void Loads(string who) { r[who].Services.Scores.Begins(); r[who].Game.DuelLoads(); }
            // no more on the battle channel than is heard, but each takes long to judge: what comes behind them piles up
            r[victim].Deaf = true;
            for (int i = 0; i < 120; i++) r.Relay(r[flooder].Id, r[victim].Id, 3, Small(5, battle, (uint)(1 + i), (uint)i));
            Say(600);
            Loads(victim);
            r.Until(() => r.Of(2).Any(m => m.From == r[victim].Id), "the victim's Ready");
            Loads(flooder);
            byte word = flooder == "Tidus" ? (byte)3 : (byte)2;
            r.Until(() => r.Of(word).Any(m => m.From == r[flooder].Id), "the word that is waited for");
            Say(600);
            r[victim].Deaf = false;
            r[victim].Most = 0;
            r.Until(() => r.Players.All(p => p.Phase == "nil"), "decided in both games", 600);
            TestContext.Out.WriteLine($"{flooder}: {r[victim].Lua("X.duel_box.lost")} lost, most steps {r[victim].Most}");
            Assert.That(double.Parse(r[victim].Lua("X.duel_box.lost")), Is.GreaterThan(0), "(the box was full)");
            Assert.That(r[victim].Most, Is.LessThan(18000));
            int lost = flooder == "Tidus" ? 0 : 1;
            foreach (var p in r.Players) Assert.That(p.Game.Calls.Where(c => c.StartsWith("forfeit", StringComparison.Ordinal)), Is.EqualTo(new[] { "forfeit " + lost }), p.Name);
            r.Ends();
        }

        /// <summary>Whose Overdrive it is plays it, and the other game goes on with that result.</summary>
        [Test]
        public void AnOverdriveIsPlayedByItsOwnPlayerAlone()
        {
            using var r = new Room(_dir);
            r.Fight();
            r["Tidus"].Services.Scores.Tell(new FfxGame.OverdriveSyncEvent { Kind = 1, Chr = 0, Seq = 1 });
            r["Yuna"].Services.Scores.Tell(new FfxGame.OverdriveSyncEvent { Kind = 1, Chr = 0, Seq = 1, Remote = 1 });
            r.Frames(20);
            Assert.That(r["Yuna"].Text("duel_fight"), Does.Contain("Tidus plays an Overdrive"));
            Assert.That(r["Tidus"].Text("duel_fight"), Does.Contain("Your Overdrive"));
            r["Tidus"].Services.Scores.Tell(new FfxGame.OverdriveSyncEvent { Kind = 2, Chr = 0, Seq = 1, From = 1, Count = 1, X = 2.5f, Y = 3 });
            r.Until(() => r["Yuna"].Services.Scores.Calls.Contains("limit 0 1 1 2.5"), "the result");
            r.Ends(PvpResult.BWins);
        }

        // ---- a player without FFXU ------------------------------------------------------------------------------------------------------

        private static byte[] PoseBytes(byte caps = 0x46, byte caps2 = 0x40, byte state = 0) => Bytes(w =>
        {
            w.Write((byte)1); w.Write(1u); w.Write((ushort)7); for (int i = 0; i < 5; i++) w.Write(0f);
            w.Write((byte)0); w.Write(state); w.Write((ushort)0); w.Write(-1f); w.Write(caps); w.Write((byte)0xFF); w.Write((ushort)0); w.Write(caps2);
        });

        /// <summary>The desktop mod or the web client, as far as the wire goes: DuelWire and StartCodec, which are ports of the desktop's.</summary>
        private sealed class Stranger
        {
            public const uint Id = 20;
            private static readonly PvpTeam[] Order = { PvpTeam.A, PvpTeam.B, PvpTeam.B, PvpTeam.A, PvpTeam.A, PvpTeam.B };
            private readonly Room _room;
            private readonly byte[] _save = PvpApplyTests.Save(20);
            private readonly bool _challenges;
            public readonly List<byte> A = new List<byte>(), B = new List<byte>();
            public OpponentTeam Mine, Theirs;
            public uint Duel, Them;
            public byte Bracket = 50;
            public bool Readies = true;
            public readonly HashSet<uint> Saw = new HashSet<uint>();
            public DeclineReason? No;

            public Stranger(Room room, bool challenges)
            {
                (_room, _challenges) = (room, challenges);
                room.Other = Hear;
            }

            private DuelAgreement Agreed => new DuelAgreement
            {
                DuelId = Duel, Challenger = _challenges ? Id : Them, Accepter = _challenges ? Them : Id, Bracket = Bracket, PicksA = A.ToArray(), PicksB = B.ToArray(),
                RecordsA = _challenges ? Mine : Theirs, RecordsB = _challenges ? Theirs : Mine,
            };

            public void Pose(byte caps = 0x46, byte caps2 = 0x40, byte state = 0) => _room.Relay(Id, 0, 1, PoseBytes(caps, caps2, state), 1);

            private void Say(DuelMessage m)
            {
                m.Id = Duel;
                byte[] body = DuelWire.Write(m, out string why);
                Assert.That(body, Is.Not.Null, why);
                _room.Relay(Id, Everyone, 9, body);
                Own(m); // (the relay's order: what we say comes back)
            }

            public void Challenge(uint to)
            {
                (Them, Duel) = (to, Id << 16 | 5);
                Say(new DuelMessage { Kind = DuelKind.Challenge, To = to, Bracket = Bracket, Flags = DuelMessage.RecordsV2 });
            }

            private int Seq => A.Count + B.Count;
            private PvpTeam Us => _challenges ? PvpTeam.A : PvpTeam.B;

            private void Picked(byte chr)
            {
                (Order[Seq] == PvpTeam.A ? A : B).Add(chr);
                if (Seq < 6) { Next(); return; }
                Mine = PvpApplyTests.Team(_save, (_challenges ? A : B).ToArray());
                Say(new DuelMessage { Kind = DuelKind.Records, Team = Mine });
            }
            private void Next()
            {
                if (Order[Seq] != Us) return;
                Say(new DuelMessage { Kind = DuelKind.Pick, Seq = (byte)Seq, Chr = (byte)Enumerable.Range(0, 7).First(c => !A.Contains((byte)c) && !B.Contains((byte)c)) });
            }
            private void Own(DuelMessage m)
            {
                if (m.Kind == DuelKind.Accept) Next();
                else if (m.Kind == DuelKind.Pick) Picked(m.Chr);
            }

            private void Hear(uint from, byte channel, byte[] payload)
            {
                if (channel != 9) return;
                var m = DuelWire.Read(payload, out string why);
                Assert.That(m, Is.Not.Null, "FFXU says what the desktop reads: " + why);
                if (m.Kind == DuelKind.Challenge && m.To == Id)
                {
                    (Them, Duel, Bracket) = (from, m.Id, m.Bracket);
                    Say(new DuelMessage { Kind = DuelKind.Accept });
                    return;
                }
                if (from != Them || m.Id != Duel) return;
                if (m.Kind == DuelKind.Accept) Next();
                else if (m.Kind == DuelKind.Pick) Picked(m.Chr);
                else if (m.Kind == DuelKind.Decline) No = m.Reason;
                else if (m.Kind == DuelKind.Records)
                {
                    Assert.That(m.Team.Playable(), Is.Null);
                    Assert.That(m.Team.Characters, Is.EqualTo(_challenges ? B : A));
                    Theirs = m.Team;
                    if (Readies) Say(new DuelMessage { Kind = DuelKind.Ready });
                }
            }

            public byte[] MakeStart(byte rules = 0xA3, uint battle = Id << 16 | 3)
            {
                var s = PvpStart.Make(Agreed, _save, battle, rules, b => new System.Random(5).NextBytes(b), out string why);
                Assert.That(s, Is.Not.Null, why);
                return StartCodec.Write(s, out why);
            }
            /// <summary>What a desktop accepter asks of a Start before it plays it.</summary>
            public string Problem(byte[] body) => StartCodec.Read(body, out string why) is { } s ? PvpStart.Problem(s, s.Opponent, Agreed) : why;
        }

        [Test]
        public void APlayerWithoutFfxuIsChallengedAndTakesTheStart()
        {
            using var r = new Room(_dir, 1, others: (Stranger.Id, "Sam"));
            var sam = new Stranger(r, challenges: false);
            var tidus = r["Tidus"];
            r.Frames(20);
            Assert.That(tidus.Text("duels"), Does.Contain("Sam can't duel"), "before Sam's first Pose");
            sam.Pose();
            r.Until(() => tidus.Item("duels", "challenge_20") is { Dim: false }, "Sam's Pose says that he can");
            tidus.Press("duels", "challenge_20");
            foreach (int chr in new[] { 0, 3, 4 }) r.Pick("Tidus", chr);
            r.Ready("Tidus");
            r.Until(() => r.Of(1).Count == 1, "our Start");
            Assert.That(sam.Problem(r.Of(1).Single().Payload), Is.Null, "the desktop's own check takes it");
            Assert.That(StartCodec.Read(r.Of(1).Single().Payload, out _).Opponent.Flags, Is.Zero, "the desktop refuses a block with a flag, and judges by the older rule");
            uint battle = BitConverter.ToUInt32(r.Of(1).Single().Payload, 1);
            r.Until(() => tidus.Game.AtBarrier, "the battle");
            tidus.Services.Scores.Begins();
            tidus.Game.DuelLoads();
            r.Frames(10);
            r.Relay(Stranger.Id, 0, 3, Small(2, battle));
            r.Until(() => tidus.Phase == "fighting", "Go");
            // his command for his turn, and he goes home in the middle of it
            tidus.Game.Turn(1, 0x100);
            tidus.Game.Point(1);
            r.Relay(Stranger.Id, 0, 3, Cmd(battle, 1, 1, AttackBlock(1)));
            r.Frames(5);
            Assert.That(tidus.Game.Submitted.Select(s => (s.Turn, s.Actor)), Is.EqualTo(new[] { (1u, 1u) }));
            r.Relay(Stranger.Id, Everyone, 3, Small(9, battle, 1));
            r.Until(() => tidus.Phase == "nil", "he has given up");
            tidus.Game.DuelEnds();
            r.Until(() => !tidus.Fighting, "home");
            Room.Home(tidus);
            r.Frames(20);
            Assert.That(tidus.Text("duel"), Does.Contain("Sam forfeits. You win the duel"));
        }

        /// <summary>One of the two has not heard "duel_auto_life" of the other: an FFXU from before it, or an announce that was lost. The
        /// Start says by which rule the duel goes, and both games go by it.</summary>
        [TestCase("Tidus", (byte)0)]
        [TestCase("Yuna", OpponentBlock.AutoLife)]
        public void TheChallengersStartSaysWhetherAutoLifeCounts(string unaware, byte flags)
        {
            using var r = new Room(_dir);
            r[unaware].Do($"ROOM.members[{r[unaware == "Tidus" ? "Yuna" : "Tidus"].Id}].ffxu.features.duel_auto_life = nil");
            r.Fight();
            Assert.That(StartCodec.Read(r.Of(1).Single().Payload, out _).Opponent.Flags, Is.EqualTo(flags));
            Assert.That(r.Players.Select(p => p.Game.Duelled.Flags), Is.All.EqualTo((byte)(flags == 0 ? 0 : FfxGame.DuelAutoLife)), "the same in both games");
            Assert.That(r.Of(9), Is.Empty, "nobody refused the Start");
            r.Ends(PvpResult.AWins);
        }

        [TestCase((byte)0x21)]
        [TestCase((byte)0x23)]
        [TestCase((byte)0xA1)]
        [TestCase((byte)0xA3)]
        public void TheStartOfAPlayerWithoutFfxuIsPlayed(byte rules)
        {
            using var r = new Room(_dir, 1, others: (Stranger.Id, "Sam"));
            var sam = new Stranger(r, challenges: true);
            var tidus = r["Tidus"];
            sam.Pose();
            r.Frames(10);
            sam.Challenge(9);
            r.Until(() => tidus.Item("duel", "accept") != null, "the card");
            Assert.That(tidus.Text("duel"), Does.Contain("Sam challenges you to a duel"));
            tidus.Press("duel", "accept");
            for (int i = 0; i < 3; i++)
            {
                r.Until(() => tidus.Lua("X.duels.duel and X.duels.duel.phase == 'draft' and X.duels.ORDER[X.duels.duel.draft.seq + 1] == 'b' and X.duels.duel.picked ~= X.duels.duel.draft.seq") == "true", "our turn");
                r.Pick("Tidus", Enumerable.Range(0, 7).First(c => !sam.A.Contains((byte)c) && !sam.B.Contains((byte)c)));
            }
            r.Ready("Tidus");
            r.Until(() => tidus.Phase == "armed", "both have said yes");
            r.Frames(190);
            byte[] start = sam.MakeStart(rules);
            uint battle = BitConverter.ToUInt32(start, 1);
            r.Relay(Stranger.Id, 0, 3, start);
            r.Relay(Stranger.Id, 0, 3, Small(2, battle));
            r.Until(() => tidus.Game.AtBarrier, "our game plays his Start");
            Assert.That(tidus.Game.Rules, Is.EqualTo((uint)rules & 0x83));
            Assert.That(tidus.Game.Duelled.Flags, Is.Zero, "by his rule, not by ours");
            tidus.Services.Scores.Begins();
            tidus.Game.DuelLoads();
            r.Until(() => r.Of(2).Any(m => m.From == 9), "our Ready");
            Assert.That(r.Of(3), Is.Empty, "the challenger says Go, not we");
            r.Relay(Stranger.Id, Everyone, 3, Small(3, battle));
            r.Until(() => tidus.Phase == "fighting", "his Go");
            tidus.Game.DuelEnds(PvpResult.BWins);
            r.Until(() => !tidus.Fighting, "home");
            Room.Home(tidus);
            r.Frames(20);
            Assert.That(tidus.Text("duel"), Does.Contain("You win the duel"));
        }

        /// <summary>What a Start may not be: another seat, team, label or rule than both have agreed on. It is answered with Dropped 10, and
        /// nothing is borrowed.</summary>
        [Test]
        public void AStartThatIsNotTheAgreedDuelIsRefused([Values("a seat", "the label", "rally rules", "garbage")] string what)
        {
            using var r = new Room(_dir, 1, others: (Stranger.Id, "Sam"));
            var sam = new Stranger(r, challenges: true);
            var tidus = r["Tidus"];
            sam.Pose();
            r.Frames(10);
            sam.Challenge(9);
            r.Until(() => tidus.Phase == "asked", "asked");
            tidus.Do("X.duels:accept(X.duels.duel.id)");
            r.Until(() => tidus.Phase == "preview", "the time picks for us", 1350, 48);
            tidus.Do("X.duels:ready(X.duels.duel.id)");
            r.Until(() => tidus.Phase == "armed", "armed");
            byte[] start = sam.MakeStart();
            uint battle = BitConverter.ToUInt32(start, 1);
            var s = StartCodec.Read(start, out _);
            if (what == "a seat") { s.Seats[6] = Stranger.Id; start = StartCodec.Write(s, out _); }
            else if (what == "the label") start[5]++;
            else if (what == "rally rules") start[start.Length - 3 - PvpSamples.Written(s.Opponent).Length] |= 0x10;
            else for (int i = 400; i < start.Length; i++) start[i] = 0x55;
            r.Relay(Stranger.Id, 0, 3, start);
            r.Frames(20);
            Assert.That(tidus.Game.Calls.Where(c => c.StartsWith("borrow", StringComparison.Ordinal) || c.StartsWith("drive", StringComparison.Ordinal)), Is.Empty);
            if (what == "the label") // another battle's Start, which is none of the duel's
            {
                Assert.That((r.Of(9).Count, tidus.Phase), Is.EqualTo((0, "armed")));
                return;
            }
            Assert.That(r.Of(9).Select(m => (m.From, BitConverter.ToUInt32(m.Payload, 1), BitConverter.ToUInt32(m.Payload, 5))), Is.EqualTo(new[] { (9u, battle, 10u) }));
            Assert.That((tidus.Phase, tidus.Fighting), Is.EqualTo(("nil", false)));
            Room.Home(tidus);
        }

        // ---- the others in the room ---------------------------------------------------------------------------------------------------------

        /// <summary>In a room of shared battles the third player's game hears the duel's Start and sits it out (Dropped 10); the duelists
        /// do not take the room's battle meanwhile, and all is shared as before when they are back.</summary>
        [Test]
        public void ADuelInACoopRoomLeavesTheThirdPlayerInPeace()
        {
            using var r = new Room(_dir, 3, mode: Coop, host: 9);
            r.Until(() => r.Players.All(p => p.Game.Armed), "all share battles");
            r.Fight();
            var wakka = r["Wakka"];
            Assert.That(r.Of(9).Select(m => (m.From, BitConverter.ToUInt32(m.Payload, 5))), Is.EqualTo(new[] { (12u, 10u) }));
            Assert.That((wakka.Phase, wakka.Fighting, wakka.Game.InBattle), Is.EqualTo(("nil", false, false)));
            r.Turn(0, 0x100, "Tidus");
            r.Ends(PvpResult.AWins);
            r.Until(() => r.Players.All(p => p.Game.Armed), "all share battles again");
            r.Until(() => r["Tidus"].Lua("BATTLE.od ~= nil and BATTLE.od.held") == "true", "the host stands by with its Overdrives again", 60);
            Assert.That(r["Tidus"].Lua("BATTLE.armed .. ' ' .. tostring(BATTLE.held)"), Is.EqualTo("host true"));
            Assert.That(r["Yuna"].Lua("BATTLE.armed .. ' ' .. tostring(BATTLE.held)"), Is.EqualTo("guest true"));
            // and the next battle of the host's is everybody's
            r["Tidus"].Services.Scores.Begins();
            r["Tidus"].Game.OwnBattle(rules: 0x83);
            r.Until(() => r.Of(1).Count == 2, "the host's Start");
            r.Until(() => r["Yuna"].Game.AtBarrier && wakka.Game.AtBarrier, "both play it");
        }

        [Test]
        public void InCoopOnlyTheHostDuels()
        {
            using var r = new Room(_dir, 3, mode: Coop, host: 9);
            r.Until(() => r["Yuna"].Item("duels", "challenge_9") is { Dim: false }, "the host can be challenged");
            Assert.That(r["Yuna"].Item("duels", "challenge_12").Dim, Is.True, "another guest cannot");
            Assert.That(r["Yuna"].Text("duels"), Does.Contain("In Co-op only the host can duel"));
            using var f = new Room(Path.Combine(_dir, "f"), 3, mode: Fiends, host: 9);
            f.Until(() => f["Yuna"].Item("duels", "challenge_12") is { Dim: false }, "in Fiend Master any two");
        }

        /// <summary>Who is busy says so in their Pose, and their game would only say no: the button is grey, and a line says why.</summary>
        [Test]
        public void WhoIsBusyCannotBeChallenged()
        {
            using var r = new Room(_dir, 1, others: (Stranger.Id, "Sam"));
            var sam = new Stranger(r, challenges: false);
            var tidus = r["Tidus"];
            foreach (var (state, why) in new[] { (1, "Sam is in a battle."), (3, "Sam is in a battle."), (2, Busy), (4, Busy), (8, Busy), (16, Busy), (32, Busy) })
            {
                sam.Pose();
                r.Until(() => tidus.Item("duels", "challenge_20") is { Dim: false }, "he is free");
                sam.Pose(state: (byte)state);
                r.Until(() => tidus.Item("duels", "challenge_20") is { Dim: true }, "he is busy: " + state);
                Assert.That(tidus.Text("duels"), Does.Contain(why), state.ToString());
            }
            sam.Pose(state: 64);
            r.Until(() => tidus.Item("duels", "challenge_20") is { Dim: false }, "who types can be asked");
        }
        private const string Busy = "Sam is busy (a menu, a scene or a talk).";

        /// <summary>A Co-op or Fiend Master room of another game's host, who challenges one of two FFXU players: the one plays the duel, the other
        /// declines its Start and waits, and afterwards both are the host's guests as before.</summary>
        [Test]
        public void TheHostOfAMixedRoomDuelsOneOfUs([Values(Coop, Fiends)] byte mode)
        {
            using var r = new Room(_dir, mode: mode, host: Stranger.Id, others: (Stranger.Id, "Sam"));
            var sam = new Stranger(r, challenges: true);
            var (tidus, yuna) = (r["Tidus"], r["Yuna"]);
            sam.Pose(caps2: 0x50);
            r.Until(() => r.Players.All(p => p.Game.Armed), "both share the battles of Sam's game");
            Assert.That(r.Players.Select(p => p.Claims), Is.All.EqualTo((0x46, 0x50)), "duels, and shared battles with their fiends");
            sam.Challenge(9);
            r.Until(() => tidus.Phase == "asked", "asked");
            tidus.Do("X.duels:accept(X.duels.duel.id)");
            for (int i = 0; i < 3; i++) r.Pick("Tidus", new[] { 1, 2, 5 }[i]);
            r.Ready("Tidus");
            r.Until(() => tidus.Phase == "armed", "both have said yes");
            r.Frames(190);
            byte[] start = sam.MakeStart();
            uint battle = BitConverter.ToUInt32(start, 1);
            r.Relay(Stranger.Id, 0, 3, start);
            r.Until(() => tidus.Game.AtBarrier, "Tidus' game plays the duel");
            r.Until(() => r.Of(9).Count > 0, "Yuna's does not");
            Assert.That(r.Of(9).Select(m => (m.From, BitConverter.ToUInt32(m.Payload, 1), BitConverter.ToUInt32(m.Payload, 5))), Is.EqualTo(new[] { (7u, battle, 10u) }));
            Assert.That((yuna.Fighting, yuna.Game.InBattle, yuna.Game.Borrowed), Is.EqualTo((false, false, false)));
            tidus.Services.Scores.Begins();
            tidus.Game.DuelLoads();
            r.Until(() => r.Of(2).Any(m => m.From == 9), "our Ready");
            r.Relay(Stranger.Id, Everyone, 3, Small(3, battle));
            r.Until(() => tidus.Phase == "fighting", "his Go");
            tidus.Game.DuelEnds(PvpResult.AWins);
            r.Until(() => !tidus.Fighting, "home");
            Room.Home(tidus);
            r.Frames(60);
            Assert.That(r.Players.Select(p => p.Lua("BATTLE.armed .. ' ' .. tostring(BATTLE.held)")), Is.All.EqualTo("guest true"), "his next battle is everybody's again");
        }

        /// <summary>A game that cannot fight one claims nothing and hears nothing of the channel; when it can, it says so.</summary>
        [Test]
        public void WithoutAGameThatCanDuelNothingIsClaimed()
        {
            using var r = new Room(_dir, 1, others: (Stranger.Id, "Sam"));
            var tidus = r["Tidus"];
            tidus.Game.NoDuels = true;
            r.Frames(200);
            Assert.That(tidus.Claims.Caps & 0xC0, Is.EqualTo(0));
            Assert.That(tidus.Window("duels"), Is.Null);
            var sam = new Stranger(r, challenges: true);
            sam.Pose();
            sam.Challenge(9);
            r.Frames(200);
            Assert.That((tidus.Phase, tidus.Sent(9).Count), Is.EqualTo(("nil", 0)), "his challenge times out");
            tidus.Game.NoDuels = false;
            r.Until(() => (tidus.Claims.Caps & 0x46) == 0x46, "it says so as soon as it can");
            sam.Challenge(9);
            r.Until(() => tidus.Phase == "asked", "and is asked");
        }

        // ---- the windows ----------------------------------------------------------------------------------------------------------------------

        /// <summary>On a real panel of the review sizes (1600 by 900 at 1280x720): every window of a duel shows all it has, without a
        /// scrollbar, beside the room's own and inside the screen. In a full room only the players' list scrolls, within its own
        /// height, also where a reason stands under every other name.</summary>
        [Test]
        public void EveryWindowOfADuelFitsWhole([Values(3, 16)] int members)
        {
            var others = Enumerable.Range(0, members - 3).Select(i => ((uint)(20 + i), "A rather long name " + i)).ToArray();
            using var r = new Room(_dir, 3, others: others);
            for (int i = 0; i < others.Length; i += 2) r.Relay(others[i].Item1, 0, 1, PoseBytes(), 1);
            var tidus = r["Tidus"];
            tidus.Most = 0;
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var layer = new VisualElement();
            layer.style.width = 1600; layer.style.height = 900;
            panel.Root.Add(layer);
            var views = new ModWindows(tidus.Host);
            views.AttachForTest(layer);
            int wide = 1600, high = 900;
            void Fits(string what, params string[] ids)
            {
                for (int i = 0; i < 6; i++)
                {
                    r.Frame(100);
                    views.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: tidus.Game.InBattle, gameMenu: false, now: r.Now / 1000, paused: false);
                    panel.LayoutAt(wide, high, 1f);
                }
                foreach (string id in ids)
                {
                    var window = tidus.Window(id);
                    Assert.That(window, Is.Not.Null, what + ": no window " + id);
                    var root = views.RootOfForTest(window);
                    var body = root.Q<ScrollView>("mod-body-scroll");
                    if (body != null)
                    {
                        TestContext.Out.WriteLine($"{what}, {id}: {body.contentContainer.layout.height:F0} of {body.contentViewport.layout.height:F0}, at {root.worldBound}");
                        Assert.That(body.contentContainer.layout.height, Is.LessThanOrEqualTo(body.contentViewport.layout.height + 0.5f), what + ": " + id + " scrolls");
                    }
                    Assert.That((root.worldBound.xMin >= -0.5f, root.worldBound.yMin >= -0.5f, root.worldBound.xMax <= wide + 0.5f, root.worldBound.yMax <= high + 0.5f),
                        Is.EqualTo((true, true, true, true)), what + ": " + id + " is off the screen " + root.worldBound);
                    foreach (var label in root.Query<Button>().ToList())
                        Assert.That(label.worldBound.xMax, Is.LessThanOrEqualTo(root.worldBound.xMax + 0.5f), what + ": '" + label.text + "' sticks out");
                }
            }
            try
            {
                Fits("a room", "lobby", "duels");
                var players = views.RootOfForTest(tidus.Window("duels")).Q<ScrollView>("mod-section-scroll");
                Assert.That(players, Is.Not.Null, "the players have a list of their own");
                TestContext.Out.WriteLine($"{members} members: {players.contentContainer.layout.height:F0} of {players.contentViewport.layout.height:F0} in the list, most steps {tidus.Most}");
                Assert.That(players.contentContainer.layout.height > players.contentViewport.layout.height + 0.5f, Is.EqualTo(members > 3), "it scrolls in a full room alone");
                Assert.That(players.contentViewport.layout.height, Is.GreaterThan(members > 3 ? 150f : 50f), "and shows several of them at once");
                Assert.That(tidus.Most, Is.LessThan(18000));
                tidus.Do("X.duel_ui.notice, X.duel_ui.dirty = 'Your party is the host\\'s. Load your own save to duel.', true");
                Fits("a notice", "duels");
                (wide, high) = (1280, 720); // (an interface scaled to that many units)
                (layer.style.width, layer.style.height) = (wide, high);
                Fits("a small layer", "duels");
                (wide, high) = (1600, 900);
                (layer.style.width, layer.style.height) = (wide, high);
                r["Tidus"].Press("duels", "challenge_7");
                Fits("waiting", "duel");
                r["Yuna"].Press("duel", "accept");
                Fits("our pick", "duel");
                r["Tidus"].Press("duel", "pick_0");
                Fits("their pick", "duel");
                r.Until(() => tidus.Phase == "preview", "the time picks the rest", 2000, 96);
                Fits("the preview", "duel");
                r.Load();
                Fits("loading", "duel_fight");
                foreach (var p in r.Players.Take(2)) { p.Services.Scores.Begins(); p.Game.DuelLoads(); }
                r.Until(() => tidus.Phase == "fighting", "Go");
                tidus.Game.Turn(0, 0x100);
                tidus.Game.Point(0);
                Fits("fighting", "duel_fight");
                r.Ends(PvpResult.AWins);
                Fits("the result", "duel");
            }
            finally { views.Dispose(); }
        }

        [Test]
        public void TheDraftSaysWhoseTurnItIsAndWhatCannotBePicked()
        {
            using var r = new Room(_dir);
            r.Agree();
            r.Until(() => r["Tidus"].Item("duel", "pick_0") is { Dim: false }, "the first pick is the challenger's");
            r.Says("Tidus", "duel", "Draft · pick 1 of 6", "Your pick");
            r.Says("Yuna", "duel", "Tidus is picking");
            Assert.That(Enumerable.Range(0, 7).All(c => r["Yuna"].Item("duel", "pick_" + c).Dim), Is.True, "not her turn");
            r["Tidus"].Press("duel", "pick_4");
            r.Until(() => r["Yuna"].Item("duel", "pick_0") is { Dim: false }, "her turn");
            Assert.That(r["Yuna"].Item("duel", "pick_4").Dim, Is.True, "gone for both");
            r.Says("Yuna", "duel", "Draft · pick 2 of 6", "1 | Wakka");
            // a pass, and the team fights with one less
            r["Yuna"].Press("duel", "pass");
            r.Until(() => r["Yuna"].Text("duel").Contains("pick 3 of 6"), "passed");
            Assert.That(r["Tidus"].Lua("#X.duels.duel.draft.b .. ' ' .. X.duels.duel.draft.seq"), Is.EqualTo("0 2"));
        }
    }
}
