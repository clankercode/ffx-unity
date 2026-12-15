// FFXU (API 25, blitz-scorers-cheat): EditMode tests for ffxu.blitz.competition_scorers,
// ffxu.cheats.set_blitz_goals (cheat gates, validation, ticket callback, toast fit, API 24 isolation),
// and the bundled blitz-scorers-editor Lua mod.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime.UI.Blitz;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class BlitzScorersApi25Tests
    {
        private sealed class FakeBlitzCheatServices : IModServices, IModCheats, IModBlitzScorers, IModBlitzScorersCheats
        {
            public bool CheatsAllowed { get; set; } = true;
            public readonly Dictionary<string, List<string>> ModLogs = new Dictionary<string, List<string>>();
            public readonly List<(string ModId, string Text, bool Error)> Toasts = new List<(string, string, bool)>();
            public BlitzScorers LiveScorers = new BlitzScorers();
            public BlitzScorers LeagueScorers;
            public BlitzScorers TournamentScorers;
            public byte LastCompQueried = 255;

            public long NextTicket = 1;
            public readonly List<(long Ticket, uint Comp, uint Player, uint Goals)> QueuedEdits =
                new List<(long, uint, uint, uint)>();
            public readonly Dictionary<long, string> CompletedJson = new Dictionary<long, string>();
            public string ImmediateRefusal;

            public readonly Dictionary<int, string> PlayerNames = new Dictionary<int, string>
            {
                { 0, "Tidus" }, { 1, "Wakka" }, { 10, "Bickson" }, { 20, "Eigaar" },
            };
            public readonly Dictionary<int, string> TeamNames = new Dictionary<int, string>
            {
                { 0, "Luca Goers" }, { 2, "Al Bhed Psyches" }, { 5, "Besaid Aurochs" },
                { BlitzScorers.FreeAgentTeam, "Free" },
            };

            public void Log(string modId, string message, bool error)
            {
                if (!ModLogs.TryGetValue(modId, out var list)) ModLogs[modId] = list = new List<string>();
                list.Add((error ? "[ERR] " : "") + message);
            }
            public void Toast(string modId, string text, bool error) => Toasts.Add((modId, text, error));
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string ReadKernelJson(string table, int id, out string error) { error = "n/a"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "n/a"; return null; }
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public ModFireState ReadFireState() => default;
            public BlitzState ReadBlitzState() => null;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null, string bladeStyle = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest request, out string error) { error = "n/a"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "n/a"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "n/a"; return false; }

            public long GrantAp(uint mask, uint amount, out string error) { error = "n/a"; return 0; }
            public int GrantApResult(long ticket, out string json) { json = ""; return -1; }
            public IReadOnlyList<ModMember> Members() => Array.Empty<ModMember>();

            public BlitzScorers ReadBlitzScorers() => LiveScorers;
            public string ResolveBlitzPlayerName(int playerId) => PlayerNames.TryGetValue(playerId, out var n) ? n : "#" + playerId;
            public string ResolveBlitzTeamName(int teamId) => TeamNames.TryGetValue(teamId, out var n) ? n : "";
            public void SetBlitzCardSection(string modId, string sectionId, string title, string emptyText, bool standalone, IReadOnlyList<BlitzCardRow> rows) { }
            public bool ClearBlitzCardSection(string modId, string sectionId) => false;

            public BlitzScorers ReadBlitzCompetitionScorers(byte competition)
            {
                LastCompQueried = competition;
                if (competition == FfxGame.BlitzCompLeague) return LeagueScorers;
                if (competition == FfxGame.BlitzCompTournament) return TournamentScorers;
                return LeagueScorers ?? TournamentScorers;
            }

            public long SetBlitzGoals(uint competition, uint player, uint goals, out string error)
            {
                if (!string.IsNullOrEmpty(ImmediateRefusal))
                {
                    error = ImmediateRefusal;
                    return 0;
                }
                error = "";
                long ticket = NextTicket++;
                QueuedEdits.Add((ticket, competition, player, goals));
                return ticket;
            }

            public int SetBlitzGoalsResult(long ticket, out string json)
            {
                if (CompletedJson.TryGetValue(ticket, out json)) return 1;
                json = "";
                return 0;
            }
        }

        private string _tempDir;
        private FakeBlitzCheatServices _services;
        private ModState _state;

        [SetUp]
        public void SetUp()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "ffxu-blitz-api25-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _services = new FakeBlitzCheatServices();
            _state = new ModState();
        }

        [TearDown]
        public void TearDown()
        {
            try { if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true); } catch { }
        }

        private void WriteMod(string id, int api, string lua, bool cheats = false, bool enabled = true)
        {
            string dir = Path.Combine(_tempDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = {(enabled ? "true" : "false")}\ncheats = {(cheats ? "true" : "false")}\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        private static BlitzScorers MakeScorers(byte comp, byte round, byte flags, params BlitzScorers.Row[] rows)
        {
            var b = new byte[BlitzScorers.WireBytes];
            b[0] = (byte)'F'; b[1] = (byte)'X'; b[2] = (byte)'B'; b[3] = (byte)'S';
            BitConverter.GetBytes(BlitzScorers.WireVersion).CopyTo(b, 4);
            BitConverter.GetBytes((ushort)BlitzScorers.WireBytes).CopyTo(b, 6);
            BitConverter.GetBytes(10u).CopyTo(b, 8);
            b[12] = comp;
            b[13] = round;
            b[14] = flags;
            b[15] = (byte)Math.Min(rows.Length, BlitzScorers.MaxRows);
            for (int i = 0; i < b[15]; i++)
            {
                int at = 16 + i * 8;
                b[at] = rows[i].Player;
                b[at + 1] = rows[i].Team;
                b[at + 2] = rows[i].Rank;
                b[at + 3] = rows[i].Flags;
                BitConverter.GetBytes(rows[i].Goals).CopyTo(b, at + 4);
                BitConverter.GetBytes(rows[i].MatchGoals).CopyTo(b, at + 6);
            }
            var sc = new BlitzScorers();
            Assert.That(sc.Decode(b, b.Length), Is.True);
            return sc;
        }

        [Test]
        public void Api24ModCannotSeeApi25BlitzCompetitionScorersOrCheat()
        {
            WriteMod("old24", 24, @"
ffxu.log('comp=' .. tostring(ffxu.blitz.competition_scorers))
ffxu.log('cheat=' .. tostring(ffxu.cheats.set_blitz_goals))
", cheats: true);

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);
            var m = host.Find("old24");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.ModLogs["old24"];
            Assert.That(logs, Does.Contain("comp=nil"));
            Assert.That(logs, Does.Contain("cheat=nil"));
        }

        [Test]
        public void Api25CompetitionScorersReadsAutoLeagueAndTournamentReadOnly()
        {
            _services.LeagueScorers = MakeScorers(BlitzScorers.CompLeague, 5,
                BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 25, MatchGoals = 2 });
            _services.TournamentScorers = MakeScorers(BlitzScorers.CompTournament, 2, 0,
                new BlitzScorers.Row { Player = 20, Team = 2, Rank = 1, Flags = 0, Goals = 8, MatchGoals = 0 });

            WriteMod("reader25", 25, @"
local a = ffxu.blitz.competition_scorers()
local l = ffxu.blitz.competition_scorers('league')
local t = ffxu.blitz.competition_scorers('tournament')
local roTop = not pcall(function() l.round = 9 end)
local roRow = not pcall(function() l.rows[1].saved_goals = 0 end)
local badArg = not pcall(function() ffxu.blitz.competition_scorers('exhibition') end)
ffxu.log(string.format('a=%s l=%s:%d:%d:%d t=%s:%s:%d ro=%s,%s bad=%s',
  a.competition, l.competition, l.rows[1].goals, l.rows[1].saved_goals, l.rows[1].match_goals,
  t.competition, t.rows[1].name, t.rows[1].saved_goals,
  tostring(roTop), tostring(roRow), tostring(badArg)))
");

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);
            var m = host.Find("reader25");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(_services.ModLogs["reader25"],
                Does.Contain("a=league l=league:25:23:2 t=tournament:Eigaar:8 ro=true,true bad=true"));
        }

        [Test]
        public void Api25SetBlitzGoalsEnforcesGatesValidationAndCallback()
        {
            WriteMod("no-cheats-flag", 25, @"
ffxu.menu.action('try', 'Try', function()
  local ok, why = ffxu.cheats.set_blitz_goals('league', 0, 24)
  ffxu.log('res=' .. tostring(ok) .. ':' .. tostring(why))
end)
", cheats: false);

            WriteMod("editor25", 25, @"
ffxu.menu.action('bad_args', 'BadArgs', function()
  local e1 = not pcall(function() ffxu.cheats.set_blitz_goals('other', 0, 1) end)
  local e2 = not pcall(function() ffxu.cheats.set_blitz_goals('league', 60, 1) end)
  local e3 = not pcall(function() ffxu.cheats.set_blitz_goals('league', 0, 10000) end)
  local e4 = not pcall(function() ffxu.cheats.set_blitz_goals('league', 1.5, 1) end)
  ffxu.log(string.format('bad=%s,%s,%s,%s', tostring(e1), tostring(e2), tostring(e3), tostring(e4)))
end)
ffxu.menu.action('set22', 'Set22', function()
  local ok, why = ffxu.cheats.set_blitz_goals('league', 0, 22, function(r)
    ffxu.log(string.format('cb=%s:%s:%s:%s:%s',
      tostring(r.ok), tostring(r.competition), tostring(r.name), tostring(r.goals_before), tostring(r.goals_after)))
  end)
  ffxu.log('q=' .. tostring(ok) .. ':' .. tostring(why))
end)
", cheats: true);

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);

            // 1. Mod without cheats = true is refused
            Assert.That(host.RunAction("no-cheats-flag", "try"), Is.Null);
            Assert.That(_services.QueuedEdits.Count, Is.EqualTo(0));
            Assert.That(_services.ModLogs["no-cheats-flag"], Does.Contain("res=false:this mod's mod.toml does not ask for cheats (cheats = true)"));

            // 2. Argument validation rejects bad comp/player/goals/non-int
            Assert.That(host.RunAction("editor25", "bad_args"), Is.Null);
            Assert.That(_services.ModLogs["editor25"], Does.Contain("bad=true,true,true,true"));

            // 3. Cheats off refuses without queueing
            _services.CheatsAllowed = false;
            Assert.That(host.RunAction("editor25", "set22"), Is.Null);
            Assert.That(_services.QueuedEdits.Count, Is.EqualTo(0));

            // 4. In battle refuses without queueing
            _services.CheatsAllowed = true;
            _state.Battle = true;
            Assert.That(host.RunAction("editor25", "set22"), Is.Null);
            Assert.That(_services.QueuedEdits.Count, Is.EqualTo(0));
            _state.Battle = false;

            // 5. Valid request queues, completes, calls callback, and emits a fitted toast
            _services.Toasts.Clear();
            Assert.That(host.RunAction("editor25", "set22"), Is.Null);
            Assert.That(_services.QueuedEdits.Count, Is.EqualTo(1));
            var q = _services.QueuedEdits[0];
            Assert.That((q.Comp, q.Player, q.Goals), Is.EqualTo((1u, 0u, 22u)));

            _services.CompletedJson[q.Ticket] = "{\"ok\":true,\"competition\":\"league\",\"player\":0,\"goals_before\":23,\"goals_after\":22}";
            host.PollCheats();
            Assert.That(host.PendingGrants, Is.EqualTo(0));
            Assert.That(_services.ModLogs["editor25"], Does.Contain("cb=true:league:Tidus:23:22"));
            Assert.That(_services.Toasts.Count, Is.EqualTo(1));
            Assert.That(_services.Toasts[0].Error, Is.False);
            Assert.That(_services.Toasts[0].Text, Does.Contain("Tidus: 23 → 22 goals"));
        }

        [Test]
        public void BundledBlitzScorersEditorModShowsTableAndEditsTidusFrom25To24()
        {
            string bundledDir = Path.GetFullPath(Path.Combine(Application.dataPath, "StreamingAssets", "mods", "blitz-scorers-editor"));
            Assert.That(Directory.Exists(bundledDir), Is.True, "bundled blitz-scorers-editor mod must exist at " + bundledDir);

            // Copy into temp dir and enable it for testing (ships disabled by default like other cheat mods)
            string modCopy = Path.Combine(_tempDir, "blitz-scorers-editor");
            Directory.CreateDirectory(modCopy);
            string toml = File.ReadAllText(Path.Combine(bundledDir, "mod.toml"));
            Assert.That(toml, Does.Contain("enabled = false"), "cheat mod must ship off by default");
            Assert.That(toml, Does.Contain("cheats = true"), "cheat mod must declare cheats = true");
            Assert.That(toml, Does.Contain("api = 25"));
            File.WriteAllText(Path.Combine(modCopy, "mod.toml"), toml.Replace("enabled = false", "enabled = true"));
            File.Copy(Path.Combine(bundledDir, "main.lua"), Path.Combine(modCopy, "main.lua"));

            _services.LeagueScorers = MakeScorers(BlitzScorers.CompLeague, 4,
                BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 25, MatchGoals = 2 },
                new BlitzScorers.Row { Player = 10, Team = 0, Rank = 2, Flags = 0, Goals = 18, MatchGoals = 0 });
            _services.TournamentScorers = MakeScorers(BlitzScorers.CompTournament, 1, 0,
                new BlitzScorers.Row { Player = 20, Team = 2, Rank = 1, Flags = 0, Goals = 3, MatchGoals = 0 });

            var host = new ModHost(_services, _state);
            host.LoadAll(_tempDir);
            var m = host.Find("blitz-scorers-editor");
            Assert.That(m, Is.Not.Null);
            Assert.That(m.Running, Is.True, m.Error);

            ModMenuAction row1 = FindAction(m, "scorer-1");
            Assert.That(row1, Is.Not.Null);
            Assert.That(row1.Label, Is.EqualTo("1. Tidus (Aurochs) — 25 (23+2)"));

            // Click "-1" on Tidus -> queues setting saved goals from 23 to 22 (total 25 -> 24)
            Assert.That(host.RunActionButton("blitz-scorers-editor", "scorer-1", "m1"), Is.Null);
            Assert.That(_services.QueuedEdits.Count, Is.EqualTo(1));
            Assert.That(_services.QueuedEdits[0].Comp, Is.EqualTo(1u));
            Assert.That(_services.QueuedEdits[0].Player, Is.EqualTo(0u));
            Assert.That(_services.QueuedEdits[0].Goals, Is.EqualTo(22u));

            // Simulate game thread completing the write -> callback rebuilds menu to show 24 (22+2)
            _services.LeagueScorers = MakeScorers(BlitzScorers.CompLeague, 4,
                BlitzScorers.FlagInMatch | BlitzScorers.FlagLiveGoals,
                new BlitzScorers.Row { Player = 0, Team = 5, Rank = 1, Flags = BlitzScorers.RowOurs, Goals = 24, MatchGoals = 2 },
                new BlitzScorers.Row { Player = 10, Team = 0, Rank = 2, Flags = 0, Goals = 18, MatchGoals = 0 });
            _services.CompletedJson[_services.QueuedEdits[0].Ticket] =
                "{\"ok\":true,\"competition\":\"league\",\"player\":0,\"goals_before\":23,\"goals_after\":22}";
            host.PollCheats();

            row1 = FindAction(m, "scorer-1");
            Assert.That(row1.Label, Is.EqualTo("1. Tidus (Aurochs) — 24 (22+2)"));

            // Switch view to Yevon Cup tournament
            Assert.That(host.RunActionButton("blitz-scorers-editor", "comp-pick", "tournament"), Is.Null);
            row1 = FindAction(m, "scorer-1");
            Assert.That(row1.Label, Is.EqualTo("1. Eigaar (Psyches) — 3"));
            Assert.That(FindAction(m, "scorer-2"), Is.Null, "stale League rows removed when switching to shorter Cup list");
        }

        private static ModMenuAction FindAction(ModHost.Mod m, string id)
        {
            foreach (var a in m.Actions) if (a.Id == id) return a;
            return null;
        }
    }
}
