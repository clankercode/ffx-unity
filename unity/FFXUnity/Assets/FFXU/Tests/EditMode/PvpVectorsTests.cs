// FFXU (lane mp-duel-records): duels against the desktop multiplayer mod's published vectors, which a program of their own
// wrote. They stay where they are: FFXU_TEST_PVP_VECTORS names the file (the mod's docs/pvp-vectors.json). Every case of the
// file is checked, and counted: a section that shrank or that nothing here reads fails.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using Newtonsoft.Json.Linq;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class PvpVectorsTests
    {
        private const string Variable = "FFXU_TEST_PVP_VECTORS";
        private JObject _root;

        [SetUp]
        public void ReadVectors()
        {
            string path = Environment.GetEnvironmentVariable(Variable);
            if (string.IsNullOrEmpty(path)) Assert.Ignore("the published duel vectors were not checked: set " + Variable + " to the multiplayer project's docs/pvp-vectors.json");
            Assert.That(File.Exists(path), Is.True, Variable + " is set, and names no file");
            _root = JObject.Parse(File.ReadAllText(path));
        }

        private static byte[] Bytes(JToken list) => list.Select(v => (byte)(int)v).ToArray();
        private static byte[] Hex(JToken hex) => FakeRelay.FromHex((string)hex);
        private static GridSums Sums(JToken g) => new GridSums((int)g["hp"], (int)g["mp"], Bytes(g["stats"]));
        private static BaseStats Base(JToken b) => new BaseStats((uint)b["hp"], (uint)b["mp"], Bytes(b["stats"]));
        private static GearEffects Gear(JToken all) => new GearEffects(all.Select(a => new GearAbility((byte)(int)a["percent"], (ushort)(int)a["mask"], (ushort)(int)a["flags"])));
        private static PvpTeam Team(string name) => name == "A" ? PvpTeam.A : name == "B" ? PvpTeam.B : PvpTeam.None;
        private static PvpBag Bag(JToken hex) { byte[] raw = Hex(hex); return PvpBag.From(raw.AsSpan(0, PvpBag.IdBytes), raw.AsSpan(PvpBag.IdBytes)); }

        private static void Expect(JToken e, SyncedStats s, string name)
        {
            Assert.That((s.MaxHp, s.MaxMp, s.Hp, s.Mp), Is.EqualTo(((uint)e["max_hp"], (uint)e["max_mp"], (uint)e["hp"], (uint)e["mp"])), name);
            Assert.That(s.Stats, Is.EqualTo(Bytes(e["stats"])), name);
        }

        [Test]
        public void NoSectionOfTheFileIsLeftOut() => Assert.That(_root.Properties().Select(p => p.Name),
            Is.EquivalentTo(new[] { "about", "sync", "grid", "draft", "result", "channel9", "opponent_block", "rules", "hash" }));

        [Test]
        public void Sync()
        {
            int cases = 0;
            foreach (var c in _root["sync"]["cases"])
            {
                string name = $"{c["name"]} at {c["bracket"]}: {c["note"]}";
                int levels = PvpSync.TotalLevels((byte)(int)c["slv_available"], (byte)(int)c["slv_spent"]), bracket = (int)c["bracket"];
                var scaled = PvpSync.Scale(Sums(c["grid"]), levels, bracket);
                Assert.That(scaled.Same(Sums(c["synced_grid"])), Is.True, name);
                Expect(c["expect"], PvpSync.Sync(Base(c["base"]), Sums(c["grid"]), levels, bracket, Gear(c["gear"]), (uint)c["hp"], (uint)c["mp"]), name);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(17));
            var change = _root["sync"]["gear_change"];
            Expect(change["expect"], PvpSync.Derive(Base(change["base"]), Sums(change["synced_grid"]), Gear(change["gear"]), (uint)change["hp"], (uint)change["mp"]), "gear changed in the battle");
        }

        [Test]
        public void Grid()
        {
            var kinds = _root["grid"]["kinds"].ToDictionary(k => (byte)(int)k["kind"], k => new NodeKind((ushort)(int)k["mask"], (byte)(int)k["amount"]));
            var grid = new byte[PvpSync.GridBytes];
            for (int i = 0; i < PvpSync.GridNodes; i++) grid[2 * i] = 0xFF;
            foreach (var lit in _root["grid"]["lit"])
            {
                grid[2 * (int)lit["node"]] = (byte)(int)lit["kind"];
                grid[2 * (int)lit["node"] + 1] = (byte)(int)lit["bits"];
            }
            int cases = 0;
            foreach (var e in _root["grid"]["expect"])
            {
                var got = PvpSync.Sums(grid, (int)e["chr"], k => kinds.TryGetValue(k, out var kind) ? kind : (NodeKind?)null);
                Assert.That(got.Same(Sums(e)), Is.True, "character " + e["chr"]);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(7));
        }

        [Test]
        public void Draft()
        {
            Assert.That(PvpDraft.Order, Is.EqualTo(_root["draft"]["order"].Select(t => Team((string)t))));
            int cases = 0;
            foreach (var c in _root["draft"]["cases"])
            {
                var d = new PvpDraft();
                var verdicts = c["steps"].Select(s => d.Apply(Team((string)s["team"]), (int)s["seq"], (byte)(int)s["chr"]).ToString()).ToArray();
                Assert.That(verdicts, Is.EqualTo(c["expect"]["verdicts"].Select(v => (string)v)), (string)c["name"]);
                Assert.That(d.PicksA, Is.EqualTo(Bytes(c["expect"]["a"])), (string)c["name"]);
                Assert.That(d.PicksB, Is.EqualTo(Bytes(c["expect"]["b"])), (string)c["name"]);
                Assert.That((d.Done, d.Failed), Is.EqualTo(((bool)c["expect"]["done"], (bool)c["expect"]["failed"])), (string)c["name"]);
                cases++;
            }
            foreach (var c in _root["draft"]["auto_pick"])
            {
                var d = new PvpDraft();
                for (byte chr = 0; chr <= PvpTeams.LastCharacter; chr++)
                    if (((int)c["struck"] & 1 << chr) != 0) Assert.That(d.Apply(d.Turn, d.Seq, chr), Is.EqualTo(PickVerdict.Accepted));
                Assert.That(d.AutoPick((int)c["pool"], Bytes(c["front"])), Is.EqualTo((byte)(int)c["expect"]), (string)c["name"]);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(6 + 6));
        }

        [Test]
        public void Result()
        {
            int cases = 0;
            foreach (var c in _root["result"])
            {
                byte[] able = Bytes(c["able"]), fled = Bytes(c["fled"]);
                var actors = Enumerable.Range(0, 6).Select(i => (byte)i).Select(i =>
                    new PvpActor(i, true, true, able.Contains(i) ? 100u : 0u, !able.Contains(i), false, fled.Contains(i)));
                var got = new PvpTeams(Bytes(c["team_a"]), Bytes(c["team_b"])).Result(actors, Team((string)c["forfeit"]), (int)c["flee_by"]);
                Assert.That(got.ToString(), Is.EqualTo((string)c["expect"]), (string)c["name"]);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(13));
        }

        [Test]
        public void Messages()
        {
            var fields = new Dictionary<string, Func<DuelMessage, uint>>
            {
                ["id"] = m => m.Id, ["to"] = m => m.To, ["mode"] = m => m.Mode, ["bracket"] = m => m.Bracket, ["flags"] = m => m.Flags,
                ["starter_id"] = m => m.Starter, ["recipe_version"] = m => m.Recipe, ["reason"] = m => (uint)m.Reason, ["seq"] = m => m.Seq, ["chr"] = m => m.Chr,
            };
            int cases = 0;
            foreach (var c in _root["channel9"])
            {
                var m = DuelWire.Read(Hex(c["hex"]), out string why);
                Assert.That(m, Is.Not.Null, c["name"] + ": " + why);
                foreach (var f in (JObject)c["fields"]) Assert.That(fields[f.Key](m), Is.EqualTo((uint)f.Value), c["name"] + ", " + f.Key);
                Assert.That(FakeRelay.Hex(DuelWire.Write(m, out why)), Is.EqualTo((string)c["hex"]), c["name"] + ": " + why);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(16));
        }

        [Test]
        public void OpponentBlocks()
        {
            var section = _root["opponent_block"];
            var layout = section["layout"];
            Assert.That(((int)layout["record_version"], (int)layout["gear_cap"], (int)layout["gear_record_bytes"]),
                Is.EqualTo(((int)OpponentTeam.Version, OpponentRecord.GearCap, OpponentRecord.GearBytes)));
            int good = 0, bad = 0;
            foreach (var c in section["good"])
            {
                var block = OpponentBlock.Read(Hex(c["hex"]), out string why);
                Assert.That(block, Is.Not.Null, c["name"] + ": " + why);
                Assert.That((block.Mode, block.Bracket, block.Flags, block.DuelId),
                    Is.EqualTo(((byte)(int)c["mode"], (byte)(int)c["bracket"], (byte)(int)c["pvp_flags"], (uint)c["duel_id"])), (string)c["name"]);
                Assert.That(block.TeamA, Is.EqualTo(Bytes(c["team_a"])), (string)c["name"]);
                Assert.That(block.TeamB.Characters, Is.EqualTo(Bytes(c["team_b"])), (string)c["name"]);
                Assert.That(FakeRelay.Hex(PvpSamples.Written(block)), Is.EqualTo((string)c["hex"]), (string)c["name"]);
                good++;
            }
            foreach (var c in section["not_a_duel"])
            {
                Assert.That(OpponentBlock.Read(Hex(c["hex"]), out string why), Is.Null, (string)c["name"]);
                Assert.That(why, Is.Not.Empty, (string)c["name"]);
                bad++;
            }
            Assert.That((good, bad), Is.EqualTo((2, 14)));

            byte[] raw = Hex(section["team_records_hex"]);
            var team = OpponentTeam.Read(raw, out string refused);
            Assert.That(team, Is.Not.Null, refused);
            Assert.That(PvpSamples.Written(team), Is.EqualTo(raw));
            Assert.That(team.Records.Select(r => (r.Sums.Hp, r.Sums.Mp, r.Weapons.Count, r.Armours.Count)), Is.EqualTo(new[] { (37, 5, 2, 1), (38, 6, 2, 1), (39, 7, 2, 1) }));
            // the same team as a Records message carries it
            byte[] sent = DuelWire.Write(new DuelMessage { Kind = DuelKind.Records, Id = 1, Team = team }, out refused);
            Assert.That(PvpSamples.Written(DuelWire.Read(sent, out refused).Team), Is.EqualTo(raw), refused);
        }

        [Test]
        public void Rules()
        {
            var errors = new HashSet<int>(_root["rules"]["errors"].Select(v => (int)v));
            Assert.That(errors.Count, Is.EqualTo(112));
            for (int rules = 0; rules < 256; rules++) Assert.That(PvpRules.Problem((byte)rules) != null, Is.EqualTo(errors.Contains(rules)), rules.ToString());
        }

        [Test]
        public void Hash()
        {
            var h = _root["hash"];
            byte[] stats = h["stats_hex"].SelectMany(Hex).ToArray();
            int cases = 0;
            foreach (var c in h["cases"])
            {
                Assert.That(PvpHash.Extend((uint)h["battle_hash"], stats, Bag(h["bag_a_hex"]), Bag(h["bag_b_hex"]), (PvpTeam)(int)c["forfeit"]), Is.EqualTo((uint)c["expect"]));
                cases++;
            }
            Assert.That(cases, Is.EqualTo(3));
        }
    }
}
