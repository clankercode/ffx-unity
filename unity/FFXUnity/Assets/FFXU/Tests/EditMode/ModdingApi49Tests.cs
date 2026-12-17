// FFXU (lane B400, completionist): mod API 49 tests — ffxu.progress.read() (groups, counts, members, missables,
// regions), ffxu.progress.navmap() (the cursor's row and destination, its region key), the cache (the same table
// until the save or the cursor changes, nothing allocated while a window polls), and none of it for a mod at API 43.
using System;
using FFXU.Modding;
using NUnit.Framework;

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
        /// Anima+Magus Sisters, Penance beaten, Besaid+Kilika cloisters, the cactuar village, Dodger+Catcher chocobo
        /// courses, all nine airship destinations, Jecht spheres 1/3/9, a 210 lightning streak, one maxed capture.</summary>
        private static Api49Services Api49Record()
        {
            var s = new Api49Services();
            s.SetU32(16, 0b0000_0101); // primers mask: I and III
            s.SetByte(20, 2); // primers_count
            s.SetByte(22, 0b0000_0011); // celestials held: Tidus, Yuna
            s.SetByte(23, 0b0000_0010); // half-powered: Yuna
            s.SetByte(24, 0b0000_0001); // fully-powered: Tidus
            s.SetByte(25, 0b0000_0101); // optional aeons: Anima, Magus Sisters
            s.SetByte(26, 1); // Penance beaten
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
            Assert.That(Line(_services, "p49", "dark_aeons"), Does.StartWith("dark_aeons 1 9"));
            Assert.That(Line(_services, "p49", "cloister"), Does.StartWith("cloister 2 6"));
            Assert.That(Line(_services, "p49", "lightning"), Does.StartWith("lightning 1 1"));
            Assert.That(Line(_services, "p49", "chocobo"), Does.StartWith("chocobo 2 4"));
            Assert.That(Line(_services, "p49", "cactuar"), Does.StartWith("cactuar 1 1"));
            Assert.That(Line(_services, "p49", "arena"), Does.StartWith("arena 1 2"));
            Assert.That(Line(_services, "p49", "airship"), Does.StartWith("airship 9 9"));
            host.UnloadAll();
        }

        [Test]
        public void Api49ReadGivesMembersMissablesAndRegions()
        {
            Write("p49", @"
                local st = ffxu.progress.read()
                local function g(n) return st.groups[n] end
                -- primers: the fourth is missable, the third rides the ship's region
                ffxu.log(string.format('%s %s %s', tostring(g(1).members[4].missable), g(1).members[3].region, st.primers_count))
                -- celestials: Tidus full, Yuna half but not full
                ffxu.log(string.format('%s %s %s', tostring(g(2).members[1].full), tostring(g(2).members[2].half),
                    tostring(g(2).members[2].full)))
                -- jecht: spheres 1 and 3 held, 2 not
                ffxu.log(string.format('%s %s %s', tostring(g(3).members[1].done), tostring(g(3).members[2].done),
                    g(3).members[10].region))
                -- aeons: story summons carry known=false and done=false; Anima (bit 0) and the Sisters are real
                ffxu.log(string.format('%s %s %s %s', tostring(g(4).members[1].known), tostring(g(4).members[1].done),
                    tostring(g(4).members[6].done), tostring(g(4).members[8].done)))
                -- dark aeons: Penance beaten, Dark Valefor not; the group has nine
                ffxu.log(string.format('%s %s %s', tostring(g(5).members[9].done), tostring(g(5).members[1].done), g(5).total))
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
            Assert.That(Line(_services, "p49", "true kilika 2"), Is.Not.Empty, "primer IV missable, III rides the Kilika ferry");
            Assert.That(Line(_services, "p49", "true true false"), Is.Not.Empty, "Tidus full, Yuna half");
            Assert.That(Line(_services, "p49", "true false baaj"), Is.Not.Empty, "spheres 1/3, the tenth on Baaj");
            Assert.That(Line(_services, "p49", "false false true true"), Is.Not.Empty, "story summons unknown, optional real");
            Assert.That(Line(_services, "p49", "true false 9"), Is.Not.Empty, "Penance beaten, Dark Valefor not");
            Assert.That(Line(_services, "p49", "true true 210"), Is.Not.Empty, "Bevelle missable, lightning done");
            Assert.That(Line(_services, "p49", "2 1 true"), Is.Not.Empty, "arena: two slots seen, slot 0 maxed, first capture done");
            Assert.That(Line(_services, "p49", "9 baaj"), Is.Not.Empty, "all nine destinations");
            Assert.That(Line(_services, "p49", "ro1 false"), Does.StartWith("ro1 false"), "a group's field is read-only");
            Assert.That(Line(_services, "p49", "ro2 false"), Does.StartWith("ro2 false"), "the top table is read-only");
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
    }
}
