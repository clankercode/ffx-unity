// FFXU (lane B473, mods-requests-2): mod API 41 tests: the region a room lies in (its random encounters, as the enemy
// editor reads the game's battle fields), the arena list's monster per row, ffxu.state.arena_region and
// ffxu.state.arena.monsters from Lua, the event's gate, and the bundled Capture helper's region window.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FFXU.Modding;
using FFXU.Runtime.UI.Arena;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        // The enemy editor's JSON (native/ffx-unity-core/src/enemy_editor.rs): a map's fields, then one field's groups and
        // formations. A monster's id is 0x1000 | its number in the kernel's list.
        private const string Api41Fields = "{\"current_map\": 62, \"current_fields\": [41, 42], \"rows\": [" +
            "{\"id\": 41, \"name\": \"kilika1\", \"map\": 62}, {\"id\": 42, \"name\": \"kilika2\", \"map\": 62}, {\"id\": 9, \"map\": 7}]}";
        private const string Api41Field = "{\"id\": 41, \"map\": 62, \"groups\": [" +
            // rate 0: no random encounters in this group (a story battle)
            "{\"index\": 0, \"rate\": 0, \"formations\": [{\"weight\": 1, \"monsters\": [{\"slot\": 0, \"id\": 4336}]}]}," +
            "{\"index\": 1, \"rate\": 20, \"formations\": [" +
            "{\"position\": 0, \"weight\": 3, \"monsters\": [{\"slot\": 0, \"id\": 4217}, {\"slot\": 1, \"id\": 4218}, {\"slot\": 2, \"id\": null}]}," +
            "{\"position\": 1, \"weight\": 0, \"monsters\": [{\"slot\": 0, \"id\": 4255}]}," + // weight 0: never met
            "{\"position\": 2, \"weight\": 2, \"monsters\": [{\"slot\": 0, \"id\": 4217}]}]}," +
            "{\"index\": 2, \"rate\": 15, \"formations\": [{\"weight\": 5, \"monsters\": [{\"slot\": 0, \"id\": 4219}]}]}]}";

        /// <summary>A "FXAC" v1 table (native/include/ffx_unity_arena.h) with these rows.</summary>
        private static byte[] Api41ArenaWire(params (ushort Index, ushort Monster, ushort Area)[] rows)
        {
            var bytes = new byte[ArenaCapturesState.WireBytes];
            bytes[0] = (byte)'F'; bytes[1] = (byte)'X'; bytes[2] = (byte)'A'; bytes[3] = (byte)'C';
            void W(int at, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at, 2), v);
            W(4, ArenaCapturesState.WireVersion);
            W(6, ArenaCapturesState.FlagValid);
            W(12, (ushort)rows.Length);
            bytes[14] = 10;
            for (int i = 0; i < rows.Length; i++)
            {
                int o = ArenaCapturesState.HeaderBytes + i * ArenaCapturesState.EntryBytes;
                W(o, rows[i].Index);
                W(o + 2, rows[i].Monster);
                W(o + 6, rows[i].Area);
            }
            return bytes;
        }

        /// <summary>The arena as the game counts it with two Kilika fiends: row 31 Ragora (m123) at 3 of 10, row 40 Killer
        /// Bee (m124) at 10; every other row is a fiend of another area.</summary>
        private static ModState Api41ArenaState()
        {
            var s = new ModState { Map = 62 };
            s.ArenaKnown = true;
            s.ArenaMonstersKnown = true;
            for (int i = 0; i < s.ArenaMonsters.Length; i++) { s.ArenaMonsters[i] = 1000 + i; s.ArenaAreas[i] = 4 + i % 10; }
            s.ArenaMonsters[31] = 123; s.ArenaAreas[31] = 3; s.ArenaCaptures[31] = 3;
            s.ArenaMonsters[40] = 124; s.ArenaAreas[40] = 3; s.ArenaCaptures[40] = 10;
            return s;
        }

        /// <summary>Puts a known Kilika region (rows 31 and 40) into <paramref name="s"/>, as the runtime would.</summary>
        private static void Api41Region(ModState s)
        {
            s.ArenaVersion++;
            s.ArenaMonstersVersion++;
            s.ArenaRegionKnown = true;
            s.ArenaRegionArea = 3;
            s.ArenaRegionRows.Clear();
            s.ArenaRegionNames.Clear();
            s.ArenaRegionRows.Add(31);
            s.ArenaRegionNames.Add("Ragora");
            s.ArenaRegionRows.Add(40);
            s.ArenaRegionNames.Add("Killer Bee");
            s.ArenaRegionVersion++;
        }

        private sealed class Api41Reader : ArenaRegionTracker.IReader
        {
            public Func<int, ArenaRegionRead> Answer = map => new ArenaRegionRead
            {
                Map = map, Ok = true, Monsters = new[] { 123, 240 },
                Names = new Dictionary<int, string> { [123] = "Ragora", [124] = "Killer Bee" },
            };

            public ArenaRegionRead Read(int map, string gameDir, string modsDir, string language) => Answer(map);
        }

        /// <summary>Stands in for the thread: each read waits until the test lets its answer arrive.</summary>
        private sealed class Api41Thread
        {
            private readonly Queue<(Func<ArenaRegionRead> Work, TaskCompletionSource<ArenaRegionRead> Done)> _queue =
                new Queue<(Func<ArenaRegionRead>, TaskCompletionSource<ArenaRegionRead>)>();
            public int Waiting => _queue.Count;

            public Task<ArenaRegionRead> Run(Func<ArenaRegionRead> work)
            {
                var done = new TaskCompletionSource<ArenaRegionRead>();
                _queue.Enqueue((work, done));
                return done.Task;
            }

            /// <summary>Lets the answers of <paramref name="count"/> reads arrive.</summary>
            public void Answer(int count = 1)
            {
                for (int i = 0; i < count && _queue.Count > 0; i++)
                {
                    var (work, done) = _queue.Dequeue();
                    done.SetResult(work());
                }
            }

            public void Fail()
            {
                var (_, done) = _queue.Dequeue();
                done.SetException(new InvalidOperationException("the game folder is not there"));
            }
        }

        [Test]
        public void Api41ARoomsMonstersAreTheRandomEncountersOfItsFields()
        {
            Assert.That(ArenaRegion.CurrentFields(Api41Fields), Is.EqualTo(new[] { 41, 42 }));
            Assert.That(ArenaRegion.CurrentFields("{\"current_map\": 3, \"current_fields\": [], \"rows\": []}"), Is.Empty);
            Assert.That(ArenaRegion.CurrentFields("not json"), Is.Empty);

            // groups with a rate (random encounters), formations with a weight, the kernel's number under 0x1000, each once
            Assert.That(ArenaRegion.FieldMonsters(Api41Field), Is.EqualTo(new[] { 121, 122, 123 }));
            Assert.That(ArenaRegion.FieldMonsters("{\"groups\": []}"), Is.Empty);
            Assert.That(ArenaRegion.FieldMonsters("not json"), Is.Empty);
        }

        [Test]
        public void Api41ARegionsFiendsAreTheArenaRowsOfTheRoomsArea()
        {
            int[] monsters = new int[139], areas = new int[139];
            for (int i = 0; i < monsters.Length; i++) monsters[i] = 1000 + i;
            monsters[8] = 121; areas[8] = 2;
            monsters[15] = 122; areas[15] = 2;
            monsters[27] = 107; areas[27] = 2;
            monsters[31] = 123; areas[31] = 3;
            monsters[40] = 124; areas[40] = 3;

            // Kilika: Ragora (m123) among the encounters, and a boss the arena does not list
            Assert.That(ArenaRegion.Resolve(new[] { 123, 240 }, monsters, areas, out int area, out int[] rows), Is.True);
            Assert.That(area, Is.EqualTo(3));
            Assert.That(rows, Is.EqualTo(new[] { 31, 40 }), "the area's whole list, in the arena's order");

            // Besaid: three rows, whatever order the room lists them in
            Assert.That(ArenaRegion.Resolve(new[] { 107, 121 }, monsters, areas, out area, out rows), Is.True);
            Assert.That(area, Is.EqualTo(2));
            Assert.That(rows, Is.EqualTo(new[] { 8, 15, 27 }));

            // a room without arena fiends (a town, a boss): known, and no region
            Assert.That(ArenaRegion.Resolve(new[] { 240 }, monsters, areas, out area, out rows), Is.True);
            Assert.That(area, Is.Zero);
            Assert.That(rows, Is.Empty);
            Assert.That(ArenaRegion.Resolve(Array.Empty<int>(), monsters, areas, out area, out rows), Is.True);
            Assert.That(area, Is.Zero);

            // nothing known while the arena's list was not read
            Assert.That(ArenaRegion.Resolve(new[] { 123 }, null, areas, out area, out rows), Is.False);
            Assert.That(area, Is.Zero);
            Assert.That(rows, Is.Empty);
        }

        [Test]
        public void Api41TheArenaListNamesEachRowsMonsterOnce()
        {
            var state = new ModState();
            var list = new ArenaCapturesState();
            Assert.That(list.Decode(Api41ArenaWire((31, 123, 3), (40, 124, 3))), Is.True);
            Assert.That(ArenaRegion.ReadArenaList(state, list), Is.True);
            Assert.That(state.ArenaMonstersKnown, Is.True);
            Assert.That(state.ArenaMonsters[31], Is.EqualTo(123));
            Assert.That(state.ArenaMonsters[40], Is.EqualTo(124));
            Assert.That(state.ArenaMonsters[0], Is.Zero, "a row the table does not list");
            Assert.That(state.ArenaMonstersVersion, Is.EqualTo(1));
            Assert.That(ArenaRegion.ReadArenaList(state, list), Is.False, "the same list again changes nothing");
            Assert.That(state.ArenaMonstersVersion, Is.EqualTo(1));
        }

        [Test]
        public void Api41TheRegionFollowsTheRoomOnceItsEncountersWereRead()
        {
            var state = Api41ArenaState();
            var reader = new Api41Reader();
            var thread = new Api41Thread();
            var tracker = new ArenaRegionTracker(thread.Run);
            const string Game = "game", Mods = "mods", En = "en";

            // the room's first read is asked for once, and the region waits for it
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(thread.Waiting, Is.EqualTo(1));
            Assert.That(state.ArenaRegionKnown, Is.False);
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(thread.Waiting, Is.EqualTo(1), "one read a room");
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaRegionArea, Is.EqualTo(3));
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(state.ArenaRegionNames, Is.EqualTo(new[] { "Ragora", "Killer Bee" }));
            Assert.That(tracker.TakePending(), Is.True, "one event for the change");
            Assert.That(tracker.TakePending(), Is.False);

            // nothing changed: no version, no event
            int version = state.ArenaRegionVersion;
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionVersion, Is.EqualTo(version));
            Assert.That(tracker.TakePending(), Is.False);

            // the arena's list read after the room's (a save loaded in the room) completes it
            var late = Api41ArenaState();
            late.ArenaMonstersKnown = false;
            tracker.Read(late, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(late, reader, Game, Mods, En);
            Assert.That(late.ArenaRegionKnown, Is.False, "no region before the arena's list");
            late.ArenaMonstersKnown = true;
            late.ArenaMonstersVersion++;
            tracker.Read(late, reader, Game, Mods, En);
            Assert.That(late.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(thread.Waiting, Is.Zero, "the room was read already");

            // another room of the region: unknown at once (the old list is not this room's), the same list after its read
            state.Map = 63;
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.False);
            Assert.That(state.ArenaRegionRows, Is.Empty);
            Assert.That(tracker.TakePending(), Is.True, "a window on the old list goes now");
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(tracker.TakePending(), Is.True);

            // the answer of a room left before it came is not the new room's
            state.Map = 64;
            tracker.Read(state, reader, Game, Mods, En);
            state.Map = 62;
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(thread.Waiting, Is.EqualTo(2));
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.False);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));

            // a room outside such regions: known, and empty
            reader.Answer = map => new ArenaRegionRead { Map = map, Ok = true, Monsters = new[] { 240 } };
            state.Map = 65;
            tracker.Read(state, reader, Game, Mods, En);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaRegionArea, Is.Zero);
            Assert.That(state.ArenaRegionRows, Is.Empty);
            Assert.That(state.ArenaRegionNames, Is.Empty);

            // a read that fails (no game folder): unknown, and not asked again in this room
            state.Map = 66;
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(tracker.TakePending(), Is.True);
            thread.Fail();
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(state.ArenaRegionKnown, Is.False);
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(thread.Waiting, Is.Zero, "no second read of the room whose read failed");
            Assert.That(tracker.TakePending(), Is.False);

            // no room (the title): nothing is asked
            state.Map = 0;
            tracker.Read(state, reader, Game, Mods, En);
            Assert.That(thread.Waiting, Is.Zero);
            Assert.That(state.ArenaRegionKnown, Is.False);

            // off (no mod asks for API 41): nothing is kept
            tracker.Reset(state);
            Assert.That(thread.Waiting, Is.Zero);
            Assert.That(state.ArenaRegionKnown, Is.False);
        }

        [Test]
        public void Api41LuaSeesTheRegionAndTheArenaMonstersFromApi41Only()
        {
            _state = Api41ArenaState();
            Api41Region(_state);
            Write("old40", "ffxu.on('update', function() ffxu.log(tostring(ffxu.state.arena_region) .. ' ' .. tostring(ffxu.state.arena.monsters)) end)",
                Toml("old40", 40));
            Write("new41", @"
                ffxu.on('update', function()
                    local a, r = ffxu.state.arena, ffxu.state.arena_region
                    local out = { tostring(r.known), tostring(r.area), tostring(#r.fiends) }
                    for _, f in ipairs(r.fiends) do
                        out[#out + 1] = f.row .. '=' .. f.name .. ' ' .. a.captures[f.row + 1] .. '/' .. a.max
                    end
                    out[#out + 1] = 'm' .. a.monsters[32] .. ',' .. a.monsters[41]
                    local ok = pcall(function() r.area = 9; r.fiends[1] = 1; a.monsters[1] = 0 end)
                    out[#out + 1] = tostring(ok) .. ' ' .. tostring(r.area)
                    ffxu.log(table.concat(out, ' | '))
                end)
            ", Toml("new41", 41));
            var host = Load();
            Assert.That(host.Find("new41").Running, Is.True, host.Find("new41").Error);
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("old40"), Does.Contain("nil nil"), "a mod at API 40 has neither table");
            Assert.That(Own41("new41")[0], Is.EqualTo("true | 3 | 2 | 31=Ragora 3/10 | 40=Killer Bee 10/10 | m123,124 | false 3"),
                "read-only: the area stays 3");
            Assert.That(ModManifest.CurrentApi, Is.EqualTo(41), "41 is mods-requests-2 (B473; 38 B483, 39 B484, 40 B487)");
            host.UnloadAll();
        }

        [Test]
        public void Api41TheRegionEventIsApi41s()
        {
            Write("old40", "local ok = pcall(function() ffxu.on('arena_region_changed', function() end) end) ffxu.log(tostring(ok))", Toml("old40", 40));
            Write("new41", "ffxu.on('arena_region_changed', function()\n" +
                "  local r = ffxu.state.arena_region\n" +
                "  ffxu.log(r.known and (#r.fiends .. ' fiends in ' .. r.area) or 'none')\n" +
                "end)", Toml("new41", 41));
            var host = Load();
            Assert.That(host.Find("new41").Running, Is.True, host.Find("new41").Error);
            host.Fire(ModEvent.Update);
            Assert.That(Own41("old40"), Is.EqualTo(new[] { "false" }), "a mod at API 40 can't take the event");
            Assert.That(Own41("new41"), Is.Empty, "the event alone starts nothing");

            _state.ArenaRegionKnown = true;
            _state.ArenaRegionArea = 3;
            _state.ArenaRegionRows.Add(31);
            _state.ArenaRegionNames.Add("Ragora");
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(Own41("new41"), Is.EqualTo(new[] { "1 fiends in 3" }));

            _state.ArenaRegionKnown = false;
            _state.ArenaRegionRows.Clear();
            _state.ArenaRegionNames.Clear();
            _state.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(Own41("new41"), Is.EqualTo(new[] { "1 fiends in 3", "none" }));
        }

        /// <summary>A mod's own log lines (the host's "loaded ..." line left out).</summary>
        private List<string> Own41(string id)
        {
            var own = new List<string>();
            foreach (string line in _services.Logs(id)) if (!line.StartsWith("loaded ", StringComparison.Ordinal)) own.Add(line);
            return own;
        }

        /// <summary>The bundled Capture helper as a user copy that runs, with its region window on or off.</summary>
        private ModHost LoadCaptureHelper41(bool window)
        {
            string bundled = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods", "capture-helper");
            if (!File.Exists(Path.Combine(bundled, "region.lua"))) Assert.Ignore("capture-helper mod missing");
            string dir = Path.Combine(_dir, "capture-helper");
            Directory.CreateDirectory(dir);
            foreach (string file in Directory.GetFiles(bundled))
                if (file.EndsWith(".lua", StringComparison.Ordinal)) File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), true);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                File.ReadAllText(Path.Combine(bundled, "mod.toml")).Replace("enabled = false", "enabled = true"));
            if (window) File.WriteAllText(Path.Combine(dir, ModHost.SettingsFile), "window = true\n");
            var host = new ModHost(_services, _state, id => true, () => 0);
            host.LoadAll(_dir);
            var mod = host.Find("capture-helper");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            return host;
        }

        [Test]
        public void Api41TheBundledCaptureHelperShowsTheRegionsWindowWhenAsked()
        {
            _state = Api41ArenaState();
            Api41Region(_state);
            ModState s = _state;

            // off by default
            var host = LoadCaptureHelper41(false);
            host.Fire(ModEvent.ArenaRegionChanged);
            host.Fire(ModEvent.CapturesChanged);
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("capture-helper").OpenWindows, Is.Empty, "the window is off until its setting is on");
            host.UnloadAll();

            host = LoadCaptureHelper41(true);
            var mod = host.Find("capture-helper");
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(mod.OpenWindows.Count, Is.EqualTo(1));
            ModWindow win = mod.OpenWindows[0];
            Assert.That(win.Title, Is.EqualTo("Captures here"));
            Assert.That(win.Draggable && win.Remember && win.Closable && win.Collapsible, Is.True, "dragged like the other mod windows");
            Assert.That(win.Show, Is.EqualTo(ModShow.Field), "in the field: the battle has its badges");
            host.Fire(ModEvent.Update); // main.lua's own one-shot first-update handler is gone with it
            Assert.That(host.Handles(ModEvent.Update) || host.Handles(ModEvent.Frame), Is.False,
                "the region window stays event-driven: its one draw as the mod loads, then events only");
            Assert.That(ModColors.TryParse("muted", out uint muted), Is.True);
            Assert.That(win.Items.Count, Is.EqualTo(2));
            Assert.That((win.Items[0].Text, win.Items[0].Value), Is.EqualTo(("Ragora", "3/10")));
            Assert.That(win.Items[0].Color, Is.Not.EqualTo(muted));
            Assert.That((win.Items[1].Text, win.Items[1].Value), Is.EqualTo(("Killer Bee", "10/10")));
            Assert.That(win.Items[1].Color, Is.EqualTo(muted), "done: dimmed");

            // a capture: the count follows, and the row dims at the maximum
            s.ArenaCaptures[31] = 10;
            s.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(mod.OpenWindows.Count, Is.EqualTo(1));
            Assert.That((mod.OpenWindows[0].Items[0].Value, mod.OpenWindows[0].Items[0].Color), Is.EqualTo(("10/10", muted)));

            // outside such regions the window goes, and it comes back with the next region
            s.ArenaRegionKnown = true;
            s.ArenaRegionArea = 0;
            s.ArenaRegionRows.Clear();
            s.ArenaRegionNames.Clear();
            s.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(mod.OpenWindows, Is.Empty);
            Api41Region(s);
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(mod.OpenWindows.Count, Is.EqualTo(1));
            Assert.That(mod.OpenWindows[0].Items.Count, Is.EqualTo(2));
            host.UnloadAll();
        }
    }
}
