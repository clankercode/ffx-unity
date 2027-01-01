// FFXU (lane mp-scene-actors): mod API 69 tests: ffxu.field.borrow_actor and its kin, the characters of the room a mod
// poses, and the hidden leader. What a mod sees, one mod at a time, what is refused before the game is asked, and that
// everything goes back however the mod ends. (What the game does with a pose is native: scene_actors/tests.rs.)
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>The game behind API 69: a room with the people the test puts there.</summary>
        private sealed class SceneActorServices : Services, IModSceneActors, ISceneActors
        {
            public readonly Dictionary<int, int> People = new Dictionary<int, int> { [2] = 0x2017, [3] = 0x2018 };
            public readonly List<SceneActor> Lent = new List<SceneActor>();
            public readonly List<ActorPose> Poses = new List<ActorPose>();
            public bool Hidden, Gone;
            /// <summary>The game's thread hides him, and the game itself would not.</summary>
            public bool ByUs;
            private SceneLeaderFlags Leader => (Hidden ? SceneLeaderFlags.Asked : 0) | (ByUs ? SceneLeaderFlags.ByUs : 0);
            public string? Refusal;
            public int Beats, AllBack;
            public SceneActorsEnd Ended;

            public ISceneActors? SceneActors => Gone ? null : this;

            public string? Borrow(int slot, int key)
            {
                if (Refusal != null) return Refusal;
                if (!People.TryGetValue(slot, out int who)) return "nobody is in slot " + slot;
                if (who != key) return "another character is in slot " + slot;
                if (Lent.Any(a => a.Slot == slot)) return $"slot {slot} is borrowed already";
                Lent.Add(new SceneActor { Slot = (uint)slot, Key = (uint)key });
                return null;
            }

            public string? Pose(in ActorPose pose)
            {
                uint slot = pose.Slot;
                if (Lent.All(a => a.Slot != slot)) return $"slot {slot} is not borrowed";
                Poses.Add(pose);
                return null;
            }

            public string? Release(int slot) => Lent.RemoveAll(a => a.Slot == slot) > 0 ? null : $"slot {slot} is not borrowed";

            public void ReleaseAll(bool leader)
            {
                AllBack++;
                Lent.Clear();
                if (leader) Hidden = false;
            }

            public string? HideLeader(bool on)
            {
                if (on && Refusal != null) return Refusal;
                Hidden = on;
                return null;
            }

            public void Beat() => Beats++;

            public SceneActorsState Read(SceneActor[]? rows)
            {
                if (rows != null) Lent.CopyTo(0, rows, 0, Math.Min(rows.Length, Lent.Count));
                return new SceneActorsState { Count = (uint)Lent.Count, Leader = Leader, Ended = Ended };
            }

            /// <summary>What the native side does by itself.</summary>
            public void GameTakesAllBack(SceneActorsEnd why)
            {
                Lent.Clear();
                Hidden = false;
                Ended = why;
            }
        }

        private SceneActorServices SceneActors()
        {
            var svc = new SceneActorServices();
            _services = svc;
            _state.SceneBits = 0;
            return svc;
        }

        private const string Borrows = "assert(ffxu.field.borrow_actor(2, 0x2017)) assert(ffxu.field.set_leader_hidden(true))\n";

        /// <summary>A mod that runs <paramref name="call"/> on each update and logs its two answers.</summary>
        private void WriteActorsMod(string id, string call, string first = "") =>
            Write(id, first + "ffxu.on('update', function() local a, b = " + call + " ffxu.log(tostring(a) .. ' ' .. tostring(b)) end)",
                Toml(id, 69));

        /// <summary>Runs <paramref name="call"/> once, after <paramref name="first"/>, and gives its answers.</summary>
        private string ActorsSay(string call, string first = "")
        {
            WriteActorsMod("m69", call, first);
            var host = Load();
            host.Fire(ModEvent.Update);
            string error = host.Find("m69").Error ?? "", line = error.Length > 0 ? "error: " + error : LastLine(_services, "m69");
            host.UnloadAll();
            return line;
        }

        [Test]
        public void ModSceneActorsAreApi69AndReadOnly()
        {
            SceneActors();
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(69));
            const string names = "'borrow_actor', 'pose_actor', 'release_actor', 'release_all_actors', 'set_leader_hidden', 'borrowed_actors'";
            const string count = "ffxu.on('update', function() local n = 0 for _, k in ipairs({ " + names
                + " }) do if type(ffxu.field[k]) == 'function' then n = n + 1 end end ffxu.log(n) end)";
            Write("old68", count, Toml("old68", 68));
            Write("new69", count, Toml("new69", 69));
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(_services, "old68"), Is.EqualTo("0"));
            Assert.That(LastLine(_services, "new69"), Is.EqualTo("6"));
            host.UnloadAll();
            Assert.That(ActorsSay("pcall(function() ffxu.field.borrow_actor = 1 end)"), Does.StartWith("false "));
        }

        [Test]
        public void ModSceneActorsBorrowPoseAndRelease()
        {
            var svc = SceneActors();
            Write("play69", @"
                local step = 0
                ffxu.on('update', function()
                    step = step + 1
                    local f = ffxu.field
                    if step == 1 then ffxu.log(tostring(f.borrow_actor(2, 0x2017)))
                    elseif step == 2 then ffxu.log(tostring(f.pose_actor(2, { x = 1.5, y = -2, z = 3, yaw = 0.5, motion = 0x20171001,
                        frame = 12.5, hidden = true, clip_start = 1, clip_end = 32, loops = 3 })))
                    elseif step == 3 then ffxu.log(tostring(f.pose_actor(2, { x = 1, y = 2, z = 3, yaw = -1, hidden = false })))
                    elseif step == 4 then ffxu.log(tostring(f.pose_actor(2, { x = 1, y = 2, z = 3, yaw = 0 })))
                    elseif step == 5 then
                        local l = f.borrowed_actors()
                        ffxu.log(string.format('%d %d %x %s %s %s %s', #l, l[1].slot, l[1].id, tostring(l[1].held),
                            tostring(l.leader_hidden), tostring(l.mine), tostring((pcall(function() l[1].slot = 9 end)))))
                    elseif step == 6 then ffxu.log(tostring(f.release_actor(2)) .. ' ' .. #f.borrowed_actors())
                    else ffxu.log(tostring(f.release_all_actors())) end
                end)", Toml("play69", 69));
            var host = Load();
            string Said() { host.Fire(ModEvent.Update); host.PollSceneActors(); return LastLine(_services, "play69"); }
            Assert.That(Said(), Is.EqualTo("true"), host.Find("play69").Error);
            Assert.That(svc.Lent.Single().Key, Is.EqualTo(0x2017u));
            for (int i = 0; i < 3; i++) Assert.That(Said(), Is.EqualTo("true"), host.Find("play69").Error);
            var p = svc.Poses[0];
            Assert.That((p.Slot, p.X, p.Y, p.Z, p.Yaw, p.Motion), Is.EqualTo((2u, 1.5f, -2f, 3f, 0.5f, 0x20171001u)));
            Assert.That((p.Frame, p.ClipStart, p.ClipEnd, p.Loops), Is.EqualTo((0xc80, 0x100, 0x2000, 3)), "frames become 8.8");
            Assert.That(p.Flags, Is.EqualTo(ActorPoseFlags.Hide | ActorPoseFlags.Frame | ActorPoseFlags.Clip | ActorPoseFlags.Loops));
            Assert.That(svc.Poses[1].Flags, Is.EqualTo(ActorPoseFlags.Show), "hidden = false shows");
            Assert.That(svc.Poses[2].Flags, Is.EqualTo(ActorPoseFlags.None), "not given: as its script has it");
            svc.Lent[0] = new SceneActor { Slot = 2, Key = 0x2017, Flags = SceneActorFlags.Held };
            Assert.That(Said(), Is.EqualTo("1 2 2017 true false true false"));
            Assert.That(Said(), Is.EqualTo("true 0"));
            Assert.That(Said(), Is.EqualTo("true"));
            Assert.That(host.Find("play69").Running, Is.True, host.Find("play69").Error);
            host.UnloadAll();
        }

        [Test]
        public void ModSceneActorsRefuseWhoWasNotMeant()
        {
            var svc = SceneActors();
            Assert.That(ActorsSay("ffxu.field.borrow_actor(3, 0x2017)"), Does.StartWith("false another character"));
            Assert.That(ActorsSay("ffxu.field.borrow_actor(9, 0x2017)"), Does.StartWith("false nobody"));
            foreach (string slot in new[] { "-1", "128", "1e300" })
                Assert.That(ActorsSay($"ffxu.field.borrow_actor({slot}, 0x2017)"), Is.EqualTo("false the slot must be 0 to 127"), slot);
            foreach (string key in new[] { "0", "-5", "65536" })
                Assert.That(ActorsSay($"ffxu.field.borrow_actor(2, {key})"), Does.StartWith("false the model key"), key);
            foreach (string wrong in new[] { "", "2", "2, 'n023'", "'2x', 1", "2.5, 0x2017", "0/0, 0x2017" })
                Assert.That(ActorsSay($"ffxu.field.borrow_actor({wrong})"), Does.StartWith("error: "), wrong);
            Assert.That(ActorsSay("ffxu.field.release_actor(2)"), Does.StartWith("false slot 2 is not borrowed"));
            Assert.That(ActorsSay("ffxu.field.pose_actor(2, { x = 0, y = 0, z = 0, yaw = 0 })"), Does.StartWith("false slot 2 is not borrowed"));
            Assert.That(ActorsSay("ffxu.field.borrow_actor(2, 0x2017)", Borrows), Does.Contain("already"));
            Assert.That(ActorsSay("ffxu.field.set_leader_hidden(1)"), Does.StartWith("error: "));
            Assert.That(svc.Lent, Is.Empty);
        }

        [Test]
        public void ModSceneActorsRefuseAPoseThatIsNoPlace()
        {
            var svc = SceneActors();
            string Pose(string fields) => ActorsSay("ffxu.field.pose_actor(2, { " + fields + " })", Borrows);
            const string at = "x = 1, y = 1, z = 1, yaw = 1";
            Assert.That(Pose(at), Is.EqualTo("true nil"));
            Assert.That(Pose(at + ", gait = -1"), Is.EqualTo("true nil"), "a gait that is not known");
            Assert.That(Pose(at + ", gait = 37.5"), Is.EqualTo("true nil"));
            Assert.That(svc.Poses.ConvertAll(p => (p.Gait, p.Flags)), Is.EqualTo(new[]
                { (0f, ActorPoseFlags.None), (0f, ActorPoseFlags.None), (37.5f, ActorPoseFlags.Gait) }));
            svc.Poses.Clear();
            foreach (string bad in new[]
            {
                "x = 0/0, y = 1, z = 1, yaw = 1", "x = 1, y = 1/0, z = 1, yaw = 1", "x = 1, y = 1, z = -1/0, yaw = 1",
                "x = 100001, y = 1, z = 1, yaw = 1", "x = 1, y = 1, z = -1e300, yaw = 1",
                at + ", gait = 0/0", at + ", gait = -2", at + ", gait = 201",
                "x = 1, y = 1, z = 1, yaw = 0/0", "x = 1, y = 1, z = 1, yaw = 12.6", "x = 1, y = 1, z = 1, yaw = -12.6",
                at + ", frame = 0/0", at + ", frame = -1", at + ", frame = 1e300",
                at + ", clip_start = 1", at + ", clip_end = 5", at + ", clip_start = 5, clip_end = 5", at + ", clip_start = 0/0, clip_end = 5",
                at + ", loops = -1", at + ", loops = 32768", at + ", loops = 1.5", at + ", loops = 0/0",
                at + ", motion = -1", at + ", motion = 1.5", at + ", motion = 4294967296", at + ", motion = 0/0",
            })
                Assert.That(Pose(bad), Does.StartWith("false ").And.Contain("out of range"), bad);
            foreach (string wrong in new[] { "", "x = 1, y = 1, z = 1", "x = '1', y = 1, z = 1, yaw = 1", at + ", hidden = 1", at + ", motion = 'wave'" })
                Assert.That(Pose(wrong), Does.StartWith("error: "), wrong);
            Assert.That(ActorsSay("ffxu.field.pose_actor(2)", Borrows), Does.StartWith("error: "));
            Assert.That(svc.Poses, Is.Empty, "none of them reached the game");
        }

        [Test]
        public void ModSceneActorsPosesCostBudget()
        {
            var svc = SceneActors();
            // a handler that never stops posing is stopped, not the game
            Write("greedy69", Borrows + "local p = { x = 0, y = 0, z = 0, yaw = 0 }\n"
                + "ffxu.on('update', function() while true do ffxu.field.pose_actor(2, p) end end)", Toml("greedy69", 69));
            var host = Load();
            WithTheClockRunOut(() => host.Fire(ModEvent.Update));
            var mod = host.Find("greedy69");
            Assert.That(svc.Poses, Is.Not.Empty, "it did pose");
            Assert.That(mod.Budget.Tripped, Is.True, mod.Error);
            Assert.That(mod.Budget.Steps, Is.GreaterThanOrEqualTo(24L * svc.Poses.Count), "each pose is charged");
            Assert.That(mod.Running, Is.False);
            Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((0, false)), "and what it held went back");
            host.UnloadAll();
        }

        [Test]
        public void ModSceneActorsLendFortyEight()
        {
            var svc = SceneActors();
            for (int slot = 0; slot < 60; slot++) svc.People[slot] = 0x2100 + slot;
            Assert.That(ActorsSay("ffxu.field.borrow_actor(48, 0x2100 + 48)",
                "for s = 0, 47 do assert(ffxu.field.borrow_actor(s, 0x2100 + s)) end\n"), Is.EqualTo("false at most 48 characters can be borrowed at once"));
        }

        [Test]
        public void ModSceneActorsBelongToOneModAtATime()
        {
            var svc = SceneActors();
            Write("a69", "ffxu.on('key', function(k) if k == 'go' then assert(ffxu.field.borrow_actor(2, 0x2017)) else ffxu.field.release_all_actors() end end)",
                Toml("a69", 69));
            WriteActorsMod("b69", "ffxu.field.borrow_actor(3, 0x2018)");
            WriteActorsMod("c69", "ffxu.field.set_leader_hidden(true)");
            WriteActorsMod("d69", "ffxu.field.release_all_actors()");
            WriteActorsMod("e69", "ffxu.field.pose_actor(2, { x = 0, y = 0, z = 0, yaw = 0 })");
            WriteActorsMod("f69", "#ffxu.field.borrowed_actors(), ffxu.field.borrowed_actors().mine");
            var host = Load();
            host.BoundKey("a69", "go");
            Assert.That(svc.Lent.Count, Is.EqualTo(1), host.Find("a69").Error);
            host.Fire(ModEvent.Update);
            foreach (string id in new[] { "b69", "c69", "e69" })
                Assert.That(LastLine(svc, id), Does.StartWith("false ").And.Contain("Mod a69"), id);
            Assert.That(LastLine(svc, "d69"), Is.EqualTo("true nil"), "its own none");
            Assert.That(LastLine(svc, "f69"), Is.EqualTo("1 false"));
            Assert.That((svc.Lent.Count, svc.Hidden, svc.Poses.Count), Is.EqualTo((1, false, 0)), "the owner's stay");

            // who is stopped does not take the owner's with it
            host.SetEnabled("b69", false);
            Assert.That(svc.Lent.Count, Is.EqualTo(1));
            // the owner lets go: the next one may
            host.BoundKey("a69", "stop");
            Assert.That(svc.Lent, Is.Empty);
            host.SetEnabled("b69", true);
            host.Fire(ModEvent.Update);
            Assert.That(LastLine(svc, "b69"), Is.EqualTo("true nil"));
            host.UnloadAll();
            Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((0, false)));
        }

        [Test]
        public void ModSceneActorsHideAndShowTheLeader()
        {
            var svc = SceneActors();
            Write("leader69", "ffxu.on('key', function(k) ffxu.log(tostring(ffxu.field.set_leader_hidden(k == 'hide')) .. ' ' .. tostring(ffxu.field.borrowed_actors().leader_hidden)) end)",
                Toml("leader69", 69));
            var host = Load();
            host.BoundKey("leader69", "hide");
            Assert.That((LastLine(svc, "leader69"), svc.Hidden), Is.EqualTo(("true true", true)));
            host.BoundKey("leader69", "show");
            Assert.That((LastLine(svc, "leader69"), svc.Hidden), Is.EqualTo(("true false", false)));
            svc.Refusal = "not during a scene";
            host.BoundKey("leader69", "hide");
            Assert.That(LastLine(svc, "leader69"), Is.EqualTo("false false"));
            host.BoundKey("leader69", "show");
            Assert.That(LastLine(svc, "leader69"), Is.EqualTo("true false"), "showing is never refused");
            host.UnloadAll();
        }

        [Test]
        public void ModSceneActorsLeaderHiddenIsWhatWasAsked()
        {
            var state = new SceneActorsState { Leader = SceneLeaderFlags.Asked };
            Assert.That((state.LeaderHidden, state.LeaderHiddenByUs), Is.EqualTo((true, false)), "asked, and seen until the next update");
            state.Leader = SceneLeaderFlags.Asked | SceneLeaderFlags.ByUs;
            Assert.That((state.LeaderHidden, state.LeaderHiddenByUs), Is.EqualTo((true, true)));
            state.Leader = SceneLeaderFlags.ByUs;
            Assert.That((state.LeaderHidden, state.LeaderHiddenByUs), Is.EqualTo((false, true)), "given back, and not seen yet");
            Assert.That(System.Runtime.InteropServices.Marshal.SizeOf<SceneActorsState>(), Is.EqualTo(16), "the native struct's size");

            // what the game still does of a leader given back is nothing the mod holds
            var svc = SceneActors();
            Write("shown69", "ffxu.on('key', function(k) ffxu.field.set_leader_hidden(k == 'hide') ffxu.log(tostring(ffxu.field.borrowed_actors().leader_hidden) .. ' ' .. tostring(ffxu.field.borrowed_actors().mine)) end)",
                Toml("shown69", 69));
            var host = Load();
            host.BoundKey("shown69", "hide");
            svc.ByUs = true;
            Assert.That(LastLine(svc, "shown69"), Is.EqualTo("true true"));
            host.BoundKey("shown69", "show");
            Assert.That(LastLine(svc, "shown69"), Is.EqualTo("false false"));
            int beats = svc.Beats;
            host.PollSceneActors();
            Assert.That(svc.Beats, Is.EqualTo(beats));
            host.UnloadAll();
        }

        [Test]
        public void ModSceneActorsNeedAFieldRoom()
        {
            var svc = SceneActors();
            foreach (var (bits, says) in new[] { (-1, "no field"), (ModScene.Battle, "battle"), (ModScene.Loading, "changing"),
                (ModScene.Loading | ModScene.Cutscene, "changing") })
            {
                _state.SceneBits = bits;
                foreach (string call in new[] { "ffxu.field.borrow_actor(2, 0x2017)", "ffxu.field.set_leader_hidden(true)" })
                    Assert.That(ActorsSay(call), Does.StartWith("false ").And.Contain(says), call + bits);
            }
            _state.SceneBits = 0;
            svc.Refusal = "the player has no control now";
            Assert.That(ActorsSay("ffxu.field.borrow_actor(2, 0x2017)"), Is.EqualTo("false " + svc.Refusal), "the game's own reason");
            svc.Gone = true;
            Assert.That(ActorsSay("ffxu.field.borrow_actor(2, 0x2017)"), Does.StartWith("false the game is not running"));
            Assert.That(ActorsSay("#ffxu.field.borrowed_actors()"), Is.EqualTo("0 nil"));
            _services = new Services();
            Assert.That(ActorsSay("ffxu.field.set_leader_hidden(true)"), Does.StartWith("false the game is not running"));
        }

        [Test]
        public void ModSceneActorsGoBackHoweverTheModEnds()
        {
            var svc = SceneActors();
            Write("ends69", Borrows + "ffxu.on('key', function() error('oops') end)", Toml("ends69", 69));
            foreach (string how in new[] { "disable", "error", "reload", "remove", "unload", "load all" })
            {
                if (!Directory.Exists(Path.Combine(_dir, "ends69"))) Write("ends69", Borrows, Toml("ends69", 69));
                var host = Load();
                Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((1, true)), how + ": " + host.Find("ends69").Error);
                switch (how)
                {
                    case "disable": host.SetEnabled("ends69", false); break;
                    case "error": host.BoundKey("ends69", "any"); break;
                    case "reload":
                        Write("ends69", "", Toml("ends69", 69));
                        host.Reload("ends69");
                        Write("ends69", Borrows, Toml("ends69", 69));
                        break;
                    case "remove":
                        Directory.Delete(Path.Combine(_dir, "ends69"), true);
                        host.Reload("ends69");
                        break;
                    case "unload": host.UnloadAll(); break;
                    default:
                        Write("ends69", "", Toml("ends69", 69));
                        host.LoadAll(_dir);
                        break;
                }
                Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((0, false)), how);
                host.UnloadAll();
            }
            // a mod whose file fails after it borrowed
            Write("ends69", Borrows + "error('late')", Toml("ends69", 69));
            var broken = Load();
            Assert.That(broken.Find("ends69").Running, Is.False);
            Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((0, false)), "while loading");
            broken.UnloadAll();
        }

        [Test]
        public void ModSceneActorsGoBackAtARoomChangeAndABattle()
        {
            var svc = SceneActors();
            Write("room69", Borrows + "ffxu.on('key', function() ffxu.log(tostring(ffxu.field.borrow_actor(2, 0x2017))) end)", Toml("room69", 69));
            foreach (int bits in new[] { ModScene.Loading, ModScene.Battle, -1 })
            {
                _state.SceneBits = 0;
                var host = Load();
                host.PollSceneActors();
                Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((1, true)), host.Find("room69").Error);
                _state.SceneBits = bits;
                host.PollSceneActors();
                Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((0, false)), "bits " + bits);
                host.BoundKey("room69", "again");
                Assert.That(LastLine(svc, "room69"), Is.EqualTo("false"));
                _state.SceneBits = 0;
                host.BoundKey("room69", "again");
                Assert.That(LastLine(svc, "room69"), Is.EqualTo("true"), "in the next room it may again");
                host.UnloadAll();
            }
            // the game took them back by itself: nobody owns them any more, and the mod can read why
            Write("room69", "ffxu.on('key', function() ffxu.log(tostring(ffxu.field.borrow_actor(2, 0x2017)) .. ' ' .. tostring(ffxu.field.borrowed_actors().ended)) end)\n"
                + "ffxu.on('update', function() ffxu.log(tostring(ffxu.field.borrowed_actors().ended)) end)", Toml("room69", 69));
            WriteActorsMod("next69", "ffxu.field.release_actor(2)");
            _state.SceneBits = 0;
            var last = Load();
            foreach (var (why, name) in new[] { (SceneActorsEnd.RoomChange, "room_change"), (SceneActorsEnd.Battle, "battle"),
                (SceneActorsEnd.Control, "control"), (SceneActorsEnd.NoField, "no_field"), (SceneActorsEnd.Silence, "silence") })
            {
                last.BoundKey("room69", "borrow");
                Assert.That(LastLine(svc, "room69"), Is.EqualTo("true nil"), "nothing ended while it holds one");
                svc.GameTakesAllBack(why);
                last.PollSceneActors();
                last.Fire(ModEvent.Update);
                Assert.That(LastLine(svc, "room69"), Is.EqualTo(name));
                Assert.That(LastLine(svc, "next69"), Is.EqualTo("false slot 2 is not borrowed"), "nobody's now");
            }
            Assert.That(svc.AllBack, Is.GreaterThan(0));
            last.UnloadAll();
        }

        [Test]
        public void ModSceneActorsAreKeptAliveOnlyWhileAModHasThem()
        {
            var svc = SceneActors();
            Write("beat69", "ffxu.on('key', function(k) if k == 'go' then ffxu.field.borrow_actor(2, 0x2017) else ffxu.field.release_actor(2) end end)",
                Toml("beat69", 69));
            var host = Load();
            for (int i = 0; i < 5; i++) host.PollSceneActors();
            Assert.That(svc.Beats, Is.EqualTo(0), "nobody asked for anything");
            host.BoundKey("beat69", "go");
            for (int i = 0; i < 5; i++) host.PollSceneActors();
            Assert.That(svc.Beats, Is.EqualTo(5));
            host.BoundKey("beat69", "stop");
            for (int i = 0; i < 5; i++) host.PollSceneActors();
            Assert.That(svc.Beats, Is.EqualTo(5));
            host.UnloadAll();
        }

        [Test]
        public void ModSceneActorsTheExampleInTheDocsRuns()
        {
            var svc = new SceneActorServices();
            _services = svc;
            _state.SceneBits = 0;
            _state.HasLeader = true;
            _state.LeaderX = 5; _state.LeaderZ = 5;
            svc.FieldSnapshot = Field(0, 5, 5);
            var near = svc.FieldSnapshot.Actors[0]; // somebody of the room, beside the leader
            near.Slot = 2; near.Id = 0x2017; near.Kind = 2; near.Model = "n023"; near.Alpha = 1;
            near.Position = new UnityEngine.Vector3(8, 0, 9);
            string? docs = null;
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = File.ReadAllText(docs!).Replace("\r\n", "\n");
            int from = text.IndexOf("\n## API version 69\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            Write("walkas", text.Substring(from, text.IndexOf("```", from, StringComparison.Ordinal) - from), Toml("walkas", 69));
            var host = Load();
            host.BoundKey("walkas", "walk_as");
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("walkas").Running, Is.True, host.Find("walkas").Error);
            Assert.That((svc.Lent.Count, svc.Hidden, svc.Poses.Count), Is.EqualTo((1, true, 1)), "the nearest person, posed once");
            Assert.That((svc.Lent[0].Slot, svc.Poses[0].X, svc.Poses[0].Z), Is.EqualTo((2u, 5f, 5f)));
            host.BoundKey("walkas", "walk_as");
            Assert.That((svc.Lent.Count, svc.Hidden), Is.EqualTo((0, false)));
            Assert.That(host.Find("walkas").Running, Is.True, host.Find("walkas").Error);
            host.UnloadAll();
        }
    }
}
