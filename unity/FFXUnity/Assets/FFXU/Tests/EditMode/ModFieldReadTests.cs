// FFXU (lane B599, mp-field-read): mod API 59 tests — what a multiplayer Pose needs about the player: the leader's
// facing, speed, gait, motion and model, and the scene state bits, read-only, absent for a mod at API 58 or lower, and nothing allocated per update
// while the leader walks.
using System;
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

        /// <summary>A field snapshot: an onlooker and the player's character, <paramref name="update"/> thirtieths in.</summary>
        private static Snapshot Field(int update, float x, float z, string model = "c001", ushort id = 1, ushort slot = 3, ushort map = 7)
        {
            var s = new Snapshot { Update = (uint)update, GameTime = update / 30.0 };
            s.World.Map = map;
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
            Assert.That(ModScene.Bits(false, false, false, false, false, false, true, true), Is.EqualTo(16), "a room change is no cutscene");
            Assert.That(ModScene.Bits(false, false, false, true, false, false, false, false), Is.EqualTo(32), "no player character");
            Assert.That(ModScene.Bits(false, false, false, false, false, false, true, false), Is.EqualTo(48));
            Assert.That(ModScene.Bits(true, true, true, false, true, false, true, false), Is.EqualTo(63), "all but typing (64), never set here");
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
    }
}
