// FFXU (lane B600, mp-figures): mod API 60 tests — ffxu.field.figure and its handle: what is made and refused, poses
// reach the figure's playout, only the given fields change, and a mod's figures go when it stops.
#nullable enable
using FFXU.Modding;
using FFXU.Runtime.Field;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [SetUp, TearDown]
        public void ResetRemoteFigures() => RemoteFigures.ResetForTest();

        private string RunFigureMod(string id, string lua, int api = 60, bool unload = true)
        {
            Write(id, lua, Toml(id, api));
            var host = Load();
            var mod = host.Find(id);
            Assert.That(mod.Running, Is.True, mod.Error);
            string line = LastLine(_services, id);
            if (unload) host.UnloadAll();
            return line;
        }

        [Test]
        public void Api60AModAtApi59SeesNoFigureCall()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(60), "60 B600 (mp-figures)");
            Assert.That(RunFigureMod("old59", "ffxu.log(tostring(ffxu.field.figure))", 59), Is.EqualTo("nil"));
        }

        [Test]
        public void Api60AFigureTakesItsModelNameColourAndPoses()
        {
            RemoteFigures.ClockForTest = () => 5000;
            Write("mp", @"
                local f = ffxu.field.figure{ model = 7, name = 'Rikku', color = 0xFFAA3380 }
                local ok = f:pose{ t = 100, room = 20, x = 1, y = 2, z = 3, facing = 0.5, speed = 30, gait = 20 }
                local short = f:pose{ t = 200, room = 20, x = 1, y = 2, z = 3 }
                ffxu.log(tostring(ok) .. ' ' .. tostring(short))
            ", Toml("mp", 60));
            var host = Load();
            Assert.That(host.Find("mp").Running, Is.True, host.Find("mp").Error);
            Assert.That(LastLine(_services, "mp"), Is.EqualTo("true true"));
            Assert.That(RemoteFigures.All.Count, Is.EqualTo(1));
            var f = RemoteFigures.All[0];
            Assert.That((f.Owner, f.Model, f.Name, f.Visible), Is.EqualTo(("mp", 7, "Rikku", true)));
            Assert.That((f.Color.r, f.Color.g, f.Color.b, f.Color.a), Is.EqualTo(((byte)0xFF, (byte)0xAA, (byte)0x33, (byte)0x80)));
            Assert.That(f.Playout.Count, Is.EqualTo(2));
            Assert.That((f.Playout.Newest.Room, f.Playout.Newest.Y, f.Playout.Newest.Gait), Is.EqualTo((20, 2f, -1f)), "an unknown gait is -1");
            host.UnloadAll();
            Assert.That(RemoteFigures.All, Is.Empty, "a stopped mod's figures go with it");
            Assert.That(f.Removed, Is.True);
        }

        [Test]
        public void Api60RefusalsSayWhyAndChangeNothing()
        {
            Assert.That(RunFigureMod("no", @"
                local out = {}
                local function say(a, why) out[#out + 1] = tostring(a) .. ':' .. tostring(why) end
                say(ffxu.field.figure{ model = 8 })
                say(ffxu.field.figure{ model = 1.5 })
                local f = ffxu.field.figure{ model = 1 }
                say(f:set{ model = 99, name = 'x' })
                say(f:set{ color = -1 })
                say(f:pose{ t = 1, room = 70000, x = 0, y = 0, z = 0 })
                say(f:remove())
                say(f:remove())
                say(f:set{ name = 'x' })
                say(f:pose{ t = 1, room = 1, x = 0, y = 0, z = 0 })
                ffxu.log(table.concat(out, ' | '))
            "), Is.EqualTo("nil:model not supported yet | nil:model not supported yet | false:model not supported yet"
                + " | false:color must be 0xRRGGBBAA | false:room out of range | true:nil | false:removed | false:removed | false:removed"));
        }

        /// <summary>Lane B618: the story's people are API 71's and 72's; a mod below goes on to be told that there is no such model.</summary>
        [Test]
        public void Api71And72FiguresOfTheStorysPeople()
        {
            const string lua = @"
                local out = {}
                for _, n in ipairs{ 7, 8, 0x20EE, 0x20FA, 0x20F8, 0x2101, 0x211B, 0x20AF, 0x120EE } do
                    local f, why = ffxu.field.figure{ model = n }
                    out[#out + 1] = f and 'yes' or why
                    if f then f:remove() end
                end
                local f = ffxu.field.figure{ model = 1 }
                out[#out + 1] = tostring(f:set{ model = 0x20EE })
                ffxu.log(table.concat(out, ', '))";
            const string no = "model not supported yet";
            Assert.That(RunFigureMod("all", lua, 72), Is.EqualTo($"yes, yes, yes, yes, yes, yes, yes, yes, {no}, true"));
            Assert.That(RunFigureMod("new", lua, 71), Is.EqualTo($"yes, yes, yes, yes, {no}, {no}, {no}, {no}, {no}, true"));
            Assert.That(RunFigureMod("old", lua, 70), Is.EqualTo($"yes, {no}, {no}, {no}, {no}, {no}, {no}, {no}, {no}, false"));
        }

        [Test]
        public void Api60InvalidPosesAreRefusedWithAReason()
        {
            Assert.That(RunFigureMod("bad", @"
                local f = ffxu.field.figure{ model = 2 }
                local n = 0
                local function no(p)
                    p.t = p.t or 1; p.room = 1; p.x = p.x or 0; p.y = p.y or 0; p.z = p.z or 0
                    local ok, why = f:pose(p)
                    if ok == false and type(why) == 'string' and #why > 0 then n = n + 1 end
                end
                no{ x = 100001 } no{ y = -1e6 } no{ z = 0/0 } no{ x = math.huge } no{ t = 0/0 }
                no{ facing = 13 } no{ speed = -1 } no{ speed = 2001 } no{ gait = -0.5 } no{ gait = 201 }
                ffxu.log(n)
            "), Is.EqualTo("10"));
        }

        [Test]
        public void Api60SetChangesOnlyWhatIsGiven()
        {
            Write("set", @"
                local f = ffxu.field.figure{ model = 2, name = 'Yuna', color = 0x11223344 }
                f:set{ visible = false }
                f:set{ model = 5 }
                local ro = pcall(function() f.pose = 1 end)
                ffxu.log(tostring(ro))
            ", Toml("set", 60));
            var host = Load();
            Assert.That(host.Find("set").Running, Is.True, host.Find("set").Error);
            var f = RemoteFigures.All[0];
            Assert.That((f.Model, f.Name, f.Visible, f.Color.b), Is.EqualTo((5, "Yuna", false, (byte)0x33)));
            Assert.That(LastLine(_services, "set"), Is.EqualTo("false"), "the handle is read-only");
            host.UnloadAll();
        }

        [Test]
        public void Api60TheNinthFigureIsRefusedAndARemovedOneFreesItsPlace()
        {
            Assert.That(RunFigureMod("nine", @"
                local all = {}
                for i = 1, 8 do all[i] = ffxu.field.figure{ model = (i - 1) % 7 + 1 } end
                local f, why = ffxu.field.figure{ model = 1 }
                all[3]:remove()
                local g = ffxu.field.figure{ model = 1 }
                ffxu.log(tostring(f) .. ' ' .. why .. ' ' .. type(g))
            "), Is.EqualTo("nil too many figures table"));
        }

        [Test]
        public void Api60AModThatFailsAfterMakingAFigureLeavesNone()
        {
            Write("boom", "ffxu.field.figure{ model = 1 } error('no')", Toml("boom", 60));
            var host = Load();
            Assert.That(host.Find("boom").Running, Is.False);
            Assert.That(RemoteFigures.All, Is.Empty);
            host.UnloadAll();
        }

        [TestCase("ffxu.field.figure(3)", "a table is expected")]
        [TestCase("ffxu.field.figure{ }", "ffxu.field.figure: 'model' must be a number")]
        [TestCase("ffxu.field.figure{ model = 1, name = 5 }", "'name' must be a string")]
        [TestCase("ffxu.field.figure{ model = 1, visible = 1 }", "'visible' must be true or false")]
        [TestCase("ffxu.field.figure{ model = 1 }.pose{ t = 1 }", "with a colon")]
        [TestCase("ffxu.field.figure{ model = 1 }:pose{ t = 'x', room = 1, x = 0, y = 0, z = 0 }", "figure:pose: 't' must be a number")]
        [TestCase("ffxu.field.figure{ model = 1 }:pose{ t = 1, room = 1, x = 'a', y = 0, z = 0 }", "figure:pose: 'x' must be a number")]
        [TestCase("ffxu.field.figure{ model = 1 }:pose{ t = 1, x = 0, y = 0, z = 0 }", "figure:pose: 'room' must be a number")]
        [TestCase("ffxu.field.figure{ model = 1 }:set{ color = 'red' }", "figure:set: 'color' must be a number")]
        [TestCase("ffxu.field.figure{ model = 1 }:set{ model = {} }", "figure:set: 'model' must be a number")]
        public void Api60ArgumentsOfTheWrongTypeAreErrors(string lua, string why)
        {
            Write("wrong", lua, Toml("wrong", 60));
            var host = Load();
            Assert.That(host.Find("wrong").Running, Is.False);
            Assert.That(host.Find("wrong").Error, Does.Contain(why));
            host.UnloadAll();
        }

        [Test]
        public void Api60TheExampleInTheDocsRuns()
        {
            // up from the project: a mirror of it (tools/unity.sh) lies deeper in the checkout than the project does
            string? docs = null;
            for (var up = new System.IO.DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = System.IO.Path.Combine(up.FullName, "docs", "modding.md");
                if (System.IO.File.Exists(at)) docs = at;
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            string text = System.IO.File.ReadAllText(docs!).Replace("\r\n", "\n");
            int from = text.IndexOf("## API version 60", System.StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0));
            from = text.IndexOf("```lua\n", from, System.StringComparison.Ordinal) + 7;
            Write("circle", text.Substring(from, text.IndexOf("```", from, System.StringComparison.Ordinal) - from), Toml("circle", 60));
            RemoteFigures.ClockForTest = () => 1000;
            var host = Load();
            _state.HasLeader = false;
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("circle").Running, Is.True, host.Find("circle").Error);
            Assert.That(RemoteFigures.All.Count, Is.EqualTo(1));
            var f = RemoteFigures.All[0];
            Assert.That((f.Model, f.Name), Is.EqualTo((7, "Rikku")));
            Assert.That(f.Playout.Count, Is.Zero, "no leader, no pose");
            _state.Map = 7;
            WalkTo(10, -20, 30, 0.5f);
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("circle").Running, Is.True, host.Find("circle").Error);
            Assert.That(f.Playout.Count, Is.EqualTo(1));
            var pose = f.Playout.Newest;
            Assert.That((pose.Room, pose.Y, pose.Speed), Is.EqualTo((7, -20f, 16f)));
            float dx = pose.X - 10f, dz = pose.Z - 30f;
            Assert.That(UnityEngine.Mathf.Sqrt(dx * dx + dz * dz), Is.EqualTo(20f).Within(0.01f), "on its circle");
            Assert.That(UnityEngine.Mathf.Cos(pose.Facing) * dx + UnityEngine.Mathf.Sin(pose.Facing) * dz, Is.EqualTo(0f).Within(0.01f),
                "it looks along its way");
            host.UnloadAll();
        }

        [Test]
        public void Api60ANameIsOneLineOfTwentyFourLetters()
        {
            Assert.That(RemoteFigures.CutName("Rikku"), Is.EqualTo("Rikku"));
            Assert.That(RemoteFigures.CutName(new string('a', 30)), Is.EqualTo(new string('a', 24)));
            Assert.That(RemoteFigures.CutName("a\nb\u202Ec\0d\u200B"), Is.EqualTo("a bcd"));
            string wide = string.Concat(System.Linq.Enumerable.Repeat("\U0001F600", 30));
            Assert.That(RemoteFigures.CutName(wide).Length, Is.EqualTo(48), "a pair is one letter and is never halved");
            Assert.That(RemoteFigures.CutName("\uD83D"), Is.Empty);
            Assert.That(RemoteFigures.CutName(new string('\u0001', RemoteFigures.MaxNameScan) + "late"), Is.Empty,
                "a name is read no further than its limit, so a call's cost is bounded");
        }

        [Test]
        public void Api60AMillionLetterNameStaysUnderTheBudget()
        {
            Write("long", @"
                local long = ('\1'):rep(1000000)
                local f = assert(ffxu.field.figure{ model = 1, name = long })
                for i = 1, 200 do assert(f:set{ name = long }) end
                assert(f:set{ name = ('a'):rep(1000000) })", Toml("long", 60));
            var host = Load();
            Assert.That(host.Find("long").Running, Is.True, host.Find("long").Error);
            Assert.That(RemoteFigures.All[0].Name, Is.EqualTo(new string('a', RemoteFigures.MaxNameLetters)));
            host.UnloadAll();
        }
    }
}
