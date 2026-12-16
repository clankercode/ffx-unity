// FFXU (lane B436, jecht-sphere-map): mod API 37 tests — ffxu.map_markers (set / list / remove / clear: isolation,
// caps, refusals), ffxu.jecht_spheres (here / progress, and their "reading" / "none" answers), none of it for a mod
// at API 35 or lower, and the bundled Jecht Spheres mod.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>
        /// The game behind API 37: room 235 (Moonflow - South Wharf) places one sphere, bit 2, where its event script
        /// puts it; every other room none. <see cref="Answer"/> is what its script answers while being read (-2) or
        /// with no game (-1).
        /// </summary>
        private sealed class Api37Services : Services, IModJechtSpheres
        {
            public int Answer = 1;
            public bool Taken, Shown = true;
            public int TakenCount = 2, TotalCount = 10, Mask = 0x105; // of the ten (lane B485); API 37's mods hear nine
            public int Tenth;
            public int ProgressAnswer = 1;
            public readonly List<int> Asked = new List<int>();
            public int ProgressReads;

            public int JechtSpheres(int map, ModJechtSphere[] into)
            {
                Asked.Add(map);
                if (map != 235) return 0;
                if (Answer < 0) return Answer;
                into[0] = new ModJechtSphere { X = 186.859f, Y = 0f, Z = 13.668f, Bit = 2, Taken = Taken, Shown = Shown };
                return Answer;
            }

            public int JechtSphereProgress(out int taken, out int total, out int mask, out int tenth)
            {
                ProgressReads++;
                taken = TakenCount;
                total = TotalCount;
                mask = Mask;
                tenth = Tenth;
                return ProgressAnswer;
            }
        }

        private static string LastLine(Services services, string id)
        {
            var logs = services.Logs(id);
            for (int i = logs.Count - 1; i >= 0; i--)
                if (!logs[i].StartsWith("clock", StringComparison.Ordinal) && !logs[i].StartsWith("loaded", StringComparison.Ordinal)) return logs[i];
            return "";
        }

        /// <summary>True while the map asks this registry for markers (it holds at least one).</summary>
        private static bool Serves(ModMarkerRegistry registry)
        {
            for (int i = 0; i < MapMarkers.Sources.Count; i++) if (ReferenceEquals(MapMarkers.Sources[i], registry)) return true;
            return false;
        }

        private static void Updates(ModHost host, int count)
        {
            for (int i = 0; i < count; i++) host.Fire(ModEvent.Update);
        }

        [Test]
        public void Api37AModAtApi37SeesNeitherTableWhileOneAtApi37Does()
        {
            Write("old36", @"
                ffxu.on('update', function()
                    ffxu.log(string.format('%s %s %s', tostring(ffxu.map_markers), tostring(ffxu.jecht_spheres),
                        tostring(ffxu.map_markers == nil and ffxu.jecht_spheres == nil)))
                end)
            ", Toml("old36", 36));

            Write("new37", @"
                ffxu.on('update', function()
                    local ro = pcall(function() ffxu.map_markers.set = 1 end)
                    local ro2 = pcall(function() ffxu.jecht_spheres.here = 1 end)
                    ffxu.log(string.format('%s %s %s %s %s %s %s %s', type(ffxu.map_markers.set),
                        type(ffxu.map_markers.remove), type(ffxu.map_markers.clear), type(ffxu.map_markers.list),
                        type(ffxu.jecht_spheres.here), type(ffxu.jecht_spheres.progress), tostring(ro), tostring(ro2)))
                end)
            ", Toml("new37", 37));

            var host = Load();
            Assert.That(host.Find("old36").Running, Is.True, host.Find("old36").Error);
            Assert.That(host.Find("new37").Running, Is.True, host.Find("new37").Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old36"), Is.EqualTo("nil nil true"), "a mod at API 36 sees neither table");
            Assert.That(LastLine(_services, "new37"), Is.EqualTo("function function function function function function false false"),
                "API 37 gives both tables, read-only");
            host.UnloadAll();
        }

        [Test]
        public void Api37MapMarkersSetReplaceListRemoveAndClear()
        {
            const string star = "ffxu.map_markers.set('a', { room = 235, x = 1.5, y = -2, z = 3, icon = 'star', label = '  Jecht Sphere 2/9  ' })";
            const string chest = "ffxu.map_markers.set('b', { room = 7, x = 0, y = 0, z = 0, icon = 'chest', state = 'done'," +
                " color = 0xff0000, size = 9, pinned = true, label = 42 })";
            Write("m37", @"
                local ok = ffxu.map_markers.set('a', { room = 235, x = 1.5, y = -2, z = 3 })
                local b = ffxu.map_markers.set('b', { room = 7, x = 0, y = 0, z = 0 })
                local a2 = " + star + @"
                local b2 = " + chest + @"
                local list = ffxu.map_markers.list()
                local r = list[1]
                local same = list == ffxu.map_markers.list()
                local ro = pcall(function() r.x = 1 end)
                local tro = pcall(function() list[1] = list[2] end)
                local rm = ffxu.map_markers.remove('b')
                local rm2 = ffxu.map_markers.remove('b')
                local n2 = #ffxu.map_markers.list()
                local c = ffxu.map_markers.clear()
                local n3 = #ffxu.map_markers.list()
                local function row(m)
                    return string.format('%s %d %.3f %.3f %.3f %s %s %d %s %s %s', m.id, m.room, m.x, m.y, m.z,
                        m.icon, m.state, m.color, m.label, tostring(m.pinned), m.size)
                end
                ffxu.log(string.format('%s %s %s %s %s %s %s %d %s | %s | %s %s %d %d %d', tostring(ok), tostring(b),
                    tostring(a2), tostring(b2), tostring(same), tostring(ro), tostring(tro), #list, row(list[1]), row(list[2]),
                    tostring(rm), tostring(rm2), n2, c, n3))
                " + star + @"
                " + chest, Toml("m37", 37));

            var host = Load();
            Assert.That(host.Find("m37").Running, Is.True, host.Find("m37").Error);
            Assert.That(LastLine(_services, "m37"), Is.EqualTo(
                "true true true true true false false 2 a 235 1.500 -2.000 3.000 star active 13020415 Jecht Sphere 2/9 false 1 | " +
                "b 7 0.000 0.000 0.000 chest done 16711680 42 true 2.5 | true false 1 1 0"),
                "a set again replaces; list gives the mod's own markers, read-only; remove of another id is false; clear counts");

            var a = host.Markers.Find("m37", "a");
            Assert.That(a, Is.Not.Null, "the two markers set again, after the clear, are what the host holds");
            Assert.That(a.Room, Is.EqualTo(235));
            Assert.That(a.Field, Is.EqualTo(new Vector3(1.5f, -2f, 3f)), "the game's field space, as the mod gave it");
            Assert.That(a.Marker.Position, Is.EqualTo(GameStateView.FieldPoint(new Vector3(1.5f, -2f, 3f))), "Unity space for the map");
            Assert.That(a.Marker.Icon, Is.EqualTo(MarkerKind.Mod), "the map draws it as a mod's marker");
            Assert.That(a.Marker.Look, Is.EqualTo(MarkerKind.Mod), "with the mod's star");
            Assert.That(a.Marker.Label, Is.EqualTo("Jecht Sphere 2/9"), "trimmed");
            Assert.That(a.Marker.Colour, Is.EqualTo(new Color32(198, 172, 255, 255)), "the mod's colour, full alpha while active");
            Assert.That(a.Marker.Size, Is.EqualTo(1f));
            Assert.That(a.Marker.Pinned, Is.False);
            Assert.That(a.Marker.Layer, Is.EqualTo(2));
            var b = host.Markers.Find("m37", "b");
            Assert.That(b.Marker.Look, Is.EqualTo(MarkerKind.Chest), "icon \"chest\" is drawn with the game's own chest");
            Assert.That(b.Marker.Colour, Is.EqualTo(new Color32(255, 0, 0, ModMarkerRegistry.DoneAlpha)), "the mod's colour, dimmed by \"done\"");
            Assert.That(b.Marker.Size, Is.EqualTo(2.5f), "size stays inside 0.5..2.5");
            Assert.That(b.Marker.Pinned, Is.True);
            Assert.That(b.Marker.Label, Is.EqualTo("42"), "a number is a label too");
            Assert.That(host.Markers.CountForMod("m37"), Is.EqualTo(2), "two ids: the second set of 'a' replaced the first");

            host.UnloadAll();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "a stopped mod's markers go with it");
            Assert.That(Serves(host.Markers), Is.False, "holding nothing, the registry is not the map's to ask");
        }

        [Test]
        public void Api37MapMarkersLookLikeTheGameIconsWhenAsked()
        {
            Write("m37", @"
                ffxu.map_markers.set('c', { room = 1, x = 0, y = 0, z = 0, icon = 'chest', state = 'done' })
                ffxu.map_markers.set('d', { room = 1, x = 0, y = 0, z = 0, icon = 'save', size = 0.1 })
                ffxu.map_markers.set('e', { room = 1, x = 0, y = 0, z = 0, icon = 'exit', size = 99, color = 'gold' })
                ffxu.map_markers.set('f', { room = 1, x = 0, y = 0, z = 0, icon = 'primer', state = 'done', color = '#3366cc' })
                ffxu.log(table.concat({ ffxu.map_markers.list()[3].color, ffxu.map_markers.list()[4].color,
                    ffxu.map_markers.list()[1].state, ffxu.map_markers.list()[2].state }, ' '))
            ", Toml("m37", 37));

            var host = Load();
            Assert.That(host.Find("m37").Running, Is.True, host.Find("m37").Error);
            Assert.That(host.Markers.Find("m37", "c").Marker.Look, Is.EqualTo(MarkerKind.Chest));
            Assert.That(host.Markers.Find("m37", "c").Marker.Colour.a, Is.EqualTo(ModMarkerRegistry.DoneAlpha));
            Assert.That(host.Markers.Find("m37", "d").Marker.Look, Is.EqualTo(MarkerKind.SaveSphere));
            Assert.That(host.Markers.Find("m37", "d").Marker.Size, Is.EqualTo(0.5f), "size stays inside 0.5..2.5");
            Assert.That(host.Markers.Find("m37", "e").Marker.Look, Is.EqualTo(MarkerKind.Exit));
            Assert.That(host.Markers.Find("m37", "e").Marker.Size, Is.EqualTo(2.5f));
            Assert.That(host.Markers.Find("m37", "f").Marker.Look, Is.EqualTo(MarkerKind.Primer));
            Assert.That(host.Markers.Find("m37", "f").Marker.Colour, Is.EqualTo(new Color32(0x33, 0x66, 0xcc, ModMarkerRegistry.DoneAlpha)));
            Assert.That(LastLine(_services, "m37"), Is.EqualTo("15976327 3368652 done active"), "a name or #rrggbb is a colour too");
            host.UnloadAll();
        }

        [Test]
        public void Api37MapMarkersRefuseWhatTheyCannotDraw()
        {
            Write("m37", @"
                local bad = {
                    function() return ffxu.map_markers.set() end,
                    function() return ffxu.map_markers.set('a') end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0, z = 0, color = 0x1000000 }) end,
                    function() return ffxu.map_markers.set('bad id', { room = 1, x = 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('', { room = 1, x = 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('a', 5) end,
                    function() return ffxu.map_markers.set('a', { x = 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('a', { room = 1.5, x = 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('a', { room = -1, x = 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('a', { room = 65536, x = 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0 }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0 / 0, y = 0, z = 0 }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0, z = 0, icon = 'ball' }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0, z = 0, state = 'lost' }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0, z = 0, color = 'not-a-colour' }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0, z = 0, size = 'big' }) end,
                    function() return ffxu.map_markers.set('a', { room = 1, x = 0, y = 0, z = 0, label = {} }) end,
                    function() return ffxu.map_markers.remove() end,
                }
                local refused, took, which = 0, 0, 'none'
                for i, f in ipairs(bad) do
                    if pcall(f)
                    then took = took + 1; which = which == 'none' and ('took ' .. i) or (which .. ',' .. i)
                    else refused = refused + 1 end
                end
                local _, why = pcall(function() return ffxu.map_markers.set('a', { x = 0, y = 0, z = 0 }) end)
                ffxu.log(string.format('%d %d %d %d %d %s %s', #bad, refused, took, #ffxu.map_markers.list(),
                    ffxu.map_markers.clear(), which, tostring(string.find(why, ""'room' must be an integer"", 1, true) ~= nil)))
            ", Toml("m37", 37));

            var host = Load();
            Assert.That(host.Find("m37").Running, Is.True, host.Find("m37").Error);
            Assert.That(LastLine(_services, "m37"), Is.EqualTo("18 18 0 0 0 none true"),
                "each call throws, nothing is kept, and the reason names the field");
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0));
            host.UnloadAll();
        }

        [Test]
        public void Api37MarkersAreEachModsOwnAndGoWhenItStops()
        {
            Write("one", @"
                ffxu.map_markers.set('same', { room = 235, x = 1, y = 2, z = 3, label = 'one' })
                ffxu.on('update', function()
                    local other = ffxu.map_markers.remove('extra')
                    local mine = #ffxu.map_markers.list()
                    ffxu.log(string.format('%s %d', tostring(other), mine))
                end)
            ", Toml("one", 37));
            Write("two", @"
                ffxu.map_markers.set('same', { room = 7, x = 4, y = 5, z = 6, label = 'two' })
                ffxu.map_markers.set('extra', { room = 235, x = 7, y = 8, z = 9, label = 'two' })
            ", Toml("two", 37));

            var host = Load();
            Assert.That(host.Find("one").Running, Is.True, host.Find("one").Error);
            Assert.That(host.Find("two").Running, Is.True, host.Find("two").Error);
            Assert.That(host.Markers.CountForMod("one"), Is.EqualTo(1), "two mods may use one id: each has its own");
            Assert.That(host.Markers.CountForMod("two"), Is.EqualTo(2));
            Assert.That(host.Markers.Find("one", "same").Marker.Label, Is.EqualTo("one"));
            Assert.That(host.Markers.Find("two", "same").Marker.Label, Is.EqualTo("two"));
            Assert.That(Serves(host.Markers), Is.True, "while it holds a marker the map asks the registry");

            // only the markers of the room shown are the map's to draw, in the order the mods were loaded
            var drawn = new MapMarkerList(16);
            var labels = new List<string>();
            host.Markers.Collect(drawn);
            labels.Clear();
            for (int i = 0; i < drawn.Count; i++) labels.Add(drawn[i].Label);
            Assert.That(labels, Is.EqualTo(new[] { "two" }), "Besaid (7): mod two's 'same' only");
            _state.Map = 235;
            drawn.Clear();
            host.Markers.Collect(drawn);
            labels.Clear();
            for (int i = 0; i < drawn.Count; i++) labels.Add(drawn[i].Label);
            Assert.That(labels, Is.EquivalentTo(new[] { "one", "two" }), "Moonflow (235): one's 'same' and two's 'extra'");
            _state.Map = 9;
            drawn.Clear();
            host.Markers.Collect(drawn);
            Assert.That(drawn.Count, Is.EqualTo(0), "a third room draws none of them: the rest stay held for their rooms");

            _state.Map = 7;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "one"), Is.EqualTo("false 1"), "a mod removes and lists only its own markers");
            Assert.That(host.Markers.CountForMod("two"), Is.EqualTo(2), "another mod's marker is still there");
            host.UnloadAll();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "a stopped mod's markers go with it");
            Assert.That(Serves(host.Markers), Is.False);
        }

        [Test]
        public void Api37AModHoldsAtMostSixteenMarkersAndAllModsSixtyFour()
        {
            const string filler = @"
                local ok, refused, kind = 0, 0, 'none'
                for i = 1, 17 do
                    local fine, err = pcall(ffxu.map_markers.set, 'm' .. i, { room = 1, x = i, y = 0, z = 0 })
                    if fine then ok = ok + 1
                    else
                        refused = refused + 1
                        if kind == 'none' then kind = string.find(err, 'already', 1, true) and 'all' or 'own' end
                    end
                end
                local again = pcall(ffxu.map_markers.set, 'm1', { room = 1, x = 1, y = 0, z = 0 })
                ffxu.log(string.format('%d %d %s %d %s', ok, refused, kind, #ffxu.map_markers.list(), tostring(again)))
            ";
            Write("cap37", filler, Toml("cap37", 37));
            for (int i = 0; i < 4; i++) Write("fill" + i, filler, Toml("fill" + i, 37));

            var host = Load();
            int ok = 0, refused = 0, own = 0, all = 0;
            foreach (string id in new[] { "cap37", "fill0", "fill1", "fill2", "fill3" })
            {
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
                string[] line = LastLine(_services, id).Split(' ');
                int held = int.Parse(line[0]);
                ok += held;
                refused += int.Parse(line[1]);
                if (line[2] == "own") own++;
                else if (line[2] == "all") all++;
                else Assert.Fail(id + " logged " + LastLine(_services, id));
                Assert.That(int.Parse(line[3]), Is.EqualTo(held), id + ": list gives what it holds");
                Assert.That(held, Is.LessThanOrEqualTo(ModMarkerRegistry.MaxMarkersPerMod));
                Assert.That(line[4], Is.EqualTo(held == ModMarkerRegistry.MaxMarkersPerMod ? "true" : "false"),
                    "setting a held marker again is never a new one; a mod that holds none gets none while every mod's 64 are held");
            }
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(ModMarkerRegistry.MaxMarkers));
            Assert.That(ok, Is.EqualTo(ModMarkerRegistry.MaxMarkers), "five mods ask for 17 each: four fill their 16, the fifth gets nothing");
            Assert.That(refused, Is.EqualTo(5 * 17 - ModMarkerRegistry.MaxMarkers));
            Assert.That(own, Is.EqualTo(4), "four mods were told at most 16 markers a mod");
            Assert.That(all, Is.EqualTo(1), "one mod was told the mods hold 64 already");
            host.UnloadAll();
        }

        [Test]
        public void Api37JechtSpheresGiveTheRoomsSpheresAndTheProgress()
        {
            const string lua = @"
                local rows, how = ffxu.jecht_spheres.here()
                local r = rows and rows[1]
                local taken, total, mask = ffxu.jecht_spheres.progress()
                local ro = pcall(function() rows[1].x = 1 end)
                local tro = pcall(function() rows[1] = rows[1] end)
                ffxu.log(string.format('%s %d %.3f %.3f %.3f %d %s %s %d %d %d %s %s %s %s', how, #rows, r.x, r.y, r.z, r.bit,
                    tostring(r.taken), tostring(r.shown), taken, total, mask, tostring(ro), tostring(tro), tostring(rows.bit), tostring(rows[2])))
            ";
            Write("m37", lua, Toml("m37", 37));

            // Moonflow - South Wharf: the sphere the room's event script places, not taken, shown by the game now
            var services = new Api37Services();
            _services = services;
            _state.Map = 235;
            var host = Load();
            Assert.That(host.Find("m37").Running, Is.True, host.Find("m37").Error);
            Assert.That(LastLine(services, "m37"), Is.EqualTo("ok 1 186.859 0.000 13.668 2 false true 2 9 261 false false nil nil"),
                "where it stands, its bit, whether the save holds it and whether the game shows it; then taken/total/mask (bit n is sphere n)");
            Assert.That(services.Asked, Is.EqualTo(new[] { 235 }), "the room asked about is ffxu.state.map");
            host.UnloadAll();

            // the save holds it: the same call says so
            services = new Api37Services { Taken = true, Shown = false };
            _services = services;
            host = Load();
            Assert.That(LastLine(services, "m37"), Does.Contain(" 2 true false 2 9 261 "), "taken, and so not shown");
            host.UnloadAll();
        }

        [Test]
        public void Api37JechtSpheresSayWhenTheRoomIsStillBeingReadOrThereIsNoGame()
        {
            Write("m37", @"
                ffxu.on('update', function()
                    local rows, how = ffxu.jecht_spheres.here()
                    local a, b, c = ffxu.jecht_spheres.progress()
                    ffxu.log(string.format('%s %s %s %s %s %s', type(rows), how, tostring(a), tostring(b), tostring(c), type(rows)))
                end)
            ", Toml("m37", 37));

            // the room's script is still being read on its thread: ask again next update
            var services = new Api37Services { Answer = -2 };
            _services = services;
            _state.Map = 235;
            var host = Load();
            Assert.That(host.Find("m37").Running, Is.True, host.Find("m37").Error);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(services, "m37"), Is.EqualTo("nil reading 2 9 261 nil"),
                "here() refuses with \"reading\"; progress still answers (it reads the save only)");
            host.UnloadAll();

            // no game running, so no archive
            services = new Api37Services { Answer = -1, ProgressAnswer = 0 };
            _services = services;
            host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(services, "m37"), Is.EqualTo("nil none nil ffxu.jecht_spheres.progress: no game is running nil nil"),
                "here() says \"none\"; progress() gives its reason");
            host.UnloadAll();

            // a room whose script places no sphere: rows, and none in them
            services = new Api37Services();
            _services = services;
            _state.Map = 7;
            host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(services, "m37"), Is.EqualTo("table ok 2 9 261 table"), "an empty room is not an error");
            host.UnloadAll();

            // this FFXU has no game behind it at all (no IModJechtSpheres service)
            _services = new Services();
            host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "m37"), Is.EqualTo("nil none nil ffxu.jecht_spheres.progress: this FFXU has no game behind it nil nil"));
            host.UnloadAll();
        }

        [Test]
        public void Api37TheBundledJechtSpheresModMarksTheRoomsSpheres()
        {
            const int readTries = 240; // main.lua's READ_TRIES: updates to wait for a room's script
            string bundledRoot = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "jecht-spheres"))) Assert.Ignore("StreamingAssets/mods/jecht-spheres not present");
            var services = new Api37Services();
            _services = services;
            _state.Map = 235;
            var host = new ModHost(services, _state, id => id == "jecht-spheres" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledRoot);
            var mod = host.Find("jecht-spheres");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Bundled, Is.True);
            Assert.That(mod.Manifest.Enabled, Is.True, "on by default, as the other helper mods are");
            Assert.That(mod.DeclaredSettings.Count, Is.EqualTo(3), "Settings › Mods: Collected spheres, Count window, the checklist");
            Assert.That(mod.DeclaredSettings[0].Choices, Is.EqualTo(new[] { "dim", "hide" }));
            Assert.That(mod.DeclaredSettings[1].Key, Is.EqualTo("counter"));
            Assert.That(mod.DeclaredSettings[1].DefaultValue, Is.EqualTo(false), "the count window is off by default (lane B485)");
            Assert.That(mod.DeclaredSettings[2].Kind, Is.EqualTo(ModSettingKind.List), "the checklist of the ten");
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "nothing before the first update");
            Assert.That(Serves(host.Markers), Is.False);

            // Moonflow - South Wharf, the sphere not yet taken: one star, labelled with the count
            host.Fire(ModEvent.Update);
            var star = host.Markers.Find("jecht-spheres", "sphere-2");
            Assert.That(star, Is.Not.Null, "marked by its bit");
            Assert.That(star.Room, Is.EqualTo(235));
            Assert.That(star.Marker.Icon, Is.EqualTo(MarkerKind.Mod), "drawn as a mod's marker");
            Assert.That(star.Marker.Look, Is.EqualTo(MarkerKind.Mod), "with the star");
            Assert.That(star.Marker.Label, Is.EqualTo("Jecht Sphere 2/10"));
            Assert.That(star.Marker.Colour.a, Is.EqualTo(255), "not dimmed while still to take");
            // an unpinned marker beyond the minimap's edge is not drawn there (seen live on test-box, room 244)
            Assert.That(star.Marker.Pinned, Is.True, "kept on the rim while still to take, as a chest is");
            Assert.That(star.Marker.Position, Is.EqualTo(GameStateView.FieldPoint(new Vector3(186.859f, 0f, 13.668f))), "where the script places it");
            Assert.That(mod.HandlerCount, Is.EqualTo(2), "map_loaded, and the watch while a sphere is still to take");
            Assert.That(services.Asked, Is.EqualTo(new[] { 235 }), "the room's script read once");
            Assert.That(services.ProgressReads, Is.EqualTo(1), "and the count once, for the label");
            Assert.That(Serves(host.Markers), Is.True);

            // 15 updates: the watch counts only
            Updates(host, 15);
            Assert.That(services.ProgressReads, Is.EqualTo(1), "no read before its 16th update");
            Assert.That(services.Asked.Count, Is.EqualTo(1));

            // the sphere is taken in this room: the 16th update reads the count and marks the room again
            services.Taken = true;
            services.Shown = false;
            services.TakenCount = 3;
            host.Fire(ModEvent.Update);
            Assert.That(services.Asked.Count, Is.EqualTo(2), "the room's spheres are read again");
            Assert.That(services.ProgressReads, Is.EqualTo(3), "the watch's read, then the room's count for the label");
            star = host.Markers.Find("jecht-spheres", "sphere-2");
            Assert.That(star, Is.Not.Null, "Dimmed: a taken sphere stays on the map");
            Assert.That(star.Marker.Colour.a, Is.EqualTo(ModMarkerRegistry.DoneAlpha), "dimmed");
            Assert.That(star.Marker.Pinned, Is.False, "a taken one is not kept on the rim, as an opened chest is not");
            Assert.That(star.Marker.Label, Is.EqualTo("Jecht Sphere 3/10"), "the label counts again");
            Assert.That(mod.HandlerCount, Is.EqualTo(1), "nothing left to watch: the update handler goes");
            Updates(host, 32);
            Assert.That(services.ProgressReads, Is.EqualTo(3), "and so nothing more is read on an update");

            // Hidden: it leaves the map
            Assert.That(host.SetModSettingValue("jecht-spheres", "collected", "hide"), Is.True);
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "Hidden: a taken sphere leaves the map");
            Assert.That(Serves(host.Markers), Is.False);
            Assert.That(host.SetModSettingValue("jecht-spheres", "collected", "dim"), Is.True);
            Assert.That(host.Markers.CountForMod("jecht-spheres"), Is.EqualTo(1), "Dimmed again: it is back");
            Assert.That(services.ProgressReads, Is.EqualTo(5), "one read for each change of the setting");

            // a new room with no sphere to take: no marker and no watch
            services.Taken = false;
            services.Shown = true;
            _state.Map = 7;
            host.Fire(ModEvent.MapLoaded, 7, "Besaid");
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "a room with no sphere has no marker");
            Assert.That(services.Asked[services.Asked.Count - 1], Is.EqualTo(7), "the new room's script is the one read");
            Assert.That(mod.HandlerCount, Is.EqualTo(1));
            Assert.That(services.ProgressReads, Is.EqualTo(6), "a room without a sphere reads the count once, for the window");

            // the room's script is still being read: nothing is marked until an update reads it
            services.Answer = -2;
            _state.Map = 235;
            host.Fire(ModEvent.MapLoaded, 235, "Moonflow - South Wharf");
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0));
            Assert.That(mod.HandlerCount, Is.EqualTo(2), "map_loaded and the read's retry");
            services.Answer = 1;
            host.Fire(ModEvent.Update);
            Assert.That(host.Markers.CountForMod("jecht-spheres"), Is.EqualTo(1), "the retry marks the sphere once the script is read");
            Assert.That(mod.HandlerCount, Is.EqualTo(2), "the retry is gone; the watch stays while the sphere is to take");

            // a script that never finishes being read: the retry gives up
            int asked = services.Asked.Count;
            services.Answer = -2;
            host.Fire(ModEvent.MapLoaded, 235, "Moonflow - South Wharf");
            Assert.That(mod.HandlerCount, Is.EqualTo(2), "the watch went with the room: map_loaded and the retry");
            Updates(host, readTries);
            Assert.That(mod.HandlerCount, Is.EqualTo(1), "after 240 updates the retry goes, until the next room");
            Assert.That(services.Asked.Count, Is.EqualTo(asked + 1 + readTries), "one read on entering, one an update while it waited");
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "nothing is marked while the script is unread: none of the room before's either");
            Assert.That(mod.Running, Is.True, mod.Error);

            host.UnloadAll();
            Assert.That(host.Markers.Markers.Count, Is.EqualTo(0), "a stopped mod's markers go with it");
            Assert.That(Serves(host.Markers), Is.False);
        }
    }
}
