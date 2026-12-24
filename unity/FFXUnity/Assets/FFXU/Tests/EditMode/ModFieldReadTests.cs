// FFXU (lane B599, mp-field-read): mod API 59 tests — what a multiplayer Pose needs about the player: the leader's
// facing, speed, gait, motion and model, and the scene state bits, read-only, absent for a mod at API 58 or lower, and nothing allocated per update
// while the leader walks.
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        private void WalkTo(float x, float y, float z, float yaw)
        {
            _state.HasLeader = true;
            _state.LeaderX = x; _state.LeaderY = y; _state.LeaderZ = z;
            _state.LeaderYaw = yaw;
            _state.LeaderSpeed = Math.Abs(x) % 57; _state.LeaderGait = Math.Abs(z) % 38; _state.LeaderMotion = 0x10000u + (uint)(Math.Abs(x) % 5);
            _state.LeaderModel = "c001"; _state.LeaderKey = 1;
            _state.Update++;
        }

        [Test]
        public void ModFieldReadAModAtApi58SeesNoneOfIt()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(59));
            WalkTo(1, 2, 3, 0.5f);
            _state.SceneBits = 0;
            const string probe = "ffxu.log(tostring(ffxu.state.leader.yaw) .. ' ' .. type(ffxu.state.scene) .. ' ' .. ffxu.state.leader.x)";
            Write("old58", probe, Toml("old58", 58));
            Write("new59", probe, Toml("new59", 59));
            var host = Load();
            Assert.That(host.Find("old58").Running, Is.True, host.Find("old58").Error);
            Assert.That(host.Find("new59").Running, Is.True, host.Find("new59").Error);
            Assert.That(LastLine(_services, "old58"), Is.EqualTo("nil nil 1"));
            Assert.That(LastLine(_services, "new59"), Is.EqualTo("0.5 table 1"));
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadTheLeaderFollowsAndGoes()
        {
            Write("lead", @"
                local kept, first
                ffxu.on('update', function()
                    local l = ffxu.state.leader
                    if not first and l.x then first, kept = l.x, {}; for k, v in pairs(l) do kept[k] = v end end
                    ffxu.log(string.format('%s %s %s %s | %s %s %s', tostring(l.x), tostring(l.y), tostring(l.z), tostring(l.yaw),
                        tostring(first), tostring(kept and kept.x), tostring(kept and kept.yaw)))
                end)
            ", Toml("lead", 59));
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "lead"), Is.EqualTo("nil nil nil nil | nil nil nil"), "no leader, no numbers");
            WalkTo(10, -20, 30, 0.5f);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "lead"), Is.EqualTo("10 -20 30 0.5 | 10 10 0.5"));
            WalkTo(11, -21, 31, -1.5f);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "lead"), Is.EqualTo("11 -21 31 -1.5 | 10 10 0.5"),
                "the host rewrites its numbers in place; one a mod has read stays as it was");
            _state.LeaderYaw = 2; // turning on the spot
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "lead"), Does.StartWith("11 -21 31 2 |"));
            _state.HasLeader = false;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "lead"), Does.StartWith("nil nil nil nil |"));
            WalkTo(5, 6, 7, 1);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "lead"), Does.StartWith("5 6 7 1 |"), "a leader that comes back is read again");
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadNoWayRoundTheViewGivesTheHostsOwnNumber()
        {
            Write("raw", @"
                local kept
                ffxu.on('update', function()
                    local iter, t = pairs(ffxu.state.leader)
                    if not kept then
                        kept = { rawget(t, 'x'), table.pack(rawget(t, 'x'))[1], byKey = { [rawget(t, 'yaw')] = 'k' } }
                        table.insert(kept, rawget(t, 'x'))
                        local k, before = nil, nil
                        repeat before = k; k = iter(t, k) until k == 'x'
                        kept[4] = table.pack(iter(t, before))[2]
                    end
                    ffxu.log(string.format('%s %s %s %s %s', tostring(kept[1]), tostring(kept[2]), tostring(kept[3]), tostring(kept[4]), tostring(kept.byKey[0.5])))
                end)
            ", Toml("raw", 59));
            WalkTo(10, -20, 30, 0.5f);
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("raw").Running, Is.True, host.Find("raw").Error);
            Assert.That(LastLine(_services, "raw"), Is.EqualTo("10 10 10 10 k"));
            WalkTo(11, -21, 31, 1);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "raw"), Is.EqualTo("10 10 10 10 k"), "stored values and keys stay as they were");
            host.UnloadAll();
        }

        /// <summary>A field snapshot: an onlooker and the player's character, <paramref name="update"/> thirtieths in.</summary>
        private static Snapshot Field(int update, float x, float z, string model = "c001", ushort id = 1, ushort slot = 3, ushort map = 7)
        {
            var s = new Snapshot { Update = (uint)update, GameTime = update / 30.0 };
            s.World.Map = map;
            s.World.Level = "/map/test/test00/";
            s.Actors.Add(new Actor { Slot = 1, Kind = 2, Id = 0x2001, Model = "n001", Position = new UnityEngine.Vector3(900, 0, 900) });
            s.Actors.Add(new Actor
            {
                Slot = slot, Id = id, Model = model, Player = true, Position = new UnityEngine.Vector3(x, -4, z), Yaw = 4f, Motion = 0x10005,
            });
            return s;
        }

        [Test]
        public void ModFieldReadTheLeaderComesOutOfTheSnapshot()
        {
            var state = new ModState();
            var speed = new ModGroundSpeed();
            // 1.9 units an update at 30 a second: 57 units a second, a full run
            for (int u = 0; u < 12; u++) ModLeader.Read(state, Field(u, u * 1.9f, 0), 37.7f, speed);
            Assert.That(state.HasLeader, Is.True);
            Assert.That((state.LeaderX, state.LeaderY, state.LeaderZ), Is.EqualTo((11 * 1.9f, -4f, 0f)), "the game's own coordinates, y as it is");
            Assert.That(state.LeaderYaw, Is.EqualTo(4 - 2 * Math.PI).Within(1e-5), "in (-pi, pi]");
            Assert.That(state.LeaderSpeed, Is.EqualTo(57).Within(0.05));
            Assert.That(state.LeaderGait, Is.EqualTo(37.7f));
            Assert.That(state.LeaderMotion, Is.EqualTo(0x10005u));
            Assert.That(state.LeaderModel, Is.EqualTo("c001"));
            Assert.That(state.LeaderKey, Is.EqualTo(1));
            // the next room, or another character: no speed carried over
            ModLeader.Read(state, Field(12, 12 * 1.9f, 0, map: 8), 0, speed);
            Assert.That(state.LeaderSpeed, Is.Zero, "a new room");
            ModLeader.Read(state, Field(13, 13 * 1.9f, 0, map: 8), 0, speed);
            Assert.That(state.LeaderSpeed, Is.EqualTo(57).Within(0.05));
            ModLeader.Read(state, Field(14, 14 * 1.9f, 0, "c002", 2, 4, 8), 0, speed);
            Assert.That(state.LeaderSpeed, Is.Zero, "another character");
            Assert.That(state.LeaderKey, Is.EqualTo(2));
            var empty = Field(15, 0, 0);
            empty.Actors.RemoveAt(1);
            ModLeader.Read(state, empty, -1, speed);
            Assert.That(state.HasLeader, Is.False);
            ModLeader.Read(state, Field(16, 5, 0), 0, speed);
            Assert.That(state.HasLeader, Is.True);
            ModLeader.Read(state, Field(17, float.NaN, 0), 0, speed);
            Assert.That(state.HasLeader, Is.False, "a place that is no number is no player");
        }

        /// <summary>The Esc menu over a run: no update comes, so the last speed would stand as long as the menu does.</summary>
        [Test]
        public void ModFieldReadTheSpeedIsZeroWhileTheGameIsHeld()
        {
            Write("held", "local function say() ffxu.log(string.format('%.1f %.1f', ffxu.state.leader.speed, ffxu.state.leader.x)) end\nffxu.on('frame', say)", Toml("held", 59));
            var host = Load();
            var speed = new ModGroundSpeed();
            for (int u = 0; u < 12; u++) ModLeader.Read(_state, Field(u, u * 1.9f, 0), 37.7f, speed);
            ModLeader.Hold(_state);
            host.Fire(ModEvent.Frame);
            Assert.That(LastLine(_services, "held"), Is.EqualTo("57.0 20.9"), "running");
            _state.Paused = true;
            ModLeader.Hold(_state);
            host.Fire(ModEvent.Frame);
            Assert.That(LastLine(_services, "held"), Is.EqualTo("0.0 20.9"), "held: he stands where he is");
            ModLeader.Read(_state, Field(11, 11 * 1.9f, 0), 37.7f, speed);
            Assert.That(_state.LeaderSpeed, Is.Zero, "the held update read again");
            _state.Paused = false;
            ModLeader.Read(_state, Field(12, 12 * 1.9f, 0), 37.7f, speed);
            Assert.That(_state.LeaderSpeed, Is.EqualTo(57).Within(0.05), "and he runs on at once, without a ramp");
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadTheGroundSpeedKeepsTheGamesClock()
        {
            const double dt = 1 / 30.0;
            var s = new ModGroundSpeed();
            Assert.That(s.Step(5, 100, 100), Is.Zero, "one place is no way");
            float v = 0;
            for (int i = 1; i <= 10; i++) v = s.Step(5 + i * dt, 100 + i * 0.6f, 100 + i * 0.8f); // 1 unit a step, diagonally
            Assert.That(v, Is.EqualTo(30).Within(0.01));
            Assert.That(s.Step(5 + 10 * dt, 106, 108), Is.EqualTo(30).Within(0.01), "the same update drawn again");
            // a frame that took three updates (a slow PC, or a high game speed) reads the same
            Assert.That(s.Step(5 + 13 * dt, 107.8f, 110.4f), Is.EqualTo(30).Within(0.01));
            for (int i = 14; i <= 16; i++) v = s.Step(5 + i * dt, 107.8f, 110.4f);
            Assert.That(v, Is.GreaterThan(5).And.LessThan(25), "stopping: a short tail");
            for (int i = 17; i <= 20; i++) v = s.Step(5 + i * dt, 107.8f, 110.4f);
            Assert.That(v, Is.Zero, "0 a window after the stop");
            Assert.That(s.Step(5 + 21 * dt, 300, 110.4f), Is.Zero, "a jump is no walk");
            Assert.That(s.Step(5 + 22 * dt, 301, 110.4f), Is.EqualTo(30).Within(0.05), "and does not stay in the window");
            Assert.That(s.Step(1, 302, 110.4f), Is.Zero, "a load puts the clock back");
            Assert.That(s.Step(1 + dt, 303, 110.4f), Is.EqualTo(30).Within(0.05));
        }

        [Test]
        public void ModFieldReadGaitAndAvatarKeysAreThePoses()
        {
            foreach (var (speed, gait) in new[] { (-1f, -1f), (float.NaN, -1f), (0f, 0f), (-0.5f, 0f), (12f, 12f), (37.7f, 37.7f), (200f, 200f), (5000f, 200f) })
                Assert.That(ModLeader.Gait(speed), Is.EqualTo(gait), $"a motion speed of {speed}");
            string[] party = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };
            for (int i = 0; i < party.Length; i++)
            {
                Assert.That(ModLeader.AvatarKey(party[i], i + 1), Is.EqualTo(i + 1), party[i]);
                Assert.That(ModLeader.AvatarKey("c10" + (i + 1), 0x65 + i), Is.EqualTo(i + 1), "the detailed model of " + party[i]);
            }
            foreach (int guest in new[] { 0x20EE, 0x20FA, 0x20F8, 0x2101, 0x211B, 0x20AF })
                Assert.That(ModLeader.AvatarKey("n" + (guest & 0xfff).ToString("d3"), guest), Is.EqualTo(guest));
            Assert.That(ModLeader.AvatarKey("n001", 0x2001), Is.Zero);
            Assert.That(ModLeader.AvatarKey("c041", 41), Is.Zero, "a costume with no number of its own");
            Assert.That(ModLeader.AvatarKey(null, 0), Is.Zero);
        }

        [Test]
        public void ModFieldReadTheLeadersPoseFieldsReachLua()
        {
            Write("pose", @"
                local function say()
                    local l = ffxu.state.leader
                    ffxu.log(string.format('%s %s %s %s %s', tostring(l.speed), tostring(l.gait), tostring(l.motion), tostring(l.model), tostring(l.model_id)))
                end
                ffxu.on('update', say)
                ffxu.log(tostring(pcall(function() ffxu.state.leader.speed = 1 end)))
            ", Toml("pose", 59));
            Write("old", "ffxu.on('update', function() local l = ffxu.state.leader ffxu.log(type(l.x) .. ' ' .. type(l.speed) .. ' ' .. type(l.gait) .. ' ' .. type(l.motion) .. ' ' .. type(l.model) .. ' ' .. type(l.model_id)) end)", Toml("old", 58));
            var host = Load();
            Assert.That(host.Find("pose").Running, Is.True, host.Find("pose").Error);
            Assert.That(_services.Logs("pose"), Does.Contain("false"), "read-only");
            WalkTo(1, 2, 3, 0);
            _state.LeaderSpeed = 24.5f; _state.LeaderGait = -1; _state.LeaderMotion = 65541;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "pose"), Is.EqualTo("24.5 -1 65541 c001 1"));
            Assert.That(LastLine(_services, "old"), Is.EqualTo("number nil nil nil nil nil"), "none of it at API 58");
            _state.LeaderModel = "c041"; _state.LeaderKey = 0;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "pose"), Is.EqualTo("24.5 -1 65541 c041 nil"), "no number for this model");
            _state.HasLeader = false;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "pose"), Is.EqualTo("nil nil nil nil nil"));
            host.UnloadAll();
        }

        private partial class Services : IModFieldActors
        {
            public Snapshot FieldSnapshot;
            void IModFieldActors.FieldActors(List<ModActor> into) => ModFieldActors.Read(FieldSnapshot, into);
        }

        [Test]
        public void ModFieldReadTheActorsAreTheFieldsCharacters()
        {
            var rows = new List<ModActor> { new ModActor { Slot = 99 } };
            ModFieldActors.Read(null, rows);
            Assert.That(rows, Is.Empty, "no game");
            var s = Field(0, 10, 20);
            s.Actors[0].Hidden = 0x28; // the distance cull: this player's camera only
            s.Actors[0].Alpha = 1;
            s.Actors[1].Alpha = 1;
            s.Actors.Add(new Actor { Slot = 4, Kind = 4, Model = "w001", Alpha = 1 });
            s.Actors.Add(new Actor { Slot = 5, Kind = 5, Model = "f001", Alpha = 1 });
            s.Actors.Add(new Actor { Slot = 6, Kind = 2, Model = "n002", Alpha = 1, Hidden = 1 });
            s.Actors.Add(new Actor { Slot = 7, Kind = 1, Model = "m003", Alpha = 0 });
            ModFieldActors.Read(s, rows);
            Assert.That(rows.ConvertAll(r => (r.Slot, r.Model, r.Hidden, r.Player)), Is.EqualTo(new[]
            {
                (1, "n001", false, false), (3, "c001", false, true), (6, "n002", true, false), (7, "m003", true, false),
            }), "no weapon, no object; hidden by an event or faded out");
            foreach (var off in new Action<World>[] { w => w.Battle = true, w => w.MapChange = true, w => w.MapLoading = true,
                // the results page: the battle is decided and its flag down, the level still the battle's own
                w => w.Level = "/btlmap/bika/bika01_a/", w => w.Level = "" })
            {
                var elsewhere = Field(0, 0, 0);
                off(elsewhere.World);
                ModFieldActors.Read(elsewhere, rows);
                Assert.That(rows, Is.Empty, "outside the field");
            }
            foreach (var broken in new Action<Actor>[] { a => a.Position = new UnityEngine.Vector3(float.NaN, 0, 0),
                a => a.Position = new UnityEngine.Vector3(0, float.PositiveInfinity, 0), a => a.Yaw = float.NaN })
            {
                var odd = Field(0, 10, 20);
                broken(odd.Actors[0]);
                ModFieldActors.Read(odd, rows);
                Assert.That(rows.ConvertAll(r => (int)r.Slot), Is.EqualTo(new[] { 3 }), "a place that is no number is nobody's");
            }
            var crowd = Field(0, 0, 0);
            crowd.Actors.Clear();
            for (int i = 0; i < 80; i++) crowd.Actors.Add(new Actor { Slot = (ushort)i, Kind = 2, Model = "n001", Alpha = 1, Player = i == 75 });
            ModFieldActors.Read(crowd, rows);
            Assert.That(rows.Count, Is.EqualTo(ModFieldActors.Max));
            Assert.That(rows[ModFieldActors.Max - 1].Slot, Is.EqualTo(75), "the player's own is never cut");
        }

        [Test]
        public void ModFieldReadActorsReachLuaFreshAndReadOnly()
        {
            Write("who", @"
                ffxu.on('update', function()
                    local list = ffxu.field.actors()
                    local out = { #list }
                    for i, a in ipairs(list) do
                        out[#out + 1] = string.format('%d:%s:%d %g,%g,%g %.2f %d@%g %s %s', a.slot, a.model, a.id, a.x, a.y, a.z, a.yaw, a.motion, a.frame, tostring(a.hidden), tostring(a.player))
                    end
                    out[#out + 1] = tostring(list ~= ffxu.field.actors())
                    out[#out + 1] = tostring(pcall(function() list[1] = nil end))
                    if list[1] then out[#out + 1] = tostring(pcall(function() list[1].x = 0 end)) end
                    ffxu.log(table.concat(out, ' | '))
                end)
            ", Toml("who", 59));
            Write("old", "ffxu.log(type(ffxu.field.leader_model) .. ' ' .. type(ffxu.field.actors))", Toml("old", 58));
            var host = Load();
            Assert.That(LastLine(_services, "old"), Is.EqualTo("function nil"));
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("who").Running, Is.True, host.Find("who").Error);
            Assert.That(LastLine(_services, "who"), Is.EqualTo("0 | true | false"), "an empty list outside the field");
            var s = Field(0, 10, 20);
            s.Actors.RemoveAt(0);
            s.Actors[0].Alpha = 1;
            s.Actors[0].MotionFrame = 2.5f;
            _services.FieldSnapshot = s;
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "who"), Is.EqualTo("1 | 3:c001:1 10,-4,20 -2.28 65541@2.5 false true | true | false | false"));
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadAFullListEveryUpdateIsWithinTheBudget()
        {
            Write("greedy", "ffxu.on('update', function() ffxu.log(#ffxu.field.actors()) end)", Toml("greedy", 59));
            var host = Load();
            var s = Field(0, 0, 0);
            s.Actors.Clear();
            for (int i = 0; i < 80; i++) s.Actors.Add(new Actor { Slot = (ushort)i, Kind = 2, Model = "n001", Alpha = 1 });
            _services.FieldSnapshot = s;
            for (int i = 0; i < 20; i++) host.Fire(ModEvent.Update);
            Assert.That(host.Find("greedy").Running, Is.True, host.Find("greedy").Error);
            Assert.That(LastLine(_services, "greedy"), Is.EqualTo("64"));
            Assert.That(ModHost.ActorsSteps + ModFieldActors.Max * ModHost.ActorSteps, Is.LessThan(ModBudget.FreeSteps),
                "a full list alone never reaches the clock check");
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadTheSceneBitsAreThePoseStateByte()
        {
            // battle, menu, movie, control, messages, results, loading, hasPlayer
            Assert.That(ModScene.Bits(false, false, false, true, false, false, false, true), Is.EqualTo(0), "free");
            Assert.That(ModScene.Bits(true, false, false, false, false, false, false, true), Is.EqualTo(1), "a battle has no control and is no cutscene");
            Assert.That(ModScene.Bits(false, true, false, false, false, false, false, true), Is.EqualTo(2), "nor is a menu");
            Assert.That(ModScene.Bits(false, false, false, false, false, false, false, true), Is.EqualTo(4), "no control and nothing else to say why");
            Assert.That(ModScene.Bits(false, false, true, true, false, false, false, true), Is.EqualTo(4), "a movie, whatever the control flag");
            Assert.That(ModScene.Bits(false, false, false, false, true, false, false, true), Is.EqualTo(8), "a talk");
            Assert.That(ModScene.Bits(false, false, false, true, true, false, false, true), Is.EqualTo(8), "a sign read with the control on");
            Assert.That(ModScene.Bits(true, false, false, false, true, true, false, true), Is.EqualTo(3), "the results page: a menu, not a talk");
            Assert.That(ModScene.Bits(false, false, false, true, false, false, true, true), Is.EqualTo(16), "an exit walked into");
            Assert.That(ModScene.Bits(false, false, false, false, false, false, true, true), Is.EqualTo(20), "a room change by a script: peers learn no exit from it");
            Assert.That(ModScene.Bits(false, false, false, false, false, false, false, false), Is.EqualTo(32), "nobody to take the control from");
            Assert.That(ModScene.Bits(false, false, true, false, false, false, false, false), Is.EqualTo(36), "a movie is one with nobody there too");
            Assert.That(ModScene.Bits(false, false, false, true, false, false, false, false), Is.EqualTo(32), "no player character");
            Assert.That(ModScene.Bits(false, false, false, false, false, false, true, false), Is.EqualTo(48));
            Assert.That(ModScene.Bits(true, true, true, false, true, false, true, false), Is.EqualTo(63), "all but typing (64), never set here");
        }

        [Test]
        public void ModFieldReadLoadingIsARoomChangeAndNoOtherLoad()
        {
            Assert.That(ModScene.IsLoading(new World(), false), Is.False);
            Assert.That(ModScene.IsLoading(new World { MapChange = true }, false), Is.True, "asked for");
            Assert.That(ModScene.IsLoading(new World { MapLoading = true }, false), Is.True, "under way");
            Assert.That(ModScene.IsLoading(new World(), true), Is.True, "FFXU's loading screen");
            // the results page loads things several times a second with no room change: a Pose must not say so
            Assert.That(ModScene.IsLoading(new World { SceneLoading = true }, false), Is.False, "a character or an asset alone");
        }

        [Test]
        public void ModFieldReadTheSceneTableNamesTheBitsAndIsReadOnly()
        {
            Write("scene", @"
                local function say()
                    local s, out = ffxu.state.scene, {}
                    for _, k in ipairs{ 'free', 'battle', 'menu', 'cutscene', 'dialog', 'loading', 'no_player' } do
                        if type(s[k]) ~= 'boolean' then error(k .. ' is a ' .. type(s[k])) end
                        if s[k] then out[#out + 1] = k end
                    end
                    ffxu.log(s.bits .. ' ' .. table.concat(out, ','))
                end
                say()
                ffxu.log(tostring(pcall(function() ffxu.state.scene.free = true end)))
                ffxu.on('update', say)
            ", Toml("scene", 59));
            var host = Load();
            Assert.That(host.Find("scene").Running, Is.True, host.Find("scene").Error);
            var logs = _services.Logs("scene");
            Assert.That(logs, Does.Contain("32 no_player"), "before the game was read");
            Assert.That(logs, Does.Contain("false"), "read-only");
            foreach (var (bits, names) in new[] { (0, "free"), (1, "battle"), (2, "menu"), (4, "cutscene"), (8, "dialog"), (16, "loading"), (48, "loading,no_player"), (3, "battle,menu") })
            {
                _state.SceneBits = bits;
                host.Fire(ModEvent.Update);
                Assert.That(LastLine(_services, "scene"), Is.EqualTo(bits + " " + names));
            }
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadTheExampleInTheDocsRuns()
        {
            // up from the project: a mirror of it (tools/unity.sh) lies deeper in the checkout than the project does
            string docs = null;
            for (var up = new System.IO.DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = System.IO.Path.Combine(up.FullName, "docs", "modding.md");
                if (System.IO.File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = System.IO.File.ReadAllText(docs).Replace("\r\n", "\n");
            int from = text.IndexOf("## API version 59", StringComparison.Ordinal);
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            Write("pose", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from), Toml("pose", 59));
            var host = Load();
            int Lines() => _services.Logs("pose").FindAll(l => l.StartsWith("room ", StringComparison.Ordinal)).Count;
            _state.Map = 7;
            _state.GameTime = 100;
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("pose").Running, Is.True, host.Find("pose").Error);
            Assert.That(Lines(), Is.Zero, "no leader, no Pose");
            WalkTo(10, -20, 30, 0.5f);
            _state.SceneBits = 8;
            for (int u = 0; u < 60; u++) // two seconds
            {
                _state.GameTime = 101 + u / 30.0;
                host.Fire(ModEvent.Update);
            }
            Assert.That(Lines(), Is.EqualTo(2));
            Assert.That(LastLine(_services, "pose"), Is.EqualTo("room 7 at 10.0 -20.0 30.0 facing 0.50 speed 10.0 gait 30.0 state 8 model 1"));
            _state.GameTime = 5; // a load
            host.Fire(ModEvent.Update);
            Assert.That(Lines(), Is.EqualTo(3), "a clock put back does not silence it");
            Assert.That(host.Find("pose").Running, Is.True, host.Find("pose").Error);
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadSceneChangedSaysTheNewAndTheOldBits()
        {
            const string lua = "ffxu.on('scene_changed', function(now, old) ffxu.log('ev ' .. now .. ' ' .. old .. ' ' .. ffxu.state.scene.bits) end)";
            Write("ev", lua, Toml("ev", 59));
            Write("old", lua, Toml("old", 58));
            var host = Load();
            Assert.That(host.Find("old").Running, Is.False);
            Assert.That(host.Find("old").Error, Does.Contain("scene_changed").And.Contain("API 59"));
            List<string> Said() => _services.Logs("ev").FindAll(l => l.StartsWith("ev ", StringComparison.Ordinal));
            _state.SceneBits = 16;
            host.PollScene();
            host.PollScene();
            Assert.That(Said(), Is.Empty, "the first bits read are what the mod loaded in");
            _state.SceneBits = 0;
            host.PollScene();
            host.PollScene();
            _state.SceneBits = 9;
            host.PollScene();
            Assert.That(Said(), Is.EqualTo(new[] { "ev 0 16 0", "ev 9 0 9" }), "once a change, the state already the new one");
            _state.SceneBits = -1; // mods off and on again: nothing known, then what is read
            host.PollScene();
            _state.SceneBits = 2;
            host.PollScene();
            Assert.That(Said().Count, Is.EqualTo(2));
            host.UnloadAll();
        }

        [Test]
        public void ModFieldReadEveryEventHasANameAndABitInTheWordTrace()
        {
            var all = (ModEvent[])Enum.GetValues(typeof(ModEvent));
            Assert.That(ModHost.EventNames.Length, Is.EqualTo(all.Length), "a name an event, in the enum's order");
            for (int i = 0; i < all.Length; i++) Assert.That((int)all[i], Is.EqualTo(i));
            Assert.That(ModHost.EventNames, Is.Unique);
            Assert.That(all.Length, Is.LessThanOrEqualTo(64), "ModRuntime._traceEvents is a 64-bit mask");
            Assert.That(ModHost.EventNames[(int)ModEvent.SceneChanged], Is.EqualTo("scene_changed"));
        }

        [Test]
        public void ModFieldReadAWalkingLeaderAllocatesNoMoreThanBefore()
        {
            int Blocks(int api)
            {
                string id = "walk" + api;
                Write(id, "ffxu.on('update', function() end)", Toml(id, api));
                var host = Load(m => m == id);
                Assert.That(host.Find(id).Running, Is.True, host.Find(id).Error);
                int step = 0;
                void Walk()
                {
                    for (int k = 0; k < 20; k++)
                    {
                        step++;
                        WalkTo(step * 1.9f, step * 0.1f, step * -0.7f, step % 7 * 0.3f);
                        host.Fire(ModEvent.Update);
                    }
                }
                Walk(); // warm
                int walking = Allocations.Least(Walk);
                void Stand() { for (int k = 0; k < 20; k++) { _state.Update++; host.Fire(ModEvent.Update); } }
                Stand();
                int standing = Allocations.Least(Stand);
                Assert.That(walking, Is.EqualTo(standing), $"API {api}: a walking leader costs no block more than a standing one");
                host.UnloadAll();
                return walking;
            }
            _state.SceneBits = 0;
            Assert.That(Blocks(59), Is.EqualTo(Blocks(58)), "API 59's pushed state against API 58's");
        }

        [Test]
        public void ModFieldReadASceneChangeAndAnActorRowCostWhatTheDocsSay()
        {
            Write("still", "ffxu.on('update', function() end)", Toml("still", 59));
            Write("list", "ffxu.on('update', function() ffxu.field.actors() end)", Toml("list", 59));
            var host = Load(m => m == "still");
            const int Calls = 20;
            _state.SceneBits = 0;
            void Same() { for (int k = 0; k < Calls; k++) { _state.Update++; host.Fire(ModEvent.Update); } }
            void Flip() { for (int k = 0; k < Calls; k++) { _state.Update++; _state.SceneBits ^= ModScene.Dialog; host.Fire(ModEvent.Update); } }
            Same(); Flip(); // warm
            int change = (Allocations.Least(Flip) - Allocations.Least(Same)) / Calls;
            host.UnloadAll();

            host = Load(m => m == "list");
            int Rows(int n)
            {
                var s = Field(0, 0, 0);
                s.Actors.Clear();
                for (int i = 0; i < n; i++) s.Actors.Add(new Actor { Slot = (ushort)i, Kind = 2, Model = "n001", Alpha = 1 });
                _services.FieldSnapshot = s;
                Same();
                return Allocations.Least(Same) / Calls;
            }
            int none = Rows(0), full = Rows(ModFieldActors.Max);
            Assert.That(host.Find("list").Running, Is.True, host.Find("list").Error);
            host.UnloadAll();
            TestContext.WriteLine($"blocks: a scene change {change}, actors() with no row {none}, with {ModFieldActors.Max} {full}");
            Assert.That(change, Is.LessThanOrEqualTo(24), "a scene change");
            Assert.That(none, Is.LessThanOrEqualTo(150), "a call with no row");
            Assert.That((full - none) / ModFieldActors.Max, Is.LessThanOrEqualTo(150), "each row");
        }
    }
}
