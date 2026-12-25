// FFXU (lane mp-fiends-host): mod API 68 tests: ffxu.field.floor, floor_nearest and floor_step: what a mod reads, what is
// refused and what is an error, that an older mod sees none of it, and that the room's floor is read once and forgotten
// with the room.
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using FFXU.Modding;
using FFXU.Runtime.Field;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        [SetUp, TearDown]
        public void ResetFieldFloor() => FieldFloor.ForTest = null;

        /// <summary>A square of ground, 0 to 100 in x and z, that rises from y 0 to y -50 along x; the kind of its second half.</summary>
        private static WalkMeshFloor Slope(int kind = 0) => new WalkMeshFloor(new WalkMesh
        {
            Vertices = new float[] { 0, 0, 0, 100, -50, 0, 100, -50, 100, 0, 0, 100 },
            Triangles = new[] { 0, 1, 2, -1, -1, 1, 0, 0, 2, 3, 0, -1, -1, kind },
        });

        /// <summary>Runs <paramref name="call"/> on the slope and gives its answers, a space between them.</summary>
        private string FloorSays(string call, int api = 68)
        {
            var floor = Slope();
            FieldFloor.ForTest = () => (floor, "");
            return RunFigureMod("floor", "local out = {} for i, v in ipairs({ (function(...) return select('#', ...), ... end)(" + call
                + ") }) do out[i] = tostring(v) end ffxu.log(table.concat(out, ' ', 2))", api);
        }

        [Test]
        public void ModFiendsHostAModAtApi67SeesNoneOfIt()
        {
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(68), "68 mp-fiends-host");
            const string probe = "ffxu.log(tostring(ffxu.field.floor) .. ' ' .. tostring(ffxu.field.floor_nearest) .. ' ' .. tostring(ffxu.field.floor_step))";
            Assert.That(RunFigureMod("old67", probe, 67), Is.EqualTo("nil nil nil"));
        }

        [TestCase("ffxu.field.floor(20, -8, 30)", "-10 true")]
        [TestCase("ffxu.field.floor_nearest(20, -8, 30)", "20 -10 30")]
        [TestCase("ffxu.field.floor_nearest(20, 0, -5, 10)", "20 -10 0")]
        [TestCase("ffxu.field.floor_step(20, -8, 30, 4, 10)", "24 -12 40")]
        public void ModFiendsHostTheFloorAnswersInTheGamesCoordinates(string call, string answer) =>
            Assert.That(FloorSays(call), Is.EqualTo(answer));

        [Test]
        public void ModFiendsHostWhereThereIsNoFloorTheReasonIsLast()
        {
            const string probe = @"
                local out = {}
                local function say(...) local t = { ... } out[#out + 1] = tostring(t[1]) .. ':' .. tostring(select(select('#', ...), ...)) end
                say(ffxu.field.floor(-20, 0, 30))
                say(ffxu.field.floor_nearest(-20, 0, 30, 5))
                say(ffxu.field.floor_step(20, -10, 30, -50, 0))
                for _, bad in ipairs({ 0/0, math.huge, -math.huge, 100001, 1e300 }) do
                    say(ffxu.field.floor(bad, 0, 0)) say(ffxu.field.floor(0, bad, 0)) say(ffxu.field.floor(0, 0, bad))
                    say(ffxu.field.floor_nearest(0, bad, 0)) say(ffxu.field.floor_nearest(0, 0, 0, bad))
                    say(ffxu.field.floor_step(bad, 0, 0, 1, 1)) say(ffxu.field.floor_step(0, 0, 0, 1, bad))
                end
                say(ffxu.field.floor_nearest(0, 0, 0, -1))
                local n = 0
                for i = 4, #out do if out[i]:sub(1, 4) == 'nil:' and out[i]:find('must be') then n = n + 1 end end
                ffxu.log(out[1] .. ' | ' .. out[2] .. ' | ' .. out[3] .. ' | ' .. n .. ' of ' .. #out - 3)";
            var floor = Slope();
            FieldFloor.ForTest = () => (floor, "");
            Assert.That(RunFigureMod("none", probe, 68), Is.EqualTo("nil:no walkable floor there | nil:no walkable floor there"
                + " | nil:the way leaves the walkable floor | 36 of 36"));
            FieldFloor.ForTest = () => (null, FieldFloor.Reading);
            Assert.That(RunFigureMod("wait", "local y, ok, why = ffxu.field.floor(1, 1, 1) ffxu.log(tostring(y) .. ' ' .. tostring(ok) .. ' ' .. why)", 68),
                Is.EqualTo("nil false the room's floor is not read yet"));
            FieldFloor.ForTest = null;
            Assert.That(RunFigureMod("title", "local x, why = ffxu.field.floor_nearest(1, 1, 1) ffxu.log(tostring(x) .. ' ' .. why)", 68),
                Is.EqualTo("nil no field room"), "without a game");
        }

        [TestCase("ffxu.field.floor('a', 0, 0)")]
        [TestCase("ffxu.field.floor(0, 0)")]
        [TestCase("ffxu.field.floor_nearest(0, 0, {})")]
        [TestCase("ffxu.field.floor_nearest(0, 0, 0, 'far')")]
        [TestCase("ffxu.field.floor_step(0, 0, 0, 1)")]
        public void ModFiendsHostAnArgumentOfTheWrongKindIsAnError(string lua)
        {
            var floor = Slope();
            FieldFloor.ForTest = () => (floor, "");
            Write("wrong68", lua, Toml("wrong68", 68));
            var host = Load();
            Assert.That(host.Find("wrong68").Running, Is.False);
            Assert.That(host.Find("wrong68").Error, Does.Contain("bad argument"));
            host.UnloadAll();
        }

        [Test]
        public void ModFiendsHostAFloorCallIsChargedForAndALoopOfThemIsStopped()
        {
            var floor = Slope();
            FieldFloor.ForTest = () => (floor, "");
            Write("busy", "while true do ffxu.field.floor_nearest(500, 0, 500, 200) end", Toml("busy", 68));
            var host = Load();
            Assert.That(host.Find("busy").Running, Is.False);
            Assert.That(host.Find("busy").Budget.Tripped, Is.True);
            host.UnloadAll();
        }

        // ---- the room's floor -----------------------------------------------------------------------------------------

        private sealed class Rooms : FieldFloor.ISource
        {
            public readonly List<string> Asked = new List<string>();
            public TaskCompletionSource<WalkMeshFloor?> Next = new TaskCompletionSource<WalkMeshFloor?>();
            public uint Closed;
            public int KindReads;
            public Task<WalkMeshFloor?> Read(string level, int map) { Asked.Add(level + map); return Next.Task; }
            public bool Kinds(uint[] into) { KindReads++; into[1] = Closed; return true; }
        }

        [Test]
        public void ModFiendsHostARoomsFloorIsReadOnceAndForgottenWithTheRoom()
        {
            var rooms = new Rooms();
            var field = new FieldFloor();
            var a = Slope();
            Assert.That(field.At("/map/a/", 1, 1, 0, rooms), Is.Null, "nobody waits for it");
            Assert.That(field.At("/map/a/", 1, 2, 0, rooms), Is.Null);
            var late = rooms.Next;
            rooms.Next = new TaskCompletionSource<WalkMeshFloor?>();
            Assert.That(field.At("/map/b/", 2, 3, 0, rooms), Is.Null);
            late.SetResult(a);
            Assert.That(field.At("/map/b/", 2, 4, 0, rooms), Is.Null, "the room before's floor is not this one's");
            var b = Slope();
            rooms.Next.SetResult(b);
            Assert.That(field.At("/map/b/", 2, 5, 0, rooms), Is.SameAs(b));
            Assert.That(field.At("/map/b/", 2, 6, 0, rooms), Is.SameAs(b));
            Assert.That(rooms.Asked, Is.EqualTo(new[] { "/map/a/1", "/map/b/2" }));
            Assert.That(rooms.KindReads, Is.Zero, "a room without switches asks for none");
        }

        [Test]
        public void ModFiendsHostARoomWithoutAFloorIsAskedAgainOnlyAfterAWhile()
        {
            var rooms = new Rooms();
            var field = new FieldFloor();
            rooms.Next.SetResult(null);
            for (int i = 0; i < 10; i++) Assert.That(field.At("/map/a/", 1, (uint)i, 1, rooms), Is.Null);
            Assert.That(rooms.Asked.Count, Is.EqualTo(1));
            rooms.Next = new TaskCompletionSource<WalkMeshFloor?>();
            rooms.Next.SetException(new IOException("gone"));
            Assert.That(field.At("/map/a/", 1, 20, 1 + FieldFloor.RetrySeconds, rooms), Is.Null, "a failed read is no floor, not an error");
            Assert.That(rooms.Asked.Count, Is.EqualTo(2));
        }

        [Test]
        public void ModFiendsHostWhatAScriptClosesIsFollowedOnceAnUpdate()
        {
            var rooms = new Rooms();
            var field = new FieldFloor();
            rooms.Next.SetResult(Slope(0x31));
            var f = field.At("/map/a/", 1, 1, 0, rooms)!;
            Assert.That(f.TrySample(20, -10, 60, out _, out _), Is.True);
            rooms.Closed = 1;
            field.At("/map/a/", 1, 1, 0, rooms);
            Assert.That(rooms.KindReads, Is.EqualTo(1), "one read an update, however often it is asked");
            field.At("/map/a/", 1, 2, 0, rooms);
            Assert.That(f.TrySample(20, -10, 60, out _, out _), Is.False);
            Assert.That(f.TrySample(60, -30, 20, out _, out _), Is.True);
        }
    }
}
