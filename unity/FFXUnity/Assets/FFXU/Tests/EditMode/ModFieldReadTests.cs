// FFXU (lane B599, mp-field-read): mod API 59 tests — what a multiplayer Pose needs about the player: the leader's
// facing and the scene state bits, read-only, absent for a mod at API 58 or lower, and nothing allocated per update
// while the leader walks.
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
