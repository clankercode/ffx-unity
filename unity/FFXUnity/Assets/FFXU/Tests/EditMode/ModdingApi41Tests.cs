// FFXU (lane B473, mods-requests-2): mod API 41 tests: the region a room lies in (its random encounters, as the enemy
// editor reads the game's battle fields), the arena list's monster per row, ffxu.state.arena_region and
// ffxu.state.arena.monsters from Lua, the event's gate, the bundled Capture helper's region window, and a window's
// close_setting (review B473: the window's [×] turns its setting off).
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.UI.Arena;
using NUnit.Framework;
using UnityEngine.UIElements;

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

            /// <summary>Every map the reader was asked for, in order (lane B535: the jump map, never the event map).</summary>
            public readonly List<int> Asked = new List<int>();

            public ArenaRegionRead Read(int map, string gameDir, string modsDir, string language)
            {
                Asked.Add(map);
                return Answer(map);
            }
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
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(thread.Waiting, Is.EqualTo(1));
            Assert.That(state.ArenaRegionKnown, Is.False);
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(thread.Waiting, Is.EqualTo(1), "one read a room");
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaRegionArea, Is.EqualTo(3));
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(state.ArenaRegionNames, Is.EqualTo(new[] { "Ragora", "Killer Bee" }));
            Assert.That(tracker.TakePending(), Is.True, "one event for the change");
            Assert.That(tracker.TakePending(), Is.False);

            // nothing changed: no version, no event
            int version = state.ArenaRegionVersion;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionVersion, Is.EqualTo(version));
            Assert.That(tracker.TakePending(), Is.False);

            // the arena's list read after the room's (a save loaded in the room) completes it
            var late = Api41ArenaState();
            late.ArenaMonstersKnown = false;
            tracker.Read(late, reader, Game, Mods, En, late.Map);
            thread.Answer();
            tracker.Read(late, reader, Game, Mods, En, late.Map);
            Assert.That(late.ArenaRegionKnown, Is.False, "no region before the arena's list");
            late.ArenaMonstersKnown = true;
            late.ArenaMonstersVersion++;
            tracker.Read(late, reader, Game, Mods, En, late.Map);
            Assert.That(late.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(thread.Waiting, Is.Zero, "the room was read already");

            // another room of the region: unknown at once (the old list is not this room's), the same list after its read
            state.Map = 63;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionKnown, Is.False);
            Assert.That(state.ArenaRegionRows, Is.Empty);
            Assert.That(tracker.TakePending(), Is.True, "a window on the old list goes now");
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));
            Assert.That(tracker.TakePending(), Is.True);

            // the answer of a room left before it came is not the new room's
            state.Map = 64;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            state.Map = 62;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(thread.Waiting, Is.EqualTo(2));
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionKnown, Is.False);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionRows, Is.EqualTo(new[] { 31, 40 }));

            // a room outside such regions: known, and empty
            reader.Answer = map => new ArenaRegionRead { Map = map, Ok = true, Monsters = new[] { 240 } };
            state.Map = 65;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaRegionArea, Is.Zero);
            Assert.That(state.ArenaRegionRows, Is.Empty);
            Assert.That(state.ArenaRegionNames, Is.Empty);

            // a read that fails (no game folder): unknown, and not asked again in this room
            state.Map = 66;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(tracker.TakePending(), Is.True);
            thread.Fail();
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(state.ArenaRegionKnown, Is.False);
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(thread.Waiting, Is.Zero, "no second read of the room whose read failed");
            Assert.That(tracker.TakePending(), Is.False);

            // no room (the title): nothing is asked
            state.Map = 0;
            tracker.Read(state, reader, Game, Mods, En, state.Map);
            Assert.That(thread.Waiting, Is.Zero);
            Assert.That(state.ArenaRegionKnown, Is.False);

            // off (no mod asks for API 41): nothing is kept
            tracker.Reset(state);
            Assert.That(thread.Waiting, Is.Zero);
            Assert.That(state.ArenaRegionKnown, Is.False);
        }

        // Lane B535: the game's random encounters roll by its later map number (g_SaveData+4, the "jump map" the
        // encounter lookup uses), not by the room's event map number (g_SaveData+0, ffxu.state.map). mcfr02's event
        // map is 242 (no battle field at all) while its jump map is 312 (the mcfr02 field); mcfr04's event map is
        // 221 (the kino01 field, a different area's fiends) while its jump map is 312 as well. The reader must be
        // asked for the jump map, once the room's jump map is known.
        [Test]
        public void Api41TheRegionIsKeyedByTheJumpMapNotTheEventMap()
        {
            var state = Api41ArenaState();
            state.Map = 242; // mcfr02's event map
            state.ArenaMonsters[10] = 81; // a Macalania fiend among this room's encounters
            state.ArenaAreas[10] = 8;
            var reader = new Api41Reader
            {
                Answer = map => map == 312
                    ? new ArenaRegionRead
                    {
                        Map = map, Ok = true, Monsters = new[] { 3, 26, 33, 81, 87, 217 },
                        Names = new Dictionary<int, string> { [81] = "Lamashtu" },
                    }
                    : new ArenaRegionRead { Map = map, Ok = true, Monsters = new int[0] },
            };
            var thread = new Api41Thread();
            var tracker = new ArenaRegionTracker(thread.Run);
            const string Game = "game", Mods = "mods", En = "en";

            tracker.Read(state, reader, Game, Mods, En, 312);
            Assert.That(thread.Waiting, Is.EqualTo(1));
            thread.Answer();
            tracker.Read(state, reader, Game, Mods, En, 312);
            Assert.That(reader.Asked, Is.EqualTo(new[] { 312 }), "asked for the jump map, never the event map 242");
            Assert.That(state.ArenaRegionKnown, Is.True);
            Assert.That(state.ArenaRegionArea, Is.EqualTo(8));
            Assert.That(state.ArenaRegionRows, Does.Contain(10));

            // the jump map arriving after the room was entered: nothing is asked before it, one read after it
            var late = Api41ArenaState();
            late.Map = 242;
            late.ArenaMonsters[10] = 81;
            late.ArenaAreas[10] = 8;
            var tracker2 = new ArenaRegionTracker(thread.Run);
            tracker2.Read(late, reader, Game, Mods, En, 0);
            tracker2.Read(late, reader, Game, Mods, En, 0);
            Assert.That(thread.Waiting, Is.Zero, "no read while the room's jump map is not known yet");
            Assert.That(late.ArenaRegionKnown, Is.False);
            tracker2.Read(late, reader, Game, Mods, En, 312);
            Assert.That(thread.Waiting, Is.EqualTo(1));
            thread.Answer();
            tracker2.Read(late, reader, Game, Mods, En, 312);
            Assert.That(late.ArenaRegionArea, Is.EqualTo(8));
            Assert.That(reader.Asked, Is.EqualTo(new[] { 312, 312 }));

            // a room with no encounter field (a town, a boss room, the save sphere between encounter rooms): the
            // runtime checked and found none, so the room settles known and empty, and the reader is never asked
            var town = Api41ArenaState();
            town.Map = 242;
            var tracker3 = new ArenaRegionTracker(thread.Run);
            tracker3.Read(town, reader, Game, Mods, En, 0, true);
            Assert.That(thread.Waiting, Is.Zero);
            Assert.That(town.ArenaRegionKnown, Is.True, "no field in this room, settled once checked");
            Assert.That(town.ArenaRegionArea, Is.Zero);
            Assert.That(town.ArenaRegionRows, Is.Empty);
            tracker3.Read(town, reader, Game, Mods, En, 312, true);
            Assert.That(thread.Waiting, Is.Zero, "a settled room is not re-read");
            Assert.That(reader.Asked, Is.EqualTo(new[] { 312, 312 }), "the reader was never asked for this room");
        }

        // Lane B535: the census over the game's battle fields (btl.bin, read straight from the archive): every
        // room with random encounters resolves, by its battle-map number, to its fiends' area. Numbers only.
        [Test]
        public void Api41RealShapedRoomsResolveToTheirArea()
        {
            int[] monsters = new int[139], areas = new int[139];
            for (int i = 0; i < monsters.Length; i++) monsters[i] = 1000 + i;
            void Fiend(int row, int monster, int area) { monsters[row] = monster; areas[row] = area; }
            // Macalania Woods: rows 20..22 (area 8); the kino01 fiends (what mcfr04's event map 221 wrongly keys) at area 5
            Fiend(20, 81, 8); Fiend(21, 87, 8); Fiend(22, 3, 8);
            Fiend(30, 6, 5);
            // Mi'ihen Highroad (area 4) and the Thunder Plains (area 9)
            Fiend(40, 1, 4); Fiend(41, 17, 4);
            Fiend(50, 209, 9); Fiend(51, 181, 9);

            // mcfr00/mcfr01/mcfr02 (battle maps 310/311/312) and the mcfr04 room (jump map 312): one fiend list
            int[] mcfr = { 3, 26, 33, 81, 87, 217 };
            Assert.That(ArenaRegion.Resolve(mcfr, monsters, areas, out int area, out int[] rows), Is.True);
            Assert.That(area, Is.EqualTo(8));
            Assert.That(rows, Is.EqualTo(new[] { 20, 21, 22 }));
            // the wrong key (kino01, battle map 221) gives a different area: the old bug, in numbers
            Assert.That(ArenaRegion.Resolve(new[] { 6, 24, 44, 60, 79, 214 }, monsters, areas, out area, out _), Is.True);
            Assert.That(area, Is.EqualTo(5));

            // mihn00 (210), mihn07 (217), mihn08 (218); mihn04 (214) and mihn05 (215) add three more
            Assert.That(ArenaRegion.Resolve(new[] { 1, 10, 35, 55, 78, 193 }, monsters, areas, out area, out _), Is.True);
            Assert.That(area, Is.EqualTo(4));
            Assert.That(ArenaRegion.Resolve(new[] { 1, 10, 17, 23, 35, 55, 59, 78, 193 }, monsters, areas, out area, out _), Is.True);
            Assert.That(area, Is.EqualTo(4));

            // kami00 (300); kami03 (303) adds 181
            Assert.That(ArenaRegion.Resolve(new[] { 7, 25, 36, 61, 80, 209 }, monsters, areas, out area, out _), Is.True);
            Assert.That(area, Is.EqualTo(9));
            Assert.That(ArenaRegion.Resolve(new[] { 7, 25, 36, 61, 80, 181, 209 }, monsters, areas, out area, out _), Is.True);
            Assert.That(area, Is.EqualTo(9));
        }

        /// <summary>Lane B535 census, through the tracker's own reads: for every battle field of the game, the reader
        /// keyed by the field's battle-map number returns exactly the field's random-encounter monsters, and every
        /// random field resolves to an area against a synthetic arena list. Skipped without the game folder.</summary>
        [Test]
        public void Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere()
        {
            string? gameDir = Paths.Game;
            if (string.IsNullOrEmpty(gameDir) || !File.Exists(Path.Combine(gameDir, "data", "FFX_Data.vbf")))
                Assert.Ignore("FFX_GAME_DIR not available in this test environment");
            string modsDir = Path.Combine(_dir, "mods");
            string listJson = FfxGame.EditorFieldsList(gameDir!, modsDir, "en", -1);
            // the fields list's rows as (id, battle map) pairs, scanned as numbers (the test assembly has no JSON lib)
            var fields = new List<(int Id, int Map)>();
            int at = listJson.IndexOf("\"rows\"", StringComparison.Ordinal);
            Assert.That(at, Is.GreaterThanOrEqualTo(0), "the game's fields list");
            while (true)
            {
                int idAt = listJson.IndexOf("\"id\":", at, StringComparison.Ordinal);
                if (idAt < 0) break;
                idAt += 5;
                int idEnd = idAt;
                while (idEnd < listJson.Length && (char.IsDigit(listJson[idEnd]) || listJson[idEnd] == '-')) idEnd++;
                int mapAt = listJson.IndexOf("\"map\":", idEnd, StringComparison.Ordinal);
                Assert.That(mapAt, Is.GreaterThanOrEqualTo(0), "a field row's battle map");
                mapAt += 6;
                int mapEnd = mapAt;
                while (mapEnd < listJson.Length && (char.IsDigit(listJson[mapEnd]) || listJson[mapEnd] == '-')) mapEnd++;
                fields.Add((int.Parse(listJson.Substring(idAt, idEnd - idAt)), int.Parse(listJson.Substring(mapAt, mapEnd - mapAt))));
                at = mapEnd;
            }
            Assert.That(fields.Count, Is.GreaterThan(0), "the game's battle fields");
            var reader = new ArenaRegionReader();
            int random = 0;
            foreach (var (id, map) in fields)
            {
                var read = reader.Read(map, gameDir!, modsDir, "en");
                Assert.That(read.Ok, Is.True, $"field {id} (battle map {map}) read");
                int[] direct = ArenaRegion.FieldMonsters(FfxGame.EditorFieldGet(gameDir!, modsDir, "en", id));
                Assert.That(read.Monsters, Is.EqualTo(direct), $"field {id} (battle map {map}) by its battle map");
                if (direct.Length == 0) continue;
                random++;
                int[] arenaMonsters = new int[139], arenaAreas = new int[139];
                for (int i = 0; i < arenaMonsters.Length; i++) { arenaMonsters[i] = 1000 + i; arenaAreas[i] = 2; }
                for (int i = 0; i < direct.Length && i < arenaMonsters.Length; i++) { arenaMonsters[i] = direct[i]; arenaAreas[i] = 2; }
                Assert.That(ArenaRegion.Resolve(direct, arenaMonsters, arenaAreas, out int area, out int[] areaRows), Is.True,
                    $"field {id} (battle map {map}) resolves");
                Assert.That(area, Is.EqualTo(2), $"field {id} (battle map {map}) area");
                Assert.That(areaRows, Is.Not.Empty, $"field {id} (battle map {map}) rows");
            }
            Assert.That(random, Is.GreaterThan(0), "the game has rooms with random encounters");
            TestContext.Out.WriteLine($"B535 census: {fields.Count} fields, {random} with random encounters, all resolve by battle map");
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
            Assert.That(ModManifest.CurrentApi, Is.EqualTo(47), "47 is save-editor-5 (B518); 46 is magic-urn-helper (B516); 42 is jecht-sphere-ten (B485); 41 is mods-requests-2 (B473; 38 B483, 39 B484, 40 B487)");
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

        private static ModWindow Window41(ModHost.Mod m, string id)
        {
            foreach (var w in m.OpenWindows) if (w.Id == id) return w;
            return null;
        }

        // Review B473: the region window's [×] turns its setting off, as the review asked ("the setting reflects that"),
        // so the window stays away (a capture, the next room, the next start) until Settings › Mods turns it on again.
        // The click is a real one, on the view's [×].
        [Test]
        public void Api41TheBundledCaptureHelpersCrossTurnsItsSettingOff()
        {
            _state = Api41ArenaState();
            Api41Region(_state);
            ModState s = _state;
            string settings = Path.Combine(_dir, "mod-settings"); // where Settings › Mods saves a change

            var host = LoadCaptureHelper41(true);
            host.SettingsFolder = settings;
            var mod = host.Find("capture-helper");
            host.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(mod.OpenWindows.Count, Is.EqualTo(1));
            ModWindow win = mod.OpenWindows[0];
            Assert.That(win.CloseSetting, Is.EqualTo("window"));
            Assert.That(host.FormatModSetting("capture-helper", "window"), Is.EqualTo("On"));
            using (var panel = new ToastPanel())
            {
                var views = new ModWindows(host);
                views.AttachForTest(panel.Root);
                var snap = new Snapshot();
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
                var cross = views.RootOfForTest(win)?.Q<Button>("mod-window-close");
                Assert.That(cross, Is.Not.Null, "the region window has its [×]");
                using (var click = ClickEvent.GetPooled()) { click.target = cross; cross.SendEvent(click); }
                views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
            }
            Assert.That(mod.OpenWindows, Is.Empty, "closed by the player");
            Assert.That(host.FormatModSetting("capture-helper", "window"), Is.EqualTo("Off"), "the setting the card shows");
            Assert.That(File.ReadAllText(Path.Combine(settings, "capture-helper.toml")), Does.Contain("window = false"), "saved");

            // it stays away: a capture, the next room and an update bring nothing back
            s.ArenaCaptures[31] = 5;
            s.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            s.ArenaRegionKnown = false;
            s.ArenaRegionVersion++;
            host.Fire(ModEvent.ArenaRegionChanged);
            Api41Region(s);
            host.Fire(ModEvent.ArenaRegionChanged);
            host.Fire(ModEvent.Update);
            Assert.That(mod.OpenWindows, Is.Empty);
            host.UnloadAll();

            // the next start finds it off (no hand-written settings.toml over the saved value)
            File.Delete(Path.Combine(_dir, "capture-helper", ModHost.SettingsFile));
            var again = new ModHost(_services, _state, id => true, () => 0) { SettingsFolder = settings };
            again.LoadAll(_dir);
            var reloaded = again.Find("capture-helper");
            Assert.That(reloaded.Running, Is.True, reloaded.Error);
            again.Fire(ModEvent.ArenaRegionChanged);
            Assert.That(reloaded.OpenWindows, Is.Empty, "still off after a restart");

            // Settings › Mods turns it on: the window is back with its rows
            Assert.That(again.SetModSettingValue("capture-helper", "window", true), Is.True);
            Assert.That(reloaded.OpenWindows.Count, Is.EqualTo(1));
            Assert.That(reloaded.OpenWindows[0].Items.Count, Is.EqualTo(2));
            Assert.That(again.FormatModSetting("capture-helper", "window"), Is.EqualTo("On"));
            again.UnloadAll();
        }

        // Review B473: close_setting takes a setting key and a window that has a [×]; a mod at API 40 does not get it;
        // a key that is not one of the mod's On/Off settings is said in the log and left (the click still closes).
        [Test]
        public void Api41ACloseSettingNeedsTheKeyOfABoolSettingAndAClosableWindow()
        {
            Write("cross41", @"
                ffxu.ui.settings({
                  { key = 'show', label = 'Show', default = true, on_change = function(_, v) ffxu.log('show ' .. tostring(v)) end },
                  { key = 'mode', label = 'Mode', kind = 'choice', choices = { 'a', 'b' } } })
                ffxu.ui.window('w', { title = 'W', closable = true, close_setting = 'show', items = { {'text', 'row'} },
                  on_close = function() ffxu.log('closed w') end })
                ffxu.ui.window('c', { title = 'C', closable = true, close_setting = 'mode', items = { {'text', 'row'} },
                  on_close = function() ffxu.log('closed c') end })
                local function refused(id, spec)
                  local ok, err = pcall(ffxu.ui.window, id, spec)
                  ffxu.log(id .. ' ' .. tostring(ok) .. ' ' .. tostring(tostring(err):find('close_setting', 1, true) ~= nil))
                end
                refused('n', { title = 'N', closable = true, close_setting = 'no such key!' })
                refused('k', { title = 'K', closable = true, close_setting = 5 })
                refused('t', { title = 'T', close_setting = 'show' })
                refused('b', { title = 'B', bare = true, closable = true, close_setting = 'show' })
            ", Toml("cross41", 41));
            var host = Load();
            var m = host.Find("cross41");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(Window41(m, "w").CloseSetting, Is.EqualTo("show"));
            Assert.That(Window41(m, "c").CloseSetting, Is.EqualTo("mode"));
            var own = Own41("cross41");
            Assert.That(own.Count, Is.GreaterThanOrEqualTo(4), string.Join(" | ", own));
            Assert.That(own.GetRange(own.Count - 4, 4),
                Is.EqualTo(new[] { "n false true", "k false true", "t false true", "b false true" }),
                "a bad key, a number, a window without a [×] and a bare window are refused when the window is made");

            // the [×] on 'w': the setting is off (its on_change ran first), then on_close
            host.CloseByPlayer(Window41(m, "w"));
            Assert.That(Window41(m, "w"), Is.Null);
            Assert.That(host.FormatModSetting("cross41", "show"), Is.EqualTo("Off"));
            var after = Own41("cross41");
            Assert.That(after.GetRange(after.Count - 2, 2), Is.EqualTo(new[] { "show false", "closed w" }));

            // a key that is no On/Off setting of the mod: the click closes, nothing is changed, the log says why
            host.CloseByPlayer(Window41(m, "c"));
            Assert.That(Window41(m, "c"), Is.Null, "closed all the same");
            Assert.That(host.GetModSettingIndex("cross41", "mode"), Is.Zero, "the choice setting is left as it was");
            Assert.That(m.Running, Is.True, "a late mistake in a spec does not stop a mod");
            bool said = false;
            foreach (string line in _services.Logs("cross41")) if (line.Contains("close_setting 'mode'") && line.Contains("bool")) said = true;
            Assert.That(said, Is.True, "the log names the key: " + string.Join(" | ", _services.Logs("cross41")));
            host.UnloadAll();
        }

        // Review B473: a mod at API 40 that passes close_setting gets the window it always had: the [×] only closes it.
        [Test]
        public void Api41ACloseSettingIsIgnoredBelowApi41()
        {
            Write("cross40", @"
                ffxu.ui.settings({ { key = 'show', label = 'Show', default = true,
                  on_change = function(_, v) ffxu.log('show ' .. tostring(v)) end } })
                ffxu.ui.window('w', { title = 'W', closable = true, close_setting = 'show', items = { {'text', 'row'} },
                  on_close = function() ffxu.log('closed') end })
            ", Toml("cross40", 40));
            var host = Load();
            var m = host.Find("cross40");
            Assert.That(m.Running, Is.True, m.Error);
            ModWindow w = Window41(m, "w");
            Assert.That(w.Closable, Is.True);
            Assert.That(w.CloseSetting, Is.Null, "API 40's window is made without the field");
            host.CloseByPlayer(w);
            Assert.That(m.OpenWindows, Is.Empty);
            Assert.That(host.FormatModSetting("cross40", "show"), Is.EqualTo("On"), "the setting is not touched");
            Assert.That(Own41("cross40"), Is.EqualTo(new[] { "closed" }));
            host.UnloadAll();
        }
    }
}
