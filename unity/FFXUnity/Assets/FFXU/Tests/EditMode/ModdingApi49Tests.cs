// FFXU (lane B400, completionist): mod API 49 tests — ffxu.progress.read() (groups, counts, members, missables,
// regions), ffxu.progress.navmap() (the cursor's row and destination, its region key), the cache (the same table
// until the save or the cursor changes, nothing allocated while a window polls), and none of it for a mod at API 43.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Modding;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The game behind API 49: one completion record and one NavMap selection the test fills itself.</summary>
        private class Api49Services : Services, IModProgress
        {
            public readonly byte[] Record = new byte[ModHost.CompletionRecordBytes];
            public readonly byte[] Nav = new byte[ModHost.CompletionNavMapBytes];
            public bool HasSave = true;
            public bool NavActive;
            public int Reads, NavReads;

            public bool ReadCompletion(byte[] into)
            {
                Reads++;
                if (!HasSave) return false;
                Array.Copy(Record, into, Math.Min(Record.Length, into.Length));
                return true;
            }

            public bool ReadNavMap(byte[] into)
            {
                NavReads++;
                if (!NavActive) return false;
                Array.Copy(Nav, into, Math.Min(Nav.Length, into.Length));
                return true;
            }

            /// <summary>Writes one little-endian field of the record the C# side reads by offset.</summary>
            public void SetU32(int at, uint v) => BitConverter.GetBytes(v).CopyTo(Record, at);
            public void SetU16(int at, ushort v) => BitConverter.GetBytes(v).CopyTo(Record, at);
            public void SetByte(int at, byte v) => Record[at] = v;
            public void BumpFingerprint() => Record[8]++;

            public void SetNav(int row, int last, int dest, int map)
            {
                BitConverter.GetBytes(1).CopyTo(Nav, 0); // active
                BitConverter.GetBytes(row).CopyTo(Nav, 4);
                BitConverter.GetBytes(last).CopyTo(Nav, 8);
                BitConverter.GetBytes(dest).CopyTo(Nav, 12);
                BitConverter.GetBytes(map).CopyTo(Nav, 16);
            }
        }

        /// <summary>A record with one known answer per group: primers I+III, Tidus+Yuna held (Tidus full, Yuna half),
        /// Anima+Magus Sisters, Penance's unlock byte set (not a win: no Dark Aeon beaten), Besaid+Kilika cloisters,
        /// the cactuar village, Dodger+Catcher chocobo courses, all nine airship destinations, Jecht spheres 1/3/9
        /// (the story tenth not yet: story 0), a 210 lightning streak, one maxed capture.</summary>
        private static Api49Services Api49Record()
        {
            var s = new Api49Services();
            s.SetU32(16, 0b0000_0101); // primers mask: I and III
            s.SetByte(20, 2); // primers_count
            s.SetByte(22, 0b0000_0011); // celestials held: Tidus, Yuna
            s.SetByte(23, 0b0000_0010); // half-powered: Yuna
            s.SetByte(24, 0b0000_0001); // fully-powered: Tidus
            s.SetByte(25, 0b0000_0101); // optional aeons: Anima, Magus Sisters
            s.SetByte(26, 1); // Penance's unlock byte (the last Dark Aeon's exit scene sets it)
            s.SetByte(27, 0b0000_0011); // cloister treasures: Besaid, Kilika
            s.SetByte(28, 18); // cactuar village opened
            s.SetByte(29, 0b0010_1000); // chocobo courses: Dodger (0x08), Catcher (0x20)
            s.SetU16(30, 0x07f5); // airship: all nine found
            s.SetU16(32, 0x0105); // jecht placed: spheres 1, 3, 9
            s.SetU16(44, 40); // lightning bolts
            s.SetU16(46, 37); // dodged
            s.SetU16(48, 210); // best streak
            s.SetByte(62, 10); // arena capture slot 0 maxed
            s.SetByte(63, 3); // arena capture slot 1 partly done
            return s;
        }

        private static string Line(Services services, string id, string starts)
        {
            var logs = services.Logs(id);
            for (int i = 0; i < logs.Count; i++) if (logs[i].StartsWith(starts, StringComparison.Ordinal)) return logs[i];
            return "";
        }

        [Test]
        public void Api49OnlyAModAtApi49OrLaterSeesProgress()
        {
            Write("old43", @"ffxu.on('update', function() ffxu.log(tostring(ffxu.progress)) end)", Toml("old43", 43));

            Write("new49", @"
                ffxu.on('update', function()
                    local ro = pcall(function() ffxu.progress.read = 1 end)
                    local ro2 = pcall(function() ffxu.progress.navmap = 1 end)
                    ffxu.log(string.format('%s %s %s %s', type(ffxu.progress.read), type(ffxu.progress.navmap),
                        tostring(ro), tostring(ro2)))
                end)
            ", Toml("new49", 49));

            _services = new Api49Services();
            var host = Load();
            Assert.That(host.Find("old43").Running, Is.True, host.Find("old43").Error);
            Assert.That(host.Find("new49").Running, Is.True, host.Find("new49").Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old43"), Is.EqualTo("nil"), "a mod at API 43 sees no table");
            Assert.That(LastLine(_services, "new49"), Is.EqualTo("function function false false"),
                "API 49 gives the table, read-only");
            host.UnloadAll();
        }

        [Test]
        public void Api49ReadCountsMatchTheSyntheticSave()
        {
            Write("p49", @"
                local st = ffxu.progress.read()
                for _, gr in ipairs(st.groups) do ffxu.log(gr.id .. ' ' .. gr.done .. ' ' .. gr.total) end
            ", Toml("p49", 49));

            var s = Api49Record();
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(s.Reads, Is.GreaterThan(0), "the read went to the service");
            Assert.That(Line(_services, "p49", "primers"), Does.StartWith("primers 2 26"));
            Assert.That(Line(_services, "p49", "celestials"), Does.StartWith("celestials 2 7"));
            Assert.That(Line(_services, "p49", "jecht "), Does.StartWith("jecht 3 10"));
            Assert.That(Line(_services, "p49", "aeons"), Does.StartWith("aeons 2 8"));
            Assert.That(Line(_services, "p49", "dark_aeons"), Does.StartWith("dark_aeons 0 8"), "eight Dark Aeons; Penance is the group's unlock field");
            Assert.That(Line(_services, "p49", "cloister"), Does.StartWith("cloister 2 6"));
            Assert.That(Line(_services, "p49", "lightning"), Does.StartWith("lightning 1 1"));
            Assert.That(Line(_services, "p49", "chocobo"), Does.StartWith("chocobo 2 4"));
            Assert.That(Line(_services, "p49", "cactuar"), Does.StartWith("cactuar 1 1"));
            Assert.That(Line(_services, "p49", "arena"), Does.StartWith("arena 1 3"), "first capture; not all at ten, no Creation beaten");
            Assert.That(Line(_services, "p49", "airship"), Does.StartWith("airship 9 9"));
            host.UnloadAll();
        }

        [Test]
        public void Api49ReadGivesMembersMissablesAndRegions()
        {
            Write("p49", @"
                local st = ffxu.progress.read()
                local function g(n) return st.groups[n] end
                -- primers: the fourth is a tavern pickup (not missable), the third rides the Kilika ferry
                ffxu.log(string.format('%s %s %s', tostring(g(1).members[4].missable), g(1).members[3].region, st.primers_count))
                -- celestials: Tidus full, Yuna half but not full
                ffxu.log(string.format('%s %s %s', tostring(g(2).members[1].full), tostring(g(2).members[2].half),
                    tostring(g(2).members[2].full)))
                -- Rikku's weapon waits in the ravine an airship password opens (Mushroom Rock), not in Bikanel
                ffxu.log('cel3 ' .. g(2).members[3].region)
                -- jecht: spheres 1 and 3 held, 2 not
                ffxu.log(string.format('%s %s %s', tostring(g(3).members[1].done), tostring(g(3).members[2].done),
                    g(3).members[10].region))
                -- aeons: no party flags in this record, so only +0xc7b's Anima and the Sisters are obtained
                ffxu.log(string.format('%s %s %s %s', tostring(g(4).members[1].done), tostring(g(4).members[2].done),
                    tostring(g(4).members[6].done), tostring(g(4).members[8].done)))
                -- dark aeons: eight members (no ninth), Dark Valefor not beaten; the unlock byte is set in this record
                -- and is a field of the group, never a member's win
                ffxu.log(string.format('%s %s %s %s', tostring(g(5).members[9] == nil), tostring(g(5).members[1].done),
                    g(5).total, tostring(g(5).penance_unlocked)))
                -- cloister: Bevelle is the missable one; lightning done at a 200 streak
                ffxu.log(string.format('%s %s %s', tostring(g(6).members[5].missable), tostring(g(7).members[1].done), g(7).best))
                -- arena and airship summaries
                ffxu.log(string.format('%s %s %s', g(10).seen, g(10).maxed, tostring(g(10).members[1].done)))
                ffxu.log(string.format('%s %s', g(11).done, g(11).members[1].region))
                -- read-only: each write refused (pcall catches the view's error)
                local ok1, why1 = pcall(function() st.groups[1].done = 1 end)
                local ok2, why2 = pcall(function() st.mirror = 1 end)
                ffxu.log('ro1 ' .. tostring(ok1) .. ' ' .. tostring(why1))
                ffxu.log('ro2 ' .. tostring(ok2) .. ' ' .. tostring(why2))
            ", Toml("p49", 49));

            _services = Api49Record();
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(Line(_services, "p49", "false kilika 2"), Is.Not.Empty, "primer IV is not missable, III rides the Kilika ferry");
            Assert.That(Line(_services, "p49", "true true false"), Is.Not.Empty, "Tidus full, Yuna half");
            Assert.That(Line(_services, "p49", "cel3 mushroom"), Is.Not.Empty, "Rikku's weapon: the ravine an airship password opens");
            Assert.That(Line(_services, "p49", "true false baaj"), Is.Not.Empty, "spheres 1/3, the tenth on Baaj");
            Assert.That(Line(_services, "p49", "false false true true"), Is.Not.Empty, "no party flags: Anima and the Sisters by +0xc7b");
            Assert.That(Line(_services, "p49", "true false 8 true"), Is.Not.Empty,
                "no ninth member, Dark Valefor not beaten; the unlock is the group's field");
            Assert.That(Line(_services, "p49", "true true 210"), Is.Not.Empty, "Bevelle missable, lightning done");
            Assert.That(Line(_services, "p49", "2 1 true"), Is.Not.Empty, "arena: two slots seen, slot 0 maxed, first capture done");
            Assert.That(Line(_services, "p49", "9 baaj"), Is.Not.Empty, "all nine destinations");
            Assert.That(Line(_services, "p49", "ro1 false"), Does.StartWith("ro1 false"), "a group's field is read-only");
            Assert.That(Line(_services, "p49", "ro2 false"), Does.StartWith("ro2 false"), "the top table is read-only");
            host.UnloadAll();
        }

        [Test]
        public void Api49PrimerRegionsAndMissablesMatchThePrimerGuide()
        {
            // Primer Helper's guide (lane B399) says which room sets which primer, read from the game's event
            // scripts. API 49's own table has to agree with it primer by primer: its region keys are the NavMap's
            // rows, so a primer may sit under any row its spots are reached from (the ships' second copies are in
            // the Bikanel desert).
            string guide = File.ReadAllText(Path.Combine(Application.streamingAssetsPath, "mods", "primer-helper", "guide.lua"));
            var rowsOf = new Dictionary<string, string[]>
            {
                { "salvage", new string[0] }, { "besaid", new[] { "besaid" } }, { "liki", new[] { "kilika", "luca" } },
                { "kilika", new[] { "kilika" } }, { "winno", new[] { "miihen" } }, { "luca", new[] { "luca" } },
                { "highroad", new[] { "miihen" } }, { "mushroom", new[] { "mushroom" } }, { "djose", new[] { "djose" } },
                { "moonflow", new[] { "moonflow" } }, { "guado", new[] { "guadosalam" } },
                { "thunder", new[] { "thunder" } }, { "macalania", new[] { "macalania" } },
                { "sanubia", new[] { "bikanel" } }, { "home", new[] { "bikanel" } }, { "bevelle", new[] { "bevelle" } },
                { "calm", new[] { "calm" } }, { "fayth", new[] { "calm" } }, { "remiem", new[] { "calm" } },
                { "omega", new[] { "omega" } },
            };
            var rows = new List<string[]>();
            var missable = new List<bool>();
            var copies = new List<bool>();
            foreach (Match e in Regex.Matches(guide,
                @"\{\s*n\s*=\s*(\d+),\s*numeral\s*=\s*""\w+"",\s*region\s*=\s*""(\w+)""(?:,\s*place\s*=\s*\d+)?" +
                @"(?:,\s*also\s*=\s*(\d+))?(?:,\s*missable\s*=\s*(true))?\s*\}"))
            {
                Assert.That(int.Parse(e.Groups[1].Value), Is.EqualTo(rows.Count + 1), "the guide lists the primers in order");
                var found = new List<string>(rowsOf[e.Groups[2].Value]);
                // the guide: the ships' rooms cannot be revisited, so the game puts the primer in the Bikanel desert too
                if (e.Groups[3].Success) found.Add("bikanel");
                rows.Add(found.ToArray());
                missable.Add(e.Groups[4].Success);
                copies.Add(e.Groups[3].Success);
            }
            Assert.That(rows.Count, Is.EqualTo(26), "the guide names 26 primers");
            Assert.That(rows[0], Is.EqualTo(new[] { "bikanel" }), "Primer I: the salvage ship is gone, the desert's copy stays");

            Write("p49", @"
                for n, m in ipairs(ffxu.progress.read().groups[1].members) do
                    local also = {}
                    if m.also then for _, other in ipairs(m.also) do also[#also + 1] = other end end
                    ffxu.log(string.format('primer %d %s %s %s', n, m.region, tostring(m.missable), table.concat(also, ',')))
                end
            ", Toml("p49", 49));

            _services = Api49Record();
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("p49");
            int seen = 0;
            for (int i = 0; i < logs.Count; i++)
            {
                string[] parts = logs[i].Split(' ');
                if (parts.Length != 5 || parts[0] != "primer") continue;
                int n = int.Parse(parts[1]);
                string[] spots = rows[n - 1];
                Assert.That(spots, Does.Contain(parts[2]), "primer {0}: the guide's spots are reached from {1}", n,
                    spots.Length == 0 ? "nowhere (the ship is gone)" : string.Join(", ", spots));
                Assert.That(bool.Parse(parts[3]), Is.EqualTo(missable[n - 1]), "primer {0}: missable", n);
                Assert.That(parts[4], Is.EqualTo(copies[n - 1] ? "bikanel" : ""),
                    "primer {0}: the desert's second copy is in also", n);
                seen++;
            }
            Assert.That(seen, Is.EqualTo(26), "every primer member was logged");
            host.UnloadAll();
        }

        [Test]
        public void Api49CelestialPiecesAndDarkAeonsSitUnderTheRightRows()
        {
            // The lane's tables gave each celestial weapon one row (its crest's, and Yuna's the wrong one), so a
            // weapon or sigil kept in another region was never listed there, and Dark Shiva was fought on Mt.
            // Gagazet. The reviewed lists, from ff33's playthrough notes, pinned here: each weapon's own row, then
            // the rows its crest and sigil lie in; and where each Dark Aeon is fought (the cavern is reached from
            // the Calm Lands).
            string[,] weapons =
            {
                { "tidus", "calm", "zanarkand" }, { "yuna", "calm", "besaid" }, { "rikku", "mushroom", "bikanel" },
                { "kimahri", "thunder", "gagazet,macalania" }, { "auron", "calm", "miihen" },
                { "lulu", "baaj", "guadosalam,thunder" }, { "wakka", "luca", "" },
            };
            string[,] dark =
            {
                { "dark_valefor", "besaid" }, { "dark_ifrit", "bikanel" }, { "dark_ixion", "thunder" },
                { "dark_shiva", "macalania" }, { "dark_bahamut", "zanarkand" }, { "dark_yojimbo", "calm" },
                { "dark_anima", "gagazet" }, { "dark_magus_sisters", "mushroom" },
            };

            Write("p49", @"
                local st = ffxu.progress.read()
                local function also_of(m)
                  local out = {}
                  if m.also then for _, other in ipairs(m.also) do out[#out + 1] = other end end
                  return table.concat(out, ',')
                end
                for n, m in ipairs(st.groups[2].members) do
                  ffxu.log(string.format('cel %d %s %s %s', n, m.id, m.region, also_of(m)))
                end
                for n, m in ipairs(st.groups[5].members) do
                  ffxu.log(string.format('dark %d %s %s %s', n, m.id, m.region, also_of(m)))
                end
            ", Toml("p49", 49));

            _services = Api49Record();
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("p49");
            int cel = 0, darkSeen = 0;
            for (int i = 0; i < logs.Count; i++)
            {
                string[] parts = logs[i].Split(' ');
                if (parts[0] == "cel")
                {
                    int n = int.Parse(parts[1]);
                    Assert.That(n, Is.EqualTo(cel + 1), "the seven weapons in order");
                    Assert.That(parts[2], Is.EqualTo(weapons[n - 1, 0]));
                    Assert.That(parts[3], Is.EqualTo(weapons[n - 1, 1]), "{0}: the weapon's row", parts[2]);
                    Assert.That(parts[4], Is.EqualTo(weapons[n - 1, 2]), "{0}: the crest's and sigil's rows", parts[2]);
                    cel++;
                }
                else if (parts[0] == "dark")
                {
                    int n = int.Parse(parts[1]);
                    Assert.That(n, Is.EqualTo(darkSeen + 1), "the eight Dark Aeons in order");
                    Assert.That(parts[2], Is.EqualTo(dark[n - 1, 0]));
                    Assert.That(parts[3], Is.EqualTo(dark[n - 1, 1]), "{0}: fought in", parts[2]);
                    Assert.That(parts[4], Is.EqualTo(""), "{0}: a Dark Aeon has one row", parts[2]);
                    darkSeen++;
                }
            }
            Assert.That(cel, Is.EqualTo(7), "every celestial member was logged");
            Assert.That(darkSeen, Is.EqualTo(8), "every Dark Aeon member was logged");
            host.UnloadAll();
        }

        [Test]
        public void Api49ReadIsCachedUntilTheSaveChanges()
        {
            Write("p49", @"
                local last
                ffxu.on('update', function()
                    local now = ffxu.progress.read()
                    ffxu.log(tostring(now == last))
                    last = now
                end)
            ", Toml("p49", 49));

            var s = Api49Record();
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update); // first: last was nil, now a table
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("false"), "the first read builds");
            host.Fire(ModEvent.Update);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("true"), "an unchanged save gives the same table");
            int reads = s.Reads;
            s.BumpFingerprint();
            host.Fire(ModEvent.Update);
            Assert.That(s.Reads, Is.EqualTo(reads + 1), "the poll still reads (host work)");
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("false"), "a new save rebuilds");
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("true"), "and is cached again");
            host.UnloadAll();
        }

        [Test]
        public void Api49NoSaveRefuses()
        {
            Write("p49", @"
                local st, why = ffxu.progress.read()
                ffxu.log(tostring(st) .. ' ' .. why)
            ", Toml("p49", 49));

            _services = new Api49Services { HasSave = false };
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Does.StartWith("nil ffxu.progress.read: no save is loaded"));
            host.UnloadAll();
        }

        [Test]
        public void Api49NavMapReadsTheCursorAndItsRegion()
        {
            Write("p49", @"
                local last
                ffxu.on('update', function()
                    local now = ffxu.progress.navmap()
                    if now == nil then ffxu.log('shut'); last = nil; return end
                    if last == nil then
                        ffxu.log(now.destination .. ' ' .. now.region .. ' ' .. now.map .. ' ' ..
                            now.row .. ' ' .. now.last_row)
                    else
                        ffxu.log(tostring(now == last) .. ' ' .. now.region)
                    end
                    last = now
                end)
            ", Toml("p49", 49));

            var s = new Api49Services { NavActive = true };
            s.SetNav(3, 24, 9, 263); // destination 9 (Thunder Plains) selected
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("9 thunder 263 3 24"), "the cursor's row and destination");
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("true thunder"), "the same cursor gives the same table");
            s.SetNav(20, 24, 13, 223); // the cursor moved to the Calm Lands
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("false calm"), "a new row gives a new region");
            s.NavActive = false;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("shut"), "a shut NavMap gives nil, why");
            host.UnloadAll();
        }

        [Test]
        public void Api49PollingAllocatesNothingWhileNothingChanges()
        {
            Write("p49", @"
                ffxu.on('update', function()
                    ffxu.progress.read()
                    ffxu.progress.navmap()
                end)
            ", Toml("p49", 49));

            var s = Api49Record();
            s.NavActive = true;
            s.SetNav(0, 24, 2, 19);
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update); // build both caches once
            long bytes = Allocations.LeastBytes(() =>
            {
                for (int i = 0; i < 30; i++) host.Fire(ModEvent.Update);
                return 0L;
            });
            Assert.That(bytes, Is.EqualTo(0), "an unchanged save and cursor rebuild nothing");
            host.UnloadAll();
        }

        /// <summary>The tenth Jecht Sphere is the story's (the Spring scene on Baaj), never the taken count: the lane
        /// read the count, which sums the placed spheres, so any held sphere marked the tenth done.</summary>
        [Test]
        public void Api49JechtTenthSphereWaitsForTheSpringScene()
        {
            // A mod's chunk runs once, at load: a test with phases reads inside an update handler, as a mod that
            // polls does.
            Write("p49", @"
                ffxu.on('update', function()
                    local g = ffxu.progress.read().groups[3]
                    ffxu.log(string.format('%d %d %s', g.done, g.total, tostring(g.members[10].done)))
                end)
            ", Toml("p49", 49));

            var s = Api49Record();
            s.SetByte(34, 3); // the record's taken count: three placed spheres held
            s.SetU16(218, 1449);
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("3 10 false"), "held spheres do not make the tenth");
            s.BumpFingerprint();
            s.SetU16(218, 1450);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("4 10 true"), "the Spring scene hands it over at story 1450");
            host.UnloadAll();
        }

        /// <summary>The airship group is API 17's catalog: the same ids, found bits and regions, so a mod joins the
        /// two on `bit` or `id` for the game's own destination names. The lane had bits 2/7 and 4/5 crossed.</summary>
        [Test]
        public void Api49AirshipMembersAreTheApi17Catalog()
        {
            Write("p49", @"
                local g = ffxu.progress.read().groups[11]
                for n = 1, g.total do
                    local m = g.members[n]
                    ffxu.log(string.format('air %s %d %s %s', m.id, m.bit, m.region, tostring(m.done)))
                end
            ", Toml("p49", 49));

            var s = Api49Record();
            s.SetU16(30, 0x0004); // only the second search destination found (bit 2)
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("p49");
            var want = new[]
            {
                "air search_1 0 baaj false", "air search_2 2 omega true", "air search_3 7 besaid false",
                "air search_4 8 miihen false", "air search_5 9 mushroom false", "air search_6 10 bikanel false",
                "air password_1 5 mushroom false", "air password_2 4 besaid false", "air password_3 6 besaid false",
            };
            int at = 0;
            for (int i = 0; i < logs.Count; i++) if (at < want.Length && logs[i] == want[at]) at++;
            Assert.That(at, Is.EqualTo(want.Length), "the nine members in API 17's order, ids, bits and regions:\n" + string.Join("\n", logs));
            host.UnloadAll();
        }

        /// <summary>Penance is an unlock, never a win: the save's byte turns 1 when the last Dark Aeon's exit scene
        /// runs, so counting it as a ninth member read 9/9 before the fight. The group has eight and a field.</summary>
        [Test]
        public void Api49PenanceIsAnUnlockNotAWin()
        {
            Write("p49", @"
                ffxu.on('update', function()
                    local g = ffxu.progress.read().groups[5]
                    ffxu.log(string.format('dark %d %d %s %s', g.done, g.total, tostring(g.members[9] == nil),
                        tostring(g.penance_unlocked)))
                end)
            ", Toml("p49", 49));

            var s = Api49Record();
            s.SetByte(26, 1); // the unlock byte
            s.SetByte(36, 0x80); // Dark Valefor beaten
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("dark 1 8 true true"), "eight members; the unlock is a field");
            s.BumpFingerprint();
            s.SetByte(26, 0);
            s.SetU16(30, 0x0800); // ... or the NavMap's own Penance bit
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("dark 1 8 true true"));
            s.BumpFingerprint();
            s.SetU16(30, 0);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("dark 1 8 true false"));
            host.UnloadAll();
        }

        /// <summary>The arena's 139 slots are 104 capturable fiends (counts 0..10) and 35 Arena Creations (1 once
        /// beaten). The lane asked for ten in all 139, which no save can reach.</summary>
        [Test]
        public void Api49ArenaCountsTheFiendsAndTheCreationsApart()
        {
            Write("p49", @"
                ffxu.on('update', function()
                    local g = ffxu.progress.read().groups[10]
                    ffxu.log(string.format('arena %d %d %d %d %s %s %s', g.done, g.total, g.seen, g.maxed,
                        tostring(g.members[1].done), tostring(g.members[2].done), tostring(g.members[3].done)))
                end)
            ", Toml("p49", 49));

            var s = Api49Record();
            for (int n = 0; n < 104; n++) s.SetByte(62 + n, 10); // every capturable fiend at ten
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("arena 2 3 104 104 true true false"),
                "ten of every capturable fiend is 'all maxed'; the Creations are their own member");
            s.BumpFingerprint();
            for (int n = 104; n < 139; n++) s.SetByte(62 + n, 1); // every Arena Creation beaten once
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("arena 3 3 104 104 true true true"));
            host.UnloadAll();
        }

        /// <summary>The aeons are the party save's own flags (g_PlySave slots 8..=17, +0x2c: bit 0 can be summoned, bit 4
        /// ever was). The lane read only the three optional aeons and sent the five story summons as never done, so the
        /// group could not pass 3/8 and no checklist reached its total. The Sisters count once for their three slots.</summary>
        [Test]
        public void Api49AeonsComeFromThePartySaveFlags()
        {
            Write("p49", @"
                ffxu.on('update', function()
                    local g = ffxu.progress.read().groups[4]
                    ffxu.log(string.format('aeons %d %d %s %s %s %s', g.done, g.total, tostring(g.members[1].done),
                        tostring(g.members[2].done), tostring(g.members[6].done), tostring(g.members[8].done)))
                end)
            ", Toml("p49", 49));

            var s = Api49Record();
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("aeons 2 8 false false true true"),
                "without the party flags, +0xc7b's Anima (bit 0) and the Sisters (bit 2) are obtained");

            // Valefor summoned once, Bahamut summonable, Yojimbo by the party save alone
            s.BumpFingerprint();
            s.SetByte(222 + 0, 0x10);
            s.SetByte(222 + 4, 0x01);
            s.SetByte(222 + 6, 0x10);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("aeons 5 8 true false true true"),
                "Valefor, Bahamut and Yojimbo by their party-save flags");

            // +0xc7b off: Anima is not obtained (no flag either), Yojimbo stays by his flag, the Sisters by one slot
            s.BumpFingerprint();
            s.SetByte(25, 0);
            s.SetByte(222 + 8, 0x11);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("aeons 4 8 true false false true"),
                "+0xc7b off: Anima has no flag; the party save alone keeps Yojimbo and one of the Sisters' three slots");
            host.UnloadAll();
        }

        /// <summary>The game's held bit can stay clear after a weapon's half step: five developer saves keep a
        /// half-powered Spirit Lance whose held bit is 0. Held is read as held | half | full, the rule ff33's
        /// sidequest-state research uses, or Kimahri's row never turns done.</summary>
        [Test]
        public void Api49AHalfPoweredWeaponCountsAsHeld()
        {
            Write("p49", @"
                local g = ffxu.progress.read().groups[2]
                ffxu.log(string.format('cel %d %d %s %s', g.done, g.total, tostring(g.members[4].done),
                    tostring(g.members[4].half)))
            ", Toml("p49", 49));

            var s = Api49Record();
            s.SetByte(23, 0b0000_1010); // Yuna half; Kimahri half without his held bit (0b0000_0011 stays)
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "p49"), Is.EqualTo("cel 3 7 true true"), "a half-powered weapon is held");
            host.UnloadAll();
        }

        [Test]
        public void Api49NavMapRegionsFollowTheListsOrder()
        {
            Write("p49", @"
                ffxu.on('update', function()
                    local nav = ffxu.progress.navmap()
                    ffxu.log(string.format('region %d %s', nav.destination, nav.region))
                end)
            ", Toml("p49", 49));

            int[] ids = { 26, 16, 1, 2, 19, 20, 22, 3, 4, 5, 23, 21, 24, 6, 7, 8, 9, 10, 11, 25, 18, 13, 17, 14, 15, 12, 0, 27 };
            // B554: Sin (16) is its own region now; Bevelle's rows are Highbridge's (18) alone. The two shared
            // "bevelle" before, so Bevelle's members listed under the Sin row too.
            string[] regions =
            {
                "besaid", "sin", "baaj", "besaid", "besaid", "besaid", "besaid", "kilika", "luca", "miihen",
                "miihen", "mushroom", "mushroom", "djose", "moonflow", "guadosalam", "thunder", "macalania", "bikanel",
                "bikanel", "bevelle", "calm", "omega", "gagazet", "zanarkand", "", "", "",
            };
            var s = new Api49Services { NavActive = true };
            _services = s;
            var host = Load();
            var mod = host.Find("p49");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update); // builds the cache once
            for (int n = 0; n < ids.Length; n++)
            {
                s.SetNav(n, 30, ids[n], 0);
                host.Fire(ModEvent.Update);
                Assert.That(LastLine(_services, "p49"), Is.EqualTo($"region {ids[n]} {regions[n]}"), $"destination {ids[n]}");
            }
            host.UnloadAll();
        }
    }
}
