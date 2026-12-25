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
            Assert.That(Answer(lua(Room + "return rally.allowed({ rally = true }, members, 9, { [8] = { caps2 = 8 } })")), Does.Contain("Mira").And.Contain("not know yet"));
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
            foreach (string pose in new[] { At(units), At(0, 0, -units), At(-units, 5000) })
                Assert.That(Plan(lua(Planned(pose))), Is.EqualTo(line + late), pose);
        }

        [Test]
        public void OnlyTheWayOverTheGroundCountsNotTheHeight()
        {
            var lua = Module();
            foreach (double y in new[] { 301.0, -400, 3000, -100000 })
                Assert.That(Plan(lua(Planned(At(0, y)))), Is.EqualTo("050304 / 050304 / 02060100 / "), y + " above or below is near");
            // 180 along x and 240 along z: 300 over the ground, whatever the height
            Assert.That(Plan(lua(Planned(At(180, -400, 240)))), Does.EndWith("/ "));
            Assert.That(Plan(lua(Planned(At(180, -400, 241)))), Does.EndWith("/ 0:5@1 1:3@1"));
        }

        [TestCase("[7] = { room = 224, x = 0, y = 0, z = 0, fresh = true }", TestName = "Another room")]
        [TestCase("[7] = { room = 223, x = 0, y = 0, z = 0, fresh = false }", TestName = "An old Pose")]
        [TestCase("[7] = { room = 223, x = 0, y = 0, z = 0 }", TestName = "A Pose nobody says is new")]
        [TestCase("[7] = { room = 223, x = 0/0, y = 0, z = 0, fresh = true }", TestName = "A place that is no number")]
        [TestCase("[7] = { room = 223, x = 0, y = 0, z = 0, fresh = true, state = 16 }", TestName = "Loading, near")]
        [TestCase("[7] = { room = 223, x = 3000, y = 0, z = 0, fresh = true, state = 16 }", TestName = "Loading, far")]
        [TestCase("[7] = { room = 223, x = 0, y = 0, z = 0, fresh = true, state = 32 }", TestName = "No player to see")]
        [TestCase("", TestName = "No Pose")]
        public void WhoseWayIsNotKnownComesAtTheFourthMenu(string poses) =>
            Assert.That(Plan(Module()(Planned(poses))), Is.EqualTo("050304 / FFFF04 / 020601000503 / 0:5@4 1:3@4"));

        [Test]
        public void OfAPosesStatesOnlyLoadingAndNoPlayerCountAsAnotherRoom()
        {
            // the Pose off the wire, beside the host: every state there is, alone and with the others
            var lua = Module();
            lua("pose = require('lib.pose') function at(state) local p = pose.decode(pose.encode{ tick = 1, room = 223, x = 9, y = 9, z = 9, facing = 0, speed = 0, "
                + "anim = 0, state = state, model = 0, gait = 0 }) p.fresh = true return p end");
            for (int state = 0; state < 128; state++)
                Assert.That(Plan(lua(Planned($"[7] = at({state})"))), Does.EndWith((state & (16 | 32)) != 0 ? "/ 0:5@4 1:3@4" : "/ 050304 / 02060100 / "), "state " + state);
        }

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
                Is.EqualTo("000102 / FF01FF / 030200 / 2:2@4 0:0@6"));
            Assert.That(Plan(lua(Planned(At(3000, id: 6), "0, 255, 255", "3", seats))), Is.EqualTo("00FFFF / 00FFFF / 03 / "), "alone in the line");
        }

        [Test]
        public void LatecomersAreListedInTheOrderTheyComeAndThoseOfOneTurnBySlot()
        {
            var lua = Module();
            string seats = "[0] = 9, 7, 9, 8, 9, 7, 9", far = At(3000) + At(400, id: 8);
            Assert.That(Plan(lua(Planned(far, seats: seats))), Is.EqualTo("050304 / FFFF04 / 020601000305 / 1:3@1 0:5@6"), "into the reserve in that order too");
            Assert.That(Plan(lua(Planned(At(400) + At(400, id: 8), seats: seats))), Does.EndWith("/ 0:5@1 1:3@1"));
            Assert.That(FakeRelay.Hex(lua(Planned(far, seats: seats).Replace("return rally.plan{", "return rally.encode_plan(rally.plan{") + ")").String), Is.EqualTo("050304" + "02" + "010301" + "000506"));
            Assert.That(lua("local a = rally.arrivals.new{} a:begin(" + Planned(far, seats: seats).Substring(7) + $", {{ {seats} }}) return a:pending()[1].chr").Number, Is.EqualTo(3), "who comes next is the first of them");
        }

        [Test]
        public void TheHostsOwnAndNobodysCharactersStart()
        {
            var lua = Module();
            // the host's place is not among the poses, and need not be; Seymour has no seat among the seven and is the host's
            Assert.That(Plan(lua(Planned("", "0, 2, 7", "4"))), Is.EqualTo("000207 / 000207 / 04 / "));
            Assert.That(Plan(lua(Planned("", "0, 2, 4", "6", "[0] = 0, 7, 9, 7, 9, 7, 9"))), Is.EqualTo("000204 / 000204 / 06 / "));
            Assert.That(Plan(lua(Planned("", "0, 2, 7", "4", "[0] = 9, 7, 9, 7, 9, 7, 9, 7"))), Is.EqualTo("000207 / 000207 / 04 / "), "whoever has his seat: no Start can bring him late");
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
            Assert.That(Say(Arrivals(), "run(a:on_turn(9))"), Is.EqualTo("0:5 1:3"), "both at once, as the plan has them");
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

        [TestCase("", "a:rescue()")]
        [TestCase("", "a:go_alone()")]
        [TestCase("a:on_aeon(true) a:on_turn(4)", "a:on_aeon(false)")]
        public void ASwitchThatIsToldFirstIsNotBroughtInAgainWhoeverCallsTheRest(string before, string call)
        {
            var lua = Arrivals();
            lua(before + " a:on_switched_in(5)");
            Assert.That(Say(lua, $"run({call}) .. '|' .. all()"), Is.EqualTo("1:3|1:3"));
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

        [Test]
        public void ABattlePlayedAloneDoesNotMakeTheNextOneSo()
        {
            foreach (string between in new[] { "", "a:reset()" })
            {
                var lua = Arrivals();
                lua("a:go_alone() " + between + " came = {} a:begin(plan, seats)");
                Assert.That(Say(lua, "run(a:on_turn(1)) .. '|' .. run(a:on_turn(2)) .. '|' .. #a:pending()"), Is.EqualTo("|0:5|1"), "each at their own menu again");
            }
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

        // ---- the rallying cry: its message, and the byte behind a command ---------------------------------------------------

        private const uint Battle = 0x00090001;

        private static byte[] Call(uint battle = Battle, uint chr = 5, uint rest = 0, byte kind = 14) =>
            new[] { kind }.Concat(BitConverter.GetBytes(battle)).Concat(BitConverter.GetBytes(chr)).Concat(BitConverter.GetBytes(rest)).ToArray();

        [Test]
        public void ACallIsTheThirteenBytesADesktopGameSends()
        {
            var lua = Module();
            // recorded between two desktop games: Lulu's player, in battle 0x00010001
            const string sent = "0e010001000500000000000000";
            Assert.That(FakeRelay.Hex(lua("return rally.encode_call(0x10001, 5)").String), Is.EqualTo(sent));
            var got = lua($"return rally.decode_call({Text(FakeRelay.FromHex(sent))}, 0x10001)").Table;
            Assert.That((got.Get("battle").Number, got.Get("chr").Number), Is.EqualTo((65537.0, 5.0)));
            Assert.That(FakeRelay.Hex(lua("return rally.encode_call(0xFFFFFFFF, 0)").String), Is.EqualTo("0effffffff0000000000000000"));
        }

        [Test]
        public void ACallOfAnotherLengthKindBattleOrCharacterIsRefused()
        {
            var lua = Module();
            string Read(byte[] body) => Answer(lua($"local m, why = rally.decode_call({Text(body)}, {Battle}) if not m then return nil, why end return m.chr"));
            for (uint chr = 0; chr < 300; chr++) Assert.That(Read(Call(chr: chr)), chr <= 6 ? Is.EqualTo("" + chr) : Does.StartWith("nil: "));
            for (int n = 0; n < 30; n++) Assert.That(Read(Call().Concat(new byte[30]).Take(n).ToArray()).StartsWith("nil: "), Is.EqualTo(n != 13), n + " bytes");
            foreach (byte[] bad in new[]
                     {
                         Call(kind: 10), Call(kind: 0), Call(battle: Battle + 1), Call(battle: 0), Call(battle: Battle | 0x80000000), Call(rest: 1), Call(rest: 0x80000000),
                         Call(chr: 0x105), Call(chr: 0x05000000), Call(chr: uint.MaxValue),
                     })
                Assert.That(Read(bad), Does.StartWith("nil: "), FakeRelay.Hex(bad));
            foreach (string body in new[] { "nil", "7", "{}", "('\\u{100}'):rep(13)" })
                Assert.That(Answer(lua($"return rally.decode_call({body}, {Battle})")), Does.StartWith("nil: "), body);
            foreach (string args in new[] { "nil, 5", "-1, 5", "0x100000000, 5", "1.5, 5", "1, 7", "1, -1", "1, nil", "1, 255", "1, 0/0", "'x', 5" })
                Assert.That(Answer(lua($"return rally.encode_call({args})")), Does.StartWith("nil: "), args);
        }

        [Test]
        public void ACommandHasTheCallerBehindItOnlyWhenThereIsOne()
        {
            var lua = Module();
            lua("command = '\\4' .. ('x'):rep(85) function take(body, on) local c, who = rally.take_caller(body, on) return (c == command and 'command' or tostring(c)) .. ' ' .. tostring(who) end");
            Assert.That(Say(lua, "rally.add_caller(command, 5) == command .. '\\5'"), Is.EqualTo("true"));
            Assert.That(Say(lua, "rally.add_caller(command, nil) == command"), Is.EqualTo("true"), "as desktop games send it");
            Assert.That(Say(lua, "take(command, true) .. '|' .. take(command, false) .. '|' .. take(command .. '\\5', true) .. '|' .. take(command .. '\\255', true)"),
                Is.EqualTo("command nil|command nil|command 5|command nil"));
            Assert.That(Say(lua, "take(command .. '\\99', true)"), Is.EqualTo("command 99"), "the command counts whatever the byte is");
            foreach (string bad in new[] { "command .. '\\5', false", "command .. '\\5\\5', true", "command:sub(2), true", "'', true", "nil, true" })
                Assert.That(Say(lua, $"take({bad})"), Does.StartWith("nil ").And.Not.EqualTo("nil nil"), bad);
        }

        // ---- who may cry, and what comes of it ------------------------------------------------------------------------------

        private const string Fight = @"
            sent, cheers, logs, link = {}, {}, {}, true
            function member(slot, cheer, m) m = m or {} m.slot, m.cheer = slot, cheer
              if m.exists == nil then m.exists = true end if m.in_battle == nil then m.in_battle = true end return m end
            party = { member(4, 0) }
            a = rally.arrivals.new{ bring_in = function() end }
            c = rally.calls.new{ arrivals = a, send = function(m) sent[#sent + 1] = m return link end, log = function(text) logs[#logs + 1] = text end,
              party = function() return party end, cheer = function(slot, stacks) cheers[#cheers + 1] = slot .. ':' .. stacks end }
            plan = { front = { 5, 3, 4 }, late = { { slot = 0, chr = 5, arrive = 4 }, { slot = 1, chr = 3, arrive = 2 } } }
            seats = { [0] = 9, 7, 9, 8, 9, 7, 9 }
            function begin(on) a:begin(plan, seats) c:begin(0x90001, on, plan, seats) end
            begin(true)";

        /// <summary>A battle of the host (9) with Wakka; Lulu is 7's and comes at the 4th menu, Kimahri 8's at the 2nd; 6 watches.</summary>
        private Func<string, DynValue> Cries()
        {
            var lua = Module();
            lua(Fight);
            return lua;
        }

        private static string Hear(Func<string, DynValue> lua, uint from, byte[] body) => Answer(lua($"return c:on_wire({from}, {Text(body)})"));

        [Test]
        public void OnlyAPlayerWhoseCharacterIsOnTheWayMayCryAndOnce()
        {
            var lua = Cries();
            Assert.That(Say(lua, "c:callable(7)") + Say(lua, "c:callable(8)"), Is.EqualTo("53"));
            foreach (uint id in new uint[] { 9, 6, 0 }) Assert.That(Answer(lua($"return c:callable({id})")), Does.StartWith("nil: "), "" + id);
            lua("a:on_turn(2)");
            Assert.That(Answer(lua("return c:callable(8)")), Does.StartWith("nil: "), "there already");
            Assert.That(Answer(lua("return c:cry(7)")), Is.EqualTo("true"));
            var m = lua("return sent[1]").Table;
            Assert.That((m.Get("type").String, m.Get("channel").Number, m.Get("target").Number, m.Get("flags").Number, FakeRelay.Hex(m.Get("payload").String)),
                Is.EqualTo(("Relay", 3.0, 4294967295.0, 0.0, FakeRelay.Hex(Call()))), "to everyone, ourselves included");
            Assert.That(Answer(lua("return c:callable(7)")), Does.StartWith("nil: "));
            Assert.That(Answer(lua("return c:cry(7)")), Does.StartWith("false: "));
            Assert.That(Answer(lua("return c:cry(9)")), Does.StartWith("false: "));
            Assert.That(Say(lua, "#sent"), Is.EqualTo("1"));
        }

        [Test]
        public void ACryTheLinkRefusesMayBeTriedAgain()
        {
            var lua = Cries();
            lua("link = false");
            Assert.That(Answer(lua("return c:cry(7)")), Does.StartWith("false: "));
            lua("link = true");
            Assert.That(Answer(lua("return c:cry(7)")), Is.EqualTo("true"));
        }

        [Test]
        public void WithoutTheRuleOrAPlanThereIsNoCry()
        {
            foreach (string without in new[] { "begin(false)", "begin(nil)", "plan = nil begin(true)", "c:reset()" })
            {
                var lua = Cries();
                lua(without);
                Assert.That(Answer(lua("return c:callable(7)")), Does.StartWith("nil: "), without);
                Assert.That(Hear(lua, 7, Call()), Does.StartWith("false: "), without);
                Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("nil"), without);
                Assert.That(Answer(lua("return c:apply(5)")), Does.StartWith("nil: "), without);
                Assert.That(Say(lua, "#cheers"), Is.EqualTo("0"), without);
            }
        }

        [Test]
        public void ACryIsHeardFromWhoseCharacterItNamesOnly()
        {
            var lua = Cries();
            foreach (var (from, body, what) in new[]
                     {
                         (6u, Call(), "who only watches"), (9u, Call(), "the host for another"), (9u, Call(chr: 4), "one who is there"), (8u, Call(), "another's"),
                         (99u, Call(), "nobody of the room"), (7u, Call(chr: 1), "their own, but not in this battle"), (7u, Call(battle: Battle + 1), "another battle"),
                         (7u, Call(chr: 7), "no such character"), (7u, Call(chr: 0x105), "none that wraps round"), (7u, Call(rest: 1), "more than there is to say"),
                         (7u, Call().Take(12).ToArray(), "cut short"), (7u, Call().Append((byte)0).ToArray(), "too long"), (7u, Call(kind: 10), "a Seat"), (7u, new byte[0], "nothing"),
                     })
                Assert.That(Hear(lua, from, body), Does.StartWith("false: "), what);
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("nil"));
            Assert.That(Hear(lua, 7, Call()), Is.EqualTo("true"), "none of it took the true one's place");
            Assert.That(Hear(lua, 7, Call()), Does.StartWith("false: "), "once in a battle");
        }

        [Test]
        public void TheNextCommandsOfThePartyCarryTheCriesOneEach()
        {
            var lua = Cries();
            Hear(lua, 8, Call(chr: 3));
            Hear(lua, 7, Call());
            Assert.That(Say(lua, "c:carry(0x14)"), Is.EqualTo("nil"), "never a fiend's");
            Assert.That(Say(lua, "c:carry(4)") + Say(lua, "c:carry(8)") + Say(lua, "c:carry(4)"), Is.EqualTo("35nil"), "in the order they came; an aeon's may");
        }

        [Test]
        public void ACryNobodyWaitsForAnyMoreIsNotCarried()
        {
            var lua = Cries();
            Hear(lua, 8, Call(chr: 3));
            Hear(lua, 7, Call());
            lua("a:on_turn(2)"); // Kimahri is there
            Assert.That(Say(lua, "c:carry(4)") + Say(lua, "c:carry(4)"), Is.EqualTo("5nil"));
            lua = Cries();
            Hear(lua, 7, Call());
            lua("c:carried(5)"); // another game's command had it
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("nil"));
            lua = Cries();
            Hear(lua, 7, Call());
            lua("c:on_left(7)");
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("nil"), "who left the room");
            Assert.That(Hear(lua, 7, Call()), Does.StartWith("false: "));
            Assert.That(Say(lua, "c:apply(5)"), Is.EqualTo("7"), "but one that was under way counts, in every game");
        }

        [TestCase(3, 5)]
        [TestCase(5, 3)]
        [TestCase(4, 3)]
        public void WhatAnotherGameCarriedLeavesTheOtherPlayersCryWaiting(int carried, int next)
        {
            var lua = Cries();
            Hear(lua, 8, Call(chr: 3));
            Hear(lua, 7, Call());
            lua($"c:carried({carried})");
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("" + next));
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo(carried == 4 ? "5" : "nil"), "nobody's cry was carried by a command for Wakka");
        }

        [Test]
        public void EverybodyPresentHasOneMoreCheerAndNeverOverFive()
        {
            var lua = Cries();
            lua(@"party = { member(0, 0), member(1, 4), member(2, 5), member(3, 1, { ko = true }), member(4, 1, { escaped = true }), member(5, 1, { in_battle = false }),
                member(6, 1, { exists = false }), member(8, 2), member(0x11, 0), member(0x14, 0) }");
            Assert.That(Say(lua, "c:apply(5)"), Is.EqualTo("7"), "whose cry it was");
            Assert.That(Say(lua, "table.concat(cheers, ' ')"), Is.EqualTo("0:1 1:5 8:3 17:1"));
        }

        [Test]
        public void ACryCountsOnceForItsPlayerAndOnlyWhileTheirsIsOnTheWay()
        {
            var lua = Cries();
            foreach (string none in new[] { "nil", "255", "4", "0", "7", "99", "-1" }) Assert.That(Answer(lua($"return c:apply({none})")), Does.StartWith("nil: "), none);
            Assert.That(Say(lua, "#cheers"), Is.EqualTo("0"));
            // no game heard a Call for it, and still: every game sees the same byte at the same command
            Assert.That(Say(lua, "c:apply(5)") + Say(lua, "#cheers"), Is.EqualTo("71"));
            Assert.That(Answer(lua("return c:apply(5)")), Does.StartWith("nil: "), "said twice");
            Assert.That(Hear(lua, 7, Call()), Does.StartWith("false: "), "nor asked for again");
            lua("a:on_turn(2)");
            Assert.That(Answer(lua("return c:apply(3)")), Does.StartWith("nil: "), "there already");
            Assert.That(Say(lua, "#cheers"), Is.EqualTo("1"));
            lua("begin(true)");
            Assert.That(Say(lua, "c:apply(5)"), Is.EqualTo("7"), "the next battle");
        }

        [Test]
        public void APlayerWithTwoOnTheWayStillCriesOnce()
        {
            var lua = Cries();
            lua("seats[3] = 7 begin(true)");
            Assert.That(Hear(lua, 7, Call(chr: 3)), Is.EqualTo("true"));
            Assert.That(Hear(lua, 7, Call()), Does.StartWith("false: "));
            Assert.That(Say(lua, "c:apply(5)"), Is.EqualTo("7"));
            Assert.That(Answer(lua("return c:apply(3)")), Does.StartWith("nil: "));
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("nil"), "nothing is left of theirs");
        }

        [Test]
        public void ACryForOneWhoIsThereDoesNotSpendTheOneForWhoIsNot()
        {
            var lua = Cries();
            lua("seats[3] = 7 begin(true) a:on_turn(2)");
            Assert.That(Hear(lua, 7, Call(chr: 3)), Does.StartWith("false: "), "it was under way when Kimahri walked in");
            Assert.That(Hear(lua, 7, Call()), Is.EqualTo("true"));
            Assert.That(Say(lua, "c:carry(4)"), Is.EqualTo("5"));
        }

        [Test]
        public void WhoTakesTheSeatsOverDoesNotTakeTheCry()
        {
            var lua = Cries();
            lua("a:on_seat(7, 9)");
            Assert.That(Answer(lua("return c:callable(9)")), Does.StartWith("nil: "));
            Assert.That(Hear(lua, 9, Call()), Does.StartWith("false: "));
            Assert.That(Say(lua, "c:apply(5)"), Is.EqualTo("7"), "the first owner's, in every game, whether it heard of the Seat or not");
        }

        [Test]
        public void ACheerTheBattleRefusesStopsNothing()
        {
            var lua = Cries();
            lua("party = nil");
            Assert.That(Say(lua, "c:apply(5)") + Say(lua, "#logs"), Is.EqualTo("71"));
        }

        [Test]
        public void TheCheerComesAtTheSameTurnInEveryGameHoweverFarBehind()
        {
            // the relay's order: 7 cries; the host's command for turn 1 went out before it was heard, the one for turn 3 carries it.
            // Each game reads all of it at once, or as it comes; the turns are played one after another in any case.
            string[] Play(int ahead)
            {
                var lua = Cries();
                var stream = new Queue<Action>(new Action[]
                {
                    () => lua("held = { [1] = false }"), () => Hear(lua, 7, Call()), () => lua("held[2] = false"), () => lua("held[3] = 5 c:carried(5)"), () => lua("held[4] = 5"),
                });
                var log = new List<string>();
                for (int turn = 1; turn <= 5; turn++)
                {
                    while (stream.Count > 0 && (ahead-- > 0 || Say(lua, $"held and held[{turn}] ~= nil") != "true")) stream.Dequeue()();
                    log.Add(Say(lua, $"(function() a:on_turn({turn}) local who = c:apply(held[{turn}] or nil) return {turn} .. (who and ' cheer' or '') end)()"));
                }
                return log.ToArray();
            }
            var logs = Enumerable.Range(0, 6).Select(n => string.Join(", ", Play(n))).Distinct().ToArray();
            Assert.That(logs, Is.EqualTo(new[] { "1, 2, 3 cheer, 4, 5" }));
        }

        [Test]
        public void ABodyOfAnotherLengthIsNotEvenLookedUp()
        {
            // to look a body up is to hash all of it, and neither the steps nor the budget show that: so the look-ups are counted
            var lua = Cries();
            lua("looked = 0 setmetatable(c.heard[7], { __index = function() looked = looked + 1 end }) function long(n) return c:on_wire(7, ('x'):rep(n)) end");
            foreach (int n in new[] { 0, 1, 12, 14, 86, 4000, 65000, 1048549 })
                Assert.That(Answer(lua($"return long({n})")), Does.StartWith("false: "), n + " bytes");
            Assert.That(Say(lua, "looked"), Is.EqualTo("0"));
            Assert.That(Answer(lua("return long(13)")), Does.StartWith("false: "));
            Assert.That(Say(lua, "looked"), Is.EqualTo("1"), "one that could be a Call is");
            Assert.That(Hear(lua, 7, Call()), Is.EqualTo("true"));
        }

        [TestCase("a stranger's")]
        [TestCase("a watcher's")]
        [TestCase("the host's")]
        [TestCase("another battle's")]
        [TestCase("no character's")]
        [TestCase("said again")]
        [TestCase("said when they are there")]
        [TestCase("garbage")]
        [TestCase("long")]
        [TestCase("as long as the relay lets through")]
        [TestCase("of every sort")]
        public void AFloodOfCallsCostsAFrameLittleAndTakesNobodysCry(string kind)
        {
            var host = Load(_dir, "rally = require('lib.rally') " + Fight + @"
                local from, bodies = {}, {}
                function hear(id, body) from[#from + 1], bodies[#bodies + 1] = id, body end
                ffxu.on('frame', function()
                  local c, on_wire, ids, all = c, c.on_wire, from, bodies
                  if ids[1] then from, bodies = {}, {} end
                  for i = 1, #ids do on_wire(c, ids[i], all[i]) end
                end)");
            var mod = host.Find(Id);
            var hear = mod.Script.Globals.Get("hear");
            if (kind == "said when they are there") mod.Script.DoString("a:on_turn(2)");
            var random = new System.Random(14);
            byte[] Garbage(int n) { var b = new byte[n]; random.NextBytes(b); return b; }
            byte[] longest = Garbage(1048549);
            string longestText = FakeRelay.Text(longest);
            (uint, byte[]) One(string what, int i) => what switch
            {
                "a stranger's" => (99u, Call()), "a watcher's" => (6u, Call()), "the host's" => (9u, Call(chr: (uint)i % 7)), "another battle's" => (7u, Call(battle: Battle + 1 + (uint)i)),
                "no character's" => (7u, Call(chr: 7 + (uint)i)), "said again" or "said when they are there" => (8u, Call(chr: 3)), "garbage" => (7u, Garbage(13)),
                "as long as the relay lets through" => (7u, longest), _ => (7u, Garbage(4000)),
            };
            string[] sorts = { "a stranger's", "a watcher's", "the host's", "another battle's", "no character's", "said again", "garbage", "long", "as long as the relay lets through" };
            long most = 0;
            for (int frame = 0; frame < 5; frame++)
            {
                for (int i = 0; i < 100; i++)
                {
                    var (id, body) = One(kind == "of every sort" ? sorts[i % sorts.Length] : kind, i);
                    mod.Script.Call(hear, DynValue.NewNumber(id), DynValue.NewString(body == longest ? longestText : FakeRelay.Text(body)));
                }
                host.BeginFrame();
                host.Fire(ModEvent.Frame, 0.016);
                Assert.That(mod.Running, Is.True, mod.Error);
                most = Math.Max(most, mod.Budget.Steps);
            }
            TestContext.WriteLine($"{kind}: {most} steps in a frame of 100");
            Assert.That(most, Is.LessThan(5000));
            string queued = mod.Script.DoString("local n = 0 for _ = 1, 9 do if c:carry(4) then n = n + 1 end end return tostring(n)").String;
            Assert.That(queued, Is.EqualTo(kind is "said again" or "of every sort" ? "1" : "0"));
            Assert.That(mod.Script.DoString("return c:on_wire(7, " + Text(Call()) + ")").CastToBool(), Is.True, "a true one is still heard");
        }

        // ---- a whole room -----------------------------------------------------------------------------------------------

        /// <summary>One game of a room: it begins from the bytes of the host's plan, and plays turn after turn.</summary>
        private const string Player = @"
            local proto = require('lib.proto')
            function start(me, plan, seats)
              id, turn, held, log, out, party = me, 0, {}, {}, {}, { [0] = 0, [1] = 0, [2] = 0 }
              here = { [2] = true }
              local function bring_in(slot, chr) here[slot] = true log[#log + 1] = turn .. ' in ' .. chr end
              a = rally.arrivals.new{ bring_in = bring_in }
              c = rally.calls.new{ arrivals = a, send = function(m) out[#out + 1] = assert(proto.encode(m)) return true end,
                party = function() local list = {} for slot = 0, 2 do list[slot + 1] = { slot = slot, cheer = party[slot], exists = true, in_battle = here[slot] } end return list end,
                cheer = function(slot, stacks) party[slot] = stacks log[#log + 1] = turn .. ' cheer ' .. slot end }
              a:begin(plan, seats) c:begin(0x90001, true, plan, seats)
            end
            function hear(from, body, command_turn)
              if command_turn == 0 then c:on_wire(from, body) return end
              local command, caller = rally.take_caller(body, true)
              held[command_turn] = held[command_turn] or { command, caller }
              if caller then c:carried(caller) end
            end
            function seat(from, to) a:on_seat(from, to) c:on_left(from) end
            function menu(t) turn = t a:on_turn(t) end
            function fall() if a:should_veto_wipe() then a:rescue() end end
            function choose(actor) local body = rally.add_caller(string.char(actor) .. ('x'):rep(85), c:carry(actor)) hear(id, body, turn) return body end
            function play() if not held[turn] then return false end c:apply(held[turn][2]) return true end";

        [Test]
        public void EveryGameOfARoomHasTheSameBattle()
        {
            // the host (9) with Wakka, 7 with Lulu, 8 with Kimahri, and 6 who watches; each reads the relay's one stream at its own pace
            uint[] ids = { 9, 7, 8, 6 };
            var games = ids.Select(id => Load(Path.Combine(_dir, "game" + id), "rally = require('lib.rally') " + Player).Find(Id).Script).ToArray();
            var random = new System.Random(3);
            int cheered = 0, left = 0, rescued = 0, both = 0;
            for (int round = 0; round < 150; round++)
            {
                int far7 = random.Next(301, 3000), far8 = random.Next(301, 3000), fallsAt = random.Next(0, 9), leavesAt = random.Next(0, 9);
                string seats = "{ [0] = 9, 7, 9, 8, 9, 7, 9 }";
                string block = games[0].DoString("return assert(rally.encode_plan(assert(" + Planned(At(far7) + At(0, 0, far8, id: 8), seats: seats.Trim('{', '}', ' ')).Substring(7) + ")))").String;
                for (int g = 0; g < 4; g++) games[g].DoString($"start({ids[g]}, assert(rally.decode_plan({Text(block.Select(c => (byte)c).ToArray())})), {seats})");
                // (who, to whom: null for all, what each game does with it)
                var stream = new List<(int From, bool Echo, Action<Script> Read)>();
                int[] read = new int[4], turn = { 1, 1, 1, 1 };
                bool gone = false;
                var menus = new bool[4];
                const int turns = 8;
                void Post(int from, bool echo, Action<Script> what) => stream.Add((from, echo, what));
                while (turn.Where((t, g) => !(gone && g == 1)).Any(t => t <= turns))
                {
                    int g = random.Next(4);
                    if (gone && g == 1) continue;
                    if (random.Next(3) > 0 && read[g] < stream.Count)
                    {
                        var (from, echo, what) = stream[read[g]++];
                        if (echo || from != g) what(games[g]);
                        continue;
                    }
                    if (random.Next(4) == 0 && g is 1 or 2 && games[g].DoString("return c:cry(id)").ToScalar().CastToBool())
                    {
                        byte[] body = FakeRelay.FromHex(FakeRelay.Hex(games[g].DoString("return table.remove(out)").String)).Skip(11).ToArray();
                        uint from = ids[g];
                        Post(g, true, lua => lua.DoString($"hear({from}, {Text(body)}, 0)"));
                    }
                    int t = turn[g];
                    if (t > turns) continue;
                    if (g == 0 && t == leavesAt && !gone)
                    {
                        // 7 is gone, and the host has said who plays for them: it is read in its place of the stream
                        gone = true; left++;
                        Post(0, true, lua => lua.DoString("seat(7, 9)"));
                    }
                    if (!menus[g]) { menus[g] = true; games[g].DoString($"menu({t})" + (t == fallsAt ? " fall()" : "")); }
                    if (g == 0 && !games[0].DoString("return held[turn] ~= nil").Boolean)
                    {
                        string body = games[0].DoString($"return choose({(t % 3 == 0 ? 8 : 4)})").String;
                        Post(0, false, lua => lua.DoString($"hear(9, {Text(body.Select(c => (byte)c).ToArray())}, {t})"));
                    }
                    if (games[g].DoString("return play()").Boolean) { turn[g]++; menus[g] = false; }
                }
                var logs = games.Where((_, g) => !(gone && g == 1)).Select(lua => lua.DoString("return table.concat(log, ', ') .. ' | ' .. party[0] .. party[1] .. party[2]").String).ToArray();
                Assert.That(logs.Distinct().Count(), Is.EqualTo(1), $"round {round}:\n" + string.Join("\n", logs));
                Assert.That((logs[0].Split(new[] { "in 5" }, StringSplitOptions.None).Length, logs[0].Split(new[] { "in 3" }, StringSplitOptions.None).Length), Is.EqualTo((2, 2)), "each came once: " + logs[0]);
                if (logs[0].Contains("cheer")) cheered++;
                if (logs[0].EndsWith("2")) both++;
                if (fallsAt > 0) rescued++;
            }
            TestContext.WriteLine($"150 battles: {cheered} with a cry, {both} with two, {left} with a player gone, {rescued} with a party that fell");
            Assert.That((cheered > 40, both > 5, left > 40, rescued > 40), Is.EqualTo((true, true, true, true)), "all of it happened");
        }
    }
}
