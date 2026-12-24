// FFXU (lane mp-plugin-rally): Rally, the characters of a player far from a shared battle who walk into it later, and that
// player's rallying cry (lib/rally.lua). The messages against bytes written here, apart from the mod's own Lua; the plans
// against the lineups that desktop games logged for theirs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerRallyTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-rally-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        /// <summary>The mod's own folder with <paramref name="main"/> in place of its main.lua, loaded.</summary>
        private static ModHost Load(string dir, string main)
        {
            string from = Path.Combine(Application.streamingAssetsPath, "mods", Id), to = Path.Combine(dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(to, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(from, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(to, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(from, ModManifest.FileName), Path.Combine(to, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(to, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host;
        }

        /// <summary>The module in the mod's sandbox: runs Lua that has it as <c>rally</c>.</summary>
        private Func<string, DynValue> Module()
        {
            var lua = Load(_dir, "rally = require('lib.rally')").Find(Id).Script;
            return code => lua.DoString(code);
        }

        private static string Text(byte[] body) => "'" + string.Concat(body.Select(b => "\\" + b.ToString("000"))) + "'";

        /// <summary>What a call answers: "true", or "false: why" with a reason that must be there.</summary>
        private static string Answer(DynValue v)
        {
            if (v.Type != DataType.Tuple) return v.ToPrintString();
            Assert.That(v.Tuple[1].Type, Is.EqualTo(DataType.String), "a reason");
            Assert.That(v.Tuple[1].String, Is.Not.Empty);
            return v.Tuple[0].ToPrintString() + ": " + v.Tuple[1].String;
        }

        // ---- who can play it: every game in the room ----------------------------------------------------------------------

        private const string Room = "local members = { { id = 9, name = 'Tidus' }, { id = 7, name = 'Mira' }, { id = 8, name = 'Bea', spectator = true } } ";

        [TestCase("rally = true", "[7] = { caps2 = 8 }, [8] = { caps2 = 8 }", true, TestName = "Rally: everybody can")]
        [TestCase("rally = true", "[7] = { caps2 = 0xF8 }, [8] = { caps2 = 0x48 }", true, TestName = "Rally: other claims beside it")]
        [TestCase("rally = true", "[7] = { caps2 = 8 }, [8] = { caps2 = 0xF7 }", false, TestName = "Rally: a spectator cannot")]
        [TestCase("rally = true", "[7] = { caps2 = 0xF7 }, [8] = { caps2 = 8 }", false, TestName = "Rally: a player cannot")]
        [TestCase("rally = true", "[7] = { caps2 = 8 }", false, TestName = "Rally: a spectator without a Pose yet")]
        [TestCase("rally = true", "[8] = { caps2 = 8 }", false, TestName = "Rally: a player without a Pose yet")]
        [TestCase("rally = true", "[7] = { caps2 = 8 }, [8] = { caps = 8 }", false, TestName = "Rally: the cry's bit is not its own")]
        [TestCase("rally = true", "[7] = { caps2 = 8 }, [8] = {}", false, TestName = "Rally: a Pose without its tails")]
        [TestCase("rally = false", "[7] = { caps2 = 8 }, [8] = { caps2 = 8 }", false, TestName = "Rally: off in the room")]
        [TestCase("", "[7] = { caps2 = 8 }, [8] = { caps2 = 8 }", false, TestName = "Rally: no such setting")]
        public void EveryOtherGameInTheRoomHasToRunTheWalkIns(string settings, string poses, bool allowed)
        {
            string got = Answer(Module()(Room + $"return rally.allowed({{ {settings} }}, members, 9, {{ {poses} }})"));
            Assert.That(got.StartsWith("true"), Is.EqualTo(allowed), got);
        }

        [TestCase("rally = true", 8, 8, 8, 8, true, TestName = "Cry: on when nothing is said of it")]
        [TestCase("rally = true, rally_call = true", 8, 8, 8, 8, true, TestName = "Cry: on")]
        [TestCase("rally = true, rally_call = false", 8, 8, 8, 8, false, TestName = "Cry: off")]
        [TestCase("rally = false, rally_call = true", 8, 8, 8, 8, false, TestName = "Cry: not without Rally")]
        [TestCase("rally = true", 8, 0xF7, 8, 8, false, TestName = "Cry: a spectator cannot")]
        [TestCase("rally = true", 0x06, 8, 8, 8, false, TestName = "Cry: a player cannot")]
        [TestCase("rally = true", 8, 8, 8, 0, false, TestName = "Cry: somebody runs no walk-ins")]
        public void TheCryNeedsRallyAndItsOwnBitFromEverybody(string settings, int caps7, int caps8, int walks7, int walks8, bool allowed)
        {
            var lua = Module();
            string rest = $"({{ {settings} }}, members, 9, {{ [7] = {{ caps = {caps7}, caps2 = {walks7} }}, [8] = {{ caps = {caps8}, caps2 = {walks8} }} }})";
            string got = Answer(lua(Room + "return rally.call_allowed" + rest));
            Assert.That(got.StartsWith("true"), Is.EqualTo(allowed), got);
            // the room's rule for the cry never takes the walk-ins away
            if (settings.StartsWith("rally = true") && (walks7 & walks8 & 8) != 0)
                Assert.That(Answer(lua(Room + "return rally.allowed" + rest)), Is.EqualTo("true"));
        }

        [Test]
        public void TheReasonNamesWhoseGameItIsAndOurOwnIsNotAsked()
        {
            var lua = Module();
            Assert.That(Answer(lua(Room + "return rally.allowed({ rally = true }, members, 9, { [7] = { caps2 = 8 }, [8] = { caps2 = 0 } })")), Does.Contain("Bea"));
            Assert.That(Answer(lua(Room + "return rally.allowed({ rally = true }, members, 9, { [8] = { caps2 = 8 } })")), Does.Contain("Mira"));
            Assert.That(Answer(lua("return rally.allowed({ rally = true }, { { id = 9, name = 'Tidus' } }, 9, {})")), Is.EqualTo("true"), "nobody else is there");
        }

        [Test]
        public void ThePosesAndSettingsAreTheOnesTheModReads()
        {
            // a Pose off the wire, and settings as the room keeps them: the field names are theirs, not this test's
            string got = Answer(Module()(@"
                local pose, room = require('lib.pose'), require('lib.room')
                local body = pose.encode{ tick = 1, room = 7, x = 0, y = 0, z = 0, facing = 0, speed = 0, anim = 0, state = 0, model = 0, gait = 0 }
                local settings = room.read_settings('{}', ffxu.json.decode).values
                local plain, able = pose.decode(body), pose.decode(body:sub(1, 35) .. '\8' .. body:sub(37, 39) .. '\8')
                local members = { { id = 7, name = 'Mira' } }
                assert(not rally.allowed(settings, members, 9, { [7] = plain }))
                assert(rally.allowed(settings, members, 9, { [7] = able }))
                return rally.call_allowed(settings, members, 9, { [7] = able })"));
            Assert.That(got, Is.EqualTo("true"));
        }

        // ---- the host's plan ----------------------------------------------------------------------------------------------

        /// <summary>A Lua list. (MoonSharp's own <c>Values</c> also has a nil for what table.remove took off the end.)</summary>
        private static IEnumerable<DynValue> List(DynValue list) => list.Table.Values.Where(v => !v.IsNil());

        private static string Bytes(DynValue list) => string.Concat(List(list).Select(v => ((int)v.Number).ToString("X2")));

        /// <summary>"front / start line / reserve / late", the late ones as slot:character@turn.</summary>
        private static string Plan(DynValue v)
        {
            if (v.ToScalar().IsNil()) return Answer(v);
            var p = v.ToScalar().Table;
            string late = string.Join(" ", List(p.Get("late")).Select(m => $"{m.Table.Get("slot").Number}:{m.Table.Get("chr").Number}@{m.Table.Get("arrive").Number}"));
            return $"{Bytes(p.Get("front"))} / {Bytes(p.Get("line"))} / {Bytes(p.Get("reserve"))} / {late}";
        }

        /// <summary>Host 9 at the origin of room 223 with Tidus, Auron, Wakka and Rikku; 7 has the others.</summary>
        private static string Planned(string poses, string front = "5, 3, 4", string reserve = "2, 6, 1, 0", string seats = "[0] = 9, 7, 9, 7, 9, 7, 9", string more = "") =>
            $"return rally.plan{{ host = 9, host_pos = {{ room = 223, x = 0, y = 0, z = 0 }}, member_poses = {{ {poses} }}, seats = {{ {seats} }}, "
            + $"party_front = {{ {front} }}, party_reserve = {{ {reserve} }}, {more} }}";

        private static string At(double x, double y = 0, double z = 0, int room = 223, string fresh = "true", int id = 7) =>
            FormattableString.Invariant($"[{id}] = {{ room = {room}, x = {x}, y = {y}, z = {z}, fresh = {fresh} }}, ");

        [TestCase(0, 0)]
        [TestCase(299.9, 0)]
        [TestCase(300, 0)]
        [TestCase(300.1, 1)]
        [TestCase(301, 1)]
        [TestCase(457, 1)] // (this one, 950, 1475 and 1600 are about how far away players were when desktop games logged these turns)
        [TestCase(749.9, 1)]
        [TestCase(750, 2)]
        [TestCase(950, 2)]
        [TestCase(1199.9, 2)]
        [TestCase(1200, 3)]
        [TestCase(1475, 3)]
        [TestCase(1600, 3)]
        [TestCase(2549.9, 5)]
        [TestCase(2550, 6)]
        [TestCase(3000, 6)]
        [TestCase(10000, 6)]
        [TestCase(346000, 6)]
        public void TheFirstMenuBeyondThreeHundredUnitsThenOneForEachFurtherFourHundredFifty(double units, int turn)
        {
            var lua = Module();
            string late = turn == 0 ? "" : $"0:5@{turn} 1:3@{turn}";
            string line = turn == 0 ? "050304 / 050304 / 02060100 / " : "050304 / FFFF04 / 020601000503 / ";
            foreach (string pose in new[] { At(units), At(0, 0, -units), At(0, units) })
                Assert.That(Plan(lua(Planned(pose))), Is.EqualTo(line + late), pose);
        }

        [Test]
        public void HeightCountsAsFarAsTheGroundDoes()
        {
            // 200 along x, 200 up and 100 along z: 300 in all
            var lua = Module();
            Assert.That(Plan(lua(Planned(At(200, -200, 100)))), Does.EndWith("/ "));
            Assert.That(Plan(lua(Planned(At(200, -200, 101)))), Does.EndWith("/ 0:5@1 1:3@1"));
        }

        [TestCase("[7] = { room = 224, x = 0, y = 0, z = 0, fresh = true }", TestName = "Another room")]
        [TestCase("[7] = { room = 223, x = 0, y = 0, z = 0, fresh = false }", TestName = "An old Pose")]
        [TestCase("[7] = { room = 223, x = 0, y = 0, z = 0 }", TestName = "A Pose nobody says is new")]
        [TestCase("[7] = { room = 223, x = 0/0, y = 0, z = 0, fresh = true }", TestName = "A place that is no number")]
        [TestCase("", TestName = "No Pose")]
        public void WhoseWayIsNotKnownComesAtTheFourthMenu(string poses) =>
            Assert.That(Plan(Module()(Planned(poses))), Is.EqualTo("050304 / FFFF04 / 020601000503 / 0:5@4 1:3@4"));

        [Test]
        public void TheLineupsAreTheOnesDesktopGamesLogged()
        {
            var lua = Module();
            string away = At(0, room: 266);
            // all three are the far player's: somebody has to start, and with one distance for all it is the first
            Assert.That(Plan(lua(Planned(away, "1, 3, 5", "2, 6, 4, 0"))), Is.EqualTo("010305 / 01FFFF / 020604000305 / 1:3@4 2:5@4"));
            // three players, one of them far (Lulu alone is theirs); then two of them, with Lulu and Wakka
            string three = "[0] = 9, 9, 9, 8, 9, 7, 9";
            Assert.That(Plan(lua(Planned(away + At(10, id: 8), seats: three))), Is.EqualTo("050304 / FF0304 / 0206010005 / 0:5@4"));
            Assert.That(Plan(lua(Planned(away, seats: "[0] = 9, 9, 9, 9, 7, 7, 9"))), Is.EqualTo("050304 / FF03FF / 020601000504 / 0:5@4 2:4@4"));
            Assert.That(Plan(lua(Planned(away, seats: "[0] = 9, 9, 9, 9, 7, 9, 9"))), Is.EqualTo("050304 / 0503FF / 0206010004 / 2:4@4"));
        }

        [Test]
        public void SomebodyAlwaysStartsAndItIsWhoIsNearest()
        {
            var lua = Module();
            string seats = "[0] = 6, 7, 8, 9, 9, 9, 9";
            Assert.That(Plan(lua(Planned(At(3000, id: 6) + At(800) + At(0, id: 8, room: 5), "0, 1, 2", "3", seats))),
                Is.EqualTo("000102 / FF01FF / 030002 / 0:0@6 2:2@4"));
            Assert.That(Plan(lua(Planned(At(3000, id: 6), "0, 255, 255", "3", seats))), Is.EqualTo("00FFFF / 00FFFF / 03 / "), "alone in the line");
        }

        [Test]
        public void TheHostsOwnAndNobodysCharactersStart()
        {
            var lua = Module();
            // the host's place is not among the poses, and need not be; Seymour has no seat among the seven and is the host's
            Assert.That(Plan(lua(Planned("", "0, 2, 7", "4"))), Is.EqualTo("000207 / 000207 / 04 / "));
            Assert.That(Plan(lua(Planned("", "0, 2, 4", "6", "[0] = 0, 7, 9, 7, 9, 7, 9"))), Is.EqualTo("000204 / 000204 / 06 / "));
        }

        [Test]
        public void WhoAFiendCaughtIsThereFromTheStart()
        {
            var lua = Module();
            string far = At(900) + At(900, id: 8), seats = "[0] = 9, 7, 9, 8, 9, 7, 9";
            Assert.That(Plan(lua(Planned(far, seats: seats, more: "caught = 7"))), Is.EqualTo("050304 / 05FF04 / 0206010003 / 1:3@2"));
            Assert.That(Plan(lua(Planned(far, seats: seats, more: "caught = 9"))), Is.EqualTo("050304 / FFFF04 / 020601000503 / 0:5@2 1:3@2"), "the host");
            Assert.That(Plan(lua(Planned("", seats: seats, more: "caught = 7"))), Is.EqualTo("050304 / 05FF04 / 0206010003 / 1:3@4"), "without a Pose too");
        }

        [Test]
        public void ALatecomerTakesAFreePlaceOfTheReserve() =>
            Assert.That(Plan(Module()(Planned("", reserve: "2, 255, 6, 255, 255"))), Is.EqualTo("050304 / FFFF04 / 02050603FF / 0:5@4 1:3@4"));

        [Test]
        public void TheSameQuestionHasTheSameAnswerAndChangesNothing()
        {
            var got = Module()(@"
                local o = { host = 9, host_pos = { room = 1, x = 0, y = 0, z = 0 }, member_poses = {}, seats = { owners = { [0] = 9, 7, 9, 7, 9, 7, 9 } },
                  party_front = { 5, 3, 4 }, party_reserve = { 2, 6 } }
                local a, b = rally.plan(o), rally.plan(o)
                a.front[1], a.reserve[1] = 99, 99
                return table.concat(o.party_front, ' ') .. '/' .. table.concat(o.party_reserve, ' ') .. '/' .. rally.encode_plan(b):byte(5, -1)").String;
            Assert.That(got, Does.StartWith("5 3 4/2 6/"), "seats of lib/seats.lua are read too");
        }

        [TestCase("party_front = { 5, 5, 4 }", TestName = "Somebody twice")]
        [TestCase("party_front = { 255, 255, 255 }", TestName = "Nobody at all")]
        [TestCase("party_front = {}", TestName = "No line")]
        [TestCase("party_front = { 8, 3, 4 }", TestName = "An aeon")]
        [TestCase("host = false", TestName = "No host")]
        [TestCase("host_pos = false", TestName = "A host nobody knows the place of")]
        public void ALineThatIsNoneHasNoPlan(string wrong)
        {
            string got = Plan(Module()("local o = { host = 9, host_pos = { room = 1, x = 0, y = 0, z = 0 }, member_poses = {}, seats = { [0] = 9, 7, 9, 7, 9, 7, 9 }, "
                + "party_front = { 5, 3, 4 }, party_reserve = {} } for k, v in pairs({ " + wrong + " }) do o[k] = v end return rally.plan(o)"));
            Assert.That(got, Does.StartWith("nil: "));
        }

        // ---- the plan in the Start ----------------------------------------------------------------------------------------

        /// <summary>Whether a host writes such a block, by the notes: the line before the battle, then who of it comes later.</summary>
        private static bool Fits(byte[] b)
        {
            if (b.Length < 4 || b[3] > 3 || b.Length != 4 + 3 * b[3]) return false;
            var line = b.Take(3).Where(c => c != 0xFF).ToArray();
            if (line.Any(c => c > 7) || line.Distinct().Count() != line.Length) return false;
            var late = Enumerable.Range(0, b[3]).Select(i => (Slot: b[4 + 3 * i], Chr: b[5 + 3 * i], Arrive: b[6 + 3 * i])).ToArray();
            return late.All(m => m.Slot <= 2 && m.Chr <= 6 && b[m.Slot] == m.Chr && m.Arrive >= 1 && m.Arrive <= 6)
                && late.Select(m => m.Slot).Distinct().Count() == late.Length && line.Length > late.Length;
        }

        private static readonly byte[] Two = { 5, 3, 4, 2, 0, 5, 4, 1, 3, 4 }, One = { 5, 3, 4, 1, 2, 4, 6 }, None = { 0xFF, 7, 0, 0 };

        /// <summary>Reads a block, and when it reads, writes it again: the bytes have to be the same.</summary>
        private static string Read(Func<string, DynValue> lua, byte[] block)
        {
            var got = lua($"local p, why = rally.decode_plan({Text(block)}) if not p then return nil, why end return assert(rally.encode_plan(p))");
            return got.Type == DataType.String ? FakeRelay.Hex(got.String) : Answer(got);
        }

        [Test]
        public void AHostsPlanIsWrittenAsTheStartHasIt()
        {
            var lua = Module();
            Assert.That(FakeRelay.Hex(lua(Planned("").Replace("return rally.plan{", "return rally.encode_plan(rally.plan{") + ")").String), Is.EqualTo("050304" + "02" + "000504" + "010304"));
            foreach (byte[] block in new[] { Two, One, None }) Assert.That(Read(lua, block), Is.EqualTo(FakeRelay.Hex(block)));
            var one = lua($"return rally.decode_plan({Text(One)})").Table;
            var m = one.Get("late").Table.Get(1).Table;
            Assert.That((Bytes(one.Get("front")), Bytes(one.Get("line")), m.Get("slot").Number, m.Get("chr").Number, m.Get("arrive").Number), Is.EqualTo(("050304", "0503FF", 2.0, 4.0, 6.0)));
        }

        [TestCase("05030404000504010304020401000504", TestName = "Four of them")]
        [TestCase("050304ff000504010304", TestName = "255 of them")]
        [TestCase("05030403000504010304020404", TestName = "All three: nobody would start")]
        [TestCase("05030402000504000504", TestName = "One of them twice")]
        [TestCase("05030402000504010504", TestName = "A character twice")]
        [TestCase("05030402000504000304", TestName = "A slot twice")]
        [TestCase("05030401010504", TestName = "Another slot than their own")]
        [TestCase("05030401030504", TestName = "A slot there is not")]
        [TestCase("07030401000704", TestName = "Seymour late")]
        [TestCase("08030400", TestName = "An aeon in the line")]
        [TestCase("05050400", TestName = "The line has somebody twice")]
        [TestCase("ffffff00", TestName = "An empty line")]
        [TestCase("ff030401 00ff04", TestName = "Nobody comes late")]
        [TestCase("05030401000500", TestName = "Turn 0")]
        [TestCase("05030401000507", TestName = "Turn 7")]
        [TestCase("050304020005040103", TestName = "Cut short")]
        [TestCase("0503040100050400", TestName = "A byte too many")]
        [TestCase("050304", TestName = "No count")]
        [TestCase("", TestName = "Nothing")]
        public void ABlockNoHostWritesIsRefused(string hex)
        {
            byte[] block = FakeRelay.FromHex(hex.Replace(" ", ""));
            Assert.That(Fits(block), Is.False);
            Assert.That(Read(Module(), block), Does.StartWith("nil: "));
        }

        [Test]
        public void WhateverAStrangerWritesIsReadRightOrRefused()
        {
            var lua = Module();
            void Same(byte[] block) => Assert.That(Read(lua, block).StartsWith("nil: "), Is.EqualTo(!Fits(block)), FakeRelay.Hex(block));
            foreach (byte[] good in new[] { Two, One, None })
            {
                for (int n = 0; n <= 20; n++) Same(good.Concat(new byte[20]).Take(n).ToArray());
                for (int at = 0; at < good.Length; at++)
                    for (int v = 0; v < 256; v++) { var b = (byte[])good.Clone(); b[at] = (byte)v; Same(b); }
            }
            var random = new System.Random(20261225);
            int read = 0;
            for (int i = 0; i < 4000; i++)
            {
                // near enough to a plan that some are: small numbers, the length mostly right
                int n = random.Next(0, 4);
                var b = new byte[Math.Max(0, 4 + 3 * n + (random.Next(8) == 0 ? random.Next(-2, 3) : 0))];
                for (int k = 0; k < b.Length; k++) b[k] = (byte)(random.Next(12) == 0 ? 0xFF : random.Next(0, 8));
                if (b.Length > 3) b[3] = (byte)n;
                for (int k = 4; k + 1 < b.Length && random.Next(4) > 0; k += 3) { b[k] %= 3; b[k + 1] = b[b[k]]; }
                Same(b);
                if (Fits(b)) read++;
            }
            Assert.That(read, Is.GreaterThan(200), "plans among them");
        }

        [Test]
        public void WhatIsNoPlanIsNotWrittenAndWhatIsNoTextIsNotRead()
        {
            var lua = Module();
            foreach (string plan in new[]
                     {
                         "nil", "7", "{}", "{ front = { 5, 3, 4 } }", "{ front = { 5, 3, 4 }, late = { {} } }", "{ front = { 5, 3, 4 }, late = { 1 } }",
                         "{ front = { 5, 3 }, late = {} }", "{ front = { 5.5, 3, 4 }, late = {} }", "{ front = { 5, 3, 4 }, late = { { slot = 0, chr = 5, arrive = 1.5 } } }",
                         "{ front = { 5, 3, 4 }, late = { { slot = 0, chr = 5, arrive = 0 } } }", "{ front = { 5, 3, 4 }, late = { { slot = 0, chr = 5, arrive = 0/0 } } }",
                     })
                Assert.That(Answer(lua($"return rally.encode_plan({plan})")), Does.StartWith("nil: "), plan);
            foreach (string block in new[] { "nil", "7", "{}", "'\\u{100}\\3\\4\\0'" })
                Assert.That(Answer(lua($"return rally.decode_plan({block})")), Does.StartWith("nil: "), block);
        }

        // ---- who walks in, and when ---------------------------------------------------------------------------------------

        /// <summary>One game's latecomers, <c>a</c>: Lulu (slot 0) and Kimahri (slot 1) are 7's and come at the 2nd and the 4th
        /// menu, Wakka (slot 2) is the host's and starts. <c>came</c> has who was brought in.</summary>
        private Func<string, DynValue> Arrivals(string late = "{ slot = 0, chr = 5, arrive = 2 }, { slot = 1, chr = 3, arrive = 4 }", string bring = "")
        {
            var lua = Module();
            lua($@"came, logs = {{}}, {{}}
                a = rally.arrivals.new{{ log = function(text) logs[#logs + 1] = text end, bring_in = function(slot, chr) came[#came + 1] = slot .. ':' .. chr {bring} end }}
                plan = {{ front = {{ 5, 3, 4 }}, late = {{ {late} }} }}
                seats = {{ [0] = 9, 7, 9, 7, 9, 7, 9 }}
                function run(list) local out = {{}} for i, m in ipairs(list) do out[i] = m.slot .. ':' .. m.chr end return table.concat(out, ' ') end
                function all() return table.concat(came, ' ') end
                a:begin(plan, seats)");
            return lua;
        }

        private static string Say(Func<string, DynValue> lua, string expression) => lua("return tostring(" + expression + ")").String;

        [Test]
        public void EachWalksInOnceAtTheirMenu()
        {
            var lua = Arrivals();
            var came = Enumerable.Range(1, 6).Select(turn => Say(lua, $"run(a:on_turn({turn}))")).ToArray();
            Assert.That(came, Is.EqualTo(new[] { "", "0:5", "", "1:3", "", "" }));
            Assert.That(Say(lua, "all()"), Is.EqualTo("0:5 1:3"), "the battle was told the same");
        }

        [Test]
        public void ASecondMenuInOneTurnBringsNobodyAgainAndAMenuMissedNobodyLess()
        {
            var lua = Arrivals();
            Assert.That(Say(lua, "run(a:on_turn(2)) .. '|' .. run(a:on_turn(2)) .. '|' .. run(a:on_turn(1)) .. '|' .. run(a:on_turn(6))"), Is.EqualTo("0:5|||1:3"));
            Assert.That(Say(Arrivals(), "run(a:on_turn(9))"), Is.EqualTo("0:5 1:3"), "both at once, by slot");
        }

        [Test]
        public void ALostFightWaitsForWhoIsOnTheWay()
        {
            var lua = Arrivals();
            var waits = Enumerable.Range(1, 5).Select(turn => { lua($"a:on_turn({turn})"); return Say(lua, "a:should_veto_wipe()"); }).ToArray();
            Assert.That(waits, Is.EqualTo(new[] { "true", "true", "true", "false", "false" }));
            Assert.That(Say(Arrivals(""), "a:should_veto_wipe()"), Is.EqualTo("false"), "nobody comes late");
        }

        [Test]
        public void WhenThePartyFallsAllWhoAreOnTheWayComeAtOnce()
        {
            // no menu opens for a party that lies on the ground, so no turn would ever bring them
            var lua = Arrivals();
            Assert.That(Say(lua, "run(a:on_turn(1)) .. '|' .. run(a:rescue()) .. '|' .. tostring(a:should_veto_wipe()) .. '|' .. run(a:rescue())"), Is.EqualTo("|0:5 1:3|false|"));
            Assert.That(Say(lua, "run(a:on_turn(4)) .. all()"), Is.EqualTo("0:5 1:3"), "and not again at their turns");
        }

        [Test]
        public void NobodyWalksInBesideAnAeon()
        {
            var lua = Arrivals();
            Assert.That(Say(lua, "run(a:on_aeon(true)) .. run(a:on_turn(2)) .. run(a:on_turn(3))"), Is.EqualTo(""));
            Assert.That(Say(lua, "a:should_veto_wipe()"), Is.EqualTo("false"), "an aeon that falls is the game's own affair");
            Assert.That(Say(lua, "run(a:rescue())"), Is.EqualTo(""));
            Assert.That(Say(lua, "run(a:on_aeon(false))"), Is.EqualTo("0:5"), "the party is back: who is due comes, the other does not yet");
            Assert.That(Say(lua, "a:should_veto_wipe()"), Is.EqualTo("true"));
        }

        [Test]
        public void WhoWasSwitchedInBeforeTheirTurnDoesNotWalkInToo()
        {
            var lua = Arrivals();
            Assert.That(Say(lua, "tostring(a:on_switched_in(5)) .. tostring(a:on_switched_in(5)) .. tostring(a:on_switched_in(4))"), Is.EqualTo("truefalsefalse"));
            Assert.That(Say(lua, "run(a:on_turn(5))"), Is.EqualTo("1:3"));
            Assert.That(Say(lua, "a:should_veto_wipe()"), Is.EqualTo("false"));
        }

        [Test]
        public void WhoseOwnerLeftStillComesAtTheSameTurnForWhoHasTheSeatNow()
        {
            // the games hear of it at different turns: were the walk-in called off for it, one would have it and another not
            var lua = Arrivals();
            string Owners() => Say(lua, "(function() local out = {} for _, m in ipairs(a:pending()) do out[#out + 1] = m.chr .. '=' .. m.owner end return table.concat(out, ' ') end)()");
            Assert.That(Owners(), Is.EqualTo("5=7 3=7"));
            lua("a:on_seat(8, 9)");
            Assert.That(Owners(), Is.EqualTo("5=7 3=7"), "another player's seats");
            lua("a:on_seat(7, 9)");
            Assert.That(Owners(), Is.EqualTo("5=9 3=9"));
            Assert.That(Say(lua, "a:should_veto_wipe()"), Is.EqualTo("true"));
            Assert.That(Say(lua, "run(a:on_turn(2)) .. ' ' .. run(a:on_turn(4)) .. ' ' .. tostring(a:should_veto_wipe())"), Is.EqualTo("0:5 1:3 false"));
        }

        [Test]
        public void ALatecomerWhomNobodyPlaysComesTooAndHoldsNoLostFightUp()
        {
            var lua = Arrivals();
            lua("a:on_seat(7, 0)");
            Assert.That(Say(lua, "run(a:on_turn(2)) .. '|' .. tostring(a:should_veto_wipe()) .. '|' .. run(a:rescue()) .. '|' .. tostring(a:should_veto_wipe())"), Is.EqualTo("0:5|true|1:3|false"));
        }

        [Test]
        public void ABattleNobodySharesAnyMoreHasThemAllAtOnce()
        {
            Assert.That(Say(Arrivals(), "run(a:go_alone()) .. '|' .. tostring(a:should_veto_wipe())"), Is.EqualTo("0:5 1:3|false"));
            var lua = Arrivals();
            Assert.That(Say(lua, "run(a:on_aeon(true)) .. run(a:go_alone()) .. '|' .. run(a:on_aeon(false))"), Is.EqualTo("|0:5 1:3"), "after the aeon");
        }

        [Test]
        public void TheEndOfABattleForgetsThem()
        {
            var lua = Arrivals();
            lua("a:on_aeon(true) a:on_turn(3) a:reset()");
            Assert.That(Say(lua, "tostring(a:should_veto_wipe()) .. #a:pending() .. run(a:on_turn(6)) .. run(a:rescue()) .. all()"), Is.EqualTo("false0"));
            // the next battle counts from its own first menu, and no aeon is out in it
            Assert.That(Say(lua, "(function() a:begin(plan, seats) return run(a:on_turn(1)) .. '|' .. run(a:on_turn(2)) end)()"), Is.EqualTo("|0:5"));
            Assert.That(Say(lua, "(function() a:begin(nil, seats) return tostring(a:should_veto_wipe()) .. run(a:on_turn(6)) end)()"), Is.EqualTo("false"), "a battle without a plan");
        }

        [TestCase("error('no such place')")]
        [TestCase("return false, 'no such place'")]
        public void WhomTheGameDoesNotTakeIsNotWaitedForAndStopsNobodyElse(string refuses)
        {
            var lua = Arrivals(bring: "if chr == 5 then " + refuses + " end");
            Assert.That(Say(lua, "run(a:rescue()) .. '|' .. all() .. '|' .. tostring(a:should_veto_wipe())"), Is.EqualTo("1:3|0:5 1:3|false"));
            Assert.That(Say(lua, "#logs .. logs[1]"), Does.StartWith("1").And.Contain("no such place"));
        }

        [Test]
        public void ACallbackThatAsksAgainFindsThemComeAlready()
        {
            var lua = Arrivals(bring: "a:on_turn(9) a:rescue()");
            Assert.That(Say(lua, "run(a:on_turn(4)) .. '|' .. all()"), Does.EndWith("|0:5 1:3"), "each once");
        }

        [TestCase(9)]
        [TestCase(0)]
        public void EveryGameHasTheSameWalkInsHoweverLateItHearsOfTheSeats(int to)
        {
            // the games play the same turns; the host's Seat reaches each of them before another one
            var logs = Enumerable.Range(0, 7).Select(at =>
            {
                var lua = Arrivals();
                var log = new List<string>();
                for (int turn = 1; turn <= 6; turn++)
                {
                    if (turn == at) lua($"a:on_seat(7, {to})");
                    log.Add(turn + " " + Say(lua, $"run(a:on_turn({turn}))") + " " + Say(lua, "a:should_veto_wipe()"));
                }
                return string.Join(", ", log);
            }).Distinct().ToArray();
            Assert.That(logs, Is.EqualTo(new[] { "1  true, 2 0:5 true, 3  true, 4 1:3 false, 5  false, 6  false" }));
        }
    }
}
